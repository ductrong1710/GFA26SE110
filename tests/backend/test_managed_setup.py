from types import SimpleNamespace
import json
import pytest
from gateway.backend.managed_setup import ManagedSetup
from gateway.sensors.collection import RegistrationRegistry, RegistrationError
from gateway.storage.database import Store


@pytest.fixture
def rig(tmp_path):
    store = Store(tmp_path / 'gateway.db')
    registry = RegistrationRegistry(store, (), '192.168.7.0/24')
    settings = SimpleNamespace(data_dir=tmp_path, trusted_nodes=(), sensor_ip='192.168.7.1', gateway_id=1)
    target = dict(jobId=42, serialId=11, gatewayId=1, sensorGatewayId=2, sensorNodeId=3,
                  sensorNodeCode='ESP-A', farmId=4, zoneId=5)
    class Backend:
        base_url = 'https://backend.example.test'
        root = '/api/device/gateways/1'
        gateway_id = 1
        def __init__(self): self.targets, self.calls, self.operational, self.fail = [target], [], [], False
        def collection_targets(self): return self.operational
        def request(self, method, path, body=None):
            self.calls.append((method, path, body))
            if self.fail: raise OSError('network unavailable')
            if method == 'GET': return self.targets
            return True
    backend = Backend()
    env = dict(ESP_SETUP_GATEWAY_SSID='Fixture AP', ESP_SETUP_GATEWAY_PASSWORD='fixture-password')
    clock = [1000]
    auth = SimpleNamespace(trusted={})
    def create(): return ManagedSetup(settings, backend, registry, auth, env=env, clock=lambda: clock[0])
    yield SimpleNamespace(store=store, registry=registry, settings=settings, backend=backend, target=target,
                          env=env, clock=clock, auth=auth, create=create)
    store.close()


def test_enroll_persist_publish_and_retry_preserves_credentials(rig):
    worker = rig.create()
    worker.poll_once()
    first = [c[2] for c in rig.backend.calls if c[0] == 'PUT'][0]
    assert set(first) == {'schemaVersion','deviceCode','nodeId','farmId','zoneId','gatewaySsid','gatewayPassword','gatewayBaseUrl','deviceSecret','provisioningSecret'}
    assert first['nodeId'] == 3 and first['deviceSecret'] != first['provisioningSecret']
    assert worker.path.exists()
    assert rig.backend.operational == []
    worker.poll_once()
    assert len([c for c in rig.backend.calls if c[0] == 'PUT']) == 1
    rig.clock[0] += 301
    worker.poll_once()
    assert [c[2] for c in rig.backend.calls if c[0] == 'PUT'] == [first, first]
    restarted = rig.create()
    restarted.poll_once()
    assert [c[2] for c in rig.backend.calls if c[0] == 'PUT'][-1] == first


def test_installation_refresh_does_not_require_publication_or_extend_stale_access(rig):
    rig.settings.installation_ground_test_enabled = True
    worker = rig.create()
    worker.refresh_targets()
    first = rig.registry.trusted['ESP-A']
    assert first['_managedUntil'] == 1060
    rig.clock[0] += 30
    worker.refresh_targets()
    assert rig.registry.trusted['ESP-A'] == dict(first, _managedUntil=1090)
    rig.clock[0] += 60
    assert not worker.publish_current()
    rig.backend.targets = []
    worker.refresh_targets()
    assert 'ESP-A' not in rig.registry.trusted and not worker.publish_current()
    assert all(method == 'GET' for method, *_ in rig.backend.calls)


def test_lost_publication_ack_reuses_persisted_keys(rig, monkeypatch):
    worker = rig.create()
    original = rig.backend.request
    def timeout(method, path, body=None):
        if method == 'PUT': raise OSError('ACK lost')
        return original(method, path, body)
    monkeypatch.setattr(rig.backend, 'request', timeout)
    with pytest.raises(OSError): worker.poll_once()
    token = worker.nodes['ESP-A']['token']
    monkeypatch.setattr(rig.backend, 'request', original)
    rig.create().poll_once()
    assert [c[2] for c in rig.backend.calls if c[0] == 'PUT'][-1]['deviceSecret'] == token


