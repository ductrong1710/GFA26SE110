"""Checksum-valid NMEA fixtures shared by serial and UDP tests."""
from datetime import datetime, timezone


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


