# Nhập kho theo số lượng, serial tự động và quản lý lô — Phase 0

Ngày: 08/12/2026 (Asia/Saigon). Trạng thái: PHASE 0 COMPLETED — thiết kế DESIGNED, chưa triển khai Phase 1.

## 1. Phạm vi và mốc source

Nguồn yêu cầu: `D:/IDECode/CodexData/home/attachments/b57b15e0-b0e0-4006-aac1-b19beb1c5770/Pasted text.txt`, đủ các mục I–XV. Chỉ thực hiện Phase0: đọc source, kiểm tra baseline và đề xuất. Phase1–7 chưa triển khai; không đổi API, schema, trạng thái, validation hoặc dữ liệu nghiệp vụ. Không commit/push/merge.

| Checkout | HEAD được kiểm tra | Remote sau fetch chỉ đọc |
|---|---|---|
| BackEnd | `5473f66d05c53cb7815c8c1b220afc562befb9d9` | Trùng HEAD |
| FrontEnd | `98819d044028b89b09a56da3f1bc7d79ab95c773` | `3f29b01`, đi trước local 2 commit |

Đã đọc diff Frontend remote: chỉ `SiteVisitOfficesPage.jsx`, `site-visit-offices.test.jsx`, `e2e/site-visit-offices.spec.js` (tìm kiếm/phân trang trụ sở), không đổi nhập kho. Baseline chạy trên local98819d0; không tuyên bố đã chạy remote3f29b01. Khi triển khai cần chốt lại mốc source nếu remote có thay đổi thêm, không tự ghép trong audit.

Backend có sẵn thay đổi chưa commit ở `docs/devices/HANDOVER_MF02_BACKEND_DELTA.md` từ nhiệm vụ trước; bảo toàn nguyên nội dung. Frontend sạch. Code Pi/ESP32/ESP6288, `.env`, ứng dụng đang chạy và DB nghiệp vụ không được chỉnh. Bằng chứng lưu ngoài Git ở `D:/Learning/SEP/backups/inventory-phase0-20261208/`.

## 2. Xác minh các giả định trong yêu cầu

| Giả định | Kết quả thực tế |
|---|---|
| Controller nhận đúng1thiết bị | Đúng: `InventoryController.Import`, `Entries.Length == 1`, khác trả validation400 |
| Repository nhận1–500 | Đúng: `PreviewAsync` giới hạn1–500; `ImportAsync` gọi lại validation trong transaction |
| Đã có serial/lô/phiếu/SKU/NCC/trạng thái | Đúng: `InventoryDevice` có `DeviceCode`, `BatchCode`, `StockImportId`, `ProductId`, `Supplier`, `Status` |
| Serial unique, tối đa120 | Đúng: index `ux_inventory_device_code`; không có counter hoặc sequence riêng cho SKU+lô |
| Form yêu cầu serial tay | Đúng với cả `ImportDialog` và `AddDeviceDialog`; mã lô hiện tùy chọn, chưa có Quantity |
| Excel3sheet | Đúng: `Danh_Muc`, `San_Pham`, `Nhap_Kho_Serial`, mỗi dòng serial =1thiết bị |
| Preview, transaction, hash chống lặp | Đúng; confirm kiểm `WorkbookHash` dưới advisory lock; hash không có unique index riêng vì nhiều phiếu chung một workbook |
| Có filter batch | Có ở `GET products/{id}/devices`: so sánh BatchCode chính xác; chưa có khoảng ngày/NCC/sort tùy chọn |
| Có quản lý lô/analytics riêng | Chưa có API hoặc tab; không có InventoryBatch entity |

Nguồn chính: [Controller](../../src/FarmMonitoring.Api/Controllers/Equipment/InventoryController.cs), [contract/repository interface](../../src/FarmMonitoring.Application/Features/Equipment/Interfaces/IInventoryRepository.cs), [repository](../../src/FarmMonitoring.Infrastructure/Repositories/Equipment/InventoryRepository.cs), [workbook repository](../../src/FarmMonitoring.Infrastructure/Repositories/Equipment/InventoryRepository.Workbook.cs), [entity](../../src/FarmMonitoring.Domain/Entities/Equipment/InventoryDevice.cs), [mapping](../../src/FarmMonitoring.Infrastructure/Persistence/Configurations/Equipment/InventoryConfiguration.cs), [parser/template](../../src/FarmMonitoring.Api/Contracts/InventoryThreeSheetWorkbook.cs), [workbook DTO](../../src/FarmMonitoring.Application/Features/Equipment/Contracts/InventoryWorkbookContracts.cs).

