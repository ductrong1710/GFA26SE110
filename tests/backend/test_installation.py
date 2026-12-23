from copy import deepcopy
from datetime import datetime, timezone
import hashlib
import json
import time
from unittest.mock import Mock
from urllib.parse import parse_qs, urlsplit
from uuid import uuid4

import pytest

from gateway.backend.delivery import encode
from gateway.backend.provisioning import sign
from gateway.backend.installation import EnrollmentExpired, InstallationGroundTest
from gateway.backend.installation_contract import command_hash, sample_key, CLUSTERS
from gateway.core.runtime import Runtime
from gateway.main import status
from gateway.storage import Store
from tests.backend.test_catalog import setup
from tests.backend.test_provisioning import signed_result
from tests.core.test_runtime import config


def stamp(epoch):
    return datetime.fromtimestamp(epoch, timezone.utc).isoformat()


class Rig:
    def __init__(self, path):
        self.store, self.collector, self.backend, self.catalog, self.manifest = setup(path)
        self.path = path
        self.collector.registry.trusted['node']['provisioningSecret'] = 'p' * 32
        self.now = int(time.time())
        self.clock = lambda: self.now
        self.points = [dict(sensorInstanceCode='S1', channelCode=k, qualityStatus='VALID', value=v)
                       for k, v in [('T', 21.5), ('H', 70)]]
        pins = dict(data='4')
        intent = dict(serialId=31, pins=pins, channels=dict(TEMPERATURE='T', HUMIDITY='H'),
                      samplingIntervalMs=60000, configuration=dict(pin=4, enabled=True))
        sensor = dict(**intent, setupId=32, serial='S1', driverId=33, driverCode='DHT11', driverVersion='1.0.0')
        dynamic = dict(schemaVersion=1, measurementSchemaVersion=2, sensorNodeId=21, sensorNodeCode='node',
                       sensorGatewayId=42, farmId=1, zoneId=2, boardType='ESP8266', firmwareVersion='1.1.0',
                       manifestHash='a'*64, sensors=[sensor])
        raw = encode(dynamic)
        self.offer = dict(configurationId=81, version=2, payloadHash=hashlib.sha256(raw.encode()).hexdigest(),
                          payloadJson=raw, jobId=5, status='APPLIED')
        physical = dict(setupId=32, serialId=31, serial='S1', channels=[
            dict(channelCode='T', measurementCode='AIR_TEMPERATURE'),
            dict(channelCode='H', measurementCode='AIR_HUMIDITY')])
        cluster = dict(farmId=1, zoneId=2, mountedUavId=None, commissioningScope='GROUND_COMMISSIONING',
                       sensorBoardCode="NODEMCU_V2_ESP12E", wiringValidated=True, nodeCode='node', sensorGatewaySerialId=30,
                       sensors=[dict(physical, driverCode='DHT11', signalPin='GPIO4')], setupSensors=[intent])
        self.cluster = dict(id=91, jobId=5, version=1, hash='b'*64, configuration=cluster, uavGatewayAcknowledgedAt=None)
        target = dict(zoneId=2, sensorGatewaySerialId=30, sensorGatewaySetupId=40, sensorGatewayId=42, sensorNodeId=21,
                      deviceCode='node', registrationId=8, boardType='ESP8266', firmwareVersion='1.1.0',
                      manifestHash='a'*64, clusterConfigurationId=91, clusterVersion=1, clusterHash='b'*64,
                      sensorConfigurationId=81, sensorVersion=2, payloadHash=self.offer['payloadHash'],
                      sensors=[dict(**physical, driverId=33, driverCode='DHT11', driverVersion='1.0.0', samplingIntervalMs=60000)])
        for i, channel in enumerate(target['sensors'][0]['channels']):
            channel['channelId'] = 101+i
        self.view = dict(sessionId=str(uuid4()), executionId=str(uuid4()), jobId=5, createdAt=stamp(self.now-2),
                         expiresAt=stamp(self.now+900), state='PREPARED', startedAt=None, sealedAt=None, current=True,
                         receiptKeys=[], blockers=['PI_CLUSTER_ACK_REQUIRED'], canCollect=False,
                         scope=dict(gatewayId=7, farmId=1, tripId=3, targets=[target]))
        # Record 2 becomes visible during the first /data call, after /info.
        self.cursor = 1
        self.full = False
        self.queue = [self.record(1, self.now-5), self.record(2, self.now+1)]
        self.posts, self.accepted, self.acked = [], {}, []
        self.lost = self.bad = None
        self.backend.request = Mock(side_effect=self.request)
        report = self.backend.report_driver_catalog.side_effect
        self.backend.report_driver_catalog.side_effect = lambda body: dict(report(body), matchesPublishedManifest=True)
        self.collector.http.request.side_effect = self.sensor
        self.worker = InstallationGroundTest(self.store, self.collector, self.backend, self.catalog, self.clock)

    def record(self, sequence, measured):
        return dict(deviceCode='node', recordId=f'node-{sequence}', sequence=sequence, uptimeMs=200,
                    timeSynced=True, measuredAt=measured, schemaVersion=2, state='PENDING', configurationId=81,
                    configurationVersion=2, configurationHash=self.offer['payloadHash'], measurements=deepcopy(self.points))

    def restart(self):
        self.store.close()
        self.store = Store(self.path/'catalog.db', min_free_bytes=1)
        self.collector.store = self.collector.registry.store = self.catalog.store = self.store
        self.worker = InstallationGroundTest(self.store, self.collector, self.backend, self.catalog, self.clock)

    def sensor(self, method, url, headers, body=None):
        if url.endswith('/info'):
            return dict(success=True, deviceCode='node', nodeId=21, farmId=1, zoneId=2,
                        pendingRecords=len(self.queue), firmwareVersion='1.1.0',
                        **({} if self.cursor is None else dict(sequenceCursor=self.cursor)))
        if url.endswith('/health'):
            return dict(success=True, deviceCode='node', gatewayConnected=True, demoMode=False,
                        storageHealthy=True, timeSynced=True, storageFull=self.full)
        if url.endswith('/drivers'):
            return deepcopy(self.manifest)
        if url.endswith('/config'):
            assert method == 'GET'
            return signed_result(self.offer, headers, method=method)
        if url.endswith('/time'):
            return dict(success=True, timeSynced=True)
        if '/data?' in url:
            args = parse_qs(urlsplit(url).query)
            response = dict(success=True, deviceCode='node')
            page = self.queue
            if self.cursor is not None:
                self.cursor = max([self.cursor] + [r['sequence'] for r in page])
                if 'afterSequence' in args:
                    after = int(args['afterSequence'][0])
                    response.update(afterSequence=after)
                    page = [r for r in page if r['sequence'] > after]
            page = page[:int(args['limit'][0])]
            return dict(response, records=deepcopy(page), count=len(page))
        assert url.endswith('/ack')
        ids = body['recordIds']
        for rid in ids:
            assert self.store.query('SELECT 1 FROM installation_samples WHERE record_id=?', (rid,))
        self.queue = [r for r in self.queue if r['recordId'] not in ids]
        self.acked.extend(ids)
        if self.lost == 'ack':
            self.lost = None
            raise TimeoutError
        return dict(success=True, ackedCount=len(ids))

    def request(self, method, path, body=None):
        if path == CLUSTERS:
            return [deepcopy(self.cluster)]
        if path == CLUSTERS + '/91/acknowledge':
            assert body == dict(version=1, hash='b'*64)
            self.cluster['uavGatewayAcknowledgedAt'] = stamp(self.now)
            self.view['blockers'] = []
            return deepcopy(self.cluster)
        if path.endswith('/sensor-configurations?afterId=80'):
            return [deepcopy(self.offer)]
        root = self.backend.root + '/installation-ground-tests/'
        assert path.startswith(root)
        if method == 'GET':
            assert path in (root+'next', root+self.view['sessionId'])
            return deepcopy(self.view)
        action = path.split('/')[-1]
        assert path == root+self.view['sessionId']+'/'+action
        self.posts.append((action, deepcopy(body)))
        rid = body['requestId']
        if rid not in self.accepted:
            keys = []
            if action == 'start':
                assert self.cluster['uavGatewayAcknowledgedAt']
                self.view.update(state='RUNNING', startedAt=stamp(self.now), canCollect=True)
            elif action == 'records':
                keys = [sample_key(r) for r in body['records']]
                self.view['receiptKeys'].extend(keys)
                if body['endCollection']:
                    self.view.update(state='SYNCING', collectionEndedAt=stamp(self.now), canCollect=False)
            elif action == 'complete':
                assert sorted(self.view['receiptKeys']) == body['receiptKeys']
                keys = body['receiptKeys']
                self.view.update(sealedAt=stamp(self.now))
            else:
                assert action == 'failure'
                self.view.update(state='FAILED', canCollect=False, current=False)
            self.accepted[rid] = (command_hash(action, body), keys)
        digest, keys = self.accepted[rid]
        if self.lost == action:
            self.lost = None
            raise TimeoutError
        return dict(requestId=rid, payloadHash=digest, session=deepcopy(self.view),
                    receiptKeys=keys if not self.bad else ['r999:s2'])

    def start(self):
        self.worker.step()
        self.worker.step()
        assert self.view['state'] == 'RUNNING'
        self.now += 2


