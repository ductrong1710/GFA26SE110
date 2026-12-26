# Phase 2 · Admin xác định thiết bị và giao việc

[Kế hoạch tổng và thứ tự triển khai](../MF03_IMPLEMENTATION_PLAN.md)

**Đầu ra.** Admin đi từ hồ sơ đã báo tới một Service Job đúng thiết bị và KTV rảnh. Khi thiếu ứng viên, hồ sơ tiếp tục ở OPEN với lý do rõ ràng.

**Điều kiện bắt đầu.** Đã có incident hợp lệ ở Phase 1. Ca hồi quy có hai Admin, hai KTV, lịch lắp đặt, lịch dịch vụ và chuyến đã đi chưa về.

## Điểm vào trong mã nguồn

- BE `src/FarmMonitoring.Infrastructure/Repositories/Maintenance/ServiceJobRepository.cs`, `ReportableRentalEquipment.cs`, `TechnicianCalendar.cs`, `OperationsRepository.cs`, `MaintenanceDueRepository.cs`.
- FE `src/components/app/ServiceJobAssignmentForm.jsx` đang dùng `/api/installation-jobs/technicians`. API `GET /api/operations/available-technicians` đã trả người rảnh, người bận và lý do.
- Worker kiểm lịch legacy để tạo job. Lịch Zone điện tử nhắc hạn qua occurrence. Thời điểm làm việc kiểm theo ngày Việt Nam.

## Task theo thứ tự thực hiện

<a id="mf03-09"></a>

### MF03-09 · Trả các assignment legacy hợp lệ của Farm

| Loại | Ưu tiên | Trạng thái | Phụ thuộc | Ước lượng |
|---|---|---|---|---|
| BE | P1 | Done | 04 | 2–3 giờ |

**Vị trí và dữ liệu.** `DeviceIncidentsController.cs`, `DeviceIncidentService.cs`, `IDeviceIncidentRepository.cs`, `DeviceIncidentRepository.cs`, điều kiện tại `ServiceJobRepository.AssignAsync`.

**Các bước**

1. Bổ sung `GET /api/device-incidents/{id}/eligible-assignments` cho Admin, trả ID assignment, mã thiết bị và tên, có phân trang.
2. Dùng cùng truy vấn điều kiện với lệnh tạo job cho incident chưa rõ thiết bị; loại assignment đã trả, hợp đồng đã kết thúc và tài sản có liên kết điện tử chồng lấn.

**Nghiệm thu.** Kết quả chỉ thuộc Farm sự cố; tạo job vẫn tái kiểm quyền và tình trạng thiết bị lúc ghi.

**Kiểm thử hoặc bằng chứng.** Integration test với hai Farm, assignment vừa bị trả, danh sách rỗng, Owner/KTV gọi trực tiếp.

**Kết quả ngày 08/12/2026 · `TESTED`.** Backend build Release thành công. Hai nhóm `DeviceIncidentTests` và `OperationalWorkflowTests` đạt 13/13 ca trên PostgreSQL tạm với TestMailbox. Bốn ca mới kiểm phạm vi nông trại và phân trang, quyền, trạng thái hồ sơ và giao việc khi thiết bị vừa được trả. MF03-10 phụ trách kiểm thử giao diện chọn thiết bị.

**Bàn giao API cho MF03-10.** Gọi `GET /api/device-incidents/{id}/eligible-assignments?page=1&pageSize=20` khi quản trị viên mở phần giao việc của sự cố chưa xác định thiết bị. Mỗi dòng trong `data` có `id`, `code`, `name`. Phân trang theo `pagination.totalItems` và `pagination.totalPages`. Dùng `id` làm `rentalDeviceAssignmentId` khi POST. Tổng bằng 0 cũng có thể do hồ sơ đã xác định thiết bị, có công việc hoặc đã đóng. Khi ghi gặp `422` do thiết bị vừa hết điều kiện, giữ ghi chú, tải lại danh mục và yêu cầu chọn lại.

<a id="mf03-10"></a>

### MF03-10 · Admin chọn thiết bị đã xác định

