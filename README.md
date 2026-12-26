# Farm Monitoring backend

For a fresh checkout, see [Chạy backend SmartFarm sau khi pull](docs/development/RUN_BACKEND_LOCAL.md).

## Docker local

Đặt hai checkout theo cấu trúc `BE/GFA26SE110` và `FE` dưới cùng một thư mục cha. Chạy các lệnh Compose từ `BE/GFA26SE110`. Dùng Docker Desktop và PostgreSQL Windows đang có schema tương thích. Compose kết nối tới `host.docker.internal:5432`. Chuẩn bị `.env` từ `.env.example`, điền thông tin PostgreSQL và khóa ký JWT của môi trường local. Giữ `.env` và file user secrets ngoài Git.

| Công việc | Lệnh |
| --- | --- |
| Chạy lần đầu hoặc cập nhật BE/FE | `docker compose up -d --build` |
| Khởi động hằng ngày | `docker compose up -d` |
| Xem địa chỉ Quick Tunnel | `docker compose logs cloudflared` |
| Áp dụng PUBLIC_BASE_URL mới | `docker compose up -d --force-recreate api` |
| Dừng stack local | `docker compose stop` |

Mở `http://localhost:8081`. Compose dùng FE tĩnh qua Nginx, Caddy và một API. Cổng 5173 vẫn dành cho Vite khi chạy FE độc lập. Để Vite dùng API của stack Docker, chạy từ FE với `VITE_API_PROXY_TARGET=http://127.0.0.1:8081`. API dùng volume `farm-monitoring-payos-test_data_protection_keys` để giữ khóa Data Protection và `farm-monitoring-payos-test_uav_videos` để giữ video qua lần recreate. Không dùng `docker compose down -v`; lệnh đó xóa cả hai volume.

Để kiểm thử PayOS, lấy URL HTTPS hiện hành từ log và kiểm tra URL truy cập được. Kiểm tra các giao dịch chưa hoàn thành trước khi đổi URL. Đặt `PUBLIC_BASE_URL` bằng URL đó rồi recreate riêng API. Cập nhật thủ công webhook PayOS thành `<PUBLIC_BASE_URL>/api/payments/payos/webhook`. Quick Tunnel có thể đổi URL khi dừng và khởi động lại. Khi PayOS chưa cấu hình, callback HTTP localhost không chặn API startup và thanh toán vẫn không khả dụng. Khi có đủ ba khóa PayOS, callback return/cancel phải HTTPS; trong Compose, hai URL lấy scheme/host từ `PUBLIC_BASE_URL`. Production vẫn từ chối callback HTTP khi có credentials. SMTP và PayOS credentials cấu hình qua user secrets được mount vào container; không đưa secrets vào frontend hoặc image.

ASP.NET Core backend for authentication/users, farms/zones, sensors, UAVs/gateways, missions, telemetry, offline synchronization, thresholds, alerts/notifications and reports. Start with [AGENTS.md](AGENTS.md), the [feature map](docs/architecture/FEATURE_MAP.md) and the [API contract](docs/api/API.md).

## Technology stack

.NET 10 / ASP.NET Core Web API, EF Core with Npgsql and PostgreSQL 18, FluentValidation,
JWT and independent device API keys, Swagger/OpenAPI, payOS, xUnit, and FFmpeg/ffprobe for MP4 verification.

## Structure

```text
BackEnd/
  AGENTS.md                      Agent instructions stay at the root
  README.md                      Project entry point
  .config/ .github/ scripts/     Tooling, CI and test scripts
  docs/
    architecture/ api/ business/ devices/ development/ prompts/ archive/
    superpowers/                Existing design and plan history
  src/
    FarmMonitoring.Api/
      Controllers/<Feature>/    HTTP endpoints; shared Contracts and Authorization
    FarmMonitoring.Application/
      Features/<Feature>/       Use cases and feature-owned interfaces
      Common/                   Exceptions, pagination and shared utilities/interfaces
    FarmMonitoring.Domain/
      Entities/<Feature>/       Existing entities and their colocated enums
      Common/ Constants/        Shared rules/evidence and constants
    FarmMonitoring.Infrastructure/
      Repositories/<Feature>/
      Persistence/              DbContext, Configurations/<Feature>, Seeders, Migrations
      Integrations/             Payments/PayOs, Email, Media, Maps, Documents
      Authentication/ BackgroundJobs/ Configuration/ Options/ DependencyInjection/
  tests/
    FarmMonitoring.UnitTests/<Feature>/
    FarmMonitoring.IntegrationTests/<Feature>/
    FarmMonitoring.PaidBrowser/    Existing standalone browser fixture
```

