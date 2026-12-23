"""ESP8266 registration and bounded, commit-before-ACK collection."""

import hmac
import ipaddress
import json
import logging
import math
import re
import socket
import sqlite3
import threading
import time
from dataclasses import dataclass
from datetime import datetime, timezone
from http.server import BaseHTTPRequestHandler, HTTPServer
from socketserver import ThreadingMixIn

from gateway.network.http import _decode


READINGS = ("temperature", "humidity", "soilMoisture", "lightIntensity", "ph", "waterLevel", "batteryVoltage")


@dataclass(frozen=True)
class WifiSettings:
    stable_seconds: float = 5.0
    test_packet_count: int = 10
    min_packet_success_rate: float = 0.90
    data_timeout_seconds: float = 30.0
    preferred_rssi_dbm: int = -65
    target_rssi_dbm: int = -70
    reference_rssi_dbm: int = -75

    def __post_init__(self):
        for name in ('stable_seconds', 'data_timeout_seconds', 'min_packet_success_rate'):
            value = getattr(self, name)
            if type(value) not in (int, float) or not math.isfinite(value) or value <= 0:
                raise ValueError('Invalid Wi-Fi setting ' + name)
        if (type(self.test_packet_count) is not int or not 2 <= self.test_packet_count <= 100
                or self.min_packet_success_rate > 1 or self.stable_seconds >= self.data_timeout_seconds):
            raise ValueError('Invalid Wi-Fi probe window')
        levels = (self.reference_rssi_dbm, self.target_rssi_dbm, self.preferred_rssi_dbm)
        if any(type(v) is not int or not -120 <= v <= -1 for v in levels) or tuple(sorted(levels)) != levels:
            raise ValueError('Invalid advisory RSSI thresholds')


def _integer(value, low, high):
    return type(value) is int and low <= value <= high


def _text(value, maximum, spaces=False):
    return (isinstance(value, str) and 0 < len(value) <= maximum and bool(value.strip())
            and all((32 if spaces else 33) <= ord(char) <= 126 for char in value))


class RegistrationError(ValueError):
    def __init__(self, status, code):
        super().__init__(code)
        self.status = status
        self.code = code


