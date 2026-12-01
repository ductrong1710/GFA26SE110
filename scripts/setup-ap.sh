#!/bin/bash
# Run on the grounded Pi from a separate management connection.
set -euo pipefail
if [[ $# != 2 || $1 != --grounded ]]; then
    echo 'Usage: sudo bash setup-ap.sh --grounded /etc/pi-gateway/gateway.json' >&2
    exit 2
fi
[[ $EUID == 0 ]] || { echo 'Root privileges required' >&2; exit 2; }
for tool in iw nmcli python3; do
    command -v "$tool" >/dev/null || { echo "Missing required tool: $tool" >&2; exit 1; }
done
# Read only network settings; provisioning the AP does not need Backend secrets.
settings=$(python3 - "$2" <<'PY'
import ipaddress, json, os, re, sys
try:
    with open(sys.argv[1], encoding='utf-8') as stream:
        cfg = json.load(stream)
    for key in ('network_profile', 'sensor_interface', 'sensor_ip', 'sensor_subnet', 'tello_interface', 'wan_interface'):
        if key.upper() in os.environ:
            cfg[key] = os.environ[key.upper()] or None
    sensor, tello = cfg['sensor_interface'], cfg['tello_interface']
    if not all(isinstance(name, str) and re.fullmatch(r'[a-zA-Z0-9_.-]{1,15}', name) for name in (sensor, tello)):
        raise ValueError('invalid interface name')
    if sensor == tello or sensor == cfg.get('wan_interface'):
        raise ValueError('AP requires an exclusive sensor interface; never reconfigure Tello or shared WAN')
    if cfg.get('network_profile') not in (None, 'two_interface_offline', 'full_online'):
        raise ValueError('shared infrastructure uses its external AP; do not create a Pi AP')
    net = ipaddress.IPv4Network(cfg['sensor_subnet'])
    address = ipaddress.IPv4Address(cfg['sensor_ip'])
    if (address not in net or address in (net.network_address, net.broadcast_address)
            or net.overlaps(ipaddress.IPv4Network('192.168.10.0/24'))
            or not any(net.subnet_of(ipaddress.IPv4Network(private))
                       for private in ('10.0.0.0/8', '172.16.0.0/12', '192.168.0.0/16'))):
        raise ValueError('invalid private AP address/subnet')
    print(sensor)
    print(f'{address}/{net.prefixlen}')
except (OSError, ValueError, KeyError, TypeError):
    sys.exit('Invalid AP network configuration; check profile, exclusive sensor interface, address and subnet')
PY
)
mapfile -t settings <<< "$settings"
iface=${settings[0]}
address=${settings[1]}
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
nmcli connection add type wifi ifname "$iface" con-name pi-gateway-ap ssid UAV_GATEWAY \
    802-11-wireless.mode ap 802-11-wireless.band bg 802-11-wireless.mac-address "$mac" \
    ipv4.method shared ipv4.addresses "$address" ipv4.never-default yes \
    ipv6.method disabled connection.autoconnect yes \
    wifi-sec.key-mgmt wpa-psk wifi-sec.psk-flags 2
echo 'Enter the AP password at the nmcli prompt. Configure it on ESP32 and sensor nodes.'
if ! nmcli --ask connection up pi-gateway-ap; then
    echo 'AP activation failed. Inspect journalctl -u NetworkManager and the adapter driver. Tello settings were not changed.' >&2
    exit 1
fi
echo 'Password was not saved by this script. Use sudo nmtui to save it privately for boot.'
echo 'This AP does not supply an Internet uplink. Keep the Tello profile never-default.'
