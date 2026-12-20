"""First boot on a clean common image. Discovery never grants gateway access."""
import base64
import hashlib
import logging
import os
from pathlib import Path
import re
import secrets
import time
from uuid import UUID

from cryptography.hazmat.primitives import hashes, serialization
from cryptography.hazmat.primitives.asymmetric import ec

from gateway.backend import pairing
from gateway.network.http import HttpError

LOG = logging.getLogger(__name__)
STATE = 'pi-discovery.json'


def identity(cfg):
    path = cfg.data_dir / STATE
    serial = pairing.board_serial()
    origin = cfg.backend_url.rstrip('/')
    if not path.exists() and not path.is_symlink():
        key = ec.generate_private_key(ec.SECP256R1())
        der = key.private_bytes(serialization.Encoding.DER, serialization.PrivateFormat.PKCS8,
                                serialization.NoEncryption())
        pairing._save(path, dict(schemaVersion=1, boardSerial=serial, origin=origin,
                                 privateKey=base64.b64encode(der).decode(), proof=secrets.token_hex(32)),
                      discovery=True)
    data = pairing._read(path, private=True, discovery=True)
    if data.get('boardSerial') != serial or data.get('origin') != origin:
        raise ValueError('Discovery identity belongs to another board or backend')
    try:
        key = serialization.load_der_private_key(base64.b64decode(data['privateKey'], validate=True), None)
        if (not isinstance(key, ec.EllipticCurvePrivateKey) or not isinstance(key.curve, ec.SECP256R1)
                or not re.fullmatch('[0-9a-f]{64}', data['proof'])):
            raise ValueError
    except (TypeError, ValueError, KeyError):
        raise ValueError('Invalid local discovery identity') from None
    return key, data['proof']


def activity_led(root=Path('/sys/class/leds')):
    for name in ('ACT', 'led0'):
        led = root / name
        if all(os.access(led / f, os.R_OK | os.W_OK) for f in ('brightness', 'trigger')):
            return led
    return None


def blink(led, pattern):
    trigger = led / 'trigger'
    brightness = led / 'brightness'
    original = re.search(r'\[([\w:-]+)\]', trigger.read_text())
    if not original:
        raise OSError('Unknown ACT trigger')
    value = brightness.read_text().strip()
    try:
        trigger.write_text('none')
        brightness.write_text('0')
        time.sleep(1.5)
        for group in pattern:
            for _ in range(int(group)):
                brightness.write_text('1')
                time.sleep(.25)
                brightness.write_text('0')
                time.sleep(.25)
            time.sleep(1)
    finally:
        if original[1] == 'none':
            brightness.write_text(value)
        trigger.write_text(original[1])


def announce(http, origin, key, proof, serial, model, can_blink, shown):
    def post(step, body):
        reply = http.request('POST', origin + '/api/device/pi-discovery/' + step, body=body)
        if not isinstance(reply, dict) or reply.get('success') is not True or not isinstance(reply.get('data'), dict):
            raise ValueError('Invalid discovery response')
        return reply['data']

    spki = key.public_key().public_bytes(serialization.Encoding.DER, serialization.PublicFormat.SubjectPublicKeyInfo)
    public = base64.b64encode(spki).decode()
    nonce = post('challenge', dict(publicKey=public)).get('challenge')
    if not isinstance(nonce, str) or not re.fullmatch('[0-9A-F]{64}', nonce):
        raise ValueError('Invalid discovery challenge')
    digest = hashlib.sha256(proof.encode('ascii')).hexdigest().upper()
    message = '\n'.join(('SmartFarm-Pi-v1', nonce, serial, model, digest, '1' if can_blink else '0', shown or ''))
    signature = key.sign(message.encode('ascii'), ec.ECDSA(hashes.SHA256()))
    return post('announce', dict(publicKey=public, challenge=nonce, boardSerial=serial, model=model,
                                 proofHash=digest, canBlink=can_blink, shown=shown,
                                 signature=base64.b64encode(signature).decode()))


def board_model():
    return Path('/proc/device-tree/model').read_bytes().rstrip(b'\0\n').decode('ascii')


def wait_for_discovery(cfg, http):
    origin = cfg.backend_url.rstrip('/')
    if cfg.api_key or cfg.gateway_id is not None or not origin.startswith('https://'):
        raise ValueError('Discovery requires an unassigned gateway and HTTPS')
    key, proof = identity(cfg)
    serial, model = pairing.board_serial(), board_model()
    if not re.fullmatch(r'Raspberry Pi [A-Za-z0-9 .()+_-]{1,83}', model):
        raise ValueError('Unsupported Raspberry Pi model')
    shown, led_failed = None, False
    LOG.info('Waiting for SmartFarm discovery approval')
    while True:
        # The udev rule may finish after the service starts.
        led = None if led_failed else activity_led()
        try:
            data = announce(http, origin, key, proof, serial, model, led is not None, shown)
            status = data.get('status')
            if status == 'APPROVED':
                # Reuse the existing durable delivery and ACK protocol. No key in discovery.
                state = dict(schemaVersion=1, pairingId=data.get('pairingId'), gatewayId=data.get('gatewayId'),
                             gatewayCode=data.get('gatewayCode'), origin=origin, boardSerial=serial,
                             proof=proof, paired=False, claimed=True, discovered=True)
                pairing._save(cfg.data_dir / pairing.STATE, state)
                return
            if status == 'IDENTIFY' and led:
                pattern, token = data.get('pattern'), data.get('verificationId')
                if (not isinstance(pattern, str) or not re.fullmatch('[1-4]{4}', pattern)
                        or not isinstance(token, str) or str(UUID(token)) != token):
                    raise ValueError('Invalid identification request')
                try:
                    blink(led, pattern)
                    shown = token
                except OSError:
                    led_failed = True
                    shown = None
                    LOG.warning('ACT unavailable. Use SD pairing instead.')
                continue
            if status != 'WAITING':
                raise ValueError('Unexpected discovery status')
            shown = None
        except HttpError as exc:
            LOG.warning('Discovery unavailable (HTTP %s)', exc.status)
            if exc.status == 429:
                time.sleep(60)
        except OSError:
            LOG.warning('Discovery pending: check network, certificate and storage')
        time.sleep(10 + secrets.randbelow(5))
