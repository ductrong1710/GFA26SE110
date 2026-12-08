# Phase 6 · Kiểm thử tích hợp, nâng cấp và nghiệm thu

[Kế hoạch tổng và thứ tự triển khai](../MF03_IMPLEMENTATION_PLAN.md)

**Đầu ra.** Có bằng chứng FE, BE, DB và E2E cho phạm vi tương thích, kèm danh sách chức năng còn chờ. Người tiếp nhận có thể chạy lại trên hai commit cụ thể.

**Điều kiện bắt đầu.** MF03-29 có thể chạy ngay sau MVP; MF03-30 sau vật tư; MF03-31 tổng duyệt sau tích hợp lịch. Cập nhật tài liệu ở từng slice ngay khi hành vi thay đổi.

## Điểm vào trong mã nguồn

- Hướng dẫn [kiểm thử trình duyệt bằng database tạm](../../README.md#browser-verification-with-a-disposable-database), BE `scripts/Test-Postgres.ps1`, FE `scripts/Test-Browser.ps1`, `playwright.config.js` và `e2e/test-isolation.js`.
- Ca tham chiếu trong FE gồm `e2e/public-consultation.spec.js`, `e2e/verify-maintenance.js`, `e2e/repair-device.js`, `e2e/complete-service.js` và `e2e/installation-return-visit.js`. Các file helper được gọi trong runner/scenario tương ứng.
- BE `docs/business/MF03_MAINTENANCE_REPLACEMENT_DESIGN.md`, `docs/business/MF01_BUSINESS_WORKFLOWS.md`, `docs/business/BUSINESS_RULES.md`, `docs/api/API.md`, `docs/devices/HANDOVER_MF02_BACKEND_DELTA.md`.

## Task theo thứ tự thực hiện

<a id="mf03-28"></a>

### MF03-28 · Đồng bộ đặc tả và API với bằng chứng từng slice

| Loại | Ưu tiên | Trạng thái | Phụ thuộc | Ước lượng |
|---|---|---|---|---|
| Integration | P0 | Done | Từng slice; tổng duyệt sau 27 | 1–3 giờ |

**Vị trí và dữ liệu.** Các tài liệu Backend nêu trên; duy trì toàn bộ MF01 trong file chuẩn ở Backend.

**Các bước**

1. Ghi actor, tiền điều kiện, trường/validation, bước chính đánh số; mỗi ngoại lệ nêu thông báo, người xử lý, tác động dữ liệu và bước tiếp.
2. Đối chiếu từng endpoint, DTO, trạng thái, chứng từ, điểm tích hợp và mức kiểm chứng. Đánh dấu thiết kế, triển khai và kết quả test riêng.

**Nghiệm thu.** Có đường truy vết tới commit, test và ca browser. Nội dung chỉ ghi `TESTED` khi có kết quả đúng phạm vi.

**Kiểm thử hoặc bằng chứng.** Review chéo Docs/API/FE; đối chiếu UC-028, MF02 nếu có tác động, ghi `PENDING`/`UNVERIFIED` cho phần còn mở.

**Kết quả đối chiếu.** Mốc mã nguồn cuối MF03-27 là FE `73a1f964`, BE `33d51ffd`. Bảng dẫn về kết quả của từng lượt chạy và commit để tra mã. MF03-28 chỉ kiểm tài liệu, hợp đồng và nơi gọi API. Mỗi con số dưới đây thuộc lượt ghi trong tài liệu được dẫn.

| Slice | Mốc tra cứu FE / BE | Bằng chứng và mức kiểm chứng |
|---|---|---|
| [00–01 · Baseline](phase-00-baseline.md#mf03-01) | `4a55619a` / `5473f66d` | FE dùng fixture đạt 24/24. BE đạt 14/14 unit và 5/5 tích hợp trên PostgreSQL tạm với TestMailbox. Phase 0 ghi bản sửa harness dùng khi chạy. |
| [02–08 · Tiếp nhận](phase-01-incident-intake.md#mf03-08) | `142edf9c` / `8cc707f3` | Edge với API thật ghi sáu báo cáo và đối chiếu mã hồ sơ giữa Owner/Admin. Các lượt trước bao phủ migration, triệu chứng, gửi lại và khôi phục bản nháp. Lỗi tải và ngắt phản hồi trên trình duyệt dùng fixture. [Ca báo theo Farm](../../e2e/farm-incident.spec.js) · [Ca hợp đồng và Mission](../../e2e/incident-sources.spec.js) |
| [09–12 · Phân công và lịch](phase-02-assignment.md#mf03-12) | `52d25a80` / `ad41a45f` | Edge/API thật đã kiểm chọn lại thiết bị sau `422`. Lỗi tải `503` dùng fixture. Sáu ca tích hợp đã kiểm tranh lịch, quyền bắt đầu, job bảo trì giấy và nhắc Zone. Tại mốc 28, ca hai Admin trên Edge còn `UNVERIFIED`. Kết quả bổ sung ở [MF03-29](#mf03-29). |
| [13–15 · Phương án, báo cáo và đóng việc](phase-03-service-job.md#mf03-15) | `7b8fc7d6` / `977a3624` | Edge với fixture kiểm URL, breadcrumb, giá đã lưu và chứng từ theo phiên bản. Ba ca tích hợp trên PostgreSQL tạm kiểm sửa tại chỗ, trả báo cáo, xác nhận lại và thời điểm thay thiết bị giấy. [Ca điều hướng](../../e2e/service-job-navigation.spec.js) · [Ca đọc và duyệt báo cáo](../../e2e/service-report-review.spec.js) |
| [16–20 · Phiếu, duyệt lượng và xuất](phase-04-materials.md#mf03-16) | `1f12eb22` / `2344f998` | Migration có hai ca trên PostgreSQL tạm. Các ca HTTP kiểm quyền, version, giữ lượng, xuất nguyên tử, hủy vật tư chưa xuất và đối soát hàng đã xuất khi đổi KTV hoặc đóng việc. |
| [21–23 · Thao tác kho và tranh chấp](phase-04-materials.md#mf03-23) | `62e52eba` / `8c222c4f` | Edge/API thật kiểm phiếu KTV, hai Admin duyệt, tải lại chứng từ và quay về đúng phiếu. Lỗi mất quyền được mô phỏng. Năm ca tích hợp MF03-23 kiểm tranh kho, gửi lặp và quyền hợp đồng sau xuất. [Ca Edge vật tư](../../e2e/service-material-request.spec.js) |
| [24–27 · Chuyến quay lại của nhiệm vụ lắp đặt](phase-05-installation-return.md#mf03-27) | `73a1f964` / `33d51ffd` | B09 đạt 1/1 trên PostgreSQL tạm. MF03-26 kiểm UI gợi ý bằng Edge với fixture. Ca Edge riêng MF03-27 đạt 1/1 với API thật. Admin trả lịch và chốt qua UI, KTV nộp lại và Admin duyệt qua API. Nhiệm vụ 1 có báo cáo 2 và chuyến 2. Tuyến, email và thiết bị dùng fixture. [Ca Edge chốt chuyến](../../e2e/return-visit-scheduling.spec.js) |

**Giới hạn bàn giao.** Ca tổng `public-consultation.spec.js` ở lượt MF03-27 dừng khi đăng sản phẩm, trước bước lắp đặt. Chuỗi xuyên suốt ở hai mốc mã nguồn trên và phần cứng ngoài thực địa còn `UNVERIFIED`. MF03-29–31 dành cho E2E và diễn tập nâng cấp. Quy tắc ba mốc lịch, quyền phí/nghiệm thu, thay serial điện tử và hoàn kho ngoại lệ còn `PENDING`. [Người phụ trách và điều kiện nghiệm thu MF03-32–35](pending-decisions.md)

<a id="mf03-29"></a>

### MF03-29 · E2E nguồn tiếp nhận, phân công và điều hướng

| Loại | Ưu tiên | Trạng thái | Phụ thuộc | Ước lượng |
|---|---|---|---|---|
| Test | P0 | Done | 08, 12, 13 | 2–4 giờ |

**Vị trí và dữ liệu.** Harness browser dùng PostgreSQL tạm, bốn vai trò khi liên quan, hai Farm/Owner/KTV, email `example.test` qua TestMailbox.

**Các bước**

1. Xác minh FE đang trỏ đúng API và DB của lượt chạy trước khi ghi. Ca A báo sự cố Farm-only; ca B báo thiết bị đủ điều kiện rồi giao việc; ca C kỳ bảo trì.
2. Thao tác Edge ở 1440/768/390 px; kiểm sai quyền, empty/loading/error/disabled, nhập sai, context Farm/Zone, breadcrumb, refresh, Back và draft.

**Nghiệm thu.** Owner đọc lại đúng hồ sơ. Admin giao đúng người; KTV mở đúng job. Nhắc Zone và job legacy có hiệu ứng đúng nguồn.

**Kiểm thử hoặc bằng chứng.** Ghi kích thước, vai trò, ca fixture/API thật, ID mẫu và ảnh trước/sau lỗi quan trọng. Sửa và chạy lại tương tác ảnh hưởng.

**Kết quả ngày 09/12/2026 · `TESTED`.** Edge dùng API thật, PostgreSQL tạm và bản build Vite. Mốc trước thay đổi là FE `a10f89d1`, BE `ff813400`. Hai lượt dùng DB riêng. Trước khi ghi, mỗi ca kiểm marker API trực tiếp và qua Vite, tên DB và cổng trong `postmaster.pid`.

| Ca | Kết quả đã kiểm |
|---|---|
| A · Báo theo Farm | 1/1. Owner tạo ba hồ sơ #1–3 ở 1440/768/390 px. Admin mở đúng mã. Đã kiểm nhập sai, giữ nháp và ảnh, gửi lại sau khi mất phản hồi, mất quyền Farm, Owner khác và hồ sơ không tồn tại. SMTP giả trên loopback. [Ca Farm](../../e2e/farm-incident.spec.js) |
| B · Thiết bị và phân công | Hợp đồng giấy, điện tử và Mission lần lượt tạo sự cố #1–3. KTV #7–9 vào từ dashboard, mở đúng việc #2–4, đọc lại sau reload, đối chiếu Farm/thiết bị và quay về danh sách. KTV ngoài phân công mở việc #1 nhận `403`. Ca hai Admin nhận `201/409`, giữ nháp bên bị từ chối và giao lại thành công vào ngày khác. [Ca nguồn báo và phân công](../../e2e/incident-sources.spec.js) |
| C · Bảo trì | Lịch giấy #1 tạo việc #1 cho KTV #6, có một lượt xử lý và thông báo web/email cho KTV và Owner. Admin đi từ lịch sử tới công việc rồi quay về đúng lịch. Lịch Zone #2 ghi một lượt nhắc, không tạo việc. Hai Admin và Owner mỗi người nhận một thông báo web. Admin và Owner đã mở thông báo của Zone B trên Edge. [Ca bảo trì và điều hướng KTV](../../e2e/maintenance-intake.js) |

Bộ B/C đạt 5/5 trên Edge với TestMailbox. Bộ xử lý đến hạn thật chạy hai lần ở mốc thời gian fixture. Các phản hồi tải chậm, `503`, danh sách KTV rỗng và ngắt phản hồi sau khi ghi do kịch bản tạo. Hai nhóm Vitest `maintenance-history` và `service-jobs` đạt 8/8 với fixture. Phạm vi dừng ở công việc đã phân công. MF03-30 kiểm tiếp tới khi đóng.

**Sửa sau thao tác thực tế.** Trên màn Lịch bảo trì, nội dung cũ mô tả nhắc Zone sẽ tạo việc chờ phân công. Màn hiện tại nêu đúng tác động của từng loại lịch, tách nút tạo lịch khỏi ô tìm và hiển thị “Đã phân công” trong lịch sử. Xem các ảnh `maintenance-history-{1440,768,390}.png` trong thư mục ca bảo trì. Ảnh trước ở FE `.local/paid-browser-farm_auth_tests_dcc23da712414f29/`, ảnh sau ở `.local/paid-browser-farm_auth_tests_c8f045d223e886a8/`. Ảnh ca A ở `test-results/farm-incident-an-owner-wit-e0855-rator-reads-the-open-record/`.

**Chạy lại.** Từ repo Backend, dùng `scripts/Test-Postgres.ps1 -BrowserTests -BrowserSpec farm-incident.spec.js -Configuration Release -FrontendPath <repo FE>` với `E2E_BUILD_PREVIEW=1`. Chạy B/C bằng `scripts/Test-Postgres.ps1 -PaidBrowserTests -Configuration Release -FrontendPath <repo FE>` với `E2E_INCIDENT_FIXTURE=1`. Chọn `E2E_BROWSER=msedge` cho cả hai lượt.

<a id="mf03-30"></a>

### MF03-30 · E2E theo ba vai trò đến khi đóng

| Loại | Ưu tiên | Trạng thái | Phụ thuộc | Ước lượng |
|---|---|---|---|---|
| Test | P0 | Done | 15, 23 | 2–4 giờ |

**Vị trí và dữ liệu.** Dùng quy trình sửa tại chỗ, một phiếu vật tư và một report bị trả. Tách kịch bản thay thiết bị legacy.

**Các bước**

1. KTV nộp plan, Admin duyệt, KTV đính kèm chứng từ và làm việc. Kiểm xuất vật tư có hai lượt duyệt và một movement/serial.
2. Nộp report, trả rồi nộp revision mới; Owner xác nhận đúng bản và Admin duyệt. Truy ngược incident → job → plan → phiếu → report → quyết định.

**Nghiệm thu.** Ca duyệt cuối xác minh job `CLOSED`, incident `RESOLVED`, lịch sử còn nguyên. Không phát sinh đổi serial điện tử.

**Kiểm thử hoặc bằng chứng.** API thật trên DB tạm và ảnh desktop/mobile. Phân biệt thiết bị giả với bằng chứng phần cứng thật; đánh dấu phần chưa thử.

**Kết quả ngày 09/12/2026 · `TESTED`.** 1/1 ca Edge đạt trên API thật và PostgreSQL tạm, dùng TestMailbox. Fixture dựng Farm, Zone, hợp đồng điện tử và liên kết lắp đặt. SQL tạo một cáp nguồn khả dụng, helper tạo tài khoản KTV qua API. Ba vai trò thực hiện các bước nghiệp vụ qua giao diện. [Ca nghiệm thu tái chạy được](../../e2e/service-closure.spec.js)

1. Owner báo sự cố #1 từ hợp đồng điện tử. Admin giao công việc #1. KTV bắt đầu, đề xuất sửa tại chỗ và Admin duyệt phương án #1.
2. KTV lập phiếu vật tư #1 cho một cáp. Admin duyệt số lượng, KTV khai serial `MF03-30-CAP-01` rồi Admin duyệt xuất và mở chứng từ #1. KTV đính kèm ảnh thỏa thuận và ghi nhận thực hiện phương án.
3. Báo cáo #1 ghi kết nối đạt, vận hành chưa đạt. Admin trả với lý do “Cố định lại đầu nối và kiểm tra vận hành lần nữa.” DB giữ công việc ở `REWORK` và sự cố ở `OPEN`. KTV gửi báo cáo #2 có biên bản và cả hai phép kiểm đạt. Trong khi chờ Owner, giao diện khóa nút duyệt cuối. Owner mở lại bản 1 ở chế độ lịch sử rồi xác nhận bản 2 trên mobile.
4. Admin duyệt bản 2 và mở lại được cả hai quyết định. DB có 10 sự kiện công việc, gồm đúng một lần trả và một lần đóng. Công việc ở `CLOSED`, sự cố ở `RESOLVED`, phương án ở `APPLIED`. Phiếu đã xuất chuyển sang diện đối soát `ReconciliationRequired` và giữ đúng một bút toán cho serial cáp. Liên kết lắp đặt của cảm biến giữ nguyên, số bản ghi thay thiết bị bằng 0.

**Bằng chứng và giới hạn.** Sáu ảnh trong FE `.local/paid-browser-farm_auth_tests_8fb561a7e68e6d30/service-closure-three-role-8e54e-ue-and-two-report-revisions/` ghi chứng từ và hai quyết định của Admin ở 1440 px, biểu mẫu KTV ở 768 px, xác nhận Owner và sự cố đã xử lý ở 390 px. Ảnh biên bản và kết quả kiểm cảm biến dùng dữ liệu mẫu. Phần cứng thật còn `UNVERIFIED`. Ca thay thiết bị hợp đồng giấy có bằng chứng API riêng tại MF03-15.

**Chạy lại.** Trong repo Backend, đặt `E2E_SERVICE_CLOSURE_FIXTURE=1` và `E2E_BROWSER=msedge` rồi chạy `scripts/Test-Postgres.ps1 -PaidBrowserTests -Configuration Release -FrontendPath <repo FE>`.

<a id="mf03-31"></a>

### MF03-31 · Diễn tập nâng cấp và bàn giao demo

| Loại | Ưu tiên | Trạng thái | Phụ thuộc | Ước lượng |
|---|---|---|---|---|
| Test | P0 | Todo | 27–30 | 2–4 giờ |

**Vị trí và dữ liệu.** Các migration MF03-03/16 trên DB tạm từ schema gốc cùng hai bản FE/API. Dữ liệu công khai giả và fixture có nguồn rõ ràng.

**Các bước**

1. Chuẩn bị hàng incident Farm-only, hợp đồng giấy/điện tử, job dở dang, report và movement cũ. Đo số hàng, liên kết và tồn trước/sau migration.
2. Chạy client cũ với Backend mới, chạy client mới, rồi thử quay về FE cũ trên cùng schema đã nâng cấp. Tổng hợp lỗi chưa đóng, môi trường và cách tái hiện.

**Nghiệm thu.** Không mất dữ liệu, FK, revision hoặc movement. Có kết quả test riêng cho từng môi trường, ca dùng không có quyền và ca rollback FE.

**Kiểm thử hoặc bằng chứng.** Lưu test report, số liệu đối soát và hướng dẫn demo ngoài Git cho file chạy tạm. Nêu rõ các task 32–35 vẫn đang chờ.

## Bàn giao

Chỉ công nhận đã hoàn thành phạm vi tương thích khi qua ca báo Farm-only, E2E sửa đến đóng, bảo trì đúng nguồn, cấp vật tư hai bước, gợi ý lắp lại và nâng cấp dữ liệu cũ. Tổng hợp riêng lỗi còn mở và người tiếp nhận.

