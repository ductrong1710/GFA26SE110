from contextlib import contextmanager
from datetime import datetime, timedelta, timezone
import copy
import json
from unittest.mock import Mock

import pytest

from gateway.backend.delivery import BackendClient, SyncWorker, ResultWorker
from gateway.backend.targets import AuthorizedCollectionTargets, CollectionAuthorizationError
from gateway.missions.engine import MissionEngine, MissionError, validate_plan
from gateway.missions.ground import GroundCollection
from gateway.sensors.collection import Collector, RegistrationRegistry
from gateway.storage.database import Store
from mocks.backend import BackendMock
from mocks.sensor import SensorMock, LoopbackSensorHttp, mock_server, serving
from tests.helpers.mission_fixtures import Safety


class GroundBackend(BackendMock):
    def __init__(self):
        super().__init__()
        self.plan.update(executionMode='GROUND_COLLECTION', uavId=None, waypoints=[])
        self.plan['targets'][0].update(waypointId=None, waypointSequenceNo=None)
        self.plan['scheduledStartAt'] = (datetime.now(timezone.utc) - timedelta(seconds=5)).isoformat()
        self.downloaded = False
        self.calls = []
        self.started_at = None
        self.lose_start = self.lose_sync = self.lose_complete = False
        self.reject = False
        self.start_calls = 0

    def state(self):
        return dict(id=7, status=self.status, planRevision=self.plan['planRevision'], executionMode='GROUND_COLLECTION',
                    startedAt=self.started_at, completedAt=None, failureReason=None)

    def request(self, method, path, headers, body):
        self.calls.append((method, path, copy.deepcopy(body)))
        if headers.get('X-Gateway-Code') != self.code or headers.get('X-Api-Key') != self.key:
            return 401, {'success': False}
        def ok(data):
            return 200, {'success': True, 'data': data}
        if path == self.root + '/missions/7' and method == 'GET':
            return ok(self.state())
        if path.endswith('/downloaded'):
            if body != {'planRevision': self.plan['planRevision']}:
                return 409, {'success': False}
            self.downloaded = True
            return ok(self.state())
        if path.endswith('/ground/start'):
            if not self.downloaded or body != {'planRevision': self.plan['planRevision']}:
                return 409, {'success': False}
            self.start_calls += 1
            self.status, self.started_at = 'RUNNING', datetime.now(timezone.utc).isoformat()
            if self.lose_start:
                self.lose_start = False
                raise TimeoutError('Lost start response')
            return ok(self.state())
        if path.endswith('/sync'):
            assert body['planRevision'] == self.plan['planRevision']
            response = super().request(method, path, headers, body)
            if self.lose_sync:
                self.lose_sync = False
                raise TimeoutError('Lost sync ACK')
            if self.reject:
                response = copy.deepcopy(response)
                response[1]['data']['records'][0]['status'] = 'REJECTED'
            return response
        if path.endswith('/complete'):
            assert body == {'planRevision': self.plan['planRevision']}
            assert self.attempts
            self.status = 'COMPLETED' if all(a['status'] == 'SUCCESS' for a in self.attempts.values()) else 'FAILED'
            if self.lose_complete:
                self.lose_complete = False
                raise TimeoutError('Lost completion ACK')
            return ok(self.state())
        if path.endswith('/cancel'):
            assert body['planRevision'] == self.plan['planRevision']
            self.status = 'CANCELLED'
            return ok(self.state())
        assert '/launch/' not in path and path != '/api/device/telemetry'
        return super().request(method, path, headers, body)


class LocalBackend(BackendClient):
    def __init__(self, fixture):
        super().__init__('https://unused.example.test', 2, fixture.code, fixture.key)
        self.fixture = fixture

    def request(self, method, path, body=None):
        # Backend fixture is in-process; only ESP transport below binds ephemeral loopback.
        status, response = self.fixture.request(method, path, self._headers, body)
        if status != 200:
            from gateway.network.http import HttpError
            raise HttpError(status)
        return response['data']


