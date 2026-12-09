# Inventory Phase 1 — Backend manual Quantity và serial allocator

Ngày: 08/12/2026 (Asia/Saigon). Trạng thái: PHASE 1 COMPLETED — IMPLEMENTED / TESTED trên PostgreSQL cô lập.

## Phạm vi

Thực hiện riêng Phase1 theo [master roadmap](../superpowers/plans/2026-12-08-inventory-batches.md) sau yêu cầu “Tiếp tục”. BackEnd HEAD `5473f66d05c53cb7815c8c1b220afc562befb9d9`. Không triển khai form Phase2, Excel quantity v2 Phase3, API/tab lô hoặc analytics Phase4–6. Frontend vẫn dùng nhánh nhập một serial hiện có.

## Thay đổi hành vi

`POST /api/admin/inventory/imports` nhận thêm `quantity` ở cấp request, nguyên1–500, một entry cho một SKU/lô. Auto yêu cầu batch và không nhận serial nonempty. SKU mới/cũ, ảnh, driver/firmware/board, giá đơn vị, NCC/ngày/ghi chú được validate theo luồng cũ. Phiếu trả nguyên ID trong envelope; GET receipt trả số lượng, tổng giá và từng serial đã commit.

Serial `{SKU}-{BatchCode}-{Sequence:D4}` do Backend cấp từ counter theo ProductId + batch canonical PostgreSQL, D4 là padding tối thiểu. Counter giữ high-water bền vững, bao gồm Retired và serial legacy; kiểm unique toàn hệ thống, giới hạn120ký tự, tăng qua9999, overflow bigint và prefix mơ hồ. Counter dùng số, không dùng COUNT+1 hoặc MAX chuỗi.

Transaction nhập lấy lock chung trước firmware/SKU, tạo/cập nhật SKU/counter/phiếu/devices/movements và cấp bổ sung installation cùng giao dịch. Legacy manual/Excel tham gia cùng lock và nâng high-water khi nhập serial trùng mẫu, kể cả batch legacy thiếu metadata. Excel v1, byte-hash replay, explicit serial và preview không ghi được giữ nguyên.

## API và migration

