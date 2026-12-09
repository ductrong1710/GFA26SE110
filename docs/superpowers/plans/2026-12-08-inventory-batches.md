# Inventory quantity, automatic serials and batches — implementation plan

> Thực thi từng phase trong chat hiện tại theo yêu cầu người dùng. Chỉ bắt đầu phase tiếp theo khi có “Tiếp tục”; không commit/push/merge. Checkbox Phase1–2 đã cập nhật theo báo cáo tương ứng; Phase3–7 chưa thực hiện.

**Goal:** Nhập nhiều thiết bị theo SKU + mã lô, dùng chung allocator cho thủ công/Excel, quản lý lô và chất lượng mà không đổi nghiệp vụ thuê/lắp đặt/driver hiện có.

**Architecture:** Giữ Clean/N-layer; API/DTO thuộc Equipment, transaction và PostgreSQL lock ở Infrastructure, counter entity ở Domain. Tái sử dụng InventoryRepository, AddReceivedDevice, RentalStock và UI kho hiện có. Không thêm thư viện, không sao chép số tồn hoặc NCC vào entity lô tổng hợp.

**Tech stack:** .NET 10, EF Core/PostgreSQL, React/Vite, Recharts; xUnit/PostgreSQL cô lập, Node/Vitest, Playwright harness của repo.

Nguồn: [audit Phase 0](../../development/INVENTORY_PHASE_0_AUDIT.md), [tiến độ và gate](../../development/INVENTORY_IMPLEMENTATION_PROGRESS.md). Thiết kế chi tiết canonical batch, counter/prefix, lock order, legacy compatibility và fault metrics ở mục 5 của audit. Tài liệu này lập thứ tự triển khai và phạm vi file, không công bố API tương lai là đã hoạt động.

## Quy trình chung cho từng phase

1. Đọc progress, AGENTS và diff/status; bảo toàn thay đổi người dùng. Xác minh HEAD so với mốc đã nghiệm thu. Không tự kéo/ghép remote vào working tree đang sửa.
2. Viết test hành vi mới hoặc regression trước, chạy mục tiêu để quan sát thất bại đúng nguyên nhân; triển khai thay đổi nhỏ và chạy lại. Không sửa assertion để giấu regression.
3. Chạy build/test phù hợp bên bị ảnh hưởng; DB tạm, TestMailbox, không ghi DB hay gửi SMTP nghiệp vụ. Browser dùng disposable API; không tác động Backend đang chạy của người dùng.
4. Cập nhật API/business/DB docs khi hợp đồng hoặc nghiệp vụ thực sự đổi; cập nhật progress bằng số test/log/migration thực tế, giới hạn và gate.
5. Kiểm diff/secret/đường dẫn, báo cáo file, dừng. Phase sau không được tự khởi chạy dù build đã đạt.

Đường dẫn dưới đây tính từ BackEnd trừ khi có tiền tố `FrontEnd/` (checkout bên cạnh). Các file ghi “mới” chỉ tạo khi phase tương ứng thực thi.

## Phase 1 — Backend manual quantity và allocator

**File sửa:**

- `src/FarmMonitoring.Api/Controllers/Equipment/InventoryController.cs`
- `src/FarmMonitoring.Application/Features/Equipment/Interfaces/IInventoryRepository.cs`
- `src/FarmMonitoring.Infrastructure/Repositories/Equipment/InventoryRepository.cs`
- `src/FarmMonitoring.Infrastructure/Repositories/Equipment/InventoryRepository.Workbook.cs` — chỉ phối hợp lock/high-water cho v1 hiện hữu, chưa làm Excel v2.
- `src/FarmMonitoring.Domain/Entities/Equipment/InventoryDevice.cs`
- `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Equipment/InventoryConfiguration.cs`
- `src/FarmMonitoring.Infrastructure/Persistence/AppDbContext.cs`
- `tests/FarmMonitoring.IntegrationTests/Equipment/InventoryApiTests.cs`
- `docs/api/API.md`, `docs/business/MF01_BUSINESS_WORKFLOWS.md` (UC-006), `docs/business/BUSINESS_RULES.md`, `docs/architecture/DATABASE.md`.