## 3. Luồng hiện tại và các điểm phải giữ

### Nhập thủ công

`POST imports` trả envelope có `data` là ID phiếu, không trả trực tiếp range serial. Repository chuẩn hóa SKU bằng trim+uppercase, kiểm SKU mới/cũ, ảnh thật, phép đo, driver lắp đặt/board và firmware binding; không đổi binding khi nhập thêm. PurchasePrice nullable, nguyên VND không âm, tối đa18chữ số. BatchCode/Supplier/Note lần lượt giới hạn120/200/1000; batch chưa chuẩn hóa. Ngày nhập trống dùng ngày Việt Nam hiện tại, không nhận ngày tương lai.

Trong một transaction: khóa firmware catalog → khóa SKU hiện có → kiểm lại dữ liệu → tạo SKU nếu mới → tạo StockImport → mỗi device có StockMovement Available → cấp phần bổ sung lắp đặt đang chờ qua `RentalStock.GrantInstallationSupplementsAsync` → commit. Lỗi unique được chuyển thành conflict; không commit SKU riêng trước phiếu. Giữ ảnh/thông số/driver và các FK Restrict.

### Excel

File.xlsx tối đa1,5MB; ZIP tối đa550entries/16MiB bung nén, chặn macro. Đúng3sheet, đúng tiêu đề, tối đa500dòng/sheet. Cột code phải text, chặn formula ngoài formula phép đo do template tạo. Cho phép workbook cũ thiếu cột K FirmwareDriverId; ảnh PNG/JPEG ở cột D. Không lấy ảnh từ URL ngoài.

Confirm: transaction → lock `(47344,1)` → lock firmware `7040501` → tìm phiếu theo hash → khóa các SKU → validate lại toàn workbook → tạo danh mục/SKU/phiếu/device/movement → cấp bổ sung → commit. Cùng hash đã thành công trả phiếu cũ với `AlreadyImported=true`. Mã phiếu có unique index và cùng phiếu phải cùng ngày nhập. Một workbook tạo nhiều StockImport theo ReceiptCode. Không bỏ các ràng buộc này khi thêm Quantity.

Preview hiện trả categories/products/serials, issues theo sheet/dòng/cột, TotalDevices/ValidDevices/TotalPurchaseValue. Chưa đếm tổng SKU/lô/phiếu. Serial cũ được giữ nguyên, không trim/đổi case âm thầm. V1 đã có đối chiếu duplicate trong file và DB.

### Đọc kho và giao diện

Products trả mảng tổng hợp SKU; danh sách thiết bị server pagination1–100, mặc định20, orderId; History có tìm serial dạng Contains, không phải API chi tiết một thiết bị theo ID. Receipt lấy devices của phiếu (giới hạn nhập hiện tại làm kích thước hữu hạn). Danh sách lô mới phải có DTO riêng, không mở rộng trả entity graph.

[InventoryPage](../../../FrontEnd/src/pages/app/InventoryPage.jsx) có hai tab tồn kho/lịch sử và route chi tiết SKU. [InventoryManagement](../../../FrontEnd/src/components/app/InventoryManagement.jsx) chứa hai dialog khác nhau, status actions, lọc batch/date và lịch sử serial. Cần sửa cả hai điểm nhập, không chỉ màn hình tổng. [InventoryWorkbookImport](../../../FrontEnd/src/components/app/InventoryWorkbookImport.jsx) đã có giữ file sau lỗi, preview, confirm, số phiếu và nút chống submit khi busy. `api.request` chỉ tự retry xác thực401, không có tự retry transport để cấp thêm serial. Khi mất response nhập thủ công, UI phải hướng dẫn kiểm tra lịch sử trước khi nhập lại.

