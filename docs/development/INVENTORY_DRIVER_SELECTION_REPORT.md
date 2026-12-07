# Báo cáo Phase 7 — Inventory & Frontend Driver Selection

Ngày thực hiện: 05–06/12/2026, Asia/Saigon. Nguồn: master IoT và `D:/Learning/SEP/docs/development/IOT_IMPLEMENTATION_PROGRESS.md`.

## 1. Status

COMPLETED_WITH_LIMITATIONS — hoàn tất implementation và kiểm chứng phần mềm ngày 06/12/2026. Chỉ Phase 7 được thực hiện. Không commit, stage, push hoặc merge; không thay đổi database ứng dụng, Pi hoặc firmware.

Gate Phase 6: đối chiếu hash đầy đủ của baseline Backend với `.iot-phase6/logs/before.json` khớp; Pi khớp manifest cuối Phase 6. Evidence trước: Backend 367 unit + 426 integration PASS, EF không drift; Pi 296 PASS/1 skip FFmpeg. Không có regression nghiêm trọng còn mở trong kiểm chứng đó.

## 2. Scope

- Backend tại `D:/Learning/SEP/Code/BackEnd`, branch BackEnd, HEAD `cc55d898966c34642bedd8cf98173e14181b8f39`; giữ các thay đổi Phase 5 chưa commit.
- Frontend tại `D:/Learning/SEP/.iot-audit/checkouts/FrontEnd`, detached HEAD `8c1fe293025b22440e1a4bc97901f8e19b69fe58`. Đã fetch FrontEnd/fe để xác minh nhánh có nghiệp vụ kho mới nhất lúc bắt đầu. Checkout `Code/FrontEnd` cũ ở `2bf83abc` thiếu luồng kho hiện hành được giữ nguyên.
- Manual import, tạo/cập nhật SKU, thêm serial, Excel template/preview/confirm, dropdown catalog động, kiểm chứng và tài liệu.
- Không làm dynamic collection-targets, SensorInstance, provisioning, GPIO allocation, offline grants hoặc API video của các phase sau.

## 3. Files

So sánh với baseline Phase 7, không dùng raw diff HEAD để cộng lẫn Phase 5: Backend **4 thêm, 9 sửa**; Frontend **4 thêm, 2 sửa**. Không di chuyển/xóa file.

Backend sửa:

- `src/FarmMonitoring.Domain/Entities/Equipment/InventoryDevice.cs`
- `src/FarmMonitoring.Application/Features/Equipment/Interfaces/IInventoryRepository.cs`
- `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Equipment/InventoryConfiguration.cs`
- `src/FarmMonitoring.Infrastructure/Repositories/Equipment/InventoryRepository.cs`
- `src/FarmMonitoring.Api/Contracts/InventoryWorkbook.cs`
- `src/FarmMonitoring.Infrastructure/Persistence/Migrations/AppDbContextModelSnapshot.cs`
- `docs/api/API.md`, `docs/architecture/DATABASE.md`, `docs/business/BUSINESS_RULES.md`

Backend thêm:

- `src/FarmMonitoring.Infrastructure/Persistence/Migrations/20261205115333_InventoryFirmwareDriver.cs`
- `src/FarmMonitoring.Infrastructure/Persistence/Migrations/20261205115333_InventoryFirmwareDriver.Designer.cs`
- `tests/FarmMonitoring.IntegrationTests/Equipment/InventoryFirmwareDriverTests.cs`
- Báo cáo này.

Frontend sửa `src/components/app/InventoryManagement.jsx`, `package.json`; thêm `src/components/app/FirmwareDriverField.jsx`, `tests/inventory-firmware.test.jsx`, `e2e/inventory-firmware.spec.js`, `docs/INVENTORY_FIRMWARE.md`. Dependency/lockfile không đổi. Ngoài checkout: cập nhật tiến độ chung và thêm `docs/development/IOT_PHASE7_PLAN.md`.

## 4. Changes

`InventoryDeviceType.FirmwareDriverId` nullable tham chiếu chính xác bản định nghĩa đã phát hành. Đọc lại DriverCode/DriverVersion/BoardType/FirmwareVersion qua FK; không sao chép vào serial. Migration thêm cột/index/FK Restrict, không seed/backfill hay đổi migration cũ.

Giữ riêng `DriverCode`/`SensorBoardCode` của installation catalog tĩnh theo C4–C5. Tên mã giống nhau không chứng minh cùng measurement/channel hoặc tương thích board; không tự ánh xạ. SKU cũ giữ firmware binding null. Binding firmware chưa cấp cấu hình vận hành. Logic `WiringValidated` và kiểm tra registration/phân công/lắp đặt hiện hữu giữ nguyên; dynamic-only SKU không tự có legacy DriverCode.

Chọn mới yêu cầu bản ACTIVE, loại SENSOR. Binding DEPRECATED hiện hữu vẫn đọc/giữ để quản trị, nhập serial kế thừa. Không đổi binding qua phiếu nhập serial. Update SKU có thể xóa bằng 0, null/omitted giữ nguyên. Preview Excel kiểm tra theo SKU; confirm kiểm tra lại trong transaction, khóa catalog chung với publish/deprecate và khóa loại sản phẩm hiện hữu. Receipt/SKU/serial vẫn ghi nguyên tử.

