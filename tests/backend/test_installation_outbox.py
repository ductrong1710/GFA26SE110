"""Fault boundaries for MF01. Temporary SQLite, simulated ESP transport and Backend."""
from copy import deepcopy
import json
import sqlite3
import subprocess
import sys
from uuid import uuid4

import pytest

from gateway.backend.delivery import encode
from gateway.main import status
from gateway.network.http import HttpError
from tests.backend.test_installation import Rig, add_soil


@pytest.fixture
def rig(tmp_path):
    r = Rig(tmp_path)
    try:
        yield r
    finally:
        r.store.close()


def pending(rig):
    row, = rig.store.query('SELECT * FROM installation_commands WHERE receipts IS NULL')
    return dict(row)


def interrupt_post(rig, exc):
    def reject(method, path, body=None):
        if method == 'POST' and path.endswith('/records'):
            raise exc
        return rig.request(method, path, body)
    rig.backend.request.side_effect = reject


def test_replay_identical_after_wan_loss_and_retry_after(rig):
    rig.start()
    interrupt_post(rig, HttpError(429, retry_after=12))
    with pytest.raises(HttpError):
        rig.worker.step()
    saved = pending(rig)
    sent = rig.backend.request.call_args.args[2]
    assert saved['delivery_state'] == 'RETRY' and saved['attempts'] == 1
    assert saved['payload'] == encode(sent) and saved['next_attempt'] == rig.now + 12
    assert saved['last_error'] == 'POST_HTTP_429'
    rig.restart()
    rig.now += 11
    rig.collector.http.request.reset_mock()
    assert not rig.worker.step()
    assert pending(rig) == saved
    rig.now += 1
    interrupt_post(rig, TimeoutError('sensitive message'))
    with pytest.raises(TimeoutError):
        rig.worker.step()
    assert pending(rig)['next_attempt'] == rig.now + 4
    assert pending(rig)['attempts'] == 2
    assert 'sensitive' not in encode(status(rig.store))
    rig.backend.request.side_effect = rig.request
    rig.now += 4
    rig.worker.step()
    assert rig.posts[-1] == ('records', sent)
    assert rig.acked == ['node-2']
    rig.collector.http.request.assert_not_called()
    rig.worker.step()
    row, = rig.store.query("SELECT * FROM installation_commands WHERE action='records'")
    assert row['attempts'] == 3 and row['confirmed_at'] == rig.now
    assert row['delivery_state'] == 'RECEIVED' and row['last_error'] is None
    assert status(rig.store)['installation_outbox'] == {'counts': {'RECEIVED': 3}, 'unconfirmed': []}


@pytest.mark.parametrize('http_status', [400, 401, 403, 404, 409, 413, 422])
def test_rejections_held_until_review_and_same_scope(rig, http_status):
    rig.start()
    interrupt_post(rig, HttpError(http_status))
    with pytest.raises(HttpError):
        rig.worker.step()
    cmd = pending(rig)
    assert cmd['delivery_state'] == 'HELD'
    assert cmd['last_error'] == f'POST_HTTP_{http_status}'
    rig.now += 10
    rig.restart()
    rig.backend.request.side_effect = rig.request
    assert not rig.worker.step() and pending(rig) == cmd
    rid = cmd['request_id']
    assert not rig.worker.outbox.release(rid, 'https://another.test')
    assert rig.worker.outbox.release(rid, rig.worker.origin)
    assert not rig.worker.outbox.release(rid, rig.worker.origin)
    rig.view['canCollect'] = False
    assert not rig.worker.step() and not rig.view['receiptKeys']
    rig.view['canCollect'] = True
    assert rig.worker.step() and encode(rig.posts[-1][1]) == cmd['payload']
    assert rig.acked == ['node-2']