@pytest.fixture
def rig(tmp_path):
    r = Rig(tmp_path)
    try:
        yield r
    finally:
        r.store.close()


def test_only_lease_deadline_may_renew_during_a_sensor_exchange(rig):
    trusted = rig.collector.registry.trusted['node']
    trusted['_managedUntil'] = time.time() + 30
    client = rig.worker._client(rig.view, rig.view['scope']['targets'][0])
    trusted['_managedUntil'] += 20
    assert client.info()['deviceCode'] == 'node'
    trusted['token'] += '-replaced'
    with pytest.raises(ValueError):
        client.info()


def test_expired_enrollment_blocks_sensor_io_until_fresh_registration(rig):
    trusted = rig.collector.registry.trusted['node']
    trusted['_managedUntil'] = time.time() + 30
    client = rig.worker._client(rig.view, rig.view['scope']['targets'][0])
    trusted['_managedUntil'] = time.time() - 1
    rig.collector.http.request.reset_mock()
    with pytest.raises(EnrollmentExpired):
        rig.worker._sensor(client.info)
    with pytest.raises(EnrollmentExpired):
        rig.worker.step()
    rig.collector.http.request.assert_not_called()
    assert not rig.acked and not rig.posts
    trusted['_managedUntil'] = time.time() + 30
    rig.start()


