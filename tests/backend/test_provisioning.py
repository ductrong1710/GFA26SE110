import hashlib
import json
from unittest.mock import Mock
import pytest

from gateway.backend.provisioning import ProvisioningWorker, ProvisioningClient, sign
from gateway.sensors.collection import SensorClient
from gateway.storage import Store
from tests.backend.test_catalog import setup
from tests.core.test_runtime import config


def signed_result(offer, headers, status='APPLIED', error='', method='PUT'):
    challenge = headers['X-Provisioning-Nonce'] if method == 'GET' else headers['X-Provisioning-Signature']
    result = dict(success=True, configurationId=offer['configurationId'], version=offer['version'],
        payloadHash=offer['payloadHash'], status=status, errorCode=error)
    message = '\n'.join(('RESPONSE', challenge, str(result['configurationId']), str(result['version']),
        result['payloadHash'], status, error))
    result['signature'] = sign('p' * 32, message)
    return result


def provision(tmp_path):
    store, collector, backend, _, _ = setup(tmp_path)
    collector.registry.trusted['node']['provisioningSecret'] = 'p' * 32
    payload = json.dumps(dict(schemaVersion=1, sensorNodeId=1, sensorNodeCode='node', sensorGatewayId=42,
        farmId=1, zoneId=2, boardType='ESP8266', firmwareVersion='1.1.0'), separators=(',', ':'))
    offer = dict(configurationId=10, version=1, payloadJson=payload,
        payloadHash=hashlib.sha256(payload.encode()).hexdigest(), status='SAVED')
    def device(method, url, headers, body):
        return signed_result(offer, headers, method=method)
    collector.http.request.side_effect = device
    backend.request = Mock(side_effect=lambda method, path, body=None:
        [offer] if method == 'GET' and path.endswith('=0') else [] if method == 'GET' else {**offer, **body})
    return store, collector, backend, ProvisioningWorker(store, collector, backend), offer


def test_signed_apply_ack_survives_wan_loss_restart_and_exact_retry(tmp_path):
    store, collector, backend, worker, offer = provision(tmp_path)
    try:
        assert worker.poll_once()
        raw = dict(store.query("SELECT * FROM outbox")[0])
        assert 'p' * 32 not in raw['payload'] + raw['members']
        response = backend.request.side_effect
        backend.request.side_effect = TimeoutError('lost response')
        assert not worker.run_once(now=100)
        store.close(); store = Store(tmp_path/'catalog.db', min_free_bytes=1)
        collector.store = store; collector.registry.store = store
        worker = ProvisioningWorker(store, collector, backend)
        backend.request.side_effect = response
        assert worker.run_once(now=1000)
        assert backend.request.call_args.args[-1] == json.loads(raw['payload'])
        assert store.query('SELECT state FROM outbox')[0][0] == 'DONE'
        worker.poll_once()
        assert collector.http.request.call_count == 1
    finally:
        store.close()


@pytest.mark.parametrize('fault', ['signature', 'response_identity', 'hash', 'wrong_gateway', 'wrong_zone', 'WAN'])
def test_no_ack_for_untrusted_or_unknown_result(tmp_path, fault):
    store, collector, backend, worker, offer = provision(tmp_path)
    try:
        if fault in ('signature', 'response_identity'):
            original = collector.http.request.side_effect
            def corrupt(*args, **kwargs):
                result = original(*args, **kwargs)
                result['signature' if fault == 'signature' else 'configurationId'] = '0' * 64 if fault == 'signature' else 11
                return result
            collector.http.request.side_effect = corrupt
        elif fault == 'hash':
            offer['payloadHash'] = '0' * 64
        elif fault == 'wrong_gateway':
            collector.registry.trusted['node']['sourceGatewayId'] = 43
        elif fault == 'wrong_zone':
            collector.registry.trusted['node']['zoneId'] = 5
        else:
            backend.request.side_effect = OSError('offline')
        if fault in ('wrong_gateway', 'wrong_zone'):
            assert not worker.poll_once()
        else:
            with pytest.raises((ValueError, OSError)):
                worker.poll_once()
        assert not store.query('SELECT * FROM outbox')
    finally:
        store.close()


