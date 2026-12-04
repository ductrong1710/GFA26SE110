"""Retiring a controller must never turn missing evidence into flight success."""
import json
from types import SimpleNamespace

import pytest

from gateway.main import Aircraft, main
from tests.helpers.mission_fixtures import engine, mission


@pytest.mark.parametrize('operation', ['prepare', 'preflight', 'confirm_ground'])
def test_unconfigured_aircraft_fails_without_network(operation, monkeypatch):
    monkeypatch.setattr('socket.socket', lambda *a, **k: pytest.fail('must not open a device socket'))
    aircraft = Aircraft(SimpleNamespace(ground_test=False, dry_run=False))
    aircraft.recover()
    with pytest.raises(RuntimeError, match='AIRCRAFT_CONTROLLER_NOT_CONFIGURED'):
        getattr(aircraft, operation)()
    assert aircraft.airborne_possible


def test_missing_controller_never_advertises_readiness_or_consumes():
    eng, store, backend, _ = engine()
    eng.safety = Aircraft(SimpleNamespace(ground_test=False, dry_run=False))
    eng.download()
    for action in (eng.ready, lambda: eng.launch(True)):
        with pytest.raises(RuntimeError, match='AIRCRAFT_CONTROLLER_NOT_CONFIGURED'):
            action()
    assert not any('/launch/' in path for _, path, _ in backend.calls)
    assert store.query('SELECT state FROM missions')[0][0] == 'READY'
    assert not store.query('SELECT * FROM collection_attempts')


def test_recovery_cannot_be_cleared_by_confirmation_without_controller():
    eng, store, _, _ = engine()
    eng.download()
    store.execute("UPDATE missions SET state='TAKEOFF_INTENT'")
    eng.safety = Aircraft(SimpleNamespace(ground_test=True, dry_run=True))
    eng.recover()
    before = [dict(row) for row in store.query('SELECT * FROM missions')]
    with pytest.raises(RuntimeError, match='AIRCRAFT_CONTROLLER_NOT_CONFIGURED'):
        eng.reconcile(7, operator_confirmed=True)
    assert [dict(row) for row in store.query('SELECT * FROM missions')] == before
    assert eng.safety.airborne_possible


def test_flight_cli_fails_before_reading_config_or_starting_runtime(monkeypatch, capsys):
    monkeypatch.setattr('gateway.main.Runtime', lambda *a, **k: pytest.fail('no runtime'))
    assert main(['--config', 'missing.json', 'flight', '7', '--confirm', 'FLY 7']) == 2
    assert 'AIRCRAFT_CONTROLLER_NOT_CONFIGURED' in capsys.readouterr().err


def test_download_is_not_an_aircraft_specific_safety_approval():
    from gateway.missions.engine import validate_plan
    plan = mission()
    plan['waypoints'][0].update(localX=0.001, altitudeM=12.5, plannedHoldSeconds=45)
    original = json.dumps(plan)
    assert validate_plan(plan, 2)['waypoints'][0]['altitudeM'] == 12.5
    assert json.dumps(plan) == original
