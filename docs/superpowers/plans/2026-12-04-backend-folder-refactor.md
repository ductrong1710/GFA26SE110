# Backend feature folder refactor implementation plan

**Goal:** Organize the current BackEnd by feature inside existing Clean Architecture layers, without changing behavior.

**Architecture:** Move whole files with `git mv`, preserve every C# namespace and byte, project/solution paths, migrations, configurations, seed logic and public contracts. Update only documentation and path references that actually change. Keep compound files and partial implementations together.

**Tech stack:** .NET 10, ASP.NET Core, EF Core/Npgsql, PostgreSQL 18, xUnit, FFmpeg/ffprobe.

**Spec:** User's complete “REFACTOR BACKEND FOLDER STRUCTURE – GFA26SE110”. Current baseline is `ecb68ca68edc9a3305f44a3c9bc24ab17ef3ef71`; the former refactor commit `6fec105` was reverted in `07cd913`. Earlier verification counts do not establish this baseline.

## Constraints

- Work on clean BackEnd checkout. No commits, pushes, merges, branch changes, dependency upgrades, business fixes, new migrations or changes to other branches.
- Existing new inventory, rental, registration, offline-sync and pricing code is authoritative; never restore source from the former refactor.
- Read root AGENTS and current architecture/API/business/device docs. Inventory every tracked file and freeze its hash before moving.
- Retain shared API contracts, current .NET projects (including the paid-browser fixture), scripts, deployment configs, all migration metadata, and docs/superpowers paths.
- Use a disposable PostgreSQL cluster only. Keep credentials out of reports. FFprobe must be on the test process PATH.

## Steps and gates

- [x] Phase 0 — audit: build/test baseline, test discovery, exact old/new mapping; capture controller/method/route/auth metadata, OpenAPI, DI registrations/lifetimes, EF design-time model and SQL. Check pending-model changes without connecting to a database.
- [x] Phase 1 — root/docs: move existing documents, update relative links/source references and README navigation; build.
- [x] Phase 2 — API: classify all controller files, retain compound controllers and namespaces; build and compare route/auth/OpenAPI snapshots.
- [x] Phase 3 — Application: normalize feature groups and relocate feature-owned interfaces; keep shared utilities/interfaces under Common and small features flat; build and unit tests.
- [x] Phase 4 — Domain: group complete entity files, retain shared rules/evidence under Common, no enum/property splitting; build and EF model/schema comparison.
- [x] Phase 5 — Infrastructure: group repositories/mappings, seeder, integrations, options and composition; retain migrations and worker logic; build and DI/EF comparison.
- [x] Phase 6 — Tests: group unit/integration files, shared fixtures/helpers; keep paid-browser entry point and fixture paths unchanged; build and compare full discovery list.
- [x] Phase 7 — verify: Debug/Release builds and PostgreSQL tests, hash all original files, confirm unchanged API/model/DI and exact test discovery, check Markdown targets and diff; write current report and feature map.

## Commands

```powershell
dotnet restore FarmMonitoring.slnx
dotnet build FarmMonitoring.slnx --no-restore
dotnet test FarmMonitoring.slnx --no-build --list-tests
./scripts/Test-Postgres.ps1 -PostgresBin 'D:/IDECode/PostgreSQL/18/bin' -NoRestore -LogName refactor-before.log
dotnet tool restore
dotnet ef migrations has-pending-model-changes --project src/FarmMonitoring.Infrastructure --startup-project src/FarmMonitoring.Api --context AppDbContext --no-build
dotnet build FarmMonitoring.slnx -c Release
./scripts/Test-Postgres.ps1 -PostgresBin 'D:/IDECode/PostgreSQL/18/bin' -Configuration Release -NoRestore -LogName refactor-after.log
git diff --check
git diff --cached --check
```

Use a non-routable loopback database endpoint for the metadata-only EF check. The temporary ignored `.local/refactor` probe never starts hosted workers or database migrations. Do not rebuild outputs concurrently with a testhost holding them. Record genuine baseline failures separately without altering assertions or disabling tests. Deliver `docs/development/BACKEND_REFACTOR_REPORT.md` and `docs/architecture/FEATURE_MAP.md`, including exceptions and unverified integrations.

## Baseline findings

337 unit tests passed. PostgreSQL integration: 404 passed, 5 failed before moving source.
Historical-schema query references approved_rental_farm_json before its migration; four
zone-expansion workflow cases return a version conflict. Preserve these failures as known
issues and compare the full failure set after refactor; do not alter production logic or assertions.

Phases 1–6 passed their build gates. API/action/DI/model/schema snapshots match and test
discovery remains 746. Final Release: 337 unit passed; 373 integration passed / 36 failed.
The 5 baseline failures remain. Newly observed failures: 11 PostgreSQL cleanup timeouts,
19 SiteVisit shared-office/order failures, 1 timing-sensitive alert failure. A fresh-cluster
rerun of their 23 FQNs (34 theory cases) passed 34/34. No test or runtime logic was changed.
Original-source Release comparison for installation/site-visit/alerts: 73/77 passed,
4 known conflict failures; SiteVisit and Alert passed in that run. All verification
commands have finished; complete results and mapping are in BACKEND_REFACTOR_REPORT.md.
Full-suite green/no-regression acceptance remains unverified; report all failures explicitly.
