# MF03-004 — Phase 1: schema phương án, báo giá và vật tư

Ngày: **17/11/2026**. Trạng thái: **hoàn thành phạm vi schema; chờ review**.

## Phần hoàn thành

- Rà lại entity đã có từ lượt triển khai trước: `ServicePlan`, `ServicePlanDecision`, `ServiceSupplyRequest/Line`, `ServiceReport`, `ServiceDeviceReplacement`.
- Giữ version theo job, handling type, nội dung chẩn đoán/đề xuất trong `Note`, snapshot báo giá/bảo hành/hợp đồng, actor/time quyết định Owner và thời điểm execution. Không tạo hệ thống báo giá song song.
- Dùng PlanId làm tham chiếu tới phiên bản cụ thể. Bổ sung FK ghép `(plan_id, job_id)` cho supply/report/replacement và `(supersedes_id, job_id)` cho plan kế tiếp: không thể gắn phương án của job khác.
- Bổ sung constraint version/revision dương, tổng tiền không âm, loại xử lý/status vật tư hợp lệ, tối đa một thiết bị đích, không tự supersede và cặp actor/time Owner approval đầy đủ.
- Dòng vật tư không âm về số thứ tự; giữ constraint `used <= received <= approved <= requested`, các lượng không âm và requested dương. Dòng số 0 dành cho thiết bị thay có serial; serial được xác định qua thiết bị đích trên plan.
- Giữ unique job/version, một đề xuất chưa thực hiện đang hoạt động, một supply request đang hoạt động, request/line và một replacement cho mỗi plan.
- Không thêm quản lý tồn kho tổng quát hoặc thanh toán.

## File review

Đường dẫn tính từ `B:/KY9/GFA26SE110-backend/`:

| File | Thay đổi trong lượt này |
|---|---|
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/ServicePlanConfiguration.cs` | Constraint, alternate key và FK supersedes cùng job |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/ServiceSupplyRequestConfiguration.cs` | Constraint revision/status, FK cùng job |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/ServiceSupplyLineConfiguration.cs` | Constraint số thứ tự dòng |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/ServiceReportConfiguration.cs` | FK plan cùng job |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/ServiceDeviceReplacementConfiguration.cs` | FK plan cùng job, giữ unique plan |
| `src/FarmMonitoring.Infrastructure/Persistence/Migrations/20261117062708_Mf03PlanSupplyConstraints.cs` và `.Designer.cs` | Migration mới, không sửa migration cũ |
| `src/FarmMonitoring.Infrastructure/Persistence/Migrations/AppDbContextModelSnapshot.cs` | Đồng bộ model |
| `tests/FarmMonitoring.IntegrationTests/Mf03PlanSupplySchemaTests.cs` | 16 case schema mới |
| `DATABASE.md`, `BUSINESS_RULES.md` | Quy tắc dữ liệu và giới hạn rollout |

## Kiểm chứng

**BE Release build pass**, 0 warning/error. **30 integration pass / 0 fail; 4 unit pass / 0 fail** trong nhóm chọn. API test host khởi động và kịch bản incident/rework/reopen trước đó vẫn pass.

16 test mới kiểm tra:

- Lưu phiên bản mới vẫn giữ nội dung quote và quyết định Owner của bản trước.
- Chặn duplicate version và hai proposal đang hoạt động.
- Chặn version, giá, loại xử lý và cặp actor/time không hợp lệ.
- Chặn tham chiếu sang job khác ở supply, report, supersedes và replacement.
- Chặn nhận/dùng vượt lượng được cấp, lượng âm hoặc requested bằng 0.
- Lưu/đọc lại dòng vật tư cùng thông tin duyệt/nhận; chặn duplicate request đang hoạt động và dòng trùng.
- Chặn hai replacement cùng plan, kể cả khi dùng hai cặp old/new assignment khác nhau.

Lượt đầu có một lỗi test so sánh chuỗi JSONB do PostgreSQL chuẩn hóa khoảng trắng; đã đổi sang so sánh nội dung JSON. Lượt cuối toàn bộ filter pass; không bỏ assertion nghiệp vụ để làm xanh test.

```powershell
.\scripts\Test-Postgres.ps1 -PostgresBin 'C:\Program Files\PostgreSQL\18\bin' `
  -Configuration Release -NoRestore `
  -Filter 'FullyQualifiedName~Mf03PlanSupplySchemaTests|FullyQualifiedName~Mf03AssignmentSchemaTests|FullyQualifiedName~Mf03SupplyRouteTests|FullyQualifiedName~DeviceIncidentTests' `
  -LogName mf03-004-schema.log
```

Log: `BE/.local/mf03-004-schema.log`. TRX integration: `BE/tests/FarmMonitoring.IntegrationTests/TestResults/bao09_BILLY_2026-11-17_13_29_54_net10.0.trx`.

## Giới hạn và điểm dừng

- Chỉ migration database test riêng; chưa áp lên database đang dùng. Cluster test đã tắt, file mật khẩu tạm đã xóa.
- Không thay đổi FE hoặc API trong task schema này. Chưa kiểm chứng browser E2E.
- FK/constraint không tự đóng băng snapshot hoặc kiểm tra quyền. Quy tắc Admin chốt giá, Owner consent, serial reservation và gate thực hiện thuộc 012–016; giữ actor/serial trên plan/request phải đi cùng kiểm tra ở các writer.
- Report/replacement cũ vẫn cho `PlanId = null`; không tạo giả lịch sử đồng ý. Preflight dữ liệu cũ và backfill thuộc **006**. Constraint mới sẽ từ chối dữ liệu cũ không hợp lệ nếu chưa được xử lý theo kế hoạch upgrade.
- Bốn case fail nghiệp vụ trước đó vẫn được ghi nhận riêng, không sửa trong lượt này theo chỉ đạo tiếp tục phase.
- **Dừng sau 004**, chưa làm 005. Khi được yêu cầu tiếp: schema đề nghị lịch lại, audit và request key.