**File mới dự kiến:** `Domain/Entities/Equipment/InventorySerialCounter.cs`, `Infrastructure/Repositories/Equipment/InventorySerialAllocator.cs` dưới project tương ứng; migration + designer + snapshot do EF tạo tại vị trí migrations hiện hữu; test allocator trong `tests/FarmMonitoring.UnitTests/Equipment/` nếu có logic thuần, test concurrency/rollback trong IntegrationTests/Equipment.

- [x] Thêm Quantity ở request manual mới, integer 1–500, một SKU/entry, BatchCode bắt buộc. Nhánh auto không nhận DeviceCode do khách nhập; nhánh legacy một serial không Quantity tiếp tục hợp lệ trong giai đoạn chuyển FE. Không đổi response receiptId/envelope/policy.
- [x] Canonical batch nhất quán PostgreSQL, lưu khóa nhóm nullable cho legacy; không rewrite serial/batch gốc. Validate tổng chiều dài serial thực tế, control chars và prefix ambiguous. Batch format gợi ý không là regex nghiệp vụ bắt buộc.
- [x] Counter ProductId + BatchKey, Prefix unique, LastSequence bigint; backfill hậu tố số theo metadata và exact prefix, gồm Retired. Kiểm overflow trước cast, không MAX chuỗi/COUNT+1; dữ liệu legacy không xác định không tự nhận ownership prefix.
- [x] Mọi đường nhập cùng thứ tự khóa: import advisory → firmware → SKU tăng dần → counter tăng dần trong một transaction. Kiểm các caller thực tế, không đưa lock ngược vào RentalStock/installation. Preview không cấp serial.
- [x] Allocate block, kiểm unique cuối, tạo SKU/receipt/devices/movements/counter và cấp bổ sung atomically. Khi lỗi rollback toàn bộ, không để SKU rỗng hoặc counter commit riêng. Không tái dùng số đã commit kể cả Retired; vượt 9999 tiếp tục 10000.
- [x] Cập nhật `ManualReceiptAcceptsExactlyOneDevice`: tách yêu cầu auto nhiều thiết bị và legacy một thiết bị; giữ các kiểm trùng/atomic cũ còn đúng.
- [x] Chạy migration trên DB test chứa legacy/null batch/ambiguous prefixes; EF model check, Release build, unit, inventory + driver + rental/installation integration. Phải có concurrency thật hai DbContext/connection PostgreSQL.

**Ảnh hưởng/điều kiện bàn giao:** DB bổ sung counter/khóa/index nhưng không xóa dữ liệu; API thêm nhánh request. FE cũ còn dùng được. Không thay số tồn/hold hay form ở phase này. Nếu không thể giữ tương thích v1 allocator thì xử lý ngay, không đẩy regression sang Phase 3.

## Phase 2 — Frontend manual forms

**File:** `FrontEnd/src/components/app/InventoryManagement.jsx`; các test inventory trong `FrontEnd/tests/` và `FrontEnd/e2e/inventory-catalog.spec.js`; chỉ sửa helper tiền hoặc api DTO khi kiểm thực tế cho thấy cần, không refactor toàn frontend.

- [x] Sửa cả ImportDialog (SKU mới/cũ/locked) và AddDeviceDialog. Quantity mặc định 1, 1–500 integer; BatchCode required; không có serial input trong auto mode.
- [x] Giữ ảnh, measurement/firmware/board, giá, NCC, ngày, ghi chú; chỉ render mẫu prefix, không hứa range trước commit.
- [x] Tổng tiền chính xác ở giới hạn decimal18 hiện có. Kiểm JSON string binding cho decimal đã có trước khi dùng; không giảm giới hạn nghiệp vụ, không dùng Number cho số vượt safe integer.
- [x] POST nhánh Quantity, GET receiptId để hiển thị số lượng/list serial đã commit. Không đổi response cũ. Form giữ dữ liệu khi lỗi; disable pending, xử lý mất response bằng kiểm lịch sử thay vì tự gửi lại.
- [x] Component test quantity/validation/payload/giá/receipt/error/double click; lint, Node/Vitest, build; browser 1440/768/390 trên API tạm cho nhập SKU mới và thêm SKU cũ.