def test_hmac_known_rfc4231_vector():
    assert sign('Jefe', 'what do ya want for nothing?') == '5bdcc146bf60754e6a042426089575c75a003f089d2739839dec58b964ec3843'


def test_wire_signature_matches_independent_firmware_vector():
    payload = '{"schemaVersion":1}'
    message = '\n'.join(('PUT', 'SENSOR-001', 'a' * 32, '10', '1', hashlib.sha256(payload.encode()).hexdigest(), payload))
    assert sign('host-provisioning-key-at-least-32-bytes', message) == '133739a476974ede1091e80c7f2cf263f8971499fe79b00ee2254f65b6fd312b'


def test_put_nonce_rejects_a_captured_applied_response(tmp_path):
    store, collector, _, _, offer = provision(tmp_path)
    try:
        client = ProvisioningClient(SensorClient(collector.registry.online()[0], collector.http))
        response = client.exchange(offer)
        first = collector.http.request.call_args.kwargs['headers']
        collector.http.request.side_effect = None
        collector.http.request.return_value = response
        with pytest.raises(ValueError, match='signature'):
            client.exchange(offer)
        second = collector.http.request.call_args.kwargs['headers']
        assert first['X-Provisioning-Nonce'] != second['X-Provisioning-Nonce']
        assert first['X-Provisioning-Signature'] != second['X-Provisioning-Signature']
    finally:
        store.close()


def test_opt_in_and_separate_secret(tmp_path, monkeypatch):
    assert config(tmp_path, monkeypatch).provisioning_enabled is False
    node = dict(deviceCode='SENSOR-001', farmId=1, zoneId=2, token_env='SENSOR_001_TOKEN',
        sourceGatewayId=42, boardType='ESP8266', provisioning_secret_env='PROVISION_KEY')
    with pytest.raises(ValueError):
        config(tmp_path, monkeypatch, provisioning_enabled=True, trusted_nodes=[node])
    monkeypatch.setenv('PROVISION_KEY', 'p' * 32)
    result = config(tmp_path, monkeypatch, provisioning_enabled=True, trusted_nodes=[node])
    assert result.trusted_nodes[0]['provisioningSecret'] == 'p' * 32
    assert 'p' * 32 not in repr(result)


def test_non_ascii_signature_is_rejected_without_crashing_runtime(tmp_path):
    store, collector, _, worker, _ = provision(tmp_path)
    try:
        original = collector.http.request.side_effect
        def corrupt(*args, **kwargs):
            return {**original(*args, **kwargs), 'signature': '\u0111' * 64}
        collector.http.request.side_effect = corrupt
        with pytest.raises(ValueError):
            worker.poll_once()
        assert not store.query('SELECT * FROM outbox')
    finally:
        store.close()


@pytest.mark.parametrize('key,value', [('sensorNodeId', None), ('sensorNodeId', True),
    ('sensorNodeId', 0), ('sensorGatewayId', 2**31), ('farmId', True), ('schemaVersion', True)])
def test_malformed_offer_scope_is_rejected_before_device_apply(tmp_path, key, value):
    store, collector, _, worker, offer = provision(tmp_path)
    try:
        payload = json.loads(offer['payloadJson'])
        payload[key] = value
        offer['payloadJson'] = json.dumps(payload)
        offer['payloadHash'] = hashlib.sha256(offer['payloadJson'].encode()).hexdigest()
        with pytest.raises(ValueError):
            worker.poll_once()
        collector.http.request.assert_not_called()
        assert not store.query('SELECT * FROM outbox')
    finally:
        store.close()


@pytest.mark.parametrize('key,value', [('sensorNodeCode', 'other'), ('sensorGatewayId', 43),
    ('farmId', 2), ('zoneId', 3), ('boardType', 'ESP32')])
def test_valid_but_wrong_target_never_contacts_device(tmp_path, key, value):
    store, collector, _, worker, offer = provision(tmp_path)
    try:
        payload = json.loads(offer['payloadJson'])
        payload[key] = value
        offer['payloadJson'] = json.dumps(payload)
        offer['payloadHash'] = hashlib.sha256(offer['payloadJson'].encode()).hexdigest()
        assert not worker.poll_once()
        collector.http.request.assert_not_called()
    finally:
        store.close()


