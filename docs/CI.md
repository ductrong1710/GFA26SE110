# Frontend CI

`.github/workflows/frontend-ci.yml` runs on pushes and pull requests to `FrontEnd`
(case-sensitive), and supports manual dispatch. The repository root on this branch
contains `package.json`; the workflow does not use a nested frontend directory.

The Ubuntu runner uses Node.js 22, caches npm downloads using `package-lock.json`,
and runs `npm ci`, `npm run lint`, `npm test`, then `npm run build`. Tests include
the existing user-management suite plus boundaries, gateway credentials and Tello.
A failed command fails the job. Successful builds upload `dist/` for 14 days.

No backend, database or GitHub Secrets are needed. This workflow does not deploy.
Push the resolved merge and workflow to activate CI. Manual dispatch requires the
workflow on the repository default branch. Optionally require the `Lint, test and
build` check in GitHub branch protection after its first run.

## CI #96 fixture alignment (UNVERIFIED)

Static review of commit `2feb9bd106aa73cc389bc8f5f2cf32c7963aa62e` aligns the four
reported Vitest failures with the current UI. The geographic overview selector
checks `North · 2 thiết bị`, retaining the five Leaflet overlays and Zone ID
assertion. Both linked/unlinked proposal cases use the current deposit button
label, retaining confirmation evidence, receipt images, revision and submission
payload checks, with an explicit `confirm-plan` assertion.

The farm survey fixture uses real `MemoryRouter` navigation and an `Outlet`
providing `farmWorkspace`. It checks the survey link's href, tab index and focus,
the resulting URL, AE survey details and the related proposal dialog, with no
editing controls or write requests. Dialog browser APIs are supplied locally
and restored after React cleanup; Router and page components are not mocked.

Backend `docs/api/API.md` (linked survey access and proposal confirmations) and
`docs/business/MF01_BUSINESS_WORKFLOWS.md` (survey workflow) were reviewed. These
test-only changes preserve the existing UI, permissions and API contracts, so
business workflow documentation does not need changes. No tests, lint, build,
browser or Actions were run, and nothing was pushed. The supplied 386/390 result
predates this patch; CI success and real keyboard interaction remain unverified.

## Component test browser APIs

The paid-installation component fixture supplies `ResizeObserver` before each
test and restores globals only after React cleanup. Accepting an installation
assignment mounts Ant Design tabs in the asynchronously loaded stock-preparation
view. The test waits for that resulting view as well as the acceptance notice,
so the fixture covers the complete transition. Without the observer fixture, the
later effect can throw even when the earlier assertions have already passed.
Vitest's unhandled-error checks remain enabled and still fail the CI job.

## Browser suites and isolated fixtures

`npm test` covers Node and Vitest tests. Playwright browser acceptance is a
separate check: `.github/workflows/mf04-browser.yml` starts a disposable API,
PostgreSQL database and loopback SMTP mailbox, then runs `crop-support.spec.js`.
Both checks must be inspected when reviewing a FrontEnd commit.

Keep accessible names and visible history assertions aligned with the current
Vietnamese UI. Internal API status codes remain unchanged. MF04 scopes localized
history assertions to the report's history entries and uses named `test.step`
blocks. Action and navigation timeouts are shorter than the complete scenario;
browser cleanup preserves the original failing operation.

The UI suite contains different fixture groups. `npx playwright test --list`
lists the collected cases without implying they can share one environment:

- Route-mocked UI tests still use the standard harness and its isolated API marker.
- Standard API/browser tests use API port 5189, frontend port 5179 and the loopback
  mailbox. SQL-assisted tests also require the real `psql` path and the complete
  `TEST_POSTGRES_CONNECTION` value. `farm-incident` and `vietnamese-workspace`
  additionally verify the native disposable cluster's `postmaster.pid`.
- Paid, routing, monitoring and clock-driven fixtures use `FarmMonitoring.PaidBrowser`
  with API port 5191 and frontend port 5192. Select each fixture separately using
  the environment flags documented in Backend's
  `docs/development/RUN_BACKEND_LOCAL.md`; the runner selects one scenario per run.

Use Backend's existing `scripts/Test-Postgres.ps1 -BrowserTests` with explicit
`-BrowserSpec` selections for the standard group, or `-PaidBrowserTests` with the
appropriate fixture flag for the paid group. Preserve all API/database/mailbox
identity checks. Never point browser tests at a shared development API or database.
Report passed, failed and skipped cases separately, with the exact FrontEnd and
BackEnd commits and browser used. A skipped fixture is not verified coverage.

The December 2026 CI repair aligns browser selectors and fixture expectations with
the existing UI. Backend's `docs/business/MF04.md`, the relevant MF01 workflow and
API contracts were reviewed; these test-only changes do not introduce or change
an application workflow.

## Findings from the December 8, 2026 browser review

The CI repair was verified independently of the broader browser suite. Frontend
lint, Node/Vitest tests, build and MF04 browser acceptance passed on the repair PR.
Backend's paired repair passed all 409 unit and 514 PostgreSQL integration tests.
The PR descriptions record the tested commits and GitHub Actions runs.

