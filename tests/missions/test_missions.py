from datetime import datetime, timedelta, timezone
import copy
import json
import sqlite3
from contextlib import contextmanager

import pytest

from gateway.missions.engine import MissionEngine, MissionError, validate_plan


from tests.helpers.mission_fixtures import engine, mission


@pytest.mark.parametrize("field,value", [("localX", float("nan")),
    ("localX", True), ("localX", 10**400), ("altitudeM", -1), ("plannedHoldSeconds", -1),
    ("latitude", 91), ("actionType", "COLLECT\0")])
def test_unsafe_plan_rejected_without_mutating_input(field, value):
    plan = mission()
    plan["waypoints"][0][field] = value
    with pytest.raises(MissionError):
        validate_plan(plan, 2)


def test_target_identity_and_gateway_binding():
    plan = mission()
    with pytest.raises(MissionError):
        validate_plan(plan, 99)
    plan["targets"].append(copy.deepcopy(plan["targets"][0]))
    with pytest.raises(MissionError):
        validate_plan(plan, 2)


def test_download_commits_before_ack_and_never_launches():
    eng, store, backend, safety = engine()
    eng.download()
    assert store.query("SELECT state FROM missions")[0][0] == "READY"
    assert safety.actions == []


def test_operator_gate_precedes_consume_and_takeoff():
    eng, store, backend, safety = engine()
    eng.download()
    with pytest.raises(MissionError):
        eng.launch()
    assert not any(path.endswith("/consume") for _, path, _ in backend.calls)
    assert safety.actions == []


def test_lost_consume_is_durable_recovery_and_never_retried():
    eng, store, backend, safety = engine()
    eng.download()
    backend.consume_error = True
    with pytest.raises(MissionError):
        eng.launch(operator_confirmed=True)
    assert store.query("SELECT state FROM missions")[0][0] == "RECOVERY_REQUIRED"
    with pytest.raises(MissionError):
        eng.launch(operator_confirmed=True)
    assert sum(path.endswith("/consume") for _, path, _ in backend.calls) == 1
    assert "takeoff" not in safety.actions


def test_wrong_session_does_not_consume():
    eng, store, backend, safety = engine()
    eng.download()
    backend.wrong_session = True
    with pytest.raises(MissionError):
        eng.launch(operator_confirmed=True)
    assert not any(path.endswith("/consume") for _, path, _ in backend.calls)


def test_reboot_ready_uses_new_session_and_does_not_launch():
    eng, store, backend, safety = engine()
    eng.download()
    reboot = MissionEngine(store, backend, safety, authorization=eng.authorization)
    assert reboot.session != eng.session
    assert reboot.recover() == []
    reboot.ready()
    assert backend.calls[-1][2]["session"] == reboot.session
    assert "takeoff" not in safety.actions


def test_reboot_possible_flight_cannot_resume_route():
    eng, store, backend, safety = engine()
    eng.download()
    store.execute("UPDATE missions SET state='TAKEOFF_INTENT'")
    assert eng.recover() == [7]
    assert safety.airborne_possible
    assert store.query("SELECT state FROM missions")[0][0] == "RECOVERY_REQUIRED"



def test_cancelled_or_replaced_unconsumed_plan_does_not_block_next_mission():
    eng, store, backend, safety = engine()
    eng.download()
    original = backend.request
    backend.request = lambda method,path,body=None: None if path.endswith('/next') else original(method,path,body)
    assert eng.download() is None
    assert store.query('SELECT state FROM missions')[0][0] == 'RETIRED'
    replacement = mission()
    replacement['id'] = 8
    def request(method,path,body=None):
        if path.endswith('/next'):
            return replacement
        if path.endswith('/downloaded'):
            return {'id':8,'status':'SCHEDULED'}
        return original(method,path,body)
    backend.request = request
    assert eng.download()['id'] == 8
    assert store.query('SELECT state FROM missions WHERE id=8')[0][0] == 'READY'


def test_local_cancel_persists_result_without_consuming_launch():
    eng,store,backend,safety = engine()
    eng.download()
    eng.cancel(7, 'Operator cancelled before flight')
    row = store.query('SELECT * FROM missions')[0]
    assert row['state'] == 'RESULT_PENDING'
    assert json.loads(row['result'])['status'] == 'CANCELLED'
    assert not store.query('SELECT * FROM collection_attempts')
    assert not any(path.endswith('/consume') for _,path,_ in backend.calls)


def test_ready_requires_ground_preflight_before_advertising():
    eng, store, backend, safety = engine()
    eng.download()
    def unavailable():
        raise RuntimeError("low battery")
    safety.preflight = unavailable
    with pytest.raises(RuntimeError):
        eng.ready()
    assert not any(path.endswith("/ready") for _, path, _ in backend.calls)


def test_wrong_assigned_uav_blocks_download_ack():
    eng, store, backend, safety = engine()
    eng.uav_id = 99
    with pytest.raises(MissionError):
        eng.download()
    assert store.query("SELECT * FROM missions") == []


def test_reported_mission_is_safe_on_restart():
    eng, store, backend, safety = engine()
    eng.download()
    store.execute("UPDATE missions SET state='REPORTED'")
    assert eng.recover() == []
    assert not safety.airborne_possible


def test_reconciliation_requires_inspection_and_durable_recovery():
    eng, store, backend, safety = engine()
    eng.download()
    store.execute("UPDATE missions SET state='RECOVERY_REQUIRED'")
    with pytest.raises(MissionError):
        eng.reconcile(7)
    safety.airborne_possible = True
    eng.reconcile(7, operator_confirmed=True)
    assert not safety.airborne_possible
    assert store.query("SELECT state FROM missions")[0][0] == "RESULT_PENDING"
    assert json.loads(store.query('SELECT result FROM missions')[0][0])['status'] == 'CANCELLED'
    assert json.loads(store.query("SELECT payload FROM collection_attempts")[0][0])["status"] == "SKIPPED"



def test_changed_revision_redownloads_without_consuming():
    from gateway.network.http import HttpError
    eng, store, backend, safety = engine()
    eng.download()
    request = backend.request
    def changed(method, path, body=None):
        if path.endswith("/ready"):
            exc = HttpError(409)
            exc.code = "PLAN_CHANGED_DOWNLOAD_AGAIN"
            raise exc
        if path.endswith("/next"):
            return mission() | {"planRevision": 5}
        return request(method, path, body)
    backend.request = changed
    assert eng.ready()["state"] == "PLAN_CHANGED_DOWNLOAD_AGAIN"
    assert store.query("SELECT plan_revision FROM missions")[0][0] == 5
    assert not any(path.endswith("/consume") for _, path, _ in backend.calls)


def test_accepted_consume_cannot_fabricate_execution_without_controller():
    from gateway.aircraft.safety import AircraftUnavailable
    eng, store, backend, safety = engine()
    eng.download()
    with pytest.raises(AircraftUnavailable, match="AIRCRAFT_CONTROLLER_NOT_CONFIGURED"):
        eng.launch(operator_confirmed=True)
    assert sum(path.endswith("/consume") for _, path, _ in backend.calls) == 1
    assert safety.airborne_possible
    assert store.query("SELECT state FROM missions")[0][0] == "RECOVERY_REQUIRED"
    assert store.query("SELECT result FROM missions")[0][0] is None
    assert not store.query("SELECT * FROM collection_attempts")
    assert not store.query("SELECT * FROM telemetry")
    assert safety.actions == ["prepare", "preflight", "preflight"]