@contextmanager
def setup_ground(tmp_path, *, records=True):
    store = Store(tmp_path / 'ground.db', min_free_bytes=0)
    sensor, backend = SensorMock(), GroundBackend()
    if not records:
        sensor.records.clear()
    registry = RegistrationRegistry(store, [sensor.device], '127.0.0.0/8')
    registry.register(sensor.headers, sensor.registration, '127.0.0.1')
    client = LocalBackend(backend)
    auth = AuthorizedCollectionTargets(client, [sensor.device], store=store)
    safety = Safety(store)
    with serving(mock_server(sensor.request)) as url:
        collector = Collector(store, registry, LoopbackSensorHttp(url), authorization=auth)
        engine = MissionEngine(store, client, safety, collector, authorization=auth, ground_collection_enabled=True)
        runner = GroundCollection(engine)
        try:
            yield runner, engine, store, sensor, backend, client, safety
        finally:
            store.close()


def state(store):
    return store.query('SELECT state FROM missions')[0][0]


def outcome(store):
    return json.loads(store.query('SELECT payload FROM collection_attempts')[0][0])


def sync_all(store, client):
    worker = SyncWorker(store, client)
    for _ in range(10):
        if not worker.run_once(now=10**12):
            break


def test_ground_download_collect_sync_complete_without_aircraft(tmp_path):
    with setup_ground(tmp_path) as (runner, engine, store, sensor, backend, client, safety):
        plan = engine.download()
        assert state(store) == 'READY' and backend.downloaded and not plan['waypoints']
        assert runner.step()
        assert state(store) == 'EXECUTING'
        assert not sensor.records
        assert outcome(store)['status'] == 'SUCCESS' and outcome(store)['recordsReceived'] == 2
        assert all(r['mission_id'] == 7 and r['node_acked'] for r in store.query('SELECT * FROM measurements'))
        runner.step()
        assert store.query('SELECT result FROM missions')[0][0] is None
        assert SyncWorker(store, client).run_once(now=1)
        first = backend.calls[-1][2]
        assert first['missionId'] == 7 and first['planRevision'] == 1 and not first['collectionResults']
        assert first['unresolvedRecords'][0]['collectedAt']
        assert first['unresolvedRecords'][0]['payload']['measuredAt'] == 0
        assert SyncWorker(store, client).run_once(now=2)
        runner.step()
        assert state(store) == 'RESULT_PENDING'
        assert ResultWorker(store, client).run_once(now=3)
        assert state(store) == 'REPORTED' and backend.status == 'COMPLETED'
        assert safety.actions == [] and not safety.airborne_possible
        assert not store.query('SELECT * FROM telemetry')
        assert backend.consumes == 0


@pytest.mark.parametrize('failure,expected', [(TimeoutError('offline'), 'TIMEOUT'), (ValueError('Node is offline'), 'FAILED')])
def test_ground_failure_is_truthful_and_completes_as_failed(tmp_path, failure, expected):
    with setup_ground(tmp_path) as (runner, engine, store, _, backend, client, safety):
        engine.download()
        engine.collector.collect = Mock(side_effect=failure)
        runner.step()
        assert outcome(store)['status'] == expected and outcome(store)['recordsReceived'] == 0
        sync_all(store, client)
        runner.step()
        assert ResultWorker(store, client).run_once(now=10**12)
        assert backend.status == 'FAILED' and state(store) == 'REPORTED' and not safety.actions


def test_empty_sensor_is_skipped_not_success(tmp_path):
    with setup_ground(tmp_path, records=False) as (runner, engine, store, _, backend, client, _):
        engine.download()
        runner.step()
        assert outcome(store)['status'] == 'SKIPPED'
        assert outcome(store)['errorCode'] == 'NO_NEW_RECORDS'
        sync_all(store, client)
        runner.step()
        assert ResultWorker(store, client).run_once(now=10**12)
        assert backend.status == 'FAILED'


def test_unsynced_sensor_time_is_archived_without_false_success(tmp_path):
    with setup_ground(tmp_path) as (runner, engine, store, sensor, backend, client, _):
        sensor.records.pop('SENSOR-001-2')
        engine.download()
        runner.step()
        assert outcome(store)['status'] == 'FAILED' and outcome(store)['errorCode'] == 'NO_VALID_READINGS'
        sync_all(store, client)
        runner.step()
        assert ResultWorker(store, client).run_once(now=10**12)
        assert backend.status == 'FAILED' and backend.archives and not backend.readings


