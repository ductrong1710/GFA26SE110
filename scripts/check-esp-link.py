"""Run with the compiled ESP6288 wireless_test host executable, never a real device."""
import json
import hmac
import subprocess
import sys
from gateway.backend.wireless import Exchange


def exercise(binary, corrupt, transfer=False):
    args = [binary, '--peer'] + (['--transfer'] if transfer else [])
    with subprocess.Popen(args, stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True) as board:
        def call(path, expected=200, **payload):
            print(path, json.dumps(payload), file=board.stdin, flush=True)
            code, text = board.stdout.readline().strip().split(' ', 1)
            assert int(code) == expected, path
            return json.loads(text)

        session = 'A9' * 16
        link = Exchange(session, 'ABC123')
        peer = call('begin', session=session, commit=link.commit)
        link.reveal(peer['public'])
        call('reveal', public=link.public.hex())
        assert call('button') == {}
        call('save', 409, sealed='00')
        print('FLASH', file=board.stdin, flush=True)
        payload = dict(schemaVersion=1, deviceCode='ESP-A', nodeId=1, farmId=2, zoneId=3,
                       gatewaySsid='"'*32, gatewayPassword='"'*63, gatewayBaseUrl='http://192.168.4.1',
                       deviceSecret='a'*64, provisioningSecret='b'*64)
        button = call('button')
        if transfer:
            payload['nodeId'] = 6
            def sign(text):
                return hmac.digest(b'y'*64, text.encode(), 'sha256').hex()
            expected = sign(f"TRANSFER-BOARD-v1\n{session}\nABC123\n{link.salt.hex()}\nESP-OLD\n1\n7\n8")
            assert hmac.compare_digest(button['boardProof'], expected)
            fields = ('deviceCode', 'nodeId', 'farmId', 'zoneId', 'gatewaySsid', 'gatewayPassword',
                      'gatewayBaseUrl', 'deviceSecret', 'provisioningSecret')
            permit = sign('TRANSFER-SAVE-v1\n' + expected + '\n' + '\n'.join(str(payload[k]) for k in fields))
            if corrupt != 'missing':
                payload['transferPermit'] = permit
            if corrupt == 'disk-full':
                print('DISK_FULL', file=board.stdin, flush=True)
            if corrupt == 'wrong-network':
                payload['gatewaySsid'] = 'other'
            if corrupt == 'wrong-farm':
                payload['farmId'] = 10
        packet = link.seal(payload, button['proof'])
        assert len(packet)>1024
        if transfer and corrupt:
            call('save', 409, sealed=packet)
        elif corrupt:
            call('save', 409, sealed=('0' if packet[0] != '0' else '1') + packet[1:])
        else:
            assert link.saved(call('save', sealed=packet)['receipt'])
        call('save', 409, sealed=packet)
        board.stdin.close()
        assert board.wait(timeout=5) == 0


for corrupt in (False, True):
    exercise(sys.argv[1], corrupt)
for case in (False, 'missing', 'wrong-network', 'wrong-farm', 'disk-full'):
    exercise(sys.argv[1], case, transfer=True)
print('PASS: signed transfer, old pending data and sequence preserved, wrong destination rejected')
print('PASS: Python / BearSSL, physical confirmation, tamper rejection, replay, restart')
