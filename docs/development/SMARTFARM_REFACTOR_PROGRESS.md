# SmartFarm · Theo dõi refactor

Ngày 14/12/2026 · Master Phase 1–3 · Thay đổi local, chưa triển khai. [Kiểm toán trước khi sửa](SMARTFARM_RECEIVING_AUDIT.md) · [API](../api/API.md) · [Quy trình](../business/MF01_BUSINESS_WORKFLOWS.md).

| Task | Trạng thái | Quyết định |
|---|---|---|
| 1.0 | VERIFIED | Đối chiếu Git, schema, API, Graphify và bằng chứng cũ. |
| 1.1 | VERIFIED | Giữ mã tài sản nội bộ và khóa lô hiện có. |
| 1.2 | VERIFIED | PostgreSQL tạm, thử tranh chấp và đọc lại phiếu. |
| 1.3 | VERIFIED | Dùng chung form và gửi lại cùng yêu cầu khi mất phản hồi. |
| 1.4 | VERIFIED | Tách danh mục, lô, phiếu và biến động trong trang kho. |
| 1.5 | VERIFIED | Kiểm tra chọn lọc, xem giới hạn bên dưới. |
| 2.0 | REVIEWED | Đối chiếu giữ kho, quyền giữ serial, bàn giao và hoàn trả. |
| 2.1 | VERIFIED | Dùng chung RentalStock cho cả danh sách chọn MF01 và kiểm tra MF03. |
| 2.2 | VERIFIED | Tự cấp phần chính đã duyệt theo quyết định ngày 14/12. |
| 2.3 | VERIFIED | Quét, kiểm tra, xem lại phiếu và xác nhận bàn giao. |
| 2.4 | VERIFIED | Chọn nhóm đã kiểm tốt, giữ ngoại lệ riêng. |
| 2.5 | VERIFIED | Chọn nguồn yêu cầu theo quyền, giữ quy trình từng nguồn. |
| 2.6 | REVIEW | Đã kiểm thử chọn lọc, chờ nghiệm thu Phase 2. |
| 3.0 | REVIEWED | Ma trận theo lệnh Backend trong MF01. |
| 3.1 | IMPLEMENTED | Năm bước, giữ nguyên phân công, kiểm kho và lịch. |
| 3.2 | IMPLEMENTED | Hình chiếu tiến độ và vai trò, dùng lại các cờ nghiệp vụ. |
| 3.3 | IMPLEMENTED | Bảng kiểm theo bằng chứng và lối tắt về trụ sở. |
| 3.4 | IMPLEMENTED | Hàng chờ quyết định của Admin có phân trang. |
| 3.5 | IMPLEMENTED | Hiển thị phản hồi phiên bản từng bộ thu. Không đổi giao thức. |
| 3.6 | REVIEW | Kiểm thử chọn lọc và giới hạn bên dưới. |

## 1.1 · Định danh

Một SKU có nhiều lô. Lô là hình chiếu theo ProductId và batch_key chuẩn hóa, có thể nhận qua nhiều phiếu. Thiết bị cũ thiếu mã lô thuộc nhóm riêng của chính SKU. Giữ nguyên batch gốc và mã đã gắn trên thiết bị. Không backfill, không dùng mã nhà sản xuất làm khóa. Nếu cần bổ sung mã hãng, phải khảo sát trùng giữa nhà sản xuất và model trước khi áp ràng buộc. Các tham chiếu Pi, ESP8266, hợp đồng, bảo trì và bàn giao giữ nguyên.

## 1.2 · Backend

Dùng lại InventorySerialAllocator, giao dịch, khóa nhập và kiểm tra tương thích SKU. Gửi danh sách mã nội bộ có sẵn hoặc tự cấp mã. Khóa gửi lại theo người nhập và UUID, dấu vân tay SHA-256 trên DTO đã bind, không yêu cầu lưu thêm bản sao ảnh. Cùng nội dung trả cùng ID, đổi nội dung trả 409. Phiếu cũ vẫn đọc được. Trường chuỗi tiền song song phục vụ JS.

