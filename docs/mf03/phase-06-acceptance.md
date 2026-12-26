# Phase 6 · Kiểm thử tích hợp, nâng cấp và nghiệm thu

[Kế hoạch tổng và thứ tự triển khai](../archive/MF03_IMPLEMENTATION_PLAN.md)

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
| [00–01 · Baseline](../archive/mf03/phase-00-baseline.md#mf03-01) | `4a55619a` / `5473f66d` | FE dùng fixture đạt 24/24. BE đạt 14/14 unit và 5/5 tích hợp trên PostgreSQL tạm với TestMailbox. Phase 0 ghi bản sửa harness dùng khi chạy. |
| [02–08 · Tiếp nhận](../archive/mf03/phase-01-incident-intake.md#mf03-08) | `142edf9c` / `8cc707f3` | Edge với API thật ghi sáu báo cáo và đối chiếu mã hồ sơ giữa Owner/Admin. Các lượt trước bao phủ migration, triệu chứng, gửi lại và khôi phục bản nháp. Lỗi tải và ngắt phản hồi trên trình duyệt dùng fixture. [Ca báo theo Farm](../../e2e/farm-incident.spec.js) · [Ca hợp đồng và Mission](../../e2e/incident-sources.spec.js) |
| [09–12 · Phân công và lịch](../archive/mf03/phase-02-assignment.md#mf03-12) | `52d25a80` / `ad41a45f` | Edge/API thật đã kiểm chọn lại thiết bị sau `422`. Lỗi tải `503` dùng fixture. Sáu ca tích hợp đã kiểm tranh lịch, quyền bắt đầu, job bảo trì giấy và nhắc Zone. Tại mốc 28, ca hai Admin trên Edge còn `UNVERIFIED`. Kết quả bổ sung ở [MF03-29](#mf03-29). |
| [13–15 · Phương án, báo cáo và đóng việc](../archive/mf03/phase-03-service-job.md#mf03-15) | `7b8fc7d6` / `977a3624` | Edge với fixture kiểm URL, breadcrumb, giá đã lưu và chứng từ theo phiên bản. Ba ca tích hợp trên PostgreSQL tạm kiểm sửa tại chỗ, trả báo cáo, xác nhận lại và thời điểm thay thiết bị giấy. [Ca điều hướng](../../e2e/service-job-navigation.spec.js) · [Ca đọc và duyệt báo cáo](../../e2e/service-report-review.spec.js) |
| [16–20 · Phiếu, duyệt lượng và xuất](../archive/mf03/phase-04-materials.md#mf03-16) | `1f12eb22` / `2344f998` | Migration có hai ca trên PostgreSQL tạm. Các ca HTTP kiểm quyền, version, giữ lượng, xuất nguyên tử, hủy vật tư chưa xuất và đối soát hàng đã xuất khi đổi KTV hoặc đóng việc. |
| [21–23 · Thao tác kho và tranh chấp](../archive/mf03/phase-04-materials.md#mf03-23) | `62e52eba` / `8c222c4f` | Edge/API thật kiểm phiếu KTV, hai Admin duyệt, tải lại chứng từ và quay về đúng phiếu. Lỗi mất quyền được mô phỏng. Năm ca tích hợp MF03-23 kiểm tranh kho, gửi lặp và quyền hợp đồng sau xuất. [Ca Edge vật tư](../../e2e/service-material-request.spec.js) |
| [24–27 · Chuyến quay lại của nhiệm vụ lắp đặt](../archive/mf03/phase-05-installation-return.md#mf03-27) | `73a1f964` / `33d51ffd` | B09 đạt 1/1 trên PostgreSQL tạm. MF03-26 kiểm UI gợi ý bằng Edge với fixture. Ca Edge riêng MF03-27 đạt 1/1 với API thật. Admin trả lịch và chốt qua UI, KTV nộp lại và Admin duyệt qua API. Nhiệm vụ 1 có báo cáo 2 và chuyến 2. Tuyến, email và thiết bị dùng fixture. [Ca Edge chốt chuyến](../../e2e/return-visit-scheduling.spec.js) |

**Giới hạn bàn giao.** Ca tổng `public-consultation.spec.js` ở lượt MF03-27 dừng khi đăng sản phẩm, trước bước lắp đặt. Chuỗi xuyên suốt ở hai mốc mã nguồn trên và phần cứng ngoài thực địa còn `UNVERIFIED`. MF03-29–31 dành cho E2E và diễn tập nâng cấp. Tại lượt MF03-27, các quy tắc mở rộng còn `PENDING`. Kết quả cho ba mốc và lời mời KTV được ghi ở phần bàn giao bên dưới. [Người phụ trách và điều kiện nghiệm thu MF03-32–35](pending-decisions.md)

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
| Test | P0 | Done | 27–30 | 2–4 giờ |

**Vị trí và dữ liệu.** Các migration MF03-03/16 trên DB tạm từ schema gốc cùng hai bản FE/API. Dữ liệu công khai giả và fixture có nguồn rõ ràng.

**Các bước**

1. Chuẩn bị hàng incident Farm-only, hợp đồng giấy/điện tử, job dở dang, report và movement cũ. Đo số hàng, liên kết và tồn trước/sau migration.
2. Chạy client cũ với Backend mới, chạy client mới, rồi thử quay về FE cũ trên cùng schema đã nâng cấp. Tổng hợp lỗi chưa đóng, môi trường và cách tái hiện.

**Nghiệm thu.** Không mất dữ liệu, FK, revision hoặc movement. Có kết quả test riêng cho từng môi trường, ca dùng không có quyền và ca rollback FE.

**Kiểm thử hoặc bằng chứng.** Lưu test report, số liệu đối soát và hướng dẫn demo ngoài Git cho file chạy tạm. Nêu rõ các task 32–35 vẫn đang chờ.

**Kết quả ngày 09/12/2026 · `TESTED`.** Edge đạt 4/4 lượt trên API thật và cùng PostgreSQL tạm `farm_auth_tests_fad8df19c6bde086`. Mốc gốc FE/BE là `3f29b01b` / `5473f66d`, mốc ứng dụng hiện hành là `cca027a2` / `58cfde1d`. Trước khi ghi, ca kiểm tra mã lượt chạy ở API và proxy FE, tên DB và cổng cluster. API gốc dùng SMTP giả loopback, API hiện hành dùng TestMailbox.

| Lượt | FE / API và chiều rộng Edge | Thao tác và kết quả | Tổng sự cố |
|---|---|---|---:|
| `baseline` | Gốc / gốc, 1440 px | Dựng ba sự cố theo Farm, hợp đồng giấy và serial điện tử ở schema `20261207120000_Mf01ReturnVisitScope`. Owner mở bản báo cáo 1 đã bị trả. | 3 |
| `old-client` | Gốc / hiện hành, 1440 px | Sau migration tới `20261208101253_Mf03MaterialDisposition`, Owner chọn hợp đồng giấy, thiết bị được giao và nhập mô tả. API trả `201 OPEN`. | 4 |
| `current` | Hiện hành / hiện hành, 390 px | Owner mở sự cố vừa gửi từ FE cũ, rồi nhập mô tả và chọn triệu chứng mất dữ liệu trên form theo Farm. API trả `201`, lưu `DATA_LOSS`. | 5 |
| `rollback` | Gốc / hiện hành, 768 px | Phục vụ lại đúng bundle gốc trên schema đã nâng cấp. Owner mở lại báo cáo 1 và sự cố mới số 5. DB vẫn lưu `DATA_LOSS`. | 5 |

**Đối soát.** Cuối mỗi lượt, số hàng và hash của 24 hàng lịch sử khớp theo từng bảng. Có 3 sự cố cũ, 1 công việc `REWORK` ở revision 7, 1 sự kiện, 1 báo cáo, 1 bút toán xuất lắp đặt, 5 thiết bị kho, 4 serial lắp, 4 cấu hình lắp, 2 hàng trong bảng `rental_contracts` và 2 lượt cấp. Hash chỉ so các cột thuộc schema gốc. Cả 43 định nghĩa khóa ngoại gốc còn trong 45 khóa ngoại đã xác thực trên 10 bảng sau nâng cấp. Tồn ở cả bốn lượt là 1 `Available`, 4 `Issued`. Ba lượt sau migration đều có 0 phiếu vật tư dịch vụ, 0 bút toán liên kết serial vật tư dịch vụ và trả `403` khi Owner đọc lịch sử kho Admin. Owner tiếp tục xem lịch sử báo cáo qua công việc được phép đọc.

**Tái hiện và tra bằng chứng.** Từ repo FE trên Windows có Edge, PostgreSQL, .NET SDK, dependencies FE đã cài và solution BE đã restore, chạy `./scripts/Test-Mf03Upgrade.ps1 -BackendPath '../GFA26SE110-backend'`. Trong FE, mở `.local/paid-browser-farm_auth_tests_fad8df19c6bde086/{baseline,old-client,current,rollback}/`. Mỗi thư mục có `.last-run.json`, và thư mục ca có `upgrade-evidence.json` cùng ảnh báo cáo. Tệp JSON ghi hash của từng bảng, danh sách khóa ngoại và bundle thực tế. Lượt rollback có thêm `rollback-incident.png`. Bundle gốc là `index-BqzKkSWS.js`, bundle hiện hành là `index-DFHYH0Ds.js`. Ở 768 px, nhãn “Open” trong bảng danh sách của FE gốc xuống dòng theo ký tự, phần chi tiết vẫn đọc được. Worker có cảnh báo truy vấn khi khởi tạo schema tạm và Vite có cảnh báo chunk/import. Harness kết thúc với mã 0. [Script diễn tập](../../scripts/Test-Mf03Upgrade.ps1) · [Ca Edge](../../e2e/mf03-upgrade.spec.js)

## Bàn giao

**Trình tự demo.** Các ca dưới đây có bộ dữ liệu riêng. Dùng ảnh và kết quả của từng ca để trình bày theo thứ tự sau.

1. Mở sự cố Owner báo theo Farm, sau đó mở cùng mã bằng tài khoản Admin. Cho xem kết quả tranh lịch của hai Admin và lịch sử bảo trì theo hợp đồng giấy hoặc Zone điện tử. [MF03-29](#mf03-29)
2. Theo hồ sơ sửa tại chỗ từ Owner sang Admin và KTV. Mở chứng từ xuất cáp sau hai lượt duyệt, so sánh báo cáo bị trả với bản Owner xác nhận, rồi xem trạng thái cuối của công việc và sự cố. [MF03-30](#mf03-30)
3. Trên nhiệm vụ lắp đặt, mở lý do giờ cũ hết hạn, báo cáo đã duyệt lại và chuyến số 2. Ca riêng đã đạt với API thật. Ca tổng từ danh mục công khai dừng ở bước đăng sản phẩm. Chuỗi đó và kiểm tra thiết bị thực địa còn `UNVERIFIED`. [MF03-27](../archive/mf03/phase-05-installation-return.md#mf03-27)
4. Mở ảnh báo cáo cũ ở hai bản FE, sau đó mở ảnh sự cố mới trên FE đã quay lui. Dùng bốn tệp JSON của cùng lượt diễn tập để đối chiếu revision, tồn và bút toán. [MF03-31](#mf03-31)

**MF03-32 · `TESTED`.** Trên Edge và DB tạm `farm_auth_tests_d6cf506cc98694ab`, cả bốn lượt baseline, FE cũ/API mới, FE mới/API mới và quay lui FE đều đạt. 24 hàng lịch sử trong 10 bảng khớp giá trị gốc, giữ đủ 43 khóa ngoại gốc. Trên FE cũ, Admin gửi biểu mẫu một mốc nhận HTTP 400, thấy lỗi ba mốc bằng tiếng Việt và sự cố vẫn mở để phân công trên FE mới. Ảnh `legacy-assignment-error.png` và bốn tệp `upgrade-evidence.json` ở `.local/paid-browser-farm_auth_tests_d6cf506cc98694ab/`. Ca quay lui dùng lại bundle FE cũ trên schema đã nâng cấp. Hạ schema còn `UNVERIFIED`. [Ca nâng cấp](../../e2e/mf03-upgrade.spec.js) · [Nghiệp vụ và bằng chứng xử lý hạn phản hồi](pending-decisions.md#mf03-32)

<a id="mf03-33"></a>

### MF03-33 · Báo giá và nghiệm thu sửa chữa điện tử · `TESTED`

Chủ hợp đồng có quyền tại Farm quyết định theo bản báo giá và báo cáo. Lượt triển khai giữ quy trình giấy cho việc đã mở trước nâng cấp. Ma trận vai trò, điều kiện và ngoại lệ nằm trong [phiếu MF03-33](pending-decisions.md#mf03-33). Ba ca API tích hợp trên PostgreSQL tạm đã đạt (một việc điện tử mới, hai trường hợp hồ sơ theo quy trình giấy). Vitest đạt 17/17 với API mô phỏng.

1. Edge trên API thật và PostgreSQL tạm, tài khoản fixture và TestMailbox. Owner ở 390 px từ chối 150.000 đồng. Khi Owner đang mở báo giá 300.000 đồng, một yêu cầu API đại diện cho lượt đồng ý khác. Admin thu hồi bản đã duyệt. Gửi từ màn cũ trả 409. Owner đọc lại, xem lịch sử và đồng ý bản mới 450.000 đồng. KTV ở 768 px chỉ ghi nhận thực hiện sau khi đủ duyệt.
2. Admin ở 1440 px duyệt xuất vật tư. KTV gửi báo cáo 1 với hai phép kiểm đạt. Owner phản ánh, Admin ghi hướng xử lý, KTV nộp bản 2. Owner xác nhận bản 2 rồi Admin đóng. SQL đối chiếu hai báo cáo, ba quyết định báo giá, chứng từ xuất và serial lắp ban đầu. Một ca MF03-33 và một ca hồi quy MF03-32 đạt. Ảnh trong FE `.local/paid-browser-farm_auth_tests_60fa9a8c12928f1f/`. Đối chiếu ảnh `revised-quote-390.png` trước sửa trong lượt `32f2aa88c9529734` và sau sửa ở lượt này. Màn quyết định hiện số tiền bản mới cạnh nút đồng ý và thu gọn các bản trước.
3. Diễn tập nâng cấp đạt 4/4 chặng với database tạm `farm_auth_tests_54d2be87db0a620f`. Bốn bộ `upgrade-evidence.json` và ảnh nằm trong FE `.local/paid-browser-farm_auth_tests_54d2be87db0a620f/`. Việc đang xử lý giữ revision 7 và cờ điện tử bằng false. Rollback trong bài tập là quay lại client cũ trên schema mới.
4. Phần cứng thật, hạ schema có dữ liệu điện tử và toàn bộ hành trình từ tư vấn MF01 chưa được chạy ở bước này. Helper sửa chữa dùng chung với hành trình tư vấn đã được cập nhật. Phần thu tiền/bồi thường giao phụ trách hợp đồng. Đổi serial thuộc MF03-34. [Ca Edge nghiệp vụ](../../e2e/service-closure.spec.js) · [Ca diễn tập](../../e2e/mf03-upgrade.spec.js)

<a id="mf03-34"></a>

### MF03-34 · Thay serial cùng SKU · `TESTED`

1. KTV mở công việc, chọn serial đã duyệt xuất, ghi tháo, xác nhận lắp. Khoảng giữa hai mốc hiển thị chờ lắp. Form UAV/gateway yêu cầu mã đã đăng ký, cảm biến dùng node cũ. Vị trí mặc định theo hồ sơ. Nếu điều chỉnh, phải nhập đủ hai tọa độ hợp lệ. Khi chờ ACK, KTV có thể ghi bằng chứng, đọc lại xác nhận và tiếp tục sau khi đủ hai ACK mỗi cụm.
2. Trên Edge với API giả lập, KTV nhập và nộp báo cáo, Owner xem đúng phiên bản, Admin duyệt cuối. Ca đối soát kiểm dữ liệu rỗng, tải lại sau lỗi, giờ thu sai/đúng đến microsecond, bảo vệ bản nháp và quyết định duyệt/loại. Hai kịch bản đạt trên Edge tại 1440, 768 và 390 px. Ảnh sau sửa ở `.local/mf03-34-review/final/`. [Thay serial](../../e2e/service-serial-replacement.spec.js) · [Đối soát](../../e2e/serial-time-review.spec.js)
3. API Backend trên PostgreSQL tạm với TestMailbox đã kiểm hành trình cho cảm biến, UAV, gateway cảm biến và gateway UAV nối hai Zone, gồm chặn thiếu ACK, chặn duyệt sớm, cấp quyền tại mốc duyệt và gửi lại quyết định cuối. Ca UAV có lịch Mission xác minh chặn lắp và giữ nguyên dữ liệu. Phần cứng thật, hạn ACK và các ngưỡng chất lượng riêng theo SKU cần bằng chứng MF02/KTV tại vườn.

<a id="mf03-35"></a>

### MF03-35 · Chuyến bổ sung và thực nhận theo serial · `TESTED`

**Đường vào web.** Mở **Bảo trì và sửa chữa**, chọn công việc rồi chọn **Chuyến dịch vụ**. Mỗi lượt có URL `/app/service-jobs/{id}?visit={number}`. Lượt hiện hành của việc cũ bắt đầu từ 1. Người dùng quay về cùng công việc hoặc mở lịch sử qua tên lượt.

1. **KTV** mở việc đang thực hiện. Điền việc đã làm, hạng mục còn lỗi và lý do dừng. Thêm SKU/số lượng nếu cần. Gửi tiến độ rồi kê đủ serial khi về HQ. Với hàng hỏng/thiếu, ghi hiện trạng. **Owner** mở cùng lượt để đọc lịch và tiến độ.
2. **Admin** đối chiếu chứng từ thực nhận từng serial. Chọn tình trạng và ghi căn cứ. Khi cần quay lại Farm, nhập ba mốc lịch, KTV và ghi chú. Nếu thiếu kho hoặc quyền cấp đã đổi, xử lý nguyên nhân rồi gửi lại. Mở lượt 2, tải lại URL rồi quay về lượt 1 kiểm tra biên nhận.
3. **KTV** nhận lời mời lượt kế tiếp trên cùng hồ sơ. Khi đủ kết quả, chuyển nghiệm thu theo MF03-33/34. Với hàng giao trễ, **Admin** mở lại đúng lượt và xác nhận theo chứng từ kể cả sau khi việc đóng.

| Ca đã chạy ngày 09/12/2026 | Kết quả |
|---|---|
| T08 · Lượt tiếp theo | API chặn xếp trước khi về, hai lệnh cùng revision chỉ tạo một lượt. Edge kiểm số lượng sai, giờ quá khứ, 409 khi hết spare và khi lượt cấp giấy bị giải phóng. Bản nháp lịch còn nguyên sau nhận kho. Khi đủ điều kiện, cùng ID công việc có lượt 2 và đọc lại được lượt 1. |
| T10 · Bảng kê, nhận và nhận trễ | Integration đối chiếu bốn serial, chặn bảng kê thiếu và KTV ký nhận thay Admin. Chứng từ gửi lại có cùng kết quả, số movement đúng theo serial. Hàng nhận sau khi đóng vẫn có biên nhận. Edge kiểm biểu mẫu thiếu hiện trạng/chứng từ, màn Owner ẩn serial và Admin đọc lại chứng từ đã lưu. |

**Bằng chứng.** Nhóm integration `Electronic_serial_replacement_opens_only_on_final_approval` đạt 5/5 trên PostgreSQL tạm và TestMailbox, gồm biến thể `follow-up`. Kết quả lưu ngoài Git ở Backend trong `tests/FarmMonitoring.IntegrationTests/TestResults/bao09_BILLY_2026-12-09_03_28_15_net10.0.trx`. Sau khi siết lại điều kiện lượt cấp giấy, Edge chạy `e2e/service-closure.spec.js` đạt 3/3 qua API thật trên DB tạm `farm_auth_tests_70bf5b62b4b7a0c4`. Ba ảnh chụp ở 1440 px (Admin), 768 px (KTV) và 390 px (Owner) nằm trong `.local/paid-browser-farm_auth_tests_70bf5b62b4b7a0c4/service-closure-records-an-c6dfb-econd-visit-on-the-same-job/`. Fixture tạo công việc, thiết bị và tài khoản. Độ trễ và lỗi 503 lúc mở lịch sử được mô phỏng. Hàng và chứng từ vật lý tại kho còn `UNVERIFIED`. [Chính sách còn mở](pending-decisions.md#mf03-35)
