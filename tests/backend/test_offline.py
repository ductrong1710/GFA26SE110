import json
from decimal import Decimal
from pathlib import Path
from datetime import datetime, timedelta, timezone
from unittest.mock import Mock
from contextlib import contextmanager
import pytest

from gateway.backend.offline import canonical_proof, sign_proof
from gateway.storage import Store
from gateway.backend.delivery import SyncWorker
from gateway.sensors.collection import Collector, RegistrationRegistry
from tests.sensors.test_sensors import BODY, HEADERS, RECORD, SensorHttp, TRUSTED
from tests.backend.test_backend import FakeBackend

BOOT = 'ffeeddcc-bbaa-9988-7766-554433221100'
ANCHOR = '00112233-4455-6677-8899-aabbccddeeff'
GRANT = '11223344-5566-7788-99aa-bbccddeeff00'
NOW = datetime(2026, 12, 6, 0, 0, 0, tzinfo=timezone.utc)
KEY = 'AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8'


@pytest.fixture
def setup(tmp_path):
    from gateway.backend.offline import OfflineCollection
    store = Store(tmp_path/'offline.db', min_free_bytes=0)
    plan = dict(id=7, gatewayId=7, planRevision=3, status='SCHEDULED',
        scheduledStartAt=(NOW-timedelta(minutes=1)).isoformat(), scheduledEndAt=(NOW+timedelta(minutes=10)).isoformat(),
        targets=[dict(deviceCode='SENSOR-001', sensorNodeId=9)])
    store.execute("INSERT INTO missions VALUES(7,?,3,'READY',NULL,'now')", (json.dumps(plan),))
    node = TRUSTED[0] | dict(sourceGatewayId=42)
    registry = RegistrationRegistry(store, [node]); registry.register(HEADERS, BODY, '192.168.4.2')
    clock = [1000000000]
    anchor = dict(anchorId=ANCHOR, anchorToken='signed-anchor', gatewayId=7, bootSessionId=BOOT,
        serverReceivedAt=NOW.isoformat(), serverSentAt=NOW.isoformat(), expiresAt=(NOW+timedelta(minutes=2)).isoformat())
    scope = dict(sensorGatewayId=42, sensorNodeId=9, sensorNodeCode='SENSOR-001', sensorChannelId=11,
        channelCode='temperature', sensorInstanceCode='DHT-1', farmId=1, zoneId=2, registrationId=8,
        registeredAt=(NOW-timedelta(days=1)).isoformat(), registrationRevokedAt=None,
        validFrom=(NOW-timedelta(seconds=10)).isoformat(), validUntil=(NOW+timedelta(minutes=5)).isoformat())
    grant = dict(grantId=GRANT, grantToken='signed-grant', proofKey=KEY, gatewayId=7, missionId=7, farmId=1,
        bootSessionId=BOOT, timeAnchorId=ANCHOR, anchorServerReceivedAt=NOW.isoformat(), anchorServerSentAt=NOW.isoformat(),
        anchorUtc=NOW.isoformat(), issuedAt=NOW.isoformat(), expiresAt=(NOW+timedelta(minutes=5)).isoformat(),
        planRevision=3, launchSession='approved-session', channels=[scope], revokedAt=None, scopeRevocations=[], collectionAllowed=True)
    backend = Mock(base_url='https://backend.example', gateway_id=7, root='/api/device/gateways/7')
    def respond(method, path, body=None):
        if path.endswith('/time-anchor'):
            assert body == {'bootSessionId': BOOT}; clock[0] += 20000000; return dict(anchor)
        return json.loads(json.dumps(grant))
    backend.request.side_effect = respond
    worker = OfflineCollection(store, backend, [node], boot_id=BOOT, monotonic_ns=lambda:clock[0])
    yield store, registry, backend, worker, clock, grant
    store.close()


def reading(sequence=1):
    return RECORD | dict(sequence=sequence, recordId=f'SENSOR-001-{sequence}', timeSynced=True,
        measuredAt=int(NOW.timestamp())-1, humidity=None)


def test_frozen_proof_uses_the_same_instant_as_scope_validation(setup):
    store, registry, backend, worker, clock, grant = setup
    grant['channels'][0]['validUntil'] = (NOW+timedelta(milliseconds=250)).isoformat()
    worker.prepare(7)
    clock[0] = 1100000000
    def advancing_clock():
        clock[0] += 20000000
        return clock[0]
    worker.clock = advancing_clock
    _, payload = worker.freeze(registry.online()[0], reading(), 7)
    collected = datetime.fromisoformat(payload['records'][0]['collectedAt'])
    # A 20 ms RTT contributes 110 ms of conservative uncertainty.
    assert collected+timedelta(milliseconds=110) < datetime.fromisoformat(grant['channels'][0]['validUntil'])


