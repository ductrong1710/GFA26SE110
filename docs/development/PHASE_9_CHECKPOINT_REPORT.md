# PHASE 9 — DYNAMIC SENSOR CONFIGURATION: checkpoint

Ngày 06/12/2026 (Asia/Saigon).

## 1. Status

**BLOCKED — chờ xác nhận mô hình nghiệp vụ theo yêu cầu explicit của master. Phase 9 chưa hoàn thành implementation.**

Phase 8 đủ điều kiện chuyển tiếp; không phát hiện regression nghiêm trọng trong kiểm tra hiện tại. Phase 9 đã thực hiện phần khảo sát/đề xuất và kiểm tra baseline. Chưa tạo migration, thay quan hệ database, API, UI hoặc firmware. Không triển khai Phase 10 hay phase khác. Không commit/push/merge.

Điều kiện còn thiếu không phải xác nhận lại quyền sửa code nói chung. Master Phase 9 quy định: “Mô hình này phù hợp phần cứng hiện tại, nhưng phải xác nhận nghiệp vụ trước khi thay đổi quan hệ database.” Đã gửi câu hỏi kèm thiết kế cụ thể; chưa nhận câu trả lời lúc ghi checkpoint.

## 2. Scope

- Đọc lại tiến độ/master/báo cáo Phase 8 và evidence; kiểm tra Git, HEAD, index, conflict, hash các checkout.
- Đối chiếu GatewaySensorRegistration, SensorNode/Channel, installation setup/channel binding/configuration, inventory firmware binding, rental entitlement/historical ownership, dynamic manifest và entry point Frontend.
- Chuẩn bị mô hình và ranh giới implementation có thể review trước khi cần quyết định nghiệp vụ: [PHASE_9_DESIGN_REVIEW.md](PHASE_9_DESIGN_REVIEW.md).
- Chạy kiểm tra baseline độc lập trong lúc chờ. Không giả định thời gian chờ là phê duyệt.

## 3. Files

Added:

- `D:/Learning/SEP/Code/BackEnd/docs/development/PHASE_9_DESIGN_REVIEW.md`.
- `D:/Learning/SEP/Code/BackEnd/docs/development/PHASE_9_CHECKPOINT_REPORT.md`.

Modified:

- `D:/Learning/SEP/docs/development/IOT_IMPLEMENTATION_PROGRESS.md`.

Source/API/schema/tests: không thay đổi. Moved/Removed: không có. Evidence ngoài Git tại `D:/Learning/SEP/.iot-phase9/`: Git/file snapshots, `phase8-evidence.json`, `protection-check.json`, pytest XML/log, simulate log, Backend build/unit/PostgreSQL logs, TRX và `postgres-results.json`.

## 4. Changes và quyết định cần xác nhận

Đề nghị một ESP8266 Sensor Gateway có một SensorNode đang hiệu lực, nhiều cảm biến vật lý nhận diện bằng serial; mỗi cảm biến có một hoặc nhiều channel. Giữ InventoryDevice/InstallationDeviceSetup/ChannelBinding làm nguồn identity/history, không tạo bảng trùng chỉ vì tên SensorInstance. Cấu hình phiên bản mới chưa applied không tự cấp quyền vận hành hoặc thay binding hiện hành. Giữ legacy serial/config/readings; không đoán mapping giữa hai catalog.

Quan sát quan trọng: current `SaveClusterAsync` đã tạo/rebind node/channel/registration vật lý, nhưng registration vẫn phải qua entitlement để được thu dữ liệu. Vì vậy không tuyên bố lưu legacy đang bỏ qua quyền. Cấu hình dynamic chưa được áp dụng cần tách khỏi việc thay binding đang chạy; thiết kế đề xuất nêu rõ điều này.

Manifest ESP8266 1.1.0 có DHT11 GPIO4/5/12/13/14 và SOIL_MOISTURE A0/calibration. Sampling interval chưa là trường của configurationSchema; firmware hiện dùng `Config::SENSOR_READ_INTERVAL_MS`. Đây là điểm phải biểu diễn trung thực trong thiết kế: cấu hình lưu là mong muốn, chưa phải thiết bị đã nhận hoặc thay chu kỳ. Provisioning thuộc Phase 10.

Chỉ sửa mô tả/thiết kế, chưa phát hành contract hoặc quyết định quan hệ DB. Sau xác nhận, tiếp tục Phase 9 tại chính checkpoint này.

## 5. Verification

