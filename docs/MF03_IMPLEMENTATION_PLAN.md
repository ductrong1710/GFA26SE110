# MF-03 Implementation Plan

Approved plan: 2026-11-16. Implementation in progress; this board tracks verified outcomes, not estimates.

## A. Current Code Audit

Baseline FE c74c4534; BE 670889e4. Existing incident, maintenance, assignment, service plans, reports and replacement repositories are reused. Missing workflows: accept/reject, owner quote consent, supply approval/receipt, owner rework, reviewed return visits. Legacy replacement occurs at final approval and maintenance auto-assigns; both require changes.

## Agreed rules

- Arrival required on assignment; departure/return optional; UTC storage/Vietnam display; 30-minute calendar buffer across MF-02/MF-03.
- Maintenance creates UNASSIGNED jobs for Admin. Technician must accept; rejection permanently excludes that technician for that job.
- Admin determines warranty with evidence. DEVICE/COMPONENT/LABOR/TRAVEL quote lines; owner consent required only above zero.
- Supplies require request, approval, receipt. No general inventory or online payments.
- Physical replacement changes assignment at execution, preserving old device/history. Owner confirms or requests rework; Admin closes last.
- Return-visit requests apply to both installation and service jobs; only Admin approval changes the calendar.
- Every write checks current access, state and revision; repeated request keys must not duplicate side effects.

## B. Master Task Board

| Task ID | Task | Status |
|---|---|---|
| MF03-001 | Audit source v? baseline | Done (source audit; 31 FE + 20 BE unit baseline) |
| MF03-002 | PostgreSQL baseline and fixture | Done for baseline/fixture; route and incident regression resolved, 4 previously failing cases remain — see [review](MF03_002_BASELINE.md) |
| MF03-003 | Schema job/schedule/assignment | Done within schema scope; 16 integration pass — [review](MF03_003_REVIEW.md); legacy upgrade stays in 006 |
| MF03-004 | Schema plan/quote/supply | Done within schema scope; 30 integration pass — [review](MF03_004_REVIEW.md); legacy upgrade stays in 006 |
| MF03-005 | Schema reschedule/audit/idempotency | Done within schema/audit scope; 21 integration pass — [review](MF03_005_REVIEW.md); HTTP coverage and upgrade remain separate |
| MF03-006 | Migration and upgrade preflight | Done on disposable databases; 17 integration pass — [review](MF03_006_REVIEW.md); operating database rollout not performed |
| MF03-007 | Incident retry/scope | Done within backend incident scope; 25 integration + 4 unit pass — [review](MF03_007_REVIEW.md); Owner UI remains 028 |
| MF03-008 | Maintenance UNASSIGNED | Done within backend scope; 4 integration + 8 unit pass — [review](MF03_008_REVIEW.md); UI remains 022 |
| MF03-009 | Availability/blacklist | Done within backend availability scope; 3 integration + 7 unit pass — [review](MF03_009_REVIEW.md) |
| MF03-010 | Assign/accept/reject/start | Done within backend scope; 7 integration + 9 unit pass — [review](MF03_010_REVIEW.md) |
| MF03-011 | Calendar/read/history | Done within backend read-model scope; 5 integration + 5 unit pass — [review](MF03_011_REVIEW.md) |
| MF03-012 | Plan version/Admin review | Done within backend proposal/review scope; 4 integration + 7 unit pass — [review](MF03_012_REVIEW.md) |
| MF03-013 | Owner quote consent | Done within backend consent scope; 5 integration + 2 unit pass — [review](MF03_013_REVIEW.md) |
| MF03-014 | Supply request/approve/receive | Done within backend supply scope; 10 integration + 2 unit regression pass — [review](MF03_014_REVIEW.md) |
| MF03-015 | Execution gates | Done within backend scope; 7 integration + 6 unit regression pass — [review](MF03_015_REVIEW.md) |
| MF03-016 | Replacement at execution | Done within backend scope; 8 integration + 1 unit regression pass — [review](MF03_016_REVIEW.md) |
| MF03-017 | Report/rework | Done within backend report scope; 7 integration + 6 unit regression pass — [review](MF03_017_REVIEW.md) |
| MF03-018 | Owner acceptance/Admin closure | Done within backend scope; 14 integration + 6 unit regression pass — [review](MF03_018_REVIEW.md) |
| MF03-019 | Reschedule request | Done ? backend request scope; see MF03_019_REVIEW.md |
| MF03-020 | Suggest/review schedule | Done ? backend suggestions/review; see MF03_020_REVIEW.md |
| MF03-021 | MF-02 integration | Done ? backend adapter; see MF03_021_REVIEW.md |
| MF03-022 | Admin scheduling UI | Done ? see MF03_022_REVIEW.md |
| MF03-023 | Admin quote/supply UI | Done within FE scope; see [review](MF03_023_REVIEW.md); browser E2E remains 031 |
| MF03-024 | Admin acceptance/history UI | Done within FE scope; see [review](MF03_024_REVIEW.md); browser E2E remains 031 |
| MF03-025 | Technician assignment UI | Done within FE scope; see [review](MF03_025_REVIEW.md); browser E2E remains 031 |
| MF03-026 | Technician execution UI | Done within FE scope; see [review](MF03_026_REVIEW.md); browser E2E remains 031 |
| MF03-027 | Technician report/reschedule UI | Done within FE scope; see [review](MF03_027_REVIEW.md); browser E2E remains 031 |
| MF03-028 | Owner incident/progress UI | Done within FE scope; see [review](MF03_028_REVIEW.md); browser E2E remains 031 |
| MF03-029 | Owner quote/acceptance UI | Done within FE scope; 55 focused tests pass; see [review](MF03_029_REVIEW.md); browser E2E remains 031 |
| MF03-030 | PostgreSQL concurrency tests | Done within selected BE suite; 122 PostgreSQL integration + 33 unit pass; see [review](MF03_030_REVIEW.md); browser E2E remains 031 |
| MF03-031 | Browser E2E/regression | Done for selected MF-03/MF-02 scope; 5 real-browser E2E + 355 FE tests and 37 post-fix regression pass; see [review](MF03_031_REVIEW.md) |
| MF03-032 | Docs/rollout/demo | Documentation and local rehearsal complete; 6 upgrade tests pass; release acceptance pending known UI gap and operational UAT; see [review](MF03_032_REVIEW.md) |

