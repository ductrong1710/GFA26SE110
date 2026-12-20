"""Transfer only a previously managed node on the same authenticated Pi."""
import hmac
import logging
import re
import secrets
import time

from gateway.backend.provisioning import ProvisioningClient, sign
from gateway.sensors.collection import SensorClient

LOG = logging.getLogger(__name__)


def identity(node):
    return '\n'.join((node['deviceCode'], str(node['sensorNodeId']), str(node['farmId']), str(node['zoneId'])))


def verify(response, expected):
    proof = response.get('signature') if isinstance(response, dict) else None
    if not isinstance(proof, str) or not re.fullmatch('[0-9a-f]{64}', proof) or not hmac.compare_digest(proof, expected):
        raise ValueError('INVALID_TRANSFER_PROOF')


class Transfer:
    def __init__(self, target, managed, manual, registry):
        previous = target['previousEnrollment']
        board, code = target['sensorGatewayId'], target['sensorNodeCode']
        if (not isinstance(previous, dict) or not isinstance(previous.get('sensorNodeCode'), str)
                or any(type(previous.get(k)) is not int or previous[k] <= 0 for k in ('farmId', 'zoneId', 'sensorNodeId'))
                or code != f"MF01-SG-{board}-R{target['serialId']}" or target['sensorNodeId'] <= previous['sensorNodeId']):
            raise ValueError('INVALID_PREVIOUS_ENROLLMENT')
        self.old = managed.get(previous['sensorNodeCode'])
        self.registry = registry
        if (not self.old or previous['sensorNodeCode'] in manual or self.old.get('sourceGatewayId') != board or self.old.get('boardType') != 'ESP8266'
                or any(self.old.get(k) != previous[k] for k in ('sensorNodeId', 'farmId', 'zoneId'))
                or any(n.get('sourceGatewayId') == board for n in manual.values())
                or sum(n.get('sourceGatewayId') == board for n in managed.values()) != 1
                or registry.store.query('SELECT 1 FROM nodes WHERE device_code=?', (code,))):
            raise ValueError('REDEPLOYMENT_IDENTITY_MISMATCH')
        self.new = dict(deviceCode=code, sensorNodeId=target['sensorNodeId'], sourceGatewayId=board,
                        farmId=target['farmId'], zoneId=target['zoneId'], boardType='ESP8266')
        self.scope = identity(self.old) + '\n' + identity(self.new)
        key = self.old['provisioningSecret']
        self.new.update(token=sign(key, 'TOKEN\n' + self.scope),
                        provisioningSecret=sign(key, 'PROVISIONING\n' + self.scope))

    def advance(self, http, leases, until):
        for node in (self.new, self.old):
            code = node['deviceCode']
            cached = self.registry.transfer_peers.get(code, {})
            lease = leases[code] = dict(node, _managedUntil=until)
            if cached.get('token') == node['token'] and 'peer' in cached:
                lease['peer'] = cached['peer']
        for node in (self.new, self.old):
            peer = leases[node['deviceCode']].get('peer')
            if not peer or not 0 <= time.monotonic() - peer[1] < 45:
                continue
            client = SensorClient(dict(node, ip=peer[0]), http)
            try:
                if node is self.new:
                    ProvisioningClient(client).exchange()
                    for entry in (self.old, self.new):
                        del leases[entry['deviceCode']]
                    return True
                self.send(client)
            except (OSError, ValueError) as error:
                # Don't log headers, response bodies or any signed values.
                LOG.warning("ESP redeployment pending for gateway %s at %s (%s, status=%s)",
                            self.new["sourceGatewayId"], "confirmation" if node is self.new else "rebind",
                            type(error).__name__, getattr(error, "status", None))
                # The next online poll retries, including crash after board commit.
                return False
            return False
        return False

    def send(self, client):
        nonce = secrets.token_hex(16)
        key = self.old['provisioningSecret']
        request = sign(key, 'REQUEST\n' + nonce + '\n' + identity(self.old))
        headers = dict(client.headers)
        headers.update({'X-Provisioning-Nonce': nonce, 'X-Provisioning-Signature': request})
        url = client.url + '/rebind'
        response = client.http.request('GET', url, headers=dict(headers))
        challenge = response.get('challenge') if isinstance(response, dict) else None
        if not isinstance(challenge, str) or not re.fullmatch('[0-9a-f]{64}', challenge):
            raise ValueError('INVALID_TRANSFER_CHALLENGE')
        verify(response, sign(key, 'CHALLENGE\n' + request + '\n' + challenge))
        signature = sign(key, 'REBIND\n' + nonce + '\n' + challenge + '\n' + self.scope)
        headers['X-Provisioning-Signature'] = signature
        result = client.http.request('PUT', url, headers=headers, body=dict(
            deviceCode=self.new['deviceCode'], nodeId=self.new['sensorNodeId'],
            farmId=self.new['farmId'], zoneId=self.new['zoneId']))
        verify(result, sign(self.new['provisioningSecret'], 'COMMITTED\n' + signature))
