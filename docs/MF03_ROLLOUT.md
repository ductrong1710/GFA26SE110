# MF-03 — Rollout và rollback

Cập nhật 23/11/2026. Tài liệu thao tác; không có thao tác vận hành nào được thực hiện khi viết tài liệu.

## Điều kiện trước release

- [ ] Chốt revision/commit FE và BE của bản phát hành. Workspace hiện còn thay đổi chưa commit; không dùng trạng thái đang chỉnh sửa làm artifact release.
- [ ] Chốt phạm vi unknown-device: bổ sung Admin picker hoặc ghi rõ giới hạn được chủ sản phẩm chấp nhận. Nhánh này chưa hoàn tất qua UI.
- [ ] Có backup đầy đủ gồm evidence bytea/JSON, schema, dữ liệu và sequence; phục hồi thử vào DB riêng thành công.
- [ ] Chạy rehearsal với bản sao dữ liệu thực tế đã bảo vệ thông tin. Test fixture không thay thế kiểm tra dữ liệu thật.
- [ ] Test MF03-030/031 pass trên artifact release; UAT ba role được người phụ trách xác nhận.
- [ ] Có khoảng dừng ghi dữ liệu, người phụ trách rollback và phiên bản ứng dụng/backup tương ứng.

## Rehearsal tự động trên database test

Từ BE:

```powershell
.\scripts\Test-Mf03Upgrade.ps1 -PostgresBin 'C:\Program Files\PostgreSQL\18\bin' -Rehearse
```

Script dùng cluster tạm, kiểm tra nâng cấp từ `20261115100000_SiteVisitOffices`, bảo toàn plan/report/history, không giả lập consent hoặc accept và chặn downgrade mất dữ liệu. Browser demo sạch theo `MF03_DEMO.md`.

Hai loại bằng chứng này độc lập: migration tests trên dữ liệu legacy mô phỏng; browser trên fixture sạch. Chưa chứng minh toàn bộ browser workflow trên bản restore dữ liệu vận hành.

## Preflight trên bản restore

Đặt thông tin xác thực bằng PGPASSFILE/PGPASSWORD ở môi trường cục bộ, không đưa password vào lệnh/log/repository.

```powershell
.\scripts\Test-Mf03Upgrade.ps1 -PostgresBin 'C:\Program Files\PostgreSQL\18\bin' `
  -Database '<restored-database>' -Username '<database-user>' -Server 127.0.0.1 -Port 5432
```

Lệnh chỉ đọc và yêu cầu baseline chính xác `SiteVisitOffices`. Nếu database đã ở schema khác, dừng để đối chiếu migration history; không xóa history hoặc ép baseline.

Các blocker hiện có trong `Mf03UpgradeSql.Blockers`: EXECUTED_PLAN, AWAITING_ACCEPTANCE, INVALID_APPOINTMENT, INVALID_PLAN. Hoàn tất/sửa công việc theo ứng dụng cũ rồi chạy lại. Không đổi trạng thái bằng SQL để né blocker.

## Cutover dự kiến

1. Sao lưu, kiểm tra khả năng restore và ghi thời điểm snapshot.
2. Dừng API/worker ghi dữ liệu; chạy preflight lại ngay trước migration.
3. Áp toàn bộ migration tới latest bằng artifact BE được chốt. Không dừng giữa preparation/archive và restore. Lệnh dưới chỉ là mẫu cho kết nối được cấu hình tới đúng DB đích:

```powershell
dotnet ef database update --project src/FarmMonitoring.Infrastructure --startup-project src/FarmMonitoring.Api --configuration Release
```

4. Kiểm tra không còn pending migration; đối chiếu số lượng/ID plan, report, assignment, history và evidence với snapshot/archives. Job ASSIGNED cũ cần accept theo luồng mới, không được tạo ngược Owner consent.
5. Đưa BE và FE tương thích lên cùng đợt; kiểm tra API base URL/CORS và HTTPS. `.env.example` chỉ là mẫu; Vite đọc env được nạp khi dev/build, cần khởi động/build lại khi đổi cấu hình.
6. Smoke: login ba role, Owner chỉ thấy farm liên kết, Admin đọc hàng chờ, Technician nhận job, xem report/evidence, history và notification; kiểm tra lịch MF-02/MF-03.
7. Bật worker lại, kiểm tra một occurrence đến hạn chỉ sinh một UNASSIGNED job và notification đúng đối tượng.

## Nếu thất bại

Giữ writer tắt. Lưu log/trace ID và archive; không drop bảng lịch sử. Nếu migration dừng giữa archive và restore, xử lý nguyên nhân rồi tiếp tục cùng artifact hoặc phục hồi backup đã kiểm chứng. Downgrade có thể bị MF03_DOWNGRADE_BLOCKED khi đã có dữ liệu nghiệp vụ mới; không tắt guard.

Rollback dữ liệu cần phục hồi backup cùng phiên bản ứng dụng tương ứng. Nếu đã có ghi mới sau cutover, phải quyết định cách đối soát các ghi đó trước restore; không coi rollback binary là đủ.

## Tiêu chí ký nhận release

Database bảo toàn dữ liệu, BE đủ gate và quyền, FE đủ thao tác trong phạm vi được chấp nhận, test/UAT pass, có người chịu trách nhiệm vận hành và phục hồi. Các ô chưa đánh dấu là công việc vận hành chưa thực hiện, không được suy ra Done từ kết quả test local.
