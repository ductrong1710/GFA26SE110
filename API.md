# API.md

### Rental / MF-03 integration — 2026-12-01

- New proposal `rentalMonths` accepts integers 1–12 (400 otherwise). Existing signed records are not rewritten.
- Maintenance schedule responses add `isRentalManaged`, nullable `intervalMonths` (3 for rental schedules) and nullable `reminderAt` (next due minus 7 days). `intervalDays` remains for legacy/supplementary schedules; it is not the recurrence rule for rental-managed schedules.
- Rental schedules are created on activation and reconciled for existing ACTIVE rentals by the rental monitoring worker. Their scope and cadence cannot be edited/disabled through schedule endpoints (422); contract status and duration determine eligibility.
- At the reminder threshold the existing worker creates an UNASSIGNED service job per device, an occurrence containing the actual maintenance `dueAt`, and notifications for Admin and the linked Owner. Assignment/acceptance APIs remain unchanged. The due date is also included in the initial job history and notification in Vietnam time.
- No new public worker-trigger endpoint is introduced. Existing manual schedule APIs remain for explicitly supplementary inspections.

### MF-03 route startup correction — 2026-11-17

The in-progress supply decision endpoints keep their public URLs:
`POST /api/service-jobs/{jobId}/supply-requests/{requestId}/review`, `/receive`, `/return`.
The internal route parameter is `operation`, explicitly bound from the route; MVC's
reserved `action` parameter must not be used with the operation constraint.
This correction does not change authorization, request DTOs, or supply workflow rules.
Workflow verification is still pending; a successful API build alone is not evidence of completion.

The dated phase-checkpoint sections preserve implementation history. Their statements about work pending at that checkpoint must be read with the subsequent workflow sections and the current verification table in [Current functional evidence](docs/superpowers/plans/2026-11-04-srs-current-evidence.md). The current code includes installation reports and approval, rental activation and scope, service plans and replacement, maintenance scheduling, crop support and crop seasons.

### External consultation dossier — 2026-11-03

- `POST /api/installation-dossiers/{proposalId}/submit` (assigned FarmEngineer):
  `{ expectedRevision, note, bills: [{contentType,dataBase64}], customer: {fullName,email} }`.
  Requires the latest proposal to have both plan and deposit confirmations already recorded. Submission preserves their actors, timestamps and references. Requires 1–5 valid
  JPEG/PNG bills (2 MiB each). For an unlinked lead, stores the proposed owner name and email for Admin review.
  `customer` may be omitted for an already linked authorized owner/farm. No online
  payment or customer confirmation occurs. New accounts use an unknown random
  password; the customer sets one through the existing password recovery flow.
- `GET /api/installation-dossiers` (Admin, standard paging/search): pending complete
  dossiers, with customer and farm information; no date window hides old pending work.
- `POST /api/installation-dossiers/{proposalId}/review` (Admin):
  `{expectedRevision,approve,note}`. Approval atomically provisions the eligible owner and farm if needed and creates one APPROVED installation
  request and returns `installationRequestId`; assign through the existing jobs API.
  Return preserves the old bill and requires a new proposal revision before resubmission.
- Proposal detail includes `depositBills`, `dossierSubmittedAt`, `dossierReviewNote`;
  installation request detail also exposes authenticated `depositBills`.
- Legacy `.../submit-installation` returns 409 with the new endpoint; it cannot bypass
  the bill/review requirement. Old plan/deposit confirmation APIs remain readable/
  callable for compatibility but are not required by the new flow or shown in FE.


### Operational workflow revision — 2026-11-03 (supersedes older claim/paper/replacement descriptions)

See `BE_FLOW_CHANGES_2026-11-03.txt` for exact payloads and FE migration notes.
New authenticated `/api/operations` endpoints: `calendar`, `available-technicians`,
`dashboard`, `consultation-requests`, `device-history`,
`{installation|service}/{jobId}/installed-devices`, `service-jobs/{id}/plans` (GET/POST),
`service-plans/{id}/review` and `/execute` (POST). Calendar is Admin/global or
Technician/self; dashboard/history/availability/review are Admin-only. Leads also
permit active Engineers. Plans and installed equipment require current job context.
Periods are `[from,to)` and at most 366 days. Availability appointments max 24h.
Assignment payloads add optional `scheduledEndAt` (default start +2h), cross-type
conflicts include 30-minute travel buffer; Admin may reassign an eligible open job.

Homepage device content supports a monthly rental price (`estimatedMonthlyRentVnd`); device entries no longer accept or return replacement pricing. The separate `COMPONENT` resource retains `replacementPriceVnd` for the service-job spare-component workflow. Published entries expose `priceRevision` for proposal price snapshots.
Proposal lines require a published rental `publicContentId`; responses retain price
revision/name/monthly-price snapshots. Engineer surveys no longer capture age or
installation position. The first recorded survey/follow-up can establish context
without a separate claim. The new lead list/dashboard expose no claim/shift KPI.

Installation reports require `paperwork.contract` and `.handover` image arrays;
optional `.bills`, `.paperContractNumber`, and `completedAt`. The linked owner must confirm the submitted handover before Admin approval. Successful final approval creates a rental
atomically with a suggested start at midnight UTC+7 after handover. Admin may activate a due draft immediately, or schedule it via `POST /api/rental-contracts/{id}/confirm-start` with `expectedRevision`, `startAt` and `note`. Confirming a start recalculates the end using the agreed number of calendar months. The worker activates due drafts only after a recorded Admin confirmation. Detail adds `priceLines`, initial-period `totalRentVnd`, `paperworkJson`.

Device incidents accept a null assignment with required `farmId`; no serial/photo
required. Admin must identify a current assignment before creating its service job.
Immediate `/replacements` now rejects with 409. Create a plan (published price lines,
quantity, warranty reason and optional typed device target), Admin review, then
execute with signed paper agreement and old/new device images for a physical
exchange. Service reports require `signedHandover` and an EXECUTED plan. After the linked owner confirms operation, final Admin
approval alone applies equipment changes and closes the job atomically. Plan actions
use the job's `expectedRevision`, not a separate plan revision. No online signature,
stock mutation, payment processing or accounting is introduced.

### Operational dashboard summary

`GET /api/dashboard/overview?farmId={id}` additionally returns `operations`: `openInstallations`, `openMaintenance`, `openRepairs`, `activeRentals`, `expiringRentals`, `expiredRentals`, `warningDays`, `activeSeasons`, and `recentCultivation` (up to five `{id, seasonId, seasonName, date, type, description}` entries ordered by activity date then ID). Existing overview fields are unchanged. Counts are computed in the same repeatable-read snapshot as device/alert/mission totals. Owner results require current farm membership and the linked owner identity; Admin can view all or filter to one farm. Expiring contracts use the configured `RentalExpiration:WarningDays`; dates and status are evaluated on the server. Missing cultivation data returns an empty array, never estimated activities or harvest values.

## Cancel a manually claimed, never-started flight test

Admin-only `POST /api/gateways/{gatewayId}/flight-tests/{id}/cancel` accepts
`{ "reason": "Manually claimed; never started", "confirmAircraftGrounded": true, "confirmNeverStarted": true }`.
The confirmations mean the aircraft is physically grounded and no firmware is
executing this test or has issued a takeoff command. This endpoint is not a landing command.
Reason is required, max 60 characters, with no control characters.
QUEUED, CLAIMED and EXPIRED tests without flight evidence can become CANCELLED.
Recovery and completed/failed results cannot be overwritten. Retrying CANCELLED
is idempotent. The response uses the existing flight-test envelope. Cancellation
releases reservations, preserves existing telemetry, and records administrator ID
and reason in `errorCode` (`ADMIN_CANCELLED:<userId>:<reason>`) with server `reportedAt`.

Reservation conflicts return HTTP 409 with a `message` identifying visible blocking
missions (ID, name, status, matched UAV/gateway IDs and planned window in UTC).
Active flight tests include ID/status for administrators and their assigned device.
Other users receive a generic flight-test reservation notice. Inaccessible-farm
mission details are redacted; reservations still block the operation. At most ten
mission and ten flight-test details are included, with an additional-reservations notice.

## Gateway heartbeat

`POST /api/device/gateways/{gatewayId}/heartbeat` requires `X-Gateway-Code` and
`X-Api-Key`. No request body is required. Returns HTTP 200 with
`{ "success": true, "data": { "gatewayId": 1, "status": "ONLINE", "lastSeenAt": "<UTC server time>" }, "message": null }`.
Missing/invalid/revoked credentials or inactive gateways return 401; a route ID
different from the authenticated gateway returns 403. Heartbeats remain allowed
while equipment is reserved; they never change assignments or flight state.

Gateway catalog/detail and device reports derive `status` from `isActive` and
`lastSeenAt`: ONLINE through 90 seconds after contact, otherwise OFFLINE.
Sync and telemetry also refresh contact. Gateway metadata writes no longer accept
client-provided `lastSeenAt` as evidence of contact. No database migration is needed.

## 1. API Standard

Base URL:

```text
/api
```

Protocol:

```text
HTTPS
```

Content type:

```text
application/json
```

Authentication:

```text
Human endpoints:
JWT Bearer Access Token

Gateway/device endpoints:
Device Authentication: X-Api-Key + X-Gateway-Code (both required; human JWTs are not device credentials)
```

Do not expose EF entities directly.

---

## 2. Standard Success Response

For simple operations:

```json
{
  "success": true,
  "data": {},
  "message": null
}
```

For collection/list APIs:

```json
{
  "success": true,
  "data": [],
  "pagination": {
    "page": 1,
    "pageSize": 20,
    "totalItems": 100,
    "totalPages": 5
  }
}
```

---

## 3. Standard Error Response

```json
{
  "success": false,
  "message": "Validation failed.",
  "errors": [
    {
      "field": "name",
      "message": "Name is required."
    }
  ],
  "traceId": "..."
}
```

---

## 4. Authentication

Login accepts only `email` and `password`; no role selection is accepted as part of authentication. Roles are loaded from the database and returned in the JWT, login response and `/api/auth/me`. Active users with correct passwords and any of the three supported roles can authenticate. Accounts with no supported role are denied login/refresh/me until an administrator assigns one.

CreateUser rejects `FarmAdministrator`, including mixed-role requests; it accepts `FarmOwner` and `FarmEngineer`. SetRoles retains the three supported role names. Both require unique roles and reject unknown or deprecated names. Existing email/password validation remains in effect.

### POST `/api/auth/login`

Request:

```json
{
  "email": "admin@example.com",
  "password": "..."
}
```

Response:

```json
{
  "success": true,
  "data": {
    "accessToken": "...",
    "refreshToken": "...",
    "expiresIn": 900,
    "user": {
      "id": 1,
      "fullName": "Admin",
      "email": "admin@example.com",
      "roles": ["FarmAdministrator"]
    }
  }
}
```

---

### POST `/api/auth/refresh`

Request:

```json
{
  "refreshToken": "..."
}
```

Behavior:

- verify token
- verify not expired/revoked
- rotate refresh token
- revoke old refresh token
- return new token pair

---

### POST `/api/auth/logout`

Revoke current refresh token/session.

Auth required.

### Password recovery and change

| Endpoint | Authentication | JSON body |
|---|---|---|
| POST `/api/auth/forgot-password` | Public | `{"email":"owner@example.com"}` |
| POST `/api/auth/reset-password` | Public | `{"token":"<token from email>","newPassword":"<12–1024 characters>"}` |
| POST `/api/auth/change-password` | Bearer JWT | `{"currentPassword":"<current password>","newPassword":"<12–1024 characters>"}` |

Successful responses use the standard `success/data/message` envelope with HTTP 200. Forgot-password queues the address without looking up the account or waiting for SMTP; it always returns the same message for eligible, unknown, inactive, throttled accounts and failed email delivery. It never returns the token. Invalid input, an invalid/expired/used reset token or an incorrect current password returns 400; missing/revoked authentication returns 401.

The background queue holds at most 100 addresses in memory. A server restart drops unprocessed requests; overload also drops requests with the same generic response. Users can request again if an email does not arrive. No raw reset token is stored in a queue/database/log. Delivery failures and queue overload emit generic operational warnings without account or token details.

Reset tokens are random, single-use, expire after 15 minutes and are delivered as a token in a plain-text email. A later eligible request replaces the previous token. At most one email is attempted per account per 60 seconds. No password is changed by requesting a token. SMTP must be configured using the existing `Email:Enabled`, `Host`, `Port`, `FromAddress`, `EnableSsl`, `Username`, `Password` settings; `TimeoutSeconds` bounds delivery. Disabled or unavailable SMTP does not expose account existence in the public response. Credentials belong in environment variables/user secrets.

