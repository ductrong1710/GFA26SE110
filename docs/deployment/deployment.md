# Ground deployment — Pi 4, OS Lite 64-bit (Phase 2 layout)

The current runtime has no aircraft controller and no capture provider. This runbook is not a record of hardware execution. Use a staging Backend identity and preserve pending data/credentials when updating an existing gateway. Phase12 adds opt-in [offline collection](../api/OFFLINE_COLLECTION.md) and additive SQLite schema3; keep `OFFLINE_COLLECTION_ENABLED=false` until valid Backend readiness/grants can be supplied without bypassing flight authorization.

## Install/update

Phase13 optional CSI camera setup and device permissions: [CAMERA_VIDEO](../api/CAMERA_VIDEO.md) and [camera.conf.example](../../systemd/camera.conf.example). Existing service sandbox hides camera nodes by default. Recording uses a separate explicit ground command with the same private environment; stop service to release the process lock, and restart it for continuous delivery after capture. Camera detection/recording on a physical Pi has not been executed by this task.

Use Raspberry Pi Imager to provision OS Lite 64-bit, a dedicated administrator, SSH public key and management network. Keep independent management access while changing the sensor AP. Transfer the reviewed code or wheel to the Pi using SSH/scp; no deployment was performed by this phase.

```sh
sudo apt update
sudo apt install python3-venv python3-pip ffmpeg iproute2 iw network-manager sqlite3 nftables
# Create once; retain existing account/data on an upgrade.
sudo useradd --system --home-dir /var/lib/pi-gateway --shell /usr/sbin/nologin pi-gateway
sudo install -d -o pi-gateway -g pi-gateway -m 0700 /var/lib/pi-gateway
sudo install -d -m 0755 /opt/pi-gateway /etc/pi-gateway
sudo python3 -m venv /opt/pi-gateway/venv
sudo /opt/pi-gateway/venv/bin/pip install /path/to/gfa26se110_pi_gateway-0.1.0-py3-none-any.whl
# New installation only: do not overwrite an existing private configuration.
sudo install -m 0644 config/gateway.example.json /etc/pi-gateway/gateway.json
sudo install -m 0600 .env.example /etc/pi-gateway/gateway.env
sudoedit /etc/pi-gateway/gateway.json
sudoedit /etc/pi-gateway/gateway.env
# Complete the two-adapter setup below before starting gateway.service.
sudo install -m 0644 systemd/gateway.service /etc/systemd/system/gateway.service
sudo systemctl daemon-reload
sudo systemctl enable --now gateway.service
sudo systemctl status gateway.service
sudo journalctl -u gateway.service -f
```

Before upgrading, stop service and use the existing `backup /absolute/new.db` command through the same environment/service user to create a consistent SQLite backup. Check `PRAGMA integrity_check` on the backup. Preserve finalized files and private configuration separately. Never copy only a live DB file without its WAL or clear recovery/outbox rows. Phase 2 moves SQL files into gateway/storage/migrations without changing their content or SQLite schema; rollback still needs a verified backup and explicit operator review, not automatic flight resumption.

Keep `DRY_RUN=true`, `GROUND_TEST_MODE=true`, `media_contract_enabled=false`. Neither disabling safe flags nor owner approval can enable an aircraft. Do not alter the systemd lifetime/isolation just to enable removed SDK functionality. The existing unit uses private data directory, restricted device access and capabilities for bound networking/HTTP80. Serial GPS needs the existing `systemd/gps.conf.example` drop-in adapted to the actual tty; UDP does not.

## Network and configuration

Inspect `ip link`, `iw dev`, interface permanent MAC and its own PHY AP capability. Example wlan1 is a placeholder, not a guaranteed adapter name. Sensor identity is verified by token/code/farm/zone, not SSID. Keep DHCP on one service only.

| NETWORK_PROFILE | Sensor network | WAN |
|---|---|---|
| sensor_offline | Dedicated Pi AP | Empty WAN_INTERFACE and WAN_IP. Registration and retained queue only |
| full_online (example) | Dedicated Pi AP | Separate uplink with WAN_IP=auto or a fixed IPv4 address |
| shared_infrastructure | Existing router; Pi and nodes on same LAN | Same sensor/WAN interface **and** address |

No profile requires a Tello interface, aircraft address or third adapter. Configure sensor_interface/sensor_ip/sensor_subnet and matching SENSOR_* overrides; full_online additionally requires WAN_INTERFACE/WAN_IP. Shared infrastructure requires ESP8266 firmware's gateway address and GPS peer address to match the Pi, not the router DHCP gateway. The sensor AP alone does not provide an Internet uplink.

