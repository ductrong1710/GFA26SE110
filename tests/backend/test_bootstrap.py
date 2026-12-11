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
