# MF03-003 — Phase 1: job, lịch và assignment

Ngày: 17/11/2026. Trạng thái: **hoàn thành phạm vi schema của task; chờ review**.

## Kết quả

- Xác minh schema hiện có hỗ trợ UNASSIGNED và ACCEPTED, Technician/arrival/end nullable khi chờ phân công, departure/return tùy chọn; Technician gợi ý của maintenance có thể để trống.
- Assignment có sequence, Technician, actor phân công, thời điểm phân công/quyết định, lý do và snapshot lịch. Giữ unique `(job_id, sequence)` và unique một assignment hiện hành.
- Bổ sung constraint số thứ tự dương, lịch đi–đến–xong–về đúng thứ tự, status quyết định hợp lệ. Không giới hạn lịch công tác trong 24 giờ.
- Assignment REJECTED không được là hiện hành; ACCEPTED/REJECTED phải có thời điểm quyết định hợp lệ, từ chối phải có lý do.
- Bổ sung filtered index `(job_id, technician_id)` với `decision = 'REJECTED'` phục vụ tra blacklist theo job.

## File review

Tính từ `B:/KY9/GFA26SE110-backend/`:

- `src/FarmMonitoring.Domain/Entities/ServiceJob.cs`, `ServiceJobAssignment.cs`, `MaintenanceSchedule.cs`: phần entity đã có từ lượt trước, được kiểm chứng trong task này.
- `src/FarmMonitoring.Infrastructure/Persistence/Configurations/ServiceJobAssignmentConfiguration.cs`: constraint/index mới.
- `src/FarmMonitoring.Infrastructure/Persistence/Migrations/20261117062111_Mf03AssignmentConstraints.cs`, `.Designer.cs` và `AppDbContextModelSnapshot.cs`: migration tăng dần; không sửa migration cũ.
- `tests/FarmMonitoring.IntegrationTests/Mf03AssignmentSchemaTests.cs`: 9 case schema trên PostgreSQL thật.
- `DATABASE.md`, `BUSINESS_RULES.md`: mô tả ràng buộc và giới hạn rollout.

## Kiểm chứng

- BE Release build: pass, 0 warning/error.
- FE `npm run build`: pass; còn cảnh báo bundle lớn của Vite, không chặn build.
- PostgreSQL integration: **16 pass, 0 fail** trong filter dưới đây (9 schema mới và 7 regression/fixture).
- Unit trong filter: **4 pass, 0 fail**.
- `git diff --check`: pass.
- API khởi động trong integration host và các request kiểm thử chạy được. Chưa chạy browser E2E; không coi build pass là toàn bộ hệ thống đã hoàn tất.

```powershell
.\scripts\Test-Postgres.ps1 -PostgresBin 'C:\Program Files\PostgreSQL\18\bin' `
  -Configuration Release -NoRestore `
  -Filter 'FullyQualifiedName~Mf03AssignmentSchemaTests|FullyQualifiedName~Mf03BaselineTests|FullyQualifiedName~Mf03SupplyRouteTests|FullyQualifiedName~DeviceIncidentTests|FullyQualifiedName~ServiceJobMigrationTests' `
  -LogName mf03-003-schema.log
```

Log: `BE/.local/mf03-003-schema.log`. TRX integration: `BE/tests/FarmMonitoring.IntegrationTests/TestResults/bao09_BILLY_2026-11-17_13_22_41_net10.0.trx`.

Test xác nhận job và maintenance không có Technician lưu/đọc lại được; rejection snapshot không đổi khi có assignment mới; duplicate current/sequence bị chặn; lịch nhiều ngày hợp lệ; các trường hợp sai lịch, thiếu lý do/thời điểm quyết định bị constraint từ chối.

## Giới hạn và điểm dừng

- Chỉ áp migration vào database test riêng; cluster đã tắt và file mật khẩu tạm đã xóa. Database đang dùng chưa thay đổi.
- Job lịch sử chưa được backfill assignment giả. Kiểm chứng upgrade dữ liệu cũ, preflight và compatibility thuộc **MF03-006**; test migration cũ đã pass không thay thế nhiệm vụ đó.
- DB giữ snapshot và quyết định; quyền cập nhật, blacklist vĩnh viễn, lock/concurrency của mọi API cần kiểm chứng tiếp ở MF03-009/010/030.
- Bốn case fail nghiệp vụ từ lượt trước được giữ trong báo cáo baseline, không sửa trong task này theo yêu cầu tiếp tục phase của người phụ trách.
- **Dừng sau MF03-003**. Task tiếp theo khi được yêu cầu: **MF03-004 — schema plan/version, báo giá và cấp nhận vật tư**.
