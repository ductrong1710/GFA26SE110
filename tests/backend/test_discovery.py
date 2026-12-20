import base64
import hashlib
import json
import os
from pathlib import Path
import secrets
from uuid import uuid4

import pytest
from cryptography.hazmat.primitives import hashes, serialization
from cryptography.hazmat.primitives.asymmetric import ec

from gateway.backend import discovery, pairing
from gateway.core.config import Settings
from gateway.network.http import HttpError


@pytest.fixture
def clean(tmp_path, monkeypatch):
    sample = Path(__file__).parents[2] / 'config/gateway.pairing.example.json'
    config = tmp_path / 'gateway.json'
    config.write_text(json.dumps(dict(json.loads(sample.read_bytes()), data_dir=str(tmp_path),
                                      pairing_file=str(tmp_path / 'smartfarm-pairing.json'))))
    monkeypatch.setattr('gateway.core.config._environment', lambda _: {})
    monkeypatch.setattr(pairing, 'board_serial', lambda: '0000000012345678')
    monkeypatch.setattr(discovery, 'board_model', lambda: 'Raspberry Pi 4 Model B Rev 1.5')
    monkeypatch.setattr(discovery, 'activity_led', lambda: tmp_path)
    monkeypatch.setattr(discovery.time, 'sleep', lambda _: None)
    return config


def test_signed_discovery_restart_blink_and_durable_delivery(clean, monkeypatch):
    with pytest.raises(ValueError, match='approval'):
        Settings.load(clean)
    cfg = Settings.load(clean, preparing=True)
    assert cfg.gateway_id is cfg.gateway_code is None and not cfg.api_key
    _, proof = discovery.identity(cfg)
    state = cfg.data_dir / discovery.STATE
    before = state.read_bytes()
    if os.name != 'nt':
        assert state.stat().st_mode & 0o077 == 0
    flashes = []
    monkeypatch.setattr(discovery, 'blink', lambda led, pattern: flashes.append(pattern))
    verification, session = str(uuid4()), str(uuid4())
    issued = secrets.token_urlsafe(32)
    reported = []

    class Transport:
        def request(self, method, url, body):
            assert method == 'POST'
            assert url.startswith(cfg.backend_url + '/api/device/')
            if url.endswith('/challenge'):
                self.nonce = secrets.token_hex(32).upper()
                assert list(body) == ['publicKey']
                self.public = body['publicKey']
                return dict(success=True, data=dict(challenge=self.nonce))
            if url.endswith('/announce'):
                assert proof not in json.dumps(body)
                assert body['publicKey'] == self.public and body['canBlink']
                assert body['challenge'] == self.nonce
                digest = hashlib.sha256(proof.encode()).hexdigest().upper()
                assert digest == body['proofHash']
                msg = '\n'.join(('SmartFarm-Pi-v1', self.nonce, pairing.board_serial(), discovery.board_model(),
                                 digest, '1', body['shown'] or ''))
                public = serialization.load_der_public_key(base64.b64decode(self.public))
                public.verify(base64.b64decode(body['signature']), msg.encode(), ec.ECDSA(hashes.SHA256()))
                reported.append(body['shown'])
                if len(reported) == 1:
                    raise OSError('lost response')
                if len(reported) == 2:
                    return dict(success=True, data=dict(status='IDENTIFY', verificationId=verification, pattern='1324'))
                assert len(reported) == 3 and flashes == ['1324'] and body['shown'] == verification
                return dict(success=True, data=dict(status='APPROVED', pairingId=session,
                                                    gatewayId=10, gatewayCode='PI10'))
            assert url.endswith('/pi-pairings/' + session + '/poll')
            assert body['proof'] == proof and 'ticket' not in body
            data = dict(gatewayId=10, gatewayCode='PI10')
            if 'receivedKey' not in body:
                return dict(success=True, data=dict(data, status='DELIVER', apiKey=issued))
            assert body['receivedKey'] == issued
            assert json.loads((cfg.data_dir / pairing.STATE).read_bytes())['apiKey'] == issued
            return dict(success=True, data=dict(data, status='PAIRED'))

    discovery.wait_for_discovery(cfg, Transport())
    assert state.read_bytes() == before
    approved = Settings.load(clean, preparing=True)
    assert approved.gateway_id == 10 and not approved.api_key
    pairing.wait_for_pairing(approved, clean, Transport())
    assert Settings.load(clean).api_key == issued
    with pytest.raises(ValueError):
        discovery.wait_for_discovery(Settings.load(clean), Transport())


def test_copy_of_used_card_or_changed_origin_does_not_reuse_keys(clean, monkeypatch):
    cfg = Settings.load(clean, preparing=True)
    discovery.identity(cfg)
    state = cfg.data_dir / discovery.STATE
    before = state.read_bytes()
    with monkeypatch.context() as patch:
        patch.setattr(pairing, 'board_serial', lambda: '0000000000000001')
        with pytest.raises(ValueError, match='another board'):
            discovery.identity(cfg)
    clean.write_text(json.dumps(dict(json.loads(clean.read_bytes()), backend_url='https://other.example')))
    with pytest.raises(ValueError, match='another board'):
        discovery.identity(Settings.load(clean, preparing=True))
    assert state.read_bytes() == before


@pytest.mark.parametrize('filename', ['gateway.db', 'managed-setup.json', 'pi-pairing-state.json',
                                      'smartfarm-pairing.json', 'pi-discovery.json'])