Successful reset/change revokes all existing refresh tokens, invalidates previously issued access JWTs, and invalidates outstanding reset tokens. The user must sign in again. Each authenticated request checks the JWT password version against the account. Pre-migration tokens are version zero and remain valid until a password change or their normal expiry.

`POST /api/users` returns 400 if `roles` includes `FarmAdministrator`, even alongside another role. Existing administrator accounts, administrator seeding and the separate role-update endpoint retain their existing behavior.

---

## 5. User Management

Role:

```text
FarmAdministrator
```

Endpoints:

```text
GET    /api/users
GET    /api/users/{id}
POST   /api/users
PUT    /api/users/{id}
PATCH  /api/users/{id}/status
PUT    /api/users/{id}/roles
```

`PUT /api/users/{id}` is administrator-only and accepts `email`, `fullName`,
and optional `roles`. When supplied, `roles` must contain exactly one
supported non-administrator role; profile and role changes are saved together.
Omitting `roles` leaves current roles unchanged. The separate role endpoint
remains administrator-only for its existing role-management behavior.

Admin-created user passwords must be 6-1024 characters. Password reset and
change endpoints retain their separate 12-character minimum.

---

## 6. Farm Management

### Farms

```text
GET    /api/farms
GET    /api/farms/{id}
POST   /api/farms
PUT    /api/farms/{id}
PATCH  /api/farms/{id}/status
```

### Farm members (FarmAdministrator only)

```text
GET    /api/farms/{farmId}/members?page=1&pageSize=20&search=...
POST   /api/farms/{farmId}/members
DELETE /api/farms/{farmId}/members/{userId}
```

POST body: `{ "userId": 3 }`. Returns 201 with the standard data envelope; GET returns a paginated envelope. Member data contains `userId`, `email`, `fullName`, `roles`, `assignedAt` (UTC), never password/token material. DELETE returns 204 and removes only the assignment. Duplicate assignment is 409; missing farm/user/assignment is 404; inactive, roleless or administrator target is 422. Non-admin callers get 403 and cannot assign themselves.

GET farms automatically scopes non-admin results. GET/PUT/status and zone endpoints authorize the relevant farm; an existing unassigned farm returns 403, nonexistent farm returns 404. Owner POST farms creates its assignment transactionally; Engineer POST remains forbidden.

### Zones

```text
GET    /api/farms/{farmId}/zones
POST   /api/farms/{farmId}/zones
GET    /api/zones/{id}
PUT    /api/zones/{id}
```

---

## 7. Sensor Management

Endpoints:

```text
GET    /api/sensor-nodes
GET    /api/sensor-nodes/{id}
POST   /api/sensor-nodes
PUT    /api/sensor-nodes/{id}
PATCH  /api/sensor-nodes/{id}/status

GET    /api/sensor-types
POST   /api/sensor-types

GET    /api/sensor-nodes/{sensorNodeId}/channels
POST   /api/sensor-nodes/{sensorNodeId}/channels
PUT    /api/sensor-channels/{id}

GET    /api/sensor-channels/{id}/threshold
PUT    /api/sensor-channels/{id}/threshold
```

---

## 8. Sensor Data

### GET `/api/sensor-readings`

Suggested query:

```text
sensorNodeId
sensorChannelId
farmId
zoneId
missionId
from
to
page
pageSize
```

Example:

```text
GET /api/sensor-readings?sensorChannelId=12&from=2026-09-01T00:00:00Z&to=2026-09-18T00:00:00Z
```

---

### GET `/api/sensor-nodes/{id}/latest`

Returns latest value for every channel on the node.

---

### GET `/api/sensor-channels/{id}/history`

Returns historical readings.

---

### GET `/api/zones/compare`

Example:

```text
GET /api/zones/compare?zoneIds=1,2&sensorTypeId=3&from=...&to=...
```

Supports the requirement to compare environmental conditions between zones.

---

## 9. UAV Management

```text
GET    /api/uavs
GET    /api/uavs/{id}
POST   /api/uavs
PUT    /api/uavs/{id}
PATCH  /api/uavs/{id}/status
```

---

## 10. Gateway Management

```text
GET    /api/gateways
GET    /api/gateways/{id}
POST   /api/gateways
PUT    /api/gateways/{id}
PATCH  /api/gateways/{id}/status
POST   /api/gateways/{id}/assign-uav
```

---

## 11. Mission APIs

### GET `/api/missions`

Filters:

```text
farmId
uavId
gatewayId
status
scheduledFrom
scheduledTo
page
pageSize
```

---

### GET `/api/missions/{id}`

Returns:

- mission info
- farm
- assigned UAV
- assigned gateway
- targets
- waypoints
- current status
- progress summary

---

### POST `/api/missions`

Role:

```text
FarmOwner (ManageMissions)
```

Example request:

```json
{
  "name": "Morning collection - Farm A",
  "farmId": 1,
  "uavId": 2,
  "gatewayId": 3,
  "scheduledStartAt": "2026-09-20T01:00:00Z",
  "sensorNodeIds": [10, 11, 12],
  "targetAssignments": [
    { "sensorNodeId": 10, "waypointSequenceNo": 1, "sequenceNo": 1 },
    { "sensorNodeId": 11, "waypointSequenceNo": 2, "sequenceNo": 2 },
    { "sensorNodeId": 12, "waypointSequenceNo": 2, "sequenceNo": 3 }
  ],
  "waypoints": [
    {
      "sequenceNo": 1,
      "latitude": 10.1234567,
      "longitude": 106.1234567,
      "altitudeM": 10
    },
    {
      "sequenceNo": 2,
      "latitude": 10.1235000,
      "longitude": 106.1236000,
      "altitudeM": 10
    }
  ]
}
```

Rules:

- farm must exist
- selected sensors must belong to the selected farm
- assigned UAV/gateway must be active
- waypoint sequence must be unique
- scheduled time cannot violate system scheduling rules

---

### PUT `/api/missions/{id}`

Allowed only before mission starts.

Do not allow editing completed/failed/cancelled mission structure.

---

### POST `/api/missions/{id}/schedule`

Request:

```json
{
  "scheduledStartAt": "2026-09-20T01:00:00Z"
}
```

Moves mission to `SCHEDULED` when valid.

---

### POST `/api/missions/{id}/start`

Moves valid mission to:

```text
RUNNING
```

The endpoint records tracking status. It does not directly send low-level flight-control commands unless a later project phase explicitly adds such an integration.

---

### POST `/api/missions/{id}/complete`

Request:

```json
{
  "operatorNotes": "Mission completed successfully."
}
```

---

### POST `/api/missions/{id}/fail`

```json
{
  "failureReason": "Gateway lost communication.",
  "operatorNotes": "Returned UAV manually."
}
```

---

### POST `/api/missions/{id}/cancel`

Valid only when mission is not terminal.

---

### PATCH `/api/missions/{id}/status`

Use only if manual status update is required by operator workflow.

Request:

```json
{
  "status": "RUNNING",
  "note": "Mission started manually."
}
```

Business rules still validate transition.

---

### GET `/api/missions/{id}/results`

Returns:

```json
{
  "success": true,
  "data": {
    "missionId": 100,
    "status": "COMPLETED",
    "totalTargets": 5,
    "successfulTargets": 4,
    "failedTargets": 1,
    "targets": []
  }
}
```

---

### GET `/api/missions/{id}/waypoints`

Returns route/waypoint plan.

---

### GET `/api/missions/{id}/logs`

Returns operational history.

---

## 12. Collection Attempt APIs

```text
GET /api/missions/{missionId}/collection-attempts
```

Gateway/internal API may create attempt data through sync payload rather than a public human endpoint.

---

## 13. Telemetry APIs

### POST `/api/device/telemetry`

Device-authenticated.

Example:

```json
{
  "missionId": 100,
  "uavId": 2,
  "gatewayId": 3,
  "recordedAt": "2026-09-20T01:05:00Z",
  "latitude": 10.1234567,
  "longitude": 106.1234567,
  "altitudeM": 12.4,
  "batteryPercent": 74,
  "currentWaypointNo": 2,
  "flightStatus": "AUTO"
}
```

Telemetry is optional and stored when available.

---

### GET `/api/missions/{id}/telemetry/latest`

Returns latest mission telemetry.

---

### GET `/api/missions/{id}/telemetry`

Returns historical telemetry.

---

## 14. Gateway Offline Sync API

### POST `/api/device/gateways/{gatewayId}/sync`

Device-authenticated.

Example request:

```json
{
  "batchKey": "gw3-20260920-000001",
  "missionId": 100,
  "records": [
    {
      "sensorNodeCode": "SN-001",
      "channelCode": "temperature",
      "sourceRecordKey": "SN-001-temperature-1726794300",
      "value": 31.5,
      "measuredAt": "2026-09-20T01:04:00Z",
      "collectedAt": "2026-09-20T01:05:10Z"
    }
  ],
  "collectionResults": [
    {
      "sensorNodeId": 10,
      "status": "SUCCESS",
      "attemptNo": 1,
      "recordsReceived": 1
    }
  ]
}
```

Server behavior:

1. authenticate gateway
2. verify batch
3. detect already-processed `batchKey`
4. validate each record
5. prevent duplicates using `sourceRecordKey`
6. save accepted readings
7. save collection results
8. evaluate alerts
9. return per-record outcome

Example response:

```json
{
  "success": true,
  "data": {
    "batchKey": "gw3-20260920-000001",
    "accepted": 1,
    "duplicates": 0,
    "rejected": 0,
    "records": [
      {
        "sourceRecordKey": "SN-001-temperature-1726794300",
        "status": "ACCEPTED",
        "error": null
      }
    ]
  }
}
```

The endpoint MUST be idempotent.

---

## 15. Alerts

### GET `/api/alerts`

Filters:

```text
status
severity
alertType
farmId
zoneId
sensorNodeId
gatewayId
missionId
from
to
```

---

### GET `/api/alerts/{id}`

Returns alert plus handling history.

---

### POST `/api/alerts/{id}/acknowledge`

```json
{
  "note": "Operator is checking the sensor."
}
```

---

### POST `/api/alerts/{id}/notes`

Adds handling note without closing alert.

---

### POST `/api/alerts/{id}/close`

```json
{
  "note": "Issue resolved."
}
```

---

## 16. Notification APIs

```text
GET   /api/notifications
PATCH /api/notifications/{id}/read
```

Email sending is backend-driven based on alert/notification rules.

---

## 17. Dashboard

### GET `/api/dashboard/overview`

`operations.recentOwnedSeasonIds` contains up to two season IDs owned by the caller within the authorized farm filter, most recently created first. The Owner dashboard passes these IDs to `GET /api/crop-seasons/compare` to display recorded results. The array may contain fewer than two IDs.

For administrators, `history` contains daily event counts over the current UTC day and the preceding 29 days, through the time of the request. Each row contains `date`, `category` and `count`. Categories are `ALERT_OPENED`, `MISSION_{terminal status}`, and `{INSTALLATION|MAINTENANCE|REPAIR}_{job action}`. Only recorded events appear, ordered by date and category. The optional farm filter applies to every category. Owners receive no administrative history.


Example response data:

```json
{
  "farms": 1,
  "sensorNodes": {
    "total": 20,
    "online": 18,
    "offline": 2
  },
  "gateways": {
    "total": 2,
    "online": 1,
    "offline": 1
  },
  "missions": {
    "scheduled": 2,
    "running": 1,
    "failed": 0
  },
  "alerts": {
    "open": 3,
    "critical": 1
  }
}
```

---

## 18. Reports

Suggested endpoints:

```text
GET /api/reports/sensor-data
GET /api/reports/devices
GET /api/reports/alerts
GET /api/reports/missions
```

Possible formats:

```text
JSON initially
CSV optional
PDF optional if required by report deliverables
```

---

## 19. HTTP Status Code Rules

```text
200 OK
201 Created
204 No Content

400 Bad Request
401 Unauthorized
403 Forbidden
404 Not Found
409 Conflict
422 Unprocessable Entity

500 Internal Server Error
```

Examples:

```text
409:
duplicate device code
invalid current-state conflict
sync batch already processed with conflicting payload

422:
valid JSON but business rule failed
```

---

## 20. Authorization Matrix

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

---

## 21. API Base Route Rule

All public endpoints must start at:

```text
/api
```

Do NOT add a version segment such as:

```text
/api/v1
/api/v2
```

unless the project explicitly decides to introduce API versioning later.

Current examples:

```text
/api/auth/login
/api/farms
/api/sensor-nodes
/api/missions
/api/alerts
```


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

### Farm filters on aggregates

