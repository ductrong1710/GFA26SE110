# Dữ liệu demo MF-03 trên máy local

Ngày tạo: 01/12/2026. Database: `UAV`, PostgreSQL localhost:5432.

Đây là dữ liệu giả lập riêng cho kiểm thử, không phải hợp đồng, chữ ký hoặc nghiệm thu thực tế. Không thay đổi tài khoản Admin, mật khẩu tài khoản cũ hoặc dữ liệu người dùng đã tạo. Các hồ sơ lắp đặt nền được đánh dấu demo để tạo thiết bị thuê; chúng không phải bằng chứng đã chạy đầy đủ MF-02.

## Tài khoản và phạm vi

| Tài khoản | Vai trò | Dữ liệu |
| --- | --- | --- |
| `mf03.owner@example.com` | Chủ nông trại A | Nông trại #1, khu vực #1, hợp đồng #1, 6 thiết bị thuê |
| `mf03.owner.b@example.com` | Chủ nông trại B | Nông trại #2, khu vực #2, hợp đồng #2, 4 thiết bị thuê |
| `mf03.tech.a@example.com` | Kỹ thuật viên A | Dùng để thử nhận/từ chối; được giao công việc lắp đặt #3 |
| `mf03.tech.b@example.com` | Kỹ thuật viên B | Dùng để nhận phân công lại và thực hiện MF-03 |
| `mf03.engineer@example.com` | Kỹ sư nông nghiệp | Hồ sơ tư vấn/lắp đặt demo |

Mật khẩu tài khoản mới nằm trong thông tin bàn giao và file local bị Git bỏ qua: `B:\KY9\GFA26SE110-backend\.local\mf03-demo-data-20261201.json`. Tài khoản đã có giữ nguyên mật khẩu.

## Thiết bị cho các kịch bản

| Mã thiết bị của Owner A | Assignment ID | Kịch bản gợi ý |
| --- | --- | --- |
| `MF03-A-SN-01` | 1 | Sửa miễn phí; kỹ thuật viên từ chối rồi phân công lại |
| `MF03-A-SN-02` | 2 | Sửa có phí; Owner duyệt/từ chối; yêu cầu làm lại |
| `MF03-A-SN-03` | 3 | Thay cảm biến, cấp/nhận vật tư |
| `MF03-A-SN-04` | 4 | Bảo trì định kỳ |
| `MF03-A-UAV-01` | 5 | Sửa hoặc thay thiết bị bay |
| `MF03-A-GW-01` | 6 | Sửa hoặc thay bộ thu dữ liệu |

Owner B có `MF03-B-SN-01`, `MF03-B-SN-02`, `MF03-B-UAV-01`, `MF03-B-GW-01` với assignment #7–10. Dùng để kiểm tra quyền giữa hai chủ nông trại.

Thiết bị dự phòng chưa cấp cho hợp đồng hay công việc: mỗi nông trại có `MF03-{A/B}-SN-SPARE-1`, `MF03-{A/B}-SN-SPARE-2`, `MF03-{A/B}-UAV-SPARE`, `MF03-{A/B}-GW-SPARE`. Khi thay cảm biến ở farm A, chọn cảm biến dự phòng A.

Thiết bị demo không kết nối phần cứng thật, không có số đo hoặc telemetry giả. Trạng thái mất kết nối là bình thường và không ngăn báo lỗi MF-03. Không có nhiệm vụ bay đang giữ các thiết bị demo.

## Bắt đầu test

1. Đăng nhập Owner A ở `http://localhost:5173/dang-nhap`.
2. Mở `http://localhost:5173/app/device-incidents`.
3. Chọn **Chọn thiết bị thuê** → **Hợp đồng #1** → `MF03-A-SN-01`.
4. Nhập mô tả, thêm ảnh mẫu nếu cần, bấm **Gửi báo cáo sự cố**.
5. Chuyển Admin, mở sự cố vừa tạo để phân công. Các bước chi tiết xem `MF03_DEMO.md` và hướng dẫn thao tác trong hội thoại.

Chưa tạo sẵn incident hoặc service job để bạn tự chạy quy trình từ đầu. Chưa chấp nhận công việc, duyệt báo giá, nhận vật tư hay nghiệm thu MF-03 thay bạn. Chi phí công, đi lại, linh kiện có thể nhập thủ công trong phương án rồi Admin chốt giá; không cần dữ liệu kho hoặc thanh toán online.

## Bảo trì định kỳ

### Bảo trì theo hợp đồng thuê (cập nhật 01/12/2026)

