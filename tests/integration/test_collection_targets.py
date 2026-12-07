from unittest.mock import Mock
from contextlib import closing

import pytest

from gateway.backend.delivery import BackendClient
from gateway.backend.targets import AuthorizedCollectionTargets, CollectionAuthorizationError
from gateway.sensors.collection import Collector, RegistrationRegistry
from gateway.storage.database import Store
from mocks.backend import BackendMock
from mocks.sensor import SensorMock, LoopbackSensorHttp, mock_server, serving


def test_loopback_revocation_never_reads_or_acks_sensor_and_regrant_recovers(tmp_path):
    sensor, backend = SensorMock(), BackendMock()
    with closing(Store(tmp_path/'gateway.db', min_free_bytes=0)) as store:
        registry = RegistrationRegistry(store, [sensor.device], '127.0.0.0/8')
        registry.register(sensor.headers, sensor.registration, '127.0.0.1')
        with serving(mock_server(sensor.request)) as sensor_url, serving(mock_server(backend.request)) as backend_url:
            client = BackendClient(backend_url, 2, backend.code, backend.key)
            auth = AuthorizedCollectionTargets(client, [sensor.device], store=store)
            auth.refresh()
            allowed = backend.collection_targets
            backend.collection_targets = []
            http = LoopbackSensorHttp(sensor_url)
            http.request = Mock(wraps=http.request)
            collector = Collector(store, registry, http, authorization=auth)
            with pytest.raises(CollectionAuthorizationError):
                collector.collect('SENSOR-001')
            http.request.assert_not_called()
            assert len(sensor.records) == 2 and not store.query('SELECT * FROM measurements')
            backend.collection_targets = allowed
            assert collector.collect('SENSOR-001') == 2
            assert not sensor.records
            assert len(store.query('SELECT * FROM measurements WHERE node_acked=1')) == 2


def test_missing_authority_blocks_collector_before_sensor_io(tmp_path):
    with closing(Store(tmp_path/'gateway.db', min_free_bytes=0)) as store:
        sensor = SensorMock()
        registry = RegistrationRegistry(store, [sensor.device], '127.0.0.0/8')
        registry.register(sensor.headers, sensor.registration, '127.0.0.1')
        http = Mock()
        with pytest.raises(ValueError, match='AUTHORITY_NOT_CONFIGURED'):
            Collector(store, registry, http).collect('SENSOR-001')
        http.request.assert_not_called()


def test_revoke_before_batch_leaves_records_on_sensor_without_ack(tmp_path):
    sensor, backend = SensorMock(), BackendMock()
    with closing(Store(tmp_path/'gateway.db', min_free_bytes=0)) as store:
        registry = RegistrationRegistry(store, [sensor.device], '127.0.0.0/8')
        registry.register(sensor.headers, sensor.registration, '127.0.0.1')
        with serving(mock_server(sensor.request)) as url:
            client = Mock(gateway_id=2)
            client.collection_targets.side_effect = [backend.collection_targets, []]
            auth = AuthorizedCollectionTargets(client, [sensor.device], store=store)
            http = LoopbackSensorHttp(url)
            http.request = Mock(wraps=http.request)
            with pytest.raises(CollectionAuthorizationError):
                Collector(store, registry, http, authorization=auth).collect('SENSOR-001')
            assert len(sensor.records) == 2
            assert not store.query('SELECT * FROM measurements')
            assert not any(call.args[1].endswith('/ack') or '/records' in call.args[1]
                           for call in http.request.call_args_list)
