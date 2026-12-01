# MF03-010 — Phân công, nhận/từ chối và bắt đầu

Ngày: **17/11/2026**. Trạng thái: **hoàn thành phạm vi backend; chờ review**.

## Thay đổi

- Tái sử dụng assignment attempt hiện có, bổ sung kiểm tra người phản hồi đúng lời mời. Lời mời cũ của chính Technician trả 409 sau reassign; người khác trả 403.
- Start yêu cầu cả job ACCEPTED và assignment hiện hành ACCEPTED của Technician đang được giao. Không chỉ dựa vào status job.
- Khóa actor, Technician cũ và mới theo ID tăng dần dưới shared workflow lock trước khi thay job.
- Reject lưu lịch sử/lý do, giải phóng lịch, trả UNASSIGNED; blacklist vẫn áp dụng khi đổi ngày hoặc reopen.
- Job tạo từ incident chưa phân công ghi `CREATED`; thông báo Owner nói đang chờ phân công thay vì lịch hẹn rỗng. MAINTENANCE_GENERATED của worker giữ nguyên.
- Chặn decision revision bằng Int32.MaxValue, tránh tăng revision vượt giới hạn.
- Retry cùng key của quyết định trả acknowledgement của chính caller, không ghi thêm history/notification; sau reject, Technician vẫn không đọc được job.

## File review

Tính từ `B:/KY9/GFA26SE110-backend/`:

- `src/FarmMonitoring.Domain/Entities/ServiceJob.cs`
- `src/FarmMonitoring.Application/Features/TechnicalSupport/ServiceJobService.cs`
- `src/FarmMonitoring.Infrastructure/Persistence/Repositories/ServiceJobRepository.cs`
- `src/FarmMonitoring.Infrastructure/Persistence/Repositories/ServiceJobResponses.cs`
- `tests/FarmMonitoring.IntegrationTests/Mf03AssignmentWorkflowTests.cs` (mới)
- `API.md`, `BUSINESS_RULES.md`

Không thêm migration: action history lưu string trong cột hiện có. Chưa sửa UI.

## Kiểm chứng

- Release build: **pass, 0 warning/error**.
- **7 integration PostgreSQL pass**: 3 assignment workflow mới, 3 availability regression, 1 incident workflow regression.
- **9 unit test pass** trong filter ServiceJobTests và DeviceIncidentTests.
- Request cạnh tranh chạy qua HTTP riêng với DbContext/connection riêng trên PostgreSQL test.
- Có kiểm tra accept/reject đồng thời, accept/reassign đồng thời, hai job tranh cùng slot; mỗi race đúng một winner và một 409.
- Kiểm tra reject/retry không nhân lịch sử/thông báo; lời mời cũ; start trước accept; khác Technician; mất role/inactive; blacklist khi reopen; regression incident/rework.
- `git diff --check`: pass.

```powershell
.\scripts\Test-Postgres.ps1 -PostgresBin 'C:\Program Files\PostgreSQL\18\bin' -Configuration Release -NoRestore -Filter 'FullyQualifiedName~Mf03AssignmentWorkflowTests|FullyQualifiedName~Mf03AvailabilityTests|FullyQualifiedName~DeviceIncidentTests|FullyQualifiedName~ServiceJobTests' -LogName mf03-010-assignment.log
```

Log: `BE/.local/mf03-010-assignment.log`. TRX integration: `bao09_BILLY_2026-11-17_14_18_40_net10.0.trx`; unit: `bao09_BILLY_2026-11-17_14_18_26_net10.0.trx` trong TestResults tương ứng.

## Giới hạn

- Test reopen blacklist dùng fixture CLOSED để cô lập quy tắc; không coi đó là bằng chứng đã kiểm chứng toàn bộ báo cáo/nghiệm thu MF03-018.
- Receipt quyết định chỉ trả `{jobId,accepted}`, không trả nội dung job sau khi Technician mất assignment. Current role vẫn được kiểm tra trước replay.
- Shared workflow lock hiện có tuần tự hóa write; chưa đánh giá tải hiệu năng lớn.
- Không chạy browser E2E hoặc áp dụng migration vào database vận hành. Cluster test đã dừng sau khi hoàn tất.
- Dừng tại MF03-010. Bước tiếp theo khi được yêu cầu: **MF03-011 — read model, lịch và lịch sử đầy đủ**.
