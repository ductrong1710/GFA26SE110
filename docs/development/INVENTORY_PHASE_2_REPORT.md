# Inventory Phase 2 — Frontend nhập kho thủ công

Ngày: 08/12/2026 (Asia/Saigon). Phạm vi: Phase2 theo [kế hoạch](../superpowers/plans/2026-12-08-inventory-batches.md), yêu cầu chỉ sửa form Frontend, kiểm thử, cập nhật tiến độ rồi dừng. Không commit/push/merge, không triển khai Phase3–7.

## Kết quả và phạm vi

Hai form **Nhập kho** (SKU mới/cũ) và **Nhập thêm thiết bị** (chi tiết SKU) dùng chung Quantity mặc định1, nguyên1–500 và Mã lô bắt buộc. Bỏ ô serial tay; giữ ảnh, metadata SKU, driver, board, firmware, giá, NCC, ngày nhập và ghi chú. Backend Phase1 tự cấp serial; sau POST, form GET phiếu để hiển thị số lượng, tổng tiền và serial thực đã commit, phân trang10. Bản nháp chỉ hiện mẫu tiền tố, không giữ trước dải serial.

Tiền VND dùng chuỗi decimal khi gửi và BigInt khi nhân/định dạng; nhận phiếu raw JSON qua API client hiện hữu để đọc đúng số lớn trước khi chuyển đổi. Đã chứng minh qua API thật: đơn giá `999999999999999999`, Quantity2, tổng `1999999999999999998`, hiển thị `1.999.999.999.999.999.998 ₫`. Giá trống vẫn null/“Chưa nhập giá”; giá0 vẫn0đ. Không sửa API client toàn cục, không thêm dependency.

Bản nháp được giữ khi API từ chối; khóa form/đóng/Escape trong lúc lưu, chặn submit đồng thời bằng ref. Lỗi GET sau commit chỉ retry GET. Nếu POST mất kết quả hoặc5xx, khóa gửi tiếp và chỉ dẫn Admin kiểm Lịch sử kho trước khi nhập lại. Manual API chưa có idempotency key. Chuyển tab Excel giữ DOM bản nháp thủ công ẩn; Excel v1 không thay hợp đồng hoặc component.

## Kiểm tra đầu lượt và bảo toàn

- BackEnd: nhánh `BackEnd`, HEAD `5473f66d05c53cb7815c8c1b220afc562befb9d9`; FrontEnd: nhánh `FrontEnd`, HEAD `98819d044028b89b09a56da3f1bc7d79ab95c773`.
- Đọc lại master request, AGENTS, audit/plan/progress và báo cáo Phase1. Phase1 có bằng chứng399unit+95integration, Release0warning/error và EF không pending. Đây là kết quả Phase1, không ghi thành lượt chạy mới của Phase2.
- Source/test/migration/config Backend và handover MF02 đã sửa từ trước giữ nguyên SHA-256 so với snapshot đầu Phase2. Thay đổi Backend trong lượt này chỉ là tài liệu.
- Frontend remote tracking đi trước local2commit site-visit-office từ audit trước. Không pull/merge và không tuyên bố kiểm thử remoteHEAD.
- Không ghi DB nghiệp vụ, không sửa `.env`, không dừng Backend/Vite người dùng. Browser dùng API5189/Vite5179 và PostgreSQL tạm của runner; SMTP giả/TestMailbox, credential ngẫu nhiên ngoài Git.

## File thay đổi Phase2

