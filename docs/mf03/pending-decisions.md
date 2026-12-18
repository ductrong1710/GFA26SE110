# Quyết định nghiệp vụ · MF03-32 đến MF03-35

[Kế hoạch tổng và thứ tự triển khai](../archive/MF03_IMPLEMENTATION_PLAN.md)

**Đầu ra.** Ghi rõ phần khác quy tắc đang chạy và bằng chứng cần có để đưa từng phần trở lại kế hoạch triển khai.

**Điều kiện bắt đầu.** Các phiếu này theo dõi quyết định. Ước lượng dành cho chuẩn bị bàn giao; công sức triển khai được ước lượng sau khi chốt nghiệp vụ.

## Điểm vào trong mã nguồn

- Đọc mục 16, 20 và 21 trong BE `docs/business/MF03_MAINTENANCE_REPLACEMENT_DESIGN.md` cùng `docs/business/BUSINESS_RULES.md`.
- Luồng chuẩn đã chọn là đóng sự cố thông qua Service Job. Bảng cũ có ý tưởng đóng từ xa, nằm ngoài phạm vi đã chốt.

## Task theo thứ tự thực hiện

<a id="mf03-32"></a>

### MF03-32 · Quy tắc lịch ba mốc và KTV nhận hoặc từ chối

| Loại | Ưu tiên | Trạng thái | Phụ thuộc | Ước lượng |
|---|---|---|---|---|
| Integration | P1 | Done | Chủ nghiệp vụ + Admin điều phối | 1–2 giờ |

**Vị trí và dữ liệu.** `ServiceJobsController`, `ServiceJobRepository`, `TechnicianCalendar`; so sánh `InstallationJobsController.assignment-response`.

**Các bước**

1. Chốt ý nghĩa đi/đến/về, khi nào giữ/nhả KTV, thời hạn phản hồi và cách chuyển job cũ đang `ASSIGNED`.
2. Chốt hiệu lực từ chối theo job, lý do và hành vi hai Admin cùng mời hoặc KTV phản hồi sau đổi revision.

**Nghiệm thu.** Có bảng chuyển trạng thái, quyền, điều kiện thời gian, lời nhắn khi lỗi và quyết định sửa rule có dấu vết.

**Kiểm thử hoặc bằng chứng.** Bộ ca yêu cầu: đi ≤ đến ≤ về, nhả lịch, không mời lại trong cùng job, vẫn nhận job khác và không xung đột lịch lắp.

