# Raspberry Pi deployment and SSH

Hardware execution is NOT TESTED. The Raspberry Pi is the ground control station. Only the ESP32, GPS, suitable supply and wiring go on Tello; payload, balance, power, range and flight time require manual measurement. Automated tests use mocks/loopback and cannot validate a real adapter or aircraft.

## OS and administration

Use Raspberry Pi Imager to install Raspberry Pi OS Lite 64-bit. In customization set hostname `uav-gateway`, a dedicated administrator login, SSH public-key access and the management network. Boot with a stable power supply. Connect through `ssh <admin>@uav-gateway.local`. Record the Pi's IP if mDNS is unavailable. From a Windows laptop, use OpenSSH and `scp` to transfer the source or a built wheel.

```sh
sudo apt update
sudo apt install python3-venv python3-pip ffmpeg iw network-manager sqlite3 nftables git
sudo useradd --system --home-dir /var/lib/pi-gateway --shell /usr/sbin/nologin pi-gateway
sudo install -d -o pi-gateway -g pi-gateway -m 0700 /var/lib/pi-gateway
sudo install -d -m 0755 /opt/pi-gateway /etc/pi-gateway
sudo python3 -m venv /opt/pi-gateway/venv
sudo /opt/pi-gateway/venv/bin/pip install /path/to/RaspberryPi
sudo install -m 0644 config/gateway.example.json /etc/pi-gateway/gateway.json
sudo install -m 0600 .env.example /etc/pi-gateway/gateway.env
sudoedit /etc/pi-gateway/gateway.json
sudoedit /etc/pi-gateway/gateway.env
sudo install -m 0644 systemd/gateway.service /etc/systemd/system/gateway.service
sudo systemctl daemon-reload
sudo systemctl enable --now gateway.service
```

Fill API key and sensor tokens through the private environment file. Configure gateway/UAV IDs, trusted farm/zone IDs and actual network source IPs. Keep `DRY_RUN=true` and `GROUND_TEST_MODE=true` during installation. Local commands read the project `.env`, then `.env` beside the selected JSON; process environment overrides both and matching JSON settings. Copy `.env.example` locally and restrict its permissions; it is ignored by Git. Values are literal without shell expansion. For foreground administration, use a root-owned launcher or `systemd-run` with the same private `EnvironmentFile` as the service. Never paste secrets into shell history or command-line arguments.

## Network profiles

Inspect `ip link`, `iw dev`, and `iw list`. Verify AP support on the USB adapter's own phy. Match interfaces by permanent MAC through NetworkManager profiles or `.link` files, then use those names in JSON. The labels wlan0/wlan1 in the example require verification on the specific Pi.

With the aircraft physically grounded and a separate management connection, run `sudo bash scripts/setup-ap.sh --grounded /etc/pi-gateway/gateway.json`. The script reads network fields from JSON (matching process environment variables override them), validates an exclusive sensor interface and private subnet, and checks that interface's own PHY for AP mode before creating a profile. It does not read the private gateway environment file; keep the JSON network fields consistent with service overrides. It refuses shared infrastructure, an existing `pi-gateway-ap` profile, missing wireless PHY or unsupported AP mode. RTL8188EUS chipset identification alone is not proof that the installed driver supports AP mode. Inspect `journalctl -u NetworkManager` if activation fails; use a verified AP-capable adapter when necessary.

The Pi AP uses SSID `UAV_GATEWAY`, the configured address/subnet (default `192.168.4.1/24`) and NetworkManager DHCP sharing. Configure WPA2 credentials privately with `sudo nmtui` for boot persistence and use the same credentials on ESP32 and ESP8266. Verify both obtain addresses and can reach the Pi. Avoid running a second DHCP server on the same interface. Neither setup nor diagnostics changes the Tello profile or switches radios during flight.

The default matches the existing ESP8266 gateway address. If using another subnet, change the Pi JSON (`sensor_ip`, `sensor_subnet`, `gps.bind_host`), ESP32 Pi address and ESP8266 configured gateway address together before bringing up the profile. Sensor discovery does not automatically replace a fixed firmware gateway address.

