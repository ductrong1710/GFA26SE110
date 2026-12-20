import json
from pathlib import Path
import secrets
from uuid import uuid4

import pytest

from gateway.backend import pairing
from gateway.core.config import Settings
from gateway.network.http import HttpError


@pytest.fixture
def rig(tmp_path, monkeypatch):
    monkeypatch.setattr('gateway.core.config.__file__', str(tmp_path / 'gateway/core/config.py'))
    monkeypatch.setattr('gateway.core.config._environment', lambda _: {})
    monkeypatch.setattr(pairing, 'board_serial', lambda: '0000000022334455')
    invitation = tmp_path / 'smartfarm-pairing.json'
    config = tmp_path / 'gateway.json'
    ticket = dict(schemaVersion=1, pairingId=str(uuid4()), gatewayId=23, gatewayCode='PI23',
                  ticket=secrets.token_hex(32).upper())
    invitation.write_text(json.dumps(ticket))
    sample = Path(__file__).parents[2] / 'config/gateway.pairing.example.json'
    config.write_text(json.dumps(dict(json.loads(sample.read_bytes()), data_dir=str(tmp_path),
                                      pairing_file=str(invitation))))
    return config, invitation, tmp_path / pairing.STATE


def test_pairing_persists_proof_and_key_before_ack_and_recovers_lost_responses(rig):
    config, invitation, state = rig
    with pytest.raises(ValueError, match='approval'):
        Settings.load(config)
    cfg = Settings.load(config, preparing=True)
    assert not cfg.api_key and cfg.gateway_id == 23 and cfg.gateway_code == 'PI23'
    ticket = json.loads(invitation.read_bytes())
    key = secrets.token_urlsafe(32)
    calls = []

    class Transport:
        def request(self, method, url, body):
            assert method == 'POST'
            assert url == cfg.backend_url + '/api/device/pi-pairings/' + ticket['pairingId'] + '/poll'
            assert body['boardSerial'] == pairing.board_serial()
            assert body['proof'] == json.loads(state.read_bytes())['proof']
            assert ticket['ticket'] not in state.read_text()
            if calls:
                assert body['proof'] == calls[0]['proof']
            calls.append(body)
            if len(calls) in (1, 3, 5):
                raise OSError('Lost response')
            data = dict(gatewayId=23, gatewayCode='PI23')
            if len(calls) == 2:
                assert body['ticket'] == ticket['ticket']
                return dict(success=True, data=dict(data, status='PENDING'))
            if len(calls) == 4:
                assert 'receivedKey' not in body
                return dict(success=True, data=dict(data, status='DELIVER', apiKey=key))
            assert body['receivedKey'] == json.loads(state.read_bytes())['apiKey'] == key
            return dict(success=True, data=dict(data, status='PAIRED'))

    for step in range(6):
        cfg = Settings.load(config, preparing=True)
        assert not cfg.api_key
        if step % 2 == 0:
            with pytest.raises(OSError):
                pairing.exchange(cfg, invitation, Transport())
        else:
            assert pairing.exchange(cfg, invitation, Transport()) is (step == 5)
        if step == 1:
            invitation.unlink()
    assert 'proof' not in json.loads(state.read_bytes())
    assert Settings.load(config).api_key == key
    assert key not in repr(Settings.load(config))
    invitation.write_text('invalid stale boot file')
    assert Settings.load(config).api_key == key


@pytest.mark.parametrize('change', [{'gatewayId': 1}, {'gatewayCode': 'OTHER'}, {'status': 'PAIRED'},
                                    {'status': 'DELIVER', 'apiKey': 'short'}])
def test_wrong_scope_or_invalid_delivery_cannot_start_runtime(rig, change):
    config, invitation, state = rig

    class Wrong:
        def request(self, method, url, body):
            return dict(success=True, data=dict(dict(status='PENDING', gatewayCode='PI23', gatewayId=23), **change))

    with pytest.raises(ValueError):
        pairing.exchange(Settings.load(config, preparing=True), invitation, Wrong())
    assert 'apiKey' not in json.loads(state.read_bytes())
    with pytest.raises(ValueError):
        Settings.load(config)


def test_rejects_existing_database_or_wrong_origin_and_preserves_manual_key(rig, monkeypatch):
    config, invitation, state = rig
    db = state.parent / 'gateway.db'
    db.write_bytes(b'old gateway')
    with pytest.raises(ValueError, match='original credentials'):
        Settings.load(config, preparing=True)
    assert db.read_bytes() == b'old gateway'
    cfg = dict(json.loads(config.read_bytes()), gateway_id=34, gateway_code='PI34')
    config.write_text(json.dumps(cfg))
    manual = secrets.token_urlsafe(32)
    monkeypatch.setattr('gateway.core.config._environment', lambda _: {'GATEWAY_API_KEY': manual})
    assert Settings.load(config, preparing=True).api_key == manual
    assert not state.exists()


def test_rejects_expired_invitation_and_never_sends_proof_to_changed_origin(rig, monkeypatch):
    config, invitation, state = rig

    class Expired:
        def request(self, method, url, body):
            raise HttpError(403)

    with pytest.raises(RuntimeError, match='expired'):
        pairing.wait_for_pairing(Settings.load(config, preparing=True), config, Expired())
    before = state.read_bytes()
    config.write_text(json.dumps(dict(json.loads(config.read_bytes()), backend_url='https://different.example')))
    with pytest.raises(ValueError, match='origin'):
        Settings.load(config, preparing=True)
    assert before == state.read_bytes()

def test_cancel_after_delivery_allows_a_fresh_ticket_for_same_gateway_only(rig):
    config, invitation, state = rig
    cfg = Settings.load(config, preparing=True)
    old = json.loads(invitation.read_bytes())
    candidate = secrets.token_urlsafe(32)

    class Transport:
        def request(self, method, url, body):
            if old['pairingId'] in url:
                if 'receivedKey' in body:
                    raise HttpError(403)
                return dict(success=True, data=dict(status='DELIVER', apiKey=candidate, gatewayId=23, gatewayCode='PI23'))
            assert 'receivedKey' not in body
            return dict(success=True, data=dict(status='PENDING', gatewayId=23, gatewayCode='PI23'))

    assert not pairing.exchange(cfg, invitation, Transport())
    fresh = dict(old, pairingId=str(uuid4()), ticket=secrets.token_hex(32).upper())
    invitation.write_text(json.dumps(fresh))
    with pytest.raises(HttpError):
        pairing.exchange(cfg, invitation, Transport())
    assert json.loads(state.read_bytes())['pairingId'] == old['pairingId']
    assert not pairing.exchange(cfg, invitation, Transport())
    assert json.loads(state.read_bytes())['pairingId'] == fresh['pairingId']
    assert candidate not in state.read_text()
