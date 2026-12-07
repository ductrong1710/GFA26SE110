# IoT Phase 5 — Backend Driver Catalog report

> Update after user-authorized pull: checkout is now `cc55d89`, not the original baseline below. Post-pull verification and C1–C5 decisions are recorded at the end. The original full-suite results remain historical evidence.

## 1. Status

**COMPLETED_WITH_LIMITATIONS**, 05/12/2026 (Asia/Saigon). Phase 5 implementation, targeted PostgreSQL checks, review fixes and final regression comparison complete. All 28 catalog tests pass; the overall Backend suite remains non-green with 24 baseline failures. No Phase 6 implementation.

Phase 4 gate: reread master/progress/report, verify ESP checkout hashes against final manifest (all match), prior evidence 2 firmware builds and 14 host executions PASS. No prior-phase software blocker was found. Current Backend baseline was rebuilt/tested independently; its existing failures below must not be confused with Phase 4 firmware regressions.

## 2. Scope

Main checkout `D:/Learning/SEP/Code/BackEnd`, branch `BackEnd`, baseline HEAD `03599760ac3ab18b141711568382ec2231052840`. Clean before this phase, behind the existing origin/BackEnd tracking ref by 27 commits. No fetch/pull/merge/switch or copying source from another branch. This differs from the newer detached audit checkout baseline; Phase 0's green result is not claimed for this older working tree.

Trusted Admin publication and lifecycle, separate gateway capability observations, schema/hash validation, additive EF/PostgreSQL persistence, API, tests and docs. Existing JWT/current-role policy and DeviceKey authentication reused. No Pi polling/upload implementation, Frontend/catalog inventory linkage, dynamic provisioning/measurement protocol, camera, UAV controller or future-phase scaffolding.

## 3. Files Added / Modified / Moved / Removed

**15 added, 8 modified, 0 moved, 0 removed** in Backend. Workspace progress also updated at `D:/Learning/SEP/docs/development/IOT_IMPLEMENTATION_PROGRESS.md`. Private config/secrets/environment files unchanged. Source paths below are exact; new entries remain untracked until a later authorized staging/commit.

| Change | Actual path |
|---|---|
| Added | `D:/Learning/SEP/Code/BackEnd/docs/development/DRIVER_CATALOG_REPORT.md` |
| Added | `D:/Learning/SEP/Code/BackEnd/docs/devices/DRIVER_CATALOG.md` |
| Added | `D:/Learning/SEP/Code/BackEnd/docs/superpowers/plans/2026-12-05-driver-catalog.md` |
| Added | `D:/Learning/SEP/Code/BackEnd/src/FarmMonitoring.Api/Controllers/DeviceIntegration/DriverCatalogController.cs` |
| Added | `D:/Learning/SEP/Code/BackEnd/src/FarmMonitoring.Application/Features/DeviceIntegration/DriverCatalog/DriverCatalogContracts.cs` |
| Added | `D:/Learning/SEP/Code/BackEnd/src/FarmMonitoring.Application/Features/DeviceIntegration/DriverCatalog/DriverCatalogService.cs` |
| Added | `D:/Learning/SEP/Code/BackEnd/src/FarmMonitoring.Application/Features/DeviceIntegration/DriverCatalog/DriverManifestRules.cs` |
| Added | `D:/Learning/SEP/Code/BackEnd/src/FarmMonitoring.Domain/Entities/DeviceIntegration/DriverCatalog.cs` |
| Added | `D:/Learning/SEP/Code/BackEnd/src/FarmMonitoring.Infrastructure/Persistence/Configurations/DeviceIntegration/DriverCatalogConfiguration.cs` |
| Added | `D:/Learning/SEP/Code/BackEnd/src/FarmMonitoring.Infrastructure/Persistence/Migrations/20261204232855_SensorDriverCatalog.Designer.cs` |
| Added | `D:/Learning/SEP/Code/BackEnd/src/FarmMonitoring.Infrastructure/Persistence/Migrations/20261204232855_SensorDriverCatalog.cs` |
| Added | `D:/Learning/SEP/Code/BackEnd/src/FarmMonitoring.Infrastructure/Repositories/DeviceIntegration/DriverCatalogRepository.cs` |
| Added | `D:/Learning/SEP/Code/BackEnd/tests/FarmMonitoring.IntegrationTests/DeviceIntegration/DriverCatalogApiTests.cs` |
| Added | `D:/Learning/SEP/Code/BackEnd/tests/FarmMonitoring.IntegrationTests/Fixtures/esp8266-driver-manifest.json` |
| Added | `D:/Learning/SEP/Code/BackEnd/tests/FarmMonitoring.UnitTests/DeviceIntegration/DriverCatalogTests.cs` |
| Modified | `D:/Learning/SEP/Code/BackEnd/docs/api/API.md` |
| Modified | `D:/Learning/SEP/Code/BackEnd/docs/architecture/DATABASE.md` |
| Modified | `D:/Learning/SEP/Code/BackEnd/docs/architecture/FEATURE_MAP.md` |
| Modified | `D:/Learning/SEP/Code/BackEnd/docs/business/BUSINESS_RULES.md` |
| Modified | `D:/Learning/SEP/Code/BackEnd/src/FarmMonitoring.Infrastructure/DependencyInjection/DependencyInjection.cs` |
| Modified | `D:/Learning/SEP/Code/BackEnd/src/FarmMonitoring.Infrastructure/Persistence/AppDbContext.cs` |
| Modified | `D:/Learning/SEP/Code/BackEnd/src/FarmMonitoring.Infrastructure/Persistence/Migrations/AppDbContextModelSnapshot.cs` |
| Modified | `D:/Learning/SEP/Code/BackEnd/tests/FarmMonitoring.IntegrationTests/FarmMonitoring.IntegrationTests.csproj` |

