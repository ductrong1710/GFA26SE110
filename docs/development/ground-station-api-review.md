> Historical pre-Phase-1 report. Tello flight/navigation instructions and results below describe retired code, not current capabilities. Use [current README](../../README.md), [deployment](../deployment/deployment.md) and [safety](../hardware/flight-safety.md). Preserved for traceability.

# Ground-station API compatibility review

Reviewed the existing `origin/BackEnd` contracts at `7774fd8` and `origin/FrontEnd` at `687d5ab`. The Raspberry Pi remains the registered `UAV_GATEWAY`; the ESP32 GPS transmitter is a private peripheral, not a backend gateway or sensor node.

## Mission lifecycle and identity

`DeviceMissionsController`, `DeviceMissionContracts`, and `DeviceMissionService` retain the existing device routes under `/api/device/gateways/{gatewayId}/missions`: `next`, `{id}/downloaded`, `{id}/launch/ready`, `{id}/launch/consume`, `{id}/start`, `{id}/complete`, `{id}/fail`, and `{id}/cancel`. The authenticated gateway must match the route and mission assignment and remain an active UAV gateway.

`MissionLaunchService` requires the downloaded plan revision, a 32-character hexadecimal gateway boot session, fresh readiness, the mission owner's explicit aircraft/area approval, and the scheduled launch window. Consume is one-shot; `START_ACCEPTED` authorizes the existing executor, while a retry cannot consume again. A session change clears approval. Backend unavailability must fail closed when approval or consume is required, including the two-interface offline profile.

`TelloMissionRules` still requires local X/Y coordinates in meters and MOVE/HOLD/COLLECT actions, enforces waypoint/target/step limits, and includes return to origin. GPS measurements do not convert mission plans into latitude/longitude routes. The frontend's local Tello route is preserved.

`GatewayCredentialService` issues a separate gateway API credential, storing its SHA-256 hash. Device authentication uses `X-Api-Key` and `X-Gateway-Code`; ESP32 UDP HMAC credentials must never replace or reuse these credentials. `GatewayHeartbeatController` confirms the authenticated backend gateway's presence only; it does not confirm the ESP32 GPS link or aircraft flight state.

## Telemetry that can be reused

`TelemetryController` accepts `POST /api/device/telemetry` and exposes mission-scoped latest/history reads. `TelemetryContracts` and `TelemetryService` already support nullable latitude/longitude pairs, `recordedAt`, nullable local X/Y, altitude, battery, waypoint number, and flight status. Latitude/longitude validation checks paired presence and geographic ranges. Telemetry is assigned to the mission's UAV and authenticated gateway.

The Pi can publish real aircraft coordinates using these existing fields only when its GPS guard accepts a fresh fix from `UAV` or `UAV_LINK`. Use the fix's measurement epoch as `recordedAt`, never the subsequent outbox upload time. Do not put `GATEWAY` ground-position coordinates into aircraft telemetry. Invalid/no-fix/stale/unavailable GPS must leave aircraft coordinates null. Tello remains the altitude/yaw source; GPS altitude is not low-altitude flight control.

The web UI displays the supplied numeric coordinate pair and recording time separately from the local route. These are recorded measurements, possibly delayed by offline synchronization, not proof of a current position or online aircraft. Missing coordinates remain unavailable. Latest telemetry can have no coordinates even when older history contains a valid fix; the UI must not promote that older fix to current telemetry.

## Contract gaps and deliberate limits

| Requested information | Existing contract | Integration behavior |
| --- | --- | --- |
| Latitude/longitude and measurement time | Supported | Reuse nullable coordinate pair and `recordedAt` |
| GPS source and UDP authentication outcome | Absent | Validate on Pi; do not claim backend independently attests a GPS signature |
| GPS link connected/disconnected | Absent | Inspect Pi `gps-status`, `diagnose`, and logs; never infer from coordinates or gateway heartbeat |
| GPS fix valid/invalid | Absent | Pi validates before publication; UI cannot report current fix status |
| HDOP and satellites | Absent | Keep in Pi diagnostics; do not fabricate fields or overload `flightStatus` |
| GPS freshness threshold and stale flag | Absent | UI labels measurements as recorded and possibly stale, not current; Pi enforces configured freshness for navigation |
| Raspberry Pi deployment/network profile | Absent | Explain setup conditionally; do not infer hardware from gateway name/manufacturer |
| Immediate browser stop command | No verified end-to-end route | Keep local landing controls accessible; mission status updates are records, not flight commands |

Gateway `gatewayType` only accepts `UAV_GATEWAY` and `SENSOR_GATEWAY`; `RaspberryPi` is not a supported value. Launch guidance describes dedicated Tello Wi-Fi, a separate Pi AP for ESP32/ESP8266, and independent WAN for online operation. Legacy single-radio switching is explicitly identified as legacy behavior, never prescribed for the Pi during flight.

No backend source, migration, table, entity relationship, or API endpoint change is needed for this minimal integration. It exposes the coordinate evidence already supported, while full GPS health remains local to the Pi. If remote GPS health is required later, design explicit optional diagnostics with their own measured timestamp/source/authentication semantics before presenting those states in the UI; coordinates alone cannot establish them.
