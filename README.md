# Smart Farm frontend

React application built with Vite. The authenticated workspace uses the ASP.NET
backend as its source of truth; it does not sign in with demo accounts or load
mock records into production pages.

## Run locally

CI runs lint, tests and the production build on pushes and pull requests to
`FrontEnd`. See [CI details](docs/CI.md).

Copy `.env.example` to `.env` (PowerShell: `Copy-Item .env.example .env`). Keep any existing local configuration.
Set `VITE_API_BASE_URL` to the backend origin, for example `https://localhost:7043`; the app appends `/api` to this base.
Leave it blank for a same-origin deployment. Trailing slashes are removed.
`VITE_API_TIMEOUT` is the positive request timeout in milliseconds (10000 by default).
`VITE_APP_NAME` overrides the browser tab title. Vite embeds these public settings at build time.
Keep JWT signing keys, payment credentials, database passwords and gateway keys on the server or device.
Existing environment variables take precedence over Vite's local files. Restart Vite or rebuild after changing them.
Start the backend. With the default same-origin setup, Vite proxies /api to VITE_API_PROXY_TARGET. Set that target if the backend uses a different port. If using an explicit cross-origin API URL, trust the backend HTTPS certificate and allow the frontend origin in its CORS policy. Then run:

```sh
npm ci
npm run dev
```

Administrators create user accounts. The frontend maps supported backend roles
to application roles and only allows switching between roles assigned to the
signed-in user. Access tokens and user information are managed through
`src/shared/api/authStorage.js`; refresh-token session handling and the
Axios client live in `src/shared/api/`. API URL and timeout defaults are in
`src/app/config/api.js`.

The shared Axios client adds the access token, unwraps API response data,
refreshes sessions when possible, clears auth state on an unrecoverable 401,
and shows React Toastify notifications for write requests. `ToastContainer`
is mounted in `src/main.jsx`; use `src/shared/utils/toast.js` for explicit UI notices.

## Backend-backed pages

Farm and zone records, users, sensor nodes and channels, thresholds, devices,
missions, readings, alerts, notifications, dashboards, and reports are loaded
from backend endpoints. Pages do not substitute fixture data when a request
fails; they show loading, empty, or error states.

Some prototype features do not have a supported human-facing backend API and
are disabled: global settings, browser-managed device synchronization/retry,
self-registration, and commerce/cart flows. Gateway data synchronization is
performed by the physical device. Farm and zone deletion is not offered because
the backend integration does not support it.

The fixtures in `tests/fixtures/mock/` remain for isolated unit tests and data-shape
checks only. They are not imported by the authenticated application pages.

### Register and classify a gateway

In **Devices → Gateways**, select **Register Gateway**. Choose **UAV Gateway** for a mobile collector
that can accompany an aircraft, or **Sensor Gateway** for a fixed collector. Enter its code and name,
then save. UAV assignment is optional. Switching to Sensor Gateway clears that assignment. Both
types support optional battery and firmware details, credentials, heartbeat and sensor collection.
Manage farm assignment through the existing rental contract. The inventory can filter by gateway
type; **Details** shows the rental farm, observed status and last contact. Use **Edit** to confirm
an older gateway marked **Needs classification**. Mission creation offers UAV Gateways matching
the selected UAV, active farm rental and existing mission constraints.

## Ground Collection missions

The mission workspace supports explicit `UAV_FLIGHT` (the default for existing
missions) and `GROUND_COLLECTION`. The existing FarmOwner mission permissions
remain authoritative; Admin retains read access and AE/Technician gain no general
mission permissions.

1. An authorized Owner opens the mission creator and chooses **Thu thập mặt đất**.
2. Choose an accessible Farm, optional Zone, active ESP8266 sensor nodes and a
   Raspberry Pi gateway from the Farm's current rental. Ground collection uses
   the existing `UAV_GATEWAY` hardware classification; no aircraft is assigned.