## 4. Changes

- Application feature `DeviceIntegration/DriverCatalog`: request/response contracts, repository interface, bounded manifest validator/canonicalizer, orchestration. Controllers call service and never query DbContext. Domain remains EF/HTTP-free; Infrastructure owns PostgreSQL transaction/queries.
- Four simple entities/tables: immutable published manifest releases, per-release driver definitions/lifecycle, latest gateway observations, append-only decision/report audit. Source, actor, timestamps, static metadata/hash, status/revision preserved. No production list of DHT11/SOIL_MOISTURE driver codes in C#; only test fixtures contain real/example codes.
- Trust boundary: Admin JWT + current ManageDevices role publishes a reviewed artifact/source. DeviceKey cannot publish or change lifecycle. Reporting route ID must match authenticated gateway. A direct gateway reports itself; relay requires active UAV_GATEWAY/SENSOR_GATEWAY with active existing registration and SensorNode. Reporting does not grant rental/collection rights. Publication visibility is independent of device connectivity.
- Static capability SHA256 is computed server-side after validation, sorted object keys and sorted driver list, normalized decimal formatting. Runtime health/configured/demo/success do not alter capability hash. Demo is stored independently in observations. No secret or arbitrary unvalidated extension field is retained; remote schema references are rejected and never fetched.
- Numeric major.minor.patch versions only. Same board/firmware retry returns original release; changed metadata at that version conflicts. Older unseen release/report cannot replace newer. Changed driver metadata requires a newer driver version. Exact historical release retry preserves original source/actor/time.
- Report retry refreshes LastReportedAt monotonically without duplicate records/audit. Changed firmware or demo state adds immutable audit snapshot. A changed hash at the same version conflicts. Observations never auto-promote or mutate catalog lifecycle. Matching hash is not firmware attestation.
- ACTIVE/DEPRECATED is scoped to a published driver entry, protected by expectedRevision. Changed status appends actor/reason/previous/new state/time; stale retry conflicts. History remains readable; no hard-delete API. New release entries are independently reviewed/published ACTIVE; deprecation of an old entry does not silently disable deployed nodes.
- Transactions use one dedicated PostgreSQL advisory catalog lock, uniqueness and restrictive FKs; gateway/registration share locks protect relay checks. Success occurs after commit. Metadata writes are expected low-frequency; no telemetry path uses this lock.
- Full contract/demo: [DRIVER_CATALOG.md](../devices/DRIVER_CATALOG.md). API.md, DATABASE.md, BUSINESS_RULES.md, FEATURE_MAP.md updated. Swagger sees typed new controllers/contracts and existing envelopes.

## 5. Verification

### Baseline checks

Restore PASS; Release build PASS, 0 warnings/errors. Full baseline test run: **337/337 unit PASS; integration 384 PASS /25 FAIL /0 SKIP out of409**, duration integration15.9033 minutes. Runner fails because tests failed. Initial attempt could not auto-discover PostgreSQL; rerun supplied `D:/IDECode/PostgreSQL/18/bin`. This is an environment path issue, not absent PostgreSQL.

