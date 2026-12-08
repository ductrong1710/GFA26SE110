"""Online collection authority, separate from local credentials and mission scope."""

import copy
import json
import logging
import time

LOG = logging.getLogger(__name__)


class CollectionAuthorizationError(ValueError):
    pass


class AuthorizedCollectionTargets:
    def __init__(self, backend, trusted_nodes, *, store=None, refresh_seconds=30, clock=time.monotonic):
        self.backend, self.store = backend, store
        self.trusted = {node['deviceCode']: dict(node) for node in trusted_nodes}
        self.refresh_seconds, self.clock = refresh_seconds, clock
        self._targets, self._expires = {}, 0

    @property
    def snapshot(self):
        # Diagnostic only: every permission check fetches current Backend authority.
        return copy.deepcopy(list(self._targets.values())) if self.clock() < self._expires else []

    def refresh(self):
        self._targets, self._expires = {}, 0
        try:
            data = self.backend.collection_targets()
            if not isinstance(data, list) or len(data) > 1000:
                raise ValueError('target list required')
            targets, ids, gateways = {}, set(), set()
            for row in data:
                if not isinstance(row, dict):
                    raise ValueError('target object required')
                for key in ('sensorGatewayId', 'sensorNodeId', 'farmId', 'zoneId'):
                    if type(row.get(key)) is not int or not 1 <= row[key] <= 2147483647:
                        raise ValueError('invalid target identity')
                for key, limit in (('sensorGatewayCode', 100), ('sensorNodeCode', 64)):
                    code = row.get(key)
                    if not isinstance(code, str) or not 1 <= len(code) <= limit or not code.isascii() or any(ord(c) < 33 or ord(c) > 126 for c in code):
                        raise ValueError('invalid target code')
                if (row['sensorNodeCode'] in targets or row['sensorNodeId'] in ids or
                        row['sensorGatewayId'] in gateways or row['sensorGatewayId'] == self.backend.gateway_id):
                    raise ValueError('ambiguous target identity')
                targets[row['sensorNodeCode']] = dict(row)
                ids.add(row['sensorNodeId'])
                gateways.add(row['sensorGatewayId'])
        except (OSError, ValueError) as exc:
            reason = 'HTTP_' + str(exc.status) if hasattr(exc, 'status') else type(exc).__name__
            LOG.warning('COLLECTION_AUTHORITY_UNAVAILABLE reason=%s; new collection blocked', reason)
            raise CollectionAuthorizationError('COLLECTION_AUTHORITY_UNAVAILABLE:' + reason) from exc
        self._targets, self._expires = targets, self.clock() + self.refresh_seconds
        LOG.info('COLLECTION_TARGETS_REFRESHED gateway=%s count=%s', self.backend.gateway_id, len(targets))
        return self.snapshot

    def _match(self, node):
        code = node.get('deviceCode')
        trusted, target = self.trusted.get(code), self._targets.get(code)
        if trusted is None or target is None:
            raise CollectionAuthorizationError('TARGET_NOT_AUTHORIZED')
        for local, remote in (('sourceGatewayId', 'sensorGatewayId'), ('farmId', 'farmId'), ('zoneId', 'zoneId')):
            if (type(node.get(local)) is not int or node[local] != trusted.get(local) or
                    node[local] != target[remote]):
                raise CollectionAuthorizationError('TARGET_IDENTITY_OR_SCOPE_MISMATCH')
        return target

    def _check_plan(self, plan):
        if not isinstance(plan, dict) or plan.get('gatewayId') != self.backend.gateway_id:
            raise CollectionAuthorizationError('MISSION_GATEWAY_MISMATCH')
        targets = plan.get('targets')
        if not isinstance(targets, list) or not targets:
            raise CollectionAuthorizationError('MISSION_TARGETS_REQUIRED')
        for target in targets:
            if not isinstance(target, dict):
                raise CollectionAuthorizationError('MISSION_TARGET_MISMATCH')
            local = self.trusted.get(target.get('deviceCode'))
            if local is None:
                raise CollectionAuthorizationError('MISSION_TARGET_NOT_LOCALLY_TRUSTED')
            authorized = self._match(local)
            if type(target.get('sensorNodeId')) is not int or target['sensorNodeId'] != authorized['sensorNodeId']:
                raise CollectionAuthorizationError('MISSION_TARGET_MISMATCH')

    def require_plan(self, plan):
        self.refresh()
        self._check_plan(plan)

    def require_node(self, node, mission_id=None):
        self.refresh()
        target = self._match(node)
        if mission_id is not None:
            rows = self.store.query('SELECT plan,state FROM missions WHERE id=?', (mission_id,)) if self.store else []
            if not rows or rows[0]['state'] != 'EXECUTING':
                raise CollectionAuthorizationError('MISSION_NOT_EXECUTING')
            plan = json.loads(rows[0]['plan'])
            self._check_plan(plan)
            if plan.get('executionMode') == 'GROUND_COLLECTION':
                from datetime import datetime, timezone
                try:
                    state = self.backend.request('GET', self.backend.root + f'/missions/{mission_id}')
                except (OSError, ValueError) as exc:
                    raise CollectionAuthorizationError('GROUND_STATE_UNAVAILABLE') from exc
                if (not isinstance(state, dict) or type(state.get('id')) is not int or state.get('id') != mission_id or
                        state.get('executionMode') != 'GROUND_COLLECTION' or
                        type(state.get('planRevision')) is not int or state.get('planRevision') != plan['planRevision'] or state.get('status') != 'RUNNING'):
                    raise CollectionAuthorizationError('GROUND_MISSION_NOT_RUNNING_OR_REVISED')
                now = datetime.now(timezone.utc)
                if not (datetime.fromisoformat(plan['scheduledStartAt'].replace('Z', '+00:00')) <= now <
                        datetime.fromisoformat(plan['scheduledEndAt'].replace('Z', '+00:00'))):
                    raise CollectionAuthorizationError('GROUND_MISSION_OUTSIDE_SCHEDULE')
            if not any(target['deviceCode'] == node['deviceCode'] for target in plan['targets']):
                raise CollectionAuthorizationError('NODE_OUTSIDE_MISSION_TARGETS')
        return target

    def require_records(self, node, records, mission_id=None):
        target = self.require_node(node, mission_id)
        channels = target.get('channels')
        if not isinstance(channels, list) or not channels or len(channels) > 1000:
            raise CollectionAuthorizationError('CHANNEL_AUTHORITY_REQUIRED')
        bindings, ids = {}, set()
        for channel in channels:
            if not isinstance(channel, dict):
                raise CollectionAuthorizationError('INVALID_CHANNEL_AUTHORITY')
            identity, code = channel.get('sensorChannelId'), channel.get('channelCode')
            serial = channel.get('sensorInstanceCode')
            if (type(identity) is not int or identity <= 0 or identity in ids
                    or not isinstance(code, str) or not code or code in bindings
                    or serial is not None and (not isinstance(serial, str) or not serial)):
                raise CollectionAuthorizationError('INVALID_CHANNEL_AUTHORITY')
            ids.add(identity)
            bindings[code] = serial
        for record in records:
            if record.get('schemaVersion', 1) == 2:
                for point in record['measurements']:
                    if bindings.get(point['channelCode']) != point['sensorInstanceCode']:
                        raise CollectionAuthorizationError('CHANNEL_INSTANCE_NOT_AUTHORIZED')