Triển khai theo thứ tự migration 20261214090757_InventoryReceiptReplay, API, Frontend. Xác minh hai cột nullable và unique index có điều kiện trước khi bật client. Nếu cần quay lại, dừng client mới, đối chiếu phiếu chưa chắc chắn rồi trả phiên bản ứng dụng cũ. Giữ cột mới để bảo toàn khóa chống lặp. Down xóa thông tin chống lặp nên không dùng như bước rollback mặc định.

## 1.3–1.4 · Giao diện

Trước đây cả hai điểm vào gửi từng mã. Với 20 tài sản cùng SKU và lô, nay dùng một POST và một GET phiếu thay cho 20 POST qua form. Đây là số request theo hợp đồng, chưa đo thời gian. Nhập thêm chỉ nhập thông tin lần nhận. SKU mới có ảnh, hồ sơ kỹ thuật, danh mục, vai trò và driver. Nhập Excel vẫn giữ workbook ba sheet. Đề xuất chỉ mở rộng qua phiên bản mới có quy tắc rõ cho từng dòng, kiểm tra trước và chống lặp khi xác nhận.

Một lần thử giữ khóa trong bộ nhớ dialog. Thử lại cùng yêu cầu nếu POST mất phản hồi. Khi đã có ID, chỉ tải lại phiếu. Nếu đóng hoặc refresh, kiểm tra lịch sử trước khi tạo yêu cầu mới. Số lượng khả dụng lấy từ Backend theo SKU vì giữ chỗ chưa chỉ định serial. Xem lô để biết từng thiết bị, ngày, nhà cung cấp và phiếu.

## 1.5 · Kiểm chứng

- Build Release thành công. EF không phát hiện thay đổi model chưa có migration. PostgreSQL 18 tạm, 38/38 ca đạt trong InventoryApiTests, InventoryQuantityTests, InventorySerialMigrationTests và InventoryFirmwareDriverTests. Có kiểm tra ghi đồng thời, xung đột khóa, rollback, danh sách mã, Excel, migration cũ và giá VND lớn. Đã bổ sung hai lô cùng SKU với tham số page và search sau khi Edge phát hiện bộ lọc bị bỏ qua.
- Chưa kiểm tra phần cứng thật, máy quét vật lý, dữ liệu đang vận hành, toàn bộ CI và khôi phục phiên bản cũ trên production. Không đổi fixture dùng chung, CI, chính sách cấp quyền hoặc thao tác lên DB người dùng.

### Phạm vi thay đổi và đối chiếu

| Task | File tạo hoặc sửa | Tác động và giới hạn |
|---|---|---|
| 1.0 | SMARTFARM_RECEIVING_AUDIT.md, SMARTFARM_REFACTOR_PROGRESS.md | Hai tài liệu lưu hiện trạng và tiến độ. Không sửa nhánh thiết bị. |
| 1.1 | BUSINESS_RULES.md, MF01_BUSINESS_WORKFLOWS.md, HANDOVER_MF02_BACKEND_DELTA.md | Giữ DeviceCode và luồng bàn giao. Chỉ xác minh tích hợp phần cứng qua contract. |
| 1.2 | InventoryController.cs, IInventoryRepository.cs, InventoryDevice.cs, InventoryRepository.cs, InventoryConfiguration.cs, 20261214090757_InventoryReceiptReplay.cs và Designer, AppDbContextModelSnapshot.cs, API.md, DATABASE.md | Bổ sung GET categories, batches, lọc devices, mở rộng POST imports và dữ liệu tiền. Không đổi quyền, workflow hoặc bộ cấp mã. Client cũ không gửi requestId vẫn phải đối soát khi mất kết nối. |
| 1.3 | InventoryImportDialog.jsx, AddDeviceDialog.jsx, content-management.css | Cả hai điểm nhập dùng cùng form. Không lưu draft sau khi đóng. Không thay quy trình Excel. Có thể phục hồi client cũ với API mới. |
| 1.4 | InventoryPage.jsx, InventoryManagement.jsx, InventoryLedger.jsx | Dùng cùng route. Lịch sử phân loại theo cặp trạng thái và giữ lý do gốc, liên kết phiếu và công việc lắp đặt nếu có. Không thay đổi dữ liệu lịch sử. |
| 1.5 | InventoryQuantityTests.cs, inventory-quantity.test.jsx, inventory-catalog.spec.js, inventory-firmware.spec.js, b913-hardware-catalog.spec.js, INVENTORY_IMPLEMENTATION_PROGRESS.md | Cập nhật fixture cho hợp đồng hiện hành. Giá Zone được chốt khi submit. Giữ kiểm tra 90.000 đồng tại thời điểm này. |

