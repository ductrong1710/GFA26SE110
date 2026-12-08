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

**Ví dụ đã đối chiếu.** Trong ca [quay lại lắp đặt](../../e2e/installation-return-visit.js), một dòng có 2 thiết bị cần lắp, 1 đạt, 1 thiếu. KTV đề xuất cùng giờ ngày hôm sau, chuẩn bị 20 phút và lắp 35 phút. Lệnh chốt trước khi về HQ trả 409. Sau khi về, đổi giờ thêm một tiếng cũng trả 409. Đúng giờ đã duyệt thì tạo chuyến số 2 trên cùng nhiệm vụ.

**Đầu ra dự kiến của MF03-25.** Với ca trên, nếu giờ đã duyệt còn khả thi theo kho, tuyến và lịch KTV thì trả chính giờ đó. Nếu thiếu tuyến về hoặc thiếu mốc về HQ thì trả `needsScheduling`, để trống ngày gợi ý và nêu nguyên nhân. Trong chuyến đầu, KTV vẫn có thể nhập giờ đã trao đổi với khách để nộp báo cáo trước khi về HQ. Đây là ví dụ thiết kế cho truy vấn sắp làm. Lượt này đối chiếu bằng chứng harness B9.9 đã có và chạy lại 2/2 unit test tính số thiếu, gồm ca có yêu cầu nhưng chưa có serial.

<a id="mf03-25"></a>

### MF03-25 · Thêm truy vấn gợi ý chỉ đọc

| Loại | Ưu tiên | Trạng thái | Phụ thuộc | Ước lượng |
|---|---|---|---|---|
| BE | P1 | Todo | 24 | 2–4 giờ |

**Vị trí và dữ liệu.** Đề xuất GET `/api/installation-jobs/{id}/field-work/return-visit-suggestion` trên module field-work; trả ngày ứng viên hoặc `needsScheduling` kèm lý do.

**Các bước**

1. Xác minh người đọc và scope của job. Tìm trong khoảng yêu cầu bằng dữ liệu tuyến, lịch KTV, mốc về của chuyến trước và điều kiện kho đã xác định ở MF03-24.
2. Nếu chưa đủ đầu vào hoặc không có ứng viên, trả trạng thái cần sắp lịch. Tách việc đọc gợi ý khỏi lệnh ghi chính thức; lệnh lưu kiểm lại điều kiện.

**Nghiệm thu.** Hai lần GET không tạo trip, không giữ người/tồn, không gửi notification. Hết hiệu lực giữa xem và lưu thì lệnh ghi từ chối theo luồng cũ.

**Kiểm thử hoặc bằng chứng.** Integration test có ứng viên, hết tồn, bận, chưa về HQ, tuyến thiếu và sai quyền; so sánh số lượng bản ghi trước/sau GET.

<a id="mf03-26"></a>

### MF03-26 · Hiện ngày gợi ý trong bản đề xuất của KTV

| Loại | Ưu tiên | Trạng thái | Phụ thuộc | Ước lượng |
|---|---|---|---|---|
| FE | P1 | Todo | 25 | 2–3 giờ |

**Vị trí và dữ liệu.** `InstallationFieldWork.jsx`; tái sử dụng form chuyến và `proposedReturnVisitAt` hiện tại.

**Các bước**

1. Tải gợi ý lúc chuẩn bị phần lịch quay lại. Hiện ngày giờ Việt Nam và thao tác đưa vào draft; cho giữ đề xuất đã nhập khi tải lại.
2. Khi `needsScheduling`, để trống ngày và hiện lý do cùng người xử lý tiếp. Sau khi đã duyệt, dùng thao tác xin thống nhất lại ngày nếu cần đổi.

**Nghiệm thu.** Ngày gợi ý không tự điền thành một lịch đã chốt. Admin và KTV quay về đúng job/report/trip.

**Kiểm thử hoặc bằng chứng.** Vitest lỗi/rỗng, đổi báo cáo, phản hồi chậm; Edge 1440/768/390 với ca cần Admin.

<a id="mf03-27"></a>

### MF03-27 · Kiểm từ đề xuất đến tạo chuyến có duyệt

| Loại | Ưu tiên | Trạng thái | Phụ thuộc | Ước lượng |
|---|---|---|---|---|
| Test | P1 | Partial | 26 | 2–4 giờ |

**Vị trí và dữ liệu.** Mở rộng `e2e/installation-return-visit.js` và ca tích hợp field-work. Chạy chung với luồng lắp bổ sung hiện có.

**Các bước**

1. Tạo ca hợp lệ và ca kho/lịch vừa thay đổi. Thử lưu ngày khác giờ trong báo cáo đã duyệt.
2. Đi theo đường trả để thống nhất lại ngày rồi duyệt, lập chuyến và đối chiếu thông báo cùng mốc kế hoạch.

**Nghiệm thu.** Trước duyệt chưa phát sinh chuyến. Sau duyệt chỉ tạo chuyến hợp lệ. Khi thiếu dữ liệu màn hình nêu đúng lý do.

**Kiểm thử hoặc bằng chứng.** PostgreSQL tạm, TestMailbox và Edge. Ghi ID report/trip trong bằng chứng cục bộ, đánh dấu rõ phần thiết bị được giả lập.

## Bàn giao

Bàn giao ví dụ gợi ý có ngày và `needsScheduling`, kết quả hồi quy thu hồi/lắp bổ sung, cùng điểm MF02 còn phụ thuộc. Phase 6 dùng đúng revision đã kiểm.

