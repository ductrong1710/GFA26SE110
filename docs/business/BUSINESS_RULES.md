# BUSINESS_RULES.md

## Phase 11 — Physical identity for dynamic measurements

Measurement v2 chỉ được thu và đồng bộ theo cặp SensorChannel đang cấu hình và serial cảm biến thuộc operational InstallationChannelBinding, trong phạm vi registration/rental/farm/zone hiện hữu. Desired configuration SAVED hoặc APPLIED không cấp thêm quyền. Backend đóng băng serial/setup thực khi ghi lịch sử; không dùng serial Node thay cho physical instance của v2. Unknown channel, sai serial và raw unresolved v2 ngoài binding đều bị từ chối. Dữ liệu v1 và batch đã lưu tiếp tục tương thích; không đổi ID/payload khi retry. Chi tiết: [Dynamic measurement protocol](../devices/DYNAMIC_MEASUREMENT_PROTOCOL.md).

### Site visit departure progress

`work_status` may be null on legacy revisions. GET derives the effective state from saved timestamps without writing. For a scheduled, eligible revision, `WorkStartAt = ProposedAt - (PreparationDurationSeconds + DrivingDurationSeconds)` is the earliest allowed departure. `canDepart` and `canDepartReason` use the same server-time rule as POST depart; when the stored start is absent, the API recomputes it only if all formula inputs exist. A trip already in progress is not checked retroactively. The flow is `WAITING_DEPARTURE → TRAVELING → ARRIVED → SURVEYING → COMPLETED`. `ARRIVED` is derived from `ArrivedAt` with no `SurveyStartedAt`, so the stored work-status check constraint and existing schema need no change. Arrival records evidence and a timestamp only; a separate engineer action starts survey time. First successful report submission and completion are saved in one transaction. Completed or superseded revisions are never reinitialized.

### Báo cáo khảo sát và đề xuất kỹ thuật

Báo cáo chi phí tại vườn mới dùng biểu phí một chiều `ROAD-40-65-100-v3`. Dưới 40 km miễn phí, từ 40 đến 65 km là 100.000 đồng, trên 65 đến 100 km là 200.000 đồng. Trên 100 km cộng 3.000 đồng cho mỗi kilômét vượt mốc theo khoảng cách thực tế, làm tròn kết quả tiền đến đồng gần nhất. Kết quả OSRM, giá trị điều chỉnh và lý do/nguồn tham khảo được lưu theo phiên bản. Hẹn lại chỉ đổi ngày giữ nguyên tuyến và phí đã duyệt.

Hình thức đăng ký ban đầu giữ nguyên. Dùng hình thức này nếu khách giữ lựa chọn. Khi khách muốn đổi, AE được giao cập nhật hình thức đang áp dụng và ghi lịch sử. Không có lượt duyệt hình thức riêng. Có thể đổi trước khi gửi đề xuất. Từ tại vườn sang online còn được phép khi thu hồi đề xuất chờ duyệt kèm lý do, sau khi đề xuất bị trả, sau khi duyệt nhưng chưa nhận phí, hoặc khi chuyến miễn phí đã chốt nhưng chưa xuất phát. Thu hồi giữ thông tin duyệt và chốt trong phiên bản cũ, vô hiệu hóa phiên bản và giải phóng lịch.

Chỉ đổi sau khi xác minh chưa nhận tiền và đóng link PayOS còn mở nếu có. Tiền đã nhận, giao dịch chưa rõ, AE đã xuất phát, dữ liệu khảo sát thực tế đã ghi hoặc báo cáo kỹ thuật đã gửi đều khóa đổi. Dữ liệu thực địa chỉ ghi khi lịch đã duyệt, đã chốt, đủ điều kiện thanh toán, AE đã đến nơi có ảnh xác nhận và đã bắt đầu khảo sát. Các điều kiện đến nơi chỉ áp dụng cho dữ liệu thực địa.

Báo cáo của AE được giao đi qua Draft → Pending → Approved hoặc Returned. Khi lưu sau Returned, hệ thống tạo revision kế tiếp từ nội dung AE sao chép và chỉnh sửa. Bản đã gửi khóa nội dung. Quyết định của Admin áp dụng trên revision đã nộp và người lập không thể tự phê duyệt. Gửi và xử lý báo cáo tạo thông báo qua workflow hiện có.

Trong phương án thuê theo Zone, chức năng đo trong danh mục lấy từ loại thiết bị kho. Bộ lọc chỉ thay đổi thiết bị hiển thị. Trường giám sát cũ được lưu theo báo cáo và không đặt điều kiện độ phủ cho phương án thuê theo Zone. Khi gửi, hệ thống kiểm tra tổng số lượng các Zone và chốt định danh kho, định danh nội dung cho thuê, tên, SKU, chức năng đo và giá. Khi duyệt, hệ thống kiểm tra lại tồn khả dụng, giữ nguyên snapshot và không phát sinh giao dịch kho.

Polygon farm và zone là ranh giới dự kiến. Zone có thể thiếu polygon hoặc dùng diện tích khai báo. Các polygon zone phải nằm trong farm nếu có ranh giới farm. Các zone được chung biên và không chồng lấn diện tích. Nhu cầu độ ẩm, ánh sáng, nhiệt độ là thông số đo theo zone. Phê duyệt kết thúc luồng báo cáo kỹ thuật miễn phí, không tạo tài khoản, thiết bị, yêu cầu lắp đặt hay giao dịch.

The dated phase-checkpoint sections preserve implementation history. Later workflow sections supersede their pending-work notes. Current workflow evidence is recorded in [Current functional evidence](../superpowers/plans/2026-11-04-srs-current-evidence.md), including installation approval, rental activation, service closure, maintenance, crop support and crop seasons.

An Administrator may explicitly reopen CLOSED service work with a fresh revision, future appointment, active technician and reason. The affected device or its recorded replacement must still be assigned under a non-ended rental. Reopening records REOPENED and returns the job to ASSIGNED and its incident to OPEN without changing approved reports. Further work requires a new service plan, report, owner confirmation and administrator approval.

### External consultation dossier — 2026-11-03

Consultation, device agreement and travel-deposit payment happen outside the system.
The engineer records the customer, garden, agreed devices/period/appointment and bill.
The engineer submits customer details without granting account or farm access. On approval, Admin creates or reuses an eligible owner account and creates its farm/membership when the consultation was not previously linked. The binding and approved installation are committed together. Returning the dossier does not create an account.
Existing administrator, engineer, mixed-role or inactive accounts cannot be reused as
customers by this operation. Account creation does not reveal or overwrite passwords.
Pending dossiers cannot be superseded by edits; returned versions and bills remain
available for audit. The latest revision and latest survey must be used. Final approval
is serialized and creates exactly one approved installation request before assignment.
Record plan and deposit confirmations before dossier submission. Submitting a bill preserves both confirmation records.


### Operational workflow — 2026-11-03 (supersedes earlier conflicting checkpoints)

Public consultation forms are contact leads. Admin monitors contact lists/counts;
no shifts, missing-claim KPI or Admin dispatch for these leads. External quick links
do not create tracked contacts. Engineer context may be established by first saved
survey/follow-up without a claim. New surveys discard age and proposed equipment
position; technicians record the actual surveyed installation position.

Assignment duration defaults to 2h, max24h; 30-minute travel buffer applies across
open installation/service jobs. Admin may change technician/appointment with audit
and notifications. Scheduled maintenance keeps its configured technician, finds a
free slot, then creates assigned work. These are explicit scheduling assumptions,
not route planning, shift hours or leave management.

Installation and service reports require signed paper evidence. The linked Farm Owner must confirm the latest report before Admin can approve it. Admin can return a submitted report for rework.
Installation approval creates a draft with a suggested start on the next Vietnam calendar day. Admin can confirm or change the start within the handover day or later. A confirmed draft activates when due. Until then, or until Admin explicitly activates a due draft, rented UAVs cannot be used for missions. Catalog price edits never mutate snapshotted proposal/service prices.
Rental total is the initial agreed period, not received revenue or renewal totals.

ServicePlan lifecycle: PROPOSED -> APPROVED -> EXECUTED -> APPLIED, or PROPOSED ->
REJECTED. Admin reviews before work; final report approval commits the equipment
exchange. Pending targets are reserved but not installed. Warranty lines cost zero;
other parts use published snapshotted unit prices. Labour is free. No warehouse or
accounting. Audit actions add PLAN_PROPOSED/APPROVED/REJECTED/EXECUTED. Final changes
and job closure rollback together on conflict; repeat approval cannot exchange twice.
Failed equipment becomes inactive/FAULTY_AWAITING_COLLECTION; contractual assignment
release is not proof of physical collection. Do not delete assets/history.

An unidentified incident belongs to a currently authorized owner's farm; technician
or Admin identifies the device, not the customer. No-data symptoms are not automatic
hardware diagnoses. Dashboard buckets use real creation/open timestamps and current
statuses; they are not historical transition counts. All new technical reads enforce
current assignment/role, and the new operations dashboard remains administrator-only.

### Operational dashboard aggregation

Dashboard jobs remain open until installation APPROVED or service CLOSED. Service counts distinguish MAINTENANCE and REPAIR. A rental is currently active only when its stored status is ACTIVE and its start/end interval contains the current time; expiration counts include stored EXPIRED contracts and ACTIVE contracts whose end has passed. Ended/draft contracts are not active or expiring. The advance-warning window comes from the rental expiration configuration. Owner operational counts and recent cultivation require both current farm access and the corresponding owner identity; Admin can aggregate across farms. Recent cultivation lists at most five actual activities by recorded agricultural date, without estimating missing outcomes.

Flight tests have an additional terminal status CANCELLED. Only an administrator
may cancel a QUEUED, CLAIMED or EXPIRED test after explicitly confirming that the
aircraft is grounded and the test was never started by firmware. Recorded takeoff,
positive altitude/hold evidence, or RECOVERY_REQUIRED prevents this cancellation.
It preserves device evidence, records actor/reason in error_code and time in
reported_at, and releases reservations under the existing shared transaction lock.
Cancelled tests cannot be claimed or replaced by device results. Cancellation is
not a flight-control/landing command; running firmware must not be executing the test.

Reservation-conflict messages identify blocking missions only within the current
human user's farm access. Device callers may see only blockers assigned to their
gateway. Flight-test IDs/status are shown only to administrators or the assigned
device. Hidden blockers still prevent scheduling/starting and produce a generic
notice. Overlap rules and reservation locking are unchanged.

## Gateway connectivity

Gateway catalog/detail and report status is ONLINE only for an active gateway
with server-recorded contact in the last 90 seconds (inclusive). Never-seen,
inactive, expired or future-dated contacts are OFFLINE. This describes backend
connectivity, not whether the gateway has electrical power or whether a UAV is airborne.
Heartbeat, successful sync and telemetry update contact. Human gateway edits cannot
set contact time. Stored administrative status remains separate from computed
connectivity, including existing error monitoring. Heartbeat requires device credentials
and matching route identity; it only writes last_seen_at and does not acquire or
release flight reservations. Firmware attempts heartbeat every 30 seconds when
Internet is available and flight/collection work is safe; Tello operation can cause
expected OFFLINE periods. Dashboard and gateway device reports use the same 90-second rule.

## 1. Project Scope

The system is a UAV-assisted IoT platform for farm monitoring and sensor data collection.

The backend supports:

- farms and zones
- sensor nodes and sensor channels
- UAVs
- mobile gateways
- mission planning and scheduling
- waypoint/flight-point planning
- mission monitoring
- sensor collection results
- sensor measurement storage
- offline synchronization
- threshold-based alerts
- web/email notifications
- reports

The initial project scope does NOT include direct UAV flight control from the backend.

---

## 2. Roles

Human account roles are FarmAdministrator, FarmOwner, FarmEngineer and Technician.