- Thời hạn thuê khi lập đề xuất: **1–12 tháng**. Bảo trì mỗi **3 tháng theo lịch**, tính từ ngày bắt đầu hợp đồng; thông báo Admin và chủ hợp đồng trước **7 ngày**.
- Khi hợp đồng hoạt động, hệ thống tạo lịch riêng cho từng thiết bị thuê. Admin vào `/app/maintenance-schedules` xem lịch có nhãn **3 tháng · Nhắc trước 7 ngày**. Đây là lịch tự quản lý theo hợp đồng, không sửa chu kỳ hoặc tắt bằng form lịch bổ sung.
- Đến thời điểm nhắc, hệ thống tạo công việc **chờ phân công** và thông báo. Admin mở `/app/service-jobs`, chọn công việc bảo trì, chọn kỹ thuật viên rảnh và ngày đến sửa rồi phân công. Kỹ thuật viên nhận hoặc từ chối; sau khi nhận, tiếp tục phương án → duyệt chi phí/vật tư nếu có → thực hiện → báo cáo → chủ xác nhận → Admin đóng như MF-03.
- Hợp đồng kết thúc trước kỳ bảo trì không sinh công việc cho kỳ đó. Hợp đồng 1–2 tháng không có kỳ bảo trì quý. Việc thay thiết bị vẫn giữ mốc hợp đồng và chuyển công việc kỳ tiếp theo sang thiết bị hiện hành.
- Đã kiểm tra API local: lịch tự động **#2–#11** cho 10 thiết bị của hợp đồng #1/#2; kỳ kế tiếp **24/02/2027**, nhắc **17/02/2027**. Vì chưa đến ngày nhắc nên hiện chưa có công việc tự sinh cho các kỳ này. Không đổi ngày hợp đồng demo để giả lập thời gian trên database đang dùng.
- Logic thời điểm nhắc, tạo một lần khi chạy đồng thời và theo thiết bị thay thế đã được kiểm tra bằng PostgreSQL test riêng. Thông báo trên web được lưu cùng giao dịch; gửi email thực tế phụ thuộc cấu hình email của môi trường.

### Lịch bổ sung để thử nhanh thao tác MF-03

Lịch bảo trì **#1**, thiết bị `MF03-A-SN-04`, chu kỳ 30 ngày. **Đang tắt** để không tự phát sinh công việc trước lúc test.

Admin mở `/app/maintenance-schedules` → mở lịch #1 → chỉnh ngày bảo trì tiếp theo thành vài phút trong tương lai → chọn bật lịch → lưu. Giữ BE chạy và tải lại sau khi đến hạn. Công việc sinh ra phải chờ Admin phân công.

## Test quay lại MF-02 và xung đột lịch

Công việc lắp đặt **#3**, farm A, Technician A, lịch **02/12/2026 09:00–11:00 (giờ Việt Nam)**. Đây là lịch mẫu, cần đổi sang tương lai nếu ngày test đã qua.

Admin vào `/app/installation-jobs` → mở công việc #3 → cấp thiết bị `MF03-A-UAV-INSTALL`. Sau đó Technician A mở công việc, bắt đầu và thử báo thiếu/hỏng, yêu cầu lịch quay lại; Admin xét duyệt trong cùng công việc.

Khoảng giờ này cũng dùng để kiểm tra phân công MF-03 trùng lịch MF-02. Hệ thống giữ khoảng đệm 30 phút; chọn ngày/giờ khác khi muốn thực hiện luồng thành công.

## Ảnh mẫu để tải lên khi test

Thư mục: `B:\KY9\GFA26SE110\.local\mf03-demo-evidence`.

- `01-thoa-thuan.png`: thỏa thuận dịch vụ.
- `02-bao-hanh.png`: bằng chứng bảo hành.
- `03-thiet-bi-cu.png`: thiết bị cũ `MF03-A-SN-03`.
- `04-thiet-bi-moi.png`: thiết bị mới `MF03-A-SN-SPARE-1`.
- `05-ban-giao.png`: biên bản bàn giao.
- `06-bao-loi.png`: ảnh báo sự cố.

Tất cả ảnh ghi rõ DEMO, không phải chứng từ thực tế. Chỉ dùng cho môi trường local.

## Đã kiểm tra

- Cả năm tài khoản demo đăng nhập được qua API thật.
- Owner A thấy đúng một farm, hợp đồng #1 với 6 thiết bị.
- Owner B thấy đúng một farm, hợp đồng #2 với 4 thiết bị.
- Mỗi Owner đọc hợp đồng của người kia nhận 403.
- Technician A đọc được công việc lắp đặt #3.
- Danh sách service job đang trống để bắt đầu test thủ công.
- Chưa chạy toàn bộ workflow bằng UI trên bộ dữ liệu này. Phần Việt hóa giao diện đã hoàn tất lượt kiểm tra ngày 01/12/2026: 122 test logic và 240 test component đạt; build thành công. Đã mở 46 lượt trang với bốn vai trò bằng trình duyệt local, kiểm tra menu/logo trên desktop và màn hình nhỏ, không ghi nhận lỗi JavaScript hoặc API 500 trong lượt kiểm tra. Đây không phải kiểm thử toàn bộ chuỗi nghiệp vụ MF-03.
- Tên tài khoản, mã thiết bị và nội dung người dùng nhập được giữ nguyên. Nhãn vai trò, trạng thái, thao tác và các mẫu thông báo hệ thống được hiển thị tiếng Việt. Khi FE đang chạy, tải lại trang để nhận giao diện mới.

Helper tạo dữ liệu: `B:\KY9\GFA26SE110-backend\.local\Mf03DemoSeed`. Dữ liệu được ghi trong một transaction và có kiểm tra dấu nhận diện để tránh tạo trùng khi chạy lại. Backup trước khi tạo nằm trong `.local/UAV-before-demo-seed-*.dump` của BE.
