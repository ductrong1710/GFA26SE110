# Phase 4 · KTV yêu cầu vật tư, Admin duyệt lượng và xuất serial

[Kế hoạch tổng và thứ tự triển khai](../MF03_IMPLEMENTATION_PLAN.md)

**Đầu ra.** Cho phép yêu cầu vật tư theo từng Service Job và truy vết từng lần duyệt, xuất, trả. Việc không phát sinh vật tư tiếp tục dùng được quy trình cũ.

**Điều kiện bắt đầu.** Có job `IN_PROGRESS` hoặc `REWORK`, Admin, KTV được giao và SKU có thể kiểm tồn. Đọc cơ chế giữ lượng và serial của MF01 trước khi ghi dữ liệu mới.

## Điểm vào trong mã nguồn

- BE `src/FarmMonitoring.Infrastructure/Repositories/Rentals/RentalStock.cs` tính khả dụng và khóa SKU. `src/FarmMonitoring.Infrastructure/Repositories/Installations/InstallationStockRepository.cs` chứa logic duyệt lượng/serial và xuất. `src/FarmMonitoring.Domain/Entities/Equipment/InventoryDevice.cs` chứa `StockMovement`.
- `InstallationStockReport` đòi `InstallationJob` và `RentalStockHold`. Dữ liệu dịch vụ tham chiếu Service Job thật. Dùng chung cách tính tồn, thứ tự khóa và sổ movement để cả hai nghiệp vụ quan sát cùng một số dư.
- FE đọc mẫu gồm `src/components/app/StockPreparation.jsx`, `src/pages/app/StockRequestsPage.jsx`, `src/pages/app/ServiceJobsPage.jsx`. Tái sử dụng form/lịch sử ở phần áp dụng được.

## Task theo thứ tự thực hiện

<a id="mf03-16"></a>

### MF03-16 · Lưu phiếu vật tư, quyết định và nguồn movement

| Loại | Ưu tiên | Trạng thái | Phụ thuộc | Ước lượng |
|---|---|---|---|---|
| DB | P1 | Done | 01 | 2–4 giờ |

**Vị trí và dữ liệu.** Entity mới `ServiceMaterialRequest` trong Domain/Maintenance, dòng SKU, quyết định theo version, dòng serial; EF config, migration và snapshot.

**Các bước**

1. Dùng FK tới job, loại thiết bị, serial kho và actor. Lượng phải dương, một SKU không lặp trong cùng phiên bản; ghi version và thời gian server.
2. Liên kết movement với nguồn dịch vụ bằng FK nullable. Bảo vệ một lần cấp hiệu lực và một movement cho cùng lần xuất/serial; giữ khả năng đọc movement cũ.

**Nghiệm thu.** Nâng lên DB đã có thiết bị `Issued` và chứng từ lắp đặt. Các phiếu legacy đọc được nguyên vẹn.

**Kiểm thử hoặc bằng chứng.** Migration test dữ liệu cũ; DB test sai FK, trùng dòng, trùng serial, số lượng bằng 0 và xóa bản ghi đang tham chiếu.

**Kết quả ngày 08/12/2026.** Migration `20261208093208_Mf03ServiceMaterials` bổ sung phiếu theo công việc, phiên bản, dòng SKU, hai bước quyết định và lần chọn serial. Movement dịch vụ tham chiếu đúng thiết bị và lần cấp. FE đã có thông tin để thiết kế luồng đọc phiếu khi API MF03-17 sẵn sàng.

**Kiểm chứng.** 2/2 ca `ServiceMaterialMigrationTests` đạt trên PostgreSQL tạm. Đã nâng cấp từ schema trước với thiết bị `Issued`, phiếu lắp đặt đã duyệt và movement cũ. Đã kiểm lượng 0, SKU trùng, sai khóa ngoại, hai lượt cấp dịch vụ cùng hiệu lực, ghi xuất trùng, giải phóng rồi cấp lại và xóa nguồn đang được tham chiếu. EF xác nhận model khớp migration.

<a id="mf03-17"></a>