- FarmAdministrator: system/user administration; farm, zone and device management; farm data access; threshold configuration; mission monitoring; alerts and reports.
- FarmOwner: assigned farm/sensor data, alerts and reports; mission create/update/schedule/start/complete/fail/cancel actions. Cannot administer farms, devices, users or thresholds.
- FarmEngineer: assigned consultation, survey, proposal and crop-support work; supporting contextual reads are pending the workflow modules. No general farm access, threshold or mission control.

DevelopmentAdminSeeder bootstraps only FarmAdministrator through the existing environment-variable configuration. It does not create Owner/Engineer accounts or hard-code passwords.
---

## 3. Farm and Zone Rules

1. A farm can contain many zones.
2. A zone belongs to one farm.
3. A sensor node belongs to one zone.
4. A sensor selected for a mission must belong to the mission's selected farm.
5. A farm or zone with operational history should not be hard deleted by default.

---

## 4. Sensor Node Rules

1. One physical sensor node can expose many sensor channels.
2. A channel represents one measurable value.
3. Sensor types may include:
   - soil moisture
   - air temperature
   - air humidity
   - light intensity
   - pH
   - water level
4. Every node must have a unique device code.
5. Only registered/active devices are accepted for normal collection.
6. Sensor location can use:
   - GPS latitude/longitude, or
   - local demo/reference coordinates
7. Sensor data may be temporarily stored on the node until a gateway approaches.

---

## 5. Sensor Reading Rules

Every accepted reading must identify:

- sensor channel
- value
- measurement time
- collection/source identity
- source record key for duplicate prevention

Optional context:

- mission
- gateway
- collection time
- quality/validation status

Validation should detect:

- unknown sensor
- unknown channel
- inactive sensor
- malformed value
- missing required field
- invalid timestamp
- duplicate record
- value outside technical validation range when such a range exists

A duplicate reading must not be inserted again.

---

## 6. Gateway Rules

A mobile gateway can be ESP32, Raspberry Pi, or another approved device.

Responsibilities:

1. discover registered sensors
2. authenticate/identify sensors
3. collect sensor data
4. record collection time
5. optionally record location
6. save collected data locally if server/Internet is unavailable
7. synchronize later
8. retry failed synchronization
9. avoid data loss

The gateway communicates with the backend API.

It must not connect directly to PostgreSQL.

---

## 7. Offline Synchronization Rules

### 7.1 Idempotency

The same sync batch may be sent more than once.

The backend MUST return a safe result without duplicating persisted data.

A batch is identified by:

```text
gateway_id + batch_key
```

A sensor record is identified by a unique source key or equivalent deterministic key.

### 7.2 Partial success

A sync batch may contain:

```text
valid records
duplicate records
invalid records
```

One invalid record should not necessarily reject the whole batch.

The response should report:

```text
accepted count
duplicate count
rejected count
error reason per rejected item
```

### 7.3 Retry

If the gateway times out without receiving confirmation, it may resend the same batch.

That retry must be safe.

---

## 8. UAV Rules

The UAV is treated as an operational asset.

Backend may track:

- status
- model
- battery
- latest seen time
- assigned gateway
- telemetry
- mission assignment

Actual autopilot behavior such as stabilization, waypoint navigation, RTL, and low-level flight control belongs to the UAV/autopilot system, not backend business logic.

---

## 9. Mission Definition

A mission is one planned data-collection operation.

A mission can contain:

- one farm
- zero or one assigned UAV during planning
- zero or one assigned gateway during planning
- multiple target sensor nodes
- multiple waypoints
- scheduled start time
- operational notes
- mission result
- collection attempts
- telemetry when available

---

## 10. Mission Status

Baseline mission states:

```text
PENDING
SCHEDULED
RUNNING
COMPLETED
FAILED
CANCELLED
```

Meaning:

### PENDING

Mission exists but is not yet ready/scheduled.

### SCHEDULED

Mission has a future/defined schedule and required planning data.

### RUNNING

Mission is currently being executed or tracked.

### COMPLETED

Mission execution ended successfully according to completion criteria.

### FAILED

Mission cannot complete due to operational/device/collection error.

### CANCELLED

Mission was intentionally stopped before normal completion.

---

## 11. Mission Status Transitions

Allowed baseline transitions:

```text
PENDING   → SCHEDULED
PENDING   → CANCELLED

SCHEDULED → PENDING
SCHEDULED → RUNNING
SCHEDULED → CANCELLED

RUNNING   → COMPLETED
RUNNING   → FAILED
RUNNING   → CANCELLED
```

Terminal states:

```text
COMPLETED
FAILED
CANCELLED
```

Do not allow transitions out of a terminal state unless a future explicit reopen/retry feature is designed.

---

## 12. Mission Creation Rules

To create a mission:

1. farm must exist and be active
2. creator must have ManageMissions permission (FarmAdministrator or FarmOwner)
3. selected sensors must exist
4. selected sensors must belong to the selected farm
5. duplicate target sensor IDs are not allowed
6. waypoint sequence numbers must be unique
7. assigned UAV/gateway must exist if supplied
8. mission begins as `PENDING` unless creation request explicitly satisfies scheduling rules

---

## 13. Mission Scheduling Rules

To change mission to `SCHEDULED`:

- mission must not be terminal
- scheduled start must be provided
- mission must contain at least one target sensor
- route/waypoint requirements must be satisfied for the active prototype approach
- assigned operational equipment must be valid if required by deployment

If two missions cannot share the same UAV at overlapping times, scheduling must detect conflicts.

Initial implementation may use a simple overlap check.

---

## 14. Mission Start Rules

A mission can become `RUNNING` only from an allowed state.

Before starting, validate:

- mission exists
- mission is not cancelled/completed/failed
- selected targets still exist
- assigned gateway/UAV are available when required
- required planning data exists

Starting a mission records:

```text
started_at
status = RUNNING
mission log entry
```

The backend status change means tracking has started.
It does not mean the backend directly sends motor/flight commands.

---

## 15. Mission Completion Rules

A mission may become `COMPLETED` when execution has ended and results are recorded.

Completion should capture:

```text
completed_at
target success/failure summary
operator notes when provided
```

A mission may still have failed individual collection targets while being considered operationally completed if project policy allows "completed with partial collection".

If this distinction is later required, add an explicit result summary rather than adding a new mission status without design review.

---

## 16. Mission Failure Rules

A mission may fail due to:

- gateway communication failure
- UAV operational issue
- critical battery issue
- unrecoverable sensor collection failure
- operator-declared operational failure

Failure should preserve:

```text
failure_reason
completed_at or failure timestamp
mission log
collection results already received
```

Do not delete partial mission data after failure.

---

## 17. Mission Cancellation Rules

Cancellation is allowed before terminal completion.

Cancellation should:

```text
set status = CANCELLED
record time
record the authorized human user
record optional reason
append mission log
```

Already collected data remains stored.

---

## 18. Mission Targets

Each selected sensor becomes a mission target.

Target status baseline:

```text
PENDING
COLLECTED
FAILED
SKIPPED
```

Rules:

- target must belong to same farm as mission
- one sensor appears once per mission
- collection may be attempted multiple times
- every attempt is recorded separately

---

## 19. Collection Attempts

One target may have multiple attempts.

Every attempt records:

- attempt number
- start
- finish
- success/failure
- number of records
- error code/message

Example:

```text
Target 10
  Attempt 1 → TIMEOUT
  Attempt 2 → SUCCESS
```

Do not overwrite Attempt 1 when Attempt 2 succeeds.

---

## 20. Waypoint Rules

A mission may contain multiple waypoints.

Each waypoint:

- belongs to one mission
- has a unique sequence number inside that mission
- may contain GPS coordinates
- may contain local/reference coordinates for prototype/demo
- may contain altitude
- may contain action/hold metadata

Backend stores waypoints for planning/monitoring.

The autopilot/UAV-side system decides how to physically execute them.

---

## 21. Telemetry Rules

Telemetry is optional and stored when available.

Possible fields:

- UAV position
- altitude
- battery
- current waypoint
- flight status
- recorded time

Telemetry is time-series history.

Do not overwrite previous telemetry points with only the latest value.

The API may expose a separate "latest telemetry" query.

---

## 22. Alert Rules

The system detects abnormal conditions from configured rules.

Alert types include:

```text
SENSOR_THRESHOLD
SENSOR_DATA_TIMEOUT
SENSOR_LOW_BATTERY
GATEWAY_ERROR
GATEWAY_OFFLINE
UAV_LOW_BATTERY
MISSION_ERROR
```

An alert must reference the relevant entity where possible.

Examples:

```text
sensor threshold alert → sensor_channel_id
gateway error          → gateway_id
mission error          → mission_id
UAV low battery        → uav_id
```

A `GATEWAY_ERROR` without `gateway_id` is invalid.

---

## 23. Sensor Threshold Rules

A threshold may define:

```text
min_value
max_value
data_timeout_minutes
low_battery_percent
```

Threshold alert logic:

```text
value < min_value  → alert
value > max_value  → alert
```

If one side is null, only evaluate the configured side.

Do not create a new identical open alert every time the same reading condition is observed.

Prefer either:

- update existing open alert metadata, or
- suppress duplicates until condition clears/closes

The exact suppression strategy must remain consistent.

---

## 24. Data Timeout Rule

A sensor data-timeout alert is created when:

```text
current time - last valid reading time > configured timeout
```

Timeout evaluation should use UTC.

Inactive sensors should not automatically generate monitoring alerts unless explicitly required.

---

## 25. Alert Lifecycle

Status:

```text
OPEN
ACKNOWLEDGED
CLOSED
```

### OPEN

System detected condition.

### ACKNOWLEDGED

A user has seen/accepted responsibility for handling it.

### CLOSED

Condition was resolved or administrator closed the case.

Every handling action should append an `alert_histories` record.

Do not erase previous notes.

---

## 26. Notification Rules

Notification channels:

```text
WEB
EMAIL
```

Typical flow:

```text
Alert created
   ↓
Create web notification
   ↓
If email configured/required
   ↓
Send email
   ↓
Record delivery result
```

A failed email send must not roll back the underlying alert.

---

## 27. Authentication Rules

Human users authenticate with email/password.

Passwords:

- never plaintext
- always hashed

Password recovery uses a cryptographically random token emailed to the active account. Only its SHA-256 hash is stored; it expires after 15 minutes and is consumed atomically once. Resending after a 60-second cooldown invalidates the earlier token. Public responses do not disclose account existence or email delivery outcome. Requesting recovery never changes the password.

Changing one's password requires a valid human JWT and the current password. Reset and change require a new password of 12–1024 characters and invalidate all old access/refresh sessions and outstanding reset tokens. Concurrent resets cannot both succeed. Account password versions also reject tokens issued concurrently using stale credentials.

Admin user creation cannot assign `FarmAdministrator`, alone or combined with other roles. This restriction is enforced in backend validation; the separate role-update operation and seeded administrator accounts retain their existing rules.

JWT access token:

- short-lived
- sent as Bearer token

Refresh token:

- persisted securely
- expires
- can be revoked
- rotated on refresh
- old token invalid after successful rotation

A revoked refresh token must not issue a new access token.

---

## 28. Authorization Rules

| Policy | FarmAdministrator | FarmOwner | FarmEngineer | Technician |
|---|---|---|---|---|
| ManageUsers | Yes | No | No | No |
| ManageFarms | Yes | No | No | No |
| ReadFarmData | Yes | Yes | No | No |
| CreateDevices | Yes | No | No | No |
| ManageDevices | Yes | No | No | No |
| ConfigureThresholds | Yes | No | No | No |
| ManageMissions | No | Yes | No | No |

Human users authenticate with JWT Bearer. Gateway/device endpoints use independent Device Authentication with both `X-Api-Key` and `X-Gateway-Code`; human JWTs never substitute for device credentials. Device credentials do not grant access to human endpoints.

Administrator and assigned FarmOwner may read general farm data. Administrator manages farms, devices, thresholds and alert resolution; FarmOwner operates routine missions. All four supported roles may access their own notifications. Engineer/Technician contextual workflow modules are pending implementation.