`GET /api/dashboard/overview` and `GET /api/reports/devices` also accept optional `farmId`. Existing sensor/mission/alert reports retain their farm/date/pagination filters. Explicit unauthorized farmId returns 403; absent farmId aggregates only assigned farms for Owner. Device reports associate UAV/gateway equipment via current rental assignments. Engineer/Technician general report access is denied.

## Device mission execution

Web users create and schedule through the existing human mission endpoints.
`MissionRequest.targetAssignments` contains `sensorNodeId`, `waypointSequenceNo`
and `sequenceNo`. IDs and sequences must be positive; sensor IDs and target
sequences must be unique. The waypoint sequence must exist in the submitted
waypoints. Multiple different sensors may share a waypoint.

`sensorNodeIds` is deprecated for scheduled plans, but remains supported for
legacy drafts. It may be omitted when assignments are supplied. If both fields
are supplied, their sensor ID sets must match exactly (including empty arrays).
Scheduling/starting requires every target to be mapped to this mission's
waypoint, and active sensors in the mission farm. Old unmapped drafts/scheduled
plans must be updated with explicit assignments before scheduling/starting.
Mappings are stored using the existing `MissionTarget.WaypointId`; nothing is
inferred from array position, sensor ID or coordinates. PUT replaces the plan,
including mappings, transactionally.

All endpoints below require **both** `X-Gateway-Code` and `X-Api-Key` through the
existing DeviceKey authentication scheme. Human JWT alone returns 401. Route
gateway ID must equal the authenticated `gateway_id` claim; the mission must
belong to that gateway. Mismatches return 403. Missing missions return 404.
Inactive/unrecognized gateway credentials return 401 at authentication; a
gateway deactivated during a write is rejected by the service with 403.

Base route: `/api/device/gateways/{gatewayId}/missions`

| Method and suffix | Behavior |
| --- | --- |
| GET `next` | At most one assigned SCHEDULED mission, ordered by scheduledStartAt then id ascending; no due-time filter. HTTP 200 with data=null if absent. |
| POST `{missionId}/downloaded` | Acknowledge only after gateway validation, verified local persistence. Requires SCHEDULED; status remains SCHEDULED. One gateway-origin DOWNLOADED log, even on concurrent retries. |
| POST `{missionId}/start` | SCHEDULED -> RUNNING, sets startedAt; shared resource, mapping, schedule and overlap checks. Already RUNNING returns success without changing timestamps/logs. |
| POST `{missionId}/complete` | RUNNING -> COMPLETED only with nonempty targets and no PENDING target; sets completedAt. Already COMPLETED is a successful retry. |
| POST `{missionId}/fail` | RUNNING -> FAILED; required nonblank failureReason, optional note. Sets failureReason/completedAt, raises existing MISSION_ERROR alert. Already FAILED succeeds only with the same trimmed reason; different reason is 409. |
| POST `{missionId}/cancel` | Existing PENDING/SCHEDULED/RUNNING -> CANCELLED semantics; optional reason. Already CANCELLED succeeds without rewriting original reason/log. Reports a locally handled physical abort, never controls motors. |

Downloaded/start/complete require no JSON body. Fail body:
`{"failureReason":"SENSOR_TIMEOUT","note":"Sensor SENSOR-002 was not discovered."}`.
Cancel body: `{"reason":"Operator aborted mission."}` (or `{}`).
Action text is bounded to 10,000 characters by existing action validation.
Invalid input is 400, invalid transition/incompatible retry is 409, and failed
resource/target-completion business rules are 422. Retrying a different terminal
action cannot reopen or overwrite a terminal mission.

Next response (only device-facing plan data; DeviceCode comes from SensorNode):

```json
{
  "success": true,
  "data": {
    "id": 15, "name": "FARM-MISSION-001", "status": "SCHEDULED",
    "gatewayId": 1, "uavId": 1,
    "scheduledStartAt": "2026-10-09T01:00:00Z",
    "scheduledEndAt": "2026-10-09T01:30:00Z",
    "waypoints": [{"id":100,"sequenceNo":1,"latitude":null,"longitude":null,
      "localX":0.5,"localY":0,"altitudeM":0.35,"actionType":"COLLECT","plannedHoldSeconds":10}],
    "targets": [{"id":22,"sensorNodeId":5,"deviceCode":"SENSOR-001",
      "waypointId":100,"waypointSequenceNo":1,"sequenceNo":1,"status":"PENDING"}]
  },
  "message": null
}
```

Action responses are HTTP 200 with standard envelope:

```json
{"success":true,"data":{"id":15,"status":"RUNNING","startedAt":"2026-10-09T01:00:00Z","completedAt":null,"failureReason":null},"message":null}
```

Required gateway workflow: pull -> validate/persist/verify -> downloaded ACK ->
local START -> await backend start success -> switch STA to Tello -> execute
offline -> safely land -> reconnect Internet -> existing `/sync` with missionId,
readings and collectionResults -> inspect per-item outcomes/retry failures ->
complete/fail/cancel. Download is not flight authorization. Backend cannot verify
LittleFS persistence or physical landing; those are gateway responsibilities.

Both GPS and local coordinates remain supported. AltitudeM is checked for
nonnegative supported storage range; no backend 0.40 m ceiling exists. ESP32
enforces its configurable ceiling and rejects plans incompatible with Tello.
Device responses never expose API keys, hashes, Wi-Fi secrets or human JWTs.

### PowerShell examples

Use a provisioned gateway and mission ID. The create/schedule request is sent
separately using a human account. Execute each next step only after the prior
response and corresponding local persistence/flight/sync operation succeed.

```powershell
$base = 'https://localhost:5001/api'
$gatewayId = 1
$missionId = 15
$headers = @{ 'X-Gateway-Code' = 'GATEWAY-001'; 'X-Api-Key' = $env:GATEWAY_API_KEY }
$root = "$base/device/gateways/$gatewayId/missions"
Invoke-RestMethod "$root/next" -Headers $headers
# After verified local persistence:
Invoke-RestMethod "$root/$missionId/downloaded" -Method Post -Headers $headers
# After explicit local START, while still online:
Invoke-RestMethod "$root/$missionId/start" -Method Post -Headers $headers
# After local flight, safe landing and reconnection; sync.json uses existing contract:
Invoke-RestMethod "$base/device/gateways/$gatewayId/sync" -Method Post -Headers $headers -ContentType 'application/json' -InFile .\sync.json
# Choose one terminal outcome after processing sync acknowledgements:
Invoke-RestMethod "$root/$missionId/complete" -Method Post -Headers $headers
# Alternatives to complete:
# Invoke-RestMethod "$root/$missionId/fail" -Method Post -Headers $headers -ContentType 'application/json' -Body '{"failureReason":"SENSOR_TIMEOUT","note":"Sensor unavailable"}'
# Invoke-RestMethod "$root/$missionId/cancel" -Method Post -Headers $headers -ContentType 'application/json' -Body '{"reason":"Operator aborted mission."}'
```

There is no generic `/result` endpoint or fingerprint acknowledgement in this
contract. Existing ESP32 firmware needs a subsequent integration update to use
the envelope, downloaded/start gates, mission-associated sync and these terminal
endpoints. This backend task does not change firmware or validate physical flight.

## Gateway credential management

All four routes require JWT Bearer and the existing **ManageDevices** policy (FarmAdministrator). Responses use the usual `{ data: ... }` envelope and `Cache-Control: no-store`. DeviceKey credentials cannot call these human routes.

| Method | Route | Result |
|---|---|---|
| POST | /api/gateways/{gatewayId}/credential | 201, one-time credential |
| POST | /api/gateways/{gatewayId}/credential/rotate | 200, one-time replacement credential |
| DELETE | /api/gateways/{gatewayId}/credential | 204, idempotent soft revocation |
| GET | /api/gateways/{gatewayId}/credential/status | 200, metadata only |

No request body is required. Issuance returns `{ gatewayId, gatewayCode, apiKey, createdAt }`. The raw `apiKey` appears only in this create/rotate response and must be copied immediately. There is no key-retrieval endpoint. Status returns `{ gatewayId, gatewayCode, hasCredential, isActive, createdAt, lastUsedAt, revokedAt, keyPrefix }`; dates/prefix are null before first issuance. `hasCredential` includes revoked history; `isActive` also requires an active gateway. Status never contains `apiKey` or `keyHash`.

Missing gateway: 404. Create/rotate on inactive gateway: 422. Create while a credential is active: 409. Rotate without an active credential: 409 (create instead). Revoke works on inactive gateways and is idempotent. Creating again after revocation is supported. Concurrent changes are serialized and cannot leave multiple active credentials.

Device authentication still uses `X-Gateway-Code` and `X-Api-Key` with the **DeviceKey** scheme for all existing `/api/device/...` routes. It now reads only database credentials; old `DeviceAuthentication:Credentials` configuration no longer authenticates. Use the management API/UI to provision each physical gateway after migration. Successful authentication updates `lastUsedAt`; invalid keys do not. Revocation/rotation takes effect for subsequent authentication immediately, with no cached key/configuration fallback. Human JWT alone never substitutes for the two device headers.

ESP32 sync request (body must follow the existing sync contract):

```http
POST /api/device/gateways/{gatewayId}/sync
X-Gateway-Code: GW-ESP32-01
X-Api-Key: <one-time generated API key>
Content-Type: application/json
```
# Admin gateway/UAV flight tests

`POST /api/gateways/{gatewayId}/flight-tests` accepts `{ "requestKey": "unique-client-key" }`
and returns HTTP 202 with the normal `success/data` envelope. Only a current active
`FarmAdministrator` may create or read tests. `GET /api/gateways/{gatewayId}/flight-tests/{id}`
returns status and connection/flight evidence. Repeating a request key for that gateway
returns the original test, including after completion/expiry; use a new key for a new test.
The gateway must have an assigned active UAV. Equipment reserved by a scheduled/running
mission or another active flight test cannot be used. Target100cm and hold3000ms are fixed.

Device-only routes require `X-Gateway-Code` and `X-Api-Key`, with route identity matching
the authenticated gateway. Human JWTs cannot substitute:

- `GET /api/device/gateways/{gatewayId}/flight-tests/next`: data is null or a queued command.
- `POST /api/device/gateways/{gatewayId}/flight-tests/{id}/claim`: claims an unexpired command.
- `POST /api/device/gateways/{gatewayId}/flight-tests/{id}/result`: reports
  `{status,gatewayConnected,uavConnected,landed,takeoffAttempted,observedAltitudeCm,heldMs,errorCode}`.

Command/response data includes `id,gatewayId,uavId,status,altitudeCm,holdMs,expiresAt` and
nullable result fields. Results are idempotent only for identical evidence. COMPLETED
requires takeoffAttempted, both connections, landed=true, altitude97..103cm, heldMs>=3000,
and errorCode=null. FAILED after a takeoff requires confirmed landing; otherwise report
RECOVERY_REQUIRED. A pre-takeoff interrupted claim may report FAILED with takeoffAttempted=false,
zero altitude/hold and an error code even if the claim did not reach the backend.
Queued commands expire after120seconds. Claimed/recovery commands never auto-requeue or
auto-release reservations. See [setup and hardware boundaries](docs/FLIGHT_TEST_RUNBOOK.md).

## Geographic Farm and Zone boundaries

FarmRequest/ZoneRequest and their responses accept a nullable `boundary` GeoJSON object:
`{"type":"Polygon","coordinates":[[[106,10],[107,10],[107,11],[106,11],[106,10]]]}`.
Coordinates use longitude then latitude. One exterior ring is supported; holes and non-Polygon geometries are rejected. An unclosed input ring is closed before storage. At least three distinct vertices, valid coordinate ranges, non-zero area and no self-intersections are required (400 on invalid input).

POST/PUT and list/detail responses retain existing center fields. When boundary is supplied the server calculates the vertex centroid (same as Turf.centroid), overriding supplied center values. Null/omitted boundary retains the legacy center-only representation; PUT with null/omitted boundary clears a prior boundary. The frontend always sends its current boundary explicitly.

A Zone with a boundary must be covered by its parent Farm boundary, including shared edges. Without a parent boundary, containment cannot be checked. Updating a Farm boundary also validates existing Zone boundaries. Existing role and farm-access policies are unchanged.
# Tello mission compatibility

Mission schedule and start operations apply the ESP32 `mission_flight` contract when the assigned UAV's `model` contains `Tello` (case insensitive). Draft plans may remain incomplete. Unsupported ready plans return 422:

