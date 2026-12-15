> Phase 12 (06/12/2026): opt-in [offline collection](OFFLINE_COLLECTION.md) adds time-anchor/grant clients, immutable evidence and SQLite schema3. Default collection still requires online [collection targets](COLLECTION_TARGETS.md). Backend cc55d89 plus local Phase12 is the current contract. Phase6/Phase1 notes below are historical; provisioning and v2 measurement clients are now available from Phase10/11.

> Phase 6 (05/12/2026): [driver catalog observations](driver-catalog.md) now use the current BackEnd cc55d89 + local Phase 5 contract. Other historical sections below retain their original scope and limitations. This adds no installation configuration ACK or operational entitlement.

> Phase 1 scope update (05/12/2026): the Pi no longer has a Tello/aircraft executor. Production readiness/consume and ground-evidence reconciliation are blocked with AIRCRAFT_CONTROLLER_NOT_CONFIGURED; download/cancellation/results and persisted contracts remain. Backend/Frontend/ESP code is unchanged. The historical comparison below uses older source snapshots. Current audit pins: BackEnd `46700742aca9e3d0604e16deadb77153e5de5f73`, FrontEnd `778ae60f06e981b7ce6bfb23f47ecad712a075a9`, ESP6288 `19a489e60838bc2f5a999d25c95b4ccf4038b6f4`, Pi base `20314e3b195a0d2a3deb04a7cad4963eade0f701`.
>
> Known existing integration gaps: Pi still uses trusted_nodes and legacy record/unresolved synchronization, without time-anchor/offline grant or configuration provisioning clients. Current Backend authorization may reject operational data; mock acceptance does not bypass this. Driver/provisioning/offline integration belongs to later phases. No new API, schema, gateway credentials or firmware protocol was introduced here.

# Backend integration

Phase13 adds [device media policy/resumable upload](CAMERA_VIDEO.md). `DeviceMissionResponse` remains unchanged; explicit recording fetches a separate fresh policy for the linked scheduled BOTH service. Existing manual VIDEO-only upload and web playback remain. Older missing-media statements below are retained as historical contract audit.

Audited BackEnd `109e8623ddd33be9e989b43c435c390956958c6b` plus its local uncommitted MF-02 changes on 2026-11-20. Every device request uses `X-Gateway-Code` and `X-Api-Key`. Set the HTTPS origin without `/api` in configuration. Device route gateway ID must match the authenticated credential. Responses require `success=true` and `data`, including HTTP201 telemetry.

| Operation | Method and path | Payload / handling |
|---|---|---|
| Presence | POST `/api/device/gateways/{id}/heartbeat` | Bodyless, verify echoed ID and ONLINE |
| Collection permission | GET `/api/device/gateways/{id}/collection-targets` | Current authorized sensor gateway/node identities and farm/zone |
| Next plan | GET `/api/device/gateways/{id}/missions/next` | Null or plan with `id`, gateway/uav IDs, planRevision, waypoints, targets |
| Downloaded | POST `/api/device/gateways/{id}/missions/{mission}/downloaded` | Commit validated plan first |
| Ready | POST `.../{mission}/launch/ready` | 32-hex boot session, planRevision |
| Consume | POST `.../{mission}/launch/consume` | Same session/revision, require START_ACCEPTED once |
| Complete | POST `.../{mission}/complete` | Collection results acknowledged first |
| Fail | POST `.../{mission}/fail` | failureReason, nullable note |
| Cancel | POST `.../{mission}/cancel` | nullable reason, terminal retry persisted |
| Sync | POST `/api/device/gateways/{id}/sync` | batchKey, missionId, records, collectionResults, unresolvedRecords |
| Telemetry | POST `/api/device/telemetry` | missionId, uavId, gatewayId, recordedAt, nullable GPS/local coordinates, altitudeM, batteryPercent, currentWaypointNo, flightStatus |

The legacy `/start` is excluded from the scheduled launch workflow. A 409 with exact `PLAN_CHANGED_DOWNLOAD_AGAIN` causes a fresh download. `CONSUMED` after a lost consume response requires operator reconciliation. Backend owner approval and rental eligibility remain authoritative.

