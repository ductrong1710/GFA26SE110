import json
from pathlib import Path
from unittest.mock import Mock
import pytest

from gateway.core.config import Settings
from gateway.main import Runtime, exclusive, main
from gateway.network.routing import check_route

def config(tmp_path, monkeypatch, **changes):
    # Keep Settings.load and its process overrides, but never load the operator's project .env.
    monkeypatch.setattr('gateway.core.config.__file__', str(tmp_path / 'gateway' / 'core' / 'config.py'))
    values = json.loads((Path(__file__).parents[2]/"config/gateway.example.json").read_text())
    # Isolate runtime fixtures from the online deployment example and host network.
    values.update(data_dir=str(tmp_path), network_profile='sensor_offline', wan_interface=None, wan_ip=None)
    values.update(changes)
    monkeypatch.setenv("GATEWAY_API_KEY", "fake-device-key")
    monkeypatch.setenv("SENSOR_001_TOKEN", "dummy-node")
    values["backend_url"] = "https://backend.example"
    path = tmp_path/"config.json"
    path.write_text(json.dumps(values))
    return Settings.load(path)

def test_esp_presence_batches_only_recent_observations():
    runtime = Mock()
    runtime.backend.root = "/api/device/gateways/7"
    runtime.registry.esp_presence.return_value = []
    Runtime._esp_presence(runtime)
    runtime.backend.request.assert_not_called()
    reports = [{"sensorGatewayId": i} for i in range(1, 22)]
    runtime.registry.esp_presence.return_value = reports
    Runtime._esp_presence(runtime)
    assert [call.args for call in runtime.backend.request.call_args_list] == [
        ("POST", "/api/device/gateways/7/sensor-presence", reports[:20]),
        ("POST", "/api/device/gateways/7/sensor-presence", reports[20:])]


def test_safe_defaults_and_secrets_not_in_repr(tmp_path, monkeypatch):
    cfg = config(tmp_path,monkeypatch)
    assert cfg.ground_test and cfg.dry_run
    assert not cfg.offline_collection_enabled
    assert not cfg.camera_enabled
    assert not cfg.esp_wireless_pairing
    assert "fake-device-key" not in repr(cfg)
    assert "dummy-node" not in repr(cfg)
    monkeypatch.setenv("GROUND_TEST_MODE","maybe")
    with pytest.raises(ValueError):
        Settings.load(tmp_path/"config.json")


def test_wireless_pairing_requires_managed_setup_and_matching_radios(tmp_path, monkeypatch):
    monkeypatch.setenv("ESP_WIRELESS_PAIRING", "true")
    with pytest.raises(ValueError, match="wireless"):
        config(tmp_path, monkeypatch)
    cfg = config(tmp_path, monkeypatch, managed_setup_enabled=True, provisioning_enabled=True,
                 driver_catalog_enabled=True, trusted_nodes=[], network_profile="full_online",
                 sensor_interface="wlan0", wan_interface="wlan1", wan_ip="auto")
    assert cfg.esp_wireless_pairing


def test_mission_poll_uses_one_query_and_preserves_eligibility(tmp_path, monkeypatch):
    runtime = Runtime(config(tmp_path, monkeypatch))
    try:
        runtime.engine.download = Mock()
        query = Mock(wraps=runtime.store.query)
        monkeypatch.setattr(runtime.store, 'query', query)
        for state, eligible in [(None, True), ('REPORTED', True), ('EXECUTING', False),
                                ('RECOVERY_REQUIRED', False), ('DOWNLOADED', True), ('READY', True)]:
            if state:
                runtime.store.execute("INSERT OR REPLACE INTO missions VALUES (7,'{}',1,?,NULL,'now')", (state,))
            runtime._download()
            assert query.call_count == 1
            assert runtime.engine.download.call_count == int(eligible)
            assert runtime._radio_busy() == (state not in (None, "REPORTED"))
            query.reset_mock()
            runtime.engine.download.reset_mock()
    finally:
        runtime.close()


def test_offline_scope_excludes_ground_and_rechecks_before_collection(tmp_path, monkeypatch):
    runtime = Runtime(config(tmp_path, monkeypatch))
    try:
        runtime.offline, runtime.collector = Mock(), Mock()
        runtime.ground.step = Mock(return_value=False)
        insert = "INSERT INTO missions VALUES (?, ?, 1, 'READY', NULL, 'now')"
        runtime.store.execute(insert, (1, '{"executionMode":"GROUND_COLLECTION"}'))
        runtime.store.execute(insert, (2, '{"targets":[{"deviceCode":"SENSOR-001"}]}'))
        runtime._prepare_offline()
        runtime.offline.prepare.assert_called_once_with(2)
        runtime.store.execute(insert, (3, '{"targets":[]}'))
        runtime._collect()
        runtime.collector.collect.assert_not_called()
    finally:
        runtime.close()