## 4. Giữ hàng, trạng thái, triển khai và nguồn lỗi

[RentalStock](../../src/FarmMonitoring.Infrastructure/Repositories/Rentals/RentalStock.cs) tính physical Available trừ hold số lượng theo SKU, bù phần serial chính/dự phòng/lỗi đã được phân bổ. Không được viết lại công thức này trong báo cáo lô. Hold chưa chọn serial không có BatchCode: chỉ hiển thị `HeldQuantity`/khả dụng cấp SKU. Với serial đã chọn, có thể đếm theo InventoryDeviceId/InstallationStockSerial nhưng không cộng lại với toàn bộ hold SKU.

Năm trạng thái thật: Available, Damaged, Retired, Issued, WaitingRepair. Các nhóm này phải loại trừ nhau và cộng đúng TotalImported. Tổng Damaged đang trả trong StockProduct gộp cả WaitingRepair; DTO mới cần tách rõ. `Issued` được đặt ngay khi Admin duyệt xuất và job chuyển READY_TO_TRAVEL, trước khi đến vườn. Vì thế cần nhãn **Đã xuất kho** và chỉ số con **Đang triển khai có liên kết hiện hành**, không đổi nghĩa enum.

Vị trí: `InventoryDevice.Id → InstallationStockSerial.InventoryDeviceId → InstallationDeviceSetup.StockSerialId → FarmId/ZoneId`, kiểm setup/serial chưa ReleasedAt và FieldUnavailableAt, xác nhận gán/thực địa. Không có chứng cứ hiện hành thì hiện chưa xác định/chưa gán; không lấy farm từ lần cũ làm hiện tại. Farm-scope UAV/gateway có ZoneId null là hợp lệ.

| Nguồn | Bằng chứng và giới hạn |
|---|---|
| StockMovement | Có FK device; status Damaged/WaitingRepair là bằng chứng lỗi, Available sau kiểm tra đạt không xóa lịch sử; Retired riêng không chứng minh từng lỗi |
| InstallationDeviceFault | FK StockSerialId → InventoryDeviceId; thao tác báo lỗi tạo fault và movement Damaged, đồng thời release setup; hai dòng này không được đếm hai lần |
| DeviceIncident | Nhánh mới có InstallationSetupId, ánh xạ chắc chắn về serial; OPEN/RESOLVED. Legacy RentalDeviceAssignment/DeviceCode không mặc nhiên là serial kho |
| ServiceJob/Report | REPAIR liên kết IncidentId dùng để xem sửa chữa; approve report đóng job và resolve incident. MAINTENANCE định kỳ tự nó không là sự cố |
| ServiceDeviceReplacement | Giữ Old/NewAssignment và mã thiết bị legacy; không nối tùy tiện theo tên hoặc prefix. Chỉ quy về kho khi có chuỗi FK/ánh xạ có thể xác minh |

Nguồn đã đọc thêm: InstallationStockRepository; InstallationFieldRepository.Devices; InstallationFieldWork/InstallationStockReport; DeviceIncidentRepository; ReportableRentalEquipment; ServiceReportRepository; ServiceReplacementRepository; RentalStockHold. Một sensor node có thể mang nhiều cảm biến/serial nên không quy mọi incident của node cho tất cả serial.

Đề xuất analytics: tập thiết bị đầu vào theo ngày nhập/SKU/batch/NCC; numerator và denominator dùng cùng tập. `CurrentFaulty` = thiết bị chưa Retired có trạng thái Damaged/WaitingRepair hoặc incident OPEN ánh xạ chắc chắn. `EverFaulty` = DISTINCT device có bằng chứng hiện tại hoặc lịch sử thuộc các nguồn trên. Thiết bị sửa xong không còn lỗi hiện tại nhưng vẫn EverFaulty. Incident cũ không ánh xạ được phải báo giới hạn/đếm unresolved riêng, không gán giả vào lô hoặc nhà cung cấp.

