# SmartFarm · Task 1.0 · Kiểm toán nhập kho ngày 14/12/2026

**Phạm vi** — Nhập kho, SKU, lô, mã tài sản và truy vết. Đây là kết quả kiểm toán và đề xuất để duyệt. Không thay đổi đặc tả MF01, dữ liệu, code, API hay quy trình. “Phase 2” trong tài liệu ngày 08/12 là giao diện nhập kho của kế hoạch cũ, khác Phase 2 của kế hoạch mới.

## Mốc và bằng chứng

HEAD local khớp git ls-remote trên cả bốn nhánh. BackEnd ef95cdf và FrontEnd dd65d54 sạch trước audit. pi 18d7f5f ở RaspberryPi có .env.example đã sửa. ESP6288 7f18f77 có hai file .vscode, include/Secrets.example.h và littlefs_blank.bin ngoài phạm vi. Giữ nguyên tất cả.

Đọc graph.json và GRAPH_REPORT.md trong graphify-out/{BackEnd,FrontEnd,pi,ESP6288} tại workspace. Nhóm FE 23 nối InventoryManagement với catalog phần cứng, ảnh, driver và Excel. Nhóm BE 54, 76, 119 định vị thiết bị, import workbook và controller. Đối chiếu source bên dưới. Liên kết liên hệ thống dựa trên contract và source, đồ thị tĩnh không chứng minh được hành vi qua HTTP.

### Vì sao tài liệu và giao diện lệch nhau

| Dấu vết kiểm tra | Kết luận |
|---|---|
| BackEnd 0386685 chứa Inventory Phase 2 report và implementation quantity, 86830a2 cập nhật shard | Phần server và báo cáo có trong lịch sử Backend. |
| [Báo cáo cũ](INVENTORY_PHASE_2_REPORT.md) dòng 3, 15, 25–32 và backups/inventory-phase2-20261208/scope-check.json | Báo cáo ghi không commit/push. Ở HEAD FE 98819d0, InventoryManagement.jsx thay đổi, InventoryImportForm.jsx và tests/inventory-quantity.test.jsx là file mới. E2E quantity nằm trong danh sách thay đổi. Log và ảnh là bằng chứng lịch sử, không phải kết quả của HEAD hiện tại. |
| git grep ở 98819d0 và 9762b4f^ trong src/components/app/InventoryManagement.jsx | Cả hai bản Git đều gửi entries một phần tử có deviceCode tại dòng 92 và 196/197. Bản cha ngay trước refactor đã yêu cầu serial. |
| 9762b4f tách hai dialog sang features/inventory. Kiểm tra HEAD, git log --all --reflog theo đường dẫn và nội dung, stash, fsck, checkout phụ, backup | Không thấy commit hay file nguồn form và test quantity có thể phục hồi trực tiếp. Không có stash hoặc commit rời khả dụng. Blob rời tìm thấy chứa thông tin test, không phải form. Không loại trừ clone khác hoặc lịch sử IDE ngoài phạm vi. |

Kết luận có cơ sở nhất là triển khai giao diện ở working tree cũ chưa được đưa vào lịch sử FrontEnd đang có. Không xác định được thời điểm mất file hay người thực hiện. Không đủ bằng chứng kết luận merge hoặc refactor xóa tính năng. Không cherry-pick Backend sang FE. Có thể dùng lại tiêu chí và ca kiểm thử cũ, giữ form metadata, thành phần ảnh, catalog, API client và bảng phiếu hiện tại. Nếu tìm lại bản cũ, so sánh từng phần và chuyển hook vào feature hiện hành.

