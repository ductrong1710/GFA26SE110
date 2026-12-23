"""Opt-in desired configuration relay. Never grants collection permission."""
import hashlib
import hmac
import json
import re
import secrets
import time

from gateway.backend.delivery import encode, _failure
from gateway.network.http import _decode
from gateway.sensors.collection import SensorClient, _validate_record

ERRORS = frozenset(('INVALID_PAYLOAD', 'HASH_MISMATCH', 'WRONG_TARGET', 'STALE_CONFIGURATION',
    'UNSUPPORTED_DRIVER', 'UNSUPPORTED_CONFIGURATION', 'PAYLOAD_TOO_LARGE', 'STORAGE_FAILURE',
    'APPLY_FAILED', 'CAPABILITY_MISMATCH'))


def sign(key, message):
    return hmac.new(key.encode('ascii'), message.encode('utf-8'), hashlib.sha256).hexdigest()


class ProvisioningClient:
    def __init__(self, client):
        self.client = client
        self.key = client.node['provisioningSecret']

    def installation_sample(self, target, cursor, expires):
        """One fresh, authenticated RAM read. It is never part of /data or /ack."""
        client = self.client
        nonce = secrets.token_hex(16)
        message = '\n'.join(('GROUND', client.node['deviceCode'], nonce,
                             str(target['sensorConfigurationId']), str(target['sensorVersion']),
                             target['payloadHash'], str(cursor), str(expires)))
        signature = sign(self.key, message)
        headers = dict(client.headers)
        headers.update({'X-Provisioning-Nonce': nonce, 'X-Provisioning-Signature': signature})
        if client.address_check:
            client.address_check()
        result = client.http.request('POST', client.url + '/installation-sample', headers=headers,
                                     body=dict(cursor=cursor, expiresAt=expires))
        if client.address_check:
            client.address_check()
        if result == {'busy': True}:
            return None
        if (not isinstance(result, dict) or not isinstance(result.get('recordJson'), str)
                or not isinstance(result.get('signature'), str) or len(result['recordJson']) > 2048
                or not hmac.compare_digest(result['signature'], sign(self.key, 'SAMPLE\n' + signature + '\n' + result['recordJson']))):
            raise ValueError('Invalid installation sample proof')
        record = _decode(result['recordJson'].encode())
        _validate_record(record, client.node['deviceCode'])
        if record['sequence'] != cursor + 1 or record['measuredAt'] >= expires:
            raise ValueError('Unexpected installation sample cursor or time')
        return record

    def exchange(self, offer=None):
        client = self.client
        headers = dict(client.headers)
        nonce = secrets.token_hex(16)
        headers['X-Provisioning-Nonce'] = nonce
        if offer is None:
            challenge = nonce
            message = 'GET\n' + client.node['deviceCode'] + '\n' + challenge
            headers['X-Provisioning-Nonce'] = challenge
            body, method = None, 'GET'
        else:
            body = {key: offer[key] for key in ('configurationId', 'version', 'payloadHash', 'payloadJson')}
            body['schemaVersion'] = 1
            message = '\n'.join(('PUT', client.node['deviceCode'], nonce, str(body['configurationId']),
                str(body['version']), body['payloadHash'], body['payloadJson']))
            challenge, method = sign(self.key, message), 'PUT'
            if len(encode(body).encode()) > 6144:
                raise ValueError('Provisioning envelope too large')
        headers['X-Provisioning-Signature'] = sign(self.key, message)
        if client.address_check:
            client.address_check()
        response = client.http.request(method, client.url + '/config', headers=headers, body=body)
        if client.address_check:
            client.address_check()
        if not isinstance(response, dict) or response.get('success') is not True:
            raise ValueError('Invalid provisioning response')
        for key in ('configurationId', 'version'):
            if type(response.get(key)) is not int or not 0 <= response[key] <= 2147483647:
                raise ValueError('Invalid provisioning identity')
        for key in ('payloadHash', 'status', 'errorCode', 'signature'):
            if not isinstance(response.get(key), str):
                raise ValueError('Invalid provisioning response fields')
        signed = '\n'.join(('RESPONSE', challenge, str(response['configurationId']), str(response['version']),
            response['payloadHash'], response['status'], response['errorCode']))
        if not re.fullmatch('[0-9a-f]{64}', response['signature']) or not hmac.compare_digest(response['signature'], sign(self.key, signed)):
            raise ValueError('Invalid provisioning response signature')
        if offer is not None and any(response[key] != offer[key] for key in ('configurationId', 'version', 'payloadHash')):
            raise ValueError('Provisioning response identity mismatch')
        if (response['status'] not in ('APPLIED', 'ERROR', 'NONE') or
                response['status'] == 'NONE' and (offer is not None or response['configurationId'] != 0 or response['version'] != 0 or response['payloadHash']) or
                response['status'] == 'ERROR' and response['errorCode'] not in ERRORS or
                response['status'] != 'ERROR' and response['errorCode'] != ''):
            raise ValueError('Invalid provisioning response status')
        return response


