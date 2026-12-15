"""Replay only the isolated MF01 groundTest=True HTTP fixture. No live network or GPIO."""
from copy import deepcopy
import json
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
from unittest.mock import Mock, patch
from uuid import UUID

from gateway.backend.catalog import CatalogWorker
from gateway.backend.delivery import BackendClient
from gateway.backend.installation import InstallationGroundTest
from gateway.backend.installation_contract import CLUSTERS, instant
from gateway.sensors.collection import Collector, RegistrationRegistry
from gateway.storage import Store
from tests.backend.test_installation import Rig


class Replay(Rig):
    """Use the ESP transport stub, but replay actual API snapshots and command receipts."""
    def __init__(self, path, fixture):
        self.path, self.data = path, fixture
        self.view = fixture['prepared']
        scope = self.view['scope']
        self.target, = scope['targets']
        t = self.target
        self.offer = fixture['applied']
        self.manifest = dict(deepcopy(fixture['manifest']), success=True, demoMode=False)
        for driver in self.manifest['drivers']:
            driver.update(configured=True, health={'status': 'READY'})
        self.now = instant(fixture['started']['session']['startedAt'])
        self.clock = lambda: self.now
        self.full, self.lost, self.acked = False, None, []
        sample = fixture['sample']
        self.cursor = sample['sequence'] - 1
        fields = ('schemaVersion', 'sequence', 'recordId', 'deviceCode', 'measuredAt', 'timeSynced',
                  'measurements', 'configurationId', 'configurationVersion', 'configurationHash')
        self.queue = [dict({k: sample[k] for k in fields}, uptimeMs=200, state='PENDING')]
        self.store = Store(path/'catalog.db', min_free_bytes=1)
        identity = dict(deviceCode=t['deviceCode'], zoneId=t['zoneId'], farmId=scope['farmId'])
        node = dict(identity, token='fixture-token', provisioningSecret='p'*32,
                    sourceGatewayId=t['sensorGatewayId'], boardType=t['boardType'])
        registry = RegistrationRegistry(self.store, [node])
        registry.register({'X-Device-Code': node['deviceCode'], 'X-Device-Token': node['token']},
                          dict(identity, firmwareVersion=t['firmwareVersion'], deviceType='ESP8266_SENSOR'), '192.168.4.2')
        self.collector = Collector(self.store, registry, Mock(timeout=2))
        self.collector.http.request.side_effect = self.sensor
        self.backend = BackendClient('https://backend.test', scope['gatewayId'], 'fixture-code', 'fixture-key', Mock())
        self.backend.request = Mock(side_effect=self.request)
        self.backend.report_driver_catalog = Mock(return_value=fixture['catalog'])
        self.catalog = CatalogWorker(self.store, self.collector, self.backend)
        self.worker = InstallationGroundTest(self.store, self.collector, self.backend, self.catalog, self.clock)

    def sensor(self, method, url, headers, body=None):
        result = super().sensor(method, url, headers, body)
        if 'deviceCode' in result:
            result['deviceCode'] = self.target['deviceCode']
        if url.endswith('/info'):
            result.update(nodeId=self.target['sensorNodeId'], farmId=self.view['scope']['farmId'],
                          zoneId=self.target['zoneId'], firmwareVersion=self.target['firmwareVersion'])
        return result

    def request(self, method, path, body=None):
        root = self.backend.root
        sid = self.view['sessionId']
        tests = root + '/installation-ground-tests/'
        if method == 'GET':
            if path == CLUSTERS:
                return [self.data['cluster']]
            if path == root + '/sensor-configurations?afterId=' + str(self.target['sensorConfigurationId'] - 1):
                return [self.offer]
            assert path in (tests + 'next', tests + sid)
            return deepcopy(self.view)
        action = path.split('/')[-1]
        assert method == 'POST' and path == tests + sid + '/' + action
        reply = self.data[{'start': 'started', 'records': 'receipt', 'complete': 'completed'}[action]]
        if action == 'records':
            assert body['records'] == [self.data['sample']] and body['endCollection']
        self.view = reply['session']
        if self.lost == action:
            self.lost = None
            raise TimeoutError
        return deepcopy(reply)


def verify(path):
    data = json.loads(path.read_text(encoding='utf-8'))
    # Reproduce the C# test client's request IDs. The worker still computes every hash itself.
    ids = [UUID(data[key]['requestId']) for key in ('started', 'receipt', 'completed')]
    with TemporaryDirectory() as tmp, patch('gateway.backend.installation_outbox.uuid.uuid4', side_effect=ids):
        rig = Replay(Path(tmp), data)
        try:
            assert rig.worker.step() and rig.worker.step()
            assert rig.view['state'] == 'RUNNING'
            rig.backend.report_driver_catalog.assert_called_once_with({
                'sourceGatewayId': rig.target['sensorGatewayId'],
                'manifest': dict(data['manifest'], demoMode=False),
            })
            rig.now = data['sample']['collectedAt']
            assert rig.worker.step() and rig.acked == [data['sample']['recordId']]
            assert rig.view['state'] == 'SYNCING'
            rig.lost = 'complete'
            try:
                rig.worker.step()
            except TimeoutError:
                pass
            else:
                raise AssertionError('Expected a lost completion response')
            rig.restart()
            rig.now += 2
            rig.collector.http.request.reset_mock()
            assert rig.worker.step()
            rig.collector.http.request.assert_not_called()
            assert tuple(rig.store.query('SELECT state, closed FROM installation_sessions')[0]) == ('VERIFIED', 1)
            assert not rig.store.query('SELECT 1 FROM installation_commands WHERE receipts IS NULL')
            assert not rig.store.query('SELECT 1 FROM measurements')
            result, = data['verified']['sensors']
            evidence = rig.store.query('SELECT serial_id,channel_id,value,receipt_key FROM installation_evidence')
            assert result['status'] == 'PASSED' and len(evidence) == len(result['channels']) == 2
            assert {tuple(r) for r in evidence} == {
                (result['serialId'], c['channelId'], c['value'], result['sampleKey']) for c in result['channels']}
            print('PASS: Backend fixture -> Pi worker -> SQLite -> Backend receipts and per-channel verdict')
        finally:
            rig.store.close()


if __name__ == '__main__':
    if not __debug__:
        raise RuntimeError('Assertions must be enabled')
    verify(Path(sys.argv[1]))