class RegistrationRegistry:
    def __init__(self, store, trusted, subnet="192.168.4.0/24"):
        self.store = store
        self.trusted = {node["deviceCode"]: dict(node) for node in trusted}
        if len(self.trusted) != len(trusted) or len(trusted) > 20:
            raise ValueError("Trusted registry must have at most 20 unique devices")
        # These leases can locate a board for a signed transfer only. They are
        # deliberately absent from online(), the nodes table and collection ACLs.
        self.transfer_peers = {}
        self.subnet = ipaddress.IPv4Network(subnet)
        for node in self.trusted.values():
            if (not _text(node["deviceCode"], 64) or not isinstance(node.get("token"), str)
                    or not node["token"] or not _integer(node.get("farmId"), 1, 2147483647)
                    or not _integer(node.get("zoneId"), 1, 2147483647)):
                raise ValueError("Invalid trusted device configuration")

    def _peer(self, value):
        try:
            address = ipaddress.IPv4Address(value)
        except ipaddress.AddressValueError:
            raise RegistrationError(403, "INVALID_PEER_ADDRESS") from None
        if (address not in self.subnet or address in (self.subnet.network_address, self.subnet.broadcast_address)
                or address.is_multicast or address.is_unspecified):
            raise RegistrationError(403, "INVALID_PEER_ADDRESS")
        return str(address)

    def register(self, headers, body, peer_ip):
        if not isinstance(body, dict):
            raise RegistrationError(400, "INVALID_JSON")
        try:
            encoded = json.dumps(body, allow_nan=False, ensure_ascii=False, separators=(",", ":")).encode()
        except (TypeError, ValueError, RecursionError):
            raise RegistrationError(400, "INVALID_JSON") from None
        if len(encoded) > 1024:
            raise RegistrationError(413, "BODY_TOO_LARGE")
        code = body.get("deviceCode")
        if not isinstance(code, str) or not code.strip():
            raise RegistrationError(400, "MISSING_DEVICE_CODE")
        if not _text(code, 64):
            raise RegistrationError(400, "INVALID_DEVICE_CODE")
        if (not _integer(body.get("farmId"), 1, 2147483647)
                or not _integer(body.get("zoneId"), 1, 2147483647)
                or not _text(body.get("firmwareVersion"), 32, spaces=True)
                or not _text(body.get("deviceType"), 32, spaces=True)):
            raise RegistrationError(400, "INVALID_NODE_METADATA")
        if "ipAddress" in body:
            try:
                if not isinstance(body["ipAddress"], str):
                    raise ValueError()
                ipaddress.IPv4Address(body["ipAddress"])
            except ValueError:
                raise RegistrationError(400, "INVALID_IP_ADDRESS") from None
        lowered = {key.lower(): value for key, value in headers.items()}
        header_code, token = lowered.get("x-device-code"), lowered.get("x-device-token")
        if not header_code or not token:
            raise RegistrationError(401, "MISSING_CREDENTIALS")
        if header_code != code:
            raise RegistrationError(400, "DEVICE_CODE_MISMATCH")
        transfer = self.transfer_peers.get(code)
        trusted = transfer if transfer is not None else self.trusted.get(code)
        if trusted is None or trusted.get("_managedUntil", float("inf")) <= time.time():
            raise RegistrationError(401, "UNKNOWN_DEVICE")
        if not isinstance(token, str) or not hmac.compare_digest(token.encode(), trusted["token"].encode()):
            raise RegistrationError(401, "AUTHENTICATION_FAILED")
        if (body["farmId"], body["zoneId"]) != (trusted["farmId"], trusted["zoneId"]):
            raise RegistrationError(403, "NODE_SCOPE_MISMATCH")
        peer = self._peer(peer_ip)
        if transfer is not None:
            transfer['peer'] = (peer, time.monotonic())
            raise RegistrationError(409, "REDEPLOYMENT_PENDING")

        metadata = {key: body[key] for key in ("firmwareVersion", "deviceType")}
        # Chip ID is optional display metadata, never an authentication factor.
        chip = body.get("chipId")
        if isinstance(chip, str) and re.fullmatch(r"[0-9a-fA-F]{6}", chip):
            metadata["chipId"] = chip.upper()
        metadata = json.dumps(metadata, separators=(",", ":"))
        self.store.check_space()
        self.store.execute("""INSERT INTO nodes(device_code,farm_id,zone_id,ip,metadata,last_seen)
            VALUES(?,?,?,?,?,?) ON CONFLICT(device_code) DO UPDATE SET
            farm_id=excluded.farm_id, zone_id=excluded.zone_id, ip=excluded.ip,
            metadata=excluded.metadata, last_seen=excluded.last_seen""",
            (code, body["farmId"], body["zoneId"], peer, metadata, time.time()))
        return {"success": True, "authenticated": True, "deviceCode": code, "message": "Node registered"}

    def esp_presence(self, now=None):
        # Only a recently authenticated entry with a matching, unexpired trust scope.
        # Do not serialize the full trusted entry (credentials and network details).
        return [dict(sensorGatewayId=n["sourceGatewayId"], deviceCode=n["deviceCode"],
                     farmId=n["farmId"], zoneId=n["zoneId"], firmwareVersion=n["firmwareVersion"],
                     chipId=n.get("chipId"), seenAt=datetime.fromtimestamp(n["_seen"], timezone.utc).isoformat())
                for n in self.online(now, include_seen=True)
                if n.get("boardType") == "ESP8266" and n.get("sourceGatewayId") and
                n.get("deviceType") == "ESP8266_SENSOR"]

    def online(self, now=None, *, include_seen=False):
        now = time.time() if now is None else now
        nodes = []
        for row in self.store.query("SELECT * FROM nodes WHERE last_seen >= ? AND last_seen <= ? ORDER BY device_code", (now - 30, now)):
            trusted = self.trusted.get(row["device_code"])
            if trusted and trusted.get("_managedUntil", float("inf")) > now and (row["farm_id"], row["zone_id"]) == (trusted["farmId"], trusted["zoneId"]):
                self._peer(row["ip"])
                node = {**json.loads(row["metadata"]), **trusted, "ip": row["ip"]}
                if include_seen:
                    node["_seen"] = row["last_seen"]
                nodes.append(node)
        return nodes


