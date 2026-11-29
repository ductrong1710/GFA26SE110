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
Start the backend, trust its local HTTPS certificate and allow the frontend origin in the backend CORS policy. Then run:

```sh
npm ci
npm run dev
```

Administrators create user accounts. The frontend maps supported backend roles
to application roles and only allows switching between roles assigned to the
signed-in user. Access tokens and user information are managed through
`src/services/api/authStorage.js`; refresh-token session handling and the
Axios client live in `src/services/api/`. API URL and timeout defaults are in
`src/config/api.js`.

The shared Axios client adds the access token, unwraps API response data,
refreshes sessions when possible, clears auth state on an unrecoverable 401,
and shows React Toastify notifications for write requests. `ToastContainer`
is mounted in `src/main.jsx`; use `src/utils/toast.js` for explicit UI notices.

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

The fixtures in `src/data/mock/` remain for isolated unit tests and data-shape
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

## Project structure

- `src/config/`: API settings, routes, navigation, roles, and permissions.
- `src/services/api/`: Axios client, auth storage, session, adapters, API
  resources, and data hooks.
- `src/context/`: authentication and backend-backed page state.
- `src/pages/` and `src/components/`: routes and UI.
- `src/utils/toast.js`: React Toastify helper.

The reusable authenticated UI primitives are documented in
`src/components/app/ui/README.md`. `src/config/appRoutes.js` lists the `/app`
routes; `src/App.jsx` defines public and protected routes.

## Validation

```sh
npm test
npm run lint
npm run build
```

Use `npm run test:mock-data` to validate the isolated fixture selectors.

### Maintenance schedules
Administrators can manage `/app/maintenance-schedules`: create/edit/disable recurring service policy, choose a device type or an unreturned rental device, set a responsible technician and inspect generated work. List/search and rental selection are paginated. Conflicts preserve the draft until explicit reload; disabling overdue work does not require a new date. Occurrence history shows the policy/device recorded for each visit and links to its service job. All writes use the backend and its current revision; server authorization remains authoritative. The public-consultation browser scenario exercises the recurring maintenance and service workflow.

### Crop condition support
`/app/crop-support` is available to Owner, Agricultural Engineer and Admin. Owner submits farm/optional zone/crop/symptoms, bounded evidence images and up to50 attached sensor channels. Catalog loading follows all API pages; changing farm/zone clears incompatible sensor selections. Detail shows original evidence, communication history, status and paged live sensor context. Assigned Engineer can claim/request information/recommend/resolve; reporter Owner can reply while awaiting information; Admin monitors without processing controls. API checks remain authoritative. Failed writes preserve notes/images with explicit reload, and mutation/image-reading state disables competing controls. Uses real crop-support endpoints; no AI diagnosis or fabricated survey/job. The crop-support browser scenario exercises owner/engineer replies, recommendation, resolution and notification read state.

### Browser verification with a disposable database
On Windows with PostgreSQL binaries, .NET EF tooling and Microsoft Edge installed, run from `Code/backend`:

```powershell
./scripts/Test-Postgres.ps1 -PostgresBin 'D:/IDECode/PostgreSQL/18/bin' -Configuration Release -NoRestore -BrowserTests
```
The PostgreSQL harness creates a fresh loopback cluster and builds the backend. The browser runner migrates only that disposable database and starts the actual API on 5189 and Vite on 5179. The full suite also receives password-recovery email through a temporary loopback SMTP mailbox on 5190; it does not send external email. These ports must be free. The harness generates temporary administrator credentials for the development seeder. The monitoring scenario seeds a rental in the disposable database for its fixed gateway. Business actions use the real API and separate browser sessions. Cleanup stops API/Vite/PostgreSQL and removes the temporary mailbox. Application databases are untouched.

Edge is the default browser. Set `E2E_BROWSER` to `chrome` or `firefox` to run the same suite in another browser. Install Playwright Firefox with `npx playwright install firefox`; Chrome and Edge use the installed browser channels. Set `E2E_BROWSER_EXECUTABLE` only when using a separately installed compatible browser binary. For example, before running the command above:

```powershell
$env:E2E_BROWSER = 'firefox'
```

Use `-BrowserSpec users.spec.js` (or another spec basename) to run one scenario. The business scenarios cover consultation through rental activation, mission telemetry and device repair/maintenance; crop support; crop seasons; monitoring/alerts; user management; and emailed password recovery. Failure screenshots/traces stay in ignored `test-results/`; password recovery disables both to keep the emailed code out of these artifacts.

The responsive scenario checks the homepage, four role dashboards and role-specific navigation at 390px and 768px: no page-wide horizontal overflow, menu open/close, Escape focus return and route selection. This checks representative layouts with a disposable database, not all populated forms or physical mobile browsers.