Frontend Vitest đạt 14/14 trong ba file inventory-quantity, inventory-firmware, inventory-holds. Có thử mất phản hồi, lặp GET, trùng mã, giá 0 và trống, nhóm không lô và đường dẫn nguồn biến động. Lint kết thúc mã 0 với 108 cảnh báo. Build đạt, có cảnh báo kích thước chunk trên 500 kB.

Edge với harness tạm. Lượt chạy chung đạt 13/14, ca kho → trang chủ → tư vấn dừng ở liên kết xem báo cáo cũ. Sau khi đối chiếu giao diện duyệt trực tiếp và sửa fixture, chạy lại inventory-catalog đạt 4/4 gồm hành trình liên module và ba viewport 390/768/1440. Tổng hợp kết quả mới nhất từng ca đạt 14/14. Trong đó 4 ca dùng API với PostgreSQL tạm, 10 ca dùng mock browser. Không chạy lại toàn bộ 14 ca đồng thời sau chỉnh sửa cuối. Không đo độ trễ thực tế từ các số này.

Graphify local so với mốc trước sửa. Backend 577 file, 9.027 → 9.043 nút, 34.633 → 34.696 cạnh, 262 → 261 nhóm. Frontend 419 → 420 file, 2.068 → 2.077 nút, 9.378 → 9.399 cạnh, 73 → 64 nhóm. Có thêm InventoryLedger, logic nhập về chung ImportDialog, truy vấn lô và chống lặp nằm trong repository sẵn có. Thuật toán phân cụm có thể đổi nhóm. Ba file JS không trích được symbol. Không dùng số nhóm làm thước đo chất lượng.

Chưa đo thời gian chuẩn bị xuất kho, số lần điều hướng, số hộp thoại, số điểm chặn hoặc số bước phê duyệt lắp đặt. Không thay đổi phê duyệt hay bàn giao. Đề xuất tiếp theo là kiểm toán 2.0 sau khi duyệt riêng.

## Task 1.0 · Bằng chứng lịch sử trước khi triển khai