**Quyết định ngày 09/12/2026 · `IMPLEMENTED`.** Chủ dự án đã chốt ba mốc lịch và quyền phản hồi. Lượt giao mới dùng lời mời. Luồng giao thẳng trước MF03-32 chỉ còn áp dụng cho việc đã giao và việc bảo trì định kỳ do hệ thống tạo. [Form phân công hiện tại](../../src/features/service-jobs/components/ServiceJobAssignmentForm.jsx) · [Bằng chứng tranh lịch hiện hành](phase-06-acceptance.md#mf03-29)

| Thao tác | Trạng thái và lịch đã triển khai | Thông tin người dùng cần thấy |
|---|---|---|
| Admin mời KTV | Chờ KTV phản hồi. Giữ lịch ngay khi ghi thành công, dùng lịch chung MF01/MF03. | Ba giờ dự kiến theo giờ Việt Nam: rời trụ sở ≤ đến Farm ≤ về trụ sở. KTV thấy hạn trả lời là mốc sớm hơn giữa 5 giờ sau lời mời và giờ rời trụ sở. |
| KTV được mời đồng ý trước hạn | Chuyển sang đã nhận, giữ lịch. KTV có thể bắt đầu qua thao tác riêng. | Hiện giờ hẹn, trạng thái đã nhận và thao tác bắt đầu. |
| KTV từ chối trước hạn | Bắt buộc nhập lý do. Nhả lịch ngay, chuyển việc về Admin điều phối. | Admin thấy lý do và chọn người khác. KTV đã từ chối vẫn có thể nhận việc khác nhưng không được mời lại cùng mã công việc. |
| Đến hạn chưa trả lời | Nhả lịch, ghi hết hạn, Admin được mời lại cùng người nếu lịch mới còn hợp lệ. | KTV thấy “Đã hết hạn phản hồi.”, Admin thấy việc chờ phân công lại. |
| Mở một việc đã ở `ASSIGNED` trước nâng cấp | KTV bắt đầu theo luồng hiện hành. Chỉ áp dụng lời mời mới khi Admin phân công lại theo luồng mới. | Giữ giờ hẹn lịch sử, không tự suy diễn giờ đi/về hay tạo quyết định nhận thay KTV. |

**Điều kiện nghiệm thu.** Ví dụ theo giờ Việt Nam, Admin gửi lời mời lúc 08:00 cho chuyến đi 10:00, đến Farm 11:00 và về 15:00. KTV được nhận lúc 09:59. Phản hồi đúng 10:00 được xử lý là hết hạn. Nếu mời lúc 08:00 cho chuyến ngày hôm sau, hạn là 13:00 hôm nay.

1. Cho hai Admin cùng mời một KTV trong cùng ngày, kể cả khi một lời mời thuộc lịch lắp đặt. Chỉ một lệnh giữ được lịch. Admin gặp xung đột giữ bản nháp để chọn người hoặc ngày khác.
2. Sau khi KTV từ chối việc A, Admin mời lại cùng người ở việc A phải bị chặn kể cả đổi ngày. Khi mời cho việc B, kiểm lại lịch còn trống. Khi lời mời A chỉ hết hạn, Admin có thể lập lời mời mới cho việc A.
3. Cho KTV phản hồi từ tab cũ sau khi Admin đổi người hoặc đổi lịch. Kiểm quyền và phiên bản trước khi ghi. Lượt bị từ chối không thêm lịch sử phản hồi và không nhả lịch của lời mời hiện hành.
4. Mở việc cũ trên FE hiện hành và gửi yêu cầu từ FE cũ sau nâng cấp. Demo việc cũ bắt đầu được và client cũ nhận thông báo xử lý rõ ràng khi thiếu các mốc cho lượt mời mới. Chỉ ghi `TESTED` sau khi có bằng chứng.

**Bằng chứng 09/12/2026 · `TESTED`.** Hai ca Edge trên API thật và cùng PostgreSQL tạm dùng TestMailbox. KTV nhận việc và sửa đến khi đóng, từ chối có lý do, được mời cho việc khác, nhận xung đột khi phản hồi revision cũ và bắt đầu được việc `ASSIGNED` cũ do fixture dựng. Ca lịch ngày sau kiểm hạn 5 giờ kể từ khi mời. Ca đi sớm kiểm hạn bằng đúng giờ rời trụ sở. Ca hết hạn đưa deadline trong DB tạm về giờ hiện tại. Admin đọc được lý do và API chặn mời lại cùng việc. Lượt chạy lại sau khi sửa kiểm hạn dưới khóa lịch đạt 2/2. Ảnh 1440/768/390 px ở `.local/paid-browser-farm_auth_tests_48f1721470845f68/`. Hai nhóm Vitest `service-jobs` và `device-incidents` đạt 35/35. Lượt nâng cấp trên Edge đạt 4/4 với DB tạm `farm_auth_tests_d6cf506cc98694ab`. Admin dùng bundle FE cũ gửi lịch thiếu mốc đi/về, thấy lỗi tiếng Việt và sự cố vẫn chưa có công việc. Bản FE quay lui đọc được dữ liệu mới. Ca tích hợp `Acceptance_waiting_for_the_calendar_lock_expires_at_the_exact_deadline` cho KTV bấm nhận trước hạn 1 ms, nhả khóa lịch đúng hạn và xác minh HTTP 409 cùng đúng một sự kiện hết hạn. Nhóm tích hợp lịch và nghiệm thu đạt 6/6 trong BE `.local/mf03-32-deadline.log`. [Hai ca Edge](../../e2e/service-closure.spec.js) · [Script và fixture cách ly](../../README.md#browser-verification-with-a-disposable-database)

Mốc nhận vật tư thuộc phần liên quan MF03-19, cần quyết định riêng về thời điểm cho phép nhận. Chi tiết quyền, ngoại lệ và tác động dữ liệu nằm ở mục 21, MF03-32 trong đặc tả Backend.

<a id="mf03-33"></a>

### MF03-33 · Quyền về phí, Owner trả nghiệm thu và chứng từ điện tử

| Loại | Ưu tiên | Trạng thái | Phụ thuộc | Ước lượng |
|---|---|---|---|---|
| Integration | P1 | TESTED | Thu ngoài hệ thống và bồi thường do phụ trách hợp đồng xử lý | 1–2 giờ |

**Vị trí và dữ liệu.** `ServicePlan`, `ServiceReportRepository.DecideAsync`; hiện có giá snapshot, chữ ký, Owner xác nhận rồi Admin duyệt/trả.

**Các bước**

1. Chốt thẩm quyền báo giá/thu ngoài hệ thống, bồi thường, thời điểm đồng ý theo phiên bản; quy trình xử lý khi Owner từ chối.
2. Chốt chuyển tiếp hợp đồng và báo cáo giấy dở dang, quyền ủy quyền, hiệu lực của phản ánh và điều kiện nộp lại.

**Nghiệm thu.** Có ma trận actor × loại hợp đồng × phiên bản và ví dụ quyết định. Không đưa thanh toán online vào MF03.

**Kiểm thử hoặc bằng chứng.** Ca nghiệm thu yêu cầu: chủ khác từ chối, quote đã sửa sau đồng ý, report cũ, admin duyệt trước thời điểm và hồ sơ đang xử lý lúc chuyển tiếp.

**Phạm vi đã triển khai ngày 09/12/2026 · `IMPLEMENTED`.** Áp dụng cho công việc sửa tại chỗ tạo mới từ thiết bị thuộc hợp đồng điện tử. Backend xác định quy trình khi tạo việc từ hợp đồng đã liên kết. Hồ sơ cũ, kể cả việc thuộc hợp đồng điện tử đang chờ nghiệm thu, đi tiếp theo quy trình lúc mở.

| Người thao tác | Hợp đồng giấy và công việc đã mở | Công việc sửa điện tử mới |
|---|---|---|
| KTV được giao | Lập phương án, lưu giá và lý do từng dòng. Nộp ảnh thỏa thuận khi thực hiện và ảnh bàn giao khi gửi báo cáo. | Lập phương án theo giá đã lưu. Sau khi đủ duyệt, ghi công việc đã thực hiện và kết quả kiểm tra theo đúng thiết bị. |
| Admin điều phối | Duyệt hoặc trả phương án. Có thể trả báo cáo để làm lại hoặc duyệt cuối sau khi Owner xác nhận và đủ điều kiện. | Duyệt phương án trước khi gửi phần có phí cho Owner. Khi Owner phản ánh, đọc lý do và giao xử lý lại. Duyệt cuối trên đúng bản đã được Owner xác nhận và có kết quả kiểm tra đạt. |
| Owner đứng tên hợp đồng và còn quyền tại Farm | Xác nhận hoạt động trên bản báo cáo mới nhất. | Đồng ý hoặc từ chối bản báo giá có phí. Khi nghiệm thu, xác nhận hoạt động hoặc phản ánh có lý do trên bản báo cáo mới nhất. Mỗi quyết định lưu người, thời điểm máy chủ và phiên bản. |

**Ví dụ theo phiên bản.**

1. Hai linh kiện giá 150.000 đồng mỗi chiếc tạo tổng 300.000 đồng. Nếu cả hai thuộc bảo hành, tổng là 0 đồng và chỉ cần Admin duyệt phương án trước khi KTV thực hiện. Nếu Owner đã đồng ý 300.000 đồng rồi số lượng tăng lên ba, bản 450.000 đồng cần Admin duyệt và Owner đồng ý lại. Khi Owner từ chối, Admin xử lý hoặc yêu cầu KTV lập bản khác. Thu ngoài hệ thống và bồi thường do phụ trách hợp đồng xử lý riêng.
2. Owner phản ánh báo cáo 1 vì thiết bị còn mất kết nối. Sự cố tiếp tục mở. Admin ghi hướng xử lý, KTV sửa và nộp báo cáo 2. Bản 1 giữ nguyên phản ánh. Chỉ bản 2 có đủ bằng chứng, được Owner xác nhận và Admin duyệt mới đóng việc. Người cùng Farm nhưng không đứng tên hợp đồng không có quyền quyết định theo phương án này.

**Bằng chứng.** Edge đã kiểm từ chối 150.000 đồng, thu hồi bản 300.000 đồng đã đồng ý, từ chối quyết định trên tab cũ và duyệt lại 450.000 đồng. Owner phản ánh bản 1, Admin giao làm lại và chỉ duyệt đóng sau khi Owner xác nhận bản 2. Hồ sơ qua nâng cấp giữ quy trình giấy. [Bằng chứng theo vai trò](phase-06-acceptance.md#mf03-33) Ba ca tích hợp đã đạt trên PostgreSQL tạm, gồm quyền sai chủ, mất quyền tại Farm, quy trình giấy và việc điện tử có phản ánh. Đặc tả Backend mục 21, MF03-33 ghi điều kiện và kết quả mong đợi. [Ca Edge hiện hành](../../e2e/service-closure.spec.js) · [Ca giá và chứng từ dùng API mô phỏng](../../e2e/service-report-review.spec.js)

<a id="mf03-34"></a>

### MF03-34 · Thay serial điện tử và truy vết dữ liệu

| Loại | Ưu tiên | Trạng thái | Phụ thuộc | Ước lượng |
|---|---|---|---|---|
| Integration | P1 | IMPLEMENTED · TESTED qua API và Edge | MF01 + MF02 + KTV/QA | 2–4 giờ |

**Vị trí và dữ liệu.** `ServiceReplacementRepository`, entitlement MF01, mapping/ACK và Mission của MF02.

**Các bước**

1. KTV ghi nhận tháo serial cũ và lắp spare khác serial, cùng SKU đã xuất cho việc. Quyền thu mới của serial cũ kết thúc tại mốc tháo. Mẫu hợp lệ thu trước đó giữ nguồn gốc cũ, kể cả khi đến muộn.
2. Trong thời gian chờ, serial mới chỉ nhận cấu hình và phục vụ kiểm thử theo quyền công việc. Dữ liệu `InstallationTest` thuộc lần thử và nằm ngoài dashboard, cảnh báo vận hành.
3. Theo quyết định của chủ dự án ngày 09/12/2026, MF02 kiểm đạt, chủ hợp đồng còn quyền Farm xác nhận đúng bản, rồi Admin duyệt báo cáo cuối. Quyền vận hành serial mới bắt đầu tại lần duyệt cuối hợp lệ. ACK hoặc kết quả đạt riêng lẻ chưa mở quyền. Khi báo cáo bị trả, KTV xử lý trên hiện trạng đã ghi và nộp phiên bản mới.

4. Mẫu MF02 có khoảng sai số cắt ngang lúc tháo được lưu chờ. Admin xem giờ đo, hai cận, serial và mốc tháo do Backend cung cấp. Admin ghi bằng chứng MF02/KTV cùng giờ thu đã xác minh để duyệt, hoặc lý do để loại. Khi duyệt, giờ thu phải nằm trong khoảng sai số, từ lúc đo, trước lúc tháo và còn quyền lịch sử. Backend giữ nguyên ID, serial và setup của số đo.

**Nghiệm thu theo SKU.** Cảm biến có phép kiểm dùng kết quả MF02 đúng serial, setup và cấu hình. Với SKU thiếu phép kiểm, KTV nhập biên bản kiểm thực địa đã xác minh với MF02. Từng cụm liên quan phải có ACK từ hai gateway trước khi xác minh.

**Giới hạn.** Phần cứng/firmware tại Farm còn `UNVERIFIED`. MF02/KTV/QA phụ trách bằng chứng thực địa và ngưỡng, hạn ACK theo SKU. Ở mốc kích hoạt mới, MF02 hiện từ chối khoảng thu vượt phạm vi grant. Việc mở thêm đối soát cho mốc này còn `PENDING`. Thu thực tế tại kho và chuyến bổ sung chuyển MF03-35.

**Bằng chứng.** Backend và PostgreSQL tạm đã kiểm thay cảm biến, UAV, gateway cảm biến và gateway UAV dùng chung hai Zone. Hai ca kiểm mẫu đến muộn theo mốc tháo, ba ca kiểm hồi quy nghiệm thu. Edge dùng API giả lập đã kiểm thao tác KTV, Owner và Admin ở 768, 390 và 1440 px. Nhóm unit sync trước đó đạt 12/12 với repository giả. [Bàn giao MF03-34](phase-06-acceptance.md#mf03-34)

<a id="mf03-35"></a>

### MF03-35 · Chuyến bổ sung và thực nhận theo serial · `IMPLEMENTED`

1. KTV phụ trách mở lượt đang thực hiện, ghi việc đã làm, hạng mục còn lỗi và lý do dừng. Có thể kê SKU, lượng cần và đề xuất lịch. Owner thấy tiến độ. Admin thấy nhu cầu để điều phối.
2. KTV về HQ và kê từng serial đã xuất hoặc tháo. Bảng kê hoàn tất lưu mốc về và giải phóng phiếu chưa xuất trong lượt. Hàng thiếu giữ dòng mở.
3. Admin xác nhận từng serial theo tình trạng thực nhận và chứng từ kho. Spare chưa lắp đã kiểm tốt trở lại khả dụng. Serial đã lắp ở Farm và hàng lỗi tiếp tục nằm ngoài lượng có thể cấp. Dòng nhận trễ vẫn tra được sau khi công việc đóng.
4. Khi còn việc, Admin xếp lượt bổ sung trên cùng công việc. Backend kiểm mốc về, quyền thiết bị, lịch KTV và số dư SKU đã kê. KTV nhận lời mời, bắt đầu và hoàn tất theo luồng MF03-33/34.

| Bên phụ trách | Quyết định còn `PENDING` | Bằng chứng để triển khai |
|---|---|---|
| Admin và kho | Hạn theo dõi và căn cứ đóng dòng mất, tráo hoặc hỏng chưa thu. | Biên bản xác minh dẫn đúng serial, lượt, người chịu trách nhiệm và quyết định xử lý. |
| Chủ nghiệp vụ, kho và phụ trách hợp đồng | Nguồn tồn vật tư không serial, cho mượn, đổi khác SKU, bồi thường và sửa hợp đồng. | Quyết định được duyệt, chứng từ và liên kết đến công việc/hợp đồng gốc. |

Đặc tả Backend nằm tại `docs/business/MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-35`. Hành trình tự test và kết quả theo vai trò nằm ở [nghiệm thu T08/T10](phase-06-acceptance.md#mf03-35).

## Bàn giao

Khi chủ nghiệp vụ chốt một quyết định, cập nhật đặc tả Backend, thêm task có phạm vi rõ và kiểm hồi quy tương thích trước khi triển khai.

