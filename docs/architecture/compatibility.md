> Phase12: [offline collection](../api/OFFLINE_COLLECTION.md) now supports boot-bound grants and frozen proof, disabled by default. [Online collection permission](../api/COLLECTION_TARGETS.md) remains the default. Provisioning/v2 clients were added in Phase10/11. The Phase1 gaps and older audit below are historical; real aircraft readiness and hardware verification are still unavailable.

> Phase 1 scope update (05/12/2026): the Pi no longer has a Tello/aircraft executor. Production readiness/consume and ground-evidence reconciliation are blocked with AIRCRAFT_CONTROLLER_NOT_CONFIGURED; download/cancellation/results and persisted contracts remain. Backend/Frontend/ESP code is unchanged. The historical comparison below uses older source snapshots. Current audit pins: BackEnd `46700742aca9e3d0604e16deadb77153e5de5f73`, FrontEnd `778ae60f06e981b7ce6bfb23f47ecad712a075a9`, ESP6288 `19a489e60838bc2f5a999d25c95b4ccf4038b6f4`, Pi base `20314e3b195a0d2a3deb04a7cad4963eade0f701`.
>
> Known existing integration gaps: Pi still uses trusted_nodes and legacy record/unresolved synchronization, without time-anchor/offline grant or configuration provisioning clients. Current Backend authorization may reject operational data; mock acceptance does not bypass this. Driver/provisioning/offline integration belongs to later phases. No new API, schema, gateway credentials or firmware protocol was introduced here.

# Compatibility audit (updated 2026-11-20)

Source snapshots fetched from https://github.com/ductrong1710/GFA26SE110:

| Branch | Commit |
|---|---|
| BackEnd | `109e8623ddd33be9e989b43c435c390956958c6b` plus local uncommitted MF-02 work |
| ESP32 | `4e313ba43d9ab2ca2a445e52b0e5daafea261ae6` |
| ESP6288 | `19a489e60838bc2f5a999d25c95b4ccf4038b6f4` |
| RaspberryPi baseline | `18a87098d3baa38585d4b06878f2cb1c590d00e3` |

Remote tips above were checked with `git ls-remote` on 2026-11-20. BackEnd inspection includes the current working tree (MF-02 has not been pushed), not just the remote snapshot. Human video support described below refers to that working tree. No deployed .NET server or physical device was contacted.

VERIFIED means inspected in these sources, not tested on physical equipment. PROPOSED means an extension/design; MISSING means absent upstream; NOT TESTED means no execution evidence yet.

| Existing responsibility | Python replacement | Wire contract | Audit |
|---|---|---|---|
| Gateway registration / trusted registry | sensors registration HTTP server | POST `/api/gateway/nodes/register`; X-Device-Code + X-Device-Token; success/authenticated/deviceCode | VERIFIED; compact nonchunked Content-Length response <512 bytes required |
| SensorNodeClient / CollectionManager | sensors client + collector | GET info/data/health; POST ack/time | VERIFIED; max10 records, save and commit before ACK |
| StorageManager | storage.Store | SQLite WAL/FULL + migrations + unique source identity | PROPOSED replacement for filesystem queues |
| BackendAdapter / BackendSyncManager | backend client + durable outbox | POST `/api/device/gateways/{id}/sync` | VERIFIED; channel readings, original unresolved payload, exact immutable batch retry |
| MissionBackendClient | missions engine | next, downloaded, launch/ready, launch/consume, complete/fail/cancel | VERIFIED; no use of legacy start |
| MissionRoutePlanner | missions route validator | localX/localY meters; MOVE/HOLD/COLLECT | VERIFIED; 1–16 waypoints, 1–8 targets, altitude .8–1.2m, <=128 steps |
| FlightStateManager / FlightSafetyController | tello safety + recovery journal | only START_ACCEPTED grants one execution | VERIFIED; CONSUMED is not permission to retry takeoff |
| TelloController | tello UDP transport / receiver | command 8889, telemetry8890, video11111 | VERIFIED SDK documentation; physical transport NOT TESTED |
| GatewayWiFiManager | network checks + OS setup | stable interfaces, sensor192.168.4.1/24, Tello192.168.10.1 | PROPOSED Linux deployment; chipset/AP NOT TESTED |
| Heartbeat | backend heartbeat | POST `/api/device/gateways/{id}/heartbeat`, no body | VERIFIED |
| Telemetry | backend telemetry outbox | POST `/api/device/telemetry`, current DTO | VERIFIED; null GPS, do not fabricate coordinates |
| Mission video | video recorder + separate upload queue | optional `recordVideo=false`; proposed resumable media API | Device DTO flag and device media API MISSING; human MF-02 manual upload/playback VERIFIED in local sources; automatic upload OFF |