Các metric lỗi có thể giao với nhóm trạng thái Issued; không trình bày chúng như các nhóm trạng thái cộng tổng. Tỷ lệ trả cả numerator, denominator và percent; mẫu số0 cho0% kèm total0. NCC trống là nhóm riêng, không ghi giả vào DB. Một lô nhiều NCC trả danh sách NCC cùng số lượng/giá trị; tỷ lệ NCC tính tổng DISTINCT device, không AVG tỷ lệ lô.

## 5. Thiết kế đề xuất — chưa triển khai

### 5.1 Cấp serial

So sánh: (A) MAX hậu tố số dưới lock chung, không migration counter, nhưng phụ thuộc quét lịch sử mỗi lần và việc giữ đủ rows; (B) counter bền vững theo ProductId+BatchKey, khởi tạo từ dữ liệu hiện có và dùng cùng transaction. **Đề xuất B**, phục vụ không tái sử dụng khi thanh lý/biến động và truy xuất rõ khóa lô. Không cần entity InventoryBatch chứa bản sao tổng lượng/NCC.

- Khóa lô canonical: trim khoảng trắng đầu/cuối và uppercase nhất quán. Đề xuất lấy biểu thức PostgreSQL `NULLIF(UPPER(BTRIM("BatchCode")), '')` làm chuẩn để migration, lookup và query dùng cùng semantics; chặn control characters với dữ liệu mới. Không sửa giá trị BatchCode hoặc DeviceCode cũ. Có thể thêm BatchKey computed/stored để index và nhóm legacy cùng quy tắc; null hiện **Chưa có mã lô**.
- Counter `InventorySerialCounter`: ProductId FK Restrict + BatchKey làm composite key, Prefix unique, LastSequence bigint không âm. Prefix = SKU canonical + `-` + BatchKey + `-`; không parse SKU/lô bằng Split(serial).
- Khởi tạo lấy MAX **số** của suffix khi exact prefix khớp, suffix toàn ASCII digits dương, dựa trên ProductId/BatchKey đã biết; gồm Retired. Giới hạn cast/overflow phải kiểm trước. Serial không đúng mẫu vẫn giữ nguyên, không ép thành sequence. Prefix ambiguous giữa hai cặp khác nhau phải được phát hiện; migration không tự sửa dữ liệu. Chỉ seed các cặp xác định được; khi cấp cho cặp ambiguous trả conflict yêu cầu chọn mã không mơ hồ. Không chọn ngẫu nhiên một owner cho prefix.
- D4 chỉ padding tối thiểu:9999→10000; trước ghi kiểm `prefix.Length + formattedSuffix.Length <=120`. SKU64+lô120 không mặc nhiên hợp lệ cho serial120. Không cắt chuỗi, hash rút gọn hoặc quay vòng.
- Legacy serial trùng chính xác candidate vẫn là serial đã chiếm: không tái sử dụng. Tiến high-water dưới lock qua số đã dùng; không ghi đè. Prefix đã thuộc cặp khác phải trả conflict, không lặng lẽ chia sequence giữa hai lô.
- Cả manual auto và Excel v2 dùng chung `InventorySerialAllocator` và `AddReceivedDevice`; không cấp trong preview. Chỉ trả serial sau commit, số mới reserve trong transaction rollback chưa được công bố là serial đã cấp. Không cần burn sequence bằng transaction ngoài.

Thứ tự lock dự kiến cho mọi thao tác nhập: **transaction → import advisory `(47344,1)` → firmware `7040501` → SKU rows theo Id tăng → counter rows theo khóa tăng → save/cấp bổ sung → commit**. Thủ công hiện chưa có47344: phải lấy lock này trước firmware khi nối allocator, tránh vòng manual giữ firmware chờ import/workbook giữ import chờ firmware. Không đưa lock FlightReservation vào đường nhập; các luồng cập nhật driver và installation giữ thứ tự hiện hữu. Rà soát mọi caller trước Phase1; unique DeviceCode là hàng rào cuối, rollback tất cả khi conflict/validation/DB lỗi.

### 5.2 API thủ công và tương thích từng phase

