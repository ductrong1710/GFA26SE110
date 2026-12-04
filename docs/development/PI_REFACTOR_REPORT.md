# PHASE 2 — REFACTOR RASPBERRY PI

## 1. Status

**COMPLETED_WITH_LIMITATIONS**, 05/12/2026 (Asia/Saigon). Chỉ Phase 2 đã thực hiện; Phase 3 chưa bắt đầu. Không commit, push, merge, SSH, flash, thay Wi-Fi hoặc vận hành UAV/camera.

Nguồn yêu cầu: master task attachment `D:/IDECode/CodexData/home/attachments/3a43d693-9b78-4df7-af9b-eb0323c245e8/Pasted text.txt`, phần PHASE 2; workspace `D:/Learning/SEP/docs/development/IOT_IMPLEMENTATION_PROGRESS.md` và báo cáo Phase 1. Đã đọc lại trước khi sửa.

Checkout chính: **D:/Learning/SEP/Code/RaspberryPi**, branch **pi**, HEAD `20314e3b195a0d2a3deb04a7cad4963eade0f701`. Baseline Phase 2 là **HEAD cộng toàn bộ thay đổi Phase 1 chưa commit**, không phải riêng HEAD. Đã xác nhận hash/absence của đủ 46 paths trong transfer-main.json khớp; không có thay đổi developer mới ngoài Phase 1. Không reset/stash hoặc đổi worktree.

Phase 1 đủ điều kiện chuyển tiếp: báo cáo hoàn tất, chạy lại baseline **251 passed, 1 skipped**, 2 deprecation warnings, 13.72 s. Skip FFmpeg và thiếu hardware acceptance là hạn chế đã có, không phải regression ngăn refactor tổ chức file. Snapshot 67 files trong `.iot-phase2/baseline` không chứa private env/data/venv.

## 2. Scope

Tổ chức Python/test/docs theo feature, ưu tiên chuyển nguyên module. Tách Runtime/process lock khỏi CLI, cập nhật imports/fixtures/resource paths/package data. Bảo toàn package gateway, python -m gateway.main, command entrypoint, environment keys/precedence, systemd, data_dir, schema/migration, outbox, auth, ACK/retry, GPS input và lifecycle/reconciliation.

Không viết lại nghiệp vụ, thêm dependency, tạo Driver Registry/collection-targets/offline grants/provisioning/camera provider hay firmware mới. Controller và capture vẫn unavailable như Phase 1.

## 3. Files