def test_lost_start_and_sync_ack_recover_without_duplicates(tmp_path):
    with setup_ground(tmp_path) as (runner, engine, store, _, backend, client, safety):
        engine.download()
        backend.lose_start = True
        with pytest.raises(TimeoutError):
            runner.step()
        assert state(store) == 'GROUND_STARTING'
        assert engine.recover() == [] and not safety.airborne_possible
        GroundCollection(engine).step()
        assert backend.start_calls == 1 and outcome(store)['status'] == 'SUCCESS'
        backend.lose_sync = True
        worker = SyncWorker(store, client)
        assert not worker.run_once(now=1)
        frozen = store.query("SELECT payload FROM outbox WHERE kind='sync'")[0][0]
        assert worker.run_once(now=10**12)
        assert store.query("SELECT payload FROM outbox WHERE kind='sync'")[0][0] == frozen
        assert len(backend.readings) == 2 and len(backend.archives) == 1
        sync_all(store, client)
        runner.step()
        backend.lose_complete = True
        assert not ResultWorker(store, client).run_once(now=10**12)
        assert state(store) == 'RESULT_PENDING'
        GroundCollection(engine).step()
        assert state(store) == 'REPORTED'
        assert store.query("SELECT state FROM outbox WHERE kind='result'")[0][0] == 'DONE'


def test_rejected_data_prevents_outcomes_and_completion(tmp_path):
    with setup_ground(tmp_path) as (runner, engine, store, _, backend, client, _):
        engine.download(); runner.step()
        backend.reject = True
        assert not SyncWorker(store, client).run_once(now=1)
        runner.step()
        assert state(store) == 'EXECUTING'
        assert not ResultWorker(store, client).run_once(now=2)
        assert not backend.attempts and store.query('SELECT 1 FROM measurements WHERE synced=0')
        assert not any(path.endswith('/complete') for _, path, _ in backend.calls)


@pytest.mark.parametrize('change', ['revision', 'cancel', 'revoke'])
def test_revision_cancel_or_revocation_blocks_sensor_io(tmp_path, change):
    with setup_ground(tmp_path) as (runner, engine, store, sensor, backend, client, _):
        engine.download()
        if change == 'revision':
            backend.plan['planRevision'] += 1
        elif change == 'cancel':
            backend.status = 'CANCELLED'
        else:
            backend.collection_targets = []
        if change == 'cancel':
            runner.step()
            assert state(store) == 'REPORTED'
        else:
            with pytest.raises((MissionError, CollectionAuthorizationError)):
                runner.step()
        assert len(sensor.records) == 2 and not store.query('SELECT * FROM measurements')
        assert backend.start_calls == 0


def test_cancel_after_data_ack_reconciles_pending_completion(tmp_path):
    with setup_ground(tmp_path) as (runner, engine, store, _, backend, client, _):
        engine.download(); runner.step(); sync_all(store, client); runner.step()
        assert state(store) == 'RESULT_PENDING'
        backend.status = 'CANCELLED'
        runner.step()
        assert state(store) == 'REPORTED'
        assert json.loads(store.query('SELECT result FROM missions')[0][0])['status'] == 'CANCELLED'
        assert not any(path.endswith('/complete') for _, path, _ in backend.calls)


def test_restart_after_record_saved_before_outcome_preserves_mission_identity(tmp_path):
    with setup_ground(tmp_path) as (runner, engine, store, sensor, backend, client, safety):
        engine.download()
        original = runner._outcome
        runner._outcome = Mock(side_effect=KeyboardInterrupt('service stopped after ACK'))
        with pytest.raises(KeyboardInterrupt):
            runner.step()
        assert not sensor.records and not store.query('SELECT * FROM collection_attempts')
        assert store.query('SELECT * FROM ground_attempt_intents')
        path = store.path
        store.close()
        # Reopen the same durable store for every collaborator, as a service restart does.
        store.__init__(path, min_free_bytes=0)
        engine.authorization.store = store
        runner._outcome = original
        assert engine.recover() == []
        runner.step()
        assert outcome(store)['recordsReceived'] == 2 and outcome(store)['status'] == 'SUCCESS'
        assert len(store.query('SELECT * FROM measurements')) == 2 and not safety.actions