### MF03-17 · Tạo, đọc và lưu lịch sử yêu cầu theo job

| Loại | Ưu tiên | Trạng thái | Phụ thuộc | Ước lượng |
|---|---|---|---|---|
| BE | P1 | Done | 16 | 2–4 giờ |

**Vị trí và dữ liệu.** Controller, service/validator, repository mới theo mẫu Maintenance. GET/POST `/api/service-jobs/{jobId}/material-requests`, GET `…/{id}`.

**Các bước**

1. KTV được giao gửi `requestId`, SKU, lượng và lý do. Kiểm trạng thái job, SKU hoạt động, quyền và trùng lặp khi ghi.
2. Admin hoặc KTV đủ quyền đọc đúng phiếu thuộc job. Lưu người gửi và phiên bản; giữ lịch sử nếu người phụ trách thay đổi.

**Nghiệm thu.** Một lần bấm lại không tạo hai phiếu. Không dùng được ID phiếu từ job khác. Hàng không có nguồn tồn tin cậy chuyển phần chờ MF03-35.

**Kiểm thử hoặc bằng chứng.** Test API với KTV được giao, KTV khác và Admin. Bao gồm SKU ngừng hoạt động, lý do trắng, gửi lại cùng khóa và payload khác.

**Kết quả 08/12/2026.** KTV gửi `{requestId,reason,lines:[{productId,quantity}]}` theo job. FE dùng ID loại thiết bị kho cho `productId` và giữ cùng khóa khi gửi lại. Khi tạo mới API trả `201`, gửi lại cùng nội dung trả `200`, đổi nội dung với khóa cũ trả `409`. Mở chi tiết bằng `id` dạng số của phiếu. Lịch sử trả từng phiên bản, ID người gửi, giờ gửi và các dòng SKU.

**Kiểm chứng.** 2/2 ca HTTP `ServiceMaterialRequestTests` đạt trên PostgreSQL tạm với TestMailbox. Hai lần gửi đồng thời chỉ ghi một phiếu. Đã kiểm dữ liệu sai, quyền Admin/KTV/Owner, ID phiếu khác job và quyền đọc sau đổi KTV. Phần giao diện KTV thuộc MF03-21.

<a id="mf03-18"></a>

### MF03-18 · Duyệt hoặc trả lượng và giữ tồn dùng chung

| Loại | Ưu tiên | Trạng thái | Phụ thuộc | Ước lượng |
|---|---|---|---|---|
| BE | P1 | Done | 17 | 2–4 giờ |

**Vị trí và dữ liệu.** POST `…/{id}/quantity-review`; `RentalStock.Balances` và `RentalStock.LockTypesAsync`.

**Các bước**

1. Khóa theo thứ tự SKU hiện hành trong transaction; kiểm `expectedVersion`. Admin duyệt hoặc trả toàn phiếu, trả phải ghi lý do.
2. Khi duyệt, giữ lượng đủ điều kiện đúng một lần và đưa vào số dư dùng chung với MF01. Khi gửi bản chỉnh sửa, giữ lịch sử quyết định trước.

**Nghiệm thu.** Duyệt lượng chưa sinh movement hoặc `Issued`. Khi thiếu, hiện SKU và lượng khả dụng, không giữ một phần.

**Kiểm thử hoặc bằng chứng.** Hai Admin duyệt cùng phiên bản và hai phiếu tranh đơn vị cuối trên PostgreSQL tạm. Đọc lại tồn qua cả hai workflow.

**Hợp đồng cho FE.** Admin gửi `{expectedVersion,approve,reason}` đến `…/{id}/quantity-review`. Lấy `expectedVersion` từ bản đề nghị mới nhất trong `versions[]`. Sau khi trả, KTV gửi `{expectedVersion,reason,lines}` đến `…/{id}/versions` trên cùng phiếu. Đọc lý do trả, người duyệt và thời điểm từ `quantityReview` trên từng bản. Nếu gặp `409`, đọc thông báo thiếu kho hoặc tải lại phiên bản trước khi quyết định tiếp.