def test_slow_transition_uses_fresh_physical_manifest_and_never_replays_cache(rig):
    rig.start()
    worker = rig.worker
    rid = rig.view['scope']['targets'][0]['registrationId']
    old, stamp_seen = worker.observed[rid]
    worker.observed[rid] = (old, stamp_seen - 90)
    rig.backend.report_driver_catalog.reset_mock()
    worker._before_transition(rig.view)
    rig.backend.report_driver_catalog.assert_called_once()
    rig.manifest['demoMode'] = True
    worker.observed[rid] = (old, stamp_seen - 90)
    with pytest.raises(ValueError):
        worker._before_transition(rig.view)
    rig.backend.report_driver_catalog.assert_called_once()


def test_backend_hash_vector():
    body = dict(executionId='8a2b5b17-9f36-434d-af60-d9bcd6cb7991', requestId='dc86b6eb-f4ab-4d98-a38c-c00ddf80222f')
    assert command_hash('start', body) == 'a92271de9a791fb7c5db204260dbd4722e8708d239cb2d4ad7311e1fdd72d27f'


@pytest.mark.parametrize('lost', ['start', 'records', 'ack', 'complete'])
def test_restart_and_receipt_replay(rig, lost):
    rig.lost = lost
    with pytest.raises(TimeoutError):
        for _ in range(5):
            rig.worker.step()
            if rig.view['state'] == 'RUNNING':
                rig.now += 2
    rig.restart()
    for _ in range(6):
        rig.worker.step()
        rig.now += 2
        if rig.store.query('SELECT 1 FROM installation_sessions WHERE closed=1'):
            break
    assert rig.view['sealedAt'] and rig.view['state'] == 'SYNCING'
    assert rig.acked == ['node-2'] and rig.queue[0]['recordId'] == 'node-1'
    assert not rig.store.query('SELECT 1 FROM measurements')
    assert not rig.store.query('SELECT 1 FROM installation_commands WHERE receipts IS NULL')
    assert len(rig.accepted) == 3
    assert status(rig.store)['installation_ground'] == dict(open_sessions=0, records=1, unconfirmed_commands=0, sealed=1)
    if lost != 'ack':
        first, second = [body for action, body in rig.posts if action == lost]
        assert first == second
    source = next(b for a, b in rig.posts if a == 'records')['records'][0]
    assert source['measurements'] == rig.points and source['measuredAt'] == rig.queue[0]['measuredAt']+6
    assert source['configurationHash'] == rig.offer['payloadHash']
    assert source['clusterConfigurationHash'] == rig.cluster['hash']


def test_wrong_receipt_cannot_complete(rig):
    rig.start()
    rig.bad = True
    with pytest.raises(ValueError):
        rig.worker.step()
    assert not rig.view['sealedAt']
    assert rig.store.query('SELECT 1 FROM installation_commands WHERE receipts IS NULL')
    rig.bad = False
    rig.worker.step()
    rig.worker.step()
    assert rig.view['sealedAt']


@pytest.mark.parametrize('change', ['farm', 'zone', 'gateway', 'job', 'hash', 'demo', 'registration', 'revoked'])
def test_fail_closed_before_fetch(rig, change):
    rig.start()
    scope = rig.view['scope']
    if change == 'farm':
        scope['farmId'] += 1
    elif change == 'zone':
        scope['targets'][0]['zoneId'] += 1
    elif change == 'gateway':
        scope['gatewayId'] += 1
    elif change == 'job':
        rig.view['jobId'] += 1
    elif change == 'hash':
        rig.offer['payloadHash'] = 'e'*64
    elif change == 'demo':
        rig.manifest['demoMode'] = True
    elif change == 'registration':
        scope['targets'][0]['registrationId'] += 1
    else:
        rig.view.update(state='INVALIDATED', current=False, canCollect=False)
    if change == 'revoked':
        rig.worker.step()
    elif change == 'demo':
        rig.worker.step()
        assert rig.view['state'] == 'FAILED' and rig.posts[-1][1]['errorCode'] == 'IDENTITY_MISMATCH'
    else:
        with pytest.raises(ValueError):
            rig.worker.step()
    assert not rig.acked and not any('/data?' in c.args[1] for c in rig.collector.http.request.call_args_list)