| Loại | Ưu tiên | Trạng thái | Phụ thuộc | Ước lượng |
|---|---|---|---|---|
| FE | P1 | Done | 09 | 1–3 giờ |

**Vị trí và dữ liệu.** `ServiceJobAssignmentForm.jsx`, chi tiết incident; POST `/api/device-incidents/{id}/jobs`.

**Các bước**

1. Chỉ tải danh mục khi sự cố chưa có thiết bị và Admin mở phần giao việc. Chuyển lựa chọn hợp lệ thành `rentalDeviceAssignmentId`.
2. Incident đã xác định thiết bị thì hiển thị thông tin backend. Danh mục thay đổi khi lưu thì giữ ghi chú, tải lại và yêu cầu chọn lại.

**Nghiệm thu.** Không có ứng viên hiển thị nguyên nhân; không tạo job rỗng hoặc gắn serial điện tử vào trường assignment legacy.

**Kiểm thử hoặc bằng chứng.** Vitest `device-incidents` và `service-jobs`, Edge kiểm ca Admin có/không có ứng viên.

**Kết quả ngày 08/12/2026 · `TESTED`.** Admin mở phần giao việc để tải tối đa 20 lượt cấp mỗi trang. Với sự cố chưa rõ thiết bị, form chỉ mở phần xếp lịch sau khi chọn ứng viên. Đổi trang hoặc bị từ chối do thiết bị vừa trả sẽ xóa lựa chọn và giữ thông tin phân công đã nhập. Với hồ sơ đã rõ thiết bị giấy hoặc serial điện tử, form dùng nguồn báo hiện có.

- **API fixture.** 33/33 ca Vitest ở hai nhóm trên đạt, gồm tải theo yêu cầu, đổi trang, khóa nút tạo và kiểm payload theo cả ba nguồn thiết bị. [Kiểm thử chi tiết sự cố](../../../tests/device-incidents.test.jsx) · [Kiểm thử công việc](../../../tests/service-jobs.test.jsx)
- **Backend thật.** Edge chạy trên PostgreSQL tạm ở 1440, 768 và 390 px. Ca nông trại dùng SMTP loopback kiểm danh mục rỗng. Ba ca hợp đồng giấy, hợp đồng điện tử và nhiệm vụ dùng TestMailbox. Với nhiệm vụ, lần lưu sau khi trả thiết bị nhận `422`, DB có 0 công việc cho sự cố. Chọn lại nhận `201`, DB có đúng một công việc trên lượt cấp đã chọn. Admin xem được lịch sử và quay lại hồ sơ nguồn. Độ trễ và lỗi tải `503` dùng phản hồi mô phỏng. [Ca danh mục rỗng](../../../e2e/farm-incident.spec.js) · [Ca chọn lại và kiểm dữ liệu](../../../e2e/incident-assignment.js)
- **Hồ sơ đã rõ thiết bị.** Owner và Admin mở lại hồ sơ từ URL. Với cả hợp đồng giấy và hợp đồng điện tử, Edge gửi lệnh giao việc không kèm `rentalDeviceAssignmentId`, nhận `201` và kiểm được thiết bị của công việc khớp hồ sơ nguồn. Lọc KTV theo khoảng hẹn và tranh lịch thuộc MF03-11/12. [Ca giao việc từ các nguồn báo](../../../e2e/incident-sources.spec.js)

<a id="mf03-11"></a>

### MF03-11 · Lọc KTV rảnh bằng thời gian thực sự sẽ lưu

| Loại | Ưu tiên | Trạng thái | Phụ thuộc | Ước lượng |
|---|---|---|---|---|
| FE | P0 | Done | 01 | 2–3 giờ |

**Vị trí và dữ liệu.** `ServiceJobAssignmentForm.jsx`, `OperationsController.Available`, `ServiceJobAssignmentRequest`.

**Các bước**

1. Để Admin nhập giờ hẹn tương lai và giờ cuối tùy chọn. Với thời lượng mặc định, dùng hai giờ như Backend. Kiểm giới hạn 24 giờ theo validator.
2. Gọi `available-technicians` bằng đúng khoảng trên; khi đổi lịch, truyền `excludeType=SERVICE` và `excludeId`. Hủy lựa chọn đã hết hợp lệ khi khoảng giờ thay đổi.
3. Khi lưu gặp `409`, giữ form và tải lại người rảnh. Backend tiếp tục kiểm xung đột dưới khóa.

