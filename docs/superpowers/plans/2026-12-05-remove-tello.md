# Phase 1: Remove Tello implementation plan

**Goal:** retire Tello transport/navigation in Pi while retaining authenticated ground collection, durable data delivery and mission recovery.
**Spec:** master task Phase 1, attachment `3a43d693-9b78-4df7-af9b-eb0323c245e8/Pasted text.txt`; workspace `docs/development/IOT_SYSTEM_AUDIT.md`, sections 5–6.
**Authorization:** user requested next phase after Phase 0. No commits, pushes, merges, hardware actions or Phase 2 folder restructuring.
**Architecture:** retain flat gateway package. Production aircraft boundary always raises `AIRCRAFT_CONTROLLER_NOT_CONFIGURED`; no SDK transport or replacement autopilot. Ground simulation uses loopback sensor/Backend and actual SQLite, not successful mock flights. Existing mission intent/recovery/outbox stays readable; readiness/consume cannot proceed without a controller. Reconciliation with unavailable ground evidence stays blocked and retains history.

- [x] Add failing regressions for unavailable controller: no sockets/flight, no readiness/consume, journal preserved on restart and reconcile failure; generic plan download remains possible.
- [x] Remove gateway/tello.py and mocks/tello.py, SDK route execution and GpsNavigator correction. Retain MissionEngine download/revision/approval/consume helpers/cancel/result/recovery and GPS parsing/authentication/math.
- [x] Update main runtime/bench/flight/reconcile: service starts without UAV; flight fails before Runtime/network/consume; bench reports missing aircraft/video source; status reports recovery and capabilities. Preserve GPS logs every three seconds.
- [x] Remove required Tello network/config and sample variables; read legacy JSON by discarding deprecated keys with warning; preserve sensor/WAN/auth/GPS validation. Diagnose ground separately from always-blocked flight.
- [x] Decouple video from SDK stream commands: no source by default, explicit source only for synthetic fixtures; preserve finalize/quota/probe/recovery and gated uploader, no CSI implementation.
- [x] Replace simulation with authenticated ground collection, WAN retry, SQLite reopen, mission download/cancel/result; retain standalone NMEA/UDP fixture tests without flight.
- [x] Remove only tests of retired SDK/navigation; preserve or replace lifecycle/auth/persistence/uncertainty tests. Record removed/replaced test scope rather than claim equal test counts.
- [x] Update current README/deployment/safety/config docs and mark retained historical reports as superseded; do not alter Backend/Frontend/ESP branches.
- [x] Verify full pytest, compileall/package build/import, CLI simulate/dry-run/help, systemd entrypoint/static script checks, references, git diff, and untouched SQLite migration hashes. Write report/progress and stop.

Test interpreter: `D:/Learning/SEP/Code/RaspberryPi/.venv/Scripts/python.exe`, working directory `D:/Learning/SEP/.iot-phase1/pi`. Logs under `D:/Learning/SEP/.iot-phase1/logs`. Baseline 286 passed/1 skipped, source `20314e3`.

Final evidence: workspace `docs/development/IOT_PHASE_1_REPORT.md`; 251 passed, 1 skipped. systemd validation is static only; hardware and FFmpeg capture remain unverified. Phase 2 not started.
