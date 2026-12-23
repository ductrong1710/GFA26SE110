"""Online-only, pre-acceptance MF01 testing. Separate from missions and operational sync."""
import json
import time

from gateway.backend.delivery import encode
from gateway.backend.installation_contract import (
    CLUSTERS, TERMINAL, check_configuration, instant, matches, project,
    require, snapshot,
)
from gateway.backend.installation_outbox import InstallationOutbox, observe
from gateway.backend.provisioning import ProvisioningClient
from gateway.sensors.collection import SensorClient


class SensorFailure(Exception):
    pass


class EnrollmentExpired(RuntimeError):
    """Suspend the current exchange until the Backend renews managed enrollment."""


class InstallationGroundTest:
    def __init__(self, store, collector, backend, catalog, clock=time.time):
        self.store, self.collector, self.backend = store, collector, backend
        self.catalog, self.clock = catalog, clock
        self.root = backend.root + '/installation-ground-tests/'
        self.origin = backend.base_url + backend.root
        self.outbox = InstallationOutbox(store, clock)
        self.checked = set()
        self.cursors = {}
        self.next_target = 0
        self.observed = {}
        self.session_id = None

    def step(self):
        # No parallel mission recovery or opportunistic use of an offline grant.
        if self.store.query("""SELECT 1 FROM missions WHERE state NOT IN
                ('REPORTED','RETIRED','CANCELLED','COMPLETED','FAILED') LIMIT 1"""):
            raise RuntimeError('Resolve outstanding mission before installation testing')
        if not self.collector.lock.acquire(blocking=False):
            return False
        try:
            return self._step()
        except (KeyError, TypeError, AttributeError, IndexError, OverflowError) as exc:
            raise ValueError('Malformed installation contract') from exc
        finally:
            self.collector.lock.release()

    def _step(self):
        rows = self.store.query('SELECT * FROM installation_sessions WHERE closed=0')
        row = rows[0] if rows else None
        if row:
            require(row['origin'] == self.origin)
        view = self.backend.request('GET', self.root + (row['session_id'] if row else 'next'))
        if not row and view is None:
            return False
        frozen = snapshot(view, self.backend.gateway_id)
        sid = view['sessionId']
        if row:
            require(row['snapshot'] == frozen)
            if row['started_at']:
                require(view['startedAt'] == row['started_at'])
        else:
            # An empty database cannot establish ownership of a running test.
            require(view['state'] == 'PREPARED' and view['current'] is True and not view['receiptKeys'])
            require(not view.get('startedAt') and not view.get('sealedAt'))
            self.store.check_space()
            self.store.execute("""INSERT INTO installation_sessions
                (session_id,execution_id,origin,snapshot,state) VALUES(?,?,?,?,?)""",
                (sid, view['executionId'], self.origin, frozen, view['state']))
        if self.session_id != sid:
            self.checked.clear()
            self.cursors.clear()
            self.next_target = 0
            self.observed.clear()
            self.session_id = sid
        pending = self.outbox.pending(view)
        if view['state'] in TERMINAL or view['sealedAt'] is not None:
            # Only reconcile an existing Backend receipt. Never append data after closure.
            if pending and self.outbox.can_reconcile_closed(pending, view):
                return self._deliver(pending, view)
            self.outbox.close(view, pending)
            return False
        if row and (row['state'] != view['state'] or row['started_at'] != view.get('startedAt')):
            with self.store.transaction() as db:
                observe(db, view)
        require(view['current'] is True)
        if not self.collector.clock_is_synced():
            if not pending and instant(view['createdAt']) <= self.clock() < instant(view['expiresAt']):
                return self._submit(view, 'failure', errorCode='CLOCK_UNSYNCED')
            raise ValueError('CLOCK_UNSYNCED')
        self._window(view)
        if pending:
            if pending['action'] != 'failure' and (view['blockers'] or
                    view['state'] == 'RUNNING' and view['canCollect'] is not True):
                self._refresh(view)
                return False
            return self._deliver(pending, view)
        if view['state'] == 'PREPARED':
            return self._prepare(view)
        if view['blockers']:
            self._refresh(view)
            return False
        keys, done, started = self.outbox.confirmed(view)
        require(started and sorted(keys) == sorted(view['receiptKeys']))
        if view['state'] == 'SYNCING':
            require(done == {t['deviceCode'] for t in view['scope']['targets']})
            require(keys and view['collectionEndedAt'] and not view['sealedAt'])
            return self._submit(view, 'complete', receiptKeys=sorted(keys))
        require(view['canCollect'] is True)
        remaining = [t for t in view['scope']['targets'] if t['deviceCode'] not in done]
        require(remaining)
        # Poll fairly while slow sensors wait for their next scheduled reading.
        t = remaining[self.next_target % len(remaining)]
        self.next_target += 1
        try:
            client = self._verify(view, t)
            if client is None:
                raise SensorFailure('CONFIGURATION_CHANGED')
            return self._collect(client, t, view, len(remaining) == 1)
        except SensorFailure as exc:
            return self._submit(view, 'failure', errorCode=str(exc))

    def _window(self, view):
        require(instant(view['createdAt']) <= self.clock() < instant(view['expiresAt']))
        if view['state'] == 'RUNNING':
            require(instant(view['startedAt']) <= self.clock())

    def _permit(self, view):
        require(self.collector.clock_is_synced())
        live = self.backend.request('GET', self.root + view['sessionId'])
        require(snapshot(live, self.backend.gateway_id) == snapshot(view, self.backend.gateway_id))
        matches(live, state='RUNNING', canCollect=True, current=True, startedAt=view['startedAt'], blockers=[])
        require(set(live['receiptKeys']) == set(view['receiptKeys']), 'RECEIPT_MISMATCH')
        self._window(live)
        return live

    def _sensor(self, operation, *args):
        try:
            return operation(*args)
        except TimeoutError as exc:
            raise SensorFailure('SENSOR_TIMEOUT') from exc
        except OSError as exc:
            raise SensorFailure('NODE_OFFLINE') from exc
        except ValueError as exc:
            raise SensorFailure('IDENTITY_MISMATCH') from exc

    def _client(self, view, t):
        code = t['deviceCode']
        def require_lease():
            trusted = self.collector.registry.trusted.get(code)
            if trusted and trusted.get('_managedUntil', float('inf')) <= time.time():
                raise EnrollmentExpired()

        require_lease()
        try:
            node = self.collector._node(code)
        except ValueError as exc:
            require_lease()
            raise SensorFailure('NODE_OFFLINE') from exc
        matches(node, sourceGatewayId=t['sensorGatewayId'], farmId=view['scope']['farmId'],
                zoneId=t['zoneId'], firmwareVersion=t['firmwareVersion'], boardType=t['boardType'])
        require(node.get('provisioningSecret') and node.get('sensorNodeId', t['sensorNodeId']) == t['sensorNodeId'])

        def check():
            # _node requires a live registration and a non-expired lease on every call.
            # Renewal can move only the deadline, never identity, address or credentials.
            require_lease()
            try:
                current = self.collector._node(code, node['ip'])
            except ValueError:
                require_lease()
                raise
            require(current.keys() == node.keys() and
                    all(current[key] == value for key, value in node.items() if key != '_managedUntil'))
            self._window(view)

        client = SensorClient(node, self.collector.http, address_check=check)
        matches(self._sensor(client.info), nodeId=t['sensorNodeId'], firmwareVersion=t['firmwareVersion'])
        health = self._sensor(client.health)
        matches(health, gatewayConnected=True, demoMode=False)
        if health.get('storageHealthy') is not True:
            raise SensorFailure('STORAGE_FAILURE')
        if view['state'] == 'RUNNING' and health.get('timeSynced') is not True:
            matches(self._sensor(client.sync_time, int(self.clock())), timeSynced=True)
        return client

    def _manifest(self, client, t, *, renew=False):
        observed_at = time.monotonic()
        manifest, health = self._sensor(client.driver_observation)
        matches(manifest, demoMode=False)
        body = dict(sourceGatewayId=t['sensorGatewayId'], manifest=manifest)
        self.catalog.check_payload(encode(body))
        # Include WAN latency in the observation age. The server stamps the
        # observation before the response has made its way back to the Pi.
        previous = self.observed.get(t['registrationId'])
        if renew or not previous or previous[0] != body or observed_at - previous[1] >= 60:
            result = self.backend.report_driver_catalog(body)
            self.catalog.validate_ack(body, result)
            matches(result, matchesPublishedManifest=True, manifestHash=t['manifestHash'])
            self.observed[t['registrationId']] = (body, observed_at)
        return manifest, health

    def _refresh(self, view):
        # Ordinary catalog delivery deduplicates identical reports. Read the ESP again
        # instead of replaying an old observation to satisfy the freshness window.
        if 'CAPABILITY_STALE' in view['blockers']:
            for t in view['scope']['targets']:
                try:
                    self._manifest(self._client(view, t), t, renew=True)
                except SensorFailure as exc:
                    raise ValueError(str(exc)) from exc

    def _before_transition(self, view):
        # Several live permit checks can outlast the two-minute capability
        # window. Refresh with real observations, never replay the cached body.
        for target in view['scope']['targets']:
            previous = self.observed.get(target['registrationId'])
            # A durable replay after restart has no in-process observation.
            # It must respect the server blockers without recontacting the ESP.
            if previous is not None and time.monotonic() - previous[1] >= 50:
                try:
                    self._manifest(self._client(view, target), target, renew=True)
                except SensorFailure as exc:
                    raise ValueError(str(exc)) from exc

    def _verify(self, view, t):
        client = self._client(view, t)
        manifest, health = self._manifest(client, t)
        clusters = self.backend.request('GET', CLUSTERS)
        cluster, = [c for c in clusters if c['id'] == t['clusterConfigurationId']]
        path = self.backend.root + '/sensor-configurations?afterId=' + str(t['sensorConfigurationId'] - 1)
        offer, = self.backend.request('GET', path)
        check_configuration(view, t, cluster, offer, manifest)
        if offer['status'] != 'APPLIED':
            return None
        result = self._sensor(ProvisioningClient(client).exchange)
        matches(result, status='APPLIED', configurationId=t['sensorConfigurationId'],
                version=t['sensorVersion'], payloadHash=t['payloadHash'])
        for sensor in t['sensors']:
            configured, status = health[sensor['driverCode']]
            # READ_ERROR is evidence to collect, never substitute a passing value.
            if configured is not True or status not in ('READY', 'READ_ERROR'):
                raise SensorFailure('CONFIGURATION_CHANGED')
        if not cluster.get('uavGatewayAcknowledgedAt'):
            require(view['state'] == 'PREPARED')
            ack = self.backend.request('POST', CLUSTERS + '/' + str(cluster['id']) + '/acknowledge',
                                       dict(version=cluster['version'], hash=cluster['hash']))
            matches(ack, id=cluster['id'], jobId=view['jobId'], version=cluster['version'],
                    hash=cluster['hash'], configuration=cluster['configuration'])
            require(ack['uavGatewayAcknowledgedAt'])
        return client

    def _prepare(self, view):
        targets = view['scope']['targets']
        for t in targets:
            if t['deviceCode'] in self.checked:
                continue
            try:
                client = self._verify(view, t)
                if not client:
                    return False  # provisioning relay still waiting for signed APPLIED
                matches(self._sensor(client.sync_time, int(self.clock())), timeSynced=True)
            except SensorFailure as exc:
                return self._submit(view, 'failure', errorCode=str(exc))
            self.checked.add(t['deviceCode'])
            return True
        if view['blockers']:
            self._refresh(view)
            return False
        return self._submit(view, 'start')

    def _reading_info(self, client, target):
        info = self._sensor(client.info)
        matches(info, nodeId=target['sensorNodeId'], firmwareVersion=target['firmwareVersion'])
        if 'sequenceCursor' in info:
            cursor = info['sequenceCursor']
            require(type(cursor) is int and 0 <= cursor <= 4294967295)
        return info

    def _collect(self, client, t, view, last):
        info = self._reading_info(client, t)
        code = t['deviceCode']
        current = info.get('sequenceCursor')
        live = self._permit(view)
        if 'installationSampleVersion' in info:
            require(type(info['installationSampleVersion']) is int and info['installationSampleVersion'] == 1
                    and current is not None)
            expires = min(int(instant(live['expiresAt'])), int(self.clock()) + 20)
            sample = self._sensor(ProvisioningClient(client).installation_sample, t, current, expires)
            if sample is None:
                return False
            collected = int(self.clock())
            if not sample['timeSynced'] or sample['measuredAt'] > collected:
                raise SensorFailure('CLOCK_UNSYNCED')
            if sample['measuredAt'] < instant(live['startedAt']):
                return False  # First partial second cannot count as session evidence.
            try:
                source = project(sample, t, collected)
                require(source is not None)
            except ValueError as exc:
                raise SensorFailure('CONFIGURATION_CHANGED') from exc
            return self._submit(live, 'records', sources=[(sample, source)], direct=True,
                                records=[source], endCollection=last)
        # Legacy boards without the signed direct-read capability.
        if code not in self.cursors:
            # Start strictly after this online RUNNING observation, even if an
            # older queued record has a skewed clock. On restart without a saved
            # sample, wait for the next reading instead of trusting the backlog.
            if current is None:
                page = self._sensor(client.fetch)
                if len(page) == 10:
                    raise SensorFailure('QUEUE_BLOCKED_BY_OLDER_RECORDS')
                self.cursors[code] = (False, max((r['sequence'] for r in page), default=0))
                return False
            self.cursors[code] = (True, current)
        filtered, cursor = self.cursors[code]
        require(filtered == (current is not None))
        if filtered:
            require(current >= cursor)
        records = self._sensor(lambda: client.fetch(after_sequence=cursor if filtered else None))
        collected = int(self.clock())
        for raw in reversed(records):
            if (raw['sequence'] <= cursor or not raw['timeSynced']
                    or raw['measuredAt'] < instant(live['startedAt'])):
                continue
            if raw['measuredAt'] > collected:
                raise SensorFailure('CLOCK_UNSYNCED')
            try:
                source = project(raw, t, collected)
            except ValueError as exc:
                raise SensorFailure('CONFIGURATION_CHANGED') from exc
            if source is not None:
                return self._submit(live, 'records', sources=[(raw, source)],
                                    records=[source], endCollection=last)
        if filtered and records:
            self.cursors[code] = (True, records[-1]['sequence'])
        if not filtered and len(records) == 10:
            raise SensorFailure('QUEUE_BLOCKED_BY_OLDER_RECORDS')
        health = self._sensor(client.health)
        if health.get('storageFull') is True:
            raise SensorFailure('STORAGE_FAILURE')
        return False

    def _submit(self, view, action, sources=(), *, direct=False, **fields):
        self._window(view)
        cmd = self.outbox.enqueue(view, action, sources, fields, direct=direct)
        return self._deliver(cmd, view)

    def _ack_sensor(self, view, cmd):
        rows = self.store.query('SELECT * FROM installation_samples WHERE request_id=? AND node_acked=0 AND node_ack_required=1',
                                (cmd['request_id'],))
        if not rows:
            return
        matches(view, state='RUNNING', canCollect=True, current=True, blockers=[])
        t, = [t for t in view['scope']['targets'] if t['deviceCode'] == rows[0]['device_code']]
        client = self._verify(view, t)
        require(client is not None, 'CONFIGURATION_CHANGED')
        info = self._reading_info(client, t)
        self._permit(view)
        # Seek back to the original page even after more records arrive or a
        # restart. A missing ID on an unrelated page is not an ACK.
        sequences = [json.loads(row['source'])['sequence'] for row in rows]
        cursor = None
        if 'sequenceCursor' in info:
            require(info['sequenceCursor'] >= max(sequences))
            cursor = min(sequences) - 1
        page = client.fetch(after_sequence=cursor)
        if cursor is None:
            require(info['pendingRecords'] <= len(page) or
                    all(any(r['recordId'] == row['record_id'] for r in page) for row in rows))
        pending = {r['recordId']: r for r in page}
        ids = []
        for row in rows:
            if row['record_id'] in pending:
                require(encode(pending[row['record_id']]) == row['source'])
                ids.append(row['record_id'])
            else:
                require(row['ack_requested'] == 1, 'SOURCE_DISAPPEARED_BEFORE_ACK')
        if ids:
            self._permit(view)
            # A crash after sending ACK is ambiguous. Persist intent first so
            # a missing ID before any attempt cannot be mistaken for success.
            self.store.execute('UPDATE installation_samples SET ack_requested=1 WHERE request_id=? AND node_acked=0 AND node_ack_required=1',
                               (cmd['request_id'],))
            matches(client.ack(ids), ackedCount=len(ids))
        self.store.execute('UPDATE installation_samples SET node_acked=1 WHERE request_id=? AND node_ack_required=1', (cmd['request_id'],))

    def _deliver(self, cmd, view):
        if cmd['delivery_state'] == 'HELD' or cmd['next_attempt'] > self.clock():
            return False
        body, expected = self.outbox.prepare(cmd, view)
        self.outbox.begin_attempt(cmd)
        stage = 'ESP_ACK'
        try:
            if cmd['action'] == 'records':
                try:
                    self._ack_sensor(view, cmd)
                except SensorFailure as exc:
                    raise ValueError(str(exc)) from exc
                if view['state'] == 'RUNNING':
                    stage = 'PERMIT'
                    self._permit(view)
            if view['state'] not in TERMINAL and not view['sealedAt']:
                if cmd['action'] != 'failure' and view['current'] and not view['blockers']:
                    stage = 'CAPABILITY'
                    self._window(view)
                    self._before_transition(view)
                self._window(view)
            stage = 'POST'
            result = self.backend.request('POST', self.root + cmd['session_id'] + '/' + cmd['action'], body)
            stage = 'RECEIPT'
            self.outbox.confirm(cmd, view, body, expected, result, self.backend.gateway_id)
        except (EnrollmentExpired, OSError, ValueError, KeyError, TypeError, AttributeError, IndexError, OverflowError) as exc:
            self.outbox.defer(cmd, exc, stage)
            raise
        return True
