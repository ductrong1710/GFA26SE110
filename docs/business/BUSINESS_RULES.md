# BUSINESS_RULES.md

## Phase 11 — Physical identity for dynamic measurements

Measurement v2 chỉ được thu và đồng bộ theo cặp SensorChannel đang cấu hình và serial cảm biến thuộc operational InstallationChannelBinding, trong phạm vi registration/rental/farm/zone hiện hữu. Desired configuration SAVED hoặc APPLIED không cấp thêm quyền. Backend đóng băng serial/setup thực khi ghi lịch sử; không dùng serial Node thay cho physical instance của v2. Unknown channel, sai serial và raw unresolved v2 ngoài binding đều bị từ chối. Dữ liệu v1 và batch đã lưu tiếp tục tương thích; không đổi ID/payload khi retry. Chi tiết: [Dynamic measurement protocol](../devices/DYNAMIC_MEASUREMENT_PROTOCOL.md).

### Site visit departure progress

`work_status` may be null on legacy revisions. GET derives the effective state from saved timestamps without writing. For a scheduled, eligible revision, `WorkStartAt = ProposedAt - (PreparationDurationSeconds + DrivingDurationSeconds)` is a planning milestone. The assigned engineer may depart early once the current visit is approved, scheduled and paid when required. POST depart records the actual server time, and `canDepart` and `canDepartReason` use the same eligibility rules; when the stored start is absent, the API recomputes it only if all formula inputs exist. A trip already in progress is not checked retroactively. The flow is `WAITING_DEPARTURE → TRAVELING → ARRIVED → SURVEYING → COMPLETED`. `ARRIVED` is derived from `ArrivedAt` with no `SurveyStartedAt`, so the stored work-status check constraint and existing schema need no change. Arrival records evidence and a timestamp only; a separate engineer action starts survey time. First successful report submission and completion are saved in one transaction. Completed or superseded revisions are never reinitialized.

### Báo cáo khảo sát và đề xuất kỹ thuật

Báo cáo chi phí tại vườn mới dùng biểu phí một chiều `ROAD-40-65-100-v3`. Dưới 40 km miễn phí, từ 40 đến 65 km là 100.000 đồng, trên 65 đến 100 km là 200.000 đồng. Trên 100 km cộng 3.000 đồng cho mỗi kilômét vượt mốc theo khoảng cách thực tế, làm tròn kết quả tiền đến đồng gần nhất. Kết quả OSRM, giá trị điều chỉnh và lý do/nguồn tham khảo được lưu theo phiên bản. Hẹn lại chỉ đổi ngày giữ nguyên tuyến và phí đã duyệt.

Hình thức đăng ký ban đầu giữ nguyên. Dùng hình thức này nếu khách giữ lựa chọn. Khi khách muốn đổi, AE được giao cập nhật hình thức đang áp dụng và ghi lịch sử. Không có lượt duyệt hình thức riêng. Có thể đổi trước khi gửi đề xuất. Từ tại vườn sang online còn được phép khi thu hồi đề xuất chờ duyệt kèm lý do, sau khi đề xuất bị trả, sau khi duyệt nhưng chưa nhận phí, hoặc khi chuyến miễn phí đã chốt nhưng chưa xuất phát. Thu hồi giữ thông tin duyệt và chốt trong phiên bản cũ, vô hiệu hóa phiên bản và giải phóng lịch.

Chỉ đổi sau khi xác minh chưa nhận tiền và đóng link PayOS còn mở nếu có. Tiền đã nhận, giao dịch chưa rõ, AE đã xuất phát, dữ liệu khảo sát thực tế đã ghi hoặc báo cáo kỹ thuật đã gửi đều khóa đổi. Dữ liệu thực địa chỉ ghi khi lịch đã duyệt, đã chốt, đủ điều kiện thanh toán, AE đã đến nơi có ảnh xác nhận và đã bắt đầu khảo sát. Các điều kiện đến nơi chỉ áp dụng cho dữ liệu thực địa.

Báo cáo của AE được giao đi qua Draft → Pending → Approved hoặc Returned. Khi lưu sau Returned, hệ thống tạo revision kế tiếp từ nội dung AE sao chép và chỉnh sửa. Bản đã gửi khóa nội dung. Quyết định của Admin áp dụng trên revision đã nộp và người lập không thể tự phê duyệt. Gửi và xử lý báo cáo tạo thông báo qua workflow hiện có.

Trong phương án thuê theo Zone, chức năng đo trong danh mục lấy từ loại thiết bị kho. Bộ lọc chỉ thay đổi thiết bị hiển thị. Trường giám sát cũ được lưu theo báo cáo và không đặt điều kiện độ phủ cho phương án thuê theo Zone. Khi gửi, hệ thống kiểm tra tổng số lượng các Zone và chốt định danh kho, định danh nội dung cho thuê, tên, SKU, chức năng đo và giá. Khi duyệt phương án thuê, hệ thống kiểm tra lại tồn khả dụng và lưu lượng giữ theo SKU cùng snapshot. Chưa xuất kho theo serial tại bước này.

Polygon farm và zone là ranh giới dự kiến. Zone có thể thiếu polygon hoặc dùng diện tích khai báo. Các polygon zone phải nằm trong farm nếu có ranh giới farm. Các zone được chung biên và không chồng lấn diện tích. Nhu cầu độ ẩm, ánh sáng, nhiệt độ là thông số đo theo zone. Phê duyệt kết thúc luồng báo cáo kỹ thuật miễn phí, không tạo tài khoản, thiết bị, yêu cầu lắp đặt hay giao dịch.


An Administrator may explicitly reopen CLOSED service work with a fresh revision, future appointment, active technician and reason. The affected device or its recorded replacement must still be assigned under a non-ended rental. Reopening records REOPENED and returns the job to ASSIGNED and its incident to OPEN without changing approved reports. Further work requires a new service plan, report, owner confirmation and administrator approval.

### Lắp đặt MF01 và công tác dịch vụ MF03

