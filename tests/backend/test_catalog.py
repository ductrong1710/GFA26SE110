import copy
import json
from unittest.mock import Mock
import pytest

from gateway.backend.catalog import CatalogWorker
from gateway.backend.delivery import BackendClient
from gateway.network.http import HttpError
from gateway.sensors.collection import Collector, RegistrationRegistry
from gateway.storage import Store
from tests.sensors.test_manifest import fixture


def setup(tmp_path):
    store = Store(tmp_path/'catalog.db', min_free_bytes=1)
    node = dict(deviceCode='node', token='private-node-token', farmId=1, zoneId=2,
                sourceGatewayId=42, boardType='ESP8266')
    registry = RegistrationRegistry(store, [node])
    registry.register({'X-Device-Code': 'node', 'X-Device-Token': node['token']},
                      dict(deviceCode='node', farmId=1, zoneId=2, firmwareVersion='1.1.0', deviceType='ESP8266_SENSOR'), '192.168.4.2')
    raw = fixture()
    def sensor(method, url, **kwargs):
        if url.endswith('/info'):
            return dict(success=True, deviceCode='node', farmId=1, zoneId=2, pendingRecords=0, firmwareVersion=raw['firmwareVersion'])
        return copy.deepcopy(raw)
    http = Mock(timeout=2); http.request.side_effect = sensor
    collector = Collector(store, registry, http)
    backend = BackendClient('https://backend.test', 7, 'GW', 'private-api-key', Mock())
    backend.report_driver_catalog = Mock(side_effect=lambda body: dict(id=1, gatewayId=7,
        sourceGatewayId=42, boardType='ESP8266', firmwareVersion=body['manifest']['firmwareVersion'],
        demoMode=False, manifestHash='a'*64, lastReportedAt='2026-12-05T00:00:00Z', matchesPublishedManifest=False))
    return store, collector, backend, CatalogWorker(store, collector, backend), raw


def test_retry_reopen_lost_response_duplicate_and_no_secrets(tmp_path):
    store, collector, backend, worker, raw = setup(tmp_path)
    try:
        worker.poll_once(); worker.poll_once()
        row = dict(store.query("SELECT * FROM outbox WHERE kind='driver-catalog'")[0])
        assert len(store.query('SELECT * FROM outbox')) == 1
        assert 'private-' not in row['payload'] + row['members']
        success = backend.report_driver_catalog.side_effect
        backend.report_driver_catalog.side_effect = OSError('WAN missing')
        worker.run_once(now=100)
        assert store.query('SELECT state FROM outbox')[0][0] == 'PENDING'
        store.close(); store = Store(tmp_path/'catalog.db', min_free_bytes=1)
        collector.store = store; collector.registry.store = store
        worker = CatalogWorker(store, collector, backend)
        backend.report_driver_catalog.side_effect = success
        worker.run_once(now=1000)
        sent = backend.report_driver_catalog.call_args.args[0]
        assert sent == json.loads(row['payload'])
        assert store.query('SELECT state FROM outbox')[0][0] == 'DONE'
        worker.poll_once(); assert len(store.query('SELECT * FROM outbox')) == 1
        assert store.query('PRAGMA user_version')[0][0] == 3
    finally: store.close()


@pytest.mark.parametrize('status', [400, 401, 403, 404, 409, 413, 422])
def test_permanent_failure_is_held_not_repeated(tmp_path, status):
    store, _, backend, worker, _ = setup(tmp_path)
    try:
        worker.poll_once(); backend.report_driver_catalog.side_effect = HttpError(status)
        worker.run_once(now=100); worker.run_once(now=10000)
        assert backend.report_driver_catalog.call_count == 1
        assert store.query('SELECT state FROM outbox')[0][0] == 'HELD'
    finally: store.close()


def test_downgrade_same_version_change_and_upgrade(tmp_path):
    store, collector, _, worker, raw = setup(tmp_path)
    try:
        worker.poll_once()
        raw['drivers'][0]['displayName'] = 'changed without version'
        with pytest.raises(ValueError): worker.poll_once()
        raw.update(firmwareVersion='1.0.0')
        collector.store.execute('UPDATE nodes SET metadata=?', (json.dumps(dict(firmwareVersion='1.0.0',deviceType='ESP8266_SENSOR')),))
        with pytest.raises(ValueError): worker.poll_once()
        raw.update(firmwareVersion='1.2.0'); raw['drivers'][0]['driverVersion'] = '1.1.0'
        collector.store.execute('UPDATE nodes SET metadata=?', (json.dumps(dict(firmwareVersion='1.2.0',deviceType='ESP8266_SENSOR')),))
        worker.poll_once()
        assert len(store.query('SELECT * FROM outbox')) == 2
    finally: store.close()


