# IoT Phase 4 — Sensor Driver Registry

## 1. Status

**COMPLETED_WITH_LIMITATIONS**, 05/12/2026 (Asia/Saigon). Chỉ Phase 4 của master prompt được thực hiện. Không phát hiện blocker/regression nghiêm trọng trong build và host checks. Chưa nghiệm thu phần cứng.

Đã đọc master, IOT_IMPLEMENTATION_PROGRESS.md, báo cáo/evidence Phase 3; hash 59 file ở checkout ESP khớp hoàn toàn final-manifest Phase 3. Baseline hiện tại build lại cả hai environment và 8 host executables đều thành công. Đủ điều kiện chuyển từ Phase 3 sang Phase 4 theo yêu cầu tiếp tục của người dùng.

## 2. Scope

Checkout chính `D:/Learning/SEP/Code/ESP6288`, branch `ESP6288`, HEAD giữ nguyên `19a489e60838bc2f5a999d25c95b4ccf4038b6f4`. Giữ toàn bộ thay đổi Phase 3 chưa commit. Đọc hợp đồng Pi/Backend để đối chiếu channelCode; không sửa các nhánh đó. Không có AGENTS.md riêng trong ESP checkout được tìm thấy.

Driver Registry, DHT11, soil moisture, manifest API có xác thực, tests và docs. Không tạo Backend Driver Catalog, Pi manifest sync, SensorInstance/runtime provisioning, dynamic measurement protocol, camera hoặc chức năng UAV. Không SSH/flash/uploadfs/erase/format/serial/đổi Wi-Fi.

## 3. Files Added / Modified / Moved / Removed

So với snapshot đầu Phase 4: **21 added, 9 modified, 0 moved, 0 removed** trong ESP checkout. Một file tiến độ chung ngoài repo cũng được cập nhật: `D:/Learning/SEP/docs/development/IOT_IMPLEMENTATION_PROGRESS.md`. Raw git diff với HEAD chứa cả Phase 3; dùng inventory/snapshot Phase 4 để review phần tăng thêm.

| Change | Actual path |
|---|---|
| Added | `D:/Learning/SEP/Code/ESP6288/docs/development/SENSOR_DRIVER_REGISTRY_REPORT.md` |
| Added | `D:/Learning/SEP/Code/ESP6288/docs/protocol/DRIVER_MANIFEST.md` |
| Added | `D:/Learning/SEP/Code/ESP6288/src/drivers/DriverDescriptor.h` |
| Added | `D:/Learning/SEP/Code/ESP6288/src/drivers/DriverRegistry.cpp` |
| Added | `D:/Learning/SEP/Code/ESP6288/src/drivers/DriverRegistry.h` |
| Added | `D:/Learning/SEP/Code/ESP6288/src/drivers/ISensorDriver.h` |
| Added | `D:/Learning/SEP/Code/ESP6288/src/drivers/dht/Dht11Driver.cpp` |
| Added | `D:/Learning/SEP/Code/ESP6288/src/drivers/dht/Dht11Driver.h` |
| Added | `D:/Learning/SEP/Code/ESP6288/src/drivers/soil/SoilMoistureDriver.cpp` |
| Added | `D:/Learning/SEP/Code/ESP6288/src/drivers/soil/SoilMoistureDriver.h` |
| Added | `D:/Learning/SEP/Code/ESP6288/src/protocol/DriverManifest.cpp` |
| Added | `D:/Learning/SEP/Code/ESP6288/src/protocol/DriverManifest.h` |
| Added | `D:/Learning/SEP/Code/ESP6288/tests/host/driver_api_test.cpp` |
| Added | `D:/Learning/SEP/Code/ESP6288/tests/host/driver_manifest_test.cpp` |
| Added | `D:/Learning/SEP/Code/ESP6288/tests/host/driver_read_test.cpp` |
| Added | `D:/Learning/SEP/Code/ESP6288/tests/host/stubs/Arduino.h` |
| Added | `D:/Learning/SEP/Code/ESP6288/tests/host/stubs/DHT.h` |
| Added | `D:/Learning/SEP/Code/ESP6288/tests/host/stubs/ESP8266WebServer.h` |
| Added | `D:/Learning/SEP/Code/ESP6288/tests/host/stubs/ESP8266WiFi.h` |
| Added | `D:/Learning/SEP/Code/ESP6288/tests/host/stubs/Hardware.cpp` |
| Added | `D:/Learning/SEP/Code/ESP6288/tests/host/stubs/Secrets.h` |
| Modified | `D:/Learning/SEP/Code/ESP6288/README.md` |
| Modified | `D:/Learning/SEP/Code/ESP6288/docs/architecture/FEATURE_MAP.md` |
| Modified | `D:/Learning/SEP/Code/ESP6288/include/Config.h` |
| Modified | `D:/Learning/SEP/Code/ESP6288/src/app/NodeApp.h` |
| Modified | `D:/Learning/SEP/Code/ESP6288/src/network/ApiServer.cpp` |
| Modified | `D:/Learning/SEP/Code/ESP6288/src/network/ApiServer.h` |
| Modified | `D:/Learning/SEP/Code/ESP6288/src/sensors/SensorManager.cpp` |
| Modified | `D:/Learning/SEP/Code/ESP6288/src/sensors/SensorManager.h` |
| Modified | `D:/Learning/SEP/Code/ESP6288/tests/run_host.py` |

