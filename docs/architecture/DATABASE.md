# DATABASE.md

### Product catalog metadata — 2026-11-27

Migration `20261127100000_ProductCatalogMetadata` extends the existing `public_content` table (no parallel product table). Nullable `sku`, `model`, `measurements_json` (JSONB) and `technical_specifications` are added for DEVICE entries. `allow_rental` defaults false so existing rows are not silently made rentable; `available` defaults true to preserve existing publication data. A filtered unique index enforces SKU uniqueness for DEVICE rows only. Existing published devices without catalog metadata are omitted from public/AE rental lists until an administrator completes their catalog details. The migration is additive and has not been applied to a shared or production database.

Migration `20261125113328_SiteVisitRouteQuoteSnapshot` thêm hai cột nullable vào `site_visit_proposals`: `RouteSnapshotJson` (jsonb) và `TariffVersion` (text). Snapshot lưu A/B, số liệu và geometry OSRM, giá trị áp dụng, nguồn/lý do và phí hệ thống. Báo cáo cũ giữ giá trị đã lưu, với hai cột mới để null.

### Báo cáo tư vấn trực tuyến miễn phí

Migration `20261123051133_OnlineConsultationReports` thêm `online_consultation_reports`. Khóa chính `id` là integer identity. Cặp `consultation_id, revision` là duy nhất. `version` tăng ở mỗi thao tác ghi, kể cả khi tạo revision mới. Khóa ngoại trỏ đến consultation, tài khoản AE và tài khoản Admin xử lý.

`content_json` kiểu JSONB giữ dữ liệu farm, diện tích khai báo, diện tích polygon theo m², GeoJSON và zone theo từng revision. Mỗi zone có `key` ổn định khi kế thừa bản trước. Nghiệp vụ triển khai tương lai có thể dùng cặp mã báo cáo và key của zone để truy vết bản đã duyệt.

Migration `20261104011126_AdminReviewedDossierCustomer` adds nullable customer name and email to each proposal revision. Existing linked dossiers continue to use their owner and farm. Unlinked submissions retain the requested identity until an administrator approves or returns them.

### ExternalConsultationDossier — 2026-11-03

Migration `20261103153523_ExternalConsultationDossier` adds nullable
`device_proposals.deposit_bills_json` (JSONB), `dossier_submitted_at` (UTC timestamp)
and `dossier_review_note` (varchar 2000). WAITING_ADMIN and RETURNED are new proposal
statuses in the existing varchar column. Existing data is not assigned invented bills.
Bills are authenticated bounded image payloads; they do not become public catalog media.
Downgrade refuses to discard retained dossier evidence. No application DB migration
has been applied by this change; integration tests migrate isolated temporary DBs.


### OperationalWorkflow — 2026-11-03

Migration `20261103084905_OperationalWorkflow` adds service_plans (typed optional
replacement FKs, status, price/evidence JSONB, total, actors/timestamps, RESTRICT
relations), public_price_versions, proposal price snapshots, report paper JSONB,
installation completion time and job/history scheduled-end times. Pending plans
have filtered unique job/device indexes. Existing appointments backfill +2h;
existing catalog prices receive one baseline version at deployment time. Historical
unknown prices/paperwork remain null. DeviceIncident assignment becomes nullable
for a farm-scoped symptom report. JSON paper payloads are bounded JPEG/PNG evidence,
not arbitrary URLs or executable documents. Plan finalization and replacement use
the existing shared advisory lock and commit in the report-approval transaction.
Downgrade guards against discarding retained plans/papers/unidentified incidents.
No application database migration has been applied by this implementation task.

Flight-test `status` also supports `CANCELLED` (existing varchar mapping; no schema
migration). Administrative cancellation stores `ADMIN_CANCELLED:<userId>:<reason>`
in the existing 100-character `error_code` and uses `reported_at` for its UTC time.
The original requested_by_user_id and nullable device evidence remain unchanged.

## 1. Database Standard

Database engine:

```text
PostgreSQL
```

ORM:

```text
Entity Framework Core + Npgsql
```

Primary-key convention:

```text
int identity
```

Do NOT use UUID primary keys unless explicitly required later.

Database naming convention:

```text
snake_case
```

Examples:

```text
sensor_nodes
sensor_readings
mission_waypoints
created_at
gateway_id
```

---

## 2. General Column Conventions

Recommended common columns:

```text
id              integer identity primary key
created_at      timestamp with time zone
updated_at      timestamp with time zone nullable
```

For soft-deletable configuration/master data, optional:

```text
is_active       boolean
```

Operational history such as readings, mission logs, telemetry, alert history, and collection attempts should normally not be hard deleted.

---

## 3. Core Database Tables

The current baseline contains 24 tables, including the new `user_farms` assignment table.

### Identity and access

Migration `PasswordRecovery` adds `users.password_version` (integer, default 0), nullable `password_reset_hash` (varchar 64, unique index), `password_reset_expires_at` and `password_reset_requested_at` (timestamptz), and `refresh_tokens.password_version` (integer, default 0). It preserves all existing accounts/password hashes. The current reset token hash is stored on its user; no plaintext token/password is persisted. Password replacement locks the user row, increments its version, clears reset credentials and revokes refresh tokens in one transaction. The version is also an EF concurrency token to prevent a concurrent login rehash overwriting a password change.

Migration `20261205213059_B943SixDigitRecovery` bổ sung `recovery_code_failures` nullable, `recovery_failure_window_started_at` nullable và `recovery_window_failures` mặc định 0. Giá trị `recovery_code_failures` khác null nhận diện mã sáu chữ số. `password_reset_hash` lưu HMAC-SHA256 dẫn xuất bằng khóa ký hiện hành với mục đích riêng, gắn với ID và email của tài khoản. Token dài đã phát hành giữ hash và thời hạn gốc. Backend khóa hàng người dùng khi cấp mã, đếm lần nhập sai hoặc đổi mật khẩu. Giới hạn cấp mã trong một giờ dựa trên các bản ghi `PASSWORD_RECOVERY` đã ghi trong cùng giao dịch. Lượt cấp mới giữ bộ đếm sai theo giờ.

1. `users`
2. `roles`
3. `user_roles`
4. `refresh_tokens`

Farm access additionally uses `user_farms` (section 5.24).

### Farm and sensor management

5. `farms`
6. `zones`
7. `sensor_nodes`
8. `sensor_types`
9. `sensor_channels`
10. `sensor_thresholds`
11. `sensor_readings`

### UAV and gateway

12. `uavs`
13. `gateways`

### Mission management

14. `missions`
15. `mission_waypoints`
16. `mission_targets`
17. `collection_attempts`
18. `mission_logs`
19. `telemetry_records`

### Synchronization

20. `sync_batches`

### Alerts and notification

21. `alerts`
22. `alert_histories`
23. `notifications`

---

## 4. Relationship Overview

```text
roles
  â””â”€â”€< user_roles >â”€â”€ users
                       â””â”€â”€< refresh_tokens

farms
  â””â”€â”€< zones
       â””â”€â”€< sensor_nodes
             â””â”€â”€< sensor_channels >â”€â”€ sensor_types
                    â”œâ”€â”€< sensor_thresholds
                    â””â”€â”€< sensor_readings

uavs
  â””â”€â”€< missions

gateways
  â””â”€â”€< missions

missions
  â”œâ”€â”€< mission_waypoints
  â”œâ”€â”€< mission_targets >â”€â”€ sensor_nodes
  â”œâ”€â”€< collection_attempts
  â”œâ”€â”€< mission_logs
  â””â”€â”€< telemetry_records

gateways
  â””â”€â”€< sync_batches

alerts
  â””â”€â”€< alert_histories

alerts
  â””â”€â”€< notifications
```

---

## 5. Table Definitions

## 5.1 users

Purpose: human account.

Suggested columns:

```text
id                  int PK identity
email               varchar(255) UNIQUE NOT NULL
password_hash       text NOT NULL
full_name           varchar(150) NOT NULL
is_active           boolean NOT NULL default true
created_at          timestamptz NOT NULL
updated_at          timestamptz NULL
```

Indexes:

```text
UNIQUE(email)
```

---

## 5.2 roles

Supported human role values:

```text
FarmAdministrator
FarmOwner
FarmEngineer
Technician
```

Columns:

```text
id                  int PK identity
name                varchar(100) UNIQUE NOT NULL
```

---

Migration `20261007041338_HumanUserRoles` removes memberships referencing the deprecated `UavDeviceOperator` role by name, deletes that role, and inserts missing FarmOwner/FarmEngineer roles. Users and password hashes are preserved; no account is automatically reassigned. Role IDs are internal identifiers, not an authorization contract. Existing target roles and their memberships are preserved. Rolling back cannot recover removed role assignments.

An account with no supported role cannot log in, refresh or access `/api/auth/me` until an administrator assigns a valid role. Protected business policies read current database roles rather than trusting stale JWT roles.

FarmAdministrator has global farm access without membership. FarmOwner requires a current `user_farms` assignment to access a farm. Engineer and Technician require contextual workflow authorization; farm membership alone grants neither role general farm access. Roles still come exclusively from `user_roles`/`roles`.

Human users use JWT Bearer; gateway/device communication uses X-Api-Key + X-Gateway-Code independently. See API.md for the six-policy authorization matrix.

## 5.3 user_roles

Many-to-many users and roles.

```text
id                  int PK identity
user_id             int FK users(id) NOT NULL
role_id             int FK roles(id) NOT NULL
```

Constraint:

```text
UNIQUE(user_id, role_id)
```

---

## 5.4 refresh_tokens

Purpose: refresh-token rotation and revocation.

```text
id                  int PK identity
user_id             int FK users(id) NOT NULL
token_hash          text NOT NULL
expires_at          timestamptz NOT NULL
created_at          timestamptz NOT NULL
revoked_at          timestamptz NULL
replaced_by_token_id int FK refresh_tokens(id) NULL
```

Never store plaintext refresh tokens if avoidable.

---

## 5.5 farms

```text
id                  int PK identity
name                varchar(150) NOT NULL
description         text NULL
latitude            numeric(10,7) NULL
longitude           numeric(10,7) NULL
is_active           boolean NOT NULL default true
created_at          timestamptz NOT NULL
updated_at          timestamptz NULL
```

GPS fields are nullable because prototype/demo operation may also rely on local/reference coordinates.

---

## 5.6 zones

```text
id                  int PK identity
farm_id             int FK farms(id) NOT NULL
name                varchar(150) NOT NULL
description         text NULL
center_latitude     numeric(10,7) NULL
center_longitude    numeric(10,7) NULL
created_at          timestamptz NOT NULL
updated_at          timestamptz NULL
```

Constraint:

```text
UNIQUE(farm_id, name)
```

---

## 5.7 sensor_nodes

Represents one physical sensor device.

One node may expose many measurement channels.

```text
id                  int PK identity
zone_id             int FK zones(id) NOT NULL
device_code         varchar(100) UNIQUE NOT NULL
name                varchar(150) NOT NULL
status              varchar(50) NOT NULL
latitude            numeric(10,7) NULL
longitude           numeric(10,7) NULL
local_x             numeric(10,3) NULL
local_y             numeric(10,3) NULL
last_seen_at        timestamptz NULL
battery_percent     numeric(5,2) NULL
is_active           boolean NOT NULL default true
created_at          timestamptz NOT NULL
updated_at          timestamptz NULL
```

