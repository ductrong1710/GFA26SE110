"""Bounded NMEA input and mission-frame navigation; all motion stays in SafetyController."""
from dataclasses import dataclass, asdict
from datetime import datetime, timezone
import json
import math
import os
import re
import select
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
    max_age_s: float = 2.5
    max_hdop: float = 2.5
    max_radius_m: float = 20.
    sample_count: int = 3
    max_steps: int = 32

    def __post_init__(self):
        if (type(self.enabled) is not bool or not isinstance(self.port, str) or not self.port.startswith('/dev/')
                or type(self.baud) is not int or self.baud not in (4800, 9600, 19200, 38400, 57600, 115200)
                or self.source not in ('GATEWAY', 'UAV', 'UAV_LINK')
                or type(self.sample_count) is not int or not 3 <= self.sample_count <= 10
                or type(self.max_steps) is not int or not 1 <= self.max_steps <= 128):
            raise ValueError('Invalid GPS UART/source/sample/step configuration')
        for value, low, high in ((self.max_age_s, .2, 3), (self.max_hdop, .5, 3), (self.max_radius_m, 5, 100)):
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
        self.fault_count = 0
        self._stop, self._thread, self._fd = threading.Event(), None, None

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
                if fields[0] not in ('GPGGA', 'GNGGA', 'GPRMC', 'GNRMC'):
                    return
                kind = fields[0][-3:]
                if kind == 'GGA':
                    if fields[6] not in ('1', '2') or int(fields[7]) < 4 or not 0 < _number(fields[8]) <= self.cfg.max_hdop:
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
                if math.hypot(*local_position(gga[1], gga[2], rmc[1], rmc[2], 0)) > 2.5:
                    raise GpsError('GPS GGA/RMC disagree')
                speed = _number(rmc[0][7])*.514444
                cog = _number(rmc[0][8]) if rmc[0][8] else None
                if not 0 <= speed <= 15 or cog is not None and not 0 <= cog < 360:
                    raise GpsError('GPS speed/course invalid')
                fix = Fix(rmc[1], rmc[2], epoch, min(gga[3], rmc[3]), _number(gga[0][8]), cog, speed)
                if self._fix:
                    elapsed = epoch-self._fix.epoch
                    if elapsed <= 0:
                        return  # Duplicate sentences cannot renew freshness.
                    distance = math.hypot(*local_position(fix.latitude, fix.longitude, self._fix.latitude, self._fix.longitude, 0))
                    if distance > 5+8*elapsed:
                        raise GpsError('GPS coordinate jump')
                self._fix, self._fault = fix, None
            except (ValueError, IndexError, UnicodeError, GpsError) as error:
                self.fault_count += 1
                self._parts.clear()
                self._fault = str(error) if isinstance(error, GpsError) else 'GPS malformed sentence'
                raise GpsError(self._fault) from error
            finally:
                self._condition.notify_all()

    def snapshot(self, *, now_epoch=None, now_mono=None):
        with self._condition:
            fix = self._fix
            wall = time.time() if now_epoch is None else now_epoch
            mono = time.monotonic() if now_mono is None else now_mono
            if self._fault or fix is None:
                raise GpsError(self._fault or 'GPS has no paired fix')
            if not 0 <= wall-fix.epoch <= self.cfg.max_age_s or not 0 <= mono-fix.received <= self.cfg.max_age_s:
                raise GpsError('GPS stale sample')
            return fix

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
        if self._thread is not None:
            return
        if not self.cfg.enabled:
            raise GpsError('GPS disabled')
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
        self._stop.set()
        if self._thread:
            self._thread.join(timeout=2)
        if self._fd is not None:
            os.close(self._fd)
            self._fd = None


class GpsNavigator:
    def __init__(self, receiver, safety, store):
        self.receiver, self.safety, self.store = receiver, safety, store
        self.calibration = None
        self.steps = 0

    def calibrate(self, plan, heading_deg, yaw_sign, measured_error_m):
        cfg = self.receiver.cfg
        if not cfg.enabled or cfg.source not in ('UAV', 'UAV_LINK'):
            raise GpsError('Aircraft correction requires an enabled UAV GPS source, not gateway GPS')
        if (type(heading_deg) not in (float, int) or not math.isfinite(heading_deg) or not 0 <= heading_deg < 360
                or type(yaw_sign) is not int or yaw_sign not in (-1, 1)
                or type(measured_error_m) not in (float, int) or not math.isfinite(measured_error_m)
                or not 2.5 <= measured_error_m < cfg.max_radius_m/2):
            raise GpsError('True heading, verified yaw sign and measured GPS error >=2.5m are required')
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
        self.calibration = dict(missionId=plan['id'], planRevision=plan['planRevision'],
                                latitude=lat, longitude=lon, headingDeg=heading_deg,
                                yaw0=self.safety.yaw_after(after), yawSign=yaw_sign, errorM=error,
                                source=cfg.source, calibratedAt=time.time(), faultCount=self.receiver.fault_count)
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
        if math.hypot(*self.position(fix))+self.calibration['errorM'] >= self.receiver.cfg.max_radius_m:
            raise GpsError('GPS flight range exceeded')
        return fix

    def goto(self, owner, target, plan):
        cal, cfg = self.calibration, self.receiver.cfg
        if cal is None:
            raise GpsError('GPS calibration missing')
        deadline = min(time.monotonic()+60, time.monotonic()+
                       datetime.fromisoformat(plan['scheduledEndAt'].replace('Z', '+00:00')).timestamp()-time.time())
        after, measured_after = time.monotonic(), time.time()
        while time.monotonic() < deadline:
            observations = []
            for _ in range(cfg.sample_count):
                fix = self.receiver.next_fix(after, min(cfg.max_age_s, max(0, deadline-time.monotonic())),
                                             measured_after=measured_after)
                x, y = self.position(fix)
                if math.hypot(x, y)+cal['errorM'] >= cfg.max_radius_m:
                    raise GpsError('GPS flight range exceeded')
                observations.append((target[0]-x, target[1]-y))
                after = fix.received
            yaw = self.safety.yaw_after(after)
            self.safety.hold(owner, 0)  # A watchdog landing cannot be mistaken for waypoint arrival.
            if time.monotonic() >= deadline:
                break
            lengths = [math.hypot(*v) for v in observations]
            if all(length <= cal['errorM'] for length in lengths):
                self._journal('GPS_ARRIVED_WITHIN_ERROR', dict(target=target, fix=asdict(fix), errorM=cal['errorM']))
                return
            dx, dy = (sum(v[i] for v in observations)/len(observations) for i in (0, 1))
            if not all(length > cal['errorM'] for length in lengths) or any(a*dx+b*dy <= 0 for a, b in observations):
                continue  # No command from inconsistent/noisy samples.
            delta = cal['yawSign']*((yaw-cal['yaw0']+180)%360-180)
            forward, right = body_vector(dx, dy, delta)
            axis, value = ('forward', forward) if abs(forward) >= abs(right) else ('right', right)
            cm = min(100, int(abs(value)*100))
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