## 4. Changes

- `ISensorDriver` quy định descriptor, configuration validation, begin, read, log và health. Hai implementation duy nhất hiện tại là DHT11 và SOIL_MOISTURE; registry sở hữu chúng, tra cứu case-sensitive theo metadata. Unknown/null code trả null; không quảng bá DHT22 hoặc driver chưa có implementation.
- SensorManager giữ các entry point mà NodeApp đang gọi nhưng chuyển đọc/log sang registry/driver. Khởi tạo lỗi được log, driver lỗi không chạm hardware và cho giá trị unavailable. Driver độc lập giúp lỗi DHT không ngăn đọc soil. Không thay vòng lặp, cadence hoặc yield.
- Metadata nằm cạnh implementation; manifest sinh từ registry thực. Có version, board/interface, measurements, required pins, constraints và configuration schema. `configured` là enabled flag trong Config; supported không đồng nghĩa đang bật hoặc đọc thành công. Health tách NOT_INITIALIZED/DISABLED/READY/SIMULATED/INVALID_CONFIGURATION/READ_ERROR.
- DHT11 mặc định GPIO4/D2, chỉ cho các digital pin 4/5/12/13/14 để tránh flash/UART/boot pins. Soil cố định A0, giữ dry=800/wet=350 và rail rejection; validator yêu cầu điểm hiệu chuẩn khác nhau và nằm trong rails. Đảo hướng dry/wet hợp lệ vẫn được hỗ trợ. Không suy giới hạn điện áp A0 từ ADC 0..1023.
- Giữ random range demo và null/measurement field cũ. Enabled flags nay cũng được tôn trọng trong demo; cấu hình mặc định đều bật nên demo mặc định giữ hành vi. Physical log dùng chung validation với read, do đó giá trị ngoài miền được báo unavailable thay vì chỉ kiểm tra finite. Đây là thay đổi có chủ ý trong phạm vi driver, không đổi wire schema.
- GET `/api/node/drivers` dùng authenticate() hiện có; manifest không chứa credential, không kích hoạt read, không ACK hoặc ghi flash. Bộ đệm JSON riêng cấp phát theo request (4096 B + schema tạm 2048 B), response <4096 B, fail closed nếu không đủ dung lượng. Không tăng buffer của mọi endpoint cũ.
- Firmware metadata tăng từ 1.0.0 lên 1.1.0; driver version 1.0.0, manifest schemaVersion=1. Không thay dependency, board, linker script hoặc filesystem. Header config khác giữ nguyên.
- Contract, cách thêm driver và giới hạn: [DRIVER_MANIFEST.md](../protocol/DRIVER_MANIFEST.md). [FEATURE_MAP.md](../architecture/FEATURE_MAP.md) và README đã cập nhật.

