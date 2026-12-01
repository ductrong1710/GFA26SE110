# MF03-011 — Dữ liệu lịch, tiến độ và history

Ngày: **17/11/2026**. Trạng thái: **hoàn thành phạm vi backend read model; chờ review**.

## Thay đổi

- List service job trả đủ `scheduledAt`, `scheduledEndAt`, `departureAt`, `returnAt`; job chưa có lịch trả null.
- Detail bổ sung `currentAssignment`, `latestPlan` (version/status/loại/tổng tiền), `rejectedTechnicianIds` cho Admin và `assignmentActions` theo actor.
- `assignmentActions` chỉ bao gồm ASSIGN, REOPEN, ACCEPT, REJECT, START; kiểm tra role, assignment, trạng thái và các gate liên quan. Không phải ma trận thao tác báo giá/vật tư/nghiệm thu; những phần đó thuộc phase sau. Write luôn kiểm tra lại.
- Thêm `GET /api/service-jobs/{id}/history` phân trang bằng PageQuery/envelope hiện có, ID giảm dần. Kiểm tra scope trước khi đọc history; không mở quyền vì người dùng từng được giao việc.
- History trả snapshot lịch đầy đủ; giữ null cho dữ liệu cũ chưa ghi, không suy diễn từ lịch hiện tại.
- Giữ mảng history/assignments cũ trong detail để tương thích FE. Calendar giữ `endAt`, departure/return và current status; bỏ biểu thức thừa khi đọc endAt.

## File review

Đường dẫn tính từ `B:/KY9/GFA26SE110-backend/`:

- `src/FarmMonitoring.Application/Features/TechnicalSupport/ServiceJobService.cs`: DTO và service history.
- `src/FarmMonitoring.Application/Interfaces/IServiceJobRepository.cs`.
- `src/FarmMonitoring.Api/Controllers/ServiceJobsController.cs`: endpoint history.
- `src/FarmMonitoring.Infrastructure/Persistence/Repositories/ServiceJobRepository.cs`: projection list/detail.
- `src/FarmMonitoring.Infrastructure/Persistence/Repositories/ServiceJobReadModels.cs` (mới): history phân trang và action hints.
- `src/FarmMonitoring.Infrastructure/Persistence/Repositories/OperationsRepository.cs`: calendar projection.
- `tests/FarmMonitoring.IntegrationTests/Mf03ReadModelTests.cs` (mới).
- `API.md`, `BUSINESS_RULES.md`.

History writers báo cáo/thay thiết bị đã ghi đủ snapshot trong source hiện tại nên không viết lại. Không cần migration.

## Kiểm chứng

- Release solution build: **pass, 0 warning/error**.
- **5 integration PostgreSQL pass**: 2 read-model tests mới và 3 assignment workflow regression.
- **5 unit test pass** trong ServiceJobTests.
- Test bao gồm nullable lịch, current assignment, plan summary, Admin blacklist, action hints của Owner/Technician/Admin, gate pending reschedule, lịch công tác trong calendar và cấm Technician đọc lịch người khác.
- History phân trang không trùng hai trang khi dữ liệu đứng yên; snapshot trước reassign giữ nguyên; Technician cũ/Owner khác farm/Owner mất membership bị 403; sai pagination 400, không có job 404.
- Lượt build đầu lỗi tên trường trong fixture (`RequestedById` thay vì `TechnicianId`); đã sửa, lượt cuối pass.
- `git diff --check`: pass.

```powershell
.\scripts\Test-Postgres.ps1 -PostgresBin 'C:\Program Files\PostgreSQL\18\bin' -Configuration Release -NoRestore -Filter 'FullyQualifiedName~Mf03ReadModelTests|FullyQualifiedName~Mf03AssignmentWorkflowTests|FullyQualifiedName~ServiceJobTests' -LogName mf03-011-readmodels.log
```

Log: `BE/.local/mf03-011-readmodels.log`. TRX integration: `bao09_BILLY_2026-11-17_14_23_19_net10.0.trx` trong `BE/tests/FarmMonitoring.IntegrationTests/TestResults/`.

## Giới hạn

- Chưa sửa FE hoặc chạy browser E2E; UI history/action dùng ở MF03-022/024/025.
- Mảng history cũ trong detail vẫn đầy đủ để giữ tương thích; endpoint mới mới là đường đọc phân trang. Offset pagination có thể dịch trang nếu có sự kiện mới giữa hai lần tải.
- `latestPlan` là version cao nhất, không đồng nghĩa đã được duyệt/thực hiện. Action hints không thay thế kiểm tra revision và quyền ở write.
- Không thay schema hoặc database vận hành; cluster PostgreSQL test đã dừng.
- Dừng tại MF03-011. Bước tiếp theo khi được yêu cầu: **MF03-012 — phương án có phiên bản và kết luận Admin**.
