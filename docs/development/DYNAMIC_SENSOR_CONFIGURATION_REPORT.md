# Phase 9 — Dynamic Sensor Configuration

Ngày báo cáo: 06/12/2026, Asia/Saigon. Người dùng đã xác nhận mô hình trước khi thêm schema. Báo cáo này thay checkpoint thiết kế về trạng thái hiện hành; giữ checkpoint làm lịch sử.

## 1. Status

COMPLETED_WITH_LIMITATIONS. Phase 9 hoàn tất trong phạm vi phần mềm đã xác minh; Phase 10–14 chưa triển khai. Không commit/push/merge.

## 2. Scope

Đúng Phase 9 trong master `attachments/3a43d693-9b78-4df7-af9b-eb0323c245e8/Pasted text.txt`: KTV cấu hình serial/driver/board/Farm/Zone/GPIO/channel/sampling/calibration, lưu snapshot version/hash; không provisioning/ACK/measurement v2/offline grant/camera/autopilot. Một Gateway ↔ một Node active, nhiều sensor serial, nhiều channel; tái sử dụng bảng ownership đã có thay vì tạo SensorInstance trùng.

Gate Phase 8: đọc lại báo cáo, đối chiếu hashes/Git và baseline mới Pi 336 PASS/1 SKIP, compileall/simulate PASS; Backend build Release 0 warnings/errors, 367 unit và 3 targeted PostgreSQL integration PASS. Last Completed Phase lúc bắt đầu là 8. Xác nhận mô hình ngày 06/12 đã mở checkpoint trước implementation.

## 3. Files

Backend gốc `D:/Learning/SEP/Code/BackEnd`, branch BackEnd, HEAD `cc55d898966c34642bedd8cf98173e14181b8f39`. Frontend tại `D:/Learning/SEP/.iot-audit/checkouts/FrontEnd`, detached HEAD `8c1fe293025b22440e1a4bc97901f8e19b69fe58` như Phase 7; không chép đè checkout cũ `Code/FrontEnd`.

Các đường dẫn dưới đây tương đối với hai gốc trên, ghi **chỉ delta Phase 9**; thay đổi cũ Phase 5/7 được giữ nguyên.

Backend **13 added / 7 modified / 0 moved / 0 removed**:

| Loại | Đường dẫn |
|---|---|
| Added | docs/development/PHASE_9_CHECKPOINT_REPORT.md |
| Added | docs/development/PHASE_9_DESIGN_REVIEW.md |
| Added | docs/development/DYNAMIC_SENSOR_CONFIGURATION_REPORT.md |
| Added | docs/devices/DYNAMIC_SENSOR_CONFIGURATION.md |
| Added | src/FarmMonitoring.Application/Features/Installations/Contracts/DynamicSensorContracts.cs |
| Added | src/FarmMonitoring.Application/Features/Installations/Rules/DynamicSensorRules.cs |
| Added | src/FarmMonitoring.Domain/Entities/Installations/SensorConfigurationRevision.cs |
| Added | src/FarmMonitoring.Infrastructure/Persistence/Configurations/Installations/SensorConfigurationRevisionConfiguration.cs |
| Added | src/FarmMonitoring.Infrastructure/Persistence/Migrations/20261205235812_DynamicSensorConfiguration.cs |
| Added | src/FarmMonitoring.Infrastructure/Persistence/Migrations/20261205235812_DynamicSensorConfiguration.Designer.cs |
| Added | src/FarmMonitoring.Infrastructure/Repositories/Installations/InstallationFieldRepository.DynamicSensors.cs |
| Added | tests/FarmMonitoring.IntegrationTests/Installations/DynamicSensorConfigurationTests.cs |
| Added | tests/FarmMonitoring.UnitTests/Installations/DynamicSensorRulesTests.cs |
| Modified | docs/api/API.md |
| Modified | docs/architecture/DATABASE.md |
| Modified | docs/architecture/FEATURE_MAP.md |
| Modified | docs/business/BUSINESS_RULES.md |
| Modified | src/FarmMonitoring.Api/Controllers/Installations/InstallationFieldController.cs |
| Modified | src/FarmMonitoring.Application/Features/Installations/Contracts/InstallationFieldContracts.cs |
| Modified | src/FarmMonitoring.Infrastructure/Persistence/Migrations/AppDbContextModelSnapshot.cs |