def _json_depth(value):
    if isinstance(value, dict):
        return 1 + max((_json_depth(item) for item in value.values()), default=0)
    if isinstance(value, list):
        return 1 + max((_json_depth(item) for item in value), default=0)
    return 0


class _RegistrationServer(ThreadingMixIn, HTTPServer):
    daemon_threads = True
    request_queue_size = 8

    def __init__(self, address, handler):
        self.slots = threading.BoundedSemaphore(4)
        super().__init__(address, handler)

    def get_request(self):
        connection, address = super().get_request()
        connection.settimeout(2)
        return connection, address

    def process_request(self, request, client_address):
        if not self.slots.acquire(blocking=False):
            self.shutdown_request(request)
            return
        try:
            super().process_request(request, client_address)
        except Exception:
            self.slots.release()
            raise

    def process_request_thread(self, request, client_address):
        def expire():
            try:
                request.shutdown(socket.SHUT_RDWR)
            except OSError:
                pass

        deadline = threading.Timer(2.5, expire)
        deadline.start()
        try:
            super().process_request_thread(request, client_address)
        finally:
            deadline.cancel()
            self.slots.release()


def make_server(registry, host, port):
    class Handler(BaseHTTPRequestHandler):
        protocol_version = "HTTP/1.0"

        def log_message(self, *_):
            pass

        def handle(self):
            try:
                super().handle()
            except ConnectionError:
                pass  # Peer disconnect or total request deadline.

        def reply(self, status, data):
            payload = json.dumps(data, separators=(",", ":"), allow_nan=False).encode()
            self.send_response(status)
            self.send_header("Content-Type", "application/json")
            self.send_header("Content-Length", str(len(payload)))
            self.send_header("Connection", "close")
            self.end_headers()
            self.wfile.write(payload)
            self.close_connection = True

        def do_POST(self):
            try:
                if self.path != "/api/gateway/nodes/register":
                    raise RegistrationError(404, "NOT_FOUND")
                if (self.headers.get("Transfer-Encoding") is not None
                        or self.headers.get_content_type() != "application/json"):
                    raise RegistrationError(415, "INVALID_REQUEST")
                for header in ("Content-Length", "X-Device-Code", "X-Device-Token"):
                    if len(self.headers.get_all(header, [])) > 1:
                        raise RegistrationError(400, "INVALID_REQUEST")
                size = self.headers.get("Content-Length", "")
                if not size.isascii() or not size.isdecimal():
                    raise RegistrationError(400, "INVALID_JSON")
                if len(size) > 5 or int(size) > 1024:
                    raise RegistrationError(413, "BODY_TOO_LARGE")
                raw = self.rfile.read(int(size))
                if len(raw) != int(size):
                    raise RegistrationError(400, "INVALID_JSON")
                try:
                    body = _decode(raw)
                    if _json_depth(body) > 4:
                        raise ValueError()
                except (ValueError, RecursionError):
                    raise RegistrationError(400, "INVALID_JSON") from None
                self.reply(200, registry.register(self.headers, body, self.client_address[0]))
            except RegistrationError as error:
                self.reply(error.status, {"success": False, "errorCode": error.code, "message": error.code})
            except (TimeoutError, ConnectionError):
                self.close_connection = True
            except (OSError, RuntimeError, sqlite3.Error):
                self.reply(503, {"success": False, "errorCode": "STORAGE_ERROR"})

        def do_GET(self):
            self.reply(404, {"success": False, "errorCode": "NOT_FOUND"})

    return _RegistrationServer((host, port), Handler)


