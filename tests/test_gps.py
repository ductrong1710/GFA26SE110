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


def pair(epoch, latitude=10., longitude=106., *, quality=1, active='A', hdop=.9, cog=90.,
         satellites=8, fix_type=3, speed_knots=1., talker='GP', gsa=True):
    stamp = datetime.fromtimestamp(epoch, timezone.utc)
    def coord(value, width):
        value = abs(value)
        return f'{int(value):0{width}d}{(value-int(value))*60:010.7f}'
    lat, lon = coord(latitude, 2), coord(longitude, 3)
    ns, ew = ('N' if latitude >= 0 else 'S'), ('E' if longitude >= 0 else 'W')
    clock = stamp.strftime('%H%M%S.%f')
    ids = ','.join([f'{i+1:02}' if i < satellites else '' for i in range(12)])
    return ([sentence(f'{talker}GSA,A,{fix_type},{ids},2.4,{hdop},1.8')] if gsa else []) + [
        sentence(f'{talker}GGA,{clock},{lat},{ns},{lon},{ew},{quality},{satellites:02},{hdop},12.0,M,0.0,M,,'),
        sentence(f'{talker}RMC,{clock},{active},{lat},{ns},{lon},{ew},{speed_knots},{cog},{stamp:%d%m%y},,,A')]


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


@pytest.mark.parametrize('changes', [{'quality': 0}, {'active': 'V'}, {'hdop': 12.},
                                    {'latitude': 91.}, {'cog': float('nan')}, {'satellites': 3},
                                    {'speed_knots': 40.}])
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


@pytest.mark.parametrize('satellites,hdop,preferred', [(5, 2.1, True), (4, 3.5, False)])
def test_usable_quality_requires_ten_seconds_of_continuous_fresh_3d_fixes(satellites, hdop, preferred):
    receiver = NmeaReceiver(GpsSettings())
    epoch = 1795132800.
    for step in range(11):
        fix = feed(receiver, epoch+step, satellites=satellites, hdop=hdop, talker='GN')
        if step < 10:
            with pytest.raises(GpsError, match='stabil'):
                receiver.snapshot(require_stable=True, now_epoch=epoch+step, now_mono=epoch+step)
    fix = receiver.snapshot(require_stable=True, now_epoch=epoch+10, now_mono=epoch+10)
    assert fix.fix_type == 3 and fix.fix_quality == 1
    assert fix.satellites_used == satellites and fix.preferred_quality is preferred
    assert fix.pdop == 2.4 and fix.vdop == 1.8


def test_missing_stale_and_invalid_gsa_fail_closed():
    receiver = NmeaReceiver(GpsSettings())
    epoch = 1795132800.
    with pytest.raises(GpsError, match='GSA'):
        feed(receiver, epoch, gsa=False)
    feed(receiver, epoch+1)
    with pytest.raises(GpsError, match='GSA'):
        feed(receiver, epoch+5, gsa=False)
    with pytest.raises(GpsError, match='3D'):
        feed(receiver, epoch+6, fix_type=2)
    with pytest.raises(GpsError):
        receiver.snapshot(now_epoch=epoch+6, now_mono=epoch+6)


def test_duplicate_backwards_and_gap_cannot_build_stability():
    receiver = NmeaReceiver(GpsSettings())
    epoch = 1795132800.
    feed(receiver, epoch)
    for delta in (1, 2):
        for line in pair(epoch):
            receiver.feed(line, now_epoch=epoch+delta, now_mono=epoch+delta)
    assert receiver.snapshot(now_epoch=epoch+2, now_mono=epoch+2).stable_seconds == 0
    fix = feed(receiver, epoch+8)
    assert fix.stable_seconds == 0
    for line in pair(epoch+7):
        receiver.feed(line, now_epoch=epoch+9, now_mono=epoch+9)
    assert receiver.snapshot(now_epoch=epoch+9, now_mono=epoch+9).received == epoch+8


def test_satellites_visible_signal_and_used_are_separate():
    receiver = NmeaReceiver(GpsSettings())
    epoch = 1795132800.
    receiver.feed(sentence('GPGSV,2,1,05,01,45,100,40,02,35,200,,03,20,050,30,04,15,300,00'),
                  now_epoch=epoch, now_mono=epoch)
    receiver.feed(sentence('GPGSV,2,2,05,05,10,150,25'), now_epoch=epoch, now_mono=epoch)
    fix = feed(receiver, epoch, satellites=4)
    assert (fix.satellites_used, fix.satellites_visible, fix.satellites_with_signal) == (4, 5, 3)


