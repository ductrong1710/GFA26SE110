# Phase 3 · KTV thực hiện, Owner nghiệm thu và Admin đóng việc

[Kế hoạch tổng và thứ tự triển khai](../MF03_IMPLEMENTATION_PLAN.md)

**Đầu ra.** Hoàn thành MVP sửa chữa qua Service Job theo quy tắc ký giấy hiện có. Từ mã sự cố có thể tra người xử lý, giá đã chốt, các bản báo cáo và quyết định cuối.

**Điều kiện bắt đầu.** Có job được giao cùng hợp đồng và Owner đủ quyền. Chuẩn bị ca sửa tại chỗ điện tử, ca thay theo hợp đồng giấy và ca báo cáo bị trả.

## Điểm vào trong mã nguồn

- FE `src/pages/app/DashboardPage.jsx`, `src/pages/app/ServiceJobsPage.jsx`, `src/components/app/ServicePlan.jsx`, `ServiceReports.jsx`, `ServiceReportForm.jsx` và `MaintenanceHistory.jsx` cùng thư mục.
- BE `src/FarmMonitoring.Infrastructure/Repositories/Maintenance/OperationsRepository.cs`, `ServiceReportRepository.cs`, `ServiceReplacementRepository.cs` và `src/FarmMonitoring.Application/Features/Maintenance/Contracts/ServicePlanContracts.cs`.
- Chuỗi chính: `ASSIGNED → IN_PROGRESS → REPORT_SUBMITTED → OWNER_CONFIRMED → CLOSED`. Admin trả báo cáo theo trạng thái hợp lệ sang `REWORK`. Admin duyệt cuối có thể chốt thay legacy và giải quyết incident trong cùng transaction.

## Task theo thứ tự thực hiện

<a id="mf03-13"></a>

### MF03-13 · Mở đúng Service Job từ URL và dashboard KTV

| Loại | Ưu tiên | Trạng thái | Phụ thuộc | Ước lượng |
|---|---|---|---|---|
| FE | P0 | Done | 11 | 2–3 giờ |

**Vị trí và dữ liệu.** `DashboardPage.jsx`, `ServiceJobsPage.jsx`, `src/config/appRoutes.js`, `src/App.jsx`; API chi tiết job và POST `/api/service-jobs/{id}/start`.

**Các bước**

1. Thêm đường dẫn dịch vụ cho KTV bên cạnh đường dẫn công việc lắp đặt. Thêm `/app/service-jobs/:id` và hỗ trợ link `?jobId=` đã có trong lịch sử bảo trì.
2. Phân trang danh sách; chi tiết đọc theo ID trên URL. Breadcrumb quay về danh sách hoặc hồ sơ nguồn, giữ ngữ cảnh. Nút bắt đầu chỉ hiện cho KTV được giao khi `ASSIGNED`.

**Nghiệm thu.** Refresh và Back hiển thị đúng job; mở link bằng KTV khác bị Backend từ chối. Danh sách rỗng vẫn có trạng thái rõ.

**Kiểm thử hoặc bằng chứng.** Chạy `tests/service-jobs.test.jsx`, `tests/maintenance-history.test.jsx` và ca Edge từ dashboard, incident, lịch sử.

**Kết quả ngày 08/12/2026.** KTV mở **Công việc dịch vụ** từ dashboard, chuyển trang và mở đúng `/app/service-jobs/{id}`. Link cũ `?jobId=` chuyển đến URL mới. Tải lại giữ hồ sơ. Back hoặc breadcrumb trả về trang danh sách, sự cố hoặc lịch bảo trì ban đầu. Khi đi từ lịch bảo trì, URL lưu cả lịch đang chọn và trang lịch sử.

**Bằng chứng.** 14/14 ca Vitest đạt với API mô phỏng. Một ca Edge kiểm liên kết dashboard, trang 2, tải lại, Back, breadcrumb từ hai loại hồ sơ nguồn và phản hồi `403` mô phỏng. Giao diện KTV được kiểm ở 1440, 768 và 390 px. Build Frontend đạt. Kiểm thử toàn luồng với Backend thật dành cho đợt cuối. [Ca Edge điều hướng](../../../e2e/service-job-navigation.spec.js) · [Ca component công việc dịch vụ](../../../tests/service-jobs.test.jsx)

<a id="mf03-14"></a>

### MF03-14 · Làm rõ giá, bằng chứng và bản report đang quyết định

| Loại | Ưu tiên | Trạng thái | Phụ thuộc | Ước lượng |
|---|---|---|---|---|
| FE | P1 | Done | 13 | 2–4 giờ |

**Vị trí và dữ liệu.** `ServicePlan.jsx`, `ServiceReports.jsx`, `ServiceReportForm.jsx`; API plan và report hiện có.

**Các bước**