FarmAdministrator has global farm access without membership. FarmOwner requires a current `user_farms` assignment to access a farm. Engineer and Technician require contextual workflow authorization; farm membership alone grants neither role general farm access. Roles still come exclusively from `user_roles`/`roles`.

UavDeviceOperator is retired from supported authentication and assignment. Historical mission fields such as `operatorNotes` remain operational notes, not authorization roles.

Backend policy enforcement is mandatory; do not rely on frontend visibility.

---

## 29. Audit and History Rules

Preserve important operational history:

- mission status changes
- mission logs
- collection attempts
- alert handling
- sync batches
- sensor readings
- telemetry

Avoid hard delete for these records.

---

## 30. Time Rules

All backend timestamps are UTC.

Use `DateTimeOffset` or equivalent UTC-safe representation.

Frontend may convert to local time for display.

---

## 31. Report Rules

Reports may summarize:

- sensor data
- device status
- alerts
- missions
- collection success/failure

Reports must be generated from persisted backend data and should honor role authorization.

---

## 32. Performance Rules

Normal web operations should target approximately three seconds or less under normal operating conditions.

Newly synchronized sensor data should appear on the dashboard within approximately ten seconds under normal connectivity.

Do not run unbounded queries for:

- sensor readings
- telemetry
- alerts
- mission logs

Always support date filters and/or pagination.

---

## 33. Data Safety Rules

The backend must:

- validate device payloads
- prevent duplicate readings
- preserve offline-synced data
- use database constraints where possible
- use transactions for multi-table operations that must be atomic

Examples requiring transactions:

```text
refresh-token rotation
mission creation with targets and waypoints
sync-batch persistence
alert creation plus initial history/notification records
```

---

## 34. Scope Guardrails

Do not add these to backend unless explicitly requested later:

- direct motor control
- flight stabilization logic
- autonomous collision avoidance
- crop image AI
- computer vision pipeline
- low-level MAVLink flight-control logic

Backend can store information from those systems, but should not own their low-level control logic.


## Farm-level access control

ROLE AUTHORIZATION answers "What is the user allowed to do?" FARM AUTHORIZATION answers "Which farm is the user allowed to do it on?" Both checks apply to human farm-scoped endpoints; the six-role-policy matrix above remains unchanged.

- FarmAdministrator has global access, with no `user_farms` row required.
- FarmOwner accesses assigned farms only. Engineer and Technician cannot use general farm endpoints. No assignments means empty scoped lists and aggregates; explicit existing resources outside access return 403.
- Only FarmAdministrator manages assignments through GET/POST `/api/farms/{farmId}/members` and DELETE `/api/farms/{farmId}/members/{userId}`.
- Assignment requires an existing active FarmOwner user. Administrators (including mixed admin/owner roles) cannot be assigned. Assigning/removing membership never changes global roles.
- Only administrators create farms; owner membership is assigned explicitly afterward. Existing farms/users receive no automatic assignments during migration.
- Current database roles and memberships are checked per operation. Removing a membership immediately denies subsequent requests using the same JWT. Stale memberships cannot grant access without a permitted current role.
- Farms, zones, nodes/channels, readings/history/latest/comparison, thresholds, missions and their child data/telemetry, alerts and farm-derived dashboard/report aggregates are scoped. Lists are filtered in SQL before paging/counting/aggregation. Every explicit farm/resource filter is authorized.
- Alerts resolve their farm through SensorChannel -> SensorNode -> Zone -> Farm, otherwise SensorNode -> Zone -> Farm, otherwise Mission -> Farm. Alerts without such an association are administrator-only. Gateway/UAV identity alone does not establish a farm.
- New alert notifications target administrators and eligible members of the resolved farm. Notification APIs retain user-specific ownership checks, including historical notifications after membership removal; they never expose another user's notification.
- Historical mission target IDs, outcome/status and sequence remain part of mission history. If a target sensor has since moved outside the viewer's accessible farms, its current `sensorName` is null rather than exposing live metadata from another farm.

UAV/Gateway catalog access and mission eligibility now use explicit RentalDeviceAssignment records linked to farms and rental periods; the physical equipment entities remain separate from farm ownership.

Direct UAV/Gateway catalog APIs scope FarmOwner reads to unreturned rental assignments with current linked owner/farm access; Admin retains global catalog access. Farm-scoped device reports/dashboard gateway counts use unreturned rental assignments in accessible farms (or the requested authorized farm), requiring the linked Owner for non-admin reads. Historical missions do not grant current equipment access; new assignments appear before any mission. An administrator's unfiltered aggregate remains global. Sensor-type definitions are a global catalog.

Gateway/device authentication remains X-Api-Key + X-Gateway-Code. `user_farms` is only for human users and is never applied to device identity or required for telemetry/sync ingestion. Human telemetry reads require mission-farm access.

Response conventions: 401 without valid authentication; 403 for denied role/farm access; 404 for nonexistent resources; 409 for duplicate membership; 400 for invalid request data; 422 for ineligible membership targets.

## Device mission lifecycle and explicit target assignment

- Human/web users create and schedule missions under existing role/farm rules.
  TargetAssignments explicitly links SensorNodeId to WaypointSequenceNo with a
  unique positive target SequenceNo. The referenced waypoint must be submitted
  in the same plan. Legacy SensorNodeIds supports drafts; when both forms are
  supplied their sets must agree. Scheduling and starting require complete
  target-to-waypoint mappings and active sensors in the mission farm.
- The assigned gateway pulls only its SCHEDULED missions, ordered by scheduled
  start then ID. Pull is a read and is allowed before scheduled time; it returns
  only one mission. An empty queue is successful with null data.
- Download validation/local persistence/verification is gateway responsibility.
  A downloaded ACK appends one DOWNLOADED device log and keeps SCHEDULED. READY
  and DOWNLOADED are not new backend mission statuses.
- After local START, the gateway must receive backend /start success while still
  online, before disconnecting to execute offline. Shared MissionLifecycle uses
  existing MissionRules, active resource checks, schedule validity, explicit
  mapping and reservation overlap checks. Start sets RUNNING and StartedAt.
- After safely landing and reconnecting, the gateway submits readings and
  collection outcomes through the existing sync endpoint with MissionId.
  Completion requires at least one target and none PENDING; FAILED/SKIPPED target
  outcomes continue to permit operational completion under existing rules.
- Device fail requires FailureReason, sets CompletedAt and preserves existing
  MISSION_ERROR alert generation. Device cancel uses existing cancellation
  transitions and represents the gateway's completed physical abort handling.
  The backend does not issue flight or motor commands.
- Device identity uses existing X-Gateway-Code + X-Api-Key. Route gateway and
  mission assignment are both enforced. Device services never require human
  farm membership or JWT. Logs use GatewayId with null UserId; human transition
  logs retain UserId with null GatewayId.
- Writes lock the mission in a transaction before ownership/state decisions,
  then acquire equipment locks in existing order. Concurrent retries serialize.
  Repeated downloaded in SCHEDULED adds no log; repeated start in RUNNING or
  complete in COMPLETED does not change timestamps or logs. Failed retry must
  have the same trimmed reason. Repeated cancel preserves the original outcome.
  Other invalid/terminal transitions remain conflicts, including a web cancel
  that wins the lock before device start.
- Local and GPS coordinates remain supported; backend altitude validation uses
  the numeric storage range, not a fixed 40 cm ceiling. ESP32 performs final
  configurable flight-safety validation and local execution.

New databases require explicit administrator bootstrap via configured Development seed credentials. Administrators from older deployments should rotate the historical sample password or deactivate that account.

## Gateway credential rules

- ManageDevices remains FarmAdministrator/FarmOwner; gateway catalog access is global under the existing policy, not an invented farm ownership relationship.
- Create and rotate require an active gateway. There is at most one active credential per gateway; duplicate creation is a conflict.
- Rotation atomically revokes the old key. Revocation is soft/idempotent and remains available on an inactive gateway.
- API keys have at least 256 bits of entropy; only SHA-256 hashes and an 8-character identification prefix persist. Raw keys are returned once at issuance, never retrievable later.
- Device authentication requires both an active gateway and active/unrevoked database credential. Invalid requests do not update LastUsedAt. No configuration-key fallback is permitted.
- The UI only presents credential management to DEVICES_MANAGE users for gateways. One-time keys live only in the open dialog, are discarded on close/account change, and are never saved in browser storage or URLs.
# Admin flight-test rules

An admin may request an independent gateway/UAV flight test, executed by firmware:
reach1m, hold continuously3seconds, land with telemetry confirmation. The backend
queues and records it; it never sends Tello UDP flight commands itself.
Only the current active FarmAdministrator role creates/reads these requests.
Device authentication separately restricts claim/result to the assigned gateway.

Statuses: QUEUED, CLAIMED, COMPLETED, FAILED, RECOVERY_REQUIRED, EXPIRED.
QUEUED expires after120seconds. CLAIMED and RECOVERY_REQUIRED reserve both gateway
and UAV indefinitely; no automatic retry may cause another takeoff. Equipment edits
and mission schedule/start conflict with active reservations. An exact request-key
retry returns the existing test; conflicting result retries are rejected.
COMPLETED requires connection, takeoff, altitude, duration and landing evidence.
A failure before takeoff does not fabricate landing evidence; it may close an
interrupted queued/expired claim as FAILED with takeoff_attempted=false and zero
flight measurements. A failure after takeoff without confirmed landing must remain
RECOVERY_REQUIRED. Existing mission statuses and sensor records are unchanged.

## Geographic boundary rules

Farm/Zone boundaries are optional simple polygons with one exterior ring. Validate longitude/latitude ranges, distinct vertices, positive area and non-intersection. Close the ring before persistence. Boundary coordinates are longitude-first; center fields are calculated as the mean of distinct vertices, matching Turf.centroid. Zone polygons must be covered by the parent polygon when present; shared edges are allowed. A Farm update cannot exclude an existing child boundary. Legacy center-only records remain valid. This feature does not enforce sensor or mission geofences.
# Tello mission readiness

UAV models containing `Tello` (case insensitive) use the ESP32 `mission_flight` planning limits at schedule and start, including scheduled create/update: local coordinates in meters (no GPS conversion), ±100m bounds, whole-centimeter precision, 1–16 waypoints, 1–8 targets, 0.8–1.2m required altitude (nominal 1m), 0–30s hold, and MOVE/HOLD/COLLECT actions. Normalize WAIT to HOLD and COLLECT_SENSOR to COLLECT; omitted action/hold become MOVE/0. Every target maps to COLLECT and every COLLECT has targets. Generic UAV rules are unchanged.

Validate axis movements including automatic return to takeoff origin: zero is allowed, nonzero must be at least 0.2m. Limit routes to 128 steps, counting two markers per waypoint and axis segments up to 1m, including return. This is plan compatibility validation only; firmware owns flight execution, altitude control, return and landing.

Tello device starts require a prior download acknowledgment. Lost start responses/reboots may retry `/downloaded` after RUNNING only when the same gateway's existing DOWNLOADED log proves a prior acknowledgment; this does not append another log or change timestamps/status. Scheduled first acknowledgments and existing idempotent start behavior remain intact.


### Tello local start

Tello missions enter RUNNING through the assigned gateway after its download
acknowledgment. Human start is rejected; scheduling alone never launches the UAV.
This preserves the scheduled download queue until the gateway explicitly starts.

## Scheduled launch with operator confirmation
The web can authorize the assigned gateway to begin a Tello mission without changing
laptop Wi-Fi. This authorization is not a direct flight command: the gateway owns
preflight checks and flight control. Confirmation is tied to the downloaded plan revision
and current device boot session, requires fresh readiness, and is allowed from 10 minutes
before schedule until min(start + 60 seconds, end). No approval, stale session, early
consume or expired window permits flight. An expired mission is cancelled on the next
device readiness report with MISSED_LAUNCH_WINDOW. No automatic late catch-up occurs.
Concurrent consumes serialize with other reservations and transitions; exactly one
returns START_ACCEPTED. A reboot/lost consume response requires reconciliation and must
never replay takeoff. RUNNING indicates accepted execution, not observed physical flight.
While the gateway connects to Tello it cannot receive an immediate web stop command.