Sensor numeric fields map to identically named backend channel codes. Each non-null value creates a reading with `sensorNodeCode`, `channelCode`, `sourceRecordKey`, `value`, explicit UTC `measuredAt`, first `collectedAt`, and `qualityStatus=VALID`. A sourceRecordKey repeats across the channels of one physical measurement. Unknown time, all-null measurements or measured time after collection use an unresolved record containing the original JSON. Backend `receivedAt` is assigned server-side.

The outbox freezes a batch of at most100 measurements and100 attempts within one mission scope. Backend record results must match batchKey, index, sourceRecordKey or sensorNodeId/attemptNo. Only ACCEPTED and DUPLICATE advance delivery. Partial batches retry unchanged. A malformed HTTP200 response retains the batch. Collection statuses use SUCCESS, FAILED, TIMEOUT or SKIPPED.

401/403 require credential/authorization correction. 400/404/409/422 hold the immutable request for review. 429 respects numeric Retry-After up to one hour. Network errors and server failures retry with exponential delay from5 to300 seconds. No automatic retry is applied to launch consume or takeoff. Headers and response bodies are omitted from logs.

Mission results are separate from video completion. Sensor/results run before media on each service tick. A video failure retains its file/session and leaves acknowledged sensor flags intact. Telemetry uncertain delivery is retained for explicit reconciliation because the current API always inserts a new row.

Default ground collection uses a null mission even when a schedule is downloaded. New collection requires current online collection-targets permission; during WAN loss existing data is retained and no scheduled plan is consumed offline. Explicit offline-grant mode instead requires exactly one persisted READY mission and a valid same-boot grant; it never falls back to unscoped collection. The first measurement mission/time/payload is immutable on sensor redelivery. Backend MF-02 `dataTransfer.collectedRecords` is the reported sample count, whereas `syncedRecords` counts unique channel readings; one sample can create several readings. Unresolved records are archived separately and do not generate sensor alerts.

`DeviceMissionResponse` does not yet carry `recordVideo`. Video-only UAV service requests have no fake sensor mission and are operated through the existing controller/operator workflow, not this device mission engine. BOTH/SENSOR services may link an eligible Mission. Human MP4 upload at `/api/uav-services/{id}/videos` is JWT/assignment scoped; never send a gateway key or store a human JWT on the Pi to impersonate that operation. See [video-contract.md](video-contract.md) for manual retrieval and the still-proposed automatic API.

Operator reconciliation after confirmed landing reports `CANCELLED`: an ambiguous consume may leave the Backend mission either SCHEDULED or RUNNING, and cancellation is legal from both. Its durable cancellation acknowledgment precedes sensor/collection sync because SCHEDULED missions reject sync. Normal COMPLETED/FAILED results still wait for their sensor and collection outcomes. Unrelated offline data continues syncing while cancellation is pending.

Run the loopback demonstration with `python -m mocks.demo`. Existing .NET contract tests can be run on a disposable PostgreSQL cluster using the repository's `scripts/Test-Postgres.ps1`. Passing those tests verifies the upstream behavior exercised there. It does not establish that a deployed remote server runs the audited commit.


## Phase 2 ground execution extension

[GROUND_COLLECTION](GROUND_COLLECTION.md) adds an explicit execution mode and
revision-aware download/start/complete/state contracts. Ground batches include
planRevision; unresolved records add collectedAt outside the untouched payload.
This supersedes earlier statements that all collection has missionId=null: only
background collection remains unscoped. Aircraft launch/consume and recovery
remain unchanged and unavailable without a controller. SQLite schema4 adds only
ground attempt intent. See the linked contract for ACK gating and partial failure.

## MF01 installation commissioning

The [installation ground test worker](installation-ground-test.md) uses the Backend 2.1 testing contract and its own SQLite journal. Installation setup targets authorize enrollment only. An online session is required to read records. The worker never submits installation evidence to mission or operational sync.