Use GPS or local coordinates depending on prototype mode.

---

## 5.8 sensor_types

Represents measurement type.

Example records:

```text
air_temperature
air_humidity
soil_moisture
light_intensity
ph
water_level
```

Columns:

```text
id                  int PK identity
code                varchar(100) UNIQUE NOT NULL
name                varchar(150) NOT NULL
unit                varchar(50) NULL
description         varchar(255) NULL
```

---

## 5.9 sensor_channels

Represents one measurable channel on a sensor node.

```text
id                  int PK identity
sensor_node_id      int FK sensor_nodes(id) NOT NULL
sensor_type_id      int FK sensor_types(id) NOT NULL
channel_code        varchar(100) NOT NULL
name                varchar(150) NULL
is_active           boolean NOT NULL default true
created_at          timestamptz NOT NULL
updated_at          timestamptz NULL
```

Constraint:

```text
UNIQUE(sensor_node_id, channel_code)
```

---

## 5.10 sensor_thresholds

```text
id                  int PK identity
sensor_channel_id   int FK sensor_channels(id) NOT NULL
min_value           numeric(18,6) NULL
max_value           numeric(18,6) NULL
data_timeout_minutes int NULL
low_battery_percent numeric(5,2) NULL
is_enabled          boolean NOT NULL default true
created_at          timestamptz NOT NULL
updated_at          timestamptz NULL
```

Validation:

```text
min_value <= max_value
```

when both are not null.

---

## 5.11 sensor_readings

High-volume measurement table.

```text
id                  bigint identity PK
sensor_channel_id   int FK sensor_channels(id) NOT NULL
gateway_id          int FK gateways(id) NULL
mission_id          int FK missions(id) NULL
source_record_key   varchar(150) NOT NULL
value               numeric(18,6) NOT NULL
measured_at         timestamptz NOT NULL
collected_at        timestamptz NOT NULL
received_at         timestamptz NOT NULL
quality_status      varchar(50) NULL
is_valid            boolean NOT NULL default true
validation_error    varchar(500) NULL
```

Although project-wide IDs use integer identity, this high-volume table may use `bigint` if desired. If strict uniformity is required, change it back to `int`.

Critical duplicate-prevention constraint:

```text
UNIQUE(sensor_channel_id, source_record_key)
```

Alternative deterministic unique key may be used if gateway cannot generate a source key.

Recommended indexes:

```text
(sensor_channel_id, measured_at DESC)
(mission_id)
(gateway_id)
```

---

## 5.12 uavs

```text
id                  int PK identity
code                varchar(100) UNIQUE NOT NULL
name                varchar(150) NOT NULL
model               varchar(150) NULL
status              varchar(50) NOT NULL
battery_percent     numeric(5,2) NULL
last_seen_at        timestamptz NULL
is_active           boolean NOT NULL default true
created_at          timestamptz NOT NULL
updated_at          timestamptz NULL
```

---

## 5.13 gateways

Stores equipment that collects and synchronizes sensor readings. `gateway_type` identifies the equipment's role. A UAV gateway can use a Raspberry Pi or an ESP32.

```text
id                  int PK identity
code                varchar(100) UNIQUE NOT NULL
name                varchar(150) NOT NULL
gateway_type        varchar(50) NOT NULL
hardware_type       varchar(50) NULL
hardware_model      varchar(150) NULL
legacy_gateway_type varchar(50) NULL
status              varchar(50) NOT NULL
uav_id              int FK uavs(id) NULL
last_seen_at        timestamptz NULL
battery_percent     numeric(5,2) NULL
firmware_version    varchar(100) NULL
is_active           boolean NOT NULL default true
created_at          timestamptz NOT NULL
updated_at          timestamptz NULL
```

`UAV_GATEWAY` permits an optional `uav_id`. `SENSOR_GATEWAY` requires a null `uav_id` under the `ck_gateways_sensor_no_uav` check. Farm access uses existing rental device assignments. The `(gateway_type, id)` index supports the paginated gateway catalog. Device contact sets `last_seen_at` and equipment registration can leave battery and contact time empty.

### Gateway type migration and administrator review

`20261128122510_NormalizeGatewayTypes` updates the gateway role in place after the MF02 migration. It normalizes case, spaces and hyphens in explicit role names. For the historical hardware labels `ESP32`, `RASPBERRY_PI` and `MOBILE_COMPUTER`, an assigned UAV, mission, flight test or UAV service identifies a UAV gateway. Sensor readings alone can come from either type.

Unknown labels and hardware without flight evidence retain their recorded values pending administrator review. Explicit sensor labels with flight evidence also require review. An exact `SENSOR_GATEWAY` in that situation becomes `REVIEW: SENSOR_GATEWAY` to keep the conflicting UAV relationship available for inspection. Other conflicting spellings retain their original text. The migration preserves IDs, credentials, contact times and linked operational history. Downgrading drops the new index and check, and keeps the role values that were established during the upgrade. Keep a pre-upgrade inventory for the original hardware labels.

`20261128121000_PreserveGatewayHardwareTypes` adds and populates `hardware_type` before the historical normalization when both are pending. If normalization already ran, a full EF upgrade applies the missing migration and captures the hardware labels still present. Recover overwritten labels from a pre-normalization export or verify the device model with the equipment custodian. Leave `hardware_type` null until verified.

Use EF's pending-migration tracking for full upgrades. The repository-wide generated idempotent script fails on historical role migrations (`HumanUserRoles` and `UpdatedOperationalRoles`). The B1 idempotent ranges `SiteVisitReturnJourney` to `NormalizeGatewayTypes` and `CropConversionEstimateResponses` to `SeparateGatewayHardwareMetadata` can be replayed after their prerequisites are installed. Run the first range before normalizing a database that still has its original hardware labels.

`20261201020200_SeparateGatewayHardwareMetadata` adds `hardware_model` and moves unresolved labels to `legacy_gateway_type`. Such rows use `UNCLASSIFIED` until an administrator confirms a role. Downgrading that migration restores the saved label for rows still awaiting review and drops model metadata.

Before applying the migration, capture the recorded labels and their usage.

```sql
SELECT gateway_type, count(*) AS gateway_count,
       count(uav_id) AS currently_attached_to_uav
FROM gateways
GROUP BY gateway_type
ORDER BY gateway_type;

SELECT id, code, gateway_type, uav_id FROM gateways ORDER BY id;
```

After applying the migration, this query lists the records that need an administrator's decision.

```sql
SELECT g.id, g.code, g.gateway_type, g.hardware_type, g.hardware_model, g.legacy_gateway_type, g.uav_id,
       (SELECT count(*) FROM missions m WHERE m.gateway_id = g.id) AS missions,
       (SELECT count(*) FROM flight_tests f WHERE f.gateway_id = g.id) AS flight_tests,
       (SELECT count(*) FROM uav_service_requests s WHERE s.gateway_id = g.id) AS uav_services
FROM gateways g
WHERE g.gateway_type = 'UNCLASSIFIED' OR g.hardware_type IS NULL
ORDER BY g.id;
```

Confirm the installed role with the equipment custodian and use the existing administrator gateway edit form or `PUT /api/gateways/{id}`. Resolve conflicting UAV assignments, open missions, flight reservations and unreturned rental or installation assignments through their existing workflows. A type change records the old and new values in asset history.

---

## 5.14 missions

```text
id                  int PK identity
farm_id             int FK farms(id) NOT NULL
uav_id              int FK uavs(id) NULL
gateway_id          int FK gateways(id) NULL
name                varchar(150) NOT NULL
status              varchar(50) NOT NULL
scheduled_start_at  timestamptz NULL
started_at          timestamptz NULL
completed_at        timestamptz NULL
created_by_user_id  int FK users(id) NOT NULL
operator_notes      text NULL
failure_reason      text NULL
created_at          timestamptz NOT NULL
updated_at          timestamptz NULL
```

Status baseline:

```text
PENDING
SCHEDULED
RUNNING
COMPLETED
FAILED
CANCELLED
```

---

## 5.15 mission_waypoints

```text
id                  int PK identity
mission_id          int FK missions(id) NOT NULL
sequence_no         int NOT NULL
latitude            numeric(10,7) NULL
longitude           numeric(10,7) NULL
local_x             numeric(10,3) NULL
local_y             numeric(10,3) NULL
altitude_m          numeric(10,3) NULL
action_type         varchar(50) NULL
planned_hold_seconds int NULL
```

Constraint:

```text
UNIQUE(mission_id, sequence_no)
```

At least one coordinate system must be usable by the implementation.

---

## 5.16 mission_targets

Maps missions to selected sensor nodes.

```text
id                  int PK identity
mission_id          int FK missions(id) NOT NULL
sensor_node_id      int FK sensor_nodes(id) NOT NULL
waypoint_id         int FK mission_waypoints(id) NULL
sequence_no         int NULL
status              varchar(50) NOT NULL
```

Constraint:

```text
UNIQUE(mission_id, sensor_node_id)
```

Suggested target statuses:

```text
PENDING
COLLECTED
FAILED
SKIPPED
```

---

## 5.17 collection_attempts

Stores each attempt to collect from a sensor.

```text
id                  int PK identity
mission_id          int FK missions(id) NOT NULL
mission_target_id   int FK mission_targets(id) NOT NULL
gateway_id          int FK gateways(id) NULL
attempt_no          int NOT NULL
started_at          timestamptz NOT NULL
finished_at         timestamptz NULL
status              varchar(50) NOT NULL
records_received    int NOT NULL default 0
error_code          varchar(100) NULL
error_message       varchar(500) NULL
```

Constraint:

```text
UNIQUE(mission_target_id, attempt_no)
```

---

## 5.18 mission_logs

Operational audit/log entries.

```text
id                  int PK identity
mission_id          int FK missions(id) NOT NULL
user_id             int FK users(id) NULL
gateway_id          int FK gateways(id) NULL
log_type            varchar(50) NOT NULL
message             text NOT NULL
created_at          timestamptz NOT NULL
```

---

## 5.19 telemetry_records

Telemetry is optional and recorded when available.

```text
id                  bigint identity PK
mission_id          int FK missions(id) NOT NULL
uav_id              int FK uavs(id) NULL
gateway_id          int FK gateways(id) NULL
recorded_at         timestamptz NOT NULL
latitude            numeric(10,7) NULL
longitude           numeric(10,7) NULL
local_x             numeric(10,3) NULL
local_y             numeric(10,3) NULL
altitude_m          numeric(10,3) NULL
battery_percent     numeric(5,2) NULL
current_waypoint_no int NULL
flight_status       varchar(50) NULL
```

Index:

```text
(mission_id, recorded_at DESC)
```

---

## 5.20 sync_batches

Represents one offline synchronization batch.

```text
id                  int PK identity
gateway_id          int FK gateways(id) NOT NULL
mission_id          int FK missions(id) NULL
batch_key           varchar(150) NOT NULL
record_count        int NOT NULL
accepted_count      int NOT NULL default 0
duplicate_count     int NOT NULL default 0
rejected_count      int NOT NULL default 0
status              varchar(50) NOT NULL
started_at          timestamptz NOT NULL
completed_at        timestamptz NULL
```

Constraint:

```text
UNIQUE(gateway_id, batch_key)
```

This helps guarantee idempotent retry behavior.

---

## 5.21 alerts

An alert may relate to a sensor, gateway, UAV, or mission.