@pytest.mark.parametrize('field', ['missing', 'duplicate', 'extra', 'wrong_total', 'hash', 'request', 'session', 'execution'])
def test_bad_receipt_replay_requires_exact_batch_and_total(rig, field):
    rig.start()

    def bad(method, path, body=None):
        result = deepcopy(rig.request(method, path, body))
        if method == 'POST' and path.endswith('/records'):
            if field == 'missing':
                result['receiptKeys'] = []
            elif field == 'duplicate':
                result['receiptKeys'] *= 2
            elif field == 'extra':
                result['receiptKeys'].append('r8:s12')
            elif field == 'wrong_total':
                result['session']['receiptKeys'].append('r8:s12')
            elif field == 'hash':
                result['payloadHash'] = '0' * 64
            elif field == 'request':
                result['requestId'] = str(uuid4())
            else:
                result['session'][field + 'Id'] = str(uuid4())
        return result

    rig.backend.request.side_effect = bad
    with pytest.raises(ValueError):
        rig.worker.step()
    assert pending(rig)['last_error'] == 'RECEIPT_INVALID'
    assert not rig.view['sealedAt']
    assert rig.store.query('SELECT receipt_key FROM installation_evidence')[0][0] is None
    rig.backend.request.side_effect = rig.request
    rig.restart()
    assert rig.worker.step()
    assert rig.posts[-2] == rig.posts[-1]
    assert len(rig.accepted) == 2 and rig.acked == ['node-2']
    assert rig.worker.step() and rig.view['sealedAt']


@pytest.mark.parametrize('state', ['INVALIDATED', 'EXPIRED', 'CANCELLED'])
def test_closed_unaccepted_request_kept_without_late_upload_or_cross_session_move(rig, state):
    rig.start()
    interrupt_post(rig, TimeoutError())
    with pytest.raises(TimeoutError):
        rig.worker.step()
    cmd = pending(rig)
    rig.view.update(state=state, current=False, canCollect=False)
    rig.restart()
    rig.backend.request.side_effect = rig.request
    rig.collector.http.request.reset_mock()
    assert not rig.worker.step()
    held = pending(rig)
    assert held['delivery_state'] == 'HELD' and held['payload'] == cmd['payload']
    assert not rig.worker.outbox.release(cmd['request_id'], rig.worker.origin)
    rig.collector.http.request.assert_not_called()
    assert [a for a, _ in rig.posts] == ['start']
    rig.view.update(sessionId=str(uuid4()), executionId=str(uuid4()), state='PREPARED',
                    current=True, startedAt=None, blockers=[], canCollect=False)
    rig.start()
    rig.queue.append(rig.record(3, rig.now))
    rig.worker.step()
    assert rig.view['receiptKeys'] == ['r8:s3']
    rows = rig.store.query('SELECT DISTINCT session_id,sample_key,receipt_key FROM installation_evidence ORDER BY sample_key')
    assert [tuple(r) for r in rows] == [(cmd['session_id'], 'r8:s2', None), (rig.view['sessionId'], 'r8:s3', 'r8:s3')]
    assert not rig.store.query('SELECT 1 FROM measurements')


@pytest.mark.parametrize('lost', ['start', 'records', 'complete', 'failure'])
def test_closed_session_only_reconciles_accepted_requests(rig, lost):
    if lost == 'start':
        assert rig.worker.step()  # prepare and ACK the cluster
    else:
        rig.start()
    if lost == 'complete':
        rig.worker.step()
    if lost == 'failure':
        rig.collector.clock_is_synced = lambda: False
    rig.lost = lost
    with pytest.raises(TimeoutError):
        rig.worker.step()
    original = rig.posts[-1]
    if lost in ('start', 'records'):
        rig.view.update(state='EXPIRED', current=False, canCollect=False)
    rig.restart()
    rig.now += 950
    rig.collector.http.request.reset_mock()
    assert rig.worker.step()
    assert rig.posts[-1] == original
    rig.collector.http.request.assert_not_called()
    assert not rig.store.query('SELECT 1 FROM installation_commands WHERE receipts IS NULL')
    assert status(rig.store)['installation_ground']['sealed'] == int(lost == 'complete')


def test_ack_absence_without_prior_intent_is_not_confirmation(rig):
    rig.start()
    def disappear(method, url, **kwargs):
        result = rig.sensor(method, url, **kwargs)
        if '/data?' in url:
            rig.queue = rig.queue[:1]
        return result
    rig.collector.http.request.side_effect = disappear
    with pytest.raises(ValueError, match='SOURCE_DISAPPEARED_BEFORE_ACK'):
        rig.worker.step()
    assert pending(rig)['delivery_state'] == 'HELD'
    assert not rig.acked and not rig.view['receiptKeys']
    assert tuple(rig.store.query('SELECT node_acked,ack_requested FROM installation_samples')[0]) == (0, 0)


