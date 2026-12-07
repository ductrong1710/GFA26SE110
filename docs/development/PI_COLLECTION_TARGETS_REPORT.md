# PHASE 8 — DYNAMIC COLLECTION TARGETS

## 1. Status

**COMPLETED_WITH_LIMITATIONS — SOFTWARE VERIFIED; HARDWARE NOT VERIFIED.**

Hoàn tất ngày 06/12/2026 (Asia/Saigon), trực tiếp tại `D:/Learning/SEP/Code/RaspberryPi`, branch `pi`, HEAD `20314e3b195a0d2a3deb04a7cad4963eade0f701`. Không commit, push, merge, pull, đổi branch, SSH, flash hoặc vận hành UAV. Phase 9 chưa triển khai.

Gate trước khi chuyển tiếp: đọc master prompt, tiến độ và báo cáo Phase 7; kiểm tra HEAD/status/index/conflict, TRX và hash file. Phase 7 có Backend 367 unit + 432 integration PASS; Frontend 383 tests và 5 browser cases PASS theo báo cáo/evidence. Mã Backend/Frontend khớp snapshot đã kiểm thử; chỉ báo cáo cuối của Phase 7 được cập nhật sau snapshot. Pi 104 file và ESP6288 80 file được bảo vệ ở Phase 7 khớp hoàn toàn trước Phase 8. Không có regression nghiêm trọng ngăn chuyển tiếp. Đây là xác minh evidence Phase 7, không phải chạy lại Backend/Frontend trong Phase 8.

## 2. Scope

Triển khai client và kiểm tra quyền thu thập động trên Pi bằng endpoint Backend hiện hành. Tách local trust/token, quyền Backend và toàn bộ target của mission. Refresh lúc service tick đầu tiên, theo chu kỳ, khi tải mission, trước ready/consume và trước thu thập/từng batch. Không cấp quyền từ cache khi mất mạng. Giữ giao thức ESP8266, SQLite commit trước ACK, batchKey/payload bất biến, cancellation/recovery, media và giới hạn không có aircraft controller.

Chỉ thay đổi Pi và tiến độ chung. Không triển khai SensorInstance, dynamic provisioning, dynamic measurement, offline grants, CSI camera hoặc tính năng thuộc Phase 9–14. Không tự tính ngày hết hạn thuê trên Pi.

## 3. Files

Trong repo Pi: **9 added, 26 modified, 0 moved, 0 removed** so với snapshot đầu Phase 8. Các thay đổi chưa commit từ Phase trước vẫn giữ nguyên; số lượng này không phải tổng `git diff` so với HEAD cũ.

### Added

- `D:/Learning/SEP/Code/RaspberryPi/docs/api/COLLECTION_TARGETS.md`
- `D:/Learning/SEP/Code/RaspberryPi/docs/development/PHASE_8_PLAN.md`
- `D:/Learning/SEP/Code/RaspberryPi/docs/development/PI_COLLECTION_TARGETS_REPORT.md`
- `D:/Learning/SEP/Code/RaspberryPi/gateway/backend/targets.py`
- `D:/Learning/SEP/Code/RaspberryPi/tests/backend/test_collection_targets.py`
- `D:/Learning/SEP/Code/RaspberryPi/tests/core/test_collection_targets.py`
- `D:/Learning/SEP/Code/RaspberryPi/tests/helpers/collection_permissions.py`
- `D:/Learning/SEP/Code/RaspberryPi/tests/integration/test_collection_targets.py`
- `D:/Learning/SEP/Code/RaspberryPi/tests/missions/test_collection_authorization.py`

### Modified