Tất cả đường dẫn tương đối bên dưới nằm tại **D:/Learning/SEP/Code/RaspberryPi/**; đây là đường dẫn source thực trong checkout chính. Path inventory máy đọc được: `D:/Learning/SEP/.iot-phase2/logs/change-inventory.json` và `path-map.json`.

**44 đường dẫn di chuyển**, **27 file thêm**, **8 file sửa tại chỗ**, **0 file nghiệp vụ xóa ngoài các đường dẫn cũ đã được chuyển**. Các file moved có thể đồng thời cập nhật imports/links. Raw git diff so HEAD bao gồm Phase 1 và chưa tính nội dung thư mục untracked như rename; dùng bảng/snapshot này để review riêng Phase 2. Các thao tác filesystem rename giữ nguyên version Phase 1 chưa commit; Git index giữ nguyên, không stage.

### Moved — bảng cũ → mới

| Trước Phase 2 | Sau Phase 2 |
|---|---|
| `gateway/config.py` | `gateway/core/config.py` |
| `gateway/backend.py` | `gateway/backend/delivery.py` |
| `gateway/sensors.py` | `gateway/sensors/collection.py` |
| `gateway/missions.py` | `gateway/missions/engine.py` |
| `gateway/aircraft.py` | `gateway/aircraft/safety.py` |
| `gateway/gps.py` | `gateway/navigation/gps.py` |
| `gateway/gps_udp.py` | `gateway/navigation/gps_udp.py` |
| `gateway/http.py` | `gateway/network/http.py` |
| `gateway/network.py` | `gateway/network/routing.py` |
| `gateway/storage.py` | `gateway/storage/database.py` |
| `gateway/video.py` | `gateway/video/media.py` |
| `gateway/migrations/001_initial.sql` | `gateway/storage/migrations/001_initial.sql` |
| `gateway/migrations/002_telemetry_retries.sql` | `gateway/storage/migrations/002_telemetry_retries.sql` |
| `tests/test_config.py` | `tests/core/test_config.py` |
| `tests/test_runtime.py` | `tests/core/test_runtime.py` |
| `tests/test_aircraft_unavailable.py` | `tests/aircraft/test_aircraft_unavailable.py` |
| `tests/test_backend.py` | `tests/backend/test_backend.py` |
| `tests/test_sensors.py` | `tests/sensors/test_sensors.py` |
| `tests/test_missions.py` | `tests/missions/test_missions.py` |
| `tests/test_gps.py` | `tests/navigation/test_gps.py` |
| `tests/test_gps_udp.py` | `tests/navigation/test_gps_udp.py` |
| `tests/test_http.py` | `tests/network/test_http.py` |
| `tests/test_network.py` | `tests/network/test_network.py` |
| `tests/test_storage.py` | `tests/storage/test_storage.py` |
| `tests/test_video.py` | `tests/video/test_video.py` |
| `tests/test_video_ffmpeg.py` | `tests/integration/test_video_ffmpeg.py` |
| `tests/test_e2e.py` | `tests/integration/test_e2e.py` |
| `tests/test_recovery.py` | `tests/integration/test_recovery.py` |
| `docs/architecture.md` | `docs/architecture/architecture.md` |
| `docs/compatibility.md` | `docs/architecture/compatibility.md` |
| `docs/backend-integration.md` | `docs/api/backend-integration.md` |
| `docs/sensor-contract.md` | `docs/api/sensor-contract.md` |
| `docs/video-contract.md` | `docs/api/video-contract.md` |
| `docs/gps-udp-protocol.md` | `docs/api/gps-udp-protocol.md` |
| `docs/gps.md` | `docs/hardware/gps.md` |
| `docs/flight-safety.md` | `docs/hardware/flight-safety.md` |
| `docs/hardware-checklist.md` | `docs/hardware/hardware-checklist.md` |
| `docs/deployment.md` | `docs/deployment/deployment.md` |
| `docs/verification.md` | `docs/testing/verification.md` |
| `docs/ground-station-handoff.md` | `docs/development/ground-station-handoff.md` |
| `docs/ground-station-files.md` | `docs/development/ground-station-files.md` |
| `docs/ground-station-api-review.md` | `docs/development/ground-station-api-review.md` |
| `docs/gps-approach-handoff.md` | `docs/development/gps-approach-handoff.md` |
| `docs/mf02-handoff.md` | `docs/development/mf02-handoff.md` |

### Added

- `docs/architecture/FEATURE_MAP.md`
- `docs/development/PI_REFACTOR_REPORT.md`
- `docs/superpowers/plans/2026-12-05-pi-feature-organization.md`
- `gateway/aircraft/__init__.py`
- `gateway/backend/__init__.py`
- `gateway/core/__init__.py`
- `gateway/core/runtime.py`
- `gateway/missions/__init__.py`
- `gateway/navigation/__init__.py`
- `gateway/network/__init__.py`
- `gateway/sensors/__init__.py`
- `gateway/storage/__init__.py`
- `gateway/video/__init__.py`
- `tests/__init__.py`
- `tests/aircraft/__init__.py`
- `tests/backend/__init__.py`
- `tests/core/__init__.py`
- `tests/helpers/__init__.py`
- `tests/helpers/gps_fixtures.py`
- `tests/helpers/mission_fixtures.py`
- `tests/integration/__init__.py`
- `tests/missions/__init__.py`
- `tests/navigation/__init__.py`
- `tests/network/__init__.py`
- `tests/sensors/__init__.py`
- `tests/storage/__init__.py`
- `tests/video/__init__.py`

### Modified in place

- `README.md`
- `docs/superpowers/plans/2026-12-01-ground-station-gps.md`
- `gateway/main.py`
- `mocks/demo.py`
- `mocks/gps_udp.py`
- `mocks/sensor.py`
- `pyproject.toml`
- `scripts/benchmark.py`

Ngoài repo: modified `D:/Learning/SEP/docs/development/IOT_IMPLEMENTATION_PROGRESS.md`; evidence/scripts/snapshots/build artifacts chỉ tại `D:/Learning/SEP/.iot-phase2/`. Không đưa các artifact này vào Git. Thư mục build sinh từ Phase 1 được giữ ở `.iot-phase2/pre-refactor-build` trước build mới để không lẫn flat modules cũ.

## 4. Changes

Trước: 12 implementation/entrypoint Python files đặt phẳng trong gateway, 15 test files đặt phẳng trong tests, 16 tài liệu cấp docs root cùng các plan lịch sử.

Sau:

```text
gateway/
  __init__.py
  main.py
  core/config.py, runtime.py
  backend/delivery.py
  sensors/collection.py
  missions/engine.py
  aircraft/safety.py
  navigation/gps.py, gps_udp.py
  network/http.py, routing.py
  storage/database.py, migrations/*.sql
  video/media.py
tests/
  core/, backend/, sensors/, missions/, aircraft/, navigation/
  network/, storage/, video/, integration/, helpers/, fixtures/
docs/
  architecture/, api/, hardware/, deployment/, testing/, development/
  superpowers/plans/
```

- `main.py` vẫn sở hữu argparse/CLI và entrypoint. `core/runtime.py` nhận nguyên thân Runtime/exclusive, giữ lịch worker, startup/close, GPS log và recovery gate. Không thay service scheduling.
- Các module implementation khác chuyển nguyên vẹn, chỉ đổi import. `core/config.py` điều chỉnh parents[1] → parents[2] để `.env` vẫn ở đúng project root; adjacent env rồi process environment vẫn override theo thứ tự cũ.
- SQL chuyển cạnh storage/database.py nên lookup tương đối hiện tại vẫn đúng. Package-data chuyển sang gateway.storage/migrations/*.sql; SQL bytes/schema/user_version không đổi. Database runtime vẫn cfg.data_dir/gateway.db.
- Package initializers export các interface công khai sẵn có; không có sys.modules alias hay module .py và package cùng tên. Script/fixtures/tests đều dùng canonical import mới. Common package imports như gateway.storage.Store còn hoạt động, nhưng direct module paths gateway.config/gps/gps_udp/http phải đổi theo mapping.
- Shared mission/GPS test fixtures chuyển sang tests/helpers; các suite chạy độc lập, không phụ thuộc sibling test discovery. Các test identities/parameters/assertions được bảo toàn; chỉ imports, patch targets và fixture root paths thay đổi.
- Tài liệu phân nhóm và sửa relative links theo cả vị trí file nguồn và đích. Lịch sử handoff giữ banner; docs/superpowers vẫn ở đường dẫn tooling cũ. README dẫn vào [FEATURE_MAP](../architecture/FEATURE_MAP.md) và báo cáo này.

**Điều chỉnh so với cấu trúc định hướng:** không tạo devices/sync/telemetry/services/exceptions/schema.py rỗng. Trusted registration/collection hiện ở cùng sensors module; client và ba delivery workers ở cùng backend module, có quan hệ chặt qua batch/outcome helpers. Video recorder/uploader cũng giữ một module. Chưa có lợi ích đủ rõ để cắt các module này trong một lần refactor tổ chức file; master prompt ưu tiên di chuyển nguyên module. Package __init__ files có nhiệm vụ exports/discovery cụ thể, không là framework dự phòng.

## 5. Verification

Môi trường: Windows PowerShell, Python 3.15.2/pytest 9.2, `.venv/Scripts/python.exe` của checkout chính; chỉ loopback và SQLite tạm. Các kết quả host không thay cho Pi OS/Linux/systemd/hardware.

| Check | Baseline Phase 1 trên folder chính | Current Phase 2 | Status |
|---|---|---|---|
| Full pytest | 251 pass, 1 skip; 13.72 s | **251 pass, 1 skip; 13.84 s**, 2 warnings | PASS phần chạy; skip FFmpeg giữ nguyên |
| Test discovery/parameters | 252 test IDs | 252, tập ID theo basename+case/parameters giống hệt | PASS, không giảm test |
| Moved module AST | Snapshot Phase 1 | Bằng nhau sau bỏ import và chuẩn hóa duy nhất .env root depth | PASS |
| Runtime/CLI definitions | main.py | Cùng thân class/function trong main + core/runtime | PASS |
| SQL migrations | 001/002 | Byte-for-byte identical | PASS |
| Env/JSON/systemd | Baseline bytes | Không đổi .env.example, 2 config templates, unit/drop-in | PASS |
| Compileall | Import chạy ở baseline | gateway/mocks/tests exit 0 | PASS |
| CLI simulate/dry-run/help | Ground-only | exit 0, cùng 2 measurement/2 readings/1 unresolved, zero consume | PASS |
| Wheel build/install | Phase 1 wheel | Build isolation, cài target riêng, reverse import tất cả modules và simulate ngoài source tree | PASS |
| Wheel layout/resource | Flat modules | Feature packages + SQL resources; không còn module cũ hay Tello | PASS |
| Old database reopen | DB tạo bằng snapshot Phase 1 | Installed Phase 2 đọc, iterdump/schema/identity/state không đổi, integrity_check=ok | PASS |
| Standalone shared-fixture suites | N/A | Aircraft 7 pass; GPS UDP 24 pass khi chạy riêng | PASS |
| Backlog host benchmark | Không so hiệu năng với baseline | 1000 records / 10 batches; 0.283 s; Python tracked peak 0.255 MiB | Functional PASS, không suy Pi performance |
| Bash scripts | Có sẵn | bash -n riêng mỗi script exit 0 | Syntax PASS |
| Systemd | Existing unit | File không đổi, gateway.main/service import/CLI tồn tại | Static PASS; chưa chạy Linux service |
| Markdown links/Git whitespace | Baseline | Kiểm tra links và diff --check | PASS |
| Other branches | Sạch ở Phase 1 | BE/FE developer + BE/FE/ESP audit sạch, HEAD không đổi | PASS |
| BE/FE/ESP build/test | Phase 0 evidence | Không chạy lại vì không sửa nhánh đó | Không nhận là kết quả mới |

Lệnh chính:

```text
python -m pytest -q -ra --junitxml=<logs>/baseline.xml
python -m pytest -q -ra --junitxml=<logs>/final.xml
python -m pytest tests/aircraft/test_aircraft_unavailable.py -q
python -m pytest tests/navigation/test_gps_udp.py -q
python -m compileall -q gateway mocks tests
python -m gateway.main simulate
python -m gateway.main dry-run
python -m gateway.main --help
python -m pip wheel . --no-deps --wheel-dir D:/Learning/SEP/.iot-phase2/dist
python -m pip install --no-deps --target D:/Learning/SEP/.iot-phase2/installed-wheel <wheel>
python scripts/benchmark.py --records 1000
bash -n scripts/check-network.sh
bash -n scripts/setup-ap.sh
git diff --check
```

Installed wheel import/demo và old-DB reopen chạy ngoài repo với PYTHONPATH trỏ installed-wheel, tránh vô tình import source thay artifact. Kiểm tra AST là chứng cứ structural bổ sung, không thay thế tests. SQL snapshot chứa mission RECOVERY_REQUIRED, record/identity liên kết mission, outbox HELD với retry count, telemetry UNCERTAIN, video QUARANTINED và journal; không sử dụng database ứng dụng.

Evidence ở `D:/Learning/SEP/.iot-phase2/logs/`: baseline-tests.log/xml, after-moves.log, final-tests.log/xml, compatibility.json, verification.json, path-map.json, change-inventory.json, wheel-build/install/import/simulate logs, old-db-create/reopen logs, benchmark.log và final-review.json. Skip duy nhất là synthetic FFmpeg test, host thiếu ffmpeg; không thêm skip, disable test hoặc sửa assertion để che regression.

## 6. Compatibility

**API/Firmware:** không thay routes, request/response/envelope/header/token, identity/farm/zone, measurement/channel keys, NMEA/GPS UDP wire format. Imports trong mocks đổi theo module mới; transport/code nghiệp vụ AST giữ nguyên. Không sửa ESP8266/ESP32/Backend/Frontend.

**Database/existing data:** không schema/seed/migration mới, không reset DB. Migration files chỉ đổi chỗ trong package; bản wheel có đủ resource và đọc được SQLite do bản cũ tạo. Original outbox/payload/mission links/retry/recovery states được giữ.

**CLI/systemd/config:** gateway.main và pi-gateway console entrypoint không đổi. Runtime xuất qua core/runtime nhưng main vẫn import Runtime/exclusive cho callers hiện có. Environment keys và JSON templates nguyên byte. Các path OS /etc/pi-gateway và /var/lib/pi-gateway giữ nguyên. Package module paths chuyển có mapping, không giả hỗ trợ import cũ đã được loại bỏ.

**Khuyến nghị triển khai:** dùng wheel cài qua pip, không overlay-copy package mới lên flat files cũ. Giữ backup data/env; kiểm tra wheel không lẫn build artifacts cũ. Đây là hướng dẫn, chưa triển khai lên Pi trong Phase 2.

## 7. Known Issues

- Có từ trước: thiếu FFmpeg host; chưa kiểm chứng Linux/systemd, UART/real UDP/AP/WAN, Pi4 resources/power-loss/camera/ESP measurements và toàn pipeline thật.
- Các gap collection-targets/offline proof/provisioning/device media API từ Phase 0 vẫn còn, chờ đúng phase. Không giả sync mock là operational authorization hoặc nhận nghiệm thu E2E thật.
- Không có controller/capture provider sau Phase 1; flight/reconciliation vẫn chặn với AIRCRAFT_CONTROLLER_NOT_CONFIGURED, requested capture vẫn VIDEO_SOURCE_NOT_CONFIGURED. Phase 2 không làm thay đổi các giới hạn này.
- Git chưa commit Phase 1 và Phase 2, nên raw diff HEAD lớn và nhiều path cũ xuất hiện deleted/new untracked trước khi staging. Snapshot + mapping giúp review đúng phiên bản, không có source bị thất lạc. Không tự stage/commit.
- Direct Python imports vào bốn flat modules config/gps/gps_udp/http phải cập nhật; tất cả caller trong repo đã được sửa và quét. Script ngoài repo không được kiểm kê; dùng FEATURE_MAP để cập nhật nếu có. Public CLI/API/data contracts không đổi.
- Không phát hiện regression do Phase 2 trong phạm vi đã kiểm tra. Chưa có bằng chứng phần cứng để khẳng định mọi triển khai đều pass.

## 8. Next Phase

**Phase 3 — REFACTOR ESP8266:** tổ chức firmware theo module, giữ protocol và build/test. Chưa bắt đầu; chỉ thực hiện khi người dùng tiếp tục. Không tạo file hoặc sửa nhánh ESP trong Phase 2.

## 9. Progress

Workspace progress `D:/Learning/SEP/docs/development/IOT_IMPLEMENTATION_PROGRESS.md` được cập nhật: Current/Last Completed = 2, COMPLETED_WITH_LIMITATIONS; Next = 3, NOT_STARTED. Source làm trực tiếp tại folder Pi chính như yêu cầu. [Feature map](../architecture/FEATURE_MAP.md) và bảng mapping trong báo cáo này chỉ rõ vị trí thêm/sửa tính năng.

## 10. Execution Status

PHASE 2 FINISHED.

EXECUTION PAUSED.

WAITING FOR USER AUTHORIZATION TO START THE NEXT PHASE.
