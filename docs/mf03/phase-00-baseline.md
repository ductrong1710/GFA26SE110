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
| Test | P0 | Partial | 00 | 1–3 giờ |

**Vị trí và dữ liệu.** Dùng bốn file Vitest ở trên cùng các nhóm BE `DeviceIncidentTests`, `MaintenanceDueTests`, `OperationalWorkflowTests`.

**Các bước**

1. Tại FE chạy `node node_modules/vitest/vitest.mjs run tests/device-incidents.test.jsx tests/service-jobs.test.jsx tests/service-plan.test.jsx tests/service-reports.test.jsx`.
2. Tại BE chạy harness `./scripts/Test-Postgres.ps1 -Configuration Release -Filter 'FullyQualifiedName~DeviceIncidentTests
3. FullyQualifiedName~MaintenanceDueTests
4. FullyQualifiedName~OperationalWorkflowTests'` trên cluster mới của lượt đó.
5. Ghi riêng SHA, môi trường, kết quả từng nhóm, lỗi khởi động harness và lỗi assertion. Kiểm SMTP cách ly trước khi thực thi cả worker.

**Nghiệm thu.** Có số liệu nền riêng cho FE fixture, BE unit và PostgreSQL; có thể tái hiện từng thất bại.

**Kiểm thử hoặc bằng chứng.** FE fixture đã đạt 24/24 test trong 4 file. Lần chạy BE ngày 08/12/2026 dừng ở `Test-Postgres.ps1:180`: PostgreSQL ghi “ready to accept connections” nhưng runner báo khởi động thất bại và mã thoát rỗng. Cần kiểm tra cách lấy exit code, chạy lại harness cô lập và ghi kết quả BE.

## Bàn giao

Bàn giao bảng đối chiếu và kết quả gốc. Bắt đầu bằng MF03-02 sau khi có kết quả nền phù hợp; mọi kiểm thử ghi dữ liệu qua trình duyệt phải dùng đúng API/database tạm.