def test_missing_channel_cannot_be_stitched_or_acked(rig):
    rig.start()
    rig.queue[-1]['measurements'].pop()
    other = rig.record(3, rig.now)
    other['measurements'].pop(0)
    rig.queue.append(other)
    assert not rig.worker.step()
    assert rig.acked == [] and not rig.view['sealedAt']


def test_blocked_backlog_is_not_destroyed(rig):
    rig.cursor = None  # Original firmware only exposes the first page.
    rig.start()
    rig.queue = [rig.record(i, rig.now-10) for i in range(1, 11)]
    rig.worker.step()
    assert rig.posts[-1][1]['errorCode'] == 'QUEUE_BLOCKED_BY_OLDER_RECORDS'
    assert not rig.acked


def test_active_managed_session_prioritizes_sync_over_setup_and_keeps_heartbeat(tmp_path, monkeypatch):
    runtime = Runtime(config(tmp_path, monkeypatch, installation_ground_test_enabled=True,
        provisioning_enabled=True, driver_catalog_enabled=True, trusted_nodes=[], uav_id=None,
        network_profile='shared_infrastructure', wan_interface='wlan1', wan_ip='192.168.4.1'))
    try:
        runtime._setup_thread = Mock()
        runtime._heartbeat_thread = Mock()
        runtime.managed_setup = Mock()
        monkeypatch.setattr(runtime.store, 'query', Mock(return_value=[{'state': 'RUNNING'}]))
        runtime._every = Mock()
        runtime.tick()
        runtime._every.assert_called_once_with('installation ground test', 3, runtime.installation.step)
        runtime._every.reset_mock()
        runtime.store.query.return_value = [{'state': 'PREPARED'}]
        runtime.tick()
        assert [call.args[0] for call in runtime._every.call_args_list] == [
            'installation ground test', 'provisioning ACK', 'sensor provisioning']
        runtime._every.reset_mock()
        runtime._every.side_effect = lambda *_: runtime._setup_stop.set()
        runtime._heartbeat_loop()
        assert [call.args for call in runtime._every.call_args_list] == [
            ('heartbeat', 30, runtime.backend.heartbeat), ('ESP presence', 30, runtime._esp_presence)]
    finally:
        runtime.close()


def test_installation_only_runtime(tmp_path, monkeypatch):
    kwargs = dict(installation_ground_test_enabled=True, provisioning_enabled=True, driver_catalog_enabled=True,
                  trusted_nodes=[], uav_id=None, network_profile='shared_infrastructure', wan_interface='wlan1',
                  wan_ip='192.168.4.1')
    for flag in ['offline_collection_enabled', 'ground_collection_enabled']:
        with pytest.raises(ValueError, match='installation ground testing requires online provisioning'):
            config(tmp_path, monkeypatch, **kwargs, **{flag: True})
    runtime = Runtime(config(tmp_path, monkeypatch, **kwargs))
    try:
        scheduled = []
        runtime._every = lambda name, interval, fn: scheduled.append(name)
        runtime.tick()
        assert 'installation ground test' in scheduled
        assert {'heartbeat', 'driver manifest'} <= set(scheduled)
        assert not set(scheduled).intersection({'mission', 'collection', 'collection targets', 'sensor sync',
                                                 'offline grant', 'telemetry', 'terminal result', 'video'})
        assert runtime.safety.snapshot()['status'] == 'AIRCRAFT_CONTROLLER_NOT_CONFIGURED'
    finally:
        runtime.close()


@pytest.mark.parametrize('error', ['offline', 'timeout', 'clock', 'signature', 'provenance'])
def test_sensor_failure_is_not_completion(rig, error):
    rig.start()
    if error == 'offline':
        rig.collector.registry.trusted.clear()
    elif error == 'timeout':
        rig.collector.http.request.side_effect = TimeoutError
    elif error == 'clock':
        rig.collector.clock_is_synced = lambda: False
    elif error == 'signature':
        rig.collector.registry.trusted['node']['provisioningSecret'] = 'k'*32
    else:
        rig.queue[-1]['configurationHash'] = 'd'*64
    rig.worker.step()
    assert rig.view['state'] == 'FAILED' and not rig.acked
    assert rig.posts[-1][1]['errorCode'] == dict(offline='NODE_OFFLINE', timeout='SENSOR_TIMEOUT',
        clock='CLOCK_UNSYNCED', signature='IDENTITY_MISMATCH', provenance='CONFIGURATION_CHANGED')[error]


def test_no_read_on_wan_loss_or_after_expiry(rig):
    rig.start()
    rig.backend.request.side_effect = TimeoutError
    with pytest.raises(TimeoutError):
        rig.worker.step()
    rig.backend.request.side_effect = rig.request
    rig.now += 900
    with pytest.raises(ValueError):
        rig.worker.step()
    assert not any('/data?' in c.args[1] for c in rig.collector.http.request.call_args_list)
    assert not rig.acked


