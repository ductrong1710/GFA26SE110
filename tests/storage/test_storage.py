import sqlite3
import subprocess
import sys
from pathlib import Path

import pytest

from gateway.storage.database import Store
from gateway.storage.private_json import write_private_json


def test_private_json_preserves_prior_state_on_readback_mismatch(tmp_path):
    path = tmp_path / 'state.json'
    path.write_bytes(b'{"version":1}')
    with pytest.raises(ValueError, match='readback failed'):
        write_private_json(path, {'version': 2}, lambda _: {}, 'readback failed')
    assert path.read_bytes() == b'{"version":1}'
    assert list(tmp_path.iterdir()) == [path]


def test_transaction_rollback_and_reopen(tmp_path):
    path = tmp_path / 'gateway.db'
    store = Store(path, min_free_bytes=0)
    assert store.query('PRAGMA journal_mode')[0][0] == 'wal'
    assert store.query('PRAGMA synchronous')[0][0] == 2
    assert store.query('PRAGMA foreign_keys')[0][0] == 1
    with pytest.raises(RuntimeError):
        with store.transaction() as db:
            db.execute("INSERT INTO nodes VALUES ('n',1,1,'192.168.4.2','{}',0)")
            raise RuntimeError('power lost before commit')
    store.close()
    store = Store(path, min_free_bytes=0)
    assert not store.query('SELECT * FROM nodes')
    store.execute("INSERT INTO nodes VALUES ('n',1,1,'192.168.4.2','{}',0)")
    store.close()
    store = Store(path, min_free_bytes=0)
    assert store.query('SELECT device_code FROM nodes')[0][0] == 'n'
    store.close()


def test_foreign_keys_and_backup(tmp_path):
    store = Store(tmp_path/'gateway.db', min_free_bytes=0)
    with pytest.raises(sqlite3.IntegrityError):
        store.execute("INSERT INTO waypoints VALUES (99,1,1,'{}')")
    store.execute("INSERT INTO nodes VALUES ('n',1,1,'192.168.4.2','{}',0)")
    store.backup(tmp_path/'backup.db')
    with sqlite3.connect(tmp_path/'backup.db') as db:
        assert db.execute('PRAGMA integrity_check').fetchone()[0] == 'ok'
        assert db.execute('SELECT COUNT(*) FROM nodes').fetchone()[0] == 1
    store.close()


def test_quota_prevents_new_writes_without_deleting_records(tmp_path):
    store = Store(tmp_path/'gateway.db', min_free_bytes=0)
    store.execute("INSERT INTO nodes VALUES ('n',1,1,'192.168.4.2','{}',0)")
    store.max_bytes = 1
    with pytest.raises(OSError):
        store.check_space()
    assert len(store.query('SELECT * FROM nodes')) == 1
    store.close()


def test_future_schema_is_rejected(tmp_path):
    path = tmp_path/'future.db'
    with sqlite3.connect(path) as db:
        db.execute('PRAGMA user_version=999')
    with pytest.raises(RuntimeError, match='newer'):
        Store(path, min_free_bytes=0)


@pytest.mark.parametrize('commit',[False, True])
def test_abrupt_process_exit_preserves_only_committed_records(tmp_path, commit):
    path = tmp_path/'crash.db'
    script = '''
import os,sys
from gateway.storage.database import Store
s=Store(sys.argv[1],min_free_bytes=0)
with s.transaction() as db:
    db.execute("INSERT INTO nodes VALUES ('n',1,1,'192.168.4.2','{}',0)")
    if sys.argv[2]=='False': os._exit(23)
os._exit(23)
'''
    result = subprocess.run([sys.executable,'-c',script,str(path),str(commit)],timeout=10)
    assert result.returncode == 23
    store = Store(path,min_free_bytes=0)
    try:
        assert len(store.query('SELECT * FROM nodes')) == int(commit)
        assert store.query('PRAGMA integrity_check')[0][0] == 'ok'
    finally:
        store.close()