| Repository | File | Vai trò |
|---|---|---|
| FrontEnd | `src/components/app/InventoryManagement.jsx` | Nối cả hai dialog vào luồng Quantity; giữ SKU/hardware/Excel |
| FrontEnd | `src/components/app/InventoryImportForm.jsx` (mới) | Hook submit/receipt, field validation, tiền chính xác và kết quả |
| FrontEnd | `src/styles/content-management.css` | Bố cục field, kết quả, cuộn mobile, label bắt buộc |
| FrontEnd | `tests/inventory-quantity.test.jsx` (mới) | 17 component case cho form/payload/error/pending/ảnh |
| FrontEnd | `e2e/inventory-quantity.spec.js` (mới) | 6 ca Edge/API thật, hai dialog ở1440/768/390 |
| FrontEnd | `e2e/inventory-catalog.spec.js` | Điều chỉnh luồng nhập tự cấp serial và đọc receipt |
| FrontEnd | `e2e/inventory-firmware.spec.js` | Regression binding, giữ draft/ảnh, Excel v1 |
| FrontEnd | `e2e/b913-hardware-catalog.spec.js` | Regression driver và phép đo qua form Quantity |
| BackEnd | `docs/api/API.md` | Hợp đồng FE, tiền, kết quả/lỗi và rollout |
| BackEnd | `docs/business/MF01_BUSINESS_WORKFLOWS.md` | UC-006 trường/form/luồng chính/ngoại lệ |
| BackEnd | `docs/business/BUSINESS_RULES.md` | Trạng thái Phase1–2, chống retry mù |
| BackEnd | `docs/superpowers/plans/2026-12-08-inventory-batches.md` | Checkbox/gate Phase2 |
| BackEnd | `docs/development/INVENTORY_IMPLEMENTATION_PROGRESS.md` | Tiến độ chính và điểm dừng |
| BackEnd | `docs/development/INVENTORY_PHASE_2_REPORT.md` (file này) | Bằng chứng, giới hạn và demo |

8file Frontend, 6file tài liệu Backend của Phase2. Không tính các thay đổi Phase1 chưa commit là code mới trong lượt này. Không có migration mới; harness áp dụng migration Phase1 `20261208054005_InventoryQuantitySerials` vào DB tạm.

## Kiểm thử

Bằng chứng local: `D:/Learning/SEP/backups/inventory-phase2-20261208/`; logs/ảnh/credentials không thuộc Git. Bảng dưới là kết quả lượt kiểm chứng cuối.

| Kiểm tra | Kết quả |
|---|---|
| Backend Release build trong harness | PASS, 0warning/error |
| Frontend lint | Exit0, 90warning hiện có/tổng; không có error |
| Frontend Node | 132pass, 0fail/skip |
| Frontend Vitest cuối | 371pass, 59files, 0fail/skip |
| Frontend Vite build cuối | PASS |
| Playwright Edge bốn spec | 17pass, 0fail/skip, 3.7phút |
| Diff check hai repo | PASS |

Lệnh từ Frontend, với môi trường test cô lập:

```powershell
$env:SMARTFARM_AUTOMATED_TEST='1'
npm.cmd run lint
node --test tests/*.test.js
npx.cmd --no-install vitest run --config vitest.config.js --pool=forks --maxWorkers=1
$env:E2E_API_URL='http://127.0.0.1:5189'
$env:VITE_API_PROXY_TARGET='http://127.0.0.1:5189'
Remove-Item Env:VITE_API_BASE_URL -ErrorAction SilentlyContinue
npm.cmd run build
```

Browser từ Backend:

```powershell
./scripts/Test-Postgres.ps1 -PostgresBin D:/IDECode/PostgreSQL/18/bin -Configuration Release -BrowserTests -BrowserSpec inventory-quantity.spec.js,inventory-catalog.spec.js,inventory-firmware.spec.js,b913-hardware-catalog.spec.js
```

17component mới gồm: payload cả hai form, mặc định1, invalid0/âm/thập phân/501/rỗng, batch bắt buộc, exact18digit/giới hạn giá,500/null/zero, lỗi field Backend, giữ draft, POSTpending/Escape/repeatedsubmit, GETretry, POSTunknown và FileReader chậm. Full suite giữ các test firmware/hold/thuê/lắp đặt có sẵn.

Browser **API thật**: 6ca Quantity (2dialog ×3kích thước), cộng catalog/Homepage/rental survey regression. Kiểm invalidqty/batch không gửiPOST; POSTpending khóa controls/Escape, gửi lặp không tăng sốPOST; nullprice/ảnh/measurement/spec/NCC/note giữ nguyên khi API từ chối; đọc lại và reload thấy serial đã commit. Chủ động chặn GET phiếu lần1 bằng503 để xác minh retry chỉ đọc. Case SKU mới cố ý dùng SKU tồn tại với metadata khác bị400 theo validation hiện hữu; sau đổi SKU thì thành công. Không ghi nhầm rằng case này trả409.

