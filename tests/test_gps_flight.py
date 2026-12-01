from contextlib import contextmanager
import json
import math
import time
from unittest.mock import Mock

import pytest

from gateway.backend import BackendClient
from gateway.gps import GpsError, GpsSettings, GpsNavigator, NmeaReceiver
from gateway.missions import MissionEngine
from gateway.storage import Store
from gateway.tello import SafetyController
from mocks.backend import BackendMock
from mocks.sensor import mock_server, serving
from mocks.tello import TelloSimulator
from mocks.gps import NmeaSimulator


@contextmanager
def rig(tmp_path, *, source='UAV', max_steps=32, target_x=.2, max_radius=20, udp=False):
    store = Store(tmp_path/'gps.db', min_free_bytes=0)
    backend = BackendMock()
    backend.plan['waypoints'][0]['localX'] = target_x
    with TelloSimulator() as sim, serving(mock_server(backend.request)) as url:
        safety = SafetyController('127.0.0.1', command_address=sim.address, command_port=0, state_port=0,
                                  ground_test=False, command_timeout=.3, flight_timeout=.5,
                                  telemetry_timeout=.3, settle_seconds=.12, stable_samples=3, command_gap=.01)
        sim.telemetry_address = safety.state_address
        options = dict(transport='udp', bind_host='127.0.0.1', udp_port=0, source_subnet='127.0.0.0/8', shared_secret='test-only-gps-key-0123456789abcdef') if udp else {}
        receiver = NmeaReceiver(GpsSettings(enabled=True, source='UAV_LINK' if udp else source, max_age_s=.5, max_steps=max_steps, stable_seconds=.12, filter_window_size=1, max_radius_m=max_radius, **options))
        from contextlib import ExitStack
        from mocks.gps_udp import MockGpsTransmitter
        try:
            with ExitStack() as stack:
                sender = stack.enter_context(MockGpsTransmitter(receiver)) if udp else receiver
                nmea = stack.enter_context(NmeaSimulator(sender, sim))
                if udp: receiver.wait_ready(timeout=2)
                client = BackendClient(url, 2, backend.code, backend.key)
                engine = MissionEngine(store, client, safety, collector=Mock())
                engine.collector.collect.return_value = 1
                engine.collector.link_ready.side_effect = lambda *args, **kwargs: math.hypot(sim.position[0]-target_x, sim.position[1]) <= 2.5
                plan = engine.download()
                navigator = GpsNavigator(receiver, safety, store, approach_radius_m=2.5)
                yield engine, plan, navigator, backend, sim, nmea, store
        finally:
            safety.close()
            receiver.close()
            store.close()


def enable(engine, plan, navigator, backend, sign=1):
    navigator.calibrate(plan, 0., sign, 2.5)
    engine.gps_navigation = navigator
    assert engine.ready()['state'] == 'AWAITING_CONFIRMATION'
    backend.approved = True


@pytest.mark.parametrize('offset,yaw,sign,expected', [(-5, 0, 1, 'right 100'), (5, 0, 1, 'left 100'),
                                                     (-5, 90, 1, 'forward 100'), (5, 90, 1, 'back 100'),
                                                     (-5, -90, -1, 'forward 100')])
def test_nmea_udp_corrects_lateral_drift_with_verified_yaw_sign(tmp_path, offset, yaw, sign, expected):
    with rig(tmp_path) as (engine, plan, nav, backend, sim, nmea, store):
        sim.takeoff_drift, sim.takeoff_yaw, sim.yaw_clockwise_sign = (0, offset), yaw, sign
        enable(engine, plan, nav, backend, sign)
        result = engine.launch(True)
        assert result['status'] == 'COMPLETED'
        moves = [cmd for cmd in sim.commands if cmd.split()[0] in ('left', 'right', 'forward', 'back')]
        assert moves[0] == expected
        assert math.hypot(*sim.position) <= nav.calibration['errorM']+.01
        assert sim.commands.count('takeoff') == 1 and sim.commands.count('land') == 1
        arrivals = [json.loads(row[0]) for row in store.query("SELECT details FROM recovery_journal WHERE state='GPS_ARRIVED_WITHIN_ERROR'")]
        assert arrivals[-1]['target'] == [0, 0]


def test_noise_below_measured_error_does_not_trigger_motion(tmp_path):
    with rig(tmp_path) as (engine, plan, nav, backend, sim, nmea, store):
        enable(engine, plan, nav, backend)
        nmea.noise_m = .4
        assert engine.launch(True)['status'] == 'COMPLETED'
        assert nav.steps == 0


