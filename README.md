# Raspberry Pi sensor gateway

Ground gateway for GFA26SE110, branch `pi`, with code at the repository root. The current hardware target is Raspberry Pi 4 Model B 4 GB running Raspberry Pi OS Lite 64-bit. Runtime uses Python 3.11+, SQLite WAL and bounded HTTP/UDP from the standard library.

**Current scope: Phase 2 Ground Collection missions plus IoT roadmap Phase13 CSI capture/device video, provisioning, dynamic measurements and opt-in offline grants.** DJI Tello SDK, flight correction, route execution and video stream control remain removed. No replacement aircraft controller exists. Flight commands return `AIRCRAFT_CONTROLLER_NOT_CONFIGURED`; neither configuration flags nor an approved Backend plan enable flight. Optional CSI recording uses an explicit ground command and fresh Backend policy; real camera hardware is not yet verified.

Manifest synchronization is disabled by default. [Driver catalog setup and recovery](docs/api/driver-catalog.md) explains authenticated discovery, explicit source mapping and durable retry. Reports never publish trusted releases or authorize sensor collection. Existing installation catalog identifiers are retained.

[Collection targets](docs/api/COLLECTION_TARGETS.md) adds mandatory online authorization before collection and mission preparation. Set the explicit Sensor Gateway mapping and WAN configuration. During WAN loss, registration and existing pending data remain available; new operational collection is blocked. Cached targets do not grant offline permission.

## Two Wi-Fi adapters

