"""Exercise the real Pi relay against compiled ESP handlers, with mock I/O and Backend.

Run after tests/run_host.py: python tests/pi_provisioning_interop.py --pi-root /path/to/pi
Only test fixture credentials and temporary SQLite are used. No physical interfaces.
"""
import argparse
from copy import deepcopy
from uuid import uuid4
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
from gateway.backend.delivery import BackendClient, SyncWorker, encode
from gateway.backend.catalog import CatalogWorker
from gateway.backend.installation import InstallationGroundTest
from gateway.backend.installation_contract import CLUSTERS, command_hash
from gateway.backend.targets import AuthorizedCollectionTargets
from gateway.sensors.collection import Collector, RegistrationRegistry, SensorClient
from gateway.storage import Store
from gateway.network.http import HttpError

root = Path(__file__).resolve().parents[1]
env = dict(os.environ)
env['PATH'] = str(Path.home()/'.platformio/packages/toolchain-gccmingw32/bin') + os.pathsep + env['PATH']


class FirmwareHttp:
    def __init__(self, process, direct):
        self.direct = direct
        self.process, self.drop_response, self.calls = process, False, 0

    def request(self, method, url, headers, body=None):
        location = urlsplit(url)
        assert location.netloc == '192.168.4.2'
        self.calls += 1
        sample = location.path == '/fixture/sample'
        self.process.stdin.write(json.dumps(dict(method=method, headers=headers, body=body,
            path='/api/node/info' if sample or location.path == '/fixture/advance' else location.path,
            advanceMs=2100 if location.path == '/fixture/advance' else 0,
            args=dict(parse_qsl(location.query)), sample=sample)) + '\n')
        self.process.stdin.flush()
        response = json.loads(self.process.stdout.readline())
        if self.drop_response:
            self.drop_response = False
            raise TimeoutError('Simulated response loss after node commit')
        if response['status'] != 200:
            raise HttpError(response['status'])
        result = json.loads(response['body'])
        if not self.direct:
            result.pop('installationSampleVersion', None)  # Legacy capability negotiation
        return result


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


