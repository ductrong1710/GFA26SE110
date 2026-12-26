# AGENTS.md

## 1. Purpose

This file is the primary instruction file for AI coding agents working inside the backend folder.

The backend belongs to the capstone project:

**UAV-Assisted IoT Platform for Farm Monitoring and Sensor Data Collection**

The system supports FarmAdministrator, FarmOwner and FarmEngineer users in managing farms, sensor nodes, UAV/mobile gateways, missions, sensor data, alerts, telemetry, and offline synchronization.

The backend MUST follow the rules in this file unless a task explicitly overrides them.

---

## 2. Backend Technology Stack

- Platform: **.NET / ASP.NET Core**
- Architecture: **Clean Architecture implemented as N-Layer Architecture**
- Database: **PostgreSQL**
- ORM: **Entity Framework Core**
- PostgreSQL provider: **Npgsql.EntityFrameworkCore.PostgreSQL**
- API style: **REST API**
- Authentication: **JWT access token + refresh token**
- API documentation: **Swagger / OpenAPI**
- Validation: prefer **FluentValidation** or equivalent centralized validation
- Logging: use ASP.NET Core logging abstractions
- Serialization: System.Text.Json unless project already uses another configured serializer

Do not change the project's target .NET version unless explicitly requested.
Read the `.csproj` files before adding packages and keep package versions compatible with the existing target framework.

---

## 3. Clean Architecture / N-Layer Structure

Recommended solution structure:

```text
backend/
├── src/
│   ├── FarmMonitoring.Api/
│   ├── FarmMonitoring.Application/
│   ├── FarmMonitoring.Domain/
│   └── FarmMonitoring.Infrastructure/
├── tests/
│   ├── FarmMonitoring.UnitTests/
│   └── FarmMonitoring.IntegrationTests/
├── AGENTS.md
└── docs/
    ├── architecture/      ARCHITECTURE.md, DATABASE.md, FEATURE_MAP.md
    ├── api/               API.md
    └── business/          BUSINESS_RULES.md
```

Dependency direction:

```text
Api
 ↓
Application
 ↓
Domain

Infrastructure
 ├── depends on Application
 └── depends on Domain
```

The Domain layer MUST NOT depend on Api, Infrastructure, EF Core, PostgreSQL, HTTP, or external SDKs.

---

## 4. Layer Responsibilities

### 4.1 Domain

Contains core business objects and domain rules.

Typical contents:

```text
Domain/
├── Entities/
├── Enums/
├── ValueObjects/
├── Constants/
└── Exceptions/
```

Domain entities should represent concepts such as:

- User
- Role
- Farm
- Zone
- SensorNode
- SensorChannel
- SensorType
- SensorReading
- SensorThreshold
- UAV
- Gateway
- Mission
- MissionWaypoint
- MissionTarget
- CollectionAttempt
- Telemetry
- SyncBatch
- Alert
- Notification

Do not place controller DTOs or EF migrations in Domain.

### 4.2 Application

Contains application use cases and business orchestration.

Typical contents:

```text
Application/
├── Features/<Feature>/   Services, Contracts, Interfaces, Rules, Validators where needed
└── Common/               Exceptions, Interfaces, Pagination, Utilities
```

Application defines interfaces for repositories and infrastructure services.

Examples:

```csharp
IUserRepository
IFarmRepository
ISensorNodeRepository
IMissionRepository
IAlertRepository
IUnitOfWork
ITokenService
IEmailService
IDateTimeProvider
```

Application must not contain PostgreSQL-specific SQL unless explicitly justified.

### 4.3 Infrastructure

Contains implementation details:

```text
Infrastructure/
├── Persistence/          AppDbContext, Configurations/<Feature>, Seeders, Migrations
├── Repositories/<Feature>/
├── Authentication/
├── Integrations/         Payments/PayOs, Email, Media, Maps, Documents
├── BackgroundJobs/
├── Configuration/
├── Options/
└── DependencyInjection/
```

Infrastructure responsibilities:

- EF Core
- PostgreSQL
- repository implementations
- database migrations
- JWT token generation
- refresh-token persistence
- email notification implementation
- background synchronization or cleanup jobs
- external adapters

### 4.4 Api

Contains HTTP concerns only.

Typical contents:

```text
Api/
├── Controllers/
├── Middleware/
├── Filters/
├── Extensions/
├── Contracts/
└── Program.cs
```

Controller responsibilities:

1. receive HTTP request
2. validate basic transport requirements
3. call Application service/use case
4. map result to HTTP response

Controllers MUST NOT contain database queries or large business rules.

---

## 5. Main Request Flow

Use this direction:

```text
HTTP Request
    ↓
Controller
    ↓
Application Service / Use Case
    ↓
Repository Interface
    ↓
Repository Implementation
    ↓
Entity Framework Core
    ↓
PostgreSQL
```

For write operations:

```text
Controller
    ↓
Application
    ↓
Repository
    ↓
UnitOfWork / DbContext.SaveChangesAsync()
    ↓
PostgreSQL
```

---

## 6. Coding Conventions

### 6.1 General

- For each new or edited text file, use `git check-attr text eol -- <path>` to determine its checkout line endings. On Windows with `core.autocrlf=true`, use CRLF in the working tree unless the path requires LF. Before handoff, verify edited paths with `git ls-files --eol` and new paths with `git ls-files --others --exclude-standard --eol`. Limit normalization to files changed by the task.
- Use `async` / `await` for database and I/O operations.
- Use `CancellationToken` in controller, service, repository, and long-running operations.
- Avoid `.Result` and `.Wait()`.
- Enable nullable reference types where supported.
- Avoid magic strings for important statuses.
- Use enums or constants for well-defined state values.
- Do not duplicate validation logic across layers.
- Prefer small methods with one clear responsibility.
- Do not introduce patterns only for abstraction's sake.

### 6.2 Naming

C#:

```text
PascalCase       classes, methods, properties
camelCase        local variables, parameters
IName            interfaces
NameDto          DTO
CreateNameRequest
UpdateNameRequest
NameResponse
```

PostgreSQL:

```text
snake_case
```

Examples:

```text
sensor_nodes
sensor_readings
mission_waypoints
collection_attempts
refresh_tokens
created_at
updated_at
gateway_id
```

### 6.3 IDs

Primary keys use auto-increment integer IDs.

Preferred C# type:

```csharp
int
```

Preferred PostgreSQL definition:

```sql
GENERATED BY DEFAULT AS IDENTITY
```

Do NOT introduce UUID primary keys unless explicitly requested.

Foreign keys also use `int`.

### 6.4 Date and Time

Store timestamps in UTC.

Recommended C# type:

```csharp
DateTimeOffset
```

Recommended PostgreSQL type:

```text
timestamp with time zone
```

Do not store local timezone-dependent timestamps as plain strings.

### 6.5 Project Language

- Use Vietnamese for user-facing text, accessibility labels, business and validation messages, system-generated history and email. Preserve user input, proper names and machine-readable contract values.
- Use English for source code identifiers and Git commit messages.
- In all unit, integration, and E2E tests, use English for test names, descriptions, technical comments, assertion messages, and logs emitted by tests.
- Preserve Vietnamese UI text, business messages, and localized test data where application behavior requires them, including expected values in assertions.
- Write reports and explanations to the project owner in Vietnamese.

---

## 7. Entity Framework Core Rules

- Use Fluent API entity configuration.
- Keep large mappings out of `OnModelCreating`.
- Prefer one configuration class per entity.
- Explicitly configure:
  - table name
  - key
  - required fields
  - max lengths
  - indexes
  - unique constraints
  - FK delete behavior
- Do not rely on cascade delete for important operational history.
- Use `AsNoTracking()` for read-only queries when appropriate.
- Avoid loading large graphs unnecessarily.
- Use projections for API read models.
- Add indexes for common filters and foreign keys.

Example:

```csharp
public sealed class SensorNodeConfiguration : IEntityTypeConfiguration<SensorNode>
{
    public void Configure(EntityTypeBuilder<SensorNode> builder)
    {
        builder.ToTable("sensor_nodes");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .ValueGeneratedOnAdd();

        builder.Property(x => x.Name)
            .HasMaxLength(150)
            .IsRequired();

        builder.HasIndex(x => x.DeviceCode)
            .IsUnique();
    }
}
```

---

## 8. Repository Rules

Repositories should hide persistence details but should not become generic dumping grounds.

Prefer feature-specific repositories.

Good:

```csharp
IMissionRepository
ISensorReadingRepository
IAlertRepository
```

Avoid creating a generic repository if it makes queries harder to understand.

Repository methods should reflect application needs:

```csharp
Task<Mission?> GetWithTargetsAsync(int missionId, CancellationToken ct);
Task<IReadOnlyList<SensorReading>> GetHistoryAsync(
    int sensorChannelId,
    DateTimeOffset from,
    DateTimeOffset to,
    CancellationToken ct);
```

---

## 9. API Rules

Base route:

```text
/api
```

Current backend API is intentionally **not versioned in the URL**.

Do NOT introduce routes such as:

```text
/api/v1/...
```

unless explicitly requested later.

Use resource-oriented routes.

Examples:

```text
POST   /api/auth/login
POST   /api/auth/refresh

GET    /api/farms
POST   /api/farms

GET    /api/sensor-nodes
POST   /api/sensor-nodes

GET    /api/missions
POST   /api/missions
POST   /api/missions/{id}/start
POST   /api/missions/{id}/cancel

POST   /api/gateways/{id}/sync
POST   /api/telemetry
```

Use appropriate HTTP status codes.

Do not return EF entities directly from controllers.
Use request/response contracts or DTOs.

---

## 10. Authentication and Authorization

Authentication uses:

```text
Access Token: short-lived JWT
Refresh Token: long-lived, persisted in database
```

Rules:

- Never store raw passwords.
- Use ASP.NET Core password hashing / Identity-compatible hashing.
- Store refresh token securely; prefer storing a hash instead of raw token.
- Refresh tokens should support:
  - expiration
  - revocation
  - replacement / rotation
- Protected endpoints require authentication.
- Authorization is role-based.

Main roles:

```text
FarmAdministrator
FarmOwner
FarmEngineer
Technician
```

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

Administrator and assigned FarmOwner may read general farm data. Administrator manages farms, devices, thresholds and alert resolution; FarmOwner operates routine missions. All four supported roles may access their own notifications. Engineers use assigned consultation, survey, proposal and crop-support workflows. Technicians use assigned installation and service jobs.

FarmAdministrator has global farm access without membership. FarmOwner requires a current `user_farms` assignment to access a farm. Engineer and Technician require contextual workflow authorization; farm membership alone grants neither role general farm access. Roles still come exclusively from `user_roles`/`roles`.

UavDeviceOperator is retired from supported authentication and assignment. Historical mission fields such as `operatorNotes` remain operational notes, not authorization roles.

Do not treat a gateway as a normal human user.

---

## 11. Mission Rules for Codex

A mission represents a planned UAV-assisted sensor data collection operation.

Important constraints:

- The backend does NOT directly fly the UAV in the initial project scope.
- The backend stores mission planning information.
- Mission can include:
  - farm
  - selected sensors
  - waypoints / flight points
  - schedule
  - current status
  - operational notes
  - telemetry when available
  - collection results
- UAV flight control belongs to the UAV/autopilot side.
- The platform may receive mission progress automatically or allow manual updates.

Mission status values:

```text
PENDING
SCHEDULED
RUNNING
COMPLETED
FAILED
CANCELLED
```

Do not invent extra mission states without updating `docs/business/BUSINESS_RULES.md`.

---

## 12. Sensor and Gateway Rules

One sensor node can expose multiple sensor channels.

Examples:

```text
Sensor Node A
├── air_temperature
├── air_humidity
└── light_intensity
```

A channel represents one measurable value/type.

The mobile gateway:

- discovers registered sensors
- authenticates devices
- collects measurements
- records collection time
- may record location
- stores data locally if offline
- synchronizes data when server connectivity returns

The ESP32/Raspberry Pi gateway does NOT connect directly to PostgreSQL.

Use:

```text
Gateway → HTTP/MQTT/API → Backend → PostgreSQL
```

---

## 13. Offline Sync Rules

Backend sync APIs must be idempotent.

A gateway may resend records after a timeout or connection failure.

Therefore:

- duplicate synchronization must not create duplicate readings
- use client-generated/source record identifiers or deterministic duplicate keys
- persist sync batch/result information
- return per-record success/failure when appropriate
- rejected records should include an error reason

Never assume one HTTP request equals one sensor reading.

---

## 14. Alert Rules

Alert sources include:

- sensor threshold violation
- sensor data timeout
- low sensor/device battery
- UAV mission issue
- gateway issue

Gateway-related alerts must keep `gateway_id` when the alert belongs to a gateway.

Alerts need a lifecycle supporting:

```text
OPEN
ACKNOWLEDGED
CLOSED
```

Alert handling should preserve history rather than overwriting all previous actions.

---