Giữ route và response `data=receiptId` để client đang chạy không hỏng. Đề xuất thêm `Quantity` cấp request; nhánh auto nhận đúng1 entry SKU với BatchCode bắt buộc, Quantity integer1–500, DeviceCode trống/không có. Nếu vừa yêu cầu auto vừa cung cấp serial thì trả validation, không bỏ qua serial của caller. Tiếp tục đọc receipt bằng GET imports/{id} để lấy đủ danh sách mã/giá trị đã cấp.

Trong thời gian triển khai lệch Backend/Frontend, legacy request không có Quantity nhưng có một DeviceCode vẫn xử lý theo hợp đồng cũ, đánh dấu deprecated trong docs; không mở legacy lên500entry ngoài ý muốn. New UI chỉ gửi auto. Phase1 phải thay test ManualReceiptAcceptsExactlyOneDevice bằng coverage Quantity/new-mode và giữ kiểm tương thích legacy riêng. Nếu quyết định cắt hẳn legacy, phải triển khai đồng bộ UI và API theo rollout đã duyệt, không âm thầm khiến màn cũ lỗi giữa Phase1/2.

### 5.3 Workbook

V2 giữ3sheet; dùng `Nhap_Kho` với cột **Mã phiếu nhập, SKU, Mã lô, Số lượng, Giá nhập, Nhà cung cấp, Ngày nhập, Ghi chú**. Thêm workbook property version2; V1 nhận sheet `Nhap_Kho_Serial` và headers cũ, không có property vẫn nhận là legacy1. Tên sheet/header/version không nhất quán hoặc chứa cả hai sheet nhập thì từ chối. Không thêm sheet thứ4 chỉ để version.

Một dòng v2 mở rộng Quantity, cả file tổng1–500device;500dòng không đồng nghĩa được500×500thiết bị. Giữ các giới hạn zip/ảnh/row/size/formula, catalog/driver/binding, nhiều receipt, cùng receipt cùng ngày, giá nguyên và hash. Preview v2 trả formatVersion, lines với Quantity/prefix mô tả, totals SKU/batch composite/receipt/devices/giá trị và lỗi dòng; không trả range như thể đã reserve. V1 vẫn trả/giữ serial khách đưa. Confirm v1 cũng phối hợp lock/counter khi serial nhập tay chiếm số của prefix đã biết, không làm allocator dùng lại số đó.

### 5.4 Quản lý lô và chất lượng

API đề xuất dưới cùng policy ManageUsers và envelope hiện có:

| API | Nội dung |
|---|---|
| GET batches | PageQuery + productId/batch/supplier/dateFrom/dateTo/status/search/sort; summary theo ProductId+BatchKey |
| GET batches/detail | productId và batchCode canonical, cờ unbatched rõ ràng cho dữ liệu cũ; metadata SKU, NCC, totals |
| GET batches/devices | Cùng identity và filters, pagination; mỗi row serial, trạng thái, vị trí/coverage |
| GET batches/imports | Các phiếu của batch phân trang, quantity/value chỉ phần thuộc batch; không nhân tổng cả phiếu có nhiều lô |
| GET analytics/batches | Tỷ lệ hiện tại/lịch sử và counts trên cohort đã lọc, sort allowlist |
| GET analytics/suppliers | Nhóm NCC, số SKU và lô DISTINCT composite, weighted ratio đúng |

Giữ route products/{id}/devices; bổ sung supplier/date range/sort theo allowlist không SQL-string tùy ý. Lịch sử thiết bị nên thêm filter exact InventoryDeviceId cho History hoặc endpoint thiết bị, tránh Contains(serial) làm lẫn serial0001/00010. Không đổi meaning search cũ. DTO riêng không trả nội dung ảnh trong mỗi row, dùng ProductImage hiện có. Collection lịch sử/sự cố/receipt lớn phân trang thay vì Include toàn graph.

EF `AsNoTracking`, filter trước aggregate, Count/Sum/EXISTS ở PostgreSQL; union nguồn lỗi theo deviceId rồi DISTINCT trước join. Không ToList toàn inventory để nhóm. Dự kiến index `(ProductId,BatchKey,ImportDate,Id)` và index phục vụ Supplier/ImportDate chỉ sau EXPLAIN trên dữ liệu test; giữ `(ProductId,Status)` và unique DeviceCode. Tránh dựng nhiều index tương tự không có bằng chứng.