```text
id                  int PK identity
alert_type          varchar(100) NOT NULL
severity            varchar(50) NOT NULL
status              varchar(50) NOT NULL
sensor_node_id      int FK sensor_nodes(id) NULL
sensor_channel_id   int FK sensor_channels(id) NULL
gateway_id          int FK gateways(id) NULL
uav_id              int FK uavs(id) NULL
mission_id          int FK missions(id) NULL
message             text NOT NULL
triggered_value     numeric(18,6) NULL
opened_at           timestamptz NOT NULL
acknowledged_at     timestamptz NULL
closed_at           timestamptz NULL
```

Important rule:

A `GATEWAY_ERROR` alert must include the related `gateway_id`.

Status:

```text
OPEN
ACKNOWLEDGED
CLOSED
```

Possible types:

```text
SENSOR_THRESHOLD
SENSOR_DATA_TIMEOUT
SENSOR_LOW_BATTERY
GATEWAY_ERROR
GATEWAY_OFFLINE
UAV_LOW_BATTERY
MISSION_ERROR
```

---

## 5.22 alert_histories

Stores alert handling history.

```text
id                  int PK identity
alert_id            int FK alerts(id) NOT NULL
user_id             int FK users(id) NULL
action              varchar(50) NOT NULL
note                text NULL
created_at          timestamptz NOT NULL
```

Actions:

```text
CREATED
ACKNOWLEDGED
NOTE_ADDED
CLOSED
REOPENED
```

---

## 5.23 notifications

Nullable `navigation_path` stores the internal destination for new web rental payment notifications separately from `message`. Older messages are interpreted at read time. Nullable `email_kind` identifies `ACCOUNT_SETUP` and `PASSWORD_RECOVERY` rows; existing email rows retain a null value. These rows store delivery history without including a raw token, code or password in `message`. Workers commit `SENDING` before SMTP and use `next_email_attempt_at` as a lease or retry timestamp. A stale `SENDING` row becomes `FAILED` without resending. The user row stores only the reset hash and its expiry.

Rolling back the account-email migration marks its pending or in-progress emails as failed before dropping the discriminator, so an older worker cannot send their placeholder text.

```text
id                  int PK identity
alert_id            int FK alerts(id) NULL
user_id             int FK users(id) NOT NULL
channel             varchar(50) NOT NULL
subject             varchar(255) NULL
message             text NOT NULL
status              varchar(50) NOT NULL
email_kind          varchar(32) NULL
sent_at             timestamptz NULL
error_message       text NULL
created_at          timestamptz NOT NULL
```

Channels:

```text
WEB
EMAIL
```

---

## 5.24 user_farms

Many-to-many human user assignments to farms. No farm-specific role is stored here.

```text
id          int identity primary key
user_id     int NOT NULL FK users(id) ON DELETE RESTRICT
farm_id     int NOT NULL FK farms(id) ON DELETE RESTRICT
created_at  timestamptz NOT NULL (UTC)
```

Indexes: unique `(user_id, farm_id)` and nonunique `(farm_id)` for membership queries. The application controls eligibility; a stale membership cannot substitute for a current eligible global role.

Migration `20261007094620_AddUserFarmAssignments` adds only the table, keys and indexes and updates the generated EF snapshot. It does not insert assignments or modify users, roles, farms or prior migrations. Migration verification covers upgrades with existing users/farms, uniqueness, foreign keys and empty initial membership data.

## 6. Delete Behavior

Recommended behavior:

```text
users                RESTRICT when referenced by history
farms                RESTRICT
zones                RESTRICT
sensor_nodes         RESTRICT
sensor_channels      RESTRICT
uavs                 RESTRICT
gateways             RESTRICT
missions             RESTRICT
```

Avoid cascade-delete of:

```text
sensor_readings
telemetry_records
collection_attempts
mission_logs
alerts
alert_histories
sync_batches
```

Historical records are part of the project's monitoring/reporting value.

---

## 7. Important Indexes

At minimum:

```text
users(email)
user_farms(user_id, farm_id) UNIQUE
user_farms(farm_id)

sensor_nodes(device_code)
sensor_nodes(zone_id)

sensor_channels(sensor_node_id)
sensor_channels(sensor_type_id)

sensor_readings(sensor_channel_id, measured_at)
sensor_readings(mission_id)
sensor_readings(gateway_id)

missions(farm_id)
missions(status)
missions(scheduled_start_at)

mission_waypoints(mission_id, sequence_no)
mission_targets(mission_id)

telemetry_records(mission_id, recorded_at)

sync_batches(gateway_id, batch_key)

alerts(status)
alerts(alert_type)
alerts(sensor_node_id)
alerts(gateway_id)
alerts(mission_id)

notifications(user_id, status)
```

---

## 8. Data Integrity Rules

Enforce:

```text
battery_percent between 0 and 100
min threshold <= max threshold
mission waypoint sequence unique inside mission
mission target unique inside mission
refresh token belongs to exactly one user
sync batch key unique per gateway
sensor source record key unique per channel
```

---

## 9. PostgreSQL and EF Core Notes

Use explicit PostgreSQL-friendly types.

Preferred examples:

```text
text
varchar(n)
boolean
integer
bigint
numeric(p,s)
timestamp with time zone
```

For enum-like statuses, either:

1. store strings for readability, or
2. map PostgreSQL enums if the project intentionally adopts them.

For this capstone, string-backed enum columns are simpler to maintain.

---

## 10. Migration Rules

Each schema change must:

1. update Domain entity if needed
2. update EF Core configuration
3. add migration
4. review generated migration
5. update this file
6. add/update tests

Never edit production schema manually without also creating the matching migration.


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

UAV/Gateway entities are not directly farm-owned in the current schema. Direct per-farm device authorization requires a future explicit device-to-farm assignment model.

Direct UAV/Gateway catalog APIs retain existing global role permissions. Farm-scoped device reports/dashboard counts include only equipment referenced by missions in accessible farms (or the requested authorized farm); this is a mission association, not device ownership. An administrator's unfiltered aggregate remains global. Sensor-type definitions are a global catalog.

Gateway/device authentication remains X-Api-Key + X-Gateway-Code. `user_farms` is only for human users and is never applied to device identity or required for telemetry/sync ingestion. Human telemetry reads require mission-farm access.

Response conventions: 401 without valid authentication; 403 for denied role/farm access; 404 for nonexistent resources; 409 for duplicate membership; 400 for invalid request data; 422 for ineligible membership targets.

Migration `20261013014617_SeedSampleAdministrator` reserves its historical ID and no longer provisions accounts. Existing databases retain their users and roles. See README for explicit administrator bootstrap and rotation of the historical sample password.

## Persistent gateway credentials

Migration `20261013021208_GatewayCredentials` adds `gateway_credentials`:

| Column | Storage |
|---|---|
| id | integer identity primary key |
| gateway_id | required FK to gateways, restrictive delete |
| key_hash | required 64-character SHA-256 hex; database validates hex format |
| key_prefix | nullable 8-character identifier |
| created_at | required timestamp with time zone |
| last_used_at | nullable timestamp with time zone, successful authentication only |
| revoked_at | nullable timestamp with time zone |
| is_active | required boolean |
| created_by_user_id | nullable FK to users, restrictive delete |

A unique filtered index on gateway_id WHERE is_active enforces at most one active key. A state check requires active credentials to have no revocation timestamp and inactive credentials to have one. The (gateway_id, created_at) index supports history; created_by_user_id is indexed. Raw API keys are never stored. Rotation revokes the old row and inserts the new hash in one transaction; revoke preserves all rows. Gateway row locks serialize create/rotate/revoke and device authentication. The migration preserves existing gateways and issues no credentials automatically; rollback removes the credential table/history.
# Flight-test persistence

Migrations `AdminFlightTests` and `FlightTestTakeoffEvidence` add `flight_tests`.
Rows retain the gateway/UAV/requesting-user foreign keys, unique(gateway_id,request_key),
status, creation/expiry/claim/report timestamps and nullable device evidence:
gateway_connected, uav_connected, landed, takeoff_attempted, observed_altitude_cm,
held_ms, error_code. Foreign keys restrict deletion of referenced operational history.
Gateway/status and UAV/status indexes support reservation checks. PostgreSQL transaction
advisory lock74611001 serializes flight-test create/claim/result, mission transitions,
and equipment writes, preventing conflicting reservations across different gateways
that share a UAV. This is a coarse lock appropriate to the short transactions here;
no HTTP/device I/O runs while it is held.

## Geographic boundaries

Migration `20261020085024_GeographicBoundaries` adds nullable text column `boundary_geo_json` to `farms` and `zones`. Values are validated GeoJSON Polygon objects serialized by Application; no PostGIS extension is required. Existing rows remain null and existing center columns are unchanged. Apply from the backend directory with:

```powershell
dotnet ef database update --project src/FarmMonitoring.Infrastructure --startup-project src/FarmMonitoring.Api
```

Stop a running Debug API before building/applying, or specify `--configuration Release` to avoid locked Debug binaries. Connection configuration follows AppDbContextFactory (appsettings/environment/Development user secrets). Migration generation and integration tests do not update the user's application database.

## ScheduledMissionLaunch migration
Adds missions.plan_revision (integer, existing rows default 0), launch_session
(nullable varchar(32)), launch_ready_at, launch_approved_at, launch_consumed_at
(nullable UTC timestamptz). Revision increments and launch fields clear on plan/schedule
changes or returning to pending. Session changes clear approval. LAUNCH_APPROVED logs
retain the author/time; LAUNCH_CONSUMED logs retain gateway/time. Consumption and RUNNING
commit atomically under the existing reservation transaction. No mission/history is deleted.




### Archived unresolved sensor records
Migration `ArchiveUnresolvedSensorRecords` adds `archived_sensor_records` with integer
identity, restrictive FKs to node/gateway/optional mission, unique (sensor_node_id,
source_record_key), original JSONB payload, and server received_at. It does not change
existing readings or the sample administrator. Migration files were generated only;
no database migration was applied during this remediation.

### Updated SRS role migration (2026-10-28)

Migration `20261028065024_UpdatedOperationalRoles` adds Technician without converting legacy operator accounts. Legacy role rows and memberships remain inert audit data. Only explicit administrator assignment grants Technician. Downgrade preserves assigned Technician rows; re-upgrade is idempotent. No application database migration has been run by this task.

Engineer/Technician job context and rental-based device scoping remain pending subsequent phases; the current generic farm API intentionally denies these roles. Device credentials are preserved.

ConsultationRequests adds consultations and consultation_history with integer identity keys, bounded fields, UTC event times, optional engineer FK, scoped queue index and RESTRICT foreign keys. Notifications are stored in the existing table and email delivery reuses the existing worker. No application database migration was executed.

Migration 20261028121947_FarmSurveyRevisions creates farm_surveys and survey_zones. Consultation/revision is unique; zone rows belong to a specific immutable revision, with RESTRICT foreign keys and nullable crop age/area. Survey creation serializes on the consultation row; current engineer eligibility is checked under the user-row lock. No application database migration was executed.

