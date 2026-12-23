"""Durable MF01 journal. No operational grant, sync endpoint or sensor transport."""
import json
import uuid

from gateway.backend.delivery import encode
from gateway.backend.installation_contract import (
    TERMINAL, command_hash, instant, matches, project, require, sample_key, snapshot,
)
from gateway.network.http import HttpError
from gateway.sensors.collection import _validate_record


def observe(db, view):
    closed = view['state'] in TERMINAL or view['sealedAt'] is not None
    db.execute("""UPDATE installation_sessions SET state=?,started_at=COALESCE(started_at,?),closed=?
                  WHERE session_id=?""", (view['state'], view.get('startedAt'), int(closed), view['sessionId']))


def _command(cmd, view):
    body = json.loads(cmd['payload'])
    require(cmd['session_id'] == view['sessionId'] and encode(body) == cmd['payload'])
    matches(body, executionId=view['executionId'], requestId=cmd['request_id'])
    require(cmd['payload_hash'] == command_hash(cmd['action'], body))
    return body


def _keys(body):
    return [sample_key(r) for r in body.get('records', [])] + body.get('receiptKeys', [])


def _verify_sources(view, body, samples):
    records = body.get('records', [])
    require(len(samples) == len(records))
    by_key = {sample_key(r): r for r in records}
    require(set(by_key) == {s['sample_key'] for s in samples})
    targets = {t['deviceCode']: t for t in view['scope']['targets']}
    for row in samples:
        require(row['session_id'] == view['sessionId'])
        raw = json.loads(row['source'])
        _validate_record(raw, row['device_code'])
        require(raw['recordId'] == row['record_id'] and row['source'] == encode(raw))
        record = by_key[row['sample_key']]
        require(instant(view['startedAt']) <= raw['measuredAt'] <= record['collectedAt'] < instant(view['expiresAt']))
        expected = project(raw, targets[row['device_code']], record['collectedAt'])
        require(expected is not None and encode(expected) == encode(record), 'SOURCE_MISMATCH')