UI dùng `listAll`/`useApiQuery` hiện có, tải đủ trang, hiển thị board/firmware/version, loading/error/retry/empty/deprecated/incompatible. Không hardcode DriverCode. Giữ lựa chọn/bản nháp khi API lỗi; lựa chọn mới được giữ khi reload catalog. Không có dropdown firmware ở form thêm serial. Chi tiết SKU hiển thị binding và trạng thái. Excel có tra cứu ID và cột preview.

Áp dụng modern-web-guidance: guide `forms`, quy tắc “use semantic tags” và “use visible labels”; dùng label/select và helper button `type="button"`, không tự submit khi đổi lựa chọn. Guide `select-menu-interaction` dùng làm đối chiếu accessibility; binding là tùy chọn nên không gắn required hay báo lỗi ngay khi rỗng. Giữ form/khung SmartFarm hiện hành.

## 5. Verification

| Check | Baseline | Current | Status |
|---|---|---|---|
| Backend Release build | PASS, 0 warning/error | PASS, 0 warning/error, 25.07 s | PASS |
| Backend unit | 367 PASS | 367 PASS | PASS |
| Backend PostgreSQL integration | 426 PASS | 432 PASS, 0 fail/skip, 21.7148 phút | PASS |
| Inventory targeted | 5 ca cũ | 8/8 đầu; 6/6 firmware cuối, 46.0718 s | PASS |
| EF model / migration cũ | Không drift | Không drift; 214 file migration cũ nguyên byte | PASS |
| Frontend lint | 85 warnings, 0 errors | 85 warnings, 0 errors | PASS, warnings có sẵn |
| Frontend tests | 377 PASS | 383 PASS | PASS |
| Frontend build | PASS | PASS | PASS |
| Browser fixture Phase 7 | Chưa có | 3 viewport PASS | PASS |
| Browser legacy inventory | Có spec cũ | 2 viewport PASS | PASS |
| Pi/ESP/Frontend checkout cũ | Snapshot trước sửa | Hash/HEAD nguyên trạng | PASS |

### Backend

- Baseline gate giữ evidence Phase 6 trên cùng hash: 367 unit + 426 integration PASS.
- RED mới: kiểm thử Excel bắt đúng template thiếu `FirmwareDriverId` trước sửa; lượt đầu 3 ca, 1 pass/2 fail. Một fixture ảnh dùng sai tên trường đã sửa về hợp đồng `dataBase64` trước GREEN.
- Targeted Release: 8/8 PASS (5 inventory cũ + 3 firmware mới lúc đầu), 0 warnings/errors build. Sau đó bổ sung 3 ca về serial/auth, cạnh tranh/deprecation và nâng migration.
- Lượt full đầu: 367 unit PASS, các ca firmware mới PASS trước khi kết nối PostgreSQL bị đóng trong khởi tạo fixture SiteVisit. Không có final TRX đầy đủ nên không tính lượt này PASS. Tiến trình test đã mất, hai cluster tạm cũ được xác nhận không chạy; giữ file làm evidence. Không sửa assertions hay nghiệp vụ SiteVisit.
- Full cuối: **367/367 unit + 432/432 integration = 799 PASS, 0 fail/skip**; integration 21.7148 phút, runner exit 0. Đối chiếu TRX giữ đủ 793 ca cũ và thêm 6 ca, không mất test. Chạy bằng cluster mới, bao gồm test incompatibility đã sửa sau review. Sau full run chỉ bổ sung assertion xác nhận Excel ACTIVE thành công; nhóm **6/6 ca PASS** trên source test cuối, 46.0718 s, runner exit 0. Mã triển khai không đổi. Release build targeted cuối 32.71 s, 0 warning/error.
- EF `has-pending-model-changes`: PASS, “No changes have been made to the model since the last migration.” Dùng placeholder localhost:1 cho tooling, không `database update` trên ứng dụng.

### Frontend

- Baseline `npm ci`, lint/test/build thành công; 132 Node + 243 Vitest + 2 user-management = 377 PASS.
- Cuối `npm run lint`, `npm test`, `npm run build`: exit 0. 132 + 249 + 2 = **383 PASS**. Bao gồm 5 test mới cho firmware và 1 test tồn kho sẵn có được đưa vào script CI. Không bỏ test cũ. Ca mới cuối xác nhận driver vừa chọn vẫn giữ khi reload catalog thất bại; chạy riêng 5/5 PASS (4.42 s).
- Playwright Edge, API fixture: **3/3 PASS** tại 1440/768/390 px, lượt cuối 37.4 s; kiểm loading/error/empty/reload/new driver, lưu thất bại giữ form, deprecated, đổi role không tương thích, serial kế thừa và điều hướng.
- Hồi quy UI catalog lắp đặt cũ: **2/2 PASS** ở 390/1440 px (`b913-hardware-catalog.spec.js --grep 'Admin assigns'`), 22.8 s.
- Đã mở kiểm tra screenshot thực tế ở ba viewport. Không tràn ngang trang; dropdown dùng chọn native, nội dung dài có thể cuộn/xem theo lựa chọn. Đây là browser với API giả lập; API PostgreSQL test độc lập, chưa phải browser E2E nối Backend thật.

