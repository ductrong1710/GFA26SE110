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