def test_previous_unscoped_records_are_not_reassigned_or_counted(tmp_path):
    with setup_ground(tmp_path) as (runner, engine, store, sensor, _, _, _):
        raw = copy.deepcopy(sensor.records)
        assert engine.collector.collect('SENSOR-001') == 2
        sensor.records = raw  # Sensor lost ACK; original committed identity remains authoritative.
        engine.download(); runner.step()
        assert outcome(store)['recordsReceived'] == 0 and outcome(store)['status'] == 'SKIPPED'
        assert all(row['mission_id'] is None for row in store.query('SELECT * FROM measurements'))


def test_ground_opt_in_and_no_flight_waypoints_required(tmp_path):
    with setup_ground(tmp_path) as (runner, engine, store, _, backend, _, _):
        engine.ground_collection_enabled = False
        with pytest.raises(MissionError, match='DISABLED'):
            engine.download()
        assert not backend.downloaded and not store.query('SELECT * FROM missions')
        assert validate_plan(backend.plan, 2)['waypoints'] == []
        invalid = copy.deepcopy(backend.plan)
        invalid['executionMode'] = 'UAV_FLIGHT'
        with pytest.raises(MissionError):
            validate_plan(invalid, 2)
        invalid['executionMode'] = 'AUTOMATIC'
        with pytest.raises(MissionError):
            validate_plan(invalid, 2)


def test_ground_refuses_aircraft_ready_and_allows_background_before_schedule(tmp_path):
    with setup_ground(tmp_path) as (runner, engine, _, _, backend, _, safety):
        backend.plan['scheduledStartAt'] = (datetime.now(timezone.utc) + timedelta(seconds=30)).isoformat()
        engine.download()
        assert runner.step() is False
        with pytest.raises(MissionError, match='aircraft readiness'):
            engine.ready()
        assert safety.actions == [] and backend.start_calls == 0


@pytest.mark.parametrize('change', ['uav', 'waypoint', 'target_waypoint'])
def test_ground_rejects_disguised_flight_plan(tmp_path, change):
    backend = GroundBackend()
    if change == 'uav':
        backend.plan['uavId'] = 3
    elif change == 'waypoint':
        backend.plan['waypoints'] = [{'id': 1}]
    else:
        backend.plan['targets'][0]['waypointId'] = 1
    with pytest.raises(MissionError, match='ground'):
        validate_plan(backend.plan, 2)


@pytest.mark.parametrize('field,value', [('planRevision', True), ('id', True), ('startedAt', None)])
def test_ground_rejects_malformed_start_ack_without_sensor_read(tmp_path, field, value):
    with setup_ground(tmp_path) as (runner, engine, store, sensor, backend, _, _):
        engine.download()
        original = backend.request
        def malformed(method, path, headers, body):
            response = original(method, path, headers, body)
            if path.endswith('/ground/start'):
                response[1]['data'][field] = value
            return response
        backend.request = malformed
        with pytest.raises(MissionError):
            runner.step()
        assert len(sensor.records) == 2 and not store.query('SELECT * FROM measurements')


def test_partial_sensor_failure_retains_readings_but_not_success(tmp_path):
    with setup_ground(tmp_path) as (runner, engine, store, _, backend, client, _):
        engine.download()
        collect = engine.collector.collect
        def partial(*args, **kwargs):
            collect(*args, **kwargs)
            raise TimeoutError('Final ACK timed out')
        engine.collector.collect = partial
        runner.step()
        assert outcome(store)['status'] == 'TIMEOUT' and outcome(store)['recordsReceived'] == 2
        sync_all(store, client); runner.step()
        assert ResultWorker(store, client).run_once(now=10**12)
        assert backend.status == 'FAILED' and backend.readings


def test_expired_unread_target_is_skipped_without_fabricated_start(tmp_path):
    with setup_ground(tmp_path) as (runner, engine, store, sensor, backend, _, _):
        engine.download()
        backend.status, backend.started_at = 'RUNNING', datetime.now(timezone.utc).isoformat()
        runner.clock = lambda: datetime.fromisoformat(backend.plan['scheduledEndAt']) + timedelta(seconds=1)
        runner.step()
        assert outcome(store)['status'] == 'SKIPPED' and outcome(store)['startedAt'] is None
        assert outcome(store)['errorCode'] == 'GROUND_WINDOW_EXPIRED' and len(sensor.records) == 2