### Phase 5 checks

- First targeted run after implementation: **13 unit +6 API/PostgreSQL tests PASS**. Runner returned3 after successful tests because pg_ctl status reports the already-stopped isolated cluster; test outputs/TRX confirm pass. This existing runner exit-code behavior was already documented in Phase0; script was not changed to conceal it.
- Review found incomplete nonnumeric default validation and NUL values accepted until jsonb write. Added7 unit regression cases: all7 failed with expected assertion before fix. Implemented recursive default checks and NUL rejection, plus API regression for publish/report400/no persistence. Read-only follow-up reviewer reported both findings resolved, no additional actionable finding in those fixes.
- Final targeted run after all fixes: **20/20 unit +8/8 API/PostgreSQL PASS** (TRX recorded). Added route-collision coverage for driver codes AUDIT/REPORTS; Admin report/audit endpoints use `/reports/latest` and `/audit/events`.
- Initial full Release rerun was interrupted without a final TRX summary; partial results are not counted as a completed run. Its isolated cluster was confirmed stopped; files retained for evidence. A fresh full run on final source uses `phase5-final-complete.log` / `final-complete-runner.log`. Final build PASS (28.61s,0warnings/errors); full test outcome: **357/357 unit PASS; integration 393 PASS /24 FAIL /0 SKIP out of417**, integration duration14.4025 minutes. Total774 executed (750PASS/24FAIL), versus baseline746; all original test cases retained and28 new catalog cases pass. Comparison uses test-name multiplicities because xUnit truncates some theory display names. No new failing case relative to baseline. The previously failing MP4 case now passes with ffprobe available; the other24 failures remain (19SiteVisit,4PaidInstallation,1historical schema fixture). Runner exit1 correctly reports test failure. Its isolated PostgreSQL cluster was stopped and removed by the existing runner.
- EF has-pending-model-changes PASS (no drift). New migration has only4 CreateTable operations plus their indexes/FKs; no legacy model line removed in snapshot diff. Existing200 migration files unchanged; no seed/old-column/data transformations.
- Phase4 real C++ DriverManifest serializer generated the complete ESP8266 fixture using physical build mode with mocked GPIO/DHT. New PostgreSQL test publishes that actual payload. This proves serializer/API contract compatibility in simulation, not a real ESP→Pi→HTTP exchange.
- Targeted API coverage: offline publication; concurrent duplicate publication/report; same-version conflict; numeric downgrade; driver deprecation race/stale revision/history; anonymous/Owner/Engineer/device/human separation; wrong route/source and disabled gateway; registered relay and revocation; invalid payload/schema; historical migration preserves gateway/users and unique constraints; review regressions for invalid defaults/NUL. Old assertion/test source files unchanged.
- All new rows live in disposable PostgreSQL test databases created by repository runner/fixtures; no application/shared/production DB migrated. Existing `.env`, credentials and EF history untouched. ffprobe added to final test process PATH from existing `.local/ffmpeg/bin`; not a product configuration edit.
- Git diff --check PASS at inspection; index empty, HEAD unchanged. Pi/ESP6288/FrontEnd file+HEAD snapshots unchanged. Final document/link/hash check PASS; all non-document files still match the manifest taken for the final Release build. No source edits occurred after that build.

Commands (working directory `D:/Learning/SEP/Code/BackEnd`):

```powershell
dotnet restore FarmMonitoring.slnx
./scripts/Test-Postgres.ps1 -PostgresBin D:/IDECode/PostgreSQL/18/bin -Configuration Release -NoRestore -LogName phase5-baseline.log
dotnet test tests/FarmMonitoring.UnitTests/FarmMonitoring.UnitTests.csproj --no-restore --filter FullyQualifiedName~DriverCatalogTests
./scripts/Test-Postgres.ps1 -PostgresBin D:/IDECode/PostgreSQL/18/bin -Configuration Debug -NoRestore -Filter 'FullyQualifiedName~DriverCatalog' -LogName phase5-targeted2.log
# Final runner's process PATH includes the existing .local/ffmpeg/bin.
./scripts/Test-Postgres.ps1 -PostgresBin D:/IDECode/PostgreSQL/18/bin -Configuration Release -NoRestore -LogName phase5-final-complete.log
# EF tooling uses a placeholder localhost:1 connection and never connects/migrates shared DB.
dotnet ef migrations has-pending-model-changes --project src/FarmMonitoring.Infrastructure --startup-project src/FarmMonitoring.Infrastructure --context AppDbContext --configuration Release --no-build
git diff --check
git status --short --branch
```