def test_revoke_between_read_and_ack_keeps_source_and_stops_delivery(rig):
    rig.start()
    def interrupt(method, url, **kwargs):
        result = rig.sensor(method, url, **kwargs)
        if '/data?' in url:
            rig.view.update(state='INVALIDATED', current=False, canCollect=False)
        return result
    rig.collector.http.request.side_effect = interrupt
    with pytest.raises(ValueError):
        rig.worker.step()
    rig.restart()
    rig.worker.step()
    assert not rig.acked
    assert rig.store.query('SELECT 1 FROM installation_samples WHERE node_acked=0')
    assert rig.store.query('SELECT 1 FROM installation_commands WHERE receipts IS NULL')
    assert not rig.store.query('SELECT 1 FROM measurements')
    assert [action for action, _ in rig.posts] == ['start']


def test_operational_collection_cannot_claim_active_installation(rig):
    rig.start()
    with pytest.raises(ValueError, match='active installation'):
        rig.collector.collect('node')
    assert not rig.acked


def test_sensor_error_preserved_and_never_promoted_to_pass(rig):
    rig.start()
    rig.manifest['drivers'][0]['health'] = dict(status='READ_ERROR', errorCode='READ_FAILED')
    rig.queue[1]['measurements'][0].update(qualityStatus='SENSOR_ERROR', value=None)
    rig.worker.step()
    assert rig.posts[-1][1]['records'][0]['measurements'][0]['value'] is None
    assert rig.posts[-1][1]['records'][0]['measurements'][0]['qualityStatus'] == 'SENSOR_ERROR'
    rig.worker.step()
    assert rig.view['state'] == 'SYNCING' and rig.view['sealedAt']


def test_storage_failure_rolls_back_without_ack(rig):
    rig.start()
    rig.store.check_space = Mock(side_effect=OSError('quota'))
    with pytest.raises(OSError):
        rig.worker.step()
    assert not rig.acked and not rig.store.query('SELECT 1 FROM installation_samples')


def test_unreconciled_mission_prevents_test_polling(rig):
    rig.store.execute("INSERT INTO missions VALUES (7,'{}',1,'READY',NULL,'2026-01-01')")
    with pytest.raises(RuntimeError):
        rig.worker.step()
    assert not rig.backend.request.called and not rig.collector.http.request.called


def add_soil(rig):
    t = rig.view['scope']['targets'][0]
    intent = dict(serialId=51, pins=dict(adc='A0'), channels=dict(SOIL_MOISTURE='S'),
                  samplingIntervalMs=60000, configuration=dict(enabled=True, pin='A0', dryAdc=800,
                  wetAdc=350, disconnectedLow=2, disconnectedHigh=1021))
    physical = dict(serialId=51, setupId=52, serial='SOIL-1', channels=[
        dict(channelCode='S', measurementCode='SOIL_MOISTURE', channelId=103)])
    t['sensors'].append(dict(**physical, driverId=53, driverCode='SOIL_MOISTURE',
                              driverVersion='1.0.0', samplingIntervalMs=60000))
    rig.cluster['configuration']['sensors'].append(dict(physical, driverCode='SOIL_MOISTURE_ANALOG', signalPin='A0'))
    rig.cluster['configuration']['setupSensors'].append(intent)
    payload = json.loads(rig.offer['payloadJson'])
    payload['sensors'].append(dict(**intent, setupId=52, serial='SOIL-1', driverId=53,
                                   driverCode='SOIL_MOISTURE', driverVersion='1.0.0'))
    raw = encode(payload)
    digest = hashlib.sha256(raw.encode()).hexdigest()
    rig.offer.update(payloadHash=digest, payloadJson=raw)
    t['payloadHash'] = digest
    rig.queue[-1]['configurationHash'] = digest
    rig.queue[-1]['measurements'].append(dict(sensorInstanceCode='SOIL-1', channelCode='S',
                                                value=45, qualityStatus='VALID'))
    return intent


def test_soil_calibration_and_dht_share_one_source_record(rig):
    intent = add_soil(rig)
    rig.start()
    intent['configuration']['dryAdc'] = 700
    with pytest.raises(ValueError):
        rig.worker.step()
    assert not rig.acked
    intent['configuration']['dryAdc'] = 800
    rig.worker.step()
    assert len(rig.posts[-1][1]['records'][0]['measurements']) == 3
    assert rig.view['receiptKeys'] == ['r8:s2']


def test_one_registration_cannot_claim_other_dht(rig):
    rig.start()
    rig.queue[1]['measurements'][1]['sensorInstanceCode'] = 'DHT-OTHER'
    rig.worker.step()
    assert not rig.acked and rig.view['state'] == 'FAILED'


def test_new_origin_cannot_receive_pending_data(rig):
    rig.start()
    rig.lost = 'records'
    with pytest.raises(TimeoutError):
        rig.worker.step()
    rig.backend.base_url = 'https://other.example.test'
    rig.restart()
    rig.backend.request.reset_mock()
    with pytest.raises(ValueError):
        rig.worker.step()
    rig.backend.request.assert_not_called()
    assert status(rig.store)['installation_ground']['unconfirmed_commands'] == 1