class ProvisioningWorker:
    def __init__(self, store, collector, backend):
        self.store, self.collector, self.backend = store, collector, backend
        self.after_id = 0

    def poll_once(self):
        # Download online on every attempt: never apply a cached offer after revocation/WAN loss.
        rows = self.backend.request('GET', self.backend.root + '/sensor-configurations?afterId=' + str(self.after_id))
        if not isinstance(rows, list) or len(rows) > 1:
            raise ValueError('Invalid provisioning page')
        if not rows:
            self.after_id = 0
            return False
        offer = rows[0]
        if not isinstance(offer, dict) or any(type(offer.get(k)) is not int or not 1 <= offer[k] <= 2147483647 for k in ('configurationId', 'version')):
            raise ValueError('Invalid provisioning offer identity')
        if offer['configurationId'] <= self.after_id:
            raise ValueError('Invalid provisioning cursor')
        self.after_id = offer['configurationId']
        if (not isinstance(offer.get('payloadJson'), str) or not isinstance(offer.get('payloadHash'), str) or
                not re.fullmatch('[0-9a-f]{64}', offer['payloadHash']) or
                hashlib.sha256(offer['payloadJson'].encode()).hexdigest() != offer['payloadHash']):
            raise ValueError('Invalid provisioning offer hash')
        payload = _decode(offer['payloadJson'].encode())
        if (not isinstance(payload, dict) or type(payload.get('schemaVersion')) is not int or payload['schemaVersion'] != 1 or
                any(type(payload.get(k)) is not int or not 1 <= payload[k] <= 2147483647
                    for k in ('sensorNodeId', 'sensorGatewayId', 'farmId', 'zoneId'))):
            raise ValueError('Invalid provisioning payload')
        nodes = [n for n in self.collector.registry.online() if n['deviceCode'] == payload.get('sensorNodeCode') and
            n.get('sourceGatewayId') == payload.get('sensorGatewayId') and n['farmId'] == payload.get('farmId') and
            n['zoneId'] == payload.get('zoneId') and n.get('boardType') == payload.get('boardType') and n.get('provisioningSecret')]
        if len(nodes) != 1:
            return False
        if offer.get('status') == 'APPLIED':
            return False
        if offer.get('status') not in ('SAVED', 'ERROR'):
            raise ValueError('Invalid provisioning offer status')
        origin = hashlib.sha256(self.backend.base_url.encode()).hexdigest()[:16]
        identity = f"provisioning-{origin}-{self.backend.gateway_id}-{offer['configurationId']}-{offer['payloadHash']}"
        if self.store.query("SELECT 1 FROM outbox WHERE kind='provisioning-ack' AND identity LIKE ? AND (state='PENDING' OR json_extract(payload,'$.status')='APPLIED')",
                            (identity + '-%',)):
            return False
        node = nodes[0]
        if node.get('firmwareVersion') != payload.get('firmwareVersion'):
            raise ValueError('Provisioning firmware differs from authenticated registration')
        if not self.collector.lock.acquire(blocking=False):
            return False
        try:
            self.store.check_space()
            if len(offer['payloadJson'].encode()) > 4096:
                result = dict(status='ERROR', errorCode='PAYLOAD_TOO_LARGE')
            else:
                client = SensorClient(node, self.collector.http,
                    address_check=lambda: self.collector._node(node['deviceCode'], node['ip']))
                result = ProvisioningClient(client).exchange(offer)
            ack = dict(version=offer['version'], payloadHash=offer['payloadHash'],
                sensorGatewayId=payload['sensorGatewayId'], sensorNodeId=payload['sensorNodeId'],
                status=result['status'], errorCode=result['errorCode'])
            # Authenticated terminal result is durable before the Backend ACK. No key or raw payload in this outbox.
            scope = dict(origin=self.backend.base_url, gatewayId=self.backend.gateway_id, configurationId=offer['configurationId'])
            self.store.execute("INSERT OR IGNORE INTO outbox(kind,identity,payload,members) VALUES('provisioning-ack',?,?,?)",
                (identity + '-' + result['status'] + '-' + result['errorCode'], encode(ack), encode(scope)))
            return True
        finally:
            self.collector.lock.release()

    def run_once(self, now=None):
        now = time.time() if now is None else now
        rows = self.store.query("SELECT * FROM outbox WHERE kind='provisioning-ack' AND state='PENDING' AND next_attempt<=? ORDER BY id LIMIT 1", (now,))
        if not rows:
            return False
        row = rows[0]
        try:
            scope, ack = json.loads(row['members']), json.loads(row['payload'])
            if scope['origin'] != self.backend.base_url or scope['gatewayId'] != self.backend.gateway_id:
                self.store.execute("UPDATE outbox SET state='HELD',error='ScopeChanged' WHERE id=?", (row['id'],))
                return False
            result = self.backend.request('POST', self.backend.root + f"/sensor-configurations/{scope['configurationId']}/ack", ack)
            if (not isinstance(result, dict) or result.get('configurationId') != scope['configurationId'] or
                    any(result.get(k) != ack[k] for k in ('version', 'payloadHash', 'status', 'errorCode'))):
                raise ValueError('Invalid Backend provisioning ACK')
            self.store.execute("UPDATE outbox SET state='DONE',error=NULL WHERE id=?", (row['id'],))
            return True
        except (ValueError, OSError, KeyError) as error:
            _failure(self.store, row, error, now)
            return False