20261028122649_ConsultationCustomerFarm: consultations.owner_id and farm_id are nullable RESTRICT FKs to users/farms; owner_id/farm_id composite index supports scoped retrieval. Existing records remain unbound. Customer binding is recorded in consultation_history, never inferred from public contact data.
`20261028165531_DeviceProposalRevisions` adds device_proposals, proposal_lines and installation_requests, with RESTRICT foreign keys, unique consultation/revision and request/proposal constraints. Confirmation actor/time/evidence persist on each proposal revision. Installation submission has its own persisted status and administrator notification transaction.
`20261028170444_InstallationRequestReview` adds nullable reviewer FK (RESTRICT), reviewed_at UTC and review_note to installation_requests. Existing requests remain unreviewed; no historical rows are rewritten and no application database migration was run.
`20261028172133_InstallationJobAssignments` creates installation_jobs and installation_job_history, integer keys, UTC appointment/event times, unique installation_request_id, technician/status/schedule index and RESTRICT foreign keys. Assignment/start history is append-only. No application database migration has been run.
`20261028173338_InstallationReportVersions` adds installation_reports and installed_device_checks, report revision uniqueness, one typed asset FK per check (database constraint), unique per-report physical devices and RESTRICT foreign keys. Expands job history notes from 2000 to 4000 to retain report reference plus decision note. No app DB migrated; rollback narrows notes and removes new report tables, so it is not safe after retaining production report data.
`20261029005316_InstallationDeviceAllocations` adds typed installation asset allocation rows with registered code/name snapshots, actor/time, release time, exactly-one-device check and filtered unique indexes for active sensor/UAV/gateway reservations. All foreign keys RESTRICT. Replacement releases prior rows instead of deleting history; approved-installation reservations persist until the rental return/replacement lifecycle is implemented.

### Workflow evidence images
Migration `20261029011251_WorkflowEvidenceImages` adds `evidence_images`: integer ID, exactly one nullable survey/report FK, PNG/JPEG content type, bytea content (4..2097152 bytes). Both parent FKs use RESTRICT and indexed lookup. Saves share the parent transaction; old revision images remain unchanged. Bounded images are stored in PostgreSQL to avoid orphan files and storage/DB transaction drift; backups and storage capacity must include this data. No application database migration was executed.

### Rental lifecycle
Migration `20261029054949_RentalContracts` adds rental_contracts, rental_device_assignments and rental_history. One contract per installation job; period end must exceed start. Typed device assignments retain installation allocation, code/name/location and return timestamp. Filtered unique physical-device indexes prevent simultaneous unreturned rental assignments. RESTRICT FKs preserve history. Expiry/warnings and lifecycle changes use contract row locks; warning dedup is per confirmed end date. No application database migration has been executed.

Migration `20261029111406_MissionNoteEvidence` adds nullable `evidence_images.mission_log_id`, indexed RESTRICT FK to `mission_logs`, and extends the exactly-one-parent constraint to survey/report/mission log. Existing survey/report data remain valid; no data rewrite. Stored image content limits and MIME constraints are unchanged. Downgrade cannot restore the old parent constraint while mission-only image rows exist, so it fails transactionally instead of deleting evidence. No application database migration was run.

Migration20261029113616_DeviceIncidents adds device_incidents referencing farm, rental_device_assignment, reporter and optional mission with RESTRICT FKs and farm/id index. EvidenceImage gains incident_id and extends exactly-one-parent validation; image size/type constraints remain unchanged. No application database was migrated.

Migration `20261206125533_B943Mf01DeviceIncidents` adds restrictive foreign keys from `device_incidents` to `electronic_rentals`, `installation_device_setups` and the optional installed Zone. An electronic rental incident requires a matched setup and excludes the legacy assignment reference. The original serial is preserved in `device_code`. Its service job references the incident, while legacy and independent preventive jobs retain the required source assignment. The same service plan stores repair evidence and pricing. Plans that carry a legacy replacement target still require a legacy assignment. The migration leaves existing rows intact. A downgrade fails when MF01 incidents exist so their references and histories remain recoverable.

Migration `20261208183136_Mf03ElectronicAcceptance` adds `service_jobs.electronic_acceptance` default false for existing rows. Each service plan retains its immutable price snapshot and nullable owner decision, user, time and note. Each report keeps its own nullable dispute user, time and note. Both new user references are RESTRICT. Downgrade refuses to drop the columns while electronic jobs exist. [MF03-33](../business/MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-33)

Migration `20261208180941_Mf03ServiceInvitations` adds nullable `departure_at` and `response_deadline_at` to `service_jobs`. New invitations use `scheduled_at` for the Farm appointment and `scheduled_end_at` for return. Existing jobs retain their schedule, revision and state. Work history records invitation, acceptance, rejection or expiry. A historical rejection excludes that technician only for that job. Downgrade refuses to discard invitation records. [MF03-32](../business/MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-32)

Migration20261029114933_ServiceJobAssignments adds service_jobs and service_job_history with incident, technician and actor RESTRICT FKs, unique incident job, technician/status/appointment index and immutable assignment/start history. No application database migration applied. Current incident-backed service jobs do not yet represent independent preventive schedule occurrences; a later migration will add that required source relationship.

Migration `20261029165058_ServiceReportVersions` creates service_reports with integer identity, unique (job_id,revision), bounded evidence fields, explicit connectivity/operation booleans, submission/confirmation/review actor and UTC times. All report relationships use RESTRICT. EvidenceImage adds indexed nullable service_report_id and extends exactly-one-parent validation; existing image content limits remain unchanged. Each new report is immutable work evidence; review fields are set once by guarded transitions. Downgrade removes report data and cannot restore the earlier image constraint while service-only images exist; do not use downgrade to retain production history. No application database migration applied.

### Service device replacement history
Migration `20261030070236_ServiceDeviceReplacements` adds `service_device_replacements` with RESTRICT FKs to ServiceJob, old/new RentalDeviceAssignment and Technician. Unique old/new assignment indexes prevent branching or reuse of the same successor assignment; `(job_id,id)` supports ordered history. `service_reports.replacement_id` is nullable and RESTRICT-linked to the replacement captured at submission. Existing live allocation/rental partial unique indexes continue to enforce physical device reservation. Old assignment/allocation IDs and timestamps remain historical records. No application database was migrated by this task.

### Independent service job assignments
Migration `20261030071640_IndependentServiceJobAssignments` makes `service_jobs.incident_id` nullable and adds required indexed `rental_device_assignment_id` with a RESTRICT FK. It backfills existing jobs from their incident assignment before enforcing NOT NULL, retaining status, revision and history. Multiple jobs without incidents are allowed; linked incidents retain their unique job constraint. Downgrade refuses to proceed while independent jobs exist, avoiding deletion or fabricated incident links. Applied only to disposable test databases; application database remains unchanged.

### Maintenance schedules and occurrences (foundation)
Migration `20261030123842_MaintenanceSchedules` adds schedules with exactly one scope (rental assignment or SENSOR/GATEWAY/UAV type), service policy, interval in days, next UTC due date, responsible Technician, enabled flag, revision and creator/updater timestamps. Database checks enforce scope and interval. Occurrences retain schedule, due date, assignment, generated service job and policy snapshot. Unique `(schedule_id,due_at,rental_device_assignment_id)` and unique `job_id` constrain duplicate work; all FKs are RESTRICT. Disabling or editing a schedule must retain occurrences. Downgrade drops these tables and their data; do not use it to preserve operational history. Application database has not been migrated. CRUD, due worker and UI are still pending; schema alone does not activate maintenance scheduling.

### Crop condition support foundation
Migration `20261101100505_CropConditionSupport` adds crop_condition_reports, crop_consultation_updates and crop_condition_sensors with integer keys, bounded text, UTC timestamps and RESTRICT relationships. Sensor links use a composite key to prevent duplicate channels per report. Evidence images can belong to either a crop report or a consultation update; the existing exactly-one-parent constraint and size/type limits apply across all workflows. Downgrade refuses while crop reports exist to protect communication/evidence history. No application database migration applied.
This is a schema foundation, not an available API. State tokens NEW/IN_REVIEW/AWAITING_INFORMATION/RESOLVED and action tokens are implementation assumptions where SRS3.7 does not prescribe literal values. Intake limits200 characters for crop,4000 for symptoms/communication,50 distinct channel references reuse bounded conventions; authorization and same-farm/zone validation must be enforced in upcoming repository/API code. No AI diagnosis is implemented.

### Crop seasons and cultivation activities (foundation)
Migration `20261102092418_CropSeasons` adds crop_seasons and cultivation_activities. Seasons have Owner/farm/optional zone, name/crop, nullable hectares/start/expected-end/age, notes, ACTIVE/COMPLETED status, revision, UTC audit timestamps and nullable supplied actual end/yield/total cost/revenue/completion notes. Activities record date, allowed taxonomy, author, description, optional cost/notes and evidence. New evidence_images.cultivation_activity_id participates in exactly-one-parent constraint; all new relationships use RESTRICT. Checks reject negative known values, invalid known date order and status/completion-time mismatch. Numeric precision:18,4 for hectares/kg,18,2 for VND. Unknowns remain NULL; zeros are preserved where meaningful. Downgrade refuses when any season exists to protect history. No application database migration applied. API/services/UI are still pending; this schema does not itself provide a working season feature.

Migration 20261103003623_MissionPurpose adds the nullable missions.purpose column (2,000 characters). Historical plans retain an unknown purpose.
MissionZone adds an optional indexed missions.zone_id foreign key with restricted deletion. Existing rows retain their farm-wide scope.

### Threshold change history

Migration 20261103130751_ThresholdChangeHistory creates threshold_changes with restrictive foreign keys to sensor_channels and users and a channel/id history index. Existing settings receive a baseline snapshot with an unknown actor. New updates append an actor-attributed snapshot atomically with the current threshold update. Downgrade is refused when attributed history exists.

### MF-04 linked season and follow-up
Migration 20261113064256_CropSupportFollowUp adds nullable crop_season_id and observed_at (timestamptz), plus nullable update fields follow_up_type, cultivation_activity_id, assigned_engineer_id, referral_type and device_incident_id. All new FKs use RESTRICT and have indexes. Old rows stay NULL, crop remains the report snapshot, and no historical observation time is inferred. History retains ASSIGNED/FOLLOW_UP/REVIEW_REQUESTED/REOPENED/REFERRED events alongside prior tokens. Downgrade refuses while new context/history exists. Apply via normal EF deployment after backup; this task migrates only isolated test databases.

### MF-01 PayOS

Migration `20261118045322_SiteVisitPayOsPayments` tạo `payos_transactions` với khóa chính bigint, FK RESTRICT tới đề xuất và người tạo, `OrderCode` duy nhất, `PaymentLinkId` duy nhất có lọc null, số tiền VND, revision, checkout URL, QR, hạn, trạng thái và dữ liệu đối soát từ provider. `site_visit_payments` thêm `PayOsTransactionId` nullable, unique FK RESTRICT. Khóa chính receipt theo ProposalId tiếp tục ngăn ghi nhận nhiều khoản thu cho cùng đề xuất. Các thao tác giao dịch dùng khóa consultation để serialize webhook, đối soát, xác nhận bill và chốt lịch.

Các thay đổi schema được quản lý bằng EF Core migrations.

