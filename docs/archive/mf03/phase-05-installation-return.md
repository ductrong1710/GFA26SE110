# Phase 5 · Gợi ý lịch quay lại khi lắp đặt thiếu hoặc hỏng thiết bị

[Kế hoạch tổng và thứ tự triển khai](../MF03_IMPLEMENTATION_PLAN.md)

**Đầu ra.** Hiện ngày gợi ý có căn cứ hoặc lý do cần Admin sắp lịch. Chỉ quy trình lắp đặt hiện có được chốt chuyến và phát thông báo.

**Điều kiện bắt đầu.** Có Installation Job, chuyến, dữ liệu báo cáo thiếu/chưa hoàn thành và quyền thao tác theo ngữ cảnh. Phụ thuộc tích hợp MF01/MF02.

## Điểm vào trong mã nguồn

- BE `src/FarmMonitoring.Infrastructure/Repositories/Installations/InstallationFieldRepository.Supplements.cs`, `InstallationFieldRepository.Reports.cs`, `InstallationJobRepository.cs`, `src/FarmMonitoring.Api/Controllers/Installations/InstallationFieldController.cs`.
- FE `src/components/app/InstallationFieldWork.jsx`, `src/pages/app/InstallationJobsPage.jsx`; scenario có sẵn `e2e/installation-return-visit.js`.
- Các lệnh `POST /api/installation-jobs/{id}/field-work/trip/schedule` và `…/trip/revise-schedule` đã có. Khi có phạm vi thiếu đã chốt, giờ hẹn phải khớp báo cáo đã duyệt. Cần đổi thì trả để KTV và khách hàng thống nhất lại.

## Task theo thứ tự thực hiện

<a id="mf03-24"></a>

### MF03-24 · Chốt nguồn dữ liệu cho gợi ý lắp lại

| Loại | Ưu tiên | Trạng thái | Phụ thuộc | Ước lượng |
|---|---|---|---|---|
| Integration | P1 | Done | 01 | 1–3 giờ |

**Vị trí và dữ liệu.** `InstallationFieldRepository.Supplements.cs`, `TechnicianCalendar.cs`, kho và giao diện báo cáo lắp.

**Các bước**

1. Lần theo report chưa hoàn thành, trip trước, số lượng thiếu, SKU đang giữ, tuyến và lịch KTV. Lập bảng điều kiện sẵn dùng theo từng dạng báo cáo.
2. Đối chiếu quyền xem job, quyền đề xuất và quyền duyệt; ghi điểm tích hợp trong handover. Ghi rõ các lý do không tính được ngày.

**Nghiệm thu.** Xác định được đúng Installation Job/report/trip. Gợi ý không tạo Service Job thứ hai hoặc thay đổi quyết định trên báo cáo đã duyệt.

**Kiểm thử hoặc bằng chứng.** Đối chiếu ca `installation-return-visit` có dữ liệu thực từ harness và ca thiếu dữ liệu; lưu ví dụ đầu vào/đầu ra đã loại bỏ dữ liệu nhạy cảm.

**Kết quả 08/12/2026 · `DESIGNED`.** Màn báo cáo lấy nhiệm vụ từ URL, chuyến hiện tại theo số chuyến và báo cáo theo đúng nhiệm vụ, chuyến, phiên bản. Thời điểm về HQ lấy từ chuyến thực tế. Báo cáo lưu ảnh chụp dữ liệu tại lúc nộp nên có thể chưa có mốc về. Admin và KTV phụ trách được đọc; KTV đề xuất trong bản nháp, Admin duyệt hoặc trả và chốt chuyến.

| Dạng hồ sơ | Dữ liệu sẵn có | Cách dùng trên màn hình |
|---|---|---|
| KTV đang lập hoặc sửa báo cáo chưa hoàn thành | Yêu cầu từng dòng, kết quả kiểm thử và vị trí đã xác nhận của chuyến hiện tại; bản nháp riêng của KTV | Tính phạm vi thiếu tạm thời. Giữ giờ KTV đã nhập. Khi thiếu căn cứ, hiển thị lý do để KTV trao đổi với Admin và khách trước khi gửi. |
| Báo cáo đã nộp có `shortages` | Số cần, đạt và thiếu theo dòng, Zone, SKU; giờ đề xuất và trạng thái duyệt | Bản chờ duyệt chỉ để xem. Khi đã duyệt, dùng đúng giờ đã thống nhất. Muốn đổi, Admin trả để KTV xác nhận lại. |
| Báo cáo chưa hoàn thành không có `shortages` | Hồ sơ cũ, mở rộng Zone, bổ sung thiết bị hoặc chuyển đổi cây trồng dùng các lỗi chưa thay và mốc giữ kho | Phân biệt thiếu dữ liệu với số thiếu bằng 0. Khi lỗi chưa được giữ đủ hàng, chuyển Admin kiểm tra kho. |
| Báo cáo hoàn thành, phiên bản cũ hoặc chuyến bổ sung đã được tạo | Trạng thái báo cáo, mã chuyến và lịch sử của cùng nhiệm vụ | Mở kết quả hoặc chuyến hiện hành. Báo cáo lịch sử không sinh đề xuất mới. |