## C. API & Database Changes

Extend existing /api/service-jobs, /api/operations service plans, incident and maintenance APIs. Add assignment accept/reject, owner-decision, supply requests, request-rework and reviewed reschedule requests for service-jobs/installation-jobs. Preserve existing routes and integer identity keys. New migrations only; do not rewrite historical migrations.

Entities: ServiceJobAssignment, ServicePlanDecision, ServiceSupplyRequest/Line, JobRescheduleRequest, MaintenanceScheduleHistory, Mf03CommandReceipt. Extend service plan/report/replacement with version linkage and execution identity. Keep foreign key RESTRICT, unique assignment sequence/current attempt, unique plan version/replacement, active request constraints and occurrence uniqueness.

## D. Implementation Order

Schema/baseline -> incidents/maintenance -> scheduling/acceptance -> quote/consent -> supplies/execution -> reports/closure -> MF-02 return visits -> integration/E2E. Add frontend and tests with each slice, not only at the end.

## E. Test Checklist

- [x] Backend incident retries, outside-farm denial and unknown devices (MF03-007).
- [x] Concurrent maintenance creates one unassigned job per occurrence (MF03-008).
- [x] Calendar boundaries/multiple days/MF-02 overlap; accept/reject/reassign races and permanent rejection history.
- [x] Admin price/warranty snapshot; zero-cost and paid owner decisions; stale quote rejection.
- [x] Supply approve/receive/return quantities, serial reservation races, replacement rollback and no duplicate physical application.
- [x] Report versions, owner rework, Admin closes only after owner confirmation and passing checks.
- [x] Return-visit suggestions/review and MF-02 regression.
- [x] Current roles/scopes, stale revisions, idempotent response and browser error recovery.
- [x] Selected PostgreSQL integration and MF-03/MF-02 real-browser E2E (reviews 030/031).

## F. Completion Criteria

All workflow gates implemented in backend and exposed in role-appropriate frontend; migrations tested from clean and existing schema; integration/concurrency/E2E pass; API/database/business rules and demo documented. No task marked Done without evidence. Do not apply migrations to operational data before upgrade preflight clears active legacy executed/submitted work.

## Verification log

Baseline audit: 31 focused FE tests and 20 BE unit tests passed in planning. Selected PostgreSQL suites have since passed as recorded in reviews 002–007; this is not a full-suite or browser E2E result.

## Handover status — 2026-11-23

Latest evidence supersedes historical checkpoint limitations only for the tested scope: 122 PostgreSQL integration + 33 unit (030); 5 real-browser scenarios, 355 FE tests and 37 focused post-fix regressions (031); 6 upgrade rehearsal tests rerun (032).

32 planned task entries now have scoped implementation/review records. This is **not full release acceptance**: unknown-device incident intake lacks an Admin device-selection UI, browser testing on restored operational data has not run, and production backup/restore, cutover and owner UAT remain pending. Earlier Done labels refer to the scope documented in each review, not the whole MF-03 feature set.

- Demo: [MF03_DEMO.md](MF03_DEMO.md)
- Release/rollback gates: [MF03_ROLLOUT.md](MF03_ROLLOUT.md)
- Final local handover: [MF03_032_REVIEW.md](MF03_032_REVIEW.md)

Priority follow-up: complete the Admin unknown-device selection branch and its E2E test, then rehearse against a separately prepared restored database and obtain UAT sign-off. Do not bypass backend scope/state validation or migration preflight.