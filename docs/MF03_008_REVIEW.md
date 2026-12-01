# MF03-008 — Bảo trì đến hạn chờ Admin phân công

Ngày: **17/11/2026**. Phạm vi: backend maintenance schedule và worker; không chuyển sang MF03-009.

## Hành vi

- Worker tạo job `MAINTENANCE / UNASSIGNED`, không gán Technician, ngày hẹn hoặc assignment attempt.
- Technician trong policy là gợi ý tùy chọn. Nếu có, Admin phải chọn người đang có quyền Technician khi lưu; người đó bị khóa sau này không chặn worker sinh việc.
- Active Admin nhận thông báo chờ phân công; Owner nhận thông báo bảo trì đến hạn. Technician gợi ý không nhận thông báo giao việc.
- Sửa lịch sử sinh tự động từ `ASSIGNED` thành `MAINTENANCE_GENERATED`. Admin trong history là người cập nhật policy, không phải người vừa giao việc. Không sửa ngược lịch sử cũ.
- Bỏ khóa user Technician gợi ý trong worker vì bước sinh việc không sử dụng người đó.
- Tái sử dụng recurrence, transaction, unique occurrence, chuỗi replacement và audit before/after policy đã có.
- Không có thiết bị đủ điều kiện thì giữ ngày quá hạn; các lần quét sau kiểm tra lại. Không sinh việc cho thiết bị đã trả, hợp đồng ENDED hoặc farm/Owner mất quyền.

## File review

Đường dẫn tính từ `B:/KY9/GFA26SE110-backend/`:

- `src/FarmMonitoring.Domain/Entities/ServiceJob.cs`: action lịch sử mới; lưu string trong cột hiện có, không cần migration.
- `src/FarmMonitoring.Infrastructure/Persistence/Repositories/MaintenanceDueRepository.cs`: lịch sử và các user cần khóa.
- `tests/FarmMonitoring.IntegrationTests/MaintenanceDueTests.cs`: sửa kỳ vọng tự phân công cũ; kiểm tra worker đồng thời, rollback, notification, Technician inactive/null, disable, hợp đồng/farm/Owner và replacement successor.
- `tests/FarmMonitoring.IntegrationTests/MaintenanceScheduleApiTests.cs`: tạo/sửa/disable với Technician null; audit policy trước/sau, giữ kiểm tra quyền và revision hiện có.
- `tests/FarmMonitoring.UnitTests/MaintenanceScheduleTests.cs`: validator chấp nhận gợi ý null.
- `API.md`, `BUSINESS_RULES.md`: cập nhật hành vi maintenance.

## Kiểm chứng

- Release build: **pass, 0 warning/error**.
- **4 integration test PostgreSQL pass** (1 chuỗi worker/recurrence/replacement/concurrency và 3 API test).
- **8 unit test pass**, gồm validator/recurrence, cấu hình worker, disable và tiếp tục sau lỗi.
- `git diff --check`: pass.
- Test dùng cluster PostgreSQL tạm riêng và đã dừng sau khi chạy; không áp dụng migration vào database vận hành.
- TRX: integration `bao09_BILLY_2026-11-17_14_07_28_net10.0.trx`, unit `bao09_BILLY_2026-11-17_14_07_15_net10.0.trx` trong thư mục `TestResults` tương ứng.

```powershell
.\scripts\Test-Postgres.ps1 -PostgresBin 'C:\Program Files\PostgreSQL\18\bin' -Configuration Release -NoRestore -Filter 'FullyQualifiedName~MaintenanceDueTests|FullyQualifiedName~MaintenanceScheduleApiTests|FullyQualifiedName~MaintenanceScheduleTests|FullyQualifiedName~MaintenanceWorkerTests' -LogName mf03-008-maintenance.log
```

Log: `BE/.local/mf03-008-maintenance.log`. Lượt đầu có hai assertion mới không đúng: độ chính xác timestamp PostgreSQL và bộ lọc occurrence dùng cho kiểm tra GATEWAY. Đã sửa theo dữ liệu thực tế; không bỏ gate nghiệp vụ.

## Giới hạn

- UI maintenance/Admin thuộc MF03-022; bước này chưa thay đổi FE hoặc chạy browser E2E.
- Không đánh dấu toàn bộ workflow/suite hoàn thành. Các lỗi replacement và operational workflow ngoài phạm vi tiếp tục được theo dõi trong baseline.
- Giữ recurrence hiện tại: gộp các kỳ bỏ lỡ vào một lần sinh việc tại thời điểm xử lý, rồi tiến đến mốc tương lai theo nhịp gốc.
- Dừng để review sau MF03-008. Bước tiếp theo khi được yêu cầu: MF03-009 — availability theo lịch công tác và blacklist.