def test_per_channel_evidence_immutable_and_scoped(rig):
    add_soil(rig)
    rig.start()
    rig.worker.step()
    rows = rig.store.query('SELECT * FROM installation_evidence ORDER BY channel_id')
    assert [(r['serial_id'], r['channel_id'], r['channel_code']) for r in rows] == [
        (31, 101, 'T'), (31, 102, 'H'), (51, 103, 'S')]
    for row in rows:
        assert row['session_id'] == rig.view['sessionId'] and row['execution_id'] == rig.view['executionId']
        assert row['request_id'] == rig.posts[-1][1]['requestId']
        assert row['configuration_hash'] == rig.offer['payloadHash'] and row['configuration_id'] == 81
        assert row['measured_at'] == rig.now - 1 and row['collected_at'] == rig.now
        assert row['receipt_key'] == row['sample_key'] == 'r8:s2' and row['record_id'] == 'node-2'
    for sql in ("UPDATE installation_commands SET payload='{}'",
                "UPDATE installation_commands SET receipts=NULL",
                "UPDATE installation_sessions SET snapshot='{}'",
                "UPDATE installation_samples SET source='{}'"):
        with pytest.raises(sqlite3.IntegrityError):
            rig.store.execute(sql)
    assert rig.worker.step() and rig.view['sealedAt']


def test_no_seal_on_delete_or_unexpected_backend_key(rig):
    rig.start()
    rig.worker.step()
    rig.view['receiptKeys'].append('r9:s9')
    with pytest.raises(ValueError):
        rig.worker.step()
    rig.view['receiptKeys'].pop()
    rig.store.execute('DELETE FROM installation_samples')
    with pytest.raises(ValueError):
        rig.worker.step()
    assert not rig.view['sealedAt']


def test_crash_after_sensor_ack_before_backend_post(tmp_path):
    # Abrupt process termination bypasses SQLite close and Python cleanup.
    code = """
import os, sys
from pathlib import Path
from tests.backend.test_installation import Rig
r = Rig(Path(sys.argv[1]))
r.start()
def crash(method, path, body=None):
    if method == 'POST' and path.endswith('/records'):
        os._exit(73)
    return r.request(method, path, body)
r.backend.request.side_effect = crash
r.worker.step()
"""
    result = subprocess.run([sys.executable, '-c', code, str(tmp_path)], timeout=30)
    assert result.returncode == 73
    r = Rig(tmp_path)
    try:
        cmd = pending(r)
        assert cmd['delivery_state'] == 'SENDING'
        assert r.store.query('PRAGMA integrity_check')[0][0] == 'ok'
        assert r.store.query('SELECT node_acked FROM installation_samples')[0][0] == 1
        saved = r.store.query('SELECT * FROM installation_sessions')[0]
        r.view.update(json.loads(saved['snapshot']), state='RUNNING', startedAt=saved['started_at'],
                      blockers=[], canCollect=True)
        r.now += 5
        assert r.worker.step()
        assert r.posts == [('records', json.loads(cmd['payload']))]
        r.collector.http.request.assert_not_called()
        assert r.worker.step() and r.view['sealedAt']
    finally:
        r.store.close()


