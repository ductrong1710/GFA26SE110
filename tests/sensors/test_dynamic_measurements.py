"""Mixed-schema ingestion and immutable delivery, without physical devices."""
import copy
import json
from unittest.mock import Mock

import pytest

from gateway.backend.delivery import SyncWorker
from gateway.backend.targets import AuthorizedCollectionTargets
from gateway.sensors.collection import Collector, RegistrationRegistry, _validate_record
from gateway.storage import Store
from tests.backend.test_backend import FakeBackend
from tests.sensors.test_sensors import BODY, HEADERS, RECORD, SensorHttp, TRUSTED


def v2(sequence=1):
    return dict(schemaVersion=2, deviceCode='SENSOR-001', recordId=f'SENSOR-001-{sequence}',
                sequence=sequence, measuredAt=1735689600, timeSynced=True, uptimeMs=1000,
                state='PENDING', configurationId=17, configurationVersion=3,
                configurationHash='a'*64, measurements=[dict(sensorInstanceCode='SERIAL-1',
                channelCode='custom.temperature', value=23.5, qualityStatus='VALID')])


@pytest.fixture
def setup(tmp_path):
    store = Store(tmp_path/'dynamic.db', min_free_bytes=0)
    trusted = TRUSTED[0] | {'sourceGatewayId': 42}
    registry = RegistrationRegistry(store, [trusted])
    registry.register(HEADERS, BODY, '192.168.4.2')
    backend = Mock(gateway_id=7)
    backend.collection_targets.return_value = [dict(sensorGatewayId=42, sensorGatewayCode='SG-42',
        sensorNodeId=9, sensorNodeCode='SENSOR-001', farmId=1, zoneId=2, channels=[dict(
        sensorChannelId=11, channelCode='custom.temperature', sensorInstanceCode='SERIAL-1')])]
    auth = AuthorizedCollectionTargets(backend, [trusted], store=store)
    yield store, registry, backend, auth
    store.close()


def test_v2_parser_accepts_dynamic_channel_without_fixed_fields():
    _validate_record(v2(), 'SENSOR-001')


@pytest.mark.parametrize('change', [dict(schemaVersion=True), dict(schemaVersion=3),
    dict(configurationId=0), dict(configurationVersion=True), dict(configurationHash='bad'),
    dict(measurements=[]), dict(measurements=[v2()['measurements'][0]]*2)])
def test_invalid_v2_envelope_rejected(change):
    with pytest.raises(ValueError):
        _validate_record(v2() | change, 'SENSOR-001')


@pytest.mark.parametrize('change', [dict(value=True), dict(value=float('nan')), dict(value=None),
    dict(value=1, qualityStatus='SENSOR_ERROR'), dict(qualityStatus='UNKNOWN'),
    dict(sensorInstanceCode=''), dict(channelCode='bad space'), dict(channelCode='x'*65)])
def test_invalid_measurement_rejected(change):
    row = v2(); row['measurements'][0].update(change)
    with pytest.raises(ValueError):
        _validate_record(row, 'SENSOR-001')


def test_mixed_queue_commits_before_ack_and_syncs_generic_channel(setup):
    store, registry, _, auth = setup
    raw = [copy.deepcopy(RECORD), v2(2)]
    http = SensorHttp(store, raw)
    assert Collector(store, registry, http, authorization=auth).collect('SENSOR-001') == 2
    assert [json.loads(row['payload']) for row in store.query('SELECT payload FROM measurements')] == raw
    backend = FakeBackend()
    assert SyncWorker(store, backend).run_once(now=10)
    body = backend.calls[-1][2]
    assert body['records'][0]['channelCode'] == 'custom.temperature'
    assert body['records'][0]['sensorInstanceCode'] == 'SERIAL-1'
    assert body['records'][0]['sourceRecordKey'] == 'SENSOR-001-2'
    assert body['unresolvedRecords'][0]['payload'] == RECORD


@pytest.mark.parametrize('cause', ['missing', 'instance', 'channel', 'ambiguous', 'no_authority'])
def test_unconfigured_or_unentitled_v2_is_never_saved_or_acked(setup, cause):
    store, registry, backend, auth = setup
    target = backend.collection_targets.return_value[0]
    if cause == 'missing': target.pop('channels')
    if cause == 'instance': target['channels'][0]['sensorInstanceCode'] = 'OTHER'
    if cause == 'channel': target['channels'][0]['channelCode'] = 'other'
    if cause == 'ambiguous': target['channels'].append(dict(target['channels'][0]))
    if cause == 'no_authority': backend.collection_targets.side_effect = TimeoutError()
    http = SensorHttp(store, [v2()])
    with pytest.raises((ValueError, OSError)):
        Collector(store, registry, http, authorization=auth).collect('SENSOR-001')
    assert not store.query('SELECT * FROM measurements') and not http.acks


