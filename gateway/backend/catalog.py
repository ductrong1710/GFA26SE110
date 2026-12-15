"""Authenticated observations with immutable outbox retries, never publication."""
from datetime import datetime
import hashlib
import json
import re
import time

from gateway.backend.delivery import encode, _failure
from gateway.network.http import HttpError
from gateway.sensors.collection import SensorClient
from gateway.sensors.manifest import version


def _static(manifest):
    return {k: v for k, v in manifest.items() if k != 'demoMode'}


class CatalogWorker:
    def __init__(self, store, collector, backend):
        self.store, self.collector, self.backend = store, collector, backend
        self._cursor = 0

    def _scope(self, node):
        return dict(deviceCode=node['deviceCode'], sourceGatewayId=node['sourceGatewayId'],
                    boardType=node['boardType'], farmId=node['farmId'], zoneId=node['zoneId'],
                    gatewayId=self.backend.gateway_id, origin=self.backend.base_url)

    def check_payload(self, payload):
        secrets = [n['token'] for n in self.collector.registry.trusted.values()]
        secrets += [n.get('provisioningSecret', '') for n in self.collector.registry.trusted.values()]
        secrets += list(self.backend._headers.values())
        if any(secret and (secret in payload or json.dumps(secret)[1:-1] in payload) for secret in secrets):
            raise ValueError('Credential present in manifest')

    def poll_once(self):
        nodes = [n for n in self.collector.registry.online() if 'sourceGatewayId' in n and 'boardType' in n]
        if not nodes or not self.collector.lock.acquire(blocking=False):
            return False
        try:
            node = nodes[self._cursor % len(nodes)]; self._cursor += 1
            scope = self._scope(node)
            if scope['sourceGatewayId'] == self.backend.gateway_id:
                raise ValueError('Relay source must differ from Pi gateway identity')
            client = SensorClient(node, self.collector.http, deadline=time.monotonic() + 2,
                                  address_check=lambda: self.collector._node(node['deviceCode'], node['ip']))
            manifest = client.drivers()
            body = dict(sourceGatewayId=node['sourceGatewayId'], manifest=manifest)
            payload = encode(body)
            # Never persist configured secrets even if a compromised peer embeds them in metadata.
            self.check_payload(payload)
            self.store.check_space()
            with self.store.transaction() as db:
                previous = db.execute("SELECT identity,payload FROM outbox WHERE kind='driver-catalog' AND members=? ORDER BY id DESC LIMIT 1",
                                      (encode(scope),)).fetchone()
                if previous:
                    if payload == previous['payload']:
                        return False
                    old = json.loads(previous['payload'])['manifest']
                    if version(manifest['firmwareVersion']) < version(old['firmwareVersion']):
                        raise ValueError('Firmware downgrade observation refused')
                    if manifest['firmwareVersion'] == old['firmwareVersion'] and _static(manifest) != _static(old):
                        raise ValueError('Changed capability at the same firmware version')
                    old_drivers = {d['driverCode']: d for d in old['drivers']}
                    for driver in manifest['drivers']:
                        prior = old_drivers.get(driver['driverCode'])
                        if prior and (version(driver['driverVersion']) < version(prior['driverVersion']) or
                                      driver['driverVersion'] == prior['driverVersion'] and driver != prior):
                            raise ValueError('Driver metadata/version downgrade or conflict')
                # Include predecessor so a demo state change back to an old value is a new observation.
                identity = 'catalog-' + hashlib.sha256(encode(scope).encode() + payload.encode() +
                    (previous['identity'].encode() if previous else b'')).hexdigest()
                db.execute("INSERT OR IGNORE INTO outbox(kind,identity,payload,members) VALUES('driver-catalog',?,?,?)",
                           (identity, payload, encode(scope)))
            return True
        finally:
            self.collector.lock.release()

    def validate_ack(self, body, result):
        manifest = body['manifest']
        if not isinstance(result, dict):
            raise ValueError('Invalid catalog acknowledgment')
        for key, expected in dict(gatewayId=self.backend.gateway_id, sourceGatewayId=body['sourceGatewayId'],
                                  boardType=manifest['boardType'], firmwareVersion=manifest['firmwareVersion'],
                                  demoMode=manifest['demoMode']).items():
            if type(result.get(key)) is not type(expected) or result[key] != expected:
                raise ValueError('Catalog acknowledgment scope mismatch')
        if (type(result.get('id')) is not int or result['id'] <= 0 or
                type(result.get('matchesPublishedManifest')) is not bool or
                not isinstance(result.get('manifestHash'), str) or
                not re.fullmatch('[0-9a-f]{64}', result['manifestHash'])):
            raise ValueError('Invalid catalog acknowledgment metadata')
        stamp = result.get('lastReportedAt')
        if not isinstance(stamp, str) or datetime.fromisoformat(stamp.replace('Z', '+00:00')).tzinfo is None:
            raise ValueError('Invalid catalog acknowledgment timestamp')

    def run_once(self, now=None):
        now = time.time() if now is None else now
        rows = self.store.query("""SELECT o.* FROM outbox o WHERE o.kind='driver-catalog'
            AND o.state='PENDING' AND o.next_attempt<=? AND NOT EXISTS (
                SELECT 1 FROM outbox older WHERE older.kind='driver-catalog' AND older.state='PENDING'
                AND older.id<o.id AND json_extract(older.members,'$.origin')=json_extract(o.members,'$.origin')
                AND json_extract(older.members,'$.gatewayId')=json_extract(o.members,'$.gatewayId')
                AND json_extract(older.members,'$.sourceGatewayId')=json_extract(o.members,'$.sourceGatewayId')
                AND json_extract(older.members,'$.boardType')=json_extract(o.members,'$.boardType')
            ) ORDER BY o.id LIMIT 1""", (now,))
        if not rows:
            return False
        row = rows[0]
        try:
            scope = json.loads(row['members']); body = json.loads(row['payload'])
            node = self.collector.registry.trusted.get(scope['deviceCode'])
            if node is None or self._scope(node) != scope:
                raise ValueError('Catalog source mapping changed; operator review required')
            newer = self.store.query("""SELECT 1 FROM outbox WHERE kind='driver-catalog' AND state='DONE'
                AND id>? AND json_extract(members,'$.origin')=? AND json_extract(members,'$.gatewayId')=?
                AND json_extract(members,'$.sourceGatewayId')=? AND json_extract(members,'$.boardType')=? LIMIT 1""",
                (row['id'], scope['origin'], scope['gatewayId'], scope['sourceGatewayId'], scope['boardType']))
            if newer:
                self.store.execute("UPDATE outbox SET state='HELD',error='CATALOG_SUPERSEDED' WHERE id=?", (row['id'],))
                return False
            result = self.backend.report_driver_catalog(body)
            self.validate_ack(body, result)
            self.store.check_space(ingestion=False)
            self.store.execute("UPDATE outbox SET state='DONE',response=?,error=NULL,attempts=attempts+1 WHERE id=?",
                               (encode(result), row['id']))
        except (ValueError, KeyError, TypeError):
            self.store.execute("UPDATE outbox SET state='HELD',attempts=attempts+1,error='CATALOG_SCOPE_OR_ACK_INVALID' WHERE id=?", (row['id'],))
        except HttpError as exc:
            if exc.status == 413:
                self.store.execute("UPDATE outbox SET state='HELD',attempts=attempts+1,error='CATALOG_BODY_TOO_LARGE' WHERE id=?", (row['id'],))
            else:
                _failure(self.store, row, exc, now)
        except OSError as exc:
            _failure(self.store, row, exc, now)
        return True
