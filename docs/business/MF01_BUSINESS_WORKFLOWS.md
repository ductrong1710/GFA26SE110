# Đặc tả nghiệp vụ MF01 SmartFarm

Baseline của bản đặc tả trước đợt rà soát này là Backend `da53b98`, Frontend `3878b8c`. Số liệu Farm A chỉ dùng minh họa. Xem [ma trận kiểm tra độ đầy đủ](#kiem-tra-day-du) cho phần đối chiếu bổ sung.

- IMPLEMENTED: có logic triển khai và nguồn đối chiếu trong phạm vi nêu tại UC.
- PARTIALLY_IMPLEMENTED: có phần hoạt động và phần còn thiếu.
- DESIGNED_NOT_IMPLEMENTED: thiết kế đã ghi nhận, chưa triển khai.
- PENDING_VERIFICATION: còn chờ kiểm chứng phần cứng, dịch vụ hoặc runtime.
- OPEN_DECISION: cần quyết định nghiệp vụ.
- TESTED — Có bằng chứng kiểm thử cho phạm vi được nêu. Nhãn này bổ sung cho trạng thái triển khai.
- DESIGNED — Nghiệp vụ đã được xác nhận. Tương ứng `DESIGNED_NOT_IMPLEMENTED` khi ghi cho chức năng chưa có code.
- PENDING — Phần việc còn chờ thực hiện.
- UNVERIFIED — Chưa có bằng chứng trên firmware hoặc phần cứng thật.

**Vai trò và thuật ngữ.** Admin điều phối và duyệt hồ sơ. AE là kỹ sư nông nghiệp. KTV thực hiện công tác kỹ thuật. FarmOwner là chủ vườn có tài khoản. Farm là vườn, Zone là vùng trong vườn. SKU là mã loại thiết bị, serial nhận diện từng thiết bị. Giữ kho dành trước số lượng, còn xuất kho chỉ định serial. Snapshot là dữ liệu được chốt tại một thời điểm và giữ để đối chiếu.


### Ngừng bán CropFlex

1. AE mở báo cáo đang xử lý, chọn thiết bị theo SKU, số lượng, Zone và kỳ thuê. Hệ thống bỏ lựa chọn gói cũ khi lưu hoặc gửi nháp, gồm cả Zone chỉnh sửa dở.
2. Admin duyệt báo cáo để giữ kho và thu cọc theo tỷ lệ hiện hành. Với báo cáo đã gửi trước đây có gói, Admin trả về để AE gửi lại. Nếu phương án đã duyệt chưa có giao dịch, Admin đối soát và yêu cầu điều chỉnh theo luồng thuê hiện có. Hệ thống giữ bản cũ và chặn tạo link mới theo phí gói.
3. FarmOwner tiếp tục lắp đặt và nghiệm thu theo phạm vi thuê. Đối với mở Zone, Owner từ chối báo giá dự kiến cũ có gói để Admin lập lại. Nếu Zone đã lắp, Owner lập báo giá chính thức chỉ gồm tiền thuê rồi xác nhận đúng phiên bản mới. Báo giá có giao dịch đang xử lý phải đối soát trước khi lập lại.
4. Giao dịch PayOS đã phát hành và hồ sơ đã thu tiền tiếp tục theo snapshot gốc. Hợp đồng, quyền mua trước đây và lịch sử hỗ trợ được giữ. Hợp đồng phát hành mới dùng phiên bản điều khoản hiện hành đã được Admin duyệt. Bản mặc định dùng số tiền và lịch thanh toán chốt theo từng hợp đồng.

5. Admin vào **Điều khoản hợp đồng → Tạo phiên bản mới** để sao chép bản hiện hành vào bản nháp. Admin chỉnh nội dung, đánh số các điều liên tục từ Điều 1 và chọn **Lưu phiên bản mới**. Khi chưa có phiên bản nào, Admin nhập nội dung trực tiếp cùng thông tin doanh nghiệp. Giao diện không gọi API mẫu. Mã số thuế là trường bắt buộc. Ở môi trường mô phỏng, Admin có thể nhập 0000000000. Lỗi dữ liệu trả theo từng trường và bản nháp được giữ để chỉnh sửa. Nếu người khác đã lưu trước, tải lại để xem bản hiện hành trước khi lưu. PDF và xác nhận đã phát hành giữ phiên bản gốc.
6. Báo giá chính thức mở Zone chưa có giao dịch cần lập lại nếu còn điều khoản cũ. Nếu báo giá dự kiến ghim điều khoản cũ, báo giá chính thức mới chờ Admin lưu bản sạch. Giao dịch đang chờ, đã thu hoặc cần đối soát dùng báo giá đã chốt.

**TESTED trên PostgreSQL cô lập và PayOS mock.** Hai nhánh B13 kiểm tra mở Zone, lắp đặt, nghiệm thu và thanh toán chỉ tiền thuê. `CropFlexPolicyTests` kiểm tra endpoint đã rút. `OnlineConsultationReportTests` kiểm tra báo cáo có dữ liệu gói cũ vẫn gửi với phạm vi thuê. `PayOsRentalDepositTests` kiểm tra chặn tạo link mới có phí gói. `CropConversionMigrationTests` bao phủ chuyển đổi cây với và không có quyền đã mua. Giao dịch PayOS và thiết bị trên môi trường vận hành vẫn UNVERIFIED.

## Hành trình vận hành từ nhu cầu thuê đến thu hồi

Các liên kết dưới đây theo thứ tự bàn giao giữa khách hàng, Admin, AE, KTV và hệ thống. Bước 06–07 là một quyết định duyệt và giữ kho nguyên tử, còn gọi PayOS ở bước 08 diễn ra sau commit. Bước 19 và 20 độc lập về nghiệp vụ. Báo cáo có thể được duyệt khi KTV đang về, còn tồn khả dụng chỉ cập nhật khi xác nhận về trụ sở. Các bước 24–27 là những nhánh có thể phát sinh trong kỳ thuê, mỗi nhánh có điều kiện riêng.

Danh sách dưới đây dẫn đến quy trình chi tiết nằm trong từng Use Case. Mã UC/BR giữ nguyên. Nhãn `PLANNED` tương ứng `DESIGNED_NOT_IMPLEMENTED` đã dùng trong tài liệu. `PENDING_VERIFICATION` bổ sung mức bằng chứng cho phần cần xác minh.

- [Bước 01 · Gửi yêu cầu tư vấn](#buoc-01)
- [Bước 02 · Admin giao AE](#buoc-02)
- [Bước 03 · AE tiếp nhận và chọn hình thức](#buoc-03)
- [Bước 04 · Khảo sát và xác minh Farm/Zone](#buoc-04)
- [Bước 05 · Thiết kế phương án và báo giá](#buoc-05)
- [Bước 06 · Xét duyệt phương án](#buoc-06)
- [Bước 07 · Kiểm tồn và giữ kho](#buoc-07)
- [Bước 08 · Tạo link và xử lý đặt cọc](#buoc-08)
- [Bước 09 · Cấp hoặc liên kết tài khoản](#buoc-09)
- [Bước 10 · Bổ sung và xét duyệt thông tin bên thuê](#buoc-10)
- [Bước 11 · Phát hành và ký hợp đồng](#buoc-11)
- [Bước 12 · Phân công KTV và lập lịch](#buoc-12)
- [Bước 13 · Yêu cầu cấp chính và spare](#buoc-13)
- [Bước 14 · Duyệt số lượng, chọn serial, bàn giao](#buoc-14)
- [Bước 15 · Đi đến Farm và lắp đặt](#buoc-15)
- [Bước 16 · Xác nhận vị trí và kết nối](#buoc-16)
- [Bước 17 · Bay thử và đồng bộ](#buoc-17)
- [Bước 18 · Sửa chữa, thay thế, kiểm lại](#buoc-18)
- [Bước 19 · Về trụ sở và hoàn trả](#buoc-19)
- [Bước 20 · Báo cáo và nghiệm thu](#buoc-20)
- [Bước 21 · Thanh toán phần còn lại](#buoc-21)
- [Bước 22 · Kích hoạt và mở quyền](#buoc-22)
- [Bước 23 · Vận hành trong kỳ thuê](#buoc-23)
- [Bước 24 · Thuê thêm thiết bị](#buoc-24)
- [Bước 25 · Bổ sung Zone](#buoc-25)
- [Bước 26 · Chuyển đổi cây trồng](#buoc-26)
- [Bước 27 · Gia hạn](#buoc-27)
- [Bước 28 · Kết thúc hoặc hủy](#buoc-28)
- [Bước 29 · Thu hồi, kiểm tra và nhập lại](#buoc-29)


## Quy tắc hỗ trợ tại các điểm bàn giao

| Dữ liệu nối giữa các bước | Nơi tạo và nơi sử dụng | Điều phải giữ khi thay đổi |
|---|---|---|
| Danh mục, SKU, DriverCode, board profile, serial | Admin quản lý catalog/kho, AE chọn SKU ở bước 05, KTV chọn serial ở 14 và xác nhận chân/channel ở 16 | Giá nhập tách giá thuê. Driver thuộc SKU, chân thuộc board, channel là phép đo, serial là thiết bị vật lý. Thêm serial không tự tạo sản phẩm công khai. Excel ba sheet có tải mẫu, xem trước và xác nhận. |
| Số khả dụng, hold và cấp serial | Kiểm nguyên tử ở bước 07, dùng lại hold khi duyệt lượng bước 13, di chuyển serial khi xuất bước 14 | Không trừ hai lần khi xuất hoặc kích hoạt. Trả chỉ theo mốc thực thu ở 19 hoặc thu hồi thực tế ở 29 |
| Bảng giá, chính sách và báo giá | AE dùng tuyến OSRM một chiều và giá/chi phí phù hợp, Backend chụp giá và tỷ lệ khi chốt | Lịch dùng cả hai chiều. Tiền cọc phương án mới chỉ tính trên tiền thuê. Phiên bản báo giá cũ và PDF đã ký giữ nguyên |
| Tài khoản và scope | Lead công khai hoặc của Owner, Admin liên kết chủ ở bước 09, AE/KTV theo nhiệm vụ được giao | Phân biệt quyền vào hồ sơ và quyền vận hành. Thao tác ngoài hồ sơ không được tiến hành dù đã biết ID hoặc URL |
| Lịch và mốc thực tế | Admin/AE/KTV dùng thời gian chuẩn bị, đi/về và làm việc; từ bước 03 hoặc 12 tới khi về | Một chuyến onsite một ngày. Chuyến qua đêm vẫn giữ khóa. Báo cáo và kho là hai mốc riêng |
| PayOS và lịch sử checkout | Tách phí khảo sát, cọc và số dư. Mỗi giao dịch lưu order, kết quả, mốc hết hạn và chứng từ | Đối soát trước cấp lại hoặc hủy. Không nhầm redirect với thanh toán. Webhook lặp không lặp giao dịch |
| Cấu hình, attempt và quyền MF02 | Sau xác nhận vị trí, lưu phiên bản và ACK. Attempt có snapshot toàn Farm và các Zone | Dữ liệu test và Operational phân biệt. Mất đồng bộ không đủ căn cứ kết luận hỏng. Chỉ quyền Operational đủ điều kiện mới cấp sau kích hoạt |
| Lịch sử nghiệp vụ | Ghi revision báo cáo, điều khoản, PDF, log phân công, serial, chứng từ, kết quả test | Không dùng ghi đè hoặc xóa để xử lý lần thử mới. Quyền xem số đo lịch sử không chuyển theo serial |

### Thông báo và email theo điểm chuyển giao

| Điểm phát sinh | Người nhận, thời điểm và việc tiếp theo | Đích nghiệp vụ |
|---|---|---|
| Lead mới, phân công và hết SLA | Admin nhận yêu cầu mới. AE được giao nhận thông báo khi giao. Admin xử lý hồ sơ cần phân công lại khi tới mốc | Hồ sơ tư vấn hoặc danh sách công việc của vai trò |
| Báo cáo khảo sát trả sửa | AE phụ trách xử lý lý do và gửi revision mới | Báo cáo/hồ sơ tư vấn |
| Checkout tạo, lỗi, sắp hết hạn hoặc cần đối soát | Khách nhận email link hợp lệ. Admin nhận cảnh báo lỗi, nhắc và đối soát theo attempt | Trang đặt cọc hoặc hợp đồng điện tử, kèm liên kết tư vấn liên quan khi có |
| Cấp tài khoản, bên thuê và PDF | Owner liên kết hoàn tất bước được thông báo theo trạng thái | Hồ sơ thuê và tài liệu hiện hành |
| Giao KTV và đề nghị kho | KTV nhận việc; Admin xử lý yêu cầu kho và KTV xem quyết định nếu workflow có thông báo | Nhiệm vụ và yêu cầu cấp thiết bị |
| Mời nghiệm thu | Owner nhận khi Admin đã duyệt và đủ điều kiện | Chi tiết nghiệm thu |
| Owner đồng ý hoặc phản ánh | Admin nhận kết quả sau quyết định. KTV nhận yêu cầu xử lý khi được giao phản ánh | Nghiệm thu và nhiệm vụ liên quan |
| Có thể thanh toán đợt 2 và link sẵn sàng | Owner nhận thông báo theo bước nghiệm thu và link checkout. Admin xử lý lỗi, nhắc và sự cố | Chi tiết hợp đồng |
| Công tác quá giờ gây xung đột | Admin điều phối lịch kế tiếp; người phụ trách phối hợp theo hồ sơ | Lịch và nhiệm vụ bị ảnh hưởng |

Xem [MF01-UC-029](#uc-029) để kiểm quyền đọc, cursor và retry frontend. Các sự kiện không có producer hoặc đường dẫn đã kiểm chứng dùng hồ sơ làm điểm tra cứu, chưa khẳng định có một thông báo tự động riêng. Trạng thái gửi email được ghi riêng với trạng thái thanh toán. SMTP thật, PayOS thật và Docker production thuộc bước kiểm chứng B9.4.3.


## Danh mục Use Case

### [Tư vấn, khảo sát và phương án](#chuong-1)

- [MF01-UC-001 · Tiếp nhận tư vấn](#uc-001) · Guest/FarmOwner · IMPLEMENTED
- [MF01-UC-002 · Phân công AE và SLA](#uc-002) · Admin/AE · IMPLEMENTED
- [MF01-UC-003 · Tư vấn trực tuyến và tại vườn](#uc-003) · AE/Admin/Khách · IMPLEMENTED
- [MF01-UC-004 · Khảo sát Farm và Zone](#uc-004) · AE/KTV/Admin · PARTIALLY_IMPLEMENTED
- [MF01-UC-005 · Lập phương án thuê và tính phí](#uc-005) · AE/Admin · PARTIALLY_IMPLEMENTED

### [Kho, đặt cọc và hợp đồng](#chuong-2)

- [MF01-UC-006 · Danh mục, SKU, DriverCode và nhập kho](#uc-006) · Admin/MF02 · IMPLEMENTED
- [MF01-UC-007 · Giữ kho và thanh toán đặt cọc](#uc-007) · Admin/PayOS/Worker/Khách · IMPLEMENTED
- [MF01-UC-008 · Điều chỉnh hoặc hủy phương án](#uc-008) · Admin/AE · IMPLEMENTED
- [MF01-UC-009 · Cấp tài khoản FarmOwner](#uc-009) · Admin/FarmOwner · IMPLEMENTED
- [MF01-UC-010 · Thông tin bên thuê](#uc-010) · FarmOwner/Admin · IMPLEMENTED
- [MF01-UC-011 · Hợp đồng điện tử](#uc-011) · Admin/FarmOwner · IMPLEMENTED

### [Công tác, lắp đặt và kiểm thử](#chuong-3)

- [MF01-UC-012 · Phân công KTV](#uc-012) · Admin/KTV · IMPLEMENTED
- [MF01-UC-013 · Hai lần phê duyệt cấp thiết bị](#uc-013) · KTV/Admin · IMPLEMENTED
- [MF01-UC-014 · Lập lịch và công tác](#uc-014) · AE/KTV/Admin · PARTIALLY_IMPLEMENTED
- [MF01-UC-015 · Lắp đặt và xác minh tọa độ](#uc-015) · KTV/Admin · IMPLEMENTED
- [MF01-UC-016 · Cấu hình UAV, Gateway và sensor](#uc-016) · KTV/MF02 · PARTIALLY_IMPLEMENTED
- [MF01-UC-017 · Bay kiểm thử và đồng bộ](#uc-017) · KTV/Raspberry Pi · PARTIALLY_IMPLEMENTED
- [MF01-UC-018 · Thiết bị lỗi, thiếu và thay thế](#uc-018) · KTV/Admin · IMPLEMENTED
- [MF01-UC-019 · Báo cáo và nghiệm thu](#uc-019) · KTV/Admin/FarmOwner · IMPLEMENTED
- [MF01-UC-020 · Trả spare và thiết bị lỗi](#uc-020) · KTV/Admin · IMPLEMENTED

### [Kích hoạt, quyền thuê và vận hành](#chuong-4)

- [MF01-UC-021 · Đợt 2, kích hoạt và hủy trước kích hoạt](#uc-021) · FarmOwner/Admin/PayOS/Worker · IMPLEMENTED
- [MF01-UC-022 · Quyền thuê và quyền lợi UAV/video](#uc-022) · FarmOwner/MF02 · PARTIALLY_IMPLEMENTED
- [MF01-UC-023 · Chuyển đổi cây trồng](#uc-023) · FarmOwner/AE/Admin/KTV · IMPLEMENTED / TESTED (phần mềm)
- [MF01-UC-024 · Thuê bổ sung trong Zone](#uc-024) · FarmOwner/Admin/KTV · PARTIALLY_IMPLEMENTED
- [MF01-UC-025 · Mở rộng Zone](#uc-025) · FarmOwner/AE/Admin/KTV · PARTIALLY_IMPLEMENTED
- [MF01-UC-026 · Gia hạn hợp đồng điện tử](#uc-026) · FarmOwner/Admin · IMPLEMENTED
- [MF01-UC-027 · Hết hạn và thu hồi](#uc-027) · Admin/KTV · PARTIALLY_IMPLEMENTED
- [MF01-UC-028 · Bảo trì, bảo hành và MF03](#uc-028) · FarmOwner/Admin/KTV · PARTIALLY_IMPLEMENTED
- [MF01-UC-029 · Thông báo, email và lịch sử](#uc-029) · Admin/AE/KTV/FarmOwner/Worker · IMPLEMENTED

### [Đối chiếu, ma trận, MF02 và ví dụ Farm A](#chuong-5)

[Quy tắc nghiệp vụ](BUSINESS_RULES.md) · [API](../api/API.md) · [Database](../architecture/DATABASE.md) · [Handover MF02](../devices/HANDOVER_MF02_BACKEND_DELTA.md)

<a id="chuong-1"></a>

## Tư vấn, khảo sát và phương án

<a id="uc-001"></a>

### MF01-UC-001 · Tiếp nhận tư vấn

**Phân loại** IMPLEMENTED\
**Tác nhân chính và phối hợp** Guest/FarmOwner\
**Mục đích, trigger và tiền điều kiện** Khách cần thuê cho Farm mới.\
**Dữ liệu đầu vào** Nhập tên, email, số điện thoại, địa chỉ, diện tích, cây trồng, hình thức và nhu cầu.\
**Kết quả và điều kiện kết thúc** NEW → chờ Admin phân công.

<a id="buoc-01"></a>

#### Bước 01 · Khách hàng gửi yêu cầu tư vấn thuê thiết bị cho Farm mới

**Bối cảnh.** Khách muốn được tư vấn về thiết bị giám sát cho một vườn chưa có trong hợp đồng đang vận hành. Yêu cầu cung cấp thông tin để Admin giao AE, chưa phải phương án thuê.

**Đối tượng và điều kiện bắt đầu.** Guest mở biểu mẫu công khai. FarmOwner đã đăng nhập có thể tạo yêu cầu từ khu vực của mình. Admin tiếp nhận sau khi hồ sơ được ghi. Nhu cầu bổ sung thiết bị, mở Zone hoặc chuyển cây trên Farm đang thuê đi theo bước 24–26.

##### Thông tin đầu vào

| Trường | Bắt buộc và nguồn | Điều kiện và quyền sửa |
|---|---|---|
| Họ tên | Có. Guest nhập, Owner lấy từ tài khoản | Tối đa 150 ký tự. Guest sửa trên form, Owner chỉ đọc |
| Email | Có. Guest nhập, Owner lấy từ tài khoản | Tối đa 255 ký tự. Frontend dùng input email và Backend dùng FluentValidation EmailAddress. Guest sửa, Owner chỉ đọc |
| Số điện thoại | Có. Guest nhập, Owner có thể nhận gợi ý | Tối đa 30 ký tự, 7–15 chữ số ASCII, có thể bắt đầu bằng + và chứa dấu cách, ngoặc, gạch nối. Cả hai có thể sửa |
| Vị trí nông trại | Có, khách nhập | Văn bản tối đa 500 ký tự. Sửa được trước khi gửi |
| Diện tích ha | Có, khách nhập | Form từ 0,0001 đến 100.000.000 và bước 0,0001. Backend kiểm số lớn hơn 0 và không vượt 100.000.000. Sửa được |
| Loại cây đang trồng | Có, khách nhập | Văn bản tối đa 500 ký tự. Sửa được |
| Dịch vụ cần tư vấn | Có, khách nhập | Văn bản tối đa 500 ký tự. Sửa được |
| Mô tả nhu cầu | Có, khách nhập | Tối đa 4.000 ký tự. Form công khai có thể điền tên thiết bị đang quan tâm. Khách được sửa |
| Hình thức tư vấn mong muốn | Có, khách chọn | Trực tuyến hoặc tại vườn, API nhận ONLINE hoặc ON_SITE. Chưa phải lịch đã xác nhận |

##### Trình tự thao tác

1. Khách dùng nút **Tư vấn thiết bị** trên Video Hero hoặc mục **Tư vấn** ở Header để mở biểu mẫu công khai. Nút **Đăng nhập** vẫn dành cho khách đã có tài khoản. Hai lối vào tư vấn dùng cùng quy trình tiếp nhận dưới đây.
2. Khách nhập họ tên, số điện thoại và email để nhân viên liên hệ.
3. Khách nhập vị trí, diện tích và loại cây để AE hiểu bối cảnh vườn.
4. Khách nhập dịch vụ muốn được tư vấn và mô tả nhu cầu.
5. Khách chọn tư vấn trực tuyến hoặc tại vườn, kiểm lại biểu mẫu rồi bấm gửi.
6. Trình duyệt kiểm tra các ràng buộc của form trước khi gửi. Trong lúc request đang xử lý, giao diện vô hiệu hóa biểu mẫu để tránh bấm lại.
7. Backend kiểm lại dữ liệu. Nếu đạt, tạo hồ sơ chưa giao AE với trạng thái NEW và ghi lịch sử tiếp nhận.
8. Hệ thống tạo thông báo cho Admin về yêu cầu mới. Khách thấy mã yêu cầu và hướng dẫn chờ liên hệ qua số điện thoại hoặc email đã nhập.
9. Admin mở hồ sơ tư vấn và thực hiện [bước 02](#buoc-02).

##### Luồng thay thế 01.1 · Khách đã có tài khoản FarmOwner

Khách đăng nhập, mở **Lịch sử tư vấn** và chọn **Tạo yêu cầu** cho vườn mới. Khách cũng có thể mở biểu mẫu từ **Gửi yêu cầu**. Backend lấy tên và email từ tài khoản, gợi ý số từ hồ sơ hợp lệ đã gắn đúng OwnerId. Khách nhập hoặc sửa số cho riêng yêu cầu mới. Khi gửi, Backend kiểm lại toàn bộ dữ liệu, lưu OwnerId và chuyển khách đến hồ sơ vừa tạo. Thông tin đăng nhập và hồ sơ cũ giữ nguyên.

Danh sách và chi tiết chỉ hiển thị hồ sơ gắn với OwnerId của người xem. NEW, PENDING_ACCEPTANCE và NEEDS_REASSIGNMENT hiển thị **Đang chờ tiếp nhận**. IN_PROGRESS hiển thị **Đang tư vấn** khi công việc còn mở theo OpenConsultations, kể cả khi đang điều chỉnh. Khi công việc đã hoàn tất theo quy tắc của kỹ sư, API của chủ nông trại trả COMPLETED (**Hoàn thành**) mà vẫn giữ trạng thái nội bộ. COMPLETED và CANCELLED lần lượt hiển thị **Hoàn thành** và **Đã hủy**. Đã triển khai trong ConsultationRepository, kiểm thử danh sách và chi tiết trong ConsultationTests.New_garden_consultation_uses_the_authenticated_owner_without_creating_a_farm.

##### Luồng thay thế 01.2 · Mở biểu mẫu từ trang thiết bị

Tên thiết bị đang quan tâm có thể được điền sẵn vào phần mô tả. Khách vẫn kiểm tra, sửa hoặc bổ sung mô tả và hoàn thành các trường còn lại trước bước 05.

##### Luồng ngoại lệ 01.1 · Thiếu họ tên

Tại bước 05–07, form công khai đánh dấu trường bắt buộc và hiển thị “Nhập họ tên.” khi trình duyệt phát hiện bỏ trống. API tiếp tục kiểm tra khi request được gửi trực tiếp, với lỗi Backend `The customer name field is required.`. Backend từ chối trước khi lưu, nên chưa sinh hồ sơ, thông báo, giữ kho hay giao dịch. Khách bổ sung họ tên và gửi lại ở bước 05. Nếu chưa bổ sung, yêu cầu vẫn chưa được tiếp nhận.

##### Luồng ngoại lệ 01.2 · Thiếu số điện thoại

Tại bước 05–07, form công khai đánh dấu trường bắt buộc và hiển thị “Nhập số điện thoại.” khi trình duyệt phát hiện bỏ trống. API tiếp tục kiểm tra khi request được gửi trực tiếp, với lỗi Backend `The phone field is required.`. Backend từ chối trước khi lưu, nên chưa sinh hồ sơ, thông báo, giữ kho hay giao dịch. Khách bổ sung số điện thoại và gửi lại ở bước 05. Nếu chưa bổ sung, yêu cầu vẫn chưa được tiếp nhận.

##### Luồng ngoại lệ 01.3 · Thiếu email

Tại bước 05–07, form công khai đánh dấu trường bắt buộc và hiển thị “Nhập email.” khi trình duyệt phát hiện bỏ trống. API tiếp tục kiểm tra khi request được gửi trực tiếp, với lỗi Backend `The email field is required.`. Backend từ chối trước khi lưu, nên chưa sinh hồ sơ, thông báo, giữ kho hay giao dịch. Khách bổ sung email và gửi lại ở bước 05. Nếu chưa bổ sung, yêu cầu vẫn chưa được tiếp nhận.

##### Luồng ngoại lệ 01.4 · Thiếu vị trí nông trại

Tại bước 05–07, form công khai đánh dấu trường bắt buộc và hiển thị “Nhập vị trí nông trại.” khi trình duyệt phát hiện bỏ trống. API tiếp tục kiểm tra khi request được gửi trực tiếp, với lỗi Backend `The farm location field is required.`. Backend từ chối trước khi lưu, nên chưa sinh hồ sơ, thông báo, giữ kho hay giao dịch. Khách bổ sung vị trí nông trại và gửi lại ở bước 05. Nếu chưa bổ sung, yêu cầu vẫn chưa được tiếp nhận.

##### Luồng ngoại lệ 01.5 · Thiếu diện tích

Tại bước 05–07, form công khai đánh dấu trường bắt buộc và hiển thị “Nhập diện tích.” khi trình duyệt phát hiện bỏ trống. API tiếp tục kiểm tra khi request được gửi trực tiếp, với lỗi Backend `Backend yêu cầu FarmArea có giá trị.`. Backend từ chối trước khi lưu, nên chưa sinh hồ sơ, thông báo, giữ kho hay giao dịch. Khách bổ sung diện tích và gửi lại ở bước 05. Nếu chưa bổ sung, yêu cầu vẫn chưa được tiếp nhận.

##### Luồng ngoại lệ 01.6 · Thiếu loại cây

Tại bước 05–07, form công khai đánh dấu trường bắt buộc và hiển thị “Nhập loại cây đang trồng.” khi trình duyệt phát hiện bỏ trống. API tiếp tục kiểm tra khi request được gửi trực tiếp, với lỗi Backend `The crop type field is required.`. Backend từ chối trước khi lưu, nên chưa sinh hồ sơ, thông báo, giữ kho hay giao dịch. Khách bổ sung loại cây và gửi lại ở bước 05. Nếu chưa bổ sung, yêu cầu vẫn chưa được tiếp nhận.

##### Luồng ngoại lệ 01.7 · Thiếu dịch vụ cần tư vấn

Tại bước 05–07, form công khai đánh dấu trường bắt buộc và hiển thị “Nhập dịch vụ cần tư vấn.” khi trình duyệt phát hiện bỏ trống. API tiếp tục kiểm tra khi request được gửi trực tiếp, với lỗi Backend `The service need field is required.`. Backend từ chối trước khi lưu, nên chưa sinh hồ sơ, thông báo, giữ kho hay giao dịch. Khách bổ sung dịch vụ cần tư vấn và gửi lại ở bước 05. Nếu chưa bổ sung, yêu cầu vẫn chưa được tiếp nhận.

##### Luồng ngoại lệ 01.8 · Thiếu mô tả nhu cầu

Tại bước 05–07, form công khai đánh dấu trường bắt buộc và hiển thị “Nhập mô tả nhu cầu.” khi trình duyệt phát hiện bỏ trống. API tiếp tục kiểm tra khi request được gửi trực tiếp, với lỗi Backend `The content field is required.`. Backend từ chối trước khi lưu, nên chưa sinh hồ sơ, thông báo, giữ kho hay giao dịch. Khách bổ sung mô tả nhu cầu và gửi lại ở bước 05. Nếu chưa bổ sung, yêu cầu vẫn chưa được tiếp nhận.

##### Luồng ngoại lệ 01.9 · Thiếu hình thức tư vấn

Tại bước 05–07, form công khai đánh dấu trường bắt buộc và hiển thị “Chọn hình thức tư vấn.” khi trình duyệt phát hiện bỏ trống. API tiếp tục kiểm tra khi request được gửi trực tiếp, với lỗi Backend `Vui lòng chọn hình thức tư vấn mong muốn.`. Backend từ chối trước khi lưu, nên chưa sinh hồ sơ, thông báo, giữ kho hay giao dịch. Khách bổ sung hình thức tư vấn và gửi lại ở bước 05. Nếu chưa bổ sung, yêu cầu vẫn chưa được tiếp nhận.

##### Luồng ngoại lệ 01.10 · Email sai định dạng

Ở bước 06, input email của form công khai hiển thị “Kiểm tra lại email.” khi báo typeMismatch. Backend kiểm EmailAddress và trả “Invalid email format.” nếu không đạt. Khách sửa địa chỉ email rồi gửi lại ở bước 05. Chưa phát sinh hồ sơ hoặc thông báo Admin.

##### Luồng ngoại lệ 01.11 · Số điện thoại sai định dạng

Ở bước 06–07, đối chiếu pattern, số lượng chữ số và giới hạn 30 ký tự. Form công khai báo “Kiểm tra lại số điện thoại.” khi sai pattern. Backend có lỗi “Invalid phone format.” khi không đạt quy tắc. Khách sửa số, giữ các nội dung còn lại và gửi lại ở bước 05. Chưa có thay đổi dữ liệu.

##### Luồng ngoại lệ 01.12 · Diện tích ngoài biên hoặc không đúng bước nhập

Form kiểm khoảng và bước nhập. Backend từ chối nếu diện tích không dương hoặc vượt 100.000.000. Một giá trị dương dưới min của form không bị loại chỉ vì min này tại Backend. Khách quy đổi đúng hecta, sửa ở bước 03 rồi gửi lại. Chưa tạo hồ sơ.

##### Luồng ngoại lệ 01.13 · Hình thức gửi lên ngoài hai giá trị hỗ trợ

Backend từ chối ở bước 07 khi giá trị không phải ONLINE hoặc ON_SITE và trả “Vui lòng chọn hình thức tư vấn mong muốn.” Khách chọn lại ở bước 05. Hệ thống chưa mở lịch khảo sát hoặc tạo giao dịch.

##### Luồng ngoại lệ 01.14 · Văn bản vượt giới hạn

Họ tên, thông tin Farm, cây trồng, dịch vụ và mô tả được áp giới hạn riêng trong bảng đầu vào. Form đặt maxLength, còn Backend kiểm khi request vượt qua form. Khách rút gọn chính trường bị báo lỗi và gửi lại. Những trường hợp vượt giới hạn không được ghi thành một lead bị cắt cụt.

##### Luồng ngoại lệ 01.15 · Không tìm thấy số điện thoại hợp lệ để gợi ý cho Owner

Tại nhánh 01.1, hệ thống để trống số nếu không có hồ sơ cùng chủ với số hợp lệ, kể cả có lead công khai trùng email. Owner nhập số và tiếp tục gửi. Hệ thống giữ nguyên hồ sơ trước đó.

##### Điểm xử lý bổ sung · Quyền gửi và tra cứu

Chuyển Admin sau khi lưu hồ sơ hợp lệ; nếu lỗi, quay lại biểu mẫu đúng luồng công khai hoặc Owner. [Chi tiết MF01-UC-001](#uc-001).

##### Kết quả và bàn giao

Hồ sơ NEW chuyển đến Admin để giao AE. Tại mốc này chưa tạo Farm, Zone, tài khoản mới, hợp đồng hay hold. Xem [MF01-UC-001](#uc-001), MF01-BR-001 và ma trận. Backend dùng ConsultationService với SubmitConsultationValidator, ghi bảng consultations và consultation_history. Route công khai POST /api/consultations. Owner dùng GET /api/consultations/my/new-garden/contact và POST /api/consultations/my/new-garden. ConsultationTests có ca từ chối dữ liệu công khai và quy trình vườn mới theo tài khoản. Các thông báo field ở trên dành cho form công khai; form Owner dùng ràng buộc trình duyệt và hiển thị lỗi API trong biểu mẫu.

#### Tóm tắt bàn giao trong Use Case

1. Guest gửi form công khai.
2. Owner mở yêu cầu của mình, hệ thống lấy tên/email từ tài khoản và gợi ý số từ hồ sơ của chính chủ.
3. Backend kiểm tra dữ liệu rồi lưu và báo Admin; chưa tạo Farm/Zone.

#### MF01-UC-001-A01 · Luồng thay thế

Owner sửa số gợi ý trước khi gửi. Thuê bổ sung, mở Zone và chuyển đổi cây đi luồng riêng.

#### MF01-UC-001-E01 · Luồng ngoại lệ

- **Thiếu hoặc sai dữ liệu.** Khách sửa trường được chỉ rõ và gửi lại. Chưa tạo hồ sơ, chưa báo Admin.
- **Truy cập bằng tài khoản khác.** Hệ thống chặn xem. Admin xác minh liên kết nếu khách báo thiếu hồ sơ.

#### MF01-BR-001 · Quy tắc và chuyển trạng thái

Chỉ hồ sơ cùng OwnerId được dùng để gợi ý số. Guest không có quyền xem hồ sơ nội bộ.

| Trước | Sự kiện và tác nhân | Sau và tác động |
|---|---|---|
| Khách cần thuê cho Farm mới | Guest/FarmOwner thực hiện luồng và thỏa kiểm tra | NEW → chờ Admin phân công |

**Ví dụ** Farm A chưa có bản ghi chính thức sau khi gửi yêu cầu.

**Tham chiếu** `ConsultationRepository.cs`, Frontend `consultations; my-consultations`, [API](../api/API.md), [database](../architecture/DATABASE.md), [quy tắc](BUSINESS_RULES.md), [ma trận kiểm thử](#ma-tran-truy-vet).

#### Xử lý và đối chiếu bổ sung · Quyền gửi và tra cứu

Khách vãng lai dùng biểu mẫu công khai. Owner đã đăng nhập dùng biểu mẫu vườn mới; thông tin riêng của yêu cầu không cập nhật hồ sơ tài khoản. Lỗi dữ liệu quay lại biểu mẫu, còn hồ sơ hợp lệ chuyển Admin. Khi mở mã hồ sơ bằng tài khoản khác, truy vấn bị giới hạn theo Owner.

**Căn cứ kiểm tra source.** ConsultationRepository.CreateAsync/OwnerConsultationAsync; ConsultationConfiguration; ConsultationsController; ConsultationPage.jsx, OwnerConsultationsPage.jsx; ConsultationTests.cs, consultation.test.jsx.

<a id="uc-002"></a>

### MF01-UC-002 · Phân công AE và SLA

**Phân loại** IMPLEMENTED\
**Tác nhân chính và phối hợp** Admin/AE\
**Mục đích, trigger và tiền điều kiện** Hồ sơ NEW hoặc cần giao lại.\
**Dữ liệu đầu vào** AE đang hoạt động, người phụ trách, lịch nếu đã có, lý do từ chối/trả.\
**Kết quả và điều kiện kết thúc** NEW → PENDING_ACCEPTANCE → AE nhận; CANCELLED khi Admin duyệt kết thúc.

<a id="buoc-02"></a>

#### Bước 02 · Admin giao AE

**Bối cảnh, đối tượng và điều kiện bắt đầu.** Admin chọn AE trong hồ sơ cần giao, AE xem việc được giao. Kỹ sư phải đang hoạt động và còn năng lực.

##### Thông tin đầu vào

AE chọn bắt buộc; lần giao đang hiệu lực và AE hiện tại lấy từ hồ sơ khi giao lại; lý do nhập cho thao tác thay người theo điều kiện của form.

##### Trình tự thao tác

1. Admin mở danh sách ứng viên cùng số việc mở.
2. Admin kiểm người đang được giao và xác nhận chọn AE.
3. Backend khóa dữ liệu liên quan rồi kiểm trần 10 hồ sơ mở.
4. Backend ghi lần giao và thời điểm hết hạn sau 5 giờ.
5. AE nhận thông báo và mở hồ sơ.

##### Luồng thay thế 02.1 · AE từ chối

AE nhập lý do ở lần giao hiện hành, Admin đọc kết quả và chọn người khác.

##### Luồng ngoại lệ 02.1 · AE hết 5 giờ

Worker nhận diện lần giao chưa phản hồi quá hạn; Admin phân công lại, giữ lần giao cũ.

##### Luồng ngoại lệ 02.2 · Ứng viên đã đủ 10 hồ sơ

Backend kiểm lại dưới khóa khi xác nhận; Admin chọn người khác, hồ sơ chưa ghi lần giao mới.

##### Luồng ngoại lệ 02.3 · Quyết định giao đã lỗi thời

Lần giao hiện hành khác lần Admin đang xem; tải lại hồ sơ để tránh ghi đè quyết định đồng thời.

##### Luồng thay thế 02.2 · AE xin trả hồ sơ

AE gửi yêu cầu kèm lý do. Trong lúc chờ, assignment hiện tại còn được ghi nhận. Admin duyệt thì hồ sơ quay lại chờ giao, người vừa trả bị loại khỏi lượt giao lại theo quy tắc. Admin từ chối thì giữ người và hồ sơ hiện hành.

##### Luồng ngoại lệ 02.3 · Chuyến trước chưa đóng

Với hồ sơ onsite đã có lịch, danh sách ứng viên cho biết vướng lịch và Backend kiểm lại khi giao. Admin xem lịch từng người để dời hoặc đổi, không ghi hai chuyến hiệu lực cho cùng ngày.

##### Điểm xử lý bổ sung · Trả hồ sơ sau khi đã nhận

Phân biệt từ chối lần giao và yêu cầu trả hồ sơ đã nhận. [Chi tiết MF01-UC-002](#uc-002).

##### Kết quả và bàn giao

Chủ nông trại xem vị trí gateway và cảm biến đã nghiệm thu trong lúc chờ thanh toán hoặc xác nhận hợp đồng. Hệ thống vẫn kiểm tra quyền truy cập nông trại, các liên kết thiết bị còn hiệu lực và quyền đọc số đo.

AE đang phụ trách được xem bảng đối chiếu khảo sát với kết quả xác minh từ báo cáo hiện trường mới nhất đã gửi tại mục **Kết quả xác minh**. AE không có quyền xem danh sách yêu cầu lắp đặt, công việc kỹ thuật hay hợp đồng thuê theo vai trò này. Quyền này không bao gồm bản nháp, chỉnh sửa hay duyệt báo cáo.

**Điểm vào và thao tác.** Admin mở hồ sơ NEW hoặc cần phân công lại, chọn AE đang hoạt động và kiểm lịch nếu đã có lịch đi vườn.

**Dữ liệu, trạng thái và bàn giao.** Backend khóa khi kiểm trần 10 hồ sơ đang mở, ghi lần giao, chuyển PENDING_ACCEPTANCE và thông báo AE vào hồ sơ. Tiếp bước 03.

**Lưu ý xử lý.** Đủ tải hoặc xung đột: Admin chọn người khác. Hai Admin giao đồng thời: dùng kết quả đã lưu, tải lại hồ sơ trước quyết định tiếp theo.

**Điểm tiếp theo.** Bước 03. Tra cứu [MF01-UC-002](#uc-002).

#### Tóm tắt bàn giao trong Use Case

1. Admin chọn AE và gửi quyết định; Backend khóa và kiểm tải, ghi lịch sử.
2. AE tiếp nhận trong 5 giờ.
3. Hoàn thành báo cáo online khi Admin duyệt; tại vườn cần thêm mốc về trụ sở.

#### MF01-UC-002-A01 · Luồng thay thế

AE xin trả hoặc kết thúc kèm lý do, Admin duyệt hoặc từ chối; duyệt trả đưa về chờ giao lại.

#### MF01-UC-002-E01 · Luồng ngoại lệ

- **Hết 5 giờ.** Hệ thống hết hiệu lực lần giao. Admin kiểm tra và phân công lại.
- **AE từ chối.** Lưu phản hồi; Admin xem lý do và phân công lại.
- **AE đủ 10 hồ sơ.** Chọn người còn khả năng nhận.
- **Xung đột lịch.** Kiểm lại lịch trước khi giao hoặc chọn AE phù hợp.
- **Hai Admin giao cùng lúc.** Chỉ lần ghi hợp lệ thành công. Người còn lại tải lại hồ sơ.

#### MF01-BR-002 · Quy tắc và chuyển trạng thái

Giới hạn 10 hồ sơ mở khác giới hạn một chuyến tại vườn mỗi ngày. Không gán lại AE vừa trả hồ sơ theo luồng trả đã duyệt.

| Trước | Sự kiện và tác nhân | Sau và tác động |
|---|---|---|
| Hồ sơ NEW hoặc cần giao lại | Admin/AE thực hiện luồng và thỏa kiểm tra | NEW → PENDING_ACCEPTANCE → AE nhận; CANCELLED khi Admin duyệt kết thúc |

**Ví dụ** AE đang giữ 10 hồ sơ không nhận Farm A dù ngày mai trống lịch.

**Tham chiếu** `ConsultationRepository.cs`, Frontend `consultations`, [API](../api/API.md), [database](../architecture/DATABASE.md), [quy tắc](BUSINESS_RULES.md), [ma trận kiểm thử](#ma-tran-truy-vet).

#### Xử lý và đối chiếu bổ sung · Trả hồ sơ sau khi đã nhận

Hết SLA hoặc bị thay người thì AE tải lại hồ sơ và căn cứ lần giao còn hiệu lực. Khi đã nhận, AE dùng yêu cầu trả hồ sơ có lý do; Admin xem xét trước khi giao lại. Kiểm tra chặn phân công thường nếu hồ sơ đã tiến tới nghiệp vụ phụ thuộc.

**Căn cứ kiểm tra source.** ConsultationRepository.Acceptance/Assignment; ConsultationConfiguration; ConsultationsController; ConsultationAssignmentDialog.jsx; ConsultationTests.cs.

<a id="uc-003"></a>

### MF01-UC-003 · Tư vấn trực tuyến và tại vườn

**Phân loại** IMPLEMENTED\
**Tác nhân chính và phối hợp** AE/Admin/Khách\
**Mục đích, trigger và tiền điều kiện** Đã nhận hồ sơ.\
**Dữ liệu đầu vào** Hình thức, lịch, tuyến đi/về, chuẩn bị và phí.\
**Kết quả và điều kiện kết thúc** Revision trình duyệt → được duyệt → chốt lịch; giao dịch chưa rõ giữ khóa.

<a id="buoc-03"></a>

#### Bước 03 · AE tiếp nhận và chọn hình thức

**Bổ sung Frontend 08/12/2026 — UNVERIFIED (chỉ rà source).** AE đang được giao và xử lý hồ sơ được mở nút/dialog đổi hình thức khi API cho phép `canChangeProcessingChannel`; có đề xuất tại vườn chưa rút không tự chặn thao tác. Nộp vẫn kiểm phiên bản, lý do rút khi bắt buộc, đối soát PayOS và cấm đổi sau xuất phát/thanh toán theo Backend. HTTP 409 yêu cầu đối chiếu trạng thái mới; không sửa lịch sử đề xuất cũ. Chưa chạy lại B912 sau sửa.

**Bối cảnh, đối tượng và điều kiện bắt đầu.** AE đã nhận hồ sơ và thống nhất hình thức với khách.

##### Thông tin đầu vào

Hình thức bắt buộc, tại vườn cần giờ hẹn, tuyến, thời gian chuẩn bị/làm việc, mức phí do hệ thống tính từ dữ liệu tuyến. Revision lấy từ bản hiện hành.

##### Trình tự thao tác

1. AE xác định online hay tại vườn.
2. Với tại vườn AE lập revision lịch và phí.
3. Admin kiểm và duyệt revision.
4. Với phí dương khách mở checkout, Admin kiểm giao dịch trước khi chốt.
5. AE theo lịch đã chốt để khảo sát.

##### Luồng thay thế 03.1 · Tư vấn online

AE tư vấn miễn phí rồi tiếp tục ghi khảo sát theo luồng online.

##### Luồng ngoại lệ 03.1 · Phí khảo sát bằng 0

Duyệt lịch hợp lệ không tạo order và có thể chốt theo nhánh miễn phí.

##### Luồng ngoại lệ 03.2 · Giao dịch chưa rõ

Admin đối soát trước khi đổi hình thức hoặc thu lại; giữ lịch sử và tiền.

##### Luồng ngoại lệ 03.3 · Đổi lịch sau khi đã trả

AE/khách thống nhất giờ mới, gửi revision giữ giá và biên nhận nếu đủ điều kiện; Admin duyệt lại.

##### Luồng ngoại lệ 03.3 · Khách chưa trả và giờ hẹn đã qua

Admin đối soát tất cả order chưa rõ trước khi yêu cầu hẹn lại. AE liên hệ khách, lập revision mới giữ phí và tuyến nếu cùng tuyến. Admin duyệt revision mới trước checkout. Lịch cũ và giao dịch được giữ để truy vết.

##### Luồng ngoại lệ 03.4 · Đã thanh toán hoặc đã khởi hành mà muốn chuyển online

Kiểm mốc thanh toán và khởi hành trên hồ sơ. Không chuyển thẳng khi đã có cam kết này. Admin xử lý lịch theo nhánh đang có và giữ chứng từ.

##### Luồng ngoại lệ 03.5 · Không xác định được tuyến

Không dùng khoảng cách thẳng thay OSRM như thể là số đã duyệt. AE cập nhật thông tin đường đi hoặc điều chỉnh có nguồn/lý do theo quy trình. Quay lại revision trước khi chốt phí.

##### Điểm xử lý bổ sung · Đổi lịch và giao dịch của phiên bản cũ

Trước khi đi khảo sát, xác nhận lịch và thanh toán thuộc cùng phiên bản. [Chi tiết MF01-UC-003](#uc-003).

##### Kết quả và bàn giao

**Điểm vào và thao tác.** AE mở nhiệm vụ của mình và phản hồi trong 5 giờ tính từ lần giao. Online miễn phí. Tại vườn AE lập revision lịch và phí cho Admin duyệt.

**Dữ liệu, trạng thái và bàn giao.** Lưu phản hồi và lịch sử. Phí khảo sát bằng 0 chốt khi duyệt. Sau xác minh PayOS, hệ thống chốt lịch đủ điều kiện. Admin có thể chốt thủ công khi cần phục hồi. Lịch và hồ sơ là đích thao tác.

**Lưu ý xử lý.** Quá SLA hoặc từ chối: Admin phân công lại. Đổi lịch sau thanh toán phải giữ lịch sử, giá và biên nhận khi đủ điều kiện. Giao dịch chưa rõ chặn đổi hình thức hoặc thu lại.

**Điểm tiếp theo.** Bước 04. Tra cứu [MF01-UC-002](#uc-002), [MF01-UC-003](#uc-003).

#### Tóm tắt bàn giao trong Use Case

1. Online miễn phí.
2. Tại vườn AE gửi revision lịch/phí; Admin duyệt.
3. **B03.1 · IMPLEMENTED**. Sau khi ghi nhận phí PayOS qua webhook hoặc đối soát, hệ thống kiểm tra lại phiên bản, biên nhận, thời gian và lịch AE trong giao dịch riêng. Nếu hợp lệ, ghi `ScheduledAt`, để `ScheduledBy` trống, chuyển `WAITING_DEPARTURE` và thông báo AE. Khi Admin duyệt lịch hẹn lại, dùng biên nhận kế thừa hợp lệ để chốt luôn.
4. Nếu chưa chốt được, giữ biên nhận. Admin xử lý lịch, chốt thủ công hoặc yêu cầu hẹn lại theo điều kiện hiện có. Quy định luôn cần Admin chốt sau PayOS được thay thế. **TESTED** ngày 14/12/2026 trên PostgreSQL tạm với PayOS giả lập trong PayOsPaymentTests và SiteVisitTests.

#### MF01-UC-003-A01 · Luồng thay thế

Phí 0 chốt khi duyệt và không tạo giao dịch; đổi lịch cùng tuyến sau khi đã thu tiền giữ phí và biên nhận qua revision hợp lệ.

#### MF01-UC-003-E01 · Luồng ngoại lệ

- **Link hết hạn.** Kiểm tra khoản đã thu trước khi lập lượt thanh toán khác.
- **Kết quả PayOS chưa rõ.** Giữ giao dịch để đối soát. Chưa xác nhận lịch trên cơ sở khoản thu chưa xác minh.
- **Khách muốn đổi sang online sau khi đã trả hoặc AE đã khởi hành.** Chặn đổi trực tiếp; Admin kiểm tra hồ sơ và lịch hiện hành.
- **Không xác định được tuyến đường.** AE kiểm tra điểm đi, điểm đến và tính lại lịch/phí trước khi trình.

#### MF01-BR-003 · Quy tắc và chuyển trạng thái

Return URL không xác nhận thanh toán. Tiền khảo sát độc lập với cọc và tiền thuê.

| Trước | Sự kiện và tác nhân | Sau và tác động |
|---|---|---|
| Đã nhận hồ sơ | AE/Admin/Khách thực hiện luồng và thỏa kiểm tra | Revision trình duyệt → được duyệt → chốt lịch; giao dịch chưa rõ giữ khóa |

**Ví dụ** Farm A khảo sát miễn phí theo báo giá được duyệt thì không có order PayOS.

**Tham chiếu** `ConsultationRepository.PayOs.cs`, Frontend `consultations/:id`, [API](../api/API.md), [database](../architecture/DATABASE.md), [quy tắc](BUSINESS_RULES.md), [ma trận kiểm thử](#ma-tran-truy-vet).

#### Xử lý và đối chiếu bổ sung · Đổi lịch và giao dịch của phiên bản cũ

Khi đã có khoản phí, đối soát theo order code và revision lịch trước khi xác nhận lần hẹn mới. Nếu PayOS báo giao dịch của phiên bản bị thay thế, Admin xử lý ngoại lệ trước khi đưa AE vào chuyến. Link cũ vẫn thuộc lịch cũ trong lịch sử.

**Căn cứ kiểm tra source.** ConsultationRepository.SiteVisit/PayOs; SiteVisitConfiguration và PayOsTransactionConfiguration; PayOsController; ConsultationsPage.jsx; SiteVisitTests.cs, site-visit-work-progress.test.jsx.

<a id="uc-004"></a>

### MF01-UC-004 · Khảo sát Farm và Zone

**Phân loại** PARTIALLY_IMPLEMENTED\
**Tác nhân chính và phối hợp** AE/KTV/Admin\
**Mục đích, trigger và tiền điều kiện** Được giao hồ sơ và đủ điều kiện ghi nhận khảo sát.\
**Dữ liệu đầu vào** Địa chỉ, GPS, ranh giới, diện tích, cây trồng, môi trường, điểm dự kiến.\
**Kết quả và điều kiện kết thúc** Bản nháp → gửi duyệt → duyệt hoặc trả sửa.

<a id="buoc-04"></a>

#### Bước 04 · Khảo sát và xác minh Farm/Zone

**Bối cảnh, đối tượng và điều kiện bắt đầu.** AE phụ trách đã đủ điều kiện khảo sát; với onsite phải có tiến độ thực tế hợp lệ.

##### Thông tin đầu vào

Địa chỉ, điểm đại diện, đa giác Farm/Zone, diện tích, cây trồng, điều kiện và điểm dự kiến; dữ liệu khách là căn cứ, AE xác nhận qua bản khảo sát.

##### Trình tự thao tác

1. AE mở hồ sơ đúng lượt.
2. AE ghi điểm và ranh giới trên bản đồ.
3. AE ghi đặc điểm từng Zone.
4. Backend kiểm quan hệ ranh giới và dữ liệu revision.
5. AE lưu bản nháp rồi gửi Admin.

##### Luồng thay thế 04.1 · Khảo sát online

AE dùng thông tin và bản đồ từ khách, ghi nguồn thay cho bằng chứng chuyến đi.

##### Luồng ngoại lệ 04.1 · Zone nằm ngoài Farm

Kiểm hình học chặn tập ranh không hợp lệ; AE sửa bản nháp trước khi trình.

##### Luồng ngoại lệ 04.2 · Các Zone chồng lấn

AE mở hai ranh để sửa phần giao; giữ bản đã duyệt trước đó.

##### Luồng ngoại lệ 04.3 · GPS thực địa lệch dữ liệu đề xuất

KTV giữ số GPS gốc và xác nhận điểm thực tế kèm lý do ở bước 16. Khi sai khác đáng kể, dùng luồng báo Admin. Chưa ghi đè dữ liệu AE đã duyệt.

##### Điểm xử lý bổ sung · Revision khảo sát và ranh giới thực tế

Sai lệch ảnh hưởng phạm vi quay về xác minh hoặc điều chỉnh phương án. [Chi tiết MF01-UC-004](#uc-004).

##### Kết quả và bàn giao

**Điểm vào và thao tác.** AE ghi địa chỉ, GPS, ranh giới, diện tích, cây trồng và các điều kiện khảo sát. Tại vườn phải đủ mốc đến và bắt đầu công việc.

**Dữ liệu, trạng thái và bàn giao.** Lưu dữ liệu khách cung cấp và bản khảo sát AE theo revision. KTV đối chiếu thực địa ở bước 16. Sau khi đủ dữ liệu, AE lập phương án.

**Lưu ý xử lý.** Ranh ngoài Farm hoặc chồng lấn thì chỉnh sửa trước khi trình. GPS lệch cần lưu số gốc và xác minh lại, chưa dùng làm tọa độ đã duyệt.

**Điểm tiếp theo.** Bước 05. Tra cứu [MF01-UC-004](#uc-004).

#### Tóm tắt bàn giao trong Use Case

1. AE nhập thông tin khách cung cấp và vẽ ranh giới, kiểm Zone trong Farm và chồng lấn; lưu bản nháp rồi gửi Admin.
2. Với khảo sát tại vườn phải đủ điều kiện đến và bắt đầu.
   Khi AE lưu nguồn **Đã quan sát, kiểm tra thực tế tại vườn** cho khu vực, tổng quan đánh dấu tên, loại cây trồng, giai đoạn sinh trưởng, mô tả và tình trạng cây trồng đã xác minh nếu từng mục có dữ liệu.
   Trong bản nháp khảo sát tại vườn, AE có thể đánh dấu từng mục thông tin trang trại và khu vực có dữ liệu là **Đã xác minh** hoặc **Chưa xác minh**. Tổng quan hiển thị trạng thái từ bản nháp ngay khi xem lại và từ dữ liệu đã lưu khi mở báo cáo. Nếu AE sửa giá trị đã đánh dấu, mục đó cần được xác minh lại. Kết quả của kỹ thuật viên ở bước lắp đặt vẫn ghi nhận riêng.
3. KTV đối chiếu thực địa ở giai đoạn lắp.

#### MF01-UC-004-A01 · Luồng thay thế

KTV giữ nguyên hoặc lưu GPS gốc, điểm xác nhận và lý do khác biệt; Admin xử lý sai khác đáng kể.

#### MF01-UC-004-E01 · Luồng ngoại lệ

- **Tọa độ thực địa lệch.** KTV xác minh lại, giữ điểm AE để đối chiếu. Nếu đổi phạm vi thuê, chuyển Admin.
- **Đa giác sai hoặc chồng lấn trái quy tắc.** AE sửa ranh giới trước khi lưu bản đưa vào duyệt.

#### MF01-BR-004 · Quy tắc và chuyển trạng thái

Phân biệt dữ liệu khách, đề xuất và xác minh thực tế. Ranh giới đã duyệt giữ theo revision.

| Trước | Sự kiện và tác nhân | Sau và tác động |
|---|---|---|
| Được giao hồ sơ và đủ điều kiện ghi nhận khảo sát | AE/KTV/Admin thực hiện luồng và thỏa kiểm tra | Bản nháp → gửi duyệt → duyệt hoặc trả sửa |

**Ví dụ** Zone C lấn Zone B thì AE sửa ranh trước khi gửi lại.

**Tham chiếu** `ConsultationRepository.AddSurveyAsync và FarmSurveyConfiguration`, Frontend `consultations/:id/survey/edit`, [API](../api/API.md), [database](../architecture/DATABASE.md), [quy tắc](BUSINESS_RULES.md), [ma trận kiểm thử](#ma-tran-truy-vet).

#### Xử lý và đối chiếu bổ sung · Revision khảo sát và ranh giới thực tế

Xung đột revision thì tải lại bản khảo sát trước khi lưu. Khi onsite nhận thấy ranh giới khác, giữ cả hai bản; nếu ảnh hưởng phạm vi thuê, trả hồ sơ xử lý trước khi duyệt báo cáo.

**Căn cứ kiểm tra source.** ConsultationRepository.AddSurveyAsync; FarmSurveyConfiguration; ConsultationsController; ConsultationSurveyPage.jsx; SurveyVerificationTests.cs, survey.test.jsx.

#### Tra cứu khảo sát và phương án từ hồ sơ nông trại

**Tác nhân và điều kiện.** Admin hoặc chủ nông trại còn quyền truy cập mở yêu cầu đã liên kết với nông trại. Màn hình chỉ đọc, không nhập liệu và không thay đổi hồ sơ hay số tiền.

1. Trong **Nông trại và khu vực**, chọn nông trại và mở hồ sơ khảo sát. Thanh điều hướng cho phép về nông trại với khu vực và trang lịch sử đã chọn, hoặc về trang danh sách trước đó.
2. Chọn **Xem phiên bản** để mở hộp thoại chi tiết gồm tên nông trại, thời điểm ghi nhận, thông tin và ảnh của lần khảo sát. Đóng bằng nút × hoặc phím Esc để trở về nút vừa chọn trên cùng trang lịch sử. Mỗi khu vực có tên, cây trồng, tuổi cây và ghi nhận. Với bản ghi chuyển từ báo cáo có vị trí bắt đầu bằng tên khu vực và đúng hai dòng ghi nhận, giao diện tách tình trạng cây và ghi chú kỹ thuật. Các ghi nhận khác giữ nguyên văn. Tên khu vực hiện tại chưa xuất hiện trong phiên bản được liệt kê riêng. Việc so khớp theo tên không xác định được khu vực đã đổi tên.
3. Chọn **Xem phương án**. Với phương án từ báo cáo đã duyệt, kiểm tra tổng tiền thuê, phí CropFlex nếu có và tổng chi phí. Chọn từng khu vực hoặc **Thiết bị dùng chung** nếu có để xem kỳ thuê, đơn giá, số lượng và thành tiền. Đóng hộp thoại để về lịch sử.

**Ngoại lệ.** Mã không hợp lệ hiển thị cảnh báo và đường về danh sách. Khi không có dữ liệu, kiểm tra lại yêu cầu đã chọn. Nếu API từ chối truy cập, kiểm tra quyền và liên kết nông trại trước khi thử lại. Không suy ra thiết bị hoặc khu vực từ phần chênh lệch giữa các khoản tiền.

**Kiểm chứng.** TESTED trên Frontend với API giả lập bằng `tests/survey.test.jsx` và Edge ở 1440, 768, 390 px. Đã kiểm tra mở và đóng hộp thoại khảo sát, khôi phục tiêu điểm, chuyển nhóm thiết bị, quay lại theo cấp, dữ liệu rỗng và lỗi quyền. UNVERIFIED với bản giao diện mới trên Docker nghiệp vụ. Đối chiếu `SurveyZoneResponse`, `ProposalResponse.Zones`, `ProposalResponse.FarmEquipment` và [API](../api/API.md).

<a id="uc-005"></a>

### MF01-UC-005 · Lập phương án thuê và tính phí

**Phân loại** PARTIALLY_IMPLEMENTED\
**Tác nhân chính và phối hợp** AE/Admin\
**Mục đích, trigger và tiền điều kiện** Có dữ liệu khảo sát.\
**Dữ liệu đầu vào** SKU, số lượng, kỳ thuê theo Zone, phí công tác và tuyến.\
**Kết quả và điều kiện kết thúc** Báo cáo trình duyệt → duyệt tạo phương án hoặc trả sửa.

<a id="buoc-05"></a>

#### Bước 05 · Thiết kế phương án và báo giá

**Bối cảnh, đối tượng và điều kiện bắt đầu.** Đã có dữ liệu khảo sát để đề xuất thiết bị và dịch vụ.

##### Thông tin đầu vào

SKU, số lượng, Zone, kỳ thuê và giá snapshot theo từng dòng; tuyến một chiều để tính phí đi và kỳ thuê.

##### Trình tự thao tác

1. AE chọn phạm vi Farm/Zone.
2. AE thêm SKU và số lượng dự kiến, chưa chọn serial.
3. AE xác nhận thời hạn theo từng Zone.
4. Backend tính chi phí từ cấu hình và báo giá.
5. AE gửi phiên bản cho Admin.

##### Luồng thay thế 05.1 · Điều chỉnh thương mại

AE sửa phiên bản của cùng hồ sơ sau quyết định Admin, giữ dữ liệu khảo sát không đổi nếu còn đúng.

##### Luồng ngoại lệ 05.1 · Thiếu tuyến OSRM

Chưa thể xác lập phí theo tuyến; AE xác minh dữ liệu hoặc ghi điều chỉnh có căn cứ theo quy tắc.

##### Luồng ngoại lệ 05.2 · Thiết bị dùng chung cấp Farm bị guard chặn

Giữ đề xuất hoặc sửa phạm vi hợp lệ; không dùng fixture để kết luận luồng runtime đã mở.

##### Điểm xử lý bổ sung · Duyệt phương án khi tồn kho thay đổi

Phân biệt giá dự kiến và số tiền snapshot được chốt cùng lượt giữ kho. [Chi tiết MF01-UC-005](#uc-005).

##### Kết quả và bàn giao

**Điểm vào và thao tác.** AE chọn SKU và lượng theo từng Zone, kỳ thuê, vị trí dự kiến. Dùng danh mục và năng lực DriverCode để xem khả năng bố trí.

**Dữ liệu, trạng thái và bàn giao.** Tính thành tiền từ giá và kỳ thuê từng dòng, lưu báo cáo/giá theo phiên bản. Hồ sơ nháp chưa giữ kho. Gửi Admin xem ở bước 06.

**Lưu ý xử lý.** Thiếu tuyến hoặc giá: bổ sung thông tin trước khi gửi. Thiết bị dùng chung cấp Farm theo thiết kế, áp dụng guard runtime.

**Điểm tiếp theo.** Bước 06. Tra cứu [MF01-UC-005](#uc-005), [MF01-UC-006](#uc-006).



<a id="buoc-06"></a>

#### Bước 06 · Xét duyệt phương án

**Bối cảnh, đối tượng và điều kiện bắt đầu.** Admin nhận bản phương án đã trình.

##### Thông tin đầu vào

Mã hồ sơ, revision, quyết định duyệt/trả và lý do khi trả.

##### Trình tự thao tác

1. Admin mở đúng phiên bản báo cáo.
2. Admin đọc ranh, giá, thời hạn và SKU.
3. Admin chọn duyệt.
4. Backend kiểm revision và thử giữ kho trong cùng transaction.
5. Khi commit thành công, checkout mới được khởi tạo.

##### Luồng thay thế 06.1 · Trả phương án

Admin ghi lý do để AE sửa, giữ lịch sử revision và chưa tạo hold mới.

##### Luồng ngoại lệ 06.1 · Revision đã thay đổi

Backend chặn thao tác từ bản cũ; Admin tải lại và đọc thay đổi trước khi duyệt.

##### Luồng ngoại lệ 06.2 · Kho thiếu khi duyệt

Dừng transaction duyệt/giữ, chưa mở checkout; xử lý nhu cầu trước lượt duyệt khác.

##### Kết quả và bàn giao

**Điểm vào và thao tác.** Admin mở đúng phiên bản báo cáo, kiểm ranh giới, phạm vi thiết bị, số lượng, thời hạn và giá.

**Dữ liệu, trạng thái và bàn giao.** Duyệt đi cùng kiểm giữ kho ở bước 07. Khi trả sửa, lưu lý do cho AE mở lại báo cáo. Công tác AE có thể vẫn đang trên đường về.

**Lưu ý xử lý.** Phiên bản đã đổi thì tải lại. Không duyệt tách một phần để bỏ qua lỗi kho hoặc ranh giới.

**Điểm tiếp theo.** Bước 07. Tra cứu [MF01-UC-005](#uc-005), [MF01-UC-007](#uc-007).

#### Tóm tắt bàn giao trong Use Case

1. AE đề xuất SKU và lượng, chưa chọn serial.
2. Chốt thời hạn và giá từng dòng; Backend tổng hợp, kiểm điều kiện và Admin duyệt hoặc trả lý do.
3. Duyệt tạo snapshot; nháp không giữ kho.

#### MF01-UC-005-A01 · Luồng thay thế

Sửa theo revision; Farm dùng chung UAV và UAV Gateway theo thiết kế, gateway gắn với UAV. Zone có Sensor Gateway và sensor riêng theo cấu hình.

#### MF01-UC-005-E01 · Luồng ngoại lệ

- **Thiếu tuyến.** Chưa chốt phí phụ thuộc tuyến. AE kiểm tra lại dữ liệu đi lại.
- **Không đủ SKU hoặc lượng.** Từ chối lượt duyệt, chỉnh phương án và kiểm lại kho.
- **Có thiết bị dùng chung Farm thuộc phạm vi bị khóa.** Giữ phương án tại bước thẩm định. Chưa xem tính năng thuê cấp Farm là khả dụng.

#### MF01-BR-005 · Quy tắc và chuyển trạng thái

Phí đi tính theo đường một chiều, không cộng đường về; lịch vẫn dùng cả hai chiều. Tổng tiền thuê = tổng thành tiền các dòng; phí công tác được ghi riêng.

| Trước | Sự kiện và tác nhân | Sau và tác động |
|---|---|---|
| Có dữ liệu khảo sát | AE/Admin thực hiện luồng và thỏa kiểm tra | Báo cáo trình duyệt → duyệt tạo phương án hoặc trả sửa |

**Ví dụ** Zone A 3 tháng, B 6, C 9; giá từng dòng dùng thời hạn tương ứng.

**Tham chiếu** `ProposalRepository.cs`, Frontend `consultations/:id/survey/:reportId`, [API](../api/API.md), [database](../architecture/DATABASE.md), [quy tắc](BUSINESS_RULES.md), [ma trận kiểm thử](#ma-tran-truy-vet).

<a id="chuong-2"></a>

#### Xử lý và đối chiếu bổ sung · Duyệt phương án khi tồn kho thay đổi

Admin duyệt đúng revision. Nếu tồn không đủ tại thời điểm duyệt, quay về điều chỉnh lượng và phương án; nếu khách không đồng ý, tiếp tục revision hoặc kết thúc theo quyết định ghi nhận. Tạo checkout sau khi phương án tài chính và hold lưu thành công.

**Căn cứ kiểm tra source.** ProposalRepository và ConsultationRepository.OnlineReport; DeviceProposalConfiguration, RentalStockHoldConfiguration; API tư vấn/phương án; ProposalPanel.jsx; B913ProposalPlacementTests.cs, proposal.test.jsx.

## Kho, đặt cọc và hợp đồng

<a id="uc-006"></a>

### MF01-UC-006 · Danh mục, SKU, DriverCode và nhập kho

**Phân loại** IMPLEMENTED\
**Tác nhân chính và phối hợp** Admin/MF02\
**Mục đích, trigger và tiền điều kiện** Có sản phẩm hoặc lô hàng cần quản lý.\
**Dữ liệu đầu vào** Danh mục, SKU, thuộc tính, DriverCode, giá nhập và lô; API auto dùng Quantity, nhánh legacy/Excel v1 dùng serial.\
**Kết quả và điều kiện kết thúc** Phiếu nhập và lịch sử biến động được lưu, serial mới hợp lệ chuyển sang Available.

#### Luồng chính

1. Admin quản lý danh mục và SKU; driver ở SKU quy định chức năng đo, board profile và yêu cầu chân.
2. Serial quản lý từng thiết bị; nhiều serial không tạo nhiều sản phẩm công khai.
3. Giá nhập độc lập giá thuê.

#### Nhập thủ công theo số lượng — Backend Phase 1 và Frontend Phase 2 IMPLEMENTED

**Tiền điều kiện:** Admin có quyền ManageUsers; SKU đã có đang hoạt động hoặc thông tin SKU mới hợp lệ. Admin mở Quản lý kho → Nhập kho để chọn SKU mới/cũ, hoặc mở chi tiết SKU → Nhập thêm thiết bị. Cần Backend Phase1 cùng migration serial counter đã được triển khai; trong lượt này chỉ chạy migration ở DB test.

**Luồng áp dụng từ Master Phase 1, thay mô tả hai form chỉ tự sinh của Phase 2 cũ**

1. Admin chọn SKU hiện có hoặc tạo mới với tên, mã và metadata hợp lệ. Có thể bổ sung ảnh sau khi nhập. Với cảm biến chọn loại từ danh mục Backend. Với Pi chọn Bộ thu trên thiết bị bay. Việc nhập kho chưa đăng ký Pi và chưa phân bổ vào công việc.
2. Chọn tự sinh (mặc định 1, từ 1–500, bắt buộc mã lô) hoặc dán mã thiết bị nội bộ, mỗi dòng một mã, tối đa 500. Mã có sẵn không bắt buộc lô. Giá mỗi thiết bị là VND nguyên không âm tối đa 18 chữ số hoặc trống. Nhà cung cấp tối đa 200, ghi chú 1000, lô 120. Ngày không được sau ngày hiện tại theo giờ Việt Nam. Bỏ trống để dùng ngày hiện tại.
3. Xem tổng giá và tiền tố minh họa, xác nhận một lần. Backend kiểm quyền, dữ liệu và mã yêu cầu, khóa nhập và ghi nguyên phiếu, biến động, counter và cấp bổ sung theo quy tắc hiện có. Mỗi thiết bị mới bắt đầu ở Available.
4. Đọc lại phiếu theo ID để xem mã đã cấp, tổng giá và lô. Hoàn tất hoặc mở lịch sử. Xem lô trong SKU hoặc mục Lô hàng. Lịch sử biến động tách khỏi danh sách phiếu.

**Ngoại lệ và khôi phục**

- Thiếu quyền trả 401/403. Dữ liệu sai, trùng mã hoặc profile không tương thích trả 400/409. Không ghi dở phiếu. Admin sửa form hoặc dùng chức năng sửa SKU riêng. Khi đang gửi, form khóa thao tác lặp và đóng.
- Mất kết nối hoặc 5xx khi gửi. Giữ nội dung và dùng Thử lại cùng yêu cầu khi còn mở hộp thoại. Nếu đã đóng hoặc tải lại trang, đối chiếu lịch sử trước khi nhập mới. Không lưu ảnh và bản nháp vào bộ nhớ trình duyệt dài hạn. Cùng khóa khác nội dung trả 409, không ghi phiếu mới.
- Có ID nhưng lỗi đọc. Admin dùng Tải lại phiếu, chỉ GET. Phiếu đã ghi không bị tạo lại.
- Lô cũ không mã được tách riêng. Không gán số giữ chỗ chưa xác định serial vào từng lô. Hệ thống không đổi định danh cũ, quyền IoT, điều kiện thuê hoặc kiểm thử lắp đặt.

**Tương thích và tác động** — Frontend cũ có thể gửi một mã tay khi thiếu cả quantity và serials. Excel giữ workbook ba sheet. Migration bổ sung khóa chống lặp và dấu vân tay vào phiếu, giữ nguyên serial, lô, firmware và quy trình giữ chỗ, thuê, xuất, gán. Xem [tiến độ Master Phase 1](../development/SMARTFARM_REFACTOR_PROGRESS.md).

#### Nhập kho qua Excel

1. Admin mở kho → Nhập Excel → **Tải Excel mẫu**. Khi nhập thêm, chỉ chọn SKU ở cột A của `Nhap_Kho`, kiểm tra tên tại cột H, nhập lô, số lượng, giá, ngày và thông tin tùy chọn. Để trống hai sheet còn lại.
2. Với SKU mới, khai báo ở `San_Pham`, chọn danh mục tại cột B. Chỉ điền `Danh_Muc` nếu cần tạo danh mục mới. Dropdown kết hợp dữ liệu kho lúc tải mẫu với mã mới trong file. Ngày nhập không ở tương lai theo giờ Việt Nam. Giá nhập là số nguyên VND. Nếu có ảnh PNG/JPEG, chèn dạng đặt trên ô, neo vào cột D cùng dòng SKU.
3. Admin chọn loại thiết bị, bắt buộc chọn DriverCode cho `SENSOR`. Các vai trò khác để trống DriverCode. Backend tự gán ESP8266 cho `SENSOR_GATEWAY`. Dropdown lấy từ catalog Backend khi tải mẫu. Công thức trên sheet hiển thị chức năng đo theo driver, còn hệ thống suy ra danh sách đo từ catalog khi xác thực. Nếu nhập tay danh sách đo, giá trị phải khớp driver. Mọi serial của SKU dùng chung driver, board và thông số.
4. Với tệp `.xlsx` hợp lệ tối đa 1.500.000 byte và 500 dòng dữ liệu mỗi sheet, Admin bấm **Kiểm tra dữ liệu**. Màn hình hiện ba tab, đánh dấu dữ liệu đã tồn tại, hiện lỗi theo sheet/dòng/cột và đếm số serial hợp lệ cùng tổng giá nhập tương ứng. Preview chỉ đọc và nút xác nhận bị khóa khi có lỗi hoặc không có serial hợp lệ.
   **IMPLEMENTED · 15/12/2026.** Admin chọn loại cảm biến trong Nhập thủ công hoặc Chỉnh sửa SKU từ `GET /api/installations/hardware-catalog`. Web hiển thị phép đo và lưu DriverCode qua API kho. Tệp Excel mới dùng danh sách cùng nguồn ở cột F và tự điền cột G. Khi không tải được danh mục, thử lại trước khi lưu cảm biến. Mã lạ bị từ chối. Cột K của tệp cũ chỉ phục vụ tương thích. Serial kế thừa cấu hình SKU. Đã kiểm thử API, Excel, form và lọc GPIO bằng PostgreSQL tạm và Vitest.
5. Khi có cảnh báo trùng dòng hoặc tương tự phiếu cũ, Admin kiểm tra và đánh dấu đồng ý nhập đủ số lượng trước khi xác nhận. Backend đọc lại tệp, khóa dữ liệu liên quan, kiểm tra lại theo tồn kho hiện tại và tạo tất cả phiếu trong một giao dịch. Mỗi ngày nhập tạo một phiếu, mỗi serial mới vào `Available` và có biến động nhập kho. Màn hình trả mã phiếu, số lượng và cho phép mở chi tiết để đối chiếu lịch sử.
6. Admin liên kết nội dung công khai với SKU, nhập mô tả, giá thuê nguyên dương và xác nhận đã đối chiếu thông số kỹ thuật. Công khai cần SKU hoạt động, ảnh kho và ít nhất một serial `Available`. UAV, UAV Gateway và Sensor Gateway được công khai với danh sách đo rỗng nếu đủ điều kiện khác. Cảm biến và các SKU còn lại cần chức năng đo. Giữ hàng, phê duyệt xuất serial, lắp đặt và cấp quyền theo các bước sau. Nhập thủ công legacy nhận một serial; nhánh API Quantity được mô tả riêng ở trên.

#### MF01-UC-006-E01 · Luồng ngoại lệ

- **Mẫu cũ, tệp hỏng hoặc sai cấu trúc.** API từ chối tệp không đọc được hoặc không đúng giới hạn. Nếu đọc được nhưng dữ liệu, ảnh hay tham chiếu sai, preview chỉ rõ vị trí. Admin dùng mẫu hiện hành, sửa tệp rồi kiểm tra lại. Chưa có phiếu hoặc serial nào được ghi.
- **Danh mục hoặc SKU đã có.** Dùng lại khi thông tin khớp. Workbook có thể gán danh mục cho SKU cũ chưa có danh mục. Các thay đổi thông tin khác đi qua chỉnh sửa SKU tương ứng. Dòng serial trùng, mã phiếu đã dùng hoặc dữ liệu xung đột chặn toàn bộ tệp.
- **Gửi lại hoặc tồn kho thay đổi giữa hai bước.** Gửi lại cùng tệp qua endpoint xác nhận trả các phiếu đã nhập với `alreadyImported` và giữ nguyên tồn. Tệp khác dùng lại mã phiếu/serial gặp lỗi kiểm tra. Nếu ghi đồng thời gây xung đột, API yêu cầu kiểm tra lại, giao dịch đang thực hiện được hoàn tác.
- **Driver firmware không hợp lệ hoặc đã ngừng chọn mới.** ID phải tồn tại, ACTIVE cho SKU SENSOR mới và không dùng cho vai trò khác. ID bị deprecated sau preview bị chặn khi xác nhận. Admin chọn ID hợp lệ, sửa workbook và xem trước lại; lỗi không tạo phiếu. SKU đã có để trống cột K sẽ giữ binding, kể cả DEPRECATED; nhập thêm serial không đổi binding. Mẫu ba sheet thiếu K vẫn được đọc, còn mẫu một sheet cũ phải chuyển sang mẫu mới. Khi API lỗi, giao diện giữ file và bản xem trước để sửa hoặc thử lại.

#### MF01-BR-006 · Quy tắc và chuyển trạng thái

InventoryRepository.cs

| Trước | Sự kiện và tác nhân | Sau và tác động |
|---|---|---|
| Có sản phẩm hoặc lô hàng cần quản lý | Admin kiểm tra và xác nhận workbook | Phiếu nhập và biến động kho được lưu, serial hợp lệ chuyển sang Available |

**Ví dụ** Hai serial của SKU DHT11 dùng cùng DriverCode và cùng hai chức năng đo.

**Tham chiếu** `InventoryThreeSheetWorkbook.cs`, `InventoryRepository.Workbook.cs`, `InventoryApiTests.cs`, Frontend `inventory`, [API](../api/API.md), [database](../architecture/DATABASE.md), [quy tắc](BUSINESS_RULES.md).

<a id="uc-007"></a>

### MF01-UC-007 · Giữ kho và thanh toán đặt cọc

**Phân loại** IMPLEMENTED\
**Tác nhân chính và phối hợp** Admin, khách hàng, hệ thống SmartFarm và PayOS\
**Mục đích, trigger và tiền điều kiện** Admin duyệt phương án hợp lệ.\
**Dữ liệu đầu vào** SKU, số lượng, tỷ lệ cọc đã chốt và số tiền PayOS.\
**Kết quả và điều kiện kết thúc** WAITING_DEPOSIT → DEPOSIT_CONFIRMED; hold CONFIRMED, giao dịch SUCCEEDED.

<a id="buoc-07"></a>

#### Bước 07 · Kiểm tồn và giữ kho

**Bối cảnh, đối tượng và điều kiện bắt đầu.** Gắn với thao tác duyệt phương án đã hợp lệ.

##### Thông tin đầu vào

SKU và lượng theo snapshot là bắt buộc; tỷ lệ lấy từ chính sách hiện hành khi chụp tài chính.

##### Trình tự thao tác

1. Backend xác định SKU và tổng lượng theo proposal.
2. Backend kiểm tồn khả dụng khi các lượt cạnh tranh cùng SKU.
3. Backend ghi hold theo lượng, chưa chọn serial.
4. Backend lưu snapshot tiền thuê, cọc và số dư.
5. Sau commit mới kích hoạt bước tạo link.

##### Luồng thay thế 07.1 · Tái sử dụng hold

Cấp lại link hợp lệ dùng lại hold còn hiệu lực, không giữ chồng.

##### Luồng ngoại lệ 07.1 · Thiếu một SKU

Bác toàn lượt duyệt giữ kho, Admin yêu cầu chỉnh phương án hoặc xử lý nguồn hàng.

##### Luồng ngoại lệ 07.2 · Duyệt đồng thời

Backend chỉ xác nhận các lượt đủ khả dụng sau kiểm tra nguyên tử; hồ sơ thua giữ trạng thái trước đó.

##### Kết quả và bàn giao

**Điểm vào và thao tác.** Backend kiểm khả dụng theo SKU trong transaction duyệt. Kiểm tổng lượng đã giữ và nhu cầu của phương án.

**Dữ liệu, trạng thái và bàn giao.** Giữ số lượng, chưa chỉ định serial. Chụp tổng thuê và tỷ lệ cọc. Commit thành công mới gọi PayOS ở bước 08.

**Lưu ý xử lý.** Thiếu kho hoặc duyệt cạnh tranh không đủ lượng: chặn giao dịch, chưa tạo link cho phương án thất bại.

**Điểm tiếp theo.** Bước 08. Tra cứu [MF01-UC-007](#uc-007), [MF01-UC-013](#uc-013).


<a id="buoc-08"></a>

#### Bước 08 · Tạo link và xử lý đặt cọc

**Bối cảnh, đối tượng và điều kiện bắt đầu.** Admin duyệt giữ kho thành công; khách chưa có xác nhận cọc.

##### Thông tin đầu vào

Phương án đã duyệt, lượng theo mã SKU đang giữ cho phương án và bảng tiền đã chốt. Khi tạo link, hệ thống ghi mã giao dịch, đường dẫn và hạn thanh toán. Admin nhập lý do khi xử lý hủy hoặc chỉnh.

##### Trình tự thao tác

1. Sau khi Admin duyệt và hệ thống lưu thành công lượng giữ kho cùng bảng tiền, SmartFarm tạo mã giao dịch và yêu cầu PayOS mở link theo tổng phải trả đợt đầu.
2. SmartFarm kiểm tra phản hồi, lưu link, mã QR và hạn hiệu lực. Admin có thể xem lượt thanh toán hiện hành trên hồ sơ.
3. SmartFarm gửi link cho khách. Khách mở link còn hiệu lực và thanh toán theo số tiền đã chốt.
4. SmartFarm kiểm tra kết quả PayOS bằng thông báo đã xác thực hoặc đối soát. Mã đơn, link, tiền, phương án và lượng kho đang giữ phải khớp. Trang quay về từ PayOS chỉ hướng dẫn khách xem trạng thái.
5. Nếu kết quả hợp lệ, hệ thống đồng thời ghi nhận đã thu cọc, xác nhận lượng thiết bị đang giữ và chuyển phương án sang đã đặt cọc. Admin nhận thông báo và tiếp tục [cấp hoặc liên kết tài khoản](#uc-009).

##### Điểm xử lý bổ sung · Sửa hoặc hủy khi link đã phát hành

Nếu khách cần sửa, trở lại phương án sau đối soát; nếu dừng, lưu lý do và xử lý giữ kho. [Chi tiết MF01-UC-008](#uc-008).

##### Điểm xử lý bổ sung · Thông báo theo đối tượng và link hiện hành

Sau khi mở thông báo, kiểm tra hồ sơ và phiên bản giao dịch. Thao tác đọc không thay đổi nghiệp vụ thanh toán. [Chi tiết MF01-UC-029](#uc-029).

##### Kết quả và bàn giao

**Điểm vào và thao tác.** Sau khi duyệt và giữ kho thành công, Backend tự mở checkout. Khách thanh toán từ link hợp lệ, Admin quản lý ngoại lệ.

**Dữ liệu, trạng thái và bàn giao.** Xác minh thành công chuyển giao dịch SUCCEEDED, hold CONFIRMED và phương án DEPOSIT_CONFIRMED. Admin mở hồ sơ ở bước 09. Nhánh link và đối soát được mô tả riêng ở dưới.

**Lưu ý xử lý.** Link lỗi, hết hạn, điều chỉnh, hủy, thanh toán muộn và webhook trùng xem bảng nhánh. Tồn giữ duy trì cho tới quyết định hợp lệ.

**Điểm tiếp theo.** Cọc hợp lệ chuyển [UC-009](#uc-009). Sửa hoặc hủy phương án chuyển [UC-008](#uc-008).

##### Các trường hợp cần xử lý

##### Luồng ngoại lệ 08.3 · PayOS chưa được cấu hình

Tại bước 1, Backend kiểm khả năng checkout. Khi cấu hình không hợp lệ, lưu LINK_CREATION_FAILED trên phương án và báo Admin. Chưa có mã giao dịch hoặc link có hạn cho lượt này. Hệ thống cảnh báo ngay và không tạo lời nhắc sau 12 giờ. Admin khôi phục cấu hình rồi yêu cầu thử lại trên hold đang giữ.

##### Luồng ngoại lệ 08.15 · Đã reserve order nhưng mất phản hồi

Tại bước 2, giữ order và hold để tra provider. Admin mở đối soát và xác minh order cũ trước khi tạo lại. Chặn tạo order cạnh tranh khi lượt cũ chưa rõ.

##### Luồng ngoại lệ 08.4 · Sắp hết hạn

Khi link hiện hành còn 12 giờ và khách chưa thanh toán, hệ thống gửi một lời nhắc cho Admin trong lần xử lý định kỳ đủ điều kiện. Admin mở hồ sơ để liên hệ khách. Không thay đổi số tiền, lượng giữ kho hoặc trạng thái chờ thanh toán. Mỗi lần cấp link hợp lệ có chu kỳ nhắc riêng.
##### Luồng ngoại lệ 08.5 · Link hết hạn

Mốc thông thường 48 giờ dùng hạn tuyệt đối gửi lúc bắt đầu lượt tạo link và hạn hiệu lực đã xác nhận. Worker truy vấn PayOS. Nếu đã đóng và chưa trả, ghi hết hạn, báo Admin mở trang phương án. Hold vẫn giữ. Chờ quyết định tiếp tục, chỉnh hoặc hủy.
##### Luồng thay thế 08.7 · Khách muốn tiếp tục

Admin đối soát và đóng lượt cũ khi cần, xác nhận chưa thu rồi cấp lại link trên hold hiện hữu. Hold lịch sử đã giải phóng phải kiểm khả dụng trước khi giữ lại. Lượt mới có hạn và marker riêng. Khách nhận link hiện hành. Owner không tự cấp lại.
##### Luồng thay thế 08.8 · Khách muốn điều chỉnh

Admin ghi lý do, xử lý đóng link và đối soát chưa trả, rồi giải phóng lượt giữ đủ điều kiện. AE nhận lại hồ sơ, sửa phần phương án và giữ ranh giới đã duyệt nếu không đổi khảo sát. Đi lại từ bước 05–08. Lịch sử báo giá và đơn cũ được giữ.
##### Luồng thay thế 08.9 · Khách từ chối

Admin ghi lý do và xác minh không có khoản thu trước khi hủy hoặc giải phóng kho đủ điều kiện. Nếu có khoản thu hoặc chưa đối soát được, dừng thao tác nhả kho và xem hồ sơ thanh toán.
##### Luồng thay thế 08.10 · Không liên hệ được

Admin ghi nhận tình trạng liên hệ riêng. Không tự coi đó là khách từ chối. Đối soát là điều kiện trước mọi quyết định có thể giải phóng kho. Không tự cấp lại link.
##### Luồng ngoại lệ 08.11 · Có khoản thu muộn

Tại bước 4, PayOS báo thu sau hạn hoặc sau khi thay thế phương án. Giữ chứng từ. Admin xác minh order, proposal và hold. Hệ thống không tự khôi phục phương án hoặc hoàn tiền.

##### Luồng ngoại lệ 08.16 · Số tiền không khớp snapshot

Tại bước 4, đối chiếu tiền thực nhận với snapshot. Nếu sai, ghi cần đối soát. Admin kiểm chứng từ provider. Chưa xác nhận cọc hoặc cấp tài khoản dựa vào khoản chưa xác minh.

##### Luồng ngoại lệ 08.12 · Kết quả PayOS chưa xác định

Giữ order đang cần đối soát và lượng đã giữ. Admin đối soát trên cùng order. Chặn checkout thay thế hoặc hủy làm mất khả năng đối chiếu cho tới khi xác minh hợp lệ.
##### Luồng ngoại lệ 08.13 · Webhook lặp

Sau xác thực, Backend tra giao dịch theo order và kiểm trạng thái đã chốt. Gửi lại sự kiện hợp lệ đã xử lý không xác nhận hold hay ghi nhận tiền lần hai. Tín hiệu trái trạng thái đưa vào đối soát phù hợp.
##### Luồng ngoại lệ 08.14 · Gửi email thất bại

Tại bước 3, lỗi email được ghi riêng với checkout. Admin kiểm link hiện hành và dùng thao tác gửi lại. Kho và xác nhận tiền giữ nguyên.

##### Luồng ngoại lệ 08.17 · Yêu cầu gửi lại link cũ

Tại bước 3, chỉ được gửi lại checkout hiện hành. Admin xử lý hết hạn hoặc link đã thay thế từ trang thanh toán trước. Lưu lịch sử email và giao dịch cũ.

#### MF01-UC-007-A01 · Tra cứu các nhánh tiếp tục, sửa hoặc dừng

Xem các nhánh 08.7–08.10 ở [bước thanh toán](#buoc-08). Nếu sửa phương án hoặc hủy, tiếp tục tại [UC-008](#uc-008) sau khi đã kiểm tra giao dịch hiện hành.

#### MF01-UC-007-E01 · Tra cứu ngoại lệ lúc giữ kho hoặc thanh toán

Xem từng ngoại lệ ở [bước giữ kho](#buoc-07) và [bước thanh toán](#buoc-08). Admin dùng trạng thái và chứng từ của đúng lần cấp link khi xử lý.

**Sai lệch source cần xử lý.** API xác nhận cọc thủ công chỉ còn áp dụng được cho phương án không có báo cáo nguồn; Backend chặn đường này với phương án sinh từ báo cáo đã duyệt. Cần xác định phạm vi hồ sơ còn dùng đường này trước khi sửa. Quy tắc đặt cọc MF01 là xác minh qua PayOS.

#### MF01-BR-007 · Quy tắc và chuyển trạng thái

Cọc = tiền thuê × tỷ lệ snapshot, làm tròn VNĐ midpoint away from zero; đợt đầu của phương án mới chỉ thu tiền cọc. Mặc định 30%, cấu hình 0,01–100%; nhắc trước 12 giờ theo hạn thực tế, mặc định 48 giờ.

| Trước | Sự kiện và tác nhân | Sau và tác động |
|---|---|---|
| Admin duyệt phương án hợp lệ | Admin/PayOS/Worker/Khách thực hiện luồng và thỏa kiểm tra | WAITING_DEPOSIT → DEPOSIT_CONFIRMED; hold CONFIRMED, giao dịch SUCCEEDED |

**Ví dụ** Thuê 10 triệu với tỷ lệ cọc 30%, đợt đầu 3 triệu và còn 7 triệu. Giao dịch lịch sử đã phát hành có phí CropFlex tiếp tục được đối soát theo số tiền gốc.

**Tham chiếu** `ConsultationRepository.RentalDepositExpiry.cs`, Frontend `payments/rental-deposits/:consultationId/:proposalId`, [API](../api/API.md), [database](../architecture/DATABASE.md), [quy tắc](BUSINESS_RULES.md), [ma trận kiểm thử](#ma-tran-truy-vet).

#### Xử lý và đối chiếu bổ sung · Đối soát và nhắc theo lần cấp link

Nếu chưa xác định kết quả PayOS, đối soát trước khi tạo khoản thu khác. Lỗi cấu hình chưa tạo được link báo Admin ngay, chưa có mốc nhắc cho lượt đó. Link cấp lại có hạn và mốc nhắc riêng. Nếu xác nhận đã thu, chuyển xử lý cọc thành công.

**Căn cứ kiểm tra source.** ConsultationRepository.RentalDepositExpiry/PayOs; RentalDepositConfiguration, PayOsTransactionConfiguration; PayOsController; RentalDepositPaymentPage.jsx; PayOsRentalDepositTests.cs.

<a id="uc-008"></a>

### MF01-UC-008 · Điều chỉnh hoặc hủy phương án

**Phân loại** IMPLEMENTED\
**Tác nhân chính và phối hợp** Admin/AE\
**Mục đích, trigger và tiền điều kiện** Phương án chưa được xác nhận thanh toán.\
**Dữ liệu đầu vào** Kết quả liên hệ, lý do, dữ liệu PayOS và thay đổi dự kiến.\
**Kết quả và điều kiện kết thúc** Phương án cũ SUPERSEDED khi được thay thế; giữ lịch sử.

#### Luồng chính

1. Admin mở phương án đang chờ đặt cọc và ghi kết quả liên hệ. Khách có thể tiếp tục phương án, yêu cầu sửa hoặc dừng.
2. SmartFarm kiểm lượt thanh toán hiện hành. Admin xử lý đối soát và xác nhận link đã đóng, chưa có khoản thu, trước khi thay phương án hoặc trả kho. Quy trình kiểm chứng thanh toán nằm tại [UC-007](#uc-007).
3. Nếu khách yêu cầu sửa, Admin ghi lý do và trả hồ sơ cho AE. Hệ thống xử lý lượng giữ cũ khi đủ điều kiện và bảo toàn lịch sử giao dịch, phương án và khảo sát.
4. AE sửa nội dung được yêu cầu. Admin duyệt bản mới và kiểm kho lại trước khi tạo link mới. Quay về [UC-005](#uc-005) rồi [UC-007](#uc-007).
5. Nếu khách dừng, Admin lưu lý do và thực hiện hủy khi đủ điều kiện. Hệ thống xử lý lượng giữ và kết thúc phương án; lịch sử không bị xóa.

#### MF01-UC-008-A01 · Luồng thay thế

Nếu khách tiếp tục phương án cũ, giữ hold và cấp lại link hợp lệ; chưa liên hệ được ghi nhận riêng với từ chối.

#### MF01-UC-008-E01 · Luồng ngoại lệ

- **PayOS xác nhận đã thu.** Chặn sửa/hủy như phương án chưa cọc. Chuyển kiểm tra giao dịch đã thu.
- **PayOS chưa đủ bằng chứng.** Giữ kho và giao dịch, Admin đối soát lại trước khi lập revision.
- **Link còn mở.** Xác minh và đóng link theo quy trình trước khi thay phương án hoặc giải phóng kho.

#### MF01-BR-008 · Quy tắc và chuyển trạng thái

Giữ revision, giao dịch và ranh giới cũ; điều chỉnh thương mại không buộc khảo sát lại. Hủy phải có lý do.

| Trước | Sự kiện và tác nhân | Sau và tác động |
|---|---|---|
| Phương án chưa được xác nhận thanh toán | Admin/AE thực hiện luồng và thỏa kiểm tra | Phương án cũ SUPERSEDED khi được thay thế; giữ lịch sử |

**Ví dụ** Khách đổi số lượng Zone B, AE sửa phương án mà giữ ranh đã khảo sát.

**Tham chiếu** `ConsultationRepository.RentalLifecycle.cs`, Frontend `consultations/:id`, [API](../api/API.md), [database](../architecture/DATABASE.md), [quy tắc](BUSINESS_RULES.md), [ma trận kiểm thử](#ma-tran-truy-vet).

#### Xử lý và đối chiếu bổ sung · Sửa hoặc hủy khi link đã phát hành

Đối soát trước khi hủy hoặc sửa. Link còn hiệu lực hoặc khoản thu đã xác nhận thì dừng đường hủy như giao dịch chưa trả. Khi đủ điều kiện sửa, quay lại revision; nếu hủy, ghi lý do và xử lý hold theo trạng thái.

**Căn cứ kiểm tra source.** ConsultationRepository.RentalLifecycle/Adjustment; RentalAdjustmentConfiguration; API vòng đời tư vấn; ConsultationsPage.jsx; PayOsRentalDepositTests.cs, rental-deposit-payment.test.jsx.

<a id="uc-009"></a>

### MF01-UC-009 · Cấp tài khoản FarmOwner

**Phân loại** IMPLEMENTED\
**Tác nhân chính và phối hợp** Admin/FarmOwner\
**Mục đích, trigger và tiền điều kiện** Đã xác nhận cọc hoặc hồ sơ thanh toán hợp lệ.\
**Dữ liệu đầu vào** Thông tin khách đã xác minh, hồ sơ và email.\
**Kết quả và điều kiện kết thúc** Hồ sơ cọc xác nhận → liên kết chủ và bước thông tin bên thuê.

<a id="buoc-09"></a>

#### Bước 09 · Cấp hoặc liên kết tài khoản

**Bối cảnh, đối tượng và điều kiện bắt đầu.** Tiền cọc đã được xác minh. Hệ thống kiểm tra hồ sơ khách.

##### Thông tin đầu vào

Hệ thống dùng ID chủ hồ sơ hoặc email đã chuẩn hóa để xác định tài khoản.

##### Trình tự thao tác

1. **B03.1 · IMPLEMENTED**. Sau khi lưu cọc và giữ kho, Backend tự tiếp tục trong giao dịch riêng. Backend kiểm phương án hiện hành, đúng revision báo cáo đã duyệt và đúng một giao dịch cọc đã xác minh. Giao dịch phải khớp số tiền, có giữ kho `Confirmed` và không còn lượt cần đối soát. Xem [UC-007](#uc-007) về tiền cọc và giữ kho. **TESTED** ngày 14/12/2026 với PayOsRentalDepositTests và PaidInstallationWorkflowTests trên PostgreSQL tạm, PayOS giả lập và TestMailbox.
2. Khi cần phục hồi, Admin đối chiếu tên, email, nông trại và các Zone dự kiến. Màn hình hiển thị khả năng liên kết tài khoản `NEW`, `EXISTING` hoặc `BLOCKED`. Khi xác nhận, Backend kiểm lại khách và điều kiện ở trong giao dịch có khóa hồ sơ.
3. Backend dùng FarmOwner đang hoạt động có đúng vai trò FarmOwner, hoặc tạo FarmOwner mới theo họ tên/email. Thông tin khởi tạo chỉ tồn tại dưới dạng hash của giá trị ngẫu nhiên. Email không chứa mật khẩu tạm. Backend lưu Farm, liên kết FarmOwner, các Zone theo khảo sát và yêu cầu lắp đặt `APPROVED`. Phương án sang `SUBMITTED`, yêu cầu gắn vào hợp đồng điện tử và hồ sơ hiển thị `CONFIRMED`.
4. Tài khoản mới có một thông báo email thiết lập `PENDING` được lưu cùng giao dịch. Sau commit, worker gửi email HTML và văn bản thuần có họ tên, email đăng nhập, vai trò tiếng Việt, năm tại thời điểm tạo thư và link một lần có hạn 24 giờ từ lúc cấp. Tài khoản mới và hiện có đều nhận thông báo nghiệp vụ **Bổ sung thông tin bên thuê** khi hồ sơ được xác nhận.
5. Chủ mới mở link, nhập và xác nhận mật khẩu 6–1024 ký tự, đăng nhập lại rồi tiếp tục bước 10. Tài khoản hiện có đăng nhập bằng mật khẩu của mình. Hồ sơ trước kích hoạt cho phép hoàn thành thông tin và ký hợp đồng, còn quyền vận hành IoT/UAV theo [UC-022](#uc-022).

##### Luồng thay thế 09.1 · Đã có tài khoản

Dùng thông tin đăng nhập hiện có và giữ mật khẩu. Backend chỉ gửi thông báo bổ sung thông tin bên thuê cho hồ sơ đã xác nhận, theo quy trình hiện hành.

##### Luồng ngoại lệ 09.1 · Cọc chưa xác minh

Không cấp/liên kết theo hồ sơ đó; Admin quay lại đối soát bước 08.

##### Luồng ngoại lệ 09.2 · Không đủ căn cứ liên kết

Email sai, tài khoản đã khóa, vai trò khác hoặc nhiều vai trò đều ngăn dùng tài khoản đó để xác nhận. Admin đối chiếu khách, sửa dữ liệu hợp lệ hoặc trả hồ sơ theo thẩm quyền. Không tạo Farm/Zone hoặc cấp tài khoản dở dang. Xác nhận lại hồ sơ đã liên kết hợp lệ trả yêu cầu lắp đặt có sẵn.

##### Điểm xử lý bổ sung · Tài khoản trùng hoặc chưa nhận email

Chỉ chuyển sang thông tin bên thuê khi đã xác nhận đúng Owner và Farm. [Chi tiết MF01-UC-009](#uc-009).

##### Kết quả và bàn giao

**Điểm vào và thao tác.** Hệ thống xác minh khách và liên kết hoặc cấp tài khoản. Admin giữ quyền xác nhận nếu hồ sơ chưa hoàn tất.

**Dữ liệu, trạng thái và bàn giao.** Lưu liên kết chủ hồ sơ, thông báo thiết lập hoặc tiếp tục hồ sơ. Chủ tài khoản vào bước 10; quyền IoT/UAV chính thức chưa phát sinh.

**Lưu ý xử lý.** Tài khoản đã có thì giữ mật khẩu hiện hành. Chưa xác nhận tiền hoặc không chứng minh được liên kết thì dừng và kiểm tra lại.

**Điểm tiếp theo.** Bước 10. Tra cứu [MF01-UC-009](#uc-009).

#### Tóm tắt bàn giao trong Use Case

1. Sau webhook hoặc đối soát hợp lệ, Backend liên kết tài khoản hiện có hoặc cấp tài khoản mới theo quy trình thiết lập mật khẩu và gửi thông báo.
2. FarmOwner thấy hồ sơ thuê chờ hoàn thiện.

#### MF01-UC-009-A01 · Luồng thay thế

Tài khoản trùng được sử dụng lại theo quy tắc liên kết; không thay mật khẩu ngoài quy trình xác thực.

#### MF01-UC-009-E01 · Luồng ngoại lệ

- **Giao dịch chưa xác minh.** Chưa cấp hoặc liên kết. Quay lại đối soát UC-007.
- **Hồ sơ sai khách.** Admin xác minh chủ vườn rồi dùng đúng tài khoản; chưa gắn hồ sơ vào tài khoản đang mở.

#### MF01-BR-009 · Quy tắc và chuyển trạng thái

Tài khoản có quyền vào hồ sơ chưa kích hoạt; quyền IoT/UAV chính thức mở khi thuê có hiệu lực.

| Trước | Sự kiện và tác nhân | Sau và tác động |
|---|---|---|
| Đã xác nhận cọc hoặc hồ sơ thanh toán hợp lệ | Admin/FarmOwner thực hiện luồng và thỏa kiểm tra | Hồ sơ cọc xác nhận → liên kết chủ và bước thông tin bên thuê |

**Ví dụ** Chủ Farm A đã có tài khoản dùng lại thông tin đăng nhập hiện hành.

**Tham chiếu** `InstallationDossierRepository.Paid.cs`, Frontend `installation-requests/proposals/:proposalId`, [API](../api/API.md), [database](../architecture/DATABASE.md), [quy tắc](BUSINESS_RULES.md), [ma trận kiểm thử](#ma-tran-truy-vet).

#### Cấp tài khoản từ Quản lý người dùng

1. Admin tạo người dùng với tên, email và đúng một vai trò AE, KTV hoặc FarmOwner. Địa chỉ trùng hoặc vai trò không hợp lệ làm yêu cầu thất bại. Quy trình này không cấp thêm Admin và không nhận mật khẩu do người cấp nhập.
2. Backend trả hồ sơ người dùng đã tạo và để worker xử lý email thiết lập như trên. Quyền truy cập từng Farm hoặc hồ sơ vẫn phải được gán theo nghiệp vụ tương ứng. Khi chỉnh hồ sơ tồn tại, đổi tên/email hoặc vai trò theo quyền quản trị không tự cấp lại link thiết lập.

#### Khôi phục, gửi lại và đổi mật khẩu

1. Khi link đã dùng, quá hạn hoặc thư thiết lập chưa tới, FarmOwner chọn **Quên mật khẩu**, nhập email và gửi yêu cầu. Giao diện chỉ báo đã tiếp nhận nếu API trả 200. Worker xử lý tài khoản sau đó, phát mã 6 chữ số dùng một lần, còn hạn 15 phút. Lần cấp mã thành công làm mất hiệu lực link hoặc mã trước.
2. Tại **Đặt lại mật khẩu**, người dùng nhập mã, mật khẩu mới và xác nhận. Màn hình mở ở trạng thái bình thường, kiểm tra ô đã sửa và kiểm tra toàn bộ khi bấm nút đặt lại. Lỗi biến mất khi sửa hợp lệ. **Gửi lại mã** là thao tác riêng, dùng email của yêu cầu đang có, đếm chờ 60 giây và không kiểm tra các ô mật khẩu.
3. Sau 5 lần xác minh sai, mã hiện tại hết hiệu lực và người dùng cần yêu cầu mã mới. Nếu chạm hạn cấp mã, hạn xác minh theo tài khoản hoặc giới hạn IP, chờ theo quy tắc hiện hành. Mã sai, hết hạn hoặc đã dùng nhận cùng thông báo lỗi. Mã dài 64 ký tự đã cấp trước khi chuyển sang sáu số còn dùng theo hạn gốc hoặc đến khi bị thay thế.
4. Sau khi đặt lại thành công, tất cả phiên cũ và mã/link đang có bị thu hồi, người dùng quay về đăng nhập. Người dùng đã đăng nhập vào **Đổi mật khẩu**, nhập mật khẩu hiện tại, mật khẩu mới và xác nhận. Lỗi hiển thị sau khi gửi biểu mẫu và tự hết khi trường tương ứng được sửa hợp lệ. Đổi thành công cũng yêu cầu đăng nhập lại.
5. Khi không nhận thư, Admin đối chiếu trạng thái giao nhận, SMTP và URL công khai. Lỗi gửi không hoàn tác tài khoản, giữ kho hay giao dịch cọc. SMTP chấp nhận thư chỉ xác nhận server đã nhận gửi, còn tình trạng tại hộp thư người dùng cần đối chiếu riêng. Giới hạn cấp mã và xử lý lỗi giao nhận xem [quy tắc xác thực](BUSINESS_RULES.md#27-authentication-rules) và [UC-029](#uc-029).

**Căn cứ kiểm tra source.** InstallationDossierRepository.Paid, DossierCustomerProvisioner; hồ sơ lắp đặt và quan hệ Owner/Farm; InstallationDossiersController; PaidInstallationDossier.jsx; PaidInstallationWorkflowTests.cs, paid-installation.test.jsx.

<a id="uc-010"></a>

### MF01-UC-010 · Thông tin bên thuê

**Phân loại** IMPLEMENTED\
**Tác nhân chính và phối hợp** FarmOwner/Admin\
**Mục đích, trigger và tiền điều kiện** Hồ sơ đã đặt cọc và liên kết chủ.\
**Dữ liệu đầu vào** Thông tin hợp đồng, CCCD, địa chỉ, dữ liệu tự điền.\
**Kết quả và điều kiện kết thúc** Bổ sung → gửi duyệt → duyệt hoặc yêu cầu sửa.

<a id="buoc-10"></a>

#### Bước 10 · Bổ sung và xét duyệt thông tin bên thuê

**Bối cảnh, đối tượng và điều kiện bắt đầu.** Chủ hồ sơ đã được liên kết và bước thông tin bên thuê mở.

##### Thông tin đầu vào

Tên, CCCD 12 chữ số, số điện thoại, email, địa chỉ; revision lấy từ hồ sơ; Admin nhập lý do nếu trả sửa.

**Ràng buộc trường theo SaveTenantAsync.** Owner có thể sửa dữ liệu gợi ý ở bản nháp hoặc bản trả sửa. Backend cắt khoảng trắng hai đầu trước khi kiểm.

| Trường | Nguồn và quyền sửa | Ràng buộc Backend |
|---|---|---|
| Tên | Gợi ý từ hồ sơ tư vấn, Owner sửa | 2–150 ký tự |
| CCCD | Owner nhập | Đúng 12 chữ số ASCII |
| Điện thoại | Gợi ý từ hồ sơ, Owner sửa | Chuỗi 9–16 ký tự; sau phần dấu cộng đầu chuỗi phải là chữ số ASCII |
| Email | Gợi ý từ hồ sơ, Owner sửa | Tối đa 255 ký tự, MailAddress phải phân tích được và địa chỉ phân tích phải trùng giá trị gửi, bỏ qua hoa/thường |
| Địa chỉ | Owner nhập | 5–500 ký tự |
| Quyết định Admin | Admin chọn, Backend kiểm revision PENDING | Khi trả sửa phải có lý do tối đa 1.000 ký tự |

Trạng thái hợp lệ để sửa không gồm PENDING hoặc APPROVED. Bản có tài liệu hiện hành không cho sửa trực tiếp. Lỗi trường chung là “Kiểm tra họ tên, CCCD 12 số, điện thoại, email và địa chỉ liên hệ.”

##### Trình tự thao tác

1. Owner mở form và kiểm dữ liệu gợi ý.
2. Owner nhập và gửi thông tin còn thiếu.
3. Backend lưu thông tin bên thuê theo hồ sơ.
4. Admin đọc nội dung và quyết định duyệt.
5. Backend cấp điều kiện phát hành khi duyệt.

##### Luồng thay thế 10.1 · Admin trả sửa

Ghi lý do, Owner mở hồ sơ để chỉnh rồi gửi lại.

##### Luồng ngoại lệ 10.1 · CCCD thiếu hoặc sai

Kiểm dữ liệu form và API, Owner nhập lại 12 chữ số, chưa qua duyệt.

##### Luồng ngoại lệ 10.2 · Revision/scope sai

Chặn cập nhật, tải lại hoặc đăng nhập đúng chủ; giữ thông tin trước đó.

##### Luồng ngoại lệ 10.3 · Owner đọc thông tin đã duyệt

API che CCCD trừ bốn số cuối trong bản đọc thông tin bên thuê. PDF đã phát hành vẫn theo quyền truy cập tài liệu. Nếu cần đổi dữ liệu sau phát hành phải thực hiện theo nhánh thu hồi bản chưa ký.

##### Điểm xử lý bổ sung · Trả sửa và quyền xem CCCD

Hồ sơ bị trả quay về Owner; hồ sơ duyệt đủ điều kiện chuyển phát hành PDF. [Chi tiết MF01-UC-010](#uc-010).

##### Kết quả và bàn giao

**Điểm vào và thao tác.** Owner mở hồ sơ liên kết, kiểm tra dữ liệu tự điền và cung cấp CCCD 12 số, địa chỉ cùng thông tin liên hệ.

**Dữ liệu, trạng thái và bàn giao.** Lưu bản thông tin theo hồ sơ. Admin duyệt hoặc trả sửa có lý do; khách mở hồ sơ từ thông báo. Khi duyệt xong có thể phát hành.

**Lưu ý xử lý.** Sai dữ liệu hoặc sai quyền bị chặn. CCCD được che sau duyệt ở phần thông tin, PDF tuân quyền đọc tài liệu. Snapshot tiền giữ nguyên.

**Điểm tiếp theo.** Bước 11. Tra cứu [MF01-UC-010](#uc-010).


#### Tóm tắt bàn giao trong Use Case

1. Khách kiểm tra và bổ sung thông tin, gửi Admin.
2. Admin kiểm tra đúng bên thuê, duyệt hoặc trả kèm lý do; Backend lưu nội dung và kiểm quyền đọc CCCD.

#### MF01-UC-010-A01 · Luồng thay thế

FarmOwner sửa theo lý do và gửi lại; dữ liệu tài khoản dùng làm gợi ý.

#### MF01-UC-010-E01 · Luồng ngoại lệ

- **Trường thông tin sai.** Owner sửa rồi gửi lại.
- **Ngoài quyền truy cập.** Backend từ chối. Trường hợp có quyền xem nhưng thông tin đã duyệt, áp dụng quy tắc che CCCD.

#### MF01-BR-010 · Quy tắc và chuyển trạng thái

Không cập nhật thông tin đăng nhập hoặc tiền snapshot khi sửa thông tin bên thuê.

| Trước | Sự kiện và tác nhân | Sau và tác động |
|---|---|---|
| Hồ sơ đã đặt cọc và liên kết chủ | FarmOwner/Admin thực hiện luồng và thỏa kiểm tra | Bổ sung → gửi duyệt → duyệt hoặc yêu cầu sửa |

**Ví dụ** Khách cập nhật địa chỉ liên hệ mà không đổi tổng tiền Zone A.

**Tham chiếu** `ElectronicRentalRepository.Tenant.cs`, Frontend `rental-contracts/electronic/:contractId`, [API](../api/API.md), [database](../architecture/DATABASE.md), [quy tắc](BUSINESS_RULES.md), [ma trận kiểm thử](#ma-tran-truy-vet).

#### Xử lý và đối chiếu bổ sung · Trả sửa và quyền xem CCCD

Admin trả sửa kèm lý do tối đa 1.000 ký tự. Owner sửa và gửi lại. Nếu thông tin đã đổi, Admin tải lại trước khi duyệt. Sau duyệt, Backend kiểm tra phạm vi đọc và xử lý che CCCD tại API theo quyền.

**Căn cứ kiểm tra source.** ElectronicRentalRepository.Tenant; ElectronicRentalConfiguration; ElectronicRentalsController (/api/electronic-rentals); ElectronicRentals.jsx; PaidInstallationWorkflowTests.cs, rental-contracts.test.jsx.

<a id="uc-011"></a>

### MF01-UC-011 · Hợp đồng điện tử

**Phân loại** IMPLEMENTED\
**Tác nhân chính và phối hợp** Admin/FarmOwner\
**Mục đích, trigger và tiền điều kiện** Thông tin bên thuê đã duyệt.\
**Dữ liệu đầu vào** Phiên bản, snapshot, PDF, SHA-256 và xác nhận đồng ý.\
**Kết quả và điều kiện kết thúc** Bản chưa ký → ký hoặc thu hồi; bản thu hồi không ký được.

#### Tra cứu lịch sử cấu hình doanh nghiệp và điều khoản · IMPLEMENTED · TESTED

**Tác nhân và tiền điều kiện.** Admin đã đăng nhập và mở Cấu hình hệ thống; Backend có ít nhất một `RentalTermsVersion`.

**Luồng chính.**

1. Admin mở riêng trang **Thông tin doanh nghiệp** hoặc **Điều khoản hợp đồng**. Màn hình tải phiên bản hiện hành cùng danh sách `GET /api/electronic-rentals/terms/history`, gồm mã phiên bản, thời điểm tạo và tài khoản cập nhật. Bảng lịch sử hiển thị tối đa năm phiên bản mỗi trang; trên màn hình hẹp, bảng cuộn ngang trong khung riêng và giữ cột phiên bản.
2. Admin chọn một phiên bản cũ. Frontend tải `GET /api/electronic-rentals/terms/{version}` và chỉ đọc snapshot tương ứng.
3. Trang doanh nghiệp hiển thị tên, địa chỉ, mã số thuế, người đại diện, thông tin liên hệ; trang điều khoản hiển thị nội dung điều khoản của đúng phiên bản. Phiên bản hiện hành được đánh dấu; hai trang có liên kết điều hướng qua lại.

**Ngoại lệ và tác động dữ liệu.** Nếu danh sách rỗng, trang nêu rõ chưa có lịch sử; nếu API lỗi, hiển thị trạng thái lỗi để Admin tải lại. Tra cứu không ghi hoặc thay đổi dữ liệu. Thông tin doanh nghiệp và điều khoản cùng thuộc một snapshot phiên bản; lưu một trong hai phần tạo phiên bản cấu hình mới, không ghi đè snapshot cũ. PDF đã phát hành tiếp tục tham chiếu snapshot riêng của nó.

**Giới hạn và truy vết.** API lịch sử và chi tiết chỉ cho Admin. Backend trả `authorId`, không trả tên người cập nhật; giao diện dùng mã tài khoản. Kiểm chứng trên Backend đang chạy với hai phiên bản thật (#1–#2), Chrome desktop và mobile; xem snapshot doanh nghiệp/điều khoản và đổi tab không hiện trạng thái tải lại. Nút phân trang ở trạng thái vô hiệu hóa đúng với hai dòng hiện có; thao tác sang trang tiếp theo với hơn năm phiên bản còn UNVERIFIED. Nguồn: `ElectronicRentalsController` (`terms/history`, `terms/{version}`), `ElectronicRentalRepository`, Frontend `RentalContractSettings.jsx` và `appRoutes`.

<a id="buoc-11"></a>

#### Bước 11 · Phát hành và ký hợp đồng

**Bối cảnh, đối tượng và điều kiện bắt đầu.** Bên thuê đã được Admin duyệt.

##### Thông tin đầu vào

Bản PDF sinh từ snapshot; version và SHA-256 lấy từ bản hiện hành; checkbox do Owner xác nhận.

##### Trình tự thao tác

1. Admin phát hành PDF từ snapshot.
2. Owner xem hoặc tải nội dung.
3. Owner xác nhận đồng ý.
4. Backend so version, hash và quyền.
5. Backend lưu dấu ký và mở điều kiện phân công. PDF xác nhận điện tử hiển thị họ tên từ hồ sơ tài khoản khách hàng thay cho mã tài khoản; bytes của PDF xác nhận đã lưu trước đây không bị viết lại.

##### Luồng thay thế 11.1 · Thu hồi bản chưa ký

Admin ghi lý do và version, trả về bước chỉnh sửa trước khi phát hành phiên bản mới.

##### Luồng ngoại lệ 11.1 · Phiên bản bị thu hồi

Ký bị chặn, Owner mở bản đang hiệu lực.

##### Luồng ngoại lệ 11.2 · SHA-256 sai hoặc hồ sơ không thuộc chủ

Backend từ chối ký, giữ tài liệu và trạng thái cũ.

##### Luồng ngoại lệ 11.3 · Yêu cầu sửa nội dung PDF đã ký

Backend giữ đúng bytes và hash bản ký. Ngày kích hoạt thật đọc từ chi tiết trên hệ thống. Không đi nhánh thu hồi dành cho bản chưa ký.

##### Luồng ngoại lệ 11.4 · Chưa xác nhận đồng ý

Owner chưa đánh dấu điều khoản thì chưa qua thao tác ký. Đọc lại bản hiện hành và xác nhận. Chưa mở điều kiện giao KTV.

##### Điểm xử lý bổ sung · Xung đột ký hoặc thu hồi PDF

Bản bị thu hồi quay về Admin phát hành; bản đã ký chuyển sang kiểm tra điều kiện công tác. [Chi tiết MF01-UC-011](#uc-011).

##### Kết quả và bàn giao

**Điểm vào và thao tác.** Admin phát hành PDF từ dữ liệu bên thuê đã duyệt, điều khoản và phương án đã chốt. Owner đọc, tải và xác nhận checkbox trên bản hiện hành.

**Dữ liệu, trạng thái và bàn giao.** Backend kiểm tài khoản, version và SHA-256. Lưu dấu ký và bảo toàn PDF đã ký. Hợp đồng đủ điều kiện chuyển phân công KTV.

**Lưu ý xử lý.** Bản chưa ký có thể thu hồi có lý do rồi phát hành lại. Bản thu hồi, hash sai hoặc quyền sai không được ký. Chưa ký chặn bước 12.

**Điểm tiếp theo.** Bước 12. Tra cứu [MF01-UC-011](#uc-011).

#### Tóm tắt bàn giao trong Use Case

1. Admin phát hành PDF sau khi duyệt thông tin bên thuê, xác minh cọc và lưu cấu hình điều khoản hợp lệ. PDF có số hợp đồng, phiên bản điều khoản, hai bên, phạm vi và kỳ thuê, các điều khoản đã lưu theo thứ tự, phụ lục thiết bị và tiến độ thanh toán, thông tin xác nhận điện tử. Bảng giá và tỷ lệ cọc lấy từ phương án đã chốt. Khoản phí CropFlex chỉ xuất hiện khi hồ sơ lịch sử thực tế đã phát sinh khoản phí này.
   - Bản mới có nhãn mô phỏng ở môi trường Development, Demo hoặc Testing khi RentalDocuments__Demonstration được bật. Cấu hình này mặc định bật trong các môi trường đó và bị vô hiệu ngoài các môi trường trên. Mã số thuế được chốt theo bản điều khoản và in trong thông tin Bên A. Xác nhận và phụ lục mới kế thừa nhãn từ hợp đồng đã phát hành.
   - Khi hủy vì quá hạn đợt hai, chỉ áp dụng giữ cọc sau đối soát, nếu bản đã ký đúng SHA-256, phiên bản gắn với tài liệu đã ghi nhận chính sách và cả hai văn bản có điều kiện rõ ràng. Chấp nhận cách diễn đạt bên thuê không hoàn tất đợt 2 hoặc Bên B không hoàn thành đúng hạn, kèm điều kiện hợp đồng bị hủy theo thỏa thuận và kết quả không hoàn cọc hoặc Bên A được giữ cọc. Câu khác, ngoại lệ hoặc xung đột chuyển rà soát tài chính. Không hoàn tự động. PDF giữ nguyên nội dung Admin lưu.
   - PostgreSQL cô lập kiểm tra PDF với 19 và 20 điều, số tiền theo tỷ lệ cọc 30% và 40%, tranh chấp phiên bản, xác nhận bằng SHA-256 và đọc lại PDF trước V3.0.
2. Chủ hồ sơ xem/tải rồi ký bằng tài khoản, checkbox, phiên bản và SHA-256.
3. Backend bảo toàn tệp đã ký.

#### MF01-UC-011-A01 · Luồng thay thế

Admin thu hồi bản chưa ký, giữ bản cũ và phát hành bản mới theo workflow.

#### MF01-UC-011-E01 · Luồng ngoại lệ

- **Bản ký cũ hoặc hash khác.** Backend chặn ký; Owner mở lại bản hiện hành.
- **Chưa ký.** Admin chưa thể phân công KTV; quay lại bước khách xác nhận.
- **Không có quyền xem PDF.** API từ chối, kể cả khi đã có đường dẫn.

#### MF01-BR-011 · Quy tắc và chuyển trạng thái

Không sửa PDF đã ký khi kích hoạt hoặc thu tiền. Ngày thuê thực tế hiển thị trên web.

| Trước | Sự kiện và tác nhân | Sau và tác động |
|---|---|---|
| Thông tin bên thuê đã duyệt | Admin/FarmOwner thực hiện luồng và thỏa kiểm tra | Bản chưa ký → ký hoặc thu hồi; bản thu hồi không ký được |

**Ví dụ** Thu hồi PDF 1, ký PDF 2, kiểm hash PDF 2 sau kích hoạt.

**Tham chiếu** `ElectronicRentalRepository.cs`, Frontend `rental-contracts/electronic/:contractId`, [API](../api/API.md), [database](../architecture/DATABASE.md), [quy tắc](BUSINESS_RULES.md), [ma trận kiểm thử](#ma-tran-truy-vet).

<a id="chuong-3"></a>

#### Xử lý và đối chiếu bổ sung · Xung đột ký hoặc thu hồi PDF

Admin chỉ thu hồi phiên bản hiện hành chưa ký và phải ghi lý do. Nếu bản cũ hoặc hash không khớp, Owner mở lại phiên bản hiện hành. Nếu chữ ký đã lưu trước yêu cầu thu hồi, PDF đã ký vẫn là căn cứ và hồ sơ chuyển sang kiểm tra điều kiện phân công.

**Căn cứ kiểm tra source.** ElectronicRentalRepository, ElectronicRentalFlow; ElectronicRentalConfiguration; API phát hành, PDF, ký; RentalPdfPreview.jsx; PaidInstallationWorkflowTests.cs, electronic-rentals.test.jsx.

## Công tác, lắp đặt và kiểm thử

<a id="uc-012"></a>

### MF01-UC-012 · Phân công KTV

**Phân loại** IMPLEMENTED\
**Tác nhân chính và phối hợp** Admin/KTV\
**Mục đích, trigger và tiền điều kiện** Hồ sơ đủ điều kiện và hợp đồng đã ký.\
**Dữ liệu đầu vào** KTV, giờ hẹn, chuẩn bị, làm việc, điểm xuất phát và tuyến.\
**Kết quả và điều kiện kết thúc** Phân công → tiếp nhận hoặc từ chối/quá hạn.

<a id="master-mf01"></a>

#### Master Phase 3 · Năm bước của nhiệm vụ có hạn tiếp nhận

IMPLEMENTED · Bảng dưới đối chiếu trạng thái với lệnh Backend. Năm bước thay cách trình bày sáu bước cũ. Số bước nghiệp vụ và các điều kiện của từng lệnh trong đặc tả vẫn giữ nguyên. Nhiệm vụ cũ không có hạn tiếp nhận tiếp tục qua màn hình cũ.

| Bước hiển thị | Nguồn và tác nhân | Điều kiện, lệnh và kết quả |
|---|---|---|
| Tiếp nhận | Admin, InstallationJobRepository.AssignAsync | Yêu cầu APPROVED, đủ điều kiện hợp đồng theo nguồn, lịch và KTV hợp lệ → PENDING_ACCEPTANCE. |
| Tiếp nhận | KTV được giao, RespondAsync | Đúng revision và trong hạn → ACCEPTED hoặc DECLINED kèm lý do. Worker hết hạn → ACCEPTANCE_EXPIRED. Admin kiểm tra phân công lại. |
| Chuẩn bị thiết bị | KTV và Admin, InstallationStockRepository | ACCEPTED → cấp phần chính theo lượt giữ đủ điều kiện hoặc chờ duyệt số lượng. Phiếu trả lại được sửa. Gửi serial → STOCK_REVIEW. Duyệt xuất mới ghi Issued và READY_TO_TRAVEL. Trả phiếu → ACCEPTED. |
| Công tác | KTV, InstallationFieldRepository.TransitionAsync | READY_TO_TRAVEL và đủ điều kiện xuất, lịch và chuyến trước → TRAVELING. Minh chứng đến nơi → AT_FARM. Đến giờ hẹn áp dụng cho chuyến bổ sung → IN_PROGRESS. |
| Công tác | KTV được giao hoặc Admin có quyền xem nhiệm vụ | 1. Chọn mốc trong checklist để xem lịch và giờ thực tế. 2. Mở xác nhận đến nông trại sau khi đã đến để tải ảnh theo mã nhiệm vụ và chuyến, kể cả trước khi lập báo cáo. 3. Chọn ảnh để phóng to, đóng để quay lại. Chưa có ảnh thì báo trống. Lỗi tải có thể mở lại, sai quyền hoặc sai chuyến không trả ảnh. Chỉ đọc. IMPLEMENTED, đối chiếu ArrivalImagesAsync và TripChecklist. TESTED trên Edge 1440/390 với API giả lập (phóng to, đóng, rỗng, lỗi), Docker trả 401 khi chưa đăng nhập. Ảnh nghiệp vụ UNVERIFIED. |
| Lắp đặt và kiểm thử | KTV, FieldWorkView, Connections, DeviceSetup, Testing | Kiểm ranh giới, vị trí và serial theo phạm vi. Xem đăng ký, GPIO, phiên bản cấu hình và ACK ở từng cụm. Kết quả đo và kiểm thử theo lần hiện hành. Chặn báo cáo khi lần thử đang chạy. Hoàn thành cần đủ xác minh, thiết bị và bằng chứng theo ReportBlockAsync. |
| Lắp đặt và kiểm thử | KTV, Reports | Lưu nháp, xử lý lỗi, thay thế và kiểm lại. Gửi báo cáo đủ hoặc chưa đủ theo điều kiện → REPORT_SUBMITTED. |
| Bàn giao và hoàn tất | Admin, Reports | Trả báo cáo → REWORK. Duyệt chưa hoàn thành → WAITING_SUPPLEMENT. Duyệt hoàn thành → AWAITING_CUSTOMER_ACCEPTANCE. |
| Bàn giao và hoàn tất | KTV, TransitionAsync và FinishStockReturnAsync | Khi đủ điều kiện quay về, start-return rồi finish-return theo chuyến và tình trạng từng serial. Có thể thực hiện trong lúc chờ duyệt hoặc nghiệm thu. Tách hoàn kho khỏi quyết định của khách hàng. |
| Bàn giao và hoàn tất | Khách hàng, Acceptance | Phản ánh → AWAITING_ACCEPTANCE_RESOLUTION. Đồng ý → AWAITING_CONTRACT_CONFIRMATION hoặc AWAITING_RENTAL_BALANCE theo nguồn. |
| Ngoại lệ | Admin, ResolveAcceptanceAsync và Supplements | Xử lý từ xa đủ điều kiện → REWORK. Trực tiếp → WAITING_SUPPLEMENT. Lịch mới cần chuyến cũ đã về, lịch hợp lệ và phạm vi được xác nhận. Cần xuất thêm → ACCEPTED, đủ thiết bị → READY_TO_TRAVEL. |
| Kích hoạt | Hợp đồng, thanh toán và dịch vụ kích hoạt theo nguồn | Xem bằng chứng xác nhận, đối soát và thời điểm kích hoạt riêng. Phạm vi bổ sung và mở rộng dùng phụ lục riêng. Chỉ dịch vụ tương ứng được kích hoạt sau khi kiểm tra đầy đủ. Trạng thái nghiệm thu không tự cấp quyền thu thập. |
| Hồ sơ cũ | InstallationJobRepository.StartAsync và luồng báo cáo cũ | ASSIGNED → IN_PROGRESS → REPORT_SUBMITTED → OWNER_CONFIRMED → APPROVED hoặc REWORK theo quyết định. Giữ lịch sử và quyền của quy trình cũ. |

Hàng chờ trong Công việc lắp đặt dành cho Admin dẫn tới quyết định theo từng yêu cầu, nhiệm vụ hoặc phiếu. Một nhiệm vụ có thể xuất hiện nhiều lần khi có nhiều việc độc lập. Truy cập liên kết vẫn phải qua quyền màn hình và kiểm tra Backend. Không thay thế hàng chờ hồ sơ trước bước phân công.

<a id="buoc-12"></a>

#### Bước 12 · Phân công KTV và lập lịch

**Bối cảnh, đối tượng và điều kiện bắt đầu.** Hợp đồng đã ký và Admin có thể giao lắp đặt.

##### Thông tin đầu vào

KTV, thời điểm hẹn, tuyến trụ sở/Farm, chuẩn bị và thời gian làm việc theo nhiệm vụ. Với hồ sơ thuê thiết bị, giờ hẹn mặc định lấy từ `requestedInstallationAt`. Backend lấy trường này từ phương án tạo khi duyệt báo cáo AE. Khi phân công lại, form giữ giờ của công việc hiện có.

##### Trình tự thao tác

1. Admin mở yêu cầu lắp từ danh sách hoặc bấm **Chuyển đến yêu cầu lắp đặt** ở phần tổng quan hợp đồng điện tử. Frontend dùng `requestId` của hợp đồng để mở đúng hồ sơ.
2. Admin kiểm tra giờ hẹn đã điền từ báo cáo AE, lập lịch công tác rồi chọn KTV có lịch phù hợp.
3. Backend kiểm lịch cùng trạng thái hợp đồng.
4. Backend ghi phân công và thông báo.
5. KTV mở việc và phản hồi.

Trang chi tiết đặt **Thông tin yêu cầu** trên cùng và hiển thị **Người thực hiện**, **Thời hạn phân công** và **Trạng thái công việc** cạnh form **Nội dung phân công**. Trên điện thoại, form hiện ngay sau phần thông tin yêu cầu. Người xem có thể mở công việc lắp đặt đã liên kết nếu có quyền. Nút **Quay lại** giữ bộ lọc và trang của danh sách.

##### Luồng thay thế 12.1 · Đổi người hoặc lịch

Admin chọn lịch hoặc người khác hợp lệ, giữ phân công cũ trong lịch sử.

##### Luồng ngoại lệ 12.1 · Hợp đồng chưa ký

Chặn giao việc, Owner quay lại bước ký.

##### Luồng ngoại lệ 12.2 · Cùng ngày hoặc chuyến trước chưa về

Admin dời lịch hoặc đổi người; không tự xếp hai chuyến.

##### Luồng ngoại lệ 12.3 · Giờ hẹn đã qua

Form vẫn hiển thị giờ gốc và thông báo cần chọn giờ mới. Admin chốt lại giờ trong tương lai trước khi tính lịch công tác và phân công. Việc mở form hoặc sửa giờ trong form chưa thay đổi báo cáo AE hay lịch đã lưu.

##### Điểm xử lý bổ sung · Chặn phân công trước khi đủ điều kiện

Chuyển yêu cầu cấp hàng sau khi giao được KTV và lịch hợp lệ. [Chi tiết MF01-UC-012](#uc-012).

##### Kết quả và bàn giao

**Điểm vào và thao tác.** Admin chọn KTV đủ năng lực, đặt giờ hẹn cần tính chuẩn bị, tuyến đi và về, thời lượng tại Farm.

**Dữ liệu, trạng thái và bàn giao.** Ghi nhiệm vụ/lịch, thông báo KTV mở việc và phản hồi. Sau khi được giao phù hợp, KTV lập yêu cầu thiết bị.

**Lưu ý xử lý.** Một chuyến onsite mỗi ngày theo giờ Việt Nam. Chuyến trước chưa về vẫn khóa qua đêm. Admin xử lý xung đột bằng lịch hoặc đổi người có lịch sử.

**Điểm tiếp theo.** Bước 13. Tra cứu [MF01-UC-012](#uc-012), [MF01-UC-014](#uc-014).

#### Tóm tắt bàn giao trong Use Case

1. Admin chọn KTV, Backend đối chiếu quyền, chuyến hiện tại và lịch; ghi nhiệm vụ, thời gian và thông báo người được giao.
2. KTV tiếp nhận đúng nhiệm vụ. Khi mở chi tiết công việc có hồ sơ khảo sát, KTV phụ trách và Admin xem được email liên hệ từ hồ sơ tư vấn. Nếu thiếu email, giao diện hiển thị “Chưa cung cấp”. Việc xem thông tin không thay đổi dữ liệu, thời hạn hoặc quyền phản hồi. **TESTED** 14/12/2026 bằng PaidInstallationWorkflowTests trên PostgreSQL tạm (Admin, KTV phụ trách và KTV ngoài phạm vi) và paid-installation.test.jsx với dữ liệu giả.

#### MF01-UC-012-A01 · Luồng thay thế

Đổi người hoặc đổi lịch qua Admin, lưu lịch sử; nhiệm vụ cần tiếp nhận có deadline không quá 5 giờ hoặc mốc bắt đầu chuẩn bị.

#### MF01-UC-012-E01 · Luồng ngoại lệ

- **Người thực hiện ngoài phạm vi nhiệm vụ.** Từ chối thao tác.
- **Trùng lịch.** Đổi lịch hoặc chọn KTV khác trước khi giao.
- **Chuyến trước chưa về.** KTV hoàn tất chuyến hiện hành trước khi mở chuyến cần điều kiện này.

#### MF01-BR-012 · Quy tắc và chuyển trạng thái

Lịch và tiếp nhận không thay thế yêu cầu cấp kho; chưa ký ngăn phân công.

| Trước | Sự kiện và tác nhân | Sau và tác động |
|---|---|---|
| Hồ sơ đủ điều kiện và hợp đồng đã ký | Admin/KTV thực hiện luồng và thỏa kiểm tra | Phân công → tiếp nhận hoặc từ chối/quá hạn |

**Ví dụ** Admin dời KTV cho Farm A nếu chuyến trước chưa về.

**Tham chiếu** `InstallationJobRepository.cs`, Frontend `installation-jobs`, [API](../api/API.md), [database](../architecture/DATABASE.md), [quy tắc](BUSINESS_RULES.md), [ma trận kiểm thử](#ma-tran-truy-vet).

#### Xử lý và đối chiếu bổ sung · Chặn phân công trước khi đủ điều kiện

Nếu hợp đồng điện tử chưa ký, Admin quay về hồ sơ hợp đồng. Nếu lịch KTV xung đột, đổi ngày hoặc chọn KTV khác trước khi giao. Việc giao KTV chưa cấp quyền nhận serial; chuyển sang duyệt kho.

**Căn cứ kiểm tra source.** InstallationJobRepository, ElectronicRentalFlow; InstallationJobConfiguration; InstallationJobsController; InstallationJobsPage.jsx; PaidInstallationWorkflowTests.cs, installation-jobs.test.jsx.

**TESTED** bằng `paid-installation.test.jsx` và Edge 1440/768/390 px với API giả lập. Đã đối chiếu giờ từ báo cáo theo múi giờ Việt Nam, chặn giờ đã qua và xác minh API tính lịch nhận giờ hợp lệ ở dạng UTC.

**TESTED** bố cục chi tiết bằng `installation-requests.test.jsx` và Edge 1440/768/390 px với API giả lập. Đã kiểm tra lịch hợp lệ, lỗi tính lịch và thử lại, cập nhật người thực hiện và lịch sử sau phân công, hồ sơ chờ ký, từ chối truy cập, tải hồ sơ và quay lại danh sách với bộ lọc cũ.

<a id="uc-013"></a>

### MF01-UC-013 · Hai lần phê duyệt cấp thiết bị

**Phân loại** IMPLEMENTED\
**Tác nhân chính và phối hợp** KTV/Admin\
**Mục đích, trigger và tiền điều kiện** KTV đã được giao, có phương án và hold.\
**Dữ liệu đầu vào** SKU, lượng chính, lượng spare/lý do, sau đó serial.\
**Kết quả và điều kiện kết thúc** Xác nhận phạm vi chính hoặc duyệt ngoại lệ → chọn serial → duyệt bàn giao.

<a id="buoc-13"></a>

#### Bước 13 · Yêu cầu cấp chính và spare

**Bối cảnh, đối tượng và điều kiện bắt đầu.** KTV có nhiệm vụ được giao và quyền lập yêu cầu kho.

##### Thông tin đầu vào

SKU và lượng chính lấy từ phương án; lượng spare do KTV đề nghị, lý do bắt buộc khi xin spare.

##### Trình tự thao tác

1. KTV mở khối cấp thiết bị.
2. KTV kiểm lượng chính từ phương án.
3. KTV xem tổng hợp, nếu cần dự phòng thì nhập lượng và lý do từng SKU. Phần chính không sửa tại đây.
4. Với dự phòng, Admin xét phần tăng khi đủ tồn, giữ nguyên lượng chính theo phương án. Không duyệt một phần hoặc thay SKU tại bước này. Nếu cần đổi SKU hay tăng lượng chính, phải xử lý lại phạm vi với Admin trước khi cấp.

##### Luồng thay thế 13.1 · Không cần spare

**Thay quy tắc duyệt lại lượng chính cho lần cấp đầu đủ điều kiện.** KTV chọn Nhận thiết bị theo phương án. Hệ thống kiểm lại nhiệm vụ đã tiếp nhận, yêu cầu đã duyệt, lịch lần đầu, toàn bộ lượng giữ Confirmed khớp từng SKU, tồn vật lý, phân công và revision. Không có phiếu trước, không kèm dự phòng. Hệ thống ghi QuantityApproved với nguồn CONFIRMED_HOLD, ID lượt giữ, dòng phạm vi, KTV và giờ xử lý. Không giả người duyệt, không giữ thêm, không cấp serial, không cho xuất phát. Tiếp bước 14.

Khi điều kiện thay đổi, Backend từ chối và KTV tải lại, báo Admin đối chiếu. Không chuyển đổi phiếu đang xử lý. Client cũ, chuyến bổ sung, chuyển đổi cây trồng, mở rộng Zone và thay thế tiếp tục quy tắc riêng. Phiếu QuantityReturned chỉnh và gửi lại Admin, phiếu QuantityPending chờ quyết định. Giữ nguyên lịch sử, phiên bản và các phiếu QuantityApproved, Draft, Pending, Returned, Approved.

##### Luồng ngoại lệ 13.1 · Thiếu lý do spare

KTV bổ sung căn cứ trước khi gửi, chưa giữ phần tăng.

##### Luồng ngoại lệ 13.2 · Thiếu lượng khả dụng

Admin không duyệt một phần, KTV chỉnh theo kết quả xử lý thiếu kho.

##### Kết quả và bàn giao

**Điểm vào và thao tác.** KTV mở nhiệm vụ, lấy lượng chính từ phương án và nhập nhu cầu spare theo SKU kèm lý do.

**Dữ liệu, trạng thái và bàn giao.** Ghi nhận cấp chính từ lượt giữ hoặc tạo yêu cầu ngoại lệ chờ Admin duyệt. Lượt giữ của phương án dùng lại, chỉ giữ thêm phần phát sinh đủ điều kiện.

**Lưu ý xử lý.** Thiếu lý do hoặc tồn thiếu: sửa yêu cầu và gửi lại; chưa chọn serial thay cho phê duyệt số lượng.

**Điểm tiếp theo.** Bước 14. Tra cứu [MF01-UC-013](#uc-013).


<a id="buoc-14"></a>

#### Bước 14 · Duyệt số lượng, chọn serial, bàn giao

**B03 · Cấp phát tự động.** Nhánh này thay quy tắc giờ nhận và chọn serial bên dưới khi `automaticAllocation=true`.

1. Admin duyệt yêu cầu. Hệ thống khóa serial, KTV xem danh sách và giờ nhận dự kiến.
2. KTV được phân công có thể đối chiếu và xác nhận đủ thiết bị trước hoặc sau giờ dự kiến, kể cả sau giờ về dự kiến. Nếu thiếu hoặc hỏng, KTV báo kho để Admin đối soát trước khi nhận.
3. Backend kiểm tra phân công, lịch chuyến đã giao, chuyến chưa về, phiên bản phiếu, giữ kho và serial. Khi hợp lệ, hệ thống ghi giờ máy chủ, người nhận, xuất kho một lần và chuyển sang `READY_TO_TRAVEL`. Gửi lại cùng xác nhận giữ nguyên giờ nhận đầu tiên.

**B03 · Báo thiếu hoặc hỏng tại kho (TESTED).**

1. Khi phiếu ở trạng thái Allocated, KTV được phân công mở trang Báo thiếu hoặc hỏng tại kho từ công việc. KTV đánh dấu một hoặc nhiều mã chính hoặc dự phòng, chọn Thiếu hoặc Hỏng và nhập mô tả cho từng mã.
2. Gửi một lần cho cả phiếu. Nếu mã trùng, không thuộc phiếu, lý do không hợp lệ hoặc phiên bản đã đổi, hệ thống từ chối cả lần gửi. Trang giữ nội dung khi gửi lỗi. Khi thành công, hệ thống ghi lịch sử từng mã, chặn nhận, báo Admin một lần và đưa KTV về công việc.
3. Admin mở thông báo đối soát và kiểm tra các mã. Khi đủ thiết bị, hệ thống cách ly từng mã cũ và thay bằng các mã khác cùng SKU, giữ phạm vi chính và dự phòng. KTV được thông báo để đối chiếu lại. Nếu thiếu mã thay, phiếu vẫn ở PickupBlocked và không thay một phần.

Kiểm tra trang trên Edge 1440 và 390 px bằng API mô phỏng. Kiểm tra hai mã cùng SKU, thiếu hàng và chặn gửi trùng bằng API trên PostgreSQL tạm.

Kiểm tra bằng `B03_allocate_once_and_issue_only_at_pickup` và `allocation.test.jsx`. Các bước chọn serial thủ công dưới đây chỉ áp dụng cho luồng cũ.

**Bối cảnh, đối tượng và điều kiện bắt đầu.** Với thuê lần đầu, nhiệm vụ đã được KTV tiếp nhận, đã có quyết định cấp lượng hợp lệ từ hệ thống hoặc Admin cho lượt giữ kho hiện tại và KTV không có chuyến lắp đặt chưa về. KTV được chọn serial và nhận thiết bị trước mốc chuẩn bị theo lịch. Luồng cấp bổ sung vẫn kiểm mốc nhận theo chuyến tương ứng.

##### Thông tin đầu vào

Yêu cầu lượng đã duyệt, serial vật lý từng SKU và thao tác xác nhận của Admin.

##### Trình tự thao tác

1. KTV đối chiếu lượng đã duyệt.
2. KTV xem số còn thiếu theo SKU và chọn serial chính và spare từ kho. Có thể quét từng mã kèm Enter, đợi xác nhận rồi quét tiếp. Mã sai hoặc trùng không được thêm. Có thể bỏ mã và chọn lại. Xem phân bổ theo Zone hoặc Farm trước khi gửi. Lưu nháp không khóa thiết bị.
3. Backend kiểm SKU, tình trạng và nhiệm vụ của từng serial. Khi gửi, khóa serial chưa có người giữ trong cả MF01 và MF03. Phiếu đang chờ duyệt chưa phải bàn giao.
4. Admin đối chiếu nhiệm vụ, KTV, Farm, phiên bản và thiết bị thực tế, xác nhận bàn giao. Khi phiên bản nhiệm vụ hoặc phân công đã thay đổi, tải lại trước khi xét duyệt. Nếu KTV mất quyền hoặc chuyến cũ chưa kết thúc ở luồng nhận lần đầu, chưa xuất kho.
5. Ghi bàn giao, lịch sử và trạng thái kho cùng giao dịch. Admin có thể chuyển nguồn ở Yêu cầu xuất kho để xem phiếu vật tư theo công việc dịch vụ, thuê bổ sung, chuyến thu hồi hoặc lịch sử. Quyết định vẫn thực hiện theo quyền và quy tắc từng hồ sơ.

##### Luồng thay thế 14.1 · Admin từ chối bàn giao

KTV chỉnh danh sách đúng lý do rồi gửi lại.

##### Luồng ngoại lệ 14.1 · Serial thuộc SKU khác hoặc đã cấp

Backend chặn xuất serial đó; chọn serial đúng scope và khả dụng.

##### Luồng ngoại lệ 14.2 · Cấp bổ sung chưa đến mốc chuẩn bị

Chưa bàn giao bổ sung; KTV chờ mốc hoặc Admin kiểm lại lịch. Điều kiện thời gian này không áp dụng cho nhận thiết bị thuê lần đầu.

##### Luồng ngoại lệ 14.3 · Serial đã có trong cùng đề nghị

Sửa danh sách serial trước khi xác nhận. Một mã vật lý không được tính hai lần vào lượng xuất. Không tạo thêm bản ghi bàn giao cho lần không hợp lệ.

##### Luồng ngoại lệ 14.4 · Chuyến trước chưa xác nhận về

Backend chặn nhận thiết bị khi KTV còn chuyến lắp đặt chưa về. KTV kết thúc chuyến thực tế trước; cấp bổ sung còn phải thỏa thời gian nhận của chuyến mới.

##### Điểm xử lý bổ sung · Kiểm tra số lượng và serial ở hai cổng

KTV chỉ tiếp tục nhận thiết bị từ danh sách serial đã được duyệt xuất. [Chi tiết MF01-UC-013](#uc-013).

##### Kết quả và bàn giao

**Điểm vào và thao tác.** Admin duyệt toàn bộ lượng. Khi đủ điều kiện nhận thiết bị, KTV chọn serial theo SKU; Admin xác nhận xuất kho lần hai.

**Dữ liệu, trạng thái và bàn giao.** Backend kiểm serial, lượng, trạng thái kho và lịch. Lưu bàn giao và lịch sử serial. KTV nhận đồ trước khi khởi hành.

**Lưu ý xử lý.** Sai SKU, serial trùng, cấp bổ sung quá sớm hoặc chuyến trước chưa đóng: chặn xuất. Admin có thể từ chối kèm lý do, KTV chỉnh và trình lại.

**Điểm tiếp theo.** Bước 15. Tra cứu [MF01-UC-013](#uc-013).

#### Tóm tắt bàn giao trong Use Case

1. KTV gửi yêu cầu số lượng; Admin duyệt toàn bộ hoặc từ chối có lý do, tái sử dụng hold và chỉ giữ phần tăng.
2. Khi đủ điều kiện nhận thiết bị, KTV chọn serial và Admin xác nhận xuất kho; Backend kiểm trạng thái, số lượng và ghi lịch sử. Thuê lần đầu không phải chờ mốc chuẩn bị.

#### MF01-UC-013-A01 · Luồng thay thế

Cần spare thì xin thêm có lý do trước khi nhận; nếu từ chối sửa toàn bộ yêu cầu và gửi lại.

#### MF01-UC-013-E01 · Luồng ngoại lệ

- **Thiếu lượng.** Quay về xét yêu cầu cấp trước khi duyệt xuất.
- **Serial sai SKU.** Chọn đúng SKU dự kiến.
- **Serial trùng hoặc thuộc nhiệm vụ khác.** Tải lại danh sách và chọn serial còn khả dụng.
- **Cấp bổ sung chưa tới thời điểm xuất.** Chờ mốc được phép.
- **Chuyến trước chưa về.** Xác nhận về rồi kiểm lại điều kiện nhận thiết bị.

#### MF01-BR-013 · Quy tắc và chuyển trạng thái

Giữ lượng và xuất serial là hai sự kiện; không trừ lần nữa tại kích hoạt.

| Trước | Sự kiện và tác nhân | Sau và tác động |
|---|---|---|
| KTV đã được giao, có phương án và hold | KTV/Admin thực hiện luồng và thỏa kiểm tra | Yêu cầu lượng duyệt → chọn serial → duyệt xuất |

**Ví dụ** Kho 20, cọc giữ 5, yêu cầu thêm 2 spare chỉ giữ tăng 2; xuất đúng 7 serial.

**Tham chiếu** `InstallationFieldRepository.cs`, Frontend `inventory/stock-requests`, [API](../api/API.md), [database](../architecture/DATABASE.md), [quy tắc](BUSINESS_RULES.md), [ma trận kiểm thử](#ma-tran-truy-vet).

#### Xử lý và đối chiếu bổ sung · Kiểm tra số lượng và serial ở hai cổng

Kiểm tra căn cứ cấp chính và duyệt dự phòng nếu có trước. Khi chọn serial phải đối chiếu đúng SKU và nhiệm vụ. Nếu serial không còn đủ điều kiện, tải lại và chọn serial khả dụng thay thế. Nếu thiếu số lượng thì quay về xử lý yêu cầu cấp trước khi xuất; giữ tách thiết bị chính và spare.

**Căn cứ kiểm tra source.** InstallationStockRepository; InstallationStockReportConfiguration; InstallationStockController; InstallationDeviceAllocation.jsx; PaidInstallationWorkflowTests.cs, installation-device-allocation.test.jsx.

<a id="uc-014"></a>

### MF01-UC-014 · Lập lịch và công tác

**Phân loại** PARTIALLY_IMPLEMENTED\
**Tác nhân chính và phối hợp** AE/KTV/Admin\
**Mục đích, trigger và tiền điều kiện** Có chuyến thực địa và giờ hẹn.\
**Dữ liệu đầu vào** Trụ sở, Farm, OSRM đi/về, chuẩn bị và thời lượng làm việc.\
**Kết quả và điều kiện kết thúc** Mốc thực tế theo lịch sử; không mở khóa lúc 0 giờ.

<a id="buoc-15"></a>

#### Bước 15 · Đi đến Farm và lắp đặt

Trong lúc lắp đặt hoặc sửa lại, Admin có thể xem tiến độ xác nhận ranh giới đã lưu của chuyến mới nhất. Trường `boundaryProgress` trong API thực địa chỉ gồm `complete` và `confirmedZoneIds`. Việc xác nhận đủ ranh giới không thay thế duyệt báo cáo. Tọa độ và nội dung nháp của KTV vẫn được giữ riêng. Khi không có tiến độ nháp, giao diện dùng ranh giới trong báo cáo đã gửi.

**Bối cảnh, đối tượng và điều kiện bắt đầu.** Có lịch, người phụ trách và serial hợp lệ.

##### Thông tin đầu vào

Lịch và tuyến lấy từ chuyến, mốc thực tế do KTV ghi nhận.

##### Trình tự thao tác

1. KTV mở chuyến được giao.
2. KTV ghi khởi hành.
3. KTV ghi đã đến Farm.
4. KTV bắt đầu thao tác tại Farm.
5. KTV lắp đúng nhóm thiết bị rồi chuyển xác minh.

##### Luồng thay thế 15.1 · Di chuyển trễ

Giữ mốc dự kiến, ghi mốc thực tế và để Admin điều phối.

##### Luồng ngoại lệ 15.1 · Chuyến kéo dài qua đêm

Giữ khóa người đến mốc về, báo xung đột nhiệm vụ kế tiếp thay vì tự hủy.

##### Điểm xử lý bổ sung · Xung đột lịch và chuyến bổ sung

Qua ngày phải đối chiếu trạng thái chuyến hiện tại. Lịch bổ sung chỉ mở khi chuyến cũ đã về và các điều kiện cấp hàng thỏa mãn. [Chi tiết MF01-UC-014](#uc-014).

##### Kết quả và bàn giao

**Điểm vào và thao tác.** KTV dùng lịch đã chốt, ghi khởi hành, đến Farm và bắt đầu việc theo nhiệm vụ có serial hợp lệ.

**Dữ liệu, trạng thái và bàn giao.** Ghi mốc thực tế và tiến độ. KTV lắp đúng nhóm Farm/Zone, giữ nhận diện thiết bị để xác minh ở bước 16.

**Lưu ý xử lý.** Muộn hoặc xung đột hôm sau cần ghi thực tế và điều phối. Không tự nhả người lúc 0 giờ hoặc tự cộng phí.

**Điểm tiếp theo.** Bước 16. Tra cứu [MF01-UC-014](#uc-014), [MF01-UC-015](#uc-015).


#### Tóm tắt bàn giao trong Use Case

1. Tính bắt đầu chuẩn bị = hẹn − tuyến đi − chuẩn bị.
2. Dự kiến về = hẹn + thời lượng làm + tuyến về.
3. Ghi khởi hành, đến, bắt đầu/kết thúc việc, bắt đầu về và về trụ sở theo quy trình vai trò.

#### MF01-UC-014-A01 · Luồng thay thế

Có thể xếp chuyến khác ngày; AE đề xuất đổi lịch với khách, Admin có thể đổi người khi cần.

#### MF01-UC-014-E01 · Luồng ngoại lệ

- **Chuyến qua ngày.** Giữ trạng thái chuyến và khóa lịch có liên quan. Khi ảnh hưởng lịch sau, Admin xem và điều phối. Chưa tự hủy, đổi người hoặc cộng phí.

#### MF01-BR-014 · Quy tắc và chuyển trạng thái

Mỗi người một chuyến onsite/ngày theo giờ Việt Nam; online không tính. Không mặc định số giờ chuẩn bị. Báo cáo và về trụ sở là hai mốc.

| Trước | Sự kiện và tác nhân | Sau và tác động |
|---|---|---|
| Có chuyến thực địa và giờ hẹn | AE/KTV/Admin thực hiện luồng và thỏa kiểm tra | Mốc thực tế theo lịch sử; không mở khóa lúc 0 giờ |

**Ví dụ** Hẹn 09:00, đi 90 phút, chuẩn bị 45 phút: bắt đầu 06:45.

**Tham chiếu** `InstallationJobRepository.cs`, Frontend `site-visit-calendar; installation-jobs`, [API](../api/API.md), [database](../architecture/DATABASE.md), [quy tắc](BUSINESS_RULES.md), [ma trận kiểm thử](#ma-tran-truy-vet).

#### Xử lý và đối chiếu bổ sung · Xung đột lịch và chuyến bổ sung

Khi chuyến trước chưa xác nhận về, chưa thể mở chuyến bổ sung. Sau khi đã về và có báo cáo chưa hoàn thành hợp lệ, kiểm tra giờ khởi hành tương lai, lịch onsite và lượng giữ bổ sung. Nếu xung đột, thay ngày/KTV theo thao tác được phép trước khi cấp hàng.

Với báo cáo có bảng thiếu theo dòng, Zone và SKU, Admin chỉ chốt đúng giờ quay lại đã duyệt. Khi giờ đó hết khả thi, Admin trả hồ sơ kèm lý do để KTV thống nhất lại với khách và nộp bản mới. Với báo cáo không có bảng thiếu, hệ thống kiểm lượng đã giữ theo các lỗi chưa thay thiết bị. Mốc về HQ lấy từ chuyến của cùng nhiệm vụ. Admin hoặc KTV phụ trách có thể xem gợi ý trước khi chốt qua API của MF03-25. [Nguồn dữ liệu, quyền và ngoại lệ](MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-24)

**MF03-25 · Đọc gợi ý giờ quay lại.** Tác nhân là Admin hoặc KTV được giao và đã đăng nhập; job phải thuộc phạm vi người đọc. GET `/api/installation-jobs/{jobId}/field-work/return-visit-suggestion` không có body/query. Backend chọn chuyến có số cao nhất và báo cáo revision mới nhất của đúng chuyến; chỉ xem xét job `WAITING_SUPPLEMENT`, báo cáo chưa hoàn thành đã duyệt có snapshot, chuyến đã có `ReturnedAt` thực tế và giờ đề xuất còn ở tương lai. Backend đọc số dư/kho đang giữ, kiểm cả hai chiều tuyến theo kế hoạch chuyến trước và kiểm lịch KTV từ giờ chuẩn bị đến lúc về dự kiến. Kết quả trong `data` có `status`, `proposedReturnVisitAt`, `reason`: `suggested` trả đúng giờ đã duyệt; `needsScheduling` để giờ null và nêu lý do. Không có trường nhập để validate ngoài `jobId` trên route.

1. Xác thực vai trò và quyền trên job trước khi trả dữ liệu; người ngoài phạm vi bị từ chối.
2. Đọc chuyến và báo cáo hiện hành, xác nhận trạng thái, snapshot, mốc về HQ và giờ đã duyệt.
3. Đối chiếu lượng thiếu với kho hiện tại; tính thử kế hoạch với tuyến đi/về và kiểm lịch thực địa của KTV.
4. Trả giờ đã duyệt khi mọi điều kiện còn đạt, nếu không trả `needsScheduling` cùng lý do để Admin/KTV xử lý hoặc thống nhất lại. Khi chốt chuyến, luồng ghi hiện hành kiểm tra lại toàn bộ điều kiện.

| Ngoại lệ | Thông báo/kết quả và người xử lý | Tác động dữ liệu và bước tiếp nối |
|---|---|---|
| Sai phạm vi job | Từ chối quyền; Admin kiểm tra phân công và KTV mở đúng job | Không ghi dữ liệu; đọc lại sau khi quyền hợp lệ |
| Chưa có chuyến/báo cáo hiện hành được duyệt, snapshot thiếu, chưa về HQ hoặc giờ đã qua | `needsScheduling` kèm lý do; KTV xác nhận mốc về hoặc Admin trả báo cáo để thống nhất lại | Không ghi dữ liệu; cập nhật đúng luồng hiện có rồi GET lại |
| Thiếu hàng, thiếu cơ sở/tuyến, tuyến không tính được hoặc KTV bận | `needsScheduling` kèm lý do; Admin kiểm kho/lịch/tuyến và KTV thống nhất giờ mới nếu cần | Không giữ kho/người; chốt chuyến chỉ sau khi điều kiện hiện hành đạt |
| Điều kiện đổi sau khi xem gợi ý | Lệnh ghi từ chối theo guard/revision hiện hành; Admin xử lý xung đột | GET không thay đổi; đọc lại và chốt bằng thao tác được phép |

GET chỉ đọc nên số chuyến, revision, notification, hold và trạng thái giữ thiết bị không đổi. Số dư kho hoặc lịch có thể đổi đồng thời; gợi ý không phải xác nhận giữ chỗ.

**MF03-26 · Xem và dùng giờ gợi ý.** Sau khi chuyến hiện hành đã về trụ sở và nhiệm vụ chờ bổ sung, Admin hoặc KTV phụ trách có thể mở gợi ý trong tab Báo cáo. KTV xem kết quả. Admin có thể đưa giờ vào bản nháp nếu trường giờ cho phép chỉnh, sau đó tính tuyến, kiểm lịch và xác nhận. Khi có bảng thiếu đã duyệt, giờ hẹn bị khóa theo báo cáo của chuyến hiện hành. Nếu cần sắp lại, màn hình hiện lý do và giữ giờ đang soạn. Lỗi tải có nút thử lại. Edge với API giả lập đã kiểm màn hình cả hai vai trò. MF03-27 đã kiểm chốt chuyến từ Edge trên Backend của harness PostgreSQL tạm. [Các bước, ngoại lệ và bằng chứng](MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-26)

**MF03-27 · Chốt chuyến bổ sung.** Khi Admin xác nhận giờ đã duyệt, Backend khóa các SKU còn thiếu và tính lại lượng khả dụng trong giao dịch lập chuyến. Thiếu hàng hoặc KTV bận trả 409, giữ nguyên nhiệm vụ để Admin xử lý. Khi đổi giờ, KTV nộp bản mới rồi Admin duyệt và chốt theo bản đó. Chuyến mới lưu mã báo cáo nguồn và các mốc kế hoạch. Ca B09 trên PostgreSQL tạm xác minh gửi lặp vẫn chỉ có một chuyến mới và một thông báo cho mỗi kênh Web/email. Edge xác nhận chuyến 2 của nhiệm vụ 1 được tạo theo báo cáo 2, đúng giờ mới đã duyệt. [Các bước và ngoại lệ](MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-27)

**B9.11 · Lịch thực địa và điều phối.** Backend kiểm một chuyến mỗi ngày theo `Asia/Ho_Chi_Minh` cùng với khoảng giờ bận. Khóa lịch theo nhân viên trong transaction phân công, nhận việc hoặc xuất phát để hai yêu cầu cùng lúc không vượt giới hạn. Áp dụng cho khảo sát onsite, lắp đặt, các chuyến B9.5/B9.6/B9.9, bổ sung Zone, thu hồi và công tác dùng chung lịch. Tư vấn online được loại khỏi truy vấn onsite. Admin thấy lý do KTV bận và giữ thông tin đã nhập để đổi ngày hoặc người. Lịch đã hoàn thành giữ lịch sử. Với lịch khảo sát tại vườn đã duyệt, đã chốt và đã thanh toán nếu có phí, AE được xuất phát trước `workStartAt` khi đủ dữ liệu lịch trình. Backend ghi giờ xuất phát thực tế và chuyển sang `TRAVELING`. Quy định chặn trước `workStartAt` đã được thay thế. Kiểm thử tích hợp đã cập nhật, chưa chạy.

Trong trạng thái **Đã đến, chờ khảo sát**, AE được phân công có thể thêm hoặc thay ảnh đến trang trại rồi bấm **Lưu ảnh**. Backend xác thực bộ ảnh từ 1 đến 5 ảnh PNG/JPEG, tối đa 2 MiB mỗi ảnh, trên phiên bản lịch hiện hành. Thao tác lưu ảnh giữ nguyên thời điểm đến và tình trạng khảo sát. Sau khi bắt đầu khảo sát, Backend từ chối thay đổi ảnh đến nơi. Kiểm thử tích hợp đã được cập nhật.

Khi lịch bảo trì tự động tạo nhiều chuyến cho cùng KTV, sau khi đặt một chuyến, worker bắt đầu tìm lịch cho thiết bị kế tiếp từ ngày Việt Nam tiếp theo.

Khi bắt đầu lắp đặt hoặc sửa chữa theo luồng cũ, Backend kiểm ngày xuất phát thực tế và dùng thời lượng đã đặt để tính khoảng cần rảnh kể từ lúc bắt đầu.

**Chuyến KTV qua đêm.** Worker duyệt các lịch đã đặt từ khi sang ngày Việt Nam mới. Mỗi nhiệm vụ bị ảnh hưởng từ ngày hiện tại trở đi có thông báo riêng cho Admin, kèm KTV, chuyến chưa về và liên kết nhiệm vụ. Lượt chạy lại kiểm thông báo đã ghi, kể cả sau khi đọc. Khi không có lịch bị ảnh hưởng thì không có cảnh báo xung đột. Admin quyết định đổi lịch hoặc người theo quyền hiện hành. Mốc về HQ do KTV xác nhận thực tế.

**Căn cứ kiểm tra source.** InstallationFieldRepository.Supplements và TechnicianCalendar; InstallationJobConfiguration; InstallationFieldController; InstallationFieldWork.jsx; PaidInstallationWorkflowTests.cs, installation-jobs.test.jsx.

<a id="uc-015"></a>

### MF01-UC-015 · Lắp đặt và xác minh tọa độ

**Phân loại** IMPLEMENTED\
**Tác nhân chính và phối hợp** KTV/Admin\
**Mục đích, trigger và tiền điều kiện** Đã cấp serial cho nhiệm vụ.\
**Dữ liệu đầu vào** Serial, SKU, phạm vi, tọa độ gốc, điểm xác nhận và lý do.\
**Kết quả và điều kiện kết thúc** Điểm dự kiến → điểm xác nhận → cần xác nhận lại nếu thay thế.

**Xem lại công tác và khôi phục nháp**

1. Khi mở chi tiết, hệ thống kiểm tra quyền xem công việc rồi hiển thị kế hoạch và các mốc thời gian theo thứ tự chuyến.
2. KTV có quyền thao tác nhận bản nháp của chuyến cuối. Nếu chuyến cuối chưa có nháp, hệ thống không lấy nháp chuyến trước thay thế. Người chỉ có quyền xem không nhận nội dung nháp.
3. Khi cần xem ảnh đến nơi, người dùng mở ảnh của đúng chuyến. Hệ thống kiểm tra lại quyền và phạm vi công việc. Nếu mất quyền, dừng xem và liên hệ người điều phối. Việc tải chi tiết không thay đổi hồ sơ, trạng thái hay lịch sử các chuyến.

#### MF01-UC-015 · Đối chiếu ranh giới theo phạm vi (v2)

1. KTV được giao mở công việc đang lắp đặt hoặc chỉnh sửa. Dùng ranh giới AE theo đúng Farm và mã Zone trong hồ sơ. Với nhiệm vụ mở rộng, Farm chính thức chỉ để tham chiếu.
2. KTV xác nhận các điểm theo thứ tự thực tế. Backend kiểm tra phương thức đo, danh sách điểm, polygon và quan hệ Farm/Zone khi lưu nháp báo cáo. Điểm MANUAL giữ nguyên nguồn. Hình chiếu chỉ dùng để đối chiếu.
3. Khi hình học đã xác nhận có đủ hai polygon, Backend tính khoảng cách từng đỉnh đến cạnh, hai chiều dọc đường biên và độ phủ diện tích. Mỗi phạm vi có kết quả, thời điểm, phiên bản và mã hình học riêng. Sửa hình học làm mất hiệu lực kết quả cũ. Mở lại phạm vi chưa hoàn tất không dùng bộ chỉ số hoàn tất.
4. KTV đọc lại bản nháp và tiếp tục bố trí thiết bị. Khi gửi, kết quả đi cùng ảnh chụp báo cáo. Admin duyệt theo điều kiện hiện hành trước khi đồng bộ hình học thực tế đủ điều kiện. Không ghi đè báo cáo AE hoặc sửa lịch sử đã duyệt.

**Ngoại lệ.** Sai quyền hoặc phiên bản thì từ chối, KTV có quyền tải lại bản hiện hành. Hình học sai, Zone ngoài Farm hoặc chồng lấn thì sửa điểm rồi lưu lại. Thiếu polygon trả INSUFFICIENT_DATA với metrics null khi có đối tượng ranh giới cần đối chiếu. Hồ sơ cũ có thể thiếu comparison. Sai lệch ảnh hưởng phạm vi thuê vẫn cần xử lý theo quy trình hiện hành.

**Quy tắc v2 · IMPLEMENTED.** Thay thế yêu cầu trùng hình học tuyệt đối khi có kết quả v2. Sau PUT reports/draft, GET field-work trả comparison.tolerance cho từng Farm và Zone, áp dụng cả GPS và nhập tay. WITHIN khi Hausdorff hai chiều ≤ 3 m và chênh lệch diện tích tuyệt đối ≤ 5% diện tích AE. LARGE khi trên 5 m. Các sai lệch còn lại là REVIEW. WITHIN cho VERIFIED trừ khi KTV đánh dấu thay đổi phạm vi thuê. REVIEW và LARGE cho DIFFERENT, cho phép lưu nháp nhưng phải đo lại đạt ngưỡng hoặc lưu giải trình riêng trước khi gửi báo cáo. Thay đổi phạm vi thuê luôn theo quy trình cũ. Thiếu dữ liệu hoặc bản cũ trả tolerance null, giữ cách xác minh cũ. Không sửa hình học hay lịch sử đã duyệt.

**Bằng chứng.** V2 TESTED với BoundaryComparisonTests, B09_scopes_field, B133_saves_verification và installation-boundaries.test.jsx. BoundaryComparisonTests, InstallationGeometryTests, SurveyVerificationTests và PaidInstallationWorkflowTests (B09, B11, B133) kiểm tra bằng dữ liệu kiểm thử, PostgreSQL tạm và TestMailbox. GPS ngoài thực địa UNVERIFIED. Giai đoạn 3 PENDING cho FE, gồm lưu khi bấm Hoàn tất, đọc lại kết quả, hiển thị cạnh và kiểm chứng phép chiếu giữa hai phía. FE hiển thị mức sai lệch sau khi lưu.

<a id="buoc-16"></a>

#### Bước 16 · Xác nhận vị trí và kết nối

**IMPLEMENTED · TESTED** Thay thế bước ghép điểm thiết bị AE. AE chọn SKU và số lượng theo Zone. Thực địa chỉ đo ranh giới và xác minh khảo sát. Trong bước Lắp đặt, KTV tự ghi vị trí theo serial. Kiểm thử B913ProposalPlacementTests, InstallationCompletionScopeTests và OnlineConsultationReportTests. GPS thực địa UNVERIFIED.

**Bổ sung Frontend 08/12/2026 — UNVERIFIED (chỉ rà source).** KTV còn quyền trên job/serial nhập vị trí, GPS gốc, lý do điều chỉnh, ghi chú và cấu hình. Khi dùng Back rồi Forward trong cùng tab, bản nháp theo tài khoản + job + serial khôi phục ngoài component route cùng revision ban đầu. Chỉ lưu API thành công mới xóa nháp; nút Hủy chủ động bỏ nháp, đăng xuất/đổi tài khoản xóa toàn bộ nháp. Tải lại toàn bộ trang làm mất nháp bộ nhớ. Nháp không ghi dữ liệu nghiệp vụ hay lịch sử trước khi lưu. Nếu API báo 409, giữ nháp và lỗi để đối chiếu; KTV có thể Hủy rồi mở lại để lấy trạng thái/revision mới. Quyền, ranh giới, serial và revision vẫn được kiểm. Ba ca 390/768/1440 giữ kiểm tra Back/Forward và thêm bỏ nháp, chưa thực thi sau sửa.

**Bối cảnh, đối tượng và điều kiện bắt đầu.** Thiết bị đã đặt vào phạm vi cần xác minh.

##### Thông tin đầu vào

Serial, tọa độ GPS, điểm thực tế, lý do khác, DriverCode và pin/channel theo board.

##### Trình tự thao tác

1. KTV mở bản đồ và so serial.
2. KTV chọn vị trí trong phạm vi. Khi chỉnh GPS, chỉ yêu cầu lý do với thiết bị ngoài nhóm cảm biến và Sensor Gateway của Zone.
3. KTV chọn liên kết UAV/UG/SG.
4. KTV xem chức năng đo theo SKU và chọn pin tương thích.
5. Backend lưu phiên bản và tiếp nhận ACK.

##### Luồng thay thế 16.1 · Ghi nhận vị trí tại chỗ

KTV xác nhận tại chỗ, vẫn lưu mốc xác minh riêng.

##### Luồng ngoại lệ 16.1 · A0 đã dùng

Chặn cấu hình xung đột; dùng thiết bị/board và chân thực sự hợp lệ.

##### Luồng ngoại lệ 16.2 · Chưa ACK

Giữ trạng thái đã lưu trên Backend, chờ báo nhận phiên bản trước bước cần ACK.

##### Luồng ngoại lệ 16.3 · Driver không hợp lệ theo board

KTV đối chiếu DriverCode từ SKU và pin thực tế. DHT11 cần chân digital và hai phép đo. Cảm biến đất analog không được dùng DHT11 driver thay thế để vượt kiểm tra. Chỉ lưu cấu hình khớp phần cứng.

##### Luồng ngoại lệ 16.4 · Nhu cầu sửa phiên bản khi đang bay hoặc sync

Chặn thay thiết bị/cấu hình trong các pha bảo vệ. Hoàn thành hoặc xử lý attempt hiện hành trước khi sửa và xác nhận lại.

##### Điểm xử lý bổ sung · Đối chiếu serial, GPS và vị trí thực tế

Nếu tọa độ nằm ngoài phạm vi, sửa vị trí hoặc xử lý sai lệch ranh giới trước khi gửi báo cáo. [Chi tiết MF01-UC-015](#uc-015).

**Xác nhận thiết bị theo Zone (IMPLEMENTED).** Trong lúc lắp đặt MF01 có đo ranh giới, KTV được phân công mở **Tổng quan vị trí lắp đặt** tại `?work=devices`. Tổng quan giữ bản đồ đối chiếu AE và KTV, bộ lọc phạm vi và dữ liệu thiết bị đã lắp. Nút **Xác nhận vị trí lắp đặt thiết bị** mở trang riêng `/app/installation-jobs/:jobId/devices/placement` thay cho biểu mẫu trên tổng quan. Nếu đã lọc Zone, trang mở đúng Zone đó. **Về tổng quan vị trí lắp đặt** giữ Zone đang chọn. Điều hướng không ghi dữ liệu. Trang theo serial vẫn phục vụ trường hợp đặc biệt như chọn gateway dự phòng.

1. Chọn Zone. Bản đồ chỉ dùng ranh giới thực tế đã xác nhận của Farm và Zone, giữ Farm chính thức chỉ đọc khi mở rộng. Nếu thiếu ranh giới Zone, KTV chọn **Đo và xác minh ranh giới** rồi quay lại. Hệ thống chưa ghi vị trí.
2. Khi KTV mở Zone có đúng một Sensor Gateway chính hợp lệ, hệ thống chọn sẵn serial đó và hiển thị tọa độ KTV đã xác nhận nếu có. Giữ danh sách chọn để đổi Gateway hoặc chọn dự phòng. Khi có nhiều Gateway chính, KTV chọn theo tên và serial hoặc bấm ghim Gateway. Không tự chọn thiết bị dự phòng, thiết bị báo lỗi, bộ thu cấp Farm hoặc thiết bị của Zone khác. Nếu chưa có Gateway, kiểm tra cấp phát. Nếu chưa có vị trí, KTV chọn điểm trong Zone và xác nhận. Hai danh sách riêng chỉ gồm thiết bị chính của Zone đang chọn và dự phòng khả dụng cùng loại cho Zone đó hoặc dùng chung. Gateway dự phòng thay dòng chính chưa lắp. Với cảm biến dự phòng, chọn cảm biến cần thay rồi bấm **Báo lỗi và thay cảm biến** để mở biểu mẫu có sẵn. Chỉ chọn dự phòng chưa ghi thay đổi. Sau khi thay thành công, chọn lại serial đã được cấp vào Zone.
3. Sau khi Gateway có vị trí, KTV xem cảm biến chờ kết nối và các kết nối đã lưu. Chọn cảm biến từ danh sách hoặc bấm ghim trên bản đồ. Ghim cảm biến đã nối mở đúng Gateway theo serial trong sơ đồ nối chân. Cảm biến chưa nối cần Gateway đã chọn và đã xác nhận vị trí. Khi bấm ghim khác trong lúc có thay đổi chưa lưu, KTV xác nhận bỏ thay đổi hoặc giữ nguyên biểu mẫu. Biểu mẫu hiển thị vị trí, ghi chú và chân đã lưu, dùng loại cảm biến từ SKU và danh mục phần cứng. Chỉ tự chọn chân khi profile có duy nhất một chân tương thích và chân đó còn trống. KTV xác nhận đúng dây trước khi lưu. KTV nhập riêng vị trí từng thiết bị bằng GPS hoặc thủ công trong Zone, ghi chú tùy chọn tối đa 2.000 ký tự. Nếu GPS lỗi, đo lại hoặc nhập tay. Ngoài Zone thì không lưu được. Chọn chân trống tương thích trên Gateway này (độ ẩm đất dùng A0, DHT11 dùng chân digital trong catalog). Nếu thiếu cấu hình hoặc hết chân, hệ thống hiển thị lý do và khóa lưu kết nối. KTV kiểm tra cấu hình hoặc chọn Gateway khác. Lưu xong vẫn giữ Gateway để chọn tiếp cảm biến. Chuyển Zone xóa lựa chọn tạm.
4. Khi mở trang hoặc chọn thiết bị, hệ thống chỉ hiển thị dữ liệu đã lưu. KTV phải xác nhận trước khi ghi vị trí hoặc chân nối. Việc chọn thiết bị không cấp quyền IoT. Giữ GPS gốc và lý do chỉnh khi dùng lại vị trí đã lưu. FE dùng PUT `/devices/{serialId}` trong `field-work` khi cần lưu vị trí, đọc lại phiên bản rồi dùng PUT `/reports/draft` để lưu chân nối theo serial và giữ các kết nối khác. Nếu bước sau lỗi, thông báo **Đã lưu vị trí. Chưa lưu chân nối.** kèm lỗi API. KTV kiểm tra và lưu lại kết nối với vị trí đã có.

TESTED trong `installation-jobs.test.jsx` với một và nhiều Gateway, chọn đúng Gateway theo ghim cảm biến đã nối, giữ GPS gốc khi sửa ghi chú và không chọn thay KTV giữa nhiều chân digital. Kịch bản `b913-field-placement.spec.js` trên Edge 390, 768 và 1440 px dùng API mô phỏng đã xác minh danh sách cảm biến chờ nối, tọa độ, ghi chú, A0, đổi Zone và không tự ghi vị trí. UNVERIFIED trên công việc và phần cứng thật.

TESTED bằng Vitest (`installation-jobs.test.jsx`) và Edge 1440, 768, 390 px với API mô phỏng, gồm mở trang và quay lại đúng Zone, tọa độ sai, chuyển Zone thiếu ranh giới, chân trùng và thử lại khi lưu nháp lỗi. UNVERIFIED với thiết bị và API thật.

Khi xác nhận vị trí Sensor Gateway của Zone, KTV chọn thiết bị vật lý theo tên, SKU và số sê-ri đã xuất kho. Với dòng lắp chính chưa lắp, KTV có thể chọn một thiết bị dự phòng khả dụng cùng SKU. Backend lưu serial được chọn cho vị trí lắp và đưa serial còn lại về nhóm dự phòng trong cùng giao dịch. Thiết bị dư còn tốt được khai báo trả kho khi xác nhận về trụ sở. Hệ thống dùng mã IoT nếu có đúng một liên kết phù hợp. Khi thiếu liên kết, vị trí vật lý vẫn lưu được, còn chức năng kết nối và kiểm thử cần thiết bị IoT được đăng ký.

Trong phần Kết nối thiết bị, KTV chọn **Cấu hình chân nối thực tế** sau khi lưu vị trí Gateway và cảm biến cùng Zone. Hệ thống kiểm tra chân tương thích với driver và board, ngăn trùng chân và lưu theo serial vật lý vào nháp. Khi KTV gửi báo cáo, chân nối được lưu cùng phiên bản báo cáo để Admin xem. Liên kết IoT và cấu hình firmware dùng cho kiểm thử tự động theo quy tắc hiện hành.

Trong tổng quan vị trí lắp đặt, KTV lọc theo Farm hoặc Zone và chọn lớp ranh giới. Ba chế độ thay thế ô bật/tắt lớp AE.

1. **KTV thực tế** là mặc định khi đã có ranh giới xác nhận. Nét liền 5 px dùng màu nông trại và từng Zone.
2. **AE khảo sát** hiển thị ranh giới khảo sát bằng nét đứt trắng ngà 4 px viền xám. Khi chỉ có dữ liệu AE, hệ thống hiển thị lớp này và khóa hai chế độ cần ranh giới thực tế.
3. **Đối chiếu** hiển thị cả hai lớp. FE tô cam bán trong suốt phần chỉ thuộc một trong hai đa giác của Farm hoặc từng cặp Zone cùng mã. Phạm vi thiếu một lớp không được tô. Đổi chế độ giữ mức thu phóng và ghim, không ghi dữ liệu, không thay đổi chỉ số xác minh của Backend.

KTV chọn ghim để xem số đo mới nhất theo kênh, đơn vị, thời điểm và chân nối đã lưu. Thiết bị chưa có số đo hiển thị trạng thái chờ dữ liệu. TESTED trên Edge với dữ liệu mô phỏng trùng, lệch, thiếu ranh giới, lọc một Zone và hiển thị tới 100 Zone ở 1440, 768 và 390 px.

**Màu bản đồ dùng chung (IMPLEMENTED, TESTED với dữ liệu mô phỏng).** Admin, AE, KTV và khách xem nông trại màu nâu vàng. Màu Zone dựa trên tên chuẩn hóa để giữ ổn định khi lọc và khi mã nội bộ thay đổi. Nếu chưa có tên, giao diện dùng khóa hoặc mã Zone. Màu nền ghim thể hiện loại thiết bị, viền trên bản đồ giám sát thể hiện trạng thái kết nối. Ghim thiếu thông tin nhận diện loại dùng màu xám. Chọn Zone tăng độ đậm và độ dày nét, không đổi màu hoặc ghi dữ liệu. Đã đối chiếu màu bằng `tests/map-colors.test.js` và Edge ở 1440, 768, 390 px trên bản đồ khảo sát, lắp đặt, giám sát và nghiệm thu. Chưa xác minh toàn bộ hồ sơ thật.

KTV được phân công có thể mở lại bước yêu cầu kho và nhận thiết bị sau khi chuyển sang công tác hoặc lắp đặt nếu nhiệm vụ đã có yêu cầu kho gửi duyệt. Quyền xem lại chỉ áp dụng khi đọc dữ liệu. Các thao tác chuẩn bị và gửi duyệt tiếp tục kiểm tra trạng thái nhiệm vụ.

AE đề xuất UAV và UAV Gateway theo danh mục và số lượng dùng chung cấp Farm. KTV thiết lập thiết bị cấp Farm theo dữ liệu thực tế và các điều kiện xác nhận hiện hành. Các điểm cất/hạ cánh trong hồ sơ AE cũ được giữ trong hồ sơ lịch sử và bỏ qua khi đối chiếu serial lắp đặt. Điểm đề xuất cho thiết bị theo Zone vẫn dùng để đối chiếu.

Bảng lắp đặt hiển thị tiến độ xác nhận vị trí cho thiết bị theo Zone. UAV và UAV Gateway nằm trong danh sách dùng chung cấp Farm, với thao tác báo lỗi khi KTV đang lắp đặt. Bản đồ tổng quan hiển thị ranh giới và vị trí thiết bị Zone đã được xác nhận. Phần kết nối hiển thị bảng tên cảm biến, serial và chân nối theo từng Sensor Gateway từ cấu hình đã lưu, áp dụng bộ lọc Zone của bản đồ. Khi thiếu cấu hình, giao diện hiển thị trạng thái tương ứng.

KTV được phân công mở hộp thoại từ trạng thái **Chưa xác minh** trong bảng chi tiết công việc hoặc trong phần đối chiếu của phạm vi đang đo. Chọn **Xác minh** để xác nhận, sử dụng giá trị khảo sát nếu có. Chọn **Có sai lệch** để nhập thông tin thực tế và đánh giá ảnh hưởng. Cả hai thao tác lưu vào bản nháp qua API hiện có và ghi chú là tùy chọn. Các mục ranh giới tiếp tục cập nhật từ dữ liệu đo đã lưu. Giao diện hiển thị lỗi lưu trong hộp thoại và cập nhật bảng khi Backend trả thành công.

Khi KTV hoàn tất ranh giới, giao diện dựng đa giác từ danh sách điểm hiện tại, kể cả khi bản nháp chỉ lưu điểm. Nếu thứ tự đo tạo cạnh cắt nhau hoặc điểm không tạo được vùng có diện tích, giao diện ghi rõ lý do và hướng dẫn chỉnh điểm hoặc sắp lại thứ tự trước khi hoàn tất.

Với bốn điểm có phương án nối hợp lệ, KTV có thể bấm **Sắp lại 4 điểm quanh ranh giới** để đổi thứ tự nối và giữ các tọa độ đã đo. Bản đồ cập nhật đường mở để KTV kiểm tra trước khi bấm **Hoàn tất ranh giới**.

KTV chọn Toàn Farm hoặc Zone theo ID từ khảo sát của nhiệm vụ. Điểm GPS chờ xác nhận, kết quả đo, diện tích, ghi chú và cờ ảnh hưởng phạm vi thuê được giữ riêng theo phạm vi. KTV có thể hoàn tất đa giác hợp lệ của Zone tại chỗ và lưu nháp trong trình duyệt. Khi lưu lên hệ thống, Backend vẫn kiểm tra ranh giới Farm, Zone nằm trong Farm, các Zone không chồng lấn và yêu cầu ghi chú cho phạm vi được đánh dấu ảnh hưởng phạm vi thuê. Cờ ảnh hưởng ở bất kỳ phạm vi nào vẫn chặn duyệt toàn hồ sơ. Ghi chú lịch sử vốn lưu chung được hiển thị ở Toàn Farm trong trình chỉnh sửa.

Trong không gian thực địa, hệ thống đối chiếu các điểm AE và KTV của cùng Farm hoặc cùng ID Zone. Hệ thống ghép tối đa số cặp một–một với tổng khoảng cách Haversine nhỏ nhất, kể cả khi hai bên bắt đầu tại vị trí khác nhau hoặc đo theo hướng ngược nhau. Bảng giữ số thứ tự riêng của mỗi bên và hiển thị cả điểm chưa có cặp. Kết quả tạm tính được cập nhật khi thu thập, xác nhận, sửa hoặc xóa điểm. Sau khi hoàn tất ranh giới, giao diện hiển thị kết quả cuối cùng từ tọa độ đã xác nhận. Kết quả đối chiếu được tính trên Frontend từ dữ liệu của phạm vi đang xem.

KTV có quyền chỉnh ranh giới trong không gian thực địa có thể xóa từng điểm đã đo của Farm hoặc Zone, kể cả sau khi bấm hoàn tất. Thao tác mở lại ranh giới thực đo và giữ nguyên số điểm còn lại cùng dữ liệu đối chiếu AE. Khi có nhiều vị trí trống, nút GPS và thao tác thêm tọa độ thủ công điền theo thứ tự số điểm tăng dần. KTV có thể lưu phần đang thiếu dưới dạng nháp trên trình duyệt. Sau khi điền đủ và qua kiểm tra hình học hiện có, KTV hoàn tất lại rồi lưu lên hệ thống. Giao diện đã triển khai, thao tác trình duyệt chưa được xác minh.

##### Điểm xử lý bổ sung · Thiếu ACK hoặc không khớp cấu hình

Cấu hình đã lưu và ACK là hai mốc. Lần kiểm thử chỉ dùng cấu hình còn hiệu lực. [Chi tiết MF01-UC-016](#uc-016).

##### Kết quả và bàn giao

**Điểm vào và thao tác.** KTV đối chiếu bản đồ AE, serial, vị trí, UAV–UG–SG, sensor, driver, board và chân/channel.

**Dữ liệu, trạng thái và bàn giao.** Lưu GPS gốc, vị trí xác nhận, lý do khác biệt nếu có và cấu hình có phiên bản. ACK xác nhận phía thiết bị nhận phiên bản. Sau khi đủ điều kiện, chạy test.

**Lưu ý xử lý.** A0 bận, chân không tương thích hoặc sai scope thì sửa cấu hình. Sai khác lớn báo Admin. Đổi serial/cấu hình phải kiểm lại basis.

**Điểm tiếp theo.** Bước 17. Tra cứu [MF01-UC-015](#uc-015), [MF01-UC-016](#uc-016).

#### Tóm tắt bàn giao trong Use Case

1. KTV xem bản đồ và đề xuất AE, đối chiếu serial đúng phạm vi; xác nhận điểm giữ nguyên hoặc điều chỉnh có lý do.
2. Backend lưu dữ liệu thực địa riêng; vị trí và kết nối hợp lệ làm cơ sở kiểm thử.

#### MF01-UC-015-A01 · Luồng thay thế

Spare kế thừa điểm dự kiến, KTV xác nhận lại và giữ lịch sử serial cũ.

#### MF01-UC-015-E01 · Luồng ngoại lệ

- **GPS lệch.** Với cảm biến và Sensor Gateway của Zone, KTV kéo ghim vào đúng Zone rồi xác nhận. Quy tắc này thay thế yêu cầu nhập lý do trước đây cho hai loại thiết bị đó. Điểm còn ngoài Zone bị chặn. GPS gốc được giữ riêng. KTV có thể chọn **Dùng lại GPS gốc**. Form bỏ đánh dấu kiểm tra hoạt động tại chỗ và gửi `functionalCheck: false`. Xác nhận vị trí không tạo kết quả kiểm thử. Giữ nguyên bước thu thập dữ liệu bằng UAV và đánh giá báo cáo.
- **Nằm ngoài phạm vi.** Đối chiếu ranh giới thực tế, sửa vị trí hoặc chuyển Admin nếu ảnh hưởng hợp đồng. KTV không tự sửa giá.

#### MF01-BR-015 · Quy tắc và chuyển trạng thái

Giữ báo cáo AE, GPS gốc và điểm xác nhận riêng. Không lấy điểm đề xuất làm bằng chứng đã lắp.

| Trước | Sự kiện và tác nhân | Sau và tác động |
|---|---|---|
| Đã cấp serial cho nhiệm vụ | KTV/Admin thực hiện luồng và thỏa kiểm tra | Điểm dự kiến → điểm xác nhận → cần xác nhận lại nếu thay thế |

**Ví dụ** Điểm sensor Zone B phải được xác nhận lại khi chuyển sang serial spare.

**Tham chiếu** `InstallationFieldRepository.cs`, Frontend `installation-jobs/:jobId`, [API](../api/API.md), [database](../architecture/DATABASE.md), [quy tắc](BUSINESS_RULES.md), [ma trận kiểm thử](#ma-tran-truy-vet).

#### Xử lý và đối chiếu bổ sung · Đối chiếu serial, GPS và vị trí thực tế

Serial phải thuộc lượt xuất chính đang hiệu lực và đúng SKU. Nếu chỉnh từ GPS gốc, ghi lý do và giữ dữ liệu gốc. KTV xác nhận cặp UAV và Pi không cần điểm cất/hạ cánh cố định. Hệ thống dùng lại đấu nối đã lưu, chỉ liên kết Gateway thực tế với bộ thu.

**Căn cứ kiểm tra source.** InstallationFieldRepository.Devices; InstallationDeviceAllocationConfiguration; InstallationDevicesController; InstallationPlacementMap.jsx; SurveyVerificationTests.cs, installation-boundaries.test.jsx.

<a id="uc-016"></a>

### MF01-UC-016 · Cấu hình UAV, Gateway và sensor

**Phân loại** PARTIALLY_IMPLEMENTED\
**Tác nhân chính và phối hợp** KTV/MF02\
**Mục đích, trigger và tiền điều kiện** Serial và phạm vi lắp hợp lệ.\
**Dữ liệu đầu vào** UAV, gateway, node, cảm biến, DriverCode, Board profile, chân và channel.\
**Kết quả và điều kiện kết thúc** Lưu phiên bản → Gateway báo nhận; đổi phiên bản cần báo lại.

#### Luồng chính

1. Khi lắp mới thông thường, KTV được phân công mở **Lắp đặt → Thiết bị → Thiết bị cấp nông trại**, chọn Raspberry Pi đã cấp và xác nhận riêng hoặc xác nhận cả cặp nếu đã gắn vật lý. Danh sách tự chọn thiết bị chính duy nhất, loại serial lỗi và dự phòng chưa thay thế. Sau đó liên kết Pi với bộ thu cảm biến trong đúng Zone và cấu hình chân tương thích.
2. Backend dùng driver/SKU suy ra chức năng đo, tạo channel, lưu phiên bản.
3. Gateway xác thực việc nhận phiên bản qua credential.

4. Trước khi bay, KTV gắn Pi vào đúng UAV đã cấp và xác nhận liên kết. Phiên bản mặt đất hết hiệu lực. Hệ thống dùng lại đấu nối trong bản nháp nếu có, nếu không KTV lưu lại cấu hình. Chờ ACK mới và kiểm thử bay theo hợp đồng.

**Quy tắc được thay thế cho lắp mới** — Không cần ghép UAV trước khi thiết lập IoT. Phạm vi này chỉ áp dụng khi đang lắp đặt, có phương án Farm đã duyệt và serial chính đã xuất. Sai Farm, sai vai trò, trùng danh tính, đang có cấp phát khác hoặc có lượt bay giữ thiết bị đều bị chặn. Không thay đổi quy trình mở rộng, chuyển đổi cây trồng, thay thế hay thu hồi.

**Mức kiểm chứng** — Đã kiểm thử xác nhận Pi và đổi sang cặp UAV bằng PostgreSQL cách ly, giao diện với API fixture. Kiểm tra heartbeat, capability và ACK độc lập với kết quả đo. Worker Pi dùng outbox riêng để đối soát từng mẫu với Backend trong Testing. Chưa kiểm chứng trên thiết bị thật. Nghiệm thu UAV vẫn cần bằng chứng bay riêng.

#### Kiểm thử IoT trước khi ghép UAV (Giai đoạn 2–7, Development và Testing)

**Phạm vi cập nhật.** Giới hạn cũ chỉ dành cho Testing đã được thay thế. KTV được phân công và Pi được xác thực có thể làm theo quy trình dưới đây trong Development và Testing. Các môi trường khác giữ chặn cả hai nhóm API kiểm thử và ngoại lệ cấp cấu hình trước kích hoạt. Trước khi bắt đầu, người vận hành kiểm tra [HTTPS và kho bootstrap mã hóa](../DEVICE_SETUP_WORKFLOW.md). Khi kho không khả dụng, sửa đường dẫn và quyền của tài khoản chạy API rồi để Pi gửi lại. Không thay đổi trạng thái Farm hoặc hợp đồng để xử lý lỗi.

1. KTV được phân công mở **Công việc lắp đặt → Chi tiết → Lắp đặt → Kiểm thử → Kiểm thử IoT mặt đất**. Từ mục **Thiết bị**, sau khi xác nhận Pi, có thể chọn **Mở kiểm thử IoT mặt đất**. Màn hình ưu tiên phiên đang mở. Khi không có phiên mở, màn hình hiển thị kết quả lượt gần nhất. Các lượt cũ vẫn được lưu để đối soát. Chỉ công việc lắp mới có quyền liên kết thiết bị cấp nông trại, đang lắp và chưa ghép UAV mới cho tạo phiên. Người duyệt báo cáo không có thao tác này.
2. Chọn 1–20 bộ thu cảm biến theo khu vực và số sê-ri kho. Danh sách chỉ xét thiết bị chính đã xác nhận vị trí, không có sự cố. Kiểm tra tín hiệu Pi, thông tin phần cứng, phiên bản phần mềm nhúng và phản hồi áp dụng cấu hình. Điều kiện kết nối là của cả nhóm đã chọn. Khi máy chủ cho phép chuẩn bị đúng tập sê-ri, bấm **Bắt đầu kiểm thử mặt đất**. Web gửi mã thực hiện mới, phiên bản công việc và danh sách ID sê-ri. Không nhập lại ID nút cảm biến.
3. Backend tạo phiên theo thời hạn cấu hình (mặc định thử nghiệm 15 phút) và lưu phạm vi bất biến. Chờ heartbeat, capability thật, ACK cụm của Pi và APPLIED của ESP đúng phiên bản trước khi cho Pi bắt đầu.
4. Pi gửi bằng chứng theo [hợp đồng API](../api/API.md#mf01-installation-ground-test). Backend lưu riêng từng bản ghi, trả receipt và niêm phong sau khi đối soát đủ khóa.
5. Backend kiểm tra lại phạm vi, ACK và bằng chứng. Mỗi serial phải có đủ kênh hợp lệ trong cùng mẫu mới nhất của serial đó. Nếu đạt tất cả, phiên chuyển VERIFIED. Khi một cảm biến thiếu mẫu, thiếu kênh hoặc báo lỗi, phiên đã chốt chuyển FAILED và vẫn giữ kết quả riêng của các cảm biến còn lại.
6. KTV theo dõi phiên đang mở, số cảm biến có mẫu, số bản ghi máy chủ đã nhận và trạng thái chốt đồng bộ. Xem kết quả, giá trị gần nhất, giờ đo và kênh thiếu hoặc lỗi theo từng sê-ri. Kết quả mất hiệu lực chỉ dùng để tra cứu.
7. Sau khi khắc phục, mở **Chuẩn bị lượt tiếp theo**. Giữ cùng tập bộ thu để **Kiểm thử lại** theo phiên đã chọn. Đổi tập bộ thu để tạo phiên độc lập. Mỗi lượt có mã thực hiện riêng. Việc đánh giá không hoàn tất kiểm thử bay, nghiệm thu hay cấp quyền vận hành.

Trong Development và Testing, Farm chưa kích hoạt chỉ được provisioning theo hồ sơ lắp mới đã duyệt, đúng chủ và phạm vi khảo sát, hồ sơ thuê điện tử chưa hủy, chưa nghiệm thu và chưa có hợp đồng vận hành. Nếu không đủ điều kiện, kiểm tra hồ sơ và phân công, không tự kích hoạt Farm. Nếu đổi cấu hình, ghép UAV, thu hồi registration hoặc đóng chuyến, dừng thu và xem lý do mất hiệu lực. Khi hết hạn hoặc thất bại, giữ lịch sử, khắc phục nguyên nhân và thử lại bằng phiên mới. KTV có thể hủy phiên đang mở trước khi niêm phong. Sau khi chốt, kết quả lịch sử giữ nguyên, không hết hạn theo cửa sổ thu và không giữ khóa Pi.

**Ngoại lệ trên web**

- Khi chưa có bộ thu hoặc chọn sai số lượng, nút bắt đầu bị khóa. KTV chọn **Xem thiết bị** để xác nhận vị trí, liên kết hoặc kiểm tra đấu nối. Nếu máy chủ trả về tập sê-ri khác, tải lại công việc. Chưa tạo phiên.
- Khi chờ tín hiệu hoặc xác nhận cấu hình, KTV kiểm tra kết nối. Nếu được phép tạo phiên, thời hạn tính ngay lúc tạo. Web không gửi lệnh bắt đầu thu mẫu thay Pi.
- Khi cần dừng, KTV chọn **Hủy phiên → Xác nhận hủy** trước khi chốt hoặc **Giữ phiên** để tiếp tục. Phiên đã đóng giữ nguyên bằng chứng. Khi mất phản hồi, web tải lại danh sách trước khi cho thao tác tiếp và dùng lại mã cho cùng yêu cầu trong màn hình hiện tại.
- Nếu máy chủ chưa mở API hoặc phiên không tồn tại, màn hình thông báo và cho tải lại. Khi mất quyền, KTV kiểm tra lại phân công với quản trị viên. Không chuyển sang kiểm thử bay để thay thế.

**Kiểm chứng phạm vi Development.** Ca HTTP với PostgreSQL tạm đã kiểm tra cấp bootstrap mã hóa, đọc cấu hình và truy cập phiên trước nghiệm thu trong Development, đối chiếu từ chối trong Production và giữ chặn thu vận hành. [Bằng chứng và giới hạn](../devices/HANDOVER_MF02_BACKEND_DELTA.md#mf01--thiết-lập-trước-nghiệm-thu-trong-development). Thiết bị vật lý còn UNVERIFIED.

**Truy vết và mức kiểm chứng Giai đoạn 7**

- **IMPLEMENTED** trong `InstallationFieldWork`, `InstallationGroundTests` và `GroundTestEvidence`. Web chỉ gọi các route KTV trong [hợp đồng kiểm thử mặt đất](../api/API.md#mf01-installation-ground-test). Khi phiên mở, web lấy chi tiết mỗi 4 giây ở tab đang hiển thị. Màn hình không tự kết luận đạt từ giá trị đo hay ACK.
- **TESTED** trong hai bộ Vitest `installation-jobs` và `paid-installation`. Edge dùng API fixture của `e2e/installation-ground-tests.spec.js` để chọn khu vực, kiểm tra nút bị khóa, trạng thái chờ áp dụng, thu nhận dữ liệu, chốt và tải lại. Không gửi lệnh bay.
- **TESTED Giai đoạn 8** bằng [đối chiếu dữ liệu HTTP của Backend với Pi và web](../devices/HANDOVER_MF02_BACKEND_DELTA.md). Tình huống thiếu kênh DHT11 được phân biệt với phiên từng đạt nhưng đã mất hiệu lực. Đã kiểm tra phục hồi sau khi mất phản hồi chốt bằng SQLite tạm.
- **UNVERIFIED** phiên thật xuyên suốt từ web đến Backend, Pi và ESP8266. KTV và QA dùng [phiếu kiểm thử phần cứng](../devices/MF01_GROUND_TEST_CHECKLIST.md) để đối chiếu thời gian, sê-ri, dữ liệu đo và receipt trong môi trường thử nghiệm riêng.

#### MF01-UC-016-A01 · Luồng thay thế

SKU legacy theo quy trình tương thích; controller lưu phiên bản mới và cần ACK lại sau chỉnh sửa.

#### MF01-UC-016-E01 · Luồng ngoại lệ

- **A0 đã bận.** Kiểm tra cảm biến đang dùng chân này và phương án phần cứng phù hợp.
- **Chân không tương thích.** Chọn chân hợp lệ theo board và driver.
- **Driver không hỗ trợ.** Đối chiếu catalog SKU và firmware trước khi cấu hình.
- **Thiết bị ngoài phạm vi.** Kiểm lại Zone, vai trò và serial đã xuất.
- **Thiếu ACK.** Chưa xem cấu hình đã áp dụng; kiểm tra đúng phiên bản và trạng thái thiết bị.

#### MF01-BR-016 · Quy tắc và chuyển trạng thái

DHT11 một chân digital cho hai chức năng; độ ẩm đất analog theo board, không cấp hai sensor một A0. Backend lưu/ACK không chứng minh firmware thao tác vật lý.

| Trước | Sự kiện và tác nhân | Sau và tác động |
|---|---|---|
| Serial và phạm vi lắp hợp lệ | KTV/MF02 thực hiện luồng và thỏa kiểm tra | Lưu phiên bản → Gateway báo nhận; đổi phiên bản cần báo lại |

**Ví dụ** Một DHT11 cho nhiệt độ/ẩm và một cảm biến đất trên A0 nếu board hỗ trợ.

**Tham chiếu** `InstallationFieldRepository.cs`, Frontend `installation-jobs/:jobId`, [API](../api/API.md), [database](../architecture/DATABASE.md), [quy tắc](BUSINESS_RULES.md), [ma trận kiểm thử](#ma-tran-truy-vet).

#### Xử lý và đối chiếu bổ sung · Thiếu ACK hoặc không khớp cấu hình

Kiểm tra vai trò phần cứng, serial đã xuất và phạm vi Farm/Zone trước khi lưu kết nối. Khi cấu hình đổi, kiểm lại ACK đúng phiên bản của cả hai gateway trước khi mở lần bay. Nếu chân đã dùng hoặc driver không khớp, chọn kết nối tương thích; xác minh khả năng firmware qua handover.

**Căn cứ kiểm tra source.** InstallationFieldRepository.Connections/Testing; InstallationGatewayConfiguration; InstallationGatewayConfigurationsController; InstallationConnections.jsx; PaidInstallationWorkflowTests.cs. Chưa xác nhận phần cứng thật.

<a id="uc-017"></a>

### MF01-UC-017 · Bay kiểm thử và đồng bộ

**Phân loại** PARTIALLY_IMPLEMENTED\
**Tác nhân chính và phối hợp** KTV/Raspberry Pi\
**Mục đích, trigger và tiền điều kiện** Đủ cấu hình hiện hành, phạm vi kiểm thử và quyền pre-activation.\
**Dữ liệu đầu vào** Snapshot toàn Farm, gateway, serial, channel, attempt và dữ liệu.\
**Kết quả và điều kiện kết thúc** Lifecycle và trạng thái chính xác xem mã InstallationTestLifecycle/attempt; không gộp các lần thất bại.

<a id="buoc-17"></a>

#### Bước 17 · Bay thử và đồng bộ

**Bối cảnh, đối tượng và điều kiện bắt đầu.** Có snapshot toàn Farm và cấu hình đủ điều kiện chạy InstallationTest.

##### Thông tin đầu vào

Attempt và request ID do hệ thống ghi; mốc bắt đầu/kết thúc, biên nhận, serial và channel từ chuyến thử.

##### Trình tự thao tác

1. KTV mở thử nghiệm và bắt đầu chuyến.
2. Ghi kết thúc để tạo yêu cầu sync.
3. Gateway poll và báo bắt đầu.
4. Gateway nộp dữ liệu và biên nhận.
5. Backend kiểm deadline và đánh giá đủ phép đo.

##### Luồng thay thế 17.1 · Retry cùng attempt

KTV yêu cầu lại khi còn lượt, giữ request cũ.

##### Luồng ngoại lệ 17.1 · Quá deadline

Backend ghi thất bại yêu cầu hiện tại, chỉ tiếp tục theo retry hoặc bay mới.

##### Luồng ngoại lệ 17.2 · Đồng bộ thành công nhưng thiếu phép đo

Đánh giá không đủ, KTV kiểm cấu hình hoặc thiết bị rồi bay thử lại.

##### Luồng ngoại lệ 17.3 · Chưa có xác nhận sync-start

Request đang chờ kết nối chưa bắt đầu thời hạn 120 giây. Kiểm gateway và kết nối thay vì coi đồng hồ bắt đầu khi vừa hạ cánh.

##### Luồng ngoại lệ 17.4 · Hết lượt retry

Sau ba yêu cầu lại, kết quả thất bại cuối ở trạng thái SyncFailed. KTV kiểm nguyên nhân rồi tạo chuyến mới nếu phù hợp. Giữ lịch sử attempt cũ.

##### Luồng ngoại lệ 17.5 · Dữ liệu đến muộn hoặc gửi lại

Backend đối chiếu attempt, request, biên nhận và deadline. Không dùng dữ liệu cũ cho chuyến mới, không gia hạn do gửi từng phần hoặc ACK lặp.

##### Điểm xử lý bổ sung · Lượt bay cạnh tranh và biên nhận đến muộn

Giữ lịch sử từng lượt bay và lượt đồng bộ. Kết quả cũ chỉ dùng truy vết sau khi cấu hình đổi. [Chi tiết MF01-UC-017](#uc-017).

##### Kết quả và bàn giao

**Điểm vào và thao tác.** KTV kiểm cả Farm theo snapshot, tạo attempt. Gateway poll, xác nhận lịch bay và đồng bộ theo request thực tế.

**Dữ liệu, trạng thái và bàn giao.** Mỗi attempt ghi tiến độ và biên nhận, đánh giá đủ/đúng dữ liệu theo cấu hình; test tách khỏi dữ liệu vận hành. Kết quả đạt dùng cho báo cáo.

**Lưu ý xử lý.** Deadline mặc định 120 giây từ sync-start. Tối đa ba retry KTV ngoài lượt tự động. Dữ liệu thiếu không suy ra hỏng và không dùng kết quả cũ bù.

**Điểm tiếp theo.** Bước 18 hoặc 20. Tra cứu [MF01-UC-017](#uc-017).

#### Tóm tắt bàn giao trong Use Case

1. KTV bắt đầu lần bay riêng.
2. Gateway polling và xác nhận bắt đầu, gửi số đo, nhận biên nhận và hoàn tất.
3. Backend kiểm snapshot, độ mới và đủ chức năng rồi đánh giá; lưu lịch sử attempt.

#### MF01-UC-017-A01 · Luồng thay thế

Đồng bộ lại cùng attempt trong hạn và số lượt; hủy để bay mới khi cần. Kiểm thử toàn Farm dù chỉ sửa một Zone.

#### MF01-UC-017-E01 · Luồng ngoại lệ

- **Thiếu mẫu đo.** Ghi nhận thiếu dữ liệu theo lần thử; xác minh trước khi kết luận cảm biến hỏng.
- **Đồng bộ quá hạn hoặc lỗi.** Kiểm tra khả năng gửi lại cùng lần bay, không dùng dữ liệu cũ bù.
- **Lần thử đã hủy hoặc dữ liệu đến muộn.** Giữ lịch sử; chưa dùng làm bằng chứng cho lần thử mới.

#### MF01-BR-017 · Quy tắc và chuyển trạng thái

Không nhập tay số đo. InstallationTest không cấp quyền Operational hoặc tiêu hao chuyến chính thức. Tối đa ba retry do KTV, ngoài lượt tự động ban đầu.

| Trước | Sự kiện và tác nhân | Sau và tác động |
|---|---|---|
| Đủ cấu hình hiện hành, phạm vi kiểm thử và quyền pre-activation | KTV/Raspberry Pi thực hiện luồng và thỏa kiểm tra | Lifecycle và trạng thái chính xác xem mã InstallationTestLifecycle/attempt; không gộp các lần thất bại |

**Ví dụ** Zone C thiếu độ ẩm DHT11 thì lần kiểm thử không đạt dù có nhiệt độ.

**Tham chiếu** `InstallationTestAttemptStore.cs`, Frontend `installation-jobs/:jobId`, [API](../api/API.md), [database](../architecture/DATABASE.md), [quy tắc](BUSINESS_RULES.md), [ma trận kiểm thử](#ma-tran-truy-vet).

#### Xử lý và đối chiếu bổ sung · Lượt bay cạnh tranh và biên nhận đến muộn

Nếu UAV Gateway đang giữ cho lượt khác hoặc còn thiếu cấu hình tại một Zone, dừng chuẩn bị lượt mới. Sự kiện đến sai biên nhận, sai lượt đồng bộ hoặc quá hạn không cập nhật kết quả. Khi đủ điều kiện, yêu cầu đồng bộ lại cùng lượt bay trong giới hạn; nếu thay thiết bị/cấu hình, kiểm lại toàn Farm bằng lượt mới.

**Căn cứ kiểm tra source.** InstallationFieldRepository.Testing, InstallationTestAttemptStore, InstallationTestDeadlineWorker; InstallationTestAttemptConfiguration; InstallationFieldController; InstallationTests.jsx; InstallationTestLifecycleTests.cs, InstallationTestEvaluationTests.cs.

<a id="uc-018"></a>

### MF01-UC-018 · Thiết bị lỗi, thiếu và thay thế

**Phân loại** IMPLEMENTED\
**Tác nhân chính và phối hợp** KTV/Admin\
**Mục đích, trigger và tiền điều kiện** Phát hiện vấn đề trong công tác hoặc kiểm thử.\
**Dữ liệu đầu vào** Serial cấp, mô tả lỗi, lựa chọn sửa hoặc spare và bằng chứng.\
**Kết quả và điều kiện kết thúc** Kết quả cũ mất hiệu lực khi cấu hình/serial đổi → test mới.

<a id="buoc-18"></a>

#### Bước 18 · Sửa chữa, thay thế, kiểm lại

**Bối cảnh, đối tượng và điều kiện bắt đầu.** KTV phát hiện sự cố hoặc lần thử không đạt.

##### Thông tin đầu vào

Serial đã xuất, mô tả lỗi, chọn sửa/thay/không khắc phục và serial spare khi dùng.

##### Trình tự thao tác

1. KTV xem sự cố theo serial.
2. KTV ghi mô tả và phân biệt thiếu dữ liệu với hư thực tế.
3. KTV sửa hoặc thay spare đúng SKU đã xuất cho cùng nhiệm vụ. Với UAV hoặc UAV Gateway cấp Farm, spare thay thế được gán vào đúng dòng Farm đã duyệt; serial lỗi giữ nguyên lịch sử và trạng thái hỏng.
4. KTV xác nhận lại cấu hình và liên kết UAV–UAV Gateway cho serial thay thế. UAV Gateway dùng điểm gắn của UAV, không có tọa độ riêng.
5. KTV kiểm lại toàn Farm.

##### Luồng thay thế 18.1 · Sửa tại chỗ

Giữ serial nếu khắc phục được, kiểm lại dữ liệu sau sửa.

##### Luồng ngoại lệ 18.1 · Hết spare hợp lệ

Báo chưa hoàn thành, Admin xử lý cấp bổ sung, giữ thiết bị tốt đã lắp.

##### Luồng ngoại lệ 18.2 · Spare khác SKU

Chặn thay theo quy trình spare, không chuyển trạng thái serial cũ sai căn cứ.

##### Điểm xử lý bổ sung · Lỗi đã xử lý hoặc thiếu serial thay

Lưu bằng chứng lỗi, thao tác khắc phục và kết quả của lượt kiểm thử mới. [Chi tiết MF01-UC-018](#uc-018).

##### Kết quả và bàn giao

**Điểm vào và thao tác.** KTV ghi serial và triệu chứng. Sửa hoặc thay bằng spare cùng SKU đã xuất, xác nhận lại vị trí/kết nối.

**Dữ liệu, trạng thái và bàn giao.** Giữ lịch sử hỏng và thay thế. Chạy lại toàn Farm rồi tiếp tục báo cáo nếu đạt.

**Lưu ý xử lý.** Hết spare, sai SKU hoặc không khắc phục: báo chưa hoàn thành để Admin duyệt cấp bổ sung và xếp chuyến sau. Thiết bị tốt giữ tại Farm.

Với thiết bị cấp Farm, KTV có thể báo lỗi trong nhiệm vụ lắp đặt thông thường. Chỉ spare cùng SKU đã xuất và còn khả dụng cho chính nhiệm vụ mới được thay. Sau khi thay UAV Gateway, KTV phải cấu hình serial Gateway mới, xác nhận gắn với UAV và chạy lại kiểm thử toàn Farm. Hành vi cấu hình Farm tổng quát khác vẫn giữ giới hạn theo fixture cô lập.

**Điểm tiếp theo.** Bước 17 hoặc 20. Tra cứu [MF01-UC-018](#uc-018).

#### Tóm tắt bàn giao trong Use Case

1. KTV ghi mô tả theo serial; sửa tại chỗ hoặc dùng spare cùng SKU đã xuất, không duyệt thêm.
2. Xác minh lại vị trí/đấu nối, chạy lại toàn Farm, lưu serial cũ, serial mới và kết quả.

#### MF01-UC-018-A01 · Luồng thay thế

Nếu có thể tiếp tục, KTV tự xử lý và thử lại; không bắt gửi Admin sau mỗi lần bay thất bại.

#### MF01-UC-018-E01 · Luồng ngoại lệ

- **Hết spare.** Báo chưa hoàn thành và xin cấp bổ sung.
- **Spare sai SKU.** Từ chối thay, kiểm lại thiết bị đúng SKU đã xuất.
- **Thiếu thiết bị.** Ghi danh sách thiếu để Admin duyệt cấp và xếp chuyến.
- **Sửa không thành công.** Báo kết quả chưa đạt, xử lý thay thế hoặc lên chuyến bổ sung. Giữ thiết bị tốt đã lắp.
- **Thay UAV Gateway cấp Farm.** Chỉ nhận spare cùng SKU còn khả dụng của nhiệm vụ. Nếu cấu hình Gateway mới hoặc ghép UAV bị chặn, giữ serial lỗi và replacement trong lịch sử, báo cáo chưa hoàn thành để Admin xử lý; không tự chuyển serial dự phòng khác loại.

#### MF01-BR-018 · Quy tắc và chuyển trạng thái

Mô tả lỗi tự do; thiếu dữ liệu và hỏng vật lý là hai kết luận khác nhau.

| Trước | Sự kiện và tác nhân | Sau và tác động |
|---|---|---|
| Phát hiện vấn đề trong công tác hoặc kiểm thử | KTV/Admin thực hiện luồng và thỏa kiểm tra | Kết quả cũ mất hiệu lực khi cấu hình/serial đổi → test mới |

**Ví dụ** Dùng spare đúng SKU ở Zone B rồi bay lại đủ A, B, C.

**Tham chiếu** `InstallationFieldRepository.cs`, Frontend `installation-jobs/:jobId`, [API](../api/API.md), [database](../architecture/DATABASE.md), [quy tắc](BUSINESS_RULES.md), [ma trận kiểm thử](#ma-tran-truy-vet).

#### Xử lý và đối chiếu bổ sung · Lỗi đã xử lý hoặc thiếu serial thay

Chỉ xử lý cảm biến có kết quả cần xử lý từ lượt mới nhất đã đồng bộ. Yêu cầu trùng mã và khác nội dung bị chặn. Thay thế cần spare đúng SKU đã xuất trong nhiệm vụ. Nếu không có spare, ghi thiếu trong báo cáo chưa hoàn thành và xử lý chuyến bổ sung sau khi chuyến hiện tại về. Sau khi sửa hoặc thay, kiểm lại toàn Farm.

**Căn cứ kiểm tra source.** InstallationFieldRepository.Testing/Devices/Supplements; InstallationTestAttempt và InstallationDeviceAllocation; InstallationFieldController; InstallationRemediation.jsx; PaidInstallationWorkflowTests.cs.

<a id="uc-019"></a>

### MF01-UC-019 · Báo cáo và nghiệm thu

**Phân loại** IMPLEMENTED\
**Tác nhân chính và phối hợp** KTV/Admin/FarmOwner\
**Mục đích, trigger và tiền điều kiện** Có báo cáo thực địa và kết quả kiểm thử hợp lệ.\
**Dữ liệu đầu vào** Thiết bị thực tế, vị trí, cấu hình, kết quả, sự cố và khắc phục.\
**Kết quả và điều kiện kết thúc** AWAITING_CUSTOMER_ACCEPTANCE → quyết định nghiệm thu hoặc phản ánh.

<a id="buoc-20"></a>

#### Bước 20 · Báo cáo và nghiệm thu

**Bối cảnh, đối tượng và điều kiện bắt đầu.** KTV có bằng chứng và basis test hợp lệ cho báo cáo hoàn thành.

##### Thông tin đầu vào

Revision, thiết bị, vị trí, cấu hình, kết quả, sự cố và bằng chứng từ nhiệm vụ; Owner nhập lý do khi từ chối.

**Điều kiện payload nghiệm thu.** roundId và reportRevision lấy từ đợt nghiệm thu đang mở. Agree là quyết định của Owner. Note, SerialIds, OtherIssue và Images dùng cho nội dung phản ánh khi áp dụng. Admin xử lý bằng vòng hiện hành, expectedRevision, phương án và ghi chú. Backend cung cấp cho khách bản bằng chứng đã duyệt, không đưa chi tiết sync/remediation nội bộ vào màn Owner.

##### Trình tự thao tác

1. KTV so checklist và gửi báo cáo.
2. Admin đọc revision và kiểm basis.
3. Admin duyệt nếu đủ.
4. Owner mở bản đã duyệt từ thông báo.
5. Owner nghiệm thu hoặc phản ánh.

##### Tra cứu báo cáo từ màn Nông trại và khu vực

**Đối chiếu merge — UNVERIFIED.** Giữ đường dẫn tạo/xem sự cố MF03 và liên kết báo sự cố tại Farm/Zone trên giao diện giám sát mới. Khi mở trực tiếp `farmId`/`zoneId`, trang giữ đúng phạm vi được chỉ định; ID không thuộc danh sách có quyền không tự chuyển sang Farm/Zone khác. Chọn Zone cập nhật query để quay lại đúng ngữ cảnh. Owner đủ quyền vẫn mở yêu cầu bổ sung Zone từ Farm. Các kiểm tra quyền và trạng thái Farm hoạt động của liên kết báo sự cố được giữ nguyên. Lần merge này chỉ rà source và `git diff --check`, không chạy kiểm thử hoặc trình duyệt.

Admin vào trang sẽ thấy bảng danh sách có phân trang, chưa mở sẵn hồ sơ nào. Bấm **Xem chi tiết** trên một dòng mới mở nông trại tương ứng, giữ ID trong query `farmId` để có thể tải lại hoặc mở trực tiếp. Màn chi tiết là hồ sơ vận hành nông trại: bản đồ ranh giới có điểm thiết bị, bộ chọn Zone, tình trạng cảm biến và số đo hợp lệ mới nhất trong 12 giờ theo Zone; nút định vị nằm trong bản đồ và đưa góc nhìn về ranh giới Farm thay vì xin vị trí GPS của Admin. Bấm Zone trên bản đồ hoặc nút chọn Zone để đổi bảng thông tin/thiết bị/số đo phía dưới, đồng thời đưa phần chi tiết vào tầm nhìn. Trạng thái Farm và hợp đồng được kích hoạt tự động khi luồng nghiệm thu, xác minh thanh toán và kích hoạt thuê hoàn tất; trang chỉ hiển thị trạng thái, còn Admin quản lý thành viên được quyền truy cập. Danh sách yêu cầu tư vấn dẫn tới trang riêng có lịch sử khảo sát AE và phương án thiết bị. Đối với yêu cầu Zone mở rộng, luồng hiển thị là Admin phân công AE, AE khảo sát và gửi báo cáo, Admin duyệt phương án rồi phân công KTV để lắp/test; khách nghiệm thu và thanh toán để hệ thống kích hoạt hợp đồng bổ sung và quyền thuê của Zone mới, Farm hiện hữu tiếp tục hoạt động. Thẻ **Báo cáo lắp đặt của KTV** mở danh sách báo cáo có phân trang, lọc theo nông trại; Admin mở báo cáo để kiểm revision, bằng chứng và basis rồi duyệt hoặc yêu cầu chỉnh sửa theo các bước trên. Nút quay lại đưa Admin về danh sách. Bố cục Frontend không đổi hợp đồng API hoặc quyền `ManageFarms`.

**Tình trạng thiết kế.** Màn Admin là nơi tra cứu và giám sát nông trại theo farm; thao tác tạo Zone bổ sung không nằm ở đây. Luồng Zone mới theo Bước 25: Owner gửi yêu cầu, Admin phân công AE, AE khảo sát và gửi báo cáo, Admin duyệt phương án rồi phân công KTV lắp/test; sau nghiệm thu và thanh toán hệ thống mới công bố Zone/quyền. Trên màn chi tiết, số đo dùng API đọc cảm biến hiện có, lọc theo Farm/Zone và khoảng 12 giờ; khi Zone không có thiết bị chỉ hiển thị một trạng thái rỗng, khi có thiết bị nhưng chưa có số đo thì từng kênh ghi rõ chưa có dữ liệu. Nút định vị bản đồ chỉ khôi phục phạm vi Farm và không đọc vị trí trình duyệt. Trạng thái Farm/hợp đồng được hệ thống kích hoạt sau các điều kiện nghiệm thu và thanh toán; Frontend không cung cấp nút bật/tắt thủ công. Hồ sơ khảo sát/đề xuất và báo cáo KTV là các trang/khu vực riêng. Bộ lọc Farm qua tên trên danh sách báo cáo dựa vào tham số tìm kiếm hiện có; kết quả lọc với dữ liệu production chưa được xác minh trong slice này.

##### Luồng thay thế 20.1 · Duyệt khi KTV đang về

Có thể duyệt trước xác nhận về trụ sở, không hoàn kho ở thao tác duyệt.

##### Luồng ngoại lệ 20.1 · Basis đã cũ

Chặn công nhận kết quả cũ, KTV kiểm thử lại cấu hình hiện tại.

##### Luồng ngoại lệ 20.2 · Owner từ chối

Ghi lý do để Admin kết nối xử lý; chưa tạo căn cứ kích hoạt.

##### Luồng thay thế 20.2 · Admin trả sửa báo cáo

Admin giữ revision cũ và ghi điều cần bổ sung. KTV cập nhật báo cáo, kiểm thử lại nếu thiết bị hoặc cấu hình đổi rồi gửi revision mới.

##### Luồng thay thế 20.3 · Thiếu thiết bị, hẹn quay lại (B9.9)

1. KTV mở **Sự cố và dự phòng**, lọc theo Zone và chọn thiết bị thực tế. Thẻ hiển thị ảnh danh mục nếu có, tên, SKU, serial, vị trí đã xác nhận và trạng thái kiểm tra. KTV mô tả lỗi rồi lưu sửa tại chỗ, thay spare đã được duyệt cùng SKU hoặc ghi chưa xử lý. Ảnh sự cố có thể đính kèm. Sau sửa hoặc thay, KTV cập nhật vị trí/cấu hình cần thiết và kiểm thử lại. Lịch sử lưu từng lần thử và liên kết serial cũ với serial thay.
2. KTV thống nhất giờ quay lại với khách rồi gửi báo cáo chưa hoàn thành cùng lý do và ảnh hiện trường. Backend lưu kết quả theo Zone, SKU và dòng phương án. Số lượng cần cấp bằng số được duyệt trừ số thiết bị đã xác nhận lắp đặt còn giữ tại Farm và không bị báo lỗi, tối thiểu bằng 0. Ví dụ phương án có 5 cảm biến, 3 đã lắp và spare thay thành công 1 vị trí thì còn cần cấp 1. Serial hỏng, đã tháo, chưa lắp hoặc đã trả HQ không được tính là đang giữ tại Farm. Thiết bị đã lắp chưa có kết quả đạt vẫn được giữ lại để kiểm thử lại; chỉ yêu cầu thay khi KTV đã kiểm tra và báo lỗi serial cần thay.
3. Admin kiểm báo cáo, lịch sử kiểm thử và số cần lắp. Khi duyệt, lịch vẫn dùng KTV cũ và đúng giờ hẹn trên báo cáo. Backend kiểm tra lịch bận, giới hạn công tác trong ngày và các khung giờ chuẩn bị, di chuyển, thực hiện, về HQ. Chuyến trước phải xác nhận về HQ. Nếu không thể dùng giờ đã thống nhất, Admin yêu cầu KTV xác nhận lại với khách. Báo cáo và giờ đề xuất trước đó vẫn lưu theo revision.
4. Khối lượng bắt buộc lấy từ báo cáo đã duyệt. KTV có thể đề nghị spare theo SKU, số lượng và lý do. Admin duyệt cả phiếu số lượng nếu kho đủ. Đến giờ được nhận tại HQ, KTV ghi serial thực tế và gửi phiếu để Admin duyệt lần hai. Chỉ serial được cấp cho chuyến mới dùng được. Backend kiểm tra kho và lịch trước lúc xuất phát.
5. KTV lắp phần còn thiếu, cập nhật cấu hình liên quan rồi kiểm thử lại toàn Farm trước khi gửi báo cáo hoàn thành. Có thể mở thêm chuyến khi vẫn chưa đạt. Admin duyệt báo cáo hoàn thành, FarmOwner nghiệm thu điện tử và tiếp tục thanh toán/kích hoạt theo luồng hợp đồng hiện hành.
6. Khi về HQ, KTV đối chiếu số serial giữ tại Farm, trả tốt, hỏng hoặc thiếu. Serial thiếu giữ ngoài danh sách cấp chuyến tiếp theo cho đến khi xử lý thực tế. Serial hỏng không chuyển khả dụng. Bút toán hoàn kho phát sinh theo serial đã bàn giao hợp lệ.

##### Luồng ngoại lệ 20.3 · Khách mở bản chưa duyệt

Không hiển thị kết quả nội bộ khi chưa đủ quyền. Chỉ mời khách theo bản đã duyệt và đủ điều kiện, tham chiếu đúng nhiệm vụ.

##### Điểm xử lý bổ sung · Trả báo cáo mất hiệu lực và nghiệm thu lại

Chỉ mở đợt thanh toán còn lại theo phiên bản nghiệm thu hợp lệ. [Chi tiết MF01-UC-019](#uc-019).

##### Kết quả và bàn giao

**Điểm vào và thao tác.** KTV gửi báo cáo có bằng chứng vị trí, cấu hình, test và sự cố. Admin kiểm rồi duyệt; Owner chỉ xem bản đã duyệt để nghiệm thu.

**Dữ liệu, trạng thái và bàn giao.** Lưu revision và basis test. Có thể gửi và duyệt khi KTV đang về, độc lập bước 19. Khi Owner nghiệm thu hợp lệ, chuyển xử lý số dư.

**Lưu ý xử lý.** Admin trả sửa hoặc Owner phản ánh có lý do. Thay cấu hình/serial cần test lại; nghiệm thu không mặc định chứa xác nhận đủ tiền.

**Điểm tiếp theo.** Bước 21. Tra cứu [MF01-UC-019](#uc-019).


#### Tóm tắt bàn giao trong Use Case

1. KTV gửi bản báo cáo có phiên bản; Backend kiểm checklist và test toàn Farm trên cấu hình hiện hành.
2. Admin xem và duyệt kể cả KTV đang về nếu đủ điều kiện.
3. FarmOwner xem bản đã duyệt rồi nghiệm thu.

#### MF01-UC-019-A01 · Luồng thay thế

Admin trả bổ sung/khắc phục có lý do; khách từ chối có lý do và Admin xử lý theo luồng phản ánh.

**Sai lệch source cần xử lý.** Luồng MF01 sau đặt cọc đi từ KTV gửi báo cáo đến Admin duyệt rồi khách nghiệm thu. Nhánh ngoài luồng hồ sơ đã thanh toán vẫn kiểm OWNER_CONFIRMED trước khi Admin duyệt trong InstallationReportRepository và InstallationReports.jsx. Cần xác định phạm vi hồ sơ phải chuyển sang luồng hiện hành trước khi sửa.

#### MF01-UC-019-E01 · Luồng ngoại lệ

- **Kết quả thử đã cũ do đổi cấu hình hoặc thiết bị.** Thử lại trước khi gửi đủ điều kiện.
- **Admin chưa duyệt.** Owner chưa thấy nội dung kết quả nội bộ; KTV/Admin tiếp tục xử lý báo cáo.

#### MF01-BR-019 · Quy tắc và chuyển trạng thái

Nghiệm thu khác kích hoạt; nếu còn tiền thì chờ xác nhận đợt 2.

| Trước | Sự kiện và tác nhân | Sau và tác động |
|---|---|---|
| Có báo cáo thực địa và kết quả kiểm thử hợp lệ | KTV/Admin/FarmOwner thực hiện luồng và thỏa kiểm tra | AWAITING_CUSTOMER_ACCEPTANCE → quyết định nghiệm thu hoặc phản ánh |

**Ví dụ** Khách từ chối vì Zone C sai vị trí, KTV phải xử lý và kiểm lại.

**Tham chiếu** `InstallationFieldRepository.Acceptance.cs`, Frontend `installation-jobs/:jobId/acceptance`, [API](../api/API.md), [database](../architecture/DATABASE.md), [quy tắc](BUSINESS_RULES.md), [ma trận kiểm thử](#ma-tran-truy-vet).

#### Xử lý và đối chiếu bổ sung · Trả báo cáo mất hiệu lực và nghiệm thu lại

Nếu cấu hình đổi khiến kết quả kiểm thử mất hiệu lực hoặc còn sai lệch ảnh hưởng phạm vi, Admin trả báo cáo kèm lý do. KTV xử lý rồi gửi lại. Owner dùng báo cáo đã duyệt hiện hành; nếu từ chối, chuyển điều chỉnh và nghiệm thu lại trước thanh toán. Báo cáo chưa hoàn thành ghi lý do và lịch dự kiến quay lại.

**Căn cứ kiểm tra source.** InstallationFieldRepository.Reports/Acceptance; InstallationReport và InstallationAcceptance; InstallationReportsController, InstallationAcceptanceController; InstallationReportForm.jsx, InstallationAcceptancePage.jsx; installation-reports.test.jsx, installation-acceptance.test.jsx, PaidInstallationWorkflowTests.cs.

<a id="uc-020"></a>

### MF01-UC-020 · Trả spare và thiết bị lỗi

**Phân loại** IMPLEMENTED\
**Tác nhân chính và phối hợp** KTV/Admin\
**Mục đích, trigger và tiền điều kiện** KTV xác nhận về trụ sở.\
**Dữ liệu đầu vào** Danh sách serial xuất và trạng thái thực thu.\
**Kết quả và điều kiện kết thúc** Spare tốt → Available; lỗi → chờ kiểm tra theo bản ghi kho.

<a id="buoc-19"></a>

#### Bước 19 · Về trụ sở và hoàn trả

**Bối cảnh, đối tượng và điều kiện bắt đầu.** KTV đã trở về trụ sở và kiểm kê thực thu.

##### Thông tin đầu vào

Danh sách serial xuất từ nhiệm vụ, condition good/damaged/missing, lý do khi hỏng mới, expectedRevision.

**Điều kiện manifest khi xác nhận về.** expectedRevision lấy từ bản đang xem. Mỗi dòng có serialId và condition good, damaged hoặc missing, lý do cần ghi cho hỏng mới. Các serial thuộc phạm vi hoàn trả được Backend cung cấp. Với client cũ bỏ manifest, Backend ghi nhận serial còn tồn đọng, giữ ngoài khả dụng. Sau kiểm tra đạt, Admin dùng inspectionPassed và kết quả bằng văn bản để mở lại serial lỗi đủ điều kiện.

##### Trình tự thao tác

1. KTV mở mốc về trụ sở.
2. KTV khai tình trạng từng serial cần trả. Sau kiểm tra thực tế, có thể đánh dấu cùng lúc các dòng chưa chọn đủ điều kiện trả tốt. Không ghi đè dòng đã chọn, thiết bị đã báo lỗi hoặc thiết bị còn ở Farm. Kiểm tra lại trước khi xác nhận, thao tác đánh dấu chưa gửi dữ liệu.
3. Backend kiểm cả manifest và revision.
4. Backend ghi về trụ sở và xử lý tồn trong cùng transaction.
5. Admin kiểm tra thiết bị hỏng trước khi mở khả dụng.

##### Luồng thay thế 19.1 · Spare đã lắp

Giữ trạng thái tại Farm, không kê vào serial trả kho.

##### Luồng ngoại lệ 19.1 · Manifest sai hoặc stale

Backend trả lỗi, chưa hoàn một phần; KTV tải lại và sửa.

##### Luồng ngoại lệ 19.2 · Đồ lỗi chưa đạt kiểm tra

Giữ ngoài kho khả dụng dù đã thực thu.

##### Luồng ngoại lệ 19.3 · Serial thiếu hoặc còn ở Farm

Serial thiếu không hoàn khả dụng. Serial thực sự đã lắp giữ ở phạm vi Farm và không xử lý như spare chưa dùng.

##### Luồng ngoại lệ 19.4 · Gửi lại mốc về đã ghi

Mốc lặp hoặc revision cũ bị từ chối. KTV tải lại lịch sử; không tăng tồn lại.

##### Điểm xử lý bổ sung · Kiểm đủ serial khi về trụ sở

Xác nhận về trụ sở là mốc đối chiếu hoàn hàng. Duyệt báo cáo không thay thao tác này. [Chi tiết MF01-UC-020](#uc-020).

##### Kết quả và bàn giao

**Điểm vào và thao tác.** KTV xác nhận về và kê các serial thực thu theo good, damaged hoặc missing.

**Dữ liệu, trạng thái và bàn giao.** Transaction ghi mốc về và hoàn kho đúng điều kiện. Spare tốt chưa dùng về khả dụng; lỗi chờ kiểm tra; đã lắp hoặc thiếu vẫn ngoài tồn khả dụng.

**Lưu ý xử lý.** Manifest sai bị từ chối cả lượt. Gửi lại mốc đã xử lý không tăng kho lần nữa. Admin kiểm tra đạt trước khi mở thiết bị hỏng về khả dụng.

**Điểm tiếp theo.** Bước 23 nếu đã kích hoạt, hoặc đóng công tác nếu hồ sơ còn chờ. Tra cứu [MF01-UC-020](#uc-020).

#### Tóm tắt bàn giao trong Use Case

1. KTV đối chiếu serial về.
2. Transaction mốc về xử lý spare tốt về khả dụng, đồ lỗi lưu chờ kiểm tra, đồ chưa thu giữ ngoài kho khả dụng.
3. Admin kiểm tra đồ lỗi trước khi cho khả dụng.

#### MF01-UC-020-A01 · Luồng thay thế

Spare đã lắp giữ ngoài danh sách trả như thiết bị tại Farm; thiết bị thất lạc lưu ngoại lệ.

#### MF01-UC-020-E01 · Luồng ngoại lệ

- **Xác nhận lặp.** Hệ thống giữ kết quả lần trước, không tăng tồn lần nữa.
- **Serial chưa thực thu.** Giữ trạng thái chưa hoàn; KTV đối chiếu danh sách.
- **Serial chưa kiểm tra.** Chưa đưa vào tồn khả dụng; hoàn tất kiểm tra tình trạng.

#### MF01-BR-020 · Quy tắc và chuyển trạng thái

Báo cáo hoặc Admin duyệt báo cáo không trả kho; giữ lịch sử serial.

| Trước | Sự kiện và tác nhân | Sau và tác động |
|---|---|---|
| KTV xác nhận về trụ sở | KTV/Admin thực hiện luồng và thỏa kiểm tra | Spare tốt → Available; lỗi → chờ kiểm tra theo bản ghi kho |

**Ví dụ** 7 serial xuất, 5 lắp và 2 về; chỉ serial tốt thực thu tăng khả dụng.

**Tham chiếu** `InstallationFieldRepository.cs`, Frontend `installation-jobs/:jobId`, [API](../api/API.md), [database](../architecture/DATABASE.md), [quy tắc](BUSINESS_RULES.md), [ma trận kiểm thử](#ma-tran-truy-vet).

<a id="chuong-4"></a>

#### Xử lý và đối chiếu bổ sung · Kiểm đủ serial khi về trụ sở

KTV xác nhận tình trạng từng serial trong danh sách mang về. Nếu thiếu thông tin serial, hoàn tất đối chiếu trước khi xác nhận. Khi đủ điều kiện hoàn về kho, phân biệt spare dư với thiết bị lỗi; trường hợp thiếu/lỗi giữ dấu vết, tránh đưa nhầm vào tồn khả dụng. Báo cáo nghiệp vụ có thể xử lý độc lập.

**Căn cứ kiểm tra source.** InstallationFieldRepository.Devices; InstallationDeviceAllocation và InventoryDevice; InstallationDevicesController; InstallationFieldWork.jsx; PaidInstallationWorkflowTests.cs, installation-device-allocation.test.jsx.

## Kích hoạt, quyền thuê và vận hành

<a id="uc-021"></a>

### MF01-UC-021 · Đợt 2, kích hoạt và hủy trước kích hoạt

**Phân loại** IMPLEMENTED\
**Tác nhân chính và phối hợp** FarmOwner/Admin/PayOS/Worker\
**Mục đích, trigger và tiền điều kiện** Nghiệm thu hợp lệ và hợp đồng đã ký.\
**Dữ liệu đầu vào** Số dư snapshot, giao dịch, điều kiện cấu hình và lý do hủy.\
**Kết quả và điều kiện kết thúc** Checkout PENDING → SUCCEEDED/EXPIRED; ký chưa kích hoạt → kích hoạt hoặc hủy chờ thu hồi.

<a id="buoc-21"></a>

#### Bước 21 · Thanh toán phần còn lại

**Bối cảnh, đối tượng và điều kiện bắt đầu.** Owner đã nghiệm thu hợp lệ và hồ sơ có số dư theo snapshot.

##### Thông tin đầu vào

Số dư, phiên bản hợp đồng, giao dịch và thời hạn từ hồ sơ; lý do và kết quả liên hệ do Admin nhập nếu xử lý hủy.

##### Trình tự thao tác

1. Backend đọc số dư đã chốt.
2. Nếu dương, reserve và mở checkout sau commit nghiệm thu.
3. Owner nhận link và thanh toán.
4. Backend đối soát bằng chứng.
5. Đã xác nhận đủ thì chuyển kích hoạt.

##### Luồng thay thế 21.1 · Số dư bằng 0

Không tạo order, thử kích hoạt khi đủ các điều kiện khác.

##### Luồng ngoại lệ 21.1 · PayOS chưa rõ

Giữ hồ sơ chờ, không cấp lại hoặc hủy trước đối soát.

##### Luồng ngoại lệ 21.2 · Link quá hạn chưa trả

Thông báo Admin, duy trì hợp đồng chờ quyết định.

##### Luồng ngoại lệ 21.3 · Link lỗi hoặc chưa chắc kết quả

Khi lập giao dịch số dư, nếu mã đơn đã có trong PostgreSQL, Backend thử mã khác tối đa ba lần trước khi gọi PayOS. Giao dịch trùng mã không tạo link hay thay đổi khoản phải thu. Ca `B942_cancels_expired_signed_rental_and_preserves_retrieval_inventory` kiểm tra cấp lại link khi toàn bộ mã của cùng một mili giây đã được sử dụng. TESTED ngày 09/12/2026 trên PostgreSQL tạm, PayOS giả lập và TestMailbox.

Giữ nghiệm thu, báo Admin mở chi tiết hợp đồng. Admin khôi phục cấu hình hoặc đối soát ngay order đã reserve. Chưa có link thì chưa nhắc hạn.

##### Luồng ngoại lệ 21.4 · Nhắc và hết hạn

Worker dùng hạn thực tế của attempt để nhắc Admin trước 12 giờ và đối soát khi hết hạn. Ghi marker theo attempt. Nếu provider chưa trả kết luận, báo cần đối soát. Hợp đồng đã ký giữ nguyên và chưa mở quyền.

##### Luồng ngoại lệ 21.5 · Khách tiếp tục

Admin đối soát xác nhận link cũ không còn khả năng thu và chưa thanh toán rồi cấp lại. Link mới có chu kỳ riêng. Không thu thêm cọc và không xuất kho lần nữa.

##### Luồng ngoại lệ 21.6 · Khách từ chối sau khi link hết hạn

Admin chọn DECLINED và ghi lý do. Chỉ hủy trước kích hoạt sau khi xác minh các lượt inactive và chưa trả. Giữ PDF, lưu yêu cầu thu hồi và căn cứ tài chính theo bản đã ký.

##### Luồng ngoại lệ 21.7 · Không liên hệ được sau khi link hết hạn

Admin ghi UNREACHABLE và lý do. Áp cùng kiểm tra đối soát trước khi hủy. Nếu chưa xác minh được, giữ hợp đồng chờ, chưa sinh yêu cầu thu hồi.

##### Điểm xử lý bổ sung · Hết hạn, số dư bằng 0 và hủy có đối soát

Chỉ kích hoạt từ điều kiện đã kiểm tra. Link hết hạn chuyển Admin xử lý, không tự hủy. [Chi tiết MF01-UC-021](#uc-021).

##### Kết quả và bàn giao

**Điểm vào và thao tác.** Owner nghiệm thu. Nếu số dư snapshot dương, hệ thống tự tạo link và email. Admin quản lý nhắc hạn, đối soát và cấp lại.

**Dữ liệu, trạng thái và bàn giao.** Xác nhận đúng khoản tiền là đầu vào kích hoạt. Số dư 0 chuyển kiểm điều kiện kích hoạt trực tiếp. Người dùng mở chi tiết hợp đồng từ thông báo.

**Lưu ý xử lý.** Lỗi tạo, hết hạn và đối soát xử lý theo nhánh riêng. Chưa trả đủ không kích hoạt, hết hạn link không tự hủy.

**Điểm tiếp theo.** Bước 22 hoặc 28 khi Admin hủy hợp lệ. Tra cứu [MF01-UC-021](#uc-021).


<a id="buoc-28"></a>

#### Bước 28 · Kết thúc hoặc hủy

**Bối cảnh, đối tượng và điều kiện bắt đầu.** Zone hết hạn hoặc có đề nghị hủy hợp đồng đã ký trước kích hoạt.

##### Thông tin đầu vào

Mốc thuê hoặc giao dịch, trạng thái hợp đồng, DECLINED/UNREACHABLE và lý do theo nhánh hủy.

##### Trình tự thao tác

1. Admin mở hồ sơ.
2. Đối chiếu phạm vi hết hạn hoặc tình trạng ký chưa kích hoạt.
3. Với hủy, xác minh PayOS trước khi xác nhận.
4. Ghi kết quả và tập serial cần thu hồi.
5. Chuyển xử lý thu hồi đủ phạm vi.

##### Luồng thay thế 28.1 · Một Zone hết hạn

Xử lý Zone đó, giữ quyền các Zone còn hiệu lực.

##### Luồng ngoại lệ 28.1 · Đã thu tiền hoặc chưa đối soát

Chặn hủy theo diện chưa trả; giữ chứng từ và xử lý tài chính.

##### Kết quả và bàn giao

**Điểm vào và thao tác.** Hết hạn theo Zone/Farm hoặc Admin xử lý hợp đồng đã ký chưa kích hoạt quá hạn đợt 2.

**Dữ liệu, trạng thái và bàn giao.** Hủy trước kích hoạt chỉ khi đủ đối soát và lý do. Lưu CANCELLED_AWAITING_RETRIEVAL, snapshot serial và căn cứ tài chính. Chuyển bước 29.

**Lưu ý xử lý.** Đã thu tiền hoặc provider chưa xác định chặn hủy theo nhánh này. Thu muộn sau hủy là ngoại lệ tài chính, không mở lại quyền tự động.

**Điểm tiếp theo.** Bước 29. Tra cứu [MF01-UC-021](#uc-021), [MF01-UC-027](#uc-027).

#### Tóm tắt bàn giao trong Use Case

1. Khi nghiệm thu, Backend tự tạo checkout đợt 2 và email; xác minh trả đủ rồi kích hoạt quyền, ghi ngày thuê thực tế.
2. Số dư 0 tự kích hoạt nếu đủ điều kiện.
3. Không xuất kho lại hay đổi PDF.

#### MF01-UC-021-A01 · Luồng thay thế

Hết 48 giờ Admin liên hệ, đối soát rồi cấp lại link nếu khách tiếp tục. Từ chối/không liên hệ được có thể hủy có lý do nếu đủ điều kiện.

#### MF01-UC-021-E01 · Luồng ngoại lệ

- **Tạo link lỗi.** Báo Admin ngay. Lượt chưa có link không có nhắc hạn.
- **Đã thu đủ nhưng kích hoạt lỗi.** Giữ chứng từ đã trả; khôi phục kích hoạt sau khi kiểm tra nguyên nhân, không yêu cầu trả lần nữa.
- **Thu muộn sau hủy.** Chuyển đối soát và xử lý tài chính. Giữ hợp đồng đã ký, chưa tự hoàn hoặc kích hoạt lại.

#### MF01-BR-021 · Quy tắc và chuyển trạng thái

Điều khoản không hoàn tiền cọc và phí CropFlex đã thu (nếu có) áp dụng theo PDF/phiên bản điều khoản đã ký; bản cũ không hồi tố, tài chính xử lý thủ công. Khi hủy chỉ tạo yêu cầu thu hồi serial.

| Trước | Sự kiện và tác nhân | Sau và tác động |
|---|---|---|
| Nghiệm thu hợp lệ và hợp đồng đã ký | FarmOwner/Admin/PayOS/Worker thực hiện luồng và thỏa kiểm tra | Checkout PENDING → SUCCEEDED/EXPIRED; ký chưa kích hoạt → kích hoạt hoặc hủy chờ thu hồi |

**Ví dụ** Cọc 3 triệu trên 10 triệu, nghiệm thu tạo checkout 7 triệu.

**Tham chiếu** `ElectronicRentalRepository.Payments.cs`, Frontend `rental-contracts/electronic/:contractId`, [API](../api/API.md), [database](../architecture/DATABASE.md), [quy tắc](BUSINESS_RULES.md), [ma trận kiểm thử](#ma-tran-truy-vet).

#### Xử lý và đối chiếu bổ sung · Hết hạn, số dư bằng 0 và hủy có đối soát

- Nếu còn phải trả, tạo link từ snapshot. Lỗi tạo link báo Admin; chỉ nhắc trước 12 giờ khi có link hiện hành. Hết hiệu lực thì đối soát rồi mới quyết định cấp lại hoặc hủy, giữ lịch sử từng lần.
- Nếu số dư bằng 0, kiểm tra nghiệm thu, hợp đồng và các điều kiện kích hoạt; không khởi tạo checkout 0 đồng.
- Nếu PayOS báo đã thu hoặc trạng thái còn mơ hồ, chặn cấp lại và hủy như khoản chưa trả. Nếu đủ điều kiện hủy, ghi kết quả liên hệ và lý do, giữ bản ký và lập yêu cầu thu hồi. Quyền lợi CropFlex chưa kích hoạt. Nếu hợp đồng khách đã ký có điều khoản tương ứng, không hoàn tiền cọc và phí CropFlex đã thanh toán khi khách không thanh toán phần còn lại. Nếu bản ký thiếu căn cứ tương ứng, chuyển xử lý tài chính thủ công và giữ nguyên PDF đã ký.

**Căn cứ kiểm tra source.** ElectronicRentalRepository.Payments/Activation/Cancellation; PayOsTransactionConfiguration và ElectronicRentalConfiguration; ElectronicRentalsController (/api/electronic-rentals); ElectronicRentals.jsx; PaidInstallationWorkflowTests.cs, rental-contracts.test.jsx.

<a id="uc-022"></a>

### MF01-UC-022 · Quyền thuê và quyền lợi UAV/video

**Phân loại** PARTIALLY_IMPLEMENTED\
**Tác nhân chính và phối hợp** FarmOwner/MF02\
**Mục đích, trigger và tiền điều kiện** Thuê đã kích hoạt.\
**Dữ liệu đầu vào** Kỳ từng Zone, phạm vi thiết bị và mốc Farm.\
**Kết quả và điều kiện kết thúc** Zone hết hiệu lực → chặn thu mới theo scope; hợp đồng và lịch sử giữ.

<a id="buoc-22"></a>

#### Bước 22 · Kích hoạt và mở quyền

**Bối cảnh, đối tượng và điều kiện bắt đầu.** Nghiệm thu và đủ tiền hoặc số dư 0, còn đủ điều kiện kỹ thuật.

##### Thông tin đầu vào

Bản ký, nghiệm thu, thiết bị và mốc tài chính lấy từ hồ sơ.

##### Trình tự thao tác

1. Backend đọc cơ sở ký và nghiệm thu.
2. Backend đối chiếu thanh toán và phạm vi thiết bị.
3. Backend ghi mốc thuê và quyền đủ điều kiện.
4. Owner mở hợp đồng và đọc ngày hiệu lực.

##### Luồng thay thế 22.1 · Kích hoạt với số dư 0

Đi đường kiểm điều kiện trực tiếp, giữ hợp đồng đã ký.

##### Luồng ngoại lệ 22.1 · Tiền đã xác minh nhưng chưa đủ điều kiện kích hoạt

Giữ trạng thái đã trả và bằng chứng, khắc phục blocker rồi xử lý lại kích hoạt.

##### Luồng ngoại lệ 22.2 · Đã thanh toán nhưng kích hoạt thất bại

Backend giữ chứng từ xác minh thanh toán. Người xử lý mở hồ sơ và khắc phục điều kiện kích hoạt trước khi thử lại, không tạo thêm khoản thu. Phần khả năng vận hành thiết bị cấp Farm vẫn chịu guard.

##### Điểm xử lý bổ sung · Quyền sử dụng và mốc video

Farm rental guard vẫn đóng. Quyền thuê trong Backend và khả năng cung cấp video thực tế có mức xác minh khác nhau. [Chi tiết MF01-UC-022](#uc-022).

##### Kết quả và bàn giao

**Điểm vào và thao tác.** Backend kiểm nghiệm thu, thanh toán đủ hoặc số dư 0, cùng các điều kiện thiết bị và kết quả hiện hành.

**Dữ liệu, trạng thái và bàn giao.** Lưu mốc bắt đầu/kết thúc thực tế và cấp quyền theo Farm/Zone. PDF đã ký giữ nguyên. Kho không xuất lần nữa.

**Lưu ý xử lý.** Đã trả nhưng kích hoạt lỗi: giữ chứng từ, xử lý lại kích hoạt, không thu lần nữa. Guard Farm vẫn đóng đối với luồng chưa cho phép.

**Điểm tiếp theo.** Bước 23. Tra cứu [MF01-UC-021](#uc-021), [MF01-UC-022](#uc-022).


<a id="buoc-23"></a>

#### Bước 23 · Vận hành trong kỳ thuê

**Bối cảnh, đối tượng và điều kiện bắt đầu.** Hợp đồng đang có hiệu lực ở phạm vi được cấp.

##### Thông tin đầu vào

Farm/Zone, assignment, hạn thuê, quyền tài khoản và dấu thời gian thu dữ liệu lấy theo hệ thống.

##### Trình tự thao tác

1. Owner mở Farm/Zone trong kỳ thuê.
2. Backend kiểm quyền hiện hành.
3. Thiết bị thu theo assignment.
4. Backend kiểm quyền đọc lịch sử theo thời điểm và chủ.
5. Khi một Zone hết kỳ, cắt quyền thu mới của phạm vi đó.

##### Luồng thay thế 23.1 · Một Zone hết hạn

Các Zone khác còn hiệu lực tiếp tục, dùng mốc riêng.

##### Luồng ngoại lệ 23.1 · Đổi chủ hoặc chuyển serial

Không chuyển quyền đọc lịch sử cũ, hệ thống kiểm theo snapshot.

##### Luồng ngoại lệ 23.2 · Mất phản hồi thiết bị

Xử lý sự cố qua service, không tự cắt quyền thuê các thiết bị khác.

##### Luồng thay thế 23.2 · Gửi muộn số đo thu trước hạn

Chỉ nhận khi offline grant, thời điểm quan sát và assignment còn chứng minh được phép thu ở thời điểm đó. Trùng bản ghi được xử lý theo khóa đồng bộ.

##### Luồng ngoại lệ 23.3 · Thu mới sau mốc Zone hết hạn

Assignment và mốc thuê chặn quyền thu mới của Zone; dữ liệu lịch sử giữ theo quyền chủ cũ. Các Zone đang hiệu lực tiếp tục.

##### Điểm xử lý bổ sung · Bảo trì thất bại, báo cáo sai revision và thay thiết bị

Chuyển MF03 khi phát sinh sự cố; giữ đúng phạm vi quyền của mỗi thiết bị. [Chi tiết MF01-UC-028](#uc-028).

##### Kết quả và bàn giao

**Điểm vào và thao tác.** Owner truy cập Farm/Zone đang thuê. Assignment và quyền theo thời điểm chi phối thu dữ liệu, UAV và truy cập lịch sử.

**Dữ liệu, trạng thái và bàn giao.** Mỗi Zone có kỳ riêng; khi một Zone hết hạn, các Zone khác tiếp tục. Video theo điều khoản 7 ngày/21 lượt; triển khai phần cứng theo MF02.

**Lưu ý xử lý.** Sự cố sensor được xử lý riêng với quyền thuê. Lưu lịch sử đúng chủ. Tiện ích video/Google Drive còn phần cần kiểm chứng.

**Điểm tiếp theo.** Bước 24–27 khi có nhu cầu, hoặc 28 khi hết kỳ. Tra cứu [MF01-UC-022](#uc-022), [MF01-UC-028](#uc-028), [MF01-UC-029](#uc-029).

#### Tóm tắt bàn giao trong Use Case

1. Backend cấp quyền theo assignment và mốc thuê; Zone hết hạn dừng dữ liệu mới của Zone, các Zone khác tiếp tục.
2. Farm lấy kỳ dài nhất theo thiết kế.
3. Giữ lịch sử theo quyền thời điểm thu và chủ thuê.

#### MF01-UC-022-A01 · Luồng thay thế

Có thuê bổ sung, chuyển cây hoặc gia hạn mà không reset quyền lợi video. Từ ngày 8, bay định kỳ chỉ thu dữ liệu; video thêm dùng chuyến trả phí.

#### MF01-UC-022-E01 · Luồng ngoại lệ

- **Thiết bị chuyển chủ.** Quyền dữ liệu lịch sử không chuyển theo thiết bị.
- **Thiếu quyền thuê hoặc liên kết người dùng–Farm.** Từ chối truy cập; kiểm lại hồ sơ quyền.
- **Lịch bay và lưu trữ video thật.** Tiếp tục MF02 theo handover, chưa xác nhận khả năng vận hành.

#### MF01-BR-022 · Quy tắc và chuyển trạng thái

Lịch thu thập định kỳ đã chốt vào 08:00, 12:00 và 16:00 giờ Việt Nam. Quay tổng quan miễn phí trong 7 ngày đầu, tối đa 21 video/Farm. Lưu video miễn phí 30 ngày và video trả phí 90 ngày; xóa file hết hạn bảo toàn lịch sử. Bộ lập lịch, thực thi UAV và tích hợp lưu trữ video thuộc B10/MF02. Điều 11 của V3.0 ghi lịch dự kiến và quyền ghi hình khi có trong phương án xác nhận. Cấu hình hiện hành giữ video mặc định 30 ngày từ lúc tải lên. Mốc 90 ngày của video trả phí cần báo giá xác nhận và phương án lưu trữ tương ứng.

| Trước | Sự kiện và tác nhân | Sau và tác động |
|---|---|---|
| Thuê đã kích hoạt | FarmOwner/MF02 thực hiện luồng và thỏa kiểm tra | Zone hết hiệu lực → chặn thu mới theo scope; hợp đồng và lịch sử giữ |

**Ví dụ** A hết 3 tháng, B/C còn 6/9 tháng và thiết bị chung chưa thu hồi.

**Tham chiếu** `ElectronicRentalRepository.Activation.cs`, Frontend `rental-contracts`, [API](../api/API.md), [database](../architecture/DATABASE.md), [quy tắc](BUSINESS_RULES.md), [ma trận kiểm thử](#ma-tran-truy-vet).

#### Xử lý và đối chiếu bổ sung · Quyền sử dụng và mốc video

Kích hoạt áp dụng theo phạm vi hợp đồng đã nghiệm thu và thanh toán. Kỳ thuê của từng Zone theo snapshot, mốc Farm lấy kỳ dài nhất khi mô hình phạm vi cho phép. Quyền thử trước activation tách khỏi dữ liệu vận hành. Bảy ngày miễn phí video bắt đầu theo mốc của Farm đã thống nhất và không đặt lại khi đổi hoặc gia hạn phạm vi. Tích hợp lưu trữ và giao nhận video MF02 cần kiểm chứng riêng.

**Căn cứ kiểm tra source.** ElectronicRentalRepository.Activation, RentalEntitlementRepository; RentalConfiguration; API quyền thuê; ElectronicRentals.jsx; RentalEntitlementTests.cs và dashboard-rentals.test.jsx; handover MF02.

<a id="uc-023"></a>

### MF01-UC-023 · Chuyển đổi cây trồng

**Cập nhật phạm vi · IMPLEMENTED.** Việc bán CropFlex đã kết thúc. Quy trình và công thức đăng ký bên dưới mô tả hồ sơ lịch sử. FarmOwner tiếp tục gửi yêu cầu chuyển đổi cây cho Zone đang thuê. Hạn mức chỉ được áp dụng cho quyền lợi đã thanh toán từ trước. Zone không có quyền này vẫn có thể chuyển đổi cây và thanh toán thiết bị hoặc công tác theo quyết toán.

**Phân loại** IMPLEMENTED / TESTED cho hai nhánh B9.5 Phase 2. UNVERIFIED trên phần cứng thật.\
**Tác nhân chính và phối hợp** FarmOwner/AE/Admin/KTV\
**Mục đích, trigger và tiền điều kiện** Farm/Zone hợp lệ, chính sách/gói được chụp.\
**Dữ liệu đầu vào** Phí gói, tỷ lệ hỗ trợ, hạn mức tiền, thay đổi thiết bị và kỳ còn lại.\
**Kết quả và điều kiện kết thúc** Báo giá chờ quyết định. Hồ sơ được chấp nhận có thể đến `Completed` sau quyết toán và các điều kiện nghiệm thu, xác nhận, thanh toán tương ứng. Trường hợp từ chối hoặc hết hạn đi theo luồng riêng.

<a id="buoc-26"></a>

#### Bước 26 · Chuyển đổi cây trồng

**Bối cảnh, đối tượng và điều kiện bắt đầu.** Owner đề nghị chuyển cây trên hồ sơ đủ điều kiện.

##### Thông tin đầu vào

Loại cây, thiết bị cần giữ/thay và tiền thuê. Hạn mức còn lại chỉ áp dụng cho Zone có quyền lợi lịch sử.

##### Trình tự thao tác

1. Owner gửi yêu cầu.
2. AE đề xuất xử lý từng nhóm thiết bị.
3. Admin kiểm giá, hạn và các lượt giữ.
4. Owner quyết định trên báo giá hiện hành.
5. Với phương án không cần công tác, Admin công bố kết quả theo báo giá đã chấp nhận. FarmOwner xác nhận đúng phiên bản/hash. Nếu phải trả 0 VNĐ, Backend ghi `Completed` và thời điểm hiệu lực, không tạo link PayOS. Khoản dương đã duyệt đi qua thanh toán riêng B9.5. Nhánh này không tạo công tác hoặc cấp serial.
6. Với phương án có công tác, Admin lập lịch MF01. KTV tiếp nhận việc, qua hai bước duyệt kho và điều kiện bàn giao thiết bị trước khi đi. KTV thực hiện, kiểm thử và nộp báo cáo. Admin duyệt báo cáo để FarmOwner nghiệm thu. KTV bàn giao thiết bị cần trả khi về trụ sở (HQ). Sau khi KTV về HQ và đủ điều kiện, Admin công bố quyết toán theo phạm vi đã chốt.
7. FarmOwner xác nhận quyết toán khi cần và thanh toán khoản dương qua PayOS `CROP_CONVERSION`. Với quyết toán đầu tiên có giá giữ nguyên và toàn bộ thiết bị được giữ lại, Backend có thể dùng xác nhận nghiệm thu đã lưu. Khi đủ điều kiện, Backend ghi `Completed`, cập nhật cây và quyền thiết bị, ghi `Consumed` cho hạn mức thực dùng và giải phóng phần giữ còn dư.

B9.5 Phase 2 thay thế ghi chú trước đây rằng nhánh có công tác còn chờ nối lịch, kho, nghiệm thu, quyết toán và thanh toán. Bằng chứng phần mềm nằm trong mục Đối chiếu của Bước 26.

##### Luồng thay thế 26.1 · Từ chối hoặc hết hạn báo giá

Xử lý lượt giữ đủ căn cứ, Admin lập lại hoặc kết thúc.

##### Luồng ngoại lệ 26.1 · Thiếu hạn mức

Không hứa hỗ trợ vượt trần; tính lại hoặc sửa phương án.

##### Luồng ngoại lệ 26.2 · Chênh lệch âm

Không tự tạo khoản hoàn; giữ snapshot để xử lý theo chính sách.

##### Kết quả và bàn giao

**Điểm vào và thao tác.** Owner yêu cầu chuyển trên hồ sơ đủ điều kiện. AE lập phương án giữ, chuyển, thay hoặc thêm thiết bị; Admin xem báo giá và mức hỗ trợ.

**Dữ liệu, trạng thái và bàn giao.** Giữ hàng và hạn mức theo báo giá hiện hành. Khi có công tác và Owner chấp nhận, hồ sơ tạo yêu cầu lắp đặt MF01 theo báo giá. Admin lập lịch, KTV nhận việc, gửi số lượng và serial để kho duyệt, thực hiện và nộp báo cáo. Admin duyệt để Owner nghiệm thu. Sau khi KTV về trụ sở, Admin chốt quyết toán theo báo cáo và phạm vi đã nghiệm thu.

**Khóa phương án sau xuất kho.** Backend khóa phương án từ khi Owner chấp nhận hoặc kho duyệt xuất serial cho công tác. Khi KTV đã nhận thiết bị, mọi yêu cầu sửa SKU hoặc số lượng vượt phạm vi bị từ chối. Phát hiện cần loại thiết bị khác không kích hoạt luồng đổi phương án thương mại, báo giá mới, điều chỉnh tiền cọc hoặc sửa hợp đồng thuê lần đầu đã ký. Trả serial không mở lại phương án.

**Thiết bị lỗi sau xuất kho.** KTV có thể sửa hoặc dùng serial dự phòng cùng SKU đã được duyệt xuất hợp lệ cho đúng công tác MF01. Spare hợp lệ không cần duyệt lại phương án thuê. KTV lưu sự cố, serial lỗi, cách xử lý, serial thay thế và kết quả kiểm thử lại. Nếu thiếu thiết bị, kiểm thử chưa đạt hoặc phát hiện Gateway đang phục vụ Zone khác còn quyền, KTV báo cáo chưa hoàn thành để Admin xử lý. Serial đã cấp được theo dõi đến khi KTV về HQ, bàn giao và kho kiểm tra. Áp dụng lịch hiện trường, hai bước duyệt kho và pickup gate tại [Bước 14–15](#buoc-14), xử lý sự cố tại [Bước 18](#buoc-18) và về HQ tại [Bước 19](#buoc-19).

**Truy xuất chứng từ từ hợp đồng điện tử.** Mục **Chuyển đổi cây trồng** dẫn đến hồ sơ B9.5 và PDF quyết toán theo phiên bản sau hoàn tất. Mục **Thuê bổ sung thiết bị** dẫn đến hồ sơ B9.6 và phiếu xác nhận theo phiên bản đã chốt, kèm SHA-256 nếu đã phát hành. PDF hợp đồng gốc đã ký được giữ nguyên.

**Nhánh đã chấp nhận.** Backend kiểm lại ngày hoàn thành dự kiến khi Owner chấp nhận. Hạn thực hiện là cuối ngày dự kiến theo giờ Việt Nam, chặn theo kỳ thuê. Với nhánh không có công tác, Admin công bố kết quả theo chi phí hợp lệ trên báo giá và Owner xác nhận. Với công tác, Owner nghiệm thu rồi xem quyết toán theo các kết quả thực tế trong phạm vi SKU và số lượng đã chấp nhận. Quyết toán lưu phiên bản/hash để xác nhận. Nếu số tiền dương, Owner thanh toán qua giao dịch riêng `CROP_CONVERSION`. Khoản 0 VNĐ đi qua xác nhận và lưu chứng từ. Việc cập nhật cây, hiệu lực serial, quyền thiết bị và CropFlex thực dùng diễn ra ở bước hoàn tất.

**Quá hạn.** Khi công tác chưa khởi hành, kho chưa bàn giao serial và giao dịch đã rõ, hồ sơ có thể đóng với lượt giữ được giải phóng. Nếu đã khởi hành, đã xuất serial hoặc còn giao dịch cần đối soát, hồ sơ chuyển `Exception`. Owner và Admin nhận thông báo. Serials đã cấp vẫn theo luồng trả kho của nhiệm vụ.

**Lưu ý xử lý.** Hết hạn, từ chối hay thiếu hạn mức: xử lý lượt giữ đúng trạng thái. Chênh âm không tự hoàn. Không lấy tỷ lệ CropFlex làm tỷ lệ cọc.

**Điểm tiếp theo.** Bước 23. Tra cứu [MF01-UC-023](#uc-023).

##### Công thức và snapshot CropFlex trong hồ sơ lịch sử

Migration `20261129173014_CropFlexPolicyVersions` khởi tạo chính sách `CROPFLEX-1`. Các giá trị dưới đây thuộc phiên bản seed. Báo giá và đăng ký lịch sử tiếp tục sử dụng snapshot đã lưu. API quản trị chính sách đã được rút.

| Gói | Tỷ lệ phí trên tiền thuê Zone | Tỷ lệ hỗ trợ | Hạn mức ban đầu |
| --- | ---: | ---: | ---: |
| Basic | 5% | 20% | 2 × phí gói |
| Standard | 10% | 50% | 3 × phí gói |
| Premium | 15% | 100% | 3 × phí gói |

1. Phí gói bằng tiền thuê Zone nhân tỷ lệ phí, làm tròn đến đồng theo quy tắc điểm giữa ra xa 0. Phí gói được thanh toán toàn bộ trong lần đầu. Tiền thuê thiết bị là cơ sở tính cọc.
2. Chi phí chuyển đổi đủ điều kiện bằng chênh lệch tiền thuê dương cộng phí di chuyển một chiều và phí kỹ thuật. Nếu tiền thuê mới thấp hơn tiền thuê cũ thì phần chênh lệch tính bằng 0.
3. Tiền hỗ trợ là giá trị nhỏ hơn giữa hạn mức còn lại và kết quả nhân chi phí đủ điều kiện với tỷ lệ hỗ trợ rồi làm tròn. Khách trả chi phí đủ điều kiện trừ tiền hỗ trợ. Hạn mức sau sử dụng giảm đúng tiền hỗ trợ.
4. Ví dụ tiền thuê Zone 10.000.000 đồng. Basic thu 500.000 đồng, hạn mức 1.000.000 đồng. Standard thu 1.000.000 đồng, hạn mức 3.000.000 đồng. Premium thu 1.500.000 đồng, hạn mức 4.500.000 đồng. Với Standard còn 800.000 đồng hạn mức và chi phí đủ điều kiện 2.000.000 đồng, hỗ trợ 800.000 đồng và khách trả 1.200.000 đồng.

##### Luồng thay thế 26.2 · Khách từ chối báo giá

1. Owner chọn không còn nhu cầu, chi phí, thiết bị hoặc lý do khác và nhập giải thích tối đa 2.000 ký tự.
2. Backend kiểm tra chủ sở hữu, phiên bản, hash và thời hạn. Gửi lại đúng quyết định cùng nội dung từ cùng Owner được xử lý idempotent.
3. Hồ sơ chuyển `EstimateDeclined`. Hệ thống đóng báo giá, giải phóng giữ kho và hạn mức tạm đủ điều kiện, giữ lịch sử và gửi thông báo cho Admin dẫn tới hồ sơ.
4. Admin có thể yêu cầu tư vấn lại bằng ghi chú và phiên bản hiện hành. Hệ thống chuyển `Reconsulting`, đưa tư vấn về `NEEDS_REASSIGNMENT`, bỏ phân công hiện tại, lưu AE trước đó dưới dạng ưu tiên và ghi lịch sử.

##### Luồng ngoại lệ 26.3 · Hết hạn trước khi khách phản hồi

Hệ thống đóng báo giá, giải phóng các lượt giữ đủ điều kiện, chuyển `EstimateExpired` và thông báo Owner. Nếu lập lại báo giá, kiểm tra lại kho, hạn mức và điều kiện thuê.

##### Luồng ngoại lệ 26.4 · Khách dùng phiên bản cũ hoặc hash sai

Backend chặn thao tác. Khách tải lại báo giá để đối chiếu trước khi gửi quyết định mới. Quyết định đã lưu được giữ nguyên.

##### Luồng ngoại lệ 26.5 · Đang công tác khảo sát khi Admin yêu cầu tư vấn lại

Backend chặn phân công lại nếu chuyến đang đi, đang khảo sát, chờ về hoặc đang về. Admin kiểm tra trạng thái chuyến trước khi thử lại.

##### Luồng ngoại lệ 26.6 · Đã có báo cáo cấp thiết bị

Backend chặn việc đóng báo giá nếu thao tác đó cần giải phóng giữ kho và hạn mức khi đã có báo cáo cấp thiết bị. Admin kiểm tra trạng thái công tác và kho.

**Đối chiếu triển khai.** `RequireCommercialScopeEditableAsync` khóa phương án và `ApplyFaultAsync` kiểm serial dự phòng đã xuất đúng SKU/công tác. `CropConversionInstallation` bảo vệ Gateway dùng chung. `CompleteResultAsync` ghi hoàn tất và hạn mức thực dùng. [Khóa phương án](../../src/FarmMonitoring.Infrastructure/Repositories/Rentals/CropConversionRepository.Estimates.cs) · [Sự cố thiết bị](../../src/FarmMonitoring.Infrastructure/Repositories/Installations/InstallationFieldRepository.Devices.cs) · [Quyết toán](../../src/FarmMonitoring.Infrastructure/Repositories/Rentals/CropConversionRepository.Results.cs)

**Đối chiếu kiểm thử.** `CropConversionMigrationTests.cs` và `e2e/public-consultation.spec.js` xác nhận hai nhánh đến `Completed` trên PostgreSQL cô lập với PayOS mock. E2E kiểm cả sửa SKU/số lượng bị từ chối, từ chối serial ngoài công tác, dùng spare cùng SKU, ACK và sync giả lập, nghiệm thu, thanh toán và ghi CropFlex thực dùng. Bài PostgreSQL kiểm thêm chặn gỡ, thay hoặc di chuyển Gateway còn phục vụ Zone có quyền. Dữ liệu các quyền lợi đã mua trong môi trường vận hành và phần cứng thật cần kiểm chứng riêng. [Kiểm thử Backend](../../tests/FarmMonitoring.IntegrationTests/Rentals/CropConversionMigrationTests.cs)
#### Tóm tắt bàn giao trong Use Case

1. Khách đề nghị chuyển, AE tư vấn thiết bị giữ/di chuyển/thu hồi/thay/bổ sung, Admin lập báo giá có hạn, giữ kho và hạn mức hợp lệ.
2. Khách quyết định, công tác/kiểm thử và thanh toán theo workflow tương ứng.

#### MF01-UC-023-A01 · Luồng thay thế

Từ chối/hết hạn giải phóng các lượt giữ đủ điều kiện; báo giá lại hoặc kết thúc có lịch sử.

#### MF01-UC-023-E01 · Luồng ngoại lệ

- **Hạn mức không đủ.** Tính hỗ trợ theo trần còn lại và hiển thị số khách trả; xử lý giữ hạn mức theo báo giá hiện hành.
- **Có nghiệp vụ cạnh tranh.** Chặn thao tác xung đột; Admin kiểm tra hồ sơ đang giữ kho/hạn mức.
- **Chênh tiền thuê âm.** Tính chênh bằng 0, không tạo khoản hoàn chỉ từ chênh lệch.
- **Gateway phục vụ Zone khác còn hạn.** Chặn phương án gỡ, thay hoặc di chuyển thiết bị ảnh hưởng Gateway. Nếu phát hiện khi đã làm việc, lưu công tác chưa hoàn tất và chuyển Admin xử lý.

#### MF01-BR-023 · Quy tắc và chuyển trạng thái

Phí gói khác tiền cọc, hỗ trợ áp lên phần đủ điều kiện, bị chặn bởi hạn mức còn lại. [Công thức ba gói, snapshot và xử lý sau từ chối](#buoc-26) được mô tả ở Bước 26.

Giới hạn hiện hành tính theo số tiền. Quy tắc đếm lượt, nếu bổ sung trong tương lai, cần được xác nhận riêng.

| Trước | Sự kiện và tác nhân | Sau và tác động |
|---|---|---|
| Farm/Zone hợp lệ, chính sách/gói được chụp | FarmOwner/AE/Admin/KTV thực hiện luồng và thỏa kiểm tra | Báo giá → chờ quyết định → chấp nhận/từ chối/hết hạn. Nhánh đã chấp nhận tiếp tục đến `Completed` khi đủ điều kiện |

**Ví dụ** Nếu khoản đủ hỗ trợ 1 triệu và hạn mức còn 600 nghìn, hỗ trợ không vượt 600 nghìn.

**Tham chiếu** `CropConversionRepository.Estimates.cs`, Frontend `crop-conversions`, [API](../api/API.md), [database](../architecture/DATABASE.md), [quy tắc](BUSINESS_RULES.md), [ma trận kiểm thử](#ma-tran-truy-vet).

<a id="uc-024"></a>

### MF01-UC-024 · Thuê bổ sung trong Zone

**Phân loại** PARTIALLY_IMPLEMENTED\
**Tác nhân chính và phối hợp** FarmOwner/Admin/KTV\
**Mục đích, trigger và tiền điều kiện** Farm và Zone đang hoạt động.\
**Dữ liệu đầu vào** Zone có sẵn, SKU, lượng và thời gian thuê còn lại.\
**Kết quả và điều kiện kết thúc** Yêu cầu → báo giá → lắp/kiểm → nghiệm thu → thanh toán và quyền bổ sung.

<a id="buoc-24"></a>

#### Bước 24 · Thuê thêm thiết bị

**Bối cảnh, đối tượng và điều kiện bắt đầu.** Owner cần thiết bị thêm trong Zone đang thuê.

##### Thông tin đầu vào

Zone hiện có, SKU, lượng bổ sung, báo giá và kỳ thuê còn lại.

##### Trình tự thao tác

1. Owner gửi nhu cầu.
2. Lập báo giá và kiểm quyền Zone.
3. Giữ kho và ghi quyết định.
4. KTV lắp và thử.
5. Owner nghiệm thu và trả tiền theo quy trình, rồi mở quyền bổ sung.

##### Luồng thay thế 24.1 · Owner từ chối báo giá

Giữ hồ sơ lịch sử và xử lý lượng giữ theo trạng thái.

##### Luồng ngoại lệ 24.1 · Zone hết quyền

Chặn bổ sung theo kỳ hiện hành; Admin kiểm hồ sơ trước khi quyết định.

##### Điểm xử lý bổ sung · Báo phí thuê hết hiệu lực hoặc thiết bị lệch nghiệm thu

Thanh toán và nghiệm thu phải khớp trước khi mở quyền cho thiết bị bổ sung. [Chi tiết MF01-UC-024](#uc-024).

##### Kết quả và bàn giao

**Điểm vào và thao tác.** Owner chọn Zone hiện hành và thiết bị cần bổ sung. Báo giá tính kỳ còn lại rồi xử lý giữ kho và quyết định.

**Dữ liệu, trạng thái và bàn giao.** Đi qua cấp serial, lắp, test, nghiệm thu, thanh toán và cấp quyền cho phần tăng. Không đổi hợp đồng gốc hay reset mốc video.

**Lưu ý xử lý.** Thiếu kho, báo giá hết hạn hoặc Zone hết quyền chặn tiếp tục. Trước kích hoạt các thiết bị mới chưa trở thành quyền vận hành.

**Điểm tiếp theo.** Bước 23. Tra cứu [MF01-UC-024](#uc-024).

#### Tóm tắt bàn giao trong Use Case

1. Khách đề nghị bổ sung; lập báo giá, giữ kho và nhận quyết định; Admin bố trí lắp, KTV xuất serial, thử và nghiệm thu trước thanh toán/kích hoạt bổ sung.

#### MF01-UC-024-A01 · Luồng thay thế

Không tạo Zone mới, khảo sát/phí AE chỉ khi thuộc phạm vi cần tư vấn. Từ chối hoặc hết hạn xử lý lượt giữ theo trạng thái.

#### MF01-UC-024-E01 · Luồng ngoại lệ

- **Thiếu kho.** Kiểm lại lượng hoặc điều chỉnh đề xuất trước khi cấp.
- **Zone hết hiệu lực.** Chặn hoàn tất thuê bổ sung; kiểm tra điều kiện kỳ thuê.
- **Cấu hình đã đổi.** Kiểm thử lại. Thiết bị mới chỉ mở quyền vận hành sau khi đủ điều kiện.

#### MF01-BR-024 · Quy tắc và chuyển trạng thái

Tiền theo kỳ còn lại; không kéo dài Zone hoặc reset quyền video; chứng từ bổ sung tách hợp đồng chính.

| Trước | Sự kiện và tác nhân | Sau và tác động |
|---|---|---|
| Farm và Zone đang hoạt động | FarmOwner/Admin/KTV thực hiện luồng và thỏa kiểm tra | Yêu cầu → báo giá → lắp/kiểm → nghiệm thu → thanh toán và quyền bổ sung |

**Ví dụ** Đang có 5 sensor, lắp thêm 2 thì thử đủ 7 theo thiết kế, chỉ mở quyền 7 sau kích hoạt.

**Tham chiếu** `RentalSupplementRepository.Finalization.cs`, Frontend `rental-supplements`, [API](../api/API.md), [database](../architecture/DATABASE.md), [quy tắc](BUSINESS_RULES.md), [ma trận kiểm thử](#ma-tran-truy-vet).

#### Xử lý và đối chiếu bổ sung · Báo phí thuê hết hiệu lực hoặc thiết bị lệch nghiệm thu

Sau nghiệm thu, lập phí thuê theo kỳ Zone còn lại từ thông tin đã xác nhận. Nếu chi phí sang phiên bản/ngày khác, khách xem và xác nhận lại. Khi link cũ còn chưa đối soát, dừng lập khoản thu mới. Nếu serial không khớp báo phí hoặc Zone hết hạn, đưa hồ sơ về kiểm tra trước khi cấp quyền. Các thiết bị đang dùng giữ quyền hiện có theo kỳ thuê.

**B9.11 · FarmOwner từ chối báo phí dự kiến.** FarmOwner xem đúng phiên bản còn hiệu lực, chọn từ chối và xác nhận với lý do tùy chọn. Backend đối chiếu quyền, revision và SHA-256, lưu người và thời điểm trên bản báo phí. Quyết định khóa checkout và luồng tạo công tác. Nếu không có giao dịch, hoặc PayOS xác nhận chưa thu và link đã hết hiệu lực, Backend nhả hold tạm và đóng `Cancelled` một lần. Zone có thể nhận yêu cầu mới. Khi đã nhận tiền hoặc chưa xác minh được, giữ hồ sơ `Exception` cùng hold và thông báo Admin. Lý do từ chối vẫn truy xuất được cùng các báo phí cũ.

**Điểm bàn giao cần quyết định.** Xử lý cuối cùng sau khi đã nhận tiền tiếp tục theo quy trình đối soát hiện hành và cần quyết định tài chính của dự án. Trường hợp cần đổi kỳ, xử lý công tác đã có serial hoặc thay chứng từ chờ thiết kế riêng. Quy tắc xác nhận, kiểm thử và cấp quyền của B9.6 và bổ sung Zone tiếp tục giữ các điều kiện hiện hành.

**Căn cứ kiểm tra source.** RentalSupplementRepository.Finalization/Payments, SupplementRent; RentalSupplementConfiguration; RentalSupplementsController; RentalSupplements.jsx; SupplementRentTests.cs, rental-supplements.test.jsx.

<a id="uc-025"></a>

### MF01-UC-025 · Mở rộng Zone

**Phân loại** PARTIALLY_IMPLEMENTED\
**Tác nhân chính và phối hợp** FarmOwner/AE/Admin/KTV\
**Mục đích, trigger và tiền điều kiện** Farm hiện có đủ điều kiện.\
**Dữ liệu đầu vào** Ranh mới, thời hạn, cấu hình và SKU.\
**Kết quả và điều kiện kết thúc** Báo giá → lắp → nghiệm thu → công bố đủ điều kiện.

<a id="buoc-25"></a>

#### Bước 25 · Bổ sung Zone

**Bối cảnh, đối tượng và điều kiện bắt đầu.** Farm đang đủ điều kiện thêm Zone.

##### Thông tin đầu vào

Ranh giới, giá, thời hạn, thiết bị và dữ liệu khảo sát AE.

##### Trình tự thao tác

1. Owner mở yêu cầu thêm Zone.
2. AE đo và kiểm ranh.
3. Admin lập hoặc duyệt phương án.
4. Khách quyết định và tiến hành lắp/test.
5. Nghiệm thu và thanh toán trước khi công bố quyền.

##### Luồng thay thế 25.1 · Dùng lại UAV và UG

Tận dụng thiết bị còn tương thích trong Farm, không tự tăng số lượng.

##### Luồng ngoại lệ 25.1 · Ranh mới lấn Zone khác

Bác hình học, AE sửa trước khi báo giá hoặc duyệt.

##### Luồng ngoại lệ 25.2 · Kỳ Zone vượt giới hạn Farm

Cần chỉnh thời hạn theo quy tắc, không dùng mở rộng để tự gia hạn Farm.

##### Điểm xử lý bổ sung · Zone mới lệch ranh giới, kỳ hoặc danh sách serial

Xử lý sai lệch trước activation; giữ bản phụ lục và giao dịch để truy vết. [Chi tiết MF01-UC-025](#uc-025).

##### Kết quả và bàn giao

**Điểm vào và thao tác.** Owner yêu cầu cho Farm đủ điều kiện. AE khảo sát ranh và đề xuất kỳ, thiết bị, phụ lục.

**Dữ liệu, trạng thái và bàn giao.** Kiểm ranh trước báo giá, giữ kho, lắp, test, nghiệm thu và thanh toán. Dùng lại bộ UAV/UG khi phù hợp; mốc Farm và video không reset.

**Lưu ý xử lý.** Ranh ngoài Farm, chồng lấn hoặc kỳ vượt giới hạn cần chỉnh trước khi phê duyệt.

**Điểm tiếp theo.** Bước 23. Tra cứu [MF01-UC-025](#uc-025).


#### Tóm tắt bàn giao trong Use Case

1. AE khảo sát Zone mới; kiểm nằm trong Farm, không chồng lấn; báo giá, giữ kho, khách quyết định.
2. KTV lắp và thử, nghiệm thu và thanh toán trước khi công bố Zone/quyền, theo phụ lục.

#### MF01-UC-025-A01 · Luồng thay thế

Dùng lại UAV/gateway cấp Farm nếu tương thích; không tự thuê thêm chỉ vì mở Zone.

#### MF01-UC-025-E01 · Luồng ngoại lệ

- **Kỳ Zone vượt kỳ Farm.** Chặn và tính lại trong phạm vi cho phép.
- **Ranh giới sai.** Xác nhận lại bản khảo sát hoặc vị trí thực tế.
- **Thiếu thiết bị.** Xử lý nguồn hàng hoặc điều chỉnh phương án trước khi lắp.
- **Báo giá hết hạn.** Kiểm tra điều kiện lập báo giá mới; nếu không tiếp tục, kết thúc theo trạng thái.

#### MF01-BR-025 · Quy tắc và chuyển trạng thái

Không tự gia hạn Farm, không reset video. Zone mới giới hạn theo Farm theo thiết kế đã chốt.

| Trước | Sự kiện và tác nhân | Sau và tác động |
|---|---|---|
| Farm hiện có đủ điều kiện | FarmOwner/AE/Admin/KTV thực hiện luồng và thỏa kiểm tra | Báo giá → lắp → nghiệm thu → công bố đủ điều kiện |

**Ví dụ** Zone C thêm vào Farm còn 6 tháng không tự làm Farm dài thêm.

**Tham chiếu** `ZoneExpansionRepository.Estimates.cs`, Frontend `zone-expansions/:id`, [API](../api/API.md), [database](../architecture/DATABASE.md), [quy tắc](BUSINESS_RULES.md), [ma trận kiểm thử](#ma-tran-truy-vet).

#### Xử lý và đối chiếu bổ sung · Zone mới lệch ranh giới, kỳ hoặc danh sách serial

Dùng bản báo cáo và nghiệm thu hiện hành khi kích hoạt Zone. Ranh giới thực tế phải được xác nhận, ánh xạ Zone và thiết bị phải khớp. Nếu kỳ còn lại hoặc mức tiền tính lại khác snapshot đã thanh toán, chặn kích hoạt và đưa Admin đối chiếu. Thiết bị dùng chung Farm vẫn chịu guard.

**Căn cứ kiểm tra source.** ZoneExpansionRepository.Estimates/Payments/Activation; RentalZoneExpansionConfiguration; ZoneExpansionsController; giao diện zone-expansions; ZoneExpansionTests.cs, zone-expansion.test.jsx.

<a id="uc-026"></a>

### MF01-UC-026 · Gia hạn thuê (B9.7)

**Phạm vi B9.7.** Gia hạn từng Zone của hợp đồng điện tử đã kích hoạt bằng báo giá, thanh toán và phụ lục riêng. Thiết bị đã lắp tiếp tục được dùng nếu đủ điều kiện. Lịch và công tác thu hồi thực địa theo [Bước 29](#buoc-29).

**Phân loại** IMPLEMENTED / TESTED trong phần mềm cho luồng Owner, Admin, PayOS mock, kỳ thuê và nhắc hạn.\
**Tác nhân chính và phối hợp** FarmOwner/Admin\
**Mục đích, trigger và tiền điều kiện** Gia hạn Zone đủ điều kiện của hợp đồng điện tử.\
**Dữ liệu đầu vào** Kỳ hiện tại, thời gian đề nghị, giá và việc thu hồi đã xếp.\
**Kết quả và điều kiện kết thúc** Kỳ thuê thay đổi khi thanh toán được xác minh. Yêu cầu từ chối, đóng hoặc ngoại lệ vẫn giữ lịch sử.

<a id="buoc-27"></a>

#### Bước 27 · Gia hạn

**Bổ sung Frontend 08/12/2026 — UNVERIFIED (chỉ rà source).** Khi Owner/Admin mở yêu cầu có enum API `Completed`, UI coi yêu cầu đã đóng như `Rejected`/`Cancelled`: không hiển thị hạn xử lý, hủy hay đối soát cho yêu cầu hoàn tất. Nhãn vẫn là “Đã gia hạn”, phụ lục và lịch sử còn truy cập được. Ngoại lệ đối soát Admin cho `Cancelled` giữ nguyên; không thay đổi tiền, kỳ thuê hoặc phụ lục. Chưa có bằng chứng thực thi cho thay đổi này.

**Bối cảnh, đối tượng và điều kiện bắt đầu.** Worker nhắc từng Zone trong cửa sổ bảy ngày trước hạn. Mỗi người nhận chỉ có một nhắc cho mỗi mốc kỳ thuê. Owner nhận liên kết gia hạn đúng Zone. Admin nhận thông tin chủ thuê và trạng thái yêu cầu.

##### Thông tin đầu vào

Kỳ hiện tại, kỳ đề nghị, phí và tình trạng thu hồi cần xác định trước quyết định.

##### Trình tự thao tác

1. Owner chọn Zone đang còn hạn và thời lượng theo tháng/ngày. Backend kiểm quyền và thiết bị còn hợp lệ rồi lập báo giá có phiên bản/hash từ đơn giá đã chốt.
2. Admin duyệt hoặc từ chối. Owner xác nhận báo giá đã duyệt rồi mở link PayOS. Hạn nghiệp vụ là giờ kết thúc kỳ Zone.
3. PayOS xác minh tiền đúng, đủ và trả trước hạn. Hệ thống nối kỳ mới từ mốc cũ, đồng bộ hạn Farm và quyền thiết bị, lưu phụ lục và thông báo. Bằng chứng trả trước hạn vẫn được dùng nếu webhook đến chậm.

##### Luồng thay thế 27.1 · Admin hỗ trợ sau hết hạn

Admin liên hệ khách ngoài hệ thống. Khách đồng ý thì Admin chọn Zone, ghi thời lượng và lý do, rồi tạo link 24 giờ. Nếu khách không đồng ý, Admin tiếp tục quy trình thu hồi B9.8. Khi nhận thanh toán hợp lệ trong hạn, kỳ mới bắt đầu từ lúc xác nhận. Quyền IoT vẫn bị chặn trong khoảng gián đoạn.

##### Luồng ngoại lệ 27.1 · Đối soát, thanh toán trễ và thu hồi

Backend đối soát trước khi đóng yêu cầu. Chưa trả và PayOS đã xác nhận thì đóng. Giao dịch chưa rõ giữ chờ đối soát. Trả muộn, thiếu hoặc sai báo giá chuyển Admin. Admin có thể xác nhận kỳ mới khi khoản trả đã được xác minh đúng, đủ và thiết bị còn hợp lệ, hoặc đóng ngoại lệ có lý do. Không tự hoàn tiền hoặc mở lại quyền hồi tố. B9.8 sẽ nối guard B9.7 vào thao tác bắt đầu thu hồi và kiểm tra lịch đã xếp hoặc thiết bị đã tháo.

##### Điểm xử lý bổ sung · Phân biệt gia hạn hợp đồng và làm mới lượt báo giá

Gia hạn dùng giao dịch `RENTAL_RENEWAL` riêng. Phát hành lại báo giá mở rộng Zone và cấp lại link trả tiền thuê ban đầu tiếp tục theo hồ sơ tương ứng.

##### Kết quả và bàn giao

**Điểm vào và thao tác.** Khách có nhu cầu trước hoặc sau ngày hết hạn. Admin cần xem kỳ, lịch thu hồi, thiết bị và quyền.

**Dữ liệu, trạng thái và bàn giao.** Yêu cầu đi qua chờ duyệt, chờ Owner xác nhận, chờ thanh toán hoặc đối soát. Lưu trạng thái cuối, kỳ cũ, kỳ mới, người xử lý, giao dịch và PDF phụ lục. Hợp đồng gốc đã ký giữ theo phiên bản cũ.

**Lưu ý xử lý.** Không dùng gia hạn làm căn cứ tự mở tuyến bay hoặc reset video.

**Điểm tiếp theo.** Bước 23 khi gia hạn đủ điều kiện, hoặc 28. Tra cứu [MF01-UC-026](#uc-026).

#### Tóm tắt bàn giao trong Use Case

1. Khách yêu cầu trước hạn; Admin đối chiếu kỳ và điều kiện, báo phí theo quy tắc thời gian, xác minh thanh toán trước khi đổi mốc quyền theo quy trình được xác nhận.

#### MF01-UC-026-A01 · Luồng thay thế

Sau hết hạn thực hiện Luồng 27.1. Thiết bị đã tháo hoặc thu hồi chuyển quy trình thuê hoặc lắp được xác nhận.

#### MF01-UC-026-E01 · Luồng ngoại lệ

- **Đã lên lịch thu hồi.** Thiết kế B9.8 yêu cầu xử lý lịch trước khi tạo đề nghị hỗ trợ. Guard B9.7 giữ thu hồi khi còn link hoặc giao dịch hỗ trợ chưa được xử lý dứt điểm.
- **Tuyến bay chưa an toàn khi xét lại phạm vi.** Xác minh thực tế; không tự khôi phục quyền bay.

#### MF01-BR-026 · Quy tắc và chuyển trạng thái

Tính theo đơn giá đã chốt và phần thời gian Farm dùng chung chưa được chi trả, làm tròn VNĐ theo công thức thuê hiện có. Không thu cọc lần nữa, tự đổi CropFlex hoặc cấp lại ưu đãi video.

| Trước | Sự kiện và tác nhân | Sau và tác động |
|---|---|---|
| Zone còn hạn | Owner đề nghị, Admin duyệt, Owner xác nhận, PayOS được xác minh | Kỳ mới nối từ mốc cũ |
| Zone hết hạn | Admin hỗ trợ và PayOS xác minh khoản trả đúng hạn | Kỳ mới tính từ lúc xác nhận |
| Không rõ hoặc trả muộn | Đối soát, Admin xử lý ngoại lệ | Quyền chỉ mở khi đủ bằng chứng và điều kiện gia hạn |

**Ví dụ** Zone A xin thêm 1 tháng, cần quyết định quyền nếu đã xếp thu hồi.

**Tham chiếu** `ElectronicRentalRepository.Activation.cs`, Frontend `rental-contracts`, [API](../api/API.md), [database](../architecture/DATABASE.md), [quy tắc](BUSINESS_RULES.md), [ma trận kiểm thử](#ma-tran-truy-vet).

#### Xử lý và đối chiếu bổ sung · Phân biệt gia hạn hợp đồng và làm mới lượt báo giá

Đối chiếu kỳ hiện tại và thiết bị trước khi xử lý. Zone Expansion và gia hạn hợp đồng giấy giữ API riêng. B9.7 có guard giữ thu hồi. Việc lập, hủy lịch và bắt đầu chuyến thu hồi vẫn thuộc B9.8.

**Căn cứ kiểm tra.** PostgreSQL cô lập kiểm nhắc hạn chống trùng, cập nhật Zone/Farm sau thanh toán, đối soát chưa thanh toán, giao dịch bất định, sai hoặc trễ và lịch sử quyền qua khoảng gián đoạn. E2E `public-consultation.spec.js` dùng PayOS mock cho Owner trước hạn và Admin hỗ trợ 24 giờ sau hạn. [API gia hạn](../../src/FarmMonitoring.Api/Controllers/Rentals/RentalRenewalsController.cs) · [Luồng B9.7](../../src/FarmMonitoring.Infrastructure/Repositories/Rentals/RentalRenewalRepository.cs) · [Kiểm thử PostgreSQL](../../tests/FarmMonitoring.IntegrationTests/Rentals/RentalRenewalTests.cs)

<a id="uc-027"></a>

### MF01-UC-027 · Hết hạn và thu hồi (B9.8)

**Phạm vi B9.8.** Backend và Frontend xử lý phạm vi Zone, snapshot hủy hợp lệ, công tác KTV, tháo, báo cáo, kiểm kê và bay kiểm tra. Firmware và phần cứng thật ở trạng thái UNVERIFIED.

**Phân loại** PARTIALLY_IMPLEMENTED\
**Tác nhân chính và phối hợp** Admin/KTV\
**Mục đích, trigger và tiền điều kiện** Zone/Farm hết hạn hoặc hủy hợp đồng đã lắp.\
**Dữ liệu đầu vào** Hồ sơ, lịch, phạm vi và danh sách serial cần thu.\
**Kết quả và điều kiện kết thúc.** Hủy đủ điều kiện tạo yêu cầu thu hồi. Admin theo dõi công tác, kết quả kiểm tra nếu có và bàn giao từng serial tại HQ.

<a id="buoc-29"></a>

#### Bước 29 · Thu hồi, kiểm tra và nhập lại

**Bối cảnh, đối tượng và điều kiện bắt đầu.** Admin vào **Thu hồi thiết bị** từ menu hoặc hợp đồng điện tử. Backend lấy kỳ thuê theo Zone, serial còn lắp và thiết bị dùng chung. Hồ sơ đã hủy hợp lệ cung cấp snapshot serial cho cùng màn hình.

**Kiểm thử phần mềm.** PostgreSQL cô lập kiểm tra quyền theo Zone, xung đột gia hạn, lịch công tác, serial hỏng hoặc chưa thu, kiểm kê lặp và bay kiểm tra lại sau khi KTV về HQ. Playwright chạy hai hồ sơ đến `Completed`. Hồ sơ đầu thu hồi một Zone và bay kiểm tra Zone còn thuê qua Gateway mô phỏng. Hồ sơ sau thu hồi và kiểm kê cả UAV/Gateway dùng chung khi Farm đã hết hạn. [Kiểm thử PostgreSQL](../../tests/FarmMonitoring.IntegrationTests/Rentals/RentalRetrievalTests.cs)

##### Thông tin đầu vào

Snapshot serial, Farm/Zone, lịch, mốc thực thu và tình trạng từng thiết bị.

##### Trình tự thao tác

1. Khi Zone hết hạn, Backend chặn thu thập dữ liệu mới trong Zone đó theo hợp đồng. Các Zone khác còn hiệu lực tiếp tục hoạt động. Lịch sử IoT và dữ liệu offline có bằng chứng thu hợp lệ trước khi hết hạn tiếp tục theo chính sách quyền hiện có.
2. Admin lập hoặc tiếp nhận hồ sơ thu hồi, đối chiếu quyền hiện hành, liên kết thực tế, phạm vi và snapshot serial, rồi xếp lịch và phân công KTV. Áp dụng giới hạn một công tác onsite/ngày cho mỗi AE/KTV theo giờ Việt Nam. [Quy tắc công tác MF01](#uc-014)
3. KTV đến Farm, tháo thiết bị riêng của Zone hết hạn và ghi từng serial thực thu, hỏng, thiếu hoặc chưa thu. Giữ Sensor Gateway nếu Zone còn quyền phụ thuộc vào nó. Sensor Gateway chỉ còn phục vụ Zone đã hết hạn được đưa vào phạm vi thu hồi khi đủ điều kiện. UAV và UAV Gateway cấp Farm giữ lại khi Farm còn Zone thuê hợp lệ. Giữ các Gateway registration, SensorNode, Channel và dữ liệu lịch sử.
4. Nếu Farm còn Zone hoạt động, KTV có thể bay kiểm tra kỹ thuật sau thu hồi theo Luồng 29.1. Nếu toàn bộ Zone hết hạn, thực hiện Luồng 29.2.
5. KTV gửi báo cáo gồm thời gian, từng serial, ngoại lệ, ảnh và kết quả Mission. Admin có thể trả báo cáo để bổ sung hoặc duyệt. KTV ghi riêng lúc rời Farm và lúc về HQ.
6. Sau khi về HQ và duyệt báo cáo, Admin tiếp nhận từng serial rồi kiểm kê. Serial tốt vào tồn khả dụng, serial hỏng vào chờ sửa chữa. Hoàn tất nếu đã xử lý đủ serial. Một chuyến còn thiếu kết thúc ở `Incomplete` sau khi Admin ghi phương án tiếp tục.

<a id="b98-bay-kiem-tra"></a>

**Bổ sung Frontend 08/12/2026 — UNVERIFIED (chỉ rà source).** Nút thu hồi dùng trực tiếp nhãn tiếng Việt đã ánh xạ (Xuất phát, Đổi lịch hoặc KTV, Hủy lịch). Chỉ các action API cho phép và đúng quyền mới được hiển thị; renderer không đổi trạng thái, dữ liệu hoặc lịch sử chuyến. Hành trình public sau bước xuất phát vẫn chưa được kiểm chứng sau sửa.

##### Luồng thay thế 29.1 · Thu hồi riêng một Zone

Khi Zone A hết hạn và Zone B còn hạn, KTV thu thiết bị riêng của A, giữ Gateway mà B đang dùng và giữ UAV/UAV Gateway cấp Farm. Backend yêu cầu kiểm tra các Zone đang hoạt động có cảm biến đăng ký qua UAV Gateway dùng chung sau khi thực tế tháo serial của Zone.

1. KTV kiểm danh sách Zone còn thuê hợp lệ. Backend kiểm xung đột lịch bay, quyền Mission/UAV/Gateway, trạng thái thiết bị và điều kiện an toàn trước khi cho phép bay.
2. UAV chỉ thu dữ liệu cảm biến và Gateway hợp lệ của các Zone còn quyền. KTV xem kết quả, đánh giá kết nối và dữ liệu. Nếu có thể, KTV khắc phục trong phạm vi công tác được giao rồi kiểm tra lại.
3. Từng lần bay được lưu bằng Mission `RENTAL_RETRIEVAL_CHECK` gắn với chuyến thu hồi. Duyệt yêu cầu Mission hoàn thành từ Gateway và số đo vận hành hợp lệ được đồng bộ sau tháo. Nếu không thể bay hoặc kết quả thiếu hay chưa đạt, dùng Luồng ngoại lệ 29.4.

Đây là chuyến kiểm tra kỹ thuật miễn phí, không tạo khoản thu hoặc giao dịch PayOS và không trừ ba chuyến định kỳ lúc 08:00, 12:00 và 16:00 giờ Việt Nam. Dịch vụ mua thêm chuyến bay theo yêu cầu vẫn thuộc thiết kế B10/MF02. [Handover chuyến bay kiểm tra](../devices/HANDOVER_MF02_BACKEND_DELTA.md#b98-mf02-bay-kiem-tra)

##### Luồng thay thế 29.2 · Thu hồi khi toàn bộ Zone hết hạn

Thu thiết bị riêng và thiết bị dùng chung đủ điều kiện, gồm UAV/UAV Gateway theo hợp đồng. Kết thúc quyền vận hành của thiết bị đã thu hồi, giữ lịch sử cấu hình và số đo. Không bay kiểm tra các Zone đã hết hạn.

##### Luồng ngoại lệ 29.1 · Thiếu hoặc chưa thu

Giữ ngoài khả dụng và ghi tình trạng.

##### Luồng ngoại lệ 29.2 · Thiết bị hỏng

Chờ kết quả kiểm tra hoặc sửa chữa trước khi nhập lại khả dụng.

##### Luồng ngoại lệ 29.3 · Thu hồi còn thiếu hoặc hỏng

KTV đối chiếu từng serial đã thu và ghi tình trạng. Admin kiểm kê thiết bị hỏng vào `WaitingRepair`. Serial chưa thu vẫn giữ liên kết lắp đặt và có thể được lập chuyến tiếp theo.

##### Luồng ngoại lệ 29.4 · Không thể bay hoặc thiết bị không phản hồi

KTV ghi lý do, bằng chứng và nộp báo cáo. Admin trả báo cáo nếu kết quả chưa đạt. Nếu KTV còn tại Farm, kiểm tra lại trong khung giờ công tác. Nếu đã về HQ, Admin có thể xếp một lượt công tác bay kiểm tra lại trên cùng hồ sơ, giữ nguyên lịch sử chuyến trước và các serial đã tháo. Thiếu phản hồi, ACK hoặc số đo hợp lệ tiếp tục chặn duyệt. Quyền Mission vận hành vẫn theo Zone còn hạn.

##### Điểm xử lý bổ sung · Tách yêu cầu thu hồi khỏi chuyến thu hồi

Yêu cầu thu hồi chưa đồng nghĩa đã nhận serial vào kho. Thiết bị lỗi hoặc thiếu phải được đối chiếu riêng. [Chi tiết MF01-UC-027](#uc-027).

##### Kết quả và bàn giao

**Điểm vào và thao tác.** Admin dựa vào hồ sơ, phạm vi hết hạn/hủy và danh sách serial thực tế để tổ chức thu hồi theo B9.8.

**Dữ liệu, trạng thái và bàn giao.** Snapshot hủy và quyền theo từng kỳ dẫn vào B9.8. Lịch dùng `installation_trips`. Lịch sử báo cáo, kết quả serial, bàn giao và kiểm kê gắn với chuyến thu hồi.

**Lưu ý xử lý.** Chưa thu hoặc thiếu/hỏng không vào khả dụng. Không thu thiết bị dùng chung của Zone còn quyền. Lịch sử hợp đồng, thuê và serial vẫn giữ.

**Điểm tiếp theo.** Kết thúc thu hồi khi đủ điều kiện xử lý từng serial. Tra cứu [MF01-UC-027](#uc-027), [MF01-UC-020](#uc-020).


##### Farm A qua các mốc kho, tiền và quyền

Đây là dữ liệu minh họa. Giữ các giá thuê nhất quán với [tình huống Farm A](#chuong-5). Zone A thuê 3 tháng với 1.500.000 ₫, B thuê 6 tháng với 2.400.000 ₫, C thuê 9 tháng với 3.600.000 ₫. Bộ UAV/UG dùng chung minh họa 2.500.000 ₫, tổng 10.000.000 ₫. Bộ chung theo thiết kế, runtime vẫn chịu Farm rental guard.

- **Bước 05–08.** Giả sử ba Zone cần 5 sensor cùng SKU và kho có 20 serial tốt. Giữ 5 theo SKU làm khả dụng còn 15, chưa giao serial. Với tiền thuê 10.000.000 ₫ và tỷ lệ đã chốt 30%, lần đầu thu 3.000.000 ₫. Nếu hết hạn link, vẫn giữ 5. Chỉ thay lượng giữ sau quyết định đủ điều kiện.
- **Bước 13–20.** KTV xin thêm 2 spare có lý do. Sau duyệt giữ thêm, khả dụng còn 13. Xuất tổng 7 serial tương ứng lượng đã giữ. Giả sử lắp 5 và một serial đã lắp bị lỗi, dùng 1 spare cùng SKU để thay và bay thử lại toàn Farm. Vẫn giữ 5 serial tốt tại vườn. KTV đem về 1 spare tốt và 1 serial lỗi. Khi xác nhận về trụ sở, khả dụng tăng từ 13 lên 14 vì chỉ spare tốt được hoàn khả dụng. Serial lỗi chờ kiểm tra đạt. Báo cáo duyệt trên đường về không đổi con số này.
- **Bước 21–23.** Nghiệm thu phát sinh số dư 7.000.000 ₫. Khi xác minh trả đủ và kích hoạt thành công, chỉ đổi quyền và mốc thuê, không xuất thêm serial hay đổi PDF. Zone A hết hạn trước thì dừng thu mới cho A, B/C tiếp tục trong kỳ. Chỉ thu hồi bộ chung khi phạm vi Farm đã đủ điều kiện.


#### Tóm tắt bàn giao trong Use Case

1. Backend ghi yêu cầu thu hồi khi hủy hợp lệ.
2. Theo B9.8, Admin giao KTV. KTV tháo theo serial và xác nhận về HQ. Admin tiếp nhận, kiểm kê rồi cập nhật kho.

#### MF01-UC-027-A01 · Luồng thay thế

Thu hồi riêng Zone hết hạn và kiểm tra kỹ thuật tùy điều kiện theo [Luồng 29.1](#buoc-29). Khi tất cả Zone hết hạn, xử lý serial dùng chung đủ điều kiện theo Luồng 29.2.

#### MF01-UC-027-E01 · Luồng ngoại lệ

- **Thiết bị hỏng.** Ghi tình trạng riêng, chuyển kiểm tra, chưa tăng tồn khả dụng.
- **Thiết bị thất lạc.** Lưu serial và bằng chứng, chuyển xác minh; chưa ghi nhận hoàn kho.
- **Thiết bị chưa thu.** Để trạng thái chưa hoàn và theo dõi chuyến thu tiếp theo trong B9.8.
- **Kiểm tra kỹ thuật chưa đạt.** Ghi kết quả và lý do vào công tác để Admin theo dõi khắc phục, giữ bằng chứng riêng với InstallationTest ban đầu.

#### MF01-BR-027 · Quy tắc và chuyển trạng thái

Yêu cầu thu hồi khi hủy là đầu vào cho B9.8. Hết hạn Zone chặn thu mới theo quyền và là căn cứ để lập chuyến theo serial thực tế.

| Trước | Sự kiện và tác nhân | Sau và tác động |
|---|---|---|
| Hủy hợp đồng chưa kích hoạt và đủ điều kiện | Backend xử lý hủy | Tạo yêu cầu thu hồi kèm snapshot serial theo luồng hiện có |
| Zone/Farm hết hạn hoặc có yêu cầu thu hồi | Admin/KTV xử lý theo B9.8 | Lập chuyến, tháo theo phạm vi, kiểm tra khi có Zone phù hợp và bàn giao tại HQ |

**Ví dụ** A hết, không thu UAV nếu B/C còn hoạt động.

**Tham chiếu** `ElectronicRentalRepository.Cancellation.cs`, Frontend `rental-contracts/electronic/:contractId`, [API](../api/API.md), [database](../architecture/DATABASE.md), [quy tắc](BUSINESS_RULES.md), [ma trận kiểm thử](#ma-tran-truy-vet).

#### Xử lý và đối chiếu bổ sung · Tách yêu cầu thu hồi khỏi chuyến thu hồi

Hủy trước kích hoạt tạo yêu cầu và snapshot serial. B9.8 kiểm lại tình trạng lắp và kho trước khi lập chuyến. Quyết định tháo kết thúc liên kết vận hành liên quan. Chỉ ở bước kiểm kê HQ mới ghi bút toán kho. Thiết bị Farm còn phục vụ Zone khác được giữ lại.

**Căn cứ kiểm tra source.** `ElectronicRentalRepository.Cancellation` là đầu vào hủy. `RentalRetrievalRepository` kiểm quyền và lập lịch, các phần `.Field` và `.Flights` xử lý báo cáo, HQ, sổ kho và Mission kỹ thuật. [Source tạo yêu cầu khi hủy](../../src/FarmMonitoring.Infrastructure/Repositories/Rentals/ElectronicRentalRepository.Cancellation.cs) · [Kiểm thử thu hồi](../../tests/FarmMonitoring.IntegrationTests/Rentals/RentalRetrievalTests.cs)

<a id="uc-028"></a>

### MF01-UC-028 · Bảo trì, bảo hành và MF03

**Xem trước và lịch sử (IMPLEMENTED).** Chủ vườn có hợp đồng điện tử chờ kích hoạt và chưa có hợp đồng điện tử đang hiệu lực trên nông trại đó được chọn nông trại, khu vực và thiết bị đã nghiệm thu thuộc quyền mình. Quy tắc này thay cho việc ẩn nông trại đang chờ kích hoạt trong biểu mẫu sự cố và cây trồng.

1. Mở Gửi yêu cầu, chọn báo sự cố hoặc hỗ trợ cây trồng. Có thể chọn dữ liệu và xem trước khi hợp đồng chưa kích hoạt. Hệ thống khóa gửi và báo “Hợp đồng chưa kích hoạt”. Chủ vườn mở lại biểu mẫu sau khi kích hoạt. Không tạo phiếu hay thông báo trong lúc bị chặn.
2. Sau kích hoạt, kiểm tra lại điều kiện hiện có. Ảnh hoặc video sự cố dùng chung một ô chọn tệp. Hỗ trợ cây trồng chỉ nhận ảnh.
3. Từ Lịch sử yêu cầu, chọn loại, chọn nông trại nếu thuê khu vực mới, rồi mở Chi tiết. Hệ thống đọc dữ liệu theo quyền hiện tại từ bốn API nghiệp vụ. Không thay đổi trạng thái yêu cầu khi xem.

**TESTED.** Kiểm thử thành phần owner-requests, crop-support và device-incidents. Đã đọc thử danh mục nông trại chờ kích hoạt bằng FarmRepository. Chưa gửi yêu cầu thực trên dữ liệu dùng chung.

**Báo sự cố từ Gửi yêu cầu (IMPLEMENTED FE, TESTED).** Thay hướng dẫn cũ về chọn theo nông trại mặc định, mô tả tùy chọn và tải video trên biểu mẫu này. API vẫn giữ hợp đồng hiện hành. Chủ trại đăng nhập có quyền báo sự cố mở Gửi yêu cầu → Sự cố thiết bị → Báo sự cố.

1. Chọn “Theo thiết bị” hoặc “Theo nông trại”. Với thiết bị, chọn hợp đồng và thiết bị được giao. Khi chỉ có một hợp đồng phù hợp hoặc đã mở từ hợp đồng cụ thể, biểu mẫu hiển thị mã hợp đồng và nông trại thay cho ô chọn. Nếu chưa biết thiết bị hoặc không có hợp đồng, chọn “Theo nông trại” rồi chọn nông trại đang hoạt động thuộc quyền. Giữ ngữ cảnh khi mở từ liên kết nông trại hoặc hợp đồng. Có thể chọn khu vực quan sát độc lập với vị trí lắp. Đổi cách báo giữ mô tả và ảnh, xóa lựa chọn nguồn và khu vực cũ. Bấm lại cách báo đang dùng giữ nguyên dữ liệu.
2. Nhập mô tả có nội dung, tối đa 4.000 ký tự. Có thể thêm tối đa 5 ảnh PNG/JPEG, mỗi ảnh tối đa 2 MiB. Mở “Triệu chứng và tác động” khi cần nhập loại triệu chứng, thời điểm phát hiện theo giờ Việt Nam hoặc tác động (tối đa 1.000 ký tự).
3. Chọn Gửi báo cáo sự cố. API kiểm tra lại quyền và nguồn, lưu sự cố OPEN cùng minh chứng, gửi thông báo cho quản trị viên và trả mã hồ sơ. Hợp đồng giữ nguyên trạng thái. Khi chưa rõ kết quả, gửi lại cùng nội dung dùng lại khóa chống trùng.

Nếu chỉ nhập khoảng trắng, chủ trại thấy “Hãy nhập mô tả sự cố.” và nhập lại. Với ngày sai hoặc trong tương lai, form mở phần tùy chọn và báo “Hãy nhập thời điểm phát hiện hợp lệ, không ở tương lai.”. Nếu khu vực đã mất, “Khu vực đã chọn cần xác minh lại” yêu cầu chọn lại hoặc bỏ khu vực. Các trường hợp này giữ nháp, chưa gửi dữ liệu. Chi tiết lỗi quyền và ảnh ở MF03-02.

Kiểm thử bằng `e2e/farm-incident.spec.js` với PostgreSQL tạm cho chủ trại và quản trị viên. `tests/device-incidents.test.jsx` và `tests/farm-incident-intake.test.jsx` kiểm tra lựa chọn nguồn, trường tùy chọn và gửi lại với API giả lập.

**Gia hạn.** Trong chi tiết hợp đồng đã kích hoạt, khối gia hạn nằm ngay sau thời hạn thuê. Mốc nhắc 7 ngày tính riêng theo ngày hết hạn từng khu vực. Đường dẫn nhắc chọn sẵn khu vực. Nút Gia hạn ngay phụ thuộc quyền canRequest hiện có.

**Kiểm thử.** TESTED ở mức thành phần với device-incidents.test.jsx, rental-contracts.test.jsx và DeviceIncidentTests. UNVERIFIED với video từ thiết bị thực và thông báo theo lịch chạy nền.


**Phân loại** PARTIALLY_IMPLEMENTED\
**Tác nhân chính và phối hợp** FarmOwner/Admin/KTV\
**Mục đích, trigger và tiền điều kiện** Báo sự cố hoặc tới kỳ bảo trì.\
**Dữ liệu đầu vào** Thiết bị, trách nhiệm, lịch và kết quả kiểm tra.\
**Kết quả và điều kiện kết thúc** Sự cố → công việc dịch vụ → xử lý và lịch sử.

**Tích hợp hiện tại.** Trước thay đổi này, ca có thiết bị dựa vào assignment của hợp đồng giấy. Với hợp đồng điện tử MF01, biểu mẫu nay lấy hợp đồng đủ điều kiện và serial từ lắp đặt MF01. Backend dùng liên kết đó cho toàn bộ việc sửa tại chỗ. Thiết bị cấp Farm dùng kỳ hạn chung. Thiết bị cấp Zone dùng cả kỳ hạn chung và kỳ thuê của Zone. Luồng giấy vẫn hoạt động đối với thiết bị đã bàn giao, chưa trả và chưa được MF01 giữ quyền.

#### Luồng chính

1. FarmOwner mở **Báo sự cố**, chọn hợp đồng MF01 đang hiệu lực và thiết bị thuộc hợp đồng. Kiểm tra tên, SKU, serial và phạm vi. Nhập mô tả tối đa 4.000 ký tự, đính kèm ảnh hoặc Mission nếu có. Mission phải do người báo lập, thuộc cùng Farm và có thiết bị được chọn. Khi gửi, Backend kiểm lại chủ hợp đồng, quyền Farm, kỳ thuê, serial chưa thu hồi và phạm vi Zone. Sự cố `OPEN` giữ hợp đồng điện tử, setup lắp đặt và Zone nếu có. Admin nhận thông báo.
2. Admin đọc sự cố, chọn loại `REPAIR` hoặc `MAINTENANCE`, KTV đang hoạt động, lịch tương lai và ghi chú. Hệ thống kiểm tra trùng lịch và chỉ tạo một công việc cho sự cố. Admin chọn giờ rời trụ sở, đến Farm và về trụ sở. Công việc mới vào `PENDING_ACCEPTANCE`, giữ lịch và thông báo cho KTV cùng chủ hợp đồng. KTV nhận trước hạn để chuyển sang `ACCEPTED`. Nếu từ chối, KTV nhập lý do, Admin chọn người khác. Khi hết hạn, lịch được nhả và Admin có thể mời lại. [MF03-32](MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-32) Admin/KTV xem đúng thiết bị từ hồ sơ sự cố.
3. Tại dashboard, KTV mở **Công việc dịch vụ**, chọn hồ sơ và đối chiếu thiết bị, nông trại, lịch hẹn. Khi đã nhận lời mời hoặc đang phụ trách việc `ASSIGNED` theo luồng cũ, KTV bấm bắt đầu để chuyển `IN_PROGRESS`, rồi lập phương án gồm ghi chú và các dòng chi phí nếu có. Với sửa tại chỗ, để trống thiết bị thay. Admin duyệt hoặc từ chối phương án `PROPOSED`. Với việc sửa điện tử mới có phí, chủ hợp đồng còn quyền Farm phải đồng ý bản đã duyệt. Tổng 0 đồng chỉ cần Admin duyệt. KTV ghi thực hiện để chuyển sang `EXECUTED`. Việc theo quy trình giấy yêu cầu ảnh thỏa thuận có chữ ký. [Điểm vào hồ sơ và xử lý sai quyền](MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-13)
4. Sau sửa, KTV kiểm tra kết nối và vận hành. Nộp nguyên nhân, công việc, linh kiện, kết quả kiểm thử, ghi chú, hai cờ đạt/không đạt và ảnh bàn giao có chữ ký cho quy trình giấy. Với việc điện tử mới, hai cờ phải đạt. Hệ thống lưu phiên bản báo cáo, chuyển công việc sang `REPORT_SUBMITTED` và gửi yêu cầu xác nhận cho chủ hợp đồng.
5. Chủ hợp đồng còn quyền ở Farm xác nhận vận hành của báo cáo mới nhất. Công việc chuyển `OWNER_CONFIRMED`. Admin duyệt phiên bản này khi đủ xác nhận và hai kiểm tra đạt, đồng thời có biên bản nếu việc theo quy trình giấy. Hệ thống ghi lịch sử, gửi thông báo, chuyển công việc `CLOSED` và sự cố `RESOLVED` trong cùng giao dịch. Serial, quyền thuê, cấu hình và lịch sử đo vẫn gắn với thiết bị đã sửa.

#### MF01-UC-028-A01 · Luồng thay thế

- **Triệu chứng tại một Zone.** Với cả ba nguồn báo, chủ vườn có thể chọn khu vực quan sát theo Farm, nhập giờ phát hiện theo giờ Việt Nam, chọn loại triệu chứng và ghi tác động. Ví dụ, khi UAV dùng chung mất dữ liệu ở Zone B, Admin thấy mã của Zone B trong chi tiết sự cố và phạm vi lắp đặt cấp Farm của UAV. Backend từ chối Zone ngoài Farm trước khi ghi hồ sơ hay thông báo. [Form, ngoại lệ và bằng chứng MF03-06](MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-06)

- **Thiết bị thuộc hợp đồng giấy.** Dùng assignment đã bàn giao, chưa trả, hợp đồng chưa `ENDED` và không trùng thiết bị do MF01 quản lý. Thiết bị giấy có thể báo ngay khi đã bàn giao dù kỳ thuê bắt đầu ngày hôm sau, hoặc sau hết hạn khi còn chờ trả. Giữ quy trình thay thiết bị legacy.
- **Mở form từ hợp đồng.** Chủ vườn mở form từ hợp đồng điện tử đang hiệu lực hoặc từ thiết bị trên hợp đồng giấy. Form đối chiếu danh mục còn quyền trước khi cho gửi. Breadcrumb đưa người dùng về đúng hợp đồng. Sau khi gửi, chủ vườn và Admin có thể mở URL hồ sơ theo quyền đọc hiện tại. [Điều hướng và ngoại lệ MF03-07](MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-07) · [Nghiệm thu từ hai loại hợp đồng trên Edge](MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-08)
- **Chưa xác định thiết bị.** Chủ vườn chọn “Chưa xác định thiết bị”, chọn Farm đang hoạt động thuộc quyền hoặc dùng Farm của Mission do mình lập, nhập mô tả và gửi. Hệ thống trả mã hồ sơ `OPEN` để chủ vườn và Admin tra cứu. Admin phải xác định assignment hợp lệ của Farm trước khi tạo công việc qua nhánh này. Trường nhập, lỗi và bằng chứng thuộc [MF03-02](MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#61-farmowner-báo-và-theo-dõi).
- **Xác định thiết bị sau khi báo theo Farm.** Quản trị viên mở phần giao việc trên hồ sơ đang mở, chọn lượt cấp theo mã và tên trong danh mục hợp đồng giấy của nông trại. Nếu thiết bị vừa được trả, form tự tải lại danh mục, giữ lịch hẹn, KTV và ghi chú để quản trị viên chọn lại. Khi lưu thành công, quản trị viên mở công việc để xem thiết bị đã giao và lịch sử. Hồ sơ gốc lưu thiết bị tại thời điểm báo. [Điều kiện chọn thiết bị](MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-09) · [Thao tác và ngoại lệ MF03-10](MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-10)
- **Bảo trì định kỳ.** Worker xử lý lịch đủ điều kiện trên assignment legacy, tạo công việc `MAINTENANCE`, lịch sử kỳ xử lý và thông báo đến hạn. Nếu chưa có thiết bị đủ điều kiện hoặc KTV không hoạt động, lịch vẫn quá hạn để Admin xử lý. Với lịch Zone điện tử của hợp đồng đang hoạt động, worker ghi lượt nhắc trước hạn bảy ngày và gửi thông báo web cho Admin và chủ hợp đồng. Lượt nhắc có `jobId` rỗng nên không vào danh sách lịch sử công việc bảo trì. Chạy lại cùng kỳ giữ đúng một lượt nhắc. Admin và chủ hợp đồng xem nhắc Zone trong mục Thông báo. Với thiết bị giấy, Admin mở công việc từ lịch sử bảo trì và KTV mở cùng mã từ dashboard. [Kiểm chứng thao tác trên Edge](MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-29) · [Hai nguồn bảo trì và bằng chứng API/DB](MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-12)
- **Vật tư cho công việc đang xử lý.** KTV phụ trách gửi từng SKU và số lượng. Admin duyệt lượng, KTV khai serial rồi Admin duyệt xuất. Khi có xung đột tồn kho, cả lượt xuất bị từ chối. Admin và KTV đọc lại phiếu, đối chiếu lượng và serial trước khi gửi lại. Chứng từ xuất ghi `issueMovementId` theo serial. Thiết bị trên hợp đồng điện tử tiếp tục gắn với serial đã lắp. Thiết kế MF03-34 dừng quyền thu mới của serial cũ tại lúc tháo. Serial mới chỉ được cấu hình và kiểm thử cho đến khi MF02 kiểm đạt, Owner xác nhận đúng bản và Admin duyệt cuối. Khi duyệt thành công, quyền mới bắt đầu trên cùng dòng thuê. MF02 dùng grant gốc và `ReleasedAt` của đúng setup MF01 để phân loại mẫu đến muộn. Mẫu cắt ngang mốc tháo chờ Admin xác minh bằng chứng MF02/KTV rồi mới có thể ghi vận hành trên serial cũ. KTV ghi bằng chứng MF02/KTV theo SKU. Công việc mới tạo setup dịch vụ theo phiếu xuất. Quyền của setup mới bắt đầu từ giao dịch Admin duyệt cuối. Khi gia hạn hoặc chuyển cây, thiết bị mang serial mới kế thừa đơn giá và kỳ tính tiền của dòng thuê gốc, kể cả khi đã thay nhiều lần. [Quyết định MF03-34](MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-34) [Duyệt xuất](MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-19) · [Bằng chứng hợp đồng và quyền sau xuất](MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-23)
- **Chi phí và trách nhiệm.** Điều khoản bảo hành, lỗi công ty hoặc trường hợp khách gây hư/mất là căn cứ để Admin duyệt phương án. KTV và Admin xem đơn giá tại thời điểm lập, số lượng, lý do và tổng tiền đã lưu. Dòng bảo hành có thành tiền 0 VNĐ. [Trường dữ liệu và chứng từ MF03-14](MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-14)

#### MF01-UC-028-E01 · Luồng ngoại lệ

- **Mất phản hồi sau khi gửi báo cáo.** Chủ vườn có thể tiếp tục từ bản nháp cùng ngữ cảnh trong thẻ hiện tại và gửi lại cùng nội dung, kể cả ảnh. Nếu đã tải lại trang, cần chọn lại ảnh. Form dùng lại khóa. Nếu hồ sơ đã được ghi và nguồn báo còn đủ quyền, biên nhận hiện đúng mã cũ. Khi nhận `409`, chủ vườn đối chiếu danh sách trước khi sửa và gửi báo cáo riêng. [Hành vi API](MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-05) · [Khôi phục bản nháp](MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-07)
- **Mất phản hồi hoặc báo lỗi thiết bị.** Chủ vườn vẫn báo được thiết bị còn thuộc hợp đồng. Mất kết nối không thu hồi quyền của thiết bị khác. Nếu danh sách cũ đã hết quyền hoặc serial đã thu hồi, tải lại hợp đồng và chọn phạm vi còn đủ điều kiện. Backend từ chối yêu cầu sai quyền hoặc sai thiết bị.
- **Lịch bận hoặc phiên bản đã thay đổi.** Admin chọn lịch/KTV khả dụng. Khi lưu báo cáo gặp `409`, KTV giữ nội dung và ảnh trong hồ sơ đang mở rồi đọc lại công việc. Khi xác nhận hoặc duyệt gặp `409`, Owner hoặc Admin tải lại danh sách và mở bản hiện hành trước khi quyết định tiếp. Ghi chú nháp gắn với bản đã nhập. [Ngoại lệ và bằng chứng MF03-14](MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-14)
- **Phản ánh điện tử.** Chủ hợp đồng gửi lý do trên báo cáo mới nhất. Admin ghi hướng xử lý, KTV nộp phiên bản tiếp theo. Bản cũ giữ phản ánh và hướng xử lý. [Quyền quyết định, chuyển tiếp và ngoại lệ MF03-33](MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-33)
- **Thiếu chữ ký hoặc kiểm tra không đạt trong quy trình giấy.** KTV bổ sung bằng chứng bắt buộc. Báo cáo có cờ không đạt vẫn được nộp để lưu hiện trạng. Admin trả báo cáo kèm lý do để công việc sang `REWORK`. KTV xử lý và nộp revision mới, chủ hợp đồng xác nhận lại revision đó. Sự cố vẫn mở cho đến lần duyệt đủ điều kiện.
- **Yêu cầu đổi serial MF01 sau kích hoạt.** Nếu chưa có spare cùng SKU đã xuất đúng việc, danh sách rỗng. KTV mở phiếu vật tư, Admin duyệt xuất rồi KTV đọc lại lựa chọn. Khi thiếu ACK, KTV đối chiếu phiên bản/hash của từng cụm và cập nhật trạng thái trên hồ sơ. Khi thiếu phép kiểm theo SKU, KTV xác minh biên bản kiểm thực địa. Lỗi scope hoặc lịch bay giữ nguyên bước đã ghi, KTV cùng Admin xử lý trước khi thao tác tiếp.

#### MF01-BR-028 · Quy tắc và chuyển trạng thái

Điều khoản đổi lỗi 7 ngày đầu, sửa/thay miễn phí khi thuộc công ty, bảo trì chu kỳ 3 tháng và phí di chuyển là căn cứ xử lý theo hợp đồng. MF03-34 bổ sung thay cùng SKU theo phiếu dịch vụ đã xuất, duyệt phí theo MF03-33, chuyển quyền sau xác nhận của Owner và duyệt cuối của Admin. Lịch sử hợp đồng và từng số đo giữ thiết bị tại thời điểm phát sinh.

| Trước | Sự kiện và tác nhân | Sau và tác động |
|---|---|---|
| Thiết bị đủ điều kiện | FarmOwner gửi sự cố, Admin mời KTV | Sự cố `OPEN`, công việc `PENDING_ACCEPTANCE` |
| `ACCEPTED` hoặc `ASSIGNED` của hồ sơ cũ | KTV bắt đầu rồi thực hiện phương án đủ duyệt theo quy trình của việc | `IN_PROGRESS`, phương án `EXECUTED` |
| `IN_PROGRESS` hoặc `REWORK` | KTV nộp báo cáo, FarmOwner xác nhận đúng phiên bản | `REPORT_SUBMITTED` rồi `OWNER_CONFIRMED` |
| `REPORT_SUBMITTED` | Chủ hợp đồng phản ánh trên việc điện tử mới | `REPORT_DISPUTED`, sự cố `OPEN` |
| `REPORT_DISPUTED` | Admin giao xử lý phản ánh | `REWORK`, chờ báo cáo mới |
| `REPORT_SUBMITTED` hoặc `OWNER_CONFIRMED` | Admin trả kèm lý do | `REWORK`, sự cố `OPEN` |
| `OWNER_CONFIRMED` | Admin duyệt báo cáo đủ bằng chứng và hai kiểm tra đạt | `CLOSED`, sự cố `RESOLVED` |

**Ví dụ** Zone B mất một sensor, quyền các sensor khác vẫn tồn tại.

**Tham chiếu** `ServiceReportRepository.cs`, Frontend `device-incidents; service-jobs`, [API](../api/API.md), [database](../architecture/DATABASE.md), [quy tắc](BUSINESS_RULES.md), [ma trận kiểm thử](#ma-tran-truy-vet).

#### Xử lý và đối chiếu bổ sung · Bảo trì thất bại, báo cáo sai revision và thay thiết bị

KTV được giao nộp báo cáo sau khi phương án dịch vụ đã thực hiện kèm bằng chứng. Owner xác nhận vận hành trong đúng Farm. Nếu kiểm tra kết nối hoặc vận hành chưa đạt, xử lý lỗi trước khi Admin duyệt; nếu báo cáo đổi, tải đúng phiên bản để xem xét. Quyền của thiết bị khỏe tiếp tục theo hợp đồng, còn xử lý thiết bị lỗi qua lịch sử MF03.

**Căn cứ kiểm tra source.** ServiceReportRepository, MaintenanceSchedulerWorker; ServiceReport và MaintenanceSchedule; ServiceReportsController và MaintenanceSchedulesController; MaintenanceSchedulesPage.jsx; OperationalWorkflowTests.cs, service-reports.test.jsx.

**Kiểm chứng ngày 08/12/2026.** Hai ca API với PostgreSQL tạm kiểm riêng lỗi kết nối và lỗi vận hành. Trong cả hai ca, bản bị trả giữ nguyên lý do, bản đã sửa cần đúng chủ hợp đồng xác nhận lại và chỉ một lần duyệt cuối đóng công việc. [Kết quả MF03-15 và ca thay thiết bị theo hợp đồng giấy](MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-15)

**Kiểm chứng ngày 09/12/2026.** Ba vai trò đi hết một ca sửa tại chỗ trên Edge. Sau khi trả bản đầu, sự cố còn mở. Sau khi Owner xác nhận bản 2 và Admin duyệt cuối, công việc và sự cố đã đóng theo đúng trạng thái. Lịch sử giữ hai báo cáo, một bút toán xuất cáp và liên kết serial cảm biến ban đầu. [Ca MF03-30 và kết quả đối chiếu DB](MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-30)

**Vật tư dịch vụ · `IMPLEMENTED`.** Trong công việc đang thực hiện hoặc làm lại, KTV được giao gửi đề nghị theo SKU và lượng. Admin và KTV hiện phụ trách đọc được các bản đề nghị kể cả sau khi đổi người. Khi Admin duyệt lượng, toàn bộ lượng đã duyệt trừ vào số khả dụng dùng chung của MF01/MF03. Nếu thiếu hàng, Admin có thể trả kèm lý do để KTV sửa trên cùng phiếu. Hai quyết định cạnh tranh chỉ có một lượt giữ cho lượng khả dụng cuối. [Tạo phiếu](MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-17) · [Duyệt, trả và sửa phiếu](MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-18)

KTV khai đủ serial theo từng SKU. Kho lắp đặt và kho dịch vụ cùng kiểm thiết bị đã có hồ sơ giữ. Admin trả danh sách sẽ giải phóng serial và giữ lượng đã duyệt cho lần khai lại. Admin duyệt thành công sẽ xuất toàn bộ thiết bị trên phiếu và ghi sổ kho. Việc gắn serial thay thế vào hợp đồng và chuyển quyền MF02 thuộc luồng thay thiết bị sau khi đến Farm. MF03-23 đã kiểm hai luồng MF01/MF03 tranh lượng cuối và cùng serial qua HTTP. Gửi lại quyết định xuất giữ nguyên bút toán. Liên kết thiết bị hợp đồng và phạm vi Farm cho Mission giữ nguyên sau xuất. [Trường và ngoại lệ MF03-19](MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-19) · [Bằng chứng MF03-23](MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-23)

Khi hủy phiếu chưa xuất hoặc duyệt đóng việc, lượng giữ và serial chưa xuất được giải phóng trong giao dịch xử lý hồ sơ. Khi đổi KTV, người mới nhận quyền trên phiếu và khai lại danh sách serial đang chờ theo lượng đã duyệt. Đối với hàng đã xuất, Admin và KTV tra bút toán theo từng serial để đối soát hiện trạng trước khi xử lý nhập kho. [Quy trình và ngoại lệ MF03-20](MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-20)

Trong chi tiết công việc, KTV phụ trách mở **Phiếu vật tư**, chọn SKU, gửi lượng và lý do. KTV đọc lý do trả, sửa cùng phiếu và khai serial khi lượng đã được giữ. URL chi tiết giữ ngữ cảnh công việc và cho phép xem lại phiên bản cũ. [Biểu mẫu và ngoại lệ MF03-21](MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-21)

Admin mở cùng phiếu từ công việc, duyệt giữ lượng hoặc duyệt xuất theo phiên bản hiện hành. Khi trả, Admin nhập lý do cho KTV. Sau xung đột hoặc mất phản hồi, màn hình đọc lại kết quả trước khi nhận quyết định tiếp. Sau xuất, từng serial dẫn tới bút toán tương ứng. [Màn Admin và các ngoại lệ MF03-22](MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-22)

<a id="uc-029"></a>

### MF01-UC-029 · Thông báo, email và lịch sử

**Phân loại** IMPLEMENTED\
**Tác nhân chính và phối hợp** Admin/AE/KTV/FarmOwner/Worker\
**Mục đích, trigger và tiền điều kiện** Có sự kiện workflow hoặc cần đọc inbox.\
**Dữ liệu đầu vào** Chủ tài khoản, loại, nội dung, đích và trạng thái.\
**Kết quả và điều kiện kết thúc** UNREAD ↔ READ; email PENDING/SENT/FAILED.

#### Luồng chính

1. Khi có sự kiện nghiệp vụ, SmartFarm ghi thông báo cho người nhận tương ứng. Thông báo email thiết lập tài khoản hoặc nghiệp vụ có hàng đợi và trạng thái giao nhận, còn email checkout gửi link cho lượt thanh toán đủ điều kiện. Thư khôi phục gửi mã cho đúng email đăng nhập. Họ tên và dữ liệu xác thực trong hai mẫu tài khoản lấy từ hồ sơ và quá trình tạo thư.
2. Người dùng mở khung thông báo hoặc trang Xem tất cả thông báo. Hệ thống chỉ lấy thông báo của tài khoản hiện tại. Danh sách tải thêm theo trang; bộ lọc và tìm kiếm xác định tập kết quả đang xem.
3. Người dùng xem một thông báo, đánh dấu đã đọc hoặc đổi lại chưa đọc. Hệ thống cập nhật trạng thái và số chưa đọc. Thao tác đánh dấu tất cả áp dụng cả những mục chưa tải lên màn hình.
4. Nếu thông báo có đích, người dùng mở hồ sơ nghiệp vụ. Màn hình đích kiểm lại quyền và hiển thị trạng thái hiện hành của hồ sơ.
5. Nếu khách cần nhận lại email thanh toán, người có quyền trên hồ sơ kiểm tra link còn hiệu lực rồi dùng thao tác gửi lại theo luồng thanh toán đó. Email checkout dẫn đến link do PayOS cấp. URL quay về/hủy và link hồ sơ Smart Farm dùng `PUBLIC_BASE_URL` trong Docker. Hệ thống chỉ ghi nhận thanh toán từ callback đã xác minh hoặc đối soát hợp lệ, kể cả khi người dùng đã quay lại từ PayOS.

#### MF01-UC-029-A01 · Luồng thay thế

Cuộn lỗi giữ dữ liệu, thử lại; thay bộ lọc hủy request cũ. Thông báo cũ tách đích khi đọc; trạng thái và chuông đồng bộ.

#### MF01-UC-029-E01 · Luồng ngoại lệ

- **Gửi email lỗi hoặc không đến hộp thư.** Kiểm tra `PENDING`, `SENDING`, `SENT`, `FAILED` và số lần thử. Worker chỉ hẹn thử lại email thiết lập theo nhánh SMTP được hỗ trợ trong khi link còn hiệu lực. Email mã khôi phục báo lỗi khi không xác nhận được việc gửi, người dùng yêu cầu mã mới sau thời gian chờ. Bản ghi tiếp nhận HTTP và trạng thái SMTP không thể dùng làm bằng chứng thư đã vào hộp thư.
- **Thiếu URL HTTPS công khai.** Email thiết lập không gửi được link không hợp lệ. Người quản trị kiểm tra origin đã cấu hình và lịch sử gửi. Email thông báo cũ chỉ chuyển đường dẫn nội bộ đã nhận diện thành link tuyệt đối khi có origin HTTPS phù hợp.
- **Link hết hạn hoặc đã thay thế.** Chưa gửi lại link đó; kiểm tra lượt thanh toán hiện hành.
- **Người dùng thao tác thông báo của người khác.** Từ chối và giữ nguyên trạng thái đã đọc.

#### MF01-BR-029 · Quy tắc và chuyển trạng thái

Giữ lịch sử giao nhận. Thông báo nhắc và hết hạn gắn với lượt link hiện hành. Bằng chứng B9.4.3 về mẫu thư, người nhận và trạng thái đến từ TestMailbox hoặc SMTP loopback. Việc giao thư Gmail thật đến hộp thư đích chưa được nghiệm thu trong ca kiểm thử tự động.

| Trước | Sự kiện và tác nhân | Sau và tác động |
|---|---|---|
| Có sự kiện workflow hoặc cần đọc inbox | Admin/AE/KTV/FarmOwner/Worker thực hiện luồng và thỏa kiểm tra | UNREAD ↔ READ; email PENDING/SENT/FAILED |

**Ví dụ** FarmOwner tìm HĐ-42 không dấu, Admin không đọc được inbox riêng của khách.

**Tham chiếu** `NotificationsController.cs và WorkflowNotifications.cs`, Frontend `notifications`, [API](../api/API.md), [database](../architecture/DATABASE.md), [quy tắc](BUSINESS_RULES.md), [ma trận kiểm thử](#ma-tran-truy-vet).

<a id="chuong-5"></a>

<a id="kiem-tra-day-du"></a>

#### Xử lý và đối chiếu bổ sung · Thông báo theo đối tượng và link hiện hành

Inbox xem dữ liệu theo tài khoản, có phân trang. Đánh dấu một mục và toàn bộ là hai hành vi riêng; trạng thái chưa đọc dùng dữ liệu Backend. Link thông báo đưa người nhận về hồ sơ, còn API đích kiểm quyền riêng. Khi gửi lại email thanh toán, xác định link hiện hành; lỗi SMTP thuộc lịch sử giao nhận, không cập nhật trạng thái đã thanh toán.

Khi thông báo **Chờ kiểm tra thông tin bên thuê** hoặc **Khách hàng đã xác nhận hợp đồng** xuất hiện, Admin mở thông báo từ chuông hoặc trang **Thông báo**. Frontend đọc mã HĐ từ đích được cung cấp hoặc từ nội dung thông báo cũ. Thông báo kiểm tra thông tin mở mục **Bên B · Bên thuê dịch vụ**. Thông báo xác nhận chữ ký mở phần tổng quan hợp đồng. Khi hợp đồng có `requestId` và người dùng có quyền xem yêu cầu lắp đặt, nút **Chuyển đến yêu cầu lắp đặt** mở đúng hồ sơ tại `/app/installation-requests/:requestId`. Khi dữ liệu chưa có `requestId` hoặc thiếu quyền, nút được ẩn. Nếu thông báo không có mã hợp lệ, người nhận vẫn có thể đánh dấu đã đọc. Trang đích tải dữ liệu hiện hành. Khi người nhận mở thông báo chưa đọc, hệ thống cập nhật trạng thái thông báo thành đã đọc.

**TESTED** bằng `notifications.test.jsx` và `electronic-rentals.test.jsx`, cùng Edge 1440/768/390 px với API giả lập. Đã kiểm tra mở từ chuông và trang thông báo, chuyển đúng mục khi đang ở cùng hợp đồng, tải lại, và mở hồ sơ lắp đặt có mã khác mã hợp đồng.

**Căn cứ kiểm tra source.** NotificationsController, WorkflowNotifications, EmailDeliveryRepository; NotificationConfiguration và RentalPaymentEmailConfiguration; NotificationsPage.jsx, NotificationsPanel.jsx; notifications.test.jsx, EmailTests.cs và b942-notification-scroll-live.spec.js.

## Kiểm tra độ đầy đủ nghiệp vụ

Bảng này chỉ rõ phần đã có trong hành trình, nội dung được bổ sung hoặc làm rõ và phần còn phụ thuộc xác minh. Nhãn triển khai trong danh mục Use Case mô tả phạm vi của từng UC. Việc tìm thấy mã kiểm thử chỉ xác nhận có kịch bản trong repository. Đợt rà soát tài liệu này chưa chạy lại kiểm thử, môi trường thật hoặc phần cứng.

| Nghiệp vụ | Vị trí và khoảng trống rà soát | Căn cứ và giới hạn |
| --- | --- | --- |
| Tiếp nhận tư vấn | [Bước 01](#buoc-01) mô tả các trường nhập, tài khoản hiện có và lỗi dữ liệu riêng từng trường hợp | `ConsultationRepository.cs`, [UC-001](#uc-001) |
| Điều phối AE | [Bước 02](#buoc-02) tách phân công, SLA 5 giờ, mức tối đa 10, từ chối và giao lại | `ConsultationRepository.Assignment.cs` và `ConsultationAssignmentWorker.cs`. [UC-002](#uc-002) |
| Tư vấn tại vườn | [Bước 03](#buoc-03) đối chiếu đổi hình thức, phí, hết hạn link và đổi lịch trước/sau thanh toán | `ConsultationRepository.SiteVisit.cs`, `PayOsPaymentTests.cs`. [UC-003](#uc-003) |
| Khảo sát | [Bước 04](#buoc-04) giữ riêng ranh giới, dữ liệu dự kiến và tọa độ thực tế khi KTV xác minh | [UC-004](#uc-004), [UC-015](#uc-015). Kiểm GPS và phần cứng thực tế cần bằng chứng onsite |
| Báo giá | [Bước 05–06](#buoc-05) phân biệt gửi, duyệt, khách đồng ý, từ chối và xử lý lại phương án | `ProposalRepository.cs`. [UC-005](#uc-005), [UC-008](#uc-008) |
| Tồn kho | [Bước 07](#buoc-07) và [Bước 14](#buoc-14) tách tồn vật lý, tồn khả dụng, giữ SKU và xuất serial | `InventoryRepository.cs`, `RentalStock.cs`, `InstallationStockRepository.cs`, `inventory-holds.test.jsx` |
| Excel | [UC-006](#uc-006) dùng ba sheet, dropdown catalog, xem trước và xác nhận toàn bộ file | `InventoryThreeSheetWorkbook.cs`, `InventoryApiTests.cs` |
| Đặt cọc | [Bước 08](#buoc-08) tách lỗi tạo link, nhắc 12 giờ, hết hạn, cấp lại, sửa/hủy và đối soát | `ConsultationRepository.RentalDepositExpiry.cs`, `PayOsRentalDepositTests.cs`. [UC-007](#uc-007), [UC-008](#uc-008) |
| Cấp tài khoản | [Bước 09](#buoc-09) phân biệt cấp mới, thiết lập mật khẩu, liên kết tài khoản và xác minh đúng chủ vườn | [UC-009](#uc-009). Kiểm giao nhận email thật theo B9.4.3 |
| Hợp đồng | [Bước 10–11](#buoc-10) tách duyệt/trả sửa, PDF chưa ký có thể thu hồi, ký với đúng phiên bản và bảo toàn bản đã ký | `ElectronicRentalRepository.Tenant.cs` và `rental-contracts.test.jsx`. [UC-010](#uc-010), [UC-011](#uc-011) |
| Công tác | [Bước 12](#buoc-12) và [Bước 19](#buoc-19) tách chuẩn bị, đi, làm việc, về, giới hạn lịch và xử lý qua ngày | [UC-012](#uc-012), [UC-014](#uc-014), [UC-020](#uc-020) |
| Lắp đặt | [Bước 13–16](#buoc-13) tách duyệt số lượng, duyệt xuất serial, bàn giao, spare và vị trí lắp | `InstallationStockController.cs`, `InstallationDevicesController.cs`. Giữ Farm rental guard |
| Kiểm thử IoT/UAV | [Bước 17](#buoc-17) tách snapshot toàn Farm, từng lần bay, dữ liệu thiếu, chờ sync, retry và kết quả | `InstallationTestLifecycleTests.cs`, `InstallationTestEvaluationTests.cs`. Kiểm phần cứng MF02 còn mở |
| Thiết bị lỗi | [Bước 18](#buoc-18) tách sửa, thay spare cùng SKU, không đủ spare và chuyến bổ sung | [UC-018](#uc-018). Kết quả chạy lại phải gắn đúng cấu hình và lần thử |
| Nghiệm thu | [Bước 20](#buoc-20) tách Admin kiểm báo cáo, khách từ chối, điều chỉnh và nghiệm thu lại | `InstallationReportsController.cs`, `InstallationAcceptanceController.cs`. [UC-019](#uc-019) |
| Thanh toán còn lại | [Bước 21–22](#buoc-21) tách tạo link, đối soát, cấp lại, kích hoạt và số tiền 0 | `ElectronicRentalRepository.Payments.cs`, `ElectronicRentalRepository.Activation.cs`. Checkout thật thuộc B9.4.3 |
| Hủy trước kích hoạt | [Bước 28](#buoc-28) tách hủy có lý do, giữ bản ký và tạo yêu cầu thu hồi | `ElectronicRentalRepository.Cancellation.cs`. Không hoàn cọc và phí CropFlex khi điều khoản tương ứng có trong bản đã ký |
| CropFlex | [Bước 26](#buoc-26) mô tả phí, hạn mức, báo giá và hoàn tất hai nhánh | `CropFlexCalculator.cs`, `CropConversionMigrationTests.cs`, `e2e/public-consultation.spec.js`. E2E dùng PostgreSQL cô lập và PayOS mock |
| Thuê bổ sung | [Bước 24](#buoc-24) phân biệt kỳ tính bổ sung, phạm vi kiểm thử và thời điểm cấp quyền | `RentalSupplementRepository.Payments.cs`. [UC-024](#uc-024). Phải kiểm riêng phạm vi Farm được guard |
| Bổ sung Zone | [Bước 25](#buoc-25) phân biệt khảo sát, báo giá, phụ lục, kỳ Zone mới và phụ thuộc thiết bị Farm | `ZoneExpansionRepository.Payments.cs`. [UC-025](#uc-025) |
| Gia hạn | [Bước 27](#buoc-27) tách kỳ Zone, trước/sau hạn, thanh toán, đối soát và phụ lục | [UC-026](#uc-026). Lịch và công tác thu hồi thực địa tiếp tục thuộc B9.8 |
| Thu hồi | [Bước 29](#buoc-29) tách thu hồi từng Zone/toàn Farm, chuyến kiểm tra kỹ thuật, kiểm kê từng serial và hoàn kho | [UC-027](#uc-027). Backend và màn Admin/KTV dùng chung lịch và kho MF01. Xác minh firmware thật theo handover MF02 |
| Thông báo | [UC-029](#uc-029) mô tả sự kiện, quyền xem, link và lịch sử thông báo/email | `WorkflowNotifications.cs`, `NotificationsController.cs`, `notifications.test.jsx`, `b942-notification-scroll-live.spec.js` |
| MF02 | [UC-016](#uc-016), [UC-017](#uc-017) tách driver, pin, ACK, quyền thử và quyền vận hành | `InstallationGatewayConfigurationsController.cs` và [handover MF02](../devices/HANDOVER_MF02_BACKEND_DELTA.md). Kiểm tương thích firmware và dữ liệu thật còn mở |
## Đối chiếu, tích hợp MF02 và tình huống Farm A

### Quyền theo tác nhân

| Tác nhân | Được làm | Kiểm tra phạm vi |
|---|---|---|
| Guest | Gửi yêu cầu và mở checkout công khai hợp lệ | Không có quyền vào dữ liệu hồ sơ nội bộ. Token và vòng đời checkout phải hợp lệ |
| Admin | Giao AE/KTV, duyệt, quản lý kho, đối soát, phát hành hợp đồng, quyết định hồ sơ quá hạn | Đúng policy và trạng thái. Không thay khách ký |
| AE | Nhận hồ sơ, tư vấn, khảo sát và đề xuất | Hồ sơ được giao, đủ điều kiện lịch và revision |
| KTV | Tiếp nhận, yêu cầu kho, chọn serial, lắp, kiểm thử và báo cáo | Nhiệm vụ được giao và đúng chuyến, kho, serial |
| FarmOwner | Xem hồ sơ riêng, bổ sung bên thuê, ký, nghiệm thu và xem quyền/dữ liệu thuê | Scope tài khoản, quyền Farm/Zone, quyền lịch sử theo thời điểm |
| Worker | Nhắc hạn, đối soát, đồng bộ và xử lý tác vụ nền đủ điều kiện | Kiểm tra mốc và lịch sử từng attempt, không thay Admin quyết định hủy |
| PayOS | Xác nhận kết quả giao dịch theo contract | Chữ ký webhook, đối chiếu định danh, số tiền và kết quả provider |
| UAV Gateway | Polling, gửi dữ liệu kiểm thử hoặc vận hành theo quyền | Credential thiết bị, assignment, loại dữ liệu và phạm vi có hiệu lực |

### Các nguồn mâu thuẫn và giới hạn

- **Giá tuyến hiện hành.** `SiteVisitPricing.cs` định nghĩa `ROAD-40-65-100-v3`: <40 km miễn phí; 40–65 km inclusive 100.000 ₫; >65–100 km 200.000 ₫; >100 km 200.000 ₫ + 3.000 ₫/km vượt, làm tròn VNĐ. 165 km = 395.000 ₫. Đường về chỉ phục vụ lịch. Nếu không xác định được tuyến/giá thì giữ dữ liệu khảo sát, chưa xác nhận phí cho đến khi có dữ liệu hoặc điều chỉnh có căn cứ.
- **PARTIALLY_IMPLEMENTED — Farm dùng chung.** Hỗ trợ placement và test có phạm vi Farm, nhưng Farm rental guard vẫn đóng. Các ca fixture đi qua guard không chứng minh luồng production đã mở.
- **PENDING_VERIFICATION — MF02/video.** Điều khoản 7 ngày/21 video và lưu 30/90 ngày đã vào hợp đồng. Lịch thật, lưu Google Drive, xử lý xóa, video trả phí, hạ cánh, waypoint, Home Point, Wi-Fi và đồng bộ ngoài vườn còn đối chiếu theo handover.
- **Các mốc còn mở.** Trọng xác minh bay kiểm tra B9.8 và cập nhật chứng cứ firmware/phần cứng trong handover MF02. Cần đối chiếu snapshot khi xử lý quyền lợi CropFlex đã mua. Nếu bản hợp đồng đã ký thiếu điều khoản không hoàn tương ứng, hồ sơ đi qua xử lý tài chính thủ công.

<a id="kiem-chung-b943-b944"></a>

### Mức triển khai và kiểm chứng B9.4.3–B9.4.4

| Nghiệp vụ | Đã triển khai | Đã kiểm chứng | Tạm hoãn hoặc còn xác minh |
|---|---|---|---|
| [Nhập kho](#uc-006) | Mẫu ba sheet, preview, lưu nguyên tử, lặp cùng tệp trả phiếu cũ, catalog động. Bản có Excel ba sheet đã chạy trên Docker. | `InventoryApiTests.cs`, `inventory-catalog.spec.js` và ca E2E cùng hồ sơ bắt đầu bằng nhập kho. | Tương thích điện, driver và pin trên phần cứng thật thuộc bước lắp đặt. |
| [Cấp tài khoản và mật khẩu](#uc-009) | Cấp hoặc liên kết sau đối soát, thiết lập một lần, mã khôi phục sáu số, gửi lại và đổi mật khẩu. | `AccountProvisioningTests.cs`, `PasswordTests.cs`, `EmailTests.cs` và `password.spec.js` dùng SMTP giả hoặc TestMailbox. | Giao thư Gmail vào hộp thư thật chưa được nghiệm thu qua các ca cô lập. |
| [Cọc](#uc-007), [lắp đặt](#buoc-15) và [số dư](#uc-021) | Chuỗi nghiệp vụ giữ kho, hợp đồng điện tử, lắp đặt, nghiệm thu và kích hoạt. Docker đã đăng ký webhook, xác thực và trả HTTP 200 cho callback mẫu đăng ký. | Ca Edge `public-consultation.spec.js` đi từ một hồ sơ tư vấn qua cọc, ký, xuất kho, gán và ACK cấu hình, gửi dữ liệu kiểm thử, nghiệm thu, số dư, kích hoạt và đọc quyền của chủ vườn/gateway. PostgreSQL cô lập, PayOS mock và thiết bị giả lập. | Giao dịch PayOS thật và bốn thiết bị thật chưa được xác minh. Production vẫn áp dụng Farm rental guard. Chỉ fixture dùng cấu hình kiểm thử cho ca bốn thiết bị. |
| [MF03](#uc-028) | Báo sự cố từ hợp đồng điện tử MF01 và sửa tại chỗ. Tương thích báo trên hợp đồng giấy đã bàn giao. | Ca Edge trên cùng hồ sơ đóng công việc bằng sửa tại chỗ. `DeviceIncidentTests.cs` và `OperationalWorkflowTests.cs` kiểm quyền và nhánh hồ sơ giấy. | MF03-34 đã triển khai thay cùng SKU sau kích hoạt. Nghiệm thu firmware và phần cứng tại vườn còn `UNVERIFIED`. |

### Giao tiếp MF01 và MF02

1. Catalog SKU mang DriverCode và chức năng đo. Board profile kiểm khả năng chân. Serial nhận diện tài sản vật lý. Sensor channel nhận diện từng phép đo và lưu theo cấu hình đã xác nhận. MF02 cần xác minh driver trên firmware trước khi tuyên bố tương thích vật lý.
2. UAV và UAV Gateway thuộc phạm vi dùng chung Farm theo thiết kế. Sensor Gateway/node và channel chịu scope theo Zone/assignment. Khi đăng ký liên kết hoặc đổi thiết bị, lưu lịch sử và phiên bản; ACK chỉ xác nhận giao tiếp với phiên bản, chưa chứng minh connector/chân và phép đo chính xác.
3. Trước kích hoạt, gateway chỉ dùng quyền kiểm thử được cấp cho nhiệm vụ và snapshot attempt. KTV bắt đầu, gateway poll/ACK, upload, nhận biên nhận và gửi hoàn tất. Deadline mặc định 120 giây từ sync-start. Tối đa ba lần retry do KTV yêu cầu, ngoài lần tự động. Dữ liệu đến muộn không được ghép sang lần bay mới. Sửa hoặc thay thiết bị làm basis cũ mất hiệu lực nếu không còn khớp.
4. Operational dựa trên thuê có hiệu lực và assignment. Grant offline, time anchor và thời điểm quan sát được xác minh theo chính sách đồng bộ. Dữ liệu thu hợp lệ trước hạn có thể đến sau, nếu chứng minh thời điểm và phạm vi; dữ liệu thu mới sau hạn Zone không được cấp quyền. Dedupe theo định danh/snapshot đồng bộ. Lịch sử gắn quyền tại thời điểm thu, không chuyển theo serial.
5. Quyền lợi video căn mốc kích hoạt Farm đầu tiên, không reset bằng bổ sung Zone, chuyển cây hay gia hạn. MF02 chịu trách nhiệm kiểm chứng lịch bay, phần cứng, wifi, lưu video và webhook dịch vụ theo [handover](../devices/HANDOVER_MF02_BACKEND_DELTA.md).

### Tình huống xuyên suốt Farm A

Giả sử Zone A thuê 3 tháng, B 6 tháng, C 9 tháng. Giá minh họa cho thiết bị Zone lần lượt 1.500.000 ₫, 2.400.000 ₫ và 3.600.000 ₫. Bộ UAV/UAV Gateway dùng chung theo thiết kế 2.500.000 ₫ cho kỳ Farm 9 tháng. Tổng thuê 10.000.000 ₫, tỷ lệ cọc snapshot 30%. Đợt đầu 3.000.000 ₫ và đợt cuối 7.000.000 ₫. Kịch bản có thiết bị dùng chung minh họa thiết kế, runtime vẫn chịu Farm rental guard.

1. Khách gửi nhu cầu. Admin giao AE đủ tải, AE tiếp nhận trong 5 giờ. AE khảo sát hoặc tư vấn online, ghi ranh giới và thiết bị đề xuất, lập phương án và gửi Admin.
2. Admin duyệt, Backend giữ đủ lượng SKU và mở link cọc. Thiếu hàng thì giữ quyết định chưa hoàn tất và xử lý lượng đề xuất. Link hết hạn không nhả kho. Nếu khách muốn điều chỉnh, đối soát và xác nhận link đóng chưa thu trước khi giải phóng và trả AE sửa revision.
3. Có thanh toán xác minh, Admin liên kết/cấp tài khoản. Khách bổ sung CCCD và địa chỉ, Admin duyệt, phát hành PDF, khách ký bản đúng phiên bản/hash. Tệp đã ký giữ nguyên.
4. Admin phân công KTV. KTV xin số lượng chính và spare có lý do, rồi chọn serial và được Admin duyệt xuất khi đến mốc chuẩn bị. KTV xác minh điểm, liên kết gateway, kiểm driver và chân.
5. KTV bay đủ A, B, C. Nếu sensor B có lỗi vật lý, ghi mô tả, thay spare cùng SKU, xác nhận điểm và chạy lại toàn Farm. Thiếu spare thì giữ thiết bị tốt và báo chưa hoàn thành để Admin xếp chuyến bổ sung. Nếu thiếu dữ liệu hoặc sync hỏng, phân biệt lỗi đo với lỗi đồng bộ, xử lý trong attempt hợp lệ hoặc bay lại.
6. KTV gửi báo cáo. Admin có thể duyệt khi KTV đang về. Nếu chuyến qua đêm ảnh hưởng lịch kế tiếp, Admin điều phối. Spare tốt chỉ về tồn khả dụng sau mốc về trụ sở; đồ lỗi chờ kiểm tra. FarmOwner có thể từ chối nghiệm thu kèm lý do và yêu cầu khắc phục.
7. Nghiệm thu hợp lệ tạo checkout 7.000.000 ₫. Quá hạn giữ hợp đồng chờ xử lý. Admin có thể cấp lại hoặc hủy sau đối soát. Nếu đã trả mà kích hoạt lỗi, giữ xác nhận thanh toán, xử lý kích hoạt lại. Khi đủ điều kiện, ghi ngày thuê thật và mở quyền.
8. Zone A hết trước, ngừng thu mới của A và giữ lịch sử thuộc quyền. B/C tiếp tục. Khi đủ căn cứ thu hồi, đối chiếu serial từng Zone và bộ dùng chung, xếp công tác và xử lý tồn theo thu hồi vật lý.

<a id="ma-tran-truy-vet"></a>

### Ma trận truy vết

Cột Backend chỉ điểm bắt đầu đọc logic. API chính xác xem [API](../api/API.md), bảng và migration xem [DATABASE](../architecture/DATABASE.md). Dùng các test dưới bảng để xác minh theo nhóm. Mức xác minh là baseline test, chưa xác nhận Gmail, PayOS, Docker và phần cứng thực tế.

| UC và BR | Tác nhân | Backend | Frontend | Phân loại |
|---|---|---|---|---|
| [UC-001](#uc-001) / BR-001 | Guest/FarmOwner | `Chỉ hồ sơ cùng OwnerId được dùng để gợi ý số. Guest không có quyền xem hồ sơ nội bộ.` | `NEW → chờ Admin phân công` | IMPLEMENTED |
| [UC-002](#uc-002) / BR-002 | Admin/AE | `Giới hạn 10 hồ sơ mở khác giới hạn một chuyến tại vườn mỗi ngày. Không gán lại AE vừa trả hồ sơ theo luồng trả đã duyệt.` | `NEW → PENDING_ACCEPTANCE → AE nhận, CANCELLED khi Admin duyệt kết thúc` | IMPLEMENTED |
| [UC-003](#uc-003) / BR-003 | AE/Admin/Khách | `Return URL không xác nhận thanh toán. Tiền khảo sát độc lập với cọc và tiền thuê.` | `Revision trình duyệt → được duyệt → chốt lịch, giao dịch chưa rõ giữ khóa` | IMPLEMENTED |
| [UC-004](#uc-004) / BR-004 | AE/KTV/Admin | `Phân biệt dữ liệu khách, đề xuất và xác minh thực tế. Ranh giới đã duyệt giữ theo revision.` | `Bản nháp → gửi duyệt → duyệt hoặc trả sửa` | PARTIALLY_IMPLEMENTED |
| [UC-005](#uc-005) / BR-005 | AE/Admin | `Phí đi tính theo đường một chiều, không cộng đường về; lịch vẫn dùng cả hai chiều. Tổng tiền thuê = tổng thành tiền các dòng; phí công tác được ghi riêng.` | `Báo cáo trình duyệt → duyệt tạo phương án hoặc trả sửa` | PARTIALLY_IMPLEMENTED |
| [UC-006](#uc-006) / BR-006 | Admin/MF02 | `InventoryRepository.Workbook.cs` | `Serial mới hợp lệ → Available, Excel ba sheet trong một giao dịch` | IMPLEMENTED |
| [UC-007](#uc-007) / BR-007 | Admin/PayOS/Worker/Khách | `Cọc = tiền thuê × tỷ lệ snapshot, làm tròn VNĐ midpoint away from zero; đợt đầu chỉ thu tiền cọc. Mặc định 30%, cấu hình 0,01–100%; nhắc trước 12 giờ theo hạn thực tế, mặc định 48 giờ.` | `WAITING_DEPOSIT → DEPOSIT_CONFIRMED, hold CONFIRMED, giao dịch SUCCEEDED` | IMPLEMENTED |
| [UC-008](#uc-008) / BR-008 | Admin/AE | `Giữ revision, giao dịch và ranh giới cũ; điều chỉnh thương mại không buộc khảo sát lại. Hủy phải có lý do.` | `Phương án cũ SUPERSEDED khi được thay thế, giữ lịch sử` | IMPLEMENTED |
| [UC-009](#uc-009) / BR-009 | Admin/FarmOwner | `Tài khoản có quyền vào hồ sơ chưa kích hoạt; quyền IoT/UAV chính thức mở khi thuê có hiệu lực.` | `Hồ sơ cọc xác nhận → liên kết chủ và bước thông tin bên thuê` | IMPLEMENTED |
| [UC-010](#uc-010) / BR-010 | FarmOwner/Admin | `Không cập nhật thông tin đăng nhập hoặc tiền snapshot khi sửa thông tin bên thuê.` | `Bổ sung → gửi duyệt → duyệt hoặc yêu cầu sửa` | IMPLEMENTED |
| [UC-011](#uc-011) / BR-011 | Admin/FarmOwner | `Không sửa PDF đã ký khi kích hoạt hoặc thu tiền. Ngày thuê thực tế hiển thị trên web.` | `Bản chưa ký → ký hoặc thu hồi, bản thu hồi không ký được` | IMPLEMENTED |
| [UC-012](#uc-012) / BR-012 | Admin/KTV | `Lịch và tiếp nhận không thay thế yêu cầu cấp kho; chưa ký ngăn phân công.` | `Phân công → tiếp nhận hoặc từ chối/quá hạn` | IMPLEMENTED |
| [UC-013](#uc-013) / BR-013 | KTV/Admin | `Giữ lượng và xuất serial là hai sự kiện; không trừ lần nữa tại kích hoạt.` | `Yêu cầu lượng duyệt → chọn serial → duyệt xuất` | IMPLEMENTED |
| [UC-014](#uc-014) / BR-014 | AE/KTV/Admin | `Mỗi người một chuyến onsite/ngày theo giờ Việt Nam; online không tính. Không mặc định số giờ chuẩn bị. Báo cáo và về trụ sở là hai mốc.` | `Mốc thực tế theo lịch sử, không mở khóa lúc 0 giờ` | PARTIALLY_IMPLEMENTED |
| [UC-015](#uc-015) / BR-015 | KTV/Admin | `Giữ báo cáo AE, GPS gốc và điểm xác nhận riêng. Không lấy điểm đề xuất làm bằng chứng đã lắp.` | `Điểm dự kiến → điểm xác nhận → cần xác nhận lại nếu thay thế` | IMPLEMENTED |
| [UC-016](#uc-016) / BR-016 | KTV/MF02 | `DHT11 một chân digital cho hai chức năng; độ ẩm đất analog theo board, không cấp hai sensor một A0. Backend lưu/ACK không chứng minh firmware thao tác vật lý.` | `Lưu phiên bản → Gateway báo nhận, đổi phiên bản cần báo lại` | PARTIALLY_IMPLEMENTED |
| [UC-017](#uc-017) / BR-017 | KTV/Raspberry Pi | `Không nhập tay số đo. InstallationTest không cấp quyền Operational hoặc tiêu hao chuyến chính thức. Tối đa ba retry do KTV, ngoài lượt tự động ban đầu.` | `Lifecycle và trạng thái chính xác xem mã InstallationTestLifecycle/attempt, không gộp các lần thất bại` | PARTIALLY_IMPLEMENTED |
| [UC-018](#uc-018) / BR-018 | KTV/Admin | `Mô tả lỗi tự do; thiếu dữ liệu và hỏng vật lý là hai kết luận khác nhau.` | `Kết quả cũ mất hiệu lực khi cấu hình/serial đổi → test mới` | IMPLEMENTED |
| [UC-019](#uc-019) / BR-019 | KTV/Admin/FarmOwner | `Nghiệm thu khác kích hoạt; nếu còn tiền thì chờ xác nhận đợt 2.` | `AWAITING_CUSTOMER_ACCEPTANCE → quyết định nghiệm thu hoặc phản ánh` | IMPLEMENTED |
| [UC-020](#uc-020) / BR-020 | KTV/Admin | `Báo cáo hoặc Admin duyệt báo cáo không trả kho; giữ lịch sử serial.` | `Spare tốt → Available, lỗi → chờ kiểm tra theo bản ghi kho` | IMPLEMENTED |
| [UC-021](#uc-021) / BR-021 | FarmOwner/Admin/PayOS/Worker | `Điều khoản không hoàn tiền cọc và phí CropFlex đã thu (nếu có) áp dụng theo PDF/phiên bản điều khoản đã ký; bản cũ không hồi tố, tài chính xử lý thủ công. Khi hủy chỉ tạo yêu cầu thu hồi serial.` | `Checkout PENDING → SUCCEEDED/EXPIRED, ký chưa kích hoạt → kích hoạt hoặc hủy chờ thu hồi` | IMPLEMENTED |
| [UC-022](#uc-022) / BR-022 | FarmOwner/MF02 | `Lịch thu thập định kỳ đã chốt vào 08:00, 12:00 và 16:00 giờ Việt Nam. Quay tổng quan miễn phí trong 7 ngày đầu, tối đa 21 video/Farm. Lưu video miễn phí 30 ngày và video trả phí 90 ngày; xóa file hết hạn bảo toàn lịch sử. Bộ lập lịch, thực thi UAV và tích hợp lưu trữ video thuộc B10/MF02.` | `Zone hết hiệu lực → chặn thu mới theo scope, hợp đồng và lịch sử giữ` | PARTIALLY_IMPLEMENTED |
| [UC-023](#uc-023) / BR-023 | FarmOwner/AE/Admin/KTV | Phí gói khác tiền cọc. Hỗ trợ bị chặn bởi hạn mức tiền còn lại. Phương án đã chấp nhận hoặc đã xuất serial được khóa. [Công thức và snapshot tại Bước 26](#buoc-26) | Báo giá → chấp nhận và quyết toán đến `Completed`, hoặc từ chối/hết hạn | IMPLEMENTED / TESTED (phần mềm) |
| [UC-024](#uc-024) / BR-024 | FarmOwner/Admin/KTV | `Tiền theo kỳ còn lại; không kéo dài Zone hoặc reset quyền video; chứng từ bổ sung tách hợp đồng chính.` | `Yêu cầu → báo giá → lắp/kiểm → nghiệm thu → thanh toán và quyền bổ sung` | PARTIALLY_IMPLEMENTED |
| [UC-025](#uc-025) / BR-025 | FarmOwner/AE/Admin/KTV | `Không tự gia hạn Farm, không reset video. Zone mới giới hạn theo Farm theo thiết kế đã chốt.` | `Báo giá → lắp → nghiệm thu → công bố đủ điều kiện` | PARTIALLY_IMPLEMENTED |
| [UC-026](#uc-026) / BR-026 | FarmOwner/Admin | Gia hạn Zone theo giá đã chốt. Giữ cọc, CropFlex và quyền lợi video theo hợp đồng. | Đề nghị → báo giá và thanh toán → kỳ mới sau xác minh | IMPLEMENTED |
| [UC-027](#uc-027) / BR-027 | Admin/KTV | Kiểm quyền theo từng Zone. Giữ Gateway còn phục vụ Zone hợp lệ. Kho nhận serial đủ điều kiện sau khi KTV về HQ | Lịch, bằng chứng serial, báo cáo, Mission kỹ thuật và kiểm kê | Backend và Frontend B9.8. Phần cứng thật UNVERIFIED |
| [UC-028](#uc-028) / BR-028 | FarmOwner/Admin/KTV | `Đổi lỗi 7 ngày đầu, sửa/thay miễn phí khi thuộc công ty, bảo trì chu kỳ 3 tháng theo điều khoản; không thu phí di chuyển theo trường hợp đã thống nhất.` | `Sự cố → công việc dịch vụ → xử lý và lịch sử` | PARTIALLY_IMPLEMENTED |
| [UC-029](#uc-029) / BR-029 | Admin/AE/KTV/FarmOwner/Worker | `Không xóa lịch sử; nhắc/expiry phát theo lượt link hiệu lực, đối soát trước khi thông báo. Gmail thật chưa nghiệm thu.` | `UNREAD ↔ READ, email PENDING/SENT/FAILED` | IMPLEMENTED |

#### Bằng chứng kiểm thử theo nhóm

- **Tư vấn, lịch và giữ kho**: `ConsultationTests.cs`, `OnlineConsultationReportTests.cs`, `PayOsRentalDepositTests.cs`. Kiểm phân công đồng thời, phạm vi hồ sơ, điều chỉnh và thanh toán mock.
- **Hợp đồng, lắp đặt và kích hoạt**: `PaidInstallationWorkflowTests.cs` và fixture Edge `b942-deposit-live.spec.js`, `b942-balance-live.spec.js`. Chạy API và PostgreSQL cô lập, lưu bằng chứng cho trạng thái nghiệp vụ, không thay cho kết nối dịch vụ thật.
- **CropFlex, mở rộng và quyền.** `CropConversionMigrationTests.cs`, `ZoneExpansionTests.cs`, `RentalEntitlementTests.cs`. Phase 2 có thêm E2E cho cả hai nhánh chuyển cây đến `Completed` với PostgreSQL cô lập và PayOS mock. Mức bằng chứng phần cứng vẫn là UNVERIFIED.
- **Thông báo**: `AlertTests.cs` và `b942-notification-scroll-live.spec.js`. Kiểm ownership, cursor, tìm kiếm tiếng Việt, đọc toàn bộ, menu và Edge ở 1440/768/390 px.

### Danh mục chuyển trạng thái kỹ thuật

| UC | Trước | Sự kiện và điều kiện | Sau | Tác động |
|---|---|---|---|---|
| 002 | NEW | Admin giao AE còn năng lực, ghi lần giao | PENDING_ACCEPTANCE | Bắt đầu SLA gắn lần giao |
| 007 | WAITING_DEPOSIT | Webhook hợp lệ hoặc đối soát xác minh đúng order, số tiền, link và hold | DEPOSIT_CONFIRMED | Giao dịch SUCCEEDED và hold CONFIRMED trong transaction |
| 007 | PENDING | Provider xác nhận hết hạn/chưa thu | EXPIRED | Vẫn giữ kho cho quyết định Admin |
| 017 | Prepared | KTV ghi bắt đầu bay hợp lệ | Flying | Lưu mốc khởi hành attempt |
| 017 | Flying | KTV ghi kết thúc, có execution request ID | Syncing | Mở lượt sync ban đầu Pending |
| 017 | Syncing, lượt Pending | Gateway xác nhận bắt đầu đúng request | Syncing, lượt Processing | Lưu deadline, xác nhận lặp không gia hạn |
| 017 | Syncing, lượt Processing | Biên nhận hợp lệ và hoàn tất trước deadline | Synchronized, lượt Succeeded | Đánh giá độ đủ của các phép đo riêng với thành công vận chuyển |
| 017 | Syncing | Thất bại hoặc hết deadline | RetryAvailable hoặc SyncFailed | Còn lượt retry thì giữ attempt, hết lượt thì kết thúc nhánh retry |
| 017 | RetryAvailable | KTV yêu cầu đúng attempt và chưa dùng ba retry | Syncing | Tạo request mới, giữ lịch sử các request cũ |
| 021 | LINK_CREATION_FAILED | Admin retry sau khôi phục cấu hình | CREATING khi reserve order mới | Xóa marker cấu hình khi có lượt thực, giữ nghiệm thu |
| 021 | Đã ký và chưa kích hoạt | Admin xác nhận DECLINED hoặc UNREACHABLE, có lý do, mọi attempt inactive và chưa thu | CANCELLED_AWAITING_RETRIEVAL | Ghi snapshot serial cần thu hồi, giữ PDF đã ký |
| 029 | UNREAD / READ | Chủ inbox đọc, đổi lại chưa đọc hoặc đọc toàn bộ | READ / UNREAD | Chỉ cập nhật phạm vi thông báo web của tài khoản |

### Mốc tích hợp API cần tra nhanh

- UC-010/011: `GET/POST /api/electronic-rentals/{id}/tenant`, `POST /tenant/review`, `POST /publish`, `POST /revoke`. Form gửi CCCD 12 chữ số. Sau duyệt API che trừ bốn số cuối, bản PDF có dữ liệu theo quyền đọc tài liệu. Thu hồi cần version và lý do. Lịch sử tài liệu là quyền Admin.
- UC-019/020: `GET /api/installation-jobs/{jobId}/field-work`, `GET /api/installation-acceptances/{jobId}`; `POST /api/installation-jobs/{jobId}/field-work/trip/finish-return` dùng expectedRevision và manifest. Các condition thực tế là good, damaged, missing; hỏng mới cần lý do. Manifest không hợp lệ thất bại cả lượt. Payload legacy thiếu manifest giữ serial tồn đọng ngoài khả dụng. `PUT /api/admin/inventory/devices/{id}/status` kiểm inspectionPassed và kết quả kiểm tra trước khi hoàn khả dụng.
- UC-021: `GET /api/electronic-rentals/{id}` trả farmEndsAt, paymentStage và canCancel. `POST /checkout` yêu cầu Admin; FarmOwner nhận 403. `POST /cancel` xác minh PayOS và lưu yêu cầu thu hồi, lý do và chỉ báo xử lý tài chính.
- UC-029: `GET /api/notifications?feed=true` trả items, unreadCount, nextCursor theo beforeCreatedAt và beforeId. `term`, `group`, `unreadOnly` áp dụng server-side; `summary=true` trả tổng chưa đọc. PATCH `/api/notifications/{id}/read`, `/{id}/unread` và `/api/notifications/read` cập nhật trong phạm vi người dùng, bảo toàn lịch sử.

### Danh mục Business Rules

Các hàng UC/BR trong ma trận dẫn thẳng vào quy tắc gắn theo từng phạm vi. Quy tắc bị thay thế và quyết định chưa chốt nằm tại mục đối chiếu. Khi viết test, tách kiểm tra trạng thái hồ sơ, dữ liệu giữ lại, quyền sở hữu và tác động kho/tiền thành assertion độc lập.

### Checklist còn cần đào sâu

- Lập danh mục từng nhánh A/E riêng cho các UC đang gom nhiều nhánh; xác nhận điểm rẽ và điểm quay lại bằng method/test tương ứng.
- Bổ sung tên entity, bảng và API chính xác cho từng UC ngoài nhóm API đã liệt kê, kèm phương thức và điều kiện cạnh tranh.
- Lập ma trận sự kiện thông báo theo producer với người nhận, lỗi, retry và khóa chống trùng; xác minh các sự kiện chưa có producer rõ.
- Khi đối soát quyền lợi lịch sử, dùng snapshot đã chốt và công thức quy đổi trên hồ sơ. Hạn mức hiện hành tính bằng tiền. Quy tắc đếm lượt cần quyết định riêng nếu phát sinh. Kiểm chứng bay sau thu hồi trên phần cứng theo handover MF02.

### Supplement checkout OrderCode collision recovery (2026-12-10)

Stage B evidence: baseline run 48362373498 contains eleven request failures with
DbUpdateException -> Npgsql.PostgresException, SQLSTATE 23505,
constraint IX_payos_transactions_OrderCode, at RentalSupplementRepository.CheckoutAsync.
The failing trace IDs include 0HNQM3BAISEAA and 0HNQM3BAISHD1. The shared fixture's
balance recovery scenario occupies all 1000 candidate codes for a frozen millisecond;
other supplement scenarios can subsequently use that same timestamp. This exposes
a real checkout defect rather than a permission/payment-validation failure.

For an eligible FarmOwner, service checkout and final rent checkout retain their
existing authorization, quote acceptance/revision/expiry, active Zone, stock and
acceptance guards. Within the existing locked transaction, reserve the payment
row before contacting PayOS. If and only if its OrderCode unique index collides,
retry at most three times after the initial attempt, moving to the next millisecond
and relying on EF's transaction savepoint. No provider call occurs before reservation
commit. Other constraints/errors propagate; exhausted collisions roll back and
retain sanitized API errors. Do not retry provider calls as part of this recovery.

Existing pending links are reused; uncertain provider outcomes still require
reconciliation. Webhook amount/link/time validation, duplicate callbacks, late
payment protection, customer decline and inventory reservation/release stay unchanged.
No schema migration, new endpoint or payment status is introduced.

Regression coverage forces collisions for both supplement service and rent checkout,
checks one provider creation, one reserved order and reuse of the same pending link,
then completes the existing full workflow including duplicate webhook assertions.
Validation results are recorded in docs/development/CI.md after execution.


## One-click ESP8266 bootstrap — IMPLEMENTED, hardware UNVERIFIED

**Tác nhân:** Admin trên web; người vận hành Pi cấp bản cấu hình; KTV thao tác thiết bị tại chỗ. Quyền Copy là ManageDevices (Administrator), không mở rộng quyền AE/Owner/KTV. Bootstrap không thay bước lắp đặt/nghiệm thu hay signed runtime provisioning.

**Tiền điều kiện:** Sensor Node đã được lắp đặt, hoạt động, có quyền thuê hiện hành và đăng ký Sensor Gateway → Pi trong collection-targets. Pi có trusted-node ESP8266 với Device Code/Farm/Zone/sourceGatewayId đúng Backend, token và provisioningSecret riêng biệt; provisioning_enabled=true. SSID/password phải lấy từ cấu hình AP thật, không từ file mẫu. Backend cấu hình kho bootstrap và Data Protection bền vững (xem API).

**Trường bắt buộc:** schemaVersion=1; deviceCode (1–64 ASCII, chữ/số đầu, chỉ chữ/số/-_.:); nodeId/farmId/zoneId số nguyên dương; gatewaySsid ASCII 1–32; gatewayPassword ASCII 8–63; gatewayBaseUrl HTTP không userinfo/query/fragment/path; deviceSecret ASCII không khoảng trắng 1–128; provisioningSecret ASCII không khoảng trắng 32–128. Ba secret khác nhau. Pi xuất URL từ sensor_ip đang phục vụ registration. Không đưa chân cảm biến hay cấu hình driver vào bootstrap.

**Luồng chính:**
1. Người vận hành cấu hình ESP_SETUP_GATEWAY_SSID và ESP_SETUP_GATEWAY_PASSWORD bằng AP thật trong môi trường bảo mật của Pi, rồi chạy `python -m gateway.main --config /etc/pi-gateway/gateway.json publish-setup DEVICE_CODE`.
2. Pi lấy collection-targets qua gateway authentication, đối chiếu đúng node, gửi nguyên credential trusted-node qua HTTPS. Không sinh hoặc rotate credential. Backend kiểm lại gateway/scope/installation/entitlement, mã hóa cấu hình bằng Data Protection rồi thay file nguyên tử. Không sửa database nghiệp vụ.
3. Admin mở chi tiết Sensor Node có rental, chọn **Copy cấu hình ESP8266**. Backend kiểm role, farm scope và collection-targets hiện hành. Dialog tải theo yêu cầu, che ba secret mặc định, chỉ giữ trong bộ nhớ đến khi đóng; không đưa vào query cache/localStorage.
4. Admin chọn **Sao chép JSON cấu hình** trên HTTPS, chuyển cấu hình cho KTV qua kênh được phép. KTV kết nối SmartFarm-Setup-{ChipID}, mở http://192.168.4.1, dán Quick Setup, Preview, kiểm tra định danh. Thiết bị đã cấu hình vẫn yêu cầu currentDeviceSecret.
5. KTV Save. ESP kiểm lại cùng DeviceSettings validator, giữ identity bất biến, atomic write/readback, đóng AP và reboot STA theo luồng cũ. Preview không ghi dữ liệu. Manual Setup còn nguyên.
6. KTV xóa clipboard; xác minh registration, signed configuration/ACK và measurement upload theo luồng hiện hành. Không giả lập kết quả phần cứng.

**Ngoại lệ và phục hồi:**
- Thiếu trusted mapping/Wi-Fi/secret hoặc chưa publish: không tạo giá trị giả. Người vận hành sửa nguồn Pi và publish lại, rồi Admin mở lại dialog. Không khôi phục secret từ hash.
- Sai gateway/node/farm/zone hoặc entitlement hết hiệu lực: 403; chỉnh quan hệ được phép trong quy trình quản trị, không bypass hay sửa identity trên ESP.
- Backend chưa có kho, file hỏng/không giải mã được, bản publish quá 24 giờ hoặc timestamp tương lai: 409. Quản trị kiểm tra kho/khóa rồi Pi publish lại. Đóng/mở dialog để tải lại.
- Clipboard bị từ chối: hiển thị lỗi, giữ nút thử lại; mở HTTPS và cấp quyền clipboard. Không ghi payload ra console.
- JSON sai version/kiểu/quá 2048 byte: ESP từ chối, không ghi file. Sửa bằng bản export đúng; không bỏ validation.
- Identity khác thiết bị đã cấu hình: IDENTITY_LOCKED, không thay cấu hình/queue. Tái cấp phát cần quy trình riêng, chưa triển khai qua portal này.
- Secret hiện tại sai, mất nguồn, lỗi lưu/readback: cơ chế authorization/recovery hiện có giữ nguyên. Kiểm tra thiết bị và dùng lại quy trình Local Device Setup, không format/erase/uploadfs.
- Thay credential trên Pi: người vận hành phải publish lại trước Copy. TTL chỉ giới hạn độ cũ, không phát hiện tức thời thay đổi ngoài hệ thống; không có cam kết đồng bộ tự động. Không rotate bằng Copy.

**Tác động dữ liệu:** chỉ thêm file bootstrap mã hóa ở Backend và cập nhật /device-settings.json khi Save thành công trên ESP. Không thay measurement schema, sequence high-water, pending queue, registration/collection/ACK hoặc signed provisioning protocol. Setup AP vẫn mở theo yêu cầu cấu hình trước đó: HTTP không mã hóa, chỉ thao tác tại nơi tin cậy.

**Bằng chứng/giới hạn:** unit Backend kiểm validation/scope/expiry và encrypted-store restart/corruption; Pi test publication không rotate; UI test masking/copy/error; host ESP kiểm preview không lưu cùng validation/authentication. Chạy demo liên thông Backend thật → Pi thật → ESP thật vẫn UNVERIFIED. Người phụ trách triển khai cần cung cấp AP thật, mapping/entitlement, kho khóa và thiết bị thử; nghiệm thu bằng registration, signed ACK và bản ghi đo thật, không chỉ thông báo Saved.

### Thiết lập ESP8266 trong công việc lắp đặt — IMPLEMENTED, HTTP integration/hardware UNVERIFIED

Quy tắc Administrator-only ở mục trên tiếp tục áp dụng cho export vận hành; được mở rộng bằng luồng riêng theo công việc, không cấp SENSORS_MANAGE cho KTV.

**Tác nhân:** KTV đang được phân công; người vận hành Pi publish bằng device authentication. Owner/AE/KTV khác không được đọc secret. Administrator giữ endpoint Sensor Node hiện có.

**Tiền điều kiện:** job IN_PROGRESS, chuyến hiện tại đã bắt đầu lắp đặt và chưa hoàn tất; serial được cấp cho chính job, chưa thu hồi, hardware profile ESP8266; xác nhận vị trí Zone; lưu Cấu hình cảm biến để tạo mapping Node/Sensor Gateway/Pi và snapshot hiện hành. Farm/Zone, GPS và cặp Gateway phải khớp snapshot. Pi tái sử dụng vẫn cần entitlement hiện hành. Không yêu cầu rental vận hành mới đã kích hoạt hoặc ACK firmware để xuất bootstrap lắp đặt.

**Luồng chính:**
1. KTV mở Công việc → Lắp đặt → Thiết bị → Kết nối thiết bị, xác nhận vị trí và lưu cấu hình cụm đúng Zone/serial.
2. Người vận hành Pi cấu hình trusted-node và AP profile thật, chạy `python -m gateway.main --config /etc/pi-gateway/gateway.json publish-setup DEVICE_CODE --job-id JOB_ID`.
3. Pi đọc bootstrap-targets trong scope job, đối chiếu Device Code/Node/Farm/Zone/Gateway, publish secret hiện có; không rotate. Backend mã hóa thêm metadata job/stock-serial ngoài JSON Quick Setup.
4. KTV bấm Copy cấu hình ESP8266 trên đúng card. Chỉ lúc mở dialog mới GET; server kiểm lại assignment, trạng thái, mapping và TTL 24 giờ.
5. Kiểm tra ngữ cảnh, secret mặc định che; sao chép đủ JSON schemaVersion 1. Kết nối AP ESP, mở http://192.168.4.1, Quick Setup → dán → Preview → Save.
6. Quay lại SmartFarm kiểm thử kết nối/ACK theo luồng hiện hành. Copy không hoàn tất kiểm thử, nghiệm thu hoặc kích hoạt.

**Ngoại lệ và khôi phục:**
- Chưa xác nhận vị trí/liên kết Node/lưu snapshot: nút ESP bị vô hiệu hóa kèm lý do Backend; KTV hoàn tất bước thiếu, không cấp giá trị mặc định.
- Pi chưa publish, metadata không đúng job/serial hoặc quá 24 giờ: dialog báo lỗi; người vận hành publish lại với đúng --job-id. Export vận hành cũ không thay thế export job.
- Đổi Farm/Zone/mapping/hardware: không cấp secret; sửa mapping và lưu snapshot đúng rồi publish lại.
- Bị gỡ assignment hoặc kết thúc chuyến: GET bị từ chối; không hiển thị credential. Frontend bỏ dialog khi dữ liệu kết nối mất quyền/lỗi.
- Backend/network lỗi: hiển thị lỗi, không fallback cache. Clipboard không khả dụng: dùng HTTPS và thử lại; không ghi secret vào storage.
- Sensor Gateway giữ lại từ công việc cũ không được tự cấp quyền qua serial của job khác; luồng này chỉ cấp bootstrap cho serial được cấp trong job hiện tại.

**Dữ liệu và giới hạn:** giữ nguyên schema 10 trường, registration, signed provisioning, collection/ACK, measurement queue và LittleFS. Không migration. Quyền setup không phải quyền kiểm thử hay thu thập chính thức; collection-targets vận hành không thay đổi. Không tạo credential giả hoặc cấp quyền khi Pi unavailable. AP/ESP vật lý và HTTP PostgreSQL của luồng mới chưa được xác minh.

### Công bố driver cho bộ thu ESP8266

**Đã triển khai.** Yêu cầu Admin công bố thủ công được thay thế riêng cho [firmware vật lý ESP8266 1.3.0](../devices/DRIVER_CATALOG.md#official-esp8266-release). Tác nhân là Backend lúc khởi động, người quản lý kho khi khai báo SKU và KTV được phân công khi lắp đặt.

1. Sau migration `SystemDriverPublisher`, Backend kiểm tra board, phiên bản, chế độ vật lý và hash của manifest đóng gói. Hệ thống lưu DHT11 và SOIL_MOISTURE ở trạng thái ACTIVE cùng lịch sử công bố. Khởi động lại giữ nguyên ID, phiên bản và trạng thái.
2. Người quản lý kho chọn đúng loại cảm biến cho SKU. KTV xác nhận serial và chân thực tế trong bước thiết lập.
3. Khi Pi chuyển báo cáo thật, Backend đối chiếu phiên bản và hash. Chỉ tiếp tục cấu hình khi driver hợp lệ. Vẫn cần ACK của thiết bị và kiểm thử riêng.

Nếu thiếu migration, áp dụng migration rồi khởi động lại. Nếu gói sai hash, thay bằng bản dựng đã xác minh trước khi chạy API. Nếu trùng phiên bản khác hash, có bản mới hơn hoặc mã đã tồn tại ở bản khác, hệ thống cảnh báo và giữ nguyên dữ liệu. Admin đối chiếu danh mục và liên kết SKU trước khi xử lý ngoại lệ. Driver đã ngừng dùng không tự kích hoạt lại. Khi báo cáo không khớp, kiểm tra firmware thật và gửi lại báo cáo qua Pi.

**Xác minh kỹ thuật.** DriverCatalogApiTests trên PostgreSQL 18 tạm kiểm tra khởi động khi chưa có tài khoản, giữ lịch sử, xử lý xung đột và quyền công bố thủ công. Đối chiếu với báo cáo từ thiết bị vật lý còn UNVERIFIED.

### Wizard thiết lập ESP8266 và enrollment tự động
Với công việc xác nhận vị trí trên bản đồ, KTV được phân công dùng **Copy cấu hình ESP8266** ngay dưới serial trong **Tổng quan vị trí lắp đặt**. Chỉ cho sao chép khi Backend xác nhận quyền theo công việc và cấu hình Pi còn hiệu lực cho đúng thiết bị. Khi chưa sẵn sàng, KTV kiểm tra trạng thái bên dưới serial. Thao tác chỉ đọc, không thay đổi cấu hình hay kết quả kiểm thử. Kiểm chứng giao diện bằng fixture trong `tests/installation-bootstrap.test.jsx` và `tests/device-bootstrap.browser.mjs` của Frontend.

Luồng thao tác rời rạc trước đây được thay bằng nút **Thiết lập thiết bị** và ba bước Cấu hình/Kết nối/Kiểm tra. KTV đúng assignment xác nhận serial/GPIO; Prepare tái sử dụng SaveCluster transaction tạo identity/registration/channel, lưu setup intent. Pi opt-in poll targets theo gateway, lưu credential managed rồi publish, reconcile sau capability thật; ESP signed ACK mới xác nhận applied. Không thay acceptance/rental/collection guards. Chi tiết tác nhân, tiền điều kiện, luồng chính, từng ngoại lệ, nâng cấp và PENDING/UNVERIFIED ở [Device Setup Workflow](../DEVICE_SETUP_WORKFLOW.md). Đây là tài liệu kỹ thuật bổ sung, MF01 vẫn là đặc tả nghiệp vụ chính. Các endpoint bootstrap thủ công cũ còn là fallback. Kiểm thử mặt đất trước nghiệm thu chỉ có trong Development và Testing. Không giả lập bay để hoàn thành kiểm thử.

### Thử luồng sau kiểm thử MF01 trên PostgreSQL riêng

Chỉ dùng khi phát triển. Từ thư mục BackEnd, chạy `./scripts/Test-Postgres.ps1 -Configuration Release -InstallationSandbox` bằng PowerShell. Cần .NET, PostgreSQL cục bộ, FFmpeg và thư mục FrontEnd đã cài phụ thuộc. Có thể truyền `-PostgresBin` và `-FrontendPath` nếu khác bố cục mặc định. Script tạo cụm PostgreSQL tạm trên cổng riêng, chạy migration, mở API và giao diện thử trên `http://127.0.0.1:5191`. Chờ dòng `Sandbox ready`. Không chạy đồng thời với PaidBrowser dùng cùng cổng.

- Dùng tài khoản kiểm thử trong README FrontEnd. KTV chọn **Mở công việc mẫu → Kiểm thử lắp đặt → Tạo dữ liệu mẫu**. Fixture đã chuẩn bị công việc, xác minh hiện trường, thay UAV lỗi bằng thiết bị dự phòng, ghép cặp và ACK cấu hình cho 2 Zone.
- Chỉ tiến trình FarmMonitoring.PaidBrowser đăng ký `POST /api/installation-jobs/{jobId}/field-work/tests/mock`. Gửi `expectedRevision` của công việc mẫu bằng tài khoản KTV được phân công. Endpoint kiểm tra môi trường Testing, database, công việc, vai trò, trạng thái và revision. Yêu cầu lặp cùng phiên dùng lại lần kiểm thử đã tạo.
- Fixture mô phỏng mốc thời gian bay trong vòng đời kiểm thử toàn Farm trên database tạm. Không gửi lệnh bay hoặc sự kiện bay cho hệ thống thật. Client thử gửi hai giá trị cùng mẫu cho mỗi DHT11 qua API đồng bộ, đối chiếu biên nhận rồi để Backend đánh giá. Không đặt cờ đạt trực tiếp. Dữ liệu này không xác minh phần cứng, kiểm thử IoT mặt đất hoặc quyền vận hành thật.
- KTV gửi báo cáo kèm ảnh thử. Admin duyệt kỹ thuật. Chủ nông trại xác nhận hoặc phản ánh theo nghiệp vụ. Email và PayOS dùng dịch vụ giả lập. Không nhập thông tin thật.
- Dừng bằng Ctrl+C hoặc tạo tệp `stop-sandbox` theo đường dẫn script in ra. Phiên tự đóng sau hai giờ. PostgreSQL tạm được dọn khi script kết thúc. Khởi động lại để tạo công việc mới. Không chuyển dữ liệu sang môi trường khác.

### Thử báo cáo ngay trên dữ liệu Development

Khi chưa lưu đấu nối hoặc cấu hình nào, Development bật InstallationSimulation__Enabled cho phép dùng thiết bị đã cấp phát để lập báo cáo mẫu. Khi đã có đấu nối hoặc cấu hình, chỉ dùng mẫu theo cấu hình đã lắp. Cần hoàn thiện cấu hình nếu còn thiếu. Tắt Enabled để ngừng tạo và sử dụng mẫu.

**Mẫu theo cấu hình**

1. Trên Development, KTV được phân công mở công việc lắp mới đang thực hiện, chọn **Kiểm thử → Kiểm thử lắp đặt → Tạo dữ liệu mẫu**. Cần đủ serial, vị trí và cấu hình đấu nối đã lưu. Không cần thiết bị thật trực tuyến. Kết thúc phiên mặt đất đang chạy trước. Không thay thế lượt kiểm thử thật trong cùng chuyến.
2. Xác nhận để lưu vào database Development. Nếu cấu hình không khớp, kiểm tra Gateway, cảm biến và chân nối trong từng Zone trước khi thử lại.
3. Xem số đo, đơn vị, giờ ghi nhận và trạng thái theo từng Gateway trong mỗi Zone. Tải lại trang để xem lượt đã lưu. Đã kiểm tra trên Job #2 với hai Zone, hai Gateway và ba DHT11, đủ sáu số đo sau khi tải lại.

Lượt Simulated dùng dữ liệu mẫu theo kênh, giữ nguyên mốc bay và trạng thái phần cứng. KTV có thể lập báo cáo sau khi đủ xác minh và ranh giới. Nộp báo cáo vẫn cần ảnh. Admin có thể trả hoặc duyệt để xem luồng tiếp theo. Đây là thay đổi trực tiếp trên công việc, bao gồm thông báo. Nên trả báo cáo nếu cần kiểm thử thật tiếp.

**Mẫu từ kho**

Trên Development, `InstallationSimulation__Enabled=true` (mặc định trong appsettings.Development.json) thay quy tắc giới hạn tạo mẫu theo một JobId và yêu cầu thiết lập phần cứng trước. Áp dụng cho mọi mã công việc lắp mới MF01 thông thường. Các luồng bổ sung hợp đồng, mở rộng Zone, chuyển đổi cây trồng và dịch vụ giữ quy tắc riêng.

1. Sau khi nhận đủ thiết bị theo phương án đã duyệt, KTV được phân công khởi hành, xác nhận đến nơi và bắt đầu lắp đặt. Kết thúc phiên IoT mặt đất đang chạy trước. Không thay thế lượt bay thật của cùng chuyến.
2. Mở **Thiết bị → Đến phần tạo dữ liệu mẫu** hoặc **Kiểm thử → Kiểm thử lắp đặt → Tạo dữ liệu mẫu** rồi xác nhận ghi vào database hiện tại. Backend dùng sê-ri đã cấp theo từng dòng, loại trừ hàng dự phòng, lỗi hoặc đã trả. Có thể bỏ qua đo ranh giới, xác minh thực địa, vị trí, đấu nối, khóa Pi, ACK, ghép UAV và kiểm thử phần cứng. Hệ thống giữ nguyên dữ liệu lắp đặt thực tế.
3. Chọn **Chuyển sang báo cáo**. KTV vẫn gửi ảnh, nộp báo cáo và thực hiện thủ tục quay về. Admin duyệt hoặc trả như thường lệ. Lượt Simulated không ghi nhận bay, đồng bộ ranh giới hay cấp quyền vận hành. Các sai lệch thực tế đã ghi nhận vẫn phải được xử lý. Khi thay đổi cấp phát, hệ thống kiểm tra lại căn cứ báo cáo. Tắt cờ để ngừng tạo và dùng lượt mẫu kho làm căn cứ hoàn thành. Lịch sử vẫn được giữ.

TESTED. PostgreSQL tạm kiểm tra hai Zone chưa cấu hình phần cứng, loại trừ thiết bị dự phòng, tạo mẫu lặp, gửi ảnh, duyệt báo cáo, nghiệm thu và đối soát PayOS giả lập. Edge với API mô phỏng kiểm tra hủy, lỗi, thử lại và mở báo cáo ở 390 và 1440 px. UNVERIFIED với hồ sơ người dùng và PayOS thật.

#### Nghiệm thu báo cáo mẫu và thanh toán PayOS trong Development

Chủ nông trại vẫn có thể phản ánh theo quy trình thông thường. Chỉ số liệu cảm biến được mô phỏng.

1. Bật InstallationSimulation__AcceptanceEnabled=true cho API Development hoặc INSTALLATION_SAMPLE_ACCEPTANCE_ENABLED=true trong .env của Docker Compose rồi khởi động lại API. Mặc định chỉ cho phép tạo mẫu, lập và duyệt báo cáo. Production và Staging không cho phép nghiệm thu mẫu. Cả hai loại mẫu đều cần InstallationSimulation__AcceptanceEnabled=true để nghiệm thu và tạo liên kết PayOS. Mẫu từ kho còn bắt buộc InstallationSimulation__JobId và InstallationSimulation__PaymentJobId cùng khớp công việc. Mẫu theo cấu hình cũng phải khớp cả hai nếu đã khai báo một trong hai mã.
2. Sau khi Admin duyệt, chủ nông trại có quyền trên đúng Farm mở báo cáo mới nhất, chọn **Xác nhận nghiệm thu**, đọc cảnh báo và đánh dấu đồng ý. Biên bản ghi rõ sử dụng mẫu, khả năng thu tiền thật và giới hạn vận hành. Không khai báo đã kiểm tra phần cứng thật.
3. Trên Development, Admin bấm **Thanh toán đặt cọc qua PayOS** ở hồ sơ cọc. Sau khi chủ trại ký và nghiệm thu, nếu còn dư nợ, hệ thống tự tạo liên kết PayOS. Admin chỉ **Cấp lại liên kết thanh toán** khi có lỗi hoặc hết hạn. Chủ trại kiểm tra số tiền rồi thanh toán qua liên kết. Chỉ ghi nhận sau xác minh của Backend.
4. Có thể đối soát và xem lịch sử thanh toán. Báo cáo mẫu không đủ điều kiện kích hoạt. Kể cả đã thu tiền hoặc số dư bằng 0, hệ thống vẫn không cấp quyền vận hành. Sau nghiệm thu chưa có luồng tự động đổi báo cáo mẫu thành kết quả bay thật.

Ngoại lệ

- Sai chủ trại hoặc sai phạm vi Farm trả 403. Lượt không còn mở hoặc sai phiên bản trả 409, tải lại hồ sơ. Không ghi quyết định.
- Chưa bật nghiệm thu mẫu trả 409 khi đồng ý. Thiếu xác nhận rủi ro thu tiền thật trả 400. Người vận hành kiểm tra cấu hình, chủ trại kiểm tra lại thông báo. Không tạo giao dịch.
- Không tạo được link thì giữ quyết định đã lưu và xử lý theo quy trình đối soát, cấp lại của Admin. Tắt cờ chặn tạo link mới cho báo cáo mẫu. Link đã phát hành không tự hủy và giao dịch đã thu không tự hoàn tiền.

TESTED trên PostgreSQL tạm và PayOS giả lập trong OnlineConsultationReportTests, bao gồm từ chối sai vai trò, kiểm tra phiên bản, xác nhận mẫu, chống trùng, webhook lặp và chặn kích hoạt. Edge kiểm tra giao diện chủ trại với API giả lập ở 390, 768 và 1440 px. UNVERIFIED với PayOS thật và hồ sơ trên Supabase.

## Tái cấp phát từng bộ thu sau thu hồi

1. Hoàn tất tháo thiết bị, trả kho, kiểm định đạt và đóng hồ sơ thu hồi. Tháo liên kết UAV, kết thúc các nhiệm vụ và quyền thu thập cũ theo quy trình hiện hành.
2. Admin mở chi tiết thu hồi, kiểm tra số sê-ri và chọn **Xác nhận sẵn sàng tái cấp phát** riêng cho từng bộ thu. Duyệt lại sau khi tải hồ sơ mới nếu phiên bản thay đổi. Bước này chỉ đưa thiết bị vào diện được cấp phát.
3. Cấp kho, bàn giao và xác nhận nhận thiết bị như lắp mới. Đối chiếu sê-ri ESP đã được duyệt và Pi được phân công. Nếu chỉ thu hồi thiết bị Zone, giữ Pi tại Farm cũ theo hợp đồng. KTV được phân công xác nhận Pi, vị trí ESP và đấu nối cho Zone mới. Lưu cấu hình cảm biến có chữ ký.
4. Dùng lại Pi cũ thì bật hai thiết bị trong vùng phủ sóng của Pi và theo dõi **Tái cấp phát qua Raspberry Pi**. Nếu đổi Pi, thực hiện [chuyển riêng ESP8266](../DEVICE_SETUP_WORKFLOW.md#chuyển-riêng-esp8266-sang-pi-khác). KTV so đèn và xác nhận FLASH. Sai thiết bị thì hủy. Thiếu hồ sơ hoặc khóa không khớp thì Admin đối soát. Không xóa thiết bị để ghép lại.
5. Sau khi ESP khởi động lại, đợi đăng ký và ACK cấu hình mới rồi mở kiểm thử mặt đất. Vẫn phải thực hiện các bước kiểm thử bay và nghiệm thu theo hợp đồng.

## Ghép nối Raspberry Pi lần đầu qua web

**IMPLEMENTED**. Admin cần quyền quản lý thiết bị. Kỹ thuật viên vẫn chỉ xác nhận Pi trong công việc được phân công. Bước ghép nối có thể thực hiện sau khi đăng ký thiết bị từ kho, trước khi xác nhận Pi trong công việc.

1. Mở Quản lý thiết bị → Bộ thu dữ liệu → Ghép nối Raspberry Pi. Chọn mã bộ thu và đối chiếu số sê-ri kho. Bộ thu phải là UAV_GATEWAY đang hoạt động, có sản phẩm đang hoạt động, còn trong kho hoặc đã cấp và chưa từng phát hành khóa.
2. Với image chung, bật nguồn Pi đã có kết nối HTTPS. Trong Pi mới phát hiện, chọn Nhận diện bằng đèn ACT. Admin quan sát bốn nhóm nháy trên chính bo cần ghép, nhập số lần nháy mỗi nhóm (1–4), chờ xác nhận đã nháy và bấm Xác nhận ghép nối trong 2 phút. Nếu sai mã, nhận diện lại. Nếu Pi mất mạng quá 60 giây, chờ bo báo lại. Khi được duyệt, chuyển thẳng sang bước 5.
3. Nếu không dùng được đèn ACT, tải tệp nhận diện dùng một lần cho đúng thẻ nhớ đã chuẩn bị. Admin giữ kín tệp. Đặt smartfarm-pairing.json ở gốc phân vùng boot trước khi bật nguồn. Không sao chép cùng tệp lên nhiều thẻ.
4. Với tệp dự phòng, Pi dùng Internet hiện có để kết nối Backend qua HTTPS. Trong danh sách chọn, bộ thu chuyển từ Chờ Pi kết nối sang Chờ xác nhận. Kiểm tra số sê-ri bo mạch Pi báo và đối chiếu thẻ đã giao cho đúng thiết bị. Số sê-ri kho dùng cho quản lý vật tư, không bắt buộc trùng số sê-ri bo mạch. Admin bấm Xác nhận ghép nối sau khi đối chiếu thẻ.
5. Khi Pi xác nhận lưu khóa, Backend kích hoạt khóa. Hộp thoại hiện “Ghép nối Raspberry Pi thành công!” kèm mã bộ thu và thời điểm xác nhận. Xác minh lần dùng khóa gần nhất và trạng thái trực tuyến qua heartbeat. Tiếp tục xác nhận Pi trong nhiệm vụ theo quy trình MF01.

Nếu Pi mất kết nối quá 60 giây, kiểm tra nguồn điện, giờ hệ thống và HTTPS rồi đợi Pi báo lại. Nếu nhầm bo, mất tệp hoặc cần đổi thẻ, Admin hủy phiên trước khi khóa có hiệu lực và tải tệp mới. Vé trên thẻ hết hạn sau 1 giờ. Cả hai phương thức có 5 phút sau khi duyệt để hoàn tất giao khóa. Nếu cài lại hệ điều hành hoặc thay thẻ nhớ trên chính Pi đã cấp khóa, dùng quy trình ghép nối lại bên dưới. Không tự động luân chuyển khóa hay sửa liên kết Farm, hợp đồng, UAV và ESP.

**TESTED** GatewayCredentialTests trên PostgreSQL tạm kiểm tra giao thức. gateway-types.spec.js kiểm tra đường tệp với API thật trên PostgreSQL tạm và giao diện nhận diện ở 390, 768 và 1440 px với danh sách Pi giả lập. **UNVERIFIED** thao tác quan sát và xác nhận đèn ACT trên bo thật.

## Ghép nối lại Raspberry Pi sau khi cài lại hoặc thay thẻ nhớ

**IMPLEMENTED**. Chỉ Admin có quyền ManageDevices. Áp dụng cho bộ thu UAV_GATEWAY đang hoạt động đã có lịch sử cấp khóa, kể cả khi khóa gần nhất đã bị thu hồi. Giữ nguyên điều kiện kho ở bước ghép lần đầu. Pi đang chạy image sạch với Auto Discovery, HTTPS và đèn ACT khả dụng. Chuyển Farm khi Pi vẫn giữ khóa dùng quy trình tái cấp phát thông thường.

1. Admin mở Quản lý thiết bị → Bộ thu dữ liệu → Ghép nối Raspberry Pi. Chọn mã bộ thu và sê-ri kho đã đăng ký. Kiểm tra bo vật lý, model và sê-ri bo trong Pi mới phát hiện. Bộ thu từng cấp khóa thủ công có thể chưa có lịch sử sê-ri bo.
2. Chọn **Ghép nối lại Raspberry Pi** trên đúng bo. Backend kiểm tra phạm vi kho, lịch sử bo, trạng thái khóa, thời gian liên lạc dưới 60 giây và phiên đang mở. Chỉ Admin vừa yêu cầu nhận diện được xác nhận lượt đó.
3. Quan sát đèn ACT trên bo thật. Trong 120 giây, nhập bốn chữ số 1–4 theo số lần nháy của từng nhóm. Sau khi Pi báo đã nháy, đọc cảnh báo và bấm **Xác nhận ghép nối lại**. Không cần SSH, chép tệp, xem hoặc nhập khóa.
4. Pi có 5 phút để lấy và lưu bền vững khóa mới. Khi Pi xác nhận đúng khóa, Backend thu hồi khóa đang hoạt động và quyền thu thập ngoại tuyến liên quan, kích hoạt đúng một khóa mới và đóng phiên trong cùng giao dịch. Sau khi nhận trạng thái đã xác nhận, hộp thoại hiện “Ghép nối Raspberry Pi thành công!” kèm mã và thời điểm, kể cả khi mở lại. Kiểm tra lần dùng khóa mới và heartbeat. Giữ nguyên Gateway, sê-ri, liên kết Farm, UAV, hợp đồng và dữ liệu lịch sử.

| Tình huống | Xử lý |
|---|---|
| Không có đèn ACT, Pi ngoại tuyến hoặc bo không khớp lịch sử | Admin kiểm tra cấu hình đèn, kết nối và số sê-ri. Chỉ thử lại với đúng thiết bị. Phiên dùng tệp chỉ dành cho ghép lần đầu. |
| Đèn chưa nháy đủ hoặc sai định dạng | Nút xác nhận bị khóa. Đếm đủ bốn nhóm của đúng Pi. |
| Sai số lần nháy hoặc hết hạn nhận diện | Mã mất hiệu lực. Admin tải lại và nhận diện lại. Khóa cũ giữ nguyên. |
| Admin hủy hoặc hết 5 phút trước xác nhận của Pi | Không kích hoạt khóa mới. Đợi Pi xuất hiện lại rồi mở phiên mới. |
| Khóa thay đổi trong lúc ghép | Backend từ chối. Admin kiểm tra trạng thái, hủy phiên còn mở rồi nhận diện lại. Không ghi đè quyết định đổi hoặc thu hồi khóa. |
| Mất phản hồi khi giao khóa hoặc xác nhận | Pi gửi lại bằng chứng trong cùng phiên. Nếu đã kích hoạt thì chỉ xác nhận lại với đúng khóa đang hoạt động. |

**TESTED** GatewayCredentialTests dùng PostgreSQL tạm. Kiểm thử UI trong gateway-credentials.test.jsx và gateway-types.spec.js dùng dữ liệu bo mô phỏng. **UNVERIFIED** ghép lại với bo thật, liên lạc sau ghép và trạng thái ESP sau khi mất dữ liệu cục bộ.

### Theo dõi nhận diện và kết quả ghép Pi trên web

**IMPLEMENTED** cho Admin có quyền ManageDevices khi ghép lần đầu hoặc ghép lại bộ thu đủ điều kiện.

1. Chọn đúng mã bộ thu và sê-ri kho. Khi nhận diện, theo dõi hướng dẫn màu xanh dương và thời gian còn lại theo verifyUntil của Backend, tối đa 120 giây.
2. Đếm bốn nhóm nháy trên đúng bo. Nếu nhập thiếu hoặc có ký tự ngoài 1–4, sửa theo thông báo bên dưới ô nhập. Chỉ xác nhận được khi Pi đã báo nháy đủ và mã đúng định dạng.
3. Sau khi duyệt, chờ Pi xác nhận lưu khóa. Chỉ thông báo xanh lá khi trạng thái khóa của bộ thu xác nhận đã ghép. Trong lúc theo dõi ghép lại, thời điểm xác nhận cũ không chứng minh lượt mới thành công.

| Tình huống | Cách xử lý và ảnh hưởng dữ liệu |
| --- | --- |
| Mã ACT sai | Cảnh báo đỏ. Mã cũ đã bị hủy. Bấm **Nhận diện lại** trên đúng bo và đếm bốn nhóm mới. |
| Hết thời gian nhập hoặc phiên ghép hết hạn | Cảnh báo cam. Dừng xác nhận lượt cũ. Nhận diện lại hoặc bắt đầu phiên mới sau khi kiểm tra trạng thái. |
| Pi mất kết nối hoặc biến mất khi đang nhận diện | Kiểm tra nguồn và mạng. Bấm **Thử lại** để đọc trạng thái, tiếp tục nếu lượt đó còn hiệu lực. |
| Mất phản hồi hoặc lỗi máy chủ | Cảnh báo cam khi gián đoạn kết nối, đỏ khi lỗi máy chủ. **Thử lại** chỉ đọc trạng thái. Kiểm tra kết quả trước khi chủ động yêu cầu thao tác mới. |

**TESTED** gateway-credentials.test.jsx kiểm tra đếm ngược, mã sai, gián đoạn, hết hạn và xác nhận cũ. gateway-types.spec.js dùng PostgreSQL tạm cho luồng tệp dự phòng và mô phỏng giao tiếp với bo cho ACT, gồm kiểm tra nhập sai và nhận diện lại. Đã kiểm tra giao diện 390, 768 và 1440 px. **UNVERIFIED** tín hiệu đèn và mất kết nối trên Pi vật lý.

### Lắp đặt – Lựa chọn ghép ESP8266 mới qua Pi

IMPLEMENTED. Sau xác nhận Pi, vị trí, đăng ký logic và lưu đấu nối, KTV đang được phân công có thể [ghép không dây](../DEVICE_SETUP_WORKFLOW.md#ghép-nối-không-dây-qua-pi-cho-esp8266-mới) thay cho chuyển JSON thủ công. Chọn đúng serial trong công việc, chọn board từ kết quả quét của Pi, đối chiếu cả bảy nhóm đèn và xác nhận vật lý bằng FLASH. Hủy nếu không khớp. Phiên hết hạn hoặc thay đổi phạm vi phải được kiểm tra lại. Trường hợp mất xác nhận lưu phải đối soát board ban đầu. Board đã cấp phát giữ luồng bảo trì hoặc tái cấp phát. Chỉ ESP lưu bootstrap, Pi lưu dấu truyền. KTV vẫn kiểm tra đăng ký, ACK firmware và chạy kiểm thử riêng trước khi lập báo cáo. TESTED với API mô phỏng trên trình duyệt và kiểm thử dịch vụ. UNVERIFIED trên phần cứng.

## Đối chiếu ESP8266 đã ghép

Quản trị viên mở Bộ thu dữ liệu → Chi tiết Raspberry Pi → ESP8266 đã ghép. Đối chiếu mã nút, sê-ri, nông trại và khu vực trước khi kiểm tra firmware hoặc chân nối. Lịch sử thu hồi hiển thị riêng từng lượt đã kết thúc. Đây là màn hình chỉ đọc. Liên kết xuất hiện từ khi đăng ký cụm và có thể chưa hoàn tất ghép nối phần cứng. Phải tiếp tục kiểm tra ACK và mẫu thực tế trong công việc lắp đặt như trước.

## Điều hướng theo vai trò trên thanh bên

**IMPLEMENTED · TESTED** — Người dùng đã đăng nhập và có vai trò đang hoạt động. Danh sách lấy từ quyền hiện tại. Thanh bên không cấp thêm quyền, không ghi dữ liệu nghiệp vụ và không gửi từ khóa tới API.

1. Mở không gian làm việc. Dưới 1024 px, chọn “Mở thanh điều hướng”. Kỹ sư nông nghiệp và kỹ thuật viên thấy các liên kết trực tiếp. Quản trị viên và chủ nông trại thấy các lối tắt, nhóm chức năng và ô “Tìm trong menu”.
2. Mở nhóm bằng chuột, cảm ứng hoặc bàn phím. Có thể nhập một phần tên mục, không bắt buộc, không phân biệt hoa thường hoặc dấu tiếng Việt. Khoảng trắng hai đầu được bỏ qua. Để trống để xem lại menu đầy đủ.
3. Chọn liên kết để mở trang. Thanh bên đánh dấu mục tương ứng và mở nhóm chứa mục đó, kể cả khi vào trực tiếp hoặc quay lại qua lịch sử. Trên màn hình nhỏ, ngăn điều hướng đóng khi chọn trang.

**Ngoại lệ và cách tiếp tục**

- Không có kết quả hiển thị “Không tìm thấy mục phù hợp.” Người dùng sửa từ khóa hoặc nhấn Escape trong ô tìm kiếm để xóa nội dung. Trang và dữ liệu hiện tại giữ nguyên.
- Khi ô tìm kiếm trống, Escape đóng ngăn điều hướng trên màn hình nhỏ và trả tiêu điểm về nút mở. Ngăn đóng không nhận thao tác. Không thay đổi hồ sơ.
- Mục ngoài quyền không xuất hiện trong kết quả. Khi mở URL trực tiếp, cơ chế kiểm tra quyền của trang đích vẫn áp dụng. Nếu tải trang lỗi, người dùng xử lý theo thông báo của trang hoặc chọn mục khác.

**Giới hạn và truy vết** — Tìm theo nhãn liên kết trong menu có trên 10 mục. Không lưu từ khóa giữa các trang. Đối chiếu Frontend `src/app/config/navigation.js`, `src/app/layouts/AppSidebar.jsx` và `src/app/layouts/AppShell.jsx`. Không thay đổi hợp đồng API hay quy tắc phân quyền.

**Bằng chứng 25/12/2026** — Edge 1440, 768 và 390 px, bốn vai trò, API thật với PostgreSQL và hộp thư tạm trong `e2e/vietnamese-workspace.spec.js`. Kiểm tra thêm ngăn điều hướng 390 và 768 px trong `e2e/responsive.spec.js`. Hai tệp tổng cộng 10 ca đạt, bao gồm các ca thanh toán dùng fixture. Kiểm tra riêng bằng API giả lập cho tìm kiếm không dấu, quay lại, URL nghiệm thu cũ, tải chậm và lỗi tải công việc. Dữ liệu hồ sơ Farm, Zone và nghiệm thu thực tế chưa được xác minh trong đợt kiểm tra thanh bên này.

## MF01 — Xác nhận ESP8266 qua Raspberry Pi khi kiểm thử bay

Thay quy tắc bắt buộc cả hai ACK trực tiếp trong luồng lắp mới qua Pi.
1. KTV được phân công lưu đấu nối ESP8266. Nếu thiếu cấu hình kỹ thuật, kiểm tra driver và lưu lại. Nếu Pi chưa có khóa, liên hệ bộ phận kỹ thuật cấp khóa cho Pi.
2. Ghép ESP với Pi, chờ Pi xác nhận cụm và ESP áp dụng đúng cấu hình. Không cấp thêm khóa Backend cho ESP do Pi quản lý.
3. KTV kiểm thử bay. Khi đồng bộ, Backend kiểm tra biên nhận APPLIED hiện hành và số đo xác thực đúng phiên. Nếu sai phiên bản hoặc thiếu biên nhận, kiểm tra kết nối, đồng bộ lại và kiểm thử lại. Báo cáo dùng cùng điều kiện xác nhận. Không ghi ACK trực tiếp thay ESP. Luồng cũ xác nhận trực tiếp vẫn yêu cầu ACK.
Kiểm chứng giao diện tách biệt với dữ liệu mô phỏng. Chưa xác minh trên phần cứng hoặc toàn bộ ứng dụng.

## BE-01 — Đối chiếu phiên bản hợp đồng lịch sử

Khi nâng cấp từ TrimUnusedEntityFields, người vận hành kiểm tra lại hồ sơ trước khi áp dụng LinkRentalTermsAndDepositPolicies. Migration đối chiếu tài liệu, hợp đồng, giao dịch cọc thành công, giữ kho Confirmed và chính sách thực tế trong cùng giao dịch. Kiểm tra cả số tiền, tỷ lệ và mã kiểm tra PDF. Hồ sơ không có tài liệu, có nhiều tài liệu, có giao dịch chưa giải quyết hoặc bằng chứng không khớp cần rà soát riêng. Không thay đổi dữ liệu gốc. Hạ phiên bản chỉ bỏ các liên kết và ràng buộc vừa thêm.

BE-01 chỉ đối chiếu dữ liệu tại thời điểm chạy migration. Việc chốt đồng thời mẫu và chính sách cho khoản cọc mới còn PENDING. Trong thời gian chuyển tiếp, các đường ghi cũ có thể tạo bản ghi chưa có liên kết. Cần đối chiếu lại trước khi chuyển sang dùng các liên kết để phát hành tài liệu.

TESTED trên PostgreSQL 18 cách ly bằng RentalVersionMigrationTests. Kiểm tra nâng và hạ schema, dữ liệu CropFlex, hồ sơ đã nghiệm thu và xác minh số dư nhưng chưa kích hoạt, PDF và chứng từ qua HTTP. Bỏ qua tài liệu bị thu hồi, sai hash hoặc còn thiếu. Chưa áp dụng migration lên Development.

## BE-02 — Tạo và đọc mẫu Word

IMPLEMENTED ở Backend. Admin cần có điều khoản và chính sách cọc hiện hành. Backend đọc cả hai trong một truy vấn, tạo DOCX trong bộ nhớ với sáu ô văn bản và một vùng điều khoản nhiều đoạn. Người soạn sửa trực tiếp trong từng vùng, giữ nguyên nhãn, nhập số Điều và số khoản bằng văn bản. Không cần bật thẻ Developer. Khi đọc, chỉ chấp nhận mẫu .docx tối đa 2 MiB, tối đa 128 mục ZIP và 12 MiB sau giải nén. Từ chối mẫu thiếu hoặc trùng tag, tài liệu hỏng, nội dung nhúng, đánh số tự động trong đoạn, thay đổi chưa duyệt và nội dung ngoài cấu trúc hỗ trợ. Không lưu tệp hoặc tạo phiên bản.

BE-03 đã cung cấp API xem trước. BE-04 bổ sung phát hành đồng bộ qua Word. FE-03 kết thúc giai đoạn chuyển đổi và chặn ghi thủ công.

TESTED bằng RentalTemplateDocxTests trên PostgreSQL cách ly, với giao dịch chỉ đọc sau bước chuẩn bị dữ liệu. Đối chiếu đủ bảy trường, thay tỷ lệ, thay thông tin doanh nghiệp, thêm và bớt Điều, mất nhận diện giữ cọc, lỗi cấu trúc, tệp hỏng và giới hạn đầu vào. Mẫu kiểm chứng từ dữ liệu hiện hành đã mở bằng Microsoft Word 16.0 và đọc lại thành công sau khi sửa tỷ lệ trên bản sao.

TESTED trong BE-02. Tải mẫu không có dòng phiên bản và đọc lại mẫu cũ có số phiên bản khác đều trả HasChanges = false nếu bảy trường nghiệp vụ không đổi. Khi thay đổi nội dung Điều, doanh nghiệp hoặc tỷ lệ cọc, kết quả là true. BE-04 kiểm tra lại trước khi ghi, bỏ qua bản trùng và dùng số phiên bản do Backend cấp khi phát hành thành công. FE sẽ hiển thị phiên bản từ Backend.

## BE-03 — Admin tải mẫu và xem trước thay đổi

IMPLEMENTED. Khi đã có điều khoản và chính sách cọc, Admin đăng nhập và gọi `GET /api/electronic-rentals/terms/import/template`. Admin chỉnh sửa bảy vùng của mẫu, gửi lại một tệp ở trường `file` qua `POST /api/electronic-rentals/terms/import/preview`. Backend kiểm tra mẫu theo BE-02 rồi trả đầy đủ nội dung, tỷ lệ theo điểm cơ bản, số Điều, kết quả nhận diện giữ cọc và danh sách trường thay đổi. Nếu danh sách trống, HasChanges bằng false. Bước xem trước kết thúc tại đây.

Từ chối người chưa đăng nhập hoặc thiếu quyền Admin. Báo xung đột nếu thiếu cấu hình hiện hành. Báo lỗi để Admin sửa tệp khi sai cấu trúc, sai dữ liệu hoặc mất nhận diện giữ cọc. Không lưu tệp, tạo phiên bản hoặc tác động hợp đồng đã phát hành.

TESTED với RentalTemplateDocxTests qua HTTP trên PostgreSQL cách ly. Đối chiếu dữ liệu trước và sau tải mẫu, xem trước và từ chối tệp lỗi. Kiểm tra lại cùng tệp sau khi lần lượt cập nhật chính sách và điều khoản bằng luồng hiện có. SHA-256 giữ nguyên, ID và danh sách thay đổi phản ánh đúng từng lần cập nhật.

## BE-04 — Admin xác nhận phát hành

IMPLEMENTED ở Backend trên schema BE-01. Sau khi xem trước thành công, Admin gửi lại tệp, SHA-256 và hai ID hiện hành qua `POST /api/electronic-rentals/terms/import/publish`. Nếu đổi tỷ lệ cọc, Admin ghi lý do. Backend kiểm tra quyền, đọc và xác thực lại tệp, khóa policy rồi khóa điều khoản và đối chiếu phiên bản trong cùng transaction. Tệp khác hoặc phiên bản cũ trả 409 và yêu cầu xem trước lại. Dữ liệu sai hoặc mất nhận diện giữ cọc trả 400. Khi không có thay đổi, trả published bằng false và giữ nguyên cả hai phiên bản.

Mỗi thay đổi thực tế tạo một bản điều khoản gắn policy tương ứng. Chỉ tạo policy mới nếu đổi tỷ lệ. Lưu người thực hiện và thời điểm, trả hai ID sau commit. Nếu một bước lỗi, rollback toàn bộ. Không lưu Word hoặc cập nhật các hợp đồng đã phát hành.

## BE-05 và BE-06 — Cố định mẫu và khởi tạo

IMPLEMENTED. Trước khi duyệt báo cáo có giữ kho hoặc giữ kho từ phương án đã duyệt, cần có bản điều khoản liên kết đúng policy hiện hành. Transaction giữ kho lấy khóa advisory chia sẻ trước khi đọc cặp phiên bản. Phát hành Word lấy khóa độc quyền tương ứng trước khi khóa bảng điều khoản. Nếu thiếu hoặc lệch liên kết, hủy lượt tạo cọc và thông báo cho Admin. Khi khôi phục từ cọc cũ, giữ nguyên liên kết gốc và số tiền.

Admin xem Bên A và phát hành PDF theo điều khoản của cọc đã thanh toán. Nếu chưa xác minh được thì dừng phát hành, kể cả khi đã có mẫu mới hơn. PDF đã phát hành giữ chứng từ và nội dung đã ký.

Khi chưa có điều khoản, Admin tải mẫu chuẩn từ hệ thống, thay năm ô thông tin doanh nghiệp, xem trước và xác nhận. Yêu cầu đã xem trước với ID điều khoản bằng 0 chỉ hợp lệ khi chưa có bản nào trong transaction. Không tạo dữ liệu khi tải hoặc xem trước. Với lịch sử chưa có bằng chứng về policy, hiển thị “Chưa xác minh”.

TESTED trên PostgreSQL cách ly qua RentalTemplatePublicationTests và RentalVersionMigrationTests. Kiểm tra phát hành đồng thời, lỗi ghi từng bảng, quyền, tệp thay đổi, phiên bản cũ, đọc lịch sử và đối chiếu dữ liệu tài chính, PDF, chứng từ trước và sau phát hành.

## FE-01 đến FE-03 — Mẫu hợp đồng điện tử

IMPLEMENTED. Admin mở /app/system/contract-terms. URL /app/system/company chuyển hướng về đây.

### FE-01 — Một màn hình quản lý cho Admin

Rà soát toàn bộ trang, menu, tab, nút, popup, URL, component và nơi gọi API liên quan đến doanh nghiệp, điều khoản và tỷ lệ cọc. Ghi nhận các phần dùng chung và nghiệp vụ phụ thuộc trước khi bỏ bất kỳ thành phần nào. Thiết kế một màn hình “Mẫu hợp đồng điện tử” hiển thị phiên bản hiện hành do Backend cấp, thông tin doanh nghiệp, tỷ lệ cọc và toàn bộ điều khoản ở dạng chỉ đọc. Cho phép xem lịch sử và chi tiết từng phiên bản. Nếu chưa xác minh được tỷ lệ lịch sử, hiển thị rõ trạng thái đó.

### FE-02 — Import Word, xem trước và phát hành

Trên cùng màn hình, Admin tải mẫu Word hiện hành, chỉnh sửa trong Word và chọn import. Hiển thị toàn bộ nội dung xem trước, trường thay đổi, số Điều và kết quả nhận diện giữ cọc. Chỉ yêu cầu lý do khi đổi tỷ lệ. Không cho phát hành khi dữ liệu không đổi hoặc không hợp lệ. Nếu phiên bản đã thay đổi, yêu cầu xem trước lại. Sau khi xác nhận phát hành thành công, tải lại phiên bản và lịch sử từ Backend. Mọi chỉnh sửa của Admin đi qua Word.

### FE-03 — Chuyển đổi và kiểm thử hồi quy

Đã thay thế cơ chế ghi độc lập. Admin gọi POST /api/electronic-rentals/terms, POST /api/electronic-rentals/terms/initialize hoặc PUT /api/admin/rental-deposit-policies/current nhận 410. Gỡ màn hình cấu hình doanh nghiệp riêng, tab tỷ lệ cọc trong cấu hình giá dịch vụ, form nhập và sửa điều khoản, nút tạo điều khoản bằng văn bản, popup sửa độc lập cùng các menu, nút và liên kết dư thừa. Chuyển URL cũ sang màn hình mới khi cần. Rà soát lại giao diện và thử gọi trực tiếp API cũ để xác minh chỉ còn một cơ chế quản lý.

Giữ dữ liệu doanh nghiệp, điều khoản, chính sách cọc, lịch sử và các API đọc còn được sử dụng. Kiểm thử đơn giá thuê thiết bị, các cấu hình giá dịch vụ khác, báo giá, tính cọc, PayOS, PDF, giao diện và quy trình hợp đồng khách hàng, lắp đặt, nghiệm thu, kích hoạt, gia hạn và thu hồi.

### Kiểm chứng chuyển đổi Word trên môi trường cách ly

TESTED. RentalTemplateDocxTests, RentalTemplatePublicationTests, RentalVersionMigrationTests, RentalDepositPolicyTests và PaidInstallationWorkflowTests kiểm tra tải, nhập, kiểm tra nội dung, tạo bản đầu tiên, tranh chấp, rollback, liên kết và giữ nguyên PDF. Các kiểm thử gửi trực tiếp ba yêu cầu ghi thủ công bằng tài khoản Admin nhận 410. OnlineConsultationReportTests và PayOsRentalDepositTests kiểm tra chốt mẫu khi giữ kho, thay đổi mẫu trước khi ký, khôi phục cọc và đối soát. Ba nhóm PostgreSQL gồm 92 ca riêng biệt đã đạt, bao gồm gia hạn, bổ sung thiết bị, thu hồi và quyền thu thập dữ liệu theo Zone.

Edge kết nối API thử và PostgreSQL tạm. rental-terms-postgres.spec.js kiểm tra chuyển hướng URL, trạng thái trống, phát hành lần đầu, tệp lỗi, mẫu không đổi, thay đổi doanh nghiệp và tỷ lệ, lịch sử, phiên bản cũ và yêu cầu xem trước lại. Kiểm tra kích thước 390, 768 và 1440 px. public-consultation.spec.js kiểm tra tiếp nhận tư vấn, hợp đồng, kích hoạt, phụ lục, sửa chữa, gia hạn và thu hồi theo Zone. PayOS dùng provider kiểm thử. Các ca b941-electronic-rental.spec.js và pricing-history-comparison.spec.js kiểm tra giao diện bằng phản hồi giả lập. Chưa triển khai lên Development.

## Vị trí cảm biến trên bản đồ nông trại

Người có quyền xem kênh của thiết bị mở Nông trại và khu vực, chọn nông trại và Zone, rồi chọn Xem vị trí cảm biến. Bản đồ Admin dùng chấm vàng cho bộ thu và màu theo loại cho từng cảm biến. Vị trí bộ thu lấy từ lần lắp còn hiệu lực của gateway đã đăng ký trong cùng Zone, vì tọa độ nút đo có thể trùng một cảm biến. Các kênh cùng một lần lắp cảm biến dùng chung một điểm. Thao tác chỉ đọc, không đổi trạng thái thiết bị hay hợp đồng.

Cảm biến phải có tọa độ, còn liên kết với kênh và thuộc cùng bộ thu và Zone. Công việc lắp đặt đã được duyệt hoặc thiết bị đã gắn với hợp đồng được kích hoạt. Admin cũng xem được vị trí sau nghiệm thu khi chờ xác nhận hợp đồng hoặc thanh toán số dư. Màn hình nông trại lấy số đo vận hành theo kênh trong 12 giờ gần nhất và tra cứu lịch sử theo thời gian, không dùng số đo mẫu nghiệm thu. Khi thiếu tọa độ hoặc liên kết đã được giải phóng, hệ thống không dùng vị trí bộ thu thay thế. Thiết bị mất kết nối vẫn có thể có vị trí đã ghi nhận.

Kiểm thử PostgreSQL `ChannelMapUsesInstalledSensorCoordinatesAndDropsReleasedBindings` xác nhận tọa độ lấy từ lần lắp cảm biến và bị ẩn sau khi gỡ liên kết.

### MF01-UC-030 · Điều phối và hẹn lại trước khi đi · RS-01

**IMPLEMENTED ở Backend.** Liên quan tiếp nhận tư vấn, khảo sát, phân công lắp đặt, kho, thuê bổ sung, mở rộng Zone, thu hồi và MF01-UC-029. RS-01 thay thế hướng dẫn cũ cho phép đi khi đã đến giờ hẹn, đòi khách từ chối trước khi đổi AE hoặc hủy cấp phát chỉ vì thay người trên nhiệm vụ đã nhận. Giữ quy trình ban đầu với khảo sát chưa trả phí, duyệt lần đầu, chuyển đổi cây trồng, nhiệm vụ đã đi và xử lý sau chuyến.

**Tác nhân và điều kiện.** Admin điều phối. AE hoặc KTV đang phụ trách ghi nhận kết quả liên hệ. Hồ sơ còn hợp lệ, lịch chưa xuất phát, người dùng đang hoạt động và đã nhận việc nếu quy trình có lời mời. Khách trao đổi ngoài hệ thống.

#### Luồng chính

1. Mở lịch MF01, kiểm tra tình trạng, lý do, vai trò kế tiếp và phiên bản. Nếu đã qua giờ dự kiến xuất phát nhưng chưa tới giờ hẹn, cảnh báo trễ và giữ quyền đi khi đủ điều kiện riêng. Từ giờ hẹn trở đi phải lấy lịch mới.
2. Nhân viên liên hệ khách, chọn AGREED, nhập giờ hẹn, xem kế hoạch từ snapshot đi, chuẩn bị, thời lượng và đường về. Kiểm tra mọi ngày Việt Nam bị chiếm, kể cả ngày về HQ. Lịch online không chiếm ngày hiện trường. Không bỏ qua lịch MF03 hoặc chuyến chưa về.
3. Xác nhận với cùng phiên bản. Backend khóa lại bản ghi và lịch người phụ trách. AE có lịch duyệt và miễn phí hoặc biên nhận hợp lệ được chốt revision thời gian kế tiếp. Giữ nguồn phí, biên nhận, tuyến và bằng chứng duyệt gốc. Revision trả sửa trước đây vẫn đi qua luồng duyệt cũ.
4. Lắp đặt cập nhật kế hoạch của cùng công việc, kể cả chuyến bổ sung chưa đi. Không đổi phiếu, serial hoặc báo cáo nguồn. Nếu chưa nhận hàng sau đổi giờ, phải tới mốc chuẩn bị mới. Nếu đã nhận, KTV tiếp tục giữ hàng. Thuê bổ sung và mở rộng Zone phải hoàn thành trước hạn áp dụng.
5. Thu hồi lần đầu kiểm tra quyền thuê và các serial. Chuyến quay lại kiểm tra Zone còn cần kiểm tra kỹ thuật, giữ nguyên kết quả chuyến trước. Khi có lịch bay đang chờ hoặc đang chạy, dừng thao tác. Không ghi Mission.
6. Lưu cùng giao dịch với nhật ký và thông báo. Tải lại quyền trên lịch mới. Không cần Admin duyệt lại giờ nhân viên tự chốt.

#### MF01-UC-030-A01 · Khách từ chối

Nhân viên chọn DECLINED và ghi lý do. Hệ thống giữ lịch nếu còn khả thi, báo Admin cần điều phối. Không hủy dịch vụ, đổi hợp đồng, thu hay hoàn tiền hoặc nhả kho. Không có lựa chọn chưa liên hệ được trong thao tác này.

#### MF01-UC-030-A02 · Admin thay người

1. Admin có thể yêu cầu liên hệ hoặc chọn người khác trước khi nhân viên báo kết quả. Kiểm tra lịch và thời gian còn lại. Không cho dùng giờ cũ để đi muộn.
2. Khi chuyển việc, người cũ mất quyền thực hiện. AE và KTV lắp đặt phản hồi theo quy trình sẵn có. Với thu hồi, người mới phụ trách trực tiếp. Lịch sử giữ người đã thao tác.
3. Nếu đã xuất thiết bị, KTV cũ tiếp tục chịu trách nhiệm tới khi KTV mới nhận việc thành công. Admin điều phối bàn giao thực tế. Nếu người mới từ chối hoặc hết hạn, lưu kết quả, giữ trách nhiệm hiện tại và giao tiếp cho người đủ điều kiện. Nếu đã qua giờ chuẩn bị, lịch thay thế của KTV lắp đặt cần khách đồng ý rõ ràng.

#### MF01-UC-030-E01 · Ngoại lệ và dữ liệu

- Sai quyền, quá hạn, trùng lịch, hết hiệu lực, chưa đối soát hoặc token cũ thì từ chối ghi. Sau tranh chấp phải đọc lại, không tự gửi lại.
- Khi lịch vượt thời hạn thì liên hệ gia hạn, tải lại dữ liệu và kiểm tra lại. Nếu khách không gia hạn, dừng lắp đặt vượt hạn. **PENDING** chủ nghiệp vụ xác định kết thúc yêu cầu còn phí, giải quyết khoản đã thu và đối soát hàng đang giữ hoặc đã xuất. Không tự đặt chính sách tài chính.
- Cảnh báo có căn cứ được lưu theo lịch và nguồn. Worker cảnh báo mới gửi WEB, giữ thông báo hiện hành cho phân công và liên hệ. Ưu tiên ảnh hưởng, quá giờ, cần điều phối hoặc hẹn lại, chờ duyệt, nguy cơ trễ rồi đã hẹn lại. Duy trì cảnh báo phụ.
- **TESTED** trên PostgreSQL tạm qua SiteVisitTests, PaidInstallationWorkflowTests và RentalRetrievalTests cho đổi lịch, hai tab, thay AE, chuyển KTV trước và sau xuất kho, từ chối, quá hạn, webhook mô phỏng, lịch MF03, kiểm tra lại và cảnh báo lặp. SiteVisitRoutePolicyTests kiểm tra biên giờ và biên nhận. **UNVERIFIED** bàn giao vật lý, UI RS-02, vận hành thực tế và tải lớn.

### MF01-UC-031 · Lịch qua ngày và chuẩn bị khi đổi giờ · RS-01.2

**IMPLEMENTED Backend.** Thay thế phần tương ứng MF01-UC-030 về cảnh báo, cách tính thời gian, quyền điều phối và M5. Liên quan khảo sát có biên nhận hợp lệ hoặc miễn phí, lắp đặt, chuyến bổ sung, thuê bổ sung, mở rộng Zone, thu hồi và kiểm tra lại. Điều kiện đầu vào là kế hoạch chưa đi và quyền hiện hành. Không tính tư vấn online là chuyến hiện trường.

1. Admin, AE và KTV xem cùng tình trạng trên hồ sơ được phép. Nếu qua giờ xuất phát dự kiến mà chưa tới hẹn, nhân viên vẫn đi được khi đủ điều kiện loại chuyến. Đúng giờ hẹn mà chưa đi thì khóa xuất phát. Lịch mới do nhân viên chốt sau khi khách đồng ý và máy chủ kiểm tra. Không cần Admin duyệt.
2. Chuyến trước chiếm ngày Việt Nam tiếp theo thì đánh dấu kế hoạch bị ảnh hưởng. Gửi cảnh báo đến Admin và nhân viên. Nếu không có lịch bị ảnh hưởng thì không phát cảnh báo điều phối. Đã về HQ vẫn tính ngày thực tế đã đi.
3. Hướng A. Nhân viên có thể đặt lại nhiệm vụ kế tiếp vào ngày trống dù chuyến cũ còn mở. Nếu cùng ngày hiện tại và cùng nhiệm vụ, xác nhận số phút chuẩn bị còn lại. Khi đổi ngày tính đủ lại. Ghi bằng chứng và giữ biên nhận, hợp đồng, phiếu, số lượng và serial. Có thể lặp với phiên bản mới.
4. Hướng B. Với lịch khảo sát bị ảnh hưởng, AE đang phụ trách có thể chủ động hẹn lại. Admin có thể yêu cầu AE đó liên hệ khách hoặc chuyển hồ sơ cho AE khác. Từ giờ xuất phát dự kiến, người mới nhận hồ sơ để hẹn lại, không được khởi hành theo lịch cũ. Trước giờ xuất phát, Admin có thể chọn người đủ điều kiện giữ lịch. Có thể khai kế hoạch chuẩn bị riêng kèm căn cứ cho người thay thế khi bị ảnh hưởng. Kiểm tra lại thời lượng di chuyển, lịch và điều kiện tiếp nhận. Không lấy xác nhận đã chuẩn bị của người cũ. Lắp đặt vẫn giữ người chịu trách nhiệm cho tới khi tiếp nhận thành công. Khi từ chối hoặc hết hạn, chọn lại nếu còn khả thi. Không đổi người trên chuyến đã đi.
5. Ngoại lệ. Khách từ chối thì ghi lý do và báo Admin. Xung đột ngày công tác, thay đổi phiên bản, thiếu quyền, thiếu thiết bị hoặc không đủ hạn hợp đồng thì không được vượt điều kiện tương ứng. Không tự hủy, hoàn tiền hay tạo lại giao dịch. Khách đã trả phí thuê bổ sung nhưng không gia hạn nằm ngoài RS-01 và RS-02.
6. **TESTED** SiteVisitRoutePolicyTests, SiteVisitTests, PaidInstallationWorkflowTests và RentalRetrievalTests kiểm tra biên giờ, quyền, ca qua đêm, tiếp nhận, tranh chấp và bảo toàn dữ liệu trên PostgreSQL tạm. **PENDING** UI, tải lớn và xác minh bàn giao vật lý.

### MF01-UC-032 · Điều phối lịch trước khi đi trên giao diện

**IMPLEMENTED FE · FarmOwner.** Chủ trại đã đăng nhập mở Tiến độ và nghiệm thu. 1. Đọc danh sách công việc lắp đặt của mình. 2. Tìm kiếm theo mã, khách hàng hoặc trang trại (tối đa 255 ký tự), lọc trạng thái và mở Chi tiết. 3. Quay lại danh sách đã lọc. Bỏ qua tham số điều phối lịch kể cả khi mở URL cũ. Không hiển thị bộ lọc lịch nội bộ hay gọi GET `/api/mf01/schedules`. Giữ ngày giờ lắp đặt. Nếu tải danh sách lỗi, bảng hiển thị thông báo để chủ trại tải lại. Không ghi dữ liệu. Kiểm thử hồi quy tại `e2e/vietnamese-workspace.spec.js`.

**IMPLEMENTED FE · RS-02.** Áp dụng cùng MF01-UC-031 cho Admin và người được giao khảo sát, lắp đặt hoặc thu hồi. Điều kiện đầu vào là hồ sơ có lịch MF01 trong phạm vi tài khoản.

1. Mở danh sách nghiệp vụ. Riêng danh sách tư vấn Admin dùng tab Cần xử lý lịch thay cho bộ lọc tình trạng. Cột Trạng thái ưu tiên hồ sơ đã kết thúc, cảnh báo lịch và tiến độ chuyến đi, sau đó đến báo cáo hoặc bước xử lý hồ sơ. Lịch khảo sát giữ giờ hẹn khi chuyến đi đã hoàn thành. Tư vấn trực tuyến không có cuộc hẹn tại vườn hiển thị Trực tuyến. Các danh sách khác vẫn lọc theo tình trạng chính hoặc việc cần xử lý. Dùng Chi tiết để kiểm tra giờ Việt Nam, các cảnh báo, người phụ trách và lịch sử. Nhãn lịch tách khỏi trạng thái hồ sơ. Không cộng cảnh báo phụ lần thứ hai.
2. Trước khi đi, nhân viên có quyền hẹn lại chọn kết quả liên hệ. Khi khách đồng ý, chọn ngày giờ, xem trước rồi xác nhận. Nếu cả hai lịch cùng ngày hiện tại ở Việt Nam, có thể nhập số phút chuẩn bị còn lại, nguyên không âm, trong định mức. Để trống tính đủ, nhập 0 khi đã chuẩn bị xong. Khi khách từ chối, nhập lý do thay cho giờ mới. Ghi chú tối đa 1000 ký tự. Không thêm bước duyệt hoặc thu phí.
3. Admin có thể yêu cầu liên hệ khách hoặc chọn Phân công lại theo quyền riêng. Giữ giờ hẹn và kiểm tra thời gian người mới với máy chủ. Khi phải lập kế hoạch thay thế, nhập thời gian chuẩn bị của người mới và lý do. Không sao chép số phút còn lại của người cũ.
4. Khi lưu thành công, tải lại lịch, quyền và lịch sử. Cảnh báo mới ưu tiên trước nhãn đã chốt. Không cấp lại thiết bị do đổi giờ. Nếu lịch thay đổi đồng thời, bỏ bản xem trước, tải lại và yêu cầu kiểm tra trước khi thao tác lại. Nếu mất quyền, đóng thao tác và tải lại phạm vi hiện hành. Khi máy chủ từ chối vì trùng lịch, thiếu thời gian, biên nhận hoặc hợp đồng, không tự chuyển sang luồng khác.

Bằng chứng kiểm thử FE nằm trong `tests/mf01-schedule.test.jsx`, `e2e/affected-site-visit.spec.js` và `e2e/rs02-return-visit-scheduling.spec.js`.

### Chuyến lắp đặt bổ sung tự động (MF01)

Với báo cáo hiện trường chưa hoàn thành của yêu cầu thuê ban đầu, KTV thống nhất giờ hẹn
mới với khách và nhập thời lượng chuẩn bị/lắp đặt. API xem trước
`POST /api/installation-jobs/{id}/field-work/return-visit-preview` tính tuyến và kiểm tra
lịch; API gửi báo cáo kiểm tra lại dưới khóa lịch nhân viên. Báo cáo cũ không lưu thời
lượng mới sử dụng thời lượng chuyến trước. Kế hoạch dự kiến chiếm mọi ngày công tác
(theo giờ Việt Nam), không trùng các nhiệm vụ khác hoặc ngày dự kiến về HQ của chuyến trước.

KTV vẫn có thể bắt đầu về và xác nhận về HQ khi báo cáo chờ duyệt. Admin duyệt báo cáo
một lần. Sau khi báo cáo được duyệt và chuyến trước đã về HQ, hệ thống tự kiểm tra
lại lịch và kho. Worker chạy mỗi phút để xử lý lại các báo cáo đang chờ; thao tác duyệt
và xác nhận về HQ cũng kích hoạt kiểm tra ngay. Thiếu tồn kho chuyển sang
`waitingStock` (Chờ bổ sung thiết bị) nhưng báo cáo vẫn APPROVED. Khi lịch không còn
khả thi, chuyển sang `needsScheduling` (Chờ hẹn lại); KTV sử dụng API đổi lịch MF01
hiện có, không gửi lại báo cáo hoặc yêu cầu Admin duyệt lần hai.

Khi đủ điều kiện, tạo đúng một chuyến bổ sung, tự cấp mã serial theo phạm vi thiếu đã
duyệt (không tự thêm số lượng dự phòng), và gửi thông báo cho KTV/khách hàng. Tạo
chuyến và cấp phát nằm trong cùng giao dịch; nếu cấp phát thất bại, không tạo lịch
chính thức và không cấp phát một phần. Thiết bị vẫn chưa xuất kho; KTV xác nhận nhận
đủ trong thời gian chuẩn bị, sau đó mới được xuất phát. Khách hàng chỉ thấy lịch đã
chốt và trạng thái đang sắp xếp lịch tiếp theo. Không thay đổi quy trình cấp phát
ban đầu, các báo cáo cũ chưa có kế hoạch tự động, xử lý khiếu nại nghiệm thu, MF02/MF03.

**IMPLEMENTED FE · Lịch sử báo cáo theo chuyến.** KTV phụ trách cùng nhiệm vụ, khi
bắt đầu lắp đặt ở chuyến tiếp theo, tiếp tục chỉnh sửa dữ liệu hiện trường đang lưu
(ranh giới, vị trí thiết bị và cấu hình), kiểm thử lại và lập báo cáo mới. Trang
Báo cáo hiển thị hướng dẫn tiếp tục công việc và danh sách phiên bản mới nhất trước,
phân biệt số chuyến, kết quả lắp đặt và trạng thái duyệt. KTV mở báo cáo đã gửi ở
chế độ chỉ xem theo bốn mục Báo cáo, Tiến độ, Thiết bị, Kết quả kiểm thử; Admin
giữ trang chi tiết và lịch sử phiên bản hiện có, bổ sung số chuyến. Không mở bản
cũ để thay đổi dữ liệu; thao tác chỉnh sửa theo yêu cầu Admin vẫn tạo phiên bản
mới. Không thay đổi điều kiện duyệt, nghiệm thu hay đồng bộ nông trại và khu vực.
Kiểm thử hồi quy: `FE/tests/installation-report-history.test.jsx`,
`FE/e2e/b913-field-placement.spec.js` (fixture, không phát sinh email thật).

**IMPLEMENTED · Lịch công tác KTV và trạng thái chuyến bổ sung (chưa xác minh BE/runtime).**
KTV mở mục Lịch công tác hoặc từ danh sách Công việc lắp đặt. API GET
`/api/operations/calendar?from&to` vẫn giới hạn KTV theo chính tài khoản đang đăng nhập;
bổ sung `fieldTrips` (lịch đã phân công, từng chuyến lắp đặt/thu hồi, và kế hoạch bổ sung
đang giữ lịch), không thay đổi API ghi hay quy tắc xếp lịch. Lịch theo ngày Việt Nam,
hiển thị cả ngày chuẩn bị và ngày về; chuyến quá hạn chưa về kéo dài đến ngày hiện tại.
Kế hoạch dự kiến có nhãn riêng, không phải lịch đã chốt; kế hoạch hết hiệu lực/chờ hẹn
lại không giữ lịch. KTV chọn ngày để xem thời gian và mở hồ sơ, ngày trống không
thay cho kiểm tra lịch của Backend. Lịch dịch vụ dùng dữ liệu đọc hiện có.
Trạng thái bổ sung `supplementStatus` được trả về tại danh sách yêu cầu và danh sách/chi tiết nhiệm vụ;
Admin không còn việc cần xếp lịch thủ công đối với báo cáo có kế hoạch tự động,
riêng báo cáo cũ giữ cơ chế cũ. Khi KTV đang chờ kho, thông báo chỉ xác nhận lịch dự
kiến; chỉ công bố lịch chính thức sau khi hệ thống cấp phát thành công. Khách hàng
xem lịch từng chuyến đã chốt và trạng thái đang sắp xếp lịch mới. Giữ quyền nhận
thiết bị sớm của chuyến đầu, dữ liệu lịch sử hiện có và báo lỗi thiết bị hiện có.
Kiểm thử: `FE/tests/technician-calendar.test.js`, `FE/tests/technician-calendar-page.test.jsx`, `FE/tests/permissions.test.js`,
kiểm thử hồi quy InstallationJobs/Requests và `PaidInstallationWorkflowTests.cs`.

**IMPLEMENTED · Phân biệt phạm vi cấp bổ sung MF01 với kết quả kiểm thử.**
KTV tự kiểm tra kết nối, nguồn điện và thiết bị tại hiện trường; nếu xác định cần
thay thiết bị, báo lỗi đúng serial (hoặc xác nhận hỏng khi xử lý lần kiểm thử).
Nếu có spare cùng SKU, KTV có thể thay ngay; nếu chưa có, báo cáo chưa hoàn thành
kèm kế hoạch chuyến sau. `Passed` chỉ phản ánh kết quả kiểm thử; `Retained` là số
serial đúng dòng/SKU/phạm vi đã xác nhận lắp đặt và không bị báo lỗi, còn giữ tại
Farm. `Missing = Required - Retained` là lượng thực cần cấp, trong đó
`ReplacementRequired` là phần tương ứng lỗi chưa có serial thay. Thiết bị chưa
lắp sẽ được đối soát kho khi về HQ; có thể cấp lại cho chuyến sau, còn thiết bị
đã lắp nhưng chưa đạt không yêu cầu cấp thêm chỉ vì thiếu dữ liệu. Báo cáo chưa
hoàn thành với lượng cấp bằng 0 vẫn có thể chốt chuyến kiểm tra lại; không bỏ
điều kiện kiểm thử đạt để nghiệm thu. Giữ nguyên dữ liệu báo cáo đã nộp trước
đây; các trường mới chỉ có ở báo cáo mới. Chỉ áp dụng MF01 lắp mới, không thay
logic cấp phát của MF02/MF03. Test: `InstallationCompletionScopeTests.cs`.

### Tổng quan công việc của kỹ thuật viên — IMPLEMENTED

**Tác nhân và điều kiện.** Người dùng đăng nhập, chọn vai trò Kỹ thuật viên và mở `/app/dashboard`. Dùng thông tin phiên hiện tại, không yêu cầu nhập mã nhân viên, nông trại hay khu vực.

1. Trang đọc các danh sách lắp đặt, bảo trì và sửa chữa, thu hồi thiết bị và dịch vụ UAV. Đối chiếu người được giao bằng `technicianId`, `operatorId` hoặc `schedule.employeeId`. Khi chuyến thu hồi thiếu mã nhân viên, chỉ sử dụng phạm vi KTV đã lọc ở máy chủ nếu tài khoản không kiêm quản trị viên.
2. Mỗi lối tắt hiển thị số việc đang mở và dẫn tới danh sách tương ứng. Khung đầu trang mở hồ sơ ưu tiên nhất. Thứ tự hiển thị là chờ tiếp nhận, cảnh báo lịch hoặc cần chỉnh sửa, đang thực hiện, có hẹn hôm nay rồi các việc khác. Trong nhóm, ưu tiên hạn phản hồi nếu có, sau đó dùng giờ hẹn. Đây là cách sắp xếp trên giao diện, không thay đổi quyền nhận việc hoặc trạng thái phía máy chủ.
3. Chọn **Đang mở**, **Hôm nay**, **Chờ tiếp nhận** hoặc **Lịch sử**. Hôm nay chỉ tính việc đang mở có hẹn theo giờ Việt Nam. Danh sách UAV chỉ cung cấp giờ mong muốn nên không tính vào lịch hẹn hôm nay. Lịch sử gồm việc đã kết thúc, bị hủy, từ chối, thất bại hoặc hết hạn tiếp nhận còn trong phạm vi API. Duyệt tối đa 6 dòng mỗi trang.
4. Chọn tên công việc hoặc mũi tên để mở đúng mã hồ sơ. Trang chi tiết tiếp tục kiểm tra quyền và trạng thái trước khi cho phép thao tác. Chọn **Làm mới** để lấy dữ liệu mới. Tổng quan chỉ đọc, không tự tiếp nhận, lưu thay đổi, gửi thư hoặc tải ảnh, video và hồ sơ chi tiết.

**Ngoại lệ và bước tiếp theo**

- “Chưa có công việc đang mở” hoặc “Không có phân công chờ tiếp nhận” cho biết bộ lọc hiện tại trống. KTV đổi bộ lọc hoặc làm mới sau khi nhận phân công. Không tạo việc mẫu.
- “Chưa tải được … Số liệu có thể chưa đầy đủ.” KTV chọn **Thử lại** để tải lại các nhóm lỗi. Các nhóm tải được vẫn dùng được. Trong khi tải, nút làm mới bị khóa. Không ghi dữ liệu.
- Hết hạn tiếp nhận lắp đặt theo `acceptanceDeadlineAt`, giao diện chuyển mục sang lịch sử. KTV mở hồ sơ để đối chiếu hoặc liên hệ quản trị viên nếu cần giao lại. Với dịch vụ, dùng trạng thái do Backend trả về.

**Đồng nhất lịch MF01.** Khi công việc lắp đặt có `supplementStatus` chưa chốt hoặc đang chờ bổ sung, dashboard KTV dùng nhãn trạng thái tương ứng, không hiển thị cuộc hẹn cũ là lịch mới, không tính vào bộ lọc Hôm nay. Khi đã chốt lịch, dùng thời gian do Backend trả về. Không thay đổi lịch bảo trì, thu hồi hoặc UAV. Kiểm thử: `tests/technician-dashboard.test.jsx`.

**Giới hạn và truy vết.** Các API GET `/api/installation-jobs`, `/api/service-jobs` và `/api/uav-services` được đọc theo trang. `/api/rental-retrievals` trả tối đa 100 chuyến gần nhất. Mốc thời gian trên trang được đánh giá lại sau mỗi 30 giây, danh sách lấy lại khi mở trang hoặc làm mới. Không thay đổi hợp đồng API, quy tắc MF01-UC-014 hay tích hợp MF02. Mã Frontend tại `features/dashboard/pages/TechnicianDashboard.jsx` và `features/dashboard/technicianWork.js` trong `src`.

**TESTED 02/01/2027.** Edge 1440, 768 và 390 px. `e2e/vietnamese-workspace.spec.js` dùng Backend thật, PostgreSQL và hộp thư tạm cho tài khoản KTV chưa có việc và điều hướng bốn vai trò. `e2e/service-job-navigation.spec.js` dùng fixture kiểm tra điều hướng dịch vụ và lịch sử. `tests/technician-dashboard.test.jsx` kiểm tra lọc theo tài khoản, giờ Việt Nam, hết hạn, thu hồi và UAV. Kiểm tra tương tác với API giả lập cho cả bốn loại hồ sơ, quay lại, phân trang 101 bản ghi, lỗi từng nhóm và thử lại. **UNVERIFIED** với tài khoản thật có sẵn việc ở cả bốn nhóm.
