"""Backend-compatible plans and durable, explicitly authorized mission execution."""

import copy
from datetime import datetime, timezone
import math
import json
import logging
import secrets
import threading
from gateway.network.http import HttpError
from gateway.aircraft.safety import AircraftUnavailable


LOG = logging.getLogger(__name__)


class MissionError(RuntimeError):
    pass


def _integer(value, minimum=1):
    if type(value) is not int or value < minimum:
        raise MissionError("invalid integer in mission")
    return value


def _number(value):
    try:
        valid = type(value) in (float, int) and math.isfinite(value)
    except OverflowError:
        valid = False
    if not valid:
        raise MissionError("finite numeric waypoint value required")
    return value


def validate_plan(plan, gateway_id):
    if not isinstance(plan, dict):
        raise MissionError("mission object required")
    result = copy.deepcopy(plan)
    mode = result.get("executionMode", "UAV_FLIGHT")
    if mode not in ("UAV_FLIGHT", "GROUND_COLLECTION"):
        raise MissionError("unsupported mission execution mode")
    ground = mode == "GROUND_COLLECTION"
    for key in (("id", "gatewayId") if ground else ("id", "uavId", "gatewayId")):
        _integer(result.get(key))
    if result["gatewayId"] != gateway_id or result.get("status") != "SCHEDULED":
        raise MissionError("mission gateway or scheduled status mismatch")
    name = result.get("name")
    if not isinstance(name, str) or not name.strip() or len(name) > 150 or any(ord(c) < 32 for c in name):
        raise MissionError("invalid mission name")
    _integer(result.get("planRevision"), 0)
    try:
        start, end = (datetime.fromisoformat(result[k].replace("Z", "+00:00"))
                      for k in ("scheduledStartAt", "scheduledEndAt"))
        if start.tzinfo is None or end.tzinfo is None or start >= end:
            raise ValueError()
    except (KeyError, ValueError, TypeError, AttributeError) as exc:
        raise MissionError("valid UTC-aware mission schedule required") from exc
    waypoints, targets = result.get("waypoints"), result.get("targets")
    if ground and (result.get('uavId') is not None or waypoints != []):
        raise MissionError('ground plans must not contain a UAV or flight waypoints')
    if not isinstance(waypoints, list) or not (0 if ground else 1) <= len(waypoints) <= 1000:
        raise MissionError("one to 1000 waypoints required")
    if not isinstance(targets, list) or not 1 <= len(targets) <= 1000:
        raise MissionError("one to 1000 collection targets required")
    ids, sequences = set(), set()
    for waypoint in waypoints:
        if not isinstance(waypoint, dict):
            raise MissionError("waypoint object required")
        ident, sequence = _integer(waypoint.get("id")), _integer(waypoint.get("sequenceNo"))
        if ident in ids or sequence in sequences:
            raise MissionError("duplicate waypoint identity or sequence")
        ids.add(ident)
        sequences.add(sequence)
        # Validate the downloaded envelope, not a flight envelope for an unknown aircraft.
        local = (waypoint.get('localX'), waypoint.get('localY'))
        geo = (waypoint.get('latitude'), waypoint.get('longitude'))
        if any(v is not None for v in local):
            for value in local:
                _number(value)
        elif not all(v is not None for v in geo):
            raise MissionError('waypoint coordinates required')
        if any(v is not None for v in geo):
            if not -90 <= _number(geo[0]) <= 90 or not -180 <= _number(geo[1]) <= 180:
                raise MissionError('invalid geographic waypoint')
        if _number(waypoint.get('altitudeM')) < 0:
            raise MissionError('negative altitude')
        hold = waypoint.get('plannedHoldSeconds')
        waypoint['plannedHoldSeconds'] = 0 if hold is None else _integer(hold, 0)
        action = waypoint.get('actionType')
        if not isinstance(action, str) or not action or len(action) > 50 or any(ord(c) < 32 for c in action):
            raise MissionError('invalid waypoint action')
    node_ids, codes = set(), set()
    for target in targets:
        if not isinstance(target, dict):
            raise MissionError("target object required")
        node = _integer(target.get("sensorNodeId"))
        waypoint_id = target.get("waypointId") if ground else _integer(target.get("waypointId"))
        if ground and (waypoint_id is not None or target.get('waypointSequenceNo') is not None):
            raise MissionError('ground targets must not reference flight waypoints')
        code = target.get("deviceCode")
        if not isinstance(code, str) or not code.strip() or len(code.encode()) > 64 or any(ord(c) < 32 for c in code):
            raise MissionError("target device identity required")
        if node in node_ids or code in codes or (waypoint_id is not None and waypoint_id not in ids):
            raise MissionError("duplicate target or unknown waypoint")
        node_ids.add(node)
        codes.add(code)
    for waypoint in waypoints:
        has_target = any(t["waypointId"] == waypoint["id"] for t in targets)
        if has_target != (waypoint["actionType"] in ("COLLECT", "COLLECT_SENSOR")):
            raise MissionError("targets must map exactly to COLLECT waypoints")
    result["waypoints"].sort(key=lambda w: w["sequenceNo"])
    return result


