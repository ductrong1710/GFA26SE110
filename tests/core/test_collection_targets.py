from unittest.mock import Mock

import pytest

from gateway.core.runtime import Runtime
from tests.core.test_runtime import config


@pytest.mark.parametrize('interval', [0, -1, 301, True, '30'])
def test_refresh_configuration_rejects_invalid_interval(tmp_path, monkeypatch, interval):
    with pytest.raises(ValueError, match='collection_targets_refresh_seconds'):
        config(tmp_path, monkeypatch, collection_targets_refresh_seconds=interval)


def test_environment_interval_and_first_tick_periodic_refresh(tmp_path, monkeypatch):
    monkeypatch.setenv('COLLECTION_TARGETS_REFRESH_SECONDS', '15')
    now = [100]
    monkeypatch.setattr('gateway.core.runtime.time.monotonic', lambda: now[0])
    runtime = Runtime(config(tmp_path, monkeypatch))
    try:
        runtime.backend.collection_targets = Mock(return_value=[])
        runtime.backend.heartbeat = Mock()
        runtime.engine.download = Mock()
        runtime.tick()
        assert runtime.cfg.collection_targets_refresh_seconds == 15
        assert runtime.collector.authorization is runtime.authorization is runtime.engine.authorization
        runtime.backend.collection_targets.assert_called_once()
        now[0] += 14
        runtime.tick()
        runtime.backend.collection_targets.assert_called_once()
        now[0] += 1
        runtime.tick()
        assert runtime.backend.collection_targets.call_count == 2
    finally:
        runtime.close()
