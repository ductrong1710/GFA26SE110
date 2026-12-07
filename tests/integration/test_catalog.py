from contextlib import ExitStack
import copy
import json
import pytest

from gateway.backend.catalog import CatalogWorker
from gateway.backend.delivery import BackendClient
from gateway.backend.targets import AuthorizedCollectionTargets
from gateway.network.http import HttpClient, HttpError
from gateway.sensors.collection import Collector, RegistrationRegistry, make_server
from gateway.storage import Store
from mocks.sensor import SensorMock, LoopbackSensorHttp, mock_server, serving
from tests.sensors.test_manifest import fixture


def test_loopback_authenticated_manifest_retry_and_collection_are_independent(tmp_path):
    with ExitStack() as stack:
        store = Store(tmp_path/'gateway.db', min_free_bytes=0)
        stack.callback(lambda: store.close())
        sensor = SensorMock()
        sensor.registration = {**sensor.registration, 'firmwareVersion': '1.1.0'}
        node = {**sensor.device, 'sourceGatewayId': 42, 'boardType': 'ESP8266'}
        registry = RegistrationRegistry(store, [node], '127.0.0.0/8')
        registration_url = stack.enter_context(serving(make_server(registry, '127.0.0.1', 0)))
        manifest = fixture()
        requests = []; stored = {}; state = {'lost': True, 'offline': False}
        def sensor_endpoint(method, path, headers, body):
            if path == '/api/node/drivers':
                if any(headers.get(k) != v for k, v in sensor.headers.items()):
                    return 401, {'success': False}
                return 200, manifest
            return sensor.request(method, path, headers, body)
        def backend_endpoint(method, path, headers, body):
            if method == 'GET' and path == '/api/device/gateways/7/collection-targets':
                assert headers.get('X-Api-Key') == 'fixture-backend-key' and headers.get('X-Gateway-Code') == 'PI-7'
                # Catalog reporting can fail independently of online operational authority.
                return 200, {'success': True, 'data': [dict(sensorGatewayId=42, sensorGatewayCode='SG-42',
                    sensorNodeId=8, sensorNodeCode='SENSOR-001', farmId=1, zoneId=2)]}
            assert method == 'PUT' and path == '/api/device/gateways/7/driver-catalog'
            assert headers.get('Content-Type') == 'application/json'
            assert headers.get('X-Api-Key') == 'fixture-backend-key' and headers.get('X-Gateway-Code') == 'PI-7'
            requests.append(copy.deepcopy(body))
            if state['offline']: return 503, {'success': False}
            key = (7, body['sourceGatewayId'], body['manifest']['boardType'])
            stored[key] = body
            if state['lost']:
                state['lost'] = False
                return 503, {'success': False}  # Commit happened, client did not receive acknowledgment.
            return 200, {'success': True, 'data': dict(id=1, gatewayId=7, sourceGatewayId=42,
                boardType='ESP8266', firmwareVersion='1.1.0', manifestHash='a'*64, demoMode=False,
                lastReportedAt='2026-12-05T00:00:00Z', matchesPublishedManifest=False)}
        sensor_url = stack.enter_context(serving(mock_server(sensor_endpoint)))
        backend_url = stack.enter_context(serving(mock_server(backend_endpoint)))
        sensor.register(registration_url)
        collector = Collector(store, registry, LoopbackSensorHttp(sensor_url))
        backend = BackendClient(backend_url, 7, 'PI-7', 'fixture-backend-key', HttpClient())
        collector.authorization = AuthorizedCollectionTargets(backend, [node], store=store)
        worker = CatalogWorker(store, collector, backend)
        with pytest.raises(HttpError) as error:
            HttpClient().request('GET', sensor_url+'/api/node/drivers')
        assert error.value.status == 401
        worker.poll_once(); worker.poll_once()
        frozen = dict(store.query("SELECT identity,payload,members FROM outbox WHERE kind='driver-catalog'")[0])
        state['offline'] = True; worker.run_once(now=100)
        assert collector.collect(node['deviceCode']) == 2 and not sensor.records
        assert store.query('SELECT COUNT(*) FROM measurements')[0][0] == 2
        state['offline'] = False; worker.run_once(now=200)
        assert len(stored) == 1 and store.query('SELECT state FROM outbox')[0][0] == 'PENDING'
        store.close(); store = Store(tmp_path/'gateway.db', min_free_bytes=0)
        registry.store = collector.store = store
        worker = CatalogWorker(store, collector, backend); worker.run_once(now=300)
        assert store.query('SELECT state FROM outbox')[0][0] == 'DONE'
        assert len(stored) == 1 and requests[0] == requests[1] == requests[2]
        assert dict(store.query('SELECT identity,payload,members FROM outbox')[0]) == frozen
        assert 'fixture-backend-key' not in frozen['payload'] and node['token'] not in frozen['payload']
        assert not store.query('SELECT * FROM missions')