The broader review used Chromium headless, disposable PostgreSQL 18, a real API
and loopback email. Mocked cases are identified separately from real API cases.
For local runs, `E2E_BUILD_PREVIEW=1` and one Playwright worker avoid contention
from repeatedly loading the development module graph. Close every manually
created browser context in `finally`; otherwise prior pages continue polling
while later scenarios run. Edge-specific rendering was not verified in this
review.

### Local follow-up: static review only (UNVERIFIED)

The follow-up starts from Frontend `c8a8118174933b992f387f7b03d7a318f8744f6b`
and Backend `9927e7384c11381a915aadc7ce0ea0801ae5b476`. The earlier results above
predate these edits. No tests, build, lint, browser, API, database or workflow were
run for this follow-up, and no changes were pushed.

- Retrieval action labels now use the existing Vietnamese mapping directly.
  The API-provided action list and permissions remain authoritative.
- Placement drafts live outside the route, keyed by account, job and serial.
  The point, original GPS, adjustment reason, notes, hardware inputs and original
  revision survive Back/Forward within the tab. Successful saves and explicit
  cancellation clear the draft; logout/account changes clear all drafts. A full
  document reload clears this memory-only draft. Restoring does not advance the
  revision or bypass permissions/HTTP 409. After a conflict, cancel the stale draft
  and reopen to start from the latest API state. The 390/768/1440 regression cases
  retain their assertions and additionally check explicit cancellation.
- Consultation channel action and dialog use the API capability with existing
  assignment, workflow and version guards. Withdrawal reason, PayOS reconciliation
  and Backend departure/payment restrictions are unchanged.
- Renewal terminal-state checks now use `Completed`, retaining Vietnamese labels
  and appendix access. This was a source finding, not an additional failing UI case.

### Real-API and onsite fixtures (UNVERIFIED)

`publishFarmKitFixture` imports one UAV and one UAV Gateway, assigns each role via
`PUT /api/admin/inventory/products/{id}`, publishes rentable products, and checks
role, quantity and rent in the engineer rental catalog. `inventory-catalog` seeds
these only after its initial catalog/pagination assertions. The online and onsite fixtures also prepare this kit before opening the report.

`farmKitProposal` supplies the two public product IDs with quantity one, independently
of optional Zone Sensor Gateways. Farm landing/mount arrays remain empty: actual
Farm placement belongs to the technician workflow. Zone device point, gateway,
serial and GPS checks remain intact. Farm rent uses the longest Zone term; the
stock-conflict checks and immutable rental price snapshots
remain asserted. Report total assertions include the added Farm rent.

The ON_SITE helper fills the actual form, selects onsite source information,
marks address/crop/monitoring and the drawn Farm boundary as verified, and marks
Zone power explicitly while retaining automatic observed Zone checks. It retains
survey images and verifies the source/check data across report revisions. It no
longer fills the absent new-survey farm-description field. The later submission,
return, approval and return-trip steps still require execution evidence.

### Paired browser workflow configuration (UNVERIFIED)

`mf01-browser.yml` applies to same-repository pull requests targeting `FrontEnd`,
including `fix/frontend-ci-ui-suite`; there is no literal feature-branch gate.
It pairs the exact PR head SHA with Backend
`8ad12832aa222dcc39116c1452a0df40a52ecbaf` (variable rental terms and PDF article counts). Advance that pin
explicitly when the paired Backend contract changes. Each job records both SHAs.

- **Mock UI:** Windows native disposable harness, API 5189 / frontend 5179,
  `E2E_SUITE=mock`, `E2E_PAID_FIXTURE=0`, explicit routed-spec list.
- **Standard API/PostgreSQL:** the same native harness with `E2E_SUITE=standard`,
  a fresh cluster per spec, real `psql`, mailbox and `postmaster.pid` checks.
  Windows must provide native PostgreSQL binaries under `C:/Program Files/PostgreSQL`.
  The harness retains its `-BrowserTests` path; it does not run .NET test suites.
- **PaidBrowser:** Ubuntu with disposable PostgreSQL 18, API 5191 / frontend 5192.
  Separate matrix entries select onsite (default), online, public consultation,
  site-visit UI, monitoring, balance, deposit, staff notices, Farm and inbox scrolling.
  Each entry sets only its corresponding fixture flag; the runner sets
  `E2E_PAID_FIXTURE=1`. SQL-assisted fixtures receive the native `psql` path.

Paid deposit/notices share a spec with existing fixture guards: skipped cases are
not coverage and must be reported separately from executed cases.

The hosted matrix is UNVERIFIED for the CropFlex retirement. Local Edge runs
covered the paired PostgreSQL online rental report, desktop and mobile survey
validation, multi-Zone review, and the remaining pricing tabs at 1440, 768 and
390 px. The pricing and responsive validation cases use API fixtures.

### Rental-only contracts after CropFlex retirement

The regression exercises Admin staging, explicit terms approval, owner confirmation and rental-only deposit calculations. It also verifies the historic fee blocks a new checkout while the existing recorded transaction remains available. Use the disposable PostgreSQL harness with PayOS mock and the test mailbox.

### SmartFarm V3.0 contracts

The isolated contract fixtures load the official 19-article template through the terms API. The contract suite verifies 30% and 40% deposit snapshots, the edition and demonstration label, signature hashes and preserved history. Set SMARTFARM_V3_PDF_OUTPUT for sample exports from the PostgreSQL integration test. The browser exercises Admin review and approval plus FarmOwner signing and the paid installation workflow.