def test_gps_loss_during_blocking_collection_triggers_watchdog_land(tmp_path):
    with rig(tmp_path) as (engine, plan, nav, backend, sim, nmea, store):
        enable(engine, plan, nav, backend)
        observed = []
        def collect(*args, **kwargs):
            nmea.enabled = False
            deadline = time.monotonic()+1.2
            while 'land' not in sim.commands and time.monotonic() < deadline:
                time.sleep(.01)
            observed.append('land' in sim.commands)
            return 1
        engine.collector.collect.side_effect = collect
        assert engine.launch(True)['status'] == 'FAILED'
        assert observed == [True], 'GPS watchdog must land while collection is still blocked'


def test_return_home_uses_new_position_and_yaw_after_collection(tmp_path):
    with rig(tmp_path, target_x=8) as (engine, plan, nav, backend, sim, nmea, store):
        enable(engine, plan, nav, backend)
        moves_before_return = []
        def collect(*args, **kwargs):
            moves_before_return.append(len(sim.commands))
            sim.yaw = 90
            sim.position = (sim.position[0], sim.position[1]+1.)
            return 1
        engine.collector.collect.side_effect = collect
        assert engine.launch(True)['status'] == 'COMPLETED'
        return_moves = [cmd for cmd in sim.commands[moves_before_return[0]:]
                        if cmd.split()[0] in ('forward', 'back', 'right', 'left')]
        assert return_moves and return_moves[0] == 'right 100'
        assert math.hypot(*sim.position) <= nav.calibration['errorM']+.01


def test_ground_gateway_gps_and_missing_heading_cannot_enable_correction(tmp_path):
    with rig(tmp_path, source='GATEWAY') as (engine, plan, nav, backend, sim, nmea, store):
        with pytest.raises(GpsError, match='gateway'):
            nav.calibrate(plan, 0., 1, 2.5)
        assert 'takeoff' not in sim.commands and backend.consumes == 0
    with rig(tmp_path/'other') as (engine, plan, nav, backend, sim, nmea, store):
        with pytest.raises(GpsError):
            nav.calibrate(plan, None, 1, 2.5)
        assert 'takeoff' not in sim.commands


def test_recovered_stream_after_bad_sentence_requires_fresh_calibration(tmp_path):
    with rig(tmp_path) as (engine, plan, nav, backend, sim, nmea, store):
        enable(engine, plan, nav, backend)
        with pytest.raises(GpsError):
            nav.receiver.feed(b'$GPGGA,broken*00')
        time.sleep(.15)
        nav.receiver.snapshot()
        with pytest.raises(GpsError, match='since calibration'):
            engine.launch(True)
        assert backend.consumes == 0 and 'takeoff' not in sim.commands


@pytest.mark.parametrize('fault', ['fix', 'jump', 'silent', 'yaw', 'lost_reply', 'range', 'budget'])
def test_navigation_fault_stops_corrections_and_lands(tmp_path, fault):
    with rig(tmp_path, max_steps=1 if fault == 'budget' else 32) as (engine, plan, nav, backend, sim, nmea, store):
        sim.takeoff_drift = (0, -5)
        enable(engine, plan, nav, backend)
        if fault == 'lost_reply':
            sim.drop.add('right 100')
        elif fault == 'range':
            sim.takeoff_drift = (0, -19)
        elif fault != 'budget':
            def fail():
                if fault == 'fix': nmea.quality = 0
                elif fault == 'jump': nmea.jump = (100, 0)
                elif fault == 'silent': nmea.enabled = False
                elif fault == 'yaw': sim.telemetry_enabled = False
            sim.on_move = fail
        if fault == 'yaw':
            # Restore telemetry once landing is commanded, so ground evidence can complete.
            import threading
            def restore():
                deadline = time.monotonic()+4
                while 'land' not in sim.commands and time.monotonic() < deadline:
                    time.sleep(.01)
                sim.telemetry_enabled = True
            helper = threading.Thread(target=restore, daemon=True)
            helper.start()
        assert engine.launch(True)['status'] == 'FAILED'
        assert sim.commands.count('right 100') <= 1
        assert 'land' in sim.commands
        assert store.query('SELECT state FROM missions')[0][0] == 'RESULT_PENDING'


