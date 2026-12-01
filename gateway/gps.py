"""Bounded NMEA input and mission-frame navigation; all motion stays in SafetyController."""
from dataclasses import dataclass, asdict, field
from ipaddress import IPv4Address, IPv4Network
from collections import deque
from datetime import datetime, timezone
import json
import math
import os
import re
import select
from statistics import median
import threading
import time


class GpsError(RuntimeError):
    pass


@dataclass(frozen=True)
class GpsSettings:
    enabled: bool = False
    port: str = '/dev/serial0'
    baud: int = 9600
    source: str = 'GATEWAY'
    transport: str = 'serial'
    bind_host: str = '192.168.4.1'
    udp_port: int = 5005
    device_id: str = 'UAV-GPS-01'
    secret_env: str = 'GPS_SHARED_SECRET'
    shared_secret: str = field(default='', repr=False)
    interface: str = ''
    source_subnet: str = ''
    heartbeat_timeout_s: float = 7.
    max_age_s: float = 3.
    max_hdop: float = 4.
    max_radius_m: float = 20.
    sample_count: int = 3
    max_steps: int = 32
    min_satellites: int = 4
    preferred_satellites: int = 5
    min_fix_quality: int = 1
    require_3d_fix: bool = True
    preferred_hdop: float = 3.
    stable_seconds: float = 10.
    filter_window_size: int = 5
    max_speed_mps: float = 15.
    jump_base_m: float = 5.
    jump_speed_mps: float = 8.

    def __post_init__(self):
        if self.transport not in ('serial', 'udp'):
            raise ValueError('Invalid GPS transport')
        if self.transport == 'udp':
            address = IPv4Address(self.bind_host)
            if (self.source != 'UAV_LINK' or not address.is_private or address.is_unspecified
                    or address.is_multicast or address.is_link_local
                    or type(self.udp_port) is not int or not 0 <= self.udp_port <= 65535
                    or self.udp_port in (80, 8889, 8890, 11111)
                    or self.udp_port == 0 and not address.is_loopback
                    or not re.fullmatch(r'[A-Za-z0-9_-]{1,32}', self.device_id)
                    or not re.fullmatch(r'[A-Z][A-Z0-9_]*', self.secret_env)
                    or type(self.heartbeat_timeout_s) not in (int, float)
                    or not 3 < self.heartbeat_timeout_s <= 15):
                raise ValueError('Invalid GPS UDP address/device/timeout configuration')
            if self.enabled:
                if (not isinstance(self.shared_secret, str) or not 32 <= len(self.shared_secret) <= 128
                        or any(not 33 <= ord(c) <= 126 for c in self.shared_secret)):
                    raise ValueError('GPS UDP needs a separate shared secret of 32..128 ASCII characters')
                network = IPv4Network(self.source_subnet)
                if (address not in network or address in (network.network_address, network.broadcast_address)
                        or not address.is_loopback and not re.fullmatch(r'[A-Za-z0-9_.-]{1,15}', self.interface)):
                    raise ValueError('GPS UDP needs the configured sensor interface/subnet')
        if (type(self.enabled) is not bool
                or self.transport == 'serial' and (not isinstance(self.port, str) or not self.port.startswith('/dev/')
                    or type(self.baud) is not int or self.baud not in (4800, 9600, 19200, 38400, 57600, 115200))
                or self.source not in ('GATEWAY', 'UAV', 'UAV_LINK')
                or type(self.sample_count) is not int or not 3 <= self.sample_count <= 10
                or type(self.max_steps) is not int or not 1 <= self.max_steps <= 128
                or type(self.require_3d_fix) is not bool
                or type(self.min_satellites) is not int or not 4 <= self.min_satellites <= 64
                or type(self.preferred_satellites) is not int or not self.min_satellites <= self.preferred_satellites <= 64
                or type(self.min_fix_quality) is not int or not 1 <= self.min_fix_quality <= 5
                or type(self.filter_window_size) is not int or not 1 <= self.filter_window_size <= 21
                or self.filter_window_size % 2 != 1):
            raise ValueError('Invalid GPS UART/source/sample/step configuration')
        for value, low, high in ((self.max_age_s, .2, 3), (self.max_hdop, .5, 10), (self.max_radius_m, 5, 100),
                                 (self.preferred_hdop, .5, 10), (self.stable_seconds, 0, 120),
                                 (self.max_speed_mps, .1, 30), (self.jump_base_m, 0, 20),
                                 (self.jump_speed_mps, .1, 30)):
            if type(value) not in (int, float) or not math.isfinite(value) or not low <= value <= high:
                raise ValueError('Invalid GPS quality/range configuration')