def _validate_record(record, code):
    if not isinstance(record, dict):
        raise ValueError("Sensor record must be an object")
    sequence, measured, synced = record.get("sequence"), record.get("measuredAt"), record.get("timeSynced")
    if (record.get("deviceCode") != code or not _integer(sequence, 1, 4294967295)
            or record.get("recordId") != f"{code}-{sequence}"
            or type(synced) is not bool or not _integer(measured, 0, 4102444800)
            or (synced and measured < 1577836800) or (not synced and measured != 0)
            or not _integer(record.get("uptimeMs"), 0, 4294967295) or record.get("state") != "PENDING"):
        raise ValueError("Invalid sensor record identity or timestamp")
    schema = record.get('schemaVersion', 1)
    if type(schema) is not int or schema not in (1, 2):
        raise ValueError('Unsupported measurement schema')
    if schema == 1:
        for key in READINGS:
            if key not in record:
                raise ValueError("Missing sensor reading")
            value = record[key]
            if value is not None and (type(value) not in (int, float) or not math.isfinite(value) or abs(value) > 1e12):
                raise ValueError("Invalid sensor reading")
    else:
        if (not _integer(record.get('configurationId'), 1, 2147483647)
                or not _integer(record.get('configurationVersion'), 1, 2147483647)
                or not isinstance(record.get('configurationHash'), str)
                or not re.fullmatch(r'[0-9a-f]{64}', record['configurationHash'])):
            raise ValueError('Invalid measurement configuration provenance')
        points = record.get('measurements')
        if not isinstance(points, list) or not 1 <= len(points) <= 32:
            raise ValueError('Invalid dynamic measurement count')
        channels = set()
        for point in points:
            if not isinstance(point, dict):
                raise ValueError('Invalid dynamic measurement')
            for name in ('sensorInstanceCode', 'channelCode'):
                if not isinstance(point.get(name), str) or not re.fullmatch(r'[A-Za-z0-9][A-Za-z0-9_.:-]{0,63}', point[name]):
                    raise ValueError('Invalid dynamic measurement identity')
            # A SensorChannel belongs to one physical sensor at a time.
            if point['channelCode'] in channels:
                raise ValueError('Duplicate dynamic channel')
            channels.add(point['channelCode'])
            value, quality = point.get('value'), point.get('qualityStatus')
            if 'value' not in point or not (
                    quality == 'SENSOR_ERROR' and value is None or
                    quality == 'VALID' and type(value) in (int, float) and math.isfinite(value) and abs(value) <= 1e12):
                raise ValueError('Invalid dynamic measurement value/quality')
    maximum = 16384 if schema == 2 else 4096
    if _json_depth(record) > 3 or len(json.dumps(record, allow_nan=False)) > maximum:
        raise ValueError("Oversized sensor record")