Migration `20261118052607_SiteVisitPayOsPublicStatusToken` thêm token tra cứu nullable và unique có lọc vào `payos_transactions`. Token 256-bit chỉ có trên URL return/cancel và dùng endpoint công khai trả trạng thái tối thiểu. Giao dịch PayOS đã tồn tại trước migration giữ token null, không bị backfill hoặc thay đổi trạng thái.
Migration `20261115090000_ConsultationIntakeCropType` thêm `consultations.crop_type`, `consultations.preferred_channel` và `site_visit_proposals.garden_address`. Các cột cho phép null để giữ dữ liệu cũ. API bắt buộc cây trồng và lựa chọn ban đầu khi gửi yêu cầu mới, cùng địa chỉ vườn khi lập báo cáo tại vườn cho yêu cầu mới. Lịch sử phân công, yêu cầu trả hồ sơ và quyết định dùng các giá trị action mới trong `consultation_history`.

Migration `20261115100000_SiteVisitOffices` tạo danh mục `site_visit_offices` cho quản trị viên. Báo cáo lưu thêm link Maps của trụ sở trong `site_visit_proposals.office_maps_url` để các bản đã gửi giữ thông tin điểm xuất phát. Báo cáo cũ có thể chưa có link trụ sở.

### Snapshot thời gian khảo sát tại vườn

Migration `20261126053721_SiteVisitPaymentTiming` thêm năm cột nullable cho `site_visit_proposals`. `WorkStartAt` và `PaymentDeadlineAt` là `timestamp with time zone`. Các cột còn lại lưu loại lịch, khoảng đệm theo phút và hiệu lực link tối đa theo phút. Migration chỉ thêm cột, dữ liệu cũ giữ giá trị nullable và hạn theo ngày cũ nếu có. Thời gian áp dụng của tuyến điều chỉnh đọc từ snapshot tuyến. Mỗi giao dịch PayOS tiếp tục lưu riêng thời gian tạo và hết hạn.


**SiteVisitPreparationDuration.** Migration bổ sung hai cột nullable vào site_visit_proposals: PreparationDurationSeconds (numeric) và PreparationReason (varchar 1000). Dữ liệu lịch sử và hạn giao dịch payos_transactions không đổi. Hẹn lại sau thanh toán tiếp tục sử dụng biên nhận từ revision cũ và không tạo thêm biên nhận.
# Chính sách đặt cọc thuê thiết bị — 2026-11-30

CropFlex sales retirement changes application behavior only. The `crop_flex_policy_versions` table, its seed and references, historical quote JSON, `rental_deposits.crop_flex_fee_vnd`, rental entitlements and `crop_flex_allocations` stay in place for previously issued payments, contracts and benefits. No DDL or backfill is required. New rent snapshots store zero package fee and new Zones have no purchased support limit. Rental terms are append-only. Admin approval adds a row in rental_terms_versions. Issued documents and original Zone quotes retain their version reference. No stored terms or PDF hashes are updated by deployment.

Migration `20261130070409_RentalDepositPolicies` bổ sung lịch sử `rental_deposit_policy_versions` và snapshot duy nhất theo hold trong `rental_deposits`; seed phiên bản đầu 30% (3000 bps). Cọc giữ phiên bản/tỷ lệ, tổng tiền thuê theo snapshot DeviceProposal đã duyệt, tổng phí CropFlex, tiền cọc, thanh toán lần đầu và phần còn lại. Không lưu hoặc thu hạn mức hỗ trợ CropFlex. Downgrade chặn khi đã có snapshot cọc. Migration cộng thêm từ schema 75; chưa áp dụng lên database dùng chung/UAV.

Migration `20261130073609_RentalDepositPayOs` mở rộng `payos_transactions` với loại `SITE_VISIT` mặc định hoặc `RENTAL_DEPOSIT`, và FK tùy chọn tới phương án thuê/hold. Giao dịch lịch sử giữ loại SiteVisit khi migrate. Chỉ một giao dịch đang tạo/chờ/đối soát tồn tại trên mỗi proposal thuê. Downgrade chặn nếu đã có giao dịch đặt cọc.

# MF-02 additive schema (2026-11-19)

Migration `20261119160021_Mf02AssetsAndUavServices` adds nullable `serial_number`, `manufacturer`, `commissioned_at`, `warranty_until`, `warranty_notes` to sensor_nodes/gateways/uavs. Old identity and rental/mission FKs remain intact. `asset_history` stores asset-specific actor/timestamp/context with restricted deletion.

`uav_service_requests` owns requester/farm/zone, desired and scheduled windows, type, operator/scheduler, optional covered rental contract, optional unique Mission and independent flight/upload/acceptance state. `uav_service_quotes` stores immutable line JSON, VND total, scope/minutes and acceptance per `(request_id, version)`. `uav_service_payments` has one receipt per quote PK/FK, exact integer amount, paid time, reference/evidence and verifier/time. `uav_service_videos` stores unique private storage key, name/bytes/duration/uploader/retention, linked to its immutable request context. `uav_service_history` records decisions and actors. Operational FKs use RESTRICT. PostgreSQL advisory flight lock plus row locks guard transitions/reservations; request revision detects stale requests. No table or existing row is dropped in Up. Down removes MF-02 history, so do not downgrade an operational database without exporting/backing up these records.
# B2.2.3.1 — Phân biệt SensorReading

Migration `20261202225054_B2231SensorReadingPurpose` mở rộng `sensor_readings` bằng `purpose` nullable (`Operational` hoặc `InstallationTest`) và `installation_job_id` nullable FK tới `installation_jobs` (`RESTRICT`). Check constraint cho phép `(NULL,NULL)` để giữ nguyên dữ liệu legacy chưa rõ nguồn; `Operational` bắt buộc không có InstallationJob; `InstallationTest` bắt buộc có InstallationJob. Hai index phục vụ lọc theo purpose/channel/time và job/channel/time. Migration không gán default, không backfill, xóa hoặc ghi đè dữ liệu cũ.

Operational Sync ghi purpose từ quyết định Backend, không nhận purpose từ thiết bị. Chỉ grant TEST trong tương lai mới được ghi `InstallationTest` cùng job tương ứng. Chưa có grant đó trong B2.2.3.1. API đọc vận hành lọc chính xác `Purpose=Operational`; dữ liệu legacy NULL được giữ trong bảng nhưng không được tự coi là vận hành hay nghiệm thu. Phân loại/backfill lịch sử cần rà provenance và quyết định riêng.

# B2.2.3.2 — Offline collection grant and timestamp evidence

Migration `20261203073605_B2232OfflineSyncGrant` adds `offline_collection_grants` with gateway, Mission and Farm identity; boot session and time-anchor IDs/timestamps; issue/expiry; Mission plan revision and launch session; immutable signed-scope JSON; separate registration-revocation JSON; random key nonce; and global revocation timestamp. Gateway/Mission FKs are RESTRICT and lookup/expiry indexes are added. It adds nullable `offline_grant_id`, `collection_elapsed_milliseconds`, `time_uncertainty_milliseconds`, `time_verification_status`, and `time_proof_hash` to `sensor_readings`, with a RESTRICT FK and grant/elapsed index. Existing online and legacy rows remain valid through nullable fields. The migration adds schema only: no data backfill, deletion or rewrite. Do not apply it to an application database without the normal deployment process.

Grant scope is stored separately from mutable revocation metadata so revocation does not rewrite the signed entitlement snapshot. A reading stores the accepted grant ID, elapsed time, uncertainty, verification status and proof hash; raw proof keys/tokens are not stored on readings. `CollectedAt` remains the collection time and `ReceivedAt` remains server receipt time. `MeasuredAt` remains measurement time. `Purpose=Operational` is assigned only after all offline evidence and entitlement checks pass.

# B2.2.4 — Historical sensor ownership snapshots

Migration `20261203122022_B224HistoricalSensorOwnershipSnapshots` adds nullable provenance to `sensor_readings`: `historical_farm_id`, `historical_zone_id`, `historical_owner_id`, `historical_sensor_node_id`, `historical_sensor_serial`, `historical_channel_code`, contract/setup/serial identifiers, entitlement source and its valid start/end. A composite owner/Farm/Zone/measurement-time index supports scoped history queries. These columns intentionally have no cascading relationship to mutable Farm/device/contract rows; they preserve the accepted context when a physical identifier is reused.

The migration also adds nullable historical Farm/Zone/owner snapshots and an owner/scope/opened-time index to `alerts`, plus required `offline_collection_grants.entitlement_snapshot_json` with default `[]`. The JSON contains Backend-derived entitlement/serial context covered by the grant scope hash; it is not returned as client credential data. The migration is additive and schema-only: it does not backfill or rewrite readings/alerts and does not delete rows. Existing grants receive an empty snapshot; they are not retroactively attributed. Do not apply this migration to an application database outside the normal deployment process.

`SensorReading` snapshots are written only after Backend verifies entitlement at the verified collection timestamp. Online callers cannot submit the historical owner or Farm/Zone. Offline uploads use the immutable entitlement snapshot stored with the grant, not the device's current registration/location at upload. Purpose remains authoritative: only `Operational` is exposed as operational history; `InstallationTest` and `Purpose=NULL` are not promoted by this migration.

### MF03-34 · Đối soát thời điểm thu theo serial

Migration `20261208190421_OfflineSerialTimeReview` thêm purpose `PendingTimeReview` cho số đo ngoại tuyến có grant, `is_valid=false` và thêm bảng `serial_time_reviews` quan hệ 1–1 bằng `reading_id`. Hồ sơ giữ mốc tháo, giờ thu gốc, RTT, proof và quyết định Admin. Sai số và provenance nằm trên số đo. `approved=NULL` là chờ, `false` là đã loại, `true` là đã duyệt. Khi duyệt, cùng số đo chuyển sang `Operational`, lưu giờ thu xác minh ở `collected_at` và `OFFLINE_TIME_REVIEWED`. Khóa hàng bảo vệ quyết định, ghi audit và cảnh báo trong cùng giao dịch. Migration chặn hạ phiên bản khi bảng đối soát có hồ sơ.

### MF03-34 · Nguồn serial và quyền theo thời gian

`20261208193825_ServiceSerialReplacement` liên kết phương án với `ServiceMaterialSerial` đã xuất. Stock serial mới giữ nguồn phiếu dịch vụ, setup mới giữ `ServicePlanId`. Thời điểm tháo nằm trên setup cũ và phương án. Thời điểm lắp, kiểm, người kiểm và bằng chứng thuộc phương án. `EvidenceJson` của phương án thay giữ các đăng ký, cấu hình và liên kết UAV tại lúc tháo. Setup, stock serial, phiên bản cấu hình và lần kiểm dùng nguồn dịch vụ riêng. Serial lỗi giữ chứng từ xuất tới khi quy trình kho ghi nhận thực thu.

`20261208194043_ServiceReportSerialEvidence` lưu ảnh chụp bằng chứng thay trong `service_reports.SerialReplacementJson` theo bản báo cáo. `20261208194918_ServiceReplacementClusterBindings` cho phép một phương án có nhiều cụm, với chỉ mục duy nhất theo phương án, setup gateway cảm biến và phiên bản. Các bản cũ giữ lịch sử ACK. Duyệt cuối tạo liên kết mới trên dòng thuê Farm hoặc Zone với `EffectiveAt` và đánh dấu setup đạt kiểm tra. Mẫu cũ tiếp tục tham chiếu serial/setup gốc. Hai migration thay serial và bằng chứng báo cáo chặn hạ schema khi đã có dữ liệu phụ thuộc.

<a id="mf03-service-visits"></a>

### MF03-35 · Lượt dịch vụ và chứng từ thực nhận

