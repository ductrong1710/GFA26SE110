"""Loopback-only ESP32 transmitter using the production wire codec."""
from ipaddress import IPv4Address
import secrets
import socket
import time

from gateway.navigation.gps_udp import decode_packet, encode_packet


class MockGpsTransmitter:
    def __init__(self, receiver):
        if not IPv4Address(receiver.cfg.bind_host).is_loopback:
            raise ValueError('Mock GPS must use loopback')
        receiver.start()
        self.cfg = receiver.cfg
        self.destination = receiver._transport.address
        self.socket = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
        self.socket.bind(('127.0.0.1', 0))
        self.socket.settimeout(.5)
        self.boot, self.session, self.sequence = secrets.token_hex(16), '', 0
        self.started = time.monotonic()
        self.health_enabled = True
        self.last_health = self.last_hello = float('-inf')
        self.handshake()

    def _packet(self, kind, **payload):
        self.sequence += 1
        return dict(version=1, type=kind, deviceId=self.cfg.device_id, bootId=self.boot,
                    sessionId='' if kind == 'hello' else self.session, sequence=self.sequence,
                    uptimeMs=round((time.monotonic()-self.started)*1000), **payload)

    def handshake(self):
        hello = self._packet('hello')
        self.socket.sendto(encode_packet(hello, self.cfg.shared_secret), self.destination)
        data, peer = self.socket.recvfrom(769)
        challenge = decode_packet(data, self.cfg.shared_secret)
        if (peer != self.destination or challenge['type'] != 'challenge'
                or any(challenge[k] != hello[k] for k in ('bootId', 'deviceId', 'sequence', 'uptimeMs'))):
            raise ValueError('Mock challenge mismatch')
        self.session = challenge['sessionId']
        self.last_hello = time.monotonic()
        self.health()

    def health(self, *, connected=True, fix=True):
        packet = self._packet('health', gpsConnected=connected, gpsFix=fix, wifiRssi=-62)
        self.socket.sendto(encode_packet(packet, self.cfg.shared_secret), self.destination)
        self.last_health = time.monotonic()

    def feed(self, line):
        if time.monotonic()-self.last_hello >= 30:
            self.handshake()
        if self.health_enabled and time.monotonic()-self.last_health >= 3:
            self.health()
        packet = self._packet('gps', nmea=line.decode('ascii').strip())
        self.socket.sendto(encode_packet(packet, self.cfg.shared_secret), self.destination)

    def close(self):
        self.socket.close()

    def __enter__(self):
        return self

    def __exit__(self, *_):
        self.close()
