"""Shared in-memory mission fixtures."""
from datetime import datetime, timedelta, timezone
from contextlib import contextmanager
import sqlite3
from gateway.missions.engine import MissionEngine
from gateway.backend.targets import AuthorizedCollectionTargets

FIXTURE_NOW = datetime.now(timezone.utc)


def mission():
    return {"id": 7, "gatewayId": 2, "uavId": 3, "name": "route", "status": "SCHEDULED",
            "planRevision": 4, "scheduledStartAt": (FIXTURE_NOW-timedelta(minutes=1)).isoformat(),
            "scheduledEndAt": (FIXTURE_NOW+timedelta(minutes=10)).isoformat(),
            "waypoints": [{"id": 10, "sequenceNo": 1, "localX": 1.1, "localY": 0.2,
                           "altitudeM": 1, "actionType": "COLLECT", "plannedHoldSeconds": 0}],
            "targets": [{"id": 5, "sensorNodeId": 8, "deviceCode": "NODE-8", "waypointId": 10}]}




class MemoryStore:
    def __init__(self):
        self.db = sqlite3.connect(":memory:")
        self.db.row_factory = sqlite3.Row
        self.db.executescript("""
        CREATE TABLE missions(id INTEGER PRIMARY KEY, plan TEXT, plan_revision INTEGER, state TEXT, result TEXT, updated_at TEXT);
        CREATE TABLE waypoints(mission_id INTEGER,id INTEGER,sequence_no INTEGER,payload TEXT,PRIMARY KEY(mission_id,id));
        CREATE TABLE collection_attempts(mission_id INTEGER,sensor_node_id INTEGER,attempt_no INTEGER,payload TEXT,synced INTEGER DEFAULT 0,PRIMARY KEY(mission_id,sensor_node_id,attempt_no));
        CREATE TABLE recovery_journal(id INTEGER PRIMARY KEY,mission_id INTEGER,state TEXT,details TEXT,created_at TEXT);
        CREATE TABLE telemetry(id INTEGER PRIMARY KEY,mission_id INTEGER,payload TEXT,state TEXT DEFAULT 'PENDING');
        """)

    @contextmanager
    def transaction(self):
        with self.db:
            yield self.db

    def execute(self, sql, params=()):
        with self.db:
            return self.db.execute(sql, params)

    def query(self, sql, params=()):
        return self.db.execute(sql, params).fetchall()

    def check_space(self):
        pass


class Backend:
    root = "/api/device/gateways/2"
    gateway_id = 2

    def __init__(self, store):
        self.store, self.calls = store, []
        self.consume_error = False
        self.wrong_session = False

    def collection_targets(self):
        return [dict(sensorGatewayId=12, sensorGatewayCode='SG-12', sensorNodeId=8,
                     sensorNodeCode='NODE-8', farmId=1, zoneId=2)]

    def request(self, method, path, body=None):
        self.calls.append((method, path, body))
        if path.endswith("/next"):
            return mission()
        if path.endswith("/downloaded"):
            assert self.store.query("SELECT state FROM missions")[0][0] == "DOWNLOADED"
            return {"id": 7, "status": "SCHEDULED"}
        if "/launch/" in path:
            if path.endswith("/consume"):
                assert self.store.query("SELECT state FROM missions")[0][0] == "CONSUME_INTENT"
                if self.consume_error:
                    raise TimeoutError("lost response")
            return {"state": "START_ACCEPTED" if path.endswith("/consume") else "READY_TO_START",
                    "session": "bad" if self.wrong_session else body["session"], "planRevision": 4}
        raise AssertionError(path)


class Safety:
    ground_test = False
    airborne_possible = False

    def __init__(self, store):
        self.store, self.actions = store, []

    def prepare(self):
        self.actions.append("prepare")

    def preflight(self):
        self.actions.append("preflight")

    def set_position_guard(self, guard):
        pass

    def confirm_ground(self):
        self.airborne_possible = False

    def takeoff(self, owner, operator_confirmed=False):
        assert self.store.query("SELECT state FROM missions")[0][0] == "TAKEOFF_INTENT"
        assert operator_confirmed
        self.airborne_possible = True
        self.actions.append("takeoff")

    def altitude(self, owner, cm):
        self.actions.append(("altitude", cm))

    def move(self, owner, direction, cm):
        self.actions.append((direction, cm))

    def hold(self, owner, seconds):
        pass

    def land(self, owner):
        self.actions.append("land")
        self.airborne_possible = False

    def recover(self):
        self.airborne_possible = True

    def snapshot(self):
        return {"h": 100, "tof": 100, "bat": 90, "vgz": 0}


def engine():
    store = MemoryStore()
    backend, safety = Backend(store), Safety(store)
    auth = AuthorizedCollectionTargets(backend, [dict(deviceCode='NODE-8', token='fixture',
        sourceGatewayId=12, farmId=1, zoneId=2)], store=store)
    return MissionEngine(store, backend, safety, authorization=auth), store, backend, safety