def test_lost_node_ack_reopen_and_wan_retry_keep_original_payload(setup, tmp_path):
    store, registry, _, auth = setup
    http = SensorHttp(store, [v2()], ack_error=True)
    collector = Collector(store, registry, http, authorization=auth)
    with pytest.raises(TimeoutError): collector.collect('SENSOR-001')
    original = dict(store.query('SELECT * FROM measurements')[0])
    store.close(); reopened = Store(tmp_path/'dynamic.db', min_free_bytes=0)
    try:
        registry.store = reopened; collector.store = reopened; auth.store = reopened; http.store = reopened
        http.ack_error = False
        assert collector.collect('SENSOR-001') == 1
        backend = FakeBackend(); backend.fail = TimeoutError()
        worker = SyncWorker(reopened, backend)
        assert not worker.run_once(now=10)
        saved = reopened.query("SELECT payload FROM outbox WHERE kind='sync'")[0][0]
        backend.fail = None
        assert SyncWorker(reopened, backend).run_once(now=1000)
        assert reopened.query("SELECT payload FROM outbox WHERE kind='sync'")[0][0] == saved
        assert json.loads(saved) == backend.calls[-1][2]
        row = reopened.query('SELECT * FROM measurements')[0]
        for field in ('payload', 'collected_at', 'mission_id', 'record_id', 'sequence'):
            assert row[field] == original[field]
    finally: reopened.close()


def test_partial_sensor_error_preserves_raw_without_dropping_valid_point(setup):
    store, registry, backend, auth = setup
    backend.collection_targets.return_value[0]['channels'].append(dict(sensorChannelId=12,
        channelCode='humidity.custom', sensorInstanceCode='SERIAL-1'))
    raw = v2(); raw['measurements'].append(dict(sensorInstanceCode='SERIAL-1',
        channelCode='humidity.custom', value=None, qualityStatus='SENSOR_ERROR'))
    assert Collector(store, registry, SensorHttp(store, [raw]), authorization=auth).collect('SENSOR-001') == 1
    delivery = FakeBackend()
    assert SyncWorker(store, delivery).run_once(now=10)
    body = delivery.calls[-1][2]
    assert len(body['records']) == 1 and body['records'][0]['value'] == 23.5
    assert body['unresolvedRecords'][0]['payload'] == raw


def test_unsynced_v2_has_no_invented_timestamp(setup):
    store, registry, _, auth = setup
    raw = v2() | dict(timeSynced=False, measuredAt=0)
    assert Collector(store, registry, SensorHttp(store, [raw]), authorization=auth).collect('SENSOR-001') == 1
    backend = FakeBackend(); assert SyncWorker(store, backend).run_once(now=10)
    body = backend.calls[-1][2]
    assert body['records'] == [] and body['unresolvedRecords'][0]['payload'] == raw


def test_dynamic_projection_respects_backend_limit_without_splitting_record(setup):
    store, _, _, _ = setup
    for sequence in range(1, 101):
        raw = v2(sequence)
        raw['measurements'] = [dict(sensorInstanceCode='SERIAL-1', channelCode=f'channel-{i}',
            value=i, qualityStatus='VALID') for i in range(32)]
        store.execute('INSERT INTO measurements(record_id,device_code,sequence,payload,collected_at) VALUES (?,?,?,?,?)',
            (raw['recordId'], raw['deviceCode'], sequence, json.dumps(raw), '2025-01-01T00:01:00Z'))
    backend = FakeBackend(); worker = SyncWorker(store, backend)
    for index in range(4): assert worker.run_once(now=10+index)
    assert [len(call[2]['records']) for call in backend.calls] == [992, 992, 992, 224]
    assert store.query('SELECT COUNT(*) FROM measurements WHERE synced=1')[0][0] == 100
    for _, _, batch in backend.calls:
        ids = {point['sourceRecordKey'] for point in batch['records']}
        assert all(sum(point['sourceRecordKey'] == key for point in batch['records']) == 32 for key in ids)


def test_existing_v1_outbox_is_not_reprojected_when_v2_arrives(setup):
    store, registry, _, auth = setup
    assert Collector(store, registry, SensorHttp(store), authorization=auth).collect('SENSOR-001') == 1
    backend = FakeBackend(); backend.fail = TimeoutError()
    worker = SyncWorker(store, backend); assert not worker.run_once(now=10)
    frozen = store.query("SELECT payload FROM outbox WHERE kind='sync'")[0][0]
    assert Collector(store, registry, SensorHttp(store, [v2(2)]), authorization=auth).collect('SENSOR-001') == 1
    backend.fail = None; assert worker.run_once(now=1000)
    assert store.query("SELECT payload FROM outbox WHERE kind='sync' ORDER BY id")[0][0] == frozen
    assert json.loads(frozen) == backend.calls[-1][2]
    assert worker.run_once(now=1001)
    assert backend.calls[-1][2]['batchKey'] != json.loads(frozen)['batchKey']
    assert backend.calls[-1][2]['records'][0]['sensorInstanceCode'] == 'SERIAL-1'
