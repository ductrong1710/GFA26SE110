"""Backend-compatible offline proof and boot-bound collection authority."""
import base64
from datetime import datetime, timedelta, timezone
from decimal import Context, Decimal, InvalidOperation
import hashlib
import hmac
import re
import json
import math
import os
from pathlib import Path
import time
from uuid import UUID, uuid4
from gateway.backend.delivery import encode, FIELDS
from gateway.network.http import HttpError


def boot_clock():
    """BOOTTIME includes suspend; never import a monotonic origin from another boot."""
    if hasattr(time, 'CLOCK_BOOTTIME'):
        try:
            identity = _guid(Path('/proc/sys/kernel/random/boot_id').read_text().strip())
            return identity, lambda: time.clock_gettime_ns(time.CLOCK_BOOTTIME)
        except (OSError, ValueError):
            pass
    return str(uuid4()), time.monotonic_ns


def _b64(value):
    return base64.urlsafe_b64encode(value).decode('ascii').rstrip('=')


def _guid(value):
    try:
        parsed = UUID(str(value))
        if not parsed.int:
            raise ValueError()
        return str(parsed)
    except (ValueError, AttributeError) as exc:
        raise ValueError('Invalid offline identifier') from exc


def _time(value):
    if not isinstance(value, str):
        raise ValueError('UTC-aware offline timestamp required')
    result = datetime.fromisoformat(value.replace('Z', '+00:00'))
    if result.tzinfo is None:
        raise ValueError('UTC-aware offline timestamp required')
    return result.astimezone(timezone.utc)


def _stamp(value):
    return value.astimezone(timezone.utc).strftime('%Y-%m-%dT%H:%M:%S.%fZ')


def _decimal(value):
    if type(value) not in (int, float, Decimal):
        raise ValueError('Numeric proof value required')
    try:
        number = Decimal(str(value)).normalize(Context(prec=50))
        if not number.is_finite() or abs(number) > Decimal('999999999999.999999'):
            raise ValueError('Proof value outside Backend storage range')
        coefficient = int(''.join(str(digit) for digit in number.as_tuple().digits))
        if number.as_tuple().exponent < -28 or coefficient > (1 << 96)-1:
            raise ValueError('Proof value cannot be represented exactly by Backend decimal')
        if number == 0:
            return '0'
        if number.adjusted() >= -4:
            return format(number, 'f')
        mantissa, exponent = format(number, 'E').split('E')
        return mantissa + 'E' + ('+' if int(exponent) >= 0 else '-') + str(abs(int(exponent))).zfill(2)
    except InvalidOperation as exc:
        raise ValueError('Invalid proof decimal') from exc


def _int(value, minimum=1, maximum=2147483647):
    if type(value) is not int or not minimum <= value <= maximum:
        raise ValueError('Invalid offline numeric metadata')
    return value


def canonical_proof(values):
    """Mirror OfflineSyncCryptography.CanonicalProof, including G29/UTC formatting."""
    fields = ['MF02-OFFLINE-PROOF-V1', UUID(_guid(values['grantId'])).hex,
        str(_int(values['gatewayId'])), str(_int(values['missionId'])), UUID(_guid(values['bootSessionId'])).hex,
        str(_int(values['elapsedMilliseconds'], 0, 604800000)),
        str(_int(values['observedRoundTripMilliseconds'], 1, 30000))]
    for name in ('sensorNodeCode', 'channelCode', 'sourceRecordKey'):
        value = values[name]
        if not isinstance(value, str) or not value or '\0' in value or len(value) > 150:
            raise ValueError('Invalid offline record identity')
        fields.append(value)
    fields.extend((_decimal(values['value']), _stamp(_time(values['measuredAt']))))
    return '|'.join(_b64(field.encode('utf-8')) for field in fields).encode('ascii')


def sign_proof(proof_key, values):
    if not isinstance(proof_key, str) or not re.fullmatch(r'[A-Za-z0-9_-]{43}', proof_key):
        raise ValueError('Invalid offline proof key')
    key = base64.urlsafe_b64decode(proof_key + '=')
    if len(key) != 32 or _b64(key) != proof_key:
        raise ValueError('Invalid offline proof key')
    return _b64(hmac.new(key, canonical_proof(values), hashlib.sha256).digest())


