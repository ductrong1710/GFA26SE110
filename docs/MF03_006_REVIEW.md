# MF03-006 — migration, compatibility và preflight

Ngày: **17/11/2026**. Trạng thái: **hoàn thành triển khai và kiểm chứng trên database test; chờ review, chưa rollout**.

## Vấn đề đã xử lý

Migration MF-03 ban đầu được kiểm tra chủ yếu trên database sạch. Khi có dữ liệu cũ, các plan cùng job sẽ nhận cùng version mặc định trước khi tạo unique index; các trường mới chưa có dữ liệu phân loại; job ASSIGNED thiếu invitation để nhận việc. Downgrade sinh tự động có thể xóa lịch sử mới.

Giữ nguyên migration đã tạo, bổ sung chuỗi chuyển đổi:

1. **Preparation trước migration gốc:** kiểm tra blocker dưới khóa bảng, lưu nguyên bản các plan vào `mf03_legacy_plans`. Dữ liệu plan được tạm đưa khỏi bảng nghiệp vụ để migration gốc tạo index an toàn.
2. **Restore ngay sau migration gốc:** phục hồi đúng ID, giá, ghi chú, bằng chứng; đánh version theo thời điểm tạo/ID trong mỗi job; suy ra loại xử lý từ dữ liệu thiết bị/type đã lưu. Plan PROPOSED/APPROVED cũ chuyển SUPERSEDED để rà soát lại; trạng thái gốc vẫn nằm trong archive.
3. **Import assignment ở cuối chuỗi:** job ASSIGNED có invitation PENDING; job đang làm giữ trạng thái; CLOSED có attempt LEGACY không còn hiện hành. Gắn `IsLegacyImport`, không tạo giả thời điểm chấp nhận. Actor phân công lấy từ history thật; không biết thì null.
4. **Downgrade guard:** từ chối nếu có dữ liệu MF-03 hoặc archive có thể bị mất ý nghĩa. Database trống vẫn downgrade/upgrade được.

Report cũ giữ nội dung/bằng chứng và trạng thái phê duyệt. Không đoán PlanId cho report/replacement cũ; không tự tạo Owner consent, giấy bảo hành hay thời điểm execution.

## Blocker preflight

- Plan EXECUTED chưa hoàn tất theo quy trình cũ.
- Job REPORT_SUBMITTED/OWNER_CONFIRMED đang chờ nghiệm thu.
- Lịch service thiếu Technician, ngày đến/xong hoặc thứ tự thời gian sai.
- Plan có tổng âm hoặc nhiều thiết bị đích.
- Database đã chạy bản nháp MF-03 không có preparation: không tự sửa ngầm; cần đối soát trên bản backup.

Script chỉ đọc, dùng chung truy vấn với migration. Migration lặp lại kiểm tra dưới khóa nên kết quả preflight cũ không bỏ qua được điều kiện mới phát sinh.

## File review

Đường dẫn tính từ `B:/KY9/GFA26SE110-backend/`:

- `scripts/Test-Mf03Upgrade.ps1`: preflight chỉ đọc với database/user chỉ định; `-Rehearse` chạy test trên cluster tạm.
- `scripts/Test-Postgres.ps1`: truyền đường dẫn PostgreSQL cho test script và khôi phục biến môi trường khi kết thúc.
- `src/FarmMonitoring.Infrastructure/Persistence/Migrations/Mf03UpgradeSql.cs`: query blocker và downgrade guard.
- `20261116152538_Mf03UpgradePreparation.cs`, `20261116152540_Mf03RestoreLegacyPlans.cs` trong thư mục migrations: bước chuyển đổi dữ liệu, được đặt có chủ đích quanh migration gốc.
- `20261117064430_Mf03LegacyAssignmentImport.cs`, `.Designer.cs`, `AppDbContextModelSnapshot.cs`: import và nullable actor cho lịch sử không rõ người phân công.
- `src/FarmMonitoring.Domain/Entities/ServiceJobAssignment.cs` và configuration tương ứng.
- `tests/FarmMonitoring.IntegrationTests/Mf03MigrationTests.cs`: kiểm thử nâng cấp dữ liệu cũ, preflight PowerShell thật, dữ liệu bị chặn và downgrade.
- `DATABASE.md`, `BUSINESS_RULES.md`: quy tắc cutover/rollback.

