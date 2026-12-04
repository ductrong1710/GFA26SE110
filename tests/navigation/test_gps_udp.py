import json
import time
from dataclasses import replace
import pytest
from gateway.navigation.gps import GpsSettings, NmeaReceiver, GpsError
from gateway.navigation.gps_udp import GpsUdpProtocol, encode_packet, decode_packet
from tests.helpers.gps_fixtures import pair

SECRET = 'test-only-gps-key-0123456789abcdef'
BOOT = '1' * 32
PEER = ('127.0.0.2', 12345)
EPOCH = 1795132800.


def config(**overrides):
    return GpsSettings(enabled=True, source='UAV_LINK', transport='udp',
                       bind_host='127.0.0.1', udp_port=0, device_id='UAV-GPS-01',
                       shared_secret=SECRET, source_subnet='127.0.0.0/8', **overrides)


def packet(kind, sequence=1, uptime=1000, session='', boot=BOOT, **payload):
    return dict(version=1, type=kind, deviceId='UAV-GPS-01', bootId=boot,
                sessionId=session, sequence=sequence, uptimeMs=uptime, **payload)


def setup():
    receiver = NmeaReceiver(config())
    clock = [100., EPOCH]
    protocol = GpsUdpProtocol(receiver, mono=lambda:clock[0], wall=lambda:clock[1])
    hello = packet('hello')
    challenge = decode_packet(protocol.receive(encode_packet(hello, SECRET), PEER), SECRET)
    return receiver, protocol, clock, challenge['sessionId']


def send_fix(protocol, session, clock, first=2, boot=BOOT, **changes):
    for index, line in enumerate(pair(clock[1], **changes)):
        body = packet('gps', first+index, 1000+round((clock[0]-100)*1000), session, boot,
                      nmea=line.decode().strip())
        protocol.receive(encode_packet(body, SECRET), PEER)
    return first+len(pair(clock[1], **changes))


def test_authenticated_pair_reuses_parser_and_monotonic_receive_time():
    receiver, protocol, clock, session = setup()
    send_fix(protocol, session, clock)
    fix = receiver.snapshot(now_epoch=EPOCH, now_mono=100)
    assert (fix.latitude, fix.longitude, fix.fix_type) == (10, 106, 3)
    assert fix.received == 100
    assert protocol.status()['connected'] is True


def test_bad_signature_from_active_peer_invalidates_fix():
    receiver, protocol, clock, session = setup()
    seq = send_fix(protocol, session, clock)
    body = packet('health', seq, 1000, session, gpsConnected=True, gpsFix=True, wifiRssi=-62)
    protocol.receive(encode_packet(body, 'wrong-key'), PEER)
    with pytest.raises(GpsError): receiver.snapshot(now_epoch=EPOCH, now_mono=100)


@pytest.mark.parametrize('change', ['device', 'subnet', 'duplicate', 'order', 'session'])
def test_rejected_packet_does_not_refresh_liveness(change):
    receiver, protocol, clock, session = setup()
    seq = send_fix(protocol, session, clock)
    before = protocol.status()
    body = packet('health', seq, 1000, session, gpsConnected=True, gpsFix=True, wifiRssi=-62)
    peer = PEER
    if change == 'device': body['deviceId'] = 'UNKNOWN'
    if change == 'subnet': peer = ('192.168.10.1',12345)
    if change == 'duplicate': body['sequence'] = seq-1
    if change == 'order': body['sequence'] = 1
    if change == 'session': body['sessionId'] = '9'*32
    clock[0] += 1
    protocol.receive(encode_packet(body, SECRET), peer)
    assert protocol.status()['lastPacketAt'] == before['lastPacketAt']