def test_version_one_upgrade_preserves_pending_telemetry(tmp_path):
    path = tmp_path/'old.db'
    migration = Path(__file__).parents[2]/'gateway/storage/migrations/001_initial.sql'
    with sqlite3.connect(path) as db:
        db.executescript(migration.read_text())
        db.execute('PRAGMA user_version=1')
        db.execute("INSERT INTO missions VALUES (1,'{}',1,'RESULT_PENDING',NULL,'2026-01-01')")
        db.execute("INSERT INTO telemetry(mission_id,payload) VALUES (1,'{\"missionId\":1}')")
    store = Store(path,min_free_bytes=0)
    try:
        assert store.query('PRAGMA user_version')[0][0] == 7
        row = store.query('SELECT * FROM telemetry')[0]
        assert row['payload'] == '{"missionId":1}' and row['state'] == 'PENDING'
        assert row['attempts'] == row['next_attempt'] == 0
    finally:
        store.close()


def test_version_two_upgrade_preserves_pending_outbox_bytes(tmp_path):
    path = tmp_path/'v2.db'
    migrations = Path(__file__).parents[2]/'gateway/storage/migrations'
    payload = '{ "batchKey": "old-key", "records": [] }'
    with sqlite3.connect(path) as db:
        for name in ('001_initial.sql', '002_telemetry_retries.sql'):
            db.executescript((migrations/name).read_text())
        db.execute('PRAGMA user_version=2')
        db.execute("INSERT INTO outbox(kind,identity,payload,members,attempts,next_attempt,error) VALUES ('sync','old-key',?,'[]',4,123,'WAN down')", (payload,))
        original = db.execute('SELECT * FROM outbox').fetchone()
    store = Store(path, min_free_bytes=0)
    try:
        assert store.query('PRAGMA user_version')[0][0] == 7
        assert tuple(store.query('SELECT * FROM outbox')[0]) == original
        assert not store.query('SELECT * FROM offline_grants')
        assert not store.query('SELECT * FROM measurement_evidence')
    finally:
        store.close()


def test_ground_schema_upgrade_preserves_existing_mission_and_pending_records(tmp_path):
    path = tmp_path/'v3.db'
    migrations = Path(__file__).parents[2]/'gateway/storage/migrations'
    with sqlite3.connect(path) as db:
        for name in ('001_initial.sql', '002_telemetry_retries.sql', '003_offline_collection.sql'):
            db.executescript((migrations/name).read_text())
        db.execute('PRAGMA user_version=3')
        db.execute("INSERT INTO missions VALUES (7,'{}',4,'RECOVERY_REQUIRED',NULL,'2026-01-01')")
        db.execute("INSERT INTO nodes VALUES ('n',1,1,'192.168.4.2','{}',0)")
        db.execute("INSERT INTO measurements(record_id,device_code,sequence,payload,collected_at,mission_id) VALUES ('original','n',1,'{ \"source\": 1 }','2026-01-01',7)")
        before = db.execute('SELECT * FROM measurements').fetchone()
    store = Store(path, min_free_bytes=0)
    try:
        assert store.query('PRAGMA user_version')[0][0] == 7
        assert tuple(store.query('SELECT * FROM measurements')[0]) == before
        assert store.query('SELECT state FROM missions')[0][0] == 'RECOVERY_REQUIRED'
        assert not store.query('SELECT * FROM ground_attempt_intents')
    finally:
        store.close()


def test_version_four_upgrade_keeps_operational_outbox_and_measurement(tmp_path):
    path = tmp_path / 'v4.db'
    migrations = Path(__file__).parents[2] / 'gateway/storage/migrations'
    with sqlite3.connect(path) as db:
        for version in range(1, 5):
            db.executescript(next(migrations.glob(f'{version:03}_*.sql')).read_text())
        db.execute('PRAGMA user_version=4')
        db.execute("INSERT INTO nodes VALUES ('n',1,1,'192.168.4.2','{}',0)")
        db.execute("""INSERT INTO measurements(record_id,device_code,sequence,payload,collected_at)
                      VALUES ('n-1','n',1,'{"sequence":1}','2026-01-01')""")
        db.execute("""INSERT INTO outbox(kind,identity,payload,members)
                      VALUES ('sync','old','{"batchKey":"old"}','["n-1"]')""")
        before = {t: db.execute(f'SELECT * FROM {t}').fetchall() for t in ('outbox', 'measurements')}
    store = Store(path, min_free_bytes=0)
    try:
        for table, rows in before.items():
            assert [tuple(r) for r in store.query(f'SELECT * FROM {table}')] == rows
        assert not store.query('SELECT 1 FROM installation_commands')
        assert store.query('PRAGMA user_version')[0][0] == 7
    finally:
        store.close()
