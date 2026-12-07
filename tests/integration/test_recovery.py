"""Fault injection around real loopback HTTP and a closed/reopened SQLite database."""
import json
from unittest.mock import Mock

import pytest

from gateway.backend.delivery import BackendClient, SyncWorker
from gateway.backend.targets import AuthorizedCollectionTargets, CollectionAuthorizationError
from gateway.network.http import HttpClient, UnsentError
from gateway.sensors.collection import Collector, RegistrationRegistry
from gateway.storage.database import Store
from gateway.video.media import VideoRecorder, VideoUploader
from mocks.backend import BackendMock
from mocks.sensor import SensorMock, LoopbackSensorHttp, mock_server, serving


def test_ack_applied_then_response_lost_and_restart_with_wan_outage(tmp_path):
    sensor, remote = SensorMock(), BackendMock()
    path = tmp_path/'gateway.db'
    store = Store(path, min_free_bytes=0)
    with serving(mock_server(sensor.request)) as sensor_url, serving(mock_server(remote.request)) as backend_url:
        try:
            registry = RegistrationRegistry(store, [sensor.device], '127.0.0.0/8')
            registry.register(sensor.headers, sensor.registration, '127.0.0.1')
            store.execute("INSERT INTO missions VALUES (7,?,1,'EXECUTING',NULL,'2026-11-20')",
                          (json.dumps(remote.plan),))
            remote.status = 'RUNNING'
            client = BackendClient(backend_url, 2, remote.code, remote.key)
            auth = AuthorizedCollectionTargets(client, [sensor.device], store=store)
            class LostAck(LoopbackSensorHttp):
                def request(self, method, url, headers=None, body=None):
                    reply = super().request(method, url, headers, body)
                    if url.endswith('/ack'):
                        raise TimeoutError('Sensor committed ACK, response lost')
                    return reply
            with pytest.raises(TimeoutError):
                Collector(store, registry, LostAck(sensor_url), authorization=auth).collect('SENSOR-001', mission_id=7)
            assert not sensor.records
            before = [dict(row) for row in store.query('SELECT * FROM measurements ORDER BY record_id')]
            assert len(before) == 2 and all(row['node_acked'] == 0 for row in before)

            client.http = Mock()
            client.http.request.side_effect = UnsentError('WAN disconnected')
            assert not SyncWorker(store, client).run_once(now=10)
            frozen = dict(store.query('SELECT * FROM outbox')[0])
            store.close()
            store = Store(path, min_free_bytes=0)
            registry = RegistrationRegistry(store, [sensor.device], '127.0.0.0/8')
            registry.register(sensor.headers, sensor.registration, '127.0.0.1')
            auth = AuthorizedCollectionTargets(client, [sensor.device], store=store)
            collector = Collector(store, registry, LoopbackSensorHttp(sensor_url), authorization=auth)
            with pytest.raises(CollectionAuthorizationError):
                collector.collect('SENSOR-001')
            client.http = HttpClient()
            assert collector.collect('SENSOR-001') == 0
            assert [dict(row) for row in store.query('SELECT * FROM measurements ORDER BY record_id')] == before

            class LostBackendResponse(HttpClient):
                def request(self, *args, **kwargs):
                    super().request(*args, **kwargs)
                    raise TimeoutError('Backend committed batch, response lost')
            client.http = LostBackendResponse()
            assert not SyncWorker(store, client).run_once(now=100)
            assert len(remote.batches) == 1
            client.http = HttpClient()
            assert SyncWorker(store, client).run_once(now=1000)
            after = store.query('SELECT * FROM outbox')[0]
            assert (after['identity'], after['payload']) == (frozen['identity'], frozen['payload'])
            assert after['state'] == 'DONE'
            assert len(remote.readings) == 2 and len(remote.archives) == 1 and len(remote.batches) == 1
            assert all(row['synced'] == 1 and row['mission_id'] == 7
                       for row in store.query('SELECT * FROM measurements'))
            assert next(iter(remote.archives.values()))['payload']['measuredAt'] == 0
        finally:
            store.close()


def test_capture_failure_does_not_prevent_sensor_http_sync(tmp_path):
    sensor, remote = SensorMock(), BackendMock()
    store = Store(tmp_path/'gateway.db', min_free_bytes=0)
    try:
        store.execute("INSERT INTO missions VALUES (7,?,1,'EXECUTING',NULL,'2026-11-20')", (json.dumps(remote.plan),))
        remote.status = 'RUNNING'
        registry = RegistrationRegistry(store, [sensor.device], '127.0.0.0/8')
        registry.register(sensor.headers, sensor.registration, '127.0.0.1')
        with serving(mock_server(sensor.request)) as sensor_url, serving(mock_server(remote.request)) as backend_url:
            client = BackendClient(backend_url, 2, remote.code, remote.key)
            auth = AuthorizedCollectionTargets(client, [sensor.device], store=store)
            assert Collector(store, registry, LoopbackSensorHttp(sensor_url), authorization=auth).collect('SENSOR-001', mission_id=7) == 2
            recorder = VideoRecorder(store, tmp_path/'video', input_url='synthetic.h264', min_free_bytes=0,
                                     launcher=Mock(side_effect=OSError('FFmpeg unavailable')))
            with pytest.raises(OSError):
                recorder.start(7, requested=True)
            client = BackendClient(backend_url, 2, remote.code, remote.key)
            assert SyncWorker(store, client).run_once()
            assert store.query('SELECT state FROM videos')[0][0] == 'QUARANTINED'
            assert all(row[0] == 1 for row in store.query('SELECT synced FROM measurements'))
            media = Mock()
            assert not VideoUploader(store, media).upload_next()
            media.request.assert_not_called()
    finally:
        store.close()
