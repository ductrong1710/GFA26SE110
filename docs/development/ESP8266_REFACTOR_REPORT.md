# PHASE 3 — REFACTOR ESP8266

## 1. Status

**COMPLETED_WITH_LIMITATIONS**, 05/12/2026 (Asia/Saigon). Chỉ Phase 3. Không commit/push/merge/stage, upload firmware/uploadfs/erase/format, mở serial hoặc điều khiển thiết bị.

Căn cứ: master prompt attachment `D:/IDECode/CodexData/home/attachments/3a43d693-9b78-4df7-af9b-eb0323c245e8/Pasted text.txt`, phần Phase 3; workspace IOT_IMPLEMENTATION_PROGRESS.md; báo cáo PI_REFACTOR_REPORT.md và logs Phase 2. Phase 2 có 251 pass/1 FFmpeg skip, đủ 252 tests, wheel/database/import checks pass và không có regression nghiêm trọng ngăn bước refactor firmware. Hạn chế hardware/FFmpeg vẫn được giữ, không nhận là PASS.

Đường dẫn làm việc: **D:/Learning/SEP/Code/ESP6288**, branch **ESP6288**, HEAD `19a489e60838bc2f5a999d25c95b4ccf4038b6f4`. Trước lượt này firmware chỉ có detached audit checkout. Đã tạo local worktree/branch ESP6288 từ đúng origin/ESP6288 đã audit; không fetch/pull/merge hoặc đổi nhánh đang dùng của developer. Audit checkout vẫn sạch. Không có AGENTS.md trong repo ESP hoặc workspace parents. Snapshot 56 files trước sửa tại `D:/Learning/SEP/.iot-phase3/baseline`.

## 2. Scope

Phân nhóm module C++/header/test dependencies/docs. Giữ class/function names, signatures, implementation, Wi-Fi/auth/registration, measurement JSON/sequence/RecordId/ACK/time, LittleFS và queue/calibration/sampling. Build lại cả môi trường demo và physical, chạy toàn bộ host tests, so RAM/Flash/includes/source coverage và kiểm tra không sửa Pi/Backend/Frontend.

Không thêm Driver Registry/manifest/provisioning/protocol mới hay sensor driver mới. Không có phát triển Phase 4. Header inline được giữ inline thay vì tạo .cpp chỉ để giống sơ đồ.

## 3. Files