## Kết quả kiểm chứng

- BE Release build **pass**, 0 warning/error.
- **6 integration migration test pass**: nhiều plan cùng job, archive/bằng chứng, job chờ nhận, job đóng/report cũ, ba trường hợp blocker, dữ liệu không đổi khi nâng cấp bị chặn, downgrade guard và database trống roundtrip. Bao gồm test migration cũ `ServiceJobMigrationTests`.
- **11 integration regression pass**, kiểm tra schema assignment, incident → nhận việc → rework/reopen, và retry đồng thời.
- **4 unit test pass** trong filter regression. Tổng hai lượt cuối: **17 integration riêng biệt pass**, không phải toàn bộ suite.
- EF `has-pending-model-changes`: không có model drift.
- `git diff --check`: pass.
- Hai lỗi ở lần chạy test đầu (cách gọi INSERT RETURNING và kiểu Task/ValueTask trong fixture) đã sửa; kết quả trên là các lượt cuối.

Log: `BE/.local/mf03-006-upgrade.log`, `BE/.local/mf03-006-regression.log`.
TRX integration: `bao09_BILLY_2026-11-17_13_49_30_net10.0.trx`, `bao09_BILLY_2026-11-17_13_51_37_net10.0.trx` trong `BE/tests/FarmMonitoring.IntegrationTests/TestResults/`.

## Chạy lại

```powershell
# Chỉ tạo và sử dụng cluster test tạm:
.\scripts\Test-Mf03Upgrade.ps1 -PostgresBin 'C:\Program Files\PostgreSQL\18\bin' -Rehearse

# Chỉ đọc database được chỉ định; dùng PGPASSFILE/PGPASSWORD cho thông tin đăng nhập:
.\scripts\Test-Mf03Upgrade.ps1 -PostgresBin 'C:\Program Files\PostgreSQL\18\bin' `
  -Database '<restored-database>' -Username '<database-user>' -Server 127.0.0.1 -Port 5432
```

## Checklist rollout — chưa thực hiện trên database vận hành

1. Backup và kiểm tra khả năng phục hồi; rehearsal trên bản sao dữ liệu thực tế.
2. Hoàn tất job/plan đang bị blocker bằng phiên bản ứng dụng cũ; không đổi status thủ công để né preflight.
3. Dừng API và worker ghi dữ liệu, chạy preflight lại.
4. Áp **toàn bộ chuỗi đến latest**, không dừng ở preparation/migration gốc. Nếu thất bại giữa archive và restore, giữ writer tắt, giữ archive và xử lý lỗi trước khi chạy tiếp hoặc khôi phục backup.
5. Kiểm tra ID, số lượng report/plan/history và các invitation import; khởi động phiên bản mới, kiểm tra đăng nhập/đọc job/nhận việc.
6. Giữ archive cùng backup. Sau khi phát sinh nghiệp vụ MF-03, rollback bằng backup đã kiểm chứng và phiên bản ứng dụng tương ứng; không xóa lịch sử để ép downgrade.

**Lưu ý:** đây là thay đổi cần một khoảng dừng ghi dữ liệu, không phải zero-downtime migration. Bảng archive dùng để bảo toàn lịch sử khi chuyển đổi, không phải kho/phân hệ nghiệp vụ mới.

## Giới hạn và điểm dừng

Chưa kiểm chứng dữ liệu hoặc schema database vận hành, chưa áp migration lên đó, chưa chạy browser E2E. Các cluster test đã tắt và file mật khẩu đã xóa. Những case nghiệp vụ cũ đã được cho phép để lại vẫn được ghi nhận riêng.

**Dừng sau MF03-006.** Khi được yêu cầu tiếp: **Phase 2 / MF03-007 — Incident chống retry và liên kết job**.