- API: chỉ mở rộng POST imports bằng `quantity`; không route mới, không đổi policy ManageUsers, receipt response hoặc status enum. [Hợp đồng và ví dụ](../api/API.md#inventory-phase-1--manual-quantity-imports).
- Thiếu/null quantity: legacy một serial, batch tùy chọn; cần giữ trong rollout trước Phase2. Quantity + serial nhập tay không được bỏ qua âm thầm mà trả400.
- Migration `20261208054005_InventoryQuantitySerials`: thêm computed `inventory_devices.batch_key`, index ProductId+batch và bảng counter có FK Restrict, composite PK, unique prefix, check last_sequence không âm. Seed từ hậu tố numeric trên dữ liệu cũ, không rewrite DeviceCode/BatchCode.
- Legacy prefix ambiguous không được seed ownership ngẫu nhiên; auto từ chối409. Giá trị suffix vượt bigint bão hòa high-water để chặn cấp tiếp, không truncate hoặc quay vòng.
- Chỉ áp dụng migration trong DB test cô lập. Chưa áp dụng DB ứng dụng; chưa chạy census/benchmark trên dữ liệu staging hoặc production.

## Các quyết định điều chỉnh so với kế hoạch

1. Dùng EF shadow property cho BatchKey thay vì property public trên InventoryDevice: giữ JSON thiết bị hiện tại nguyên dạng. Computed column dùng text để không làm migration fail khi Unicode uppercase của metadata cũ tăng chiều dài; auto mới vẫn kiểm giới hạn.
2. AppDbContext không cần sửa: đã gọi ApplyConfigurationsFromAssembly, configuration mới đăng ký entity counter qua cơ chế hiện có. Không thêm DI/lifetime hoặc dependency.
3. Không thêm counter row-lock khác bên trong global import lock: mọi writer counter chạy dưới transaction lock `(47344,1)`, đủ tuần tự hóa absent-row/create/update. Giữ unique constraint cuối cùng; thứ tự import → firmware → sorted SKU tránh đảo khóa.
4. Giữ response int receipt ID và legacy input để Frontend chưa làm Phase2 vẫn dùng được. Đổi nhãn test cũ thành LegacyManualReceiptAcceptsExactlyOneDevice, giữ nguyên các assertion cũ; test mới kiểm Quantity.
5. Không bổ sung manual idempotency key ngoài phạm vi. Request thành công gửi lại là phiếu mới; mất response cần kiểm lịch sử trước retry. Excel giữ chống lặp theo hash hiện tại.

## File của Phase 1

| File | Nội dung |
|---|---|
| `src/FarmMonitoring.Api/Controllers/Equipment/InventoryController.cs` | Chuyển Quantity vào use case, giữ single SKU entry |
| `src/FarmMonitoring.Application/Features/Equipment/Interfaces/IInventoryRepository.cs` | Request-level Quantity optional, DeviceCode nullable, repository signature |
| `src/FarmMonitoring.Domain/Entities/Equipment/InventorySerialCounter.cs` (mới) | Counter theo ProductId/batch |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Equipment/InventoryConfiguration.cs` | Computed batch key, counter/index/constraints |
| `src/FarmMonitoring.Infrastructure/Repositories/Equipment/InventorySerialAllocator.cs` (mới) | Lock, canonicalization, high-water, prefix/candidate validation, legacy observation |
| `src/FarmMonitoring.Infrastructure/Repositories/Equipment/InventoryRepository.cs` | Auto validation/expansion trong transaction hiện có |
| `src/FarmMonitoring.Infrastructure/Repositories/Equipment/InventoryRepository.Workbook.cs` | Tái dùng lock, cập nhật high-water cho v1 |
| `src/FarmMonitoring.Infrastructure/Persistence/Migrations/20261208054005_InventoryQuantitySerials.cs` (mới) | Additive schema và numeric backfill |
| Cùng migration `.Designer.cs` (mới), `AppDbContextModelSnapshot.cs` | EF metadata |
| `tests/FarmMonitoring.IntegrationTests/Equipment/InventoryQuantityTests.cs` (mới) | API/concurrency/rollback/precision/legacy/auth |
| `tests/FarmMonitoring.IntegrationTests/Equipment/InventorySerialMigrationTests.cs` (mới) | Nâng schema cũ, giữ dữ liệu và prefix ambiguity |
| `tests/FarmMonitoring.IntegrationTests/Equipment/InventoryApiTests.cs` | Chỉ đổi tên test legacy một thiết bị |
| `docs/api/API.md`, `docs/business/BUSINESS_RULES.md`, `docs/business/MF01_BUSINESS_WORKFLOWS.md`, `docs/architecture/DATABASE.md` | Contract, UC-006, quy tắc và schema/rollout |
| `docs/development/INVENTORY_IMPLEMENTATION_PROGRESS.md`, báo cáo này (mới), checklist Phase1 trong plan | Tiến độ, bằng chứng và giới hạn |

Tài liệu Phase0 có từ trước vẫn giữ; `docs/devices/HANDOVER_MF02_BACKEND_DELTA.md` có diff8dòng từ nhiệm vụ trước, không thuộc Phase1 và không bị sửa lại. Không thay source FrontEnd/Pi/ESP hoặc `.env`.

## Kiểm thử và bằng chứng

Evidence local (ngoài Git): `D:/Learning/SEP/backups/inventory-phase1-20261208/`; log runner đầy đủ ở `BackEnd/.local/inventory-phase1-*.log`. Dùng PostgreSQL18 tạm qua Test-Postgres; test auth/fake mailbox hiện có, không SMTP/DB nghiệp vụ.

1. RED ban đầu: 11case, 7pass/4fail. Các Quantity1/2/10/500 fail vì API cũ từ chối; xác nhận thiếu tính năng trước khi sửa code.
2. Lỗi trong quá trình triển khai được giữ log: cú pháp raw string C#; analyzer xUnit1031 do test dùng Task.Result; lượt đầu bị EF pending-model guard do build metadata chưa đồng bộ. Đã sửa, không disable guard/analyzer hoặc skip test.
3. Focused sau đồng bộ model: 31/32pass, ca retirement test gửi string enum sai hợp đồng số nên400. Đã sửa payload test dùng enum serialize theo quy ước repo, không sửa API status để ép pass.
4. Release build cuối: PASS, 0warning/error; toàn unit **399 passed / 0 failed / 0 skipped**. Integration regression **95 passed / 0 failed / 0 skipped**, 6,63 phút. So với baseline Phase0 có thêm24case (23 Quantity + 1 migration); 71case inventory/firmware/rental/installation/maintenance cũ vẫn đạt. Tổng494test đạt, không xóa hoặc skip test để qua gate.
5. EF `has-pending-model-changes`: exit0, không còn thay đổi model ngoài migration mới.
6. Review độc lập read-only không phát hiện vấn đề mức cao/trung bình ở validation, lock/high-water, legacy, migration và rollback; reviewer không tự chạy test. Kết luận thực thi dựa trên suite của lượt này.

Lệnh regression:

```powershell
./scripts/Test-Postgres.ps1 -PostgresBin 'D:\IDECode\PostgreSQL\18\bin' -Configuration Release -Filter 'FullyQualifiedName~FarmMonitoring.UnitTests|FullyQualifiedName~InventoryApiTests|FullyQualifiedName~InventoryFirmwareDriverTests|FullyQualifiedName~InventoryQuantityTests|FullyQualifiedName~InventorySerialMigrationTests|FullyQualifiedName~PaidInstallationWorkflowTests|FullyQualifiedName~ServiceReplacementTests|FullyQualifiedName~DeviceIncidentTests|FullyQualifiedName~RentalEntitlementTests' -LogName 'inventory-phase1-regression.log'
dotnet ef migrations has-pending-model-changes --configuration Release --no-build --project src/FarmMonitoring.Infrastructure --startup-project src/FarmMonitoring.Api --context AppDbContext
```

EF dùng connection giả `127.0.0.1:1` chỉ kiểm design-time model. Runner restore và build Release toàn solution trước test. PATH có ffprobe cục bộ theo suite hiện hữu.

Coverage mới: manual1/2/10/500; Quantity0/âm/thập phân/>500; missing batch; metadata/tổng/giá18chữ số; new SKU/add SKU/batch cũ/mới/cùng batch khácSKU; auto không nhận explicit serial/multiple entries; simultaneous manual/manual và manual/Excel v1; Excel preview không cấp số và hash retry; numeric>9999; length khi sequence tăng; overflow; Retired; foreign/missing batch legacy serial; prefix collision từ counter và metadata cũ; FK failure rollback; auth401/403; migration từ schema trước giữ raw batch/null/Retired và không claim ambiguous prefix.

## Giới hạn và bàn giao

Không chạy lại Frontend lint/build/browser vì Phase1 chỉ Backend và FE source nguyên trạng. Chưa chạy toàn bộ integration suite, browser E2E hoặc workload benchmark; dành phase tương ứng và Phase7. Các warnings worker truy vấn trước fixture migration/TestServer request-size đã có ở baseline, không sửa ngoài phạm vi.

Luồng nhập manual legacy và workbook vẫn nhận serial tự nhập, nên việc chuyển hẳn UI sang Quantity thuộc Phase2 và Excel v2 thuộc Phase3. Counter không tự động loại bỏ nhánh tương thích đó. Rollout cần backup/migrate theo quy trình; downgrade counter làm mất high-water nên không dùng để hoàn tác đơn giản trên hệ thống đã nhập auto.

Đã hoàn tất gate Phase1, cập nhật progress và dừng chờ “Tiếp tục” cho riêng Phase2. Không commit, push hoặc merge. Kiểm tra Git/hash cho thấy Frontend nguyên trạng, handover cũ nguyên trạng và không sửa migration cũ; `git diff --check` đạt. Có 20file thêm/cập nhật thuộc Phase1 (gồm plan/progress có từ Phase0); các tài liệu Phase0 không liên quan và handover có sẵn không tính vào số này.

Khi triển khai Backend mới lên môi trường ứng dụng đã chọn, backup và áp dụng migration **trước** khi chạy binary mới:

```powershell
dotnet ef database update --project src/FarmMonitoring.Infrastructure --startup-project src/FarmMonitoring.Api --context AppDbContext
```

Lệnh triển khai này chưa được thực thi trên database ứng dụng trong nhiệm vụ. Giữ cấu hình connection/secret hiện hữu ở môi trường đích, không đưa giá trị thực vào báo cáo hoặc Git. Form Frontend mới chỉ được triển khai ở Phase2.