**Kiểm chứng 08/12/2026.** Nhóm `ServiceMaterialRequestTests` đạt 4/4 qua HTTP trên PostgreSQL tạm với TestMailbox. Hai Admin cùng duyệt một bản chỉ ghi một quyết định. Hai job tranh SKU cuối chỉ giữ đủ cho một phiếu. Danh mục thuê MF01 và tồn Admin đã phản ánh lượng giữ, các serial vẫn ở kho và chưa có movement. Đã đọc lại lý do trả trên bản cũ sau khi bản sửa được duyệt.

<a id="mf03-19"></a>

### MF03-19 · Khai serial và duyệt xuất nguyên tử

| Loại | Ưu tiên | Trạng thái | Phụ thuộc | Ước lượng |
|---|---|---|---|---|
| BE | P1 | Done | 18 | 2–4 giờ |

**Vị trí và dữ liệu.** POST `…/{id}/serials`, `…/{id}/issue-review`; `InventoryDevice`, `StockMovement`.

**Các bước**

1. KTV chọn serial đúng SKU và đủ lượng đã duyệt. Kiểm trùng, khả dụng, phạm vi kho có dữ liệu và claim đang hiệu lực trong cả MF01/MF03.
2. Admin quyết định trên version hiện tại. Khi duyệt xuất, tái kiểm dưới khóa, đổi trạng thái thiết bị và ghi một movement mỗi serial trong cùng transaction.

**Nghiệm thu.** Một serial sai khiến cả phiếu không xuất. Retry sau mất phản hồi trả đúng kết quả cũ và không ghi movement lần hai.

**Kiểm thử hoặc bằng chứng.** Integration test serial đã xuất, sai SKU, serial trùng, một dòng lỗi và hai người chọn cùng serial. Kiểm stock, hold và movement sau rollback.

**Hợp đồng cho FE.** KTV gửi `{expectedVersion,serials:[{productId,serial}]}`. Lần đầu dùng phiên bản đã duyệt lượng. Nếu Admin trả danh sách ở bản 1, KTV gửi toàn bộ danh sách sửa với `expectedVersion: 2`. Lượng vẫn được giữ và quyết định duyệt lượng nằm trên bản gốc. Admin gửi `{expectedVersion,approve,reason}` cho bản đang chờ duyệt xuất. Đọc lý do trả từ `versions[].issueReview` và bút toán xuất từ `lines[].serials[].issueMovementId`.