@dataclass(frozen=True)
class Fix:
    latitude: float
    longitude: float
    epoch: float
    received: float
    hdop: float
    cog_deg: float | None
    speed_mps: float
    fix_quality: int = 0
    fix_type: int = 0
    pdop: float | None = None
    vdop: float | None = None
    satellites_used: int = 0
    satellites_visible: int | None = None
    satellites_with_signal: int | None = None
    stable_seconds: float = 0.
    preferred_quality: bool = False
    raw_latitude: float | None = None
    raw_longitude: float | None = None


def haversine_distance(lat, lon, lat0, lon0):
    a = math.sin(math.radians(lat-lat0)/2)**2 + math.cos(math.radians(lat))*math.cos(math.radians(lat0))*math.sin(math.radians(lon-lon0)/2)**2
    return 2*6371000*math.asin(math.sqrt(min(1., max(0., a))))


def geographic_position(x, y, lat0, lon0, heading_deg):
    if abs(lat0) > 85:
        raise GpsError('Unsupported GPS origin')
    angle = math.radians(heading_deg)
    north, east = x*math.cos(angle)-y*math.sin(angle), x*math.sin(angle)+y*math.cos(angle)
    return lat0+math.degrees(north/6371000), lon0+math.degrees(east/(6371000*math.cos(math.radians(lat0))))


def local_position(lat, lon, lat0, lon0, heading_deg):
    if abs(lat0) > 85 or abs(lon-lon0) > 180:
        raise GpsError('Unsupported GPS origin/longitude wrap')
    north = math.radians(lat-lat0)*6371000
    east = math.radians(lon-lon0)*6371000*math.cos(math.radians(lat0))
    angle = math.radians(heading_deg)
    return north*math.cos(angle)+east*math.sin(angle), east*math.cos(angle)-north*math.sin(angle)


def body_vector(x, y, clockwise_delta):
    angle = math.radians(clockwise_delta)
    return x*math.cos(angle)+y*math.sin(angle), -x*math.sin(angle)+y*math.cos(angle)


def _number(raw):
    value = float(raw)
    if not math.isfinite(value):
        raise ValueError('Non-finite number')
    return value


def _coordinate(raw, side, latitude):
    width, limit, directions = (2, 90, ('N', 'S')) if latitude else (3, 180, ('E', 'W'))
    if side not in directions or not re.fullmatch(rf'[0-9]{{{width+2}}}(?:\.[0-9]+)?', raw):
        raise ValueError('Coordinate format')
    degrees, minutes = int(raw[:width]), _number(raw[width:])
    if not 0 <= minutes < 60 or degrees > limit or (degrees == limit and minutes != 0):
        raise ValueError('Coordinate range')
    return (degrees+minutes/60)*(1 if side == directions[0] else -1)