User creation (`POST /api/users`) requires one or more distinct supported non-administrator roles in `roles`.
Missing/null, empty, duplicate or unsupported roles are rejected with HTTP 400.
The existing prohibition on creating FarmAdministrator accounts remains.


### Audit remediation recovery rules
- Unknown-time/all-null sensor records are durably archived, never assigned fabricated
  measurement times or included in normal analytics/threshold evaluation.
- Partial sync retries reconsider rejected indexes; accepted outcomes are stable.
- A recovered flight test requires gateway-confirmed landing and unchanged original
  failure evidence before releasing its reservation as FAILED.

### Updated SRS role migration (2026-10-28)

Migration `20261028065024_UpdatedOperationalRoles` adds Technician without converting legacy operator accounts. Legacy role rows and memberships remain inert audit data. Only explicit administrator assignment grants Technician. Downgrade preserves assigned Technician rows; re-upgrade is idempotent. No application database migration has been run by this task.

Engineer/Technician job context and rental-based device scoping remain pending subsequent phases; the current generic farm API intentionally denies these roles. Device credentials are preserved.

### Consultation intake and follow-up (Phase 2, partial)
`POST /api/consultations` is anonymous and returns only `{ id, status }` in the data envelope. Contact name/phone, farm location, service need and content are required; email and farm area (hectares) are optional. Submission persists NEW plus history and queues WEB/EMAIL notifications for active Agricultural Engineers atomically.

Agricultural Engineers use `GET /api/consultations?inbox=true` for unassigned summaries or the default list for their own work, with standard paging/search. Summaries omit contact fields. `POST /api/consultations/{id}/claim` atomically assigns the current engineer and transitions NEW to IN_PROGRESS; a competing/repeated claim returns 409. Detail GET and `POST /api/consultations/{id}/follow-ups` require the assigned current engineer. Follow-up body contains required `notes`, `contactResult`, `nextAction`; events append rather than replacing earlier notes. No unrestricted status PATCH exists.

Literal statuses, claim-based routing, field length limits and optional area in hectares are implementation assumptions where SRS does not specify them. Survey/proposal/deposit/submission are described in the later checkpoints below; consultation cancellation/completion remain pending. A submitted consultation grants no farm/account/rental privileges.

### Farm survey revisions (Phase 2, partial)
The assigned Agricultural Engineer records a survey with POST `/api/consultations/{id}/surveys`. Body: `expectedRevision` (0 initially), `farmName`, `farmLocation`, optional `farmArea` in hectares, `monitoringNeeds`, optional `notes`, and 1–100 relational `zones`. Each zone has `name`, optional `crop`, optional `cropAgeDays`, optional `symptoms`, and required `installationLocation`. Optional unknown values stay null; zero crop age is distinct from unknown.

GET on the collection returns paged revision summaries, newest first. GET `/{surveyId}` returns a specific immutable revision. Every save appends a revision and consultation history event in one transaction. A stale expectedRevision returns 409 without overwriting history. Writes require an IN_PROGRESS consultation and its assigned active Engineer; owner identity is not inferred from a public email or phone. Admin/owner contextual survey reads and linkage are described below; survey image uploads remain pending. Existing farm/zone inventory is not created or modified by recording a survey.

Implementation assumptions: survey revisions are snapshots per consultation, area uses hectares, crop age uses days, zone names are unique within a revision. These units and limits are not prescribed literally by the SRS. SRS optional survey images remain an open requirement, not represented by arbitrary external URLs.

### Consultation customer/farm binding and survey sharing
Administrator may read consultation summaries/details through the existing GET endpoints, but cannot claim work, record surveys or add engineer follow-up solely by holding the administrator role. PUT `/api/consultations/{id}/customer-farm` accepts `{ ownerId, farmId }`, requires an active FarmOwner with current membership in that farm, and appends CUSTOMER_BOUND history. Binding is only permitted during IN_PROGRESS. Repeating the same binding is idempotent; changing an existing binding returns 409 to prevent sharing earlier customer records with a different account. This one-time binding is an implementation assumption until a separately authorized correction flow is specified.

GET `/api/farms/{farmId}/survey-consultations` returns paginated linked consultation summaries; owners see only their own linked records and must retain current farm membership. GET consultation survey list/detail permits Admin, assigned Engineer, or explicitly linked Owner with current membership. Owner access does not include internal consultation contact/follow-up details and never permits survey edits. Public email/phone values grant no account or farm access. Admin performs binding in the consultation detail UI; Admin/Owner access shared surveys from the farm page.

Migration `20261028122649_ConsultationCustomerFarm` adds nullable owner/farm references with RESTRICT foreign keys and owner/farm index. Existing requests remain unbound. No application database migration was executed. Survey images and installation review/jobs remain pending; proposal/deposit/submission are described below.

### Device proposals and installation submission (Phase 2 checkpoint)
GET `/api/consultations/{id}/proposals` (paged newest first) and `/{proposalId}` allow Administrator, assigned Engineer, or linked Owner retaining current farm membership. POST collection requires assigned Engineer and body `{ expectedRevision, surveyId, rentalMonths, requestedInstallationAt, notes, lines: [{ surveyZoneId, deviceType, quantity, installationLocation }] }`. Each save appends an immutable revision; survey and all referenced zones must belong to this consultation. A stale expectedRevision returns 409.

POST `/{proposalId}/confirm-plan` records customer agreement by the assigned Engineer. POST `/{proposalId}/confirm-deposit` records external deposit confirmation by that Engineer or Administrator. Both require `{ note }` evidence/reference; no payment gateway is involved. Transitions are DRAFT -> PLAN_CONFIRMED -> DEPOSIT_CONFIRMED -> SUBMITTED; confirmation/submission requires the newest proposal and newest survey. Earlier versions and confirmation history remain intact. A revision does not inherit confirmations.

POST `/{proposalId}/submit-installation` requires assigned Engineer, confirmed plan/deposit, a linked currently authorized Owner/farm, an active farm and future requested installation time. Creates a separate SUBMITTED installation request and administrator WEB/EMAIL notifications atomically. Duplicate submission returns 409. Admin review/assignment and downstream rental activation are still pending Phase 3/4, not implied by submission.

Assumptions where the SRS gives no literal limits: rental duration 1–120 months, 1–100 relational proposal lines, quantity 1–10000, confirmation note required up to 2000 characters. Device type is a descriptive proposal value; inventory assignment occurs in the later installation/rental workflow. No application database migration has been run.

### Installation request review
GET `/api/installation-requests` returns paginated scoped summaries: all for Administrator, assigned consultation requests for Engineer, linked requests for Owner with current farm membership. GET `/{id}` includes submitted proposal devices, rental duration, requested appointment, plan/deposit confirmation evidence and review decision. Technician has no request access merely through the technician role.
POST `/{id}/approve` or `/{id}/return` requires Administrator and `{ note }` (nonblank, max 2000). Only SUBMITTED may transition to APPROVED or RETURNED. Approval rechecks confirmed proposal evidence, future requested appointment, active farm and current owner membership. Approval authorizes scheduling only; it creates neither a job nor a rental. Return and approval both retain reviewer/time/note, append consultation history, and notify the submitting engineer through WEB/EMAIL.
A returned request remains immutable history. The assigned engineer creates a new proposal revision, records plan/deposit confirmations for that revision, and submits a separate request. Existing pending/approved requests block duplicate submissions. Repeated or conflicting review returns 409. All review writes serialize on the consultation/request; authorization is rechecked from current database roles.
Implementation assumption: review notes are required for approval as well as return. SRS explicitly requires a return reason and does not prescribe literal enum names or note length. Technician assignment/report/owner confirmation/final approval remain Phase 3 follow-up work.

### Installation job assignment and work queue
POST `/api/installation-requests/{id}/jobs` requires current Administrator, an APPROVED request, active Technician and future appointment; body `{ technicianId, scheduledAt, note }`. There is at most one job per request. GET `/api/installation-jobs/technicians` is an administrator-only paginated list of active technician IDs/names. GET `/api/installation-jobs` returns scoped paginated jobs; GET `/{id}` includes the submitted survey location, proposed device lines and append-only job history. Admin sees all; Engineer requires assigned consultation; Owner requires linked identity/current farm membership; Technician requires current assignment. Job access never grants general farm access or exposes deposit/contact records.
POST `/api/installation-jobs/{id}/assignment` requires Admin and `{ expectedRevision, technicianId, scheduledAt, note }`; changes assignment/appointment on ASSIGNED or IN_PROGRESS work, resets ASSIGNED, advances revision and preserves previous events. POST `/{id}/start` requires current assigned Technician and `{ expectedRevision }`, changes ASSIGNED to IN_PROGRESS and advances revision. Stale revisions and invalid transitions return 409; nonassigned technicians return 403. Assignment checks current role/status under ordered user locks and serializes job mutations. Notifications inform the assigned technician, displaced technician and linked owner when appointment/assignment changes.
Implementation assumptions: appointment is a single UTC instant (no duration or invented calendar conflict policy); reassignment/rescheduling resets work to ASSIGNED and requires technician start again. Starting before the appointment is allowed because SRS specifies no start-time window. Notes required, max 2000. Reports, checks, evidence images, owner confirmation and final Admin approval remain pending; IN_PROGRESS is not completion or rental activation.

### Installation report versions and handover decisions (backend checkpoint)
GET `/api/installation-jobs/{jobId}/reports` and `/reports/{id}` use the same current job read scope. POST `/reports` requires current assigned Technician, IN_PROGRESS/REWORK and expected job revision. Body: `{ expectedRevision, notes, issues?, devices: [{ proposalLineId, sensorNodeId?, uavId?, gatewayId?, installationLocation, accessoriesChecked, connectivityPassed, operationPassed, testResults }] }`. Each device row references exactly one registered active asset, each physical device appears once, and every proposed line quantity must be covered. Sensor nodes must belong to the job farm. Outcomes are required booleans (omitted is invalid); failed checks require issue details. Persisted reports/checks are immutable revisions; report submission changes job to REPORT_SUBMITTED and notifies Owner/Admin.
POST `/confirm-handover`, `/approve`, `/return` take `{ expectedRevision, reportId, note }` and require the latest report and current job revision. Linked current FarmOwner confirms REPORT_SUBMITTED -> OWNER_CONFIRMED. Admin approves OWNER_CONFIRMED -> APPROVED only if all checks pass, or returns REPORT_SUBMITTED/OWNER_CONFIRMED -> REWORK with reason. Decisions and confirmations retain actor/time/note on the precise report; subsequent report versions do not inherit confirmation. All changes append job history and queue notifications transactionally. Approval does not activate rental.
Assumptions: all three checks apply to every reported device; up to 1000 checks per report; issues are descriptive, failed checks are the mechanical approval gate. Device types are the proposal's free-text descriptions, not a new catalogue taxonomy. UAV/gateway exclusivity and actual farm assignment are still required in the rental phase. Secure images, a technician asset-selection/report-entry UI, broader concurrency/negative regression cases and live browser E2E remain incomplete; this checkpoint is not full UC11–13 completion.

### Administrator device allocation and technician report entry
PUT `/api/installation-jobs/{id}/devices` requires current Admin and `{ expectedRevision, note, devices: [{ proposalLineId, sensorNodeId?, uavId?, gatewayId? }] }`. Exactly one typed active registered device per entry, no duplicate physical devices, exact proposal quantities, sensor farm scope. Only ASSIGNED/IN_PROGRESS/REWORK accept changes. Prior active allocation records receive released_at, new rows retain device code/name snapshots and allocating actor/time; job revision/history advance atomically. Filtered unique indexes prevent overlapping active allocations across jobs, including concurrent requests; conflicts return 409 and roll back replacement.
GET the same route uses current job read scope and exposes only current allocated device names/codes/typed IDs. Technician report submission must exactly match this allocation, closing the earlier broad UAV/gateway input eligibility. Frontend admin selects from existing registered catalogs (sensors filtered to farm), technician form loads only job allocation and requires explicit accessory/connectivity/operation results, locations, evidence and notes. Failed checks require issues. Successful submission returns to persisted job/report state; errors keep draft values. No arbitrary device-ID entry in the technician form.
Reservations are retained after installation approval for the upcoming rental lifecycle; rental activation/return/replacement must integrate these records before Phase 4 is complete. Existing pre-allocation reports remain historical but new submissions require explicit allocation. No automatic inferred device assignment or production database migration occurs.