def test_restart_requires_fresh_nonce_and_rejects_recorded_packets():
    receiver, protocol, clock, session = setup()
    send_fix(protocol, session, clock)
    other = GpsUdpProtocol(NmeaReceiver(config()), mono=lambda:clock[0], wall=lambda:clock[1])
    send_fix(other, session, clock)
    assert not other.status()['connected']
    new = decode_packet(other.receive(encode_packet(packet('hello'), SECRET), PEER), SECRET)
    assert new['sessionId'] != session
    send_fix(other, session, clock)
    assert not other.status()['connected']


def test_new_boot_invalidates_previous_fix_and_requires_new_pair():
    receiver, protocol, clock, session = setup()
    send_fix(protocol, session, clock)
    faults = receiver.fault_count
    clock[0] += 1.1
    hello = packet('hello', uptime=10, boot='2'*32)
    reply = decode_packet(protocol.receive(encode_packet(hello, SECRET), PEER), SECRET)
    protocol.receive(encode_packet(packet('health', 2, 20, reply['sessionId'], '2'*32,
                     gpsConnected=True, gpsFix=True, wifiRssi=-60), SECRET), PEER)
    assert receiver.fault_count > faults
    with pytest.raises(GpsError): receiver.snapshot(now_epoch=EPOCH, now_mono=clock[0])


def test_heartbeat_missing_expires_even_when_gps_packets_continue():
    receiver, protocol, clock, session = setup()
    seq = send_fix(protocol, session, clock)
    for tick in range(1, 9):
        clock[:] = [100.+tick, EPOCH+tick]
        seq = send_fix(protocol, session, clock, first=seq)
        protocol.poll()
    assert not protocol.status()['connected']
    with pytest.raises(GpsError): receiver.snapshot(now_epoch=clock[1], now_mono=clock[0])


@pytest.mark.parametrize('changes', [dict(quality=0),dict(active='V'),dict(hdop=12.2),dict(latitude=95)])
def test_authenticated_bad_gps_cannot_be_used(changes):
    receiver, protocol, clock, session = setup()
    send_fix(protocol, session, clock, **changes)
    with pytest.raises(GpsError): receiver.snapshot(now_epoch=EPOCH, now_mono=100)


def test_old_utc_and_delayed_uptime_are_rejected():
    receiver, protocol, clock, session = setup()
    seq = send_fix(protocol, session, clock)
    clock[:] = [104., EPOCH+4]
    stale = packet('gps',seq,1000,session,nmea=pair(EPOCH)[-1].decode().strip())
    protocol.receive(encode_packet(stale,SECRET),PEER)
    assert protocol.status()['lastPacketAt'] == 100
    with pytest.raises(GpsError): receiver.snapshot(now_epoch=clock[1],now_mono=clock[0])


def test_strict_envelope_limits_and_no_secret_in_repr():
    assert SECRET not in repr(config())
    raw = encode_packet(packet('hello'),SECRET)
    for bad in [b'{', raw.replace(b'"version":1',b'"version":1,"version":1'), b' '*769,
                raw.replace(b'"sequence":1',b'"sequence":true')]:
        with pytest.raises(ValueError): decode_packet(bad,SECRET)


def test_same_boot_renewal_preserves_calibration_but_advances_uptime():
    receiver, protocol, clock, session = setup()
    seq = send_fix(protocol,session,clock)
    faults = receiver.fault_count
    clock[:] = [101.1,EPOCH+1.1]
    hello=packet('hello',seq,2100)
    reply=decode_packet(protocol.receive(encode_packet(hello,SECRET),PEER),SECRET)
    seq=send_fix(protocol,reply['sessionId'],clock,first=seq+1)
    assert receiver.fault_count == faults
    last=protocol.status()['lastPacketAt']
    clock[0] += .1
    body=packet('health',seq,2050,reply['sessionId'],gpsConnected=True,gpsFix=True,wifiRssi=-60)
    protocol.receive(encode_packet(body,SECRET),PEER)
    assert protocol.status()['lastPacketAt']==last