def test_calibration_is_bound_to_revision_and_does_not_survive_reboot(tmp_path):
    with rig(tmp_path) as (engine, plan, nav, backend, sim, nmea, store):
        enable(engine, plan, nav, backend)
        with pytest.raises(GpsError):
            nav.preflight(plan | {'planRevision': plan['planRevision']+1})
        restarted = MissionEngine(store, engine.backend, engine.safety)
        assert restarted.gps_navigation is None
        assert store.query("SELECT COUNT(*) FROM recovery_journal WHERE state='GPS_CALIBRATED'")[0][0] == 1


@pytest.mark.parametrize('distance', [15, 25])
def test_working_target_link_stops_approach_before_exact_waypoint(tmp_path, distance):
    with rig(tmp_path, target_x=distance, max_radius=50) as (engine, plan, nav, backend, sim, nmea, store):
        nav.approach_radius_m = 15
        engine.collector.link_ready.side_effect = None
        engine.collector.link_ready.return_value = True
        enable(engine, plan, nav, backend)
        assert engine.launch(True)['status'] == 'COMPLETED'
        assert nav.steps == 0
        engine.collector.collect.assert_called_once()
        attempt = json.loads(store.query('SELECT payload FROM collection_attempts')[0][0])
        assert attempt['status'] == 'SUCCESS'


def test_inside_radius_without_target_link_is_not_collection_success(tmp_path):
    from gateway.sensors import WifiSettings
    with rig(tmp_path, target_x=8) as (engine, plan, nav, backend, sim, nmea, store):
        nav.approach_radius_m = 15
        engine.collector.link_ready.side_effect = None
        engine.collector.link_ready.return_value = False
        engine.collector.wifi = WifiSettings(stable_seconds=.01, data_timeout_seconds=.1)
        enable(engine, plan, nav, backend)
        assert engine.launch(True)['status'] == 'FAILED'
        engine.collector.collect.assert_not_called()
        assert nav.steps == 0
        assert 'land' in sim.commands
        attempt = json.loads(store.query('SELECT payload FROM collection_attempts')[0][0])
        assert attempt['status'] == 'FAILED'


def test_working_link_with_incomplete_data_keeps_mission_failed(tmp_path):
    with rig(tmp_path) as (engine, plan, nav, backend, sim, nmea, store):
        engine.collector.collect.side_effect = ValueError('Incomplete initial snapshot')
        enable(engine, plan, nav, backend)
        assert engine.launch(True)['status'] == 'FAILED'
        assert 'land' in sim.commands
        assert json.loads(store.query('SELECT payload FROM collection_attempts')[0][0])['status'] == 'FAILED'


def test_authenticated_udp_navigation_records_aircraft_coordinates(tmp_path):
    with rig(tmp_path,udp=True) as (engine,plan,nav,backend,sim,nmea,store):
        sim.takeoff_drift,sim.takeoff_yaw=(0,-5),90
        enable(engine,plan,nav,backend)
        assert engine.launch(True)['status']=='COMPLETED'
        row=json.loads(store.query('SELECT payload FROM telemetry')[0][0])
        assert row['latitude'] is not None and row['longitude'] is not None
        assert row['localX'] is not None and row['localY'] is not None
        assert 'land' in sim.commands


def test_authenticated_udp_loss_during_collection_activates_same_watchdog(tmp_path):
    with rig(tmp_path,udp=True) as (engine,plan,nav,backend,sim,nmea,store):
        enable(engine,plan,nav,backend)
        def blocked(*args,**kwargs):
            nmea.enabled=False
            deadline=time.monotonic()+2
            while 'land' not in sim.commands and time.monotonic()<deadline: time.sleep(.02)
            assert 'land' in sim.commands
            return 1
        engine.collector.collect.side_effect=blocked
        assert engine.launch(True)['status']=='FAILED'
        assert not engine.safety.airborne_possible


def test_gps_session_change_during_calibration_yaw_wait_is_rejected(tmp_path, monkeypatch):
    from test_gps import pair
    with rig(tmp_path) as (engine,plan,nav,backend,sim,nmea,store):
        original=engine.safety.yaw_after
        def reboot_during_yaw(after):
            yaw=original(after)
            nav.receiver.invalidate('authenticated ESP32 reboot')
            for line in pair(time.time()):nav.receiver.feed(line)
            return yaw
        monkeypatch.setattr(engine.safety,'yaw_after',reboot_during_yaw)
        with pytest.raises(GpsError):nav.calibrate(plan,0.,1,2.5)
        assert nav.calibration is None
        assert 'takeoff' not in sim.commands