- `D:/Learning/SEP/Code/RaspberryPi/.env.example`
- `D:/Learning/SEP/Code/RaspberryPi/README.md`
- `D:/Learning/SEP/Code/RaspberryPi/config/gateway.example.json`
- `D:/Learning/SEP/Code/RaspberryPi/config/gateway.udp.example.json`
- `D:/Learning/SEP/Code/RaspberryPi/docs/api/backend-integration.md`
- `D:/Learning/SEP/Code/RaspberryPi/docs/architecture/FEATURE_MAP.md`
- `D:/Learning/SEP/Code/RaspberryPi/docs/architecture/architecture.md`
- `D:/Learning/SEP/Code/RaspberryPi/docs/architecture/compatibility.md`
- `D:/Learning/SEP/Code/RaspberryPi/docs/deployment/deployment.md`
- `D:/Learning/SEP/Code/RaspberryPi/docs/hardware/hardware-checklist.md`
- `D:/Learning/SEP/Code/RaspberryPi/gateway/backend/delivery.py`
- `D:/Learning/SEP/Code/RaspberryPi/gateway/core/config.py`
- `D:/Learning/SEP/Code/RaspberryPi/gateway/core/runtime.py`
- `D:/Learning/SEP/Code/RaspberryPi/gateway/missions/engine.py`
- `D:/Learning/SEP/Code/RaspberryPi/gateway/network/routing.py`
- `D:/Learning/SEP/Code/RaspberryPi/gateway/sensors/collection.py`
- `D:/Learning/SEP/Code/RaspberryPi/mocks/backend.py`
- `D:/Learning/SEP/Code/RaspberryPi/mocks/demo.py`
- `D:/Learning/SEP/Code/RaspberryPi/mocks/sensor.py`
- `D:/Learning/SEP/Code/RaspberryPi/tests/core/test_catalog_runtime.py`
- `D:/Learning/SEP/Code/RaspberryPi/tests/core/test_runtime.py`
- `D:/Learning/SEP/Code/RaspberryPi/tests/helpers/mission_fixtures.py`
- `D:/Learning/SEP/Code/RaspberryPi/tests/integration/test_catalog.py`
- `D:/Learning/SEP/Code/RaspberryPi/tests/integration/test_recovery.py`
- `D:/Learning/SEP/Code/RaspberryPi/tests/missions/test_missions.py`
- `D:/Learning/SEP/Code/RaspberryPi/tests/sensors/test_sensors.py`

Ngoài repo: cập nhật `D:/Learning/SEP/docs/development/IOT_IMPLEMENTATION_PROGRESS.md`. Evidence và script kiểm chứng nằm tại `D:/Learning/SEP/.iot-phase8/`, gồm `check_workspace.py`, `installed_smoke.py`, snapshot `baseline.json`/`after-code.json`, `phase7-gate.json`, `verification.json`, `artifact-checks.json`, log/XML test, log wheel/install và bản sao SQLite fixture. Các artifact kiểm thử không được chép vào thư mục dữ liệu vận hành hoặc commit. Không tạo file bí mật.

## 4. Changes

### Hợp đồng và identity

- `BackendClient.collection_targets()` tái sử dụng HTTPS origin, envelope và `X-Gateway-Code`/`X-Api-Key`, gọi đúng `GET /api/device/gateways/{gatewayId}/collection-targets`.
- `AuthorizedCollectionTargets` kiểm tra danh sách/ID/code, từ chối danh sách lỗi hoặc identity trùng/không rõ ràng. Giới hạn 1.000 target phù hợp giới hạn mission hiện có; danh sách quá lớn bị chặn, không bị cắt bớt.
- Map `sensorNodeCode` ↔ `deviceCode`, `sensorGatewayId` ↔ `sourceGatewayId`, đồng thời farm/zone phải khớp cấu hình trusted. Token vẫn do local registry và SensorClient kiểm tra. SensorGatewayCode không được suy ra từ SensorNodeCode; IP không phải identity duy nhất.
- `DeviceMissionResponse` hiện không có farm/zone. Pi kiểm tra node ID/code của tất cả mission target qua collection-targets và local scope; Backend tiếp tục kiểm tra farm/zone/rental khi cấp plan và nhận sync. Không bổ sung trường API giả định.