Domain has no external dependencies. Application references Domain. Infrastructure implements
Application interfaces. API references Application and Infrastructure for startup/composition.
Project locations and dependency direction are unchanged.

## Find code by feature

Use the [cross-layer feature map](docs/architecture/FEATURE_MAP.md). For example, mission HTTP
endpoints are in `Controllers/Missions`, use cases in `Features/Missions`, mission entities in
`Entities/Missions`, and persistence in `Repositories/Missions`. Device-facing mission, sync,
heartbeat and telemetry endpoints belong to `DeviceIntegration`. Human asset/credential
management belongs to `Equipment`; sensor catalogs belong to `Sensors`.

Larger Application features use Services, Contracts, Interfaces, Validators and Rules folders
only where files exist. Small features stay flat. Existing namespaces are intentionally retained
for compatibility, so use paths or symbol search rather than inferring namespaces from folders.
Keep compound files together; shared types are linked in the feature map.

## Documentation

- [Architecture](docs/architecture/ARCHITECTURE.md) and [database](docs/architecture/DATABASE.md)
- [API contract](docs/api/API.md) and [frontend integration](docs/api/FRONTEND_API_INTEGRATION.md)
- [Business rules](docs/business/BUSINESS_RULES.md), [MF-02](docs/business/MF02.md), [MF-04](docs/business/MF04.md)
- [Run locally](docs/development/RUN_BACKEND_LOCAL.md), [CI](docs/development/CI.md), [refactor report](docs/development/BACKEND_REFACTOR_REPORT.md)
- [Device mission contract](docs/devices/DEVICE_MISSION_IMPLEMENTATION.md), [gateway credentials](docs/devices/GATEWAY_CREDENTIAL_IMPLEMENTATION.md)
- [Gateway environment handoff](docs/devices/GATEWAY-ENV-HANDOFF.md) and [flight-test runbook](docs/devices/FLIGHT_TEST_RUNBOOK.md)
- [Current MF-02 backend handoff](docs/devices/HANDOVER_MF02_BACKEND_DELTA.md)
- [Design/spec history](docs/superpowers/) and [historical flow notes](docs/archive/BE_FLOW_CHANGES_2026-11-03.txt)

## Frontend and device integration

React/Vite uses the existing `/api` JSON envelope, JWT access/refresh tokens, pagination and
role/farm policies. Raspberry Pi uses `X-Gateway-Code` and `X-Api-Key` for heartbeat, mission
download, launch ready/consume, lifecycle, sync and telemetry. ESP8266 exchanges authenticated
measurements and acknowledgements with the gateway; it does not access PostgreSQL directly.
Folder organization does not change URLs, headers, DTOs, batch keys or record identities.
See the API/device documents above for the complete contracts.

## Continuous integration

[Backend CI](.github/workflows/backend-ci.yml) restores, builds and tests the solution
with an isolated PostgreSQL 18 service on pushes and pull requests to `BackEnd`.
See [CI setup and test reports](docs/development/CI.md).

## Prerequisites

- .NET 10 SDK (`global.json` allows installed .NET 10 feature bands).
- PostgreSQL (verified with PostgreSQL 18).
- PowerShell 7 for the optional Windows test-cluster script.
- FFmpeg/ffprobe on PATH for MP4 integration tests, matching CI.

On this workstation the SDK is installed at `C:\Program Files\dotnet\dotnet.exe`. If `dotnet` is not found, add that directory to the current shell's PATH:

```powershell
$env:PATH = 'C:\Program Files\dotnet;' + $env:PATH
Set-Location D:\Learning\SEP\Code\backend
dotnet restore
dotnet tool restore
```

## Local environment configuration

From the directory containing `FarmMonitoring.slnx`, copy the template once:

```powershell
if (-not (Test-Path .env)) { Copy-Item .env.example .env }
```

