"""Exercise the real Pi relay against compiled ESP handlers, with mock I/O and Backend.

Run after tests/run_host.py: python tests/pi_provisioning_interop.py --pi-root /path/to/pi
Only test fixture credentials and temporary SQLite are used. No physical interfaces.
"""
import argparse
import hashlib
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
from urllib.parse import urlsplit, parse_qsl

args = argparse.ArgumentParser()
args.add_argument('--pi-root', required=True, type=Path)
options = args.parse_args()
sys.path.insert(0, str(options.pi_root.resolve()))
from gateway.backend.provisioning import ProvisioningWorker, ProvisioningClient
from gateway.backend.delivery import SyncWorker
from gateway.backend.targets import AuthorizedCollectionTargets
from gateway.sensors.collection import Collector, RegistrationRegistry, SensorClient
from gateway.storage import Store
from gateway.network.http import HttpError

root = Path(__file__).resolve().parents[1]
env = dict(os.environ)
env['PATH'] = str(Path.home()/'.platformio/packages/toolchain-gccmingw32/bin') + os.pathsep + env['PATH']


class FirmwareHttp:
    def __init__(self, process):
        self.process, self.drop_response, self.calls = process, False, 0

    def request(self, method, url, headers, body=None):
        location = urlsplit(url)
        assert location.netloc == '192.168.4.2'
        self.calls += 1
        sample = location.path == '/fixture/sample'
        self.process.stdin.write(json.dumps(dict(method=method, headers=headers, body=body,
            path='/api/node/info' if sample else location.path,
            args=dict(parse_qsl(location.query)), sample=sample)) + '\n')
        self.process.stdin.flush()
        response = json.loads(self.process.stdout.readline())
        if self.drop_response:
            self.drop_response = False
            raise TimeoutError('Simulated response loss after node commit')
        if response['status'] != 200:
            raise HttpError(response['status'])
        return json.loads(response['body'])


class BackendFixture:
    base_url, gateway_id, root = 'https://fixture.invalid', 7, '/api/device/gateways/7'

    def __init__(self, offer):
        self.offer, self.fail_ack, self.acks, self.batches = offer, False, [], []

    def collection_targets(self):
        return [dict(sensorGatewayId=42, sensorGatewayCode='SG-42', sensorNodeId=1,
            sensorNodeCode='SENSOR-001', farmId=1, zoneId=1, channels=[
                dict(sensorChannelId=1, channelCode='canopyTemperature', sensorInstanceCode='S-3'),
                dict(sensorChannelId=2, channelCode='canopyHumidity', sensorInstanceCode='S-3')])]

    def request(self, method, path, body=None):
        if path.endswith('/sync'):
            self.batches.append(body)
            return dict(batchKey=body['batchKey'], collectionResults=[], **{
                group: [dict(index=i, sourceRecordKey=row['sourceRecordKey'], status='ACCEPTED')
                        for i, row in enumerate(body[group])] for group in ('records', 'unresolvedRecords')})
        if method == 'GET':
            return [self.offer] if path.endswith('afterId=0') else []
        assert path.endswith('/10/ack')
        self.acks.append(dict(body))
        if self.fail_ack:
            raise TimeoutError('Simulated Backend response loss')
        self.offer.update(status=body['status'])
        return {**self.offer, **body}