**Ảnh hưởng:** UI chuyển auto; không thay giao diện Excel/batch tabs. Cập nhật mô tả UC-006/API examples nếu cần; không đổi DB.

## Phase 3 — Excel quantity v2

**File:** `src/FarmMonitoring.Api/Contracts/InventoryThreeSheetWorkbook.cs`, `src/FarmMonitoring.Application/Features/Equipment/Contracts/InventoryWorkbookContracts.cs`, `InventoryRepository.Workbook.cs`, allocator Phase 1, `InventoryController.cs` nếu metadata response cần; `FrontEnd/src/components/app/InventoryWorkbookImport.jsx`; inventory unit/integration/component/E2E fixtures; API/MF01/Business Rules docs.

- [ ] V2 giữ ba sheet: Danh_Muc, San_Pham, Nhap_Kho; workbook property version=2. V1 Nhap_Kho_Serial vẫn nhận serial thật. Reject mixed/version mismatch, không bỏ qua serial âm thầm.
- [ ] Cột receipt/SKU/batch/quantity/price/supplier/date/note; giữ catalog, image, firmware metadata, ZIP/formula/type/row/file safeguards. Tổng expanded devices cả file ≤500.
- [ ] Preview không allocate; totals thiết bị, SKU, lô composite, phiếu, giá trị/unknown price; báo lỗi sheet/dòng/cột, không reserve range.
- [ ] Confirm dùng allocator/transaction Phase 1; validate lại DB, hash retry trả phiếu cũ; giữ unique ReceiptCode; nhiều SKU/lô/phiếu/NCC, cùng receipt cùng ngày.
- [ ] V1 explicit serial phải phối hợp high-water và unique constraints, không bị biến thành auto hoặc đổi byte serial cũ.
- [ ] UI template/preview v2 và legacy rõ ràng; số lượng/tổng đúng, giữ file khi lỗi, disable confirm đang chạy hoặc preview lỗi.
- [ ] Test workbook hợp lệ/invalid rollback toàn bộ/hash retry/changed bytes same receipt/legacy/mixed/501 expanded/formula/firmware; Excel↔manual, concurrent imports; build/test BE+FE và browser luồng workbook.

**Ảnh hưởng:** format/preview DTO mới có version và khả năng đọc cũ; không phải migration nhập lại dữ liệu. Giữ policy, limits và mã phiếu.

## Phase 4 — Backend batch queries

**File sửa:** InventoryController, IInventoryRepository, InventoryConfiguration; **file mới dự kiến:** `Infrastructure/Repositories/Equipment/InventoryRepository.Batches.cs`, `Application/Features/Equipment/Contracts/InventoryBatchContracts.cs`, test Equipment tương ứng. Nếu tách interface làm rõ trách nhiệm, giữ DI lifetime hiện tại, không tạo service chỉ để chuyển tiếp.

- [ ] GET batches, batches/detail, batches/devices, batches/imports theo identity ProductId + BatchKey; unbatched flag, không chuỗi nhãn giả. Routes chốt trong API.md lúc triển khai.
- [ ] Filter/search/sort allowlist/pagination 20 default, max100, stable tie-breaker. Supplier/date range/status ở device list; exact InventoryDeviceId filter ở history trong khi giữ Contains search cũ.
- [ ] Tổng nhập/trạng thái/giá trị/NCC nhiều nguồn/phiếu chỉ phần thuộc batch. Null giá trả unknownPriceCount. Không phân bổ quantity hold SKU giả xuống batch.
- [ ] Issued = đã xuất kho; triển khai hiện tại dựa chuỗi FK setup/serial chưa release, farm-scope zone null hợp lệ. Không lấy lịch sử làm vị trí hiện hành.
- [ ] SQL aggregate/filter trước pagination, không N+1/ToList toàn bảng. EXPLAIN ở DB test trước quyết định index bổ sung; migration nếu thực sự cần, không copy entity graph.
- [ ] Test hai SKU cùng batch, nhiều receipt/NCC, unbatched/canonical, tất cả trạng thái, farm release/replacement, filters/sort/paging/empty/auth; build/unit/integration và EF check.

