# Ground Collection implementation plan

**Goal:** Execute an explicitly scheduled sensor collection mission on the Pi without aircraft control, using the existing authenticated device API, SQLite journal and sync outbox.

**Architecture:** Add an explicit execution mode with backward-compatible UAV default. Ground missions use a revision-bound start and completion protocol; existing sync owns reading and attempt acknowledgement. The Pi persists intent before remote transitions and reconciles uncertain responses before further collection. Web creation and monitoring branch on mode without changing role policies.

**Tech stack:** ASP.NET Core / EF PostgreSQL; Python 3.11+ / SQLite; React / Vite.

**Specification:** User's Phase 2 Ground Collection request, and existing API/business documentation in this branch. The updated API document records the final wire contract.

## Constraints and decisions

- Three independent root codebases: `ground-backend`, `ground-pi`, `ground-frontend` worktrees under `D:/IDECode/CodexData/home/worktrees`, each based on the matching remote branch. No cross-branch merge.
- No push, CI dispatch, production database or real Pi/UAV operations. Focused tests use disposable files, loopback mocks and explicitly isolated databases only.
- `executionMode` is `UAV_FLIGHT` by default and `GROUND_COLLECTION` only when explicitly requested. Keep deployed Pi behavior by defaulting `ground_collection_enabled` to false.
- Retain the current UAV_GATEWAY hardware classification for the assigned Pi and its rental entitlement; classification does not imply a flight. Ground has no UAV or flight waypoint requirement.
- Preserve human role/farm/mission-owner permissions. Ground start/complete belong to the assigned authenticated gateway, not a human JWT.
- Ground download/start/complete and sync bind `planRevision`. Add authenticated mission-state GET for restart and lost-response reconciliation.
- All outcomes must be durable and acknowledged. Complete derives COMPLETED only when all targets succeeded with real accepted mission readings. Once every target is terminal, any FAILED/TIMEOUT/SKIPPED yields FAILED. No new records yields SKIPPED, not success.
- A measurement's source timestamp may predate the mission: validate collection time against its execution window without rewriting measuredAt, sourceRecordKey, batchKey or assigning old null-mission records to a mission.
- Outstanding/rejected data remains durable and blocks automatic completion. Cancellation/revocation stops new collection; no unscoped fallback while a ground mission is unresolved.

## Lifecycle comparison

Existing: scheduled plan -> downloaded -> ready -> aircraft preflight/readiness/approval/consume -> executing -> collection/sync -> terminal result. Aircraft control is intentionally unavailable.

Ground: scheduled plan -> SQLite downloaded + revision ACK -> ready -> durable start intent -> ground/start -> confirmed RUNNING/local EXECUTING -> per-target collection -> pending sync -> readings and attempts ACK -> complete request -> confirmed COMPLETED or FAILED. Restart reconciles the same mission/revision; it does not enter aircraft recovery or invent a flight.

## Implementation tasks

- [x] Backend: update Mission entity, request/response contracts, validators, MissionLifecycle/Tello/launch rules, repository entitlement/locking, EF mapping/additive migration/snapshot; add ground start, revision-aware downloaded/complete, state GET; extend existing sync validation, truthful attempts and completion checks. Tests cover valid creation, invalid scope/revision/schedule, retries, duplicate/rejected sync and UAV safety. Update API and business documentation.
- [ ] Pi: update config, plan validation, MissionEngine, Runtime, collection authority, existing outbox and additive SQLite state as required. Persist attempts/intents, reconcile status, gate target collection, preserve immutable data and ACK ordering. Tests cover fake ESP reads, empty/offline/timeout, restart, sync/complete ACK loss, partial rejection and no aircraft calls. Update config examples/deployment/checklist.
- [ ] Frontend: mode-aware creation/list/detail and service mapping; ground gateway/zone/sensor schedule without flight fields, honest counts/outcomes/transfer and reading links. Tests cover modes, permissions and no flight UI for ground. Update user-facing documentation.
- [ ] Cross-codebase review: compare wire casing/fields, retry semantics, timestamp boundaries, status and revision, record counts, source identity and migration compatibility. Run available isolated covering suites and record actual results; distinguish mocks from hardware evidence.

## Work ledger

- Base commits: BackEnd `85bca54`; FrontEnd `49eef66`; pi `0f6572b`.
- Backend and Pi contract agreed: device state GET; ground-specific start; revision required for ground downloaded/complete/sync; existing UAV empty-body compatibility retained.
- Backend implementation and independent static review completed locally. Final scoped unit run: 48/48 passed, zero skips; final isolated PostgreSQL Ground cases: 8/8 passed, including nullable never-attempted SKIPPED, highest-attempt status and revoked-registration handling. Earlier full DeviceMissionTests run passed 30/30 before those final ground refinements; it is not a full-suite result for the final source.
- Final integration build: zero warnings/errors. EF `has-pending-model-changes` on the final assembly: no model drift. `git diff --check`: clean. Evidence and rerun commands are in `docs/development/RUN_BACKEND_LOCAL.md`; local logs `ground-device-regression.log` and `ground-final.log` under `.local`.
- Migration `20261208171148_GroundCollectionMission` preserves UAV defaults and blocks downgrade with ground history. The new schema was applied only to disposable integration databases; production upgrade/downgrade and hardware end-to-end remain unverified.
- Backend cannot infer local batches never transmitted by a device; Pi must enforce outbox drain before complete. Known partial/rejected batches block completion and remain preserved. Cross-codebase/hardware verification is reported separately; no push, merge, CI dispatch or real aircraft operation performed.