### Quyền hiện hành và mất mạng

- Snapshot chỉ ở RAM, trả bản sao cho mục đích chẩn đoán, có hạn dùng và xóa trước mỗi refresh. Không persist quyền vào SQLite.
- `COLLECTION_TARGETS_REFRESH_SECONDS=30` / JSON `collection_targets_refresh_seconds`, integer 1–300. Service dùng retry/backoff hiện hành khi refresh định kỳ thất bại. Mỗi thao tác thu/mission vẫn gọi mới, không đợi snapshot định kỳ.
- 200 rỗng, 401, 403, timeout, 5xx, revoke, expired entitlement hoặc mismatch đều chặn thu mới. Missing authority cũng chặn trực tiếp tại Collector/MissionEngine; không có cờ cấu hình bỏ qua bảo vệ.
- Kiểm tra trước I/O cảm biến và trước từng batch. Khi bị chặn, không fetch/ACK batch mới; mẫu ở lại ESP8266. Dữ liệu đã commit, batch đang chờ, original time/mission/source record key và unresolved records giữ nguyên.
- Đăng ký cục bộ, probe/manifest metadata và retry dữ liệu đã lưu là các luồng riêng. Catalog hoạt động không có nghĩa được phép thu dữ liệu. Test catalog được sửa để phân biệt lỗi API catalog với API quyền còn hoạt động.

### Mission và kiểm thử

- Không target nào được âm thầm bỏ khỏi plan. Revoke chặn download trước write/ACK, hoặc giữ nguyên plan/waypoints đã lưu nếu đang READY/DOWNLOADED. Kiểm tra lại trước ready và trước consume intent, không sinh consume khi quyền bị thu hồi.
- Thu theo mission ID yêu cầu mission persisted EXECUTING và đúng node của mission; ground samples vẫn `missionId=null`. Cancel/recovery và durable delivery tiếp tục dùng luồng cũ.
- Unit test transport dùng stub quyền được khai báo rõ trong `tests/helpers`; runtime, loopback integration và demo dùng authorizer thật. Không có stub/bypass production.
- Log có số target, gateway ID và mã lý do từ chối; không log token, auth headers hoặc raw response.

Hướng dẫn cấu hình/deploy/ground test: [COLLECTION_TARGETS.md](../api/COLLECTION_TARGETS.md). Cấu hình mẫu đã thêm mapping giả lập, không phải ID triển khai thật.

## 5. Verification

Môi trường: Windows, Python 3.15 trong venv hiện có; package vẫn yêu cầu Python ≥3.11. Tất cả HTTP test là mock/loopback. Không sử dụng database production.

| Check | Baseline | Current | Status |
|---|---|---|---|
| Pi full pytest | 296 PASS / 1 SKIP, 15.96 s | **336 PASS / 1 SKIP**, 15.03 s | PASS với environment skip |
| Discovery | 297 cases | 337 cases, tăng 40 | PASS |
| Existing cases | Hai cases READY/DOWNLOADED cho offline collection | Đổi tên và assertion theo yêu cầu chặn offline mới; vẫn giữ cả hai cases | Có thay đổi nghiệp vụ được yêu cầu, không xóa test |
| Targeted implementation | Module mới chưa có → import RED | 117 PASS sau implementation | PASS |
| Full-suite fixture corrections | 3 lỗi fixture ở lần chạy đầu | Nhóm 6 tests PASS, rồi full suite PASS | Đã xử lý |
| Compile | Package hiện hành | `compileall gateway mocks`, exit 0 | PASS |
| Simulation / dry-run | 2 samples; frozen outbox; 0 consumes | Cùng kết quả + `offlineCollectionBlocked=true` | PASS |
| Wheel build/install | Package Phase 6 | Wheel mới 69.163 bytes, isolated install, installed simulate PASS | PASS |
| Legacy SQLite | Fixture schema version 2 | Cùng schema và SHA256 logical dump | PASS |
| API entitlement source | Backend đã có endpoint/filter | Đọc DTO/service; TRX Phase 7 xác nhận 2 ca API collection-target/rental zone PASS | Evidence gate, không rerun Backend |
| Git/checkouts | HEAD/status/hash chụp trước Phase 8 | BE/FE/ESP6288 và FE developer không đổi; index/conflict rỗng | PASS |
| Markdown/path/whitespace | Existing docs | 26 links kiểm tra không hỏng; file mới/sửa không trailing whitespace; git diff --check exit 0 | PASS |

