import copy
from unittest.mock import Mock

import pytest

from gateway.missions.engine import MissionError
from tests.helpers.mission_fixtures import engine


def test_download_denied_before_plan_write_or_acknowledgment():
    eng, store, backend, safety = engine()
    backend.collection_targets = Mock(return_value=[])
    with pytest.raises(MissionError, match='TARGET_NOT_AUTHORIZED'):
        eng.download()
    assert not store.query('SELECT * FROM missions')
    assert not any(path.endswith('/downloaded') for _, path, _ in backend.calls)
    assert not safety.actions


@pytest.mark.parametrize('action', ['download', 'ready', 'launch'])
def test_revoke_keeps_entire_saved_mission_and_never_consumes(action):
    eng, store, backend, safety = engine()
    eng.download()
    before = dict(store.query('SELECT * FROM missions')[0])
    waypoints = [dict(row) for row in store.query('SELECT * FROM waypoints')]
    backend.collection_targets = Mock(return_value=[])
    with pytest.raises(MissionError):
        eng.launch(operator_confirmed=True) if action == 'launch' else getattr(eng, action)()
    assert dict(store.query('SELECT * FROM missions')[0]) == before
    assert [dict(row) for row in store.query('SELECT * FROM waypoints')] == waypoints
    assert not any(path.endswith('/consume') for _, path, _ in backend.calls)
    assert not safety.actions


def test_revoke_after_ready_is_checked_again_before_consume_intent():
    eng, store, backend, safety = engine()
    eng.download()
    allowed = copy.deepcopy(backend.collection_targets())
    backend.collection_targets = Mock(side_effect=[allowed, []])
    with pytest.raises(MissionError):
        eng.launch(operator_confirmed=True)
    assert store.query('SELECT state FROM missions')[0][0] == 'READY'
    assert not any(path.endswith('/consume') for _, path, _ in backend.calls)


def test_missing_authority_cannot_acknowledge_mission():
    eng, store, backend, safety = engine()
    eng.authorization = None
    with pytest.raises(MissionError, match='NOT_CONFIGURED'):
        eng.download()
    assert not store.query('SELECT * FROM missions')