Create a Tello Wi-Fi profile on the integrated adapter with `sudo nmtui`. Set its MAC restriction, IPv4 `never-default=yes`, IPv6 disabled and automatic reconnection only to the Tello profile during flight operations. Set the actual acquired Tello-facing IP in configuration. Verify `ip route get 192.168.10.1 from <tello_ip>` reports the configured interface.

Set `network_profile` explicitly in JSON or `NETWORK_PROFILE` in the environment. Existing configurations without this key infer their existing valid layout for compatibility. New examples use `two_interface_offline`; GPS stays disabled and both ground safety flags remain true.

| Profile | Sensor/GPS network | Tello | WAN |
| --- | --- | --- | --- |
| `two_interface_offline` | Pi AP, e.g. `wlan1`, `192.168.4.1/24` | Exclusive `wlan0`, `192.168.10.2` | `wan_interface: null`, `wan_ip: null` |
| `full_online` | Same Pi AP | Exclusive Tello interface | Third independent verified interface, e.g. USB Ethernet/tethering `usb0`, actual source address |
| `shared_infrastructure` | External router/hotspot; Pi, ESP32 and sensors share its LAN | Exclusive second interface | Same interface **and address** as the Pi sensor LAN; actual router Internet route required |

For full online mode, change `network_profile` to `full_online`, `wan_interface` to the actual third interface and `wan_ip` to its assigned address (example `usb0`, `192.168.42.2`; verify it, do not copy blindly). Keep its subnet separate from both AP and Tello networks. Configure its default Internet route; Tello must never provide a default route. Two existing Wi-Fi adapters do not supply a third uplink. USB hub/power and tethering compatibility need hardware verification.

Shared infrastructure is supported only when the network is configured for it. Set `network_profile: "shared_infrastructure"`, assign the Pi a stable LAN address, and set sensor/WAN to that same interface/address; set `sensor_subnet` and `gps.bind_host` accordingly. Configure the existing ESP8266 gateway address to that Pi address and its Wi-Fi credentials to the external router. Configure ESP32 similarly. A router DHCP gateway address is not the Pi registration address. Disable client isolation and allow peer access to Pi TCP80/UDP5005. Verify actual registration, sensor HTTP exchanges and Backend route. This profile does not assume AP/station coexistence and must not run the Pi AP setup script.

Configure `SENSOR_INTERFACE`, `SENSOR_IP`, `SENSOR_SUBNET`, `TELLO_INTERFACE`, `TELLO_IP`, `WAN_INTERFACE` and `WAN_IP` consistently in JSON and environment. Empty WAN environment values mean null; `.env.example` explicitly selects offline mode. In offline mode, Backend HTTP fails before DNS or network traffic. Sensor requests still bind to the sensor interface and measurements remain in the existing SQLite outbox. To restore synchronization, while grounded configure and verify an online profile, update the private environment overrides, and restart the service. Pending records keep their identity and retry through the existing authenticated synchronization worker.

Without a verified WAN route, use ground collection only while the integrated radio is connected to Tello. GPS and Tello ground diagnostics do not require Internet, but fresh GPS UTC validation requires a correctly synchronized Pi clock (synchronize before disconnecting or use a verified clock source). Downloading or approving beforehand does not replace the live launch handshake: scheduled flight needs a working WAN path throughout ready/consume. Offline sensor collection continues even with a downloaded schedule. Automatic radio switching is not implemented. Never release the Tello link while landing is uncertain.

Because the Pi remains on the ground, its Wi-Fi coverage must reach the real ESP8266 nodes. The aircraft reaching a waypoint does not bring the Pi radio closer to a sensor. Validate Pi-to-sensor range and real save-before-ACK exchanges at each deployment location; collection cannot be claimed from aircraft position alone.