def run(mode):
    executable = root/f'tests/host/build/provisioning_api_test_{mode}.exe'
    process = subprocess.Popen([str(executable), '--stdio'], stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                               text=True, encoding='utf-8', env=env)
    try:
        with tempfile.TemporaryDirectory() as temporary:
            store = Store(Path(temporary)/'gateway.db', min_free_bytes=1)
            try:
                node = dict(deviceCode='SENSOR-001', token='host-test-only-token', farmId=1, zoneId=1,
                    sourceGatewayId=42, boardType='ESP8266', provisioningSecret='host-provisioning-key-at-least-32-bytes')
                registry = RegistrationRegistry(store, [node])
                registry.register({'X-Device-Code': node['deviceCode'], 'X-Device-Token': node['token']},
                    dict(deviceCode=node['deviceCode'], farmId=1, zoneId=1, firmwareVersion='1.3.0', deviceType='ESP8266_SENSOR'), '192.168.4.2')
                http = FirmwareHttp(process)
                collector = Collector(store, registry, http)
                payload = dict(schemaVersion=1, measurementSchemaVersion=2, farmId=1, zoneId=1, sensorNodeId=1, sensorNodeCode='SENSOR-001',
                    sensorGatewayId=42, sensorGatewayCode='SG-42', boardType='ESP8266', firmwareVersion='1.3.0',
                    manifestHash='a'*64, sensors=[dict(serialId=3, setupId=4, serial='S-3', driverId=5,
                        driverCode='DHT11', driverVersion='1.0.0', samplingIntervalMs=12000, pins={'data': '5'},
                        channels={'TEMPERATURE': 'canopyTemperature', 'HUMIDITY': 'canopyHumidity'}, configuration={'enabled': True, 'pin': 5})])
                raw = json.dumps(payload, sort_keys=True, separators=(',', ':'))
                backend = BackendFixture(dict(configurationId=10, version=1, payloadJson=raw,
                    payloadHash=hashlib.sha256(raw.encode()).hexdigest(), status='SAVED'))
                worker = ProvisioningWorker(store, collector, backend)
                http.drop_response = True
                try:
                    worker.poll_once()
                    raise AssertionError('Expected simulated response loss')
                except TimeoutError:
                    pass
                assert not store.query('SELECT * FROM outbox')
                worker.after_id = 0
                assert worker.poll_once()  # Same committed revision, new nonce, authenticated APPLIED.
                backend.fail_ack = True
                assert not worker.run_once(now=100)
                original = store.query('SELECT payload FROM outbox')[0][0]
                store.close(); store = Store(Path(temporary)/'gateway.db', min_free_bytes=1)
                collector.store = registry.store = store
                worker = ProvisioningWorker(store, collector, backend)
                backend.fail_ack = False
                assert worker.run_once(now=1000)
                assert backend.acks[0] == backend.acks[1] == json.loads(original)
                assert store.query('SELECT state FROM outbox')[0][0] == 'DONE'
                client = ProvisioningClient(SensorClient(registry.online()[0], http))
                assert client.exchange()['status'] == 'APPLIED'
                assert not worker.poll_once()
                http.request('GET', 'http://192.168.4.2/fixture/sample', headers=SensorClient(registry.online()[0], http).headers)
                collector.authorization = AuthorizedCollectionTargets(backend, [node], store=store)
                assert collector.collect('SENSOR-001') == 1
                saved = json.loads(store.query('SELECT payload FROM measurements')[0][0])
                assert saved['schemaVersion'] == 2 and saved['configurationId'] == 10
                assert {point['channelCode'] for point in saved['measurements']} == {'canopyTemperature', 'canopyHumidity'}
                assert all(point['sensorInstanceCode'] == 'S-3' for point in saved['measurements'])
                assert SensorClient(registry.online()[0], http).info()['pendingRecords'] == 0
                assert SyncWorker(store, backend).run_once(now=1001)
                assert backend.batches[0]['records'] and all(row['sensorInstanceCode'] == 'S-3' for row in backend.batches[0]['records'])
                print(f'PASS {mode}: real Pi relay + compiled ESP handlers; lost node ACK, retry, SQLite reopen, lost Backend ACK, signed GET')
                print(f'PASS {mode}: configured v2 sample, authenticated fetch, SQLite-before-ACK and generic sync projection')
            finally:
                store.close()
    finally:
        process.stdin.close()
        try:
            assert process.wait(timeout=5) == 0
        finally:
            if process.poll() is None:
                process.kill(); process.wait()


for mode in ('demo', 'physical'):
    run(mode)