def installation_test(store, collector, http, payload):
    """Compiled handlers and drivers, stubbed electrical I/O, clock and Backend."""
    client = SensorClient(collector.registry.online()[0], http)
    # Use a second signed revision and a non-default calibration. The host ADC is 575.
    payload['sensors'].append(dict(serialId=6, setupId=7, serial='SOIL-6', driverId=8,
        driverCode='SOIL_MOISTURE', driverVersion='1.0.0', samplingIntervalMs=12000,
        pins={'adc': 'A0'}, channels={'SOIL_MOISTURE': 'soil6'},
        configuration=dict(enabled=True, pin='A0', dryAdc=875, wetAdc=475, disconnectedLow=2, disconnectedHigh=1021)))
    if http.direct:
        payload['sensors'].append(dict(payload['sensors'][0], serialId=9, setupId=10, serial='S-9',
            pins={'data': '4'}, channels={'TEMPERATURE': 't9', 'HUMIDITY': 'h9'},
            configuration=dict(enabled=True, pin=4)))
    raw = encode(payload)
    digest = hashlib.sha256(raw.encode()).hexdigest()
    offer = dict(configurationId=11, version=2, payloadJson=raw, payloadHash=digest, jobId=5, status='APPLIED')
    assert ProvisioningClient(client).exchange(offer)['status'] == 'APPLIED'
    sample_url = 'http://192.168.4.2/fixture/sample'
    for _ in range(12):
        http.request('GET', sample_url, client.headers)
    before = client.info()
    assert before['pendingRecords'] == 12
    old = client.fetch()
    assert len(old) == 10

    sensors, physical, intents = [], [], []
    for d, pin in zip(payload['sensors'], ['GPIO5', 'A0', 'GPIO4']):
        metadata = {k: d[k] for k in ('serialId', 'setupId', 'serial', 'driverCode')}
        channels = [dict(channelCode=c, measurementCode=m) for m, c in d['channels'].items()]
        physical.append(dict(metadata, signalPin=pin, channels=channels))
        intents.append({k: d[k] for k in ('serialId', 'pins', 'channels', 'configuration', 'samplingIntervalMs')})
        sensors.append(dict(metadata, driverId=d['driverId'], driverVersion=d['driverVersion'],
            samplingIntervalMs=d['samplingIntervalMs'],
            channels=[dict(c, channelId=d['serialId']*10+i) for i, c in enumerate(channels)]))
    cluster = dict(id=91, jobId=5, version=2, hash='b'*64, uavGatewayAcknowledgedAt='2024-12-31T23:59:50Z',
        configuration=dict(farmId=1, zoneId=1, mountedUavId=None, commissioningScope='GROUND_COMMISSIONING',
        sensorBoardCode='NODEMCU_V2_ESP12E', wiringValidated=True, nodeCode='SENSOR-001',
        sensorGatewaySerialId=30, sensors=physical, setupSensors=intents))
    target = dict(zoneId=1, sensorGatewaySerialId=30, sensorGatewaySetupId=40, sensorGatewayId=42,
        sensorNodeId=1, deviceCode='SENSOR-001', registrationId=8, boardType='ESP8266',
        firmwareVersion=payload['firmwareVersion'], manifestHash=payload['manifestHash'], clusterConfigurationId=91,
        clusterVersion=2, clusterHash=cluster['hash'], sensorConfigurationId=11, sensorVersion=2,
        payloadHash=digest, sensors=sensors)
    session = dict(sessionId=str(uuid4()), executionId=str(uuid4()), jobId=5, createdAt='2024-12-31T23:59:55Z',
        expiresAt='2025-01-01T00:15:00Z', state='PREPARED', startedAt=None, sealedAt=None, current=True,
        receiptKeys=[], blockers=[], canCollect=False, scope=dict(gatewayId=7, farmId=1, tripId=3, targets=[target]))
    stamp = '2025-01-01T00:00:00Z'
    key = 'r8:s' + str(before['sequenceCursor'] + 1)

    class InstallationBackend(BackendClient):
        def report_driver_catalog(self, body):
            assert body['sourceGatewayId'] == 42 and body['manifest']['demoMode'] is False
            return dict(id=1, gatewayId=7, sourceGatewayId=42, boardType='ESP8266', demoMode=False,
                firmwareVersion=payload['firmwareVersion'], manifestHash=payload['manifestHash'],
                matchesPublishedManifest=True, lastReportedAt=stamp)

        def request(self, method, path, body=None):
            if path == CLUSTERS:
                return [cluster]
            if path == self.root + '/sensor-configurations?afterId=10':
                return [offer]
            root = self.root + '/installation-ground-tests/'
            if method == 'GET':
                assert path in (root + 'next', root + session['sessionId'])
                return deepcopy(session)
            action = path.rsplit('/', 1)[1]
            assert path == root + session['sessionId'] + '/' + action
            assert body['executionId'] == session['executionId']
            if action == 'start':
                session.update(state='RUNNING', startedAt=stamp, canCollect=True)
            elif action == 'records':
                [record] = body['records']
                assert body['endCollection'] and record['sequence'] == before['sequenceCursor'] + 1
                assert record['measuredAt'] == clock[0] and record['configurationHash'] == digest
                second = {('S-9', 't9', 28.5, 'VALID'), ('S-9', 'h9', 65, 'VALID')} if http.direct else set()
                assert {(p['sensorInstanceCode'], p['channelCode'], p['value'], p['qualityStatus'])
                        for p in record['measurements']} == {('S-3', 'canopyTemperature', 28.5, 'VALID'),
                        ('S-3', 'canopyHumidity', 65, 'VALID'), ('SOIL-6', 'soil6', 75, 'VALID')} | second
                session.update(state='SYNCING', canCollect=False, collectionEndedAt=stamp, receiptKeys=[key])
            else:
                assert action == 'complete' and body['receiptKeys'] == [key]
                session.update(sealedAt=stamp)
            return dict(requestId=body['requestId'], session=deepcopy(session),
                        receiptKeys=session['receiptKeys'], payloadHash=command_hash(action, body))

    backend = InstallationBackend(BackendFixture.base_url, 7, 'GW-TEST', 'test-only-fixture', None)
    clock = [1735689600]
    worker = InstallationGroundTest(store, collector, backend, CatalogWorker(store, collector, backend),
                                    clock=lambda: clock[0])
    assert worker.step() and worker.step() and session['state'] == 'RUNNING'
    assert not worker.step()  # DHT cache guard or no fresh record on a legacy board
    if http.direct:
        http.request('GET', 'http://192.168.4.2/fixture/advance', client.headers)
        clock[0] += 2
    else:
        http.request('GET', sample_url, client.headers)
    assert worker.step() and worker.step() and session['sealedAt']
    assert client.info()['pendingRecords'] == 12 and client.fetch() == old
    assert client.fetch(after_sequence=before['sequenceCursor']) == []
    assert len(store.query('SELECT * FROM measurements')) == 1  # previous operational test only
    if http.direct:
        assert store.query('SELECT sample_key FROM installation_samples WHERE node_acked=0 AND node_ack_required=0')[0][0] == key
        print('PASS signed RAM-only sample: two DHT11s, soil, 12 pending unchanged, durable Pi receipt')
        return
    assert store.query('SELECT sample_key FROM installation_samples WHERE node_acked=1')[0][0] == key
    print('PASS installation worker: signed configuration, DHT pair, calibrated soil, cursor, selective ACK, receipts')


def run(mode, direct=False):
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
                http = FirmwareHttp(process, direct)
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
                if mode == 'physical':
                    installation_test(store, collector, http, payload)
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
run('physical', direct=True)