Set `ConnectionStrings__DefaultConnection` to your PostgreSQL connection string (Host, Database and the authentication appropriate to that server). Generate a unique signing key once. For example, this PowerShell 7 command fills an empty key in the local file without showing it:

```powershell
$localPath = (Resolve-Path .env).Path
$localText = [IO.File]::ReadAllText($localPath)
if ($localText -match '(?m)^Jwt__SecretKey=\r?$') {
    $signingKey = [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(48))
    [IO.File]::WriteAllText($localPath, ($localText -replace '(?m)^Jwt__SecretKey=\r?$', "Jwt__SecretKey=$signingKey"))
    Remove-Variable signingKey
}
```

The API and EF design-time tooling find the solution-level file when launched from the solution or API project, including IDEs. A published API also supports a file beside its DLL. Use one `NAME=value` per line. Use `__` for a nested section, `#` at the start of a line for comments, and matching outer quotes for a value that needs leading or trailing spaces. Within a value, `#`, `=` and `$` are literal. Empty entries leave lower-priority settings available. Restart after editing the file.

Application configuration precedence, highest first: command-line overrides, process/CI environment, nonempty local file values, Development user secrets, environment-specific JSON, base JSON. For host environment selection, process settings override the file; `DOTNET_ENVIRONMENT` takes precedence over `ASPNETCORE_ENVIRONMENT` within each source. Explicit host command-line arguments take precedence. The default host environment is Production.

| Settings | Use |
|---|---|
| `ConnectionStrings__DefaultConnection` | Private when it contains credentials. Required. |
| `Jwt__SecretKey` | Private. Unique signing key, at least 32 UTF-8 bytes. Keep stable across instances and restarts. |
| `Jwt__Issuer`, `Jwt__Audience`, `Jwt__AccessTokenExpirationMinutes`, `Jwt__RefreshTokenExpirationDays` | Public token configuration. Defaults are FarmMonitoring.Api, FarmMonitoring.Web, 15 minutes and 7 days. |
| `PayOS__ClientId`, `PayOS__ApiKey`, `PayOS__ChecksumKey` | Private backend payment configuration. Leave all empty to disable PayOS. |
| `PayOS__ReturnUrl`, `PayOS__CancelUrl` | Public HTTPS frontend URLs. Checkout requires both and all three PayOS credentials. Credentials alone support webhook verification and reconciliation. |
| `Cors__AllowedOrigins__0`, `Cors__AllowedOrigins__1`, … | Public browser origins, one entry per origin, without paths or trailing slashes. |
| `Email__Enabled`, `Email__Host`, `Email__Port`, `Email__FromAddress`, `Email__EnableSsl` | Optional SMTP settings. Supply paired private `Email__Username` and `Email__Password` if SMTP requires authentication. |
| `SEED_ADMIN_EMAIL`, `SEED_ADMIN_PASSWORD` | Optional private bootstrap settings. Supply both in Development, then clear after use. |

For Docker, build from the backend root and inject a deployment-specific env file at runtime. Use an address reachable from the container for PostgreSQL. Standard Docker `--env-file` treats quotes literally, so use unquoted values in files passed to Docker.

```sh
docker build -t farm-monitoring-api .
docker run --rm --env-file .env.production -p 8080:8080 farm-monitoring-api
```

Keep the production file outside version control. Set its environment to Production, configure the public frontend origins, and terminate HTTPS at the deployment proxy. The build context excludes local env files. Gateway credentials continue to be issued per device through the gateway API.

## Migration and initial administrator

API không tự apply migration khi startup. Trước khi nâng cấp database đã có dữ liệu, xác minh migration hiện tại, tạo và kiểm tra backup, review SQL migration, rồi thử trên PostgreSQL tạm/bản sao an toàn. Chỉ chạy lệnh dưới đây sau khi đã xác nhận đúng connection string và được chủ database chấp thuận; không chạy lệnh này để khởi động Docker.

```powershell
dotnet ef database update --project src/FarmMonitoring.Infrastructure --startup-project src/FarmMonitoring.Api
```