Migration generated with repository dotnet-ef10.0.12, `migrations add SensorDriverCatalog`, Infrastructure project/startup and AppDbContext, output Persistence/Migrations. Tests apply it to isolated DB only. Artifact ID uses EF UTC timestamp `20261204232855`; client-facing report date is05/12/2026 Asia/Saigon.

Evidence root: `D:/Learning/SEP/.iot-phase5/logs/`: before.json, baseline-restore.log, baseline-runner.log, baseline-failures.json, unit-red.log, unit-first.log, targeted2-runner.log, schema-review-red.log, final-runner.log (interrupted), final-complete-runner.log, final-targeted-results.json, final-results.json, final-review.json, final-manifest.json, migration-add.log, final-ef-model.log, schema-additivity.json, compatibility.json, change-inventory.json. Detailed test output remains Backend `.local/phase5-{baseline,targeted2,final,final-targeted,final-complete}.log` and TRX under both test projects' TestResults. Local artifacts are ignored; no secrets copied to report.

## 6. Compatibility

Existing controllers, authorization files,123 existing C# test files,200 legacy migration files byte-identical to baseline. Existing code changes are DI registration and DbSet additions only; new EF configuration discovered by the existing assembly scan. SDK/packages/options/CI behavior unchanged. DB additions are isolated to new catalog tables; restrictive FKs prevent silent loss of related history. Existing gateway heartbeat, mission/launch, telemetry, sync batch idempotency, rental and sensor registration APIs are not modified.

Pi, ESP6288 and FrontEnd source/HEAD remain unchanged. Current firmware measurement fields/channelCode remain as before; new uppercase measurementCode only describes metadata. Gateway reporting request contract is documented for Phase6; no caller in Pi has been added yet. ESP32 not touched. No physical hardware/SSH/flight or Wi-Fi operation performed.

## 7. Known Issues and limits

Baseline failures below occurred in the Release binary built before Phase5 source implementation. They are not repaired here because catalog scope excludes consultation/payment/installation changes. Final comparison found no additional failing test case: all24 final failures were present in the baseline, with the same error categories. This does not establish that these existing workflow failures are harmless. The working checkout is27 commits behind its tracking ref; no unrequested merge was used to resolve those failures.