class SensorClient:
    def __init__(self, node, http, deadline=None, address_check=None):
        self.node, self.http = node, http
        self.deadline = deadline
        self.address_check = address_check
        self.url = "http://" + str(ipaddress.IPv4Address(node["ip"])) + "/api/node"
        self.headers = {"X-Device-Code": node["deviceCode"], "X-Device-Token": node["token"]}

    def _call(self, method, path, body=None, identity=True):
        if self.address_check is not None:
            self.address_check()
        previous_timeout = getattr(self.http,'timeout',None)
        if self.deadline is not None:
            remaining = self.deadline-time.monotonic()
            if remaining <= 0:
                raise TimeoutError('Sensor collection deadline expired')
            if previous_timeout is not None:
                self.http.timeout = min(previous_timeout,remaining)
        try:
            response = self.http.request(method, self.url + path, headers=self.headers, body=body)
        finally:
            if previous_timeout is not None:
                self.http.timeout = previous_timeout
        if self.address_check is not None:
            self.address_check()
        if self.deadline is not None and time.monotonic() >= self.deadline:
            raise TimeoutError('Sensor collection deadline expired')
        if (not isinstance(response, dict) or response.get("success") is not True
                or (identity and response.get("deviceCode") != self.node["deviceCode"])):
            raise ValueError("Invalid sensor response")
        return response

    def info(self):
        response = self._call("GET", "/info")
        if any(not _integer(response.get(key), 1, 2147483647) or response[key] != self.node[key]
               for key in ("farmId", "zoneId")):
            raise ValueError("Sensor scope differs from trusted registration")
        if not _integer(response.get("pendingRecords"), 0, 4294967295):
            raise ValueError("Invalid pending record count")
        return response

    def health(self):
        return self._call("GET", "/health")

    def drivers(self):
        return self.driver_observation(require_physical=False)[0]

    def driver_observation(self, *, require_physical=True):
        """Keep transient health local. Only the normalized manifest goes to the catalog."""
        from gateway.sensors.manifest import validate_manifest
        info = self.info()
        if info.get('firmwareVersion') != self.node.get('firmwareVersion'):
            raise ValueError('Sensor firmware differs from current registration')
        previous_limit = getattr(self.http, 'max_response', None)
        try:
            if previous_limit is not None:
                self.http.max_response = 65536
            raw = self._call('GET', '/drivers', identity=False)
        finally:
            if previous_limit is not None:
                self.http.max_response = previous_limit
        manifest = validate_manifest(raw, self.node['boardType'], info['firmwareVersion'])
        if require_physical and raw.get('demoMode') is not False:
            raise ValueError('Physical driver manifest required')
        live = {d['driverCode']: (d.get('configured'), d.get('health', {}).get('status'))
                for d in raw['drivers']}
        return manifest, live

    def sync_time(self, unix_time=None):
        unix_time = int(time.time()) if unix_time is None else unix_time
        if not _integer(unix_time, 1577836800, 4102444800):
            raise ValueError("Invalid gateway clock")
        return self._call("POST", "/time", {"unixTime": unix_time}, identity=False)

    def fetch(self, limit=10, *, after_sequence=None):
        if not _integer(limit, 1, 10):
            raise ValueError("Batch limit must be 1..10")
        path = f"/data?limit={limit}"
        if after_sequence is not None:
            if not _integer(after_sequence, 0, 4294967295):
                raise ValueError("Invalid sequence cursor")
            path += f"&afterSequence={after_sequence}"
        response = self._call("GET", path)
        if after_sequence is not None and (type(response.get("afterSequence")) is not int
                                           or response["afterSequence"] != after_sequence):
            raise ValueError("Sensor did not confirm the requested cursor")
        records = response.get("records")
        if (not isinstance(records, list) or not _integer(response.get("count"), 0, limit)
                or response["count"] != len(records)):
            raise ValueError("Invalid sensor batch count")
        for record in records:
            _validate_record(record, self.node["deviceCode"])
        if after_sequence is not None:
            last = after_sequence
            for record in records:
                if record["sequence"] <= last:
                    raise ValueError("Sensor batch is outside requested sequence range")
                last = record["sequence"]
        if len({record["recordId"] for record in records}) != len(records):
            raise ValueError("Duplicate identity within sensor batch")
        return records

    def ack(self, ids):
        if not isinstance(ids, list) or not 1 <= len(ids) <= 10 or not all(_text(item, 79) for item in ids):
            raise ValueError("Invalid ACK IDs")
        response = self._call("POST", "/ack", {"recordIds": ids}, identity=False)
        if not _integer(response.get("ackedCount"), 0, len(ids)):
            raise ValueError("Invalid ACK count")
        return response