@pytest.mark.parametrize('scope', ['origin', 'gateway'])
def test_pending_ack_never_moves_to_a_different_backend_scope(tmp_path, scope):
    store, _, backend, worker, _ = provision(tmp_path)
    try:
        assert worker.poll_once()
        original = dict(store.query('SELECT payload,members FROM outbox')[0])
        backend.request.reset_mock()
        if scope == 'origin':
            backend.base_url = 'https://other.test'
        else:
            backend.gateway_id = 8
        assert not worker.run_once(now=100)
        backend.request.assert_not_called()
        row = dict(store.query('SELECT payload,members,state FROM outbox')[0])
        assert row == {**original, 'state': 'HELD'}
    finally:
        store.close()


def test_error_receipt_can_be_replaced_by_authenticated_applied_retry(tmp_path):
    store, collector, backend, worker, offer = provision(tmp_path)
    try:
        collector.http.request.side_effect = lambda method, url, headers, body: signed_result(
            offer, headers, 'ERROR', 'STORAGE_FAILURE')
        assert worker.poll_once()
        assert worker.run_once(now=100)
        offer['status'] = 'ERROR'
        assert not worker.poll_once()  # End of page; resets cursor.
        collector.http.request.side_effect = lambda method, url, headers, body: signed_result(offer, headers)
        assert worker.poll_once()
        assert worker.run_once(now=200)
        assert [json.loads(row['payload'])['status'] for row in store.query('SELECT payload FROM outbox ORDER BY id')] == ['ERROR', 'APPLIED']
        posts = [call.args[-1] for call in backend.request.call_args_list if call.args[0] == 'POST']
        assert [body['status'] for body in posts] == ['ERROR', 'APPLIED']
    finally:
        store.close()


def test_pending_old_revision_does_not_block_new_revision_after_restart(tmp_path):
    store, collector, backend, worker, offer = provision(tmp_path)
    try:
        assert worker.poll_once()
        old = dict(store.query('SELECT payload,members FROM outbox')[0])
        store.close()
        store = Store(tmp_path/'catalog.db', min_free_bytes=1)
        collector.store = collector.registry.store = store
        worker = ProvisioningWorker(store, collector, backend)
        offer.update(configurationId=11, version=2)
        assert worker.poll_once()
        rows = store.query('SELECT payload,members,state FROM outbox ORDER BY id')
        assert len(rows) == 2
        assert dict(rows[0]) == {**old, 'state': 'PENDING'}
        assert json.loads(rows[1]['members'])['configurationId'] == 11
        assert collector.http.request.call_count == 2
    finally:
        store.close()


def test_pending_ack_stops_reapply_of_same_revision(tmp_path):
    store, collector, backend, worker, _ = provision(tmp_path)
    try:
        assert worker.poll_once()
        worker = ProvisioningWorker(store, collector, backend)
        assert not worker.poll_once()
        assert collector.http.request.call_count == 1
    finally:
        store.close()


def test_get_nonce_authenticates_current_response_and_rejects_replay(tmp_path):
    store, collector, _, _, offer = provision(tmp_path)
    try:
        client = ProvisioningClient(SensorClient(collector.registry.online()[0], collector.http))
        first = client.exchange()
        request = collector.http.request.call_args
        nonce = request.kwargs['headers']['X-Provisioning-Nonce']
        assert len(nonce) == 32
        assert request.kwargs['headers']['X-Provisioning-Signature'] == sign('p' * 32, 'GET\nnode\n' + nonce)
        collector.http.request.side_effect = None
        collector.http.request.return_value = first
        with pytest.raises(ValueError, match='signature'):
            client.exchange()
    finally:
        store.close()


def test_wan_loss_never_reuses_previously_downloaded_offer(tmp_path):
    store, collector, backend, worker, _ = provision(tmp_path)
    try:
        collector.http.request.side_effect = TimeoutError('device response lost')
        with pytest.raises(TimeoutError):
            worker.poll_once()
        backend.request.side_effect = OSError('WAN missing')
        with pytest.raises(OSError):
            worker.poll_once()
        assert collector.http.request.call_count == 1
        assert not store.query('SELECT * FROM outbox')
    finally:
        store.close()