## 5. Verification

| Check | Before | Current | Status |
|---|---|---|---|
| Demo firmware build | SUCCESS (8.076 s) | SUCCESS (full changed build 34.669 s; final cached 5.380 s) | PASS |
| Physical firmware build | SUCCESS (8.743 s) | SUCCESS (full changed build 37.591 s; final cached 4.916 s) | PASS |
| Demo static RAM | 35,928 B | 37,704 B (+1,776 B), limit 81,920 B | PASS build budget |
| Demo Flash | 352,927 B | 361,775 B (+8,848 B), limit 1,044,464 B | PASS build budget |
| Physical static RAM | 36,204 B | 38,008 B (+1,804 B), limit 81,920 B | PASS build budget |
| Physical Flash | 355,291 B | 364,167 B (+8,876 B), limit 1,044,464 B | PASS build budget |
| Existing host suite | 8 executables exit 0 | Same 8 exit 0, assertions preserved | PASS |
| Driver/API host tests | Absent | 3 sources × demo/physical = 6 extra executions exit 0 | PASS |
| Total host discovery | 8 sources/executions | 11 sources, 14 executions; no skip | PASS |
| Manifest wire serialization | Absent | Demo 1,876 B; physical 1,869 B, host JSON pool 2,194 B | PASS within limits |
| Unknown lookup/invalid config | Absent | Unknown/case/null/OOB, flash pin, equal calibration, bad rails, disabled/no-init | PASS |
| DHT/soil | Existing math tests | Real driver code with stub hardware: valid, invalid/partial, recovery, reversed calibration, demo no physical reads | PASS simulated |
| Authenticated endpoint | Absent | No token/wrong token/wrong node:401; valid:200; POST:404; GET info regression | PASS mock transport |
| Auth mutation | N/A | Removing auth in isolated copy triggers assertion; production source unchanged | PASS test sensitivity |
| Protected files / other repos | Snapshot | Protocol/storage/time and Pi/BE/FE hashes/HEAD unchanged | PASS |
| Git | Changes from Phase 3 | diff --check exit 0; index empty; HEAD unchanged | PASS |
| Board sensors/Wi-Fi/power loss/heap | Not verified | Not run | NOT VERIFIED |

Commands from `D:/Learning/SEP/Code/ESP6288`:

```powershell
& 'C:/Users/ductr/.platformio/penv/Scripts/platformio.exe' run -e nodemcuv2 -e nodemcuv2_physical
& 'C:/Users/ductr/.platformio/penv/Scripts/python.exe' tests/run_host.py
& 'D:/IDECode/GIt/Git/cmd/git.exe' diff --check
& 'D:/IDECode/GIt/Git/cmd/git.exe' status --short --branch
```

Both baseline and final build/test commands exited 0. Host runner compiles with `-Wall -Wextra -Werror`, then runs all selected binaries; no assertions removed/disabled. Firmware build logs have no compiler warning/error lines. Cache timing is not a performance benchmark.

New tests: `driver_manifest_test` catches registry/serialization/schema/capacity regressions; `driver_read_test` executes actual implementations via SensorManager with GPIO/DHT stubs; `driver_api_test` runs actual ApiServer handlers/auth with mock HTTP transport and real portable queue/time. Credentials in tests/host/stubs/Secrets.h are public synthetic fixtures, never on PlatformIO firmware include paths. No hardware or real socket test is claimed.

Evidence at `D:/Learning/SEP/.iot-phase4/logs/`: baseline-build.log, baseline-host.log, final-build.log, final-host.log, previous-phase-check.json, baseline-manifest.json, compatibility.json, auth-mutation-check.json, change-inventory.json, final-review.json, final-manifest.json. First failing test log registry-red.log shows missing registry/manifest headers before implementation; intermediate compile logs preserve fixture/toolchain fixes. The auth mutation is a runtime assertion failure proof, not a claim that every test followed a runtime red cycle. Snapshot before edits: `.iot-phase4/baseline/`.