The network examples use `full_online`. Connect `wlan0` to the uplink using NetworkManager. `WAN_IP=auto` reads its current IPv4 before each Backend request. The dedicated `wlan1` AP serves ESP8266 nodes at `192.168.4.1/24`. Use separate subnets. Follow the [two-adapter setup and checks](docs/deployment/deployment.md#two-adapter-setup) before starting the service. Existing private environment variables override the JSON example.

## Local verification

[Secure provisioning](docs/api/PROVISIONING_PROTOCOL.md) describes the opt-in relay, signed ESP configuration/ACK, durable retry and separate credential rotation. Existing v1 measurement/channel mappings remain fixed; unsupported desired configurations return an error instead of being reported applied.

```sh
python -m venv .venv
# Linux: .venv/bin/python; Windows: .venv/Scripts/python.exe
python -m pip install -e '.[test]'
python -m pytest -q
python -m gateway.main simulate
python -m gateway.main dry-run
```

Use the venv interpreter for all commands. The demonstrations need no credentials: ephemeral loopback HTTP, mock ESP8266/Backend and temporary SQLite exercise registration, authenticated ground collection, save-before-ACK, WAN outage, immutable batch retry after database reopen and explicit cancellation of a downloaded plan. They do not execute a mission, generate aircraft telemetry or simulate successful flight. Mock Backend acceptance is not proof of compatibility with operational authorization on a deployed Backend.

## Commands

| Command | Current behavior |
|---|---|
| `simulate`, `dry-run` | Ground-only loopback demo; no physical network/device |
| `service` | Sensor registration/collection, heartbeat, plan download, opt-in ground mission execution and durable delivery; no aircraft launch |
| `bench` | Reports controller unavailable without opening an aircraft connection |
| `diagnose` | Checks configured sensor/WAN address, route, AP capability and Backend heartbeat; flight always blocked |
| `gps-status` | Optional receiver position/quality; no aircraft control |
| `status`, `backup /absolute/new.db` | Inspect state or make a consistent SQLite backup |
| `cancel ID --reason TEXT` | Cancel an unconsumed local plan; service sends its persisted result |
| `retry-held ID` | Retry the original held request after fixing its cause |
| `flight ID --confirm 'FLY ID'` | Exit 2 with controller-not-configured before opening Runtime |
| `reconcile ID --confirm 'LANDED ID'` | Retained recovery contract; unavailable controller cannot prove landing, so recovery stays blocked |

Physical ground commands take `--config /etc/pi-gateway/gateway.json` before the command. Stop service before commands sharing its exclusive process lock. Keep `DRY_RUN=true`, `GROUND_TEST_MODE=true` and `media_contract_enabled=false`. `bench --video-mission ID` requires `recordVideo=true` but currently fails with `VIDEO_SOURCE_NOT_CONFIGURED`; there is no CLI capture source.

## Preserved data contracts

- Sensor identity/token/farm/zone checks and SQLite commit before ACK remain unchanged.
- Background samples retain `missionId=null`; explicitly authorized `GROUND_COLLECTION` samples carry their real mission ID. Both retain original measurement identity/time/payload and unresolved time handling.
- Persisted outbox bodies/batch keys remain immutable; each returned identity/index is checked. Rejected data is retained.
- Mission download/revision, launch approval/consume protocol and recovery journal remain; production readiness/consume cannot proceed without a controller. Existing uncertain launch/flight intent is never cleared automatically.
- Pending telemetry/result delivery and video metadata/files/upload sessions remain readable. Additive SQLite migration004 records ground attempt intent; migrations001–003 are unchanged.
- GPS UART and authenticated ESP32 UDP input remain optional, with three-second local GPS logs. They no longer drive aircraft correction.

## Ground Collection missions

Set `ground_collection_enabled: true` (or `GROUND_COLLECTION_ENABLED=true`) only
with an online network profile, current Backend credentials and explicit trusted
ESP8266 mappings. The default remains false. `uav_id` may be null in this mode;
keep `GROUND_TEST_MODE=true`, `DRY_RUN=true`, and offline collection disabled.
These safety flags block aircraft control, not real authorized sensor reads.

The service downloads `GROUND_COLLECTION` plans, acknowledges their revision,
starts through `/ground/start` inside the scheduled window, collects only mission
targets, and completes only after data and attempt ACKs. It resumes ground work
after restart without aircraft recovery. Existing UAV plans remain blocked by
`AIRCRAFT_CONTROLLER_NOT_CONFIGURED`. See [Ground mission contract and deployment
checklist](docs/api/GROUND_COLLECTION.md) for outcomes, recovery and limitations.

## Documentation

- [CSI camera, device upload, deployment and ground verification (Phase13)](docs/api/CAMERA_VIDEO.md). `CAMERA_ENABLED=false` and `media_contract_enabled=false` by default; explicit `camera-status` / `record-video` commands require configured hardware and fresh Backend policy. Service never starts capture or flight by itself.

- [Architecture](docs/architecture/architecture.md) and [safety/recovery](docs/hardware/flight-safety.md)
- [Deployment, configuration and systemd](docs/deployment/deployment.md)
- [GPS receiver](docs/hardware/gps.md) and [UDP wire protocol](docs/api/gps-udp-protocol.md)
- [Sensor contract](docs/api/sensor-contract.md) and [Backend integration](docs/api/backend-integration.md)
- [Compatibility](docs/architecture/compatibility.md) and [video storage/proposed API](docs/api/video-contract.md)
- [Verification](docs/testing/verification.md) and [ground hardware checklist](docs/hardware/hardware-checklist.md)

Earlier handoff reports are preserved with historical banners. Workspace-wide roadmap/progress lives at `D:/Learning/SEP/docs/development/IOT_IMPLEMENTATION_PROGRESS.md`; Phase 1 historical report is `D:/Learning/SEP/docs/development/IOT_PHASE_1_REPORT.md`. Current [Phase 2 refactor report](docs/development/PI_REFACTOR_REPORT.md) and [feature map](docs/architecture/FEATURE_MAP.md) describe the source layout. Backend/Frontend/ESP branches were not edited in this phase.

## Find code by feature

```text
gateway/
  main.py                    # unchanged CLI/module entrypoint
  core/                      # configuration and worker runtime
  backend/                   # device API client, sync/result/telemetry delivery
  sensors/                   # registration, trusted identity, collection and ACK
  missions/                  # validation, lifecycle, durable recovery
  aircraft/                  # explicit unavailable controller boundary
  navigation/                # GPS parser, math and authenticated UDP input
  network/                   # bounded HTTP and Linux route/AP diagnostics
  storage/                   # SQLite WAL and additive SQL migrations
  video/                     # existing media storage/probing/upload queue
mocks/                       # loopback sensor/Backend/GPS/media fixtures
tests/                       # feature suites, helpers, integration and shared fixtures
docs/                        # architecture, api, hardware, deployment, testing, development
```

Use [FEATURE_MAP](docs/architecture/FEATURE_MAP.md) for exact file/test paths. Implementations use explicit feature-module imports; package exports retain common imports such as `from gateway.storage import Store`. Module paths `gateway.config`, `gateway.gps`, `gateway.gps_udp` and `gateway.http` have moved; local scripts must use their mapped locations. There are no sys.modules aliases or parallel legacy implementation files. Config names, CLI/systemd entrypoint, database runtime path and HTTP contracts are unchanged.

Phase11 supports mixed v1/v2 sensor records with current channel/physical-instance authorization and immutable sync batches. See [Dynamic measurements](docs/api/DYNAMIC_MEASUREMENTS.md). Enabling v2 is an explicit firmware1.3.0 configuration choice; it does not grant collection rights.

Phase12 adds opt-in [offline collection with boot-bound grants](docs/api/OFFLINE_COLLECTION.md), frozen evidence and SQLite schema3. Default online behavior remains. Existing migrations001/002 are preserved; migration003 adds grant/evidence storage. A grant never grants flight permission, and real issuance still needs Backend-approved readiness unavailable from the current aircraft boundary.

Run the full test suite from the repository root. A feature can be checked alone, e.g. `python -m pytest tests/navigation -q`. Build a distributable wheel using `python -m pip wheel . --no-deps --wheel-dir dist`. When updating an existing checkout, keep a backup of generated build artifacts outside the project before rebuilding so stale pre-refactor modules cannot enter the wheel. Do not copy a working `.env`, database or venv into a package.


## One-click ESP8266 setup publication

An operator may explicitly publish an installed ESP8266's existing trusted credentials for Administrator Copy on SmartFarm. This is not key generation or rotation. Enable signed provisioning, configure boardType=ESP8266 and the correct sourceGatewayId/farmId/zoneId/token environment variable/separate provisioning secret in trusted_nodes. The node must already be authorized in Backend collection-targets; bootstrap does not bypass installation or entitlement.

Provide `ESP_SETUP_GATEWAY_SSID` and `ESP_SETUP_GATEWAY_PASSWORD` in the protected process environment from the **actual** sensor AP profile. The command does not read NetworkManager automatically or infer sample passwords. Use the same protected environment used by the service; do not put secrets in command arguments, Git or shell history. Gateway URL is `http://` plus configured sensor_ip, where registration listens on port 80.

```sh
python -m gateway.main --config /etc/pi-gateway/gateway.json publish-setup DEVICE_CODE
```

The command checks trusted identity against authenticated GET collection-targets, then PUTs `/api/device/gateways/{id}/sensor-bootstrap/{sourceGatewayId}` using the existing gateway API key over HTTPS. Backend must configure DeviceBootstrap__Directory and persistent Data Protection keys. A generic failure prints no payload/secrets; inspect configuration and scope without enabling HTTP-body logging. A successful response means Backend stored the export, not that ESP hardware is connected. It never modifies trusted_nodes, SQLite, outbox, registration, signed provisioning or ACK.

Publish again before setup and after changing AP credentials/token/signing key. Backend rejects exports older than 24 hours, but cannot detect an out-of-band credential rotation immediately; coordinate rotation explicitly. Administrator opens the installed Sensor Node, Copy configuration; technician pastes into ESP Quick Setup, previews and saves. No GPIO/driver config is included. Validate registration, signed provisioning ACK and actual measurements separately. Hardware end-to-end remains unverified.

### Installation setup before acceptance
For an assigned technician's active installation job, explicitly use:
```sh
python -m gateway.main --config /etc/pi-gateway/gateway.json publish-setup DEVICE_CODE --job-id JOB_ID
```
Keep the same trusted-node configuration and real ESP_SETUP_GATEWAY_SSID / ESP_SETUP_GATEWAY_PASSWORD. Save the installation cluster mapping and confirmed position on SmartFarm first. This mode checks authenticated installation bootstrap-targets and publishes to the installation-jobs scope, rather than operational collection-targets. It never falls back between scopes. Backend checks job, stock serial, Node, Farm/Zone, Pi and the current configuration. The JSON schema, registration, signed provisioning and collection/ACK are unchanged. A setup authorization does not authorize operational collection or activate rental devices. A retained serial belonging to another job is not eligible for this export. Re-publish with the job ID if the prior export was operational, expired or the mapping changed. The assigned technician then copies from the installation device card. Device hardware and real installation HTTP integration remain unverified.

### Managed installation enrollment (opt-in)
Set MANAGED_SETUP_ENABLED=true with PROVISIONING_ENABLED=true and DRIVER_CATALOG_ENABLED=true. Configure the existing gateway API key, HTTPS Backend, real ESP_SETUP_GATEWAY_SSID/ESP_SETUP_GATEWAY_PASSWORD and protected data_dir once. Runtime polls installation-setup-targets every 30 seconds, keeps manual nodes intact, atomically persists per-node managed credentials to managed-setup.json (0600 on Linux) before publishing, and reconciles saved intent after actual capability reporting. Never commit this file; Windows lab runs require appropriate directory ACLs. A restart requires online authorization before managed registration; 60-second leases fail closed during outages. Operational collection still needs collection-targets. Old identities or unknown existing keys require explicit recovery, not rotation. Existing publish-setup is retained for manual nodes. New ESPs learn their credentials only through authenticated-scoped human Copy/Quick Setup. Enrollment does not start a test. The separate MF01 installation worker below is opt-in. Full installation hardware verification and detailed enrollment error reporting to web remain outstanding. See ../BackEnd/docs/DEVICE_SETUP_WORKFLOW.md.

## MF01 installation ground test (Backend 2.1 Testing only)

Use an isolated online lab Pi with the same gateway identity and protected data directory throughout the session. Apply both Backend test migrations in a disposable environment. The paired implementation is on feature/mf01-rental-workflow with the local Stage 2 and 2.1 changes. This is a pre-acceptance test, separate from operational Ground Collection. See [the protocol and hardware checklist](docs/api/installation-ground-test.md).

Keep the real WAN/sensor interface settings, trusted credentials, HTTPS origin and gateway identity in your existing configuration. The examples use full_online with installation testing disabled. For an unmounted Pi set `uav_id` to `null` and enable the flags below. For a fresh managed installation replace the placeholder SENSOR-001 entry with `"trusted_nodes": []` and set `MANAGED_SETUP_ENABLED=true`. Preserve real manual entries and previously enrolled nodes.

```dotenv
INSTALLATION_GROUND_TEST_ENABLED=true
DRIVER_CATALOG_ENABLED=true
PROVISIONING_ENABLED=true
GROUND_COLLECTION_ENABLED=false
OFFLINE_COLLECTION_ENABLED=false
GROUND_TEST_MODE=true
DRY_RUN=true
```

Use MANAGED_SETUP_ENABLED=true for managed enrollment or configure matching trusted nodes manually. Start the existing service using `pi-gateway --config /etc/pi-gateway/gateway.json service`. The installation flag defaults to false. When true the service schedules heartbeat, setup, catalog, signed provisioning and installation tests only. Existing mission, telemetry, video and operational outboxes are retained but their delivery is paused. Finish outstanding missions before switching modes. Review `pi-gateway --config /etc/pi-gateway/gateway.json status` and reconcile the session before turning the flag off. Do not run concurrent collectors or clear a queue to make a test pass.

SQLite migration 006 retains installation requests, delivery attempts and per-record receipts separately from operational sync. Back up the database before upgrading. Check `installation_outbox` in `status` and follow the [reconciliation and held-request procedure](docs/api/installation-ground-test.md#operator-checks) before retrying an open session.