- Hiện trạng và quyết định. Backend có quantity, hai dialog FE vẫn dùng mã tay. Không tìm thấy bản FE quantity để checkout. Ưu tiên dùng lại hợp đồng và thành phần hiện có. Các phương án còn chờ duyệt được ghi ở cuối báo cáo.
- Chỉ thêm SMARTFARM_RECEIVING_AUDIT.md và SMARTFARM_REFACTOR_PROGRESS.md trong docs/development. Không đổi DB, API, nghiệp vụ, CI, driver, provisioning hay các nhánh khác. Có thể bỏ hai tài liệu mà không cần rollback dữ liệu.
- Baseline từ GitHub Actions đúng SHA. [Frontend CI 107](https://github.com/ductrong1710/GFA26SE110/actions/runs/49244345302) và [MF04 66](https://github.com/ductrong1710/GFA26SE110/actions/runs/49244345280) PASSED. [Backend CI 110](https://github.com/ductrong1710/GFA26SE110/actions/runs/49244337975) FAILED trước audit. Build/EF, unit và năm shard thành công. [Integration 4](https://github.com/ductrong1710/GFA26SE110/actions/runs/49244337975/job/151499338962) lỗi tại bước restore/build/run và tổng hợp báo lỗi. Annotation chỉ ghi exit 1. Tải artifact tổng hợp bị từ chối 401. Chưa xác định test hay bước con gây lỗi, không gán cho inventory hoặc 11 lỗi cũ.
- Database local đọc metadata và số lượng trong transaction READ ONLY. Có 20261208054005_InventoryQuantitySerials và inventory_serial_counters. Migration mới nhất 20261208202431_Mf03FollowUpMaterialNeeds trùng mốc source. 62 thiết bị, 3 counter, 0 batch_key null ở thời điểm đọc. Không chứng minh tương thích mọi dữ liệu cũ. Không chạy test trên DB này.
- NuGet list --vulnerable --include-transitive --no-restore không báo package dễ tổn thương trong 6 project theo nguồn hiện có. npm audit báo 2 mục high ở react-router và react-router-dom. Không tự nâng phiên bản. Cần xử lý riêng và xác minh lại trước rollout.
- PASSED tại local, Vitest 6/6 trong tests/inventory-firmware.test.jsx và tests/inventory-holds.test.jsx. Chỉ kiểm tra driver và hiển thị giữ chỗ. Kiểm kê tĩnh Fact/InlineData trong bốn lớp integration Equipment lần lượt API 6, quantity 23, migration 1, firmware 6. Không phải kết quả chạy. NOT_RUN đối với .NET, PostgreSQL test, E2E, build và toàn suite trong task audit. Không phát sinh thay đổi giao diện. Không tái tạo Graphify khi phase chưa hoàn tất.
- Rủi ro còn mở. Mất phản hồi auto, số VND vượt độ chính xác JS, mã khác hoa thường, lô có nhiều phiếu, giữ chỗ theo SKU, source cũ ngoài workspace và lỗi CI chưa định danh.

## Phase 2 · Kiểm toán và quyết định

### 2.0–2.1 · Một nguồn tính tồn

| Giai đoạn | Dữ liệu và ranh giới |
|---|---|
| Có sẵn, giữ tạm, xác nhận | RentalStock.Balances tính từ thiết bị Available theo SKU và các lượt giữ còn hiệu lực. LockTypesAsync khóa theo thứ tự. CheckDemandAsync đối chiếu nhu cầu khi ghi. |
| Cấp số lượng | Phạm vi chính dùng lại RentalStockHold. Phần dự phòng có dòng giữ riêng. Không xuất vật lý khi duyệt số lượng. |
| Chọn serial | InstallationStockSerial và ServiceMaterialSerial giữ quyền trên thiết bị. Serial chính thay phần số lượng tương ứng trong phép tính tồn. Khi tính lại phải loại phần giữ của chính yêu cầu theo quy tắc hiện có. Trước đây danh sách chọn MF01 có thể hiện serial MF03 đang giữ. Dùng ClaimedDeviceIds ở cả truy vấn chọn và kiểm tra ghi. |
| Hủy hoặc trả yêu cầu | Chỉ giải phóng phần giữ thuộc yêu cầu đủ điều kiện. Vật tư dịch vụ đã giao vẫn phải đối soát dù kết thúc công việc. |
| Giao, lắp | Admin xác nhận giao, ghi StockMovement và Issued trong giao dịch. Đối chiếu serial lắp tại Farm riêng với tình trạng vật lý và người giữ. |
| Trả, thay, thu hồi | Tách hàng còn ở Farm, hàng chính hoặc dự phòng chưa dùng và thiết bị tháo ra. Hàng tốt phải được nhận lại theo quy trình. Hàng hỏng cần kiểm tra trước khi dùng, hàng thiếu vẫn Issued và chưa giải phóng serial. Giữ quy trình sửa chữa và loại bỏ hiện hành. Về trụ sở không tự nhập kho. |

### 2.2–2.5 · Thao tác và chuyển tiếp

Trước đây KTV xin số lượng và Admin duyệt lại cả phần chính. Nay KTV xem phương án rồi chọn Nhận thiết bị theo phương án. POST stock-preparation/quantities với useConfirmedHold=true, spares rỗng và expectedRevision tạo QuantityApproved khi nhiệm vụ lắp mới đủ điều kiện, chưa có phiếu và lượt giữ xác nhận khớp. Lưu CONFIRMED_HOLD cùng phạm vi từng dòng trong EntriesJson, nguồn phương án và lượt giữ trong lịch sử. Không gán Admin giả. Khi có dự phòng, gửi yêu cầu duyệt riêng theo luồng cũ. Nếu phạm vi không còn khớp, cần đối soát trước khi tiếp tục.

KTV chọn hoặc quét từng serial, xem số còn thiếu, lưu nháp và gửi. Admin xem lại trước khi xác nhận bàn giao. Giao diện gửi expectedJobRevision cùng expectedVersion. Chỉ khi xuất thành công mới chuyển READY_TO_TRAVEL. Khi trả, chỉ chọn nhóm thiết bị thực tế đã kiểm tốt, giữ nguyên ngoại lệ và xác nhận riêng. Trang yêu cầu kho dẫn tới từng nguồn theo quyền, tải nguồn đang mở. Giữ API và mô hình riêng của MF03, bổ sung và thu hồi.

Không có migration Phase 2. Client cũ bỏ qua trường mới vẫn gửi duyệt thủ công. Không chuyển đổi phiếu đang xử lý. Khi quay về giao diện cũ cần giữ Backend hiểu lịch sử tự cấp, kiểm tra các phiếu đang mở trước khi hạ phiên bản Backend.

### 2.6 · Phạm vi kiểm chứng local

- Backend Release thành công. PostgreSQL 18 tạm đạt 32/32 ca ban đầu, thêm 1/1 ca lọc serial MF03. Sau khi thêm tự cấp chạy 4/4 gồm ca mới và ba ca lặp. Tổng 34 ca phân biệt, không chạy lại toàn bộ trên bản cuối.
- Vitest 22/22. Edge với API giả lập 12/12 ở 390, 768, 1440 px. Lint thành công với 108 cảnh báo, build có cảnh báo kích thước chunk.
- Chưa kiểm chứng xuyên suốt trình duyệt với API thật, máy quét vật lý, mọi tổ hợp dữ liệu lịch sử, tranh chấp và phục hồi khi mất phản hồi. Không chạy CI, không triển khai. Graphify local cập nhật Backend 9.051 nút và Frontend 2.081 nút.
- Backend sửa InstallationStockContracts.cs, InstallationStockRepository.cs, PaidInstallationWorkflowTests.cs, ServiceMaterialRequestTests.SharedStock.cs. Tài liệu API.md, DATABASE.md, BUSINESS_RULES.md, MF01_BUSINESS_WORKFLOWS.md và tài liệu này.
- Frontend sửa QuantityRequest.jsx, StockPickupForm.jsx, StockPickupModal.jsx, StockReturnDialog.jsx, StockRequestsPage.jsx, b913-farm-stock.spec.js. Thêm StockSourceList.jsx và stock-return.test.jsx. Không sửa Pi hoặc ESP8266.
- Sau nghiệm thu, bước đề xuất là 3.0 kiểm toán trạng thái MF01.

## 3.0 · Baseline trước khi sửa

BackEnd ef95cdf và FrontEnd dd65d54 kèm thay đổi local Phase 1–2. Kết quả chọn lọc và giới hạn CI gần nhất đã ghi ở trên. Giữ migration InventoryReceiptReplay của Phase 1 và cấu hình CI hiện có. Chưa có số đo thời gian thao tác thực tế. Giao diện sáu bước tách yêu cầu kho và nhận thiết bị, chỉ báo tự suy ra từ trạng thái job và phiếu. Đối chiếu InstallationJobRepository, InstallationStockRepository, các phần FieldRepository (trips, devices, reports, supplements, acceptance, setup, testing), InstallationRepository.Admin và luồng thanh toán với bước 12–23 của MF01 trước khi sửa.

## 3.1–3.5 · Quyết định thiết kế

- [Ma trận trạng thái, tác nhân và điều kiện](../business/MF01_BUSINESS_WORKFLOWS.md#master-mf01). Giữ năm bước hiển thị tách biệt với enum nghiệp vụ. Trước có hai bước kho, nay một bước tự chuyển nội dung theo phiếu. Tổng sáu bước còn năm. Số lần Admin duyệt trong trường hợp cấp chính vẫn như cuối Phase 2, một lần bàn giao vật lý. Không bỏ yêu cầu duyệt ngoại lệ. Khi xem báo cáo, KTV có thể bắt đầu quay về trực tiếp, bớt một lần chuyển tab. Chưa đo thời gian thực địa.
- Chỉ báo tiến độ được dựng khi đọc. Sử dụng báo cáo, kết quả nghiệm thu và nguồn chứng từ thuê tương ứng. Các luồng chưa có bằng chứng tương ứng hiển thị chưa có dữ liệu. Thời điểm kích hoạt trong quá khứ không xác nhận quyền vận hành hiện tại. Không thêm bảng, migration, quyền hoặc trạng thái. Admin và KTV được phân công có thể đọc chỉ báo. API cũ vẫn dùng được với giao diện cũ. Triển khai Backend trước để hàng chờ có endpoint.
- Mỗi việc của Admin có liên kết vào màn hình xử lý hiện tại. Không buộc trả kho trước khi duyệt báo cáo. Bảng kiểm không ghi vào cơ sở dữ liệu. ACK hai bộ thu và kết quả đo là các bằng chứng khác nhau. Đối chiếu firmware, capability, cấu hình ký và ACK theo phiên bản trong trình thiết lập hiện hành. Giữ nguyên Pi và ESP6288.
- Backend thay đổi InstallationJobsController.cs, IInstallationJobRepository.cs, InstallationJobService.cs, InstallationJobRepository.cs, thêm InstallationJobRepository.Progress.cs, bổ sung bảo vệ hồ sơ thiếu snapshot tại InstallationFieldRepository.cs. Kiểm thử trong PaidInstallationWorkflowTests.cs và DynamicSensorConfigurationTests.cs. Tài liệu API.md, BUSINESS_RULES.md, MF01_BUSINESS_WORKFLOWS.md và tài liệu này.
- Frontend thay đổi InstallationJobsPage.jsx, InstallationFieldWork.jsx, InstallationConnections.jsx, installation-assignment-overview.css, StockPreparation.jsx, QuantityRequest.jsx, thêm InstallationQueue.jsx. Kiểm thử trong paid-installation.test.jsx, installation-admin.test.jsx và b913-field-placement.spec.js.
- Rủi ro cần theo dõi trên dữ liệu lớn là chi phí truy vấn tổng hợp của hàng chờ, độ trễ khi hai màn hình cùng cập nhật và xử lý hồ sơ lịch sử thiếu dữ liệu. Khi hạ phiên bản, hạ giao diện trước Backend. Không có dữ liệu Phase 3 cần chuyển đổi.

## 3.6 · Kiểm chứng chọn lọc ngày 14/12/2026

- Build Backend Release 0 lỗi, 0 cảnh báo. PostgreSQL 18 tạm đạt 14/14 ca lắp đặt, nghiệm thu, thanh toán và mở rộng. Nhóm đăng ký, dùng lại gateway và cấu hình động ban đầu đạt 17/18. Ca còn lại gặp HTTP 500 trong LayoutAsync vì fixture quyền thuê thiếu snapshot khảo sát được duyệt. Đã bổ sung fixture tại đúng ca, giữ nguyên kiểm tra secret và quyền. Hồ sơ thiếu snapshot trả 409 trước khi đọc cấu hình. Ca này chạy lại đạt. Lượt cuối 3/3 gồm tự cấp và hàng chờ Admin, B09 và bootstrap. Tổng 32 ca phân biệt theo lần chạy mới nhất của từng ca.
- Vitest 46/46 trong 13 file. Lint thành công, 108 cảnh báo. Build Frontend thành công với cảnh báo chunk lớn. Không chạy toàn bộ suite. Graphify local BackEnd 578 file, 9.062 nút, 34.800 cạnh và FrontEnd 422 file, 2.087 nút, 9.449 cạnh.
- UNVERIFIED trên phần cứng, thanh toán thật, các bản ghi lịch sử ngoài fixture, toàn bộ CI và luồng xuyên suốt từ trình duyệt tới dịch vụ thật. Không chạy trên dữ liệu đang khai thác.
- Edge với API giả lập ở 390, 768 và 1440 px. Kho 12/12. Sáu ca vị trí ban đầu lỗi do selector ghi chú và mục nâng cao thu gọn. Đã đổi sang textbox theo accessible name, mở mục nâng cao và đưa phản hồi cấu hình ra ngoài mục này. Chạy lại vị trí 6/6 đạt. Tổng 18 ca phân biệt. Các ca kho không chạy lại sau thay đổi cuối.
- Dừng tại nghiệm thu Phase 3. Đề xuất đối chiếu một công việc thật trên môi trường staging cô lập trước khi triển khai.