**Ví dụ đã đối chiếu.** Trong ca [quay lại lắp đặt](../../../e2e/installation-return-visit.js), một dòng có 2 thiết bị cần lắp, 1 đạt, 1 thiếu. KTV đề xuất cùng giờ ngày hôm sau, chuẩn bị 20 phút và lắp 35 phút. Lệnh chốt trước khi về HQ trả 409. Sau khi về, đổi giờ thêm một tiếng cũng trả 409. Đúng giờ đã duyệt thì tạo chuyến số 2 trên cùng nhiệm vụ.

**Kết quả MF03-25.** GET trả giờ đã duyệt khi job, báo cáo/chuyến hiện hành, xác nhận về HQ, kho, hai chiều tuyến và lịch KTV đều đạt. Nếu thiếu điều kiện, trả `needsScheduling`, timestamp null và lý do. Trong chuyến đầu, KTV vẫn nhập giờ đã thống nhất với khách để gửi báo cáo trước khi về HQ; GET chỉ đọc, còn lệnh ghi kiểm tra lại.

<a id="mf03-25"></a>

### MF03-25 · Thêm truy vấn gợi ý chỉ đọc

| Loại | Ưu tiên | Trạng thái | Phụ thuộc | Ước lượng |
|---|---|---|---|---|
| BE | P1 | Done | 24 | 2–4 giờ |

**Vị trí và dữ liệu.** GET `/api/installation-jobs/{jobId}/field-work/return-visit-suggestion`; `data` trả `{ status, proposedReturnVisitAt, reason }`. `suggested` dùng đúng giờ đã duyệt; `needsScheduling` để timestamp null và nêu nguyên nhân. Admin và KTV đang được giao qua kiểm tra scope trước khi đọc.

**Các bước**

1. Chọn chuyến thật mới nhất và báo cáo chưa hoàn thành mới nhất của chuyến; yêu cầu job đang chờ chuyến bổ sung, report đã duyệt có snapshot, chuyến đã về HQ thật và giờ đề xuất còn trong tương lai.
2. Tính khả năng kho theo snapshot, preview đủ tuyến đi/về và kiểm lịch KTV toàn khoảng chuẩn bị/di chuyển/làm việc/về. Nếu mọi điều kiện đạt, chỉ trả lại đúng giờ đã duyệt.
3. Nếu thiếu đầu vào hoặc có xung đột, trả `needsScheduling` với timestamp null và lý do. Khi ghi lịch/chuyến, quy trình hiện hành kiểm tra lại trạng thái, revision, kho và lịch.

**Nghiệm thu.** Hai lần GET không tạo trip, không giữ người/tồn, không gửi notification. Hết hiệu lực giữa xem và lưu thì lệnh ghi từ chối theo luồng cũ.

**Kiểm thử hoặc bằng chứng.** Build solution đạt 0 warning/0 error. Harness `scripts/Test-Postgres.ps1` trên PostgreSQL tạm/TestMailbox: `B09_scopes_field_work_keeps_calendar_locked_and_reserves_replacement` đạt 1/1; gồm chưa duyệt, chưa về HQ, sai quyền, hết tồn, lịch bận do ServiceJob, tuyến lỗi, gợi ý lặp và so sánh trip/revision/notification/hold/reservation trước/sau GET. Routing dùng fixture `AsymmetricRouting`; kho/hồ sơ dùng dữ liệu seed, không phải API ngoài harness. API deployed và UI chưa kiểm tra trong MF03-25; UI thuộc MF03-26.

<a id="mf03-26"></a>

### MF03-26 · Hiện gợi ý giờ quay lại cho KTV và Admin

| Loại | Ưu tiên | Trạng thái | Phụ thuộc | Ước lượng |
|---|---|---|---|---|
| FE | P1 | Done | 25 | 2–3 giờ |

**Vị trí và dữ liệu.** `InstallationFieldWork.jsx` tải lười GET `/api/installation-jobs/{jobId}/field-work/return-visit-suggestion` khi mở khu vực gợi ý chuyến quay lại; tái sử dụng `JobAssignmentForm` và `proposedReturnVisitAt` đã duyệt. Endpoint chỉ có gợi ý hữu ích sau khi job chờ chuyến bổ sung, report được duyệt và chuyến đã xác nhận về HQ. Giờ KTV nhập khi gửi report ban đầu vẫn được giữ nguyên.

**Các bước**