- 1–16 waypoints and 1–8 explicitly mapped targets.
- `localX` and `localY` are required meters relative to the takeoff origin, within ±100m, at whole-centimeter precision. GPS-only plans are rejected; no GPS conversion is performed.
- `altitudeM` is required, 0.8–1.2m with whole-centimeter precision; nominal takeoff/mission altitude is 1m.
- Actions are normalized to `MOVE`, `HOLD`, or `COLLECT`; `WAIT` and `COLLECT_SENSOR` are accepted aliases. Missing action defaults to `MOVE`. `plannedHoldSeconds` is 0–30, default 0.
- Targets must map to `COLLECT` waypoints, and each `COLLECT` waypoint must have at least one target.
- Each nonzero X/Y axis displacement must be at least 0.2m. The route includes automatic return to local origin at the final waypoint altitude. The 128-step capacity includes one altitude step and one waypoint marker per waypoint plus all outbound/return axis movements, split into segments up to 1m (short remainders are redistributed).

Device `POST /api/device/gateways/{gatewayId}/missions/{id}/start` requires an existing `DOWNLOADED` acknowledgment for Tello missions; otherwise it returns 409. A repeat `/downloaded` during `RUNNING` succeeds only when the same gateway already has a download log, returns the current state and creates no log. Terminal missions reject `/downloaded`. Existing response envelopes and generic UAV planning behavior remain unchanged.

Human `/api/missions/{id}/start` returns 409 for Tello missions. Use scheduled launch
approval or start locally on the assigned gateway, which acknowledges RUNNING before switching Wi-Fi.
Changing status manually would otherwise remove the mission from the scheduled
download queue without commanding the aircraft.

## Scheduled mission launch
Human GET `/api/missions/{id}/launch` requires ReadFarmData plus mission-farm access.
POST `/api/missions/{id}/launch/approve` requires ManageMissions plus farm access;
body `{ "confirmAircraftReady": true, "confirmAreaClear": true, "planRevision": 2, "session": "<32 hex characters from launch status>" }`.
Approval requires fresh gateway readiness (30s), the displayed plan revision/session,
and time from start minus 10 minutes up to (exclusive) min(start plus 60s, scheduled end).
Device POST `/api/device/gateways/{gatewayId}/missions/{id}/launch/ready` and
`/launch/consume` require DeviceKey authentication; body `{ "session": "<random per-boot 32 hex characters>", "planRevision": 2 }`.
Readiness response includes state, planRevision, scheduledStartAt, expiresAt, readyAt,
approvedAt and session. States: WAITING_FOR_GATEWAY, AWAITING_CONFIRMATION,
WAITING_FOR_TIME, READY_TO_START, CONSUMED, MISSED, TERMINAL, UNAVAILABLE.
Only the first successful consume returns START_ACCEPTED and atomically transitions
RUNNING. Retries return CONSUMED, never another flight authorization. Expired readiness
cancels an unstarted mission and returns MISSED. Identity/role/farm denial is 401/403;
stale plans or invalid launch gates return 409; invalid confirmations/session return 400.
Mission detail and device next include planRevision. Replanning/rescheduling invalidates
readiness and approval. Local explicit device start remains supported separately.






User creation (`POST /api/users`) requires one or more distinct supported non-administrator roles in `roles`.
Missing/null, empty, duplicate or unsupported roles are rejected with HTTP 400.
The existing prohibition on creating FarmAdministrator accounts remains.


### Audit remediation: unresolved sensor records
Device sync accepts optional `unresolvedRecords` (maximum 100), each with
`sensorNodeCode`, `sourceRecordKey`, and `payload` containing the original record
object (`deviceCode`, canonical `recordId`, positive uint32 `sequence`). Original
uncertain timestamps remain unchanged. Records are stored separately from validated
channel readings and do not generate threshold alerts. `data.unresolvedRecords`
returns index/sourceRecordKey/status/error outcomes. Only ACCEPTED/DUPLICATE
acknowledges durable archival. A partial batch reconsiders rejected indexes on retry,
while accepted indexes retain their original outcome. Normal reading counts remain
in accepted/duplicates/rejected; archive outcomes are counted separately in that array.

GET `/api/sensor-nodes/{id}/unresolved-records?page=1&pageSize=20` returns a standard
paginated envelope with id, sensorNodeId, gatewayId, missionId, sourceRecordKey,
payload and receivedAt. ReadFarmData and current node-farm access are required.
The sensor detail page displays these separately as readings needing review.

Flight-test result recovery: RECOVERY_REQUIRED may resolve to FAILED only with
landed=true and uavConnected=true, keeping the original takeoffAttempted,
observedAltitudeCm, heldMs and errorCode. Completion cannot be fabricated during
recovery. Identical result retries remain idempotent.

### Updated SRS role migration (2026-10-28)

Migration `20261028065024_UpdatedOperationalRoles` adds Technician without converting legacy operator accounts. Legacy role rows and memberships remain inert audit data. Only explicit administrator assignment grants Technician. Downgrade preserves assigned Technician rows; re-upgrade is idempotent. No application database migration has been run by this task.

Engineer/Technician job context and rental-based device scoping remain pending subsequent phases; the current generic farm API intentionally denies these roles. Device credentials and sample administrator provisioning are unchanged.

### Consultation intake and follow-up (Phase 2, partial)
`POST /api/consultations` is anonymous and returns only `{ id, status }` in the data envelope. Required fields are `customerName`, `phone`, `email`, `farmLocation`, `farmArea` (hectares), `cropType`, `serviceNeed`, `content` and `preferredChannel` (`ONLINE` or `ON_SITE`). Submission persists NEW plus history and queues WEB/EMAIL notifications for administrators. The confirmed `channel` starts unset.

Administrators use `GET /api/consultations?inbox=true` for unassigned summaries. Engineers see their own work. Summaries omit contact fields. Administrators read `GET /api/consultations/{id}/assignment-candidates` for active engineers ordered by open count, including capacity and any blocking reason. `POST /api/consultations/{id}/assign` takes `{engineerId}`, transitions NEW to IN_PROGRESS, and rechecks capacity and prior returns atomically. Detail GET allows administrators and the assigned engineer. Follow-up accepts required `notes`, `contactResult`, `nextAction` from the assigned engineer.

To transfer an IN_PROGRESS case directly, the administrator sends `{engineerId,expectedEngineerId}` to the same assignment endpoint, where `expectedEngineerId` is the current assignee. A stale assignment or a pending return request returns 409. Both engineers are notified, and the transfer is recorded in history.

The assigned engineer can POST `/{id}/return-requests` with `{reason}`. The administrator reviews it at `/{id}/return-requests/review` with `{requestId,approve}`. Approval clears the assignment and blocks reassigning that case to the same engineer. Rejection retains the assignment. The assigned engineer can POST `/{id}/close` with `{status:"COMPLETED"|"CANCELLED",reason?}`. Return approval and closure are blocked while a VNPay result is unresolved.

### Farm survey revisions (Phase 2, partial)
The assigned Agricultural Engineer records a survey with POST `/api/consultations/{id}/surveys`. Body: `expectedRevision` (0 initially), `farmName`, `farmLocation`, optional `farmArea` in hectares, `monitoringNeeds`, optional `notes`, and 1–100 relational `zones`. Each zone has `name`, optional `crop`, optional `cropAgeDays`, optional `symptoms`, and required `installationLocation`. Optional unknown values stay null; zero crop age is distinct from unknown.

GET on the collection returns paged revision summaries, newest first. GET `/{surveyId}` returns a specific immutable revision. Every save appends a revision and consultation history event in one transaction. A stale expectedRevision returns 409 without overwriting history. Writes require an IN_PROGRESS consultation and its assigned active Engineer; owner identity is not inferred from a public email or phone. Admin/owner contextual survey reads, survey image uploads and linkage to an administered farm are still pending. Existing farm/zone inventory is not created or modified by recording a survey.

Implementation assumptions: survey revisions are snapshots per consultation, area uses hectares, crop age uses days, zone names are unique within a revision. These units and limits are not prescribed literally by the SRS. SRS optional survey images remain an open requirement, not represented by arbitrary external URLs.

### Consultation customer/farm binding and survey sharing
Administrator may read consultation summaries/details through the existing GET endpoints, but cannot claim work, record surveys or add engineer follow-up solely by holding the administrator role. PUT `/api/consultations/{id}/customer-farm` accepts `{ ownerId, farmId }`, requires an active FarmOwner with current membership in that farm, and appends CUSTOMER_BOUND history. Binding is only permitted during IN_PROGRESS. Repeating the same binding is idempotent; changing an existing binding returns 409 to prevent sharing earlier customer records with a different account. This one-time binding is an implementation assumption until a separately authorized correction flow is specified.

GET `/api/farms/{farmId}/survey-consultations` returns paginated linked consultation summaries; owners see only their own linked records and must retain current farm membership. GET consultation survey list/detail permits Admin, assigned Engineer, or explicitly linked Owner with current membership. Owner access does not include internal consultation contact/follow-up details and never permits survey edits. Public email/phone values grant no account or farm access. Admin performs binding in the consultation detail UI; Admin/Owner access shared surveys from the farm page.

Migration `20261028122649_ConsultationCustomerFarm` adds nullable owner/farm references with RESTRICT foreign keys and owner/farm index. Existing requests remain unbound. No application database migration was executed. Survey images and downstream proposal/deposit/installation workflows remain pending.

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

### Survey and installation image evidence
Survey creation and installation-report submission accept optional `images: [{contentType, dataBase64}]`. Supported MIME types are `image/png` and `image/jpeg`; at most five images, each at most 2 MiB decoded. Invalid encoding, mismatched signatures and excess limits return 400. These two write endpoints allow at most 20 MiB JSON bodies including base64 overhead and existing fields. Omitted/null images mean no images in the new revision.
Scoped detail responses include `images` with the same fields; list responses do not include image content. Detail access uses current survey/job permissions, with no public image URL or standalone upload. Responses disable caching. Images are saved atomically with the immutable survey/report revision; new versions do not automatically inherit evidence unless explicitly supplied.

### Rental contracts (updated SRS)
GET `/api/rental-contracts` is paginated and scoped to current Admin, linked Owner with farm membership, or the consultation's Engineer. GET `/{id}` includes assigned devices, actual installation locations, return timestamps and dated audit history; Technician has no general contract access.
Admin POST `/api/installation-jobs/{jobId}/rental-contract` accepts `{startAt,endAt,note}` after final installation approval, creating one DRAFT per job. POST `/api/rental-contracts/{id}/activate` accepts `{expectedRevision,note}` and requires the agreed period to have begun and not expired. POST `/{id}/extend` accepts `{expectedRevision,endAt,note}` for a later externally confirmed end. POST `/{id}/end` requires `{expectedRevision,note,devicesReturned:true}`; records retrieval and releases reservations. All dates are UTC. Owner handover/installation approval never activates a rental automatically.
Stale revision, wrong state and duplicate creation return 409; invalid dates/missing evidence/return confirmation return 400; inactive or unassigned farm/devices return 422. Current linked owner and active devices are checked on creation/activation/renewal. Expiration does not release devices. Ended contracts retain all history and cannot be renewed.

### Mission rental eligibility
Existing mission plan/schedule/start and launch-readiness/approval APIs now return 422 when selected UAV/gateway lacks a current assigned rental covering the mission period. Changing farm membership does not create a device assignment. Cancellation and terminal result/sync APIs remain available under existing access rules after rental expiration. Rental end returns 409 while related flight operations remain active or need recovery.

### Equipment catalog rental scope
GET `/api/uavs` and `/api/gateways` filter Owner rows before count/pagination to unreturned rental assignments linked to that owner with current farm membership. Detail endpoints reject existing but unassigned equipment with403. Admin retains full catalog access. Both list/detail add nullable `rental: {farmId,startAt,endAt,status}`; ACTIVE past end is reported EXPIRED immediately. DRAFT/EXPIRED unreturned equipment remains visible for tracking but is not eligible for missions. Returned devices remain in contract history and leave the Owner's live catalog. Device heartbeat and internal equipment lookup retain their separate authentication paths.

### Mission operational notes
`POST /api/missions/{id}/notes` accepts `{ "note": "Field observation" }` (nonblank, maximum2000 characters) and returns204. Current FarmOwner mission-management permission and farm membership are required. Appends an `OPERATIONAL_NOTE` mission log with authenticated user/time; does not replace planning notes, change status/plan revision, create collection outcomes or send flight commands. Notes may be appended to terminal missions for follow-up observations. Existing scoped/paginated mission logs expose the history. No new table or migration.

### Mission note image evidence
Mission note POST optionally accepts `images: [{ contentType, dataBase64 }]`, using the existing limit of five PNG/JPEG images, two MiB each and a20MiB request ceiling. Images and note are committed atomically. Mission log list adds `imageCount`, not image bytes. `GET /api/missions/{id}/notes/{noteId}/images` returns the evidence array under current mission read authorization, checks the note belongs to this mission, and disables response caching. Unknown/mismatched note returns404; loss of farm access returns403. Existing result counts and lifecycle are unchanged.

