# Phase 0 · Chốt source và kiểm thử nền

[Kế hoạch tổng và thứ tự triển khai](../MF03_IMPLEMENTATION_PLAN.md)

**Đầu ra.** Ghi được hành vi gốc và kết quả kiểm thử để mọi thay đổi từ Phase 1 có điểm so sánh.

**Điều kiện bắt đầu.** Nhánh FE xuất phát từ `3f29b01b`, nhánh BE từ `5473f66d`. Dùng worktree của từng nhánh mới.

## Điểm vào trong mã nguồn

- FE `src/config/appRoutes.js`, `src/App.jsx`, `tests/device-incidents.test.jsx`, `tests/service-jobs.test.jsx`, `tests/service-plan.test.jsx`, `tests/service-reports.test.jsx`.
- BE `docs/business/MF03_MAINTENANCE_REPLACEMENT_DESIGN.md`, `docs/business/BUSINESS_RULES.md`, UC-028 trong `docs/business/MF01_BUSINESS_WORKFLOWS.md`, `docs/api/API.md` và `docs/devices/HANDOVER_MF02_BACKEND_DELTA.md`.
- BE `scripts/Test-Postgres.ps1`, `tests/FarmMonitoring.IntegrationTests/Maintenance/` và `tests/FarmMonitoring.UnitTests/Maintenance/`.

## Task theo thứ tự thực hiện

<a id="mf03-00"></a>

### MF03-00 · Chốt baseline và quy tắc nguồn

| Loại | Ưu tiên | Trạng thái | Phụ thuộc | Ước lượng |
|---|---|---|---|---|
| Integration | P0 | Done | — | 2–3 giờ |

**Vị trí và dữ liệu.** Đối chiếu controller, validator, repository, component và test cho Flow A–J. Dùng phiên bản BE thực tế đọc trong worktree.

**Các bước**

1. Kiểm tra commit bằng `git worktree list`.
2. Đọc từng lệnh ghi và điều kiện chuyển trạng thái, lần ngược tới form và test tương ứng.
3. Ghi những điểm khác bảng cũ vào mục A của kế hoạch tổng và các quyết định chờ.

**Nghiệm thu.** Phân biệt được hai loại lịch bảo trì, hai nguồn assignment, `/start` của Service Job, thẩm quyền Owner/Admin và thời điểm chốt thay legacy.

**Kiểm thử hoặc bằng chứng.** Audit tĩnh hoàn tất ở hai commit trên. Đây là bằng chứng đọc code.

<a id="mf03-01"></a>

### MF03-01 · Chạy test nền và phân loại lỗi

| Loại | Ưu tiên | Trạng thái | Phụ thuộc | Ước lượng |
|---|---|---|---|---|
| Test | P0 | Done | 00 | 1–3 giờ |

**Vị trí và dữ liệu.** Dùng bốn file Vitest ở trên cùng các nhóm BE `DeviceIncidentTests`, `MaintenanceDueTests`, `OperationalWorkflowTests`.

**Các bước**

1. Tại FE chạy `node node_modules/vitest/vitest.mjs run tests/device-incidents.test.jsx tests/service-jobs.test.jsx tests/service-plan.test.jsx tests/service-reports.test.jsx`.
2. Tại gốc worktree Backend, chạy harness trên một cluster mới cho lượt test. Bộ lọc dưới đây áp dụng cho cả project unit và integration.

   ```powershell
   $mf03Filter = 'FullyQualifiedName~DeviceIncidentTests|FullyQualifiedName~MaintenanceDueTests|FullyQualifiedName~OperationalWorkflowTests'
   ./scripts/Test-Postgres.ps1 -Configuration Release -Filter $mf03Filter -LogName mf03-baseline.log
   ```

3. Ghi riêng SHA, môi trường, kết quả từng nhóm, lỗi khởi động harness và lỗi assertion. Fixture `ApiFactory` tắt SMTP/worker email và thay `IEmailSender` bằng `TestMailbox`; ca bảo trì kiểm thư qua mailbox này.

**Nghiệm thu.** Có số liệu nền riêng cho FE fixture, BE unit và PostgreSQL; có thể tái hiện từng thất bại.

**Kết quả ngày 08/12/2026.** FE chạy tại `4a55619a`; thay đổi từ mốc `3f29b01b` đến commit này chỉ gồm tài liệu kế hoạch. BE chạy mã ứng dụng tại `5473f66d` với bản sửa harness nêu dưới đây.

| Môi trường | Nhóm đã chạy | Đạt / tổng |
|---|---|---:|
| FE · Node 22.16.0, Vitest 5.0.4, jsdom, API fixture | Device incidents 9, service jobs 5, service plans 5, service reports 5 | 24/24 |
| BE · .NET SDK 10.0.401, Release, unit | `DeviceIncidentTests` 4, `OperationalWorkflowTests` 10 | 14/14 |
| BE · API test host, PostgreSQL 18.6 tạm, TestMailbox | `DeviceIncidentTests` 1, `MaintenanceDueTests` 1, `OperationalWorkflowTests` 3 | 5/5 |

**Lỗi harness đã sửa.** Trên Windows PowerShell 5.1, `Start-Process -PassThru` có chuyển hướng output trả `ExitCode` rỗng sau khi tiến trình kết thúc. Đã tái hiện bằng tiến trình trả mã 7. Sửa `scripts/Test-Postgres.ps1` trên worktree Backend để giữ handle trước `WaitForExit`; phép thử đọc lại đúng 7. Harness sau sửa đã kiểm tra trạng thái server, chạy xong với exit code 0 và dọn đúng thư mục cluster tạm của lượt chạy.

**Điểm cần theo dõi.** Cả hai báo cáo TRX ghi 0 ca thất bại và 0 ca bỏ qua. Trong lúc khởi tạo DB tạm, `ConsultationAssignmentWorker` và `InstallationTestDeadlineWorker` có ghi lỗi PostgreSQL `42P01` do bảng tương ứng chưa tồn tại. Lưu dấu hiệu này để đối chiếu các lượt sau. Thông báo `maintenance-test-failure` thuộc ca chủ động tạo lỗi của bộ kiểm thử bảo trì.

**Bằng chứng cục bộ.** Trong worktree BE, log của lượt chạy nằm tại `.local/mf03-baseline.log`, hai báo cáo `.trx` nằm dưới `tests/FarmMonitoring.UnitTests/TestResults/` và `tests/FarmMonitoring.IntegrationTests/TestResults/`. Phạm vi bước này là kiểm thử nền ở mức component, unit và API/database.

## Bàn giao

Bàn giao bảng đối chiếu và kết quả gốc. Bắt đầu bằng MF03-02 sau khi có kết quả nền phù hợp; mọi kiểm thử ghi dữ liệu qua trình duyệt phải dùng đúng API/database tạm.

