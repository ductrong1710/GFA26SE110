# Raspberry Pi Zero 2 W gateway

Python ground control station and sensor gateway for GFA26SE110. Aircraft ESP32/GPS supplies authenticated UDP position; the Pi retains Tello control and all mission/Backend responsibilities. Runtime uses Python 3.11+ standard libraries, SQLite WAL, bounded HTTP/UDP and FFmpeg for optional H.264 recording. Work lives at the repository root on the `pi` working branch (based on `RaspberryPi`; code remains at repository root).

The ESP32 GPS refactor is documented in [ground-station handoff](docs/ground-station-handoff.md), [UDP wire contract](docs/gps-udp-protocol.md), and [Backend/Frontend compatibility](docs/ground-station-api-review.md). GPS is disabled by default; the UDP example must be enabled explicitly. The default network profile has two radios and no WAN, so ground collection works offline but Backend launch approval/consume remains required.

## Run on a laptop

From this directory on Windows PowerShell:

```powershell
python -m venv .venv
.\.venv\Scripts\python -m pip install -e '.[test]'
.\.venv\Scripts\python -m pytest -q
.\.venv\Scripts\python -m gateway.main simulate
.\.venv\Scripts\python -m gateway.main dry-run
```

On Linux/macOS substitute `.venv/bin/python`. Calling `python -m gateway.main` with no arguments also runs simulation. The demonstration binds ephemeral loopback ports, registers a mock ESP8266, downloads a mission, observes owner-approval gating, executes UDP commands against a mock Tello, commits measurements before ACK, uploads per-channel readings and unresolved records, and reports the mission. It prints a JSON summary. Test fixtures contain local-only credentials.

## Runtime modes

| Mode | Entry point | Behavior |
|---|---|---|
| GPS collection dry run | `dry-run` | Synthetic NMEA, authenticated loopback sensor, mock aircraft; no physical device connection |
| A Ground Simulation | `simulate` | Loopback HTTP/UDP and temporary SQLite |
| B Ground Hardware Test | `bench` | SDK preparation and telemetry, ground mode forced; optional `--video-mission ID --seconds 10` for a persisted plan with `recordVideo=true` |
| C Explicit Flight Test | `flight ID --confirm 'FLY ID'` | Requires flight configuration, operator confirmation, owner approval and one successful consume |
| D Service | `service` | Registration, collection, download and background delivery, ground mode forced |
| Network diagnosis | `diagnose` | Configured interface/address/route checks and authenticated Backend heartbeat; no aircraft commands |

Hardware commands require `--config /etc/pi-gateway/gateway.json` before the subcommand and private environment variables. Defaults are `DRY_RUN=true` and `GROUND_TEST_MODE=true`. `service` remains in ground mode even if an environment override enables flight for a separate explicit invocation. Stop the service before bench/flight/reconcile to release its process lock.

Pi setup, NetworkManager AP, SSH, systemd, firewall and backup commands are in [deployment.md](docs/deployment.md). Configuration templates are `config/gateway.example.json` and `.env.example`. Use matching trusted sensor identity, token, farm and zone values. Provision backend gateway credentials and the seven literal channel codes before collection.

## Data and recovery

For GY-NEO6MV2 UART setup, ground yaw checks, GPS source selection and the optional per-mission correction mode, see [GPS setup and validation](docs/gps.md). The loopback simulation includes separate legacy and GPS missions.

- Sensor registration replies use the ESP8266-compatible `Content-Length` envelope. Actual connection IP determines the node address.
- Each batch commits to SQLite before sensor ACK. Source record identity, original payload, first mission association and collection time remain stable across retry.
- Ground collection continues while a downloaded schedule waits, including during a WAN outage. These samples retain `missionId=null`; only collection during execution is assigned to that mission. Both registration and `/node/info` must match trusted farm/zone IDs.
- Backend requests persist an immutable body and batch key. Every returned index and source identity is validated. Rejected records remain stored. Permanent transport/configuration errors enter `HELD`.
- `timeSynced=false` data uses the existing unresolved-record archive. Gateway collection time never substitutes for measurement time.
- Mission intent is durable before download acknowledgment, launch consume and takeoff. Ambiguous launch, command timeout and reboot during possible flight require recovery. Landing requires fresh stable telemetry.
- Telemetry POST has no upstream idempotency key. Ambiguous delivery is retained as `UNCERTAIN` for review, preventing automatic duplicate insertion.
- Optional video records only when the downloaded plan explicitly has `recordVideo=true`. It finalizes locally before entering a separate resumable upload queue. Uploads yield after four chunks to prioritize sensor synchronization.

Inspect counts with `status`. Use `backup /absolute/new.db` for a consistent SQLite backup. `retry-held OUTBOX_ID` retries the original request after correcting its cause. `reconcile ID --confirm 'LANDED ID'` requires physical inspection plus stable telemetry. Review [flight-safety.md](docs/flight-safety.md) before hardware tests.

## Contracts and verification

- [Compatibility matrix and pinned source commits](docs/compatibility.md)
- [Architecture and implementation phases](docs/architecture.md)
- [Sensor contract](docs/sensor-contract.md)
- [Backend integration](docs/backend-integration.md)
- [Proposed video API and Backend/Web work](docs/video-contract.md)
- [Verification results and remaining gates](docs/verification.md)
- [GPS/Wi-Fi approach implementation and ground verification](docs/gps-approach-handoff.md)
- [Hardware acceptance checklist](docs/hardware-checklist.md)
- [MF-02 changes, Pi cutover and ESP32 rollback](docs/mf02-handoff.md)

The current local MF-02 BackEnd/FrontEnd work supports operator MP4 upload and scoped playback for UAV service requests. Device plans still lack `recordVideo`, and the proposed device media API is absent. Keep `media_contract_enabled=false`; camera/upload tests use fixtures and mocks, and finalized clips can be retrieved for manual operator upload as described in [video-contract.md](docs/video-contract.md). Hardware, microSD power-loss behavior, USB adapter compatibility and Pi resource consumption still require the checklist measurements.