### Device incident intake
GET /api/device-incidents lists scoped incidents with standard pagination; GET /{id} returns evidence and reporter. POST accepts rentalDeviceAssignmentId, required description (max4000), optional missionId and optional bounded images; returns201 OPEN. Only current FarmOwner linked to the assignment contract and farm may submit; expired unreturned devices remain reportable. Returned/ENDED assignments reject new reports. Admin reads all, Owner reads linked current-farm incidents including historical returned-device reports; Technician/Engineer general access denied. Optional mission must belong to the farm and reference the affected UAV/gateway/target sensor. Evidence, report and active-admin WEB/EMAIL notifications commit atomically. Reads disable caching. No arbitrary incident status endpoint; service job processing uses the assignment and report actions below.

### Service job assignment and start
`POST /api/device-incidents/{id}/jobs` creates one service job per incident for an Administrator: type MAINTENANCE/REPAIR, active technicianId, future scheduledAt, required note<=2000, expectedRevision0. `GET /api/service-jobs` and `GET /{id}` are scoped to Admin, currently assigned Technician, or linked current FarmOwner. Detail supplies incident description/image evidence and installation location, not unrestricted farm/rental records. Engineer access denied. `POST /{id}/assignment` requires Admin and current expectedRevision, retains service type and assignment history, resets to ASSIGNED; `POST /{id}/start` requires assigned active Technician/current revision and transitions ASSIGNED->IN_PROGRESS. Assignment/reschedule notifies technician and eligible linked owner. There is no arbitrary status PATCH; reports and acceptance use the dedicated actions below.

### Independent service jobs

Administrators can reopen a CLOSED service job through `POST /api/service-jobs/{id}/assignment` with `reopen: true`, its current `expectedRevision`, a future appointment, active technician and a reason in `note`. The current device (including its replacement successor) must remain assigned under a non-ended rental. Reopening records REOPENED, sets the job to ASSIGNED and its incident to OPEN, and sends the usual assignment notifications. Earlier approved reports and replacement history remain unchanged. The technician starts work and submits a new service plan and report through the normal owner-confirmation and administrator-approval flow. `reopen` is rejected for new or non-closed jobs; ordinary reassignment cannot reopen a closed job.
Service-job list/detail `incidentId` is nullable. Jobs link directly to their original rental device assignment; farm/owner authorization and installation location come from that assignment. A job without an incident returns description `Preventive maintenance` and empty incident images. Start, reassignment, replacement, reports and acceptance work with or without an incident. Approval resolves an incident only when one is linked. The incident creation endpoint still requires an incident; independent schedule creation and due processing remain pending.

### Service result reports and review
GET `/api/service-jobs/{jobId}/reports` returns paginated version summaries; GET `/reports/{id}` returns the immutable work evidence and recorded review, under the same current service-job scope. Detail responses disable caching. POST `/reports` accepts `{expectedRevision,cause,work,components,testResults,notes,connectivityPassed,operationPassed,images?}`. Cause/work/components/notes are required and bounded to4000; use an explicit "None" for unused components. Test results are required up to2000. Both pass/fail checks must be explicitly supplied; false remains valid evidence. Images reuse the existing five PNG/JPEG images of at most2MiB each; request limit20MiB. Invalid image content rolls back the whole submission.
Only the current assigned active Technician can submit IN_PROGRESS or REWORK jobs. Submission creates a new immutable report revision and sets REPORT_SUBMITTED; it does not change physical device/rental state. POST `/confirm-operation` accepts `{expectedRevision,reportId,note}` from the linked current FarmOwner with current farm access and sets OWNER_CONFIRMED. Admin POST `/approve` with the same request requires that latest report's confirmation and passing connectivity/operation checks, then sets CLOSED. Admin POST `/return` from REPORT_SUBMITTED/OWNER_CONFIRMED sets REWORK. Decisions require a note up to2000, current job revision and latest report ID. Stale versions/transitions return409; failed-check closure returns422; unauthorized actors return403. Rework keeps the original report, images, confirmation and decision; a corrected submission requires a fresh Owner confirmation. Admin may reassign a REWORK job, resetting ASSIGNED and preserving old reports. Independent maintenance schedules remain pending; replacement actions follow below.

Service approval also updates the linked device incident status from OPEN to RESOLVED atomically. Incident list/detail expose the final status; historical evidence remains readable under current scope. Returning service work leaves the incident OPEN. No incident status-write endpoint is added.

### Physical service-device replacement
GET `/api/service-jobs/{id}/replacement-options` is paginated/searchable and limited to Admin or the currently assigned Technician. It returns `{sensorNodeId,uavId,gatewayId,code,name}` for active, same-kind equipment without live rental/allocation reservations; sensors must belong to the job's farm. Options are advisory; mutations recheck availability and flight safety.
The immediate replacement endpoint returns 409. The assigned technician proposes a replacement through `POST /api/operations/service-jobs/{jobId}/plans`. Admin reviews the plan, the technician records execution with signed evidence and submits the report, and the linked owner confirms operation. Final Admin approval applies the exchange and closes the job in one transaction. The successor allocation retains the contract and installation location. The old device is retrieved and deactivated. The job exposes its current device and ordered replacement history.

A report's nullable `replacement` identifies the most recent exchange captured by that report. An inspection after reopening can reference the same historical exchange as the prior report. Only an approved plan with a new physical target adds a replacement row. Earlier reports retain their saved references.

### Maintenance schedule administration
Admin-only `GET /api/maintenance-schedules` supports page/pageSize and policy search; `GET /{id}` returns the schedule and creator/updater metadata. `POST` creates (expectedRevision0); `PUT /{id}` edits using current expectedRevision. Body: exactly one of `rentalDeviceAssignmentId` or `deviceType` (SENSOR/GATEWAY/UAV), required policy<=2000, intervalDays1..3650, future nextDueAt, optional technicianId suggestion (must be active Technician when supplied), enabled and expectedRevision. Eligibility follows recorded replacement successors while retaining the original schedule assignment. A current successor that has been returned, an ended contract, or missing active farm/current linked Owner is ineligible. `POST /{id}/disable` takes expectedRevision, works without rescheduling an overdue date and retains all history. No hard-delete endpoint. Stale revisions return409; invalid request400; ineligible technician/assignment422; missing schedule/assignment404. Current roles are checked on every operation, including when using an older JWT. Due processing is provided by the maintenance scheduler described below; frontend management remains pending.

### Maintenance due processing
`MaintenanceScheduler:Enabled` defaults true; `IntervalSeconds` defaults60 and accepts1..86400. The hosted worker scans due enabled schedules in ID pages of50 and processes each in its own scope/transaction; a failed schedule does not stop later IDs. It creates UNASSIGNED MAINTENANCE service jobs with no technician, appointment or assignment attempt, occurrence/policy snapshots and WEB/EMAIL notifications for active Administrators (awaiting assignment) and the linked Owner. Suggested technicians receive no assignment notification. A specific assignment follows recorded replacement successors; a type schedule selects current unreturned assignments under non-ended contracts with active farm/current linked Owner. Expired unreturned equipment remains serviceable. No eligible assignment leaves the schedule overdue for Admin correction. A missing or inactive suggested Technician does not prevent due-job generation. Disable remains available without changing the date. Processing advances nextDueAt to the first future anchored interval and increments revision; UI updates must reload after worker changes. No public trigger endpoint is exposed.

### Maintenance occurrence history
Admin-only `GET /api/maintenance-schedules/{id}/occurrences` returns standard paginated history ordered by dueAt/id descending. Each row includes occurrence id, jobId, rentalDeviceAssignmentId, recorded assignment deviceCode, dueAt, createdAt, policy snapshot and current job status. Editing the schedule does not rewrite its previous occurrence policies or original assignment identities. Missing schedule404, invalid pagination400, non-Admin403. The maintenance UI displays this history with links to `/app/service-jobs?jobId={id}`; linked job reads still use the service-job authorization rules.

### MF-04 crop support (mandatory manual consultation)

All routes below are under `/api/crop-condition-reports`. Responses use `ApiResponse<T>` / `ApiPageResponse<T>`; page defaults 1/20, maximum pageSize 100. Every operation checks current active database roles, current report assignment and, for the reporter, current farm membership. General Farm/Season/Sensor/Alert/Incident permissions are unchanged.

`POST /` retains the old payload: `{farmId, zoneId?, crop, description, sensorChannelIds?, images?}`. It additionally accepts nullable `cropSeasonId` and `observedAt`. Crop is required (max 200), description max 4000, up to 50 distinct positive sensor channel IDs, existing bounded PNG/JPEG evidence rules. `observedAt` is ISO 8601 text with `Z` or an explicit offset, normalized to UTC/microsecond precision, between 1900-01-08 and server now + 5 minutes. New UI submissions require the owner's observation time; old clients may omit it. `reportedAt` always comes from the server. No historical timestamp is inferred.

When linking a season, the reporter must own it and retain membership; farm, nullable zone (including whole-farm scope) and trimmed crop must exactly match the season. Crop is copied from the season as an immutable report snapshot. Completed seasons are eligible. Wrong owner/current membership:403; missing season:404; contradictory scope/crop:422. New reports also require an active farm and same-farm/zone channels. Creates return201/NEW/revision1; history and Engineer notifications commit atomically.

`GET /` is a paged inbox, without evidence bytes. `GET /{id}` returns `cropSeasonId`, nullable `observedAt`, `linkedSeason` (id/name/crop/dates/status only, nullable if current scope no longer matches), `canReadEvidence`, `allowedActions`, `historyCount`, and the latest 20 `updates` in ascending order. Admin monitors all reports; the reporter reads with current Owner role/membership; assigned Engineer reads their reports. An unassigned Engineer can classify unclaimed NEW reports but receives empty images/sensorChannelIds/updates, no linked-season detail, and `canReadEvidence=false`. All evidence child endpoints deny that engineer with403.

| POST child route | Request | Actor / transition |
|---|---|---|
| `/{id}/claim` | No body (legacy compatible) | Active Engineer; unassigned NEW -> IN_REVIEW |
| `/{id}/assign` | `{expectedRevision, engineerId}` | Admin assigns an active FarmEngineer; unassigned NEW -> IN_REVIEW |
| `/{id}/request-information` | `{expectedRevision, content, images?}` | Assigned Engineer; IN_REVIEW -> AWAITING_INFORMATION |
| `/{id}/reply` | `{expectedRevision, content, images?}` | Reporter + current Owner/membership; AWAITING_INFORMATION -> IN_REVIEW |
| `/{id}/recommend` | `{expectedRevision, content, recommendSiteSurvey?, images?}` | Assigned Engineer; IN_REVIEW unchanged |
| `/{id}/follow-ups` | `{expectedRevision, type, content, images?, cultivationActivityId?}` | Reporter + current Owner/membership; after recommendation, or legacy RESOLVED |
| `/{id}/resolve` | `{expectedRevision, content, images?}` | Assigned Engineer; IN_REVIEW -> RESOLVED; content records outcome/reason |
| `/{id}/reopen` | `{expectedRevision, content, images?}` | Assigned Engineer; RESOLVED -> IN_REVIEW; content records reason |
| `/{id}/referrals` | `{expectedRevision, type, content, deviceIncidentId?, images?}` | Assigned Engineer requests referral; reporter links permitted incident; IN_REVIEW or AWAITING_INFORMATION unchanged |

All notes are required and <=4000 characters. `recommendSiteSurvey=true` belongs only to `recommend` (else422). Feedback types: `ACKNOWLEDGED`, `AGREED`, `QUESTION`, `ACTION_TAKEN`, `IMPROVED`, `NOT_IMPROVED`. Open-case feedback appends `FOLLOW_UP` and preserves status (does not substitute for an information reply). On RESOLVED, only NOT_IMPROVED is accepted: append `REVIEW_REQUESTED`, notify assigned Engineer and keep RESOLVED. Legacy resolved reports need no newly structured recommendation to request review. A care activity is optional; if supplied it must belong to the explicitly linked season still in the report farm/zone and owned by the reporter. Completed seasons allow feedback; feedback never requires creating a new log entry.

Assignment and claim serialize on the same report row; exactly one wins. Every new mutation requires expectedRevision (1..2147483646), increments once, appends actor/UTC history, and commits notifications in the same transaction. A retry with the old revision returns409 with no duplicate event or notification. Admin assignment records actor and `assignedEngineerId`, and notifies both reporter and assignee. Invalid state/stale revision409, invalid fields400, role/scope403, nonexistent resource404, ineligible linked resource422. UI retains entered data on error/reload and requires explicit reconciliation of a stale draft. Support actions never write season status/revision/results. `POST /api/crop-seasons/{id}/complete` remains separate.