Proposal capacity correction: device quantities now have a per-line maximum of 1000 and a total proposal maximum of 1000, matching allocation/report limits. This replaces the earlier 10000-per-line assumption and prevents an accepted proposal becoming impossible to report. Tests cover single-line overflow and aggregate overflow; SRS does not prescribe these numerical limits.

### Evidence upload assumptions
Survey and installation report images are optional, immutable per revision and readable only with their parent record. Implementation limits (not SRS-prescribed): five PNG/JPEG images, two MiB each. No SVG, arbitrary external URLs or public storage paths. Backend validates declared MIME, file signatures and base64/size/count; it does not transcode or perform image-content analysis. Owner confirmation and administrator review apply to the exact report including its image evidence.

### Rental assumptions and expiration processing
Statuses DRAFT → ACTIVE → EXPIRED → ENDED are implementation choices for SRS UC14/15, BR30–33. Admin explicitly activates within the agreed period. An externally confirmed extension of ACTIVE/EXPIRED contracts reactivates only with valid current owner/farm/device assignments. DRAFT may be ended with explicit physical return confirmation; no contract/device deletion occurs. Ending requires confirmation for all devices; partial retrieval is not modeled here.
`RentalExpiration` settings: Enabled=true, IntervalSeconds=3600, WarningDays=7, BatchSize=100 by default. Bounds: interval1–86400 seconds, warning0–365 days, batch1–1000. Worker queues WEB/EMAIL notices to eligible linked owner and Admin; repeated processing for the same end date is idempotent. Read status is effectively EXPIRED at end time even before a worker tick. Reserved equipment remains unavailable until retrieval. Mission rental gating and replacement workflow are subsequent required phases, not provided by expiration status alone.

### Rental eligibility for UAV mission operations
The active rental must belong to the mission creator, including validation during gateway download/readiness/start. Farm membership alone does not authorize use of another owner's rental. Only the mission creator may edit, schedule, change status, add notes, or approve launch; other members of the same farm cannot perform these actions. Existing read access is still farm-scoped and requires a separate ownership-scope audit.
Selecting a UAV/gateway in a mission plan, scheduling, starting, confirming a Tello launch, accepting gateway readiness and first download acknowledgment requires unreturned equipment assigned by an ACTIVE rental to the mission farm. Rental must have started, must not be expired at the current time, and must cover the scheduled mission end. Linked rental owner must retain active FarmOwner membership. Incomplete drafts with no selected UAV or gateway may still be saved; they cannot be scheduled or launched without eligible equipment.
Rental changes and expiration processing share the existing flight reservation transaction lock with mission operations. Explicit equipment retrieval is rejected while an affected mission is RUNNING or a flight test is active/recovery-required. Rental expiry does not block cancellation, completion, failure reports, telemetry or offline backlog synchronization; safe terminal/ingestion paths preserve existing validation. Equipment catalog scope/UI filtering remains a separate Phase5 requirement.

### Rental equipment UI and catalog
Owner catalog membership derives from RentalDeviceAssignment and current linked owner/farm access, not prior mission use or arbitrary frontend farm IDs. Frontend planning requires matching active rental farm and current period; changing farm clears chosen equipment. Inventory displays the rental period/status and filters by actual rental farm. Admin retains visibility of unallocated inventory. Mission backend validation remains authoritative for scheduled end and competing reservations.

Operational mission notes are append-only mission-log entries attributed to the current owner and server time. They are accepted for authorized farms even after terminal status, preserving original planning notes, lifecycle state and collection evidence. Text is required and bounded to2000 characters. The dedicated notes endpoint does not bypass mission start/complete rules or synthesize telemetry/results.

Mission images attach to immutable operational-note history and may document observations or terminal outcomes. They do not assert successful collection or change mission status. Only authorized Owner writes and Admin/authorized Owner reads are allowed. UI loads the evidence of an individual note on demand; list/poll responses contain only image counts. Same image signature/size/type validation as survey and installation evidence applies.

Device incident intake uses the rental assignment identity to preserve the device/contract lineage. A returned device cannot receive a new incident via that assignment, but its recorded incident history remains visible under current farm authorization. Expiry alone does not prevent reporting a physically assigned device problem. OPEN is an implementation status assumption. Creation shares the flight/rental advisory lock, so device return and incident eligibility serialize. Admin notifications use the existing transactional delivery queue.

ServiceJob is separate from InstallationJob. MAINTENANCE/REPAIR and ASSIGNED/IN_PROGRESS are implementation literals for initial service scheduling. Admin changes assignment/appointment with optimistic revision; current role and target Technician eligibility are locked before mutation, incident lock serializes duplicate creation. Reassignment revokes the previous Technician's job access immediately and preserves action/actor/technician/appointment/note/time history. Starting work does not assert repair success or change rental/device state. Service reports, Owner confirmation and Admin acceptance follow the service result rules below.

Service report results extend ServiceJob through REPORT_SUBMITTED -> OWNER_CONFIRMED -> CLOSED; Admin return from either review state yields REWORK. These codes implement SRS3.6's submission, operation confirmation and final review steps. Submission requires current assigned Technician and IN_PROGRESS/REWORK. Each report permanently records cause, work, components, explicit pass/fail checks, test details, notes, images and author/time. Only the linked current Owner with farm access confirms the latest submitted version; Admin closure additionally requires both test checks to pass. Failed checks may be submitted and retained for diagnosis/rework but cannot produce successful closure. All writes lock actor/job, validate expectedRevision and atomically store history/notifications. Rework assignment resets ASSIGNED; submitted/confirmed reports cannot be silently reassigned. Returned reports retain original confirmations/decisions and remain readable to current job participants; correction is a new report with fresh confirmation. SRS does not define exact text bounds:4000 for cause/work/components/notes,2000 for tests/decisions are implementation limits. Physical replacement uses the rules below; preventive scheduling remains pending.

### Incident resolution after service approval
A newly reported incident is OPEN. Successful Admin approval of its linked service job marks that incident RESOLVED in the same transaction as the report decision, CLOSED job, audit history and notifications. Confirmation alone, rejected approval and rework do not resolve it. Another incident involving the same device remains independent. OPEN/RESOLVED are implementation literals because SRS3.6 does not prescribe incident status codes. Closure actor/time/note remain in the linked report and job history; there is no arbitrary incident status PATCH or reopening action.

### Replacement lineage and current rental equipment
The assigned Technician proposes and executes an approved service plan. Admin approval of the owner-confirmed report applies any planned physical exchange, preserving the old incident, allocation and rental identities. The successor belongs to the same contract and original installation line. Each exchange retains immutable device codes, assigned Technician, approving Admin, time and note. Reports retain the latest exchange recorded for that report, including an earlier exchange when subsequent service only inspects the device.
Serialize replacement using the shared flight/rental advisory lock before actor/job/contract locks; prohibit old/new equipment in RUNNING missions or active/recovery flight tests, and prohibit target devices already allocated or rented. Include running mission targets when replacing sensors. Require same device kind, active target and same-farm sensors. Preserve unique physical reservations; concurrent reservation failure rolls back old retrieval/deactivation as well as new rows. Increment both job and contract revisions and record histories/notifications in the same transaction.
Operational assumption: retrieved failed equipment becomes inactive, requiring deliberate Admin reactivation after repair. This is not hard deletion and does not remove historical readings or reports. Rental extension/activation validates current unreturned devices; ending a contract checks/retrieves only current devices and preserves earlier ReturnedAt/ReleasedAt values from exchanges. Contract period is unchanged by replacement. Preventive maintenance scheduling remains pending.

### Service work independent of incidents
Every service job has a direct rental device assignment; an incident is optional. Current Owner/farm membership and assigned-Technician access apply equally to incident and independent work. Replacement uses the latest successor assignment or the job's original assignment. Report acceptance and notifications use the contract owner; final approval resolves a linked incident only when present. Preventive work must not fabricate an incident. This establishes the job lifecycle prerequisite; maintenance schedule CRUD and automatic due-job creation remain pending.

### Maintenance schedule administration
Only a current active Administrator manages maintenance schedules. Writes recheck current Admin/Technician roles under user locks and serialize schedule revision changes; concurrent edits at one revision have a single winner. A specific assignment must remain unreturned under a non-ended rental, with active farm/current linked Owner. Device-type schedules are policy configuration; actual device eligibility must be checked when due work is generated. Admin can disable overdue schedules without selecting a new date or an active replacement technician. No hard deletion or incident fabrication. Scheduling does not itself create jobs or notifications yet; the due worker remains pending.

### Maintenance scheduler implementation
The scheduler now creates due work atomically with occurrence records and responsible-user notifications. It uses the shared flight/rental advisory lock, user locks and schedule revision/row lock to serialize with schedule edits, rental end and replacement. Due eligibility is rechecked rather than trusting configuration-time membership. Type schedules expand eligible current assignments; specific scopes follow retained replacement lineage. No eligible targets/inactive Technician leave the original due date unchanged. One current visit per eligible assignment covers missed periods; next date remains anchored to the configured cadence. Occurrence uniqueness plus transaction rollback prevents duplicates. Service history explicitly names automatic scheduling and attributes its configuration to the recorded Admin; the worker does not create a synthetic user or incident. Recipients are deduplicated by user ID, so an Owner who is also the assigned Technician receives one WEB and one EMAIL notification per job. Regression covers forced notification-write rollback and retry, replacement-successor selection, worker disabling and continuation after a failed schedule. Frontend, hosted configuration validation and browser-chain evidence remain pending for full UC29 verification.

### Maintenance editing after replacement
Schedule writes and due processing share the same successor lookup. Keep the original assignment as the schedule lineage root, but validate the current replacement device/contract rather than rejecting an edit because its predecessor was retrieved. Returning the final successor without another replacement still rejects scheduling. A cycle in replacement history rejects processing instead of choosing an arbitrary device. Existing occurrence/job identities and policy snapshots remain unchanged.

### Crop condition intake and visibility
Crop reports are separate from commercial consultation and device incidents. Owner submission requires a current active Owner role and farm membership; inactive farms reject new reports. Optional sensor references must match the selected farm/zone. Images use shared evidence validation. Submission creates immutable SUBMITTED history and Engineer notifications in the same transaction. Owner reads are restricted to the reporter with current membership; Admin monitors all; Engineer sees unclaimed NEW queue entries and own assigned cases. Technician cannot read or submit. Engineer claim, Admin assignment, follow-up and closure/reopen are implemented through report-scoped actions. NEW/IN_REVIEW/AWAITING_INFORMATION/RESOLVED remain implementation vocabulary where the SRS does not specify literal status names.

### Human crop consultation processing
Engineer must receive Admin assignment or claim a NEW report before processing it; only the assigned current Engineer may request information, recommend or resolve. Owner reply requires reporter identity plus current Owner role and farm membership, and is accepted only while awaiting information. Responses and evidence append to history; they do not overwrite the original symptoms or earlier advice. Row locks and expected revisions serialize changes; two requests at one revision cannot both append history/notifications. RESOLVED permits owner non-improvement review requests without changing status; only the assigned Engineer reopens with a reason. Recommendations may include an on-site survey suggestion; this records advice and does not create a commercial survey or technical job. Counterpart notifications contain a report reference/action rather than private consultation text. General sensor APIs remain inaccessible to Engineer; contextual evidence reads require assignment.

