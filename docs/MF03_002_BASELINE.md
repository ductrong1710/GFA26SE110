# MF03-002 — PostgreSQL baseline và fixture

Ngày kiểm chứng: **17/11/2026**, Asia/Saigon. Phạm vi: **chỉ Phase 0 / MF03-002**.

## Kết quả review

Đã hoàn thành thiết lập môi trường và đo baseline tại commit audit. **Chưa xác nhận code MF-03 đang sửa chạy được**. Không chuyển sang triển khai task khác trong lượt này.

| Source được chạy | Integration | Unit theo filter | Kết luận |
|---|---:|---:|---|
| BE `670889e4716963b1f1295b680a3a55e2d1a75480` + fixture/test mới | 11 pass / 0 fail | 15 pass / 0 fail | Baseline cũ chạy được với PostgreSQL thật |
| BE working tree đang triển khai MF-03 | 0 pass / 10 fail | 11 pass / 0 fail | API không khởi động do route mới; chưa kiểm chứng migration/nghiệp vụ hiện tại |

11 integration test baseline gồm 10 test trong lượt chính và 1 `DeviceIncidentTests` trong lượt bổ sung. Unit gồm 11 test lượt chính và 4 test incident bổ sung. Không cộng lặp test giữa hai lượt. Không phải toàn bộ test suite.

Các nhóm đã chạy: `OperationalWorkflowTests`, `ServiceReplacementTests`, `MaintenanceDueTests`, `MaintenanceScheduleApiTests`, `ServiceJobMigrationTests`, `DeviceIncidentTests`, `Mf03BaselineTests`.

Test migration lịch sử đã pass trên baseline cũ, gồm upgrade/backfill và downgrade guard. Điều này **không chứng minh migration MF-03 mới an toàn**. Test fixture xác nhận database đã áp dụng hết migration của bản baseline.

## File thay đổi trong task này

Đường dẫn dưới đây tính từ `B:/KY9/GFA26SE110-backend/`:

- `scripts/Test-Postgres.ps1`: hỗ trợ Windows PowerShell 5.1 khi tạo random password; kiểm tra Windows để giới hạn ACL; kiểm tra cluster bằng `pg_ctl status` vì `Start-Process.ExitCode` có thể rỗng; thu đủ stderr/test result rồi đánh giá exit code thay vì dừng ngay ở test fail đầu tiên.
- `tests/FarmMonitoring.IntegrationTests/Mf03Fixture.cs`: tái sử dụng `ApiFactory`, `AssignFarmAsync`, `SeedRentalAsync`. Mỗi scenario có suffix riêng, Admin, Owner A/B, Technician A/B, hai farm tách quyền, rental đang hoạt động, UAV/gateway và job installation riêng với lịch hẹn hai giờ. Không đổi job installation đã hoàn thành của rental thành job chưa làm.
- `tests/FarmMonitoring.IntegrationTests/Mf03BaselineTests.cs`: kiểm tra migration baseline hoàn tất, membership đúng farm và không chéo, rental/device chưa trả, Technician role và lịch MF-02 của fixture.

Không sửa assertion nghiệp vụ cũ để làm test pass. Không sửa controller/service/entity/migration hoặc FE trong task này.

## Môi trường và cách chạy lại

- PostgreSQL **18.6**, .NET **10.0.12**, Release configuration.
- Script tạo cluster riêng dưới `.local/postgres-<random>`, cổng loopback ngẫu nhiên và mật khẩu ngẫu nhiên.
- `ApiFactory` tạo database `farm_auth_tests_<random>`; chỉ database test do factory tạo mới bị xóa khi dispose.
- Script tự đặt/khôi phục `TEST_POSTGRES_CONNECTION`, tắt cluster trong `finally`, xóa file mật khẩu tạm. Không in chuỗi kết nối hoặc mật khẩu.
- Không dùng database vận hành; không áp migration MF-03 vào database vận hành.
- Bản đối chứng nằm tại `.local/mf03-baseline-670889e4` (detached worktree). Chỉ thêm hai file fixture/test và bản script tương thích PowerShell từ task này; application source vẫn đúng commit audit.

Chạy tại root BE hoặc root worktree đối chứng:

```powershell
.\scripts\Test-Postgres.ps1 `
  -PostgresBin 'C:\Program Files\PostgreSQL\18\bin' `
  -Configuration Release `
  -Filter 'FullyQualifiedName~OperationalWorkflowTests|FullyQualifiedName~ServiceReplacementTests|FullyQualifiedName~MaintenanceDueTests|FullyQualifiedName~MaintenanceScheduleApiTests|FullyQualifiedName~ServiceJobMigrationTests|FullyQualifiedName~Mf03BaselineTests' `
  -LogName mf03-baseline.log

.\scripts\Test-Postgres.ps1 `
  -PostgresBin 'C:\Program Files\PostgreSQL\18\bin' `
  -Configuration Release -NoRestore `
  -Filter 'FullyQualifiedName~DeviceIncidentTests' `
  -LogName mf03-incidents.log
```

Log được giữ local (không commit):

- Baseline: `BE/.local/mf03-baseline-670889e4/.local/mf03-baseline.log` và `mf03-incidents.log`.
- Working tree: `BE/.local/mf03-baseline.log`.
- TRX: thư mục `tests/FarmMonitoring.IntegrationTests/TestResults/` và `tests/FarmMonitoring.UnitTests/TestResults/` của mỗi bản chạy.

Log có lỗi SQL chủ động do test rollback/downgrade guard gây ra; kết luận dựa trên assertion và TRX, không dựa vào việc log có chữ `fail`.

## Blocker được phát hiện, chưa sửa

**MF03-002-B01 — API working tree không khởi động**

- File: `BE/src/FarmMonitoring.Api/Controllers/OperationsController.cs`.
- Route: `api/service-jobs/{jobId:int}/supply-requests/{requestId:int}/{action:regex(^(review|receive|return)$)}`.
- ASP.NET Core báo `Failed to update the route pattern ... with required route values`: `action` là tên tham số dành riêng trong MVC.
- Cả 10 integration test working tree fail trong khởi tạo `ApiFactory`, trước khi chạy assertion nghiệp vụ. Không kết luận có 10 lỗi nghiệp vụ khác nhau.
- Đây là thay đổi đang dở từ lượt triển khai trước; baseline audit không có lỗi này.
- Cần task sửa nhỏ riêng trước khi tiếp tục kiểm chứng schema/API hiện tại: đổi tên route parameter và binding tương ứng, chạy lại startup/integration. Chưa thực hiện trong task baseline.

## Acceptance và giới hạn

- [x] Có PostgreSQL test độc lập và cleanup đã chạy ở cả đường test pass/fail.
- [x] Baseline audit chạy migration và các nhóm test được chọn thành công.
- [x] Fixture dùng lại được, có hai Owner và hai Technician, rental/device và lịch MF-02.
- [x] Ghi riêng lỗi working tree so với baseline cũ.
- [ ] Fixture/migration trên working tree mới pass — đang bị B01 chặn.
- [ ] Concurrency MF-03 mới, toàn bộ integration suite, browser E2E — ngoài phạm vi task này.

**Điểm dừng:** chờ review của người phụ trách; không tự tiếp tục Phase 1 hoặc sửa B01.

## Follow-up B01 — đã sửa sau khi được phép tiếp tục (17/11/2026)

Phần trên giữ nguyên kết quả baseline trước sửa. Bước tiếp theo chỉ sửa lỗi route B01:

- `BE/src/FarmMonitoring.Api/Controllers/OperationsController.cs`: đổi tên tham số nội bộ `action` thành `operation`, dùng `[FromRoute]` và truyền đúng giá trị vào service. Ba URL `/review`, `/receive`, `/return` giữ nguyên.
- `BE/tests/FarmMonitoring.IntegrationTests/Mf03SupplyRouteTests.cs`: thêm 4 case; ba thao tác hợp lệ khớp route và yêu cầu đăng nhập (401), thao tác ngoài danh sách trả 404.
- `BE/API.md`: ghi thay đổi binding; không thay đổi DTO hoặc nghiệp vụ.

**Kết quả sau sửa:** Release build pass, 0 warning/error; **15 unit pass; 15 integration gồm 10 pass, 5 fail**. Bốn test route và test fixture đều pass. API khởi động và migration database test sạch chạy được. Test migration lịch sử hiện có cũng pass; chưa thay thế bộ kiểm chứng upgrade MF-03 với dữ liệu đang vận hành.

Năm case còn fail, chưa sửa trong bước B01:

| Test | Quan sát | Task liên quan để xử lý sau |
|---|---|---|
| `ServiceReplacementTests.Plans_enforce_device_kind_farm_reservation_and_release_rejected_targets` — 2 case | Nhận 400 thay vì 422 ở bước gửi plan; payload test cũ chưa có handling type mới. Cần rà cả contract và validation, không chỉ đổi expected status. | 012, 014, 016 |
| `OperationalWorkflowTests.Paper_service_plan_keeps_assignment_until_final_admin_approval_and_freezes_prices` | Validation failed ở bước tạo plan. Test còn dựa trên quy trình thay thiết bị khi Admin đóng job. | 012–018 |
| `MaintenanceDueTests.Concurrent_due_processing_creates_one_job_and_notifications_per_device_and_advances_anchor` | Test cũ yêu cầu Technician được tự gán, thực tế TechnicianId null. Cần kiểm chứng đầy đủ UNASSIGNED/notification/concurrency theo yêu cầu mới. | 008 |
| `DeviceIncidentTests.Incident_evidence_notifications_mission_scope_and_return_history_are_preserved` | Gọi start ngay sau assign nhận 409; chưa có bước Technician accept trong test cũ. | 010 |

Không hạ gate nghiệp vụ hoặc thay assertion cũ chỉ để xanh test. Những quan sát trên chưa chứng minh toàn bộ hành vi mới đúng.

Lệnh chạy giống baseline, thêm `|FullyQualifiedName~Mf03SupplyRouteTests|FullyQualifiedName~DeviceIncidentTests` vào filter và dùng `-LogName mf03-route-fix.log`.

Bằng chứng local: `BE/.local/mf03-route-fix.log`; TRX integration `BE/tests/FarmMonitoring.IntegrationTests/TestResults/bao09_BILLY_2026-11-17_13_13_07_net10.0.trx`.

Cluster test đã tắt, file mật khẩu đã xóa. Không tác động database vận hành. **B01 đã xử lý; dừng chờ review, chưa triển khai MF03-003.**

## Follow-up nhận việc — 17/11/2026

Theo yêu cầu xử lý lỗi trước khi chuyển phase, lượt này chỉ xử lý kịch bản đang fail trong `DeviceIncidentTests`. Không thay đổi backend để bỏ qua điều kiện nhận việc.

File sửa: `BE/tests/FarmMonitoring.IntegrationTests/DeviceIncidentTests.cs`.

- Start ngay sau assign trả 409; test phải gọi endpoint accept của assignment hiện hành trước khi start.
- Sau accept, kiểm tra status ACCEPTED, revision tăng đúng một; accept lặp trả 409.
- Sau reassign và reopen cũng phải accept lại. History có thêm sự kiện ACCEPTED; các expected revision được cập nhật tương ứng.
- Giữ các kiểm tra scope Owner/Technician, ảnh bằng chứng, quyền sau reassign, report submit đồng thời, stale revision, Owner confirm, Admin từ chối đóng khi test thiết bị không đạt, close/reopen và notification.
- Với execution chưa nghiệm thu, reassign bị chặn. Technician hiện tại lập phương án sửa chữa mới, Admin duyệt, thực hiện rồi nộp báo cáo mới; không dùng lại phương án cũ cho công việc phát sinh.
- Khi request bất ngờ fail, helper test in response envelope để dễ tìm nguyên nhân thay vì chỉ báo HTTP status.

Kiểm chứng PostgreSQL riêng:

```powershell
.\scripts\Test-Postgres.ps1 -PostgresBin 'C:\Program Files\PostgreSQL\18\bin' `
  -Configuration Release -NoRestore `
  -Filter 'FullyQualifiedName~DeviceIncidentTests|FullyQualifiedName~Mf03SupplyRouteTests' `
  -LogName mf03-accept-start.log
```

**Kết quả:** build pass (0 warning/error), **5 integration pass / 0 fail**, **4 unit pass / 0 fail** trong filter. Kịch bản incident trước đây fail nay chạy hết, gồm vòng rework và reopen. Log: `BE/.local/mf03-accept-start.log`; TRX integration: `bao09_BILLY_2026-11-17_13_17_58_net10.0.trx`.

**Còn 4 case fail từ lượt tổng thể trước**, chưa chạy lại hoặc xử lý trong lượt này: 1 maintenance worker, 2 replacement, 1 operational service plan. Chưa tuyên bố toàn bộ không còn lỗi; chưa chuyển phase. Chưa kiểm chứng toàn bộ reject/blacklist/race của MF03-010.

Điểm dừng review: xử lý xong nhóm nhận việc trong test incident; nhóm đề xuất tiếp theo là maintenance worker tạo UNASSIGNED.
