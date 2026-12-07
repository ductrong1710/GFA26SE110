"""Authenticated ESP32 GPS peripheral link; no aircraft or Backend commands."""
import hashlib
import hmac
from ipaddress import IPv4Address, IPv4Network
import json
import logging
import re
import secrets
import socket
import sys
import threading
import time

from gateway.navigation.gps import GpsError

LOG = logging.getLogger(__name__)
MAX_PACKET = 768
COMMON = {'version', 'type', 'deviceId', 'bootId', 'sessionId', 'sequence', 'uptimeMs'}
PAYLOAD = {'hello': set(), 'challenge': set(), 'gps': {'nmea'},
           'health': {'gpsConnected', 'gpsFix', 'wifiRssi'}}


class AuthenticationError(ValueError):
    def __init__(self, packet):
        super().__init__('GPS authentication failed')
        self.device = packet['deviceId']
        self.boot = packet['bootId']


def canonical(packet):
    kind = packet.get('type')
    if (kind not in PAYLOAD or set(packet) != COMMON | PAYLOAD[kind]
            or type(packet.get('version')) is not int or packet['version'] != 1):
        raise ValueError('GPS envelope fields/version')
    for name, pattern in (('deviceId', r'[A-Za-z0-9_-]{1,32}'), ('bootId', r'[0-9a-f]{32}'),
                          ('sessionId', r'' if kind == 'hello' else r'[0-9a-f]{32}')):
        if not isinstance(packet[name], str) or not re.fullmatch(pattern, packet[name]):
            raise ValueError('GPS envelope identity/session')
    for name, low, high in (('sequence', 1, 4294967295), ('uptimeMs', 0, 9007199254740991)):
        if type(packet[name]) is not int or not low <= packet[name] <= high:
            raise ValueError('GPS envelope sequence/uptime')
    payload = ''
    if kind == 'gps':
        payload = packet['nmea']
        if (not isinstance(payload, str) or not 9 <= len(payload) <= 128
                or any(not 32 <= ord(char) <= 126 for char in payload)):
            raise ValueError('GPS envelope NMEA')
    elif kind == 'health':
        if (type(packet['gpsConnected']) is not bool or type(packet['gpsFix']) is not bool
                or packet['gpsFix'] and not packet['gpsConnected']
                or type(packet['wifiRssi']) is not int or not -127 <= packet['wifiRssi'] <= 0):
            raise ValueError('GPS envelope health')
        payload = f"{int(packet['gpsConnected'])},{int(packet['gpsFix'])},{packet['wifiRssi']}"
    return '\n'.join(['GPSUDP1', kind, packet['deviceId'], packet['bootId'], packet['sessionId'],
                      str(packet['sequence']), str(packet['uptimeMs']), payload]).encode('ascii')


def encode_packet(packet, secret):
    signature = hmac.new(secret.encode('ascii'), canonical(packet), hashlib.sha256).hexdigest()
    data = json.dumps(dict(packet, signature=signature), separators=(',', ':'), allow_nan=False).encode('ascii')
    if len(data) > MAX_PACKET:
        raise ValueError('GPS datagram too large')
    return data


def _unique(pairs):
    result = {}
    for key, value in pairs:
        if key in result:
            raise ValueError('Duplicate GPS JSON key')
        result[key] = value
    return result


def decode_packet(data, secret):
    if not isinstance(data, bytes) or not 1 <= len(data) <= MAX_PACKET:
        raise ValueError('GPS datagram size')
    try:
        packet = json.loads(data.decode('ascii'), object_pairs_hook=_unique)
    except (UnicodeError, RecursionError) as exc:
        raise ValueError('GPS datagram encoding') from exc
    if not isinstance(packet, dict):
        raise ValueError('GPS datagram object required')
    signature = packet.pop('signature', None)
    message = canonical(packet)
    if not isinstance(signature, str) or not re.fullmatch(r'[0-9a-f]{64}', signature):
        raise AuthenticationError(packet)
    expected = hmac.new(secret.encode('ascii'), message, hashlib.sha256).hexdigest()
    if not hmac.compare_digest(signature, expected):
        raise AuthenticationError(packet)
    return packet