### Lệnh tái hiện

```powershell
# BackEnd; PATH của tiến trình test có .local/ffmpeg/bin hiện hữu
./scripts/Test-Postgres.ps1 -PostgresBin D:/IDECode/PostgreSQL/18/bin -Configuration Release -NoRestore -LogName phase7-final.log
dotnet ef migrations has-pending-model-changes --project src/FarmMonitoring.Infrastructure --startup-project src/FarmMonitoring.Infrastructure --context AppDbContext --configuration Release --no-build
# Frontend checkout thực hiện
npm ci
npm run lint
npm test
npm run build
npx playwright test e2e/inventory-firmware.spec.js
npx playwright test e2e/b913-hardware-catalog.spec.js --grep 'Admin assigns'
```

Evidence ở `D:/Learning/SEP/.iot-phase7/logs`, snapshot ở `.iot-phase7/baseline`. Backend chi tiết tại `.local/phase7-final.log` và TRX trong test projects. Screenshots tại `logs/frontend/browser-final` và `browser-legacy`. Không đưa log/database/credential vào Git.

## 6. Compatibility và demo

Hợp đồng đầy đủ ở [API.md](../api/API.md), [DATABASE.md](../architecture/DATABASE.md), [BUSINESS_RULES.md](../business/BUSINESS_RULES.md). Frontend có `docs/INVENTORY_FIRMWARE.md`.

Demo trong môi trường test:

1. Áp dụng migration bằng quy trình triển khai đã kiểm tra trên database test. Admin phát hành manifest đã review qua `/api/admin/sensor-drivers/manifests` của Phase 5. Không dùng một report chưa publish làm lựa chọn.
2. Admin mở `/app/inventory`, nhập SKU mới và serial đầu; chọn đúng Driver IoT/board/firmware. Kiểm GET products trả đúng binding, legacy DriverCode không bị tự gán.
3. Thêm serial thứ hai, không chọn lại driver; binding giữ nguyên.
4. Đổi binding qua edit SKU; thử đổi role sang UAV khi còn binding để thấy lỗi, hoặc chọn chưa cấu hình để xóa bằng 0.
5. Dùng Excel mẫu mới với ID lấy từ UI. Preview hợp lệ rồi deprecate driver trước confirm: confirm SKU mới bị từ chối; serial cùng SKU cũ vẫn kế thừa. Các template cũ vẫn nhận.
6. Deprecated vẫn hiện trên SKU cũ. Đăng nhập vai trò không được quản lý kho không được sử dụng API quản trị hiện hữu.

Đây là bản chọn capability ở kho, không phải nghiệm thu vận hành sensor thật. Không cần sửa Pi/ESP, không thay giao thức Wi-Fi, heartbeat/sync/ACK, mission hoặc thanh toán.

## 7. Known Issues và giới hạn

- Lint còn đúng 85 cảnh báo như baseline; npm ci báo 2 dependency vulnerabilities mức high, đã có trong baseline. Không nâng package ngoài scope. Build có cảnh báo chunk/dynamic import sẵn có; jsdom có log canvas chưa triển khai.
- Fixture lịch sử Backend có log background worker truy vấn bảng chưa tồn tại ở migration cũ; kết quả phải căn cứ assertion/TRX, không suy log này thành regression Phase 7.
- Chưa migrate database ứng dụng, chưa deploy. Chưa kiểm RF/GPIO/ESP/Pi/hardware hoặc quyền tương thích firmware ngoài manifest do Admin phát hành.
- Không còn regression/blocker phần mềm được phát hiện trong phạm vi đã chạy. Full suite và targeted cuối đều PASS; giới hạn còn lại là browser dùng fixture và chưa triển khai/thử phần cứng.
- Review độc lập không tìm thấy blocker implementation; một ca incompatibility ban đầu bị validation cũ che khuất đã sửa dùng board hợp lệ và kiểm không tạo SKU.

## 8. Next Phase

Phase 8 — Dynamic Collection Targets. Chưa triển khai. Cần đọc master/progress/report và kiểm tra Git trước khi được người dùng cho phép.

## 9. Progress

Tiến độ duy nhất tại `D:/Learning/SEP/docs/development/IOT_IMPLEMENTATION_PROGRESS.md`. Baseline protected hashes cho Pi/ESP/Frontend cũ đã kiểm không đổi. Index rỗng và không có unmerged entries tại thời điểm kiểm; HEAD giữ nguyên sau khi chọn checkout FE hiện hành.

## 10. Execution Stop

PHASE 7 FINISHED.

EXECUTION PAUSED.

WAITING FOR USER AUTHORIZATION TO START THE NEXT PHASE.