MF-04 revision (BR-037–BR-044): Admin may assign an unclaimed NEW report to an active Engineer; assignment and self-claim serialize on the same report and grant processing to exactly one Engineer. An unassigned inbox never grants image, journal, history or sensor/alert evidence access. Current roles and reporter membership remain required on every operation.

A linked crop season must be owned by the reporter and exactly match farm, nullable zone and crop at submission; the crop name is snapshotted. Observation time is owner-supplied with an explicit offset and stored UTC, separately from server submission time. Historical unknown times/seasons stay null. Default evidence scope is seven days before through one day after observation, with explicit ordered ranges limited to31 days. Old reports retain clearly labelled all-time context. Invalid sensor data is marked; missing data and unknown values are never replaced by zero.

After a recommendation the owner may acknowledge, agree, ask a question, record care, or report improvement/non-improvement, with optional evidence and an existing activity of the same linked season. No new journal activity is required. Feedback on an open report preserves its state; the existing information-request/reply transition remains separate. On a closed report, non-improvement creates REVIEW_REQUESTED and notifies the assigned Engineer while remaining RESOLVED; only the Engineer reopens with a reason. Legacy resolved cases can request review without new-style recommendation history. Every event retains actor/time and prior advice. Completed seasons permit feedback; support closure/reopen never updates season status, revision, yield or revenue.

Suspected equipment faults are recorded as MF-03 referrals. Only an authorized reporter links an existing incident from the incident workflow, with same-farm and identifiable sensor/zone checks. Engineer support assignment grants no incident management or service-job powers. MF-02 footage needs remain explicit pending-integration referrals until real permitted ready-video/service resources exist; mission IDs are not video IDs. AI remains optional and unimplemented while OD-02 lacks approved scope/provider/inputs. Manual Engineer advice has no AI/video dependency.

Crop sensor context now uses a dedicated read-only paged report endpoint. It requires evidence access (not unclaimed inbox visibility), restricts queries to attached channel IDs and checks their current farm/zone before reading values. Historical attached IDs remain in the report but a channel moved elsewhere contributes no contextual readings. Results include measurement validity/quality to avoid presenting rejected readings as trusted values. This does not widen the Engineer's general farm or sensor permissions.

### Crop season foundation assumptions
SRS3.9/BR40–42 require manual data only: unknown season dates/age/results remain null, not inferred from current time, activity costs or other fields. Initial implementation uses ACTIVE/COMPLETED status tokens, date-only agricultural dates, hectares, age in days, yield kg and VND amounts; units/tokens are explicit assumptions because SRS does not specify them. Known area must be positive; known yield/cost/revenue/age may be zero, never negative. Planned end cannot precede known start. Activity taxonomy is WATERING/FERTILIZING/PESTICIDE/INSPECTION/OTHER with required date/description and optional cost/notes/images. Completion may retain unknown end/results. Contracts/validators/schema exist; application services still must enforce current Owner scope, same-farm zone, lifecycle/revisions and shared image decoding. No active endpoints or UI yet.

A Farm Owner can plan a mission for an entire authorized farm or a single zone on that farm. Zone-specific plans validate all target sensors when saved, scheduled, or started. The purpose is optional for existing plans and independent of operator notes.

### Survey and proposal location preservation

Survey zones retain submitted proposed installation locations and optional nonnegative crop ages. Proposal lines retain submitted installation locations, as required by the updated SRS. These values remain available alongside the published product price snapshot.

### Mission ownership on shared farms

An owner must be the recorded mission creator and a current member of its farm to read a mission, its launch state, results, telemetry or collection attempts. The same scope applies to mission filters, lists, mission reports and dashboard counts. Admin reads across owners. A device support request may only link a mission created by the reporting owner.

### MF-01: pre-survey travel charge

The nullable consultation channel preserves legacy leads. ONLINE is free. For ON_SITE the assigned engineer submits an immutable itinerary, fee and appointment revision. Admin approves it or returns it with a reason. Approval also schedules zero-fee visits; no payment row is created. Positive fees require an exact, verified external receipt for the current revision before scheduling. Confirmed receipts block a change to online. A free appointment can be withdrawn before departure. Writing field survey data checks the latest approved schedule, verified payment when required, arrival evidence and the survey start under the consultation row lock. Site-visit receipts do not confirm rental payments, proposal deposits or installation dossiers. See the MF-01 section in API.md for tariff thresholds, permissions and examples.

### MF-01 PayOS payment

Chính sách `DRIVING-2026-11-v1` đề xuất 1, 2, 3, 4 hoặc 5 ngày theo thời gian lái ô tô một chiều đến 5, 8, 12, 18 hoặc trên 18 giờ. AE xác nhận từ 1 đến 7 ngày và phải có lý do nếu điều chỉnh. Hạn theo ngày Việt Nam bằng ngày đến vườn trừ số ngày xác nhận. Revision lưu khoảng cách, thời gian, đề xuất, xác nhận, lý do và phiên bản quy tắc. Hẹn lại cùng tuyến giữ snapshot và tính lại hạn. Chế độ định tuyến hiện tắt mặc định trong khi hạn link theo ngày chờ xác minh với payOS.

Khi giờ hẹn của báo giá tại vườn đã duyệt và chưa thanh toán đã qua, Admin có thể yêu cầu kỹ sư phụ trách hẹn lại, sau khi đối soát xong mọi đơn PayOS chưa rõ kết quả. Kỹ sư liên hệ khách và gửi giờ hẹn mới trong một phiên bản báo cáo giữ nguyên phí và lộ trình. Admin duyệt phiên bản mới trước khi tạo link thanh toán.

PayOS SDK 2.1.1 xử lý thanh toán thật cho phí di chuyển tại vườn đã được duyệt; không áp dụng cho cọc lắp đặt hay tiền thuê. Admin tạo link; khách thanh toán công khai. Chỉ Webhook có chữ ký hợp lệ hoặc thao tác đối soát Admin mới xác nhận giao dịch. Return URL không phải bằng chứng thanh toán. Admin chốt lịch riêng với chuyến có phí. Chuyến 0 đồng chốt ngay khi duyệt. Online và chuyến 0 đồng không tạo giao dịch. Kết quả chưa rõ, kể cả hết hạn hoặc revision cũ, khóa thu tiếp và chốt lịch cho đến khi đối soát có người kiểm tra.
Admin phân công tư vấn thủ công. Danh sách kỹ sư đang hoạt động sắp theo tải hồ sơ đã gán và còn mở. Backend khóa bản ghi kỹ sư khi gán để kiểm tra tối đa 10 hồ sơ.

FarmOwner đang hoạt động có thể gửi yêu cầu tư vấn cho vườn mới từ tài khoản của mình. Backend lấy tên và email từ tài khoản, tự gắn chủ hồ sơ và chưa tạo Farm hoặc Zone. Số điện thoại được gợi ý từ hồ sơ mới nhất có số hợp lệ và đã gắn với chính OwnerId của khách. Hồ sơ công khai chưa gắn chủ không được dùng để tra số, kể cả khi trùng tên hoặc email. Khách có thể sửa số gợi ý và phải nhập số nếu chưa có. Số gửi lên dùng cùng quy tắc kiểm tra với form công khai và chỉ lưu vào hồ sơ mới. FarmOwner chỉ đọc hồ sơ có OwnerId của mình. Thuê bổ sung, mở rộng Zone và chuyển đổi cây trồng tiếp tục dùng quy trình riêng.

Admin tiếp nhận và phân công, không hủy trực tiếp hồ sơ NEW. AE gửi yêu cầu kết thúc có lý do nếu khách không còn nhu cầu và Admin duyệt hoặc từ chối. Sau khi AE hoàn thành tư vấn, Admin liên hệ khách hàng. Hạn 5 giờ tính từ mỗi lần giao việc đến khi AE tiếp nhận hoặc từ chối.

Hồ sơ chưa có lịch hẹn không kiểm tra lịch khi phân công lần đầu. Với khảo sát tại vườn, hệ thống kiểm tra lúc AE đề xuất, Admin duyệt và chốt lịch. Mỗi AE có tối đa một chuyến mỗi ngày theo giờ Việt Nam, có tính tới thời gian đi và về và quy định chuyến chưa hoàn thành. Với hồ sơ đã có lịch cần giao lại, danh sách AE trả lý do vướng lịch và Backend kiểm tra lại trong transaction khi giao.

AE được phân công có thể xin trả hồ sơ hoặc yêu cầu kết thúc tư vấn khi khách hàng không còn nhu cầu thuê. Cả hai yêu cầu cần lý do và quyết định của Admin. Mỗi hồ sơ chỉ có một yêu cầu chờ duyệt. Duyệt trả sẽ đưa hồ sơ về chờ phân công và chặn gán lại cho AE vừa trả. Xác nhận kết thúc chuyển hồ sơ sang `CANCELLED`, giải phóng tải công việc và giữ người phụ trách để xem lại hồ sơ. Từ chối giữ nguyên hồ sơ.

Yêu cầu chỉ áp dụng khi tư vấn còn hiệu lực. Báo cáo đang chờ duyệt hoặc đã duyệt, hồ sơ đã chuyển giai đoạn, chuyến công tác chưa kết thúc và giao dịch phí khảo sát chưa được đối soát đều chặn thao tác. Hồ sơ đã thanh toán phí khảo sát cũng không đủ điều kiện yêu cầu kết thúc tư vấn. Backend kiểm tra lại điều kiện dưới khóa hồ sơ khi Admin duyệt.

B06.8.3 xác định nhiệm vụ AE hoàn thành tự động khi Admin duyệt báo cáo trực tuyến. Với tư vấn tại vườn, cần thêm xác nhận đã về trụ sở, bất kể thứ tự. Chuyến công tác lịch sử đủ điều kiện tiếp tục được đọc theo mốc và sự kiện hoàn thành khảo sát đã lưu. B06.5.1 giữ nhánh phân công và chỉnh báo cáo điều chỉnh riêng.

### Thời gian khảo sát và thanh toán tại vườn

**AE-HOURS-v1.** Hạn nghiệp vụ bằng giờ hẹn trừ thời gian lái xe một chiều gốc từ OSRM và số giờ chuẩn bị do AE nhập. AE bắt buộc nhập số giờ dương. Không có bảng đề xuất, giá trị mặc định, thời gian đệm hay phân loại theo ngày. Link mới dùng hạn nghiệp vụ dưới dạng Unix giây, với giới hạn kỹ thuật của PayOS. Nếu lịch không còn khả thi sau khi đã thu tiền, Admin yêu cầu hẹn lại và AE gửi revision mới cùng tuyến, giá và biên nhận đã có.

Giờ rời trụ sở dự kiến bằng giờ hẹn trừ thời gian lái xe chiều đi. Giờ về dự kiến bằng giờ hẹn cộng thời lượng khảo sát và thời gian lái xe chiều về. AE có thể xuất phát muộn khi các điều kiện khác vẫn hợp lệ. Hệ thống giữ giờ xuất phát thực tế và hiển thị tình trạng trễ, không tự hủy lịch hoặc yêu cầu duyệt lại.

# B06.2 — Tiền đặt cọc thuê thiết bị

Chính sách đặt cọc được quản lý theo phiên bản, Admin cập nhật với lý do và expected version; tỷ lệ từ 0,01% đến 100%. Khi khởi tạo giữ kho cho phương án đã duyệt, hệ thống chụp tổng tiền thuê và phí CropFlex từ DeviceProposal snapshot. Tiền cọc là tổng tiền thuê nhân tỷ lệ, làm tròn VNĐ midpoint away from zero; thanh toán lần đầu bằng tiền cọc cộng 100% phí CropFlex, phần còn lại bằng tiền thuê trừ tiền cọc. Hạn mức hỗ trợ CropFlex không phải khoản phải trả. Snapshot theo hold không đổi khi chính sách cập nhật; khởi tạo lặp lại không tính lại.

### B06.3 — Thanh toán cọc qua PayOS

