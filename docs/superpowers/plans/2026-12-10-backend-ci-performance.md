# Backend CI performance implementation plan

**Goal:** Run PostgreSQL integration tests on four independent runners without changing test or production behavior.
**Spec:** Owner's CI Performance Optimization request, 2026-12-10.
**Architecture:** Preserve shared xUnit collections as indivisible groups; discover tests from the current Release assemblies; validate a reviewed group manifest and generate four class-prefix filters, verified against exact discovered method/case multisets. Build/EF validation once in a gate job, unit independently, integration on four disposable PostgreSQL 18 instances, aggregate all artifacts with fail-closed reporting.
**Tech stack:** GitHub Actions, .NET 10/VSTest/xUnit, PostgreSQL 18, Python standard library.

## Constraints

- No changes to src, tests, existing migrations, assertions or fixture behavior.
- No full local application suite, workflow dispatch, commit, push or merge.
- Preserve concurrency cancellation, 60-minute timeout, database safety checks and actual PostgreSQL.
- Existing failing tests remain failing. Performance targets are not benchmark results.

## Execution

- [x] Audit current baseline, collections, per-test migrations, media and dependency setup.
- [x] Add manifest + discovery/filter validation with synthetic script tests; retain theories and reject new unmapped classes or collection changes.
- [x] Split workflow, preserve EF validation, cache NuGet packages only; restore/build once per job rather than transfer MVC test binaries with absolute paths.
- [x] Add per-job status and aggregate TRX reporting, missing/failed report gates and top 20 measured durations.
- [x] Validate YAML/Actions where tools available, script self-tests, Release build and discovery only; record remaining runtime checks.
- [x] Update existing CI guide with mapping, estimates, costs, isolation, limitations and benchmark instructions.

Ruling: keep shared PostgreSQL Auth collection intact. A random database per ApiFactory does not establish independence of tests sharing that same factory. Do not trade fixture semantics for an unmeasured 8–12 minute target.