**Nghiệm thu.** KTV có lịch lắp, lịch dịch vụ hoặc chuyến chưa về không thể được chọn cho khung xung đột. Form hiển thị giờ Việt Nam.

**Kiểm thử hoặc bằng chứng.** Vitest cho tải, rỗng, bận và đổi giờ nhanh; Edge cho hai Admin giành cùng lịch. Ba mốc đi/đến/về bắt buộc thuộc MF03-32.

**Kết quả bổ sung ngày 09/12/2026.** Hai phiên Admin trên Edge đã tranh cùng ca. Backend ghi đúng một việc, trả `409` cho bên còn lại. Form giữ giờ và ghi chú, tải lại người rảnh và cho giao lại vào ngày khác. Đã kiểm cả thời lượng mặc định và giờ kết thúc tự nhập. [Ca Edge](../../../e2e/service-availability.js) · [Ảnh và lượt chạy MF03-29](../../mf03/phase-06-acceptance.md#mf03-29)

<a id="mf03-12"></a>

### MF03-12 · Kiểm tranh lịch và hai nguồn bảo trì

| Loại | Ưu tiên | Trạng thái | Phụ thuộc | Ước lượng |
|---|---|---|---|---|
| Test | P0 | Done | 10, 11 | 2–4 giờ |

**Vị trí và dữ liệu.** `TechnicianCalendar`, `ServiceJobRepository`, `MaintenanceDueRepository`; BE `MaintenanceDueTests.cs`, `OperationalWorkflowTests.cs`.

**Các bước**

1. Dùng hai kết nối gửi cạnh tranh cùng incident và cùng KTV. Thử revision cũ, một ngày Việt Nam dù giờ hẹn không chồng nhau, chuyến chưa về HQ và tài khoản KTV khác.
2. Chạy worker hai lần với đồng hồ test. Kiểm job và occurrence trên lịch thiết bị legacy; trên lịch Zone điện tử kiểm occurrence và thông báo nhắc.

**Nghiệm thu.** Mỗi incident có tối đa một job; mỗi lịch có đúng hiệu ứng theo loại. Không sinh thêm bản ghi trên lần worker lặp.

**Kiểm thử hoặc bằng chứng.** Ghi trạng thái HTTP, số bản ghi, người nhận trong mailbox tạm. Kiểm regress lịch lắp/thu hồi theo ca tích hợp hiện có.

**Kết quả ngày 08/12/2026 · `TESTED` ở Backend.** Sáu ca tích hợp đạt trên PostgreSQL tạm với TestMailbox. Hai Admin gửi lệnh đồng thời cho cùng sự cố, hoặc cho hai sự cố khác nhau với cùng KTV lúc 01:00 và 15:00 trong một ngày Việt Nam. Mỗi ca nhận một `201`, một `409`, lưu một công việc và gửi một email phân công cho KTV, một email xếp lịch cho chủ hợp đồng. Đổi lịch bằng phiên bản cũ hoặc khi KTV chưa về HQ trả `409`. KTV khác bấm bắt đầu nhận `403`.

Với lịch thiết bị hợp đồng giấy, xử lý lại cùng kỳ vẫn chỉ có một công việc và một lượt bảo trì cho thiết bị. Với lịch Zone điện tử, cùng kỳ chỉ có một lượt nhắc, thông báo web cho Admin và chủ hợp đồng, không sinh công việc hay email. Hai ca hồi quy lịch lắp đặt và thu hồi cũng đạt. Kịch bản Edge hai Admin đã được xác minh ngày 09/12/2026 ở [MF03-29](../../mf03/phase-06-acceptance.md#mf03-29).

## Bàn giao

Bàn giao ca Admin giao thành công, ca hết thiết bị hợp lệ và ca tranh lịch. Phase 3 dùng job ASSIGNED và KTV đúng người để chạy xuyên suốt.