class Collector:
    def __init__(self, store, registry, http, clock_is_synced=lambda: True, *, wifi=None, rssi_source=None, authorization=None):
        self.store, self.registry, self.http = store, registry, http
        self.clock_is_synced = clock_is_synced
        self.lock = threading.Lock()
        self.wifi = wifi or WifiSettings()
        self.rssi_source = rssi_source
        self.last_link_report = None
        self.authorization = authorization

    def _node(self, code, ip=None):
        node = next((node for node in self.registry.online() if node["deviceCode"] == code), None)
        if node is None or (ip is not None and node["ip"] != ip):
            raise ValueError("Node is offline or changed address")
        return node

    def _acquire(self, deadline, guard=None):
        while True:
            if guard is not None:
                guard()
            remaining = deadline - time.monotonic()
            if remaining <= 0:
                return False
            if self.lock.acquire(timeout=min(0.2, remaining)):
                return True

    def link_ready(self, device_code, deadline=None, guard=None):
        """Probe the registered AP client; never scan, associate or alter routes."""
        started = time.monotonic()
        deadline = min(deadline if deadline is not None else float('inf'),
                       started + self.wifi.data_timeout_seconds)
        if not self._acquire(deadline, guard):
            return False
        successes = 0
        attempts = 0
        rssi = None
        ready = False
        try:
            try:
                node = self._node(device_code)
            except ValueError:
                return False
            client = SensorClient(node, self.http, deadline, lambda: self._node(device_code, node['ip']))
            started = time.monotonic()
            for index in range(self.wifi.test_packet_count):
                due = started + index * self.wifi.stable_seconds / (self.wifi.test_packet_count - 1)
                while True:
                    if guard is not None:
                        guard()
                    now = time.monotonic()
                    if now >= deadline:
                        return False
                    if now >= due:
                        break
                    time.sleep(min(0.2, due - now, deadline - now))
                attempts += 1
                try:
                    client.info()
                except ValueError:
                    return False  # Wrong identity/scope or changed address is never packet loss.
                except OSError:
                    if successes + self.wifi.test_packet_count - attempts < self.wifi.min_packet_success_rate * self.wifi.test_packet_count:
                        return False
                    continue
                successes += 1
                self.store.execute('UPDATE nodes SET last_seen=? WHERE device_code=? AND ip=?',
                                   (time.time(), device_code, node['ip']))
            if guard is not None:
                guard()
            if self.rssi_source is not None:
                try:
                    candidate = self.rssi_source(node)
                    if type(candidate) in (int, float) and math.isfinite(candidate) and -120 <= candidate <= -1:
                        rssi = candidate
                except (OSError, ValueError):
                    pass
            ready = (time.monotonic() < deadline
                     and successes / self.wifi.test_packet_count >= self.wifi.min_packet_success_rate)
            return ready
        finally:
            quality = 'unknown'
            if rssi is not None:
                quality = ('preferred' if rssi >= self.wifi.preferred_rssi_dbm else
                           'target' if rssi >= self.wifi.target_rssi_dbm else
                           'reference' if rssi >= self.wifi.reference_rssi_dbm else 'below_reference')
            self.last_link_report = {'ready': ready, 'attempts': attempts,
                                     'success_rate': successes / attempts if attempts else 0,
                                     'rssi_dbm': rssi, 'rssi_status': quality}
            logging.getLogger(__name__).info('Sensor link %s: %s', device_code, self.last_link_report)
            self.lock.release()

    def collect(self, device_code, mission_id=None, deadline=None, *, offline=None):
        deadline = min(deadline if deadline is not None else float('inf'),
                       time.monotonic() + self.wifi.data_timeout_seconds)
        def check_deadline():
            if deadline is not None and time.monotonic() >= deadline:
                raise TimeoutError('Sensor collection deadline expired')

        check_deadline()
        if not self._acquire(deadline):
            raise TimeoutError('Sensor collection deadline expired while waiting for collector')
        try:
            check_deadline()
            node = self._node(device_code)
            if self.store.query('SELECT 1 FROM installation_sessions WHERE closed=0'):
                raise ValueError('Resolve active installation test before operational collection')
            authority = offline if offline is not None else self.authorization
            if authority is None:
                raise ValueError('COLLECTION_AUTHORITY_NOT_CONFIGURED')
            authority.require_node(node, mission_id)
            check_deadline()
            client = SensorClient(node, self.http, deadline, lambda: self._node(device_code, node['ip']))
            pending = client.info()["pendingRecords"]
            self.store.execute("UPDATE nodes SET last_seen=? WHERE device_code=? AND ip=?", (time.time(), device_code, node["ip"]))
            try:
                if offline is None and self.clock_is_synced():
                    client.sync_time()
            except (OSError, ValueError):
                pass  # Sensor measurements keep their own timeSynced flag when clock update fails.
            total = 0
            collected_ids = set()
            batches = 0
            while pending and (mission_id is not None or batches < 3):
                authority.require_node(node, mission_id)
                check_deadline()
                self._node(device_code, node["ip"])
                records = client.fetch()
                if not records:
                    if mission_id is not None:
                        raise ValueError('Sensor collection incomplete: empty pending batch')
                    break
                if offline is not None or any(record.get('schemaVersion', 1) == 2 for record in records):
                    # Desired/APPLIED configuration is not an entitlement. Recheck the
                    # operational channel/physical sensor binding before committing or ACKing.
                    authority.require_records(node, records, mission_id)
                ids = [record['recordId'] for record in records]
                if mission_id is not None and collected_ids.intersection(ids):
                    raise ValueError('Sensor collection incomplete: repeated pending records')
                self.store.check_space()
                collected = datetime.now(timezone.utc).isoformat().replace("+00:00", "Z")
                frozen = {record['recordId']:offline.freeze(node,record,mission_id) for record in records} if offline is not None else {}
                check_deadline()
                with self.store.transaction() as connection:
                    current = connection.execute("SELECT ip FROM nodes WHERE device_code=?", (device_code,)).fetchone()
                    if current is None or current["ip"] != node["ip"]:
                        raise ValueError("Node changed address")
                    for record in records:
                        if connection.execute("SELECT 1 FROM installation_samples WHERE device_code=? AND record_id=?",
                                              (device_code, record['recordId'])).fetchone():
                            raise ValueError('Installation record cannot enter operational sync')
                        existing = connection.execute("SELECT payload FROM measurements WHERE record_id=? OR (device_code=? AND sequence=?)",
                                                      (record["recordId"], device_code, record["sequence"])).fetchone()
                        if existing:
                            if json.loads(existing["payload"]) != record:
                                raise ValueError("Sensor identity collision")
                            continue
                        connection.execute("""INSERT INTO measurements(record_id,device_code,sequence,payload,collected_at,mission_id)
                            VALUES(?,?,?,?,?,?)""", (record["recordId"], device_code, record["sequence"],
                            json.dumps(record, separators=(",", ":"), sort_keys=True, allow_nan=False),
                            frozen[record['recordId']][0] if offline is not None else collected, mission_id))
                        if offline is not None:
                            connection.execute('INSERT INTO measurement_evidence(record_id,payload) VALUES(?,?)',
                                (record['recordId'],json.dumps(frozen[record['recordId']][1],separators=(',',':'),sort_keys=True,allow_nan=False)))
                self._node(device_code, node["ip"])
                check_deadline()
                client.ack(ids)
                with self.store.transaction() as connection:
                    connection.executemany("UPDATE measurements SET node_acked=1 WHERE record_id=?", [(item,) for item in ids])
                    connection.execute("UPDATE nodes SET last_seen=? WHERE device_code=? AND ip=?", (time.time(), device_code, node["ip"]))
                total += len(records)
                collected_ids.update(ids)
                batches += 1
                pending = max(0, pending - len(records))
            check_deadline()
            return total
        finally:
            self.lock.release()