### Report-scoped evidence and referrals

These GET children require Admin, assigned current Engineer, or reporter with current Owner role/membership. They never grant management API access:

- `/{id}/sensor-readings`: paged attached channels still in the report farm/zone, newest measuredAt/id first. Returns id/channelId/code/unit/value/measuredAt/isValid/qualityStatus. Invalid readings remain flagged; missing records return an empty page, never fabricated zero.
- `/{id}/alerts`: paged alerts opened in the window, limited to attached channels (or their node when an alert has no channel), still in the same farm/zone; no mission/device-only alerts. Includes nullable triggeredValue, type/severity/status/message/openedAt.
- `/{id}/care-activities`: paged linked-season activities, date/id descending; summary/notes/author/imageCount, with cost omitted as null. No linked season means an empty page. Only the linked season still owned by the reporter and matching farm/zone qualifies.
- `/{id}/care-activities/{activityId}/images`: existing shared evidence DTO array for that linked season; missing/out-of-scope activity404. Allows explicitly reading an activity outside the default observation window, but never outside the season.
- `/{id}/history`: full preserved history paged newest first. Events additionally expose nullable followUpType, cultivationActivityId, assignedEngineerId, referralType, deviceIncidentId. Images use existing evidence encoding.
- Existing `/{id}/crop-seasons`: assigned Engineer only; paged related season summaries by reporter/farm/optional zone, retained for compatibility. It is not a grant to every season's journal.

Readings, alerts and care activities accept `from`, `to` ISO 8601 offset timestamps together, ordered and at most31 days apart. With neither, the default is observedAt minus7 days through plus1 day (inclusive); if observedAt is null, retain all-time legacy context. Activities compare inclusive UTC calendar dates. `sensorChannelId` optionally narrows readings/alerts within attached scope; an unrelated ID yields no data. All filters execute before count/paging. UI displays the selected/default/legacy scope, labels invalid readings, and displays unknown/missing values explicitly.

Referral `type=DEVICE_INCIDENT`: Engineer records a request without incident ID. The reporter then creates the incident through existing `/api/device-incidents`, and may link its ID in another referral event. Linking reuses incident read authorization (own incident + membership), requires the same farm, and validates the current node's zone and attached channel identity when a sensor device is identifiable. Unknown-device incidents can be linked by farm. Engineer sees only the referral note and linked ID; no incident details/service job/device privileges are added.

Referral `type=UAV_VIDEO`: records need for footage with no external ID; integration is pending because this branch has mission APIs but no verified ready-video/UAV-service resource. No mission ID stands in for video, no mission/quote/payment/job is created. Manual advice remains available. AI is not implemented: OD-02 is still open, and OPT-01 is optional.

### Crop seasons
POST /api/crop-seasons creates an ACTIVE season at revision 1. Submit expectedRevision 0, farmId, optional zoneId, name and crop. Optional metadata includes areaHectares, startDate, expectedEndDate, cropAgeDays and notes. Missing values remain null. PUT /api/crop-seasons/{id} replaces the editable metadata and requires the current revision and original farm/zone. Concurrent edits at one revision have one winner. A completed season rejects edits. Writes require the recorded Owner, current membership and an active farm. GET /api/crop-seasons lists visible seasons with standard pagination. GET /api/crop-seasons/{id} returns details. Admin may monitor all seasons. Owner reads require current membership and ownership. POST /api/crop-seasons/{id}/complete accepts the current expectedRevision plus optional endDate, yieldKg, totalCostVnd, revenueVnd and notes. Only the recorded Owner with current membership can complete an active season. An actual end date before a recorded start returns 422. Successful completion advances the revision and closes the season to further edits. Unknown results remain null and supplied zero values are retained.

POST /api/crop-seasons/{id}/activities appends a dated cultivation log to an active season and returns the updated season. Send expectedRevision, date, type and description with optional costVnd, notes and images. Image limits are five JPEG/PNG files up to 2 MiB each. The activity, images and season revision are saved together. GET /api/crop-seasons/{id}/activities lists activities by date and ID descending with standard pagination and imageCount. GET /api/crop-seasons/{id}/activities/{activityId}/images returns evidence for that activity. Both reads enforce current season access, including after completion.

GET /api/crop-seasons/compare?ids=1&ids=2 returns the selected seasons in request order. A Farm Owner may select 2 through 50 distinct seasons within current farm membership. Each row includes recorded area, yield, total cost, revenue, activity counts by type, elapsed days between actual start and end dates, and revenue less total cost. Missing inputs leave the derived result null. A selection containing an inaccessible season returns 403 for the whole comparison. An unknown season returns 404.

### Public homepage content

Homepage resources have separate public endpoints: `GET /api/public-devices`, `GET /api/public-components` and `GET /api/public-contacts`. Each returns all published entries for that resource. Device images are served from `GET /api/public-devices/{id}/image`; a missing, draft or withdrawn image returns 404.

Administrators manage each category through its own API: `/api/admin/public-devices`, `/services`, `/components`, `/installations`, `/warranties`, `/maintenance` and `/returns` (each path is prefixed by `/api/admin/public-`). GET lists that category; POST creates a draft; PUT `/{id}` edits it; POST `/{id}/publish` or `/{id}/unpublish` changes visibility. Requests use the current `expectedRevision`. A category endpoint only accepts its own entries. Omitting the image retains it; set `removeImage` to remove it. A concurrent edit or repeated publication transition returns 409. Quick contacts remain managed through `/api/admin/public-contacts`.

An incident detail response includes nullable `serviceJobId`. After assignment, the Admin or the authorized Farm Owner can open that service job from the incident detail. The incident remains OPEN during repair and changes to RESOLVED when the Admin approves the owner-confirmed service report.

### Operator-confirmed mission completion

`POST /api/missions/{id}/complete` accepts optional `manualCompletion: true` together with a required nonblank `note`. The normal Farm Owner authorization, farm access and RUNNING-to-COMPLETED transition still apply. This records a human observation when collection outcomes are unavailable. A `MANUAL_COMPLETION` log retains the actor, timestamp and statement. Existing pending targets remain pending and no collection attempt, reading or successful target is synthesized.

Requests without the flag continue to require recorded outcomes for every target. The flag is invalid for other lifecycle actions or device actors. A late result is handled by the existing ingestion rules. This implementation treats the mission's terminal state as the flight outcome and its per-target result as the separately recorded collection outcome.

Mission create and edit requests accept an optional purpose of up to 2,000 characters. Mission detail returns purpose independently of operatorNotes and appended operational observations.
Mission requests also accept an optional zoneId. The zone must belong to the selected farm and contain all target sensors. Mission detail returns zone as {id, name} or null for a farm-wide plan.

### Threshold history

Administrators can read GET /api/sensor-channels/{id}/threshold/history with the standard page/pageSize query. Results contain the persisted settings, changedAt and changedByUserId, newest first. Migrated legacy snapshots have a null actor. Each successful threshold update records one immutable history row in the same transaction.

### Mission ownership on shared farms

An owner must be the recorded mission creator and a current member of its farm to read a mission, its launch state, results, telemetry or collection attempts. The same scope applies to mission filters, lists, mission reports and dashboard counts. Admin reads across owners. A device support request may only link a mission created by the reporting owner.

MF-04 season picker: GET /api/crop-seasons additionally accepts farmId, zoneId and wholeFarmOnly=true (mutually exclusive with zoneId). Owner lists are always restricted to their seasons and current membership; filters apply before pagination. An explicitly inaccessible farm or zone returns403; a missing zone returns404 and a mismatched farm/zone returns422.

## MF-01: phí di chuyển và lịch khảo sát tại vườn

Nguồn: Report 3 SRS §5.11, §5.13–5.17 (BR-001/002, FR-003–005, AT-001, OD-01); Project Register MF-01 F02/F04/F06/F08. Đối chiếu BackEnd `4f4f80d`, FrontEnd `ebf7604`, snapshot review-2 `e7438df`. Đây là khoản thu trước khảo sát, độc lập với `confirm-deposit` và bill hồ sơ lắp đặt.

`preferredChannel` là mong muốn ban đầu. Kỹ sư được phân công xác nhận trực tuyến qua PUT channel, hoặc nộp báo cáo tại vườn gồm `channel: "ON_SITE"` và `gardenAddress` cùng thông tin tuyến đường và lịch. Admin duyệt báo cáo miễn phí sẽ chốt lịch và thông báo cho kỹ sư trong cùng giao dịch. Với báo cáo có phí, admin tạo link VNPay sau duyệt. Kỹ sư lấy link trong chi tiết để gửi khách. Admin chốt lịch sau khi IPN xác nhận đã thanh toán. Đặt `L=/api/consultations/{id}`, `V=L/site-visit`:

| Method/path | JWT và điều kiện | Body |
|---|---|---|
| PUT L/channel | Kỹ sư phụ trách, IN_PROGRESS, trước đề xuất đầu | {expectedRevision:0,channel} |
| GET V | Admin hoặc kỹ sư phụ trách | Không; trả {channel,revision,current,history,offices}. Ban đầu revision=0, current=null. History chỉ gồm phiên bản cũ. |
| POST V/fee-preview | Admin hoặc kỹ sư phụ trách | {officeCode,distanceKm}; chỉ đọc, không phải báo giá đã duyệt |
| GET /api/site-visit-offices | Admin | Danh sách trụ sở đã tạo, mỗi mục có code, label và mapsUrl |
| POST /api/site-visit-offices | Admin | {name,mapsUrl}; mapsUrl phải là link HTTPS Google Maps hợp lệ |
| POST V/proposals | Kỹ sư phụ trách | Báo cáo tại vườn gửi `{expectedRevision,channel:"ON_SITE",officeCode,gardenAddress,distanceKm,mapsUrl,proposedAt,pricingVersion}`. Nếu chuyển từ trực tuyến, bổ sung `reason` trong cùng báo cáo. Chuyển từ tại vườn sang trực tuyến chỉ gửi `{expectedRevision,channel:"ONLINE"}`. Hình thức mới có hiệu lực sau khi admin duyệt. |
| POST V/review | Admin | {expectedRevision,decision:"APPROVE" hoặc "RETURN",reason}; trả sửa bắt buộc có lý do |
| POST V/payments/confirm | Admin | {expectedRevision,paidAmountVnd,paidAt,reference,bills:[{contentType,dataBase64}]} |
| POST V/schedule | Admin | {expectedRevision}; chốt đúng proposedAt ở revision đã duyệt, còn trong tương lai |

Dùng `api.request` (trả về data đã bóc envelope). Preview trả 200; các mutation trong bảng trả 200 và cùng cấu trúc với GET V. Envelope HTTP thành công: `{"success":true,"data":{...},"message":null}`. 400: sai định dạng, km, URL, bill hoặc thiếu lý do; 401: chưa đăng nhập; 403: sai quyền/phân công; 404: không có lead; 409: xung đột phiên bản, biểu phí đã đổi hoặc sai bước; 422: số tiền không khớp hoặc chưa cấu hình được mức phí. Lỗi dùng envelope chung success=false/message/errors/traceId. Giữ nội dung form khi lỗi. Sau 409 đọc lại GET V; nếu biểu phí đổi, lấy preview mới rồi chủ động gửi lại. Không tự retry xác nhận tiền.

**Biểu phí.** Tính theo quãng đường một chiều do kỹ sư nhập, tối đa hai chữ số thập phân. Mặc định đến 40 km miễn phí, trên 40 đến 100 km là 200.000 VND, trên 100 đến 150 km là 400.000 VND. Trên 150 km, phí là 400.000 VND + (distanceKm − 150) × 3.000 VND. GET V trả `tariff` để giao diện hiển thị đúng biểu phí đang dùng. Backend tính lại phí khi nộp báo cáo và từ chối phiên bản biểu phí đã cũ.

**Ví dụ phí tự động**

1. **165 km**: POST V/fee-preview với `distanceKm: 165` trả `status: CALCULATED` và `amountVnd: 445000`.
   POST V/proposals gửi `pricingVersion` từ preview cùng thông tin tuyến đường và lịch. Backend lưu phí 445.000 VND, với `pricingMethod: CALCULATED`.