| Baseline failing case | Observed error |
|---|---|
| `SiteVisitTests.B912_switches_only_after_payos_confirms_link_closed_and_unpaid(providerState: "Pending", afterCancel: "Paid", allowed: False)` | BadRequest: {"success":false,"message":"Validation failed.","errors":[],"traceId":"0HNQIBMOARIRQ"} |
| `SiteVisitTests.B912_withdraws_visit_and_preserves_revision(phase: "APPROVED_FREE")` | BadRequest: {"success":false,"message":"Validation failed.","errors":[],"traceId":"0HNQIBMOARIR4"} |
| `SiteVisitTests.Visit_without_confirmed_schedule_cannot_depart` | BadRequest: {"success":false,"message":"Validation failed.","errors":[],"traceId":"0HNQIBMOARJ98"} |
| `PaidInstallationWorkflowTests.B13_uses_active_farm_through_scoped_installation_and_payment(late: False)` | {"success":false,"message":"Hồ sơ đã được cập nhật ở một phiên làm việc khác. Vui lòng tải lại dữ liệu.","errors":[],"traceId":"0HNQIBMOARCR8"} |
| `SiteVisitTests.B912_switches_only_after_payos_confirms_link_closed_and_unpaid(providerState: "Unknown", afterCancel: "Unknown", allowed: False)` | BadRequest: {"success":false,"message":"Validation failed.","errors":[],"traceId":"0HNQIBMOARIS5"} |
| `SiteVisitTests.B912_withdraws_visit_and_preserves_revision(phase: "APPROVED_UNPAID")` | BadRequest: {"success":false,"message":"Validation failed.","errors":[],"traceId":"0HNQIBMOARIQ3"} |
| `SiteVisitTests.Approval_of_zero_fee_visit_confirms_schedule_without_payment` | BadRequest: {"success":false,"message":"Validation failed.","errors":[],"traceId":"0HNQIBMOARJ0T"} |
| `SiteVisitTests.Calendar_blocks_same_engineer_across_Vietnam_midnight_but_not_other_engineers` | BadRequest: {"success":false,"message":"Validation failed.","errors":[],"traceId":"0HNQIBMOARIU3"} |
| `SiteVisitTests.B912_withdraws_visit_and_preserves_revision(phase: "RETURNED")` | BadRequest: {"success":false,"message":"Validation failed.","errors":[],"traceId":"0HNQIBMOARIPO"} |
| `SiteVisitTests.Admin_office_catalog_supports_multiple_offices_and_snapshots_the_selected_location` | Assert.Equal() Failure: Values differ |
| `PaidInstallationWorkflowTests.B13_uses_active_farm_through_scoped_installation_and_payment(late: True)` | {"success":false,"message":"Hồ sơ đã được cập nhật ở một phiên làm việc khác. Vui lòng tải lại dữ liệu.","errors":[],"traceId":"0HNQIBMOARD2R"} |
| `PaidInstallationWorkflowTests.B2_2_2_zone_expansion_reuses_active_farm_gateway_for_new_zone_registration` | {"success":false,"message":"Hồ sơ đã được cập nhật ở một phiên làm việc khác. Vui lòng tải lại dữ liệu.","errors":[],"traceId":"0HNQIBMOARHR0"} |
| `SiteVisitTests.B912_late_departure_is_allowed_and_legacy_survey_requires_arrival_and_start` | BadRequest: {"success":false,"message":"Validation failed.","errors":[],"traceId":"0HNQIBMOARIT6"} |
| `PaidInstallationWorkflowTests.B133_saves_verification_and_only_publishes_the_approved_snapshot` | {"success":false,"message":"Hồ sơ đã được cập nhật ở một phiên làm việc khác. Vui lòng tải lại dữ liệu.","errors":[],"traceId":"0HNQIBMOARFLP"} |
| `UavServiceTests.Mp4_upload_retry_range_playback_and_membership_revocation_are_enforced` | Assert.Equal() Failure: Values differ |
| `SiteVisitTests.Approved_but_unpaid_quote_can_be_replaced_only_as_new_unapproved_revision` | BadRequest: {"success":false,"message":"Validation failed.","errors":[],"traceId":"0HNQIBMOARJ18"} |
| `SiteVisitTests.B912_switches_only_after_payos_confirms_link_closed_and_unpaid(providerState: "Paid", afterCancel: "Paid", allowed: False)` | BadRequest: {"success":false,"message":"Validation failed.","errors":[],"traceId":"0HNQIBMOARISG"} |
| `SiteVisitTests.Travel_fee_versions_reject_stale_quotes_and_keep_submitted_prices` | BadRequest: {"success":false,"message":"Validation failed.","errors":[],"traceId":"0HNQIBMOARJ27"} |
| `OnlineConsultationReportTests.Schema74UpgradePreservesApprovedSnapshotAndAdminInitializesHoldOnce` | Npgsql.PostgresException : 42703: column d.approved_rental_farm_json does not exist |
| `SiteVisitTests.B912_withdraws_visit_and_preserves_revision(phase: "PENDING")` | BadRequest: {"success":false,"message":"Validation failed.","errors":[],"traceId":"0HNQIBMOARIQP"} |
| `SiteVisitTests.Concurrent_confirm_and_schedule_record_one_payment_and_restrict_bill_access` | BadRequest: {"success":false,"message":"Validation failed.","errors":[],"traceId":"0HNQIBMOARJ8T"} |
| `SiteVisitTests.Calculated_quote_return_then_channel_change_preserves_old_quote` | BadRequest: {"success":false,"message":"Validation failed.","errors":[],"traceId":"0HNQIBMOARIUE"} |
| `SiteVisitTests.B912_withdraws_visit_and_preserves_revision(phase: "APPROVED_FREE_DEPARTED")` | BadRequest: {"success":false,"message":"Validation failed.","errors":[],"traceId":"0HNQIBMOARIQE"} |
| `SiteVisitTests.Paid_scheduled_visit_can_depart_before_appointment_and_repeated_request_is_idempotent` | BadRequest: {"success":false,"message":"Validation failed.","errors":[],"traceId":"0HNQIBMOARIRF"} |
| `SiteVisitTests.B912_switches_only_after_payos_confirms_link_closed_and_unpaid(providerState: "Pending", afterCancel: "Cancelled", allowed: True)` | BadRequest: {"success":false,"message":"Validation failed.","errors":[],"traceId":"0HNQIBMOARISR"} |

