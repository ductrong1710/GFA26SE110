"""Synthetic GGA/RMC tied to the loopback aircraft, never a physical UART."""
from datetime import datetime, timezone
import math
import threading
import time

from gateway.gps import GpsError


def sentence(body):
    checksum = 0
    for char in body:
        checksum ^= ord(char)
    return f'${body}*{checksum:02X}\r\n'.encode('ascii')


class NmeaSimulator:
    def __init__(self, receiver, aircraft):
        self.receiver, self.aircraft = receiver, aircraft
        self.quality, self.active, self.hdop = 1, 'A', .8
        self.jump = (0., 0.)
        self.noise_m = 0.
        self.enabled = True
        self._stop = threading.Event()
        self._thread = threading.Thread(target=self._run, daemon=True)

    def __enter__(self):
        self._thread.start()
        return self

    def __exit__(self, *_):
        self._stop.set()
        self._thread.join(timeout=2)

    def _run(self):
        count = 0
        while not self._stop.wait(.04):
            if not self.enabled:
                continue
            count += 1
            x, y = self.aircraft.position if self.receiver.cfg.source != 'GATEWAY' else (0., 0.)
            x += self.jump[0]
            y += self.jump[1]+self.noise_m*(1 if count%2 else -1)
            lat = 10+math.degrees(x/6371000)
            lon = 106+math.degrees(y/(6371000*math.cos(math.radians(10))))
            def coordinate(value, width):
                return f'{int(value):0{width}d}{(value-int(value))*60:010.7f}'
            lat, lon = coordinate(lat, 2), coordinate(lon, 3)
            now = datetime.now(timezone.utc)
            clock = now.strftime('%H%M%S.%f')
            lines = [f'GPGGA,{clock},{lat},N,{lon},E,{self.quality},08,{self.hdop},10.0,M,0.0,M,,',
                     f'GPRMC,{clock},{self.active},{lat},N,{lon},E,0.0,{self.aircraft.course},{now:%d%m%y},,,A']
            for line in lines:
                try:
                    self.receiver.feed(sentence(line))
                except GpsError:
                    pass


def demo():
    from pathlib import Path
    from tempfile import TemporaryDirectory
    from gateway.backend import BackendClient
    from gateway.gps import GpsNavigator, GpsSettings, NmeaReceiver
    from gateway.missions import MissionEngine
    from gateway.storage import Store
    from gateway.tello import SafetyController
    from mocks.backend import BackendMock
    from mocks.sensor import mock_server, serving
    from mocks.tello import TelloSimulator

    with TemporaryDirectory(prefix='pi-gps-demo-') as directory, TelloSimulator() as aircraft:
        store = Store(Path(directory)/'gps.db', min_free_bytes=0)
        backend = BackendMock()
        receiver = NmeaReceiver(GpsSettings(enabled=True, source='UAV'))
        safety = SafetyController('127.0.0.1', command_address=aircraft.address, command_port=0, state_port=0,
                                  ground_test=False, command_timeout=1, flight_timeout=2, telemetry_timeout=.5,
                                  settle_seconds=.15, stable_samples=3, command_gap=.01)
        aircraft.telemetry_address = safety.state_address
        aircraft.takeoff_drift, aircraft.takeoff_yaw = (0., -5.), 90
        class Collection:
            def collect(self, *args, **kwargs):
                return 1
        try:
            with serving(mock_server(backend.request)) as url, NmeaSimulator(receiver, aircraft):
                engine = MissionEngine(store, BackendClient(url, 2, backend.code, backend.key), safety, Collection())
                plan = engine.download()
                navigation = GpsNavigator(receiver, safety, store)
                navigation.calibrate(plan, 0., 1, 2.5)
                engine.gps_navigation = navigation
                engine.ready()
                backend.approved = True
                result = engine.launch(True)
                moves = [command for command in aircraft.commands if command.split()[0] in ('forward', 'back', 'left', 'right')]
                if result['status'] != 'COMPLETED' or not moves or moves[0] != 'forward 100':
                    raise RuntimeError('GPS correction simulation failed')
                return dict(mode='synthetic NMEA + loopback UDP', initialRightM=-5, changedYawDeg=90,
                            corrections=moves, finalPositionM=aircraft.position, errorM=navigation.calibration['errorM'],
                            mission=result['status'], landed=not safety.airborne_possible)
        finally:
            safety.close()
            receiver.close()
            store.close()