class GpsUdpProtocol:
    """One allowlisted device, one active session and one pending challenge."""
    def __init__(self, receiver, *, mono=time.monotonic, wall=time.time):
        self.receiver, self.cfg = receiver, receiver.cfg
        self.mono, self.wall = mono, wall
        self.network = IPv4Network(self.cfg.source_subnet)
        self.active = self.pending = None
        self._last_challenge = float('-inf')
        self._window, self._packets = mono(), 0
        self._logs = {}
        self._lock = threading.RLock()

    def _log(self, event, reason=''):
        now = self.mono()
        if now - self._logs.get(event, float('-inf')) >= 3:
            LOG.info('%s device=%s reason=%s', event, self.cfg.device_id, reason)
            self._logs[event] = now

    def _invalidate(self, reason):
        self.receiver.invalidate(reason)
        self._log('GPS_FIX_INVALID', reason)

    def _deadline(self):
        if self.active:
            self.receiver.link_deadline(min(self.active['lastPacketAt'], self.active['lastHealthAt'])
                                        + self.cfg.heartbeat_timeout_s)

    def _poll(self, now):
        if self.pending and now >= self.pending['expires']:
            self.pending = None
        if self.active and now >= min(self.active['lastPacketAt'], self.active['lastHealthAt']) + self.cfg.heartbeat_timeout_s:
            self.active = None
            self.receiver.link_deadline(now)
            self._invalidate('GPS device disconnected or heartbeat missing')
            self._log('GPS_DEVICE_DISCONNECTED')
        with self.receiver._condition:
            fix = self.receiver._fix
            if fix and (now-fix.received > self.cfg.max_age_s or self.wall()-fix.epoch > self.cfg.max_age_s):
                self._invalidate('GPS stale sample')
                self._log('GPS_STALE')

    def poll(self):
        with self._lock:
            self._poll(self.mono())

    def status(self):
        with self._lock:
            return dict(connected=self.active is not None, deviceId=self.cfg.device_id,
                        lastPacketAt=self.active['lastPacketAt'] if self.active else None,
                        wifiRssi=self.active.get('wifiRssi') if self.active else None)

    def receive(self, data, peer):
        with self._lock:
            now = self.mono()
            self._poll(now)
            try:
                address = IPv4Address(peer[0])
                if address not in self.network or address in (self.network.network_address, self.network.broadcast_address):
                    raise ValueError('source subnet')
                if now-self._window >= 1:
                    self._window, self._packets = now, 0
                self._packets += 1
                if self._packets > 100:
                    raise ValueError('datagram rate')
                packet = decode_packet(data, self.cfg.shared_secret)
                if packet['deviceId'] != self.cfg.device_id:
                    raise ValueError('device allowlist')
                if packet['type'] == 'hello':
                    if now-self._last_challenge < 1:
                        return None
                    self._last_challenge = now
                    challenge = dict(packet, type='challenge', sessionId=secrets.token_hex(16))
                    self.pending = dict(challenge, peer=peer, expires=now+3, anchor=now)
                    return encode_packet(challenge, self.cfg.shared_secret)
                if packet['type'] not in ('gps', 'health'):
                    raise ValueError('unexpected packet type')
                current, candidate = self.active, self.pending
                if candidate and packet['sessionId'] == candidate['sessionId']:
                    if (peer != candidate['peer'] or packet['bootId'] != candidate['bootId']
                            or packet['sequence'] <= candidate['sequence'] or packet['uptimeMs'] < candidate['uptimeMs']):
                        raise ValueError('challenge response')
                    same_boot = current and current['bootId'] == packet['bootId']
                    if same_boot and (packet['sequence'] <= current['sequence'] or packet['uptimeMs'] < current['lastUptime']):
                        raise ValueError('renewal replay')
                    if abs((packet['uptimeMs']-candidate['uptimeMs'])/1000-(now-candidate['anchor'])) > 3:
                        raise ValueError('challenge clock window')
                    if not same_boot:
                        self._invalidate('GPS new boot/session requires fresh fixes and calibration')
                    self.active = dict(candidate, sequence=packet['sequence']-1, lastUptime=candidate['uptimeMs'],
                                       lastPacketAt=now, lastHealthAt=current['lastHealthAt'] if same_boot else now)
                    self.pending = None
                    self._log('GPS_DEVICE_CONNECTED')
                current = self.active
                if (not current or peer != current['peer'] or packet['sessionId'] != current['sessionId']
                        or packet['bootId'] != current['bootId'] or packet['sequence'] <= current['sequence']
                        or packet['uptimeMs'] < current['lastUptime']):
                    raise ValueError('session replay/order')
                if abs((packet['uptimeMs']-current['uptimeMs'])/1000-(now-current['anchor'])) > 3:
                    raise ValueError('delayed uptime')
                current.update(sequence=packet['sequence'], lastPacketAt=now, lastUptime=packet['uptimeMs'])
                if packet['type'] == 'health':
                    current.update(lastHealthAt=now, wifiRssi=packet['wifiRssi'])
                    if not packet['gpsConnected'] or not packet['gpsFix']:
                        self._invalidate('GPS peripheral reports disconnected/no fix')
                else:
                    try:
                        self.receiver.feed(packet['nmea'].encode('ascii'), now_epoch=self.wall(), now_mono=now)
                        self.receiver.snapshot(now_epoch=self.wall(), now_mono=now)
                    except GpsError:
                        self._log('GPS_FIX_INVALID', 'NMEA quality/freshness rejected or pair incomplete')
                    else:
                        self._log('GPS_FIX_VALID')
                self._deadline()
            except AuthenticationError as exc:
                self._log('GPS_AUTH_FAILED')
                if (self.active and peer == self.active['peer'] and exc.device == self.cfg.device_id
                        and exc.boot == self.active['bootId']):
                    self._invalidate('GPS active peer authentication failed')
            except (ValueError, TypeError, KeyError):
                self._log('GPS_PACKET_REJECTED')
            return None