**Ảnh hưởng:** API read mới và index có kiểm chứng, không đổi status transition hoặc RentalStock. Chưa triển khai chất lượng lịch sử của Phase 6.

## Phase 5 — Frontend batches

**File:** `FrontEnd/src/pages/app/InventoryPage.jsx`, InventoryManagement.jsx, InventoryWorkbookImport.jsx nếu receipt link liên quan; component batch/detail mới trong `src/components/app/`; tests và e2e inventory; route registration chỉ khi cấu trúc routing hiện tại yêu cầu.

- [ ] Tab Quản lý lô, query params giữ context/filter/page; URL mở trực tiếp đúng ProductId+batchCode hoặc unbatched.
- [ ] Danh sách, filter, detail, các thẻ status, nhiều NCC, serial phân trang/phiếu/lịch sử chính xác, farm/zone theo dữ liệu API. Không tự tính hold hoặc fault ở client.
- [ ] Link batch từ danh sách device, phiếu, tab batch; serial mở history theo ID. Giữ back/breadcrumb/loading/empty/error/keyboard/mobile.
- [ ] Test điều hướng, same batch different SKU, query encoding, paging/filter, null batch, trạng thái không có vị trí; lint/full FE tests/build/browser 1440/768/390 với disposable API.

**Ảnh hưởng:** UI đọc hợp đồng Phase 4, không tự thêm analytics API hoặc schema.

## Phase 6 — Quality analytics

**File dự kiến:** `InventoryRepository.Analytics.cs`, `InventoryAnalyticsContracts.cs` trong feature Equipment, InventoryController; component chất lượng mới + InventoryPage; unit/integration/FE tests; API/MF01/Business Rules. Đọc các repository Maintenance/Installations để dựng query đúng, không thay nghiệp vụ ghi sự cố.

- [ ] Distinct device từ status/movement/InstallationDeviceFault/incident ánh xạ chắc chắn. Tách CurrentFaulty và EverFaulty; repaired vẫn historical, retirement riêng không là lỗi, MAINTENANCE định kỳ không là lỗi.
- [ ] Không suy diễn legacy DeviceCode/RentalDeviceAssignment thành serial. Trả coverage/giới hạn; unresolved không đẩy vào batch/NCC tùy ý.
- [ ] Cùng cohort theo import date/SKU/batch/NCC cho tử/mẫu; NCC weighted theo thiết bị, không AVG tỷ lệ lô. Nhiều sự cố một device đếm một, denominator0 rõ ràng, không sum metric chồng nhau thành tổng trạng thái.
- [ ] Hai API analytics/batches và analytics/suppliers phân trang, sort allowlist, SQL aggregates; đo query để tránh join nhân bản.
- [ ] UI bảng + Recharts dùng sẵn, drilldown lô, filter/context, counts và diễn giải hiện tại/lịch sử/coverage; không để biểu đồ che dữ liệu thiếu.
- [ ] Test lỗi lặp/đã sửa/retired/periodic/legacy/NCC nhiều lô/tỷ lệ0/giá thiếu; BE+FE build/test/browser, không thay flows bảo trì/thuê/lắp đặt.

## Phase 7 — Final verification