def test_manual_nodes_are_preserved_and_not_rotated(rig):
    manual = dict(deviceCode='ESP-A', sourceGatewayId=2, farmId=4, zoneId=5, boardType='ESP8266',
                  token='manual-token', provisioningSecret='p'*40)
    rig.settings.trusted_nodes = (manual,)
    worker = rig.create(); worker.poll_once()
    assert not worker.nodes and not worker.path.exists()
    assert rig.registry.trusted['ESP-A'] == manual
    rig.backend.targets = []
    worker.poll_once()
    assert rig.registry.trusted['ESP-A'] == manual


@pytest.mark.parametrize('field,value', [('gatewayId',99),('sensorGatewayId',1),('farmId',0),('sensorNodeId',True)])
def test_invalid_scope_never_enrolls_or_publishes(rig, field, value):
    rig.target[field] = value
    worker = rig.create()
    with pytest.raises(ValueError): worker.poll_once()
    assert not worker.path.exists()
    assert not any(method == 'PUT' for method, _, _ in rig.backend.calls)


def test_identity_change_requires_reenrollment_without_overwrite(rig):
    worker = rig.create(); worker.poll_once()
    before = worker.path.read_bytes()
    rig.target['zoneId'] = 6
    with pytest.raises(ValueError, match='REENROLLMENT'): worker.poll_once()
    assert worker.path.read_bytes() == before


def test_corruption_or_backend_change_fails_closed(rig):
    worker = rig.create(); worker.poll_once()
    rig.backend.base_url = 'https://other.example.test'
    with pytest.raises(ValueError, match='SCOPE'): rig.create()
    worker.path.write_text('{broken')
    with pytest.raises(ValueError): rig.create()


def test_revocation_removes_managed_registration_without_deleting_keys(rig):
    worker = rig.create(); worker.poll_once()
    before = worker.path.read_bytes()
    rig.backend.targets = []
    worker.poll_once()
    assert 'ESP-A' not in rig.registry.trusted
    assert worker.path.read_bytes() == before


def test_expired_lease_blocks_registration_during_outage(rig, monkeypatch):
    worker = rig.create(); worker.poll_once()
    monkeypatch.setattr('gateway.sensors.collection.time.time', lambda: 1061)
    node = worker.nodes['ESP-A']
    with pytest.raises(RegistrationError, match='UNKNOWN_DEVICE'):
        rig.registry.register({'X-Device-Code':'ESP-A','X-Device-Token':node['token']},
            dict(deviceCode='ESP-A',farmId=4,zoneId=5,firmwareVersion='1.1.0',deviceType='ESP8266'),'192.168.7.2')
    assert rig.registry.online() == []


def test_operational_transition_requires_current_collection_target(rig):
    worker = rig.create(); worker.poll_once()
    rig.backend.operational = [dict(rig.target)]
    rig.backend.targets = []
    worker.poll_once()
    assert rig.registry.trusted['ESP-A']['_managedUntil'] == 1060
    rig.backend.operational[0]['farmId'] = 99
    worker.poll_once()
    assert 'ESP-A' not in rig.registry.trusted


def test_disk_failure_never_publishes_or_activates_node(rig, monkeypatch):
    worker = rig.create()
    monkeypatch.setattr(worker, '_save', lambda: (_ for _ in ()).throw(OSError('disk full')))
    with pytest.raises(OSError): worker.poll_once()
    assert not worker.nodes and not rig.registry.trusted
    assert not any(c[0] == 'PUT' for c in rig.backend.calls)


def test_http_backend_cannot_receive_credentials(rig):
    rig.backend.base_url = 'http://backend.example.test'
    with pytest.raises(ValueError, match='HTTPS'): rig.create()


def test_source_gateway_cannot_enroll_a_second_identity(rig):
    worker = rig.create(); worker.poll_once()
    before = worker.path.read_bytes()
    rig.target['sensorNodeCode'] = 'ESP-OTHER'
    with pytest.raises(ValueError, match='ALREADY_ENROLLED'): worker.poll_once()
    assert worker.path.read_bytes() == before


def test_installation_enrollment_never_depends_on_operational_entitlement(rig):
    rig.settings.installation_ground_test_enabled = True
    rig.backend.collection_targets = lambda: pytest.fail("unexpected operational request")
    worker = rig.create()
    assert worker.poll_once()
    assert 'ESP-A' in rig.registry.trusted
    assert any(c[0] == 'PUT' for c in rig.backend.calls)
    rig.backend.targets = []
    worker.poll_once()
    assert 'ESP-A' not in rig.registry.trusted