3. Enter start/end in Vietnam time, then **Lưu và lên lịch thu thập**. The frontend
   sends `executionMode: GROUND_COLLECTION`, `uavId: null`, `waypoints: []`, target
   node IDs and UTC timestamps to the existing mission create/update and schedule
   APIs. Backend validation remains final. Saving a draft does not start work.
4. The gateway starts through its authenticated ground API when due. The website
   offers cancellation/notes under existing permissions, never manual ground
   start or completion. Gateway execution and server acknowledgement control
   terminal status.
5. Detail polls mission state, results, attempts and mission-scoped readings. It
   displays successful/failed/skipped targets, real record counts, errors, times
   and gateway. `dataTransfer.syncStatus` is shown as `PENDING`, `REJECTED` or
   `ACKNOWLEDGED`; equal record counts alone never imply complete synchronization.
   Sensor links open existing node details/channel history; the readings table
   itself remains filtered by mission ID.

Ground detail does not load telemetry endpoints or show a flight map, waypoints,
aircraft battery, launch approval or manual landing/completion controls. The
existing UAV planner and launch guards remain. Switching the creator's mode
clears incompatible aircraft/route/gateway selections but retains Farm, targets,
name and schedule. Changing Farm/Zone clears affected targets. API failures keep
the draft; if creation succeeds but scheduling fails, retry updates that same ID.

The Backend ground mission contract and workflow documentation are maintained on
the paired `BackEnd` worktree. Verification on this change: 24 focused Node tests and 30 focused Vitest
component tests passed; scoped Oxlint and the Vite production build completed.
The build retained chunk-size and existing mixed dynamic/static-import warnings.
Component tests use API mocks; no real Pi, ESP8266, backend, browser layout or
hardware end-to-end run has been verified here.

## Project structure

- `src/app/routes/` registers pages, route permissions and guards. `src/App.jsx` composes the public and protected route trees.
- `src/app/layouts/`, `providers/` and `config/` own the shell, shared workspace state, navigation and role configuration.
- `src/features/<domain>/` contains each workflow's pages, components, queries, utilities and styles.
- `src/shared/` contains the Axios client and session, query infrastructure, UI primitives and cross-feature components.
- `tests/fixtures/mock/` contains fixtures. Static media lives in `src/assets/` and `public/`.

See the [architecture guide](docs/FRONTEND_ARCHITECTURE.md), [refactor verification report](docs/archive/FRONTEND_REFACTOR_REPORT.md) and [shared UI reference](src/shared/ui/README.md).

- [MF03 handover](docs/mf03/phase-06-acceptance.md), [open decisions](docs/mf03/pending-decisions.md) and [implementation history](docs/archive/MF03_IMPLEMENTATION_PLAN.md)
- [MF04 crop support](docs/MF04.md)
- [Historical frontend audit](docs/archive/FRONTEND_AUDIT.md)

## MF01 and MF02 handoff

- FarmOwner can create a consultation for a new garden and view their requests.
  Admin and AE use the consultation list, detail, site-visit calendar, and report
  editor. The public consultation form remains available to guests.
- Rental reports and electronic contracts can display equipment shared by a Farm
  separately from equipment assigned to each Zone. The warehouse UI distinguishes
  approval of quantities from approval of serial issuance. These screens depend
  on matching Backend endpoints and migrations.
- The shared-Farm workflow was exercised through stock issuance in isolated
  Backend tests. Standard Backend deployments still reject Farm approval and
  checkout until installation and activation are ready. Serial pairing in the
  field, firmware configuration, acceptance, and activation remain pending.
- Preserve the MF02 mission, telemetry, and recorded aircraft GPS routes when
  changing navigation. Runtime access and equipment entitlement come from the
  Backend. Pair this branch with an agreed Backend revision before running live
  flows. Confirm the disposable database setup before running browser fixtures.

## Validation

```sh
npm test
npm run lint
npm run build
```

Use `npm run test:mock-data` to validate the isolated fixture selectors. UI tests use one isolated fork at a time; this avoids the stalled VM-worker run observed on Windows with Node 26. Long rental-editor interaction scenarios have an explicit 15-second budget; assertions and API payload checks remain enabled.