| Check | Baseline Phase 8 / trước lượt | Lần chạy này | Status |
|---|---|---|---|
| Git/source hash | Phase 8 after-code manifest | Tất cả source khớp; thêm report cuối Phase 8 như dự kiến | PASS |
| Index / conflict | Không staged/unmerged | Vẫn rỗng ở các checkout | PASS |
| Pi pytest | 336 PASS / 1 SKIP | 336 PASS / 1 SKIP, 15.14 s | PASS, environment skip |
| Pi compileall / simulate | PASS | PASS; 0 consumes, pending batch giữ nguyên, offline collection bị chặn | PASS |
| Backend Release build | Phase 7 PASS | 0 warnings / 0 errors, 4.40 s | PASS |
| Backend unit | 367 PASS | 367 PASS, 0 fail/skip | PASS |
| PostgreSQL integration có mục tiêu | 3 ca trong suite Phase 7 đã PASS | 3/3 PASS, 31.7878 s tổng test run | PASS theo TRX |
| PostgreSQL wrapper exit | Đã có cleanup exit 3 ở các lượt trước | Exit 3; dotnet test thành công, kiểm tra TRX 3 passed | Known runner caveat, không báo wrapper exit 0 |
| Backend/Pi git diff --check | Không lỗi whitespace | Exit 0 | PASS |
| Feature Phase 9 | Chưa triển khai | Chưa triển khai | NOT TESTED |

Lệnh:

```powershell
# Code/RaspberryPi
./.venv/Scripts/python.exe -m pytest -q -ra --junitxml=D:/Learning/SEP/.iot-phase9/phase8-gate.xml
./.venv/Scripts/python.exe -m compileall -q gateway mocks
./.venv/Scripts/python.exe -m gateway.main simulate

# Code/BackEnd
dotnet build FarmMonitoring.slnx -c Release --no-restore
dotnet test tests/FarmMonitoring.UnitTests/FarmMonitoring.UnitTests.csproj -c Release --no-build --logger 'trx;LogFileName=phase9-baseline-unit.trx' --results-directory D:/Learning/SEP/.iot-phase9/test-results
./scripts/Test-Postgres.ps1 -PostgresBin D:/IDECode/PostgreSQL/18/bin -Configuration Release -NoRestore -Filter 'FullyQualifiedName~Collection_target|FullyQualifiedName~HistoricalSensorDataTests' -LogName phase9-baseline-targeted.log
```

Ba integration tests đã xác minh: collection-targets dùng đúng credential/current rental và revoke; chỉ Zone B còn quyền khi Zone A hết hạn; dữ liệu lịch sử vẫn thuộc owner snapshot sau chuyển/hết hạn và legacy thiếu chứng cứ không bị lộ. Dùng PostgreSQL disposable của script hiện có; không thao tác database production. Không rerun toàn bộ 432 integration hoặc npm/browser suite vì chưa sửa implementation.

## 6. Compatibility

Source/hợp đồng và migration giữ nguyên byte so với baseline đầu lượt. HEAD: BackEnd `cc55d898966c`, Pi `20314e3b195a`, Frontend implementation detached `8c1fe293025b`, ESP6288 `19a489e60838`, Frontend developer `2bf83abc296a`. Các thay đổi chưa commit từ phase trước được giữ; không reset/clean/switch/fetch/pull.

Git snapshots bảo vệ 907 file Backend trước thêm tài liệu, 113 file Pi, 444 file Frontend implementation, 80 ESP6288 và 330 Frontend developer. ESP32 không được sửa. Không có schema, seed, operational data, credentials hoặc cấu hình thật bị đổi.

## 7. Known Issues / giới hạn

- Chưa có xác nhận mô hình nghiệp vụ: đây là lý do implementation Phase 9 phải chờ, không phải regression Phase 8.
- Một Pi synthetic video test skip vì thiếu FFmpeg/ffprobe trên PATH; hai deprecation warnings alias network profile giữ nguyên.
- Script PostgreSQL truyền native exit 3 của kiểm tra server đã dừng ra wrapper; giữ nguyên runner, đọc kết quả thực trong TRX. Log có cảnh báo background worker/table chưa tồn tại trong lúc database test khởi tạo; cả ba ca hoàn tất Passed. Không đánh đồng warning này với test fail hoặc sửa ngoài scope.
- Chưa kiểm thử thiết bị thật, live Backend hoặc browser cho tính năng mới. Chưa có feature Phase 9 để nghiệm thu E2E.

## 8. Next Phase

**Chưa chuyển Phase 10.** Bước tiếp theo là nhận xác nhận mô hình và hoàn tất implementation/build/test Phase 9 theo thiết kế được chốt. Phase 10 provisioning vẫn NOT_STARTED.

## 9. Progress

Tiến độ chung ghi Phase 8 vẫn là Last Completed Phase; Phase 9 BLOCKED_PENDING_MODEL_CONFIRMATION, đã hoàn thành gate/design/baseline nhưng chưa implementation. Không ghi Phase 9 COMPLETED.

## 10. Execution Status

PHASE 9 NOT FINISHED — MODEL CONFIRMATION REQUIRED.

EXECUTION PAUSED AT PHASE 9 DESIGN CHECKPOINT.

WAITING FOR USER CONFIRMATION; NO LATER PHASE STARTED.