Apply host firewall rules appropriate to the site's existing policy. Permit TCP80 and UDP5005 only from the configured sensor subnet on the configured sensor interface, UDP67 for DHCP there in AP profiles, UDP8889/8890/11111 only from `192.168.10.1` on the Tello interface, and SSH only from the management subnet. Permit established replies, loopback and required WAN DNS/HTTPS. Block sensor-to-Tello forwarding and unsolicited WAN access to gateway APIs. Do not forward the GPS port from the Internet. Validate rules with `nft -c -f <rules>` before loading them. No script changes firewall or SSH policy automatically.

Example rules to integrate into the site's existing input chain (substitute verified names/subnet; these are not a complete firewall):

```nft
iifname "wlan1" ip saddr 192.168.4.0/24 ip daddr 192.168.4.1 udp dport 5005 accept
udp dport 5005 drop
iifname "wlan1" ip saddr 192.168.4.0/24 ip daddr 192.168.4.1 tcp dport 80 accept
iifname "wlan0" ip saddr 192.168.10.1 udp dport { 8889, 8890, 11111 } accept
```

## Aircraft GPS over UDP

Use `config/gateway.udp.example.json` as a starting point; it selects `source: "UAV_LINK"` and `transport: "udp"` but keeps GPS disabled. Provision a separate random ASCII GPS secret privately on Pi (`GPS_SHARED_SECRET` in the 0600 environment file) and ESP32 (`Secrets.h`, ignored by Git). Do not reuse the Pi Backend API key or sensor token. Pi remains the registered Gateway; do not create a second Backend identity for ESP32.

Set `GPS_SOURCE=UAV_LINK`, `GPS_TRANSPORT=udp`, `GPS_ENABLED=true`, `GPS_BIND_HOST=192.168.4.1`, `GPS_UDP_PORT=5005`, `GPS_DEVICE_ID=UAV-GPS-01` and `GPS_SECRET_ENV=GPS_SHARED_SECRET`. When copying `.env.example`, change its serial/GATEWAY values too: environment overrides the UDP JSON. Bind address must equal the private sensor interface address. Ports 80, 8889, 8890 and 11111 are reserved. The device ID is the single allowed peripheral identity. See [gps-udp-protocol.md](gps-udp-protocol.md) for HMAC signing, fresh sessions and replay rejection.

UDP needs no `/dev/serial0`, GPIO UART, pyserial or `dialout` group. Keep `PrivateDevices=true` and do not install `systemd/gps.conf.example` for UDP; remove only that optional serial drop-in if previously installed, then run `sudo systemctl daemon-reload` and restart while grounded. Serial deployments retain `GPS_TRANSPORT=serial`, `/dev/serial0` and their verified device-specific drop-in. Boot starts the enabled UDP receiver in ground mode; reconnection never launches the aircraft. Existing GPS quality thresholds and origin/heading calibration remain required.

## Commands through SSH

```sh
systemctl status gateway.service
journalctl -u gateway.service -n 100 --no-pager
sudo systemctl restart gateway.service
sudo systemctl stop gateway.service
sudo systemctl disable gateway.service
/opt/pi-gateway/venv/bin/python -m gateway.main simulate
/opt/pi-gateway/venv/bin/python -m gateway.main dry-run
```

With the same private environment as the service, run `python -m gateway.main --config /etc/pi-gateway/gateway.json diagnose`, or `bash scripts/check-network.sh /etc/pi-gateway/gateway.json`. The wrapper uses `/opt/pi-gateway/venv/bin/python`; override `PI_GATEWAY_PYTHON` only for a different installed venv. It reads all three interface names and addresses from JSON and sends only the authenticated heartbeat (updates Backend presence). It creates no local database and sends no Tello command. It may run while the service is active. Exit 1 means a connection check failed, not that offline collection is forbidden.