Frontend **4 added / 2 modified / 0 moved / 0 removed**:

| Loại | Đường dẫn |
|---|---|
| Added | src/components/app/DynamicSensorConfiguration.jsx |
| Added | tests/dynamic-sensor.test.jsx |
| Added | e2e/dynamic-sensor.spec.js |
| Added | docs/DYNAMIC_SENSOR_CONFIGURATION.md |
| Modified | src/components/app/InstallationConnections.jsx |
| Modified | package.json |

Ngoài repo: cập nhật nguồn tiến độ chung `D:/Learning/SEP/docs/development/IOT_IMPLEMENTATION_PROGRESS.md`; evidence tạm `.iot-phase9/` không commit.

## 4. Changes

- GET/PUT `installation-jobs/{jobId}/field-work/sensor-configurations/{serialId}`; KTV đúng assignment lưu trong installation window, Admin chỉ xem. Tái dùng policy/JWT, khóa catalog/flight/user/job; request expected job/config version, unique DB version; retry không nhân bản.
- Backend suy target/driver từ setup, registration, SKU và capability report. Kiểm board/firmware/hash/ACTIVE/non-demo, đúng serial/job/Zone/Node; pin allowlist và alias GPIO, một A0, đủ measurement/channel, schema và calibration, chu kỳ ms, giới hạn payload.
- Snapshot bất biến với actor/server time/hash. Read history tối đa 50 bản gần nhất; DB giữ toàn bộ. Khi setup thu hồi hoặc binding đổi, GET vẫn cho xem snapshot theo quyền job và không sửa.
- Migration additive một bảng JSONB, FKs Restrict và unique; không backfill, không đổi Node/channel/registration/rental/readings/legacy ACK. 216 migration files cũ giữ byte-for-byte. EF has-pending-model-changes báo không drift.
- UI mở trong ngữ cảnh job/Farm/Zone/Gateway, dữ liệu driver/schema từ API, validate native sau tương tác, retry giữ draft, conflict chặn overwrite, history/readonly, cảnh báo rời hồ sơ. GPIO chọn một lần và tự điền configuration.pin; vùng nội dung cuộn chung tránh history dài bị cắt. Không thêm dependency.
- Giữ hai implementation catalog theo C4–C5. Phần tĩnh và dynamic tách endpoint/nút; không đoán mapping driver/measurement.

## 5. Verification

| Kiểm tra | Baseline / trước thay đổi | Kết quả hiện tại |
|---|---|---|
| Pi regression gate | Phase 8 336 PASS/1 SKIP | Rerun 336 PASS/1 SKIP, simulate/compileall PASS; source Pi không đổi |
| Backend Release build | 0 warnings/errors | Bản cuối PASS, 0 warnings/errors (3,08s) |
| Unit tests | 367 PASS | Bản cuối 385 unit PASS; tăng18ca so với baseline |
| Integration PostgreSQL | Phase 7 432 PASS; gate mới 3/3 PASS | Bản cuối **435/435 PASS**,0fail/skip,23,5825phút; cùng385unit = **820 PASS**, runner exit0. Lượt đầu431/434 được giữ làm lịch sử lỗi. |
| EF model | Không drift | Không drift sau migration mới; database test tạm đã migrate thành công |
| Frontend lint | 85 warnings | Exit 0, 85 warnings baseline, không thêm warning |
| Frontend test | 383 PASS | 387 PASS (132 Node + 253 component + 2 user management) trên bản cuối sau sửa pin/guard/cuộn history; targeted 4/4 PASS |
| Frontend build | PASS | Bản cuối PASS; npm ci exit0, dotnet restore exit0 |
| Browser Edge fixture | Không có ca dynamic | 3 dynamic + 3 legacy tại1440/768/390 PASS; rerun dynamic bản cuối3/3 PASS, bao gồm cuộn history20bản |
| Git/hash | Index sạch, nhiều thay đổi cũ | Không conflict/stage/commit; Pi/ESP6288/Frontend cũ nguyên hash/HEAD |