`20261208201638_Mf03ServiceVisits` thêm `visit_number` vào `service_jobs` và `service_material_requests`, mặc định 1 cho dữ liệu cũ. Lượt hiện hành đọc từ công việc tới khi KTV ghi tiến độ hoặc xác nhận về HQ. `service_visits` có khóa `(job_id, number)`, giữ KTV, lịch, mốc dừng, phần còn việc và giờ về. `service_visit_items` dùng khóa `(job_id, visit_number, device_id)`, liên kết lượt và thiết bị kho. Chứng từ xuất có thể trống với serial cũ đã tháo. Chỉ mục duy nhất trên `receipt_movement_id` liên kết một chứng từ thực nhận với một dòng. Người nhận, giờ nhận và trạng thái sau kiểm nằm trên movement, bằng chứng ở dòng kê.

`20261208202431_Mf03FollowUpMaterialNeeds` thêm `service_visit_needs`, khóa `(job_id, visit_number, product_id)`, FK đến lượt và SKU, số lượng dương. Khi xếp chuyến, Backend kiểm số dư hiện hành cho từng SKU. Lượng giữ và xuất từ phiếu mới thuộc lượt tiếp. Hai migration chặn hạ schema khi đã có dữ liệu chuyến hoặc nhu cầu liên quan. [Luồng MF03-35](../business/MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-35)

# B9.1.3 — Xác nhận vị trí lắp đặt

Migration `20261204160833_B913FieldPlacementConfirmation` cho phép bỏ cặp tọa độ trên `installation_device_setups` khi setup là gateway cấp Farm. Cấu hình Zone và UAV vẫn cần cả hai tọa độ. Thêm `ConfirmedByUserId` nullable với khóa ngoại RESTRICT, dùng `ConfiguredAt` làm thời điểm xác nhận. Dữ liệu cũ giữ nguyên vị trí và thời điểm. Người xác nhận cũ để null nếu trước đó chưa được lưu.

Từ TrimUnusedEntityFields, bảng lỗi không lưu khóa điểm. Bảo trì vẫn sao chép ProposedPointKey của setup khi thay thiết bị. Setup đã giải phóng giữ vị trí và khóa điểm trước đó. Khóa điểm chỉ tham chiếu phương án AE bất biến trong ngữ cảnh dòng phương án. Downgrade về schema bắt buộc tọa độ không tự điền tọa độ giả cho gateway đã có setup không tọa độ.

Migration `20261204170639_B913InstallationGatewayConfigurations` thêm `installation_gateway_configurations` để lưu các phiên bản cấu hình, quan hệ với công việc/registration/setup gateway, JSON cấu hình, hash, người lưu, thời điểm thay thế và ACK nhận của từng gateway. Mỗi registration trong một công việc có tối đa một bản chưa bị thay thế. Ràng buộc identity hiện cho phép setup Zone chưa có Node/Gateway/UAV khi chưa đánh dấu FunctionalCheck, để lưu vị trí cảm biến trước khi gắn Node. Dữ liệu cũ được giữ nguyên. Rollback schema cũ cần xử lý các setup vị trí còn chưa gắn Node trước khi đưa lại ràng buộc ban đầu.

Migration `20261204173637_B913InstallationDriverCatalog` thêm `DriverCode` và `SensorBoardCode` nullable vào `inventory_device_types`. Hai trường thuộc SKU và để null trên dữ liệu legacy. `HardwareInvalidatedAt` trong `installation_gateway_configurations` giữ mốc mất hiệu lực do sửa profile SKU. Hai mốc ACK cũ tiếp tục tồn tại trong lịch sử. Payload JSON có `sensorBoardCode` và một `signalPin` trên mỗi sensor, còn tọa độ từng serial tiếp tục lưu trong `installation_device_setups`. Migration bổ sung ba mã loại đo chuẩn nếu còn thiếu, giữ các định nghĩa đã có. Downgrade giữ các mã đo để bảo toàn liên kết kênh và lịch sử dữ liệu.

Câu SQL seed ba mã loại đo kết thúc bằng dấu chấm phẩy để script EF có thể chạy trực tiếp bằng `psql`. Giữ nguyên ID migration và các giá trị seed đã áp dụng.
## B9.3.1 — Lưu trữ lần kiểm thử lắp đặt

Migration `20261204195214_B931InstallationTestAttempts` thêm bảng `installation_test_attempts` với khóa ngoại RESTRICT đến công việc, Farm và người thực hiện. Cặp `InstallationJobId` và `Number` là duy nhất. `ExecutionId` cũng là duy nhất. Bảng lưu mốc chuẩn bị, bắt đầu và kết thúc chuyến bay, trạng thái, deadline đồng bộ có chỉ mục, snapshot và nhật ký đồng bộ dạng JSONB cùng trường kết quả nullable. Tầng lưu trữ khóa dòng khi cập nhật lifecycle. JSON lưu dấu thời gian bắt đầu lịch sử từng yêu cầu để giữ nguyên deadline qua lần tải lại. Migration chỉ thêm cấu trúc lưu trữ mới.

Slice 3 bổ sung `tripId` và mảng `remediations` tương thích ngược trong `ResultsJson`. Mỗi thao tác lưu request ID, serial, người thực hiện, thời điểm UTC, lý do, nội dung sửa, ảnh tùy chọn và ID/hash cấu hình gốc. Thao tác thay thế và chuyển trạng thái kho dùng chung transaction với nhật ký lần thử. Cấu hình sau thay thế được lưu theo version/hash hiện có và xuất hiện trong snapshot lần thử mới. Không cần migration.

Slice 4 mở rộng `InstallationReport.FieldSnapshotJson` với dữ liệu chuyến công tác lúc gửi, Farm, các lần kiểm thử, lần làm căn cứ và lịch sử xử lý. Các trường mới là tùy chọn khi đọc JSON lịch sử. Không cần migration hoặc backfill. Nghiệm thu mới chỉ chiếu dữ liệu đã duyệt từ snapshot.

Warehouse return reuses `installation_stock_serials.ReleasedAt` and `stock_movements`. The trip milestone and the serial changes are committed in one transaction. Outstanding serials remain unreleased. `WaitingRepair` is persisted through the existing string status mapping, which does not require a schema change.

## B9.4.1 — Tenant review and document revocation

Migration `B941RentalTenantReview` adds nullable `electronic_rentals.TenantProfileJson` and revocation timestamp, actor ID and reason on `rental_documents`. The existing document version key and PDF hashes remain intact. The contact record is separate from login credentials and the approved financial snapshot.

Migration `B941RentalVideoPolicyVersion` records `rental_terms_versions.VideoPolicyVersion`. Existing versions retain policy 0. Terms saved after this change use policy 1. Existing issued document content, hashes and signatures stay in the original records.

## IoT Phase 5 — Driver Catalog additive storage

Migration `20261204232855_SensorDriverCatalog` adds only `driver_manifest_releases`, `sensor_driver_definitions`, `gateway_driver_reports`, `driver_catalog_audits`. Integer identity keys, snake_case columns, JSONB static metadata/audit snapshots and server timestamps. Releases are unique by board+firmware; definitions by release+driverCode; latest reports by reporting gateway+source gateway+board. Restrictive FKs preserve users/gateways/releases with history. Status/revision have check constraints. No existing table/column, seed or data conversion; no application database was migrated.

Migration `20261217024051_SystemDriverPublisher` makes `driver_manifest_releases.published_by_user_id` nullable while retaining its restrictive FK. Check `ck_driver_release_publisher` allows a null actor only for the exact pinned ESP8266 board, firmware, source and hash. Startup records one system audit and both driver definitions atomically. Downgrade refuses to discard or reassign system history.

Published metadata is immutable; lifecycle is per release entry, reports remain untrusted and history is append-only. All writes use a transaction and catalog advisory lock; duplicate requests do not create duplicate rows/audits. No down-migration on a populated deployment without a reviewed archival plan: EF Down drops only these new feature tables. See [contract and trust model](../devices/DRIVER_CATALOG.md).
# Phase 7 — Inventory firmware binding (05/12/2026)

Migration `20261205115333_InventoryFirmwareDriver` thêm nullable `inventory_device_types."FirmwareDriverId"`, index và FK đến `sensor_driver_definitions.id` với ON DELETE RESTRICT. Đây là liên kết ở SKU; bảng serial `inventory_devices` giữ nguyên và kế thừa qua ProductId. Dữ liệu cũ giữ NULL, không seed/backfill/đổi DriverCode. Mã driver, board và phiên bản được đọc qua bản định nghĩa/release đã phát hành; không sao chép sang serial. Migration chỉ được chạy trong PostgreSQL test cô lập khi triển khai Phase 7, chưa áp dụng DB ứng dụng.

Migration `20261215043350_MobileFarmUav` nới `ck_installation_setup_coordinates` cho cặp di động cấp Farm. Giữ nguyên dữ liệu và ràng buộc tọa độ Zone. Trước khi rollback phải kiểm tra các setup UAV không có tọa độ vì ràng buộc cũ không chấp nhận chúng.

## IoT Phase 9 — Desired configuration history

Bảng mới `sensor_configuration_revisions` lưu JSONB/hash/version theo job + Sensor Gateway setup; FK Restrict tới job/setup/node/actor, unique job/setup/version. Không sửa schema hoặc ownership hiện hành; migration additive `20261205235812_DynamicSensorConfiguration`. Xem [hợp đồng](../devices/DYNAMIC_SENSOR_CONFIGURATION.md).

## IoT Phase 10 — Provisioning audit

Migration `20261206054604_SecureSensorProvisioning` chỉ thêm `sensor_provisioning_receipts`. FK RESTRICT tới configuration/gateway/sensor gateway/node; version/hash, status APPLIED/ERROR, errorCode allowlist và acknowledgedAt UTC được lưu cùng actor gateway. Unique(configuration_id,gateway_id,status,error_code) chống receipt trùng. Check constraint bắt buộc version dương, APPLIED không error và ERROR có error. Không backfill/seed, không đổi desired revision, legacy config/ACK, registration, channels hoặc dữ liệu đo. Chỉ chạy migration trên PostgreSQL test cô lập trong tác vụ này. Chi tiết [protocol](../devices/PROVISIONING_PROTOCOL.md).

## B9.4.2 — Rental payment lifecycle metadata

B942RentalPaymentLifecycle adds the cancellation/retrieval snapshot to electronic_rentals, the opt-in non-payment clause flag to rental_terms_versions and one-time expiry/late-payment notification markers to payos_transactions. Existing term versions default to no forfeiture clause. The rental stores at most one pending retrieval snapshot and references the original signed document and installed serials.


`B942CheckoutRecovery` adds nullable timestamps `device_proposals.deposit_configuration_failed_at` and `electronic_rentals.BalanceConfigurationFailedAt`. These record a checkout configuration failure without inserting a provider transaction. Approved proposals and recorded acceptances are the durable sources for identifying a missing first attempt. Reserved orders retain their existing identifiers for PayOS reconciliation.

## B9.7 — Electronic rental renewals

Migration `20261207100000_B97ElectronicRentalRenewals` adds `rental_renewals`, `rental_renewal_reminders` and the nullable unique `payos_transactions.RentalRenewalId` foreign key. The payment constraint binds `RENTAL_RENEWAL` to a single request and excludes links to other payment targets.