1. Hiện giá chụp tại lúc lập, số lượng, lý do tính phí/bảo hành và thành tiền. Dòng bảo hành hiển thị 0. KTV nộp bằng chứng thỏa thuận khi thực hiện và biên bản ký khi báo cáo.
2. Hiển thị revision, hai kết quả kiểm tra và quyết định từng bản. Owner xác nhận bản mới nhất; Admin thấy nguyên nhân chưa đủ điều kiện duyệt hoặc có thể trả theo quyền.
3. Giữ bản nháp của đúng job khi lưu lỗi/trả `409`. Yêu cầu đọc bản mới trước khi quyết định lại.

**Nghiệm thu.** Người dùng nhận biết được đang xem bản lịch sử hay bản chờ quyết định. Bảng giá thay đổi sau đó không làm đổi tiền trên plan.

**Kiểm thử hoặc bằng chứng.** Vitest `service-plan` và `service-reports`; Edge kiểm form có phí/không phí, thiếu chữ ký, fail phép kiểm, bản bị trả.

**Kết quả ngày 08/12/2026.** Khi lập, KTV thấy tổng dự kiến. Sau khi lưu, KTV và Admin tra đơn giá gốc, số lượng, lý do, thành tiền và tổng đã chốt. Owner và Admin mở từng bản báo cáo để xem chứng từ, kết quả kết nối, vận hành và quyết định. Khi gặp `409`, người dùng đọc lại dữ liệu trước khi gửi tiếp. Ghi chú quyết định thuộc đúng phiên bản. Nháp báo cáo và ảnh còn trong hồ sơ đang mở.

**Kiểm chứng.** 17/17 ca Vitest trong ba nhóm `service-plan`, `service-reports` và `service-jobs` đạt. Một ca Edge dùng API mô phỏng kiểm giá hiện hành khác giá đã lưu, dòng bảo hành, chứng từ bắt buộc, lý do khóa duyệt và bản lịch sử bị trả. Màn quyết định được kiểm ở 1440, 768 và 390 px. Luồng với Backend thật còn `UNVERIFIED`. [Ca Edge MF03-14](../../../e2e/service-report-review.spec.js)

<a id="mf03-15"></a>

### MF03-15 · Khóa quy tắc hiện hành từ plan đến đóng job

| Loại | Ưu tiên | Trạng thái | Phụ thuộc | Ước lượng |
|---|---|---|---|---|
| Test | P0 | Done | 13, 14 | 2–4 giờ |

**Vị trí và dữ liệu.** BE `tests/FarmMonitoring.IntegrationTests/Maintenance/OperationalWorkflowTests.cs`, `ServiceReplacementTests.cs`, `DeviceIncidentTests.cs`; FE `tests/service-replacement.test.jsx`.

**Các bước**

1. Kiểm KTV khác không gửi plan; Admin duyệt trước execute; chi phí snapshot và biên bản hợp lệ. Nộp báo cáo ghi `REPORT_SUBMITTED`.
2. Kiểm Owner sai hợp đồng, Admin duyệt sớm, fail kết nối hoặc vận hành, trả có lý do, nộp bản tiếp theo và duyệt lặp.
3. Với legacy, kiểm old/new assignment, lịch sử và mốc áp dụng sau duyệt cuối. Với điện tử, kiểm sửa tại chỗ thành công và lệnh thay bị từ chối.

**Nghiệm thu.** Duyệt hợp lệ chốt đúng một report, job `CLOSED`, incident `RESOLVED`. Khi bị trả có lịch sử nguyên vẹn và có thể nộp phiên bản mới.

**Kiểm thử hoặc bằng chứng.** Đối chiếu API với DB tạm trong cùng ca. Demo riêng ca chưa biết serial ở Phase 1 và ca đủ thiết bị đi trọn vòng sửa chữa.

**Kết quả ngày 08/12/2026.** 3/3 ca API với PostgreSQL tạm đạt. Hai ca sửa thiết bị điện tử chạy từ báo sự cố theo serial đến đóng việc. Mỗi ca có một phép kiểm chưa đạt, Admin trả bản 1 kèm lý do. Chủ hợp đồng xác nhận lại bản 2 sau sửa. DB lưu bản 1 bị trả, bản 2 được duyệt, một lần đóng việc và sự cố đã giải quyết. Ca hợp đồng giấy kiểm giá đã lưu và thời điểm trả thiết bị cũ, cấp thiết bị mới khi Admin duyệt cuối.

**Bằng chứng FE.** 6/6 ca Vitest đạt với API mô phỏng, gồm mở lần lượt hai bản để xem đúng cặp thiết bị cũ và mới của từng lần thay. Demo trên Edge cho sự cố chưa biết serial đã có ở MF03-08. Luồng sửa chữa của bước này được kiểm ở mức API và DB. [Lịch sử thay thiết bị](../../../tests/service-replacement.test.jsx) · [Demo báo theo Farm](phase-01-incident-intake.md#mf03-08)

## Bàn giao

MVP đạt khi Phase 3 và MF03-29 có bằng chứng trên browser và PostgreSQL tạm. Quyết định Owner trả về `REWORK` hoặc nghiệm thu không giấy nằm trong MF03-33.