### Two-adapter setup

1. Keep an independent management connection. Check `iw dev` and `nmcli device status`. Use two distinct radios. Connect the uplink once with `sudo nmcli --ask device wifi connect "YOUR_UPLINK_SSID" ifname wlan0` if it is not already connected. NetworkManager owns its credentials and DHCP. Check `ip -4 address show dev wlan0` and `ip -4 route`. If the WAN covers 192.168.4.0/24, choose a different private sensor subnet and update the sensor IP, ESP setup and any enabled UDP GPS bind address together.
2. Edit the existing private files on upgrades. The examples contain placeholder gateway and node identities. Set the actual HTTPS Backend origin, gateway ID, gateway code and private GATEWAY_API_KEY. For managed pre-acceptance testing follow the [MF01 flags and node configuration](../../README.md#mf01-installation-ground-test-backend-21-testing-only). Networking alone does not enable enrollment or authorize collection.
3. Match the network fields in `gateway.json` and `gateway.env`. The script reads JSON, an adjacent `.env`, adjacent `gateway.env` and process overrides in increasing precedence. Use plain assignments or quote a literal SSID with spaces. Use the same environment for diagnostics. Avoid stale project-root `.env` overrides during local runs.

```dotenv
NETWORK_PROFILE=full_online
WAN_INTERFACE=wlan0
WAN_IP=auto
SENSOR_INTERFACE=wlan1
SENSOR_IP=192.168.4.1
SENSOR_SUBNET=192.168.4.0/24
ESP_SETUP_GATEWAY_SSID=UAV_GATEWAY
```

4. Set `ESP_SETUP_GATEWAY_PASSWORD` in the private `gateway.env` to the actual AP password (8–63 printable ASCII characters). The AP script and Quick Setup use `ESP_SETUP_GATEWAY_SSID` with JSON `setup_gateway_ssid` as fallback. Quick Setup uses `http://192.168.4.1` for the example Pi sensor IP. The ESP's temporary setup network is separate.
5. From the checkout on the grounded Pi run `sudo bash scripts/setup-ap.sh --grounded /etc/pi-gateway/gateway.json`. Enter the same AP password at the NetworkManager prompt. Use `sudo nmtui` to save it privately for reboot. The script creates the 2.4 GHz `pi-gateway-ap` profile with IPv4 sharing and `never-default`. Review forwarding/firewall policy. Existing profiles and shared infrastructure are left untouched. Inspect existing AP settings manually before changing them.
6. Verify `ip -4 address show dev wlan1`, `ip -4 route` and `nmcli connection show --active`. Enable the service as above or restart it after configuration changes. Run a diagnostic with the same private environment on a staging Pi. This sends a real heartbeat when routes are valid.

```sh
sudo systemd-run --wait --pipe --collect --uid=pi-gateway \
  -p EnvironmentFile=/etc/pi-gateway/gateway.env -p WorkingDirectory=/opt/pi-gateway \
  /opt/pi-gateway/venv/bin/python -m gateway.main --config /etc/pi-gateway/gateway.json diagnose
```

Expect `wan.mode=auto`, the current uplink IPv4 in `wan.source`, sensor, WAN and Backend status `OK`, and `launchConnectivity=BLOCKED`. Renew DHCP or reconnect the uplink during a grounded lab check. Confirm the next request uses the new source without a service restart. Verify an ESP can join the AP after reboot.

Automatic addressing requires one usable IPv4 on the configured WAN. A missing lease, overlapping network, ambiguous addresses or a route through a different adapter blocks Backend requests. Pending records remain queued. Check the address and routing diagnostics before retrying. If the uplink intentionally has multiple addresses, configure its exact source IPv4. Preserve an existing fixed WAN_IP when required.

Do not blindly carry a legacy Tello NetworkManager connection into the new layout. Inspect and disable its autoconnect manually after preserving the management connection; application code does not modify installed OS profiles. The old JSON keys tello_interface/tello_ip/battery_min are ignored with deprecation warnings. `two_interface_offline` is accepted as an alias for sensor_offline. No secret migration is needed. Legacy GPS correction keys are ignored; GPS quality/receiver settings remain.

The gateway reads literal `.env` in the project and beside JSON, then process environment overrides them. For service, use EnvironmentFile with private 0600 ownership. Provision GATEWAY_API_KEY, any manual node credentials and optional separate GPS_SHARED_SECRET privately. Use an HTTPS Backend origin without `/api`. Keep credentials out of URLs and repository files.

Restrict incoming TCP80 to the sensor subnet/interface and SSH to the management network; allow UDP5005 only if authenticated GPS is enabled. Review existing nftables rules rather than overwriting the host firewall or locking out SSH. Retired SDK/video ports need no openings. Diagnostic route checks bind intended source/interface before sending credentials; no automatic Wi-Fi switching occurs.

## Ground checks

Run tests/simulate/dry-run with the venv interpreter first; these are host mocks, not hardware acceptance. `diagnose` must run with the same configuration/environment as service. Its exit code describes ground connectivity; `launchConnectivity` is always BLOCKED. An offline profile can be AVAILABLE for local connectivity while Backend is NOT_CHECKED; it cannot authorize new operational collection. Configure explicit sourceGatewayId/boardType mapping and online WAN for Phase 8 (see [collection targets](../api/COLLECTION_TARGETS.md)). A failed online route does not erase the local queue. `bench` reports AIRCRAFT_CONTROLLER_NOT_CONFIGURED without contacting an aircraft. `gps-status` is optional and uses a real receiver only when explicitly configured.

Stop service before bench/gps-status/cancel/retry-held because they share its process lock. For private one-shot diagnostics, run through a systemd transient unit with the same user, EnvironmentFile, working directory, required capabilities and data directory; do not print the environment or source an untrusted file as shell code. After fixing held delivery causes, retry the original outbox entry, then resume service.

`flight ID --confirm 'FLY ID'` always exits 2. Existing uncertain intent stays RECOVERY_REQUIRED; a typed LANDED confirmation cannot replace controller evidence. Preserve it for explicit reconciliation. `bench --video-mission ID` has no capture source; use video fixtures for storage validation, not a production SQLite edit to invent recordVideo permission. Finalized legacy clips remain retrievable as documented in [video contract](../api/video-contract.md#manual-mf-02-handoff).

Use [hardware checklist](../hardware/hardware-checklist.md) for Pi/ESP8266/GPS/WAN/power-loss verification. Phase13 CSI capture setup and its remaining hardware checks are documented in [CAMERA_VIDEO](../api/CAMERA_VIDEO.md). Replacement aircraft integration remains unavailable.

For source upgrades from the flat package, install the newly built wheel with pip instead of overlay-copying gateway/*.py. Verify the wheel has feature packages and storage/migrations and no old backend.py/storage.py/video.py modules; module/package collisions can mask the new code. Keep the same private environment, JSON and data directory. No OS network or systemd change is required by the refactor.


## MF01 installation on a remote database

Check `timedatectl show -p NTPSynchronized` for `yes` before testing. A Pi can
reach the Backend by IP even when DNS for NTP is unavailable. Check the WAN
profile with `nmcli -g IP4.DNS device show wlan1` (use the actual WAN interface).

With `INSTALLATION_GROUND_TEST_ENABLED=true`, the WAN client budgets 20 seconds
per exchange, including route validation. Ground session requests and the
installation bootstrap reconcile request can wait up to 50 seconds for the
installation transaction lock and response. Other modes retain the 4-second
WAN limit. Sensor HTTP still uses 2 seconds.

With managed setup and installation testing enabled, the service runs separate
heartbeat and enrollment workers. It schedules target refreshes every 20 seconds
from the start of the previous request, without overlapping them.
While the local session is RUNNING or SYNCING the main worker prioritizes
delivery and receipts. Background publishing and provisioning resume when it
closes. A failed refresh never extends the 60-second lease. The Pi
checks the current registration and credentials before each sensor request.
If a test remains pending, check the device clock, the last authenticated ESP
heartbeat and the test session deadline before starting another attempt.

If Quick Setup is available but a node cannot register, compare its device code,
node ID, Farm and Zone with the assigned bootstrap. For a mismatch, keep the old
queue and keys with their original scope. Follow the supervised reassignment
procedure before reusing a board. Never copy a managed node store across farms.

## Optional ground mission execution

The [Phase 2 checklist](../api/GROUND_COLLECTION.md#hardware-deployment-checklist-and-evidence-limits)
requires an online profile and matching Backend schema/API before setting
GROUND_COLLECTION_ENABLED=true. This flag defaults false, does not enable UAV
control and rejects offline grant mode. Keep DRY_RUN=true and GROUND_TEST_MODE=true;
Sensor HTTP is real when service runs. Back up SQLite before the additive schema4
upgrade. Do not deploy this patch directly to hardware without verifying the
checklist against the assigned gateway and dedicated test farm.