Each request links to the electronic rental and Zone term and stores actor, old end, requested months/days, quote JSON/version/hash, approval, consent, deadline, issue, completion and appendix PDF/hash. The state/end index supports expiry processing. A filtered unique index prevents competing active renewal requests on a Zone. Work affecting the shared Farm term is serialized under the electronic rental row lock. Reminder deduplication uses `(RentalZoneId, EndsAt, RecipientId)`.

Completion updates the current Zone end and the maximum Farm end and appends a contract history event. The old end and the confirmed start preserve any lapse for time-based device entitlement. Signed PDFs, original snapshots and prior device history stay in their original records.

## B9.4.3 — Account email and MF01 incidents

Migration `20261205201656_B943AccountEmailDelivery` adds nullable `notifications.email_kind` (`varchar(32)`). `ACCOUNT_SETUP` and `PASSWORD_RECOVERY` have their own delivery handling. Existing generic notifications keep a null discriminator. The worker claims due setup notices using row locks and `SKIP LOCKED`, sets `SENDING` with a deadline in `next_email_attempt_at` and writes the result to the existing status, attempt count, sent timestamp and short error fields. Interrupted account sends past their deadline become `FAILED`. Rollback marks pending and sending account notices `FAILED` before removing the discriminator.

Account creation saves the initial password hash, one-time setup token hash and setup notice in the same transaction. The notice stores only delivery metadata and generic subject/body. It does not carry the raw link, recovery code or initial password. The recovery request queue is in memory. When a worker issues a code, it locks the user, replaces the reset hash and expiry, and records a `PASSWORD_RECOVERY` notice in `SENDING` in the same transaction. The hourly issuance limit counts recent recovery notices, including failed deliveries.

Migration `20261205213059_B943SixDigitRecovery` adds nullable `users.recovery_code_failures` and `recovery_failure_window_started_at`, and required `recovery_window_failures` with default 0. The per-code field starts at 0 for a numeric code and stays null for setup links or legacy long tokens so they remain readable through their original expiry. The reset hash is account-bound for numeric codes. Successful reset or authenticated change locks the user, replaces the password hash, increments the existing password version, clears reset credentials and revokes existing refresh tokens in one transaction.

Migration `20261206125533_B943Mf01DeviceIncidents` adds nullable `device_incidents.electronic_rental_id`, `installation_setup_id` and `installed_zone_id`. Each new reference is indexed and uses a restricted FK. An electronic incident requires both the electronic rental and installation setup, may carry a Zone, and has no legacy assignment. Legacy or unidentified-device incidents keep all three new references null.

`service_jobs.rental_device_assignment_id` becomes nullable. A service job requires either the legacy assignment or an incident, through which an MF01 job resolves its equipment and contract. `service_plans.old_assignment_id` becomes nullable for in-place plans. A plan targeting a replacement sensor, UAV or gateway still requires the old assignment. Existing assignments and reports remain linked. Downgrade is blocked while electronic-rental incidents exist because that history cannot be represented by the earlier schema.

## MF03 incident intake metadata

Migration `20261208044809_Mf03IncidentIntakeMetadata` adds six optional columns to `device_incidents`. Existing rows retain NULL in all six.