**Kiểm chứng 08/12/2026.** Build Release đạt và 6/6 ca HTTP của nhóm phiếu vật tư đạt trên PostgreSQL tạm với TestMailbox. Một serial mất khả dụng chặn cả lượt xuất. Hai job dịch vụ tranh cùng serial chỉ có một job giữ được. Gửi lại quyết định duyệt chỉ ghi một bút toán cho mỗi serial. Ca MF01 dùng dữ liệu giữ serial dựng sẵn. Kiểm tranh chấp giữa hai luồng HTTP thuộc MF03-23. Kho hiện dùng chung, giờ nhận vật tư vẫn chờ chủ nghiệp vụ và phụ trách kho chốt riêng ở MF03-19. [Quyết định về ba mốc công tác](../../mf03/pending-decisions.md#mf03-32)

<a id="mf03-20"></a>

### MF03-20 · Giải phóng lượng giữ và đối soát khi job thay đổi

| Loại | Ưu tiên | Trạng thái | Phụ thuộc | Ước lượng |
|---|---|---|---|---|
| BE | P1 | Done | 18, 19 | 2–4 giờ |

**Vị trí và dữ liệu.** POST `…/{id}/cancel`; liên kết vòng đời phiếu với đổi người/đóng Service Job và truy vấn số dư.

**Các bước**

1. Khi hủy/trả phiếu hoặc job đóng, giải phóng phần đã giữ nhưng chưa xuất. Chỉ cho phép hủy theo quyền và trạng thái phù hợp; lưu tác nhân, lý do.
2. Chuyển quyền thao tác sang người mới được giao. Giữ trace vật tư thực xuất và phần cần đối soát; tình trạng thực tế quyết định nhập lại kho.

**Nghiệm thu.** Job không có phiếu vẫn đóng như trước. Không giữ tồn vô hạn; hàng đã xuất hoặc hỏng không tự quay về `Available`.

**Kiểm thử hoặc bằng chứng.** Kiểm hủy hai lần, đóng khi đang giữ, đổi người trong lúc khai serial và job đóng sau khi xuất.

**Hợp đồng cho FE.** Admin hoặc KTV đang phụ trách gửi `{expectedRevision,reason}` đến `…/{id}/cancel` cho phiếu chưa xuất. Lấy `revision` trên đầu phiếu. Đọc người, giờ, lý do và loại xử lý từ `disposition`. Khi đổi KTV, danh sách chờ duyệt xuất được trả trên bản cũ, người mới khai lại theo MF03-19. Khi đóng việc, phiếu chưa xuất chuyển `Cancelled`; phiếu đã xuất giữ `Issued` với `ReconciliationRequired` để tra từng bút toán.

**Kiểm chứng 08/12/2026.** 4/4 ca HTTP đạt trên PostgreSQL tạm với TestMailbox, gồm hủy lặp, bàn giao cho KTV mới, đóng việc khi có cả hàng chưa xuất và đã xuất, cùng luồng đóng việc không có vật tư. Phần giao diện KTV tiếp tục ở MF03-21.

<a id="mf03-21"></a>

### MF03-21 · Form yêu cầu vật tư của KTV

| Loại | Ưu tiên | Trạng thái | Phụ thuộc | Ước lượng |
|---|---|---|---|---|
| FE | P1 | Done | 17–19 | 2–4 giờ |

**Vị trí và dữ liệu.** Component mới `src/components/app/ServiceMaterialRequestForm.jsx` trong chi tiết Service Job; DataTable/form và API phiếu.

**Các bước**

1. Cho KTV chọn SKU, lượng, lý do; phân biệt cần cấp, đã giữ và được khai serial. Dùng danh mục từ BE và tải khi mở khu vực vật tư.
2. Hiện version, lịch sử trả, lỗi từng dòng. Giữ draft đúng job khi gửi thất bại và ngăn gửi lặp khi pending.

**Nghiệm thu.** KTV sửa lại được phiếu bị trả. Dropdown, lỗi và thao tác gửi đọc được tại 390 px.

**Kiểm thử hoặc bằng chứng.** Vitest fixture kiểm đủ trạng thái; browser thật chạy ca đề nghị → bị trả → sửa → được duyệt lượng.

**Kết quả 08/12/2026.** KTV mở **Phiếu vật tư** từ đúng công việc. URL `?materials=list`, `new` hoặc ID phiếu cho phép quay lại danh sách, bản nháp hoặc phiếu đang xem. Danh mục SKU lấy từ `GET …/material-requests/products` khi lập hoặc sửa lượng. Khi lượng đã được giữ, form nhận danh sách serial cho từng SKU. Bản nháp gắn với tài khoản, công việc, phiếu và phiên bản trong cùng thẻ.

**Kiểm chứng.** 8/8 ca Vitest với fixture, 1/1 ca HTTP quyền danh mục và 1/1 ca Edge với Backend thật trên PostgreSQL tạm. Edge kiểm lập, trả, sửa, duyệt lượng, khai serial, đọc lịch sử và quay lại công việc. Kiểm giao diện ở 1440/768/390 px, mô phỏng lỗi tải danh mục và mất phản hồi sau khi ghi. Ảnh nằm trong thư mục output của [ca Edge](../../../e2e/service-material-request.spec.js). Giao diện Admin thuộc MF03-22.

<a id="mf03-22"></a>

### MF03-22 · Màn Admin duyệt lượng và duyệt xuất

| Loại | Ưu tiên | Trạng thái | Phụ thuộc | Ước lượng |
|---|---|---|---|---|
| FE | P1 | Done | 18–20 | 2–4 giờ |

**Vị trí và dữ liệu.** Chi tiết Service Job, màn phiếu có URL và breadcrumb về đúng job. Tận dụng `StockPreparation.jsx` và UI dùng chung.

**Các bước**

1. Hiện người đề nghị, SKU, lượng, serial và version. Chỉ hiển thị nút cho bước cần quyết định; trả thì yêu cầu lý do.
2. Sau `409`, tải lại phiên bản và hiển thị ai đã quyết định. Sau duyệt xuất, có thể mở lịch sử và chứng từ phát sinh.

**Nghiệm thu.** Không nhầm hành động duyệt lượng với xuất; không thể phê duyệt hai lần bằng nhấp đôi hoặc tab cũ.

**Kết quả 08/12/2026.** Admin duyệt hoặc trả theo bước và phiên bản đang xem. Trả phiếu cần lý do. Tab cũ tự đọc lại quyết định cùng mã người duyệt. Mất phản hồi sau khi xuất sẽ đọc lại phiếu. Mỗi serial đã xuất có liên kết chứng từ và đường về đúng phiếu hoặc công việc.

**Kiểm chứng.** 13/13 ca Vitest dùng fixture và 1/1 ca Edge ở 1440, 768 và 390 px. Edge dùng API thật, PostgreSQL tạm và SMTP giả. Hai tài khoản Admin mở cùng một phiếu. Tab cũ nhận 409 sau khi Admin đầu trả lượng. KTV sửa lượng, khai lại serial sau khi bị trả. Ngắt phản hồi sau khi máy chủ đã duyệt xuất vẫn chỉ ghi một quyết định duyệt xuất và một bút toán cho serial. Đã mở chứng từ, tải lại URL và quay về phiếu/job. Ca mất quyền duyệt dùng phản hồi 403 mô phỏng. [Ca Vitest](../../../tests/service-material-request.test.jsx) · [Ca Edge và ảnh chụp theo kích thước](../../../e2e/service-material-request.spec.js)

<a id="mf03-23"></a>

### MF03-23 · Kiểm tranh chấp MF01/MF03 và retry sau ghi

| Loại | Ưu tiên | Trạng thái | Phụ thuộc | Ước lượng |
|---|---|---|---|---|
| Test | P0 | Done | 19–22 | 2–4 giờ |

**Vị trí và dữ liệu.** Nhóm integration mới dưới `tests/FarmMonitoring.IntegrationTests/Maintenance/`; đối chiếu bằng `RentalStock`, movement và dòng serial.

**Các bước**

1. Sắp xếp hai giao dịch cùng giữ lượng cuối và hai lượt cùng xin một serial từ lắp đặt/dịch vụ. Kiểm rollback, mất phản hồi và gửi lại.
2. Chạy lại đóng job có/không có phiếu. So sánh assignment, thiết bị trên hợp đồng và quyền Mission trước/sau xuất.

**Nghiệm thu.** Không âm tồn, không cấp đôi serial, số movement khớp lượng thực xuất. Xuất vật tư không tự đổi thiết bị trên hợp đồng.

**Kiểm thử hoặc bằng chứng.** Dùng PostgreSQL tạm, ghi trạng thái HTTP, movement và số dư sau mỗi ca. Bàn giao ca browser ba vai trò cho MF03-30.

**Kết quả 08/12/2026.** Build Release đạt. Cả 5 ca tích hợp đạt với API Backend, PostgreSQL tạm và TestMailbox. Khi tranh đơn vị cuối hoặc cùng serial, mỗi cặp lệnh trả một 200 và một 409. Sau khi KTV thua chọn serial khác, hai lượt xuất tạo hai bút toán riêng. Gửi lại cả hai quyết định giữ nguyên mã bút toán. Ca đóng việc có phiếu và hai ca đóng việc không có phiếu đều đạt. Trước và sau xuất, cùng thiết bị vẫn gắn với hợp đồng và Mission chỉ dùng được tại đúng Farm.

## Bàn giao

Ghi số phiếu → version quyết định → serial → movement. Đối soát thiết bị thực xuất còn tồn đọng theo chứng từ; các tình huống mất, hỏng, khác SKU và bồi thường chuyển MF03-35.