Đối chiếu [tiến độ](INVENTORY_IMPLEMENTATION_PROGRESS.md), [audit](INVENTORY_PHASE_0_AUDIT.md), [server](INVENTORY_PHASE_1_REPORT.md), [giao diện](INVENTORY_PHASE_2_REPORT.md), [API](../api/API.md) dòng 1812–1837, [quy tắc](../business/BUSINESS_RULES.md) dòng 68, [MF01 UC-006](../business/MF01_BUSINESS_WORKFLOWS.md#uc-006) và [database](../architecture/DATABASE.md) dòng 1283. Các mô tả FE đã hoàn tất không phản ánh dd65d54. Giữ làm lịch sử, cập nhật đặc tả cùng thay đổi được duyệt.

## Luồng hiện tại

~~~mermaid
flowchart TD
  A[Admin có ManageUsers] --> B{Đường nhập}
  B --> C[Nhập kho SKU mới hoặc đã có]
  B --> D[Chi tiết SKU - Nhập thêm thiết bị]
  C --> E[Nhập một DeviceCode]
  D --> E
  E --> F[POST imports]
  Q[Client API gửi quantity và lô] --> F
  F --> G[Transaction và khóa nhập - kiểm tra SKU và firmware]
  G --> H{Có quantity}
  H -->|Có| I[Cấp mã theo SKU và lô]
  H -->|Không| J[Kiểm tra mã thủ công]
  I --> K[Phiếu + thiết bị + biến động]
  J --> K
  B --> L[Excel ba sheet - preview]
  L --> M[Xác nhận - khóa - kiểm tra hash và dữ liệu lại]
  M -->|Đã nhập| N[Trả phiếu cũ]
  M -->|Mới| K
  K --> O[Cập nhật counter và cấp bổ sung hợp lệ - commit]
  O --> P[Trả ID phiếu hoặc danh sách phiếu Excel]
~~~

Nếu lỗi trước commit, transaction không lưu một phần. Preview không giữ chỗ. Nhập kho có thể cấp bổ sung cho nhu cầu đủ điều kiện qua GrantInstallationSupplementsAsync. Không đồng nghĩa với bàn giao vật lý, đăng ký Gateway hay cấp quyền vận hành.

| Chức năng | Backend | Frontend thực tế |
|---|---|---|
| Nhập tự sinh | POST /api/admin/inventory/imports, quantity cấp request 1–500, một entry, batchCode bắt buộc, bỏ deviceCode. Trả HTTP 200 với data là ID | InventoryImportDialog.jsx:48–53,105 và AddDeviceDialog.jsx:47–51 đều bắt nhập một mã. Không gửi quantity |
| Mã sẵn có | Không quantity thì một mã dài tối đa 120, không ký tự điều khiển hay khoảng trắng hai đầu. Lô tùy chọn. Controller giới hạn một entry dù repository hỗ trợ nhiều dòng | Hai form có cách xử lý lỗi khác nhau. AddDeviceDialog còn tìm trong 100 dòng lịch sử khi lỗi 400 không chi tiết. Không có danh sách quét |
| SKU | SKU mới cần metadata và ảnh. SKU cũ giữ binding. Tạo JSON suy ra SENSOR theo driver hoặc SENSOR_GATEWAY theo board, còn lại null. Không có trường category và deploymentRole trực tiếp trong StockEntry | SKU cũ đã có chọn và kế thừa. HardwareProfileField, FirmwareDriverField và EditInventoryType có thể dùng lại. Không thể chọn UAV_GATEWAY trực tiếp trong form nhập JSON hiện tại. Gán qua cập nhật SKU hoặc workbook hợp lệ |
| Excel | Danh_Muc, San_Pham, Nhap_Kho_Serial, tối đa 500 dòng dữ liệu mỗi sheet, một serial mỗi dòng, nhóm theo mã phiếu. SHA256 theo byte tệp, xác nhận kiểm tra lại, trả AlreadyImported khi trùng hash | InventoryWorkbookImport có template, preview và xác nhận. Giữ header cũ và FirmwareDriverId. File sửa dù cùng nội dung nghiệp vụ có thể có hash khác |
| Tiền và kết quả | decimal và numeric(18,0), 0–999999999999999999 VND nguyên. GET imports/{id} đọc số lượng, tổng và thiết bị đã commit. Không giá nào thì null, có giá thì chỉ cộng giá đã biết | Cả hai dùng Number(price), có nguy cơ làm tròn trên 2^53−1. Đã có màn lịch sử và chi tiết, chưa nối ngay kết quả POST với phiếu như mô tả cũ |
| Tồn và lô | Products dùng RentalStock.Balances. Hỏng và chờ sửa đang gộp. DevicesAsync lọc BatchCode chính xác trong SKU, allocator dùng batch_key | InventoryPage và InventoryManagement có tồn, chi tiết SKU, phiếu và lịch sử thiết bị. Không có tổng hợp lô chuẩn hóa. total trừ available không phải số đã xuất |

## Quan hệ thực tế và điểm tác động

~~~mermaid
erDiagram
  InventoryCategory o|--o{ InventoryDeviceType : classifies
  InventoryDeviceType ||--o{ InventoryDevice : ProductId
  InventoryDeviceType ||--o{ InventorySerialCounter : ProductId
  StockImport ||--o{ InventoryDevice : StockImportId
  InventoryDevice ||--o{ StockMovement : DeviceId
  InventoryDevice ||--o{ InstallationStockSerial : InventoryDeviceId
  InstallationStockSerial ||--o{ InstallationDeviceSetup : StockSerialId
~~~

Sơ đồ rút gọn. StockImportId trên bản ghi nhập là FK bắt buộc. Lô là chiều truy vấn (ProductId, batch_key), không phải FK tới counter. Một lô có thể nhiều phiếu và nhiều nhà cung cấp. Một phiếu Excel có thể nhiều SKU. BatchCode cũ trống giữ riêng là chưa có lô. Không suy diễn mã hãng từ DeviceCode hoặc tự điền lô.

- InventoryConfiguration.cs:42–79 đặt unique DeviceCode, SKU, prefix và mã phiếu. WorkbookHash có index, chống lặp Excel dựa vào khóa và tra cứu. Counter khóa chính ProductId + BatchKey. Migration 20261208054005_InventoryQuantitySerials tạo cột sinh UPPER(BTRIM(...)), index và khởi tạo mốc số lịch sử. Giữ 20261205115333_InventoryFirmwareDriver và 20261206145950_B944InventoryThreeSheet.
- InventoryController.cs:15,72–99, IInventoryRepository.cs:7–12, InventoryRepository.cs:215–348, InventorySerialAllocator.cs và InventoryRepository.Workbook.cs:21–85. Giữ khóa giao dịch chung (47344,1), thứ tự khóa firmware và SKU, kiểm tra lại, counter, tiền tố mơ hồ, D4 tối thiểu, giới hạn 120, chống tràn và ObserveLegacyAsync. Mã đã thu hồi không quay vòng. Không có khóa yêu cầu bền vững trên JSON. Hai lần auto giống nhau vẫn có thể nhận hai dải mã hợp lệ.
- RentalStock.cs:17 trở đi tách lượng vật lý và giữ chỗ. Không có căn cứ phân bổ mọi hold theo lô. InstallationFieldRepository.Devices.cs:27–33 so khớp serial chuẩn hóa hoa với Gateway.SerialNumber, trong khi preview mã kho dùng Ordinal. Mã khác hoa thường có thể gây nhập nhằng khi kết nối. Cần khảo sát và báo xung đột trước khi thay quy tắc unique. Không đổi mã cũ.
- DeviceSetupWizard, đăng ký theo công việc, pi gateway/backend/managed_setup.py, bootstrap.py và ESP6288 src/settings/DeviceSettings.cpp phụ thuộc mapping ổn định. Không dùng ID phiếu, SKU, serial kho, ID Gateway và Node thay nhau. Giữ quyền, ACK, bí mật, queue, hợp đồng, bảo trì và monitoring. Không có lý do đổi protocol.

## Kế hoạch Phase 1 đề xuất, chưa triển khai

### 1.1 — Quyết định định danh trước khi mở thêm chế độ nhập

Giữ Category phân loại, SKU định nghĩa mẫu, InventoryDevice là tài sản, DeviceCode là mã nội bộ duy nhất và ổn định. StockImport chứng minh lần nhập, StockMovement chứng minh thay đổi. Giữ SKU null lịch sử ở chế độ xem, không tự tạo mã. Không thêm bảng Batch chỉ để nhóm báo cáo. Xem lại nếu có thuộc tính độc lập như kiểm định hoặc trạng thái khóa toàn lô.

**Cần duyệt** ý nghĩa của danh sách quét. Đề xuất coi mỗi dòng là mã tài sản nội bộ đã gắn sẵn, giống đường legacy. Nếu nghiệp vụ cần lưu đồng thời serial hãng và mã nội bộ, trường hiện tại không đủ. Khi đó mới cân nhắc cột nullable và ràng buộc có điều kiện theo hãng/model sau kiểm kê. Supplier không đồng nghĩa manufacturer. Không buộc mã hãng toàn cục, không đổi Gateway.SerialNumber. Nghiệm thu bằng bộ mẫu mã cũ, mã chỉ khác hoa thường, lô trống, SKU trùng tiền tố, Gateway đã gắn, thiết bị đã xuất và đã nghỉ.

### 1.2 — Bổ sung an toàn cho API nhập

- Giữ POST imports và data int, GET imports/{id}. Không nới điều kiện entries của legacy vì InventoryApiTests khóa hợp đồng này. Đề xuất trường serials tùy chọn tách biệt với quantity và entries[0].deviceCode. Chỉ một SKU và một mode. Dùng số dòng hợp lệ làm số lượng, từ chối dòng rỗng, trùng, sai ký tự, lệch số đếm nếu có, SKU sai và mã có sẵn. Không âm thầm sửa mã. Tái sử dụng PreviewEntriesAsync, transaction và AddReceivedDevice. Giữ auto 1–500. Không thay Excel v1.
- Đề xuất Idempotency-Key cho client mới, giữ client cũ không khóa trong giai đoạn chuyển tiếp. Không dùng hash nội dung làm khóa duy nhất vì hai phiếu giống nhau có thể hợp lệ. Tận dụng khóa nhập hiện tại, kiểm quyền trước tra cứu, tra theo actor + khóa trước kiểm tra trùng SKU/serial và trước tạo tác dụng phụ. Lưu fingerprint chuẩn hóa gồm mode, dữ liệu SKU, ảnh, ngày gửi, từng mã theo thứ tự, tiền nguyên và metadata cùng phiếu. Không đưa giờ server vào hash. Cùng nội dung trả ID cũ, khác trả 409, lỗi rollback cả khóa. Không chạy lại cấp bổ sung khi replay.
- Nếu duyệt, thêm cột khóa và hash nullable trên StockImport cùng unique index có điều kiện theo actor + khóa, ràng buộc cặp giá trị. Migration EF mới cần review SQL, model snapshot, dữ liệu cũ và cạnh tranh. Không tái dụng WorkbookHash. Một lần retry qua ngày vẫn lấy đúng phiếu cũ. Rollback UI trước, bảo toàn cột và khóa để phục hồi. Không cho phép client mới thử lại qua server cũ bỏ qua khóa.
- Điểm sửa dự kiến trong Api/Controllers/Equipment/InventoryController.cs, Application/Features/Equipment/Interfaces/IInventoryRepository.cs, Infrastructure/Repositories/Equipment/InventoryRepository.cs, Domain/Entities/Equipment/InventoryDevice.cs, Persistence/Configurations/Equipment/InventoryConfiguration.cs và tests Equipment. Chỉ mở rộng metadata Category/role nếu duyệt, dùng validation profile sẵn có. Không sao chép allocator.

### 1.3 — Một form dùng chung cho hai điểm vào

Giữ hai lớp mở dialog và một form/hook trong src/features/inventory/components. Nối InventoryImportDialog.jsx và AddDeviceDialog.jsx. SKU hiện có chỉ chọn hoặc khóa SKU rồi nhập thông tin lần nhận. SKU mới mới hiện metadata, ảnh, category nếu API hỗ trợ, thông số, HardwareProfileField, FirmwareDriverField. Giữ Excel riêng. Dùng chuỗi chữ số và BigInt ở UI, decimal BE. Kiểm tra raw response hoặc thêm trường chuỗi song song cho số vượt giới hạn JS. Không thể khôi phục phần đã mất bằng BigInt sau Number.

Giữ draft khi lỗi, chặn submit đang chạy, chỉ hiển thị tiền tố minh họa. Mất phản hồi POST thì dùng lại cùng khóa và payload, không chuyển sang khóa mới khi chưa đối soát. Nếu có ID nhưng GET lỗi thì chỉ tải lại GET. Hiển thị ID, SKU, lô, số lượng, tổng tiền, danh sách mã thực đã commit có phân trang và link lịch sử. Bắt buộc kiểm tra hai điểm vào, giá trống/0/tối đa, 500 thiết bị, lỗi mạng, thay quyền, mobile và serial scanner. Không thay client toàn cục nếu chỉ một use case cần đọc số lớn.

### 1.4 — Truy vấn lô và workspace

Tái sử dụng InventoryPage.jsx, InventoryManagement.jsx, inventoryCatalog.js, bảng và route hiện có. Tổ chức tồn, SKU, lô, phiếu và biến động thành các góc nhìn liên kết qua bộ lọc. Đề xuất GET batches phân trang theo SKU + batch_key, tách mã trống, drill-down nhà cung cấp/ngày/phiếu/thiết bị. Thêm filter chuẩn hóa thay vì âm thầm đổi nghĩa filter cũ. Tách hỏng/chờ sửa/đã xuất/nghỉ dựa vào status thực. Hiện hold chưa gắn serial ở cấp SKU, không trừ toàn bộ hold khỏi từng lô. Giữ nguồn chứng từ gốc. Không suy diễn “trả” chỉ từ trạng thái Available. Xem xét Excel quantity dạng template có phiên bản riêng sau khi đo nhu cầu, không đổi cách hiểu dòng serial cũ.

### 1.5 — Cổng kiểm chứng

1. Chạy nhóm InventoryApiTests, InventoryQuantityTests, InventorySerialMigrationTests, InventoryFirmwareDriverTests trên PostgreSQL 18 tạm với TestMailbox. Thêm replay đồng thời cùng khóa, khác payload/actor, mất ACK, rollback, nhập hợp lệ hai lần khác khóa, trộn auto/manual/Excel và quyền ngoài Admin. Xác nhận số phiếu, mã, biến động, mốc counter và cấp bổ sung đúng một lần.
2. Kiểm tra dữ liệu cũ, lô null, hai SKU chung mã lô, một lô nhiều phiếu, giá hỗn hợp, giới hạn dãy, profile cũ, role Pi, gateway đang gắn và lịch sử. Review migration, snapshot và chỉ áp dụng trên DB tạm. Không chạy toàn suite tự động.
3. Vitest cho form dùng chung và lịch sử, giữ inventory-firmware và inventory-holds. Playwright inventory-catalog, inventory-firmware, b913-hardware-catalog và kịch bản quantity mới ở 1440/768/390. Đối chiếu phiếu thật với giao diện. Cập nhật API, BUSINESS_RULES, MF01 UC-006, DATABASE, handover và Graphify sau khi hoàn tất phase. Cập nhật corpus nếu thêm file.
4. So sánh cùng SKU và số lượng trên cùng môi trường. Hiện form thủ công gửi một mã mỗi POST, nên 20 tài sản cần 20 POST qua đường đó. Mục tiêu một POST, không nhập 20 mã ở chế độ tự sinh, một GET đọc phiếu. Excel đã hỗ trợ nhiều dòng. Đây là so sánh contract, chưa đo lượt nhấn, thời gian, điều hướng hoặc số phê duyệt. Không thay đổi chính sách phê duyệt trong Phase 1.
