# Phase 3 — ESP8266 module organization

Goal: organize existing firmware, keeping behavior and protocol unchanged. Spec: master attachment 3a43d693-9b78-4df7-af9b-eb0323c245e8, PHASE 3 only. Scope: D:/Learning/SEP/Code/ESP6288, branch ESP6288 at 19a489e; Pi changes preserved. No commit/push/merge or hardware actions.

- [x] Read Phase 2 report/progress/evidence; no blocking regression. Create main ESP checkout from audited ref; snapshot original files and Pi hashes.
- [x] Baseline PlatformIO demo+physical environments and all existing host tests; record RAM/Flash and actual test count.
- [x] Move existing src pairs into app/sensors/network/storage/time. Move module-owned inline headers into sensors/protocol/network/storage; keep shared Config/Credentials/Secrets/Models/ErrorCodes/Logger/RetryTimer in include for existing deployment and cross-feature use.
- [x] Update includes, generated bounded-webserver include reference, host queue/time source paths and add explicit -Isrc to existing build flags. No build_src_filter needed: default recursive compilation includes every .cpp. No extra implementation/classes/driver registry.
- [x] Group docs into protocol/deployment/development; keep historical evidence and rewrite local links/paths. Update README, architecture/FEATURE_MAP.md and development/ESP8266_REFACTOR_REPORT.md.
- [x] Rebuild both environments; run every host executable; compare normalized C++ sources, tests, RAM/Flash and firmware sections. Check includes, generated webserver guard, entrypoint, watchdog/yield, filesystem/calibration and source coverage. Update progress and stop.

Header-only SensorMath/MeasurementCodec remain inline; changing linkage just to match suggested .cpp filenames adds risk without organizational benefit. Do not format or upload LittleFS. Existing blank-only first-use initialization code remains untouched; no board commands are executed. Evidence lives at D:/Learning/SEP/.iot-phase3/logs.

Complete with limitations: both builds and 8/8 host executables PASS; no hardware execution. See ../../development/ESP8266_REFACTOR_REPORT.md. No Phase 4 work.
