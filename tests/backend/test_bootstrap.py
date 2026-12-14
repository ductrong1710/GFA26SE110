from types import SimpleNamespace
import pytest
from gateway.backend.bootstrap import publish_setup


def fixture():
    node = dict(deviceCode='ESP-1', sourceGatewayId=2, farmId=3, zoneId=4, boardType='ESP8266',
                token='test-collection', provisioningSecret='test-provisioning-' * 3)
    cfg = SimpleNamespace(trusted_nodes=(node,), provisioning_enabled=True, sensor_ip='192.168.7.1')
    class Backend:
        root = '/api/device/gateways/1'
        calls = []
        def collection_targets(self):
            return [dict(sensorNodeCode='ESP-1', sensorGatewayId=2, sensorNodeId=5, farmId=3, zoneId=4)]
        def request(self, method, path, body):
            self.calls.append((method, path, body))
            return True
    return cfg, Backend(), dict(ESP_SETUP_GATEWAY_SSID='Actual AP', ESP_SETUP_GATEWAY_PASSWORD='test-wifi-pass')


def test_publication_reuses_trusted_keys_and_backend_identity():
    cfg, backend, env = fixture()
    publish_setup(cfg, backend, 'ESP-1', env)
    publish_setup(cfg, backend, 'ESP-1', env)
    assert backend.calls[0] == backend.calls[1]
    body = backend.calls[0][2]
    assert body['deviceSecret'] == cfg.trusted_nodes[0]['token']
    assert body['nodeId'] == 5 and body['schemaVersion'] == 1
    assert body['gatewayBaseUrl'] == 'http://192.168.7.1'


def test_missing_wifi_or_wrong_scope_never_publishes():
    cfg, backend, env = fixture()
    with pytest.raises(ValueError):
        publish_setup(cfg, backend, 'ESP-1', {})
    with pytest.raises(ValueError):
        publish_setup(cfg, backend, 'OTHER', env)
    cfg.trusted_nodes[0]['zoneId'] = 99
    with pytest.raises(ValueError):
        publish_setup(cfg, backend, 'ESP-1', env)
    assert not backend.calls


@pytest.mark.parametrize('failure', ['shared-secret', 'wrong-board', 'disabled', 'no-ack'])
def test_publication_fails_closed_without_changing_trusted_configuration(failure):
    from copy import deepcopy
    cfg, backend, env = fixture()
    if failure == 'shared-secret':
        cfg.trusted_nodes[0]['provisioningSecret'] = cfg.trusted_nodes[0]['token']
    elif failure == 'wrong-board':
        cfg.trusted_nodes[0]['boardType'] = 'ESP32'
    elif failure == 'disabled':
        cfg.provisioning_enabled = False
    else:
        backend.request = lambda *args: False
    prior = deepcopy(cfg.trusted_nodes)
    with pytest.raises(ValueError):
        publish_setup(cfg, backend, 'ESP-1', env)
    assert cfg.trusted_nodes == prior
    assert not backend.calls


def test_installation_publication_uses_explicit_setup_scope_not_collection():
    cfg, backend, env = fixture()
    cfg.gateway_id = 1
    calls = []
    def request(method, path, body=None):
        calls.append((method, path, body))
        if method == 'GET':
            return [dict(jobId=42, serialId=99, gatewayId=1, sensorGatewayId=2,
                         sensorNodeId=5, sensorNodeCode='ESP-1', farmId=3, zoneId=4)]
        return True
    backend.request = request
    backend.collection_targets = lambda: pytest.fail('Operational authorization must not be queried for setup')
    publish_setup(cfg, backend, 'ESP-1', env, job_id=42)
    assert calls[0][:2] == ('GET', '/api/device/gateways/1/installation-jobs/42/bootstrap-targets')
    assert calls[1][:2] == ('PUT', '/api/device/gateways/1/installation-jobs/42/sensor-bootstrap/2')
    assert calls[1][2]['nodeId'] == 5
    assert calls[1][2]['deviceSecret'] == cfg.trusted_nodes[0]['token']
    assert set(calls[1][2]) == {'schemaVersion','deviceCode','nodeId','farmId','zoneId','gatewaySsid',
                              'gatewayPassword','gatewayBaseUrl','deviceSecret','provisioningSecret'}


@pytest.mark.parametrize('job_id, target_job, target_gateway', [(0,42,1),(42,99,1),(42,42,9)])
def test_installation_publication_rejects_invalid_job_or_gateway(job_id, target_job, target_gateway):
    cfg, backend, env = fixture()
    cfg.gateway_id = 1
    def request(method, path, body=None):
        assert method == 'GET'
        return [dict(jobId=target_job, gatewayId=target_gateway, sensorGatewayId=2,
                     sensorNodeId=5, sensorNodeCode='ESP-1', farmId=3, zoneId=4)]
    backend.request = request
    with pytest.raises(ValueError):
        publish_setup(cfg, backend, 'ESP-1', env, job_id=job_id)