def test_two_zones_survive_restart_between_record_batches(rig):
    other = deepcopy(rig.view['scope']['targets'][0])
    other.update(deviceCode='nodeB', zoneId=3, sensorGatewaySerialId=130, sensorGatewaySetupId=140,
                 sensorGatewayId=142, sensorNodeId=121, registrationId=108, clusterConfigurationId=191,
                 clusterHash='c'*64, sensorConfigurationId=181)
    sensor = other['sensors'][0]
    sensor.update(serial='S2', serialId=131, setupId=132)
    for point in sensor['channels']:
        point['channelId'] += 100
    payload = json.loads(rig.offer['payloadJson'])
    payload.update(sensorNodeId=121, sensorNodeCode='nodeB', sensorGatewayId=142, zoneId=3)
    payload['sensors'][0].update(serial='S2', serialId=131, setupId=132)
    raw = encode(payload)
    other['payloadHash'] = hashlib.sha256(raw.encode()).hexdigest()
    offer = dict(rig.offer, configurationId=181, payloadJson=raw, payloadHash=other['payloadHash'])
    cluster = deepcopy(rig.cluster)
    cluster.update(id=191, hash='c'*64)
    cluster['configuration'].update(zoneId=3, nodeCode='nodeB', sensorGatewaySerialId=130)
    cluster['configuration']['sensors'][0].update(serial='S2', serialId=131, setupId=132)
    cluster['configuration']['setupSensors'][0].update(serialId=131)
    rig.view['scope']['targets'].append(other)
    registry = rig.collector.registry
    registry.trusted['nodeB'] = dict(registry.trusted['node'], deviceCode='nodeB', zoneId=3,
                                     sourceGatewayId=142, token='second-device-key')
    registry.register({'X-Device-Code': 'nodeB', 'X-Device-Token': 'second-device-key'},
                      dict(deviceCode='nodeB', farmId=1, zoneId=3, firmwareVersion='1.1.0',
                           deviceType='ESP8266_SENSOR'), '192.168.4.3')
    record = dict(rig.record(2, rig.now+1), deviceCode='nodeB', recordId='nodeB-2',
                  configurationId=181, configurationHash=other['payloadHash'])
    for point in record['measurements']:
        point['sensorInstanceCode'] = 'S2'

    seen = []

    def sensor_http(method, url, headers, body=None):
        if headers['X-Device-Code'] != 'nodeB':
            return rig.sensor(method, url, headers, body)
        assert url.startswith('http://192.168.4.3/')
        if url.endswith('/config'):
            return signed_result(offer, headers, method=method)
        if url.endswith('/info'):
            return dict(success=True, deviceCode='nodeB', nodeId=121, farmId=1, zoneId=3,
                        pendingRecords=1, firmwareVersion='1.1.0',
                        sequenceCursor=2 if seen else 1)
        if url.endswith('/health'):
            return dict(success=True, deviceCode='nodeB', gatewayConnected=True, demoMode=False,
                        storageHealthy=True, timeSynced=True)
        if '/data?' in url:
            seen.append(True)
            return dict(success=True, deviceCode='nodeB', records=[record], count=1, afterSequence=1)
        return rig.sensor(method, url, headers, body)

    def backend(method, path, body=None):
        if path == CLUSTERS:
            return [deepcopy(cluster), deepcopy(rig.cluster)]
        if path.endswith('/191/acknowledge'):
            assert body == dict(version=1, hash='c'*64)
            cluster['uavGatewayAcknowledgedAt'] = stamp(rig.now)
            return deepcopy(cluster)
        if path.endswith('?afterId=180'):
            return [offer]
        return rig.request(method, path, body)

    report = rig.backend.report_driver_catalog.side_effect
    rig.backend.report_driver_catalog.side_effect = lambda body: dict(report(body), sourceGatewayId=body['sourceGatewayId'])
    rig.collector.http.request.side_effect = sensor_http
    rig.backend.request.side_effect = backend
    rig.worker.step()
    rig.start()
    rig.worker.step()
    assert not rig.posts[-1][1]['endCollection']
    rig.restart()
    rig.worker.step()
    assert rig.posts[-1][1]['endCollection']
    rig.worker.step()
    assert rig.view['sealedAt']
    assert rig.acked == ['node-2', 'nodeB-2']
    assert set(rig.posts[-1][1]['receiptKeys']) == {'r8:s2', 'r108:s2'}


def test_cursor_retains_old_queue_even_if_clock_was_ahead(rig):
    rig.start()
    rig.cursor = 25
    rig.queue = [rig.record(i, rig.now) for i in range(1, 26)]
    original = deepcopy(rig.queue)
    assert not rig.worker.step()
    assert not rig.acked
    rig.queue.append(rig.record(65, rig.now))
    rig.lost = 'ack'
    with pytest.raises(TimeoutError):
        rig.worker.step()
    assert rig.acked == ['node-65'] and rig.queue == original
    rig.restart()
    assert not rig.worker.step()
    assert rig.view['receiptKeys'] == []
    rig.now += 2
    rig.worker.step()
    rig.worker.step()
    assert rig.view['sealedAt'] and rig.view['receiptKeys'] == ['r8:s65']
    assert rig.acked == ['node-65'] and rig.queue == original
    assert not rig.store.query('SELECT 1 FROM measurements')


