"""First enrollment and approved cross-Pi transfers. No registration or collection authority is issued here."""
import hashlib
import hmac
import json
import logging
import re
import socket
import time

from cryptography.hazmat.primitives import hashes
from cryptography.hazmat.primitives.asymmetric.x25519 import X25519PrivateKey, X25519PublicKey
from cryptography.hazmat.primitives.ciphers.aead import AESGCM
from cryptography.hazmat.primitives.kdf.hkdf import HKDF

from gateway.backend.bootstrap import setup_payload
from gateway.backend.managed_setup import ManagedSetup
from gateway.network.routing import RoutedHttp
from gateway.storage.private_json import write_private_json


class Exchange:
    def __init__(self, session, chip):
        self.context = bytes.fromhex(session + chip)
        self.private = X25519PrivateKey.generate()
        self.public = self.private.public_key().public_bytes_raw()
        # Commit before receiving the board key so neither peer can choose its key after
        # seeing the other's public key to match a different LED sequence.
        self.commit = hashlib.sha256(self.public).hexdigest()
        self.used = False

    def reveal(self, board):
        if not self.private or not re.fullmatch('[0-9a-f]{64}', board):
            raise ValueError('PAIRING')
        peer = bytes.fromhex(board)
        shared = self.private.exchange(X25519PublicKey.from_public_bytes(peer))
        self.private = None
        self.salt = hashlib.sha256(self.context + self.public + peer).digest()
        self.keys = HKDF(hashes.SHA256(), 100, self.salt, b'SmartFarm-Link-v1').derive(shared)
        number = int.from_bytes(self.keys[96:], 'big')
        return ''.join(str(1 + (number // 5**i) % 5) for i in range(7))

    def confirmed(self, proof):
        return not self.used and hmac.compare_digest(self.keys[32:64].hex(), proof)

    def seal(self, payload, proof):
        if not self.confirmed(proof):
            raise ValueError('PAIRING')
        self.used = True  # exactly one encryption per ephemeral key
        raw = json.dumps(payload, separators=(',', ':')).encode()
        return AESGCM(self.keys[:32]).encrypt(bytes(12), raw, self.salt).hex()

    def saved(self, receipt):
        return self.used and hmac.compare_digest(self.keys[64:96].hex(), receipt)


class Radio:
    """The restricted systemd helper owns only the temporary interface."""
    def __init__(self):
        self.conn = socket.socket(socket.AF_UNIX)
        self.conn.settimeout(15)
        try:
            self.conn.connect('/run/smartfarm-radio.sock')
        except OSError:
            self.conn.close()
            raise

    def command(self, action):
        self.conn.sendall(action.encode() + b'\n')
        data = bytearray()
        while len(data) < 256:
            part = self.conn.recv(256)
            if not part:
                break
            data.extend(part)
            if data.endswith(b'\n'):
                return data.decode('ascii').strip()
        raise OSError('radio unavailable')


class Worker:
    def __init__(self, setup, busy):
        self.busy = busy
        self.setup = setup
        self.backend = setup.backend
        self.http = RoutedHttp('sfesp0', '192.168.8.2', timeout=4, max_response=512)

    def marker(self, target):
        # Managed identities are unique in this gateway data directory. Keep a fence
        # even when the board rebooted before sending its receipt.
        node = target['sensorNodeId']
        if type(node) is not int or node <= 0:
            raise ValueError('SCOPE')
        return self.setup.settings.data_dir / f'wireless-{node}.json'

    def payload(self, target):
        if self.busy():
            raise ValueError('BUSY')
        code = target['sensorNodeCode']
        node = self.setup.nodes.get(code)
        if (target['gatewayId'] != self.backend.gateway_id or target.get('previousEnrollment') or
                not node or code in self.setup.manual or node['boardType'] != 'ESP8266' or
                not ManagedSetup._matches(node, target)):
            raise ValueError('SCOPE')
        if not self.setup.current_target(target):
            raise ValueError('SCOPE')
        if self.marker(target).exists():
            raise ValueError('UNKNOWN_SAVE')
        if self.setup.registry.store.query('SELECT 1 FROM nodes WHERE device_code=?', (code,)):
            raise ValueError('REGISTERED')
        return setup_payload(self.setup.settings, node, target, self.setup.env)

    def send(self, action, **data):
        return self.backend.request('POST', self.backend.root + '/wireless-setup', dict(action=action, **data))

    def board(self, step, **data):
        result = self.http.request('POST', 'http://192.168.8.1/link/' + step, body=data)
        if not isinstance(result, dict):
            raise ValueError('PAIRING')
        return result

    def run(self, stop):
        while not stop.is_set():
            try:
                view = self.send('poll')
                if view['status'] != 'IDLE':
                    self.exchange(view, stop)
            except Exception as exc:
                logging.warning('Wireless enrollment unavailable (%s)', type(exc).__name__)
            stop.wait(10)

    def exchange(self, view, stop):
        sid = view['sessionId']
        target = view['target']
        radio = None
        chip = view.get('chip')
        error = 'RADIO'
        try:
            if view['status'] != 'SCANNING':
                raise ValueError('EXPIRED')  # No resumption with lost ephemeral keys.
            self.payload(target)
            radio = Radio()
            result = radio.command('SCAN')
            if result == 'EMPTY':
                raise ValueError('NO_BOARD')
            if not re.fullmatch('[A-F0-9]{6}(,[A-F0-9]{6}){0,15}', result):
                raise ValueError('RADIO')
            self.send('found', sessionId=sid, candidates=result.split(','))
            deadline = time.monotonic() + 235
            link = None
            while not stop.wait(2) and time.monotonic() < deadline:
                view = self.send('poll')
                if view.get('sessionId') != sid or view.get('target') != target:
                    return
                if self.busy():
                    raise ValueError('BUSY')
                state = view['status']
                if state == 'FOUND':
                    continue
                if state == 'CONNECTING' and link is None:
                    chip = view['chip']
                    if chip not in result.split(',') or radio.command(chip) != 'READY':
                        raise ValueError('RADIO')
                    error = 'PAIRING'
                    link = Exchange(sid, chip)
                    peer = self.board('begin', session=sid, commit=link.commit)
                    pattern = link.reveal(peer['public'])
                    self.board('reveal', public=link.public.hex())
                    self.send('compare', sessionId=sid, chip=chip, pattern=pattern)
                elif state == 'BUTTON' and link is not None:
                    response = self.board('button')
                    proof = response.get('proof')
                    if not proof:
                        continue
                    if not link.confirmed(proof):
                        raise ValueError('PAIRING')
                    evidence = {}
                    if target.get('requiresWirelessTransfer'):
                        error = 'TRANSFER'
                        if not re.fullmatch('[a-f0-9]{64}', response.get('boardProof') or ''):
                            raise ValueError(error)
                        evidence = dict(boardProof=response['boardProof'], linkSalt=link.salt.hex())
                    elif 'boardProof' in response:
                        raise ValueError('TRANSFER')
                    grant = self.send('authorize', sessionId=sid, chip=chip, **evidence)
                    if (grant['status'] != 'DELIVER' or grant['sessionId'] != sid or
                            grant['chip'] != chip or grant['target'] != target or stop.is_set()):
                        raise ValueError('SCOPE')
                    # Re-check registration and fresh managed credentials at the point of use.
                    payload = self.payload(target)
                    if evidence:
                        permit = grant.get('transferPermit')
                        if not re.fullmatch('[a-f0-9]{64}', permit or ''):
                            raise ValueError('TRANSFER')
                        payload['transferPermit'] = permit
                    elif grant.get('transferPermit') is not None:
                        raise ValueError('SCOPE')
                    sealed = link.seal(payload, proof)
                    marker = self.marker(target)
                    error = 'UNKNOWN_SAVE'
                    write_private_json(marker, dict(sessionId=sid, chip=chip),
                                       lambda p: json.loads(p.read_text(encoding='utf-8')), error)
                    if not link.saved(self.board('save', sealed=sealed)['receipt']):
                        raise ValueError(error)
                    self.send('saved', sessionId=sid, chip=chip)
                    return
            raise ValueError('EXPIRED')
        except Exception as exc:
            if str(exc) in ('REGISTERED', 'SCOPE', 'TRANSFER', 'EXPIRED', 'NO_BOARD', 'UNKNOWN_SAVE', 'BUSY'):
                error = str(exc)
            self.send('fail', sessionId=sid, chip=chip, error=error)
        finally:
            if radio:
                radio.conn.close()