2. **Tại vườn 0 đồng**: test riêng dùng T1=20, T2=80. Preview `{"officeCode":"OFFICE_1","distanceKm":5}` → `{"status":"CALCULATED","amountVnd":0,"pricingVersion":"<token>"}`. Submit như trên với distanceKm=5, bỏ hai trường manual. Admin POST V/review `{"expectedRevision":1,"decision":"APPROVE"}` → current.reviewStatus=APPROVED, paymentStatus=NOT_REQUIRED, payment=null. POST V/schedule `{"expectedRevision":1}` → current.scheduledAt khác null. Không POST payment. Thiếu cấu hình biểu phí phải hiển thị **Chưa cấu hình biểu phí**, không hiển thị 0 đồng.
3. **Báo giá có phí**: admin duyệt và tạo link VNPay. Sau khi IPN được xác minh thành công, admin mới chốt lịch. `proposedAt` là giờ hẹn và `scheduledAt` là thời điểm admin chốt.

Phiên bản tăng khi gửi đề xuất mới. Review, xác nhận thu và chốt lịch áp dụng vào đúng revision, lưu actor/thời gian server. Thu tiền/chốt lịch xong thì khóa thay thế, yêu cầu Admin đối soát bên ngoài; không có endpoint tự hoàn tiền, sinh khoản thu mới hay mở khóa. Đề xuất mới không kế thừa duyệt hoặc thanh toán. Khi đổi kênh qua revision, kênh mới chỉ có hiệu lực sau duyệt. ON_SITE (kể cả điều chỉnh sang tại vườn đang chờ duyệt) không được ghi kết quả trước chốt lịch. ONLINE miễn phí, lead cũ chưa chọn kênh tiếp tục sử dụng API khảo sát hiện có.

### MF-01: VNPAY Sandbox 2.1.0

Sandbox bị tắt mặc định. Khi admin duyệt báo cáo tại vườn có phí, backend tạo link trong cùng giao dịch nếu VNPay đã cấu hình và chưa có khoản thanh toán cần đối soát. Kỹ sư phụ trách nhận thông báo và lấy link trong chi tiết hồ sơ. Admin có thể dùng endpoint checkout để tạo link cho hồ sơ đã duyệt trước đó hoặc thử lại sau thất bại đã xác minh. Tiền lấy từ báo giá đã duyệt. Yêu cầu mới có phí thanh toán qua VNPay. Xác nhận bill thủ công chỉ áp dụng cho yêu cầu cũ và cần kết quả VNPay đã rõ.

Đặt V=/api/consultations/{id}/site-visit.

| Method/path | Quyền | Request / response data |
|---|---|---|
| POST V/payments/vnpay/checkout | Admin | `{"expectedRevision":1}` → `{checkoutUrl,txnRef,status:"PENDING",expiresAt,sandbox:true}` |
| GET /api/payments/vnpay/status?token=... | Công khai | Chỉ `{status,sandbox:true}`; token ngẫu nhiên 64 hex, không dùng consultationId/txnRef để tra công khai |
| GET /api/payments/vnpay/ipn | Công khai, xác thực HMACSHA512 | Query VNPAY; JSON nguyên dạng `{"RspCode":"00","Message":"Confirm Success"}`, không bọc envelope |

GET V trả `vnpayEnabled` và `vnpay: {txnRef,status,expiresAt,checkoutUrl} | null` cho Admin và kỹ sư phụ trách. Current có thể hiển thị giao dịch chưa giải quyết từ revision cũ. Link chỉ trả khi PENDING còn hạn. Receipt có `source: "MANUAL" | "VNPAY_SANDBOX"`. `verifiedBy` null cho IPN và `verifiedAt` do server ghi.

Checkout cùng revision tái sử dụng link còn hiệu lực. 400: thiếu expectedRevision hoặc vượt giới hạn PAY (1–9999999999 VND); 409: sai revision/bước hoặc kết quả chưa rõ; 422: Sandbox tắt/chưa cấu hình. Checkout/status dùng envelope hiện có. Giao dịch commit trước khi trả link. Checkout, IPN, bill và chốt lịch dùng chung khóa tư vấn; receipt duy nhất theo proposal và txnRef. IPN chỉ tạo receipt khi chữ ký, merchant, số tiền ×100, revision và cả responseCode/transactionStatus=00 hợp lệ; ngày thanh toán phải nằm trong thời hạn giao dịch.

IPN trả HTTP200 với RspCode: 00 đã ghi nhận (có thể vào đối soát, không đồng nghĩa đã thu/chốt lịch); 01 không có giao dịch; 02 đã xử lý; 04 sai tiền; 97 sai chữ ký/merchant; 99 kết quả không hợp lệ hoặc không commit được. Kiểm tra tiền trước khi trả 02. IPN lặp không tạo thêm receipt. Tắt checkout không tắt IPN: giữ credentials cũ đến khi xử lý hết giao dịch.

Trạng thái: PENDING chờ IPN; UNKNOWN là PENDING đã hết hạn nhưng chưa biết kết quả; SUCCEEDED đã có receipt; FAILED là lỗi xác định; RECONCILIATION_REQUIRED cần đối soát (revision cũ, kết quả mâu thuẫn, ngày ngoài hạn hoặc khoản phí đã xử lý). Chỉ transactionStatus02 cùng response09/10/11/12/13/24/51/65/75/79 được coi FAILED và cho thử lại. Mọi PENDING/UNKNOWN/RECONCILIATION_REQUIRED ở bất kỳ revision nào đều chặn tạo link khác, xác nhận bill và chốt lịch. Hết hạn không có nghĩa chưa bị trừ tiền.

Return URL là FrontEnd `/payments/vnpay/return?token=...`. Trang chỉ đọc DB, bỏ qua mọi vnp_ResponseCode/vnp_SecureHash trong URL, không ghi thanh toán. Về trước IPN hiển thị “Đang xác nhận thanh toán”. Khách không cần đăng nhập; response không có tiền, hồ sơ, contact, bill hay actor. Tự kiểm tra tối đa 12 lần, cách 5 giây, và cho cập nhật thủ công.

Ví dụ demo (giá test): revision1 đã duyệt 200000 VND → checkout trả link có `vnp_Amount=20000000`. Trước IPN: status PENDING, payment null; sau IPN hợp lệ: status SUCCEEDED, current.paymentStatus CONFIRMED, payment.source VNPAY_SANDBOX, scheduledAt vẫn null. Admin gọi riêng `POST V/schedule {"expectedRevision":1}`. Với 165 km có phí 445.000 VND, PAY dùng 44500000. Duyệt báo giá 0 đồng đồng thời chốt lịch.

Thiết lập HTTPS/IPN, QueryDr và demo: [VNPAY_SANDBOX.md](docs/VNPAY_SANDBOX.md). Không có endpoint tự bỏ khóa đối soát hoặc tự hoàn tiền.

### MF03-007: incident retries and job progress (2026-11-17)

`POST /api/device-incidents` and `POST /api/device-incidents/{id}/jobs` accept one optional `Idempotency-Key` header (8–100 characters, no control characters). Clients must reuse the key and payload for retries and generate a new key for a new command. Missing keys retain legacy behavior without replay guarantees. Configured CORS origins may send this header.

Keys are scoped to the authenticated actor and normalized method/path. Same key with a different payload returns 409. Successful replay rechecks current permissions and resource scope, returns the existing resource with current progress, and preserves HTTP 201 and Location for creation. It does not repeat notifications. Validation/business failures do not reserve a successful receipt; writes and receipt commit atomically.

Incident detail includes nullable `serviceJobId` and `serviceJobStatus`. An unknown-device incident uses an authorized active `farmId`; Admin must resolve a valid rental device assignment before creating its job. Job creation can leave technician/schedule unset and return UNASSIGNED. When both farm and assignment are provided, they must match. Returned equipment and inactive farms cannot be reported as current equipment.

Coverage: `Mf03IncidentRetryTests`; selected integration/unit evidence is recorded in the frontend repository at `docs/MF03_007_REVIEW.md`. This does not certify all MF-03 endpoints or browser E2E.

### MF03-008 maintenance checkpoint (2026-11-17)

Schedule create/update/disable records immutable before/after policy snapshots with the acting Admin. Worker generation uses job history action `MAINTENANCE_GENERATED`, attributed to the policy updater as configuration provenance, not a fabricated technician assignment. Technician/schedule selection and acceptance happen later through the service-job workflow. No public worker-trigger endpoint is added.

### MF03-009: technician availability (2026-11-17)

Admin-only `GET /api/operations/available-technicians` keeps `from` (arrival) and `to` (completion), and adds optional `departureAt` / `returnAt`. The occupied interval is `[departureAt ?? from, returnAt ?? to)`. Travel must surround the appointment; invalid order or a search interval exceeding 366 days returns 400. Multiple-day work is supported. Times are normalized to UTC; clients may submit explicit offsets.

Optional `excludeType=SERVICE|INSTALLATION` and positive `excludeId` must be supplied together. Missing/malformed pairs return 400; nonexistent job returns 404. SERVICE context excludes the job's own reservation AND permanently removes all technicians with a REJECTED attempt on that job. Without job context the result is generic availability, not assignment eligibility for a particular job.

Response retains `{from,to,recommended,technicians:[{id,fullName}]}`; from/to represent the occupied interval when travel arguments are supplied. Only active current Technicians appear, ordered by name then ID. Recommended is the first result, not a routing optimization. Both job tables use the same overlap predicate and 30-minute buffer; a gap exactly 30 minutes is allowed. CLOSED service jobs and APPROVED installations do not occupy the calendar. Suggestions reserve nothing; assignment rechecks conflicts/blacklist under the existing transaction locks and returns 409 if availability changed. No new endpoint or database migration.

### MF03-010: service assignment responses (2026-11-17)

`POST /api/service-jobs/{id}/assignment` creates a new current PENDING invitation and requires arrival plus current expectedRevision. Reassignment/reopen requires acceptance again. `POST /api/service-jobs/{id}/assignments/{assignmentId}/accept|reject` accepts `{expectedRevision,note}`; note is required (maximum 2000), revision must be positive and below Int32.MaxValue. Only the invited current active Technician can decide. A former invitee responding to their superseded invitation receives 409; another Technician receives 403.

Accept sets ACCEPTED. Reject keeps an immutable decision/history, clears current technician and all appointment/travel fields, and sets UNASSIGNED; Admin receives a notification. All future assignments of the same job exclude that Technician, including reopen. A same-key replay acknowledges the caller's recorded decision without reapplying it or restoring job access. Normal job GET remains forbidden after rejection.

`POST /api/service-jobs/{id}/start` requires ACCEPTED AND a current ACCEPTED invitation belonging to the caller. It resumes IN_PROGRESS or REWORK as applicable, and rejects pending return-visit review. Race losers return 409 without duplicate history/notifications. Assignment locks actor, old Technician and new Technician in ascending ID order under the existing shared workflow lock before changing the job. Initial jobs without a technician record CREATED and notify Owner that assignment is pending, not that a date was booked.

### MF03-011: service read models and history (2026-11-17)

Service list rows now include nullable `scheduledEndAt`, `departureAt`, `returnAt`. Null times represent an unassigned/unscheduled job, not a failed load. Detail additionally returns `currentAssignment` (or null), Admin-only `rejectedTechnicianIds` (null for other roles), `latestPlan: {id,version,status,handlingType,totalVnd}` (or null), and `assignmentActions`.

`assignmentActions` covers only ASSIGN, REOPEN, ACCEPT, REJECT and START. It reflects current role/assignment/status and received-supply, executed-plan and pending-reschedule gates where relevant. It is a UI hint, not authorization or a complete action matrix for quotes/supplies/reports. Writes still recheck current revisions, chosen technician, calendar and all business gates. `latestPlan` is the highest version, not necessarily approved or executable.

New `GET /api/service-jobs/{id}/history?page=1&pageSize=20` uses the existing `{success,data,pagination}` envelope and pagination validator. Rows are newest inserted first (ID descending), with recorded scheduledAt/scheduledEndAt/departureAt/returnAt, actor, action, note and timestamp. It uses the same current Admin/assigned-Technician/linked-Owner farm scope as job detail: 403 outside scope, 404 nonexistent, 400 invalid pagination. Legacy missing snapshot fields remain null; no inference from today's schedule.

Existing detail `history` and `assignments` arrays remain for compatibility. Detail history now has the same full schedule fields; new UI should use paginated history. Calendar retains `endAt` and travel fields, exposing the current job status including ASSIGNED/ACCEPTED. Owner cannot access operational staff calendar; scoped job detail/history provides their progress.

### MF03-012: versioned diagnosis and Admin review (2026-11-17)

Plan proposal `note` is the existing required diagnosis/proposed-work field (maximum 2000); plan reads also expose `diagnosis` as an alias. No separate diagnosis column is introduced. Handling type remains MAINTENANCE/REPAIR/REPLACEMENT. Proposal/review expectedRevision must be 1..Int32.MaxValue-1; referenced device and supersedes IDs must be positive.