def test_legacy_waits_for_new_sequence_then_acks_only_new_reading(rig):
    rig.cursor = None
    rig.start()
    assert not rig.worker.step()
    rig.queue.append(rig.record(3, rig.now))
    rig.worker.step()
    assert rig.acked == ['node-3']
    assert [r['sequence'] for r in rig.queue] == [1, 2]


@pytest.mark.parametrize('invalid', ['unconfirmed', 'wrong_echo', 'older', 'reordered'])
def test_cursor_contract_fail_closed(rig, invalid):
    rig.start()

    def tamper(method, url, **kwargs):
        result = rig.sensor(method, url, **kwargs)
        if '/data?' in url:
            if invalid == 'unconfirmed':
                result.pop('afterSequence')
            elif invalid == 'wrong_echo':
                result['afterSequence'] += 1
            elif invalid == 'older':
                result['records'] = [rig.queue[0]]
            else:
                result['records'].insert(0, rig.record(3, rig.now))
                result['count'] += 1
        return result

    rig.collector.http.request.side_effect = tamper
    rig.worker.step()
    assert rig.view['state'] == 'FAILED' and not rig.acked
    assert not rig.store.query('SELECT 1 FROM installation_samples')


@pytest.mark.parametrize('defect', ['driver', 'pin', 'profile', 'constraint'])
def test_no_collection_on_wiring_disagreement(rig, defect):
    rig.start()
    cluster = rig.cluster['configuration']
    if defect == 'driver':
        cluster['sensors'][0]['driverCode'] = 'SOIL_MOISTURE'
    elif defect == 'pin':
        cluster['sensors'][0]['signalPin'] = 'GPIO5'
    elif defect == 'profile':
        cluster['sensorBoardCode'] = 'UNKNOWN'
    else:
        rig.manifest['drivers'][0]['pinConstraints']['data'].remove(4)
    with pytest.raises(ValueError):
        rig.worker.step()
    assert not any('/data?' in c.args[1] for c in rig.collector.http.request.call_args_list)
    assert not rig.acked


@pytest.mark.parametrize('field,value', [('dryAdc', 350), ('wetAdc', 1021), ('disconnectedLow', -1),
                                         ('disconnectedHigh', 1024), ('dryAdc', True)])
def test_invalid_soil_calibration_rejected_even_when_hash_matches(rig, field, value):
    intent = add_soil(rig)
    intent['configuration'][field] = value
    payload = json.loads(rig.offer['payloadJson'])
    payload['sensors'][1]['configuration'][field] = value
    raw = encode(payload)
    digest = hashlib.sha256(raw.encode()).hexdigest()
    rig.offer.update(payloadJson=raw, payloadHash=digest)
    rig.view['scope']['targets'][0]['payloadHash'] = digest
    with pytest.raises(ValueError):
        rig.worker.step()
    assert not rig.acked and not rig.posts and not rig.cluster['uavGatewayAcknowledgedAt']


@pytest.mark.parametrize('health', ['SIMULATED', 'DISABLED', 'NOT_INITIALIZED', 'INVALID_CONFIGURATION'])
def test_physical_driver_required_even_with_signed_config(rig, health):
    rig.start()
    driver = rig.manifest['drivers'][0]
    driver.update(configured=health != 'DISABLED', health=dict(status=health))
    rig.worker.step()
    assert rig.view['state'] == 'FAILED'
    assert not rig.acked
    assert not any('/data?' in c.args[1] for c in rig.collector.http.request.call_args_list)


def test_partial_dht_and_complete_soil_do_not_consume_record(rig):
    add_soil(rig)
    rig.start()
    original = deepcopy(rig.queue[-1])
    rig.queue[-1]['measurements'].pop(1)
    rig.queue.append(dict(original, sequence=3, recordId='node-3', measurements=original['measurements'][:2]))
    assert not rig.worker.step()
    assert not rig.acked
    rig.queue.append(dict(original, sequence=4, recordId='node-4'))
    rig.worker.step()
    assert rig.acked == ['node-4']
    assert rig.posts[-1][1]['records'][0]['measurements'] == original['measurements']


def test_full_queue_no_usable_record_is_storage_failure(rig):
    rig.start()
    rig.cursor = 2
    rig.full = True
    rig.worker.step()
    assert rig.posts[-1][1]['errorCode'] == 'STORAGE_FAILURE'
    assert not rig.acked and len(rig.queue) == 2


def test_unsynced_and_partial_first_second_wait_for_next_sample(rig):
    rig.now += 0.5
    rig.start()
    rig.queue[-1]['measuredAt'] = int(rig.now - 2)
    rig.queue.append(dict(rig.record(3, 0), timeSynced=False))
    assert not rig.worker.step()
    assert not rig.acked
    rig.queue.append(rig.record(4, int(rig.now)))
    rig.worker.step()
    assert rig.acked == ['node-4']