@pytest.mark.parametrize('cause', ['mapping', 'origin', 'gateway', 'response'])
def test_wrong_scope_or_ack_never_marks_done(tmp_path, cause):
    store, collector, backend, worker, _ = setup(tmp_path)
    try:
        worker.poll_once()
        if cause == 'mapping': collector.registry.trusted['node']['sourceGatewayId'] = 99
        if cause == 'origin': backend.base_url = 'https://other.test'
        if cause == 'gateway': backend.gateway_id = 9
        if cause == 'response': backend.report_driver_catalog.side_effect = lambda _: dict(gatewayId=9)
        worker.run_once(now=100)
        assert store.query('SELECT state FROM outbox')[0][0] == 'HELD'
        if cause != 'response': backend.report_driver_catalog.assert_not_called()
    finally: store.close()


def test_sensor_auth_failure_does_not_queue(tmp_path):
    store, collector, _, worker, _ = setup(tmp_path)
    try:
        collector.http.request.side_effect = HttpError(401)
        with pytest.raises(HttpError): worker.poll_once()
        assert not store.query('SELECT * FROM outbox')
    finally: store.close()


def test_demo_state_can_toggle_back_without_reusing_old_done_report(tmp_path):
    store, _, backend, worker, raw = setup(tmp_path)
    try:
        worker.poll_once(); worker.run_once(now=100)
        raw['demoMode'] = True
        worker.poll_once()
        backend.report_driver_catalog.side_effect = lambda b: dict(id=1, gatewayId=7, sourceGatewayId=42,
            boardType='ESP8266', firmwareVersion='1.1.0', demoMode=b['manifest']['demoMode'], manifestHash='a'*64,
            lastReportedAt='2026-12-05T00:00:00Z', matchesPublishedManifest=False)
        worker.run_once(now=200)
        raw['demoMode'] = False
        worker.poll_once(); worker.run_once(now=300)
        assert backend.report_driver_catalog.call_count == 3
        assert backend.report_driver_catalog.call_args.args[0]['manifest']['demoMode'] is False
    finally: store.close()


def test_backoff_preserves_fifo_for_each_source(tmp_path):
    store, _, backend, worker, raw = setup(tmp_path)
    try:
        worker.poll_once(); backend.report_driver_catalog.side_effect = HttpError(503, retry_after=100)
        worker.run_once(now=10)
        raw['demoMode'] = True; worker.poll_once()
        assert worker.run_once(now=20) is False
        assert backend.report_driver_catalog.call_count == 1
        worker.run_once(now=111)
        assert backend.report_driver_catalog.call_args.args[0]['manifest']['demoMode'] is False
    finally: store.close()


def test_catalog_wire_uses_utf8_without_expanding_unicode():
    http = Mock(); http.request.return_value = {'success': True, 'data': {}}
    backend = BackendClient('https://backend.test', 7, 'GW', 'key', http)
    body = {'sourceGatewayId': 42, 'manifest': fixture()}
    body['manifest']['drivers'][0]['displayName'] = 'Độ ẩm đất'
    backend.report_driver_catalog(body)
    wire = http.request.call_args.kwargs['body']
    assert isinstance(wire, bytes) and b'\\u' not in wire
    assert json.loads(wire) == body
    assert http.request.call_args.kwargs['headers']['Content-Type'] == 'application/json'


def test_manual_retry_of_old_held_report_cannot_revert_newer_done_observation(tmp_path):
    store, _, backend, worker, raw = setup(tmp_path)
    try:
        worker.poll_once(); backend.report_driver_catalog.side_effect = HttpError(401)
        worker.run_once(now=100)
        old_id = store.query('SELECT id FROM outbox')[0][0]
        raw['demoMode'] = True; worker.poll_once()
        backend.report_driver_catalog.side_effect = lambda b: dict(id=1, gatewayId=7, sourceGatewayId=42,
            boardType='ESP8266', firmwareVersion='1.1.0', demoMode=b['manifest']['demoMode'], manifestHash='a'*64,
            lastReportedAt='2026-12-05T00:00:00Z', matchesPublishedManifest=False)
        worker.run_once(now=200)
        store.execute("UPDATE outbox SET state='PENDING',next_attempt=0 WHERE id=?", (old_id,))
        worker.run_once(now=300)
        assert backend.report_driver_catalog.call_count == 2
        assert store.query('SELECT state FROM outbox WHERE id=?', (old_id,))[0][0] == 'HELD'
    finally: store.close()