def test_runtime_routes_running_ground_exclusively(tmp_path):
    from gateway.core.runtime import Runtime
    with setup_ground(tmp_path) as (runner, engine, store, sensor, backend, _, _):
        engine.download()
        runtime = Runtime.__new__(Runtime)
        runtime.ground, runtime.collector, runtime.registry, runtime.offline = runner, engine.collector, engine.collector.registry, None
        runtime.store = store
        calls = Mock(wraps=engine.collector.collect)
        runtime.collector.collect = calls
        runtime._collect()
        assert calls.call_count == 1 and calls.call_args.kwargs['mission_id'] == 7
        assert backend.status == 'RUNNING' and not sensor.records


def test_mixed_target_results_wait_for_all_targets_and_fail_honestly(tmp_path):
    with setup_ground(tmp_path) as (runner, engine, store, _, backend, client, _):
        backend.plan['targets'].append(dict(id=6, sensorNodeId=9, deviceCode='OFFLINE-9', waypointId=None))
        backend.collection_targets.append(dict(sensorGatewayId=13, sensorGatewayCode='SG-13',
                                               sensorNodeId=9, sensorNodeCode='OFFLINE-9', farmId=1, zoneId=2))
        engine.authorization.trusted['OFFLINE-9'] = dict(deviceCode='OFFLINE-9', sourceGatewayId=13, farmId=1, zoneId=2)
        engine.download(); runner.step()
        assert len(store.query('SELECT * FROM collection_attempts')) == 1
        runner.step()
        results = [json.loads(row[0]) for row in store.query('SELECT payload FROM collection_attempts ORDER BY sensor_node_id')]
        assert [(row['status'], row['recordsReceived']) for row in results] == [('SUCCESS', 2), ('FAILED', 0)]
        sync_all(store, client); runner.step()
        assert ResultWorker(store, client).run_once(now=10**12) and backend.status == 'FAILED'


def test_expired_start_window_and_unsynchronized_clock_never_start(tmp_path):
    with setup_ground(tmp_path) as (runner, engine, store, sensor, backend, _, _):
        engine.download()
        engine.collector.clock_is_synced = lambda: False
        with pytest.raises(MissionError, match='CLOCK'):
            runner.step()
        engine.collector.clock_is_synced = lambda: True
        runner.clock = lambda: datetime.fromisoformat(backend.plan['scheduledEndAt']) + timedelta(seconds=1)
        runner.step()
        assert state(store) == 'GROUND_BLOCKED' and backend.start_calls == 0 and len(sensor.records) == 2


def test_permission_removed_during_collection_stops_before_fetch_or_sensor_ack(tmp_path):
    with setup_ground(tmp_path) as (runner, engine, store, sensor, backend, _, _):
        engine.download()
        original = engine.authorization.require_node
        checks = 0
        def revoke(node, mission_id=None):
            nonlocal checks
            checks += 1
            if checks == 2:
                backend.collection_targets = []
            return original(node, mission_id)
        engine.authorization.require_node = revoke
        with pytest.raises(CollectionAuthorizationError):
            runner.step()
        assert len(sensor.records) == 2 and not store.query('SELECT * FROM measurements')
        assert store.query('SELECT * FROM ground_attempt_intents') and not store.query('SELECT * FROM collection_attempts')


def test_sensor_ack_is_never_sent_if_sqlite_commit_fails(tmp_path):
    with setup_ground(tmp_path) as (runner, engine, store, sensor, _, _, _):
        engine.download()
        check = store.check_space
        def full(*args, **kwargs):
            if state(store) == 'EXECUTING':
                raise OSError('Disk full')
            return check(*args, **kwargs)
        store.check_space = full
        runner.step()
        assert len(sensor.records) == 2 and not store.query('SELECT * FROM measurements')
        assert outcome(store)['status'] == 'FAILED' and outcome(store)['recordsReceived'] == 0


def test_local_ground_cancel_includes_revision_without_starting(tmp_path):
    with setup_ground(tmp_path) as (_, engine, store, _, backend, client, _):
        engine.download(); engine.cancel(7, 'Owner requested cancellation')
        assert ResultWorker(store, client).run_once(now=1)
        assert state(store) == 'REPORTED' and backend.status == 'CANCELLED'
        assert backend.calls[-1][2]['planRevision'] == 1 and backend.start_calls == 0