def test_offline_runtime_never_creates_ready_consume_or_aircraft_permission(tmp_path,monkeypatch):
    monkeypatch.setenv('OFFLINE_COLLECTION_ENABLED','true')
    runtime=Runtime(config(tmp_path,monkeypatch))
    try:
        plan=dict(targets=[dict(deviceCode='SENSOR-001')])
        runtime.store.execute("INSERT INTO missions VALUES(7,?,1,'READY',NULL,'now')",(json.dumps(plan),))
        runtime.engine=Mock(); runtime.offline=Mock(); runtime.collector=Mock()
        runtime.backend.heartbeat=Mock(); runtime.authorization.refresh=Mock()
        runtime.tick()
        runtime.offline.prepare.assert_called_once_with(7)
        runtime.collector.collect.assert_called_once_with('SENSOR-001',7,offline=runtime.offline)
        runtime.engine.ready.assert_not_called(); runtime.engine.launch.assert_not_called()
        assert runtime.safety.snapshot()['status']=='AIRCRAFT_CONTROLLER_NOT_CONFIGURED'
    finally: runtime.close()


def test_gps_log_every_three_seconds_including_missing_fix(tmp_path, monkeypatch, caplog):
    import logging
    from gateway.navigation.gps import Fix, GpsError
    runtime = Runtime(config(tmp_path, monkeypatch, gps={'enabled': True}))
    fix = Fix(10., 106., 123., 4., .8, None, 0.)
    runtime.gps = Mock()
    runtime.gps.snapshot.side_effect = [GpsError('no paired fix'), fix]
    waits = []
    def advance(delay):
        waits.append(delay)
        if len(waits) == 2:
            runtime._gps_stop.set()
    monkeypatch.setattr(runtime._gps_stop, 'wait', advance)
    monkeypatch.setattr('gateway.core.runtime.time.monotonic', lambda: 5.)
    try:
        with caplog.at_level(logging.INFO):
            runtime._log_positions()
        assert waits == [3, 3]
        assert 'no paired fix' in caplog.text and '"longitude": 106.0' in caplog.text
        rows = runtime.store.query("SELECT details FROM recovery_journal WHERE state='GPS_POSITION'")
        assert len(rows) == 1 and json.loads(rows[0][0])['latitude'] == 10.
        runtime.gps.next_fix.assert_not_called()
    finally:
        runtime.close()

def test_wrong_network_or_same_radio_refused(tmp_path, monkeypatch):
    with pytest.raises(ValueError):
        config(tmp_path,monkeypatch,network_profile="full_online",sensor_interface="eth0",
               wan_interface="eth0",wan_ip="10.0.0.2")
    with pytest.raises(ValueError):
        config(tmp_path,monkeypatch,sensor_ip="10.0.0.2")

def test_wrong_kernel_route_refused():
    with pytest.raises(OSError):
        check_route("192.168.10.1", "wlan0", "192.168.10.2",
                    lambda *a,**k: type("Result",(),{"stdout":'[{"dev":"wlan1","prefsrc":"192.168.4.1"}]'})())

def test_service_tick_never_consumes_or_takes_off(tmp_path,monkeypatch):
    runtime = Runtime(config(tmp_path,monkeypatch))
    try:
        runtime.engine = Mock()
        runtime.backend.heartbeat = Mock()
        runtime.tick()
        runtime.engine.launch.assert_not_called()
        assert runtime.safety.snapshot()["status"] == "AIRCRAFT_CONTROLLER_NOT_CONFIGURED"
    finally:
        runtime.close()

def test_exclusive_service_and_operator_cannot_overlap(tmp_path):
    with exclusive(tmp_path):
        with pytest.raises(RuntimeError):
            with exclusive(tmp_path):
                pass

def test_entrypoint_starts_simulation_only_by_default(monkeypatch):
    demo = Mock()
    import mocks.demo
    monkeypatch.setattr(mocks.demo,"run",demo)
    main([])
    demo.assert_called_once()


