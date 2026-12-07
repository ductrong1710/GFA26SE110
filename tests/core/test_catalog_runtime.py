from unittest.mock import Mock
import pytest
from gateway.core.runtime import Runtime
from tests.core.test_runtime import config


def test_opt_in_requires_explicit_source_mapping(tmp_path, monkeypatch):
    cfg = config(tmp_path, monkeypatch)
    assert cfg.driver_catalog_enabled is False
    with pytest.raises(ValueError, match='catalog'):
        config(tmp_path, monkeypatch, driver_catalog_enabled=True, trusted_nodes=[dict(
            deviceCode='SENSOR-001', farmId=1, zoneId=2, token_env='SENSOR_001_TOKEN')])
    nodes = [dict(deviceCode='SENSOR-001', farmId=1, zoneId=2, token_env='SENSOR_001_TOKEN',
                  sourceGatewayId=42, boardType='ESP8266')]
    cfg = config(tmp_path, monkeypatch, driver_catalog_enabled=True, trusted_nodes=nodes)
    assert cfg.trusted_nodes[0]['sourceGatewayId'] == 42
    for bad in [True, 0, cfg.gateway_id]:
        with pytest.raises(ValueError):
            config(tmp_path, monkeypatch, driver_catalog_enabled=True, trusted_nodes=[{**nodes[0], 'sourceGatewayId': bad}])


def test_catalog_disabled_preserves_legacy_runtime(tmp_path, monkeypatch):
    runtime = Runtime(config(tmp_path, monkeypatch))
    try:
        runtime.catalog = Mock()
        runtime._every = lambda name, interval, fn: None
        runtime.tick()
        runtime.catalog.poll_once.assert_not_called()
    finally: runtime.close()


def test_catalog_failure_does_not_prevent_existing_workers_or_launch(tmp_path, monkeypatch):
    nodes = [dict(deviceCode='SENSOR-001', farmId=1, zoneId=2, token_env='SENSOR_001_TOKEN', sourceGatewayId=42, boardType='ESP8266')]
    runtime = Runtime(config(tmp_path, monkeypatch, driver_catalog_enabled=True, trusted_nodes=nodes))
    try:
        runtime.backend.heartbeat = Mock(); runtime.engine.download = Mock()
        runtime._collect = Mock(); runtime.sync.run_once = Mock(); runtime.result.run_once = Mock()
        runtime.telemetry.run_once = Mock(); runtime.uploader.upload_next = Mock()
        runtime.catalog.poll_once = Mock(side_effect=ValueError('bad manifest'))
        runtime.catalog.run_once = Mock()
        runtime.tick()
        runtime._collect.assert_called_once(); runtime.sync.run_once.assert_called_once()
        runtime.catalog.run_once.assert_called_once()
        assert runtime.safety.snapshot()['status'] == 'AIRCRAFT_CONTROLLER_NOT_CONFIGURED'
    finally: runtime.close()
