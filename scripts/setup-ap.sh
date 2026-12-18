#!/bin/bash
# Run on the grounded Pi from a separate management connection.
set -euo pipefail
if [[ $# != 2 || $1 != --grounded ]]; then
    echo 'Usage: sudo bash setup-ap.sh --grounded /etc/pi-gateway/gateway.json' >&2
    exit 2
fi
[[ $EUID == 0 ]] || { echo 'Root privileges required' >&2; exit 2; }
for tool in ip iw nmcli python3; do
    command -v "$tool" >/dev/null || { echo "Missing required tool: $tool" >&2; exit 1; }
done
# Only extract network fields. Never source gateway.env or pass credentials as arguments.
settings=$(python3 -I - "$2" <<'PY'
import ipaddress, json, os, re, subprocess, sys
from pathlib import Path

keys = ('network_profile', 'sensor_interface', 'sensor_ip', 'sensor_subnet', 'wan_interface', 'wan_ip')
fields = {key.upper(): key for key in keys}
fields['ESP_SETUP_GATEWAY_SSID'] = 'setup_gateway_ssid'

def network_env(path):
    if not path.exists():
        return {}
    result = {}
    for line in path.read_text(encoding='utf-8-sig').splitlines():
        match = re.fullmatch(r'(?:export\s+)?(\w+)\s*=\s*(.*)', line.strip())
        if not match or match[1] not in fields:
            continue
        name, value = match.groups()
        if value.startswith(('"', "'")):
            end = value.find(value[0], 1)
            if end < 0 or (value[end+1:].strip() and not value[end+1:].strip().startswith('#')):
                raise ValueError('invalid quoted network setting')
            value = value[1:end]
        else:
            value = re.split(r'\s+#', value, maxsplit=1)[0].strip()
        result[name] = value
    return result

try:
    path = Path(sys.argv[1]).resolve()
    cfg = json.loads(path.read_text(encoding='utf-8'))
    env = network_env(path.with_name('.env')) | network_env(path.with_name('gateway.env'))
    for name, key in fields.items():
        if name in os.environ or name in env:
            cfg[key] = os.environ.get(name, env.get(name)) or None
    sensor = cfg['sensor_interface']
    wan = cfg.get('wan_interface')
    profile = cfg.get('network_profile')
    ssid = cfg.get('setup_gateway_ssid', 'UAV_GATEWAY')
    if not isinstance(ssid, str) or not re.fullmatch(r'[ -~]{1,32}', ssid) or not ssid.strip():
        sys.exit('Invalid ESP_SETUP_GATEWAY_SSID. Use 1-32 printable ASCII characters.')
    if not re.fullmatch(r'[a-zA-Z0-9_][a-zA-Z0-9_.-]{0,14}', sensor):
        raise ValueError('invalid interface name')
    if sensor == wan:
        raise ValueError('AP requires an exclusive sensor interface; never reconfigure shared WAN')
    if profile not in (None, 'sensor_offline', 'two_interface_offline', 'full_online'):
        raise ValueError('shared infrastructure uses its external AP; do not create a Pi AP')
    net = ipaddress.IPv4Network(cfg['sensor_subnet'])
    address = ipaddress.IPv4Address(cfg['sensor_ip'])
    if (address not in net or address in (net.network_address, net.broadcast_address)
            or not any(net.subnet_of(ipaddress.IPv4Network(private))
                       for private in ('10.0.0.0/8', '172.16.0.0/12', '192.168.0.0/16'))):
        raise ValueError('invalid private AP address/subnet')
    if profile in ('sensor_offline', 'two_interface_offline') and (wan or cfg.get('wan_ip')):
        raise ValueError('offline requires empty WAN settings')
    if profile == 'full_online' or wan or cfg.get('wan_ip'):
        if not re.fullmatch(r'[a-zA-Z0-9_][a-zA-Z0-9_.-]{0,14}', wan):
            raise ValueError('invalid WAN interface')
        if cfg['wan_ip'] != 'auto' and ipaddress.IPv4Address(cfg['wan_ip']) in net:
            raise ValueError('configured WAN address overlaps sensor AP')
        devices = Path('/sys/class/net')
        if (devices / sensor / 'phy80211').resolve() == (devices / wan / 'phy80211').resolve():
            sys.exit('AP and WAN must use separate radios.')
        links = json.loads(subprocess.check_output(
            ['ip', '-j', '-4', 'address', 'show', 'dev', wan], timeout=3))
        for link in links:
            for row in link['addr_info']:
                if ipaddress.IPv4Interface((row['local'], row['prefixlen'])).network.overlaps(net):
                    sys.exit('WAN and sensor AP subnets overlap. Choose a separate SENSOR_SUBNET and SENSOR_IP.')
    print(sensor)
    print(f'{address}/{net.prefixlen}')
    print(ssid)
except (OSError, ValueError, KeyError, TypeError, subprocess.SubprocessError):
    sys.exit('Cannot validate AP settings. Check network profile, WAN interface, sensor interface and addresses.')
PY
)
mapfile -t settings <<< "$settings"
iface=${settings[0]}
address=${settings[1]}
ssid=${settings[2]}
[[ -d /sys/class/net/$iface ]] || { echo 'Interface missing' >&2; exit 2; }
[[ -e /sys/class/net/$iface/phy80211 ]] || { echo 'No wireless PHY: check RTL8188EUS driver/firmware' >&2; exit 1; }
phy=$(basename "$(readlink -f "/sys/class/net/$iface/phy80211")")
capabilities=$(iw phy "$phy" info) || { echo 'Cannot inspect adapter PHY: check iw and driver/firmware' >&2; exit 1; }
grep -Eq '^[[:space:]]+\* AP[[:space:]]*$' <<< "$capabilities" || { echo 'Configured USB adapter/driver lacks AP mode; use a verified AP-capable adapter' >&2; exit 1; }
if nmcli -g NAME connection show | grep -Fxq pi-gateway-ap; then
    echo 'pi-gateway-ap already exists. Inspect it with nmcli before changing it.' >&2
    exit 1
fi
mac=$(cat "/sys/class/net/$iface/address")
nmcli connection add type wifi ifname "$iface" con-name pi-gateway-ap ssid "$ssid" \
    802-11-wireless.mode ap 802-11-wireless.band bg 802-11-wireless.mac-address "$mac" \
    ipv4.method shared ipv4.addresses "$address" ipv4.never-default yes \
    ipv6.method disabled connection.autoconnect yes \
    wifi-sec.key-mgmt wpa-psk wifi-sec.psk-flags 2
echo 'At the nmcli prompt use the same AP password as ESP_SETUP_GATEWAY_PASSWORD in gateway.env.'
if ! nmcli --ask connection up pi-gateway-ap; then
    echo 'AP activation failed. Inspect journalctl -u NetworkManager and the adapter driver.' >&2
    exit 1
fi
echo 'Password was not saved by this script. Use sudo nmtui to save it privately for boot.'
echo 'This AP does not supply an Internet uplink. Configure a separate verified WAN connection if needed.'