Sau transaction duyệt báo cáo tạo phương án, hold và snapshot cọc đã commit, PayOS tạo link riêng theo orderCode dùng chung. Số tiền là `initial_payment_vnd` trong snapshot; thời hạn 48 giờ được lưu lần tạo link đầu và retry không gia hạn. Mỗi proposal chỉ có một giao dịch hoạt động. Timeout hoặc lỗi khóa tạo đơn mới cho đến khi Admin đối soát. Chỉ webhook đã xác minh chữ ký hoặc kết quả truy vấn PayOS khớp orderCode, link ID, số tiền, phương án và hold tạm thời mới xác nhận thành công. Xác nhận chuyển giao dịch SUCCEEDED, hold CONFIRMED và proposal DEPOSIT_CONFIRMED nguyên tử; lặp webhook không lặp thay đổi. Redirect không phải bằng chứng thanh toán.

# MF-02 service rules (2026-11-19)

- Owner requests are scoped by current farm membership and requester identity. Assigned Technician/FarmEngineer can only read/work their service, not general farm/Mission APIs. Admin publishes quotes, records external receipts and schedules; operator is independent of requester and scheduler.
- Type SENSOR/BOTH links a valid same-owner/farm/zone pending sensor Mission, preserving existing gateway authentication and owner takeoff confirmation. VIDEO stores its own flight result without fake targets. Scheduling and start use existing rental/device checks and shared cross-mission/flight-test/service reservation lock.
- Quote versions are immutable snapshots. Changed prices require acceptance of the newest version. Positive fees require exact external receipt before schedule; explicit contract-included zero service creates no receipt. Paid/scheduled scope changes require reconciliation, never an automatic second charge. Stale mutation revisions conflict.
- Service status: SUBMITTED, QUOTED, ACCEPTED, PAID, SCHEDULED, RUNNING, RESULTS_PENDING, RESULTS_READY, FAILED, REWORK, CLOSED. Flight status: NOT_SCHEDULED, SCHEDULED, RUNNING, COMPLETED, FAILED (linked Mission may also report CANCELLED). Upload: NOT_REQUIRED/PENDING/UPLOADING/READY/FAILED. Acceptance: PENDING/ACCEPTED/REJECTED. Linked Mission remains authoritative for its flight status; collection, synchronization and video readiness are independent.
- Upload only after flight completion by the assigned operator; verify actual complete H.264 MP4 and configured byte/time bounds before exposing playback. Failed uploads remain retryable; finalized previous videos remain available. Owner rejects with a reason or accepts completed available results. Accepted results lock uploads. Protected short-lived playback rechecks current farm/user authorization and supports seeking.
- Asset retirement preserves mission/rental/history links. Rental and zone records remain the source of current location/assignment. Collected sample counts are not equivalent to synchronized channel values; resend deduplication stays in SyncService.

## Gateway roles and collection scope

- An Admin chooses a business role independently of hardware. A Raspberry Pi or ESP32 can serve either role. A UAV gateway may await assignment. A fixed sensor gateway has no aircraft and cannot execute flight or flight-test commands.
- Both roles use the gateway's individual credential for heartbeat and offline batch synchronization. A fixed gateway is a collector. Sensor nodes remain the measurement sources.
- A missionless batch is authorized using the gateway rental and the farm of each sensor's current zone. Check the same scope for timestamped readings and raw unresolved records. A mission-bound batch is authorized against the assigned flight gateway, farm, optional zone and target list to support delayed upload after landing.
- A gateway may have a hardware family and model recorded independently of its role. Historical labels that do not establish a role remain available to the Admin in the legacy field. The Admin reviews the inventory and resolves conflicting assignments before confirming a role. Human edits do not refresh gateway presence.
# B2.2.3.1 — Quyền Sync và mục đích số đo

- Official Sync yêu cầu UAV Gateway cấp Farm còn quyền thuê, active registration giữa UAV Gateway → Sensor Gateway → SensorNode, đúng Farm/Zone và quyền hiện hành của từng SensorChannel. Sensor Gateway vật lý không được nhận diện bằng chứng từ payload Sync hiện tại; việc chứng minh nguồn tại thiết bị còn phụ thuộc hợp đồng IoT/firmware.
- Mission không mở rộng quyền cho mọi channel của target Node. Registration và entitlement SensorChannel vẫn được kiểm tra tại lúc nhận. Batch tiếp tục xử lý theo từng record; quyền hợp lệ của record này không làm record chưa có quyền được chấp nhận.
- Batch key + payload hash giữ idempotency. Record chỉ được trả Duplicate nếu bản ghi lưu đã là Operational và không gắn InstallationJob; TEST/legacy record cùng source key không bị đổi mục đích.
- `SensorReading.Purpose=Operational` do Backend đặt sau khi kiểm chứng quyền. `InstallationTest` phải có `InstallationJobId`; client không có field để yêu cầu chế độ TEST. Activation không đổi purpose.
- Installation field-work/admin review/customer acceptance dùng cùng quy trình và snapshot hiện có. Field work/acceptance chỉ ghép InstallationTest cùng InstallationJob; dữ liệu Operational sau cấu hình vẫn được đọc để hỗ trợ thiết bị vận hành cũ. Acceptance khóa latest theo thời điểm tạo report đã duyệt.
- Dashboard, history, latest, comparison, crop support, alerts, Mission transfer và sensor report chỉ đọc Operational. Purpose NULL được bảo lưu nhưng không xuất hiện như số liệu vận hành chính thức.
- Trạng thái trước B2.2.3.2: upload offline sau khi quyền hết hạn bị từ chối vì chưa có bằng chứng thời gian tin cậy; quy tắc đó được thay bằng chính sách kiểm chứng theo thời điểm thu thập bên dưới.

## B2.2.3.2 — Offline collection and delayed Sync

- Gateway must obtain a short-lived Backend time anchor and a Mission-scoped offline grant while online and before operational collection. The grant lists only currently entitled and registered SensorChannels and is bounded by Mission schedule, rental rights and a 24-hour maximum.
- Offline evidence derives per-record `CollectedAt` from signed server anchor UTC plus elapsed monotonic time from the same boot session. A record's measurement time (`MeasuredAt`), Gateway collection time (`CollectedAt`) and Backend receipt time (`ReceivedAt`) remain distinct. Backend does not replace them during retry or delayed upload.
- Delayed upload is evaluated at proven collection time, not upload time. A channel collected before its entitlement/registration revocation can be accepted after upload if the complete evidence and historical authorization validate. A collection after expiry/revocation is rejected. This does not make an expired Zone operational again, and other still-entitled Zones are evaluated independently per record.
- Missing, altered, mismatched or out-of-scope offline proof cannot enter Operational readings. A batch can contain independently accepted/rejected records; clients must inspect item outcomes. Same batch replay returns its stored response; a matching source key on a new batch is duplicate only when the persisted content and evidence match.
- Backend HMAC and boot-session/monotonic evidence provide integrity and consistency checks, not absolute trusted time against compromised firmware, OS, or hardware. The current API is Mission-bound and single-Zone per Mission model; this work does not implement multi-Zone Missions.
- Backend implementation does not claim firmware persistence or power-loss recovery. Raspberry Pi SQLite/outbox durability, save-before-ACK, restart behavior, monotonic clock integration and ESP8266 queue/ACK behavior require IoT implementation and physical verification. See B2.2.3.2 in `docs/devices/HANDOVER_MF02_BACKEND_DELTA.md`.

## B2.2.4 — Lịch sử số đo và quyền truy cập theo snapshot

- Quyền ghi Operational được kiểm tra theo thời điểm thu thập đã được Backend xác minh. Quyền đọc lịch sử là quyền riêng: hợp đồng/Zone có thể hết hạn nhưng khách hàng vẫn xem record thuộc entitlement lịch sử của mình khi membership Farm còn hiệu lực.
- Backend tự ghi snapshot owner, Farm, Zone, SensorNode, serial/channel và khoảng entitlement từ quyết định entitlement đã xác minh. Client/gateway không được tự khai báo các trường này để quyết định quyền.
- Đổi vị trí/registration hoặc cho khách hàng khác thuê lại thiết bị không chuyển nguồn gốc record cũ. Upload Offline Sync muộn dùng entitlement snapshot đã ký trong grant và thời điểm thu thập đã xác minh; không dùng thời điểm nhận hoặc thiết bị hiện tại để gán chủ sở hữu.
- FarmOwner chỉ xem Operational data có HistoricalOwnerId khớp và Farm vẫn được gán cho tài khoản. Bỏ membership sẽ thu hồi quyền đọc. Hết hạn thuê không tự xóa membership hoặc dữ liệu. Admin được kiểm tra dữ liệu Operational legacy thiếu snapshot qua quan hệ hiện tại; khách hàng không được suy quyền từ vị trí hiện tại.
- Dữ liệu `Purpose=NULL` giữ nguyên nhưng không được tự coi là Operational/InstallationTest; không backfill hoặc xóa trong B2.2.4. `InstallationTest` tiếp tục tách theo job.
- Snapshot hỗ trợ lịch sử khi thuê thêm/Zone mở rộng, hết hạn, thu hồi hoặc thay cảm biến; các workflow gia hạn/chấm dứt hợp đồng và thay thế thiết bị đầy đủ vẫn thuộc các phạm vi sau.
- Dashboard/history/latest/comparison/report/alerts/crop-support phải lọc theo scope lịch sử và membership ở Backend. Frontend chỉ trình bày phạm vi được API trả về, không tự phân quyền.

## MF01 — Báo cáo lắp đặt và nghiệm thu khách hàng (đã thống nhất; chưa triển khai Frontend)

- KTV hoàn thành lắp đặt/kiểm tra, ghi nhận thiết bị thực tế, serial, vị trí, kết nối và kết quả đo; Backend lưu sự kiện/timestamp từ thao tác công việc và snapshot báo cáo. Không yêu cầu KTV nhập lại thủ công toàn bộ mốc thời gian khi gửi báo cáo.
- Admin kiểm tra và duyệt/trả báo cáo KTV. Duyệt báo cáo là điều kiện trước nghiệm thu khách hàng; xác nhận của khách hàng là bước riêng và không được bỏ qua thứ tự này. Theo dõi KTV đã bắt đầu trở về/đã về công ty là tiến độ chuyến công tác riêng.
- Định hướng màn hình chi tiết công việc Admin có bốn nhóm: (1) tiến độ/timestamp thực tế; (2) thiết bị, serial, vị trí và liên kết Gateway; (3) kết quả kiểm thử và trạng thái theo thiết bị; (4) báo cáo, ảnh, sự cố và ghi chú. Nội dung này là yêu cầu giao diện, chưa có nghĩa Frontend đã được sửa.
- Sau khi Admin duyệt, Backend/API chỉ cung cấp cho đúng khách hàng phần kết quả kiểm thử và số đo thuộc snapshot đã duyệt để khách hàng xác nhận hoặc từ chối trên màn hình nghiệm thu riêng. Không đưa thời gian nội bộ KTV, ghi chú Admin, đối soát kho hoặc toàn bộ báo cáo nội bộ cho khách hàng. Phân quyền phải ở Backend/API, không dựa riêng vào ẩn tab/UI.
- Tận dụng API nghiệm thu và `InstallationReport.FieldSnapshotJson` hiện có; không tạo endpoint hay payload mới trong tài liệu này. API acceptance hiện có cần tiếp tục giữ nguyên snapshot; số đo đến muộn không được thay đổi bằng chứng của báo cáo đã duyệt.
- Ví dụ thuê bổ sung 2 cảm biến: trong phiên nghiệm thu hợp lệ KTV/Admin/khách hàng được xem kết quả của cả 7 cảm biến sau khi Admin duyệt; dashboard Operational trước activation chỉ có 5 cảm biến đang được quyền. Sau activation, 7 cảm biến đủ quyền Operational; bản ghi `InstallationTest` vẫn nằm trong hồ sơ/job và không được tự đổi thành `Operational`.
- Phân kỳ: B3 cấp quyền kiểm thử tạm thời và tiếp nhận TEST thực tế; B7 tích hợp giao diện với API/component hiện có; B9.3 hoàn thiện audit luồng lắp đặt, thời gian, báo cáo và nghiệm thu MF01; B10 xử lý chức năng UAV/firmware tương ứng. Các phần này chưa hoàn thành trong B2.2.3.1.

