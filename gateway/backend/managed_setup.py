"""Explicit installation enrollment; persisted credentials are never operational authority."""
import json
import os
import secrets
import time
from types import SimpleNamespace

from gateway.backend.bootstrap import publish_setup
from gateway.backend.redeployment import Transfer
from gateway.storage.private_json import write_private_json


class ManagedSetup:
    def __init__(self, settings, backend, registry, authorization, *, env=None, clock=time.time, sensor_http=None):
        self.settings, self.backend, self.registry, self.authorization = settings, backend, registry, authorization
        self.env, self.clock = env, clock
        self.sensor_http = sensor_http
        if not backend.base_url.startswith('https://'):
            raise ValueError('MANAGED_SETUP_REQUIRES_HTTPS')
        self.manual = {n['deviceCode']: dict(n) for n in settings.trusted_nodes}
        self.path = settings.data_dir / 'managed-setup.json'
        self.scope = dict(origin=backend.base_url, gatewayId=backend.gateway_id)
        self.published = {}
        self._snapshot = None
        self.nodes = {}
        if self.path.exists():
            if self.path.is_symlink() or os.name != 'nt' and self.path.stat().st_mode & 0o077:
                raise ValueError('MANAGED_STORE_PERMISSIONS')
            doc = json.loads(self.path.read_text(encoding='utf-8'))
            if doc.get('scope') != self.scope or doc.get('schemaVersion') != 1 or not isinstance(doc.get('nodes'), dict):
                raise ValueError('MANAGED_STORE_SCOPE')
            self.nodes = doc['nodes']
            if len(self.nodes) > 20:
                raise ValueError('MANAGED_STORE_LIMIT')
            for code, node in self.nodes.items():
                if node.get('deviceCode') != code or not all(isinstance(node.get(k), str) and 32 <= len(node[k]) <= 128 for k in ('token', 'provisioningSecret')) or node['token'] == node['provisioningSecret']:
                    raise ValueError('MANAGED_STORE_INVALID')
        # Cached keys alone never authorize registration after restart.

    def _save(self):
        self.path.parent.mkdir(parents=True, exist_ok=True)
        if self.path.is_symlink():
            raise ValueError('MANAGED_STORE_SYMLINK')
        data = dict(schemaVersion=1, scope=self.scope, nodes=self.nodes)
        write_private_json(self.path, data, lambda path: json.loads(path.read_text(encoding='utf-8')),
                           'MANAGED_STORE_READBACK')

    @staticmethod
    def _matches(node, target):
        return (node.get('sensorNodeId', target.get('sensorNodeId')) == target.get('sensorNodeId')) and all(node.get(local) == target.get(remote) for local, remote in (
            ('deviceCode', 'sensorNodeCode'), ('sourceGatewayId', 'sensorGatewayId'), ('farmId', 'farmId'), ('zoneId', 'zoneId')))

    def poll_once(self):
        self.refresh_targets()
        return self.publish_current()

    def refresh_targets(self):
        now = self.clock()
        targets = self.backend.request('GET', self.backend.root + '/installation-setup-targets')
        if not isinstance(targets, list) or len(targets) > 20:
            raise ValueError('SETUP_TARGET_LIMIT')
        codes, ids = set(), set()
        for target in targets:
            if not isinstance(target, dict) or any(type(target.get(k)) is not int or not 0 < target[k] <= 2147483647
                for k in ('jobId', 'serialId', 'gatewayId', 'sensorGatewayId', 'sensorNodeId', 'farmId', 'zoneId')):
                raise ValueError('SETUP_TARGET_IDENTITY')
            code = target.get('sensorNodeCode')
            if not isinstance(code, str) or not 1 <= len(code) <= 64 or not all(33 <= ord(c) <= 126 for c in code) or code in codes or target['sensorGatewayId'] in ids or target['gatewayId'] != self.backend.gateway_id or target['sensorGatewayId'] == self.backend.gateway_id:
                raise ValueError('SETUP_TARGET_SCOPE')
            if type(target.get('requiresWirelessTransfer', False)) is not bool or (
                    target.get('requiresWirelessTransfer') and (target.get('previousEnrollment') is not None or
                    code != f"MF01-SG-{target['sensorGatewayId']}-R{target['serialId']}" or code in self.manual)):
                raise ValueError('REDEPLOYMENT_CONFLICT')
            codes.add(code); ids.add(target['sensorGatewayId'])
        active = dict(self.manual)
        transfers, ready = {}, []
        for target in targets:
            code = target['sensorNodeCode']
            if target.get('previousEnrollment') is not None and code not in self.nodes:
                move = Transfer(target, self.nodes, self.manual, self.registry)
                if move.old['deviceCode'] in codes or code in self.manual or self.sensor_http is None:
                    raise ValueError('REDEPLOYMENT_CONFLICT')
                # Only the current authenticated installation offer authorizes a move.
                # Do not persist/advertise the new credentials until a real reboot
                # proves the new key. Both keys are deterministic across lost ACKs.
                if not 0 <= self.clock() - now < 60:
                    raise ValueError('STALE_TRANSFER')
                if not move.advance(self.sensor_http, transfers, now + 60):
                    continue
                before = self.nodes
                self.nodes = dict(before)
                del self.nodes[move.old['deviceCode']]
                self.nodes[code] = move.new
                try:
                    self._save()
                except Exception:
                    self.nodes = before
                    raise
            # A board can return to a Pi after an intervening assignment. Archive only
            # its older managed identity, never a manual entry or a different board.
            stale = [other for other, prior in (self.nodes | self.manual).items()
                     if other != code and prior.get('sourceGatewayId') == target['sensorGatewayId']]
            if stale and (not target.get('requiresWirelessTransfer') or len(stale) != 1 or
                          stale[0] in self.manual or stale[0] in codes or code in self.nodes or
                          not 0 < self.nodes[stale[0]].get('sensorNodeId', 0) < target['sensorNodeId']):
                raise ValueError('SOURCE_GATEWAY_ALREADY_ENROLLED')
            node = self.manual.get(code) or self.nodes.get(code)
            if node is None:
                if len(set(self.manual) | set(self.nodes) | {code}) - len(stale) > 20:
                    raise ValueError('MANAGED_NODE_LIMIT')
                # Never replace a previously authenticated physical node whose credentials are unknown.
                if self.registry.store.query('SELECT 1 FROM nodes WHERE device_code=?', (code,)):
                    raise ValueError('EXISTING_NODE_REQUIRES_CREDENTIAL_IMPORT')
                node = dict(deviceCode=code, sensorNodeId=target['sensorNodeId'], sourceGatewayId=target['sensorGatewayId'], farmId=target['farmId'],
                    zoneId=target['zoneId'], boardType='ESP8266', token=secrets.token_hex(32), provisioningSecret=secrets.token_hex(32))
                before = self.nodes
                if stale:
                    retired = before[stale[0]]
                    archive = self.path.with_name(f"retired-{target['sensorGatewayId']}-{retired['sensorNodeId']}.json")
                    snapshot = dict(scope=self.scope, node=retired)
                    if archive.is_symlink():
                        raise ValueError('MANAGED_STORE_SYMLINK')
                    if archive.exists():
                        if json.loads(archive.read_text(encoding='utf-8')) != snapshot:
                            raise ValueError('REDEPLOYMENT_CONFLICT')
                    else:
                        write_private_json(archive, snapshot, lambda p: json.loads(p.read_text(encoding='utf-8')),
                                           'MANAGED_STORE_READBACK')
                self.nodes = {k: v for k, v in before.items() if k not in stale}
                self.nodes[code] = node
                try: self._save()
                except Exception:
                    self.nodes = before
                    raise
            if not self._matches(node, target) or node.get('boardType') != 'ESP8266' or not node.get('provisioningSecret'):
                raise ValueError('EXISTING_NODE_SCOPE_REQUIRES_REENROLLMENT')
            active[code] = dict(node, _managedUntil=now + 60) if code not in self.manual else node
            ready.append(target)
        # Preserve enrolled nodes in operational mode only with fresh Backend entitlement.
        operational = ([] if getattr(self.settings, 'installation_ground_test_enabled', False)
                       else self.backend.collection_targets())
        if not isinstance(operational, list):
            raise ValueError('INVALID_OPERATIONAL_TARGETS')
        for target in operational:
            code = target.get('sensorNodeCode')
            node = self.nodes.get(code)
            if node and code not in transfers and self._matches(node, target):
                active[code] = dict(node, _managedUntil=now + 60)
        self.registry.transfer_peers = transfers
        self.registry.trusted = active
        self.authorization.trusted = {k: dict(v) for k, v in active.items()}
        self._snapshot = now, ready, active

    def current_target(self, target):
        snapshot = self._snapshot
        if snapshot is None:
            return False
        received, targets, active = snapshot
        return (self.registry.trusted is active and 0 <= self.clock() - received < 60
                and target in targets)

    def publish_current(self):
        snapshot = self._snapshot
        if snapshot is None:
            return False
        received, targets, active = snapshot
        now = self.clock()
        for target in targets:
            if self.registry.trusted is not active or not 0 <= self.clock() - received < 60:
                return False
            code = target['sensorNodeCode']
            node = active[code]
            key = (target['jobId'], target['serialId'], target['sensorNodeId'])
            if now - self.published.get(key, float('-inf')) >= 300:
                settings = SimpleNamespace(trusted_nodes=(node,), provisioning_enabled=True,
                    sensor_ip=self.settings.sensor_ip, gateway_id=self.settings.gateway_id,
                    setup_gateway_ssid=getattr(self.settings, 'setup_gateway_ssid', None),
                    setup_gateway_password=getattr(self.settings, 'setup_gateway_password', None))
                publish_setup(settings, self.backend, code, self.env, job_id=target['jobId'])
                self.published[key] = now
                if self.registry.trusted is not active or not 0 <= self.clock() - received < 60:
                    return False
            # A POST reconciles saved intent only; real capability validation remains server-side.
            try:
                self.backend.request('POST', self.backend.root + '/installation-jobs/' + str(target['jobId']) +
                    '/sensor-bootstrap/' + str(target['serialId']) + '/reconcile', {})
            except (OSError, ValueError) as error:
                if getattr(error, 'status', None) != 409:
                    raise
        return bool(targets)
