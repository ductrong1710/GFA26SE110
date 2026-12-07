> Historical pre-Phase-1 report. Tello flight/navigation instructions and results below describe retired code, not current capabilities. Use [current README](../../README.md), [deployment](../deployment/deployment.md) and [safety](../hardware/flight-safety.md). Preserved for traceability.

# MF-02 Pi gateway handoff — 2026-11-20

Work remains on `RaspberryPi`, at the repository root as requested after the user's directory move. No backend, frontend or firmware source was changed in this Pi task. No schema change is needed; SQLite version 2 and its immutable outbox remain compatible with existing data.

## Code changes and scope

| Files | Change |
|---|---|
| `gateway/sensors.py`, `tests/test_sensors.py` | Recheck firmware `/node/info` farm/zone against trusted configuration before fetch/ACK; reject mismatched, missing and boolean IDs. Correct the fixture to match actual ESP8266 fields. |
| `gateway/main.py`, `tests/test_runtime.py` | Continue ground collection while an unconsumed mission waits; log why unavailable Backend blocks scheduled launch; expose ground-only `diagnose` without creating a database or aircraft controller. |
| `gateway/network.py`, `tests/test_network.py`, `scripts/check-network.sh` | Use configured AP/Tello/WAN interfaces and addresses; report interface/address/DHCP investigation, route, DNS and Backend auth/connectivity separately. |
| `tests/test_recovery.py` | Actual loopback sensor/Backend HTTP, lost ACK after sensor deletion, WAN outage, closed/reopened SQLite, lost Backend response after commit, unchanged batch retry, video startup failure while sensor sync succeeds. |
| `config/gateway.example.json`, `.env.example` | Separate `GW-PI-TEST` identity guidance, environment-only keys/tokens; ground mode and disabled automatic media remain defaults. |
| `README.md`, `docs/architecture.md`, `docs/compatibility.md`, `docs/backend-integration.md`, `docs/sensor-contract.md`, `docs/deployment.md`, `docs/video-contract.md`, `docs/hardware-checklist.md`, `docs/verification.md`, this file | Root layout, refreshed contracts, commands, manual video retrieval, test evidence and rollout/rollback. |

Existing `storage.py`, `backend.py`, `missions.py`, `tello.py`, `video.py`, mocks and systemd unit were inspected/reused. Persist-before-ACK, immutable source/time/mission, partial response validation, unresolved archive, one-shot consume and recovery journal remain in force. No fake target or automatic flight was added for VIDEO-only services. Historical node ACK uncertainty stays visible independently of backend synchronization.

## Staging identity and configuration

1. Provision an active **separate** gateway in the test Backend, e.g. `GW-PI-TEST`. Set its real integer ID, generated API key and assigned test UAV in JSON/environment. Example IDs are placeholders. Do not copy the credential of an operating ESP32.
2. Use test sensors with correct device codes, node tokens, seven literal channel codes, farm and zone IDs in both firmware/registry and Backend. Match rental/device assignments and mission ownership in the test farm; never bypass a Backend 422 eligibility result.
3. Map actual interface names by adapter MAC. Pi integrated Wi-Fi connects to Tello; USB AP serves ESP8266; provide an independent WAN interface for scheduled flight. Match source IPs to DHCP/static assignments. Two radios without WAN still support ground collection.
4. Install per `deployment.md`; keys stay in the mode-0600 environment file. Set `ground_test=true`, `GROUND_TEST_MODE=true`, `media_contract_enabled=false`. Run simulation first, then `diagnose` with the real configuration and ground `bench` under the documented service identity/capabilities.

## Controlled cutover from ESP32

1. Complete ground hardware checks and retain versions/logs. Keep the aircraft grounded and finish/cancel existing missions through their normal workflow. Resolve every uncertain launch before changing gateway assignments.
2. Let ESP32 synchronize its own pending batches/results and archive evidence. Stop the ESP32 collector/AP before starting the replacement AP with the same SSID/subnet; never run both with one gateway identity. Do not erase its LittleFS queue.
3. Keep Pi's new identity. Admin assigns/rents the Pi gateway to the relevant farm and UAV and creates/updates an **unstarted** test mission for the Pi. Do not remap a RUNNING mission or replay batches under a different gateway ID.
4. Start Pi ground service, confirm registration and heartbeat, disconnect WAN, collect samples, restart service, restore WAN and compare source IDs/counts with Backend. Check `status`, `HELD` responses and unresolved samples before acceptance. Ground samples remain null-mission even when a plan waits.
5. Stop service before an operator command. Only after hardware gates pass may the operator run the existing explicit flight workflow with current plan revision, Web owner approval and one successful launch consume. Neither service nor bench takes off. No live flight was performed by this task.
6. For video, keep automatic upload off. Use the existing controller/manual MF-02 workflow and the finalized-clip handoff in `video-contract.md`; device-controlled recording needs the absent plan extension first.

## Rollback to ESP32

1. Physically confirm landing. If Pi reports RECOVERY_REQUIRED or an uncertain consume, reconcile through the existing operator inspection + fresh telemetry flow before changing links or assignments.
2. Stop/disable Pi service and its AP after collecting a consistent SQLite backup plus finalized/quarantined media. Retain all pending Pi batches under the original Pi identity; restoring ESP32 does not transfer or acknowledge them.
3. Restore the recorded ESP32 firmware/configuration/AP and its own original gateway credential. Admin restores appropriate device/rental assignments for new or unstarted missions. Do not reuse a consumed mission or turn a Pi batch into an ESP32 batch.
4. Confirm ESP8266 registrations, ESP32 heartbeat and an isolated new test mission. Inspect Pi and ESP32 pending counts independently. Drain retained Pi data later only using its original identity and approved network setup, without simultaneous sensor polling or flight ownership.

## Reproduction and acceptance

From the repo root, activate the venv and run `python -m pytest -q` and `python -m gateway.main simulate`. Put `ffmpeg` and `ffprobe` on PATH to include the synthetic video test; its fixture never contacts Tello. See `verification.md` for measured results. `diagnose` needs Linux iproute2 and a real configured environment; its failure paths are unit-tested with mocked Linux command results on this Windows host.

Physical checklist: stable power/SD recovery, USB AP capability/DHCP, sensor registration/token/scope, actual Tello DHCP/source routing/SDK telemetry, WAN loss/recovery, separate owner approval, FFmpeg camera capture, manual MP4 upload/playback, extended RSS/CPU/temperature/disk writes, and supervised flight/landing. These remain NOT TESTED on Pi Zero 2 W + ESP8266 + Tello. No live Python-to-.NET deployment test was run; device DTO/auth behavior was source-checked and exercised against loopback mocks.