| Column | PostgreSQL type | Purpose |
|---|---|---|
| `reported_zone_id` | integer | Zone where the reporter observed the symptom. Indexed FK to `zones.id` with `ON DELETE RESTRICT`. Equipment location remains in `installed_zone_id`. |
| `detected_at` | timestamptz | Time of observation supplied by the reporter. The server records receipt in `reported_at`. |
| `symptom_code` | varchar(32) | Symptom category. |
| `reported_impact` | varchar(1000) | Operational impact described by the reporter. |
| `client_request_id` | varchar(100) | Opaque client key scoped to the reporter. |
| `payload_hash` | varchar(64) | Uppercase hexadecimal SHA-256 digest of the normalized submission for a keyed report. Unkeyed reports store null. [API comparison rules](../api/API.md#retrying-an-incident-report) |

The unique index on `(reporter_id, client_request_id)` covers rows with a non-null key. Different reporters may use the same key. The full reporter index and `ck_device_incidents_equipment_source` continue to serve historical records. A downgrade locks the table and refuses to drop the columns if any of them contains data. MF03-04 owns Farm/Zone validation and the API fields. MF03-05 owns retry responses and payload comparison.

## B9.4.4 — Inventory workbook imports

### Inventory Phase 1 — quantity serial allocation

Migration `20261208054005_InventoryQuantitySerials` adds `inventory_devices.batch_key` as a nullable stored generated text column (`NULLIF(UPPER(BTRIM("BatchCode")), '')`) and index `(ProductId, batch_key)`. It is an EF shadow property so existing inventory device JSON is unchanged. Text avoids truncating historical Unicode case expansions; new automatic batch input is separately validated. Original BatchCode and DeviceCode values remain untouched, including null/blank legacy batches.

`inventory_serial_counters` has composite PK `(product_id, batch_key)`, Restrict FK to inventory_device_types.Id, unique `prefix` (max116), and bigint `last_sequence >= 0`. It is a high-water record, not a stock balance. Numeric suffixes are seeded from existing globally occupied serials for unambiguous metadata pairs, including Retired; nonnumeric suffixes are ignored and values above bigint saturate to its maximum so allocation fails safely. Ambiguous prefixes are left unclaimed and refused at allocation rather than changing historical records. There is no COUNT+1 or string MAX sequence.

All import writes take transaction advisory lock `(47344,1)` before the existing firmware advisory lock and sorted SKU row locks. The allocator only runs inside this transaction. This common lock serializes counter creation/update, so a second counter row-lock protocol is unnecessary. Unique serial/prefix constraints are the final database safeguards. Legacy imports advance matching counters even when their batch metadata is absent; Quantity imports reserve and save counters with receipt/devices/movements. Failure rolls back the whole import. No rental/installation tables, states or formulas change.

Apply with the repository EF tooling after backup and deployment review. Only isolated PostgreSQL test databases are used during development; the application database is not migrated automatically by this task. Down drops the new index/computed key/counter table, not old inventory rows; nevertheless it loses allocation high-water history. Do not downgrade a live system that has used automatic serials without an explicit reconciliation/rollback plan. An older application may run against the additive schema, but resume the new allocator only after reconciling imports made by that older version.

### Existing workbook schema

Migration `20261206145950_B944InventoryThreeSheet` adds `inventory_categories` with an identity key, unique normalized `code` (64 characters) and `name` (200 characters). `inventory_device_types.category_id` is nullable with an indexed restricted FK. `description` is nullable and bounded to 2,000 characters. The hardware driver and board columns remain on the SKU from `20261204173637_B913InstallationDriverCatalog`. Serial rows reference the SKU and retain their individual import date, price and stock history. Existing SKU and serial rows persist.

`stock_imports.code` has a unique index and is nullable for manual or historical imports. `stock_imports.workbook_hash` stores the SHA-256 of uploaded bytes and has a nonunique index because one workbook can create several receipts. Confirmation uses a database transaction and locks relevant SKUs, checks for receipts with the same file hash, and inserts new category, SKU, receipt, `Available` serial and stock movement rows atomically. Existing SKU metadata is reused, with category assignment allowed for a previously uncategorized SKU. Downgrade removes the workbook fields and catalog categories while leaving legacy inventory, receipts, serials and movements in their existing tables.

## B9.5 — Crop conversion result and soil driver code

`20261206194525_B95CropConversionSettlement` adds versioned `crop_conversion_settlements` with an accepted-estimate reference, optional installation acceptance, immutable JSON/hash, Owner consent and a separate PDF. It extends the execution deadline index and adds a distinct PayOS transaction source with a partial unique index for open or succeeded attempts. CropFlex allocation records the amount released from a partly used hold. Installed serials can reference the approved crop estimate through their stock report/job and record their effective date. Pending crop nodes/channels are quarantined until settlement. The migration supplies empty stock holds for accepted field-work conversions with no new equipment.

`20261206191635_B95CropConversionResult` adds a nullable execution deadline, exception reason, result snapshot/hash, publishing actor/time and completion actor/time to `crop_conversions`. User references use restricted FKs. The deadline index covers the two accepted branches and the pending Owner confirmation state. Status changes lock the Zone. Each no-work conversion publishes one immutable result based on the accepted version. Its completion determines current crop without rewriting the original survey, signed rental or installation history. Downgrade is blocked when result or exception history exists.

`20261207090000_NormalizeSoilMoistureDriverCode` is a data-only migration on `inventory_device_types."DriverCode"` from `SOIL_MOISTURE_ANALOG` to `SOIL_MOISTURE`. The inverse restores the old code for rollback. Configuration payloads and consultation snapshots are compared with the alias in application logic and retain their historical bytes. Measurement code, signal type, board profile and pin validation retain their existing contracts.

## B9.8 · Equipment retrieval per rental Zone

`20261207110000_B98RentalZoneRetrieval` adds `rental_zone_retrievals` for electronic rental, Farm, owner, schedule, lifecycle and concurrency revision. `rental_retrieval_items` references the exact installation setup and Zone, with a partial unique index for an open obligation on each setup. `rental_retrieval_events` stores the actor, timestamp, revision and evidence with a unique key per revision. The existing `installation_trips` table accepts either an installation job or a retrieval source. Its in-transit technician uniqueness applies across both.

`missions.rental_retrieval_id` can link a technical Mission to its retrieval. The link uses a restricted FK. Inspection records reference the existing `stock_movements` table and preserve the installation, rental, renewal, configuration and measurement histories. The migration runs after B9.7 and prevents downgrade when retrieval history exists.

`20261207113000_B98RetrievalFlightRevisit` adds the active trip reference, backfills it for existing retrievals and changes the trip uniqueness to retrieval plus visit number. A subsequent visit preserves the original on-site removal, HQ return and stock obligations. Downgrade is blocked once a repeat visit exists.

## B9.9 · MF01 installation follow-up scope

`20261207120000_Mf01ReturnVisitScope` adds `installation_trips."SupplementSourceReportId"` as a nullable unique reference to the approved incomplete report. Shortages per approved line, Zone and SKU remain in the report's `FieldSnapshotJson`. Later report revisions leave the previous snapshot intact. `installation_device_faults."ReportedByUserId"` stores a restricted reference to the reporting technician. `installation_stock_serials."FieldUnavailableAt"` records an unaccounted serial so a later visit cannot select it as usable. Older rows keep null values and remain readable. Downgrade is blocked once these columns contain history.

Quantity and serial approvals reuse the installation stock report, rental stock hold and inventory movement tables. B9.5 and B9.6 reuse their stored documents and document hashes.

### B9.11 · Field calendar and declined supplement quote

The shared schedule check acquires a PostgreSQL transaction advisory lock per employee and uses Vietnam dates before querying `installation_jobs`, `installation_trips`, retrievals, onsite consultation schedules and `service_jobs`. User row locks continue to protect role checks. The in-transit unique index on `installation_trips` continues to apply. Overnight warnings are ordinary web `notifications`, keyed during the worker transaction by recipient, source trip, affected job and appointment. The worker preserves the underlying schedules and trip milestones.

Migration `20261207031659_B911RentalSupplementDecline` adds the nullable actor FK, timestamp and reason for a decline on `rental_supplement_quotes`. It also preserves the first observed webhook timestamp on `payos_transactions`, separately from the provider payment time and most recent verification time. Historical rows keep nulls for events that were never captured. Requests with verified nonpayment can close `Cancelled` and leave the existing partial unique index for open supplements. Stock and payment evidence remains linked when the request needs reconciliation.

### MF03-16 · Service material requests

Migration `20261208093208_Mf03ServiceMaterials` adds five tables. All references to jobs, catalog entries, inventory devices and users restrict deletion.

| Table | Identity and purpose |
|---|---|
| `service_material_requests` | Stable request ID, service job, client submission key unique within the job, current status and concurrency revision. |
| `service_material_versions` | Primary key `(request_id, version)`. Each submission records its reason, submitting user and time. |
| `service_material_lines` | One row per product per submission version, with a strictly positive quantity. |
| `service_material_decisions` | One quantity decision and one issue decision per version. Each records the reviewer, time and outcome. Returning a version requires a note. |
| `service_material_serials` | Each selection references the exact version and product line, inventory device and selecting user. An inventory device may have one unreleased service claim at a time. Releasing it retains the selection history. |

`stock_movements.service_material_serial_id` is optional. Its composite FK includes the existing device ID so a service movement can only name the selected device. A partial unique index permits one `Issued` movement per service selection. A movement can have an installation source, a service source or neither. The migration does not update existing stock rows. Downgrade requires empty service request history. [Migration](../../src/FarmMonitoring.Infrastructure/Persistence/Migrations/20261208093208_Mf03ServiceMaterials.cs) · [Migration and constraint tests](../../tests/FarmMonitoring.IntegrationTests/Maintenance/ServiceMaterialMigrationTests.cs)

### MF03-20 · Service material dispositions

`service_material_dispositions` records the terminal cancellation or first reconciliation flag per request. Its primary key is the request ID. The row records the kind, acting user, server time and reason. Closing and reassignment share the job lock used by stock issue. Cancelled requests cease contributing to held quantities. Issued requests retain their movement links and device history. A pending serial list returned on reassignment uses the existing versioned issue decision.

On upgrade, requests on already closed jobs with a recorded closing action use that action's actor and time. The migration releases unissued selections and flags issued requests for physical reconciliation. Downgrade is guarded once disposition history exists. [Migration](../../src/FarmMonitoring.Infrastructure/Persistence/Migrations/20261208101253_Mf03MaterialDisposition.cs)

## Master Phase 1 — receipt replay

Migration 20261214090757_InventoryReceiptReplay adds nullable request_id (uuid), request_hash (varchar 64) and a filtered unique index ux_stock_import_actor_request on ActorId and request_id. SHA-256 covers the typed request before expansion. The existing ActorId index remains. Legacy rows have NULL keys. No backfill, renumbering or change to inventory_serial_counters. Batch reports read the existing ProductId and generated batch_key. No manufacturer or batch table is required.

Apply with the reviewed deployment process before rolling out API then UI. For rollback restore UI first and preserve the columns, indexes and recorded keys. An older API cannot protect replays. Do not automatically downgrade or retry uncertain submissions through an old API.

## Master Phase 2 — allocation history

No schema change. A new initial QuantityApproved report based on a confirmed hold records HoldId, TechnicianId, SubmittedAt, ReviewedAt and no human ReviewedById. EntriesJson stores the ordered proposalLineId, typeId, zoneId, scope and quantity snapshot, source CONFIRMED_HOLD and empty serial arrays. Only the later physical report claims devices. Existing versions and separate MF03 tables remain intact. A status edit cannot release an issued or claimed device.

## Lịch sử tái cấp phát

Migration 20261218112700_ApproveGatewayRedeployment thêm cột RedeploymentApprovedAt kiểu timestamp with time zone cho rental_retrieval_items. Giá trị NULL kể cả trên hồ sơ cũ có nghĩa chưa duyệt. Ghi thời điểm cùng phiên bản và lịch sử thao tác approve-redeployment trong một transaction. Lần lắp mới giữ Gateway theo serial, tạo SensorNode và đăng ký mới cho ESP. Không sửa các bản ghi đo, khóa Pi hoặc quan hệ lịch sử của lần lắp cũ.

## Phiên ghép nối Raspberry Pi

Migration 20261218115652_AddPiPairing tạo gateway_pairings, tham chiếu gateways và gateway_credentials. Chỉ mục duy nhất có điều kiện cho phép một phiên chưa đóng trên mỗi Gateway. Phiên quá hạn không sử dụng được và được đóng khi tạo phiên thay thế. Lưu số sê-ri, người tạo, người duyệt, thời gian, hash của vé hoặc bằng chứng và salt giao khóa. Không lưu vé, proof hoặc khóa API dạng rõ. Khi hủy hoặc hoàn tất, xóa vật liệu xác thực tạm của phiên. Ghi khóa vào gateway_credentials và đóng phiên trong cùng giao dịch với khóa dòng Gateway. Tạo khóa thủ công trước đó làm phiên không còn đủ điều kiện kích hoạt. Không thay đổi credential hiện có.

### Auto Discovery của Pi

Migration \`20261220003110_AddPiDiscovery\` bổ sung bảng \`pi_discoveries\` sau AddPiPairing. Khóa chính là fingerprint SHA-256 của khóa công khai, chỉ mục SeenAt hỗ trợ tìm bo trực tuyến. Lưu challenge dùng một lần, hash của proof, thông tin bo, thời điểm, mã nhận diện ngắn hạn và phạm vi Admin/Gateway. Không lưu khóa riêng, proof thô hoặc API key dạng rõ. FK PairingId trỏ đến gateway_pairings khi duyệt. Giao dịch dùng khóa theo fingerprint, theo Gateway và sê-ri bo khi duyệt để đồng bộ với ghép bằng tệp. Tối đa 512 dòng chưa cấp khóa. Khi nhận fingerprint mới, loại các dòng chờ có challenge quá hạn hơn 5 phút và không còn phiên hiệu lực. Dòng đã giao khóa giữ liên kết để chặn dùng lại fingerprint đã cấp khóa. Không đổi dữ liệu Gateway đang dùng.

### Lưu trạng thái khóa khi ghép lại Pi

Migration `20261220011442_AddPiRePairing` thêm hai cột nullable `PreviousCredentialId` và `PreviousCredentialActive` vào `pi_discoveries` và `gateway_pairings`. FK trỏ về `gateway_credentials.id` dùng RESTRICT. Không cập nhật dữ liệu đã lưu. Lượt nhận diện ghi lại khóa hiện hành hoặc bản ghi thu hồi gần nhất. Phiên được duyệt giữ hai giá trị này để đối chiếu khi giao và xác nhận khóa. Phiên mới lưu ID khóa thay thế vào CredentialId sau khi kích hoạt. Khóa dòng Gateway đồng bộ với cấp, đổi và thu hồi thủ công. Giữ chỉ mục duy nhất cho khóa hoạt động và lịch sử ghép cũ.

## Dấu thời gian liên lạc ESP8266

Migration `20261222144039_EspRegistrationPresence` thêm ba cột nullable `EspLastSeenAt`, `EspFirmwareVersion` và `EspChipId` trên `gateway_sensor_registrations`. Không điền dữ liệu giả cho liên kết cũ. Pi chỉ cập nhật báo cáo mới hơn trên đúng đăng ký còn hiệu lực, khóa hàng trong giao dịch để đối soát với thu hồi. Đăng ký mới có trạng thái độc lập. Không sao chép bí mật hoặc số đo vào các cột này.

## Rà soát dữ liệu và nâng cấp TrimUnusedEntityFields

1. Quản trị cơ sở dữ liệu xác minh đúng môi trường, sao lưu có kiểm tra khôi phục và dừng mọi phiên bản ứng dụng cũ có thể đọc hoặc ghi các cột bên dưới. Chọn thời điểm ít tải vì thao tác kiểm tra cần khóa độc quyền bốn bảng.
2. Chạy migration sau EspRegistrationPresence trong giao dịch EF mặc định. Không tắt giao dịch khi chạy SQL. Migration kiểm tra refresh_tokens.created_by_ip, refresh_tokens.revoked_by_ip, roles.description, sync_batches.error_message và installation_device_faults."ProposedPointKey". Bất kỳ giá trị khác NULL nào, kể cả chuỗi rỗng, đều chặn toàn bộ bước này. Giữ dữ liệu, điều tra nguồn ghi và hoãn triển khai đến khi có phương án xử lý được duyệt.
3. Khi cả năm cột trống, migration chỉ bỏ năm cột này. Không sửa vai trò, quyền, lịch sử đồng bộ, khóa điểm trong setup hay dữ liệu ảnh. Nếu cần khôi phục schema, dừng ứng dụng mới và hạ về 20261222144039_EspRegistrationPresence trước khi chạy lại phiên bản cũ. Các cột được khôi phục ở dạng nullable. Trường hợp mất khóa hoặc quá thời gian chờ, kiểm tra lịch sử EF trước khi chạy lại.

### Kiểm kê dữ liệu hết hạn

Quản trị viên dùng tài khoản có quyền đọc và mốc thời gian đã được duyệt với scripts/Review-Retention.sql. Ví dụ chạy trên database thử đã chọn bằng biến môi trường libpq.

    psql -X -v ON_ERROR_STOP=1 -v cutoff=2025-01-01T00:00:00Z -f scripts/Review-Retention.sql

Mốc tương lai cho valid_cutoff=false. Báo cáo đếm token hết hạn và đã qua mốc thu hồi nếu có, tách mọi mắt xích thay thế khỏi token độc lập. Với video, chỉ đếm phần tải dở chưa có video hoàn tất khi dịch vụ cùng nhiệm vụ đã đóng, nghiệm thu đã ghi trước mốc và không còn tải lên. Thiếu lịch sử thì giữ ngoài danh sách. Dung lượng là tổng byte nội dung các phần, chưa tính chi phí lưu trữ. Script chỉ đọc, không cấp quyền xóa hoặc đặt thời hạn lưu. Nếu hết thời gian truy vấn, chạy lại ngoài giờ cao điểm.

## RS-01 · Nhật ký điều phối MF01

Migration bổ sung `20261231082155_Mf01ScheduleEvents` tạo `mf01_schedule_events`. Kế hoạch chính thức vẫn nằm trong site_visit_proposals, installation_jobs, installation_trips và rental_zone_retrievals. Không tạo bản sao lịch hoặc sửa migration cũ.

- Khóa tài nguyên gồm Kind và ResourceId. TripId nhận diện chuyến khi có. Revision gắn bản nghiệp vụ. Id sự kiện thao tác mới nhất kiểm soát trường hợp revision không tăng như AE ghi nhận khách từ chối. Source khác null dành cho cảnh báo tự động, có chỉ mục duy nhất theo tài nguyên, revision, action, source.
- PreviousAt, AppointmentAt, At dùng thời điểm UTC. ActorId có thể trống khi worker thực hiện. PreviousEmployeeId, EmployeeId, ResponsibleId, ResumeStatus phân biệt người cũ, người được giao, người giữ hàng và trạng thái cần khôi phục sau khi nhận. Không đổi chủ thể lịch sử của chứng từ kho.
- Đã thử Up, Down và Up trên PostgreSQL cách ly. Down xóa bảng mới. Nếu đã phát sinh sự kiện, phải dừng ghi, sao lưu và đối chiếu cả phân công, kho và thanh toán trước khi khôi phục bản đồng bộ. Không chạy Down trực tiếp trên dữ liệu thật. Không chạy ứng dụng cũ ghi vào các nhiệm vụ đang chuyển trách nhiệm.