class InstallationOutbox:
    def __init__(self, store, clock):
        self.store = store
        self.clock = clock

    def enqueue(self, view, action, sources, fields, *, direct=False):
        sid = view['sessionId']
        request = str(uuid.uuid4())
        body = dict(executionId=view['executionId'], requestId=request, **fields)
        payload = encode(body)
        require(len(payload.encode()) <= 262144)
        self.store.check_space(ingestion=action == 'records')
        with self.store.transaction() as db:
            db.execute("""INSERT INTO installation_commands(request_id,session_id,action,payload,payload_hash,created_at)
                          VALUES(?,?,?,?,?,?)""", (request, sid, action, payload, command_hash(action, body), int(self.clock())))
            for raw, source in sources:
                require(not db.execute('SELECT 1 FROM measurements WHERE record_id=?', (raw['recordId'],)).fetchone())
                db.execute("""INSERT INTO installation_samples(session_id,request_id,sample_key,device_code,record_id,source,node_ack_required)
                              VALUES(?,?,?,?,?,?,?)""", (sid, request, sample_key(source), raw['deviceCode'],
                                                       raw['recordId'], encode(raw), int(not direct)))
            rows = db.execute('SELECT * FROM installation_samples WHERE request_id=?', (request,)).fetchall()
            _verify_sources(view, body, rows)
            return db.execute('SELECT * FROM installation_commands WHERE request_id=?', (request,)).fetchone()

    def confirmed(self, view):
        """Rebuild receipts from validated batches, never from a GET or an ESP ACK alone."""
        keys, devices = set(), set()
        started = False
        commands = self.store.query("""SELECT * FROM installation_commands
                WHERE session_id=? AND receipts IS NOT NULL""", (view['sessionId'],))
        # Select by request (not sample.session_id): _verify_sources must still detect
        # a mismatched session, missing source, or extra sample. Bound SQLite parameters.
        requests = [c['request_id'] for c in commands if c['action'] == 'records']
        sources = {}
        for offset in range(0, len(requests), 64):
            batch = requests[offset:offset + 64]
            placeholders = ','.join('?' for _ in batch)
            for sample in self.store.query(
                    f'SELECT * FROM installation_samples WHERE request_id IN ({placeholders})', batch):
                sources.setdefault(sample['request_id'], []).append(sample)
        for cmd in commands:
            body = _command(cmd, view)
            require(cmd['delivery_state'] == 'RECEIVED' and cmd['receipts'] == encode(sorted(_keys(body))))
            if cmd['action'] == 'start':
                started = True
            if cmd['action'] != 'records':
                continue
            rows = sources.get(cmd['request_id'], ())
            _verify_sources(view, body, rows)
            for row in rows:
                require((row['node_ack_required'] == 0 or row['node_acked'] == 1) and row['sample_key'] not in keys)
                keys.add(row['sample_key'])
                devices.add(row['device_code'])
        return keys, devices, started

    def pending(self, view):
        rows = self.store.query('SELECT * FROM installation_commands WHERE session_id=? AND receipts IS NULL',
                                (view['sessionId'],))
        return rows[0] if rows else None

    def release(self, request_id, origin):
        # Local operator action only. The next service tick still needs the same
        # authenticated Backend, frozen snapshot and an online session check.
        with self.store.transaction() as db:
            changed = db.execute("""UPDATE installation_commands SET delivery_state='PENDING',next_attempt=0
                WHERE request_id=? AND delivery_state='HELD' AND receipts IS NULL
                  AND session_id IN (SELECT session_id FROM installation_sessions WHERE origin=? AND closed=0)""",
                (request_id, origin))
            return changed.rowcount == 1

    def close(self, view, cmd):
        with self.store.transaction() as db:
            if cmd:
                db.execute("""UPDATE installation_commands SET delivery_state='HELD',next_attempt=0,
                              last_error=COALESCE(last_error,'SESSION_CLOSED')
                              WHERE request_id=? AND receipts IS NULL""", (cmd['request_id'],))
            observe(db, view)

    def can_reconcile_closed(self, cmd, view):
        if cmd['delivery_state'] == 'HELD':
            return False
        action = cmd['action']
        if action == 'records':
            # Never contact the ESP on a closed session, even for an ambiguous ACK.
            return (not self.store.query('SELECT 1 FROM installation_samples WHERE request_id=? AND node_acked=0 AND node_ack_required=1',
                                         (cmd['request_id'],))
                    and set(_keys(_command(cmd, view))) <= set(view['receiptKeys']))
        return (action == 'complete' and view['sealedAt'] is not None
                or action == 'start' and view.get('startedAt') is not None
                or action == 'failure' and view['state'] == 'FAILED')

    def prepare(self, cmd, view):
        body = _command(cmd, view)
        keys, devices, started = self.confirmed(view)
        action = cmd['action']
        require(action in ('start', 'records', 'complete', 'failure'))
        server = set(view['receiptKeys'])
        if view['state'] not in TERMINAL:
            allowed = {'start': ('PREPARED', 'RUNNING'), 'records': ('RUNNING', 'SYNCING'),
                       'complete': ('SYNCING',), 'failure': ('PREPARED', 'RUNNING', 'SYNCING')}
            require(view['state'] in allowed[action])
        if action == 'records':
            rows = self.store.query('SELECT * FROM installation_samples WHERE request_id=?', (cmd['request_id'],))
            require(started and 1 <= len(rows) <= 10 and len({r['device_code'] for r in rows}) == 1)
            _verify_sources(view, body, rows)
            batch = set(_keys(body))
            require(keys.isdisjoint(batch) and server in (keys, keys | batch))
            if server != keys:
                require(all((row['node_ack_required'] == 0 or row['node_acked'] == 1) for row in rows))
            if view['state'] == 'SYNCING':
                require(server == keys | batch and body['endCollection'] is True)
            keys.update(batch)
        else:
            require(server == keys)
            if action == 'complete':
                require(started and keys and sorted(_keys(body)) == sorted(keys))
                require(devices == {t['deviceCode'] for t in view['scope']['targets']})
        return body, keys

    def begin_attempt(self, cmd):
        self.store.check_space(ingestion=False)
        with self.store.transaction() as db:
            result = db.execute("""UPDATE installation_commands
                SET delivery_state='SENDING', attempts=attempts+1,last_attempt_at=?,next_attempt=0
                WHERE request_id=? AND receipts IS NULL AND delivery_state!='HELD' AND attempts=?""",
                (int(self.clock()), cmd['request_id'], cmd['attempts']))
            require(result.rowcount == 1)

    def defer(self, cmd, error, stage):
        # Store only bounded local codes. Never persist HTTP bodies or exception text.
        held = False
        delay = min(60, 2 ** min(cmd['attempts'] + 1, 6))
        if isinstance(error, HttpError):
            code = f'{stage}_HTTP_{error.status}'
            held = stage == 'POST' and 400 <= error.status < 500 and error.status not in (408, 425, 429)
            if error.retry_after is not None:
                delay = max(delay, min(error.retry_after, 3600))
        elif isinstance(error, OSError):
            code = stage + '_TRANSPORT'
        else:
            code = stage + '_INVALID'
            if stage == 'ESP_ACK' and str(error) == 'SOURCE_DISAPPEARED_BEFORE_ACK':
                held, code = True, 'SOURCE_DISAPPEARED_BEFORE_ACK'
            # A corrupted response may follow a successful commit. Re-read the
            # session on the next tick before replaying the same request.
            if stage == 'RECEIPT' and not cmd['attempts']:
                delay = 0
        self.store.execute("""UPDATE installation_commands SET delivery_state=?,last_error=?,next_attempt=?
                              WHERE request_id=? AND receipts IS NULL""",
                           ('HELD' if held else 'RETRY', code, 0 if held else int(self.clock()) + delay,
                            cmd['request_id']))

    def confirm(self, cmd, view, body, expected_total, result, gateway_id):
        matches(result, requestId=cmd['request_id'], payloadHash=cmd['payload_hash'])
        latest = result['session']
        require(snapshot(latest, gateway_id) == snapshot(view, gateway_id))
        if view.get('startedAt'):
            matches(latest, startedAt=view['startedAt'])
        keys = sorted(_keys(body))
        require(isinstance(result['receiptKeys'], list) and sorted(result['receiptKeys']) == keys)
        require(sorted(latest['receiptKeys']) == sorted(expected_total))
        action = cmd['action']
        if action == 'complete':
            require(latest['sealedAt'] and latest['collectionEndedAt'] == view['collectionEndedAt'])
            require(instant(latest['collectionEndedAt']) <= instant(latest['sealedAt']) < instant(view['expiresAt']))
            if view['sealedAt']:
                matches(latest, sealedAt=view['sealedAt'])
        if action == 'start':
            require(instant(view['createdAt']) <= instant(latest['startedAt']) < instant(view['expiresAt']))
        if action == 'failure':
            require(latest['state'] == 'FAILED')
        elif latest['state'] not in TERMINAL:
            state = 'SYNCING' if action == 'complete' or body.get('endCollection') else 'RUNNING'
            require(latest['state'] == state and bool(latest['sealedAt']) == (action == 'complete'))
        with self.store.transaction() as db:
            changed = db.execute("""UPDATE installation_commands SET receipts=?,delivery_state='RECEIVED',
                    confirmed_at=?,last_error=NULL,next_attempt=0
                    WHERE request_id=? AND delivery_state='SENDING' AND receipts IS NULL""",
                    (encode(keys), int(self.clock()), cmd['request_id']))
            require(changed.rowcount == 1)
            observe(db, latest)