`ADDRESS_MISSING`: inspect `ip -4 address show dev <interface>`, DHCP lease/static address and JSON source IP. `INTERFACE_UNAVAILABLE`: inspect adapter/interface naming and iproute2. `ROUTE_MISMATCH`: inspect `ip -4 route get <destination> from <configured-source>` and Tello `never-default`. `DNS_UNAVAILABLE`: correct WAN resolver. `HTTP_401/403`: correct provisioned gateway identity/key/active status. `UNREACHABLE`: inspect WAN, TLS certificate and deployed API. An OK sensor route does not confirm DHCP leases or a sensor response: inspect NetworkManager logs and actual registration. An OK Tello route still requires ground SDK/telemetry checks. `AVAILABLE` is connectivity only, never launch permission.

The systemd service always forces ground mode. Bench and explicit flight commands share an OS process lock with the service. Stop the service before either command. A foreground command needs the same private environment and permission to bind TCP80 and the Tello interface. Use a transient systemd unit with `User=pi-gateway`, `EnvironmentFile=/etc/pi-gateway/gateway.env`, `AmbientCapabilities=CAP_NET_BIND_SERVICE CAP_NET_RAW`, and `WorkingDirectory=/opt/pi-gateway`. For a bench check execute `python -m gateway.main --config /etc/pi-gateway/gateway.json bench` through that unit.

An explicit flight command is `flight <mission_id> --confirm 'FLY <mission_id>'`. It also requires `DRY_RUN=false`, `GROUND_TEST_MODE=false`, a verified clear area and aircraft, and current owner approval in the Web launch workflow. It waits for matching Backend readiness and consumes once. Return both flags to true after testing. The hardware checklist must be completed before using this command on an aircraft. See [gps.md](gps.md) for UART/quality settings, approach radius and source mounting. `GPS_SOURCE=GATEWAY` reports ground position only and cannot correct aircraft motion. The mock `dry-run` command needs no credentials and does not use physical aircraft hardware.

After physical inspection of a recovered aircraft, `reconcile <mission_id> --confirm 'LANDED <mission_id>'` also requires fresh stable ground telemetry. It retains audit history and queues cancellation, valid whether the ambiguous launch reached the Backend or not. Resume the ordinary service to acknowledge cancellation before synchronizing retained data.

Ground camera testing uses `bench --video-mission <mission_id> --seconds 10` through the same privileged launcher. The mission must already be persisted and explicitly contain `recordVideo=true`; missing/false flags refuse recording. Duration is bounded to1–30 seconds, ground mode is forced and no launch request is sent. The audited production Backend does not yet emit this flag; enable it only through the agreed extension or a bench fixture. The host-only synthetic test `python -m pytest tests/test_video_ffmpeg.py -q` needs FFmpeg/ffprobe on PATH and never contacts an aircraft.

## Updates and data recovery

Stop service after confirmed landing. Use `backup /absolute/new-backup.db` to create a consistent SQLite backup. Copy the backup and finalized video directory to another machine. Verify `sqlite3 backup.db 'PRAGMA integrity_check;'` returns `ok`. Keep the original database, WAL and SHM together when collecting a stopped database for forensic recovery. Never copy only the live database file as a backup.

Update using a reviewed Git commit or transfer a wheel with `scp`. Install it into the existing venv, restart and inspect logs. Future schema versions are refused by older gateway builds. Test rollback with a separately verified backup rather than downgrading an active database.

Disk quota prevents new collection before sensor ACK. Archive verified uploaded video to free space. Keep rejected records and ambiguous telemetry for diagnosis. `retry-held <outbox_id>` re-enables the unchanged batch after credentials, channel mapping or backend scope have been corrected. A changed batch payload requires a new identity and explicit reconciliation, never an overwrite of the persisted request.

Raspberry Pi primary documentation covers [network configuration](https://www.raspberrypi.com/documentation/computers/configuration.html) and [remote access](https://www.raspberrypi.com/documentation/computers/remote-access.html).

Follow [mf02-handoff.md](mf02-handoff.md) for separate test identities, staged cutover and rollback to ESP32. Follow [video-contract.md](video-contract.md#manual-mf-02-handoff) to retrieve a finalized MP4 for operator upload.
