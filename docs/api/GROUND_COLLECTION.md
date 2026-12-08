# Ground Collection missions (Phase 2)

This mode is an explicit online Backend contract. It never infers permission from
a missing aircraft, from a local dry-run flag, from cached targets or an offline
grant. Historical UAV execution and `AIRCRAFT_CONTROLLER_NOT_CONFIGURED` remain.

## Configuration and participants

An authorized owner schedules the mission through the existing mission workflow.
The assigned Pi authenticates with `X-Api-Key` and `X-Gateway-Code`; a human JWT
never substitutes. Pi remains a `UAV_GATEWAY` equipment classification, while
`executionMode=GROUND_COLLECTION` means no aircraft executes this mission.

Before enabling, set `ground_collection_enabled=true` or
`GROUND_COLLECTION_ENABLED=true`; the default is false. Use `full_online` or
`shared_infrastructure`, configured WAN source/interface and an HTTPS Backend.
`offline_collection_enabled` must be false; no offline grant is enabled by this
flag. `uav_id` may be null. Keep `GROUND_TEST_MODE=true` and `DRY_RUN=true`; these
are aircraft controls, not sensor hardware mocks. Real Collector HTTP remains
active. Each trusted node needs its provisioned token, deviceCode, Farm/Zone,
sourceGatewayId and boardType, matching current collection-targets authority.

## Contract and flow

1. `GET /api/device/gateways/{id}/missions/next` returns a scheduled plan with
   `executionMode`, integer `planRevision`, schedule, targets, `uavId:null` and
   `waypoints:[]`. Ground targets have null waypoint fields. Missing executionMode
   keeps the legacy UAV validation; unknown modes and disguised flight plans fail.
2. Pi validates identity, plan and fresh collection-targets, commits SQLite plan,
   then `POST .../missions/{missionId}/downloaded` with `{"planRevision":4}`.
   It validates ID, mode, revision and scheduled response before entering READY.
3. Before schedule begins, ordinary authorized background collection may continue.
   Once due, with synchronized clock, Pi commits GROUND_STARTING intent and calls
   `POST .../missions/{missionId}/ground/start` with `{"planRevision":4}`. A matching
   RUNNING acknowledgement includes actual `startedAt`. No aircraft endpoint runs.
4. `GET .../missions/{missionId}` reconciles status, mode and revision. Each target
   read rechecks online scope and current RUNNING state. Only assigned targets
   enter `Collector.collect(device_code, mission_id=mission_id)`. Background
   collection is suppressed while execution or reconciliation is unresolved.
5. SQLite migration004 adds `ground_attempt_intents` without rewriting old data.
   The intent is durable before sensor access. Collector keeps original recordId,
   payload and measuredAt, commits before sensor ACK, and never reassigns a record
   already stored under null/another mission. Actual per-target count comes from
   persisted records belonging to this mission/device, not HTTP success count.
6. Existing immutable outbox creates `POST .../sync` batches with `missionId` and
   `planRevision`. Unresolved records include wrapper `collectedAt`; their source
   payload is unchanged. Attempt batches are deferred until every mission reading
   is ACKed, preventing a large data batch from racing its SUCCESS assertion.
7. Once every target outcome and record is ACKed, Pi persists RESULT_PENDING.
   `POST .../missions/{missionId}/complete` with `{"planRevision":4}` asks Backend
   to derive COMPLETED when all targets succeeded, otherwise FAILED. Ground
   partial failures use complete, not a bypass through the flight failure path.
   The result worker verifies ID, status, mode and revision before REPORTED.

State path: DOWNLOADED → READY → GROUND_STARTING → EXECUTING → RESULT_PENDING →
REPORTED. Backend path: SCHEDULED → RUNNING → COMPLETED or FAILED; cancellation
is reconciled independently. GROUND_BLOCKED retains revision/state uncertainty or
an expired start window and prevents another mission from replacing unresolved
work. It requires operator investigation of Backend status and pending outbox;
there is no automatic queue deletion or authorization override.

## Outcomes and recovery

- SUCCESS requires at least one persisted mission record with usable operational
  measurements; Backend independently checks stored readings and entitlement.
- Empty/no-new records produce SKIPPED/NO_NEW_RECORDS. Records containing only
  unresolved time or no usable values produce FAILED/NO_VALID_READINGS.
- Sensor offline/identity/protocol/storage failure produces FAILED; actual timeout
  produces TIMEOUT. Partial records remain and retain their actual count; failure
  never becomes SUCCESS merely because part of a request worked.
- A target not reached before expiry is SKIPPED/GROUND_WINDOW_EXPIRED, with null
  startedAt rather than invented work. TIMEOUT finishedAt can fall after deadline;
  readings must have been collected inside the actual Backend execution window.
- Every outcome includes sensorNodeId, attemptNo, recordsReceived, actual times,
  status and bounded error code/message. Mission identity is in the batch envelope.
  A crash resumes the same durable attempt number; no synthetic extra attempts.
- WAN or authority loss stops new reads and retains intent/data. Cancel/revision
  changes stop reads; delayed sync follows Backend acceptance rules. A REJECTED
  response remains pending/held with exact original payload/key and blocks finish.
- Lost start response: GET status reconciles RUNNING without repeat flight/start.
  Lost sync ACK: unchanged stored batch retries, with item-level identity checks.
  Lost complete response: GET matching terminal state reconciles result outbox.
  Owner cancellation between data ACK and complete settles CANCELLED without
  falsely declaring completion. Pending data is never discarded to settle it.
- Restart retains ground execution and attempt intent without invoking aircraft
  recovery. Existing UAV uncertainty still enters RECOVERY_REQUIRED as before.

## Hardware deployment checklist and evidence limits

- Deploy matching Backend migration/API and Frontend execution-mode support first.
- Provision Pi gateway credentials and Farm rental entitlement; verify trusted ESP
  identity, token, source gateway, channels and Farm/Zone mapping on both sides.
- Confirm WAN HTTPS/DNS, sensor interface/routes, registration reachability,
  current time synchronization, durable storage and free-space reserve.
- Back up SQLite before upgrade; verify additive schema4. Retain old pending batches
  exactly. Ensure service exclusive lock; never run two collectors on one data dir.
- Enable only ground flag, preserve aircraft locks and disable offline grants.
- Schedule inside sensor range; observe downloaded/start, actual records, item ACK,
  target outcomes and terminal mission on web. Exercise disconnect/restart on a
  dedicated test farm before live deployment, without any UAV flight.

Tests use temporary SQLite, an in-process Backend contract fixture and the real
Collector against existing ESP8266 mock HTTP on ephemeral loopback ports. They
are not proof of ASP.NET end-to-end compatibility, Raspberry Pi radio routing,
real ESP flash/identity, production entitlement or hardware data acquisition.
No real hardware or production database was used and no CI/push was triggered.