Các ca mới bao phủ credential headers/route, gateway khác node code, local scope/mapping sai hoặc thiếu, malformed/duplicate response, cache expiry/copy protection, empty/revoke, 401/403/500/timeout, mismatch mission node ID, toàn bộ target bị chặn không đổi plan, revoke giữa ready và consume, revoke trước fetch, startup/periodic config, default-deny khi thiếu authorizer và WAN reconnect.

Tình huống farm 5 tháng, Zone A 3 tháng, B 5 tháng: Pi mock trả chỉ B ở tháng 4, sau đó 403 khi farm hết hạn; A bị chặn, B hợp lệ rồi cả hai bị chặn. Không coi đây là test tính ngày thuê trên Pi. Backend đã có `Collection_targets_keep_active_zone_b_when_zone_a_expires_and_node_is_offline` và `Collection_target_api_requires_gateway_credential_and_current_farm_rental`, cả hai Passed trong TRX integration Phase 7 đã đọc lại. Implementation Backend không đổi ở Phase 8.

Lệnh đã chạy từ checkout Pi:

```powershell
./.venv/Scripts/python.exe -m pytest -q -ra --junitxml=D:/Learning/SEP/.iot-phase8/final-pytest.xml
./.venv/Scripts/python.exe -m compileall -q gateway mocks
./.venv/Scripts/python.exe -m gateway.main simulate
./.venv/Scripts/python.exe -m gateway.main dry-run
./.venv/Scripts/python.exe -m pip wheel D:/Learning/SEP/.iot-phase8/package-source --no-deps --wheel-dir D:/Learning/SEP/.iot-phase8/wheels
./.venv/Scripts/python.exe -m pip install --no-deps --target D:/Learning/SEP/.iot-phase8/installed D:/Learning/SEP/.iot-phase8/wheels/gfa26se110_pi_gateway-0.1.0-py3-none-any.whl
```

Build từ bản sao source sạch để tránh build cache chứa module trước refactor; không nâng dependency của project. Gói wheel chứa source Python hiện hành đúng byte, collection-targets module và SQLite migrations, không có module Tello. SHA256 `7be4a57c1f80445c2c22b11b6d10e0493028b8797aa525e2dbcb01e54363e69a`.

Installed smoke chạy ngoài checkout, xác nhận import từ `.iot-phase8/installed`, đọc bản sao database fixture cũ mà logical dump vẫn `aa586eb98ee23c529309496cfadaf927fbad233426e0d8e8f0f3514e693f5786`. Lần đầu script smoke mắc lỗi so sánh dấu phân cách đường dẫn Windows; đã sửa script thành `Path.is_relative_to`, chạy lại exit 0. Đây không phải lỗi package.

Không chạy lại dotnet/npm/firmware build vì không sửa các source đó; không báo kết quả Phase 7 là lần chạy mới. Evidence chính: `final-pytest.log/xml`, `final-simulate.log`, `final-dry-run.log`, `wheel-build.log`, `wheel-install.log`, `installed-smoke.json`, `phase7-gate.json`, `verification.json`, `artifact-checks.json` trong `.iot-phase8`.

## 6. Compatibility