Giá nhập hiện nullable: tổng đã biết phải có `UnknownPriceCount`, không gọi thiếu giá là0đ. Tổng VND tính decimal/SQL numeric. Giá tối đa18chữ số và Quantity500 vượt JS safe integer; Phase2/3/6 phải dùng chuỗi tiền chính xác/BigInt khi tính và hiển thị, kiểm JSON binding decimal-string hoặc DTO money string bổ sung trước khi đổi FE; không giảm giới hạn giá cũ để né lỗi.

### 5.5 Frontend

Tái dùng dialog, DataTable, pagination, api.request, format tiền và Recharts đã có; không thêm thư viện. Cả hai form dùng Quantity mặc định1, required min1/max500/step1; required BatchCode, hướng dẫn YYYYMMDD-NN nhưng không regex ép định dạng; giữ mọi metadata SKU/ảnh/driver/board. Bỏ serial input ở nhánh auto, chỉ hiển thị format dự kiến, tổng lượng/đơn giá/tổng tiền và kết quả từ GET receipt. Giữ form khi lỗi; khóa submit/đóng khi request pending.

Thêm tab lô và chất lượng vào InventoryPage. Chi tiết lô có URL mở trực tiếp chứa productId+batchCode được encode; unbatched dùng flag riêng, không dùng chuỗi nhãn làm identity. Link mã lô ở device/receipt/batch/analytics; serial mở đúng lịch sử thiết bị. URL giữ filter/page để Back không mất ngữ cảnh. Biểu đồ chỉ minh họa bảng tỷ lệ, có counts/label/empty/error/loading và thông tin giới hạn dữ liệu, không dùng biểu đồ thay bảng. Kiểm Edge1440/768/390 ở các phase thay UI.

## 6. Baseline

Kết quả chạy mới ngày 08/12/2026; không lấy kết quả Phase14 cũ làm kết quả Phase0.

| Kiểm tra | Kết quả thực tế | Bằng chứng trong thư mục backup |
|---|---|---|
| Backend restore + Release build solution | PASS, 0 warning / 0 error | `backend.log` |
| Toàn bộ Backend unit tests | 399 passed, 0 failed, 0 skipped | `backend-unit.trx` |
| Integration inventory/driver/installation/maintenance/rental | 71 passed, 0 failed, 0 skipped | `backend-integration.trx` |
| EF pending model changes | Exit 0, không có thay đổi model so với migration cuối | `ef-model.log` |
| Frontend lint | Exit 0; 91 warning có sẵn, không sửa ngoài phạm vi | `frontend-lint.log` |
| Frontend Node tests | 132 passed, 0 failed, 0 skipped | `frontend-node.log` |
| Frontend component tests | 58 file, 354 passed | `frontend-components.log` |
| Frontend production build, môi trường test cô lập | PASS, exit 0 | `frontend-build-isolated.log` |

Lần build Frontend đầu bị guard của Vite chặn vì agent đặt `SMARTFARM_AUTOMATED_TEST=1` nhưng thiếu URL API loopback kiểm thử. Đây là lỗi thiết lập lệnh chạy, không phải regression mã nguồn. Đã chạy lại với `E2E_API_URL=http://127.0.0.1:5189`, `VITE_API_PROXY_TARGET=http://127.0.0.1:5189`, bỏ `VITE_API_BASE_URL` trong process; build thành công. Giữ cả log/exit code lần đầu (`frontend-build.log`, exit 1) để truy vết. Không sửa `.env` hay Vite config.

Integration log có cảnh báo TestServer về request-size feature và lỗi worker truy vấn bảng trước khi fixture tạo schema (`consultations`, `installation_test_attempts`); kết quả TRX của 71 test vẫn PASS. Không kết luận log hoàn toàn sạch, không sửa lifecycle test ngoài scope. Component test có cảnh báo canvas của jsdom; lint và build cũng có warning hiện hữu. Chưa chạy toàn bộ integration suite, browser/E2E, kiểm tra tải lớn hoặc census dữ liệu production trong Phase0. Các giới hạn này được đưa vào Phase7; chưa có code mới để chứng minh các yêu cầu Quantity/serial/lô hoạt động.

