import hashlib
from types import SimpleNamespace
import json
import pytest
from cryptography.hazmat.primitives import hashes
from cryptography.hazmat.primitives.asymmetric.x25519 import X25519PrivateKey, X25519PublicKey
from cryptography.hazmat.primitives.ciphers.aead import AESGCM
from cryptography.hazmat.primitives.kdf.hkdf import HKDF
from gateway.backend.wireless import Exchange, Worker

SID = 'AB' * 16
CHIP = 'ABCDEF'


def test_exchange_requires_board_proof_and_authenticates_receipt():
    board = X25519PrivateKey.generate()
    client = Exchange(SID, CHIP)
    assert client.commit == hashlib.sha256(client.public).hexdigest()
    public = board.public_key().public_bytes_raw()
    display = client.reveal(public.hex())
    salt = hashlib.sha256(bytes.fromhex(SID + CHIP) + client.public + public).digest()
    shared = board.exchange(X25519PublicKey.from_public_bytes(client.public))
    keys = HKDF(hashes.SHA256(), 100, salt, b'SmartFarm-Link-v1').derive(shared)
    assert display == ''.join(str(1 + (int.from_bytes(keys[96:], 'big') // 5**i) % 5) for i in range(7))
    with pytest.raises(ValueError):
        client.seal({'value': 1}, '00' * 32)
    payload = client.seal({'value': 1}, keys[32:64].hex())
    assert json.loads(AESGCM(keys[:32]).decrypt(bytes(12), bytes.fromhex(payload), salt)) == {'value': 1}
    assert not client.saved(keys[32:64].hex())
    assert client.saved(keys[64:96].hex())
    with pytest.raises(ValueError):
        client.seal({'value': 2}, keys[32:64].hex())


def test_invalid_board_key():
    with pytest.raises(ValueError):
        Exchange(SID, CHIP).reveal('00' * 32)


@pytest.fixture
def enrollment(tmp_path):
    target = dict(gatewayId=1, jobId=2, serialId=3, sensorNodeId=4, sensorNodeCode='node',
                  sensorGatewayId=5, farmId=6, zoneId=7)
    node = dict(deviceCode='node', sensorNodeId=4, sourceGatewayId=5, farmId=6, zoneId=7,
                token='a'*64, provisioningSecret='b'*64, boardType='ESP8266')
    seen = []
    setup = SimpleNamespace(backend=SimpleNamespace(gateway_id=1), nodes={'node': node}, manual={}, current_target=lambda _: True,
        registry=SimpleNamespace(store=SimpleNamespace(query=lambda *args: seen)),
        settings=SimpleNamespace(data_dir=tmp_path, sensor_ip='192.168.4.1'), env=dict(ESP_SETUP_GATEWAY_SSID='test',
        ESP_SETUP_GATEWAY_PASSWORD='test-password'))
    return Worker(setup, lambda: False), target, seen


def test_scope_and_replay_guards(enrollment):
    worker, target, seen = enrollment
    with pytest.raises(ValueError, match='BUSY'):
        Worker(worker.setup, lambda: True).payload(target)
    assert worker.payload(target)['nodeId'] == 4
    for changed in [dict(zoneId=1), dict(farmId=1), dict(sensorNodeId=2), dict(gatewayId=2),
                    dict(sensorGatewayId=3), dict(previousEnrollment={'farmId': 4})]:
        with pytest.raises(ValueError):
            worker.payload(target | changed)
    seen.append(1)
    with pytest.raises(ValueError):
        worker.payload(target)


@pytest.mark.parametrize('scenario', ['ok', 'lost', 'wrong-target', 'revoked', 'cancelled', 'transfer', 'blank', 'no-permit', 'configured'])
def test_worker_requires_final_online_permission_and_fences_delivery(enrollment, monkeypatch, scenario):
    worker, target, seen = enrollment
    closed = []
    radio = SimpleNamespace(conn=SimpleNamespace(close=lambda: closed.append(True)),
                            command=lambda cmd: CHIP if cmd == 'SCAN' else 'READY')
    monkeypatch.setattr('gateway.backend.wireless.Radio', lambda: radio)
    transfer = scenario in ('transfer', 'blank', 'no-permit')
    if transfer:
        target['requiresWirelessTransfer'] = True
    initial = dict(status='SCANNING', sessionId=SID, target=target)
    polls = iter(['CONNECTING', 'BUTTON'])
    actions = []
    delivered = []
    private = X25519PrivateKey.generate()
    public = private.public_key().public_bytes_raw()
    keys = {}
    stop = SimpleNamespace(wait=lambda _: False, is_set=lambda: False)

    def backend(action, **data):
        actions.append(action)
        if action == 'poll':
            if scenario == 'cancelled':
                return {'status': 'IDLE'}
            return dict(initial, chip=CHIP, status=next(polls))
        if action == 'authorize':
            if scenario == 'revoked':
                worker.setup.current_target = lambda _: False
            if transfer:
                assert data['linkSalt'] == keys['salt'].hex() and data['boardProof'] == 'e'*64
            return dict(initial, status='DELIVER', chip=CHIP,
                        transferPermit='a'*64 if scenario == 'transfer' else None,
                        target=target | {'farmId': 8} if scenario == 'wrong-target' else target)
        if action == 'fail' and scenario == 'lost':
            assert data['error'] == 'UNKNOWN_SAVE'

    def board(step, **data):
        if step == 'begin':
            return {'public': public.hex()}
        if step == 'reveal':
            peer = bytes.fromhex(data['public'])
            salt = hashlib.sha256(bytes.fromhex(SID + CHIP) + peer + public).digest()
            shared = private.exchange(X25519PublicKey.from_public_bytes(peer))
            keys.update(data=HKDF(hashes.SHA256(), 100, salt, b'SmartFarm-Link-v1').derive(shared), salt=salt)
            return {}
        key = keys['data']
        if step == 'button':
            extra = {'boardProof': 'e'*64} if scenario in ('transfer', 'no-permit', 'configured') else {}
            return {'proof': key[32:64].hex(), **extra}
        assert step == 'save' and actions[-1] == 'authorize'
        assert worker.marker(target).exists()
        delivered.append(json.loads(AESGCM(key[:32]).decrypt(bytes(12), bytes.fromhex(data['sealed']), keys['salt'])))
        if scenario == 'lost':
            raise TimeoutError()
        return {'receipt': key[64:96].hex()}

    worker.send, worker.board = backend, board
    worker.exchange(initial, stop)
    assert closed and not seen
    if scenario in ('ok', 'lost', 'transfer'):
        assert actions[-1] == ('fail' if scenario == 'lost' else 'saved')
        if transfer:
            assert delivered[0]['transferPermit'] == 'a'*64
        assert len(delivered) == 1 and delivered[0]['deviceCode'] == 'node'
        with pytest.raises(ValueError, match='UNKNOWN_SAVE'):
            Worker(worker.setup, worker.busy).payload(target)
    else:
        assert not delivered and not worker.marker(target).exists() and 'saved' not in actions


def test_radio_filters_channel_and_duplicate_ids(monkeypatch):
    from pathlib import Path
    import runpy
    radio = runpy.run_path(str(Path(__file__).resolve().parents[2] / 'scripts' / 'esp-radio.py'))
    entry = 'BSS 00:11:22:33:44:55(on sfesp0)\n\tfreq: 2437\n\tSSID: SmartFarm-Link-ABCDEF\n'
    assert radio['scan'](entry) == {CHIP: '00:11:22:33:44:55'}
    assert not radio['scan'](entry + entry.replace(':55', ':56'))
    assert not radio['scan'](entry.replace('2437', '2412'))
    assert not radio['scan'](entry.replace('Link', 'Setup'))
    monkeypatch.setitem(radio['check_ap'].__globals__, 'run', lambda *_: 'type AP\nchannel 1 (2412 MHz)')
    with pytest.raises(RuntimeError):
        radio['check_ap']()


def test_cannot_send_to_board_via_wan(enrollment, monkeypatch):
    worker, _, _ = enrollment
    routes = []

    def reject(dest, iface, source, **_):
        routes.append((dest, iface, source))
        raise OSError('unexpected route')

    monkeypatch.setattr('gateway.network.routing.check_route', reject)
    with pytest.raises(OSError):
        worker.board('begin')
    assert routes == [('192.168.8.1', 'sfesp0', '192.168.8.2')]


@pytest.mark.parametrize('failure', ['firewall', 'scan', 'connect', None])
def test_radio_removes_only_its_own_resources_on_exit(monkeypatch, failure):
    import io
    import runpy
    from pathlib import Path
    from unittest.mock import Mock
    module = runpy.run_path(str(Path(__file__).resolve().parents[2] / 'scripts' / 'esp-radio.py'))
    probe = module['probe']
    namespace = probe.__globals__
    dev = Mock()
    dev.exists.side_effect = [False, True, False]
    dev.stat.return_value.st_ino = 10
    calls = []

    def run(*args):
        calls.append(args)
        if failure in args:
            raise OSError()
        if args[0] == 'nmcli':
            return '10 (unmanaged)'
        if args[0] == 'ip' and 'get' in args:
            return '[{"gateway":"192.168.137.1","dev":"wlan1"}]'
        if 'scan' in args:
            return 'BSS 00:11:22:33:44:55(on sfesp0)\n\tfreq: 2437\n\tSSID: SmartFarm-Link-ABCDEF\n'
        if 'link' in args:
            return 'Connected to 00:11:22:33:44:55 (on sfesp0)'
        return ''

    def isolate():
        if failure == 'firewall':
            raise OSError()
        return 'test_filter'

    monkeypatch.setitem(namespace, 'DEV', dev)
    monkeypatch.setitem(namespace, 'check_ap', lambda: None)
    monkeypatch.setitem(namespace, 'isolate', isolate)
    monkeypatch.setitem(namespace, 'run', run)
    monkeypatch.setitem(namespace, 'sys', SimpleNamespace(stdin=io.StringIO('SCAN\nABCDEF\n')))
    mock_path = Mock()
    mock_path.return_value.read_text.return_value = 'phy0'
    monkeypatch.setitem(namespace, 'Path', mock_path)
    # Simulate /sys/class/net/sfesp0/address, with no host interface changes.
    dev.__truediv__ = Mock(return_value=Mock())
    dev.__truediv__.return_value.read_text.return_value = '02:11:22:33:44:55'
    if failure:
        with pytest.raises(OSError):
            probe()
    else:
        probe()
        assert ('ip', 'route', 'add', '192.168.8.1/32', 'dev', 'sfesp0', 'src', '192.168.8.2') in calls
    assert ('iw', 'dev', 'sfesp0', 'del') in calls
    assert (('nft', 'delete', 'table', 'inet', 'test_filter') in calls) == (failure != 'firewall')
    assert all('wlan1' not in cmd and 'wlan0' not in cmd for cmd in calls)