### B9.1.3 — Đề xuất và dữ liệu thực tế

Khi dòng thiết bị có điểm trong phương án AE đã duyệt, mỗi serial chính đã xuất phải đối chiếu một điểm của đúng dòng SKU và phạm vi. Một điểm chỉ dành cho một serial còn hiệu lực. Spare chưa sử dụng không cần điểm. Khi dùng spare hợp lệ, điểm chuyển theo dòng thiết bị, thông tin xác nhận trước đó ở lại với serial lỗi và KTV xác nhận lại serial thay thế. Hồ sơ chưa có điểm AE vẫn lưu vị trí thực tế.

Vị trí xác nhận nằm trong ranh giới thực tế của Zone hoặc Farm tương ứng. Có thể lưu GPS gốc ngoài ranh giới nếu vị trí xác nhận hợp lệ và có lý do điều chỉnh. UAV cấp Farm lưu điểm cất/hạ cánh. UAV Gateway cấp Farm lưu tham chiếu lượt gắn tới điểm của UAV và không có tọa độ riêng. Xác nhận hiện trường cho thiết bị cấp Farm chỉ khả dụng trong fixture cô lập.

KTV được phân công ghi nhận UAV Gateway gắn trên UAV đã cấp cho công việc. Có thể nối nhiều Sensor Gateway trong cùng Farm vào một UAV Gateway. Mỗi cụm có một Node tại vị trí Sensor Gateway và giữ vị trí riêng của từng cảm biến theo serial. Báo cáo hiện trường kiểm tra vị trí từng serial trong Zone. Mã kênh của SKU có driver phải bao phủ đúng các chức năng đo của driver. Hai kênh của DHT11 dùng một chân Digital phù hợp và mỗi Sensor Gateway chỉ dùng một đầu dò độ ẩm đất trên A0. AE được lưu nháp thiếu năng lực kết nối, nhưng gửi và duyệt kiểm tra tổng chân trong từng Zone và giới hạn của từng Gateway đã được gán. Khi Zone đã dùng catalog, các SKU có vai trò cảm biến đều cần driver. Zone chỉ có SKU cảm biến legacy tiếp tục theo quy trình cũ. Thiết bị báo nhận phiên bản đang hiệu lực qua credential của gateway. Phiên bản mới cần báo nhận lại. Ghi nhận liên kết hoặc báo nhận phiên bản không tạo quyền thu thập hay chứng minh đấu nối kỹ thuật.

SKU được phân loại bằng thuộc tính nghiệp vụ của danh mục kho. Dữ liệu điểm và liên kết trong báo cáo là phương án dự kiến. Dữ liệu xác nhận của KTV được lưu riêng và việc đọc báo cáo AE không cấp quyền thu thập. Checklist của báo cáo mới có mục xác nhận lại thông tin AE đã ghi, ranh giới, vị trí thiết bị và kết nối dự kiến. KTV có thể xác nhận giữ nguyên và nhập lý do khi khác. GPS gốc và điểm xác nhận được lưu riêng. Kết quả thực tế khác đáng kể tiếp tục qua cơ chế xét duyệt sai lệch hiện có.

Tính thiết bị dùng chung cấp Farm một lần theo thời hạn Zone dài nhất vẫn đang chờ triển khai. Duyệt báo cáo giữ số lượng khả dụng ngay, kể cả khi AE chưa về công ty. Hạn thanh toán chỉ có hiệu lực khi có link. PayOS nhận hạn tuyệt đối 48 giờ tính từ lúc bắt đầu lượt tạo link, và hệ thống ghi hạn hiệu lực đó vào phiếu giữ kho khi link được xác nhận. Retry hoặc gửi lại link hiện tại dùng cùng hạn.

Worker nhắc Admin tạo link khi đã giữ kho 12 giờ mà chưa có link và nhắc Admin liên hệ khách khi link còn tối đa 12 giờ, kèm giờ hết hạn thực tế. Chậm tạo link hoặc kết quả PayOS chưa xác định vẫn giữ kho. Với link hết hạn hoặc khách từ chối, phải đối soát và xác nhận link đã đóng, chưa thanh toán, trước khi giải phóng kho. Thanh toán thành công tiếp tục giữ thiết bị để lắp đặt.

## B9.3.1 — Xử lý kết quả kiểm thử lắp đặt

KTV được phân công ghi nhận sửa chữa, thay spare đúng SKU đã xuất hoặc chưa khắc phục từ kết quả đã đồng bộ mới nhất. Thiếu dữ liệu chưa xác định hư hỏng vật lý. Sửa chữa và ghi nhận chưa khắc phục giữ nguyên serial và trạng thái kho. Nếu trực tiếp xác nhận hư hỏng, KTV có thể đưa thiết bị vào quy trình bàn giao và cấp bổ sung hiện có. Thay spare dùng luồng quản lý thiết bị lỗi, giữ vị trí dự kiến và yêu cầu xác nhận lại vị trí, đấu nối. Lần kiểm thử tiếp theo đánh giá toàn Farm theo snapshot riêng. KTV có thể dùng báo cáo chưa hoàn thành hiện có khi chưa khắc phục được.

## B9.3.1 Slice 4 — Installation report and acceptance

Tested installations can be reported as complete only after confirming the actual equipment, required site checks and boundary, and passing the latest full-Farm test on the current acknowledged configuration. Report submissions preserve a versioned copy of the evidence. Admin may review the submitted report while the technician returns from site. Returning a report for corrections keeps the previous version.

The customer sees the approved test evidence for actual devices assigned to the Farm and Zones. Customer rejection continues through the existing resolution flow. Acceptance of a tested installation does not activate the rental automatically. Legacy acceptance rules remain applicable to legacy installations.

KTV xác nhận từng serial khi về trụ sở. Spare chưa dùng và còn tốt được trả kho. Thiết bị hỏng mang về chờ kiểm tra. Thiết bị chưa thu hồi tiếp tục giữ ngoài tồn khả dụng. Thiết bị đang lắp tại Farm không xuất hiện trong danh sách hoàn trả. Admin chỉ đưa thiết bị đã hoàn trả do hỏng vào kho khả dụng sau khi ghi kết quả kiểm tra đạt.

Với nhiệm vụ đã kiểm thử bằng InstallationTest, chuyến bổ sung phải được xếp sau khi chuyến trước đã về. KTV không nhận serial bổ sung trước mốc bắt đầu chuẩn bị và không được xếp thêm chuyến onsite trong cùng ngày theo giờ Việt Nam. Nhu cầu số lượng bổ sung vẫn lấy từ sự cố đã được giữ kho qua luồng báo cáo chưa hoàn thành. Admin tiếp tục duyệt xuất serial theo quy trình hiện có.

## B9.4.1 — Thông tin bên thuê và phát hành hợp đồng

Khách bổ sung thông tin bên thuê sau khi được liên kết hồ sơ đã đặt cọc. Admin duyệt hoặc yêu cầu chỉnh sửa có lý do. Chỉ phát hành PDF khi thông tin đã duyệt. Thu hồi bản chưa ký giữ lịch sử và đưa hồ sơ về bước chỉnh sửa. Khách ký bản hiện hành bằng tài khoản, phiên bản, SHA-256 và xác nhận đồng ý. Bản đã ký được bảo toàn. Ngày thuê thực tế hiển thị trên website khi có hiệu lực.

Phiên bản điều khoản mới ghi nhận 3 chuyến thu thập dữ liệu mỗi ngày lúc 08:00, 12:00 và 16:00 giờ Việt Nam trong thời hạn thuê. Quay tổng quan miễn phí đi kèm tối đa 21 chuyến trong 7 ngày liên tiếp đầu từ ngày kích hoạt Farm, áp dụng một lần cho mỗi Farm. Video miễn phí lưu 30 ngày, video chuyến bay mua theo yêu cầu lưu 90 ngày tính từ ngày quay. Hợp đồng đã phát hành giữ nội dung và phiên bản; bản chưa ký có thể thu hồi và phát hành lại theo quy trình hiện hành.

## IoT Phase 5 — Driver publication and capability observations

Only a current FarmAdministrator publishes a reviewed firmware manifest with an artifact/source reference. Gateway credentials permit observations only, never global publication or lifecycle updates. An unreported published release remains visible to Admin; a reported but unpublished capability remains a separate untrusted observation. Hash matching is not hardware attestation.

Board+firmware releases are immutable and version advancement is numeric major.minor.patch. Changed metadata requires appropriate new firmware/driver versions; stale reports cannot replace newer observations. ACTIVE/DEPRECATED is scoped to a published driver entry, with expectedRevision, actor/reason/time audit; no hard delete of history and no implicit disable/reconfigure of deployed nodes. A relayed sensor report requires active gateways, correct UAV_GATEWAY/SENSOR_GATEWAY roles and a current registration; it grants no rental or collection entitlement. No SensorInstance, inventory type link, provisioning or new measurement protocol is introduced.

See [DRIVER_CATALOG](../devices/DRIVER_CATALOG.md) for schema limits, API semantics and operational procedure.
# Phase 7 — Chọn driver firmware cho kho (05/12/2026)

Admin chọn đúng bản driver đã phát hành theo board/firmware ở cấp SKU, không chọn theo từng serial. SKU cảm biến mới có thể chưa có binding; không suy diễn từ tên, chức năng đo hoặc driver lắp đặt cũ. Lựa chọn mới chỉ nhận ACTIVE; DEPRECATED vẫn được giữ/hiển thị trong lịch sử SKU và không cản nhập thêm serial cùng SKU. Đổi binding phải cập nhật SKU, không thông qua phiếu nhập serial. Preview Excel không giữ chỗ cho driver: confirm kiểm tra lại trạng thái trong transaction.

Giữ hai implementation theo quyết định C4–C5: DriverCode/Profile board của catalog lắp đặt hiện hữu không tự ánh xạ với FirmwareDriverId của catalog động. Binding firmware không đồng nghĩa đã kiểm tra tương thích phần cứng ngoài thực tế, không thay WiringValidated, không tự cấu hình channel/GPIO hay kích hoạt vận hành. Thiết bị chưa có cấu hình vận hành hợp lệ tiếp tục bị chặn bởi quy trình lắp đặt hiện hành.

## IoT Phase 9 — Cấu hình mong muốn

Một Sensor Gateway ↔ một Node active; nhiều serial cảm biến, nhiều channels. KTV được giao chỉ lưu trong lúc lắp đặt với SKU/driver/capability phù hợp. SAVED không đồng nghĩa applied/operational/rental entitlement. Không ghi đè ownership hay readings cũ; mỗi thay đổi tạo snapshot bất biến, Admin chỉ đọc. Xem [quy tắc validation](../devices/DYNAMIC_SENSOR_CONFIGURATION.md).

## IoT Phase 10 — Applied configuration

Chỉ gateway được cấp đúng Farm/job, gắn UAV active và registration hiện hành được nhận latest desired revision trong chuyến lắp đặt đang mở. ACK kiểm tra lại toàn bộ scope/version/hash/identity; lỗi hoặc timeout không tự thành APPLIED. Receipt APPLIED chỉ được ghi sau Pi xác thực node đã commit cấu hình; retry không thu thập hay ghi receipt lần hai. ERROR được giữ lịch sử và có thể chuyển APPLIED; không hạ APPLIED về ERROR. Quyền vận hành, rental và legacy installation ACK không được suy ra từ receipt này. Firmware v1 từ chối channel tùy ý hoặc nhiều sensor cùng driver thay vì tự ánh xạ. Xem [protocol và giới hạn](../devices/PROVISIONING_PROTOCOL.md).