- **API:** chỉ thêm sử dụng GET hiện có. Header, route, envelope, sync payload, launch ready/consume và error handling Backend không đổi. Một lần refresh luôn là quyết định tại thời điểm request, không phải offline grant.
- **Database/data:** không migration, không thay schema, không sửa storage engine hoặc seed; kiểm thử legacy database/durable retry pass. Dữ liệu cũ không bị xóa để áp dụng quyền mới.
- **Firmware:** không sửa ESP6288/ESP32, HTTP identity/token/read/ACK như trước. Manifest reporting vẫn tách biệt quyền thu.
- **Configuration:** thêm một interval, dùng explicit mapping sourceGatewayId/boardType đã có từ Phase 6. Config cũ không mapping vẫn load cho chẩn đoán/registration/pending delivery nhưng bị chặn operational collection. Cần Admin điền đúng ID; không tự suy từ device code/IP. Mẫu `sensor_offline` mặc định không được thu mới.
- **Branches:** kiểm tra hash của BackEnd 907 file, Frontend implementation 444, ESP6288 80 và Frontend developer 330 không đổi trong Phase này; HEAD/index/unmerged không đổi. Không đụng ESP32 hoặc sửa metadata worktree ESP32 hỏng vốn có.
- **Safety:** aircraft controller vẫn unavailable, no flight/consume trong production demo; thay đổi này không triển khai bay tự động hay hoàn thành giả mission.

## 7. Known Issues

**Tồn tại từ trước:** chưa có time-anchor/offline grants, dynamic provisioning/measurement, aircraft controller hoặc CSI provider. Backend có thể tiếp tục reject sync theo chính sách thời gian/channel/mission; mock acceptance không thay các điều kiện này. ESP32 worktree metadata lỗi là vấn đề lịch sử ngoài phạm vi.

**Phase hiện tại:** không còn regression nghiêm trọng trong suite đã chạy. Kiểm tra quyền online là hành vi mới bắt buộc: WAN outage làm dừng đọc mẫu mới và có thể khiến queue ESP8266 đầy nếu kéo dài. Mỗi batch cần thêm một request Backend; cần đo latency/tải thực tế. Endpoint không có lease có chữ ký hoặc revoke push, nên không thể đồng bộ nguyên tử một revocation sau khi request đã trả thành công với batch đang đọc. Sync server vẫn là chốt kiểm tra cuối; bản ghi bị từ chối được giữ để xử lý. Không che hạn chế này bằng cache hay offline fallback.

**Môi trường:** một test synthetic video skip vì cần FFmpeg/ffprobe trên PATH; hai deprecation warnings alias network profile giữ nguyên baseline. Host Python 3.15/Windows không chứng minh Python 3.11/Linux/Pi performance.

**Chưa kiểm chứng hardware/live:** chưa triển khai lên Pi/SSH; chưa trao đổi với ESP8266 thật hoặc Backend đang vận hành. Cần xác minh mapping inventory, token riêng, thời hạn thuê thật, Linux source routing, WAN timeout/reconnect, dung lượng queue và service restart trên bàn thử. Không chạy bay hoặc camera thật.

## 8. Next Phase

Phase 9 — Dynamic sensor configuration / SensorInstance design. Chỉ bắt đầu khi người dùng yêu cầu tiếp; không có code/schema/configuration provisioning của Phase 9 trong thay đổi này.

## 9. Progress

`D:/Learning/SEP/docs/development/IOT_IMPLEMENTATION_PROGRESS.md` ghi Phase 8 COMPLETED_WITH_LIMITATIONS, 336 pass / 1 skip, báo cáo/hợp đồng và các giới hạn nêu trên. Phase 9–14 vẫn NOT_STARTED. Các report Phase 1–7 giữ nguyên lịch sử, tài liệu vận hành hiện hành có ghi chú supersede hành vi offline cũ.

## 10. Execution Status

PHASE 8 FINISHED.

EXECUTION PAUSED.

WAITING FOR USER AUTHORIZATION TO START THE NEXT PHASE.
