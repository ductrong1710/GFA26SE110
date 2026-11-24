import math
import time
from datetime import datetime, timezone

import pytest

from gateway.gps import GpsError, GpsSettings, NmeaReceiver, local_position, body_vector


def sentence(body):
    checksum = 0
    for byte in body.encode('ascii'):
        checksum ^= byte
    return f'${body}*{checksum:02X}\r\n'.encode()


def pair(epoch, latitude=10., longitude=106., *, quality=1, active='A', hdop=.9, cog=90.):
    stamp = datetime.fromtimestamp(epoch, timezone.utc)
    def coord(value, width):
        value = abs(value)
        return f'{int(value):0{width}d}{(value-int(value))*60:010.7f}'
    lat, lon = coord(latitude, 2), coord(longitude, 3)
    ns, ew = ('N' if latitude >= 0 else 'S'), ('E' if longitude >= 0 else 'W')
    clock = stamp.strftime('%H%M%S.%f')
    return [sentence(f'GPGGA,{clock},{lat},{ns},{lon},{ew},{quality},08,{hdop},12.0,M,0.0,M,,'),
            sentence(f'GPRMC,{clock},{active},{lat},{ns},{lon},{ew},1.0,{cog},{stamp:%d%m%y},,,A')]


def feed(receiver, epoch, **kwargs):
    for line in pair(epoch, **kwargs):
        receiver.feed(line, now_epoch=epoch, now_mono=epoch)
    return receiver.snapshot(now_epoch=epoch, now_mono=epoch)


def test_valid_paired_fix_keeps_cog_separate_from_heading():
    receiver = NmeaReceiver(GpsSettings())
    fix = feed(receiver, 1795132800.)
    assert fix.latitude == pytest.approx(10.) and fix.longitude == pytest.approx(106.)
    assert fix.cog_deg == 90. and fix.hdop == .9
    with pytest.raises(GpsError, match='stale'):
        receiver.snapshot(now_epoch=fix.epoch+4, now_mono=fix.received+4)


@pytest.mark.parametrize('changes', [{'quality': 0}, {'active': 'V'}, {'hdop': 8.},
                                    {'latitude': 91.}, {'cog': float('nan')}])
def test_bad_fix_is_not_usable(changes):
    receiver = NmeaReceiver(GpsSettings())
    with pytest.raises(GpsError):
        feed(receiver, 1795132800., **changes)
    with pytest.raises(GpsError):
        receiver.snapshot(now_epoch=1795132800., now_mono=1795132800.)


def test_checksum_failure_invalidates_previous_fix_and_jump_is_rejected():
    receiver = NmeaReceiver(GpsSettings())
    epoch = 1795132800.
    feed(receiver, epoch)
    with pytest.raises(GpsError, match='checksum'):
        receiver.feed(b'$GPGGA,broken*00', now_epoch=epoch, now_mono=epoch)
    with pytest.raises(GpsError):
        receiver.snapshot(now_epoch=epoch, now_mono=epoch)
    with pytest.raises(GpsError, match='jump'):
        feed(receiver, epoch+1, latitude=10.01)


def test_old_or_mismatched_sentences_cannot_refresh_a_fix():
    receiver = NmeaReceiver(GpsSettings())
    epoch = 1795132800.
    feed(receiver, epoch)
    for line in pair(epoch):
        receiver.feed(line, now_epoch=epoch+1, now_mono=epoch+1)
    assert receiver.snapshot(now_epoch=epoch+1, now_mono=epoch+1).received == epoch
    with pytest.raises(GpsError):
        for line in pair(epoch-10):
            receiver.feed(line, now_epoch=epoch, now_mono=epoch)


def test_uart_backlog_arriving_after_ack_cannot_drive_next_step():
    receiver = NmeaReceiver(GpsSettings())
    ack = time.time()
    for line in pair(ack-1):
        receiver.feed(line)
    with pytest.raises(GpsError, match='timeout'):
        receiver.next_fix(0, timeout=.01, measured_after=ack)


def test_coordinate_and_body_sign_conventions():
    north = local_position(10.+math.degrees(1/6371000), 106., 10., 106., 0.)
    assert north == pytest.approx((1., 0.), abs=.001)
    east = local_position(10., 106.+math.degrees(1/(6371000*math.cos(math.radians(10)))), 10., 106., 0.)
    assert east == pytest.approx((0., 1.), abs=.001)
    assert body_vector(0, 4, 0) == pytest.approx((0, 4))
    assert body_vector(0, 4, 90) == pytest.approx((4, 0), abs=1e-9)
    assert body_vector(0, 4, -90) == pytest.approx((-4, 0), abs=1e-9)


@pytest.mark.parametrize('changes', [{'baud': 123}, {'source': 'unknown'}, {'max_radius_m': 101},
                                    {'sample_count': 1}, {'enabled': 'true'}, {'max_steps': 129}])
def test_invalid_gps_settings_are_rejected(changes):
    with pytest.raises(ValueError):
        GpsSettings(**changes)