Browser **fixture/mock** (10ca): `inventory-firmware.spec.js`6ca và `b913-hardware-catalog.spec.js`4ca dùng API fixtures. Workbook giả chỉ kiểm UI preview/retry và giữ binding; không phải bằng chứng parser Excel thật ở Phase2. Parser/migration regression thuộc bằng chứng Phase1 và sẽ chạy lại trong Phase3/7.

Đã xem ảnh thực tế1440/768/390, sửa dấu bắt buộc bị xuống dòng. Mobile form cuộn trong body, footer gửi/hủy giữ truy cập được; kết quả có vùng bảng cuộn, serial dài xuống dòng. Stock detail mobile vốn dùng card; test mở card và xác minh serial đầy đủ trước/sau reload. 36ảnh inventory lưu ở `screenshots/` trong evidencefolder.

## Lỗi đã phát hiện và xử lý trong lượt

1. RED ban đầu: hai form còn serial tay/thiếu Quantity. Sau nối form,10test đầu đạt. Fixture ảnh ban đầu thiếu `hasImage:false` đã sửa trước lượt RED sạch, không coi đó là lỗi sản phẩm.
2. Browser lần1:12pass/5fail. Ba lỗi selector Excel do formmanual giữ mounted nhưngẩn; scope selector vào workbook form. Hai lỗi mobile do stockdetail sử dụng card thay bảng; test kiểm nội dung card thật, không bỏ assertion. Lượt cuối17pass.
3. Review độc lập tìm race FileReader: chuyển SKU mới→cũ lúc đọc ảnh gây `readingImage` không được reset. Thêm test trì hoãn FileReader, thấy fail trước sửa (`review-red.log`); khóa Loại nhập trong lúc đọc, mở lại khi hoàn tất. Reviewer kiểm lại không còn finding phải sửa. Fulltest cuối xác nhận runtime.
4. Backend có đường validation metadata trả “Validation failed.” không kèm chi tiết. Form mới hiển thị hướng dẫn kiểm tra chung; không sửa Middleware/backend hay tự suy đoán nguyên nhân. Lỗi có chi tiết vẫn hiển thị nguyên thông tin cụ thể.

ModernWebGuidance dùng guide `forms`, gồm quy tắc “DON'T disable submit buttons to block validation”: để người dùng submit và thấy lỗi, chỉ khóa trong thao tác đang chạy/kết quả chưa rõ. Label gắn id, errors có aria-invalid/describedby, focus trường sai, status kết quả. [MDN JSON.parse](https://developer.mozilla.org/en-US/docs/Web/JavaScript/Reference/Global_Objects/JSON/parse) được đối chiếu cho reviver `context.source` để tránh mất chính xác trước khi đọc receipt.

## Demo và giới hạn

1. Môi trường test có Backend Phase1/migration; đăng nhập Admin → Quản lý kho → chọn SKU hoặc tạo SKU mới cùng ảnh/metadata.
2. Nhập Quantity2, mã lô thực tế, giá200000; tổng400000đ. Thử quantity0 hoặc batchtrống: thấy lỗi và draft giữ nguyên.
3. Lưu → đối chiếu2serial thực tế trong phiếu → Hoàn tất; mở chi tiết SKU và nhập thêm cùng lô để Backend nối sequence.
4. Thử để trống giá rồi giá0 để thấy khác biệt. Khi receiptGET lỗi bấm Tải lại phiếu; khi POST mất kết quả kiểm Lịch sử kho trước khi thử nhập lại.

- Phase2 không sửa giao diện lịch sử/tồn kho khác: các màn cũ vẫn có giới hạn JS Number với tiền vượt safeinteger; form/kết quả mới đã xử lý chính xác. Browser cũ thiếu reviver context với số lớn được báo lỗi, chưa kiểm ma trận Firefox/Safari.
- Không chạy lại full Backend unit/integration trong Phase2 vì source/schema không đổi; Releasebuild và browser/API thật đã chạy. Không nghiệm thu DBproduction, cấu hình hay thiết bị thật.
- Warnings jsdom thiếu canvas và Vite chunk lớn/mixed dynamic-static imports còn từ baseline; lint còn warning Fast Refresh khi file dùng chung xuất cả hook/component. Không thêm dependency hoặc tách abstraction chỉ để xử lý warning.
- Chưa triển khai Excelv2, batchtabs, analytics hay bất kỳ phase khác. Không commit/push/merge. Dừng chờ người dùng yêu cầu riêng Phase3.
