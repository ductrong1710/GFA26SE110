# Ground deployment — Pi 4, OS Lite 64-bit (Phase 2 layout)

The current runtime has no aircraft controller and no capture provider. This runbook is not a record of hardware execution. Use a staging Backend identity and preserve pending data/credentials when updating an existing gateway. Phase12 adds opt-in [offline collection](../api/OFFLINE_COLLECTION.md) and additive SQLite schema3; keep `OFFLINE_COLLECTION_ENABLED=false` until valid Backend readiness/grants can be supplied without bypassing flight authorization.

## Install/update

Phase13 optional CSI camera setup and device permissions: [CAMERA_VIDEO](../api/CAMERA_VIDEO.md) and [camera.conf.example](../../systemd/camera.conf.example). Existing service sandbox hides camera nodes by default. Recording uses a separate explicit ground command with the same private environment; stop service to release the process lock, and restart it for continuous delivery after capture. Camera detection/recording on a physical Pi has not been executed by this task.

Use Raspberry Pi Imager to provision OS Lite 64-bit, a dedicated administrator, SSH public key and management network. Keep independent management access while changing the sensor AP. Transfer the reviewed code or wheel to the Pi using SSH/scp; no deployment was performed by this phase.

```sh
sudo apt update
sudo apt install python3-venv python3-pip ffmpeg iw network-manager sqlite3 nftables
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
| sensor_offline (default) | Dedicated Pi AP | WAN_INTERFACE/WAN_IP empty/null; registration and retained queue only, new collection blocked |
| full_online | Dedicated Pi AP | Separate interface with actual source IP and routed Internet |
| shared_infrastructure | Existing router; Pi and nodes on same LAN | Same sensor/WAN interface **and** address |

No profile requires a Tello interface, aircraft address or third adapter. Configure sensor_interface/sensor_ip/sensor_subnet and matching SENSOR_* overrides; full_online additionally requires WAN_INTERFACE/WAN_IP. Shared infrastructure requires ESP8266 firmware's gateway address and GPS peer address to match the Pi, not the router DHCP gateway. The sensor AP alone does not provide an Internet uplink.

`setup-ap.sh --grounded /etc/pi-gateway/gateway.json` creates only the named sensor AP, with `never-default` and WPA2 password entry through nmcli. It refuses shared infrastructure or an existing profile; inspect those manually. JSON plus matching process environment determine network settings; the script does not load gateway.env/.env. Keep them consistent with service overrides. It changes host networking: run only on the intended Pi with an independent management connection. This phase did not execute it.

Do not blindly carry a legacy Tello NetworkManager connection into the new layout. Inspect and disable its autoconnect manually after preserving the management connection; application code does not modify installed OS profiles. The old JSON keys tello_interface/tello_ip/battery_min are ignored with deprecation warnings. `two_interface_offline` is accepted as an alias for sensor_offline. No secret migration is needed. Legacy GPS correction keys are ignored; GPS quality/receiver settings remain.

The gateway reads literal `.env` in the project and beside JSON, then process environment overrides them. For service, use EnvironmentFile with private 0600 ownership. GATEWAY_API_KEY, SENSOR_001_TOKEN and optional separate GPS_SHARED_SECRET must be provisioned privately. Keep Backend origin HTTPS without `/api`; never put credentials into URLs or repository files.

Restrict incoming TCP80 to the sensor subnet/interface and SSH to the management network; allow UDP5005 only if authenticated GPS is enabled. Review existing nftables rules rather than overwriting the host firewall or locking out SSH. Retired SDK/video ports need no openings. Diagnostic route checks bind intended source/interface before sending credentials; no automatic Wi-Fi switching occurs.

## Ground checks

Run tests/simulate/dry-run with the venv interpreter first; these are host mocks, not hardware acceptance. `diagnose` must run with the same configuration/environment as service. Its exit code describes ground connectivity; `launchConnectivity` is always BLOCKED. An offline profile can be AVAILABLE for local connectivity while Backend is NOT_CHECKED; it cannot authorize new operational collection. Configure explicit sourceGatewayId/boardType mapping and online WAN for Phase 8 (see [collection targets](../api/COLLECTION_TARGETS.md)). A failed online route does not erase the local queue. `bench` reports AIRCRAFT_CONTROLLER_NOT_CONFIGURED without contacting an aircraft. `gps-status` is optional and uses a real receiver only when explicitly configured.

Stop service before bench/gps-status/cancel/retry-held because they share its process lock. For private one-shot diagnostics, run through a systemd transient unit with the same user, EnvironmentFile, working directory, required capabilities and data directory; do not print the environment or source an untrusted file as shell code. After fixing held delivery causes, retry the original outbox entry, then resume service.

`flight ID --confirm 'FLY ID'` always exits 2. Existing uncertain intent stays RECOVERY_REQUIRED; a typed LANDED confirmation cannot replace controller evidence. Preserve it for explicit reconciliation. `bench --video-mission ID` has no capture source; use video fixtures for storage validation, not a production SQLite edit to invent recordVideo permission. Finalized legacy clips remain retrievable as documented in [video contract](../api/video-contract.md#manual-mf-02-handoff).

Use [hardware checklist](../hardware/hardware-checklist.md) for Pi/ESP8266/GPS/WAN/power-loss verification. Phase13 CSI capture setup and its remaining hardware checks are documented in [CAMERA_VIDEO](../api/CAMERA_VIDEO.md). Replacement aircraft integration remains unavailable.

For source upgrades from the flat package, install the newly built wheel with pip instead of overlay-copying gateway/*.py. Verify the wheel has feature packages and storage/migrations and no old backend.py/storage.py/video.py modules; module/package collisions can mask the new code. Keep the same private environment, JSON and data directory. No OS network or systemd change is required by the refactor.


## Optional ground mission execution

The [Phase 2 checklist](../api/GROUND_COLLECTION.md#hardware-deployment-checklist-and-evidence-limits)
requires an online profile and matching Backend schema/API before setting
GROUND_COLLECTION_ENABLED=true. This flag defaults false, does not enable UAV
control and rejects offline grant mode. Keep DRY_RUN=true and GROUND_TEST_MODE=true;
Sensor HTTP is real when service runs. Back up SQLite before the additive schema4
upgrade. Do not deploy this patch directly to hardware without verifying the
checklist against the assigned gateway and dedicated test farm.