class NmeaReceiver:
    def __init__(self, cfg):
        self.cfg = cfg
        self._condition = threading.Condition()
        self._parts, self._fix, self._fault = {}, None, None
        self._gsa, self._gsv_parts, self._gsv = None, {}, {}
        self._raw_fix, self._stable_start = None, None
        self._samples = deque(maxlen=cfg.filter_window_size)
        self.fault_count = 0
        self._stop, self._thread, self._fd = threading.Event(), None, None
        self._transport = None
        self._link_deadline = None

    def invalidate(self, reason):
        """Transport discontinuity cannot leave an old paired fix usable."""
        with self._condition:
            self.fault_count += 1
            self._parts.clear()
            self._gsa = self._fix = self._raw_fix = None
            self._gsv.clear()
            self._gsv_parts.clear()
            self._reset_stability()
            self._fault = reason
            self._condition.notify_all()

    def link_deadline(self, deadline):
        with self._condition:
            self._link_deadline = deadline

    def feed(self, line, *, now_epoch=None, now_mono=None):
        wall = time.time() if now_epoch is None else now_epoch
        mono = time.monotonic() if now_mono is None else now_mono
        with self._condition:
            try:
                if not isinstance(line, bytes) or not 9 <= len(line) <= 128:
                    raise GpsError('GPS sentence length')
                raw, checksum = line.strip().decode('ascii').split('*')
                if not raw.startswith('$') or len(checksum) != 2:
                    raise GpsError('GPS checksum framing')
                actual = 0
                for char in raw[1:]:
                    actual ^= ord(char)
                if actual != int(checksum, 16):
                    raise GpsError('GPS checksum mismatch')
                fields = raw[1:].split(',')
                if fields[0][:2] not in ('GP', 'GN') or fields[0][2:] not in ('GGA', 'RMC', 'GSA', 'GSV'):
                    return
                kind = fields[0][-3:]
                if kind == 'GSA':
                    fix_type = int(fields[2])
                    if fix_type not in (2, 3) or self.cfg.require_3d_fix and fix_type != 3:
                        raise GpsError('GPS GSA requires 3D fix')
                    pdop, hdop, vdop = (_number(fields[i]) for i in (15, 16, 17))
                    if min(pdop, hdop, vdop) <= 0 or hdop > self.cfg.max_hdop:
                        raise GpsError('GPS GSA HDOP rejected')
                    if self._gsa is not None and not 0 <= mono-self._gsa[0] <= self.cfg.max_age_s:
                        self._reset_stability()
                    self._gsa = (mono, fix_type, pdop, hdop, vdop)
                    return
                if kind == 'GSV':
                    self._read_gsv(fields, mono)
                    return
                if kind == 'GGA':
                    quality, satellites = int(fields[6]), int(fields[7])
                    if (quality not in (1, 2, 3, 4, 5) or quality < self.cfg.min_fix_quality
                            or not self.cfg.min_satellites <= satellites <= 99
                            or not 0 < _number(fields[8]) <= self.cfg.max_hdop):
                        raise GpsError('GPS fix/HDOP rejected')
                    lat, lon = _coordinate(fields[2], fields[3], True), _coordinate(fields[4], fields[5], False)
                else:
                    if fields[2] != 'A' or (len(fields) > 12 and fields[12] in ('N', 'E', 'S')):
                        raise GpsError('GPS RMC fix invalid')
                    lat, lon = _coordinate(fields[3], fields[4], True), _coordinate(fields[5], fields[6], False)
                self._parts[kind] = (fields, lat, lon, mono)
                if len(self._parts) != 2:
                    return
                gga, rmc = self._parts['GGA'], self._parts['RMC']
                if _number(gga[0][1]) != _number(rmc[0][1]):
                    return
                clock = rmc[0][1]
                if not re.fullmatch(r'[0-9]{6}(?:\.[0-9]+)?', clock):
                    raise GpsError('GPS invalid UTC time')
                date = datetime.strptime(rmc[0][9]+clock[:6], '%d%m%y%H%M%S').replace(tzinfo=timezone.utc)
                epoch = date.timestamp()+(_number('0'+clock[6:]) if len(clock) > 6 else 0)
                if not 0 <= wall-epoch <= self.cfg.max_age_s:
                    raise GpsError('GPS stale/future timestamp')
                if haversine_distance(gga[1], gga[2], rmc[1], rmc[2]) > 2.5:
                    raise GpsError('GPS GGA/RMC disagree')
                speed = _number(rmc[0][7])*.514444
                cog = _number(rmc[0][8]) if rmc[0][8] else None
                if not 0 <= speed <= self.cfg.max_speed_mps or cog is not None and not 0 <= cog < 360:
                    raise GpsError('GPS speed/course invalid')
                received = min(gga[3], rmc[3])
                if not 0 <= mono-received <= self.cfg.max_age_s:
                    raise GpsError('GPS stale sentence pair')
                if self._raw_fix:
                    elapsed = epoch-self._raw_fix[2]
                    if elapsed <= 0:
                        return  # Replayed UTC cannot renew freshness or clear a fault.
                    distance = haversine_distance(rmc[1], rmc[2], *self._raw_fix[:2])
                    if distance > self.cfg.jump_base_m+self.cfg.jump_speed_mps*elapsed:
                        raise GpsError('GPS coordinate jump')
                    if not 0 < received-self._raw_fix[3] <= self.cfg.max_age_s or elapsed > self.cfg.max_age_s:
                        self._reset_stability()
                gsa = self._fresh_gsa(mono)
                if self._stable_start is None:
                    self._stable_start = (epoch, received)
                stable = min(epoch-self._stable_start[0], received-self._stable_start[1])
                if speed >= .8:
                    self._samples.clear()
                self._samples.append((rmc[1], rmc[2]))
                # A median suppresses hover jitter; RMC ground speed avoids lag in motion.
                lat, lon = (rmc[1], rmc[2]) if speed >= .8 else tuple(median(p[i] for p in self._samples) for i in (0, 1))
                visible, signal = self._satellite_diagnostics(mono)
                hdop, satellites = _number(gga[0][8]), int(gga[0][7])
                fix = Fix(lat, lon, epoch, received, hdop, cog, speed,
                          fix_quality=int(gga[0][6]), fix_type=gsa[1] if gsa else 0,
                          pdop=gsa[2] if gsa else None, vdop=gsa[4] if gsa else None,
                          satellites_used=satellites, satellites_visible=visible, satellites_with_signal=signal,
                          stable_seconds=stable,
                          preferred_quality=satellites >= self.cfg.preferred_satellites and hdop <= self.cfg.preferred_hdop,
                          raw_latitude=rmc[1], raw_longitude=rmc[2])
                self._raw_fix = (rmc[1], rmc[2], epoch, received)
                self._fix, self._fault = fix, None
            except (ValueError, IndexError, UnicodeError, GpsError) as error:
                self.fault_count += 1
                self._parts.clear()
                self._gsa = None
                self._reset_stability()
                self._fault = str(error) if isinstance(error, GpsError) else 'GPS malformed sentence'
                raise GpsError(self._fault) from error
            finally:
                self._condition.notify_all()

    def _reset_stability(self):
        self._stable_start = None
        self._samples.clear()

    def _fresh_gsa(self, mono):
        if self._gsa is None or not 0 <= mono-self._gsa[0] <= self.cfg.max_age_s:
            if self.cfg.require_3d_fix:
                raise GpsError('GPS GSA missing/stale')
            return None
        return self._gsa

    def _read_gsv(self, fields, mono):
        total, number, visible = map(int, fields[1:4])
        if not 1 <= number <= total <= 9 or not 0 <= visible <= 99:
            raise GpsError('GPS GSV range invalid')
        entries = fields[4:]
        signal_id = entries[-1] if len(entries) % 4 == 1 else ''
        if len(entries) % 4 == 1:
            entries = entries[:-1]
        if signal_id and (not signal_id.isdigit() or not 0 <= int(signal_id) <= 15):
            raise GpsError('GPS GSV signal identifier invalid')
        if len(entries) % 4:
            raise GpsError('GPS GSV fields invalid')
        key = (fields[0][:2], int(signal_id) if signal_id else None)
        if number == 1:
            self._gsv_parts[key] = (mono, total, visible, {})
        part = self._gsv_parts.get(key)
        if part is None or part[1:3] != (total, visible) or not 0 <= mono-part[0] <= self.cfg.max_age_s:
            return
        satellites = {}
        for index in range(0, len(entries), 4):
            prn, elevation, azimuth, snr = entries[index:index+4]
            if not prn:
                continue
            value = _number(snr) if snr else 0
            if not 0 <= value <= 99:
                raise GpsError('GPS GSV signal invalid')
            satellites[int(prn)] = value > 0
        part[3][number] = satellites
        if len(part[3]) == total:
            merged = {}
            for group in part[3].values():
                merged.update(group)
            self._gsv[key] = (mono, visible, merged)

    def _satellite_diagnostics(self, mono):
        fresh = [(key, value) for key, value in self._gsv.items() if 0 <= mono-value[0] <= self.cfg.max_age_s]
        if not fresh:
            return None, None
        # GN already combines constellations; avoid counting GP again.
        talker = 'GN' if any(key[0] == 'GN' for key, _ in fresh) else 'GP'
        selected = [value for key, value in fresh if key[0] == talker]
        with_signal = {prn for value in selected for prn, signal in value[2].items() if signal}
        return max(value[1] for value in selected), len(with_signal)

    def snapshot(self, *, require_stable=False, now_epoch=None, now_mono=None):
        with self._condition:
            fix = self._fix
            wall = time.time() if now_epoch is None else now_epoch
            mono = time.monotonic() if now_mono is None else now_mono
            if self._link_deadline is not None and mono >= self._link_deadline:
                if fix is not None:
                    self.invalidate('GPS UDP link/heartbeat expired')
                raise GpsError('GPS UDP link/heartbeat expired')
            if self._fault or fix is None:
                raise GpsError(self._fault or 'GPS has no paired fix')
            if not 0 <= wall-fix.epoch <= self.cfg.max_age_s or not 0 <= mono-fix.received <= self.cfg.max_age_s:
                self._reset_stability()
                raise GpsError('GPS stale sample')
            try:
                self._fresh_gsa(mono)
            except GpsError:
                self._reset_stability()
                raise
            if require_stable and (self._stable_start is None or fix.stable_seconds < self.cfg.stable_seconds):
                raise GpsError('GPS stream stabilizing')
            return fix

    def wait_ready(self, timeout=None):
        deadline = time.monotonic()+(self.cfg.stable_seconds+self.cfg.max_age_s if timeout is None else timeout)
        with self._condition:
            while True:
                try:
                    return self.snapshot(require_stable=True)
                except GpsError:
                    pass  # Ground calibration may wait for a new stream to stabilize; flight uses snapshot/next_fix.
                remaining = deadline-time.monotonic()
                if remaining <= 0:
                    raise GpsError('GPS stable fix timeout')
                self._condition.wait(min(.1, remaining))

    def next_fix(self, after, timeout=None, *, measured_after=0):
        deadline = time.monotonic()+(self.cfg.max_age_s if timeout is None else timeout)
        with self._condition:
            while True:
                if self._fault:
                    raise GpsError(self._fault)
                if self._fix and self._fix.received > after and self._fix.epoch > measured_after:
                    return self.snapshot()
                remaining = deadline-time.monotonic()
                if remaining <= 0:
                    raise GpsError('GPS fresh sample timeout')
                self._condition.wait(min(.1, remaining))

    def start(self):
        if self._thread is not None or self._transport is not None:
            return
        if not self.cfg.enabled:
            raise GpsError('GPS disabled')
        if self.cfg.transport == 'udp':
            from .gps_udp import UdpGpsTransport
            transport = UdpGpsTransport(self)
            transport.start()
            self._transport = transport
            return
        self._stop.clear()
        # Linux UART is optional; importing this module on Windows stays simulation-safe.
        try:
            import termios
        except ImportError as exc:
            raise GpsError('Physical UART requires Linux; use simulate on this host') from exc
        fd = os.open(self.cfg.port, os.O_RDWR | os.O_NOCTTY | os.O_NONBLOCK)
        try:
            attrs = termios.tcgetattr(fd)
            attrs[0] = attrs[1] = attrs[3] = 0
            attrs[2] = termios.CLOCAL | termios.CREAD | termios.CS8
            attrs[4] = attrs[5] = getattr(termios, 'B'+str(self.cfg.baud))
            attrs[6][termios.VMIN] = 0
            attrs[6][termios.VTIME] = 0
            termios.tcsetattr(fd, termios.TCSANOW, attrs)
            termios.tcflush(fd, termios.TCIFLUSH)
        except BaseException:
            os.close(fd)
            raise
        self._fd = fd
        self._thread = threading.Thread(target=self._read, daemon=True, name='gps-uart')
        self._thread.start()

    def _read(self):
        buffer = b''
        try:
            while not self._stop.is_set():
                if not select.select([self._fd], [], [], .1)[0]:
                    continue
                chunk = os.read(self._fd, 1024)
                if not chunk:
                    raise OSError('UART disconnected')
                buffer += chunk
                while b'\n' in buffer:
                    line, buffer = buffer.split(b'\n', 1)
                    try:
                        self.feed(line)
                    except GpsError:
                        pass  # Invalid input is visible to navigation through the fault flag.
                if len(buffer) > 128:
                    buffer = b''
                    raise OSError('UART sentence overflow')
        except OSError:
            with self._condition:
                self._fault = 'GPS UART unavailable'
                self._condition.notify_all()

    def close(self):
        if self._transport is not None:
            self._transport.close()
            self._transport = None
        self._stop.set()
        if self._thread:
            self._thread.join(timeout=2)
            self._thread = None
        if self._fd is not None:
            os.close(self._fd)
            self._fd = None