## 15. Error Handling

Use centralized exception handling middleware.

Recommended response shape:

```json
{
  "success": false,
  "message": "Mission not found.",
  "errors": [],
  "traceId": "..."
}
```

Do not expose:

- stack traces
- SQL statements
- DB credentials
- JWT secrets
- internal exception details

to production API clients.

---

## 16. Testing Rules

Prioritize tests for:

- authentication
- refresh-token rotation
- mission status transitions
- mission scheduling validation
- sensor reading validation
- duplicate prevention
- offline sync idempotency
- alert generation
- authorization by role

Unit tests:

```text
Application business logic
Domain rules
Validation
```

Integration tests:

```text
API + PostgreSQL
EF Core queries
authentication
sync endpoints
```

---

## 17. Security Rules

Never commit:

```text
appsettings.Production.json containing secrets
.env files containing secrets
database passwords
JWT signing keys
SMTP passwords
device API keys
Wi-Fi credentials
```

Use configuration/environment variables or development user secrets.

---

## 18. Change Discipline

After each business slice that changes Frontend, review its actual workflow in a desktop and mobile browser before proposing a commit or push. Exercise valid and invalid input, loading, empty, error and disabled states. Check navigation, breadcrumbs, Farm/Zone/InstallationJob context, history and back navigation, responsive layout, readability, and consistency with Backend behavior. Check for manual fields that Backend already supplies. Capture screenshots and fix and verify findings within the slice. Backend-only slices do not require Frontend browser review.

Before changing code:

1. inspect relevant existing code
2. inspect `AGENTS.md`
3. inspect `docs/architecture/ARCHITECTURE.md`
4. inspect `docs/architecture/DATABASE.md` for DB changes
5. inspect `docs/api/API.md` for endpoint changes
6. inspect `docs/business/BUSINESS_RULES.md` for domain behavior

When changing the database:

- update entity
- update EF configuration
- create migration
- update `docs/architecture/DATABASE.md`
- update affected tests

When changing an API:

- update controller/contract
- update `docs/api/API.md`
- update Swagger behavior
- update tests

When changing business behavior:

- update `docs/business/BUSINESS_RULES.md`
- update tests

---

## 19. What Codex Must Avoid

Do NOT:

- bypass Application and query DbContext directly from controllers
- expose EF entities as API responses
- add UUID IDs
- let ESP32/UAV connect directly to PostgreSQL
- place flight-control logic in backend
- hard-delete critical mission or alert history without explicit requirement
- add a new status enum without updating business rules
- silently change database naming conventions
- silently upgrade the .NET target framework
- store plaintext passwords or plaintext refresh tokens
- create duplicate sensor readings during retry/sync


## Farm-level access control

For installation dossiers the assigned engineer records the customer details and external deposit bill. Only administrator approval may create the owner account, farm and membership from those details. Returning a dossier leaves account access unchanged.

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

Direct UAV/Gateway catalog APIs now scope FarmOwner reads to unreturned rental assignments linked to the current owner and farm membership; Admin retains global catalog access. Farm-scoped device reports/dashboard gateway counts use unreturned rental assignments in accessible farms (or the requested authorized farm), requiring the linked Owner for non-admin reads. Historical missions do not grant current equipment access; new assignments appear before any mission. An administrator's unfiltered aggregate remains global. Sensor-type definitions are a global catalog.

Gateway/device authentication remains X-Api-Key + X-Gateway-Code. `user_farms` is only for human users and is never applied to device identity or required for telemetry/sync ingestion. Human telemetry reads require mission-farm access.

Response conventions: 401 without valid authentication; 403 for denied role/farm access; 404 for nonexistent resources; 409 for duplicate membership; 400 for invalid request data; 422 for ineligible membership targets.





### Updated SRS role migration (2026-10-28)

Migration `20261028065024_UpdatedOperationalRoles` adds Technician without converting legacy operator accounts. Legacy role rows and memberships remain inert audit data. Only explicit administrator assignment grants Technician. Downgrade preserves assigned Technician rows; re-upgrade is idempotent. No application database migration has been run by this task.

Engineer/Technician work uses assignment-scoped workflow APIs. Rental assignments scope Owner equipment reads and mission eligibility. Generic farm APIs deny Engineer/Technician roles.

### Mission ownership on shared farms

An owner must be the recorded mission creator and a current member of its farm to read a mission, its launch state, results, telemetry or collection attempts. The same scope applies to mission filters, lists, mission reports and dashboard counts. Admin reads across owners. A device support request may only link a mission created by the reporting owner.