## 6. Compatibility

**API:** only additive authenticated local GET. Existing five routes, auth function, record JSON, registration, identities, Farm/Zone, max batches, error rules and idempotent exact-ID ACK retained. FirmwareVersion response intentionally becomes 1.1.0.

**Backend/Pi:** Pi `gateway/backend/delivery.py` maps old JSON fields to channelCode unchanged. Current Backend `Features/DeviceIntegration/Services/SyncService.cs` resolves exact node+channel; metadata TEMPERATURE/HUMIDITY/SOIL_MOISTURE does not become an accepted sync field automatically. Matching active channels must already be configured. No Backend driver catalog or channel creation was performed. BE/FE/Pi working files and HEAD were compared to before and unchanged.

**Data/storage:** Models, MeasurementCodec, queue/store/CRC/sequence/ACK, time helpers, bootstrap, partition and storage configuration remain byte-identical to Phase 3. No data migration/database reset/format or app database access. Existing JSON/queue/gateway/time/flash tests pass.

**Build/config:** recursive firmware compilation includes 13 .cpp files. No new library/project; DHT version 1.4.6, ArduinoJson 6.21.5 and ESP8266 platform 4.2.1 retained. Credentials paths and config defaults unchanged except firmware version. Test stubs are isolated via host-only includes. Current `.gitignore` already covers generated binaries/private include/Secrets.h; no change needed.

## 7. Known Issues

- Hardware/environment: no ESP8266 board run; actual DHT signal, A0 voltage/calibration, watchdog latency, peak stack/heap/fragmentation and Wi-Fi response reliability remain unverified. Static linker RAM and host JSON pool are not measured runtime free heap on a board.
- Prior limitation: host runner uses Windows MinGW 5.1.0 path; fixture code had to avoid inline variables and explicitly expose math functions. Intermediate compile errors were fixed; no dependency/toolchain upgrade.
- Prior integration gaps: Pi collection-targets/offline proof and later driver publication/provisioning/dynamic protocol work remain assigned to subsequent phases. Backend exact channel matching still requires deployed channel configuration; no claim of automatic end-to-end discovery.
- No new severe regression found by executed checks. Real ESP→Pi→Backend, power-loss, credentials setup and installed sensor acceptance have not been exercised.
- Health is the last initialization/read result and does not prove fresh hardware availability. Manifest GET intentionally does not probe sensors. Configuration schemas describe supported/default inputs, not a remote configuration feature.
- Two drivers only; no arbitrary runtime instance/pin assignment. Future drivers must update tests/budgets and must not be advertised before implementation.
- Git changes remain unstaged/uncommitted alongside Phase 3. No commit/push/merge/fetch/pull was performed.

## 8. Next Phase

**Phase 5 — BACKEND DRIVER CATALOG**, NOT_STARTED. The next authorized phase can receive/store IoT driver metadata without hardcoding the supported driver list in C#. No Phase 5 files/API/migration were created here.

## 9. Progress

Updated `D:/Learning/SEP/docs/development/IOT_IMPLEMENTATION_PROGRESS.md`: Current/Last Completed=4, COMPLETED_WITH_LIMITATIONS; Next=5, NOT_STARTED. The latest user “tiếp tục” during verification was treated as continuation of Phase 4, not authorization to bypass the end-of-phase stop.

Supervised ground follow-up (not executed): build/upload normal firmware without uploadfs; configure private credentials outside Git; request manifest with missing/wrong/valid node credentials; verify demo label and no physical reads; verify physical DHT11 GPIO4 and soil A0, disconnect/reconnect sensor and inspect health/null fields; check pending records survive reboot and normal exact-ID ACK; measure free heap before/during repeated manifest requests and watchdog response. Keep board voltage/soil calibration checks separate from software pass status. Existing [TESTING.md](../deployment/TESTING.md) remains the hardware checklist.

## 10. Execution Status

PHASE 4 FINISHED.

EXECUTION PAUSED.

WAITING FOR USER AUTHORIZATION TO START THE NEXT PHASE.