def test_future_reading_cannot_be_retimestamped(rig):
    rig.start()
    rig.queue[-1]['measuredAt'] = rig.now + 1
    rig.worker.step()
    assert not rig.acked and rig.posts[-1][1]['errorCode'] == 'CLOCK_UNSYNCED'


def test_driver_changes_between_capture_and_ack(rig):
    rig.start()

    def interrupt(method, url, **kwargs):
        result = rig.sensor(method, url, **kwargs)
        if '/data?' in url:
            rig.manifest['drivers'][0]['configured'] = False
        return result

    rig.collector.http.request.side_effect = interrupt
    with pytest.raises(ValueError):
        rig.worker.step()
    assert rig.store.query('SELECT 1 FROM installation_samples WHERE node_acked=0')
    assert not rig.acked and not rig.view['receiptKeys']


def test_missing_physical_mode_cannot_default_to_real_measurements(rig):
    rig.manifest.pop('demoMode')
    rig.worker.step()
    assert rig.view['state'] == 'FAILED'
    assert not rig.acked and not rig.view['receiptKeys']


def test_restart_before_storage_requires_a_fresh_sequence(rig):
    rig.start()
    rig.cursor = 2
    assert not rig.worker.step()
    rig.queue.append(rig.record(3, rig.now))
    rig.cursor = 3
    rig.restart()
    assert not rig.worker.step()
    rig.queue.append(rig.record(4, rig.now))
    assert rig.worker.step()
    assert rig.acked == ['node-4']
    assert rig.view['receiptKeys'] == ['r8:s4']


@pytest.mark.parametrize('tamper', [False, True])
def test_direct_test_sample_does_not_touch_pending_esp_data(rig, tamper):
    rig.start()
    rig.queue.pop()  # Only the pre-session record exists on the ESP.
    original = deepcopy(rig.queue)
    requests = []

    def direct(method, url, headers, body=None):
        assert '/data?' not in url and not url.endswith('/ack')
        if url.endswith('/info'):
            return dict(rig.sensor(method, url, headers, body), installationSampleVersion=1)
        if not url.endswith('/installation-sample'):
            return rig.sensor(method, url, headers, body)
        requests.append(body)
        assert method == 'POST' and body['cursor'] == 1
        assert rig.now < body['expiresAt'] <= rig.now + 30
        proof = headers['X-Provisioning-Signature']
        if len(requests) == 1:
            return {'busy': True}
        raw = encode(rig.record(2, rig.now))
        signature = sign('p' * 32, 'SAMPLE\n' + proof + '\n' + raw)
        return dict(recordJson=raw + (' ' if tamper else ''), signature=signature)

    rig.collector.http.request.side_effect = direct
    assert not rig.worker.step()
    if tamper:
        rig.worker.step()
        assert rig.view['state'] == 'FAILED' and not rig.store.query('SELECT * FROM installation_samples')
    else:
        rig.lost = 'records'
        with pytest.raises(TimeoutError):
            rig.worker.step()
        assert tuple(rig.store.query('SELECT node_ack_required,node_acked,ack_requested FROM installation_samples')[0]) == (0, 0, 0)
        rig.restart()
        for _ in range(5):
            rig.now += 5
            rig.worker.step()
            if rig.view['sealedAt']:
                break
        assert rig.view['sealedAt'] and rig.view['receiptKeys'] == ['r8:s2']
        first, second = [b for action, b in rig.posts if action == 'records']
        assert first == second
    assert len(requests) == 2 and not rig.acked and rig.queue == original
    assert not rig.store.query('SELECT 1 FROM measurements')


def test_shared_dht_driver_still_rejects_pin_conflicts(rig):
    t = rig.view['scope']['targets'][0]
    cfg = rig.cluster['configuration']
    payload = json.loads(rig.offer['payloadJson'])
    channels = [dict(channelCode='T2', measurementCode='AIR_TEMPERATURE', channelId=201),
                dict(channelCode='H2', measurementCode='AIR_HUMIDITY', channelId=202)]
    physical = dict(serialId=61, setupId=62, serial='S2', channels=channels)
    t['sensors'].append(dict(t['sensors'][0], **physical))
    cfg['sensors'].append(dict(cfg['sensors'][0], **physical))
    intent = dict(cfg['setupSensors'][0], serialId=61, channels=dict(TEMPERATURE='T2', HUMIDITY='H2'))
    cfg['setupSensors'].append(intent)
    payload['sensors'].append(dict(payload['sensors'][0], **intent, setupId=62, serial='S2'))
    raw = encode(payload)
    t['payloadHash'] = hashlib.sha256(raw.encode()).hexdigest()
    rig.offer.update(payloadJson=raw, payloadHash=t['payloadHash'])
    with pytest.raises(ValueError):
        rig.worker.step()
    assert not rig.posts and not rig.acked
