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

### Application regressions retained by the tests

1. **Unsaved placement state is lost through browser history.** The three
   history cases in `b913-field-placement.spec.js` reproduce this at 390, 768 and
   1440 pixels. The placement route remounts `InstallationFieldWork`; `FieldDialog`
   initializes from the saved API device rather than the unsaved point, original
   GPS, adjustment reason and notes. Preserve draft state per account, job and
   serial across route changes, and clear it on successful save or explicit
   discard. Keep the revision/conflict and permission checks when restoring it.
2. **An allowed onsite-proposal withdrawal is inaccessible.** The two engineer
   cases in `consultation-b912.spec.js` reach an onsite proposal for which the API
   exposes `canChangeProcessingChannel: true`, but `ConsultationsPage` hides both
   the action and dialog whenever `hasSubmittedSiteVisit` is true. Reconcile that
   gate with Backend's `BUSINESS_RULES.md`, API contract and
   `B912_withdraws_visit_and_preserves_revision` integration coverage. Preserve the
   required withdrawal reason, PayOS reconciliation and pre-departure restrictions.
3. **Retrieval actions are displayed as unknown.** The public paid journey now
   completes service repair, crop conversion and both renewal paths, then stops at
   the first retrieval departure. `RentalRetrievals.jsx` passes already translated
   action labels through `displayStatus`, which expects API enum values. The
   technician's `Xuất phát` action is consequently rendered as `Chưa xác định`;
   administrator actions are affected as well. Render the existing action-label
   mapping directly and retain the current API action and permission checks.

The five mock cases and the public journey remain enabled. Updating test labels
or removing an assertion would not repair these application behaviors. The
retrieval steps after departure have not yet been verified in the public journey.

### Additional renewal-state finding from source review

`RentalRenewals.jsx` includes the display label `Hoàn tất` in its `closed` status
list, while the API returns `Completed`. A completed request consequently remains
expanded and can still display cancellation, reconciliation and deadline controls.
Use the API enum in business-state conditions and translate only the displayed
label. This source finding is separate from the five failing mock assertions;
the repair does not change application code. The public browser scenario opens the
specific renewal only when needed and still verifies access to its appendix.

### Legacy real-API fixtures still need shared Farm hardware

`inventory-catalog`, `online-consultation-postgres` and the PostgreSQL case in
`report-crop-flex` only publish sensor inventory. Current new-Farm reports require
one available, published `UAV` and one `UAV_GATEWAY`. Update those fixtures through
the inventory and public-device APIs before the report is submitted. Keep the
sensor SKU, quantity, stock-conflict and CropFlex snapshot assertions.

The JSON inventory-import entry does not set `deploymentRole`: set it through
`PUT /api/admin/inventory/products/{id}`, or use the typed workbook fixture in
Backend's `FarmMonitoring.PaidBrowser`. Publish the resulting products and verify
their roles and availability in `/api/consultations/rental-catalog`.

Shared Farm assets belong in `farmDevices.devices`, with quantity one per role.
Current reports permit empty `landingPoints` and `gatewayMounts`; the technician
records actual Farm equipment placement later. Keep Zone-specific point matching
and gateway constraints distinct. A shared UAV has an actual Farm position; its
mounted UAV Gateway has no independent GPS position or AE point.

When adding shared assets to pricing fixtures, include their rent in the report
total while retaining the original Zone CropFlex fee and policy assertions.
The existing `verifyRentalReport` helper currently handles `farmKit` inside its
optional Sensor Gateway branch; a standard fixture must also support adding the
Farm pair when no Sensor Gateway is supplied.

### The onsite helper needs an onsite form path

The final default paid-onsite attempt reaches the report editor, then stops at
`verifyRentalReport` filling `Tình trạng trang trại`. The current form intentionally
omits that field for a new `ON_SITE` survey and exposes onsite verification fields
instead. Update the helper's `onSite` branch against those fields and keep its
survey evidence and report lifecycle assertions. This scenario has not yet reached
the Farm-device submission guard or the later report-approval steps; do not count
those downstream steps as verified.

### Coverage in GitHub Actions

The normal Frontend check runs Node/Vitest, and MF04 runs one three-role journey.
The existing MF01 paired workflow is gated to the literal branch
`feature/mf01-b911-fixes-frontend` and pins a separate older Backend commit. A green
PR therefore does not imply all collected UI cases ran. Extend that workflow with
an explicit tested Backend reference and the correct standard/paid fixture groups
before treating the full browser suite as a required check.