class GpsNavigator:
    def __init__(self, receiver, safety, store, *, approach_radius_m=15):
        self.receiver, self.safety, self.store = receiver, safety, store
        if type(approach_radius_m) not in (int, float) or not math.isfinite(approach_radius_m) or approach_radius_m <= 0:
            raise ValueError('Approach radius must be finite and positive')
        self.approach_radius_m = approach_radius_m
        self.calibration = None
        self.steps = 0

    def calibrate(self, plan, heading_deg, yaw_sign, measured_error_m):
        cfg = self.receiver.cfg
        self.calibration = None
        if not cfg.enabled or cfg.source not in ('UAV', 'UAV_LINK'):
            raise GpsError('Aircraft correction requires an enabled UAV GPS source, not gateway GPS')
        if (type(heading_deg) not in (float, int) or not math.isfinite(heading_deg) or not 0 <= heading_deg < 360
                or type(yaw_sign) is not int or yaw_sign not in (-1, 1)
                or type(measured_error_m) not in (float, int) or not math.isfinite(measured_error_m)
                or not 2.5 <= measured_error_m < cfg.max_radius_m/2):
            raise GpsError('True heading, verified yaw sign and measured GPS error >=2.5m are required')
        with self.receiver._condition:
            self.receiver.wait_ready()
            fault_count = self.receiver.fault_count
        self.safety.prepare()
        self.safety.preflight()
        after, measured_after, fixes = time.monotonic(), time.time(), []
        for _ in range(cfg.sample_count):
            fix = self.receiver.next_fix(after, measured_after=measured_after)
            fixes.append(fix)
            after = fix.received
        lat = sum(f.latitude for f in fixes)/len(fixes)
        lon = sum(f.longitude for f in fixes)/len(fixes)
        spread = max(math.hypot(*local_position(f.latitude, f.longitude, lat, lon, heading_deg)) for f in fixes)
        if spread > measured_error_m:
            raise GpsError('GPS calibration samples exceed measured error')
        error = measured_error_m+spread
        if error >= cfg.max_radius_m/2:
            raise GpsError('GPS uncertainty leaves insufficient flight range')
        if any(math.hypot(w['localX'], w['localY'])+error+1 > cfg.max_radius_m for w in plan['waypoints']):
            raise GpsError('GPS plan exceeds configured flight range including uncertainty')
        yaw = self.safety.yaw_after(after)
        with self.receiver._condition:
            self.receiver.snapshot(require_stable=True)
            if self.receiver.fault_count != fault_count:
                raise GpsError('GPS session/fix changed during calibration')
            self.calibration = dict(missionId=plan['id'], planRevision=plan['planRevision'],
                                    latitude=lat, longitude=lon, headingDeg=heading_deg,
                                    yaw0=yaw, yawSign=yaw_sign, errorM=error,
                                    source=cfg.source, calibratedAt=time.time(), faultCount=fault_count)
        self._journal('GPS_CALIBRATED', self.calibration)

    def _journal(self, state, details):
        self.store.execute('INSERT INTO recovery_journal(mission_id,state,details,created_at) VALUES(?,?,?,?)',
                           (self.calibration['missionId'], state, json.dumps(details, allow_nan=False),
                            datetime.now(timezone.utc).isoformat()))

    def preflight(self, plan):
        cal = self.calibration
        if (cal is None or (cal['missionId'], cal['planRevision']) != (plan['id'], plan['planRevision'])
                or not 0 <= time.time()-cal['calibratedAt'] <= 120):
            raise GpsError('Missing, expired or different-revision GPS calibration')
        fix = self.guard()
        if math.hypot(*self.position(fix)) > cal['errorM']:
            raise GpsError('Aircraft moved from calibrated departure origin')
        self.safety.yaw_after(0)

    def position(self, fix):
        cal = self.calibration
        return local_position(fix.latitude, fix.longitude, cal['latitude'], cal['longitude'], cal['headingDeg'])

    def guard(self):
        fix = self.receiver.snapshot()
        if self.receiver.fault_count != self.calibration['faultCount']:
            raise GpsError('GPS fault since calibration')
        raw = local_position(fix.raw_latitude if fix.raw_latitude is not None else fix.latitude,
                             fix.raw_longitude if fix.raw_longitude is not None else fix.longitude,
                             self.calibration['latitude'], self.calibration['longitude'], self.calibration['headingDeg'])
        if max(math.hypot(*self.position(fix)), math.hypot(*raw))+self.calibration['errorM'] >= self.receiver.cfg.max_radius_m:
            raise GpsError('GPS flight range exceeded')
        return fix

    def goto(self, owner, target, plan, *, connected=None):
        cal, cfg = self.calibration, self.receiver.cfg
        if cal is None:
            raise GpsError('GPS calibration missing')
        deadline = min(time.monotonic()+60, time.monotonic()+
                       datetime.fromisoformat(plan['scheduledEndAt'].replace('Z', '+00:00')).timestamp()-time.time())
        after, measured_after = time.monotonic(), time.time()
        target_lat, target_lon = geographic_position(*target, cal['latitude'], cal['longitude'], cal['headingDeg'])
        radius = self.approach_radius_m if connected is not None else cal['errorM']
        while time.monotonic() < deadline:
            fix = self.guard()
            self.safety.hold(owner, 0)
            distance = haversine_distance(fix.latitude, fix.longitude, target_lat, target_lon)
            self._journal('GPS_APPROACH', dict(distanceM=distance, radiusM=radius, fix=asdict(fix)))
            if connected is not None and connected(deadline):
                self.guard()
                self.safety.hold(owner, 0)
                self._journal('GATEWAY_CONNECTED', dict(target=target, distanceM=distance))
                return 'CONNECTED'
            # Arrival is a place to wait for the link, never a collection result.
            if connected is not None and distance <= radius:
                self._journal('APPROACHING_GATEWAY', dict(target=target, distanceM=distance, radiusM=radius))
                return 'IN_RADIUS'
            observations = []
            for _ in range(cfg.sample_count):
                fix = self.receiver.next_fix(after, min(cfg.max_age_s, max(0, deadline-time.monotonic())),
                                             measured_after=measured_after)
                x, y = self.position(fix)
                if math.hypot(x, y)+cal['errorM'] >= cfg.max_radius_m:
                    raise GpsError('GPS flight range exceeded')
                observations.append((target[0]-x, target[1]-y))
                after = fix.received
            self.guard()
            yaw = self.safety.yaw_after(after)
            self.safety.hold(owner, 0)  # A watchdog landing cannot be mistaken for waypoint arrival.
            if time.monotonic() >= deadline:
                break
            lengths = [math.hypot(*v) for v in observations]
            if all(length <= radius for length in lengths):
                self._journal('GPS_ARRIVED_WITHIN_ERROR', dict(target=target, fix=asdict(fix), errorM=cal['errorM']))
                return 'IN_RADIUS'
            dx, dy = (sum(v[i] for v in observations)/len(observations) for i in (0, 1))
            if not all(length > radius for length in lengths) or any(a*dx+b*dy <= 0 for a, b in observations):
                continue  # No command from inconsistent/noisy samples.
            delta = cal['yawSign']*((yaw-cal['yaw0']+180)%360-180)
            forward, right = body_vector(dx, dy, delta)
            axis, value = ('forward', forward) if abs(forward) >= abs(right) else ('right', right)
            cm = min(100, int(abs(value)*100), max(20, int((min(lengths)-radius)*100)))
            if cm < 20 or self.steps >= min(cfg.max_steps, 128-2*len(plan['waypoints'])-1):
                raise GpsError('GPS correction step/command budget exhausted')
            if math.hypot(x, y)+cm/100+cal['errorM'] >= cfg.max_radius_m:
                raise GpsError('GPS correction would exceed flight range')
            direction = axis if value >= 0 else {'forward': 'back', 'right': 'left'}[axis]
            self.steps += 1
            self._journal('GPS_MOVE_INTENT', dict(direction=direction, cm=cm, yaw=yaw, fix=asdict(fix), target=target))
            self.safety.move(owner, direction, cm)
            after, measured_after = time.monotonic(), time.time()
        raise GpsError('GPS convergence/schedule timeout')