def test_no_fix_health_and_lost_link_invalidate_evidence():
    receiver,protocol,clock,session=setup()
    seq=send_fix(protocol,session,clock)
    protocol.receive(encode_packet(packet('health',seq,1000,session,gpsConnected=False,gpsFix=False,wifiRssi=-60),SECRET),PEER)
    with pytest.raises(GpsError): receiver.snapshot(now_epoch=EPOCH,now_mono=100)
    clock[0] += 7.1
    protocol.poll()
    assert not protocol.status()['connected']


def test_udp_start_close_never_opens_uart_and_releases_socket(monkeypatch):
    import socket
    from mocks.gps_udp import MockGpsTransmitter
    receiver=NmeaReceiver(config(port=None,baud=None,stable_seconds=0))
    monkeypatch.setattr('gateway.navigation.gps.os.open',lambda *args,**kwargs: pytest.fail('UDP opened UART'))
    try:
        with MockGpsTransmitter(receiver) as sender:
            endpoint=receiver._transport.address
            receiver.start()
            assert receiver._transport.address==endpoint
            for line in pair(time.time()): sender.feed(line)
            fix=receiver.wait_ready(timeout=1)
            assert fix.latitude==10
        receiver.close()
        receiver.close()
        with socket.socket(socket.AF_INET,socket.SOCK_DGRAM) as sock: sock.bind(endpoint)
    finally: receiver.close()


def test_new_session_replay_and_missing_heartbeats_cannot_clear_fault():
    receiver,protocol,clock,session=setup()
    send_fix(protocol,session,clock)
    clock[:] = [108,EPOCH+8]
    protocol.poll()
    faults=receiver.fault_count
    send_fix(protocol,session,clock,first=100)
    assert not protocol.status()['connected']
    assert receiver.fault_count==faults
    with pytest.raises(GpsError):receiver.snapshot(now_epoch=clock[1],now_mono=clock[0])


def test_cpp_bcrypt_and_python_hmac_vectors_match():
    from pathlib import Path
    from gateway.navigation.gps_udp import canonical
    vectors=json.loads((Path(__file__).parents[1]/'fixtures/gps-protocol-vectors.json').read_text())
    for row in vectors['vectors']:
        assert canonical(row['packet']).decode()==row['canonical']
        encoded=encode_packet(row['packet'],vectors['secret'])
        assert json.loads(encoded)['signature']==row['signature']
        assert decode_packet(encoded,vectors['secret'])==row['packet']


def test_packet_loss_is_allowed_but_cannot_extend_gps_age():
    receiver,protocol,clock,session=setup()
    send_fix(protocol,session,clock)
    clock[:]=[101.,EPOCH+1]
    send_fix(protocol,session,clock,first=20)
    assert receiver.snapshot(now_epoch=clock[1],now_mono=clock[0]).epoch==clock[1]
    clock[:]=[104.1,EPOCH+4.1]
    protocol.receive(encode_packet(packet('health',30,5100,session,gpsConnected=True,gpsFix=True,wifiRssi=-70),SECRET),PEER)
    with pytest.raises(GpsError):receiver.snapshot(now_epoch=clock[1],now_mono=clock[0])


def test_udp_bind_failure_does_not_leave_receiver_running():
    import socket
    with socket.socket(socket.AF_INET,socket.SOCK_DGRAM) as sock:
        sock.bind(('127.0.0.1',0))
        receiver=NmeaReceiver(replace(config(),udp_port=sock.getsockname()[1]))
        with pytest.raises(OSError):receiver.start()
        assert receiver._transport is None
        receiver.close()


def test_active_session_heartbeat_cannot_go_backwards_in_uptime():
    receiver,protocol,clock,session=setup()
    seq=send_fix(protocol,session,clock)
    clock[:]=[101.,EPOCH+1]
    seq=send_fix(protocol,session,clock,first=seq)
    clock[0]=101.1
    protocol.receive(encode_packet(packet('health',seq,1999,session,gpsConnected=True,gpsFix=True,wifiRssi=-70),SECRET),PEER)
    assert protocol.status()['lastPacketAt']==101
