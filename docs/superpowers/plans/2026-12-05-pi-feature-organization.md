# Phase 2 — Pi feature organization implementation plan

**Goal:** organize current Pi modules by feature without changing behavior.
**Spec:** master prompt attachment 3a43d693-9b78-4df7-af9b-eb0323c245e8, Phase 2 only; workspace IOT_IMPLEMENTATION_PROGRESS.md.
**Architecture:** move intact modules; extract Runtime/exclusive from CLI; explicit package exports, no module/package name collision. Keep network/data/auth/state behavior, migration bytes and CLI entrypoint. No dependency or future-phase scaffolding.
**Workspace:** user explicitly requests D:/Learning/SEP/Code/RaspberryPi, branch pi, preserving uncommitted Phase 1. No new worktree, commit, push or merge. Baseline manifest/snapshot/logs in D:/Learning/SEP/.iot-phase2.

- [x] Verify Phase 1 report, Git and transfer hashes; snapshot 67 existing source/doc files excluding private env/data/venv; run baseline (251 pass, 1 skip).
- [x] Move config -> core/config; backend -> backend/delivery; sensors -> sensors/collection; missions -> missions/engine; aircraft -> aircraft/safety; GPS modules -> navigation; HTTP/routing -> network; storage -> storage/database with unchanged migrations; video -> video/media. Prefer intact modules; do not invent devices/sync/telemetry wrappers.
- [x] Extract Runtime and exclusive unchanged into core/runtime; retain gateway.main and script entrypoint. Update imports/callers/monkeypatch targets, .env project-root depth and migration package data.
- [x] Move tests into matching features/integration; move shared mission/GPS fixtures into helpers. Preserve every test assertion/parameter; compare discovery by basename and test ID.
- [x] Move current docs into architecture/api/hardware/deployment/testing/development; historical handoffs into development, keep docs/superpowers stable. Rewrite relative Markdown links and current source paths. Create architecture/FEATURE_MAP.md and development/PI_REFACTOR_REPORT.md; update README.
- [x] Verify pytest, individual suites/import order, compileall, CLI simulate/dry-run/help, wheel build/fresh install/no stale modules/SQLite migrations/old pending DB, Bash syntax, static systemd, AST before/after and Git. Update workspace progress and stop.

Mapping will be saved in .iot-phase2/logs/path-map.json and the final report. Existing backend/sensor/media classes stay together where splitting would add cross-module coupling without scope benefit. Shared GPS parsing/math is input only, no navigation controller. Missing aircraft/video provider remains explicit from Phase 1.

Completed with limitations: 251 passed/1 existing FFmpeg skip, no test loss; artifact/AST/database checks passed. See ../../development/PI_REFACTOR_REPORT.md. No hardware execution or Phase 3 work.