- [ ] Kiểm baseline và toàn bộ diff/source paths; migration nâng cấp DB legacy test, snapshot pending changes, constraints/index/counter và overflow; không dùng DB nghiệp vụ.
- [ ] Chạy restore + Release build + toàn unit/integration qua Test-Postgres; lint/Node/full component/build và Playwright inventory + rental/installation/firmware regression phù hợp.
- [ ] Chạy OpenAPI contract, auth/authz, malicious workbook, forged quantities/serials, concurrency/rollback/manual↔Excel, pagination/query plans. Giữ response envelope/status nghiệp vụ hiện có ngoài thay đổi đã đặc tả.
- [ ] Browser Admin với API thật cô lập ở 1440/768/390; kiểm role không quyền, loading/empty/error, responsive, screenshot; fixture riêng không gọi dịch vụ/mail thật.
- [ ] Hoàn thiện API examples, migration/runbook triển khai tương thích và rollback code trước/ sau migration, MF01 UC-006, Business Rules, Database và handover. Không downgrade migration làm mất dữ liệu counter đang dùng; backup và rollout theo quy trình được duyệt.
- [ ] Bảng bằng chứng mỗi yêu cầu/test, các giới hạn chưa đo, số pass/fail/skip thực tế. Chỉ báo TESTED khi đã chạy, không dùng kết quả lịch sử thay lượt cuối.

## Traceability các test Backend trong master request

| Case | Nội dung | Phase triển khai và kiểm lại |
|---|---|---|
| 1–6 | Manual 1/2/10/500, Quantity sai, thiếu batch, SKU mới/cũ | 1; UI 2; toàn bộ 7 |
| 7–9 | Tiếp sequence lô cũ, lô mới 0001, cùng batch khác SKU | 1; query 4; 7 |
| 10–12 | Excel nhiều SKU/lô, Excel sau manual và ngược lại | 3; 7 |
| 13–14 | Manual đồng thời, manual và Excel đồng thời | 1 (legacy)/3 (v2); 7 |
| 15–18 | Unique toàn hệ thống, >9999, length, prefix collision | 1/3; 7 |
| 19–20 | Invalid workbook rollback, reimport idempotent | 3; 7 |
| 21 | Tổng quantity/value, giá thiếu và số lớn chính xác | 1/2/3/4/6; 7 |
| 22–25 | Batch filter/detail nhiều receipt, supplier/status, status counts | 4/5; 7 |
| 26–28 | Tỷ lệ, lỗi lặp DISTINCT, repaired có lịch sử | 6; 7 |
| 29–30 | Legacy unbatched, Retired không tái sử dụng serial | 1/4/5/6; 7 |
| 31 | Quyền API | Mọi phase có API mới, kiểm lại 7 |
| 32–33 | Rental/installation/firmware regression | 1/3/4/6 có ảnh hưởng, toàn bộ 7 |

Frontend cases được phân ở Phase 2 (manual/tổng/validation/serial/pending), Phase 3 (template/preview/confirm), Phase 5 (filter/link/status), Phase 6 (quality). Loading/empty/error/responsive và double submit phải kiểm ngay phase phát sinh UI, không chỉ để Phase 7.

## Gate sau Phase 1

Phase1 đã nghiệm thu: Release build, 399 unit + 95 integration đạt, EF không pending model changes. Các khác biệt shadow BatchKey/global lock đã ghi trong báo cáo Phase1. Phase2 đã được người dùng yêu cầu và hoàn tất; xem gate dưới. Remote Frontend đi trước 2 commit không liên quan; phải rà lại mốc trước khi sửa FE nhưng không tự merge. Những điểm compatibility/legacy/precision đã được ghi rõ để triển khai, không giả định production data đã được kiểm tra.

## Gate sau Phase 2

Phase2 đã hoàn thành:371component/132Node/17browser đạt; FE lint/build, BackendReleasebuild trong harness đạt. Không thay source hoặc migrationBackend; chỉ cập nhật tài liệu. Review race FileReader đã xử lý. Chi tiết bằng chứng,7ca API thật/10fixture, giới hạn tiền ở màn cũ và browser cũ: [báo cáoPhase2](../../development/INVENTORY_PHASE_2_REPORT.md). **Dừng tại Phase2, không commit/push/merge; chờ yêu cầu riêng trước Phase3.**