class UdpGpsTransport:
    def __init__(self, receiver):
        self.receiver, self.cfg = receiver, receiver.cfg
        self.protocol = GpsUdpProtocol(receiver)
        self.socket = None
        self._thread = None
        self._stop = threading.Event()

    @property
    def address(self):
        return self.socket.getsockname() if self.socket else None

    def start(self):
        if self.socket is not None:
            return
        sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
        try:
            if self.cfg.interface:
                if not sys.platform.startswith('linux'):
                    raise OSError('Interface-bound GPS UDP deployment requires Linux')
                sock.setsockopt(socket.SOL_SOCKET, socket.SO_BINDTODEVICE, self.cfg.interface.encode('ascii')+b'\0')
            sock.bind((self.cfg.bind_host, self.cfg.udp_port))
            sock.settimeout(.1)
        except BaseException:
            sock.close()
            raise
        self.socket = sock
        self._thread = threading.Thread(target=self._read, name='gps-udp', daemon=True)
        self._thread.start()
        LOG.info('GPS_UDP_STARTED device=%s address=%s port=%s interface=%s',
                 self.cfg.device_id, *self.address, self.cfg.interface or 'loopback-test')

    def _read(self):
        try:
            while not self._stop.is_set():
                try:
                    data, peer = self.socket.recvfrom(MAX_PACKET+1)
                except socket.timeout:
                    self.protocol.poll()
                    continue
                reply = self.protocol.receive(data, peer)
                if reply is not None:
                    try:
                        self.socket.sendto(reply, peer)
                    except OSError:
                        self.protocol._log('GPS_PACKET_REJECTED', 'challenge delivery failed')
        except OSError:
            if not self._stop.is_set():
                self.receiver.invalidate('GPS UDP socket unavailable')
                LOG.warning('GPS_DEVICE_DISCONNECTED device=%s', self.cfg.device_id)

    def close(self):
        self._stop.set()
        if self.socket is not None:
            self.socket.close()
        if self._thread:
            self._thread.join(timeout=2)
        self.socket = None
        self.receiver.invalidate('GPS UDP transport closed')
