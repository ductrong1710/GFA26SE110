# Raspberry Pi sensor gateway

Ground gateway for GFA26SE110, branch `pi`, with code at the repository root. The current hardware target is Raspberry Pi 4 Model B 4 GB running Raspberry Pi OS Lite 64-bit. Runtime uses Python 3.11+, SQLite WAL and bounded HTTP/UDP from the standard library.

**IoT roadmap Phase 1:** DJI Tello SDK, flight correction, route execution and video stream control have been removed. No replacement aircraft controller exists. Flight commands return `AIRCRAFT_CONTROLLER_NOT_CONFIGURED`; neither configuration flags nor an approved Backend plan enable flight. CSI camera integration belongs to a later phase.

## Local verification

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
| `service` | Sensor registration/collection, heartbeat, plan download and durable delivery; no launch |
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
- Ground samples retain `missionId=null`, original measurement identity/time/payload and unresolved time handling.
- Persisted outbox bodies/batch keys remain immutable; each returned identity/index is checked. Rejected data is retained.
- Mission download/revision, launch approval/consume protocol and recovery journal remain; production readiness/consume cannot proceed without a controller. Existing uncertain launch/flight intent is never cleared automatically.
- Pending telemetry/result delivery and video metadata/files/upload sessions remain readable. No SQLite migration changed.
- GPS UART and authenticated ESP32 UDP input remain optional, with three-second local GPS logs. They no longer drive aircraft correction.

## Documentation

- [Architecture](docs/architecture.md) and [safety/recovery](docs/flight-safety.md)
- [Deployment, configuration and systemd](docs/deployment.md)
- [GPS receiver](docs/gps.md) and [UDP wire protocol](docs/gps-udp-protocol.md)
- [Sensor contract](docs/sensor-contract.md) and [Backend integration](docs/backend-integration.md)
- [Compatibility](docs/compatibility.md) and [video storage/proposed API](docs/video-contract.md)
- [Verification](docs/verification.md) and [ground hardware checklist](docs/hardware-checklist.md)

Earlier handoff reports are preserved with historical banners. Workspace-wide roadmap/progress lives at `D:/Learning/SEP/docs/development/IOT_IMPLEMENTATION_PROGRESS.md`; current Phase 1 report is `D:/Learning/SEP/docs/development/IOT_PHASE_1_REPORT.md`. Backend/Frontend/ESP branches were not edited in this phase.