@pytest.mark.parametrize('previous', [5, 6])
def test_upgrade_keeps_pending_delivery_and_confirmed_start(rig, tmp_path, previous):
    from pathlib import Path
    from gateway.storage import Store
    from gateway.backend.installation_outbox import InstallationOutbox

    rig.start()
    interrupt_post(rig, TimeoutError())
    with pytest.raises(TimeoutError):
        rig.worker.step()
    saved = pending(rig)
    db_path = tmp_path / 'upgrade.db'
    migrations = Path(__file__).parents[2] / 'gateway/storage/migrations'
    with sqlite3.connect(db_path) as db:
        for version in range(1, previous + 1):
            db.executescript(next(migrations.glob(f'{version:03}_*.sql')).read_text())
        db.execute(f'PRAGMA user_version={previous}')
        for table in ('installation_sessions', 'installation_commands', 'installation_samples'):
            fields = ','.join(r[1] for r in db.execute(f'PRAGMA table_info({table})'))
            rows = rig.store.query(f'SELECT {fields} FROM {table}')
            assert rows
            db.executemany(f"INSERT INTO {table} VALUES ({','.join('?' for _ in rows[0])})", rows)
    upgraded = Store(db_path, min_free_bytes=1)
    try:
        assert upgraded.query('PRAGMA user_version')[0][0] == 7
        assert upgraded.query('SELECT node_ack_required FROM installation_samples')[0][0] == 1
        assert not upgraded.query('PRAGMA foreign_key_check')
        outbox = InstallationOutbox(upgraded, rig.clock)
        assert outbox.confirmed(rig.view) == (set(), set(), True)
        cmd = outbox.pending(rig.view)
        assert cmd['request_id'] == saved['request_id']
        assert cmd['delivery_state'] == ('PENDING' if previous == 5 else saved['delivery_state'])
        if previous == 6:
            assert cmd['next_attempt'] == saved['next_attempt'] and cmd['attempts'] == saved['attempts']
        body, keys = outbox.prepare(cmd, rig.view)
        assert encode(body) == saved['payload'] and keys == {'r8:s2'}
        assert upgraded.query('SELECT node_acked FROM installation_samples')[0][0] == 1
    finally:
        upgraded.close()


def test_same_key_changed_content_does_not_replace_saved_sample(rig):
    rig.start()
    interrupt_post(rig, TimeoutError())
    original = deepcopy(rig.queue[1])
    with pytest.raises(TimeoutError):
        rig.worker.step()
    cmd = pending(rig)
    rig.view.update(state='CANCELLED', canCollect=False, current=False)
    rig.backend.request.side_effect = rig.request
    rig.worker.step()
    rig.view.update(sessionId=str(uuid4()), executionId=str(uuid4()), state='PREPARED',
                    current=True, startedAt=None, blockers=[], canCollect=False)
    rig.start()
    rig.cursor = 1
    changed = rig.record(2, rig.now)
    changed['measurements'][0]['value'] = 28
    rig.queue.append(changed)
    with pytest.raises(sqlite3.IntegrityError, match='installation source conflict'):
        rig.worker.step()
    assert rig.acked == ['node-2']
    assert pending(rig)['payload'] == cmd['payload']
    assert json.loads(rig.store.query('SELECT source FROM installation_samples')[0][0]) == original


def test_receipt_and_session_transition_commit_together(rig):
    rig.start()
    rig.store.execute("""CREATE TRIGGER interrupt_confirm BEFORE UPDATE ON installation_sessions
                         WHEN NEW.state='SYNCING' BEGIN SELECT RAISE(ABORT,'simulated write failure'); END""")
    with pytest.raises(sqlite3.IntegrityError):
        rig.worker.step()
    assert pending(rig)['delivery_state'] == 'SENDING'
    assert rig.store.query('SELECT state FROM installation_sessions')[0][0] == 'RUNNING'
    assert rig.view['receiptKeys'] == ['r8:s2']
    rig.store.execute('DROP TRIGGER interrupt_confirm')
    rig.restart()
    assert rig.worker.step()
    assert rig.posts[-2] == rig.posts[-1]
    assert rig.acked == ['node-2']
    assert rig.worker.step() and rig.view['sealedAt']


def test_cli_releases_only_held_original_and_does_not_send(rig, monkeypatch, tmp_path, capsys):
    from types import SimpleNamespace
    from gateway.main import main

    rig.start()
    interrupt_post(rig, HttpError(409))
    with pytest.raises(HttpError):
        rig.worker.step()
    saved = pending(rig)
    rig.store.backup(tmp_path / 'gateway.db')
    cfg = SimpleNamespace(backend_url=rig.backend.base_url, gateway_id=rig.backend.gateway_id,
                          data_dir=tmp_path, installation_ground_test_enabled=False,
                          db_max_bytes=2**24, min_free_bytes=1)
    monkeypatch.setattr('gateway.main.Settings.load', lambda _: cfg)
    args = ['retry-installation', saved['request_id']]
    assert main(args) == 2
    cfg.installation_ground_test_enabled = True
    assert main(args) == 0
    assert main(args) == 2
    capsys.readouterr()
    assert main(['status']) == 0
    output = capsys.readouterr().out
    entry, = json.loads(output)['installation_outbox']['unconfirmed']
    assert entry['request_id'] == saved['request_id'] and entry['delivery_state'] == 'PENDING'
    assert 'measurements":[' not in output and 'configurationHash' not in output
    assert 'private' not in output
    assert [action for action, _ in rig.posts] == ['start']