def test_offline_collect_freezes_proof_before_ack_and_retries_after_reboot(setup, tmp_path):
    from gateway.backend.offline import OfflineCollection
    store, registry, backend, worker, clock, _ = setup
    worker.prepare(7); clock[0] += 1000000000
    backend.request.side_effect = TimeoutError('WAN down')
    http = SensorHttp(store, [reading()], ack_error=True)
    collector = Collector(store, registry, http)
    with pytest.raises(TimeoutError): collector.collect('SENSOR-001', 7, offline=worker)
    original = dict(store.query('SELECT * FROM measurements')[0])
    frozen = store.query('SELECT payload FROM measurement_evidence')[0][0]
    http.ack_error = False; collector.collect('SENSOR-001', 7, offline=worker)
    delivery = FakeBackend(); delivery.fail = TimeoutError()
    assert not SyncWorker(store, delivery).run_once(now=10)
    saved = store.query("SELECT payload FROM outbox WHERE kind='sync'")[0][0]
    trusted_node = registry.online()[0]
    store.close(); reopened = Store(tmp_path/'offline.db', min_free_bytes=0)
    try:
        reboot = OfflineCollection(reopened, backend, list(registry.trusted.values()),
            boot_id='22222222-2222-2222-2222-222222222222', monotonic_ns=lambda:10)
        with pytest.raises(ValueError): reboot.require_node(trusted_node, 7)
        delivery.fail = None; assert SyncWorker(reopened, delivery).run_once(now=1000)
        assert reopened.query("SELECT payload FROM outbox WHERE kind='sync'")[0][0] == saved
        assert reopened.query('SELECT payload FROM measurement_evidence')[0][0] == frozen
        row = reopened.query('SELECT * FROM measurements')[0]
        assert row['collected_at'] == original['collected_at'] and row['payload'] == original['payload']
        item = json.loads(saved)['records'][0]
        assert item['offlineEvidence']['bootSessionId'] == BOOT
        assert item['offlineEvidence']['elapsedMilliseconds'] == 1010
        assert item['collectedAt'] == '2026-12-06T00:00:01.010000Z'
    finally: reopened.close()


@pytest.mark.parametrize('cause', ['expired','reboot','regress','revision','farm','zone','gateway','unbound','revoked','disallowed'])
def test_scope_and_boot_errors_never_ack(setup, cause):
    store, registry, backend, worker, clock, grant = setup
    if cause == 'unbound': grant['channels'][0]['channelCode'] = 'other'
    if cause == 'revoked': grant['scopeRevocations'] = [dict(registrationId=8, revokedAt=NOW.isoformat())]
    if cause == 'disallowed': grant['collectionAllowed'] = False
    if cause in ('farm','zone'): grant['channels'][0][cause+'Id'] = 99
    if cause == 'gateway': grant['gatewayId'] = 99
    http = SensorHttp(store, [reading()])
    with pytest.raises(ValueError):
        worker.prepare(7)
        if cause == 'expired': clock[0] += 301000000000
        if cause == 'reboot': worker.boot_id = '22222222-2222-2222-2222-222222222222'
        if cause == 'regress': clock[0] = 1
        if cause == 'revision': store.execute('UPDATE missions SET plan_revision=4 WHERE id=7')
        Collector(store, registry, http).collect('SENSOR-001', 7, offline=worker)
    assert not http.acks and not store.query('SELECT * FROM measurements')


def test_lost_grant_response_reuses_persisted_anchor(setup):
    store, _, backend, worker, _, grant = setup
    respond = backend.request.side_effect
    def fail(method, path, body=None):
        if path.endswith('/offline-grants'): raise TimeoutError()
        return respond(method, path, body)
    backend.request.side_effect = fail
    with pytest.raises(TimeoutError): worker.prepare(7)
    backend.request.side_effect = respond; worker.prepare(7)
    assert sum(call.args[1].endswith('/time-anchor') for call in backend.request.call_args_list) == 1
    assert worker.status()['grantId'] == GRANT
    assert KEY not in str(worker.status()) and grant['grantToken'] not in str(worker.status())


def test_partial_rejection_preserves_exact_proof_and_rejected_record(setup):
    store, registry, backend, worker, _, grant = setup
    grant['channels'].append(grant['channels'][0] | dict(sensorChannelId=12, channelCode='humidity'))
    worker.prepare(7)
    Collector(store, registry, SensorHttp(store, [reading() | dict(humidity=50)])).collect('SENSOR-001', 7, offline=worker)
    delivery = FakeBackend(); delivery.reject=True
    assert not SyncWorker(store, delivery).run_once(now=10)
    payload = store.query('SELECT payload FROM outbox')[0][0]
    assert not store.query('SELECT synced FROM measurements')[0][0]
    delivery.reject=False; assert SyncWorker(store, delivery).run_once(now=1000)
    assert store.query('SELECT payload FROM outbox')[0][0] == payload


def test_failed_evidence_commit_rolls_back_raw_data_and_never_acks(setup, monkeypatch):
    store, registry, _, worker, _, _ = setup
    worker.prepare(7)
    real = store.transaction
    @contextmanager
    def power_loss():
        with real() as db:
            yield db
            if db.execute('SELECT COUNT(*) FROM measurement_evidence').fetchone()[0]:
                raise OSError('Power loss before commit')
    monkeypatch.setattr(store,'transaction',power_loss)
    http=SensorHttp(store,[reading()])
    with pytest.raises(OSError): Collector(store,registry,http).collect('SENSOR-001',7,offline=worker)
    assert not store.query('SELECT * FROM measurements') and not store.query('SELECT * FROM measurement_evidence')
    assert not http.acks