Grouping:19 SiteVisit tests (18validation failures and1office count expected3/actual27),4 PaidInstallation workflow conflicts,1 historical schema fixture (`approved_rental_farm_json` absent),1 MP4 verifier unavailable. The MP4 failure is environmental and final execution supplies ffprobe. Exact causes of all commercial workflow failures have not been repaired/fully diagnosed; do not claim they are harmless or that the full CI is green.

Limits: schema is a bounded documented JSON Schema subset, not a general-purpose engine. Trust is reviewed Admin publication, not signed firmware attestation. Board identities are syntactically validated and reviewed by Admin; gateway-reported board/model remains an observation. No hardware provenance, real gateway credentials, network RTT, field devices or whole-chain end-to-end tested. JSON body-size attributes are honored by Kestrel but TestServer logs unsupported transport limit warnings; inner64KiB manifest validator is exercised. Old framework migration probe logs can contain expected relation-not-found diagnostics; use TRX outcomes rather than counting log lines containing 'Failed'.

The entire suite must be reported non-green while any baseline failures remain. New feature tests can pass without establishing deployment readiness. Before advancing/deploying, inspect the known failing branch baseline and current refs; do not auto-pull or silently fix unrelated business rules.

## 8. Next Phase

Phase6 — Pi Driver Manifest Synchronization: **NOT_STARTED**. No Pi client, gateway timer, manifest upload or offline retry queue code added in this phase. Further work requires a new user request and review of unresolved baseline test gate.

## 9. Progress

Workspace `D:/Learning/SEP/docs/development/IOT_IMPLEMENTATION_PROGRESS.md` records Phase5 COMPLETED_WITH_LIMITATIONS and Phase6 NOT_STARTED. Final build/tests, baseline comparison and evidence are recorded. The unresolved Backend baseline gate must be reviewed before advancing/deploying. No stage, commit, push or merge.

## 10. Execution Status

PHASE 5 FINISHED.

EXECUTION PAUSED.

WAITING FOR USER AUTHORIZATION TO START THE NEXT PHASE.

## Post-pull verification — 05/12/2026

User authorized pull and explicitly selected both versions for C1–C3 documentation and both implementations for C4–C5. BackEnd fast-forwarded57 commits from0359976 tocc55d898966c34642bedd8cf98173e14181b8f39; HEAD matches fetched origin/BackEnd. No local commit or push.

- C1 API.md, C2 DATABASE.md, C3 BUSINESS_RULES.md: conflicts were independent sections appended at EOF. All upstream text and Phase5 sections retained, each once.
- C4: keep existing static InstallationHardwareCatalog for SKU/pin validation and dynamic Phase5 catalog for reviewed manifests/observations. No integration or replacement performed.
- C5: preserve upstream SOIL_MOISTURE_ANALOG/NODEMCU_V2_ESP12E and firmware SOIL_MOISTURE/ESP8266 identities. They are not assumed equivalent; future integration requires explicit mapping. Existing channel contracts remain unchanged.
- DI and model snapshot merged automatically. All23 local files survived; only three documentation files, DI and snapshot changed while combining upstream with the saved Phase5 work. No conflict markers/unmerged entries, index empty.
- Release build PASS,0warnings/errors. EF has-pending-model-changes PASS. All367 unit cases PASS,0skip; targeted DriverCatalog20unit +8PostgreSQL integration PASS. Repository test wrapper returns3 from its existing pg_ctl status cleanup behavior; TRX confirms test success. No shared/application DB migration.
- Full integration suite was NOT rerun after pull. Earlier24failures belong to0359976 and must not be presented as current failures or as fixed oncc55d89 without a new full run.
- Evidence: `.iot-phase5/logs/post-pull-{build,ef,units,targeted}.log`, post-pull-results.json, Backend `.local/phase5-post-pull.log`. Backup23files: `D:/Learning/SEP/.iot-phase5/pre-pull-20261205`; safety stash `safety-before-pull-BackEnd-20261205-phase5` retained.
- Phase6 remains NOT_STARTED. Local Phase5 changes remain uncommitted; no firmware/Frontend changes.