def test_never_reset_old_data_or_ignore_malformed_files(clean, filename):
    path = clean.parent / filename
    path.write_bytes(b'old state')
    with pytest.raises(ValueError):
        discovery.identity(Settings.load(clean, preparing=True))
    assert path.read_bytes() == b'old state'


def test_cancel_before_delivery_returns_to_discovery(clean):
    cfg = Settings.load(clean, preparing=True)
    _, proof = discovery.identity(cfg)
    pairing._save(cfg.data_dir / pairing.STATE, dict(schemaVersion=1, pairingId=str(uuid4()), gatewayId=11,
                  gatewayCode='PI11', boardSerial=pairing.board_serial(), proof=proof, origin=cfg.backend_url,
                  paired=False, claimed=True, discovered=True))

    class Denied:
        def request(self, method, url, body):
            raise HttpError(403)

    with pytest.raises(RuntimeError, match='declined'):
        pairing.wait_for_pairing(Settings.load(clean, preparing=True), clean, Denied())
    assert Settings.load(clean, preparing=True).gateway_id is None
    assert discovery.identity(cfg)[1] == proof


def test_activity_led_only_and_trigger_restored_after_failure(tmp_path, monkeypatch):
    for name in ('PWR', 'ACT'):
        led = tmp_path / name
        led.mkdir()
        (led / 'trigger').write_text('none [mmc0] timer')
        (led / 'brightness').write_text('0')
        if name == 'PWR':
            assert discovery.activity_led(tmp_path) is None
    assert discovery.activity_led(tmp_path) == led
    monkeypatch.setattr(discovery.time, 'sleep', lambda _: (_ for _ in ()).throw(OSError()))
    with pytest.raises(OSError):
        discovery.blink(led, '1234')
    assert (led / 'trigger').read_text() == 'mmc0'
    assert (tmp_path / 'PWR/trigger').read_text() == 'none [mmc0] timer'


def test_clean_images_generate_distinct_stable_identities(clean, monkeypatch):
    first = Settings.load(clean, preparing=True)
    first_key, first_proof = discovery.identity(first)
    assert discovery.identity(first)[0].public_key() == first_key.public_key()
    monkeypatch.setattr(pairing, 'board_serial', lambda: '0000000012345680')
    other = clean.parent / 'another-card'
    other.mkdir()
    clean.write_text(json.dumps(dict(json.loads(clean.read_bytes()), data_dir=str(other))))
    second_key, second_proof = discovery.identity(Settings.load(clean, preparing=True))
    assert first_key.public_key() != second_key.public_key()
    assert first_proof != second_proof


@pytest.mark.parametrize('change', [dict(gateway_id=1), dict(gateway_code='GW1'), dict(uav_id=10),
                                    dict(auto_discovery_enabled=False), dict(auto_discovery_enabled='true')])
def test_no_auto_discovery_for_existing_or_non_opted_in_profiles(clean, change):
    clean.write_text(json.dumps(dict(json.loads(clean.read_bytes()), **change)))
    with pytest.raises(ValueError):
        Settings.load(clean, preparing=True)
    assert not (clean.parent / discovery.STATE).exists()


def test_service_waits_for_ack_before_runtime_and_handles_late_led_permissions(clean, monkeypatch):
    from gateway import main
    issued = secrets.token_urlsafe(32)
    session, verification = str(uuid4()), str(uuid4())
    events = []
    monkeypatch.setattr(discovery, 'activity_led', lambda: clean.parent if events else None)
    monkeypatch.setattr(discovery, 'blink', lambda *_: events.append('blink'))

    class Transport:
        def request(self, method, url, body):
            target = dict(gatewayId=10, gatewayCode='PI10')
            if url.endswith('/challenge'):
                data = dict(challenge=secrets.token_hex(32).upper())
            elif url.endswith('/announce'):
                if not events:
                    assert not body['canBlink']
                    events.append('waiting')
                    data = dict(status='WAITING')
                elif not body['shown']:
                    assert body['canBlink']
                    data = dict(status='IDENTIFY', verificationId=verification, pattern='1324')
                else:
                    assert body['shown'] == verification
                    data = dict(target, status='APPROVED', pairingId=session)
            else:
                assert url.endswith('/pi-pairings/' + session + '/poll')
                if not body.get('receivedKey'):
                    events.append('deliver')
                    data = dict(target, status='DELIVER', apiKey=issued)
                else:
                    assert body['receivedKey'] == issued
                    events.append('ack')
                    data = dict(target, status='PAIRED')
            return dict(success=True, data=data)

    def runtime(cfg, service):
        assert service and cfg.api_key == issued and cfg.gateway_id == 10 and cfg.gateway_code == 'PI10'
        events.append('runtime')
        raise StopIteration

    monkeypatch.setattr(main.RoutedHttp, 'for_wan', lambda cfg: Transport())
    monkeypatch.setattr(main, 'Runtime', runtime)
    with pytest.raises(StopIteration):
        main.main(['--config', str(clean), 'service'])
    assert events == ['waiting', 'blink', 'deliver', 'ack', 'runtime']
    with pytest.raises(StopIteration):
        main.main(['--config', str(clean), 'service'])
    assert events == ['waiting', 'blink', 'deliver', 'ack', 'runtime', 'runtime']