Apply the full migration chain for the current schema. The role-model migration `20261007041338_HumanUserRoles` removes deprecated `UavDeviceOperator` memberships and that role, and inserts missing FarmOwner/FarmEngineer roles. It preserves users, passwords and any existing supported role assignments; it never converts former operators into owners or engineers. Accounts left without a supported role require an administrator to assign a role before login/refresh/me can succeed. Rollback cannot recover removed assignments. Historical migrations are unchanged. Migrations contain no plaintext password values in database records or JWT secrets.

The historical `20261013014617_SeedSampleAdministrator` migration now preserves its identifier without creating a default account. Databases that previously applied it may still contain an administrator with a published password. Change that account's password or deactivate it through an authorized administrator. Rotate PostgreSQL credentials and JWT signing keys if a deployment reused values from Git history.

For the first administrator, apply migrations, set `SEED_ADMIN_EMAIL` and `SEED_ADMIN_PASSWORD` (12–1024 characters) in the private local file, and start the API in Development. The seeder runs only when the database has no administrator. It preserves existing accounts. Clear the bootstrap values after use. Startup does not apply migrations automatically.

## Run

```powershell
dotnet build --no-restore
dotnet dev-certs https --trust
dotnet run --project src/FarmMonitoring.Api --launch-profile https
```

