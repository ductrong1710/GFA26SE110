# Inventory implementation progress và handover

Bản ghi ngày 08/12/2026 (Asia/Saigon). Xem [tiến độ Master Phase 1](SMARTFARM_REFACTOR_PROGRESS.md) cho bản nhập kho ngày 14/12. Các số phase bên dưới thuộc kế hoạch cũ.

Nguồn yêu cầu: `D:/IDECode/CodexData/home/attachments/b57b15e0-b0e0-4006-aac1-b19beb1c5770/Pasted text.txt` (I–XV). Đây là roadmap nhập kho mới, độc lập roadmap IoT trước đó; không đổi trạng thái các phase IoT.

## Trạng thái và giới hạn thực thi

| Phase | Trạng thái | Nội dung |
|---|---|---|
| 0 | COMPLETED | Audit source, baseline, thiết kế và kế hoạch |
| 1 | COMPLETED | Quantity/serial allocator, migration, legacy compatibility; 399 unit + 95 integration PASS |
| 2 | COMPLETED | Hai form Quantity, tiền chính xác, receipt; 371component +132Node +17browser PASS |
| 3 | NOT_STARTED | Excel quantity v2, preview và confirm |
| 4 | NOT_STARTED | Backend batch queries |
| 5 | NOT_STARTED | Frontend quản lý lô |
| 6 | NOT_STARTED | Chất lượng theo lô/NCC |
| 7 | NOT_STARTED | Full regression, migration, E2E và handover cuối |

Theo yêu cầu mới nhất, đã thực thi riêng Phase2 sau khi kiểm tra bàn giao Phase1. Phase3–7 vẫn DESIGNED/NOT_STARTED. **Đã dừng; chỉ bắt đầu Phase3 khi người dùng yêu cầu tiếp.** Không commit/push/merge, không áp dụng migration vào DB ứng dụng.

## Bàn giao Phase 0

- [Báo cáo audit, hiện trạng, thiết kế và rủi ro](INVENTORY_PHASE_0_AUDIT.md).
- [Kế hoạch file/phạm vi/API/migration/test cho từng phase](../superpowers/plans/2026-12-08-inventory-batches.md).
- Bằng chứng local: `D:/Learning/SEP/backups/inventory-phase0-20261208/`; không commit logs, TRX hoặc credentials.

Baseline checkout: BackEnd `5473f66d05c53cb7815c8c1b220afc562befb9d9`; FrontEnd `98819d044028b89b09a56da3f1bc7d79ab95c773`. Fetch chỉ cập nhật remote tracking: BackEnd trùng HEAD; FrontEnd remote `3f29b01` có 2 commit trụ sở site visit chưa ghép, đã đọc diff không liên quan inventory. Không tuyên bố đã chạy test trên remote HEAD.

Thay đổi chưa commit có từ trước: `docs/devices/HANDOVER_MF02_BACKEND_DELTA.md`, bảo toàn nguyên nội dung. Phase0 chỉ thêm ba tài liệu audit/plan/progress này. Không chỉnh src/tests/config/API/schema/migration/seed/FrontEnd/Pi/firmware, không sửa `.env`, không dừng ứng dụng người dùng.

Kiểm tra cuối: SHA-256 của 1.019 tracked file Backend và 484 tracked file Frontend trùng snapshot đầu lượt, gồm handover đã sửa từ trước. `git diff --check` cả hai repo exit 0; link tương đối trong ba tài liệu mới đều tồn tại. Bằng chứng `final-verification.json` lưu cùng logs/TRX; Frontend working tree sạch.

| Kiểm tra mới | Kết quả |
|---|---|
| Backend restore + Release build | PASS, 0 warning/error |
| Backend unit | 399 passed / 0 failed / 0 skipped |
| PostgreSQL integration liên quan | 71 passed / 0 failed / 0 skipped |
| EF pending model | Không có thay đổi |
| Frontend lint | Exit 0, 91 warning baseline |
| Frontend Node | 132 passed / 0 failed / 0 skipped |
| Frontend Vitest forks 1 worker | 354 passed, 58 files |
| Frontend build cô lập | PASS; lần đầu sai env test đã ghi riêng, chạy lại thành công |

