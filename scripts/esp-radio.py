"""Socket-activated, one-shot radio helper. Never handles credentials or payloads."""
import json
from pathlib import Path
import re
import secrets
import signal
import subprocess
import sys

IFACE = 'sfesp0'
DEV = Path('/sys/class/net') / IFACE


def run(*args):
    return subprocess.run(args, check=True, timeout=9, stdout=subprocess.PIPE,
                          stderr=subprocess.DEVNULL, text=True, errors='replace').stdout


def check_ap():
    info = run('iw', 'dev', 'wlan0', 'info')
    if 'type AP' not in info or 'channel 6 (2437 MHz)' not in info:
        raise RuntimeError('AP must remain on channel 6')


def scan(output):
    boards = {}
    for block in re.split(r'(?m)^BSS ', output)[1:]:
        mac = re.match(r'([0-9a-f:]{17})\(', block)
        chip = re.search(r'(?m)^\s*SSID: SmartFarm-Link-([0-9A-F]{6})$', block)
        if mac and chip and re.search(r'(?m)^\s*freq: 2437(?:\.0)?$', block):
            boards.setdefault(chip[1], set()).add(mac[1])
    return {chip: next(iter(macs)) for chip, macs in boards.items() if len(macs) == 1}


def isolate():
    # The board is an untrusted access point. Never expose Pi listeners, LAN or WAN.
    # Add all hooks atomically before bringing the interface up.
    table = 'sfesp_' + secrets.token_hex(6)
    rules = f"""
table inet {table} {{
    chain inbound {{
        type filter hook input priority -10; policy accept;
        iifname "{IFACE}" ip saddr 192.168.8.1 ip daddr 192.168.8.2 tcp sport 80 ct state established accept
        iifname "{IFACE}" drop
    }}
    chain outbound {{
        type filter hook output priority -10; policy accept;
        oifname "{IFACE}" ip saddr 192.168.8.2 ip daddr 192.168.8.1 tcp dport 80 accept
        oifname "{IFACE}" drop
    }}
    chain no_forward {{
        type filter hook forward priority -10; policy accept;
        iifname "{IFACE}" drop
        oifname "{IFACE}" drop
    }}
}}
"""
    subprocess.run(['nft', '-f', '-'], input=rules, check=True, timeout=5,
                   stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, text=True)
    return table


def probe():
    if sys.stdin.readline(16) != 'SCAN\n' or DEV.exists():
        return
    check_ap()
    route = json.loads(run('ip', '-j', '-4', 'route', 'get', '192.168.8.1'))[0]
    if 'gateway' not in route or route['dev'] != 'wlan1':
        raise RuntimeError('setup network overlaps a local route')
    phy = Path('/sys/class/net/wlan0/phy80211/name').read_text().strip()
    address = '02:' + ':'.join('%02x' % b for b in secrets.token_bytes(5))
    run('iw', 'phy', phy, 'interface', 'add', IFACE, 'type', 'managed', 'addr', address)
    inode = DEV.stat().st_ino
    table = None
    try:
        run('udevadm', 'settle', '--timeout=3')
        if not run('nmcli', '-g', 'GENERAL.STATE', 'device', 'show', IFACE).startswith('10 '):
            raise RuntimeError('requires unmanaged interface')
        if (DEV / 'address').read_text().strip() == Path('/sys/class/net/wlan0/address').read_text().strip():
            raise RuntimeError('duplicate MAC')
        Path('/proc/sys/net/ipv6/conf/sfesp0/disable_ipv6').write_text('1')
        table = isolate()
        run('ip', 'link', 'set', 'dev', IFACE, 'up')
        check_ap()
        boards = scan(run('iw', 'dev', IFACE, 'scan', 'freq', '2437', 'flush'))
        print(','.join(sorted(boards)[:16]) or 'EMPTY', flush=True)
        chip = sys.stdin.readline(10).strip()
        if chip not in boards:
            return
        check_ap()
        run('iw', 'dev', IFACE, 'connect', '-w', 'SmartFarm-Link-' + chip, '2437', boards[chip])
        if 'Connected to ' + boards[chip] not in run('iw', 'dev', IFACE, 'link'):
            raise RuntimeError('unexpected peer')
        check_ap()
        run('ip', 'addr', 'add', '192.168.8.2/32', 'dev', IFACE)
        run('ip', 'route', 'add', '192.168.8.1/32', 'dev', IFACE, 'src', '192.168.8.2')
        print('READY', flush=True)
        sys.stdin.read(1)  # EOF on completion, cancellation or gateway crash
    finally:
        if DEV.exists() and DEV.stat().st_ino == inode:
            run('iw', 'dev', IFACE, 'del')
        if table and not DEV.exists():
            run('nft', 'delete', 'table', 'inet', table)


if __name__ == '__main__':
    signal.signal(signal.SIGTERM, lambda *_: sys.exit(1))
    try:
        probe()
    except (OSError, RuntimeError, subprocess.SubprocessError, ValueError, KeyError):
        sys.exit(1)