### Maintenance schedules
Administrators can manage `/app/maintenance-schedules`: create/edit/disable recurring service policy, choose a device type or an unreturned rental device, set a responsible technician and inspect generated work. List/search and rental selection are paginated. Conflicts preserve the draft until explicit reload; disabling overdue work does not require a new date. Occurrence history shows the policy/device recorded for each visit and links to its service job. All writes use the backend and its current revision; server authorization remains authoritative. The public-consultation browser scenario exercises the recurring maintenance and service workflow.

### Crop condition support
`/app/crop-support` is available to Owner, Agricultural Engineer and Admin. Owner submits farm/optional zone/crop/symptoms, bounded evidence images and up to50 attached sensor channels. Catalog loading follows all API pages; changing farm/zone clears incompatible sensor selections. Detail shows original evidence, communication history, status and paged live sensor context. Assigned Engineer can claim/request information/recommend/resolve; reporter Owner can reply while awaiting information; Admin monitors without processing controls. API checks remain authoritative. Failed writes preserve notes/images with explicit reload, and mutation/image-reading state disables competing controls. Uses real crop-support endpoints; no AI diagnosis or fabricated survey/job. The crop-support browser scenario exercises owner/engineer replies, recommendation, resolution and notification read state.

### Browser verification with a disposable database
On Windows, install PostgreSQL, the .NET SDK/EF tooling and Microsoft Edge, then install frontend dependencies with `npm ci`. From the `FE` directory, select a standard browser scenario, for example:

```powershell
npm run test:e2e -- -BrowserSpec crop-support.spec.js
```

The harness creates a disposable PostgreSQL cluster, builds the backend and starts Vite on 5179, the isolated API on 5189 and the local SMTP mailbox on 5190. These loopback ports must be free. For a non-standard PostgreSQL installation, set `POSTGRES_BIN` to the directory containing `initdb.exe` and `pg_ctl.exe`. Playwright verifies that the API belongs to the current run and rejects a development URL override.

The collected browser tests use multiple fixture environments. The standard harness cannot run the paid/routing/monitoring scenarios that require `FarmMonitoring.PaidBrowser` on API 5191 and frontend 5192. Select standard specs with Backend's `-BrowserTests -BrowserSpec` parameters, and run each paid fixture separately with `-PaidBrowserTests` and its scenario flag. An unfiltered `npm run test:e2e` is not evidence that the complete browser suite passed. See [CI and browser fixture groups](docs/CI.md) for the separation, current findings and reporting requirements.