MF01: KTV gửi báo cáo lắp đặt; Admin duyệt hoặc trả báo cáo có lý do. Sau khi Admin duyệt báo cáo hoàn chỉnh, đúng khách hàng mới được nghiệm thu. Nghiệm thu hợp lệ mở thanh toán phần còn lại. Hợp đồng kích hoạt khi đủ điều kiện và xác minh đã trả đủ; nếu số dư bằng 0, kích hoạt khi đủ điều kiện mà không tạo khoản thu. Duyệt báo cáo tách biệt với xác nhận KTV về trụ sở và hoàn kho. Xem [UC-019](MF01_BUSINESS_WORKFLOWS.md#uc-019) và [UC-021](MF01_BUSINESS_WORKFLOWS.md#uc-021).

MF03 đọc serial từ liên kết lắp đặt của hợp đồng điện tử MF01 đã kích hoạt. Chủ hợp đồng phải còn quyền tại nông trại, hợp đồng còn hạn và nếu là thiết bị Zone thì kỳ thuê Zone còn hiệu lực. UAV và UAV Gateway dùng kỳ thuê cấp Farm. Thiết bị yếu, lỗi hoặc mất kết nối vẫn báo được nếu serial còn thuộc hợp đồng. Việc báo sự cố không cấp quyền bay, thu thập dữ liệu hoặc điều khiển thiết bị. Nhánh báo bằng dữ liệu thuê cũ vẫn áp dụng cho thiết bị chưa trả đủ điều kiện và không có liên kết MF01 chồng lấn.

Nhánh hợp đồng giấy cho phép báo thiết bị sau bàn giao đã duyệt kể cả khi hợp đồng còn `DRAFT` đến ngày bắt đầu, hoặc đã hết hạn nhưng thiết bị chưa trả. Hợp đồng đã `ENDED`, thiết bị đã trả, allocation đã giải phóng và thiết bị thuộc liên kết MF01 đều bị loại. Nhánh này không cấp quyền vận hành trước ngày bắt đầu thuê.

Khi quản trị viên xác định thiết bị cho sự cố báo theo nông trại, danh mục và lệnh giao việc dùng chung điều kiện đối với lượt cấp của hợp đồng giấy tại nông trại đó. Thiết bị được xác định sau nằm trên công việc để bảo toàn nội dung chủ vườn đã báo. [MF03-09](MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-09)

MF03-04 cho phép chủ vườn ghi Zone quan sát, thời điểm phát hiện, loại triệu chứng và tác động khi báo theo Farm, assignment giấy hoặc serial điện tử. Zone quan sát phải thuộc Farm xác định từ nguồn đã kiểm quyền. Việc chọn Zone chỉ ghi nhận nơi có triệu chứng. Backend lưu thời điểm phát hiện theo UTC và tự ghi thời điểm nhận báo cáo. Người báo còn quyền Farm và Admin đọc được thông tin này trong chi tiết sự cố. [Quy trình và ngoại lệ](MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-04)

MF03-05 cho phép chủ vườn gửi lại cùng báo cáo bằng khóa tùy chọn. Một người báo và một khóa chỉ tạo một hồ sơ cùng một bộ thông báo Admin. Hệ thống kiểm lại quyền và phạm vi trước khi trả hồ sơ cũ. Dùng lại khóa cho nội dung khác trả `409`. [Quy trình gửi lại](MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-05)

MF03-33 áp dụng cho việc sửa giữ nguyên serial được tạo từ hợp đồng điện tử sau chuyển tiếp. Admin duyệt từng phương án. Tổng dương còn cần chủ hợp đồng có quyền Farm đồng ý đúng bản. Thu hồi hoặc từ chối buộc lập và duyệt bản mới trước khi thực hiện. Chấp thuận ghi nhận quyền thực hiện, việc thu tiền do phụ trách hợp đồng xử lý riêng. KTV chỉ nộp báo cáo điện tử khi hai phép kiểm đạt. Phản ánh có lý do giữ sự cố mở, Admin giao làm lại, KTV nộp bản mới và Owner xác nhận lại trước khi Admin đóng. Việc đã mở và hợp đồng giấy tiếp tục dùng ảnh ký. [Chi tiết MF03-33](MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-33)

**MF03-35 · `IMPLEMENTED`.** KTV kê theo lượt và xác nhận mốc về HQ. Admin đối chiếu từng serial thực nhận với chứng từ kho, kể cả sau khi công việc đóng. Serial đang lắp tiếp tục ở Farm, hàng thiếu nằm ngoài tồn khả dụng, hàng lỗi thực nhận về `Damaged`. Chỉ spare chưa lắp đã kiểm tốt mới hoàn khả dụng. Gửi lặp đúng chứng từ giữ nguyên số movement. Admin xếp lượt tiếp trên cùng công việc sau khi kiểm mốc về, quyền trên thiết bị, lịch KTV và số dư vật tư đã kê. Hợp đồng giấy dùng điều kiện lượt cấp hiện hành của MF03. Hạn xử lý mất, cho mượn, đổi SKU và bồi thường chờ chủ nghiệp vụ. [Tiến độ, bảng kê và thực nhận](MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-35)

**MF03-34 · `IMPLEMENTED`.** Với spare cùng SKU đã xuất đúng việc, quyền thu mới của serial cũ kết thúc lúc tháo. Serial mới được cấu hình và kiểm thử theo công việc. Quyền vận hành chỉ mở khi MF02 đã kiểm đạt, chủ hợp đồng còn quyền Farm xác nhận đúng bản và Admin duyệt báo cáo cuối. Mẫu thu hợp lệ trước tháo giữ lịch sử serial cũ. Nếu khoảng sai số cắt ngang lúc tháo, Admin mới được chốt dựa trên bằng chứng MF02/KTV. Mẫu chỉ vào vận hành khi giờ thu đã xác minh trong khoảng sai số, từ lúc đo, trước tháo và còn quyền lịch sử. Khi loại, lưu lý do và giữ hồ sơ ngoài vận hành. Mỗi cụm bị ảnh hưởng phải nhận đủ hai ACK cho phiên bản và hash mới. SKU có phép kiểm cần kết quả MF02 đúng serial. Với SKU thiếu phép kiểm, KTV xác minh biên bản thực địa. Việc thu kho có mốc riêng. [Mốc hiệu lực và ví dụ biên](MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-34)

MF03-32 thay quy tắc Admin giao thẳng khi tạo, mở lại hoặc đổi phân công. Lời mời giữ lịch từ giờ rời đến giờ về trụ sở. Ngày hẹn tại Farm dùng để kiểm công tác trong ngày. Chỉ KTV được mời phản hồi. Từ chối giải phóng lịch và chặn mời lại cùng việc. Hết hạn giải phóng lịch và cho mời lại. KTV bắt đầu sau khi nhận hoặc từ công việc đã ở `ASSIGNED` theo luồng cũ. [Quy tắc MF03-32](MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-32)

MF03 sửa tại chỗ dùng phương án do KTV được giao đề xuất, Admin duyệt, thỏa thuận và biên bản có chữ ký, hai kết quả kiểm tra kết nối/vận hành, xác nhận của chủ hợp đồng và quyết định của Admin trên revision hiện tại. Khi duyệt, công việc `CLOSED` và sự cố `RESOLVED` được ghi cùng nhau. Worker bảo trì tạo công việc theo assignment giấy đủ điều kiện. Với lịch Zone điện tử đến mốc nhắc, worker ghi một lượt nhắc và gửi thông báo web cho Admin và chủ hợp đồng. Mỗi nguồn chỉ phát sinh một lần cho cùng kỳ và đối tượng. [Quy tắc và bằng chứng MF03-12](MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-12). Xem [MF01-UC-028](MF01_BUSINESS_WORKFLOWS.md#uc-028).

Trong MF03-17, KTV đang được giao việc gửi đề nghị vật tư khi công việc đang thực hiện hoặc làm lại. Mỗi dòng tham chiếu một loại thiết bị kho đang hoạt động và có lượng nguyên dương. Cùng công việc và khóa gửi chỉ có một phiếu. Khi đổi KTV, quyền chuyển cho người mới và lịch sử giữ người gửi ban đầu. Admin có quyền đọc. Đề nghị ghi nhận nhu cầu, việc giữ tồn bắt đầu ở bước duyệt lượng. [Quy trình MF03-17](MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-17)

MF03-18 dùng cùng số dư khả dụng và thứ tự khóa SKU với MF01. Admin duyệt toàn bộ lượng trên bản đề nghị hiện tại hoặc trả toàn bộ kèm lý do. Thiếu một dòng thì cả phiếu vẫn chờ và không phát sinh giữ lượng. Bản KTV sửa sau khi trả phải được duyệt lại. Quyết định và số lượng trên bản cũ vẫn tra cứu được. Khi duyệt thành công, danh mục thuê và kho cùng phản ánh lượng đã giữ cho dịch vụ. [Quy trình MF03-18](MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-18)

KTV hiện phụ trách chọn loại thiết bị kho đang hoạt động khi lập hoặc sửa phiếu. Cả loại chưa có hàng vẫn có thể được đề nghị. Bước duyệt lượng kiểm lại tồn khả dụng. Form chỉ mở khai serial sau khi lượng đã được duyệt hoặc khi danh sách serial bị trả. [Màn hình KTV MF03-21](MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-21)

Admin quyết định theo phiên bản đề nghị tại từng bước và phải nêu lý do khi trả. Khi có xung đột hoặc mất phản hồi, đọc lại phiếu trước khi thao tác tiếp. Mỗi serial đã xuất liên kết tới bút toán của lần xuất đó. [Màn hình Admin MF03-22](MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-22)

Ở MF03-19, KTV đang phụ trách khai đủ serial khả dụng theo từng SKU đã duyệt. Một thiết bị chỉ được giữ cho một hồ sơ lắp đặt hoặc dịch vụ tại một thời điểm. Khi Admin trả danh sách kèm lý do, hệ thống nhả các serial và giữ lượng để KTV khai lại. Khi Admin duyệt xuất, một serial mất khả dụng sẽ chặn toàn phiếu. Khi tất cả hợp lệ, hệ thống kết thúc giữ lượng, chuyển thiết bị sang `Issued` và ghi một bút toán xuất trên mỗi serial trong cùng giao dịch. [Quy trình MF03-19](MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-19)

Admin hoặc KTV hiện phụ trách có thể hủy phiếu chưa xuất kèm lý do. Hủy phiếu và đóng việc trả toàn bộ lượng cùng serial chưa xuất về kho khả dụng. Khi đổi KTV, hệ thống trả danh sách đang chờ duyệt xuất, giải phóng serial và giữ lượng cho người mới. Hàng đã xuất cần đối soát theo chứng từ và hiện trạng khi đổi người hoặc đóng việc. [Quy trình MF03-20](MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-20)

Gợi ý chuyến quay lại thuộc nhiệm vụ lắp đặt. Admin hoặc KTV phụ trách đọc giờ đã duyệt của báo cáo chưa hoàn thành trên chuyến hiện hành sau khi về HQ. Khi Admin chốt, Backend kiểm lại revision, giờ đã duyệt, lịch KTV và tồn kho của các SKU còn thiếu trong giao dịch. Nếu tồn hoặc lịch đã đổi, `409` giữ nguyên chuyến và thông báo. Admin xử lý thiếu hàng hoặc trả báo cáo để KTV thống nhất lại giờ. [Gợi ý chỉ đọc](MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-25) · [Chốt và gửi lặp](MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-27)

Quy tắc tạm hoãn thay điện tử đã được thay bằng MF03-34. Quy trình giấy tiếp tục dùng assignment legacy. MF03-35 phụ trách xác nhận thực thu và ngoại lệ kho.

### Nhập kho thủ công theo số lượng — Inventory Phase 1–2

Bổ sung Master Phase 1 ngày 14/12/2026. Quy tắc Quantity dưới đây áp dụng cho tự sinh. Cho phép thêm danh sách mã nội bộ đã gắn sẵn một SKU mỗi phiếu, không tráo với mã nhà sản xuất. Lô là cặp SKU và mã lô chuẩn hóa, không phải số phiếu. Phiếu có requestId được chống lặp theo người nhập, cùng nội dung trả ID cũ, đổi nội dung báo xung đột. Phiếu cũ, Excel và giao nhận vật lý giữ nguyên. Vai trò khi tạo SKU chịu cùng ràng buộc catalog, không tự cấp quyền thu thập.

Admin gửi một SKU với `Quantity` nguyên 1–500 và mã lô bắt buộc. SKU mới vẫn cần tên/ảnh và metadata hợp lệ; SKU đã có giữ nguyên firmware binding, driver, phép đo và board. Bỏ serial nhập tay trong request auto. Backend chuẩn hóa mã lô bằng `UPPER(BTRIM(...))`, cấp `{SKU}-{BatchCode}-{Sequence:D4}` trong transaction cùng SKU/phiếu/thiết bị/biến động nhập. Mỗi thiết bị mới ở Available, có cùng metadata nhập và giá đơn vị. Counter theo ProductId + batch canonical không tái sử dụng serial đã cấp kể cả thiết bị Retired; D4 là padding tối thiểu, không giới hạn 9999. Tổng serial tối đa120 ký tự, không cắt ngắn mã để né giới hạn.

Counter và unique DeviceCode bảo vệ nhập đồng thời. Tiền tố mơ hồ giữa hai cặp SKU/lô bị từ chối409, không tự gán quyền sở hữu hoặc sửa dữ liệu lịch sử. Lỗi validation/DB rollback toàn phiếu và counter. Serial/mã lô cũ giữ nguyên, thiết bị chưa có lô không được gán lô giả. Hold/khả dụng vẫn theo RentalStock hiện hữu; không thay trạng thái thuê, xuất hoặc gán tại vườn.

Nếu thiếu cả quantity và serials, API vẫn nhận đúng một mã tay như trước. Danh sách và mã tay có thể thiếu lô. Các nhánh này và Excel v1 cùng cập nhật mốc cấp mã cao nhất để tránh cấp trùng. Cả hai form dùng chung logic tính tiền chính xác, phân biệt giá trống với 0, giữ nội dung khi validation bị từ chối và đọc phiếu thật sau khi lưu. Nếu mất phản hồi POST, gửi lại đúng requestId và nội dung. Nếu đã mất khóa, kiểm tra lịch sử trước khi tạo phiếu mới. Nếu có ID, chỉ GET lại khi tải phiếu lỗi.

### Nhập kho bằng workbook

Mẫu có ba sheet nhập liệu `Danh_Muc`, `San_Pham` và `Nhap_Kho`. Sheet ẩn `_Kho` hỗ trợ chọn danh mục và SKU đang hoạt động tại thời điểm tải mẫu cùng mã mới trong file. Tên sản phẩm ở cột H để đối chiếu. Backend kiểm tra SKU theo kho hiện tại. Các dòng cùng ngày tạo một phiếu. Serial nhập hợp lệ vào `Available`. Giá nhập ghi trên từng serial và độc lập với giá thuê công khai. Phép đo của SKU cảm biến lấy từ DriverCode trong catalog, DriverCode là bắt buộc với cảm biến. Backend mặc định BoardProfile ESP8266 cho Sensor Gateway. Dòng tham chiếu SKU tồn tại không đổi driver, BoardProfile, phép đo hay các thuộc tính đã xác nhận của SKU.

Xem trước không ghi dữ liệu. Lỗi phải ghi tên sheet, dòng và cột. Cảnh báo khi trùng SKU, lô, ngày, đơn giá và số lượng trong file hoặc với phiếu đã lưu, kể cả khi đổi định dạng. Admin chỉ xác nhận nếu muốn nhập đủ cả các dòng trùng. Khi xác nhận, Backend đọc lại workbook, khóa các SKU liên quan, kiểm tra trùng và lưu toàn bộ danh mục, SKU, phiếu, serial cùng biến động kho trong một giao dịch. Gửi lại cùng yêu cầu đã xác nhận trả phiếu cũ. Muốn nhập lại tệp giống hệt cần xem trước và xác nhận đợt mới.

Hợp đồng giấy vẫn theo nhánh lắp đặt legacy với `OWNER_CONFIRMED` trước khi Admin duyệt. Với hồ sơ điện tử MF01 đã thanh toán cọc, Admin duyệt báo cáo hoàn chỉnh trước khi chủ hợp đồng nghiệm thu. MF03 dùng xác nhận vận hành của chủ hợp đồng trước khi Admin đóng công việc dịch vụ.

ServicePlan lifecycle: PROPOSED -> APPROVED -> EXECUTED -> APPLIED, or PROPOSED ->
REJECTED. Admin reviews before work; final report approval commits the equipment
exchange. Pending targets are reserved but not installed. Warranty lines cost zero;
other parts use published snapshotted unit prices. Labour is free. No warehouse or
accounting. Audit actions add PLAN_PROPOSED/APPROVED/REJECTED/EXECUTED. Final changes
and job closure rollback together on conflict; repeat approval cannot exchange twice.
Failed equipment becomes inactive/FAULTY_AWAITING_COLLECTION; contractual assignment
release is not proof of physical collection. Do not delete assets/history.

An unidentified incident belongs to a currently authorized owner's farm; technician
or Admin identifies the device, not the customer. No-data symptoms are not automatic
hardware diagnoses. Dashboard buckets use real creation/open timestamps and current
statuses; they are not historical transition counts. All new technical reads enforce
current assignment/role, and the new operations dashboard remains administrator-only.

### Operational dashboard aggregation

Dashboard jobs remain open until installation APPROVED or service CLOSED. Service counts distinguish MAINTENANCE and REPAIR. A rental is currently active only when its stored status is ACTIVE and its start/end interval contains the current time; expiration counts include stored EXPIRED contracts and ACTIVE contracts whose end has passed. Ended/draft contracts are not active or expiring. The advance-warning window comes from the rental expiration configuration. Owner operational counts and recent cultivation require both current farm access and the corresponding owner identity; Admin can aggregate across farms. Recent cultivation lists at most five actual activities by recorded agricultural date, without estimating missing outcomes.

Flight tests have an additional terminal status CANCELLED. Only an administrator
may cancel a QUEUED, CLAIMED or EXPIRED test after explicitly confirming that the
aircraft is grounded and the test was never started by firmware. Recorded takeoff,
positive altitude/hold evidence, or RECOVERY_REQUIRED prevents this cancellation.
It preserves device evidence, records actor/reason in error_code and time in
reported_at, and releases reservations under the existing shared transaction lock.
Cancelled tests cannot be claimed or replaced by device results. Cancellation is
not a flight-control/landing command; running firmware must not be executing the test.

Reservation-conflict messages identify blocking missions only within the current
human user's farm access. Device callers may see only blockers assigned to their
gateway. Flight-test IDs/status are shown only to administrators or the assigned
device. Hidden blockers still prevent scheduling/starting and produce a generic
notice. Overlap rules and reservation locking are unchanged.

## Gateway connectivity

Gateway catalog/detail and report status is ONLINE only for an active gateway
with server-recorded contact in the last 90 seconds (inclusive). Never-seen,
inactive, expired or future-dated contacts are OFFLINE. This describes backend
connectivity, not whether the gateway has electrical power or whether a UAV is airborne.
Heartbeat, successful sync and telemetry update contact. Human gateway edits cannot
set contact time. Stored administrative status remains separate from computed
connectivity, including existing error monitoring. Heartbeat requires device credentials
and matching route identity; it only writes last_seen_at and does not acquire or
release flight reservations. Firmware attempts heartbeat every 30 seconds when
Internet connectivity and flight safety are assessed separately.

## 1. Project Scope

The system is a UAV-assisted IoT platform for farm monitoring and sensor data collection.

The backend supports:

- farms and zones
- sensor nodes and sensor channels
- UAVs
- mobile gateways
- mission planning and scheduling
- waypoint/flight-point planning
- mission monitoring
- sensor collection results
- sensor measurement storage
- offline synchronization
- threshold-based alerts
- web/email notifications
- reports

The initial project scope does NOT include direct UAV flight control from the backend.

---

## 2. Roles

Human account roles are FarmAdministrator, FarmOwner, FarmEngineer and Technician.

- FarmAdministrator: system/user administration; farm, zone and device management; farm data access; threshold configuration; mission monitoring; alerts and reports.
- FarmOwner: assigned farm/sensor data, alerts and reports; mission create/update/schedule/start/complete/fail/cancel actions. Cannot administer farms, devices, users or thresholds.
- FarmEngineer: assigned consultation, survey, proposal and crop-support work; supporting contextual reads are pending the workflow modules. No general farm access, threshold or mission control.

DevelopmentAdminSeeder bootstraps only FarmAdministrator through the existing environment-variable configuration. It does not create Owner/Engineer accounts or hard-code passwords.
---

## 3. Farm and Zone Rules

1. A farm can contain many zones.
2. A zone belongs to one farm.
3. A sensor node belongs to one zone.
4. A sensor selected for a mission must belong to the mission's selected farm.
5. A farm or zone with operational history should not be hard deleted by default.

---

## 4. Sensor Node Rules

1. One physical sensor node can expose many sensor channels.
2. A channel represents one measurable value.
3. Sensor types may include:
   - soil moisture
   - air temperature
   - air humidity
   - light intensity
   - pH
   - water level
4. Every node must have a unique device code.
5. Only registered/active devices are accepted for normal collection.
6. Sensor location can use:
   - GPS latitude/longitude, or
   - local demo/reference coordinates
7. Sensor data may be temporarily stored on the node until a gateway approaches.

---

## 5. Sensor Reading Rules

Every accepted reading must identify:

- sensor channel
- value
- measurement time
- collection/source identity
- source record key for duplicate prevention

Optional context:

- mission
- gateway
- collection time
- quality/validation status

Validation should detect:

- unknown sensor
- unknown channel
- inactive sensor
- malformed value
- missing required field
- invalid timestamp
- duplicate record
- value outside technical validation range when such a range exists

A duplicate reading must not be inserted again.

---

## 6. Gateway Rules

Gateway roles are assigned independently of hardware. The MF02 target uses Raspberry Pi Zero 2 W on the UAV and ESP8266 as Sensor Gateway.

Responsibilities:

1. discover registered sensors
2. authenticate/identify sensors
3. collect sensor data
4. record collection time
5. optionally record location
6. save collected data locally if server/Internet is unavailable
7. synchronize later
8. retry failed synchronization
9. avoid data loss

The gateway communicates with the backend API.

It must not connect directly to PostgreSQL.

---

## 7. Offline Synchronization Rules

### 7.1 Idempotency

The same sync batch may be sent more than once.

The backend MUST return a safe result without duplicating persisted data.

A batch is identified by:

```text
gateway_id + batch_key
```

A sensor record is identified by a unique source key or equivalent deterministic key.

### 7.2 Partial success

A sync batch may contain:

```text
valid records
duplicate records
invalid records
```

One invalid record should not necessarily reject the whole batch.

The response should report:

```text
accepted count
duplicate count
rejected count
error reason per rejected item
```

### 7.3 Retry

If the gateway times out without receiving confirmation, it may resend the same batch.

That retry must be safe.

---

## 8. UAV Rules

The UAV is treated as an operational asset.

Backend may track:

- status
- model
- battery
- latest seen time
- assigned gateway
- telemetry
- mission assignment

Actual autopilot behavior such as stabilization, waypoint navigation, RTL, and low-level flight control belongs to the UAV/autopilot system, not backend business logic.

---

## 9. Mission Definition

A mission is one planned data-collection operation.

A mission can contain:

- one farm
- zero or one assigned UAV during planning
- zero or one assigned gateway during planning
- multiple target sensor nodes
- multiple waypoints
- scheduled start time
- operational notes
- mission result
- collection attempts
- telemetry when available

---

## 10. Mission Status

Baseline mission states:

```text
PENDING
SCHEDULED
RUNNING
COMPLETED
FAILED
CANCELLED
```

Meaning:

### PENDING

Mission exists but is not yet ready/scheduled.

### SCHEDULED

Mission has a future/defined schedule and required planning data.

### RUNNING

Mission is currently being executed or tracked.

### COMPLETED

Mission execution ended successfully according to completion criteria.

### FAILED

Mission cannot complete due to operational/device/collection error.

### CANCELLED

Mission was intentionally stopped before normal completion.

---

## 11. Mission Status Transitions

Allowed baseline transitions:

```text
PENDING   → SCHEDULED
PENDING   → CANCELLED

SCHEDULED → PENDING
SCHEDULED → RUNNING
SCHEDULED → CANCELLED

RUNNING   → COMPLETED
RUNNING   → FAILED
RUNNING   → CANCELLED
```

Terminal states:

```text
COMPLETED
FAILED
CANCELLED
```

Do not allow transitions out of a terminal state unless a future explicit reopen/retry feature is designed.

---

## 12. Mission Creation Rules

To create a mission:

1. farm must exist and be active
2. creator must have ManageMissions permission (FarmOwner); Mission ownership and rental entitlement are checked separately
3. selected sensors must exist
4. selected sensors must belong to the selected farm
5. duplicate target sensor IDs are not allowed
6. waypoint sequence numbers must be unique
7. assigned UAV/gateway must exist if supplied
8. mission begins as `PENDING` unless creation request explicitly satisfies scheduling rules

---

## 13. Mission Scheduling Rules

To change mission to `SCHEDULED`:

- mission must not be terminal
- scheduled start must be provided
- mission must contain at least one target sensor
- route/waypoint requirements must be satisfied for the active prototype approach
- assigned operational equipment must be valid if required by deployment

If two missions cannot share the same UAV at overlapping times, scheduling must detect conflicts.

Initial implementation may use a simple overlap check.

---

## 14. Mission Start Rules

A mission can become `RUNNING` only from an allowed state.

Before starting, validate:

- mission exists
- mission is not cancelled/completed/failed
- selected targets still exist
- assigned gateway/UAV are available when required
- required planning data exists

Starting a mission records:

```text
started_at
status = RUNNING
mission log entry
```

The backend status change means tracking has started.
It does not mean the backend directly sends motor/flight commands.

---

## 15. Mission Completion Rules

A mission may become `COMPLETED` when execution has ended and results are recorded.

Completion should capture:

```text
completed_at
target success/failure summary
operator notes when provided
```

A mission may still have failed individual collection targets while being considered operationally completed if project policy allows "completed with partial collection".

If this distinction is later required, add an explicit result summary rather than adding a new mission status without design review.

---

## 16. Mission Failure Rules

A mission may fail due to:

- gateway communication failure
- UAV operational issue
- critical battery issue
- unrecoverable sensor collection failure
- operator-declared operational failure

Failure should preserve:

```text
failure_reason
completed_at or failure timestamp
mission log
collection results already received
```

Do not delete partial mission data after failure.

---

## 17. Mission Cancellation Rules

Cancellation is allowed before terminal completion.

Cancellation should:

```text
set status = CANCELLED
record time
record the authorized human user
record optional reason
append mission log
```

Already collected data remains stored.

---

## 18. Mission Targets

Each selected sensor becomes a mission target.

Target status baseline:

```text
PENDING
COLLECTED
FAILED
SKIPPED
```

Rules:

- target must belong to same farm as mission
- one sensor appears once per mission
- collection may be attempted multiple times
- every attempt is recorded separately

---

## 19. Collection Attempts

One target may have multiple attempts.

Every attempt records:

- attempt number
- start
- finish
- success/failure
- number of records
- error code/message

Example:

```text
Target 10
  Attempt 1 → TIMEOUT
  Attempt 2 → SUCCESS
```

Do not overwrite Attempt 1 when Attempt 2 succeeds.

---

## 20. Waypoint Rules

A mission may contain multiple waypoints.

Each waypoint:

- belongs to one mission
- has a unique sequence number inside that mission
- may contain GPS coordinates
- may contain local/reference coordinates for prototype/demo
- may contain altitude
- may contain action/hold metadata

Backend stores waypoints for planning/monitoring.

The autopilot/UAV-side system decides how to physically execute them.

---

## 21. Telemetry Rules

Telemetry is optional and stored when available.

Possible fields:

- UAV position
- altitude
- battery
- current waypoint
- flight status
- recorded time

Telemetry is time-series history.

Do not overwrite previous telemetry points with only the latest value.

The API may expose a separate "latest telemetry" query.

---

## 22. Alert Rules

The system detects abnormal conditions from configured rules.

Alert types include:

```text
SENSOR_THRESHOLD
SENSOR_DATA_TIMEOUT
SENSOR_LOW_BATTERY
GATEWAY_ERROR
GATEWAY_OFFLINE
UAV_LOW_BATTERY
MISSION_ERROR
```

An alert must reference the relevant entity where possible.

Examples:

```text
sensor threshold alert → sensor_channel_id
gateway error          → gateway_id
mission error          → mission_id
UAV low battery        → uav_id
```

A `GATEWAY_ERROR` without `gateway_id` is invalid.

---

## 23. Sensor Threshold Rules

A threshold may define:

```text
min_value
max_value
data_timeout_minutes
low_battery_percent
```

Threshold alert logic:

```text
value < min_value  → alert
value > max_value  → alert
```

If one side is null, only evaluate the configured side.

Do not create a new identical open alert every time the same reading condition is observed.

Prefer either:

- update existing open alert metadata, or
- suppress duplicates until condition clears/closes

The exact suppression strategy must remain consistent.

---

## 24. Data Timeout Rule

A sensor data-timeout alert is created when:

```text
current time - last valid reading time > configured timeout
```

Timeout evaluation should use UTC.

Inactive sensors should not automatically generate monitoring alerts unless explicitly required.

---

## 25. Alert Lifecycle

Status:

```text
OPEN
ACKNOWLEDGED
CLOSED
```

### OPEN

System detected condition.

### ACKNOWLEDGED

A user has seen/accepted responsibility for handling it.

### CLOSED

Condition was resolved or administrator closed the case.

Every handling action should append an `alert_histories` record.

Do not erase previous notes.

---

## 26. Notification Rules

Notification channels:

```text
WEB
EMAIL
```

Typical flow:

```text
Alert created
   ↓
Create web notification
   ↓
If email configured/required
   ↓
Send email
   ↓
Record delivery result
```

A failed email send must not roll back the underlying alert.

---

## 27. Authentication Rules

Human users authenticate with email/password.

Passwords:

- never plaintext
- always hashed

Yêu cầu quên mật khẩu hợp lệ về định dạng trả phản hồi chung và được xử lý qua hàng đợi. Tài khoản đang hoạt động có thể nhận mã ngẫu nhiên gồm 6 chữ số, kể cả số 0 đầu. Backend chỉ lưu HMAC gắn với tài khoản. Mã có hạn 15 phút, dùng một lần và mất hiệu lực sau 5 lần nhập sai. Mỗi tài khoản có tối đa 3 lượt cấp trong một giờ, cách nhau ít nhất 60 giây. Sau 10 lần xác minh mã sai trong một giờ tính từ lần sai đầu của cửa sổ, việc cấp và xác minh mã số tạm dừng đến hết cửa sổ. Bộ đếm theo tài khoản giữ nguyên khi gửi lại, còn đăng nhập bằng mật khẩu vẫn khả dụng. API áp dụng thêm giới hạn trượt 30 yêu cầu cấp và 100 yêu cầu xác minh theo IP trong 5 phút. Vượt giới hạn IP nhận 429. Phản hồi tiếp nhận không xác nhận thư đã gửi.

Khi Admin cấp tài khoản Kỹ sư nông nghiệp (AE), Kỹ thuật viên (KTV) hoặc Chủ nông trại, Backend sinh ngẫu nhiên mật khẩu ban đầu, lưu hash và ghi một thông báo email cùng giao dịch tạo tài khoản. Quy tắc này cũng áp dụng cho FarmOwner mới khi Admin xác nhận hồ sơ đã thanh toán. FarmOwner hiện có tiếp tục dùng mật khẩu hiện hành và vẫn nhận thông báo bổ sung thông tin bên thuê theo hồ sơ.

Email chào mừng gửi link thiết lập một lần có hạn 24 giờ từ lúc cấp. Link dùng HTTPS từ `PUBLIC_BASE_URL` của stack và mở màn thiết lập mật khẩu. Email dùng họ tên, địa chỉ và vai trò thực của người nhận. Email khôi phục và gửi lại dùng chung mẫu, có họ tên thực, mã và thời hạn 15 phút. Cả hai có HTML UTF-8, văn bản thuần và năm theo thời điểm tạo thư. Lịch sử lưu trạng thái, thời điểm gửi và lỗi đã rút gọn. Mật khẩu, mã hoặc token thô không nằm trong lịch sử.

Token thiết lập và mã dài đã phát hành vẫn dùng được theo hạn gốc. Trên màn khôi phục, người dùng có thể dán nguyên mã dài cũ. Mã 6 chữ số mới luôn được xác minh cùng email của tài khoản.

Tài khoản và trạng thái thanh toán được lưu trước khi gửi email. Worker email thiết lập có thể thử lại khi SMTP xác nhận từ chối thư, với khoảng chờ 1, 2 và 4 phút, nếu link còn dùng được. Kết quả không xác định chuyển sang lỗi để tránh gửi trùng. Thư mã khôi phục được thử gửi một lần cho lượt cấp. Khi thư không đến hoặc link hết hạn, người dùng dùng **Quên mật khẩu** để yêu cầu mã mới sau thời gian chờ. Mã mới thay link hoặc mã trước đó.

Changing one's password requires a valid human JWT and the current password. Reset and change require a new password of 6–1024 characters and invalidate all old access/refresh sessions and outstanding reset tokens. Concurrent resets cannot both succeed. Account password versions also reject tokens issued concurrently using stale credentials.

Admin user creation cannot assign `FarmAdministrator`, alone or combined with other roles. This restriction is enforced in backend validation; the separate role-update operation and seeded administrator accounts retain their existing rules.

JWT access token:

- short-lived
- sent as Bearer token

Refresh token:

- persisted securely
- expires
- can be revoked
- rotated on refresh
- old token invalid after successful rotation

A revoked refresh token must not issue a new access token.

---

## 28. Authorization Rules

| Policy | FarmAdministrator | FarmOwner | FarmEngineer | Technician |
|---|---|---|---|---|
| ManageUsers | Yes | No | No | No |
| ManageFarms | Yes | No | No | No |
| ReadFarmData | Yes | Yes | No | No |
| CreateDevices | Yes | No | No | No |
| ManageDevices | Yes | No | No | No |
| ConfigureThresholds | Yes | No | No | No |
| ManageMissions | No | Yes | No | No |

Human users authenticate with JWT Bearer. Gateway/device endpoints use independent Device Authentication with both `X-Api-Key` and `X-Gateway-Code`; human JWTs never substitute for device credentials. Device credentials do not grant access to human endpoints.

Administrator and assigned FarmOwner may read general farm data. Administrator manages farms, devices, thresholds and alert resolution; FarmOwner operates routine missions. All four supported roles may access their own notifications. Engineer/Technician contextual workflow modules are pending implementation.

FarmAdministrator has global farm access without membership. FarmOwner requires a current `user_farms` assignment to access a farm. Engineer and Technician require contextual workflow authorization; farm membership alone grants neither role general farm access. Roles still come exclusively from `user_roles`/`roles`.

UavDeviceOperator is retired from supported authentication and assignment. Historical mission fields such as `operatorNotes` remain operational notes, not authorization roles.

Backend policy enforcement is mandatory; do not rely on frontend visibility.

---

## 29. Audit and History Rules

Preserve important operational history:

- mission status changes
- mission logs
- collection attempts
- alert handling
- sync batches
- sensor readings
- telemetry

Avoid hard delete for these records.

---

## 30. Time Rules

All backend timestamps are UTC.

Use `DateTimeOffset` or equivalent UTC-safe representation.

Frontend may convert to local time for display.

---

## 31. Report Rules

Reports may summarize:

- sensor data
- device status
- alerts
- missions
- collection success/failure

Reports must be generated from persisted backend data and should honor role authorization.

---

## 32. Performance Rules

Normal web operations should target approximately three seconds or less under normal operating conditions.

Newly synchronized sensor data should appear on the dashboard within approximately ten seconds under normal connectivity.

Do not run unbounded queries for:

- sensor readings
- telemetry
- alerts
- mission logs

Always support date filters and/or pagination.

---

## 33. Data Safety Rules

The backend must:

- validate device payloads
- prevent duplicate readings
- preserve offline-synced data
- use database constraints where possible
- use transactions for multi-table operations that must be atomic

Examples requiring transactions:

```text
refresh-token rotation
mission creation with targets and waypoints
sync-batch persistence
alert creation plus initial history/notification records
```

---

## 34. Scope Guardrails

Do not add these to backend unless explicitly requested later:

- direct motor control
- flight stabilization logic
- autonomous collision avoidance
- crop image AI
- computer vision pipeline
- low-level MAVLink flight-control logic

Backend can store information from those systems, but should not own their low-level control logic.


## Farm-level access control

ROLE AUTHORIZATION answers "What is the user allowed to do?" FARM AUTHORIZATION answers "Which farm is the user allowed to do it on?" Both checks apply to human farm-scoped endpoints; the six-role-policy matrix above remains unchanged.

- FarmAdministrator has global access, with no `user_farms` row required.
- FarmOwner accesses assigned farms only. Engineer and Technician cannot use general farm endpoints. No assignments means empty scoped lists and aggregates; explicit existing resources outside access return 403.
- Only FarmAdministrator manages assignments through GET/POST `/api/farms/{farmId}/members` and DELETE `/api/farms/{farmId}/members/{userId}`.
- Assignment requires an existing active FarmOwner user. Administrators (including mixed admin/owner roles) cannot be assigned. Assigning/removing membership never changes global roles.
- Only administrators create farms; owner membership is assigned explicitly afterward. Existing farms/users receive no automatic assignments during migration.
- Current database roles and memberships are checked per operation. Removing a membership immediately denies subsequent requests using the same JWT. Stale memberships cannot grant access without a permitted current role.
- Farms, zones, nodes/channels, readings/history/latest/comparison, thresholds, missions and their child data/telemetry, alerts and farm-derived dashboard/report aggregates are scoped. Lists are filtered in SQL before paging/counting/aggregation. Every explicit farm/resource filter is authorized.
- Alerts resolve their farm through SensorChannel -> SensorNode -> Zone -> Farm, otherwise SensorNode -> Zone -> Farm, otherwise Mission -> Farm. Alerts without such an association are administrator-only. Gateway/UAV identity alone does not establish a farm.
- New alert notifications target administrators and eligible members of the resolved farm. Notification APIs retain user-specific ownership checks, including historical notifications after membership removal; they never expose another user's notification.
- Historical mission target IDs, outcome/status and sequence remain part of mission history. If a target sensor has since moved outside the viewer's accessible farms, its current `sensorName` is null rather than exposing live metadata from another farm.

UAV/Gateway catalog access and mission eligibility now use explicit RentalDeviceAssignment records linked to farms and rental periods; the physical equipment entities remain separate from farm ownership.

Direct UAV/Gateway catalog APIs scope FarmOwner reads to unreturned rental assignments with current linked owner/farm access; Admin retains global catalog access. Farm-scoped device reports/dashboard gateway counts use unreturned rental assignments in accessible farms (or the requested authorized farm), requiring the linked Owner for non-admin reads. Historical missions do not grant current equipment access; new assignments appear before any mission. An administrator's unfiltered aggregate remains global. Sensor-type definitions are a global catalog.

Gateway/device authentication remains X-Api-Key + X-Gateway-Code. `user_farms` is only for human users and is never applied to device identity or required for telemetry/sync ingestion. Human telemetry reads require mission-farm access.

Response conventions: 401 without valid authentication; 403 for denied role/farm access; 404 for nonexistent resources; 409 for duplicate membership; 400 for invalid request data; 422 for ineligible membership targets.

## Device mission lifecycle and explicit target assignment

- Human/web users create and schedule missions under existing role/farm rules.
  TargetAssignments explicitly links SensorNodeId to WaypointSequenceNo with a
  unique positive target SequenceNo. The referenced waypoint must be submitted
  in the same plan. Legacy SensorNodeIds supports drafts; when both forms are
  supplied their sets must agree. Scheduling and starting require complete
  target-to-waypoint mappings and active sensors in the mission farm.
- The assigned gateway pulls only its SCHEDULED missions, ordered by scheduled
  start then ID. Pull is a read and is allowed before scheduled time; it returns
  only one mission. An empty queue is successful with null data.
- Download validation/local persistence/verification is gateway responsibility.
  A downloaded ACK appends one DOWNLOADED device log and keeps SCHEDULED. READY
  and DOWNLOADED are not new backend mission statuses.
- After local START, the gateway must receive backend /start success while still
  online, before disconnecting to execute offline. Shared MissionLifecycle uses
  existing MissionRules, active resource checks, schedule validity, explicit
  mapping and reservation overlap checks. Start sets RUNNING and StartedAt.
- After safely landing and reconnecting, the gateway submits readings and
  collection outcomes through the existing sync endpoint with MissionId.
  Completion requires at least one target and none PENDING; FAILED/SKIPPED target
  outcomes continue to permit operational completion under existing rules.
- Device fail requires FailureReason, sets CompletedAt and preserves existing
  MISSION_ERROR alert generation. Device cancel uses existing cancellation
  transitions and represents the gateway's completed physical abort handling.
  The backend does not issue flight or motor commands.
- Device identity uses existing X-Gateway-Code + X-Api-Key. Route gateway and
  mission assignment are both enforced. Device services never require human
  farm membership or JWT. Logs use GatewayId with null UserId; human transition
  logs retain UserId with null GatewayId.
- Writes lock the mission in a transaction before ownership/state decisions,
  then acquire equipment locks in existing order. Concurrent retries serialize.
  Repeated downloaded in SCHEDULED adds no log; repeated start in RUNNING or
  complete in COMPLETED does not change timestamps or logs. Failed retry must
  have the same trimmed reason. Repeated cancel preserves the original outcome.
  Other invalid/terminal transitions remain conflicts, including a web cancel
  that wins the lock before device start.
- Local and GPS coordinates remain supported; backend altitude validation uses
  the numeric storage range. The device performs final
  configurable flight-safety validation and local execution.

New databases require explicit administrator bootstrap via configured Development seed credentials. Administrators from older deployments should rotate the historical sample password or deactivate that account.

## Gateway credential rules

- ManageDevices is restricted to FarmAdministrator. FarmOwner reads of UAV and Gateway catalogs use separate read authorization and are scoped to eligible rental assignments.
- Create and rotate require an active gateway. There is at most one active credential per gateway; duplicate creation is a conflict.
- Rotation atomically revokes the old key. Revocation is soft/idempotent and remains available on an inactive gateway.
- API keys have at least 256 bits of entropy; only SHA-256 hashes and an 8-character identification prefix persist. Raw keys are returned once at issuance, never retrievable later.
- Device authentication requires both an active gateway and active/unrevoked database credential. Invalid requests do not update LastUsedAt. No configuration-key fallback is permitted.
- The UI only presents credential management to DEVICES_MANAGE users for gateways. One-time keys live only in the open dialog, are discarded on close/account change, and are never saved in browser storage or URLs.
# Admin flight-test rules

An admin may request an independent gateway/UAV flight test, executed by firmware:
reach1m, hold continuously3seconds, land with telemetry confirmation. The backend
queues and records it; the gateway and flight controller are responsible for physical execution.
Only the current active FarmAdministrator role creates/reads these requests.
Device authentication separately restricts claim/result to the assigned gateway.

Statuses: QUEUED, CLAIMED, COMPLETED, FAILED, RECOVERY_REQUIRED, EXPIRED.
QUEUED expires after120seconds. CLAIMED and RECOVERY_REQUIRED reserve both gateway
and UAV indefinitely; no automatic retry may cause another takeoff. Equipment edits
and mission schedule/start conflict with active reservations. An exact request-key
retry returns the existing test; conflicting result retries are rejected.
COMPLETED requires connection, takeoff, altitude, duration and landing evidence.
A failure before takeoff does not fabricate landing evidence; it may close an
interrupted queued/expired claim as FAILED with takeoff_attempted=false and zero
flight measurements. A failure after takeoff without confirmed landing must remain
RECOVERY_REQUIRED. Existing mission statuses and sensor records are unchanged.

## Geographic boundary rules

Farm/Zone boundaries are optional simple polygons with one exterior ring. Validate longitude/latitude ranges, distinct vertices, positive area and non-intersection. Close the ring before persistence. Boundary coordinates are longitude-first; center fields are calculated as the mean of distinct vertices, matching Turf.centroid. Zone polygons must be covered by the parent polygon when present; shared edges are allowed. A Farm update cannot exclude an existing child boundary. Legacy center-only records remain valid. This feature does not enforce sensor or mission geofences.
User creation (`POST /api/users`) requires one or more distinct supported non-administrator roles in `roles`.
Missing/null, empty, duplicate or unsupported roles are rejected with HTTP 400.
The existing prohibition on creating FarmAdministrator accounts remains.


### Audit remediation recovery rules
- Unknown-time/all-null sensor records are durably archived, never assigned fabricated
  measurement times or included in normal analytics/threshold evaluation.
- Partial sync retries reconsider rejected indexes; accepted outcomes are stable.
- A recovered flight test requires gateway-confirmed landing and unchanged original
  failure evidence before releasing its reservation as FAILED.

### Tiếp nhận tư vấn, phân công và duyệt phương án MF01

- Khách gửi yêu cầu; Admin phân công AE. AE tiếp nhận hoặc từ chối trong 5 giờ. Hệ thống kiểm tối đa 10 hồ sơ theo quy tắc tính tải khi giao. Hồ sơ mới chưa cấp quyền tài khoản, Farm hoặc thiết bị. Xem [UC-001](MF01_BUSINESS_WORKFLOWS.md#uc-001) và [UC-002](MF01_BUSINESS_WORKFLOWS.md#uc-002).
- AE lập khảo sát/phương án theo quyền được giao; bản đã gửi giữ theo phiên bản và yêu cầu sửa phải áp dụng đúng bản. Admin duyệt phương án và giữ kho theo SKU. Xem [UC-004](MF01_BUSINESS_WORKFLOWS.md#uc-004) và [UC-005](MF01_BUSINESS_WORKFLOWS.md#uc-005).
- Chỉ xác nhận đặt cọc theo kết quả PayOS đã xác thực hoặc đối soát đúng mã giao dịch, link, số tiền và phương án. Sau xác nhận cọc, Admin xác minh hồ sơ, cấp hoặc liên kết đúng tài khoản và Farm. Xem [UC-007](MF01_BUSINESS_WORKFLOWS.md#uc-007) và [UC-009](MF01_BUSINESS_WORKFLOWS.md#uc-009).

**Sai lệch source cần rà soát.** ProposalsController còn confirm-deposit cho phương án không có báo cáo nguồn; ProposalRepository từ chối thao tác nếu phương án được sinh từ báo cáo đã duyệt. Đặt cọc MF01 hiện hành đi qua PayOS. Cần quyết định cách xử lý các hồ sơ còn dùng nhánh nhập xác nhận ngoài PayOS.

### Administrator device allocation and technician report entry
PUT `/api/installation-jobs/{id}/devices` requires current Admin and `{ expectedRevision, note, devices: [{ proposalLineId, sensorNodeId?, uavId?, gatewayId? }] }`. Exactly one typed active registered device per entry, no duplicate physical devices, exact proposal quantities, sensor farm scope. Only ASSIGNED/IN_PROGRESS/REWORK accept changes. Prior active allocation records receive released_at, new rows retain device code/name snapshots and allocating actor/time; job revision/history advance atomically. Filtered unique indexes prevent overlapping active allocations across jobs, including concurrent requests; conflicts return 409 and roll back replacement.
GET the same route uses current job read scope and exposes only current allocated device names/codes/typed IDs. Technician report submission must exactly match this allocation, closing the earlier broad UAV/gateway input eligibility. Frontend admin selects from existing registered catalogs (sensors filtered to farm), technician form loads only job allocation and requires explicit accessory/connectivity/operation results, locations, evidence and notes. Failed checks require issues. Successful submission returns to persisted job/report state; errors keep draft values. No arbitrary device-ID entry in the technician form.
Installed serials remain linked to the job and contract. Activation does not issue stock again. Physical retrieval follows B9.8.

Proposal capacity correction: device quantities now have a per-line maximum of 1000 and a total proposal maximum of 1000, matching allocation/report limits. This replaces the earlier 10000-per-line assumption and prevents an accepted proposal becoming impossible to report. Tests cover single-line overflow and aggregate overflow; SRS does not prescribe these numerical limits.

### Evidence upload assumptions
Survey and installation report images are optional, immutable per revision and readable only with their parent record. Implementation limits (not SRS-prescribed): five PNG/JPEG images, two MiB each. No SVG, arbitrary external URLs or public storage paths. Backend validates declared MIME, file signatures and base64/size/count; it does not transcode or perform image-content analysis. Owner confirmation and administrator review apply to the exact report including its image evidence.

### Rental assumptions and expiration processing
Hợp đồng điện tử MF01 tự kích hoạt khi có nghiệm thu hợp lệ, đủ điều kiện và đã xác minh thanh toán toàn bộ. Nếu số dư bằng 0, hệ thống thử kích hoạt ngay sau nghiệm thu, không tạo link. API kích hoạt cho Admin vẫn tồn tại để thử lại và kiểm cùng điều kiện, không bắt buộc trong luồng chuẩn. Gia hạn xử lý tại B9.7. Thu hồi vật lý và hoàn kho xử lý tại B9.8.
`RentalExpiration` settings: Enabled=true, IntervalSeconds=3600, WarningDays=7, BatchSize=100 by default. Bounds: interval1–86400 seconds, warning0–365 days, batch1–1000. Worker queues WEB/EMAIL notices to eligible linked owner and Admin; repeated processing for the same end date is idempotent. Read status is effectively EXPIRED at end time even before a worker tick. Reserved equipment remains unavailable until retrieval. Mission rental gating and replacement workflow are subsequent required phases, not provided by expiration status alone.

### Rental eligibility for UAV mission operations
The active rental must belong to the mission creator, including validation during gateway download/readiness/start. Farm membership alone does not authorize use of another owner's rental. Only the mission creator may edit, schedule, change status, add notes, or approve launch; other members of the same farm cannot perform these actions. Existing read access is still farm-scoped and requires a separate ownership-scope audit.
Selecting a UAV/gateway in a mission plan, scheduling, starting, confirming launch, accepting gateway readiness and first download acknowledgment requires unreturned equipment assigned by an ACTIVE rental to the mission farm. Rental must have started, must not be expired at the current time, and must cover the scheduled mission end. Linked rental owner must retain active FarmOwner membership. Incomplete drafts with no selected UAV or gateway may still be saved; they cannot be scheduled or launched without eligible equipment.
Rental changes and expiration processing share the existing flight reservation transaction lock with mission operations. Explicit equipment retrieval is rejected while an affected mission is RUNNING or a flight test is active/recovery-required. Rental expiry does not block cancellation, completion, failure reports, telemetry or offline backlog synchronization; safe terminal/ingestion paths preserve existing validation. Equipment catalog scope/UI filtering remains a separate Phase5 requirement.

### Rental equipment UI and catalog
Owner catalog membership derives from RentalDeviceAssignment and current linked owner/farm access, not prior mission use or arbitrary frontend farm IDs. Frontend planning requires matching active rental farm and current period; changing farm clears chosen equipment. Inventory displays the rental period/status and filters by actual rental farm. Admin retains visibility of unallocated inventory. Mission backend validation remains authoritative for scheduled end and competing reservations.

Operational mission notes are append-only mission-log entries attributed to the current owner and server time. They are accepted for authorized farms even after terminal status, preserving original planning notes, lifecycle state and collection evidence. Text is required and bounded to2000 characters. The dedicated notes endpoint does not bypass mission start/complete rules or synthesize telemetry/results.

Mission images attach to immutable operational-note history and may document observations or terminal outcomes. They do not assert successful collection or change mission status. Only authorized Owner writes and Admin/authorized Owner reads are allowed. UI loads the evidence of an individual note on demand; list/poll responses contain only image counts. Same image signature/size/type validation as survey and installation evidence applies.

Device incident intake uses the rental assignment identity to preserve the device/contract lineage. A returned device cannot receive a new incident via that assignment, but its recorded incident history remains visible under current farm authorization. Expiry alone does not prevent reporting a physically assigned device problem. OPEN is an implementation status assumption. Creation shares the flight/rental advisory lock, so device return and incident eligibility serialize. Admin notifications use the existing transactional delivery queue.

ServiceJob is separate from InstallationJob. MAINTENANCE/REPAIR and ASSIGNED/IN_PROGRESS are implementation literals for initial service scheduling. Admin changes assignment/appointment with optimistic revision; current role and target Technician eligibility are locked before mutation, incident lock serializes duplicate creation. Reassignment revokes the previous Technician's job access immediately and preserves action/actor/technician/appointment/note/time history. Starting work does not assert repair success or change rental/device state. Service reports, Owner confirmation and Admin acceptance follow the service result rules below.

Service report results extend ServiceJob through REPORT_SUBMITTED -> OWNER_CONFIRMED -> CLOSED; Admin return from either review state yields REWORK. These codes implement SRS3.6's submission, operation confirmation and final review steps. Submission requires current assigned Technician and IN_PROGRESS/REWORK. Each report permanently records cause, work, components, explicit pass/fail checks, test details, notes, images and author/time. Only the linked current Owner with farm access confirms the latest submitted version; Admin closure additionally requires both test checks to pass. Failed checks may be submitted and retained for diagnosis/rework but cannot produce successful closure. All writes lock actor/job, validate expectedRevision and atomically store history/notifications. Rework assignment resets ASSIGNED; submitted/confirmed reports cannot be silently reassigned. Returned reports retain original confirmations/decisions and remain readable to current job participants; correction is a new report with fresh confirmation. SRS does not define exact text bounds:4000 for cause/work/components/notes,2000 for tests/decisions are implementation limits. Physical replacement uses the rules below.

When the FarmOwner cannot identify equipment, the intake form accepts the active farm they currently belong to. It records an OPEN incident without assignment or serial and notifies active administrators in the creation transaction. A linked mission must have been created by the reporter on that farm. See [MF03 intake](MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#61-farmowner-báo-và-theo-dõi).

### Incident resolution after service approval
A newly reported incident is OPEN. Successful Admin approval of its linked service job marks that incident RESOLVED in the same transaction as the report decision, CLOSED job, audit history and notifications. Confirmation alone, rejected approval and rework do not resolve it. Another incident involving the same device remains independent. OPEN/RESOLVED are implementation literals because SRS3.6 does not prescribe incident status codes. Closure actor/time/note remain in the linked report and job history; there is no arbitrary incident status PATCH or reopening action.

### Replacement lineage and current rental equipment
The assigned Technician proposes and executes an approved service plan. Admin approval of the owner-confirmed report applies any planned physical exchange, preserving the old incident, allocation and rental identities. The successor belongs to the same contract and original installation line. Each exchange retains immutable device codes, assigned Technician, approving Admin, time and note. Reports retain the latest exchange recorded for that report, including an earlier exchange when subsequent service only inspects the device.
Serialize replacement using the shared flight/rental advisory lock before actor/job/contract locks; prohibit old/new equipment in RUNNING missions or active/recovery flight tests, and prohibit target devices already allocated or rented. Include running mission targets when replacing sensors. Require same device kind, active target and same-farm sensors. Preserve unique physical reservations; concurrent reservation failure rolls back old retrieval/deactivation as well as new rows. Increment both job and contract revisions and record histories/notifications in the same transaction.
Operational assumption: retrieved failed equipment becomes inactive, requiring deliberate Admin reactivation after repair. This is not hard deletion and does not remove historical readings or reports. Rental extension/activation validates current unreturned devices; ending a contract checks/retrieves only current devices and preserves earlier ReturnedAt/ReleasedAt values from exchanges. Contract period is unchanged by replacement.

### Service work independent of incidents
Every service job has a direct rental device assignment; an incident is optional. Current Owner/farm membership and assigned-Technician access apply equally to incident and independent work. Replacement uses the latest successor assignment or the job's original assignment. Report acceptance and notifications use the contract owner; final approval resolves a linked incident only when present. Preventive work must not fabricate an incident.

### Maintenance schedule administration
Only a current active Administrator manages maintenance schedules. Writes recheck current Admin/Technician roles under user locks and serialize schedule revision changes; concurrent edits at one revision have a single winner. A specific assignment must remain unreturned under a non-ended rental, with active farm/current linked Owner. Device-type schedules are policy configuration; actual device eligibility must be checked when due work is generated. Admin can disable overdue schedules without selecting a new date or an active replacement technician. No hard deletion or incident fabrication. The due worker creates eligible jobs and notifications.

### Maintenance scheduler implementation
The scheduler now creates due work atomically with occurrence records and responsible-user notifications. It uses the shared flight/rental advisory lock, user locks and schedule revision/row lock to serialize with schedule edits, rental end and replacement. Due eligibility is rechecked rather than trusting configuration-time membership. Type schedules expand eligible current assignments; specific scopes follow retained replacement lineage. No eligible targets/inactive Technician leave the original due date unchanged. One current visit per eligible assignment covers missed periods; next date remains anchored to the configured cadence. Occurrence uniqueness plus transaction rollback prevents duplicates. Service history explicitly names automatic scheduling and attributes its configuration to the recorded Admin; the worker does not create a synthetic user or incident. Recipients are deduplicated by user ID, so an Owner who is also the assigned Technician receives one WEB and one EMAIL notification per job. Regression covers forced notification-write rollback and retry, replacement-successor selection, worker disabling and continuation after a failed schedule. Frontend, hosted configuration validation and browser-chain evidence remain pending for full UC29 verification.

### Maintenance editing after replacement
Schedule writes and due processing share the same successor lookup. Keep the original assignment as the schedule lineage root, but validate the current replacement device/contract rather than rejecting an edit because its predecessor was retrieved. Returning the final successor without another replacement still rejects scheduling. A cycle in replacement history rejects processing instead of choosing an arbitrary device. Existing occurrence/job identities and policy snapshots remain unchanged.

### Crop condition intake and visibility
Crop reports are separate from commercial consultation and device incidents. Owner submission requires a current active Owner role and farm membership; inactive farms reject new reports. Optional sensor references must match the selected farm/zone. Images use shared evidence validation. Submission creates immutable SUBMITTED history and Engineer notifications in the same transaction. Owner reads are restricted to the reporter with current membership; Admin monitors all; Engineer sees unclaimed NEW queue entries and own assigned cases. Technician cannot read or submit. Engineer claim, Admin assignment, follow-up and closure/reopen are implemented through report-scoped actions. NEW/IN_REVIEW/AWAITING_INFORMATION/RESOLVED remain implementation vocabulary where the SRS does not specify literal status names.

### Human crop consultation processing
Engineer must receive Admin assignment or claim a NEW report before processing it; only the assigned current Engineer may request information, recommend or resolve. Owner reply requires reporter identity plus current Owner role and farm membership, and is accepted only while awaiting information. Responses and evidence append to history; they do not overwrite the original symptoms or earlier advice. Row locks and expected revisions serialize changes; two requests at one revision cannot both append history/notifications. RESOLVED permits owner non-improvement review requests without changing status; only the assigned Engineer reopens with a reason. Recommendations may include an on-site survey suggestion; this records advice and does not create a commercial survey or technical job. Counterpart notifications contain a report reference/action rather than private consultation text. General sensor APIs remain inaccessible to Engineer; contextual evidence reads require assignment.

MF-04 revision (BR-037–BR-044): Admin may assign an unclaimed NEW report to an active Engineer; assignment and self-claim serialize on the same report and grant processing to exactly one Engineer. An unassigned inbox never grants image, journal, history or sensor/alert evidence access. Current roles and reporter membership remain required on every operation.

A linked crop season must be owned by the reporter and exactly match farm, nullable zone and crop at submission; the crop name is snapshotted. Observation time is owner-supplied with an explicit offset and stored UTC, separately from server submission time. Historical unknown times/seasons stay null. Default evidence scope is seven days before through one day after observation, with explicit ordered ranges limited to31 days. Old reports retain clearly labelled all-time context. Invalid sensor data is marked; missing data and unknown values are never replaced by zero.

After a recommendation the owner may acknowledge, agree, ask a question, record care, or report improvement/non-improvement, with optional evidence and an existing activity of the same linked season. No new journal activity is required. Feedback on an open report preserves its state; the existing information-request/reply transition remains separate. On a closed report, non-improvement creates REVIEW_REQUESTED and notifies the assigned Engineer while remaining RESOLVED; only the Engineer reopens with a reason. Legacy resolved cases can request review without new-style recommendation history. Every event retains actor/time and prior advice. Completed seasons permit feedback; support closure/reopen never updates season status, revision, yield or revenue.

Suspected equipment faults are recorded as MF-03 referrals. Only an authorized reporter links an existing incident from the incident workflow, with same-farm and identifiable sensor/zone checks. Engineer support assignment grants no incident management or service-job powers. MF-02 footage needs remain explicit pending-integration referrals until real permitted ready-video/service resources exist; mission IDs are not video IDs. AI remains optional and unimplemented while OD-02 lacks approved scope/provider/inputs. Manual Engineer advice has no AI/video dependency.

Crop sensor context now uses a dedicated read-only paged report endpoint. It requires evidence access (not unclaimed inbox visibility), restricts queries to attached channel IDs and checks their current farm/zone before reading values. Historical attached IDs remain in the report but a channel moved elsewhere contributes no contextual readings. Results include measurement validity/quality to avoid presenting rejected readings as trusted values. This does not widen the Engineer's general farm or sensor permissions.

### Crop season foundation assumptions
SRS3.9/BR40–42 require manual data only: unknown season dates/age/results remain null, not inferred from current time, activity costs or other fields. Initial implementation uses ACTIVE/COMPLETED status tokens, date-only agricultural dates, hectares, age in days, yield kg and VND amounts; units/tokens are explicit assumptions because SRS does not specify them. Known area must be positive; known yield/cost/revenue/age may be zero, never negative. Planned end cannot precede known start. Activity taxonomy is WATERING/FERTILIZING/PESTICIDE/INSPECTION/OTHER with required date/description and optional cost/notes/images. Completion may retain unknown end/results. Contracts/validators/schema exist; application services still must enforce current Owner scope, same-farm zone, lifecycle/revisions and shared image decoding. No active endpoints or UI yet.

A Farm Owner can plan a mission for an entire authorized farm or a single zone on that farm. Zone-specific plans validate all target sensors when saved, scheduled, or started. The purpose is optional for existing plans and independent of operator notes.

### Survey and proposal location preservation

Survey zones retain submitted proposed installation locations and optional nonnegative crop ages. Proposal lines retain submitted installation locations, as required by the updated SRS. These values remain available alongside the published product price snapshot.

### Mission ownership on shared farms

An owner must be the recorded mission creator and a current member of its farm to read a mission, its launch state, results, telemetry or collection attempts. The same scope applies to mission filters, lists, mission reports and dashboard counts. Admin reads across owners. A device support request may only link a mission created by the reporting owner.

### MF-01: pre-survey travel charge

The nullable consultation channel preserves legacy leads. ONLINE is free. For ON_SITE the assigned engineer submits an immutable itinerary, fee and appointment revision. Admin approves it or returns it with a reason. Approval also schedules zero-fee visits; no payment row is created. Positive fees require an exact, verified external receipt for the current revision before scheduling. Confirmed receipts block a change to online. A free appointment can be withdrawn before departure. Writing field survey data checks the latest approved schedule, verified payment when required, arrival evidence and the survey start under the consultation row lock. Site-visit receipts do not confirm rental payments, proposal deposits or installation dossiers. See the MF-01 section in API.md for tariff thresholds, permissions and examples.

### MF-01 PayOS payment

Khi giờ hẹn của báo giá tại vườn đã duyệt và chưa thanh toán đã qua, Admin có thể yêu cầu kỹ sư phụ trách hẹn lại, sau khi đối soát xong mọi đơn PayOS chưa rõ kết quả. Kỹ sư liên hệ khách và gửi giờ hẹn mới trong một phiên bản báo cáo giữ nguyên phí và lộ trình. Admin duyệt phiên bản mới trước khi tạo link thanh toán.

Trong luồng này, PayOS thu phí di chuyển tại vườn đã duyệt. Luồng cọc và thanh toán phần còn lại xem B06.3 và B9.4.2. Admin tạo link; khách thanh toán công khai. Chỉ Webhook có chữ ký hợp lệ hoặc thao tác đối soát Admin mới xác nhận giao dịch. Return URL không phải bằng chứng thanh toán. B03.1 thay thế bước chốt riêng bắt buộc. Hệ thống tự chốt khi đủ điều kiện, kể cả khi Admin duyệt lịch mới có khoản thu kế thừa hợp lệ. Giữ chốt thủ công để phục hồi. Chuyến 0 đồng chốt ngay khi duyệt. Online và chuyến 0 đồng không tạo giao dịch. Kết quả chưa rõ, kể cả hết hạn hoặc revision cũ, khóa thu tiếp và chốt lịch cho đến khi đối soát có người kiểm tra.
Admin phân công tư vấn thủ công. Danh sách kỹ sư đang hoạt động sắp theo tải hồ sơ đã gán và còn mở. Backend khóa bản ghi kỹ sư khi gán để kiểm tra tối đa 10 hồ sơ.

FarmOwner đang hoạt động có thể gửi yêu cầu tư vấn cho vườn mới từ tài khoản của mình. Backend lấy tên và email từ tài khoản, tự gắn chủ hồ sơ và chưa tạo Farm hoặc Zone. Số điện thoại được gợi ý từ hồ sơ mới nhất có số hợp lệ và đã gắn với chính OwnerId của khách. Hồ sơ công khai chưa gắn chủ không được dùng để tra số, kể cả khi trùng tên hoặc email. Khách có thể sửa số gợi ý và phải nhập số nếu chưa có. Số gửi lên dùng cùng quy tắc kiểm tra với form công khai và chỉ lưu vào hồ sơ mới. FarmOwner chỉ đọc hồ sơ có OwnerId của mình. Thuê bổ sung, mở rộng Zone và chuyển đổi cây trồng tiếp tục dùng quy trình riêng.

Admin tiếp nhận và phân công, không hủy trực tiếp hồ sơ NEW. AE gửi yêu cầu kết thúc có lý do nếu khách không còn nhu cầu và Admin duyệt hoặc từ chối. Sau khi AE hoàn thành tư vấn, Admin liên hệ khách hàng. Hạn 5 giờ tính từ mỗi lần giao việc đến khi AE tiếp nhận hoặc từ chối.

Hồ sơ chưa có lịch hẹn không kiểm tra lịch khi phân công lần đầu. Với khảo sát tại vườn, hệ thống kiểm tra lúc AE đề xuất, Admin duyệt và chốt lịch. Mỗi AE có tối đa một chuyến mỗi ngày theo giờ Việt Nam, có tính tới thời gian đi và về và quy định chuyến chưa hoàn thành. Với hồ sơ đã có lịch cần giao lại, danh sách AE trả lý do vướng lịch và Backend kiểm tra lại trong transaction khi giao.

AE được phân công có thể xin trả hồ sơ hoặc yêu cầu kết thúc tư vấn khi khách hàng không còn nhu cầu thuê. Cả hai yêu cầu cần lý do và quyết định của Admin. Mỗi hồ sơ chỉ có một yêu cầu chờ duyệt. Duyệt trả sẽ đưa hồ sơ về chờ phân công và chặn gán lại cho AE vừa trả. Xác nhận kết thúc chuyển hồ sơ sang `CANCELLED`, giải phóng tải công việc và giữ người phụ trách để xem lại hồ sơ. Từ chối giữ nguyên hồ sơ.

Yêu cầu chỉ áp dụng khi tư vấn còn hiệu lực. Báo cáo đang chờ duyệt hoặc đã duyệt, hồ sơ đã chuyển giai đoạn, chuyến công tác chưa kết thúc và giao dịch phí khảo sát chưa được đối soát đều chặn thao tác. Hồ sơ đã thanh toán phí khảo sát cũng không đủ điều kiện yêu cầu kết thúc tư vấn. Backend kiểm tra lại điều kiện dưới khóa hồ sơ khi Admin duyệt.

B06.8.3 xác định nhiệm vụ AE hoàn thành tự động khi Admin duyệt báo cáo trực tuyến. Với tư vấn tại vườn, cần thêm xác nhận đã về trụ sở, bất kể thứ tự. Chuyến công tác lịch sử đủ điều kiện tiếp tục được đọc theo mốc và sự kiện hoàn thành khảo sát đã lưu. B06.5.1 giữ nhánh phân công và chỉnh báo cáo điều chỉnh riêng.

### Thời gian khảo sát và thanh toán tại vườn

**AE-HOURS-v1.** Hạn nghiệp vụ bằng giờ hẹn trừ thời gian lái xe một chiều gốc từ OSRM và số giờ chuẩn bị do AE nhập. AE bắt buộc nhập số giờ dương. Không có bảng đề xuất, giá trị mặc định, thời gian đệm hay phân loại theo ngày. Link mới dùng hạn nghiệp vụ dưới dạng Unix giây, với giới hạn kỹ thuật của PayOS. Nếu lịch không còn khả thi sau khi đã thu tiền, Admin yêu cầu hẹn lại và AE gửi revision mới cùng tuyến, giá và biên nhận đã có.

Giờ rời trụ sở dự kiến bằng giờ hẹn trừ thời gian lái xe chiều đi. Giờ về dự kiến bằng giờ hẹn cộng thời lượng khảo sát và thời gian lái xe chiều về. AE có thể xuất phát muộn khi các điều kiện khác vẫn hợp lệ. Hệ thống giữ giờ xuất phát thực tế và hiển thị tình trạng trễ, không tự hủy lịch hoặc yêu cầu duyệt lại.

# B06.2 — Tiền đặt cọc thuê thiết bị

Chính sách đặt cọc được quản lý theo phiên bản, Admin cập nhật với lý do và expected version; tỷ lệ từ 0,01% đến 100%. Khi khởi tạo giữ kho cho phương án đã duyệt, hệ thống chụp tổng tiền thuê từ snapshot DeviceProposal. Tiền cọc là tổng tiền thuê nhân tỷ lệ, làm tròn VNĐ midpoint away from zero. Phương án mới chỉ thu khoản cọc trong đợt đầu. Snapshot trước khi ngừng bán có thể gồm phí CropFlex và tiếp tục được dùng để đối soát giao dịch đã phát hành. Phần còn lại bằng tiền thuê trừ tiền cọc. Hạn mức hỗ trợ CropFlex không phải khoản phải trả. Snapshot theo hold không đổi khi chính sách cập nhật; khởi tạo lặp lại không tính lại.

### B06.3 — Thanh toán cọc qua PayOS

Sau transaction duyệt báo cáo tạo phương án, hold và snapshot cọc đã commit, PayOS tạo link riêng theo orderCode dùng chung. Số tiền là `initial_payment_vnd` trong snapshot; thời hạn 48 giờ được lưu lần tạo link đầu và retry không gia hạn. Mỗi proposal chỉ có một giao dịch hoạt động. Timeout hoặc lỗi khóa tạo đơn mới cho đến khi Admin đối soát. Chỉ webhook đã xác minh chữ ký hoặc kết quả truy vấn PayOS khớp orderCode, link ID, số tiền, phương án và hold tạm thời mới xác nhận thành công. Xác nhận chuyển giao dịch SUCCEEDED, hold CONFIRMED và proposal DEPOSIT_CONFIRMED nguyên tử; lặp webhook không lặp thay đổi. B03.1 tiếp tục tạo hồ sơ trong giao dịch riêng có khóa sau khi lưu tiền. Khi thành công, phương án chuyển SUBMITTED, yêu cầu lắp đặt APPROVED, tác nhân hệ thống có ID trống. Lỗi giữ nguyên cọc và cho phép Admin thử lại theo điều kiện cũ. Vẫn phải duyệt thông tin bên thuê, phát hành PDF, khách xác nhận, Admin phân công KTV và duyệt cấp phát. Redirect không phải bằng chứng thanh toán.

# MF-02 service rules (2026-11-19)

- Owner requests are scoped by current farm membership and requester identity. Assigned Technician/FarmEngineer can only read/work their service, not general farm/Mission APIs. Admin publishes quotes, records external receipts and schedules; operator is independent of requester and scheduler.
- Type SENSOR/BOTH links a valid same-owner/farm/zone pending sensor Mission, preserving existing gateway authentication and owner takeoff confirmation. VIDEO stores its own flight result without fake targets. Scheduling and start use existing rental/device checks and shared cross-mission/flight-test/service reservation lock.
- Quote versions are immutable snapshots. Changed prices require acceptance of the newest version. Positive fees require exact external receipt before schedule; explicit contract-included zero service creates no receipt. Paid/scheduled scope changes require reconciliation, never an automatic second charge. Stale mutation revisions conflict.
- Service status: SUBMITTED, QUOTED, ACCEPTED, PAID, SCHEDULED, RUNNING, RESULTS_PENDING, RESULTS_READY, FAILED, REWORK, CLOSED. Flight status: NOT_SCHEDULED, SCHEDULED, RUNNING, COMPLETED, FAILED (linked Mission may also report CANCELLED). Upload: NOT_REQUIRED/PENDING/UPLOADING/READY/FAILED. Acceptance: PENDING/ACCEPTED/REJECTED. Linked Mission remains authoritative for its flight status; collection, synchronization and video readiness are independent.
- Upload only after flight completion by the assigned operator; verify actual complete H.264 MP4 and configured byte/time bounds before exposing playback. Failed uploads remain retryable; finalized previous videos remain available. Owner rejects with a reason or accepts completed available results. Accepted results lock uploads. Protected short-lived playback rechecks current farm/user authorization and supports seeking.
- Asset retirement preserves mission/rental/history links. Rental and zone records remain the source of current location/assignment. Collected sample counts are not equivalent to synchronized channel values; resend deduplication stays in SyncService.

## Gateway roles and collection scope

- An Admin chooses a business role independently of hardware. Hardware metadata alone does not assign the business role. A UAV gateway may await assignment. A fixed sensor gateway has no aircraft and cannot execute flight or flight-test commands.
- Both roles use the gateway's individual credential for heartbeat and offline batch synchronization. A fixed gateway is a collector. Sensor nodes remain the measurement sources.
- A missionless batch is authorized using the gateway rental and the farm of each sensor's current zone. Check the same scope for timestamped readings and raw unresolved records. A mission-bound batch is authorized against the assigned flight gateway, farm, optional zone and target list to support delayed upload after landing.
- A gateway may have a hardware family and model recorded independently of its role. Historical labels that do not establish a role remain available to the Admin in the legacy field. The Admin reviews the inventory and resolves conflicting assignments before confirming a role. Human edits do not refresh gateway presence.
# B2.2.3.1 — Quyền Sync và mục đích số đo

- Official Sync yêu cầu UAV Gateway cấp Farm còn quyền thuê, active registration giữa UAV Gateway → Sensor Gateway → SensorNode, đúng Farm/Zone và quyền hiện hành của từng SensorChannel. Sensor Gateway vật lý không được nhận diện bằng chứng từ payload Sync hiện tại; việc chứng minh nguồn tại thiết bị còn phụ thuộc hợp đồng IoT/firmware.
- Mission không mở rộng quyền cho mọi channel của target Node. Registration và entitlement SensorChannel vẫn được kiểm tra tại lúc nhận. Batch tiếp tục xử lý theo từng record; quyền hợp lệ của record này không làm record chưa có quyền được chấp nhận.
- Batch key + payload hash giữ idempotency. Record chỉ được trả Duplicate nếu bản ghi lưu đã là Operational và không gắn InstallationJob; TEST/legacy record cùng source key không bị đổi mục đích.
- `SensorReading.Purpose=Operational` do Backend đặt sau khi kiểm chứng quyền. `InstallationTest` phải có `InstallationJobId`; client không có field để yêu cầu chế độ TEST. Activation không đổi purpose.
- Installation field-work/admin review/customer acceptance dùng cùng quy trình và snapshot hiện có. Field work/acceptance chỉ ghép InstallationTest cùng InstallationJob; dữ liệu Operational sau cấu hình vẫn được đọc để hỗ trợ thiết bị vận hành cũ. Acceptance khóa latest theo thời điểm tạo report đã duyệt.
- Dashboard, history, latest, comparison, crop support, alerts, Mission transfer và sensor report chỉ đọc Operational. Purpose NULL được bảo lưu nhưng không xuất hiện như số liệu vận hành chính thức.
- Trạng thái trước B2.2.3.2: upload offline sau khi quyền hết hạn bị từ chối vì chưa có bằng chứng thời gian tin cậy; quy tắc đó được thay bằng chính sách kiểm chứng theo thời điểm thu thập bên dưới.

## B2.2.3.2 — Offline collection and delayed Sync

- Gateway must obtain a short-lived Backend time anchor and a Mission-scoped offline grant while online and before operational collection. The grant lists only currently entitled and registered SensorChannels and is bounded by Mission schedule, rental rights and a 24-hour maximum.
- Offline evidence derives per-record `CollectedAt` from signed server anchor UTC plus elapsed monotonic time from the same boot session. A record's measurement time (`MeasuredAt`), Gateway collection time (`CollectedAt`) and Backend receipt time (`ReceivedAt`) remain distinct. Backend does not replace them during retry or delayed upload.
- Delayed upload is evaluated at proven collection time, not upload time. A channel collected before its entitlement/registration revocation can be accepted after upload if the complete evidence and historical authorization validate. A collection after expiry/revocation is rejected. This does not make an expired Zone operational again, and other still-entitled Zones are evaluated independently per record.
- Missing, altered, mismatched or out-of-scope offline proof cannot enter Operational readings. A batch can contain independently accepted/rejected records; clients must inspect item outcomes. Same batch replay returns its stored response; a matching source key on a new batch is duplicate only when the persisted content and evidence match.
- Backend HMAC and boot-session/monotonic evidence provide integrity and consistency checks, not absolute trusted time against compromised firmware, OS, or hardware. The current API is Mission-bound and single-Zone per Mission model; this work does not implement multi-Zone Missions.
- Backend implementation does not claim firmware persistence or power-loss recovery. Raspberry Pi SQLite/outbox durability, save-before-ACK, restart behavior, monotonic clock integration and ESP8266 queue/ACK behavior require IoT implementation and physical verification. See B2.2.3.2 in `docs/devices/HANDOVER_MF02_BACKEND_DELTA.md`.

## B2.2.4 — Lịch sử số đo và quyền truy cập theo snapshot

- Quyền ghi Operational được kiểm tra theo thời điểm thu thập đã được Backend xác minh. Quyền đọc lịch sử là quyền riêng: hợp đồng/Zone có thể hết hạn nhưng khách hàng vẫn xem record thuộc entitlement lịch sử của mình khi membership Farm còn hiệu lực.
- Backend tự ghi snapshot owner, Farm, Zone, SensorNode, serial/channel và khoảng entitlement từ quyết định entitlement đã xác minh. Client/gateway không được tự khai báo các trường này để quyết định quyền.
- Đổi vị trí/registration hoặc cho khách hàng khác thuê lại thiết bị không chuyển nguồn gốc record cũ. Upload Offline Sync muộn dùng entitlement snapshot đã ký trong grant và thời điểm thu thập đã xác minh; không dùng thời điểm nhận hoặc thiết bị hiện tại để gán chủ sở hữu.
- FarmOwner chỉ xem Operational data có HistoricalOwnerId khớp và Farm vẫn được gán cho tài khoản. Bỏ membership sẽ thu hồi quyền đọc. Hết hạn thuê không tự xóa membership hoặc dữ liệu. Admin được kiểm tra dữ liệu Operational legacy thiếu snapshot qua quan hệ hiện tại; khách hàng không được suy quyền từ vị trí hiện tại.
- Dữ liệu `Purpose=NULL` giữ nguyên nhưng không được tự coi là Operational/InstallationTest; không backfill hoặc xóa trong B2.2.4. `InstallationTest` tiếp tục tách theo job.
- Snapshot hỗ trợ lịch sử khi thuê thêm/Zone mở rộng, hết hạn, thu hồi hoặc thay cảm biến; các workflow gia hạn/chấm dứt hợp đồng và thay thế thiết bị đầy đủ vẫn thuộc các phạm vi sau.
- Dashboard/history/latest/comparison/report/alerts/crop-support phải lọc theo scope lịch sử và membership ở Backend. Frontend chỉ trình bày phạm vi được API trả về, không tự phân quyền.

## MF01 — Báo cáo lắp đặt và nghiệm thu khách hàng

- KTV hoàn thành lắp đặt/kiểm tra, ghi nhận thiết bị thực tế, serial, vị trí, kết nối và kết quả đo; Backend lưu sự kiện/timestamp từ thao tác công việc và snapshot báo cáo. Không yêu cầu KTV nhập lại thủ công toàn bộ mốc thời gian khi gửi báo cáo.
- Admin kiểm tra và duyệt/trả báo cáo KTV. Duyệt báo cáo là điều kiện trước nghiệm thu khách hàng; xác nhận của khách hàng là bước riêng và không được bỏ qua thứ tự này. Theo dõi KTV đã bắt đầu trở về/đã về công ty là tiến độ chuyến công tác riêng.
- Định hướng màn hình chi tiết công việc Admin có bốn nhóm: (1) tiến độ/timestamp thực tế; (2) thiết bị, serial, vị trí và liên kết Gateway; (3) kết quả kiểm thử và trạng thái theo thiết bị; (4) báo cáo, ảnh, sự cố và ghi chú. Xem luồng Admin và màn nghiệm thu Owner tại [UC-019](MF01_BUSINESS_WORKFLOWS.md#uc-019).
- Sau khi Admin duyệt, Backend/API chỉ cung cấp cho đúng khách hàng phần kết quả kiểm thử và số đo thuộc snapshot đã duyệt để khách hàng xác nhận hoặc từ chối trên màn hình nghiệm thu riêng. Không đưa thời gian nội bộ KTV, ghi chú Admin, đối soát kho hoặc toàn bộ báo cáo nội bộ cho khách hàng. Phân quyền phải ở Backend/API, không dựa riêng vào ẩn tab/UI.
- Tận dụng API nghiệm thu và `InstallationReport.FieldSnapshotJson` hiện có; không tạo endpoint hay payload mới trong tài liệu này. API acceptance hiện có cần tiếp tục giữ nguyên snapshot; số đo đến muộn không được thay đổi bằng chứng của báo cáo đã duyệt.
- Ví dụ thuê bổ sung 2 cảm biến: trong phiên nghiệm thu hợp lệ KTV/Admin/khách hàng được xem kết quả của cả 7 cảm biến sau khi Admin duyệt; dashboard Operational trước activation chỉ có 5 cảm biến đang được quyền. Sau activation, 7 cảm biến đủ quyền Operational; bản ghi `InstallationTest` vẫn nằm trong hồ sơ/job và không được tự đổi thành `Operational`.
- B9.3 cung cấp luồng kiểm thử, báo cáo và nghiệm thu MF01. Kiểm chứng UAV và firmware thật tiếp tục ở B10/MF02.

### B9.1.3 — Đề xuất và dữ liệu thực tế

MF01 thay thế quy tắc ghép điểm AE. AE đề xuất SKU và số lượng theo Zone. KTV tự chọn vị trí thực tế theo serial trong đúng phạm vi. Mỗi serial đạt được tính một lần cho đúng dòng đã duyệt. Khi thay thiết bị, KTV xác nhận lại serial mới. Không tạo mục xác minh vị trí hay liên kết dự kiến từ điểm AE cũ.

Vị trí thiết bị Zone phải nằm trong ranh giới thực tế. Cặp UAV và Raspberry Pi di động cấp Farm xác nhận theo serial đã cấp, không cần tọa độ. Khi thay thiết bị lỗi chỉ dùng spare cùng SKU đã xuất cho nhiệm vụ. Liên kết lại trước khi kiểm thử, xác thực và kiểm tra ACK riêng.

KTV được phân công ghi nhận UAV Gateway gắn trên UAV đã cấp cho công việc. Có thể nối nhiều Sensor Gateway trong cùng Farm vào một UAV Gateway. Mỗi cụm có một Node tại vị trí Sensor Gateway và giữ vị trí riêng của từng cảm biến theo serial. Báo cáo hiện trường kiểm tra vị trí từng serial trong Zone. Mã kênh của SKU có driver phải bao phủ đúng các chức năng đo của driver. Hai kênh của DHT11 dùng một chân Digital phù hợp và mỗi Sensor Gateway chỉ dùng một đầu dò độ ẩm đất trên A0. AE được lưu nháp thiếu năng lực kết nối, nhưng gửi và duyệt kiểm tra tổng chân trong từng Zone và giới hạn của từng Gateway đã được gán. Khi Zone đã dùng catalog, các SKU có vai trò cảm biến đều cần driver. Zone chỉ có SKU cảm biến legacy tiếp tục theo quy trình cũ. Thiết bị báo nhận phiên bản đang hiệu lực qua credential của gateway. Phiên bản mới cần báo nhận lại. Ghi nhận liên kết hoặc báo nhận phiên bản không tạo quyền thu thập hay chứng minh đấu nối kỹ thuật.

SKU được phân loại bằng thuộc tính nghiệp vụ của danh mục kho. Dữ liệu điểm và liên kết trong báo cáo là phương án dự kiến. Dữ liệu xác nhận của KTV được lưu riêng và việc đọc báo cáo AE không cấp quyền thu thập. Checklist của báo cáo mới có mục xác nhận lại thông tin AE đã ghi, ranh giới, vị trí thiết bị và kết nối dự kiến. KTV có thể xác nhận giữ nguyên và nhập lý do khi khác. GPS gốc và điểm xác nhận được lưu riêng. Kết quả thực tế khác đáng kể tiếp tục qua cơ chế xét duyệt sai lệch hiện có.

Tính thiết bị dùng chung cấp Farm một lần theo thời hạn Zone dài nhất vẫn đang chờ triển khai. Duyệt báo cáo giữ số lượng khả dụng ngay, kể cả khi AE chưa về công ty. Hạn thanh toán chỉ có hiệu lực khi có link. PayOS nhận hạn tuyệt đối 48 giờ tính từ lúc bắt đầu lượt tạo link, và hệ thống ghi hạn hiệu lực đó vào phiếu giữ kho khi link được xác nhận. Retry hoặc gửi lại link hiện tại dùng cùng hạn.

Nếu tạo link đặt cọc thất bại, hệ thống thông báo ngay cho Admin và không phát sinh nhắc hạn. Nếu tạo link thành công và khách chưa thanh toán, hệ thống nhắc Admin trước thời điểm hết hạn thực tế của link 12 giờ. Khi link hết hạn, hệ thống đối soát PayOS và tiếp tục giữ kho cho đến khi Admin xử lý hợp lệ. Nếu PayOS xác nhận đã thanh toán, giữ thiết bị để lắp đặt. Nếu khách từ chối, chỉ giải phóng kho sau khi đã đối soát, xác nhận link đã đóng, chưa thu tiền và Admin xử lý hủy hợp lệ.

## B9.3.1 — Xử lý kết quả kiểm thử lắp đặt

KTV được phân công ghi nhận sửa chữa, thay spare đúng SKU đã xuất hoặc chưa khắc phục từ kết quả đã đồng bộ mới nhất. Thiếu dữ liệu chưa xác định hư hỏng vật lý. Sửa chữa và ghi nhận chưa khắc phục giữ nguyên serial và trạng thái kho. Nếu trực tiếp xác nhận hư hỏng, KTV có thể đưa thiết bị vào quy trình bàn giao và cấp bổ sung hiện có. Thay spare dùng luồng quản lý thiết bị lỗi, giữ vị trí dự kiến và yêu cầu xác nhận lại vị trí, đấu nối. Lần kiểm thử tiếp theo đánh giá toàn Farm theo snapshot riêng. KTV có thể dùng báo cáo chưa hoàn thành hiện có khi chưa khắc phục được.

## B9.3.1 Slice 4 — Installation report and acceptance

Tested installations can be reported as complete only after confirming the actual equipment, required site checks and boundary, and passing the latest full-Farm test on the current acknowledged configuration. Report submissions preserve a versioned copy of the evidence. Admin may review the submitted report while the technician returns from site. Returning a report for corrections keeps the previous version.

The customer sees the approved test evidence for actual devices assigned to the Farm and Zones. Customer rejection continues through the existing resolution flow. Valid acceptance initiates balance checkout when payment remains due. When the balance is zero, or after verified payment covers the balance, the Backend attempts activation subject to the same eligibility checks.

KTV xác nhận từng serial khi về trụ sở. Spare chưa dùng và còn tốt được trả kho. Thiết bị hỏng mang về chờ kiểm tra. Thiết bị chưa thu hồi tiếp tục giữ ngoài tồn khả dụng. Thiết bị đang lắp tại Farm không xuất hiện trong danh sách hoàn trả. Admin chỉ đưa thiết bị đã hoàn trả do hỏng vào kho khả dụng sau khi ghi kết quả kiểm tra đạt.

Với nhiệm vụ đã kiểm thử bằng InstallationTest, chuyến bổ sung phải được xếp sau khi chuyến trước đã về. KTV không nhận serial bổ sung trước mốc bắt đầu chuẩn bị và không được xếp thêm chuyến onsite trong cùng ngày theo giờ Việt Nam. Nhu cầu số lượng bổ sung vẫn lấy từ sự cố đã được giữ kho qua luồng báo cáo chưa hoàn thành. Admin tiếp tục duyệt xuất serial theo quy trình hiện có.

## B9.4.1 — Thông tin bên thuê và phát hành hợp đồng

Khách bổ sung thông tin bên thuê sau khi được liên kết hồ sơ đã đặt cọc. Admin duyệt hoặc yêu cầu chỉnh sửa có lý do. Chỉ phát hành PDF khi thông tin đã duyệt. Thu hồi bản chưa ký giữ lịch sử và đưa hồ sơ về bước chỉnh sửa. Khách ký bản hiện hành bằng tài khoản, phiên bản, SHA-256 và xác nhận đồng ý. Bản đã ký được bảo toàn. Ngày thuê thực tế hiển thị trên website khi có hiệu lực.

Phiên bản điều khoản mới ghi nhận 3 chuyến thu thập dữ liệu mỗi ngày lúc 08:00, 12:00 và 16:00 giờ Việt Nam trong thời hạn thuê. Quay tổng quan miễn phí đi kèm tối đa 21 chuyến trong 7 ngày liên tiếp đầu từ ngày kích hoạt Farm, áp dụng một lần cho mỗi Farm. Video miễn phí lưu 30 ngày, video chuyến bay mua theo yêu cầu lưu 90 ngày tính từ ngày quay. Các mốc 30/90 ngày trong bản cũ được lưu theo bản đã phát hành. V3.0 áp dụng mặc định 30 ngày từ lúc tải lên theo cấu hình hiện hành. Mốc 90 ngày cho video trả phí cần có báo giá xác nhận và phương án lưu trữ tương ứng. Bản chưa ký có thể thu hồi và phát hành lại theo quy trình hiện hành.

## IoT Phase 5 — Driver publication and capability observations

The Admin-only publication rule is superseded solely for the [bundled physical ESP8266 release](../devices/DRIVER_CATALOG.md#official-esp8266-release). API startup may publish the pinned DHT11 and SOIL_MOISTURE definitions once with a system audit. All manual publications still require a current FarmAdministrator and a reviewed artifact/source reference. Gateway credentials permit observations only, never global publication or lifecycle updates. An unreported published release remains visible to Admin; a reported but unpublished capability remains a separate untrusted observation. Hash matching is not hardware attestation.

Board+firmware releases are immutable and version advancement is numeric major.minor.patch. Changed metadata requires appropriate new firmware/driver versions; stale reports cannot replace newer observations. ACTIVE/DEPRECATED is scoped to a published driver entry, with expectedRevision, actor/reason/time audit; no hard delete of history and no implicit disable/reconfigure of deployed nodes. A relayed sensor report requires active gateways, correct UAV_GATEWAY/SENSOR_GATEWAY roles and a current registration; it grants no rental or collection entitlement. No SensorInstance, inventory type link, provisioning or new measurement protocol is introduced.

See [DRIVER_CATALOG](../devices/DRIVER_CATALOG.md) for schema limits, API semantics and operational procedure.
# Phase 7 — Chọn driver firmware cho kho (05/12/2026)

Quy tắc cũ yêu cầu Admin chọn bản firmware ở kho đã được thay thế. API kỹ thuật và mẫu cũ vẫn hỗ trợ binding tùy chọn ở cấp SKU. Chỉ nhận liên kết mới với định nghĩa ACTIVE. Giữ lịch sử DEPRECATED khi thêm serial vào SKU cũ. Backend kiểm tra lại trạng thái trong giao dịch xác nhận Excel.

Danh mục nghiệp vụ duy nhất là `InstallationHardwareCatalog.Options`. Kho, Excel và lắp đặt dùng chung mã DHT11 và SOIL_MOISTURE, phép đo và loại tín hiệu. Không yêu cầu Admin chọn FirmwareDriverId khi nhập kho. Giữ riêng catalog firmware cho provisioning. Việc chọn DriverCode không chứng minh khả năng phần cứng, không thay xác thực, kiểm tra GPIO, version/hash, ACK hoặc kết quả đo.

## IoT Phase 9 — Cấu hình mong muốn

Một Sensor Gateway ↔ một Node active; nhiều serial cảm biến, nhiều channels. KTV được giao chỉ lưu trong lúc lắp đặt với SKU/driver/capability phù hợp. SAVED không đồng nghĩa applied/operational/rental entitlement. Không ghi đè ownership hay readings cũ; mỗi thay đổi tạo snapshot bất biến, Admin chỉ đọc. Xem [quy tắc validation](../devices/DYNAMIC_SENSOR_CONFIGURATION.md).

## IoT Phase 10 — Applied configuration

Chỉ gateway được cấp đúng Farm/job, gắn UAV active và registration hiện hành được nhận latest desired revision trong chuyến lắp đặt đang mở. ACK kiểm tra lại toàn bộ scope/version/hash/identity; lỗi hoặc timeout không tự thành APPLIED. Receipt APPLIED chỉ được ghi sau Pi xác thực node đã commit cấu hình; retry không thu thập hay ghi receipt lần hai. ERROR được giữ lịch sử và có thể chuyển APPLIED; không hạ APPLIED về ERROR. Quyền vận hành, rental và legacy installation ACK không được suy ra từ receipt này. Firmware v1 từ chối channel tùy ý hoặc nhiều sensor cùng driver thay vì tự ánh xạ. Xem [protocol và giới hạn](../devices/PROVISIONING_PROTOCOL.md).

## B9.4.2 — Checkout, overdue decisions and retrieval

Duyệt phương án giữ số lượng trước khi tạo link đặt cọc. Đối soát hết hạn giữ nguyên lượt giữ kho, Admin tiếp tục dùng lượt giữ hiện có hoặc hủy hợp lệ mới giải phóng kho. Nghiệm thu hợp lệ tự tạo link đợt 2 hoặc kích hoạt nếu số dư bằng 0. Tạo link lỗi giữ nguyên kết quả đã duyệt và báo Admin; tạo lại phải kiểm tra giao dịch cũ.

Admin chỉ hủy hợp đồng đã ký chưa kích hoạt sau khi hết hạn và bảo đảm PayOS chưa thu tiền. Áp dụng chính sách không hoàn tiền cọc theo điều khoản đã ký. Chỉ nêu phí CropFlex khi giao dịch lịch sử có khoản phí đã thu và bản ký có điều khoản tương ứng. Hợp đồng cũ hoặc khoản thu muộn cần xử lý tài chính thủ công. Khi hủy, lưu yêu cầu thu hồi và serial; việc tháo, bàn giao và hoàn kho thuộc B9.8.


The worker recovers a missing first checkout from the approved proposal or accepted rental. When a provider order was reserved and the creation result is uncertain, the worker looks up that same order. A confirmed checkout configuration failure is recorded on the proposal or rental and alerts the Admin once. A configured Admin retry clears the marker when reserving a real order. The existing stock hold and the approval or acceptance remain valid.

### Release sequence after B9.4.2

1. Complete B9.4.2 Notification UI and final verification.
2. Commit and push the B9.4.2 code, pass CI and merge both pull requests.
3. Complete B9.4.2-DOC, the detailed MF01 business specification for the capstone submission.
4. Commit and push the MF01 documentation, pass CI and merge the documentation pull request.
5. B9.4.3 đã triển khai cấp tài khoản, khôi phục mật khẩu và sửa tại chỗ MF03. Đã kiểm thử PayOS mock và callback mẫu lúc đăng ký webhook. Giao dịch thật và giao thư đến hộp Gmail thật tiếp tục xác minh riêng.
6. B9.4.4 đã đưa workbook ba sheet, DriverCode và BoardProfile vào bản chạy Docker. Kiểm chứng thiết bị và firmware vật lý thuộc luồng lắp đặt.
7. B9.5 nối quyết định báo giá dự kiến với công tác MF01, nghiệm thu, quyết toán và thanh toán riêng cho chuyển cây.
8. Continue the agreed roadmap.

### B9.4.3–B9.4.4 · Điều kiện triển khai và xác minh

Xác minh migration trên PostgreSQL cô lập, sao lưu database UAV và kiểm tra phục hồi trước khi áp dụng migration nghiệp vụ. Sau khi cập nhật origin công khai, xác minh đường dẫn HTTPS, return/cancel URL, email và callback đăng ký webhook. Callback đăng ký chứng minh Backend nhận và xác thực được thông điệp của nhà cung cấp. Khi có giao dịch thật do người dùng thực hiện, đối chiếu riêng đơn hàng, tiền đã thu và điều kiện kích hoạt hợp đồng.

Kiểm thử tự động và thao tác trình duyệt do Codex thực hiện dùng TestMailbox hoặc SMTP giả trên loopback, PostgreSQL cô lập khi có ghi và PayOS mock cho luồng thanh toán. Điều này áp dụng cho email phát sinh từ worker. Xác minh API và database đúng lượt chạy trước khi nhập dữ liệu. Khi thiếu môi trường cô lập, dừng kiểm thử. Với Docker nghiệp vụ, localhost:8081 hoặc Tunnel, kiểm tra chỉ đọc. Gửi Gmail thật chỉ khi có cho phép rõ ràng. Xem [mức triển khai và kiểm chứng](MF01_BUSINESS_WORKFLOWS.md#kiem-chung-b943-b944).

### B9.5 · Thực hiện và quyết toán chuyển cây

**Trạng thái.** IMPLEMENTED cho nhánh có và không cần công tác, khóa phương án và bảo vệ Gateway dùng chung. TESTED trên PostgreSQL cô lập và browser với PayOS mock. Bằng chứng firmware/phần cứng thật ở mức UNVERIFIED. [Đối chiếu MF01 Bước 26](MF01_BUSINESS_WORKFLOWS.md#buoc-26)

Khi Owner chấp nhận báo giá dự kiến, cây hiện hành vẫn lấy từ lần chuyển đổi hoàn tất mới nhất trong kỳ thuê. Với phương án không cần công tác, Admin công bố kết quả theo số tiền của báo giá đã duyệt. Khi giữ nguyên thiết bị và thực tế không phát sinh chênh lệch hoặc phí hợp lệ, quyết toán là 0 VNĐ. Bảng giá hiện hành chưa quy định phí cấu hình từ xa. Một báo giá hợp lệ có số tiền dương cần xác nhận và thanh toán theo quy trình B9.5.

Phương án có công tác sử dụng nhiệm vụ lắp đặt MF01. Admin phân công theo lịch KTV, trụ sở và thời hạn báo giá. KTV gửi số lượng và dự phòng để Admin duyệt, sau đó ghi serial và gửi duyệt xuất kho. KTV nộp báo cáo có minh chứng. Admin duyệt báo cáo và Owner nghiệm thu hoặc phản ánh để xử lý lại. Sau khi KTV về trụ sở, Admin chốt quyết toán dựa trên báo cáo, ngày thực hiện, phạm vi và đơn giá đã chốt.

**Khóa phương án sau xuất kho.** Backend khóa phương án từ khi Owner chấp nhận hoặc kho duyệt xuất serial. Sau khi KTV nhận thiết bị vật lý, Backend từ chối sửa SKU hoặc số lượng đã chốt. Nếu cần loại thiết bị khác, KTV báo trở ngại cho Admin. Không tự đổi hoặc duyệt lại phương án thương mại, sinh báo giá mới, điều chỉnh tiền cọc hay sửa hợp đồng thuê lần đầu đã ký. Trả serial không mở lại phương án.

**Ngoại lệ thiết bị lỗi.** KTV có thể sửa hoặc dùng serial dự phòng cùng SKU đã được phê duyệt và xuất đúng công tác MF01. Dùng spare hợp lệ không cần duyệt lại phương án thuê. Hồ sơ giữ sự cố, serial lỗi, cách xử lý, serial thay thế và kết quả kiểm thử lại. Nếu thiếu thiết bị hoặc kiểm thử chưa đạt, KTV báo cáo chưa hoàn thành để Admin xử lý. Thiết bị đã xuất tiếp tục được theo dõi đến khi KTV về HQ, bàn giao và kho kiểm tra. Các bước công tác dùng giới hạn lịch, duyệt kho hai bước, pickup gate và nghiệm thu MF01 hiện hành. [Khóa phương án](../../src/FarmMonitoring.Infrastructure/Repositories/Rentals/CropConversionRepository.Estimates.cs) · [Xử lý thiết bị lỗi](../../src/FarmMonitoring.Infrastructure/Repositories/Installations/InstallationFieldRepository.Devices.cs)

Phương án di chuyển, thay hoặc gỡ thiết bị phải giữ Gateway và các liên kết còn phục vụ Zone khác đang thuê hợp lệ. Backend đối chiếu quyền thuê và liên kết thiết bị khi lập hoặc chấp nhận phương án, lập lịch, lưu cấu hình, xử lý báo cáo và trước khi quyết toán hoặc hoàn tất. Khi có xung đột, KTV ghi nhận công tác chưa hoàn tất và Admin xử lý theo quy trình hiện hành.

Quyết toán lưu phiên bản, hash, số tiền, phạm vi thực hiện và xác nhận của Owner. Bản thay đổi cần Owner xác nhận lại. Owner thanh toán khoản dương bằng loại giao dịch `CROP_CONVERSION` độc lập. Khoản 0 VNĐ đi qua bước xác nhận phù hợp và lưu chứng từ. Chênh lệch giảm có thông báo đối chiếu tài chính. PDF xác nhận quyết toán liên kết hợp đồng gốc và lưu riêng. Nội dung PDF thuê đã ký được giữ theo phiên bản đã ký.

Backend hoàn tất và ghi hiệu lực khi đủ điều kiện nghiệm thu, xác nhận và thanh toán. Cùng giao dịch hoàn tất, Backend ghi hạn mức CropFlex thực dùng, hoàn phần hạn mức còn dư và đối chiếu serial cùng quyền thiết bị.

Giới hạn CropFlex tính bằng tiền. Báo giá chưa chấp nhận hết hạn thông báo Owner và Admin. Báo giá đã chấp nhận chờ thực hiện tới cuối ngày dự kiến theo giờ Việt Nam hoặc hết kỳ thuê, lấy mốc sớm hơn. Hạn xử lý báo cáo và xác nhận quyết toán tối đa 48 giờ, chặn theo kỳ thuê. Công tác chưa khởi hành với kho chưa bàn giao serial có thể đóng sau khi kiểm tra giao dịch. Khi đã khởi hành, kho đã bàn giao thiết bị hoặc giao dịch còn cần đối soát, hồ sơ quá hạn chuyển ngoại lệ. Giao dịch và lượt giữ được xử lý theo kết quả đối chiếu.

### B9.7 · Gia hạn hợp đồng điện tử theo Zone

- Owner đề nghị theo tháng hoặc ngày khi Zone còn hạn. Admin duyệt báo giá và Owner xác nhận trước khi tạo PayOS. Sau hạn, Admin ghi lý do hỗ trợ và gửi link 24 giờ sau khi liên hệ khách. Thiết bị phải còn đủ điều kiện.
- Dùng đơn giá đã chốt, làm tròn VNĐ theo công thức thuê hiện có. Tài sản chung cấp Farm chỉ tính phần thời gian chưa được trả. Các đề nghị có tài sản chung được tuần tự hóa theo hợp đồng. Thiếu căn cứ giá thì chặn. Cọc, phí lắp đặt, CropFlex và ưu đãi video tiếp tục theo hợp đồng hiện có.
- Worker nhắc trong cửa sổ bảy ngày trước hạn, chống trùng theo Zone, mốc hết hạn và người nhận. Kỳ mới có mốc nhắc riêng. Quyền thuê vẫn theo kỳ cũ khi chờ thanh toán hoặc đối soát.
- Giao dịch `RENTAL_RENEWAL` chỉ áp dụng sau xác minh đúng và đủ. Trả hợp lệ trước hạn nhưng webhook báo chậm vẫn hoàn tất. Trả muộn, sai, thiếu hoặc chưa rõ phải qua đối soát hoặc xử lý ngoại lệ có lịch sử. Không tự hoàn tiền.
- Kỳ trước hạn nối từ mốc cũ. Kỳ sau gián đoạn bắt đầu từ lúc xác nhận. Lưu kỳ hiệu lực, phụ lục, giao dịch và lịch sử. Giữ PDF đã ký. Quyền Mission và IoT kiểm theo Zone/Farm tại mốc tương ứng.
- B9.8 dùng guard B9.7 khi lập lịch, xuất phát, bắt đầu tháo và ghi nhận tháo serial. Gia hạn đã xác minh có thể hủy lịch chưa xuất phát. Với lịch đã xuất phát, Backend kiểm lại trước khi cho tháo. Admin cần hủy lịch xung đột trước khi tạo link hỗ trợ sau hạn. Khi đã bắt đầu tháo, việc gia hạn xung đột chuyển sang xử lý ngoại lệ theo B9.7.

### B9.8 · Thu hồi khi Zone hết hạn hoặc hợp đồng điện tử đã hủy

**Backend và Frontend.** Màn Thu hồi thiết bị xác định phạm vi từ serial còn lắp, kỳ thuê hiện hành và snapshot hủy hợp lệ. Chuyến công tác dùng chung lịch, lộ trình OSRM, giới hạn theo ngày và mốc về HQ của MF01. Chuyến bay với firmware và phần cứng thật là UNVERIFIED.

1. Khi một Zone hết hạn, dừng quyền thu thập dữ liệu mới trong Zone theo hợp đồng. Các Zone còn hạn tiếp tục hoạt động. Giữ liên kết hợp lệ, SensorNode, Channel, cấu hình và số đo lịch sử. Mission vận hành chỉ truy cập các Zone còn quyền. Dữ liệu offline có bằng chứng hợp lệ trước khi hết hạn vẫn theo quy tắc kiểm quyền tại thời điểm thu.
2. Admin lập hoặc tiếp nhận hồ sơ, đối chiếu thiết bị theo liên kết thực tế rồi xếp lịch và phân công KTV. KTV thu hồi thiết bị riêng của Zone hết hạn và ghi từng serial thu được, hỏng, thiếu hoặc chưa thu. Giữ Sensor Gateway nếu còn Zone đang thuê phụ thuộc vào Gateway đó. Gateway chỉ phục vụ Zone hết hạn được đưa vào phạm vi thu hồi nếu đủ điều kiện. Giữ UAV/UAV Gateway cấp Farm khi còn Zone thuê hợp lệ. Kho chỉ nhập khả dụng sau khi KTV thực tế về HQ, bàn giao và serial đạt kiểm tra.
3. Sau khi tháo và ghi serial, nếu Farm còn Zone hoạt động, KTV được bay kiểm tra kỹ thuật chỉ trong các Zone còn hạn, bằng UAV/Gateway còn quyền. Kiểm tra xung đột lịch bay, quyền Mission/UAV, an toàn và trạng thái thiết bị. KTV đánh giá kết nối và mẫu cảm biến, khắc phục trong phạm vi công tác và kiểm tra lại nếu cần. Lưu kết quả, sự cố và bằng chứng firmware vào hồ sơ thu hồi. Nếu không thể bay, thiếu bằng chứng hợp lệ hoặc kiểm tra chưa đạt, ghi chưa hoàn thành và báo Admin. Chuyến kiểm tra miễn phí, không tạo khoản thu hoặc giao dịch PayOS, không trừ ba chuyến định kỳ 08:00, 12:00 và 16:00 giờ Việt Nam. Thiết kế chuyến mua thêm theo yêu cầu tiếp tục thuộc B10/MF02.
4. Khi Farm không còn Zone hoạt động, thu hồi toàn bộ thiết bị thuê còn lại đủ điều kiện, gồm UAV/UAV Gateway theo hợp đồng. Không yêu cầu bay kiểm tra Zone đã hết hạn. Thiết bị đã thu hồi kết thúc quyền vận hành và dữ liệu lịch sử tiếp tục được lưu.

Admin duyệt báo cáo hoặc trả cho KTV bổ sung. Serial đã tháo tiếp tục ở trạng thái kho `Issued` đến khi Admin xác nhận tiếp nhận sau khi KTV về HQ, rồi kiểm kê riêng từng serial. Thiết bị đạt chuyển `Available`, hỏng chuyển `WaitingRepair`. Lượt kiểm kê lặp không sinh thêm bút toán kho. Trạng thái `Incomplete` cần ghi phương án cho các serial còn thiếu hoặc chưa thu. Serial đó vẫn có thể được đưa vào chuyến sau nếu còn đủ điều kiện.

Xem [luồng MF01 Bước 29](MF01_BUSINESS_WORKFLOWS.md#buoc-29) và [bàn giao chuyến bay kiểm tra MF02](../devices/HANDOVER_MF02_BACKEND_DELTA.md#b98-mf02-bay-kiem-tra).

### B9.9 · Thiếu thiết bị và chuyến lắp đặt bổ sung MF01

- Backend chốt phạm vi thiếu trong snapshot báo cáo chưa hoàn thành, theo Farm hoặc Zone, SKU và dòng phương án đã duyệt. Thiết bị phải đang lắp, đúng vị trí và đạt kiểm tra áp dụng. Cảm biến thuộc bộ kiểm thử Farm phải có kết quả trên cấu hình hiện hành đã ACK. Mỗi vị trí chỉ tính một lần, kể cả từng thay serial. KTV không nhập số lượng bắt buộc.
- Admin duyệt báo cáo rồi xếp chuyến trong cùng nhiệm vụ, với KTV cũ và giờ hẹn đã thống nhất. Chuyến trước phải về HQ. Nếu giờ không khả thi, trả lịch có lý do để KTV xác nhận lại với khách. Lượt kiểm thử một phần cung cấp bằng chứng cho báo cáo chưa hoàn thành. Nghiệm thu vẫn cần lần kiểm thử toàn Farm mới nhất đạt và Admin duyệt báo cáo hoàn thành.
- B03 cho phép KTV báo nhiều mã đang khóa trên cùng phiếu trong một lần. Mỗi mã có một lý do. Khi Admin đối soát phải đủ mã khác nhau thay thế theo từng SKU, nếu không thì giữ nguyên toàn bộ phiếu chờ đối soát.
- Cấp phát tự động B03 thay quy tắc giờ nhận của luồng thủ công. Sau khi Admin duyệt và khóa serial, KTV có thể nhận sớm hoặc muộn. Lịch dự kiến dùng để kiểm tra xung đột giữa các chuyến. Giờ nhận thực tế do máy chủ ghi khi xuất kho lần đầu. Vẫn chặn khi còn chuyến chưa về, phiếu thay đổi hoặc thiết bị chưa đủ điều kiện.
- Với luồng thủ công cũ, phiếu số lượng và phiếu serial là hai lần duyệt riêng. Kho phải đủ cho phạm vi chính và spare đề nghị; phiếu được duyệt toàn bộ. Spare cần lý do và chỉ dùng cùng SKU, còn tốt, chưa sử dụng và đã cấp đúng chuyến. Chỉ cấp serial sau khi đến khung giờ nhận tại HQ. Mỗi lần về HQ cập nhật theo serial đã bàn giao và tình trạng thực tế; thiết bị hỏng hoặc thiếu không tăng tồn khả dụng.
- MF01-UC-015. Chỉ số hình học v1 do Backend tính từ ranh giới AE và polygon xác nhận cùng phạm vi. So sánh theo cạnh không yêu cầu cùng số đỉnh, thứ tự bắt đầu hoặc chiều đi. Nguồn MANUAL/GPS được bảo toàn. Không tự dịch chuyển tọa độ. Quy tắc v1 giữ nguyên cho lịch sử. V2 thay thế so sánh tuyệt đối khi đủ dữ liệu. VERIFIED khi Hausdorff ≤ 3 m, chênh diện tích tuyệt đối ≤ 5% và không thay đổi phạm vi thuê. Vượt ngưỡng cho DIFFERENT, phải đo lại đạt hoặc giải trình riêng từng phạm vi trước khi gửi báo cáo. Trên 5 m cảnh báo sai lệch lớn. Không dùng IoU để phân loại hoặc tự đặt ChangesAgreedScope. Hai lần đo trùng nhau không chứng minh GPS chính xác tuyệt đối.

- KTV được giao hoặc Admin xem lại ảnh đến nơi theo đúng chuyến và nhiệm vụ ngay sau xác nhận. Xem ảnh không đổi thời gian, trạng thái, phiên bản hoặc minh chứng.
- Admin hoặc KTV đang được giao có thể đọc gợi ý quay lại qua GET field-work. Chỉ trả `suggested` với giờ đã được duyệt khi job đang chờ chuyến bổ sung, báo cáo chưa hoàn thành hiện hành đã duyệt, chuyến thật đã xác nhận về HQ, kho đủ, tuyến đi/về tính được và lịch KTV còn phù hợp. Trường hợp khác trả `needsScheduling`, giờ null và lý do. GET không tạo chuyến, giữ tồn/KTV, thay đổi báo cáo hoặc gửi thông báo; khi chốt chuyến có bảng thiếu, Backend khóa các loại thiết bị còn thiếu và kiểm lại tồn trong giao dịch. Nếu lượng khả dụng không đủ hoặc lịch KTV vừa xung đột, trả 409, không thêm chuyến hay gửi thông báo.
- B9.5 lưu PDF quyết toán chuyển cây và xác nhận của FarmOwner. B9.6 lưu phiếu xác nhận thuê bổ sung theo phiên bản chính thức. Cả hai truy xuất được từ hợp đồng điện tử gốc và giữ nguyên bản đã ký. Ý nghĩa chữ ký/phụ lục pháp lý ở B9.6 cần quyết định nghiệp vụ riêng nếu sau này yêu cầu.

Xem [Bước 20 trong luồng MF01](MF01_BUSINESS_WORKFLOWS.md#buoc-20).

### B9.11 · Lịch thực địa và từ chối báo phí thuê bổ sung

- Mỗi nhân viên chỉ nhận một công tác thực địa trong ngày theo `Asia/Ho_Chi_Minh`, kể cả hai khung giờ không trùng. Khảo sát online nằm ngoài giới hạn này. Kiểm tra lại dưới khóa nhân viên khi ghi lịch và trước khi khởi hành. Chuyến qua ngày tiếp tục giữ trạng thái bận đến mốc về HQ thực tế.
- Khi chuyến KTV chưa về sang ngày mới, Admin nhận thông báo web riêng cho từng lịch đã đặt bị ảnh hưởng từ ngày hiện tại trở đi. Lịch, người phụ trách và trạng thái di chuyển tiếp tục do người có quyền xác nhận.
- FarmOwner có thể từ chối báo phí dự kiến B9.6 đã đối chiếu phiên bản. Giữ quyết định và lý do nếu có. Kho chỉ nhả hold tạm khi không có giao dịch hoặc PayOS đã xác nhận chưa thu tiền và link không còn hiệu lực. Hồ sơ khi đó đóng `Cancelled`. Nếu đã thu hoặc chưa rõ, giữ `Exception` và báo Admin đối soát. Quyết định từ chối không phát sinh quyền thuê, công tác hoặc giao dịch mới.


## Ground Collection execution mode (2026-12-09)

Ground collection is an explicit mission mode, never inferred from an unavailable
UAV. Default/legacy missions remain UAV_FLIGHT and retain all flight guards.
Ground collection uses the existing assigned Pi UAV_GATEWAY rental entitlement,
current Farm/Zone sensor registrations and per-channel operational entitlement;
it neither assigns nor controls an aircraft. Existing FarmOwner creation and
Admin monitoring permissions remain unchanged.

Main flow: the owner selects Farm, optional Zone, gateway and sensor targets,
then schedules; Pi durably downloads the current revision; a device-authenticated
ground/start transaction checks the download, time window and current rights;
Pi collects only assigned targets; immutable sync ACKs persist readings and actual
attempts; Pi drains its local outbox before complete; backend reconciles every
target and recorded batch, then records COMPLETED for all-success or FAILED for
any FAILED/TIMEOUT/SKIPPED result. Empty buffers are SKIPPED, not successful reads.
No flight readiness, launch consent, takeoff, waypoint or landing evidence exists
in this mode, and human manual completion cannot bypass device evidence.

Alternatives/recovery: edits invalidate downloaded revision; stale revisions are
409 and must be downloaded again. Before/after the schedule, start is denied.
Revoked registration/rental stops new reads; buffered data is retained and only
accepted under the existing sync authority. A lost start/complete response is
reconciled using device state and idempotent same-revision retries. Terminal
completion retries do not re-run rental checks. Known rejected sync batches block
completion; the gateway must also enforce that no unknown local data remains.
Partial failure preserves all accepted readings and attempts and completes
reconciliation as FAILED, never disguising unsuccessful targets as collected.
No-new-data SKIPPED is a failed mission under the all-target-success policy.

The detailed wire contract, timing bounds and downgrade guard are specified in
`docs/api/API.md` under Ground collection missions. This mode adds no MF01 rental
workflow and does not change its entitlement rules or historical snapshots.

### Supplement checkout collision handling (2026-12-10)

Service and rent supplement checkout preserve existing contracts and guards. Reservation retries only SQLSTATE 23505 on IX_payos_transactions_OrderCode (initial attempt plus at most three retries), inside the existing transaction and before PayOS. Other failures propagate; pending links and reconciliation behavior remain unchanged. No schema or API change. See the detailed flow and exceptions in docs/business/MF01_BUSINESS_WORKFLOWS.md, section Supplement checkout OrderCode collision recovery. Runtime verification is recorded in docs/development/CI.md.


### ESP8266 bootstrap export
Admin được export credential của node đã có rental/installation/registration hợp lệ; server kiểm lại quyền collection tại mỗi GET/PUT. Copy không tạo/rotate khóa. Pi là nguồn Device Secret và Provisioning Secret, ba credential phải độc lập. Bản publish tối đa 24 giờ; missing/stale/không giải mã được phải chặn, không thay bằng dữ liệu mẫu. Backend mã hóa kho, response no-store; web chỉ giữ secret trong dialog. Identity đã lưu trên ESP không được đổi qua portal. Xem luồng và ngoại lệ trong [MF01](MF01_BUSINESS_WORKFLOWS.md#one-click-esp8266-bootstrap--implemented-hardware-unverified).

### Ngừng bán CropFlex

AE lập báo cáo thuê theo SKU, số lượng, Zone và kỳ thuê. Admin duyệt phương án và dùng luồng đặt cọc hiện có. Báo cáo cũ chờ duyệt có gói phải được trả để AE gửi lại. Với phương án cũ chưa phát hành giao dịch, Admin dùng luồng điều chỉnh thuê. Đối soát và hoàn tất giao dịch đã phát hành theo số tiền gốc. FarmOwner từ chối báo giá mở Zone dự kiến có gói để Admin lập lại hoặc tạo và xác nhận báo giá chính thức mới sau nghiệm thu. Quyền đã mua và dữ liệu hợp đồng đã ký tiếp tục có hiệu lực theo hồ sơ gốc. Chuyển đổi cây tính phí thiết bị và công tác theo báo giá. Hạn mức cũ được sử dụng nếu Zone có quyền hợp lệ. MF02 và MF03 tiếp tục dùng các quy trình kiểm tra thiết bị theo công việc thực tế.

Admin xác nhận điều khoản mới bằng cách lưu một phiên bản. Bản nháp sao chép điều khoản hiện hành. Mỗi phiên bản có một hoặc nhiều điều có tiêu đề và nội dung, đánh số liên tục từ Điều 1. Bảng tiến độ dùng số liệu chốt trên từng hợp đồng. Phát hành mới cần xác nhận cấu hình Bên A và phiên bản điều khoản hợp lệ. Mã số thuế do Admin cung cấp và là trường bắt buộc. Mã 0000000000 chỉ được dùng khi hệ thống chạy ở chế độ demo. Bảng điều khoản lưu nguyên nội dung từng điều vào cột text, giới hạn nhập 32.000 ký tự. Phần xác nhận ghi nhận phiên bản và SHA-256 của PDF đã phát hành. Giữ cọc khi hủy do quá hạn đợt hai chỉ khi đã đối soát chưa thu, bản đã ký và phiên bản tương ứng cùng xác định rõ chính sách. Nội dung thiếu, ngoại lệ hoặc mâu thuẫn cần rà soát tài chính, không tự hoàn tiền. Dấu mô phỏng trên hợp đồng được lưu cùng bản phát hành và chuyển sang chứng từ xác nhận/phụ lục mới. Đối với mở Zone, nếu báo giá dự kiến ghim bản cũ thì báo giá chính thức mới dùng phiên bản sạch đã duyệt, với số tiền thuê tính theo kỳ mở Zone. FarmOwner xác nhận phiên bản và hash của báo giá chính thức trước khi tạo đơn mới. Giao dịch đã phát hành được đối soát theo bản gốc. PDF, SHA-256, xác nhận, điều khoản cũ và quyền lợi đã phát sinh tiếp tục dùng dữ liệu đã chốt.

### Installation bootstrap scope
KTV đang được phân công được đọc bootstrap chỉ cho ESP8266 được cấp cho chính job IN_PROGRESS và chuyến đang lắp đặt. Mapping serial/Node/Zone/Pi và snapshot phải hiện hành, Pi publish theo job, TTL 24 giờ. Quyền này không cấp sensor management, operational collection, activation hoặc acceptance. Owner/AE và KTV khác bị từ chối. Export Administrator vận hành giữ nguyên guard. Chi tiết tiền điều kiện, ngoại lệ và tác động dữ liệu trong mục Thiết lập ESP8266 của MF01.

### Managed setup intent
Chỉ KTV được phân công đang lắp đặt được xác nhận intent thiết lập. Identity IoT từ serial đã xác nhận không đồng nghĩa enrollment thành công. Pi sở hữu credential managed bền vững và chỉ gửi qua HTTPS bootstrap; Copy không rotate. Thay assignment làm intent cũ hết hiệu lực. Reconcile recheck hash dưới job lock; APPLIED phải khớp revision/identity/capability hiện hành. Installation setup lease không cấp operational collection. Xem DEVICE_SETUP_WORKFLOW để biết giới hạn kiểm thử mặt đất trong Development và Testing.

## Master Phase 2 · Bàn giao vật lý

Lượt giữ kho của phương án vẫn là nguồn cấp thiết bị chính. MF01 bước 13–14 thay yêu cầu duyệt lại lượng chính bằng tự cấp đối với lần cấp đầu theo phương án đã duyệt, đúng toàn bộ lượng giữ Confirmed, không có dự phòng và chưa có lịch sử phiếu. Dự phòng, thay đổi phạm vi và yêu cầu đã bị trả vẫn phải qua Admin. Duyệt lượng chưa chuyển thiết bị sang Issued. Kiểm tra mã khi chọn chỉ có giá trị tham khảo cho tới khi khóa serial và kiểm lại lúc xuất. Danh sách loại trừ cả serial MF03 đang giữ. Khi về trụ sở chỉ trả tốt các dòng đã kiểm tra và đủ điều kiện. Thiếu thiết bị giữ nguyên trách nhiệm, không mở khả dụng. Mọi trường hợp vẫn cần Admin đối chiếu và xác nhận bàn giao trước khi chuyển sẵn sàng di chuyển.

### MF01 · Điều hướng năm bước

[Ma trận nhiệm vụ và ngoại lệ](MF01_BUSINESS_WORKFLOWS.md#master-mf01) áp dụng cho giao diện từ Master Phase 3. Chỉ báo tiến độ và hàng chờ là dữ liệu đọc. Các quyết định vẫn kiểm tra quyền, phiên bản, phạm vi, tồn kho và bằng chứng tại lệnh hiện hành. Có thể về trụ sở khi chờ nghiệm thu. Xác nhận về, duyệt báo cáo, đồng ý nghiệm thu và kích hoạt thuê là các sự kiện riêng.

## MF01-UC-016 · Phạm vi thiết lập mặt đất

Thay thế yêu cầu ghép trước khi cấu hình đối với lắp mới. Pi vẫn có vai trò UAV_GATEWAY. Xác nhận serial chính không cấp quyền thuê, quyền thu dữ liệu thương mại hoặc quyền bay. Phiên bản mặt đất chỉ có hiệu lực với Pi chưa ghép, đúng Farm, đúng KTV và công việc đang lắp đặt. Ghép UAV làm phiên bản này hết hiệu lực. Không chuyển ACK sang phiên bản bay. Lên lịch và tải nhiệm vụ bay cần đúng UAV đang hoạt động gắn với Pi.

### MF01 — Phạm vi kiểm thử IoT mặt đất

Theo [MF01-UC-016](MF01_BUSINESS_WORKFLOWS.md), mỗi Pi chỉ có một phiên mở. Chỉ RUNNING với quyền online hiện hành được thu mẫu. Phiên mất hiệu lực khi thay đổi phạm vi, registration, phần cứng hoặc ghép UAV. Receipt chứng minh đã lưu bản ghi, không chứng minh cảm biến đạt. Không đưa bằng chứng thử vào số liệu vận hành.

**MF01 2.1 (Development và Testing)**. Quy tắc chỉ dành cho Testing đã được thay thế. Chỉ hai môi trường này mở API kiểm thử IoT mặt đất theo công việc cho KTV và Pi. Ngoại lệ trước kích hoạt chỉ áp dụng cho bootstrap và provisioning theo hồ sơ lắp mới hợp lệ trong MF01-UC-016. Tái kiểm tra khi tải và ACK. Thu hồi khi mất phạm vi. Không cấp quyền thuê, đồng bộ vận hành hoặc bay. Chỉ phiên chưa niêm phong chiếm khóa Pi và chịu thời hạn thu. Niêm phong không phải nghiệm thu.

**MF01 Giai đoạn 6 (Development và Testing) — Đánh giá cảm biến**

- Backend chốt sau khi kiểm tra lại quyền, phạm vi, phiên bản, hash, ACK và đúng tập receipt không rỗng. Pi không gửi kết luận đạt. Chỉ đánh giá dữ liệu của phiên, từ lúc start đến khi kết thúc thu, đã nhận trước hạn.
- Từng serial dùng bản ghi mới nhất có điểm đo của chính nó trong cùng registration. Ưu tiên measuredAt, sau đó sequence lớn hơn. DHT11 phải có cả nhiệt độ và độ ẩm trong cùng bản ghi. Không ghép kênh giữa mẫu, không thay mẫu mới lỗi bằng mẫu cũ. Đối chiếu cấu hình, driver và kênh đã xác nhận. Mọi kênh phải có giá trị VALID. Giá trị 0 hợp lệ theo schema. Không thêm ngưỡng nông học.
- Chỉ VERIFIED khi tất cả cảm biến đạt. Bất kỳ cảm biến nào không đạt sau khi chốt dẫn tới FAILED với SENSOR_TEST_FAILED. Phiên chưa chốt, bị hủy, mất phạm vi, lỗi hoặc hết hạn không sinh kết quả đạt. Khi phạm vi thay đổi sau khi đã đánh giá, giữ kết quả lịch sử theo snapshot. Thử lại tạo phiên riêng. Kết quả không cấp quyền bay, thu vận hành hoặc nghiệm thu.

### MF01 – Giới hạn dữ liệu mô phỏng

Khi chưa lưu đấu nối hoặc cấu hình nào, Development bật InstallationSimulation__Enabled cho phép dùng thiết bị đã cấp phát để lập báo cáo mẫu. Khi đã có đấu nối hoặc cấu hình, chỉ dùng mẫu theo cấu hình đã lắp. Cần hoàn thiện cấu hình nếu còn thiếu. Tắt Enabled để ngừng tạo và sử dụng mẫu.

Lượt mẫu theo cấu hình chỉ lấy cảm biến và kênh đo đã gắn trong cấu hình của công việc. DHT11 có nhiệt độ và độ ẩm không khí, SOIL_MOISTURE có độ ẩm đất. Không đòi thiết bị kết nối, tín hiệu ACK hoặc bay thật để tạo mẫu. Vẫn đối chiếu thiết bị, Zone và chân đấu nối đã lưu. Cấu hình cũ thiếu SetupSensors chỉ được dùng tạo mẫu nếu sơ đồ đấu nối khớp. Kết quả có nhãn giả lập và không được ghi vào luồng số liệu vận hành.

Development cho phép KTV được phân công tạo số liệu mẫu cho mọi công việc lắp mới đủ điều kiện. Cả hai loại mẫu đều cần InstallationSimulation__AcceptanceEnabled=true để nghiệm thu và tạo liên kết PayOS. Mẫu từ kho còn bắt buộc InstallationSimulation__JobId và InstallationSimulation__PaymentJobId cùng khớp công việc. Mẫu theo cấu hình cũng phải khớp cả hai nếu đã khai báo một trong hai mã. Khi chủ trại đã xác nhận rủi ro và nghiệm thu thành công, hệ thống tự tạo liên kết cho phần còn phải trả. Admin chỉ cấp lại khi có lỗi hoặc hết hạn. Giữ kiểm tra quyền, hợp đồng, đặt cọc, số tiền và đối soát. Lượt mẫu không chứng minh kiểm thử phần cứng và không kích hoạt quyền thuê, kể cả khi đã thu đủ. Các điều kiện bay thật và kiểm thử IoT giữ nguyên. Xem MF01_BUSINESS_WORKFLOWS.md.

## Tái cấp phát bộ thu

Chỉ Admin được xác nhận từng bộ thu đã tháo, kiểm định khả dụng và trả kho trong hồ sơ đã hoàn tất. Lần xác nhận chỉ áp dụng cho lần lắp gần nhất của cùng thiết bị. Không cấp nếu còn liên kết, phân bổ, quyền ngoại tuyến, phiên kiểm thử hoặc nhiệm vụ xung đột. Giữ danh tính và khóa API còn hiệu lực của Pi. Thay điều kiện bắt buộc dùng lại Pi cũ bằng phê duyệt riêng theo từng sê-ri ESP. Mỗi lần cấp lại tạo SensorNode mới. Nếu khác Pi, bắt buộc đối chiếu hồ sơ bảo mật cũ, ghép với Pi đích thuộc công việc, xác nhận đèn và FLASH trên đúng ESP. Không cho sao chép bootstrap cài đặt để chuyển định danh. Lịch sử và số đo cũ vẫn thuộc Farm cũ. Việc xác nhận tại kho không cấp quyền thu thập, bay hoặc nghiệm thu.

## Điều kiện ghép nối Pi

Quyền ManageDevices của FarmAdministrator áp dụng khi xem, tạo, hủy và duyệt phiên ghép nối. Một bộ thu chỉ có một phiên mở. Không tái sử dụng phiên cho sê-ri khác, cho SENSOR_GATEWAY hoặc để thay thế khóa đã cấp. Chỉ duyệt khi Pi báo trong vòng 60 giây và đúng bộ thu đã chọn. Pi chỉ được kích hoạt khóa sau khi Admin duyệt và Pi xác nhận đã lưu. Không cho ghép cùng sê-ri bo mạch đã được duyệt còn hiệu lực với bộ thu khác. Trường hợp khai báo sai phần cứng cần quản trị viên đối soát. Sê-ri do Pi báo không phải bằng chứng xác thực phần cứng. Bảo vệ thẻ nhớ và vé một lần trước khi sử dụng. Ghép nối không cho phép đọc dữ liệu trang trại hay thực hiện chuyến bay.

**Nhận diện tự động trước ghép nối.** Image chung thay yêu cầu chuẩn bị vé riêng trên từng thẻ. Tệp smartfarm-pairing.json còn hiệu lực như phương thức dự phòng. Chữ ký chỉ chứng minh Pi đang giữ khóa riêng. Sê-ri bo mạch do Pi khai báo và khác với sê-ri vật tư. Chỉ Admin đã yêu cầu nhận diện mới có thể xác nhận đúng bo, đúng Gateway và đúng lượt sau khi Pi báo đã phát tín hiệu. Admin phải trực tiếp kiểm tra đèn. Nhập sai hủy mã hiện tại. Không duyệt tự động. Ghép lần đầu không cấp lại khóa. Không thay đổi phân quyền lắp đặt, quản lý kho, thuê, thu thập hoặc bay.

**Ghép lại trên cùng bo.** Thay quy định chặn tuyệt đối đối với bộ thu đã từng có khóa bằng một thao tác riêng của Admin qua Auto Discovery và đèn ACT. Khi đã có lịch sử ghép thành công, chỉ cho phép cùng sê-ri bo, cùng Gateway và cùng sê-ri kho. Với khóa thủ công chưa gắn sê-ri bo, Admin phải kiểm tra vật lý, đối chiếu kho và xác nhận ACT. Không chuyển bo đã ghép sang bộ thu khác. Khóa bị thu hồi vẫn vô hiệu. Chỉ đổi khóa đang dùng sau khi Pi xác nhận đã lưu khóa mới. Thu hồi quyền ngoại tuyến theo cùng quy tắc đổi khóa thủ công. Các lần ghép bị hủy, hết hạn hoặc xung đột không làm mất khóa đang dùng.

**Hiển thị kết quả ghép Pi.** Chỉ báo thành công khi khóa đang hoạt động gắn với phiên đã hoàn tất của đúng bộ thu và sê-ri kho. Khi còn chờ xác nhận hoặc đang nhận diện lại cùng bo, không báo thành công cho lượt mới. Thời điểm dùng khóa gần nhất và tình trạng trực tuyến là thông tin riêng.

**Phản hồi khi ghép Pi.** Thời hạn do máy chủ quyết định. Đồng hồ và kiểm tra định dạng trên web chỉ hỗ trợ nhập liệu. Nhận diện lại yêu cầu một lượt ACT mới. Thử lại khi có lỗi đường truyền chỉ đọc trạng thái, không tự duyệt, gửi lại mã, hủy phiên hay đổi khóa. Khi theo dõi phiên mới, không dùng xác nhận cũ để kết luận đã ghép lại.

### MF01 – Quyền chuyển cấu hình không dây

Chỉ KTV phụ trách công việc đang lắp đặt được chọn board mới và xác nhận so sánh đèn cho đúng serial ESP8266, Farm, Zone và Pi đã phân công. Mã chip chỉ giúp chọn board. Pi cần xác thực, target hiện hành và quyền chuyển một lần từ Backend. Cấu hình đã thay đổi, thiếu quyền, có dấu tái cấp phát hoặc đã đăng ký phần cứng đều chặn truyền lần đầu. Chuyển Pi dùng phiên có xác minh bổ sung theo quy tắc trên. Không đổi quyền quản lý thiết bị, khóa, hợp đồng, điều kiện thu thập hoặc điều kiện bay. Biên nhận lưu không được sử dụng làm kết quả kiểm thử.

## Trạng thái ESP8266 trên từng Pi

Danh sách dựa vào đăng ký, có bằng chứng loại ESP8266 từ hồ sơ phần cứng, cấu hình, báo cáo driver hoặc báo cáo của Pi. `UNKNOWN` khi chưa nhận báo cáo liên lạc. `ONLINE` khi các thiết bị còn hoạt động và lần liên lạc với Pi nằm trong 90 giây vừa qua, nếu đã có báo cáo nhưng không đủ điều kiện thì `OFFLINE`. `REVOKED` chỉ xuất hiện trong lịch sử. Tên thiết bị và địa điểm lấy từ hồ sơ liên quan. Trạng thái không cấp quyền thu dữ liệu, ghép lại, điều khiển UAV hoặc vận hành thương mại.

## MF01 — Xác nhận ESP8266 qua Raspberry Pi khi kiểm thử bay

Thay thế yêu cầu ACK ESP trực tiếp cho kiểm thử bay lắp mới MF01 có SetupSensors qua Pi. Bắt buộc Pi có khóa còn hiệu lực, ACK cụm hiện hành, đăng ký còn hiệu lực, firmware thật và biên nhận APPLIED mới nhất đúng Pi, ESP, node, phiên bản, hash và cấu hình cảm biến v2. Ghép nối, SAVED và số liệu mẫu không đủ để xác nhận đã bay. Cấu hình trực tiếp cũ vẫn cần ACK ESP.

### BE-01 — Liên kết lịch sử hợp đồng

Chỉ ghi nhận mẫu đã sử dụng khi một tài liệu duy nhất còn hiệu lực có PDF khớp SHA-256 và liên kết tới đúng khoản cọc đã xác minh của phương án. Không suy ra phiên bản theo ngày tạo hoặc cấu hình hiện hành. Chỉ gắn chính sách cho mẫu khi mọi tài liệu dùng mẫu đều đủ bằng chứng và các khoản cọc cùng tham chiếu một chính sách. NULL biểu thị chưa xác minh. Không tính lại tiền, thay tài liệu hay thay đổi quyết định giữ cọc.

### BE-02 — Dữ liệu trong mẫu Word

Mẫu lấy thông tin doanh nghiệp và điều khoản từ phiên bản mới nhất, tỷ lệ từ chính sách hiện hành. Mỗi trường có đúng một tag. Năm trường doanh nghiệp là sf_company, sf_address, sf_tax_id, sf_representative và sf_contact. Chỉ sf_deposit_rate cung cấp tỷ lệ từ 0,01% đến 100%, bắt buộc dấu phần trăm, tối đa hai chữ số thập phân. Không lấy số liệu từ sf_terms.

Nội dung sf_terms giữ thứ tự đoạn và văn bản, quy về xuống dòng LF khi đọc. Áp dụng lại quy tắc kiểm tra thông tin doanh nghiệp, ReadForPublication và HasForfeiture. Nếu phiên bản hiện tại có quy định giữ cọc đã được nhận diện, từ chối nội dung mới làm mất nhận diện. Không đổi chính sách hủy hoặc hoàn tiền.

Số phiên bản do Backend quản lý. Khi xuất, đọc và so sánh mẫu Word, loại dòng riêng ghi “Phiên bản điều khoản” kèm số trong phần mở đầu trước Điều đầu tiên. Giữ nguyên mọi câu trong các Điều và tài liệu lịch sử. Khác biệt chỉ ở dòng phiên bản không được coi là thay đổi nghiệp vụ.

### BE-03 — So sánh khi xem trước Word

Chỉ Admin được tải và xem trước mẫu. So sánh năm trường doanh nghiệp, RateBps và nội dung điều khoản theo BE-02. Số Điều và kết quả nhận diện giữ cọc là dữ liệu dẫn xuất. Tệp có SHA-256 khác vẫn có thể trả HasChanges bằng false. Không yêu cầu dữ liệu Bên B.

Mỗi lần xem trước lấy ID điều khoản và ID chính sách cọc hiện hành cùng dữ liệu so sánh trong một truy vấn. Hai ID có thể thay đổi độc lập. Kết quả xem trước không khóa dữ liệu. BE-04 đối chiếu lại cả hai ID và SHA-256 của tệp gửi lại, kiểm tra lại nội dung trước khi ghi và yêu cầu xem trước lại nếu có xung đột.

### BE-04 — Phát hành từ Word

Admin gửi lại đúng tệp đã xem trước và hai ID đã đối chiếu. Backend đọc lại các vùng dữ liệu, kiểm tra SHA-256, xác thực nội dung và giữ nguyên quy tắc nhận diện giữ cọc. So sánh bỏ qua dòng phiên bản cũ và khoảng trắng ở hai đầu nội dung theo cách lưu điều khoản hiện có.

| Chênh lệch so với dữ liệu hiện hành | Điều khoản | Chính sách cọc |
| --- | --- | --- |
| Không có | Không tạo | Không tạo |
| Doanh nghiệp hoặc nội dung, tỷ lệ giữ nguyên | Tạo mới và gắn policy hiện hành | Dùng lại |
| Có đổi tỷ lệ, kể cả khi chỉ đổi tỷ lệ | Tạo mới và gắn policy vừa tạo | Tạo mới với lý do từ 1 đến 500 ký tự sau khi bỏ khoảng trắng hai đầu |

Trong một transaction PostgreSQL READ COMMITTED, lấy khóa advisory độc quyền của policy trước, sau đó khóa bảng rental_terms_versions ở chế độ SHARE ROW EXCLUSIVE. Đọc lại hai ID sau khi lấy đủ khóa. Từ chối bản xem trước cũ kể cả khi dữ liệu mới nhất đã trùng nội dung gửi lên. Khi cần tạo cả hai phiên bản, ghi policy trước rồi ghi điều khoản với cùng Admin và thời điểm. Chỉ commit khi cả hai thành công. Không cập nhật bản lịch sử, PDF, chứng từ, giao dịch hoặc khoản cọc đã chốt. Việc cố định điều khoản khi tạo cọc mới thuộc BE-05.

### BE-05 — Cố định mẫu tại thời điểm xác lập cọc

Duyệt báo cáo có giữ kho và tạo lượt giữ kho cho phương án đã duyệt đều lấy khóa advisory chia sẻ của policy trong transaction. Phát hành Word phải chờ khóa này được nhả. Nếu chưa có mẫu hoặc mẫu mới nhất không gắn đúng policy hiện hành, hủy giao dịch giữ kho và báo xung đột. Ghi ID điều khoản cùng ID policy, tỷ lệ và các số tiền trên khoản cọc. Khi khôi phục, sao chép các giá trị của khoản cọc gốc, kể cả liên kết chưa xác minh.

Hồ sơ chờ phát hành và PDF lấy điều khoản từ khoản cọc của giao dịch đã xác minh. Nếu thiếu liên kết, policy hoặc số tiền không khớp, không cho phát hành. Thu hồi PDF chưa ký không thay đổi mẫu đã chốt. Không tự chuyển hồ sơ lịch sử sang mẫu mới.

### BE-06 — Khởi tạo và tra cứu

Database có policy nhưng chưa có điều khoản cho phép tải mẫu Word với nội dung chuẩn của hệ thống. Admin thay đủ năm ô thông tin doanh nghiệp trong Word. Tỷ lệ ban đầu lấy từ policy hiện hành. Giữ nguyên kiểm tra thông tin, tỷ lệ, nội dung và giữ cọc. Chỉ phát hành thành công mới tạo bản đầu tiên. Trạng thái chưa có bản ghi được biểu diễn bằng 0 ở bước đối chiếu, không ghi ID này vào Database. Lịch sử không lấy tỷ lệ hiện hành để điền cho phiên bản chưa xác minh.

### FE-03 — Kết thúc cấu hình thủ công

Admin quản lý thông tin doanh nghiệp, tỷ lệ và điều khoản tại Mẫu hợp đồng điện tử. Chỉ ghi qua phát hành Word. Ba API ghi độc lập trả 410 kể cả khi Database chưa có mẫu. Các API đọc vẫn phục vụ báo giá, tra cứu mẫu và lịch sử. Không sửa giá dịch vụ, đơn giá thiết bị hoặc hồ sơ đã xác lập khi thay mẫu.

## RS-01 · Quy tắc lịch MF01 thay thế quy tắc cũ trong MF01-UC-030

1. Giờ máy chủ quyết định. Được đi sớm theo từng loại chuyến. Sau mốc dự kiến xuất phát và trước giờ hẹn chỉ cảnh báo trễ. Khi chưa đi và đã tới giờ hẹn, khóa lịch cũ. Kiểm tra toàn bộ ngày hiện trường theo giờ Việt Nam, gồm ngày về HQ và xung đột dịch vụ khác.
2. AE đã được duyệt, đã thanh toán hợp lệ hoặc miễn phí và KTV đang phụ trách được tự chốt thay đổi thời gian sau khi khách đồng ý. Giữ nguyên tuyến, phạm vi, chứng từ và giá. Lịch khảo sát chưa trả phí giữ giới hạn cũ. Từ chối chỉ yêu cầu Admin điều phối. Admin được thay người trước khi khách từ chối.
3. Không dùng việc thay giờ hoặc chuyển KTV trên nhiệm vụ đã nhận để hủy phiếu hay giải phóng serial. Giữ nguyên người xuất kho lịch sử. Người giữ thiết bị vẫn chịu trách nhiệm trong thời gian người mới chờ nhận, từ chối hoặc hết hạn. Khi tiếp nhận thành công chuyển quyền và trách nhiệm cùng giao dịch.
4. Không tự đổi quyền Zone, kết quả kiểm thử hoặc ngày hết hạn. Chặn kế hoạch thuê bổ sung hoặc mở rộng vượt hạn. Chỉ tiếp tục sau khi kiểm tra lại hạn còn hiệu lực. Nhánh chấm dứt kèm xử lý phí chưa có quyết định. Xem MF01-UC-030 và API RS-01 để biết quyền, dữ liệu và bằng chứng.

## RS-01.2 · Áp dụng MF01-UC-031 thay phần tương ứng RS-01

1. Trễ xuất phát tính từ sau giờ đi dự kiến đến trước giờ hẹn. Không bắt buộc Admin xử lý. Đến giờ hẹn mà chưa đi phải hẹn lại trước khi đi. Cảnh báo mới ưu tiên hơn nhãn đã chốt. Cùng công việc có cùng tình trạng, bộ đếm cần xử lý và thao tác phụ thuộc vai trò. Xem bảng năm mã trong API RS-01.2.
2. Mỗi người một chuyến hiện trường trên mỗi ngày Việt Nam bị chiếm. Chuyến qua ngày chỉ làm ảnh hưởng những ngày có căn cứ. Cho lập lại kế hoạch tương lai khi đang đi, giữ khóa xuất phát. Xác nhận chuẩn bị chỉ dùng cho cùng người và nhiệm vụ trong ngày hiện tại. Mặc định tính đủ. Điều phối lịch bị ảnh hưởng dựa trên kế hoạch người thay thế và hạn tiếp nhận còn hiệu lực.
3. Không thay đổi SLA, bảo vệ kho, hiệu lực hợp đồng hay biên nhận. M5 đã trả phí nhưng không gia hạn nằm ngoài phạm vi. Không có quyết định xử lý phí mới.

### MF01 · Điều phối trước khi đi trên FE (MF01-UC-032)

Cùng một lịch dùng tình trạng chính từ máy chủ cho mọi người có quyền xem. Bộ đếm cần xử lý và quyền thao tác phụ thuộc từng tài khoản. Màu và đồng hồ không cấp quyền. Chỉ ghi bằng phiên bản đã xem, không gửi lại lệnh khi xung đột. Giữ nguyên ràng buộc biên nhận, hợp đồng, trách nhiệm kho và serial theo MF01-UC-031.
