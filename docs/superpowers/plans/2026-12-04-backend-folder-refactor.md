# Backend feature folder refactor plan

**Goal:** Organize existing files by business feature within the four existing layers, preserving behavior and contracts.

**Architecture:** Move complete files using `git mv`. Retain existing C# namespaces, including controller, DTO, entity, configuration and test identities. Keep migrations and project locations unchanged. No class splitting, dependency changes or new production abstractions.

**Tech stack:** .NET 10, ASP.NET Core, EF Core/Npgsql, PostgreSQL 18, xUnit.

**Spec:** User-provided “REFACTOR BACKEND FOLDER STRUCTURE – GFA26SE110” dated 2026-12-04. Execute on `BackEnd`; do not commit, push, merge or edit other branches.

## Constraints and audit evidence

- Start: clean `BackEnd` at `7774fd8`. Read root `AGENTS.md`; no nested agent files found.
- Inventory all 600 tracked files and map every move before modifying them. The final full old/new table belongs in `docs/development/BACKEND_REFACTOR_REPORT.md`.
- Retain every source byte, namespace, route, policy, JSON contract, validator, query, DI lifetime, seed, migration and snapshot. Only documentation/reference edits are expected.
- Preserve compound files (including embedded contracts/validators/entities) under their principal responsibility. Keep partial repositories together.
- Keep `docs/superpowers` in place. Move only existing historical flow notes to archive. Do not generate empty feature directories.
- Leave local `.env` and credentials untouched. Use only a disposable PostgreSQL cluster for integration tests.

## Execution checklist

- [x] Phase 0: restore/build, full tests via `scripts/Test-Postgres.ps1`, test discovery, EF pending-model check. Capture controller routes/policies, OpenAPI, EF model/schema and DI registration using a temporary ignored probe without starting background workers. Read related frontend/Pi/sensor contracts.
- [x] Phase 1: move existing docs into architecture/api/business/devices/development/prompts/archive; update relative links, root instructions, README navigation and path mentions. Build.
- [x] Phase 2: move all API controllers into the 17 feature groups as applicable; keep shared contracts and HTTP support folders. Build and compare discovered actions/OpenAPI.
- [x] Phase 3: group Application services/contracts/rules/validators and move feature-owned interfaces. Keep small features flat, genuinely common interfaces under Common. Build and run unit tests.
- [x] Phase 4: group complete Domain entity files, move shared evidence and operational rules to Common; keep entity/enum names and namespaces intact. Build and compare EF model/schema.
- [x] Phase 5: group repositories and configurations, place the seeder in Seeders, adapters in Integrations, options and composition in explicit folders. Keep Persistence/Migrations intact. Build, compare DI and EF pending-model check.
- [x] Phase 6: group existing tests by feature and shared helpers/fixtures; keep fixture media and its project path intact. Build and compare the exact discovered test list.
- [x] Phase 7: final restore, Debug and Release builds, full isolated PostgreSQL tests, source/migration hashes, API/DI/model comparisons, documentation links, dependency direction, CI/scripts and git diff checks. Record baseline failures separately; fix only regressions introduced by moves.

## Verification commands

Run from the directory containing `FarmMonitoring.slnx`:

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

For the EF metadata-only check, override the connection with an unused loopback endpoint; never migrate a developer or production database. Record actual outcomes in the final report and provide `docs/architecture/FEATURE_MAP.md` with existing paths only. Independent review follows the final diff; no automatic commit or integration step.