Lỗi phát hiện và xử lý trong vòng verification:

1. Fixture API mới giả có tài khoản technician mặc định; đã tạo account test riêng theo role, không sửa seed ứng dụng.
2. Fixture browser thiếu acceptanceDeadlineAt khiến route đi luồng legacy; đã bổ sung fixture đúng hợp đồng. Error 5xx được API client chuyển sang generic text; test kỳ vọng theo client hiện có.
3. Test mới publish firmware ESP8266 giả trên shared database, khiến test catalog cũ từ chối downgrade. **Regression isolation của test**, đã chuyển lớp DynamicSensor sang collection/database riêng, không đổi rule catalog hay assertions cũ.
4. Full run thiếu ffprobe trên PATH: MP4 test trả422 thay400 ở clip cắt ngắn. Lượt xác minh sau dùng `.local/ffmpeg/bin` có sẵn trong process PATH; không sửa video validation.
5. Test monitoring chờ sensor rồi delay cố định1,2s; UAV alert cuối vòng chưa có ở full run. Rerun targeted và full mới đều đã qua ca này, không sửa test/logic monitoring; full kết luận theo TRX cuối.
6. Analyzer xUnit2031 ở assertion mới được sửa đúng overload predicate; không tắt analyzer. Pin/channel newline được thêm test và regex kết thúc tuyệt đối.

13/13 integration targeted cuối PASS (56,6707s), bao gồm3ca Phase9 +8catalog +MP4 +monitoring, runner exit0. Đã xác minh các ca lỗi cũ cũng PASS trong full rerun; toàn suite cuối820/820PASS.

Evidence: `.iot-phase9/first-full-results.json`, TRX ở `.iot-phase9/test-results`, `.iot-phase9/backend-full.log`, `.local/phase9-full.log`; frontend `frontend-test.log`, `frontend-final-lint.log`, `frontend-final-targeted.log`, `frontend-final-build.log`, `browser-final.log`, `browser-verified.log`. Đã mở xem ảnh desktop/tablet/mobile thật do Edge headless chụp; không phải mockup. Browser dùng HTTP fixtures; API integration chạy PostgreSQL thật độc lập.

Lệnh kiểm chứng chính (PowerShell, tại đúng checkout):

```powershell
dotnet restore FarmMonitoring.slnx
$env:PATH = 'D:/Learning/SEP/Code/BackEnd/.local/ffmpeg/bin;' + $env:PATH
./scripts/Test-Postgres.ps1 -PostgresBin 'D:/IDECode/PostgreSQL/18/bin' -Configuration Release -NoRestore -LogName phase9-final.log
# Runner chạy dotnet build --no-restore --configuration Release, sau đó dotnet test --no-build --configuration Release với TRX.
dotnet ef migrations has-pending-model-changes --project src/FarmMonitoring.Infrastructure --startup-project src/FarmMonitoring.Infrastructure --context AppDbContext --configuration Release --no-build
npm ci
npm run lint
npm test
npm run build
npx playwright test e2e/dynamic-sensor.spec.js e2e/b913-field-placement.spec.js
```

EF design-time sử dụng connection placeholder tới localhost port1, không kết nối DB ứng dụng. Script migration được sinh để review ở `.iot-phase9/migration.sql`. Commands frontend chạy tại checkout FE; `npm ci` giữ package-lock/dependency versions. Không chạy workflow GitHub từ xa vì chưa commit/push.