def test_unexpected_remote_receipt_between_read_and_ack_stops_device_ack(rig):
    rig.start()
    def change(method, url, **kwargs):
        result = rig.sensor(method, url, **kwargs)
        if '/data?' in url:
            rig.view['receiptKeys'] = ['r8:s99']
        return result
    rig.collector.http.request.side_effect = change
    with pytest.raises(ValueError, match='RECEIPT_MISMATCH'):
        rig.worker.step()
    assert not rig.acked and len(rig.posts) == 1
    assert pending(rig)['last_error'] == 'ESP_ACK_INVALID'
    assert rig.store.query('SELECT node_acked FROM installation_samples')[0][0] == 0


def test_revocation_immediately_after_ack_never_posts_late_records(rig):
    rig.start()
    def revoke(method, url, **kwargs):
        result = rig.sensor(method, url, **kwargs)
        if url.endswith('/ack'):
            rig.view.update(state='INVALIDATED', current=False, canCollect=False)
        return result
    rig.collector.http.request.side_effect = revoke
    with pytest.raises(ValueError):
        rig.worker.step()
    assert pending(rig)['last_error'] == 'PERMIT_INVALID'
    assert rig.acked == ['node-2'] and len(rig.posts) == 1
    rig.restart()
    assert not rig.worker.step()
    assert pending(rig)['delivery_state'] == 'HELD'
    assert rig.store.query('SELECT source FROM installation_samples WHERE node_acked=1')
    assert not rig.store.query('SELECT 1 FROM measurements')


@pytest.mark.parametrize('state', ['VERIFIED', 'FAILED'])
@pytest.mark.parametrize('lost', [False, True])
def test_sealed_verdict_survives_completion_replay_without_another_sensor_read(rig, state, lost):
    rig.start()
    if state == 'FAILED':
        rig.queue[-1]['measurements'][0].update(qualityStatus='SENSOR_ERROR', value=None)
    assert rig.worker.step()
    assert rig.view['state'] == 'SYNCING'
    sensor_acks = list(rig.acked)

    def grade(method, path, body=None):
        response = rig.request(method, path, body)
        if method == 'POST' and path.endswith('/complete'):
            rig.view.update(state=state, current=state == 'VERIFIED', closedAt=rig.view['sealedAt'],
                            reason='SENSOR_TEST_FAILED' if state == 'FAILED' else None)
            response['session'] = deepcopy(rig.view)
            if lost and len([a for a, _ in rig.posts if a == 'complete']) == 1:
                raise TimeoutError
        return response

    rig.backend.request.side_effect = grade
    if lost:
        with pytest.raises(TimeoutError):
            rig.worker.step()
        original = pending(rig)
        assert original['action'] == 'complete'
        rig.restart()
        rig.now += 950
    rig.collector.http.request.reset_mock()
    assert rig.worker.step()
    rig.collector.http.request.assert_not_called()
    if lost:
        assert original['payload'] == encode(rig.posts[-1][1])
    assert rig.acked == sensor_acks == ['node-2']
    assert tuple(rig.store.query('SELECT state, closed FROM installation_sessions')[0]) == (state, 1)
    assert not rig.store.query('SELECT 1 FROM installation_commands WHERE receipts IS NULL')
    assert not rig.store.query('SELECT 1 FROM measurements')
    assert status(rig.store)['installation_ground']['sealed'] == 1


def test_confirmed_receipts_still_require_source_and_ack_after_restart(rig):
    rig.start()
    rig.worker.step()
    rig.restart()
    keys, devices, started = rig.worker.outbox.confirmed(rig.view)
    assert started and keys == set(rig.view['receiptKeys']) and devices == {'node'}
    # Losing a durable source must never turn a backend receipt into proof of collection.
    rig.store.execute('DELETE FROM installation_samples')
    with pytest.raises(ValueError):
        rig.worker.outbox.confirmed(rig.view)