1. Trong nhiệm vụ chờ bổ sung có chuyến đã về trụ sở, Admin hoặc KTV phụ trách mở gợi ý ở tab Báo cáo. Cũng có thể mở từ Thiết bị (Admin) hoặc Sự cố và dự phòng (KTV). Khi mở, màn hình hiện trạng thái tải. Backend đối chiếu báo cáo của chuyến hiện hành.
2. Khi có `suggested`, cả hai vai trò xem giờ Việt Nam. Nếu được phép chỉnh, Admin có thể nhập giờ hoặc chọn “Dùng giờ gợi ý”, sau đó tính tuyến và kiểm lịch trước khi xác nhận. Khi bảng thiếu đã duyệt khóa giờ, form dùng đúng giờ của báo cáo. Bản nháp lập lịch được giữ khi đóng/mở gợi ý hoặc chuyển tab trong cùng hồ sơ và phiên bản.
3. Với `needsScheduling`, màn hình hiện lý do để Admin xử lý. Lỗi API có nút “Thử lại”. Kết quả rỗng hoặc thiếu giờ hợp lệ hiện “Chưa có dữ liệu gợi ý giờ quay lại.” Các trường hợp này giữ nguyên giờ đang soạn. KTV chỉ có quyền xem.

**Nghiệm thu.** GET chỉ đọc và tải khi người dùng mở khu vực; gợi ý không tự tạo chuyến hoặc chốt lịch. Admin và KTV giữ đúng job/report/trip; thao tác lưu hiện có kiểm tra lại điều kiện.

**Kiểm thử hoặc bằng chứng.** Build Vite đạt. Edge dùng API giả lập tại URL chi tiết nhiệm vụ, gồm Admin 1440 px (áp dụng gợi ý, giữ giờ tự nhập khi chuyển tab, lỗi và thử lại ra kết quả rỗng), Admin 768 px (giờ khóa), KTV 390 px (thiếu hàng, chỉ xem). Cả ba ca chỉ gửi GET, màn hình vừa chiều ngang. Ảnh cục bộ ở `.local/mf03-26-edge/`. MF03-27 đã kiểm thêm thao tác chốt chuyến từ Edge trên Backend thật của harness.

<a id="mf03-27"></a>

### MF03-27 · Kiểm từ đề xuất đến tạo chuyến có duyệt

| Loại | Ưu tiên | Trạng thái | Phụ thuộc | Ước lượng |
|---|---|---|---|---|
| Test | P1 | Done | 26 | 2–4 giờ |

**Vị trí và dữ liệu.** Mở rộng `e2e/installation-return-visit.js` và ca tích hợp field-work. Chạy chung với luồng lắp bổ sung hiện có.

**Các bước**

1. Tạo ca hợp lệ và ca kho/lịch vừa thay đổi. Thử lưu ngày khác giờ trong báo cáo đã duyệt.
2. Đi theo đường trả để thống nhất lại ngày rồi duyệt, lập chuyến và đối chiếu thông báo cùng mốc kế hoạch.

**Nghiệm thu.** Trước duyệt chưa phát sinh chuyến. Sau duyệt chỉ tạo chuyến hợp lệ. Khi thiếu dữ liệu màn hình nêu đúng lý do.

**Kết quả.** Backend kiểm lại tồn kho khi Admin chốt chuyến có bảng thiếu. Nếu tồn hoặc lịch KTV vừa thay đổi, lệnh trả 409. Admin có thể yêu cầu xác nhận lại lịch, KTV nộp giờ mới và Admin duyệt trước khi chốt chuyến. Chuyến số 2 lưu đúng mã báo cáo mới và giờ hẹn đã duyệt.

**Bằng chứng.** B09 đạt 1/1 trên PostgreSQL tạm với hộp thư kiểm thử. Ca kiểm kho và lịch thay đổi sau gợi ý, từ chối giờ khác hoặc bản chưa duyệt, gửi lặp và một thông báo cho mỗi kênh Web/email. Edge đạt 1/1 với Backend thật trên PostgreSQL tạm. Admin thấy lý do khi giờ cũ hết hạn, trả báo cáo, tính tuyến và bấm xác nhận sau khi KTV gửi lại và Admin duyệt qua API. Nhiệm vụ 1, báo cáo 1 → 2, chuyến 1 → 2. Bộ chạy `MF03_RETURN_VISIT_FIXTURE=1` dùng `Test-Postgres.ps1 -PaidBrowserTests -FrontendPath <repo FE>`. Ảnh và tệp đối chiếu nằm trong `.local/paid-browser-farm_auth_tests_79f39d969b9ae5b4/` ở FE. Tuyến, thiết bị và email dùng dữ liệu kiểm thử.

**Giới hạn.** Kịch bản tổng `public-consultation.spec.js` dừng ở bước đăng sản phẩm công khai trước khi tạo hồ sơ lắp đặt. Chuỗi xuyên suốt từ danh mục công khai còn `UNVERIFIED`. Ca riêng dùng cùng đoạn kiểm tra lập chuyến trong `e2e/installation-return-visit.js`.

## Bàn giao

Bàn giao ví dụ gợi ý có ngày và `needsScheduling`, kết quả hồi quy thu hồi/lắp bổ sung, cùng điểm MF02 còn phụ thuộc. Phase 6 dùng đúng revision đã kiểm.