@pytest.mark.parametrize('change', [dict(gatewayId=9),dict(planRevision=4),dict(bootSessionId=GRANT),
    dict(proofKey='bad'),dict(channels=[]),dict(channels=[None]),dict(anchorUtc='2026-12-06T00:00:01Z'),
    dict(scopeRevocations=[{}]),dict(grantId='bad'),dict(collectionAllowed='yes')])
def test_malformed_grant_response_fails_closed_without_secrets(setup, change):
    store, _, _, worker, _, grant=setup
    grant.update(change)
    with pytest.raises(ValueError) as error: worker.prepare(7)
    assert KEY not in str(error.value) and 'signed-grant' not in str(error.value)
    assert not store.query('SELECT grant_json FROM offline_grants WHERE grant_json IS NOT NULL')


def test_server_revocation_refresh_blocks_further_reads_without_altering_old_evidence(setup):
    store, registry, _, worker, _, grant=setup
    worker.prepare(7)
    Collector(store,registry,SensorHttp(store,[reading()])).collect('SENSOR-001',7,offline=worker)
    before=store.query('SELECT payload FROM measurement_evidence')[0][0]
    grant['collectionAllowed']=False
    worker.prepare(7)
    http=SensorHttp(store,[reading(2)])
    with pytest.raises(ValueError): Collector(store,registry,http).collect('SENSOR-001',7,offline=worker)
    assert not http.acks and store.query('SELECT payload FROM measurement_evidence')[0][0]==before


def test_v2_instance_and_unsynchronized_raw_are_not_relabelled(setup):
    store,registry,_,worker,_,_=setup
    worker.prepare(7)
    raw={k:v for k,v in RECORD.items() if k not in ('temperature','humidity','soilMoisture','lightIntensity','ph','waterLevel','batteryVoltage')}
    raw.update(schemaVersion=2,configurationId=1,configurationVersion=1,configurationHash='a'*64,
        measurements=[dict(sensorInstanceCode='WRONG',channelCode='temperature',value=23,qualityStatus='VALID')])
    bad=SensorHttp(store,[raw])
    with pytest.raises(ValueError): Collector(store,registry,bad).collect('SENSOR-001',7,offline=worker)
    assert not bad.acks
    raw['measurements'][0]['sensorInstanceCode']='DHT-1'
    Collector(store,registry,SensorHttp(store,[raw])).collect('SENSOR-001',7,offline=worker)
    evidence=json.loads(store.query('SELECT payload FROM measurement_evidence')[0][0])
    assert evidence=={'records':[],'unresolved':True}
    backend=FakeBackend(); assert SyncWorker(store,backend).run_once(now=10)
    assert backend.calls[-1][2]['unresolvedRecords'][0]['payload']==raw


def test_same_boot_restart_can_use_grant_but_changed_origin_cannot(setup):
    from gateway.backend.offline import OfflineCollection
    store,registry,backend,worker,clock,_=setup
    worker.prepare(7)
    resumed=OfflineCollection(store,backend,list(registry.trusted.values()),boot_id=BOOT,monotonic_ns=lambda:clock[0])
    assert resumed.require_node(registry.online()[0],7)
    backend.base_url='https://other.example'
    with pytest.raises(ValueError): resumed.require_node(registry.online()[0],7)


def test_zone_expiry_blocks_only_its_channels(setup):
    _,registry,_,worker,clock,grant=setup
    # Overall grant expiry is later than this channel's scope expiry.
    grant['channels'][0]['validUntil']=(NOW+timedelta(seconds=2)).isoformat()
    worker.prepare(7); clock[0]+=1900000000
    with pytest.raises(ValueError): worker.require_node(registry.online()[0],7)


@pytest.mark.parametrize('value',[True,float('nan'),float('inf'),Decimal('1e-29'),Decimal('1000000000000'),Decimal('9.9999999999999999999999999999')])
def test_proof_rejects_values_backend_cannot_represent(value):
    vector=json.loads((Path(__file__).parents[1]/'fixtures/offline-proof-vectors.json').read_text('utf-8'))[0]
    with pytest.raises(ValueError): sign_proof(KEY,vector | {'value':value})


@pytest.mark.parametrize('vector', json.loads((Path(__file__).parents[1]/'fixtures/offline-proof-vectors.json').read_text('utf-8')))
def test_proof_matches_independent_csharp_verified_vector(vector):
    values = vector | {'value': Decimal(vector['value'])}
    assert canonical_proof(values).decode() == vector['canonical']
    assert sign_proof(vector['proofKey'], values) == vector['proof']
    assert sign_proof(vector['proofKey'], values | {'elapsedMilliseconds': 12346}) != vector['proof']