Tất cả paths tương đối bên dưới thuộc **D:/Learning/SEP/Code/ESP6288/**. Tổng: **29 paths moved, 3 files added, 13 files modified in place, 0 file nghiệp vụ bị xóa ngoài path cũ đã chuyển**. Moved files có thể đồng thời sửa include/link. Không duplicate class/header.

### Moved — đường dẫn cũ → mới

| Trước | Sau |
|---|---|
| `src/NodeApp.cpp` | `src/app/NodeApp.cpp` |
| `src/NodeApp.h` | `src/app/NodeApp.h` |
| `src/SensorManager.cpp` | `src/sensors/SensorManager.cpp` |
| `src/SensorManager.h` | `src/sensors/SensorManager.h` |
| `src/GatewayClient.cpp` | `src/network/GatewayClient.cpp` |
| `src/GatewayClient.h` | `src/network/GatewayClient.h` |
| `src/ApiServer.cpp` | `src/network/ApiServer.cpp` |
| `src/ApiServer.h` | `src/network/ApiServer.h` |
| `src/WiFiManager.cpp` | `src/network/WiFiManager.cpp` |
| `src/WiFiManager.h` | `src/network/WiFiManager.h` |
| `src/MeasurementQueue.cpp` | `src/storage/MeasurementQueue.cpp` |
| `src/MeasurementQueue.h` | `src/storage/MeasurementQueue.h` |
| `src/StorageManager.cpp` | `src/storage/StorageManager.cpp` |
| `src/StorageManager.h` | `src/storage/StorageManager.h` |
| `src/TimeManager.cpp` | `src/time/TimeManager.cpp` |
| `src/TimeManager.h` | `src/time/TimeManager.h` |
| `include/SensorMath.h` | `src/sensors/SensorMath.h` |
| `include/MeasurementCodec.h` | `src/protocol/MeasurementCodec.h` |
| `include/GatewayProtocol.h` | `src/protocol/GatewayProtocol.h` |
| `include/JsonSafety.h` | `src/protocol/JsonSafety.h` |
| `include/HttpBounds.h` | `src/network/HttpBounds.h` |
| `include/RecordStore.h` | `src/storage/RecordStore.h` |
| `include/FlashPartitionCheck.h` | `src/storage/FlashPartitionCheck.h` |
| `docs/ESP32_CONTRACT.md` | `docs/protocol/ESP32_CONTRACT.md` |
| `docs/TESTING.md` | `docs/deployment/TESTING.md` |
| `docs/LITTLEFS_RECOVERY.md` | `docs/deployment/LITTLEFS_RECOVERY.md` |
| `docs/VERIFICATION.md` | `docs/development/VERIFICATION.md` |
| `docs/IMPLEMENTATION_PLAN.md` | `docs/development/IMPLEMENTATION_PLAN.md` |
| `ESP8266_SENSOR_NODE_MASTER_PROMPT.md` | `docs/development/ESP8266_SENSOR_NODE_MASTER_PROMPT.md` |

### Added

- `docs/architecture/FEATURE_MAP.md`
- `docs/development/ESP8266_REFACTOR_REPORT.md`
- `docs/superpowers/plans/2026-12-05-esp8266-organization.md`

### Modified in place

- `README.md`
- `platformio.ini`
- `scripts/bound_webserver.py`
- `src/main.cpp`
- `tests/host/MemoryStore.h`
- `tests/host/flash_partition_test.cpp`
- `tests/host/gateway_test.cpp`
- `tests/host/http_bounds_test.cpp`
- `tests/host/json_test.cpp`
- `tests/host/queue_test.cpp`
- `tests/host/sensor_test.cpp`
- `tests/host/time_test.cpp`
- `tests/run_host.py`

Ngoài repo: modified `D:/Learning/SEP/docs/development/IOT_IMPLEMENTATION_PROGRESS.md`. Evidence, binary snapshots và script đối chiếu tại `D:/Learning/SEP/.iot-phase3/`, không nằm trong commit. `.pio`, generated bounded server và host build outputs vẫn ignored. `include/Secrets.h` không tạo/đọc/copy; mẫu secret không đổi. Git hiển thị deleted/untracked trước staging; mapping giải thích đầy đủ các rename mà không cần stage để review.

## 4. Changes

```text
src/
  main.cpp
  app/NodeApp.h, NodeApp.cpp
  sensors/SensorManager.h, SensorManager.cpp, SensorMath.h
  network/ApiServer.h/.cpp, GatewayClient.h/.cpp, WiFiManager.h/.cpp, HttpBounds.h
  protocol/MeasurementCodec.h, GatewayProtocol.h, JsonSafety.h
  storage/StorageManager.h/.cpp, MeasurementQueue.h/.cpp, RecordStore.h, FlashPartitionCheck.h
  time/TimeManager.h, TimeManager.cpp
include/                       # shared config, credentials, models, logging/errors/retry
tests/run_host.py, host/        # same discovery and all eight test programs
scripts/bound_webserver.py
tools/node_acceptance.py
docs/architecture/, protocol/, deployment/, development/, superpowers/plans/
```

- Các cặp src .cpp/.h chuyển theo trách nhiệm chính; shared Config/Credentials/Secrets/Models/ErrorCodes/Logger/RetryTimer ở include để không đổi đường dẫn provisioning hoặc cắt phụ thuộc dùng chung vô ích.
- Header theo module được include bằng path qualified từ src (ví dụ storage/MeasurementQueue.h). `-Isrc` là thay đổi duy nhất trong cấu hình build, đảm bảo cả generated webserver thấy network/HttpBounds.h. Không đổi environment/default, compiler flags khác, dependency pin, linker script/partition hay board. Không có build_src_filter trước/sau; PlatformIO mặc định recursive compile toàn bộ 9 .cpp.
- Script bounded webserver chỉ sửa include HttpBounds.h theo chỗ mới; toàn bộ guard/parser logic giữ nguyên, shared PlatformIO framework không bị sửa. Generated parsing vẫn có bounds/Transfer-Encoding checks.
- Host runner chỉ đổi đường dẫn hai nguồn MeasurementQueue.cpp/TimeManager.cpp; vẫn quét tests/host/*_test.cpp. Assertions không sửa, không thêm skip/disable test hoặc giảm discovery.
- SensorMath/MeasurementCodec/JsonSafety/GatewayProtocol giữ header inline, không sinh class/interface hay module rỗng. Không thêm thư mục drivers/core nếu chưa có implementation riêng cần đặt đó; shared core hiện ở include. Giữ tests/host thay vì đổi framework/thư mục khiến script discovery thay đổi.
- README và tài liệu chuyển vào docs theo nhóm; giữ master prompt/verification/implementation/recovery lịch sử với banner, không xóa chứng cứ. README hiện nói đúng DHT11 và Pi gateway, lệnh build/test không tự upload. Runbook hardware cập nhật nhãn DHT11 và tránh hướng dẫn uploadfs trên node đã có dữ liệu.
- Không chỉnh dòng firmware hoặc validation/log messages dù Config có static_assert text cũ nhắc DHT22: đó là thông báo hiện hữu; sensor thực tế vẫn DHT11. Các nội dung lịch sử cũng được ghi rõ là lịch sử.

## 5. Verification

Host Windows/PowerShell. PlatformIO Core tại `C:/Users/ductr/.platformio/penv/Scripts/platformio.exe`, platform espressif8266 4.2.1, ESP8266 Arduino framework 3.1.2, ArduinoJson 6.21.5, DHT library 1.4.6 và Unified Sensor 1.1.15 giữ nguyên. Host tests dùng GCC MinGW có sẵn, C++17 -Wall -Wextra -Werror. Không chạy kiểm thử trực tiếp phần cứng.

| Check | Baseline | Current | Status |
|---|---|---|---|
| nodemcuv2 demo | SUCCESS, 53.805 s | SUCCESS, 34.388 s | PASS; không suy cải thiện tốc độ từ cache |
| nodemcuv2_physical | SUCCESS, 37.248 s | SUCCESS, 35.590 s | PASS |
| Demo static RAM | 35,928 / 81,920 B | 35,928 B, delta 0 | PASS |
| Demo Flash | 352,927 / 1,044,464 B | 352,927 B, delta 0 | PASS |
| Physical static RAM | 36,208 / 81,920 B | 36,204 B, delta -4 | PASS |
| Physical Flash | 355,295 / 1,044,464 B | 355,291 B, delta -4 | PASS |
| Host test discovery/execution | 8 executables | 8 executables, all exit 0 | PASS; không mất test |
| C++/header definitions | 40 files | normalized text identical sau bỏ local include lines | PASS |
| Critical Config/Credentials/Secrets example | Baseline bytes | Nguyên byte | PASS |
| Protocol/LittleFS/sensor/time implementation | Baseline | Chỉ module/include paths đổi | PASS static + portable tests |
| Compiled source coverage | 9 .cpp mỗi environment | Đủ 9 object paths tương ứng mỗi environment | PASS |
| Include resolution | Flat headers | Tất cả project quoted includes resolve; Secrets.h vẫn optional | PASS |
| Generated HTTP parser | Bounds patch cũ | Có qualified header, header count, Transfer-Encoding guards | PASS |
| Pi source | Phase 2 uncommitted | Hash toàn bộ tracked/untracked nonignored files không đổi | PASS |
| Other checkouts | Clean audit/developer BE/FE/ESP | Sạch và HEAD không đổi | PASS |
| Markdown/Git | N/A | Links/UTF-8/code fences và diff --check | PASS |
| Real hardware/Wi-Fi/power-loss | Chưa nghiệm thu Phase 3 | Không chạy | NOT VERIFIED |

**8 host executables:** flash_partition_test, gateway_test, http_bounds_test, json_test, queue_test, retry_test, sensor_test, time_test. flash_partition_test không in stdout khi pass; runner thực tế vẫn compile/run nó và bản `.exe` được gọi riêng để xác nhận exit 0. Các báo cáo cũ ghi 7 là số dòng console/ danh sách lịch sử, không phải số test thực tế tại baseline này. Đã sửa cách báo cáo, không sửa test để tăng count.

**Chênh lệch binary:** ELF section size cho physical cho thấy .rodata 4736 → 4732 (-4 B). Các symbol ứng dụng giữ kích thước; weak symbol của ESP8266WebServer responseCodeToString là 575 → 573 byte ở cả hai build. Các .xt.lit metadata sections cũng sắp xếp khác. Đây là kết quả đo trực tiếp; link order/template selection khi đổi vị trí source có thể giải thích chênh lệch (inference), không khẳng định binary byte-identical. Normalized source/body checks và tests giữ nguyên logic; không dùng giảm 4 B làm tuyên bố tối ưu hiệu năng hoặc bảo đảm heap/stack thật.

Lệnh đã chạy từ folder chính:

```powershell
& 'C:/Users/ductr/.platformio/penv/Scripts/platformio.exe' run -e nodemcuv2 -e nodemcuv2_physical
& 'C:/Users/ductr/.platformio/penv/Scripts/python.exe' tests/run_host.py
# Cả hai lệnh chạy trước và sau refactor.
# Sau build: chạy riêng từng tests/host/build/*_test.exe, kiểm tra exit 0.
# xtensa-lx106-elf-size -A và xtensa-lx106-elf-nm -S --size-sort trên before/after firmware.elf.
git diff --check
git status --short
```

Evidence: `D:/Learning/SEP/.iot-phase3/logs/baseline-build.log`, `baseline-host.log`, `final-build.log`, `final-host.log`, `source-test-verification.json`, `compatibility.json`, `path-map.json`, `change-inventory.json`, `final-review.json`, các `*-sections.log`, `*-symbols.log` và `*-symbol-delta.json`. Snapshot binary baseline riêng tại `.iot-phase3/binaries-before`. Nền build ở đúng checkout mới trước sửa, không thay bằng kết quả Phase 0.

## 6. Compatibility

**Sensor hardware configuration:** DHT11, Config::DHT_PIN=4 (D2), analogRead(A0), dry=800/wet=350 và rail rejection, DEMO_MODE override, sample 60000 ms và DHT log 10000 ms giữ nguyên. Không đổi calibration nhằm làm test pass; đo/calibrate thực chờ thiết bị.

**Wire/API/auth:** registration endpoint/headers/success check, five node routes, bounded JSON/framing, deviceCode/token/Farm/Zone binding và exact-ID ACK không đổi. Pi Phase 2 sensors/collection.py dùng cùng node contract; không đổi Pi code, firmware gateway hoặc BackEnd/FrontEnd. Chưa có phép thử whole-chain ESP→Pi→BE thật.

**Storage/existing data:** cùng /identity, /sequence0,/sequence1, /pending và /acked; CRC/JSON, sequence reservation 64, fail-closed recovery, rename ACK/idempotency/storage-full behavior giữ nguyên. Không sửa partition, file layout hoặc format migration. Không chạy format/uploadfs/erase. Existing StorageManager blank-only first-use initialization vẫn tồn tại nguyên thân và chỉ được đọc/build; không thực thi trên board.

**Watchdog/timing:** NodeApp orchestration/update/yield, Wi-Fi reconnect timers, bounded HTTP loops/yield, synchronous flash/HTTP và time rollover không đổi. Source comparison bao phủ các thân hàm này. Không khẳng định đo watchdog latency hoặc runtime free heap trên board; linker RAM không bao gồm peak stack/heap.

**Build/deployment:** root Config.h và private Secrets.h path giữ nguyên. Chỉ add src include root; pinned framework/deps/board/filesystem/ldscript/upload speed nguyên cấu hình. PlatformIO tự rebuild đủ nguồn và generated library. Không đổi CI behavior; repo không có workflow/AGENTS riêng được phát hiện. Host Windows runner vẫn yêu cầu toolchain MinGW như cũ, không đổi sang Unity/native framework.

## 7. Known Issues

- Có từ trước: các tài liệu/header message lịch sử còn nhắc ESP32 gateway hoặc DHT22; banner và current README/map nói rõ source thật là DHT11/Pi-compatible node HTTP. Những thông báo source không sửa ngoài mục tiêu refactor.
- Có từ trước: host runner chỉ hỗ trợ compiler path Windows đã cấu hình; không chứng minh CI Linux. Hệ thống hiện synchronous HTTP/flash và cần đo loop latency/heap/stack/power-loss thật.
- Các phase trước vẫn thiếu thiết bị/video FFmpeg/real pipeline acceptance và các client collection-target/offline proof/provisioning; không lấp các gap này trong Phase 3.
- Không có regression nghiêm trọng do refactor được phát hiện trong checks đã chạy. Binary không byte-identical; section/symbol delta được báo cụ thể. Kiểm chứng này không thay cho real sensor/Wi-Fi/flash endurance/board watchdog.
- Chưa upload firmware hoặc filesystem, không dùng credentials thật, không mở serial, không có bằng chứng DHT11/soil calibration/ESP hardware tốt từ lượt này.
- Git changes còn unstaged/uncommitted; path cũ hiện deleted và path mới untracked tới khi staging. Mapping chứng minh không mất file, không tự commit để làm diff đẹp.

## 8. Next Phase

**Phase 4 — SENSOR DRIVER REGISTRY:** thiết kế driver registry theo roadmap. **NOT_STARTED**, không tạo scaffolding/class/manifest trước. Chờ người dùng cho phép tiếp tục.

## 9. Progress

Đã cập nhật workspace `D:/Learning/SEP/docs/development/IOT_IMPLEMENTATION_PROGRESS.md`: Current/Last Completed = 3, COMPLETED_WITH_LIMITATIONS; Next = 4, NOT_STARTED. [FEATURE_MAP](../architecture/FEATURE_MAP.md) và bảng mapping trên là chỉ dẫn vị trí code/test. Checkout ESP chính có thay đổi Phase 3; Pi/Backend/Frontend/audit checkouts được giữ nguyên.

## 10. Execution Status

PHASE 3 FINISHED.

EXECUTION PAUSED.

WAITING FOR USER AUTHORIZATION TO START THE NEXT PHASE.