class MissionEngine:
    def __init__(self, store, backend, safety, collector=None, video=None, *, uav_id=None, authorization=None, ground_collection_enabled=False):
        self.store, self.backend, self.safety = store, backend, safety
        self.collector, self.video = collector, video
        self.uav_id = uav_id
        self.authorization = authorization
        self.ground_collection_enabled = ground_collection_enabled
        self.session = secrets.token_hex(16)
        self._lock = threading.RLock()

    def _active(self):
        rows = self.store.query("SELECT * FROM missions WHERE state NOT IN ('COMPLETED','FAILED','CANCELLED','REPORTED','RETIRED') ORDER BY id")
        if len(rows) != 1:
            raise MissionError("exactly one active mission required")
        return rows[0]

    def _state(self, mission_id, state, details="", *, expected=None):
        LOG.info("MISSION_STATE mission=%s state=%s details=%s", mission_id, state, details)
        now = datetime.now(timezone.utc).isoformat()
        with self.store.transaction() as db:
            updated = db.execute("UPDATE missions SET state=?,updated_at=? WHERE id=? AND (? IS NULL OR state=?)",
                                 (state, now, mission_id, expected, expected))
            if not updated.rowcount:
                raise MissionError("concurrent mission transition rejected")
            db.execute("INSERT INTO recovery_journal(mission_id,state,details,created_at) VALUES(?,?,?,?)",
                       (mission_id, state, details, now))

    def _validate(self, payload):
        plan = validate_plan(payload, self.backend.gateway_id)
        if plan.get("executionMode") != "GROUND_COLLECTION" and self.uav_id is not None and plan["uavId"] != self.uav_id:
            raise MissionError("mission belongs to another UAV")
        return plan

    def download(self):
        with self._lock:
            rows = self.store.query("SELECT * FROM missions WHERE state NOT IN ('COMPLETED','FAILED','CANCELLED','REPORTED','RETIRED')")
            if rows and (len(rows) != 1 or rows[0]["state"] not in ("READY", "DOWNLOADED")):
                raise MissionError("active or unresolved mission retained")
            if self.safety.airborne_possible:
                raise MissionError("possible flight blocks downloads")
            payload = self.backend.request("GET", self.backend.root + "/missions/next")
            if payload is None:
                self._authorize(None)
                if rows:
                    self._state(rows[0]['id'], 'RETIRED', 'backend no longer offers unconsumed plan')
                return None
            plan = self._validate(payload)
            if plan.get("executionMode") == "GROUND_COLLECTION" and not self.ground_collection_enabled:
                raise MissionError("GROUND_COLLECTION_DISABLED")
            self._authorize(plan)
            if rows and rows[0]["id"] != plan["id"]:
                self._state(rows[0]['id'], 'RETIRED', 'backend offers another unconsumed plan')
            old = self.store.query("SELECT state FROM missions WHERE id=?", (plan["id"],))
            if old and old[0]["state"] not in ("READY", "DOWNLOADED", "RETIRED"):
                raise MissionError("processed mission cannot be replayed")
            self.store.check_space()
            now = datetime.now(timezone.utc).isoformat()
            with self.store.transaction() as db:
                if db.execute("SELECT 1 FROM missions WHERE state NOT IN ('READY','DOWNLOADED','REPORTED','RETIRED','COMPLETED','FAILED','CANCELLED') OR (id<>? AND state IN ('READY','DOWNLOADED'))", (plan["id"],)).fetchone():
                    raise MissionError("another operation reserved this mission")
                db.execute("INSERT INTO missions(id,plan,plan_revision,state,updated_at) VALUES(?,?,?,'DOWNLOADED',?) "
                           "ON CONFLICT(id) DO UPDATE SET plan=excluded.plan,plan_revision=excluded.plan_revision,state='DOWNLOADED',updated_at=excluded.updated_at",
                           (plan["id"], json.dumps(plan, allow_nan=False), plan["planRevision"], now))
                db.execute("DELETE FROM waypoints WHERE mission_id=?", (plan["id"],))
                for waypoint in plan["waypoints"]:
                    db.execute("INSERT INTO waypoints(mission_id,id,sequence_no,payload) VALUES(?,?,?,?)",
                               (plan["id"], waypoint["id"], waypoint["sequenceNo"], json.dumps(waypoint)))
                db.execute("INSERT INTO recovery_journal(mission_id,state,details,created_at) VALUES(?,'DOWNLOADED','plan committed before acknowledgment',?)", (plan["id"], now))
            body = {"planRevision": plan["planRevision"]} if plan.get("executionMode") == "GROUND_COLLECTION" else None
            response = self.backend.request("POST", self.backend.root + f"/missions/{plan['id']}/downloaded", body)
            if not isinstance(response, dict) or response.get("id") != plan["id"] or response.get("status") != "SCHEDULED":
                raise MissionError("download acknowledgment mismatch")
            if body is not None and (type(response.get("id")) is not int or type(response.get("planRevision")) is not int or response.get("planRevision") != plan["planRevision"] or response.get("executionMode") != "GROUND_COLLECTION"):
                raise MissionError("ground download revision or mode mismatch")
            self._state(plan["id"], "READY", expected="DOWNLOADED")
            return plan

    def _authorize(self, plan):
        if self.authorization is None:
            raise MissionError('COLLECTION_AUTHORITY_NOT_CONFIGURED')
        try:
            if plan is None:
                self.authorization.refresh()
            else:
                self.authorization.require_plan(plan)
        except ValueError as exc:
            raise MissionError(str(exc)) from exc

    def _launch_request(self, row, action):
        response = self.backend.request("POST", self.backend.root + f"/missions/{row['id']}/launch/{action}",
                                        {"session": self.session, "planRevision": row["plan_revision"]})
        if not isinstance(response, dict) or type(response.get("planRevision")) is not int or response["planRevision"] != row["plan_revision"]:
            raise MissionError("launch session or plan revision mismatch")
        if response.get("state") not in ("CONSUMED", "MISSED", "TERMINAL") and response.get("session") != self.session:
            raise MissionError("launch session mismatch")
        return response

    def ready(self):
        with self._lock:
            row = self._active()
            if row["state"] != "READY" or self.safety.airborne_possible:
                raise MissionError("mission is not ready")
            plan = self._validate(json.loads(row["plan"]))
            if plan.get("executionMode") == "GROUND_COLLECTION":
                raise MissionError("ground missions do not use aircraft readiness")
            self._authorize(plan)
            self.safety.prepare()
            self.safety.preflight()
            self.store.check_space()
            try:
                response = self._launch_request(row, "ready")
            except HttpError as exc:
                if exc.status != 409 or getattr(exc, "code", None) != "PLAN_CHANGED_DOWNLOAD_AGAIN":
                    raise
                self.download()
                return {"state": "PLAN_CHANGED_DOWNLOAD_AGAIN"}
            if response.get("state") == "CONSUMED":
                self._state(row["id"], "RECOVERY_REQUIRED", "launch already consumed")
                self.safety.recover()
                raise MissionError("launch already consumed")
            if response.get("state") in ("TERMINAL", "MISSED"):
                self._state(row["id"], "RETIRED", "backend confirms plan no longer executable")
            return response

    def launch(self, operator_confirmed=False):
        with self._lock:
            if operator_confirmed is not True or self.safety.ground_test:
                raise MissionError("explicit operator confirmation and flight mode required")
            row = self._active()
            if row["state"] != "READY":
                raise MissionError("mission is not ready")
            plan = self._validate(json.loads(row["plan"]))
            if self.ready().get("state") != "READY_TO_START":
                raise MissionError("backend launch is not approved and due")
            self.store.check_space()
            self.safety.preflight()
            self._authorize(plan)
            self._state(row["id"], "CONSUME_INTENT", expected="READY")
            try:
                if self._launch_request(row, "consume").get("state") != "START_ACCEPTED":
                    raise MissionError("launch was not accepted")
            except Exception as exc:
                try:
                    self._state(row["id"], "RECOVERY_REQUIRED", "consume response uncertain; operator reconciliation required")
                finally:
                    self.safety.recover()
                raise MissionError("uncertain consume; automatic retry prohibited") from exc
            return self._execute(plan)

    def _execute(self, plan):
        # No replacement aircraft executor exists. If a consume was ever accepted,
        # retain uncertainty; never manufacture completed waypoints or a landing.
        self.safety.recover()
        self._state(plan['id'], 'RECOVERY_REQUIRED', 'AIRCRAFT_CONTROLLER_NOT_CONFIGURED')
        raise AircraftUnavailable()

    def _finish(self, plan, result):
        mission_id = plan["id"]
        for target in plan["targets"]:
            if not self.store.query("SELECT 1 FROM collection_attempts WHERE mission_id=? AND sensor_node_id=?", (mission_id, target["sensorNodeId"])):
                self._outcome(mission_id, target["sensorNodeId"], 0, "SKIPPED")
        with self.store.transaction() as db:
            db.execute("UPDATE missions SET result=?,state='RESULT_PENDING',updated_at=? WHERE id=?",
                       (json.dumps(result), datetime.now(timezone.utc).isoformat(), mission_id))

    def _outcome(self, mission_id, node_id, count, status):
        payload = {"sensorNodeId": node_id, "attemptNo": 1, "recordsReceived": count, "status": status}
        self.store.execute("INSERT INTO collection_attempts(mission_id,sensor_node_id,attempt_no,payload) VALUES(?,?,1,?)",
                           (mission_id, node_id, json.dumps(payload)))

    def recover(self):
        with self._lock:
            rows = self.store.query("SELECT id,state,plan FROM missions WHERE state NOT IN ('READY','DOWNLOADED','RESULT_PENDING','COMPLETED','FAILED','CANCELLED','REPORTED','RETIRED')")
            flight_rows = [row for row in rows if json.loads(row["plan"]).get("executionMode") != "GROUND_COLLECTION"]
            for row in flight_rows:
                self._state(row["id"], "RECOVERY_REQUIRED", "restart does not resume flight")
            if flight_rows:
                self.safety.recover()
            return [row["id"] for row in flight_rows]

    def reconcile(self, mission_id, operator_confirmed=False):
        with self._lock:
            row = self._active()
            if row["id"] != mission_id or operator_confirmed is not True or row["state"] != "RECOVERY_REQUIRED":
                raise MissionError("inspect aircraft on the ground before reconciling the matching recovery mission")
            self.safety.confirm_ground()
            plan = self._validate(json.loads(row["plan"]))
            # Consume may never have arrived: cancellation is legal from both SCHEDULED and RUNNING.
            result = {"status": "CANCELLED", "reason": "OPERATOR_RECONCILED_RECOVERY", "completedWaypoints": 0}
            self._finish(plan, result)
            return result

    def cancel(self, mission_id, reason):
        with self._lock:
            row = self._active()
            if row['id'] != mission_id or row['state'] not in ('READY','DOWNLOADED') or self.safety.airborne_possible:
                raise MissionError('only an unconsumed grounded mission can be cancelled locally')
            if not isinstance(reason,str) or not reason.strip() or len(reason)>500 or '\0' in reason:
                raise MissionError('a bounded cancellation reason is required')
            result = {'status':'CANCELLED','reason':reason}
            self.store.execute("UPDATE missions SET state='RESULT_PENDING',result=? WHERE id=?",
                               (json.dumps(result),mission_id))
            return result