A current unexecuted proposal/quote can be replaced only by explicitly naming it in supersedesId. If no active unexecuted plan exists, supplying supersedesId returns 409 rather than being silently ignored. A replacement increments plan version, keeps the old quote/evidence/decisions, and does not copy Owner consent. Reviewed plans cannot be reviewed in place again; revised work goes through a new Technician proposal and Admin review.

Admin approval with omitted lines confirms captured catalog prices and revisions, without consulting today's catalog. Manual lines require explicit Admin pricing; absent prices never silently become a free approved line. Catalog proposals require a published entry with a price; otherwise propose a manual line for Admin pricing. Explicit Admin lines may use catalog price or an explicit unitPriceVnd. Unit prices are nonnegative, below 10^13 and limited to two decimals. Technician-supplied unit prices are not authoritative and Technician cannot grant warranty.

Price snapshot JSON adds computed grossVnd and warrantyCoveredVnd; totalVnd is gross minus covered amount. Admin warranty decisions require a review note, per-line reason and valid warranty evidence. Backend calculates all totals. Zero payable amount becomes APPROVED; positive amount becomes AWAITING_OWNER. Owner decision workflow is reviewed separately in MF03-013.

### MF03-013: Owner quote consent (2026-11-17)

`POST /api/operations/service-plans/{planId}/owner-decision` accepts `{expectedRevision,approve,note}` and optional `Idempotency-Key`. The URL planId identifies exactly one quote version; expectedRevision is the current job revision, not plan version. Note is required, maximum 2000; revision must be 1..Int32.MaxValue-1. Only the current active FarmOwner linked through the rental and current farm membership can decide.

Decision requires AWAITING_OWNER, positive payable amount and recorded Admin reviewer/time. Approve stores Owner actor/time and APPROVED; reject records its decision/reason and REJECTED without consent fields. Paid execution requires consent on that exact approved version and that the consenting Owner is still the current linked active Owner with farm access. A signed paper image does not replace this gate. Zero-payable plans need Admin review but do not accept an Owner fee-consent command.

Same actor/key/payload replays the result without duplicate decisions, history or notifications, while rechecking current read scope. Changed payload with the same key and competing stale revisions return 409. A new quote version must get its own consent; a decision addressed to the old version cannot approve the new one. Response remains the scoped plans array with current statuses, rather than an immutable response snapshot. No online payment is introduced.

### MF03-014: job-scoped supplies (2026-11-17)

Existing routes stay under `/api/service-jobs/{jobId}/supply-requests`: GET list, POST `{expectedRevision,planId,note}`, POST `/{requestId}/review|receive|return` with `{expectedRevision,approve,note}`. expectedRevision is the JOB revision (1..Int32.MaxValue-1), not the displayed supply revision. Note is required up to 2000 characters. Review uses approve; receive/return are explicit actions and ignore the boolean. Writes may use Idempotency-Key.

Backend builds requested quantities from approved DEVICE/COMPONENT quote lines; labor/travel are not supplies. A replacement has a line numbered 0 for the single serialized target specified by its plan. This serial line identifies physical reservation separately from priced quote lines. Client-supplied quantities/serials do not override the plan. V1 approves and receives an entire request, without partial delivery. Receipt requires Admin approval and the same currently assigned Technician who requested it.

Supply reads additionally expose `plan: {version,sensorNodeId,uavId,gatewayId,deviceCode}` and ordered lines. Admin approval reserves the target serial under the shared reservation lock; receipt rechecks availability/active state. A request by a previous Technician cannot be approved after reassignment; Admin cancels it with return and the new Technician submits a fresh request. Superseded plans cannot proceed.

Admin return cancels REQUESTED/APPROVED requests or confirms return of RECEIVED unused materials. Nonzero used quantities and terminal/consumed requests cannot be returned as unused. Return releases the reservation; original received quantities and job history remain. Current supplier review fields describe the latest Admin action; the job history preserves earlier approval/return actors and notes. No general stock balance, warehouse, supplier or payment endpoint is added.

### MF03-015: plan execution gates (2026-11-17)

`POST /api/operations/service-plans/{planId}/execute` keeps `{expectedRevision,signedAgreement,oldDeviceImages?,newDeviceImages?}`. Revision must be positive and below Int32.MaxValue. Current assigned Technician, IN_PROGRESS/REWORK state, no pending return-visit review, and current accepted invitation are required. An explicitly imported LEGACY invitation for already-started legacy work is retained as the migration compatibility exception; it does not apply to new invitations.

Only the latest APPROVED plan with Admin reviewer/time and no prior executed timestamp can execute. Paid plans additionally require current linked Owner consent as described in MF03-013. Required materials must be RECEIVED by the same Technician, with recorded approval/receipt, matching every DEVICE/COMPONENT quote-line number and quantity (plus replacement serial line 0), and zero used quantity. A mismatched/partial/corrupt receipt is rejected with 409. Full-request consumption sets used=received once in the same transaction as execution/history.

Same-key retry replays without consuming again; an unkeyed repeated execution or stale competing command fails. Both amendment and assignment writers share the transaction lock/revision checks, so neither can overwrite an execution using an older revision. Replacement evidence and physical-change checks remain in the existing replacement path; their complete regression is MF03-016. No alternative immediate-replacement endpoint is enabled.

### MF03-016: replacement at execution (2026-11-17)

Replacement proposals validate target availability, physical kind and sensor farm scope before persistence. This read does not reserve the serial; supply approval and execution recheck it under the shared lock. Replacement execution now rejects missing/non-replacement executing plans or missing/multiple targets instead of silently returning. It also guards rental revision overflow.

Successful execute atomically returns the old rental assignment, releases its installation allocation, marks the old physical device inactive/FAULTY_AWAITING_COLLECTION, creates the new allocation/assignment, records old/new replacement lineage linked to the plan, and updates job/rental history and notifications. The original job assignment reference stays as historical provenance; currentDeviceCode reflects the successor immediately. Existing mission/flight guards remain. Failure at any write rolls everything back, including receipt and supply consumption.

Final report approval only marks executed plans APPLIED and closes through existing gates; it never performs the physical replacement again. The direct replacement endpoint stays disabled and points callers to approved plan + material receipt + execute.

### MF03-017: report execution identity and rework (2026-11-18)

Service report POST adds optional `planId` and `workKind` (`DOCUMENTATION` default, or `ADDITIONAL_WORK`). Supplying planId binds the form to the plan it displayed; a mismatch returns 409. For older clients omitting it, backend selects only the absolute latest plan version and requires EXECUTED plus executedAt. It no longer skips a rejected/superseded newer version to fall back to old work.

During rework, DOCUMENTATION permits a fresh report against the same executed plan without executing or replacing again. ADDITIONAL_WORK requires a different executed plan from the previous report; that plan must have passed normal Admin/Owner/material gates. A new report starts without previous confirmation/review. Existing report content/evidence remains intact. Both report list and detail include nullable planId (legacy reports may have no link). Report replacement links only to replacement of its own plan; final approval does not overwrite that identity with the job's latest swap.

The existing required test results, signed handover, evidence validation, job revision, role/scope and pending-reschedule gates remain. Failed device checks may be reported but prevent closing. Report revision overflow returns 409. WorkKind is recorded in job history, not a new database column. New FE should explicitly send planId/workKind; no browser integration is claimed by this backend checkpoint.

### MF03-018: Owner acceptance and Admin closure (2026-11-18)

Existing `confirm-operation`, `request-rework`, `approve`, `return` routes retain `{expectedRevision,reportId,note}`. Confirm/approve require the latest report to reference the latest EXECUTED plan with executedAt, no pending return-visit request and no REQUESTED/APPROVED/RECEIVED supply requests awaiting settlement. Paid work still requires consent from the linked Owner.

Final Admin approve requires report confirmation by the current active linked Owner with current farm membership, signed handover and passing device checks. Status OWNER_CONFIRMED alone is not sufficient. Owner rework sets REWORK, records the decision and notifies Technician, Owner and active Admins. Historical confirmation stays on the old report as audit data but cannot authorize a newer report. New report versions must be confirmed again.

Closure resolves the linked incident and marks executed plans APPLIED once in the same transaction. Keyed retry does not repeat history or notifications. Competing confirm/rework and approve/return at the same revision have one winner. Reopen uses the existing Admin assignment endpoint with reopen=true, a reason and valid technician/schedule; retains blacklist/reports/history and requires acceptance again. Old report approval cannot close the reopened job.

### MF03-019 ? return-visit requests (2026-11-18)

POST `/api/{service-jobs|installation-jobs}/{id}/reschedule-requests` requires the currently assigned Technician, an open scheduled visit, `expectedRevision` in 1..2147483646, a nonblank reason up to 2000 characters, required evidence images and `earliestAt` within the next year. Describe the missing/damaged equipment in reason; equipment context comes from the referenced job. GET responses now include `originalJobRevision` alongside the immutable old schedule snapshot. Creating a request does not change the official schedule. Existing optional `Idempotency-Key` supports safe replay; changed payload or another pending request returns 409. Suggestions/review are the next checkpoint, MF03-020.

### MF03-020 ? return-visit suggestions and review (2026-11-18)

Admin GET `/api/{service-jobs|installation-jobs}/{id}/reschedule-requests/{requestId}/suggestions` returns up to three slots at 30-minute UTC boundaries over a bounded 30-day search. Preserve the original repair duration and travel offsets. Suggestions reserve nothing. Inactive/non-Technician or previously rejected service technicians yield an empty slot list with an explanatory message. Changed technician or original schedule returns 409.

Admin POST to the same resource's `/review` takes job `expectedRevision` (1..2147483645), `approve`, required `note` (max 2000), arrival and optional end/departure/return. Approval requires arrival after now and at/after earliestAt, ordered travel within 366 days; omitted completion defaults to two hours. Availability across both job types is checked again under the existing transaction/lock. A newly occupied slot returns 409 and leaves the request pending. Reject keeps the official schedule. Approval increments job revision twice (assignment + review history), creates a fresh service assignment requiring acceptance, and preserves the old snapshot. Optional Idempotency-Key replays without duplicate effects.

### MF03-021 ? MF-02 adapter (2026-11-18)

Installation job list/detail and history now expose scheduledEndAt, departureAt and returnAt as additive fields. Direct assignment returns 409 while a return-visit request is pending; use the request review endpoint first. Assignment validates the same ordered travel interval (up to 366 days) as service scheduling. Report submission checks pending return visits before paperwork processing and uses the shared workflow lock. PUT installation devices rejects equipment with an unreturned rental assignment, in addition to active installation and MF-03 approved/received supply reservations. Approval of a return visit preserves job ID and allocations; Technician starts the rescheduled job before reporting.

## MF-03 handover index (2026-11-23)

The MF03-007 through MF03-021 sections above define the current workflow contracts; earlier chronological entries describe their original checkpoints, not alternate bypass endpoints. Frontend uses shared service/installation routes and current backend role/farm/job scope.

| Decision | Endpoint | Concurrency identity |
|---|---|---|
| Assign | POST /api/service-jobs/{id}/assignment | job expectedRevision |
| Accept/reject | POST /api/service-jobs/{id}/assignments/{assignmentId}/{accept|reject} | current attempt + job revision |
| Admin quote review | POST /api/operations/service-plans/{id}/review | plan ID/version + job revision |
| Owner costs | POST /api/operations/service-plans/{id}/owner-decision | exact plan ID + job revision |
| Supply | POST /api/service-jobs/{id}/supply-requests and /{requestId}/{review|receive|return} | plan/request + job revision |
| Execute | POST /api/operations/service-plans/{id}/execute | latest approved plan + job revision |
| Report | POST /api/service-jobs/{id}/reports | execution plan + job revision |
| Acceptance | POST /api/service-jobs/{id}/{confirm-operation|request-rework|approve|return} | latest report ID + job revision |
| Return visit | POST /api/{service-jobs|installation-jobs}/{id}/reschedule-requests and /{requestId}/review | request/job revision; calendar rechecked |

Use Idempotency-Key for retrying the same command; a new business decision is not a retry. Replayed commands still check current access. FE preserves draft on conflicts and requires explicit reload, not automatic submission against a newer revision.

Known delivery limit: unknown-device incidents are accepted, and ServiceJobAssignmentRequest has RentalDeviceAssignmentId to resolve the device when creating the job. The delivered Admin incident UI does not yet expose that selection. Do not advertise this branch as complete end-to-end.

Handover and reproducible demo: `../GFA26SE110/docs/MF03_DEMO.md`; release gates: `../GFA26SE110/docs/MF03_ROLLOUT.md`. See reviews 030/031 for PostgreSQL/browser evidence. No production migration or deployment is implied.