For manual browser tests, run `./scripts/Test-Postgres.ps1 -Configuration Release -ManualBrowser` from the Backend repository and open the Vite URL after the runner reports readiness. Use the temporary mailbox for browser and worker email checks. The operational Docker stack at `localhost:8081` and the Cloudflare Tunnel are for read-only diagnosis during Codex testing. See the [Backend testing guide](https://github.com/ductrong1710/GFA26SE110/blob/BackEnd/docs/development/RUN_BACKEND_LOCAL.md#5-kiểm-thử-trước-khi-push) for SMTP isolation and cleanup.

Edge is the default browser. Set `E2E_BROWSER` to `chrome` or `firefox` to run the same suite in another browser. Install Playwright Firefox with `npx playwright install firefox`; Chrome and Edge use the installed browser channels. Set `E2E_BROWSER_EXECUTABLE` only when using a separately installed compatible browser binary. For example, before running the command above:

```powershell
$env:E2E_BROWSER = 'firefox'
```

Use `npm run test:e2e -- -BrowserSpec users.spec.js` (or another spec basename) to run one scenario. The business scenarios cover consultation through rental activation, mission telemetry and device repair/maintenance; crop support; crop seasons; monitoring/alerts; user management; and emailed password recovery. Failure screenshots/traces stay in ignored `test-results/`; password recovery disables both to keep the emailed code out of these artifacts.

The responsive scenario checks the homepage, four role dashboards and role-specific navigation at 390px and 768px: no page-wide horizontal overflow, menu open/close, Escape focus return and route selection. This checks representative layouts with a disposable database, not all populated forms or physical mobile browsers.


## Copy ESP8266 configuration

Administrator with device-management permission opens an active installed Sensor Node with rental metadata and selects **Copy cấu hình ESP8266**. The dialog fetches GET `/api/sensor-nodes/{id}/bootstrap` on demand, masks credentials, copies the complete schemaVersion 1 JSON using the HTTPS Clipboard API, and drops its in-memory payload on close or account/role/node change. It does not cache secrets in localStorage or query state and Copy never rotates credentials. Missing/stale Pi publication is an actionable Backend error; configure the real Pi rather than hardcoding values.

Pi operator must explicitly publish existing trusted credentials and real AP settings first. Then technician connects to ESP setup AP, pastes JSON, previews and saves; configured ESP still requires its current secret and cannot change identity. Clear clipboard afterward. Full actor/prerequisite/exception/data-effect specification remains in Backend `docs/business/MF01_BUSINESS_WORKFLOWS.md` (One-click ESP8266 bootstrap); API and operational prerequisites are in Backend `docs/api/API.md`. Hardware end-to-end is UNVERIFIED.

Targeted verification: `npx vitest run tests/device-bootstrap.test.jsx --environment jsdom --maxWorkers=1`; isolated Edge check `node tests/device-bootstrap.browser.mjs` (requires sibling ESP6288 checkout or ESP_SETUP_PAGE path). The browser harness uses component/firmware HTML and intercepted APIs only, at 1440/768/390 px; it does not prove full authenticated page routing or hardware operation. Screenshots stay in ignored test-results/bootstrap.

### ESP8266 Quick Setup trong lắp đặt
KTV mở Lắp đặt → Thiết bị → Kết nối thiết bị → card ESP8266 đúng Zone → Copy cấu hình ESP8266. Capability và lý do khóa lấy từ Backend; không cấp quyền SENSORS_MANAGE. Xác nhận vị trí và lưu Cấu hình cảm biến trước; Pi publish bằng `python -m gateway.main --config /etc/pi-gateway/gateway.json publish-setup DEVICE_CODE --job-id JOB_ID`. Dialog chỉ tải khi mở, che secret, copy đủ JSON schemaVersion 1, không lưu cache/storage. Sau copy: AP ESP → http://192.168.4.1 → Quick Setup → Preview → Save → quay lại kiểm thử. Thiếu publish/hết hạn cần người vận hành Pi publish lại; clipboard yêu cầu HTTPS. Admin Sensor Detail giữ nguyên luồng vận hành.
Browser fixture: `node tests/device-bootstrap.browser.mjs` kiểm actual component với API intercept, ba viewport; không thay thế kiểm thử Backend/PostgreSQL hoặc phần cứng. Xem MF01/API/Handover trong Backend để biết giới hạn scope trước nghiệm thu.

### Setup Wizard
ESP8266 card có một nút chính Thiết lập thiết bị; các thao tác cũ nằm trong Thông tin và cấu hình nâng cao. Ba bước: xác nhận serial/cảm biến/GPIO → chờ Pi và copy JSON → xem heartbeat/capability/ACK/kết quả kiểm thử. Dữ liệu lấy từ Backend; không nhập Farm/Zone/Node ID. Copy ở trong wizard, secret chỉ tồn tại khi mở và được che mặc định. Xem ../BackEnd/docs/DEVICE_SETUP_WORKFLOW.md cho cấu hình Admin một lần, lỗi và giới hạn end-to-end. Tests: device-setup.test.jsx và device-bootstrap.browser.mjs (API fixture 1440/768/390).

### Thử báo cáo MF01 ngay trên công việc đang mở

Trong Development, mọi công việc lắp mới đủ điều kiện đều hỗ trợ tạo số liệu cảm biến mẫu. Không cần cấu hình mã công việc. KTV phụ trách vào **Kiểm thử → Kiểm thử lắp đặt → Tạo dữ liệu mẫu → Tạo và lưu vào công việc**. Nút này ghi một lượt mô phỏng vào chính database mà API đang kết nối, kể cả khi dùng Supabase. Không cần đăng nhập lại trên cổng 5191.

Khi thấy **Dữ liệu mẫu**, chọn **Chuyển sang báo cáo**. Vẫn cần ranh giới, xác minh hiện trường và ảnh. Gửi và duyệt báo cáo tác động đến công việc và thông báo thật. Mặc định chủ trại không thể xác nhận nghiệm thu bằng lượt mẫu. Để mở nghiệm thu và thanh toán, đặt thêm `InstallationSimulation__AcceptanceEnabled=true` trong `BackEnd/.env` và khởi động lại API Development. Sau khi Admin duyệt, chủ trại đọc cảnh báo và xác nhận riêng trong màn hình nghiệm thu. **PayOS có thể thu tiền thật.** Admin bấm **Thanh toán tiền thuê qua PayOS** trên hợp đồng đã ký để tạo đơn. Chủ trại chọn **Xem hợp đồng và tình trạng thanh toán** để kiểm tra số tiền và mở liên kết. Thanh toán không kích hoạt quyền vận hành bằng báo cáo mẫu. Tắt cờ không hủy link đã cấp. Nếu muốn tiếp tục bằng kết quả thật, hãy để Admin trả báo cáo trước khi duyệt, thực hiện kiểm thử thật và gửi lại. Gỡ cấu hình trên và khởi động lại API để tắt nghiệm thu mẫu. Lịch sử đã lưu vẫn còn.

Trên Development, Admin bấm **Thanh toán đặt cọc qua PayOS** trong hồ sơ cọc. Duyệt hồ sơ và giữ kho không tạo đơn. Khi cần đối soát, chọn **Kiểm tra thanh toán với PayOS**. Chỉ Backend xác nhận đã thu sau khi xác minh giao dịch. Không chuyển tiền lần nữa nếu giao diện chưa cập nhật.

### Thử cả nghiệm thu MF01 trên database tạm riêng

1. Chạy `./scripts/Test-Postgres.ps1 -Configuration Release -InstallationSandbox` từ BackEnd bên cạnh FrontEnd. Sau `Sandbox ready` mở [đăng nhập thử nghiệm](http://127.0.0.1:5191/dang-nhap).
2. Dùng tài khoản thử nghiệm `tech@example.test`. Kiểm tra dải màu vàng **MF01 · Dữ liệu thử nghiệm · PostgreSQL riêng**. Bấm **Mở công việc mẫu** và kéo đến **Kiểm thử lắp đặt** → **Tạo dữ liệu mẫu**. Dữ liệu mô phỏng kiểm thử toàn Farm với 4 DHT11 độc lập với công việc thật. Không cần mở phiên đo IoT mặt đất.
3. Khi đủ 4/4, chọn **Chuyển sang báo cáo** rồi lập báo cáo hoàn thành, ghi chú và tải ảnh mẫu. Đổi sang `admin@example.com` để duyệt kỹ thuật rồi `owner@example.com` để nghiệm thu. Cả ba tài khoản dùng mật khẩu fixture `Test-password-123!` chỉ trên cổng 5191. Không dùng tài khoản hoặc ảnh thật.
4. Đóng phiên theo hướng dẫn ở terminal hoặc chờ hai giờ. Chạy lại script để thử từ đầu. Bản build thông thường không có nút tạo dữ liệu. Luồng thử không khắc phục lỗi kết nối Pi hay timeout trên hệ thống thật.

Kiểm tra tự động trên một phiên mới bằng Edge với `node e2e/installation-sandbox.mjs` sau khi đặt `MF01_SANDBOX_JOB` theo ID script in ra và `MF01_SANDBOX_OUTPUT` là thư mục ảnh kiểm tra. Kịch bản sẽ dùng hết công việc mẫu để kiểm tra cho tới bước nghiệm thu.
