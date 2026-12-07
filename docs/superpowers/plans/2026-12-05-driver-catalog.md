# Phase 5 — Backend Driver Catalog implementation plan

Goal: receive bounded firmware capabilities and publish a trusted, versioned catalog without changing collection or provisioning.

Spec: workspace master prompt Phase 5 and ESP6288 docs/protocol/DRIVER_MANIFEST.md (Phase 4). User authorized this phase only; no commit/push/merge, no other branch edits.

Architecture: DeviceIntegration Application validates and canonicalizes capability metadata; Infrastructure stores immutable published manifests, driver entries, latest gateway reports and audit events. Existing JWT ManageDevices policy is the publication authority. DeviceKey reports are untrusted observations and cannot publish or change lifecycle. Reports for a sensor gateway relayed by another gateway require the current registration link. No rental entitlement is granted by reporting metadata.

Decisions: four integer-ID tables; additive migration, no seed. SemVer scope is numeric major.minor.patch, no prerelease/build suffix in v1. Published board+firmware versions are immutable; older publication/report cannot replace a newer version. Duplicate payload is idempotent. Canonical SHA256 covers static capability fields, not device health/configured/demo flags. Reports retain demoMode separately. Driver lifecycle is per published entry, with expectedRevision and audit; no delete API. Global catalog advisory transaction lock serializes rare catalog writes and avoids insert races. Admin publication requires an artifact source/reference; it is explicit human trust, not an automatic signature claim.

- [x] Verify previous phase and current Git, baseline Release build/tests using isolated PostgreSQL.
- [x] Add validation/hash unit tests; implement bounded contracts/rules/service under Features/DeviceIntegration/DriverCatalog.
- [x] Add entities/configurations/repository, migration and DI. No existing data/table changes.
- [x] Add Admin read/publish/deprecate/audit/report endpoints and DeviceKey report PUT; test authorization, retries/races, rollback/revisions and immutable versions on PostgreSQL.
- [x] Update API, database, business rules, feature map and phase report; run full Release suite, EF consistency, Git checks and other-branch hash comparison; stop before Phase 6.

Checks: dotnet restore/build/test matching CI, scripts/Test-Postgres.ps1 with D:/IDECode/PostgreSQL/18/bin, dotnet ef migrations has-pending-model-changes with Infrastructure startup factory. Do not apply migrations to shared/application DB. Current BackEnd HEAD is behind its tracking ref; no pull/merge in this task.

Final verification: Release build 0 warnings/errors; catalog20 unit +8 PostgreSQL API PASS. Full suite357 unit PASS, integration393PASS/24FAIL (all failures already in baseline),0skipped. EF no pending model changes. Execution stops at Phase5; no Phase6 work or Git publication. See [full report](../../development/DRIVER_CATALOG_REPORT.md).