## Source evidence and discrepancies

- BackEnd `AGENTS.md`, `API.md`, `ARCHITECTURE.md`, `BUSINESS_RULES.md`, controller and application sources inspected. Older architecture role tables contradict current AGENTS/authorization; device authentication remains independent of human roles.
- `DeviceMissionContracts.cs` has `id`, not `missionId`, and no recordVideo. `MissionLaunchService.cs` requires a 32-hex per-process session and current planRevision. Ready expires after30s; approval belongs to mission owner. Consume returns START_ACCEPTED once; lost response must inhibit flight.
- Older API examples describe `/start`; `MissionLaunchService` is authoritative for scheduled Tello launch. Rental eligibility can produce422 and must not be bypassed.
- `SyncContracts.cs` contains per-channel records, not raw sensor JSON. `SyncService.cs` compares payload hash on batch retry; changed payload with same key yields409. Only matched per-item ACCEPTED/DUPLICATE is durable server acknowledgment. Partial batches can retry unchanged.
- `SyncService` unresolved identity is deviceCode + positive uint32 sequence and exact recordId; archived duplicate compares original JSON plus missionId. Preserve the original payload and first collectedAt; never reassign a duplicate's mission.
- ESP6288 `GatewayClient.cpp` rejects chunked, missing/oversized Content-Length registration replies. Presence refresh is20s; timeout30s.
- ESP32 parsing is looser than ESP6288 in places (sequence0, unsynced timestamp); new validation follows the actual sensor producer contract. ACK may partially apply before503, so ACK retries must tolerate already-removed records.
- Current `UavServicesController` accepts multipart MP4 at `/api/uav-services/{id}/videos` using human JWT and assignment checks; it is not a device-key API. `DeviceMissionResponse` still has no `recordVideo`, farm ID or zone ID. Provision sensor scope consistently with Backend; Backend remains authoritative for mission target/farm checks. No gateway media API is available.
- `Runtime._collect` previously skipped all ground collection while a plan was READY/DOWNLOADED. Phase 8 drains the sensor queue only with current online collection-targets authority and a null mission association; scheduled/unconsumed plans cannot claim those samples. Mission execution still uses its explicit mission ID.
- Pi now validates `/node/info` farm/zone against trusted registration before fetching or ACKing. The actual ESP8266 response includes these fields; the old test fixture omitted them and has been corrected.
- `diagnose` uses configured interfaces/source addresses, separates missing address (inspect DHCP/static assignment), route mismatch, DNS, Backend authentication and connectivity failures. It does not prove a DHCP lease was issued to a sensor or a Tello replied; those remain bench checks.

## External primary references

- [Tello SDK2.0](https://dl-cdn.ryzerobotics.com/downloads/Tello/Tello%20SDK%202.0%20User%20Guide.pdf)
- [Raspberry Pi network configuration](https://www.raspberrypi.com/documentation/computers/configuration.html)
- [Raspberry Pi SSH](https://www.raspberrypi.com/documentation/computers/remote-access.html)