Open [Swagger](https://localhost:7043/swagger). API HTTPS address: `https://localhost:7043`. The HTTP listener on port 5043 redirects to HTTPS. Swagger is enabled only in Development.

### Raspberry Pi HTTPS on a development LAN (Windows)

The `device-https` profile binds HTTPS to the configured Wi-Fi IPv4 and localhost on port 7043. HTTP port 5043 stays on loopback. The development API and Swagger are reachable from the allowed LAN. Use a trusted lab network and reserve the PC address in DHCP.

1. Check the first URL under `device-https` in `src/FarmMonitoring.Api/Properties/launchSettings.json`. Use the same HTTPS origin for the Pi's `backend_url`, without `/api`.
2. From the Backend root, use PowerShell 7.4+ as the user who runs the API. Run `./scripts/New-DeviceHttpsCertificate.ps1` once. The signing key is ephemeral. Keep the ACL-protected `server.pfx` on the PC only. No Windows trust store is changed.
3. Build the Debug API. Run `./scripts/Set-DeviceHttpsFirewall.ps1` from an elevated PowerShell on that PC. The rules cover the Debug executable on the Wi-Fi adapter, TCP 7043, Private and Public profiles and the specified local IP. They permit the 192.168.x.0/24 LAN and block off-subnet sources on this endpoint even if the app already has a broader allow rule.
4. Stop the previous development API. Run `dotnet run --project src/FarmMonitoring.Api --launch-profile device-https`. Check the listening addresses in the startup log.
5. Transfer only `%LOCALAPPDATA%\SmartFarm\Development\DeviceHttps\SmartFarm-Device-CA.crt` to the Pi over SSH. Compare `sha256sum SmartFarm-Device-CA.crt` with the file hash printed in step 2 before trusting it. On Raspberry Pi OS, the following commands install the CA for the whole Pi. Check that the Pi clock is synchronized.

```sh
sudo install -m 0644 SmartFarm-Device-CA.crt /usr/local/share/ca-certificates/smartfarm-device.crt
sudo update-ca-certificates
curl -sS -o /dev/null -w '%{http_code}\n' https://192.168.100.173:7043/api/device/installation-configurations
```

An unauthenticated request should return HTTP 401. Check the private Pi environment and restart `gateway.service` after updating its configuration. Keep certificate validation enabled. If the address changes or the server certificate expires, update both URLs, run the certificate script with `-Renew`, reapply the firewall script and replace the CA on the Pi. Keep private keys and device credentials out of Git.

### Windows Mobile Hotspot

If the Pi joins this PC's hotspot on wlan1, use `device-hotspot-https` and `https://192.168.137.1:7043` instead of the Wi-Fi LAN address. Enable Mobile Hotspot first. The hotspot profile has a separate certificate in `%LOCALAPPDATA%\SmartFarm\Development\DeviceHotspotHttps`. Run `./scripts/New-DeviceHttpsCertificate.ps1 -Hotspot` once and trust only its public CA on the Pi. The gateway service can use `SSL_CERT_FILE=/etc/pi-gateway/SmartFarm-Device-CA.crt` in its private environment. From an elevated PowerShell run `./scripts/Set-DeviceHttpsFirewall.ps1 -HotspotPi 192.168.137.168` with the Pi's current DHCP address. Repeat the firewall command after an address change. Start the API with `dotnet run --project src/FarmMonitoring.Api --launch-profile device-hotspot-https`.

### Frontend origin and CORS

The named `Frontend` CORS policy runs before authentication and authorization.
The local template allows `http://localhost:5173` and `https://localhost:5173`.
Set the React/Vite frontend's `VITE_API_BASE_URL=https://localhost:7043`;
use a locally trusted development certificate when testing in a browser.

Production origins are explicitly configured through `Cors:AllowedOrigins`,
for example the environment variable `Cors__AllowedOrigins__0=https://farm.example`.
Without configured origins, cross-origin browser access is denied. Use origin
values without paths or trailing slashes. The policy allows GET, POST, PUT,
PATCH, DELETE and OPTIONS, with Authorization and Content-Type headers.
Authentication uses Bearer tokens; cross-origin cookies/credentials are not enabled.

`CorsTests` verifies preflight against `/api/farms`, denied origins, configurable
production origins and CORS headers on authentication failures. See
[the integration report](docs/api/FRONTEND_API_INTEGRATION.md) for current frontend coverage
and browser verification status.

## Auth endpoints and Swagger walkthrough

| Method | Route | Authentication | Request |
|---|---|---|---|
| POST | `/api/auth/login` | Anonymous | `email`, `password` |
| POST | `/api/auth/refresh` | Anonymous | `refreshToken` |
| POST | `/api/auth/logout` | Bearer JWT | `refreshToken`, owned by current user |
| GET | `/api/auth/me` | Bearer JWT | None |

1. Execute login with the seeded email/password.
2. Copy `data.accessToken` into Swagger's **Authorize** dialog. Paste only the JWT; the HTTP bearer scheme adds `Bearer `.
3. Execute `/api/auth/me` to retrieve the current user.
4. Call refresh with `data.refreshToken`. Store the new token pair, replacing the previous pair. The old refresh token now returns 401.
5. Authorize with the new JWT and call logout with the latest refresh token. That refresh token can no longer refresh.

Example login request (replace the password with the seeded value):

```json
{
  "email": "admin@example.com",
  "password": "<your-seeded-password>"
}
```

Example response (illustrative tokens and timestamp):

```json
{
  "success": true,
  "data": {
    "accessToken": "<jwt>",
    "refreshToken": "<random-opaque-token>",
    "accessTokenExpiresAt": "2026-09-18T09:15:00+00:00",
    "expiresIn": 900,
    "user": {
      "id": 1,
      "email": "admin@example.com",
      "fullName": "Development Administrator",
      "roles": ["FarmAdministrator"]
    }
  },
  "message": null
}
```

Refresh and logout request:

```json
{ "refreshToken": "<latest-refresh-token>" }
```

Validation errors return 400, invalid credentials/tokens return 401, and insufficient role returns 403. Errors use `success`, `message`, `errors: [{field,message}]`, and `traceId`. Unexpected errors never expose exception/SQL details to clients. Auth responses disable caching.

## Token behavior

JWTs are HS256-signed and contain `sub`, `email`, `role` claims, `jti`, issuer, audience and validity times. Validation checks signature, allowed algorithm, issuer, audience and expiration with zero clock skew. Business controllers use the named policies below; each policy checks the active user and current database roles on every request.

Refresh tokens use 64 cryptographically random bytes. Only their SHA-256 hashes are persisted. During refresh, a PostgreSQL transaction locks the predecessor row, validates expiration/revocation and active user, creates the successor, revokes the predecessor, and records `replaced_by_token_id`. Both changes commit together. Competing refresh requests cannot issue multiple successors. Logout uses the same lock and verifies ownership. Optional IP columns are mapped but left null; this phase does not trust forwarded client IP headers.

Logout revokes the supplied refresh session, not an already-issued JWT. Business policy checks reject removed roles immediately despite stale JWT claims. Login, `/me` and refresh reject inactive users or users with no supported role. Token-family revocation and logout-all-sessions are not implemented.

## Human roles and device authentication

Exactly three human roles are supported: `FarmAdministrator`, `FarmOwner`, `FarmEngineer`. Login accepts only email/password; roles come from the database, appear in JWT/login/me responses, and cannot be selected at login. CreateUser/SetRoles reject unknown or deprecated names and duplicate roles.

| Policy | FarmAdministrator | FarmOwner | FarmEngineer |
|---|---|---|---|
| ManageUsers | Yes | No | No |
| ManageFarms | Yes | Yes | No |
| ReadFarmData | Yes | Yes | Yes |
| ManageDevices | Yes | Yes | No |
| ConfigureThresholds | Yes | No | Yes |
| ManageMissions | Yes | Yes | No |

ReadFarmData includes farms/zones, sensor data/history, alerts, dashboard and all existing reports. ManageDevices covers sensor and UAV/gateway metadata; ManageMissions covers the existing mission lifecycle actions. Role permissions are combined with farm assignments for farm-scoped resources. Private notifications remain scoped to the recipient.

FarmAdministrator has global farm access without membership. FarmOwner and FarmEngineer require a current `user_farms` assignment to access a farm, in addition to the existing role policy. Roles still come exclusively from `user_roles`/`roles`.

Human users -> JWT Bearer authentication. Gateway/device -> Device Authentication with both `X-Api-Key` and `X-Gateway-Code`. Existing `/api/device/telemetry` and `/api/device/gateways/{id}/sync` reject JWT-only requests. Device credentials never grant human permissions. Manage gateway credentials through the Devices page or credential management API. Only SHA-256 hashes persist in gateway_credentials, independently of JWT signing secrets; old DeviceAuthentication configuration is no longer used.

UAV Operator may remain an external/use-case actor but is NOT an authenticated backend user role. Existing `operatorNotes` fields remain operational notes.

Tests cover all three login/me/JWT role responses, six-policy allow/deny behavior, role validation, role removal and stale-token denial, independent device authentication, and upgrades from old role data including nonstandard IDs and existing target roles.

## Tests

Unit tests do not need a database:

```powershell
dotnet test tests/FarmMonitoring.UnitTests
```

For a disposable local cluster using installed PostgreSQL binaries:

```powershell
./scripts/Test-Postgres.ps1 -PostgresBin 'D:\IDECode\PostgreSQL\18\bin' -Dotnet 'C:\Program Files\dotnet\dotnet.exe'
```

The script uses a random localhost port and random test password, restricts the generated directory to the current Windows account, and stops the server in `finally`. It leaves stopped test data/logs in ignored `.local` for diagnosis and removes the temporary password file. It never connects to the normal PostgreSQL service. Test databases are created with a random `farm_auth_tests_` prefix and dropped after tests. A forcibly terminated shell may require stopping its own test cluster with `pg_ctl -D <that .local cluster's data directory> stop`.

Alternatively supply `TEST_POSTGRES_CONNECTION` pointing to a dedicated test server/database with CREATEDB permission, then run:

```powershell
dotnet restore FarmMonitoring.slnx
dotnet build FarmMonitoring.slnx --no-restore
dotnet test FarmMonitoring.slnx --no-build
dotnet build FarmMonitoring.slnx -c Release
```

Integration tests intentionally fail with a setup message when `TEST_POSTGRES_CONNECTION` is missing; they are not silently skipped. Tests use real PostgreSQL and apply the actual migration, not EF InMemory or SQLite. EF/Npgsql may log a missing migration-history table probe on a brand-new database before creating it; the migration and test outcome determine success.

Verified result (2026-10-07): **143 tests passed** (48 unit + 95 integration), with zero build warnings/errors. Integration coverage includes token expiry while waiting on a real PostgreSQL row lock. An error log from the deliberately failing repository is expected in the generic-500 response test.

Migration checks:

```powershell
dotnet ef migrations has-pending-model-changes --project src/FarmMonitoring.Infrastructure --startup-project src/FarmMonitoring.Api
dotnet ef migrations script --idempotent --project src/FarmMonitoring.Infrastructure --startup-project src/FarmMonitoring.Api
```

For AI-assisted changes, start with [AGENTS.md](AGENTS.md), then use the [documentation index](#documentation) for architecture, API, database and business rules. Retained dated reports and docs/superpowers plans provide implementation context, not current role contracts; check their claims against current code and tests.


## Farm-level access control

ROLE AUTHORIZATION answers "What is the user allowed to do?" FARM AUTHORIZATION answers "Which farm is the user allowed to do it on?" Both checks apply to human farm-scoped endpoints; the six-role-policy matrix above remains unchanged.

- FarmAdministrator has global access, with no `user_farms` row required.
- FarmOwner and FarmEngineer access assigned farms only. No assignments means empty scoped lists and aggregates; explicit existing resources outside access return 403.
- Only FarmAdministrator manages assignments through GET/POST `/api/farms/{farmId}/members` and DELETE `/api/farms/{farmId}/members/{userId}`.
- Assignment requires an existing active FarmOwner/FarmEngineer user. Administrators (including mixed admin/owner roles) cannot be assigned. Assigning/removing membership never changes global roles.
- Owner-created farms and the creator's assignment commit in one transaction. Administrator-created farms need no assignment. Existing farms/users receive no automatic assignments during migration.
- Current database roles and memberships are checked per operation. Removing a membership immediately denies subsequent requests using the same JWT. Stale memberships cannot grant access without a permitted current role.
- Farms, zones, nodes/channels, readings/history/latest/comparison, thresholds, missions and their child data/telemetry, alerts and farm-derived dashboard/report aggregates are scoped. Lists are filtered in SQL before paging/counting/aggregation. Every explicit farm/resource filter is authorized.
- Alerts resolve their farm through SensorChannel -> SensorNode -> Zone -> Farm, otherwise SensorNode -> Zone -> Farm, otherwise Mission -> Farm. Alerts without such an association are administrator-only. Gateway/UAV identity alone does not establish a farm.
- New alert notifications target administrators and eligible members of the resolved farm. Notification APIs retain user-specific ownership checks, including historical notifications after membership removal; they never expose another user's notification.
- Historical mission target IDs, outcome/status and sequence remain part of mission history. If a target sensor has since moved outside the viewer's accessible farms, its current `sensorName` is null rather than exposing live metadata from another farm.

UAV/Gateway entities are not directly farm-owned in the current schema. Direct per-farm device authorization requires a future explicit device-to-farm assignment model.

Direct UAV/Gateway catalog APIs retain existing global role permissions. Farm-scoped device reports/dashboard counts include only equipment referenced by missions in accessible farms (or the requested authorized farm); this is a mission association, not device ownership. An administrator's unfiltered aggregate remains global. Sensor-type definitions are a global catalog.

Gateway/device authentication remains X-Api-Key + X-Gateway-Code. `user_farms` is only for human users and is never applied to device identity or required for telemetry/sync ingestion. Human telemetry reads require mission-farm access.

Response conventions: 401 without valid authentication; 403 for denied role/farm access; 404 for nonexistent resources; 409 for duplicate membership; 400 for invalid request data; 422 for ineligible membership targets.

### Farm access deployment

Apply `20261007094620_AddUserFarmAssignments` after the role-model migration. Existing users receive no automatic farm assignments; an administrator must assign eligible owners through the membership API. No additional environment variables are required. See AGENTS.md for current role and farm-access rules.


### JWT key requirement after audit remediation
All environments require a configured signing key. Rotate any deployed key matching the historical sample.
Deploy the ArchiveUnresolvedSensorRecords schema migration before the new gateway
archival protocol. No migration is run automatically by application startup.

### Local backup/restore verification

Run a browser scenario against a new disposable PostgreSQL cluster, then verify a logical backup restores into another database in that same temporary cluster:

```powershell
./scripts/Test-Postgres.ps1 -PostgresBin 'D:/IDECode/PostgreSQL/18/bin' -Configuration Release -NoRestore -BrowserTests -BrowserSpec crop-seasons.spec.js -VerifyBackup
```

After the API has stopped, the harness uses `pg_dump -Fc` and `pg_restore --exit-on-error`, then compares row counts, sorted JSON row fingerprints and sequence values for all public application tables. It fails on tool errors or differences. The archive remains inside the restricted, ignored `.local/postgres-*` test directory. Only the cluster created by this command is used; it does not accept an application database target. The comparison is intended for small disposable fixtures, not production-sized datasets. This verifies a local recovery mechanism, not a production backup schedule, retention policy, recovery-time target or off-site storage.