def test_stationary_median_rejects_noise_but_moving_fix_does_not_lag():
    receiver = NmeaReceiver(GpsSettings())
    epoch = 1795132800.
    for step, offset in enumerate((0., .2, -.2, .1, 4.)):
        fix = feed(receiver, epoch+step, latitude=10+math.degrees(offset/6371000))
    assert local_position(fix.latitude, fix.longitude, 10, 106, 0)[0] == pytest.approx(.1, abs=.001)
    fix = feed(receiver, epoch+5, latitude=10+math.degrees(5/6371000), speed_knots=3)
    assert local_position(fix.latitude, fix.longitude, 10, 106, 0)[0] == pytest.approx(5, abs=.001)


def test_jump_is_checked_against_raw_fix_even_when_filter_masks_previous_noise():
    receiver = NmeaReceiver(GpsSettings(jump_base_m=1, jump_speed_mps=1))
    epoch = 1795132800.
    feed(receiver, epoch)
    feed(receiver, epoch+1, latitude=10+math.degrees(1.8/6371000))
    with pytest.raises(GpsError, match='jump'):
        feed(receiver, epoch+2, latitude=10-math.degrees(1.8/6371000))


def test_invalid_gsa_cannot_be_cleared_by_gga_rmc_without_new_gsa():
    receiver = NmeaReceiver(GpsSettings())
    epoch = 1795132800.
    feed(receiver, epoch)
    with pytest.raises(GpsError):
        feed(receiver, epoch+1, fix_type=2)
    with pytest.raises(GpsError, match='GSA'):
        feed(receiver, epoch+2, gsa=False)


def test_valid_sentences_after_fault_need_full_stability_period():
    receiver = NmeaReceiver(GpsSettings())
    epoch = 1795132800.
    for step in range(11):
        feed(receiver, epoch+step)
    with pytest.raises(GpsError):
        receiver.feed(b'$GNGSA,broken*00', now_epoch=epoch+10, now_mono=epoch+10)
    fix = feed(receiver, epoch+11)
    assert fix.stable_seconds == 0
    with pytest.raises(GpsError, match='stabil'):
        receiver.snapshot(require_stable=True, now_epoch=epoch+11, now_mono=epoch+11)


def test_gsa_expiry_breaks_stability_even_if_position_keeps_arriving():
    receiver = NmeaReceiver(GpsSettings())
    epoch = 1795132800.
    feed(receiver, epoch)
    for step in range(1, 4):
        feed(receiver, epoch+step, gsa=False)
    with pytest.raises(GpsError, match='GSA'):
        receiver.snapshot(now_epoch=epoch+3.1, now_mono=epoch+3.1)
    assert feed(receiver, epoch+4).stable_seconds == 0


def test_gsv_with_optional_empty_signal_id_is_accepted_and_expires():
    receiver = NmeaReceiver(GpsSettings())
    epoch = 1795132800.
    receiver.feed(sentence('GNGSV,1,1,01,01,45,100,40,'), now_epoch=epoch, now_mono=epoch)
    assert feed(receiver, epoch).satellites_with_signal == 1
    fix = feed(receiver, epoch+4)
    assert fix.satellites_visible is None and fix.satellites_with_signal is None


def test_distance_and_inverse_local_coordinates():
    from gateway.gps import haversine_distance, geographic_position
    assert haversine_distance(0, 0, 0, 1) == pytest.approx(111194.9266, abs=.01)
    lat, lon = geographic_position(10, 20, 10, 106, 90)
    assert local_position(lat, lon, 10, 106, 90) == pytest.approx((10, 20), abs=.001)


def test_stopping_after_motion_does_not_restore_old_hover_coordinates():
    receiver = NmeaReceiver(GpsSettings())
    epoch = 1795132800.
    for step in range(5):
        feed(receiver, epoch+step)
    moved = 10+math.degrees(5/6371000)
    feed(receiver, epoch+5, latitude=moved, speed_knots=3)
    fix = feed(receiver, epoch+6, latitude=moved, speed_knots=0)
    assert local_position(fix.latitude, fix.longitude, 10, 106, 0)[0] == pytest.approx(5, abs=.001)