Kết quả cuối: `.iot-phase9/final-results.json`, `test-results/phase9-final-unit.trx`, `test-results/phase9-final-integration.trx`, `backend-final.log` và `.local/phase9-final.log`. Giữ toàn bộ 799 test baseline Phase 7 và thêm 21 ca (18 unit / 3 integration). Đối chiếu discovery với lượt đầu không mất case. Runner exit0, cluster cuối `postgres-ee547ec01fd74296b11e7f66ba654fd5` đã dừng/xóa, không còn process. Frontend bản cuối 387 PASS, lint 85 warnings baseline, build exit 0, 3 dynamic + 3 legacy Edge PASS; ảnh 20 phiên bản xác minh cuộn history ở 390/768/1440. Restore/npm ci/EF pending/script exit 0. 152 Markdown links không lỗi. Không có regression nghiêm trọng còn mở qua các kiểm tra đã chạy.

Thời gian integration 23,5825 phút là máy Windows local; GitHub workflow đặt timeout 20 phút trên Ubuntu. Chưa chạy Actions từ xa, không khẳng định đáp ứng timeout CI và không tự thay workflow.

## 6. Compatibility và demo

Hợp đồng/example/demo chi tiết: [DYNAMIC_SENSOR_CONFIGURATION.md](../devices/DYNAMIC_SENSOR_CONFIGURATION.md). Frontend hướng dẫn tại `docs/DYNAMIC_SENSOR_CONFIGURATION.md` trong checkout FE.

Deployment: backup theo quy trình hiện có, áp dụng migration mới trong môi trường thử trước, triển khai Backend rồi Frontend. Không chạy database update vào ứng dụng ở lượt này. Không cần sửa Pi/ESP cho Phase 9, không thay network/HTTP/ACK/heartbeat/mission/sync/batchKey/authentication/payments.

KTV vào hồ sơ được giao → Thiết bị → Sensor Gateway → Cấu hình firmware cảm biến → chọn serial/pin/channel/chu kỳ/calibration → lưu → xem version/hash. Admin xem history; Owner/KTV khác bị chặn. API lỗi giữ draft; 409 cần lấy bản hiện hành. Không có bước apply trên phần cứng ở demo này.

## 7. Known issues và giới hạn

- Cấu hình chỉ SAVED. Capability không chứng minh online hay wiring vật lý; driver/interval/calibration phải revalidate khi Phase10 triển khai. Firmware chưa hỗ trợ sampling runtime không được giả đã áp dụng.
- History UI/API lấy50bản gần nhất; không xóa các bản cũ. Read theo job assignment hiện hành, không cấp FarmOwner quyền cấu hình.
- TestSocket/TestServer cảnh báo RequestSizeLimit feature không hỗ trợ và historical schema fixture có worker log42P01; phân biệt assertion/TRX với log. Không che lỗi thực sự bằng cách bỏ test.
- Frontend giữ85lintwarnings, warning dynamic imports/build và canvas jsdom có sẵn; không nâng dependency. Npm vulnerabilities trong baseline chưa được xử lý ngoài scope.
- Chưa E2E browser→Backend thật→Pi/ESP, chưa SSH/deploy/flash/flight, chưa áp migration vào database ứng dụng. Không kiểm RF/GPIO/calibration thực tế.

## 8. Next Phase

Phase 10 — Secure Device Provisioning, **NOT_STARTED**. Chỉ đọc gate/master/report và triển khai khi người dùng yêu cầu tiếp; không tự chuyển Phase.

## 9. Progress

Nguồn tiến độ chung duy nhất: `D:/Learning/SEP/docs/development/IOT_IMPLEMENTATION_PROGRESS.md`. Phase9 **COMPLETED_WITH_LIMITATIONS**, Last Completed Phase9; dừng chờ yêu cầu Phase10.

## 10. Execution Status

PHASE 9 FINISHED.
EXECUTION PAUSED.
WAITING FOR USER AUTHORIZATION TO START THE NEXT PHASE.
PHASE 10–14 NOT_STARTED.
NO COMMIT / PUSH / MERGE.