Integration dùng runner Test-Postgres tạo DB tạm; email dùng TestMailbox/fake. Lệnh và filter chính xác trong audit. Không ghi DB nghiệp vụ. Component test dùng forks thay vmThreads trên Windows, giữ nguyên source/config/assertion. Log worker thiếu bảng lúc setup fixture và warnings TestServer/jsdom hiện hữu được ghi lại, không coi là test thất bại hoặc sửa ngoài phạm vi.

Chưa chạy: toàn bộ integration suite, browser/E2E mới, load/query benchmark, census dữ liệu staging/production, khả năng nâng cấp của migration tương lai. Không có thay đổi API/migration thực tế ở Phase0. Các kiểm tra này cần thực hiện theo phase tương ứng và Phase7.

## Quyết định thiết kế cần giữ khi tiếp tục

1. Một allocator dùng chung manual/Excel; counter numeric theo ProductId+canonical batch, Prefix unique, DeviceCode unique cuối cùng; giữ Retired, không COUNT+1/MAX chuỗi.
2. Mọi đường import khóa cùng thứ tự để tránh deadlock, counter và SKU/phiếu/device/movement cùng transaction. Preview không cấp số; rollback không để dữ liệu từng phần.
3. Quantity auto mới yêu cầu batch, không nhận serial tay; tương thích manual legacy một serial trong rollout Phase1→2. Excel v1 giữ explicit serial; v2 dùng Quantity, 3 sheet, cả file tối đa500device, hash replay giữ nguyên.
4. Prefix hyphen mơ hồ hoặc serial >120 trả lỗi rõ; không cắt, đổi legacy code hoặc tạo mã lô giả. Null batch vẫn đọc được.
5. Không phân quantity hold SKU xuống lô; Issued không đồng nghĩa đã gán tại vườn. Chỉ hiện farm/zone có chứng cứ FK hiện hành.
6. Chất lượng DISTINCT device, current và historical riêng, repaired giữ lịch sử; không suy diễn legacy assignment/code. Một lô nhiều NCC và tỷ lệ NCC phải tính theo tổng thiết bị thực tế.
7. Giá18chữ số cần tính/hiển thị chính xác vượt JS safe integer; không giảm validation giá hiện có.

Các quyết định này là đề xuất Phase0 được trình bày để người dùng review; chưa mô tả là tính năng đang chạy. Phase1 phải xác minh lại contracts/caller và dữ liệu test trước migration.

## Bàn giao Phase 1

[Báo cáo đầy đủ và danh sách file](INVENTORY_PHASE_1_REPORT.md). Backend nhận request-level Quantity1–500 cho một entry SKU/lô, serial tự cấp, batch bắt buộc/canonical. Counter/phiếu/SKU/devices/movements cùng transaction; giữ legacy manual một serial và Excel v1. Có migration `20261208054005_InventoryQuantitySerials`, không sửa migration lịch sử. Computed batch key là shadow property để giữ device JSON.

| Kiểm chứng Phase1 | Kết quả mới |
|---|---|
| Restore/Release build solution | PASS, 0warning/error |
| Unit suite | 399 passed, 0failed/skip |
| Inventory mới + regression inventory/firmware/rental/installation/maintenance | 95 passed, 0failed/skip |
| EF pending model | Không có thay đổi ngoài migration mới |
| Nâng schema cũ | PASS, giữ raw batch/null/Retired, backfill numeric và không nhận prefix ambiguous |
| Review độc lập | Không phát hiện vấn đề high/medium; reviewer chỉ đọc code |
| Git/scope | diff check đạt; FE và handover trước đó nguyên trạng |

