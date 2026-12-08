"""Online-only, durable ground execution; no aircraft calls or flight evidence."""
from datetime import datetime, timezone
import json
import time

from gateway.backend.targets import CollectionAuthorizationError
from gateway.missions.engine import MissionError


class GroundCollection:
    def __init__(self, engine, *, clock=lambda: datetime.now(timezone.utc)):
        self.engine, self.store, self.backend = engine, engine.store, engine.backend
        self.clock = clock

    def active(self):
        rows = self.store.query("SELECT * FROM missions WHERE state NOT IN ('REPORTED','RETIRED','COMPLETED','FAILED','CANCELLED')")
        ground = [row for row in rows if json.loads(row['plan']).get('executionMode') == 'GROUND_COLLECTION']
        if ground and len(rows) != 1:
            raise MissionError('multiple active missions require reconciliation')
        return ground[0] if ground else None

    def _state(self, row):
        state = self.backend.request('GET', self.backend.root + f"/missions/{row['id']}")
        if (not isinstance(state, dict) or type(state.get('id')) is not int or state.get('id') != row['id'] or
                state.get('executionMode') != 'GROUND_COLLECTION' or
                type(state.get('planRevision')) is not int or state['planRevision'] != row['plan_revision']):
            self.engine._state(row['id'], 'GROUND_BLOCKED', 'revision, identity or mode changed; preserve pending data')
            raise MissionError('GROUND_STATE_MISMATCH')
        return state

    def _pending(self, mission_id):
        return (self.store.query('SELECT 1 FROM measurements WHERE mission_id=? AND synced=0 LIMIT 1', (mission_id,)) or
                self.store.query('SELECT 1 FROM collection_attempts WHERE mission_id=? AND synced=0 LIMIT 1', (mission_id,)) or
                self.store.query("SELECT 1 FROM outbox WHERE mission_id=? AND kind='sync' AND state<>'DONE' LIMIT 1", (mission_id,)))

    def step(self):
        row = self.active()
        if row is None:
            return False
        # A disabled feature retains its journal and blocks unscoped collection too.
        if not self.engine.ground_collection_enabled:
            return True
        if row['state'] == 'DOWNLOADED':
            return True
        plan = json.loads(row['plan'])
        state = self._state(row)
        if state.get('status') in ('CANCELLED', 'FAILED', 'COMPLETED'):
            if self._pending(row['id']):
                self.engine._state(row['id'], 'GROUND_BLOCKED', 'backend terminal; pending data retained for reconciliation')
            else:
                with self.store.transaction() as db:
                    db.execute("UPDATE missions SET state='REPORTED',result=?,updated_at=? WHERE id=?",
                               (json.dumps({'status': state['status']}), self.clock().isoformat(), row['id']))
                    db.execute("UPDATE outbox SET state='DONE',response=?,error=NULL WHERE mission_id=? AND kind='result'",
                               (json.dumps(state), row['id']))
            return True
        if row['state'] == 'RESULT_PENDING':
            return True
        if row['state'] == 'GROUND_BLOCKED':
            # Identity/revision uncertainty requires explicit investigation, never a new mission.
            return True
        if not self.engine.collector.clock_is_synced():
            raise MissionError('GROUND_CLOCK_NOT_SYNCHRONIZED')
        now = self.clock()
        start = datetime.fromisoformat(plan['scheduledStartAt'].replace('Z', '+00:00'))
        end = datetime.fromisoformat(plan['scheduledEndAt'].replace('Z', '+00:00'))
        if state.get('status') == 'SCHEDULED':
            if row['state'] not in ('READY', 'GROUND_STARTING'):
                self.engine._state(row['id'], 'GROUND_BLOCKED', 'running mission reverted to scheduled')
                return True
            if now < start:
                return row['state'] != 'READY'  # No running mission yet; ordinary authorized collection may continue.
            if now >= end:
                self.engine._state(row['id'], 'GROUND_BLOCKED', 'start window expired before backend accepted start')
                return True
            self.engine._authorize(plan)
            self.engine._state(row['id'], 'GROUND_STARTING', 'durable ground start intent')
            state = self.backend.request('POST', self.backend.root + f"/missions/{row['id']}/ground/start",
                                         {'planRevision': row['plan_revision']})
            if (not isinstance(state, dict) or type(state.get('id')) is not int or state.get('id') != row['id'] or
                    type(state.get('planRevision')) is not int or state.get('planRevision') != row['plan_revision'] or state.get('executionMode') != 'GROUND_COLLECTION'):
                raise MissionError('GROUND_START_ACK_MISMATCH')
        if state.get('status') != 'RUNNING':
            raise MissionError('GROUND_NOT_RUNNING')
        try:
            started = datetime.fromisoformat(state['startedAt'].replace('Z', '+00:00'))
            if started.tzinfo is None or not start <= started < end or started > self.clock():
                raise ValueError('invalid ground start timestamp')
        except (KeyError, ValueError, TypeError, AttributeError) as exc:
            raise MissionError('GROUND_START_TIME_MISMATCH') from exc
        self.engine._state(row['id'], 'EXECUTING', 'backend confirms ground execution')
        # Use current authority before each target. Collector checks again before every fetch.
        self.engine._authorize(plan)
        for target in plan['targets']:
            if self.store.query('SELECT 1 FROM collection_attempts WHERE mission_id=? AND sensor_node_id=?',
                                (row['id'], target['sensorNodeId'])):
                continue
            self._collect(row, target, end)
            return True
        outcomes = [json.loads(item['payload']) for item in self.store.query(
            'SELECT payload FROM collection_attempts WHERE mission_id=?', (row['id'],))]
        if self._pending(row['id']):
            return True
        result = {'status': 'COMPLETED' if all(item['status'] == 'SUCCESS' for item in outcomes) else 'FAILED'}
        with self.store.transaction() as db:
            db.execute("UPDATE missions SET result=?,state='RESULT_PENDING',updated_at=? WHERE id=?",
                       (json.dumps(result), self.clock().isoformat(), row['id']))
        return True

    def _collect(self, row, target, end):
        mission_id, node_id = row['id'], target['sensorNodeId']
        intent = self.store.query('SELECT * FROM ground_attempt_intents WHERE mission_id=? AND sensor_node_id=?',
                                  (mission_id, node_id))
        now = self.clock()
        if not intent and now >= end:
            self._outcome(mission_id, node_id, None, 0, 'SKIPPED', 'GROUND_WINDOW_EXPIRED')
            return
        if not intent:
            self.store.execute('INSERT INTO ground_attempt_intents VALUES(?,?,1,?)', (mission_id, node_id, now.isoformat()))
            started_at = now.isoformat()
        else:
            started_at = intent[0]['started_at']
        status, error = 'SUCCESS', None
        try:
            remaining = (end - now).total_seconds()
            if remaining <= 0:
                raise TimeoutError('Ground collection window expired')
            self.engine.collector.collect(target['deviceCode'], mission_id=mission_id,
                                          deadline=time.monotonic() + remaining)
        except CollectionAuthorizationError:
            # Revocation/WAN loss is not proof of a sensor failure. Retain intent and data.
            raise
        except TimeoutError:
            status, error = 'TIMEOUT', 'SENSOR_TIMEOUT'
        except (ValueError, OSError) as exc:
            status, error = 'FAILED', 'SENSOR_' + type(exc).__name__.upper()
        stored = self.store.query('SELECT payload,collected_at FROM measurements WHERE mission_id=? AND device_code=?',
                                  (mission_id, target['deviceCode']))
        count = len(stored)
        if status == 'SUCCESS' and count and not any(self._has_reading(item) for item in stored):
            status, error = 'FAILED', 'NO_VALID_READINGS'
        if status == 'SUCCESS' and count == 0:
            status, error = 'SKIPPED', 'NO_NEW_RECORDS'
        self._outcome(mission_id, node_id, started_at, count, status, error)

    @staticmethod
    def _has_reading(row):
        from gateway.backend.delivery import FIELDS
        record = json.loads(row['payload'])
        measured = record.get('measuredAt')
        if (record.get('timeSynced') is not True or type(measured) is not int or
                not 1577836800 <= measured <= 4102444800 or
                measured > datetime.fromisoformat(row['collected_at'].replace('Z', '+00:00')).timestamp()):
            return False
        if record.get('schemaVersion', 1) == 2:
            return any(point.get('value') is not None for point in record['measurements'])
        return any(record.get(field) is not None for field in FIELDS)

    def _outcome(self, mission_id, node_id, started_at, count, status, error):
        payload = {'sensorNodeId': node_id, 'attemptNo': 1, 'recordsReceived': count, 'status': status,
                   'startedAt': started_at, 'finishedAt': self.clock().isoformat(),
                   'errorCode': error, 'errorMessage': error}
        self.store.execute('INSERT INTO collection_attempts(mission_id,sensor_node_id,attempt_no,payload) VALUES(?,?,1,?)',
                           (mission_id, node_id, json.dumps(payload)))