@pytest.mark.parametrize('requested',[False,True])
def test_ground_bench_records_only_a_mission_that_requests_video(tmp_path,monkeypatch,requested):
    runtime = Runtime(config(tmp_path,monkeypatch))
    runtime.store.execute("INSERT INTO missions VALUES (7,?,1,'READY',NULL,'2026-01-01')",
                          (json.dumps({'recordVideo':requested}),))
    runtime.safety = Mock(ground_test=True,airborne_possible=False)
    runtime.safety.snapshot.return_value = {}
    runtime.recorder = Mock()
    monkeypatch.setattr('gateway.main.Runtime',lambda *a,**k:runtime)
    monkeypatch.setattr('gateway.main.time.sleep',lambda _:None)
    argv = ['--config',str(tmp_path/'config.json'),'bench','--video-mission','7','--seconds','1']
    if requested:
        assert main(argv) == 0
        runtime.recorder.start.assert_called_once_with(7,requested=True)
        runtime.recorder.stop.assert_called_once()
    else:
        with pytest.raises(ValueError,match='recordVideo'):
            main(argv)
        runtime.recorder.start.assert_not_called()
    runtime.safety.takeoff.assert_not_called()




def test_service_restart_with_flight_intent_retains_recovery_without_udp(tmp_path,monkeypatch):
    cfg = config(tmp_path,monkeypatch)
    runtime = Runtime(cfg)
    runtime.store.execute("INSERT INTO missions VALUES (1,'{}',1,'TAKEOFF_INTENT',NULL,'2026-01-01')")
    runtime.close()
    runtime = Runtime(cfg)
    try:
        runtime.tick()
        assert runtime.store.query('SELECT state FROM missions')[0][0] == 'RECOVERY_REQUIRED'
        assert runtime.safety.airborne_possible and runtime.safety.snapshot()["status"] == "AIRCRAFT_CONTROLLER_NOT_CONFIGURED"
    finally:
        runtime.close()


@pytest.mark.parametrize('state', ['READY', 'DOWNLOADED'])
def test_waiting_mission_preserved_and_offline_ground_collection_blocked(tmp_path, monkeypatch, state):
    runtime = Runtime(config(tmp_path, monkeypatch))
    try:
        runtime.store.execute("INSERT INTO missions VALUES (1,'{}',1,?,NULL,'2026-01-01')", (state,))
        runtime.backend.heartbeat = Mock(side_effect=OSError('WAN absent'))
        runtime.backend.collection_targets = Mock(side_effect=OSError('WAN absent'))
        runtime.engine.download = Mock(side_effect=OSError('WAN absent'))
        runtime.registry.online = Mock(return_value=[{'deviceCode': 'SENSOR-001'}])
        runtime.collector.http = Mock()
        runtime.tick()
        runtime.collector.http.request.assert_not_called()
        assert runtime.safety.snapshot()["status"] == "AIRCRAFT_CONTROLLER_NOT_CONFIGURED"
        assert runtime.store.query('SELECT state FROM missions')[0][0] == state
    finally:
        runtime.close()


def test_diagnose_command_does_not_open_runtime_or_database(tmp_path, monkeypatch, capsys):
    config(tmp_path, monkeypatch)
    runtime = Mock(side_effect=AssertionError('diagnose must not start runtime'))
    monkeypatch.setattr('gateway.main.Runtime', runtime)
    monkeypatch.setattr('gateway.main.diagnose', lambda *args: {'launchConnectivity': 'BLOCKED', 'groundConnectivity': 'BLOCKED'})
    assert main(['--config', str(tmp_path/'config.json'), 'diagnose']) == 1
    assert json.loads(capsys.readouterr().out)['launchConnectivity'] == 'BLOCKED'
    assert not (tmp_path/'gateway.db').exists()


def test_dry_run_dispatch_never_opens_physical_runtime(tmp_path, monkeypatch):
    run = Mock()
    monkeypatch.setattr('mocks.demo.run', run)
    runtime = Mock(side_effect=AssertionError('Physical runtime must stay closed'))
    monkeypatch.setattr('gateway.main.Runtime', runtime)
    assert main(['--config', str(tmp_path/'missing.json'), 'dry-run']) == 0
    run.assert_called_once_with(dry_run=True)
    runtime.assert_not_called()


def test_dry_run_setting_blocks_aircraft_even_with_ground_test_disabled(tmp_path, monkeypatch):
    from dataclasses import replace
    from gateway.main import Aircraft
    cfg = replace(config(tmp_path, monkeypatch), ground_test=False, dry_run=True)
    assert Aircraft(cfg).ground_test is True