Lệnh Backend:

```powershell
./scripts/Test-Postgres.ps1 -PostgresBin 'D:\IDECode\PostgreSQL\18\bin' -Configuration Release -Filter 'FullyQualifiedName~FarmMonitoring.UnitTests|FullyQualifiedName~InventoryApiTests|FullyQualifiedName~InventoryFirmwareDriverTests|FullyQualifiedName~PaidInstallationWorkflowTests|FullyQualifiedName~ServiceReplacementTests|FullyQualifiedName~DeviceIncidentTests|FullyQualifiedName~RentalEntitlementTests' -LogName 'inventory-phase0-20261208.log'
dotnet ef migrations has-pending-model-changes --configuration Release --no-build --project src/FarmMonitoring.Infrastructure --startup-project src/FarmMonitoring.Api --context AppDbContext
```

Runner restore/build solution rồi chạy toàn Unit + Integration liên quan trên PostgreSQL18 tạm. EF dùng connection giả loopbackport1. Test tự chặn SMTP nghiệp vụ, dùng fake/TestMailbox. Không chạy migration hoặc fixture vào DB của người dùng.

Frontend: `npm run lint`, `node --test tests/*.test.js`, `npx --no-install vitest run --config vitest.config.js --pool=forks --maxWorkers=1`, `npm run build`. CI dùng npm test/vmThreads; dùng forks ở Windows theo vấn đề runner đã ghi nhận trước, không đổi file cấu hình/assertion/test discovery. Không npm ci lại vì lock và dependency vừa đồng bộ ở lượt dọn workspace. Không chạy E2E với API đang phục vụ người dùng.

## 7. Rủi ro và giới hạn đã xác định

1. Prefix không đơn ánh: SKU `A-B` +lô `C` và SKU `A` +lô `B-C` cùng prefix. Cần explicit conflict thay vì giả an toàn chỉ bởi counter perpair.
2. BatchCode hiện tùy chọn/chưa canonical; migration giữ dữ liệu gốc, không tạo lô giả. Cần fixture cho case/space, null, dài, Unicode và ambiguous prefix. Chưa census dữ liệu production/staging để quyết định các batch cần người vận hành xem lại.
3. `Issued` và hold không thể dùng thẳng làm đang triển khai/khả dụng theo lô. Phải dùng source và label đã nêu, không tự cấp lại hold.
4. Một lịch sử incident legacy có thể không quy được về stock serial; report ghi coverage, không đoán theo node ID hoặc tên.
5. Cùng batch nhiều NCC, nhiều phiếu phải nhóm đúng; không lấy FirstOrDefault supplier, không sum lặp cả receipt.
6. Workbook hash chỉ chống xác nhận lại file giống byte; mã phiếu unique là hàng rào cho file lưu lại khác byte cùng mã. Đổi cả mã phiếu lẫn bytes là yêu cầu nhập khác; không hứa semantic dedup tùy ý.
7. Manual chưa có idempotency key; sau mất response phải kiểm tra phiếu trước retry. Không tự thêm cơ chế thanh toán/thuê hoặc API ngoài scope để giải quyết việc này.
8. Có giới hạn18chữ số giá nhập lớn hơn số nguyên an toàn JavaScript; cần contract tiền chính xác cho tính tổng mới.
9. Source mới nhất remote Frontend có2commit không liên quan chưa ghép. Giữ baseline local rõ ràng và không sửa nhánh ngoài BackEnd/FrontEnd.

## 8. Handover

Kế hoạch từng phase và file: [implementation plan](../superpowers/plans/2026-12-08-inventory-batches.md). Tiến độ/gate: [INVENTORY_IMPLEMENTATION_PROGRESS](INVENTORY_IMPLEMENTATION_PROGRESS.md). Phase0 không thay business logic nên chỉ ghi đề xuất; chưa ghi các chức năng tương lai thành IMPLEMENTED trong MF01-UC-006/API. Phase1 trở đi phải cập nhật các tài liệu nghiệp vụ này cùng code.
