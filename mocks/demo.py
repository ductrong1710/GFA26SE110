"""Ground collection demo: loopback HTTP and disposable SQLite only."""
from contextlib import ExitStack
import json
from pathlib import Path
from tempfile import TemporaryDirectory
from types import SimpleNamespace
from gateway.aircraft.safety import AircraftUnavailable, SafetyController, NOT_CONFIGURED
from gateway.backend.delivery import BackendClient, ResultWorker, SyncWorker
from gateway.network.http import UnsentError
from gateway.missions.engine import MissionEngine
from gateway.sensors.collection import Collector, RegistrationRegistry, make_server
from gateway.storage.database import Store
from mocks.backend import BackendMock
from mocks.sensor import SensorMock, LoopbackSensorHttp, mock_server, serving


def run(*, dry_run=False):
    with TemporaryDirectory(prefix='pi-gateway-demo-') as directory, ExitStack() as stack:
        path = Path(directory) / 'gateway.db'
        store = Store(path, min_free_bytes=0)
        stack.callback(lambda: store.close())
        sensor, backend = SensorMock(), BackendMock()
        registry = RegistrationRegistry(store, [sensor.device], '127.0.0.0/8')
        registration_url = stack.enter_context(serving(make_server(registry, '127.0.0.1', 0)))
        sensor_url = stack.enter_context(serving(mock_server(sensor.request)))
        backend_url = stack.enter_context(serving(mock_server(backend.request)))
        sensor.register(registration_url)
        client = BackendClient(backend_url, 2, backend.code, backend.key)
        from gateway.backend.targets import AuthorizedCollectionTargets, CollectionAuthorizationError
        authorization = AuthorizedCollectionTargets(client, [sensor.device], store=store)
        collector = Collector(store, registry, LoopbackSensorHttp(sensor_url), authorization=authorization)
        safety = SafetyController(SimpleNamespace(ground_test=True, dry_run=True))
        engine = MissionEngine(store, client, safety, collector, authorization=authorization)
        client.heartbeat()
        plan = engine.download()
        try:
            engine.ready()
        except AircraftUnavailable:
            pass
        else:
            raise AssertionError('Missing controller must block readiness')
        if collector.collect(sensor.device['deviceCode']) != 2:
            raise AssertionError('Ground collection did not persist both samples')

        class OfflineHttp:
            def request(self, *args, **kwargs):
                raise UnsentError('simulated WAN outage')

        online_http = client.http
        client.http = OfflineHttp()
        try:
            collector.collect(sensor.device['deviceCode'])
        except CollectionAuthorizationError:
            pass
        else:
            raise AssertionError('Cached targets must not authorize offline collection')
        if SyncWorker(store, client).run_once(now=0):
            raise AssertionError('Offline delivery cannot succeed')
        frozen = dict(store.query("SELECT identity,payload FROM outbox WHERE kind='sync'")[0])
        store.close()
        store = Store(path, min_free_bytes=0)
        if dict(store.query("SELECT identity,payload FROM outbox WHERE kind='sync'")[0]) != frozen:
            raise AssertionError('Restart changed the pending batch')
        client.http = online_http
        if not SyncWorker(store, client).run_once(now=100):
            raise AssertionError('Sensor synchronization failed after reconnect')
        engine = MissionEngine(store, client, safety)
        engine.cancel(plan['id'], 'Ground demonstration; no aircraft controller configured')
        if not ResultWorker(store, client).run_once():
            raise AssertionError('Cancellation was not delivered')
        report = {
            'mode': 'dry-run loopback only' if dry_run else 'simulation',
            'node': sensor.device['deviceCode'], 'nodePending': len(sensor.records),
            'aircraft': NOT_CONFIGURED, 'consumes': backend.consumes,
            'mission': store.query('SELECT state FROM missions')[0][0],
            'backendMission': backend.status,
            'syncedMeasurements': store.query('SELECT COUNT(*) FROM measurements WHERE synced=1')[0][0],
            'syncedAttempts': store.query('SELECT COUNT(*) FROM collection_attempts WHERE synced=1')[0][0],
            'channelReadings': len(backend.readings), 'archivedSamples': len(backend.archives),
            'telemetry': len(backend.telemetry), 'reopened': True,
            'groundSamples': not store.query('SELECT 1 FROM measurements WHERE mission_id IS NOT NULL'),
            'offlineCollectionBlocked': True,
            'outboxPreserved': dict(store.query("SELECT identity,payload FROM outbox WHERE kind='sync'")[0]) == frozen,
        }
    print(json.dumps(report))
    return report


if __name__ == '__main__':
    run()