class OfflineCollection:
    def __init__(self, store, backend, trusted_nodes, *, boot_id=None, monotonic_ns=None):
        self.store, self.backend = store, backend
        self.trusted = {row['deviceCode']:dict(row) for row in trusted_nodes}
        default_id, default_clock = boot_clock()
        self.boot_id = _guid(boot_id or default_id)
        self.clock = monotonic_ns or default_clock
        # Proof keys are device credentials. SQLite/WAL inherit a private directory.
        if os.name != 'nt':
            os.chmod(store.path.parent, 0o700)
            for path in (store.path, Path(str(store.path)+'-wal'), Path(str(store.path)+'-shm')):
                if path.exists(): os.chmod(path, 0o600)

    def _plan(self, mission_id):
        _int(mission_id)
        rows = self.store.query('SELECT * FROM missions WHERE id=?', (mission_id,))
        if not rows or rows[0]['state'] not in ('READY', 'EXECUTING') or rows[0]['result'] is not None:
            raise ValueError('OFFLINE_MISSION_NOT_ELIGIBLE')
        plan = json.loads(rows[0]['plan'])
        if (plan.get('id') != mission_id or plan.get('gatewayId') != self.backend.gateway_id or
                plan.get('planRevision') != rows[0]['plan_revision'] or not plan.get('targets')):
            raise ValueError('OFFLINE_PLAN_CHANGED')
        return plan

    def _stored(self, mission_id):
        rows = self.store.query('SELECT * FROM offline_grants WHERE mission_id=?', (mission_id,))
        if not rows: return None
        row = dict(rows[0])
        if (row['boot_session_id'] != self.boot_id or row['origin'] != self.backend.base_url or
                row['gateway_id'] != self.backend.gateway_id):
            return None
        if self.clock() < row['last_ns']:
            raise ValueError('OFFLINE_MONOTONIC_REGRESSION')
        return row

    def _anchor(self, value):
        if not isinstance(value, dict) or value.get('gatewayId') != self.backend.gateway_id or value.get('bootSessionId') != self.boot_id:
            raise ValueError('OFFLINE_ANCHOR_IDENTITY')
        _guid(value.get('anchorId'))
        token = value.get('anchorToken')
        if not isinstance(token, str) or not 1 <= len(token) <= 16384:
            raise ValueError('OFFLINE_ANCHOR_TOKEN')
        received, sent, expires = (_time(value[k]) for k in ('serverReceivedAt','serverSentAt','expiresAt'))
        if not received <= sent < expires or expires - sent > timedelta(minutes=2):
            raise ValueError('OFFLINE_ANCHOR_WINDOW')
        return received + (sent - received)//2

    def _validate_grant(self, grant, row, plan):
        try:
            self._validate_grant_fields(grant, row, plan)
        except (KeyError, TypeError, AttributeError, OverflowError) as exc:
            raise ValueError('OFFLINE_GRANT_MALFORMED') from exc

    def _validate_grant_fields(self, grant, row, plan):
        if not isinstance(grant, dict): raise ValueError('OFFLINE_GRANT_OBJECT')
        anchor = json.loads(row['anchor_json'])
        midpoint = self._anchor(anchor)
        expected = dict(gatewayId=self.backend.gateway_id, missionId=plan['id'], bootSessionId=self.boot_id,
            timeAnchorId=anchor['anchorId'], planRevision=plan['planRevision'])
        if any(grant.get(k) != value or type(grant.get(k)) is not type(value) for k,value in expected.items()):
            raise ValueError('OFFLINE_GRANT_SCOPE_MISMATCH')
        _guid(grant.get('grantId')); _int(grant.get('farmId'))
        if (not isinstance(grant.get('launchSession'), str) or not 1 <= len(grant['launchSession']) <= 150 or
                not isinstance(grant.get('grantToken'), str) or not 1 <= len(grant['grantToken']) <= 16384):
            raise ValueError('OFFLINE_GRANT_SESSION')
        if (_time(grant['anchorServerReceivedAt']) != _time(anchor['serverReceivedAt']) or
                _time(grant['anchorServerSentAt']) != _time(anchor['serverSentAt']) or _time(grant['anchorUtc']) != midpoint):
            raise ValueError('OFFLINE_GRANT_ANCHOR_MISMATCH')
        if not midpoint <= _time(grant['issuedAt']) < _time(grant['expiresAt']) <= _time(grant['issuedAt'])+timedelta(hours=24):
            raise ValueError('OFFLINE_GRANT_WINDOW')
        # Validate the key without exposing it through repr, logging or diagnostics.
        sign_proof(grant.get('proofKey'), dict(grantId=grant['grantId'], gatewayId=self.backend.gateway_id,
            missionId=plan['id'], bootSessionId=self.boot_id, elapsedMilliseconds=0, observedRoundTripMilliseconds=1,
            sensorNodeCode='validation', channelCode='validation', sourceRecordKey='validation', value=0, measuredAt=grant['anchorUtc']))
        points = grant.get('channels')
        if not isinstance(points, list) or not 1 <= len(points) <= 1000:
            raise ValueError('OFFLINE_CHANNELS_REQUIRED')
        identities, channels = set(), set()
        for point in points:
            if not isinstance(point, dict): raise ValueError('OFFLINE_CHANNEL_INVALID')
            for field in ('sensorGatewayId','sensorNodeId','sensorChannelId','farmId','zoneId','registrationId'):
                _int(point.get(field))
            local = self.trusted.get(point.get('sensorNodeCode'))
            if (not local or point['farmId'] != grant['farmId'] or
                    any(point[remote] != local.get(name) for name,remote in
                        (('sourceGatewayId','sensorGatewayId'),('farmId','farmId'),('zoneId','zoneId'))) or
                    not any(t.get('deviceCode') == point['sensorNodeCode'] and t.get('sensorNodeId') == point['sensorNodeId'] for t in plan['targets'])):
                raise ValueError('OFFLINE_CHANNEL_SCOPE_MISMATCH')
            code = point.get('channelCode')
            if not isinstance(code,str) or not code or len(code)>100 or '\0' in code:
                raise ValueError('OFFLINE_CHANNEL_INVALID')
            identity = point['sensorNodeId'], code
            if identity in channels or point['sensorChannelId'] in identities:
                raise ValueError('OFFLINE_CHANNEL_AMBIGUOUS')
            channels.add(identity); identities.add(point['sensorChannelId'])
            start, end = _time(point['validFrom']), _time(point['validUntil'])
            if (not _time(plan['scheduledStartAt']) <= start < end <= _time(plan['scheduledEndAt']) or
                    end > _time(grant['expiresAt']) or _time(point['registeredAt']) > start):
                raise ValueError('OFFLINE_CHANNEL_WINDOW')
            serial = point.get('sensorInstanceCode')
            if serial is not None and (not isinstance(serial,str) or not serial or len(serial)>150 or '\0' in serial):
                raise ValueError('OFFLINE_INSTANCE_INVALID')
            if point.get('registrationRevokedAt') is not None: _time(point['registrationRevokedAt'])
        if grant.get('revokedAt') is not None: _time(grant['revokedAt'])
        if type(grant.get('collectionAllowed', True)) is not bool: raise ValueError('OFFLINE_GRANT_STATE')
        revocations = grant.get('scopeRevocations') or []
        if not isinstance(revocations,list) or len(revocations)>1000: raise ValueError('OFFLINE_REVOCATIONS_INVALID')
        for revocation in revocations:
            _int(revocation['registrationId']); _time(revocation['revokedAt'])

    def prepare(self, mission_id):
        try:
            return self._prepare(mission_id)
        except (KeyError, TypeError, AttributeError, OverflowError) as exc:
            raise ValueError('OFFLINE_RESPONSE_MALFORMED') from exc

    def _prepare(self, mission_id):
        """No launch-ready/consume calls: issuance can legitimately fail until owner readiness exists."""
        plan = self._plan(mission_id)
        row = self._stored(mission_id)
        if row and row['blocked']: raise ValueError('OFFLINE_GRANT_BLOCKED')
        if row and row['grant_json']:
            previous = json.loads(row['grant_json'])
            try:
                grant = self.backend.request('GET', self.backend.root+'/offline-grants/'+_guid(previous['grantId']))
                self._validate_grant(grant, row, plan)
                changing = {'revokedAt','scopeRevocations','collectionAllowed'}
                if {k:v for k,v in grant.items() if k not in changing} != {k:v for k,v in previous.items() if k not in changing}:
                    raise ValueError('OFFLINE_IMMUTABLE_GRANT_CHANGED')
            except HttpError as exc:
                if exc.status in (401,403,404,409,422):
                    self.store.execute('UPDATE offline_grants SET blocked=1 WHERE mission_id=?', (mission_id,))
                raise
            except ValueError:
                self.store.execute('UPDATE offline_grants SET blocked=1 WHERE mission_id=?', (mission_id,))
                raise
        else:
            now = self.clock()
            if row:
                anchor = json.loads(row['anchor_json'])
                current = self._anchor(anchor)+timedelta(microseconds=(now-row['midpoint_ns'])//1000)
                if current >= _time(anchor['expiresAt']): row=None
            if row is None:
                start = self.clock()
                anchor = self.backend.request('POST', self.backend.root+'/time-anchor', {'bootSessionId':self.boot_id})
                finish = self.clock(); rtt = math.ceil((finish-start)/1000000)
                self._anchor(anchor); _int(rtt,1,30000)
                if (_time(anchor['serverSentAt'])-_time(anchor['serverReceivedAt'])).total_seconds()*1000 > rtt+1:
                    raise ValueError('OFFLINE_ANCHOR_RTT_MISMATCH')
                self.store.check_space()
                self.store.execute('INSERT OR REPLACE INTO offline_grants VALUES (?,?,?,?,?,?,?,?,NULL,0)',
                    (mission_id,self.boot_id,self.backend.base_url,self.backend.gateway_id,encode(anchor),(start+finish)//2,finish,rtt))
                row = self._stored(mission_id)
            grant = self.backend.request('POST', self.backend.root+'/offline-grants',
                {'missionId':mission_id,'timeAnchorToken':json.loads(row['anchor_json'])['anchorToken']})
            self._validate_grant(grant,row,plan)
        self.store.execute('UPDATE offline_grants SET grant_json=?,last_ns=? WHERE mission_id=?',
            (encode(grant),self.clock(),mission_id))
        return self.status(mission_id)

    def _current(self, mission_id):
        plan = self._plan(mission_id); row = self._stored(mission_id)
        if not row or row['blocked'] or not row['grant_json']: raise ValueError('OFFLINE_GRANT_REQUIRED_FOR_CURRENT_BOOT')
        grant = json.loads(row['grant_json']); self._validate_grant(grant,row,plan)
        elapsed = (self.clock()-row['midpoint_ns'])//1000000
        _int(elapsed,0,604800000)
        collected = _time(grant['anchorUtc'])+timedelta(milliseconds=elapsed)
        processing = math.ceil((_time(grant['anchorServerSentAt'])-_time(grant['anchorServerReceivedAt'])).total_seconds()*1000)
        uncertainty = max(100,(row['observed_rtt_ms']-processing)//2+100)
        if (not grant.get('collectionAllowed',True) or collected >= _time(grant['expiresAt']) or
                grant.get('revokedAt') is not None and collected >= _time(grant['revokedAt'])):
            raise ValueError('OFFLINE_GRANT_EXPIRED_OR_REVOKED')
        return row, grant, elapsed, collected, uncertainty

    def require_node(self, node, mission_id=None):
        row, grant, _, collected, uncertainty = self._current(mission_id)
        allowed = self._allowed_channels(node, grant, collected, uncertainty)
        self.store.execute('UPDATE offline_grants SET last_ns=? WHERE mission_id=?',(self.clock(),mission_id))
        return allowed

    def _allowed_channels(self, node, grant, collected, uncertainty):
        local = self.trusted.get(node.get('deviceCode'))
        if not local or any(node.get(k)!=local.get(k) for k in ('sourceGatewayId','farmId','zoneId')):
            raise ValueError('OFFLINE_NODE_SCOPE_MISMATCH')
        allowed = []
        for point in grant['channels']:
            if point['sensorNodeCode'] != node['deviceCode']: continue
            if (collected-timedelta(milliseconds=uncertainty) < _time(point['validFrom']) or
                    collected+timedelta(milliseconds=uncertainty) >= _time(point['validUntil']) or
                    point.get('registrationRevokedAt') is not None and collected >= _time(point['registrationRevokedAt']) or
                    any(x['registrationId']==point['registrationId'] and collected>=_time(x['revokedAt']) for x in grant.get('scopeRevocations') or [])):
                continue
            allowed.append(point)
        if not allowed: raise ValueError('OFFLINE_NODE_SCOPE_EXPIRED')
        return allowed

    def require_records(self, node, records, mission_id=None):
        self._check_records(records, self.require_node(node,mission_id))

    def _check_records(self, records, channels):
        allowed = {x['channelCode']:x.get('sensorInstanceCode') for x in channels}
        for record in records:
            if record.get('schemaVersion',1)==2:
                points=record['measurements']
            else:
                points=[{'channelCode':field} for field in FIELDS if record.get(field) is not None]
            for point in points:
                if (point['channelCode'] not in allowed or record.get('schemaVersion',1)==2 and
                        (not point.get('sensorInstanceCode') or point['sensorInstanceCode']!=allowed[point['channelCode']])):
                    raise ValueError('OFFLINE_CHANNEL_INSTANCE_NOT_GRANTED')

    def freeze(self, node, record, mission_id):
        row, grant, elapsed, collected, uncertainty = self._current(mission_id)
        self._check_records([record], self._allowed_channels(node,grant,collected,uncertainty))
        self.store.execute('UPDATE offline_grants SET last_ns=? WHERE mission_id=?',(self.clock(),mission_id))
        points = record['measurements'] if record.get('schemaVersion',1)==2 else [dict(channelCode=f,value=record[f],qualityStatus='VALID') for f in FIELDS if record.get(f) is not None]
        known = record['timeSynced'] and record['measuredAt'] <= collected.timestamp()
        records=[]
        for point in points:
            if not known or point['value'] is None: continue
            item=dict(sensorNodeCode=record['deviceCode'],channelCode=point['channelCode'],sourceRecordKey=record['recordId'],
                value=point['value'],measuredAt=_stamp(datetime.fromtimestamp(record['measuredAt'],timezone.utc)),
                collectedAt=_stamp(collected),qualityStatus=point['qualityStatus'])
            if 'sensorInstanceCode' in point: item['sensorInstanceCode']=point['sensorInstanceCode']
            evidence=dict(bootSessionId=self.boot_id,timeAnchorId=grant['timeAnchorId'],grantToken=grant['grantToken'],
                elapsedMilliseconds=elapsed,observedRoundTripMilliseconds=row['observed_rtt_ms'])
            evidence['proof']=sign_proof(grant['proofKey'],item | evidence | dict(grantId=grant['grantId'],gatewayId=self.backend.gateway_id,missionId=mission_id))
            item['offlineEvidence']=evidence; records.append(item)
        return _stamp(collected),dict(records=records,unresolved=not known or not points or any(p['value'] is None for p in points))

    def status(self, mission_id=None):
        rows=self.store.query('SELECT mission_id,boot_session_id,grant_json,blocked FROM offline_grants ORDER BY mission_id')
        row=next((r for r in rows if mission_id is None or r['mission_id']==mission_id),None)
        if not row: return {'state':'NOT_PREPARED','bootSessionId':self.boot_id}
        grant=json.loads(row['grant_json']) if row['grant_json'] else {}
        return dict(state='BLOCKED' if row['blocked'] else 'PREPARED',missionId=row['mission_id'],
            currentBoot=row['boot_session_id']==self.boot_id,grantId=grant.get('grantId'),expiresAt=grant.get('expiresAt'))