## Feature folder organization

Use [FEATURE_MAP](docs/architecture/FEATURE_MAP.md) to find the owning feature across layers.
Keep shared HTTP contracts in API Contracts and shared application interfaces in Common/Interfaces.
Existing C# namespaces remain intentionally stable after the 2026-12-04 folder-only refactor;
moving a file does not require renaming types, regenerating migrations or changing API schemas.
Keep feature-owned repository interfaces with their Application feature and implementations in
Infrastructure Repositories/<Feature>. Do not split compound files merely to mirror folders.

## Workflow documentation for every code change

Every Backend or Frontend task that adds or changes application code must check the relevant files under `docs/` in the same task. Before marking the task complete, update the existing documentation for each flow newly designed or changed, including its actor, prerequisites, main steps, exceptions, data effects and verification evidence. If the code does not change or introduce a workflow, record what was checked and why no workflow update was needed in the task report.

Document dependent flows that another person or team still needs to design or implement in the relevant workflow or handover. Record the agreed scope, what remains open, the responsible person or role if known, the integration dependencies and the acceptance evidence expected. Use `DESIGNED` for agreed designs, `PENDING` for outstanding work or decisions and `UNVERIFIED` where real-world verification is missing. Use `IMPLEMENTED` only for behavior supported by code and `TESTED` only where there is test evidence.

For every business change, audit the current workflow and its documentation, implement the user-approved design, and verify the affected behavior. Maintain the complete MF01 workflow specification in a single Markdown file. Update the relevant use cases in [MF01 workflow specification](docs/business/MF01_BUSINESS_WORKFLOWS.md), Business Rules and API documentation as applicable, and the existing MF02 handover when integration is affected. Mark replaced rules as superseded and record implementation status and verification evidence. Complete these updates before committing or pushing. A roadmap or changelog entry does not replace the workflow specification.

For each workflow, document the participants, prerequisites, verified field requirements, numbered main flow, and each distinct alternative or exception with its recovery, data effects, and next step. Record implementation gaps and technical evidence separately from operational behavior.

### Cách ly email kiểm thử

- Mọi kiểm thử do Codex thực hiện, kể cả thao tác thủ công bằng trình duyệt, dùng fake sender, API mock hoặc SMTP giả trên loopback không TLS và không xác thực. Áp dụng cả với worker. Bỏ qua cấu hình SMTP nghiệp vụ từ `.env`, User Secrets và biến môi trường kế thừa. Chỉ dùng địa chỉ hư cấu thuộc miền dành riêng như `example.test`.
- Bất kỳ ca nào ghi dữ liệu đều phải dùng API và database kiểm thử riêng. Xác minh runner, database và mailbox theo [hướng dẫn kiểm thử](docs/development/RUN_BACKEND_LOCAL.md#5-kiểm-thử-trước-khi-push) trước khi thao tác. Nếu môi trường cách ly chưa sẵn sàng, dừng và báo cáo.
- Coi `localhost:8081`, Cloudflare Tunnel và Backend Docker đang phục vụ người dùng là môi trường nghiệp vụ. Chỉ chẩn đoán ở chế độ đọc, tránh cả các thao tác gián tiếp kích hoạt worker hoặc email. Chỉ kiểm thử Gmail thật khi người dùng cho phép rõ ràng và xác nhận người nhận.

## Sử dụng Graphify và Ponytail

- Luôn dùng skill Graphify khi đọc và phân tích mã. Tra đồ thị của đúng nhánh để xác định nơi gọi và các thành phần phụ thuộc, rồi đối chiếu với mã nguồn hiện tại. Nếu đồ thị thiếu hoặc cũ, kiểm tra trực tiếp các phần liên quan và nêu giới hạn.
- Luôn dùng skill Ponytail khi chỉnh sửa, tối ưu hoặc dọn dẹp mã. Ưu tiên thay đổi nhỏ nhất đáp ứng đủ yêu cầu, tái sử dụng thành phần sẵn có và tránh thêm mã dư thừa.
- Giữ nguyên nghiệp vụ, logic và phân quyền trừ khi người dùng yêu cầu thay đổi cụ thể.
- Sau khi sửa, chạy kiểm thử đúng phạm vi ảnh hưởng, báo cáo kết quả thực tế và ghi rõ phần chưa xác minh.