Evidence: `D:/Learning/SEP/backups/inventory-phase1-20261208/`, gồm TRX/log và scope hash. RED ban đầu4case Quantity fail trước sửa; các lỗi build/test trong quá trình thực hiện được ghi rõ và đã giải quyết trong báo cáo. Không disable/skip test. Chưa chạy toàn bộ integration hoặc FE/browser, không triển khai bất kỳ phase nào khác.

## Điểm bắt đầu Phase2 đã thực hiện

Đọc audit/plan/báo cáo Phase1 + AGENTS, kiểm status/HEAD và source changes kể từ lần kiểm chứng. **Chỉ Phase2:** sửa ImportDialog và AddDeviceDialog trong Frontend, Quantity/batch/tiền chính xác/serial từ receipt. Gửi request đúng hợp đồng Phase1, giữ draft/error và chống submit pending. Frontend remote đã đi trước local2commit trong audit; rà lại diff và bảo toàn thay đổi, không tự merge. Chưa làm Excel v2, batch tabs hay analytics. Dùng disposable API có migration mới cho browser/test, không ghi DB đang phục vụ người dùng.

Mỗi lần bàn giao bổ sung file thực sự sửa, migration/API đã triển khai, lệnh chạy, pass/fail/skip và bằng chứng. Giữ tài liệu này làm tiến độ chính, MF01/API/Business Rules là nguồn hợp đồng nghiệp vụ khi code đã đổi.

## Bàn giao Phase 2

[Báo cáo đầy đủ, file, lệnh và demo](INVENTORY_PHASE_2_REPORT.md). Cả ImportDialog và AddDeviceDialog dùng Quantity1–500/mã lô bắt buộc, bỏ serial tay, giữ metadata/ảnh/firmware. Tổng tiền18chữ số chính xác; sau POST đọc receipt để hiện serial đã commit. Validation giữ bản nháp; khóa pending/Escape, GETretry không tạo phiếu; POSTunknown hướng dẫn kiểm lịch sử. Excelv1 giữ nguyên.

| Kiểm chứng Phase2 | Kết quả mới |
|---|---|
| Backend Releasebuild trong browser harness | PASS, 0warning/error |
| Frontend lint/build | PASS; lint90warning, Vite cảnh báo chunk/dynamic import hiện có |
| Frontend Node | 132passed, 0failed/skipped |
| Frontend Vitest | 371passed, 59files, 0failed/skipped; có17test mới |
| Browser Edge | 17passed, 0failed/skipped; hai form1440/768/390;7ca API thật,10ca fixture |
| Review độc lập | Đã sửa và kiểm chứng race FileReader; không còn finding cần sửa |
| Bảo toàn/Git | Backend code/test/migration/config/handover nguyên SHA-256; HEAD không đổi; diff check đạt |

Evidence `D:/Learning/SEP/backups/inventory-phase2-20261208/` gồm red/green/final logs, scopecheck,36ảnh. Browser lần đầu5fail do selectorẩn/mobile đã sửa và lượt cuối17pass. SourceBE không đổi; không chạy lại fullBEunit/integration trong lượt này. Bằng chứng399unit+95integration thuộc Phase1. Chỉ áp dụng migrationPhase1 ở DB tạm, chưa deploy DBnghiệp vụ. Thay đổi thực tế8fileFE và6file tài liệuBE; không commit/push/merge.

## Điểm bắt đầu lần tiếp theo

Đọc báo cáoPhase2, kế hoạch, status/HEAD/diff và AGENTS. Người dùng đã yêu cầu **dừng sau Phase2**. Nếu được yêu cầu tiếp, chỉ triển khai Phase3 — Excel quantity v2. Không tự ghép remoteFrontEnd, không làm batch/analytics trước phase. Giữ các thay đổiPhase1/2 chưacommit và handoverMF02 có từ trước. Form/kết quả mới xử lý tiền chính xác; các màn stock/history cũ vẫn có giới hạn Number, đã ghi trong báo cáo và không mở rộng phạm viPhase2.
