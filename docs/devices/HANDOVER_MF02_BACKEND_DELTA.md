# Bàn giao tích hợp MF02

Nhập kho theo [Master Phase 1](../development/SMARTFARM_REFACTOR_PROGRESS.md) chỉ tạo tài sản. SKU, vai trò triển khai và DeviceCode không thay thế ID của Gateway, Node hoặc serial trong phiếu xuất. Đăng ký, cấp cấu hình, ký xác nhận và quyền thu thập vẫn theo quy trình hiện hành.

Tài liệu này mô tả hợp đồng Backend hiện hành và các phần MF02 còn phải triển khai. Xem [đặc tả MF01](../business/MF01_BUSINESS_WORKFLOWS.md) để theo dõi quy trình nghiệp vụ và [quy tắc chung](../business/BUSINESS_RULES.md) để đối chiếu điều kiện áp dụng.

## Nền tảng và phạm vi

- **Thiết kế phần cứng đã thống nhất:** UAV tự lắp, Flight Controller Pixhawk 6C chạy ArduPilot, Raspberry Pi Zero 2 W là UAV Gateway, ESP8266 là Sensor Gateway. Vị trí cất cánh linh hoạt. Vai trò gateway độc lập với nhãn phần cứng.
- **Sai lệch cần xử lý:** Backend còn nhánh kiểm tra Mission theo model Tello trong TelloMissionRules và các điểm gọi. Cần xác định phạm vi tương thích trước khi thay bằng kiểm tra phù hợp với thiết kế Pixhawk/ArduPilot trong B10/MF02.
- **Đã triển khai trong ứng dụng:** quyền theo Farm/Zone và serial, đăng ký quan hệ gateway, nhận cấu hình hiện trường, ACK, InstallationTest và tiếp nhận dữ liệu, phân biệt InstallationTest với Operational, quyền xem dữ liệu lịch sử theo bằng chứng sở hữu.
- **Giới hạn:** Farm rental guard còn đóng. Không suy từ fixture hoặc Raspberry Pi mock rằng UAV và firmware thật đã hoạt động.
- **Roadmap:** B9.4.3 đã kiểm thử PayOS mock và xác minh callback mẫu từ đăng ký webhook. Giao dịch PayOS thật còn chờ người dùng kiểm chứng. B9.7 xử lý gia hạn. B9.8 đã có Backend và màn thu hồi, hoàn kho và [bay kiểm tra sau thu hồi Zone](#b98-mf02-bay-kiem-tra). B10/MF02 xử lý Mission nhiều Zone, lập lịch bay, firmware, phần cứng, video và các tích hợp UAV.

## Đăng ký thiết bị, collection targets và quyền Mission

### Trình tự tích hợp đã triển khai

1. **Admin chuẩn bị SKU và serial.** `San_Pham` lưu DriverCode cho cảm biến, BoardProfile cho Sensor Gateway và phép đo theo catalog Backend. Dropdown và công thức của workbook chỉ hỗ trợ nhập. Backend tự tính danh sách đo và kiểm lại khi preview/xác nhận. `Nhap_Kho_Serial` nhận serial theo SKU, dùng chung metadata SKU. Danh mục, serial kho và quyền thu thập là các đối tượng riêng. Nhập kho tạo tài sản ở `Available`. Node, Gateway, channel và quyền phát sinh qua các bước sau. Xem [UC-006](../business/MF01_BUSINESS_WORKFLOWS.md#uc-006).
2. **KTV lắp đúng serial đã xuất và xác nhận vị trí.** Gắn UAV với UAV Gateway theo đăng ký lắp đặt. Gắn Sensor Gateway theo Zone, đối chiếu BoardProfile, tín hiệu chân và DriverCode của từng sensor. Mỗi serial cảm biến dùng một pin tín hiệu, khai báo đủ channel của driver. Mất cấu hình hoặc cấu hình cũ bị vô hiệu hóa đòi hỏi kiểm tra thông số SKU, lưu phiên bản mới và thu lại ACK. Dữ liệu vị trí và quan hệ thiết bị gắn với hồ sơ lắp đặt.
3. **Gateway dùng credential thiết bị để nhận và ACK.** GET cấu hình hiện trường trả bản còn hiệu lực theo version/hash cho gateway đã đăng ký. Gateway ACK đúng bản đó. ACK chỉ xác nhận đã nhận phiên bản. KTV cần bằng chứng kiểm thử riêng để xác minh kết nối và vận hành, ghi nhận bằng InstallationTest. Mẫu InstallationTest giữ mục đích riêng và lịch sử kiểm thử.
4. **Nghiệm thu và kích hoạt.** KTV nộp báo cáo từ dữ liệu lắp và kết quả kiểm thử, Admin duyệt, FarmOwner nghiệm thu. Backend xác minh số dư đã thanh toán hoặc số dư bằng 0 cùng các điều kiện khác trước khi kích hoạt. Gateway truy vấn `GET /api/device/gateways/{gatewayId}/collection-targets` trong phạm vi có quyền. UAV/UAV Gateway dùng kỳ thuê chung, sensor và channel còn chịu Zone và cấu hình được phép. Dữ liệu mới đủ điều kiện thu thập đi qua luồng Operational. Dữ liệu InstallationTest đã lưu giữ nguyên loại dữ liệu. Xem [UC-021](../business/MF01_BUSINESS_WORKFLOWS.md#uc-021) và [UC-022](../business/MF01_BUSINESS_WORKFLOWS.md#uc-022).
5. **Sửa tại chỗ sau kích hoạt.** Form MF03 dùng hợp đồng đã kích hoạt và serial đang thuê. Backend lưu electronic rental, setup lắp đặt và Zone trên sự cố khi hợp lệ. Sự cố thiết bị offline vẫn tiếp nhận được nếu quyền thuê hợp lệ. Admin giao việc; KTV thực hiện phương án, chủ vườn xác nhận và Admin đóng báo cáo. Serial, quyền, cấu hình, registration, channel và lịch sử đo giữ liên kết hiện có. Quyền báo sự cố không mở quyền Mission hoặc collection targets. Xem [UC-028](../business/MF01_BUSINESS_WORKFLOWS.md#uc-028).

### Bằng chứng và phần bàn giao còn mở

MF03-33 dùng serial và vị trí lắp theo hợp đồng để kiểm tra việc sửa tại chỗ khi nộp và đóng báo cáo. Hai kết quả kiểm tra do KTV nhập. MF02 tiếp tục cung cấp lịch sử của cùng thiết bị. MF03-34 đã triển khai thay serial điện tử và kiểm chứng trên Backend với gateway mô phỏng. Phần cứng thực địa còn `UNVERIFIED`. [Quyền phí và nghiệm thu](../business/MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-33)

MF03-22 cung cấp chứng từ xuất kho theo từng serial của phiếu dịch vụ (`issueMovementId`). Admin dùng chứng từ để truy vết xuất kho. MF03-34 dùng đúng serial và bút toán đó để tạo setup mới, kiểm tại Farm và mở quyền sau duyệt. [Quy trình cấp vật tư](../business/MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-22)

**MF03-34 sau kích hoạt · `IMPLEMENTED`.** MF01/MF03 ghi riêng mốc tháo, lắp và duyệt báo cáo cuối. MF02 dừng thu vận hành mới của serial cũ ngay khi tháo. Trong khoảng chờ, serial mới chỉ nhận cấu hình và gửi `InstallationTest` theo quyền công việc. MF02 ghi ACK và kết quả đạt cho đúng serial, kênh và phiên bản. Quyền vận hành mới mở sau khi chủ hợp đồng xác nhận đúng bản và Admin duyệt cuối, từ mốc duyệt. Grant cũ được đối chiếu theo thời điểm thu đã xác minh. Giữ `measuredAt`, `collectedAt`, `receivedAt` và định danh gốc khi nhận muộn hoặc gửi lại.

**Nghiệm thu MF02/KTV.** Cảm biến có phép kiểm dùng kết quả đúng setup, serial, phiên bản và hash. SKU chưa có phép kiểm dùng biên bản kiểm thực địa do MF02/KTV xác minh. Với cụm có cấu hình, từng gateway di động và cố định phải ACK bản mới. MF02/KTV/QA còn cung cấp phiên bản firmware, log ACK và số đo tại vườn để xác minh thực địa, hạn ACK và ngưỡng riêng theo SKU. Khi mẫu cắt ngang mốc tháo, MF02/KTV cung cấp chứng cứ đối chiếu theo serial, kênh và giờ thu. Admin ghi bằng chứng để duyệt hoặc lý do loại. Chính sách cắt ngang mốc kích hoạt mới còn chờ. MF01/MF03 kiểm phiên bản báo cáo, quyền còn hiệu lực, duyệt lặp và tranh serial. Ca T05 có bộ thời điểm minh họa cho mẫu trước tháo, trong khoảng chờ và sau duyệt. API và PostgreSQL tạm đã kiểm luồng tháo/lắp đến duyệt cuối với gateway mô phỏng qua HTTP. Firmware và phần cứng thật còn `UNVERIFIED`. [Mốc và dữ liệu nghiệm thu MF03-34](../business/MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-34)

- **Bằng chứng lịch sử trên một hồ sơ.** Ca Edge `public-consultation.spec.js` dùng PostgreSQL tạm, PayOS mock, hộp thư giả và bốn thiết bị giả lập. Ca liên kết UAV với UAV Gateway, gán Sensor Gateway và DHT11 theo Zone, kiểm driver, pin, hai channel, version/hash ACK, mẫu InstallationTest và đồng bộ. Sau nghiệm thu và callback số dư mock, ca xác minh chủ vườn đọc được thiết bị, gateway nhận collection targets đúng Zone và sự cố MF03 được đóng sau sửa tại chỗ. Ở lượt MF03-27 (FE `73a1f964`, BE `33d51ffd`), ca tổng dừng ở màn đăng sản phẩm. Ca Edge riêng đã kiểm thao tác trả lịch và chốt chuyến bổ sung qua API thật trên PostgreSQL tạm. [Phạm vi và fixture của lượt này](../business/MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-27)
- **Giới hạn vận hành.** Farm rental guard vẫn áp dụng trên Docker nghiệp vụ. Quyền fixture chỉ có ở môi trường kiểm thử. Webhook đăng ký đã kiểm chứng trên Docker, còn giao dịch PayOS thật, firmware, wiring, cảm biến thực tế, ACK thực tế và chất lượng phép đo chưa được nghiệm thu.
- **Nguồn công việc thay.** Cấu hình và lần kiểm của MF03 có `servicePlanId`, còn mã việc lắp MF01 có thể null. MF02 dùng mã cấu hình, version/hash và executionId từ API. Dữ liệu đến muộn tiếp tục dùng danh tính gốc theo grant. Quy tắc tạm hoãn trước đây đã được thay bằng MF03-34. Xem [trạng thái phát hành](../business/MF01_BUSINESS_WORKFLOWS.md#kiem-chung-b943-b944).

### Quản trị bởi người dùng có quyền quản lý thiết bị

Controller: [`GatewaySensorRegistrationsController.cs`](../../src/FarmMonitoring.Api/Controllers/DeviceIntegration/GatewaySensorRegistrationsController.cs).

- `GET /api/gateways/{uavGatewayId}/sensor-gateways?includeHistory=false` — xem liên kết hiện tại; `includeHistory=true` gồm lịch sử.
- `POST /api/gateways/{uavGatewayId}/sensor-gateways` — đăng ký Sensor Gateway và SensorNode.
- `DELETE /api/gateways/{uavGatewayId}/sensor-gateways/{sensorGatewayId}` — thu hồi đăng ký, không xóa lịch sử.

Các route này yêu cầu policy `ManageDevices`. Đây là API Backend; **chưa có bằng chứng giao diện Frontend mới đã được thêm để gọi chúng**.

### API cho thiết bị

- `GET /api/device/gateways/{gatewayId}/collection-targets` — xác thực credential thiết bị, đối chiếu gateway trong route với identity đã xác thực, rồi trả các target còn đăng ký và đủ entitlement tại thời điểm gọi.
- Raspberry Pi dùng API này để lấy target. Tích hợp nhận và áp dụng cấu hình trên firmware cần xác minh ở B10/MF02.

### Điều kiện thực thi Mission

Logic nằm trong [`MissionRepository.cs`](../../src/FarmMonitoring.Infrastructure/Repositories/Missions/MissionRepository.cs) và dùng `RentalEntitlementService`.

Backend kiểm tra thiết bị cấp Farm, quyền của target theo Zone và thời hạn bao phủ lịch Mission. Mission đã lập lịch được kiểm tra lại khi Gateway lấy Mission; thao tác lập lịch/tải/bắt đầu không được dựa riêng vào việc thiết bị từng có quyền lúc tạo lịch. Nếu Mission chứa một target Zone đã hết hạn hoặc đăng ký đã bị thu hồi, Mission bị từ chối nguyên trạng; Backend không tự cắt target hoặc sửa lịch. Lịch sử Mission và quan hệ đăng ký cũ vẫn được giữ.

Kiểm tra này không thay thế xác minh chuyến bay thực tế. Backend hiện không chứng minh rằng UAV đã bay đúng waypoint hoặc Raspberry Pi đã thu thập đúng SensorNode.


### Schema tích hợp thiết bị

Các migration liên quan đến thiết kế hiện tại:

1. `20261128121000_PreserveGatewayHardwareTypes` — lưu nhãn loại phần cứng Gateway trước khi chuẩn hóa loại Gateway nghiệp vụ.
2. `20261201020200_SeparateGatewayHardwareMetadata` — tách `hardware_model`/`legacy_gateway_type` khỏi `gateway_type` để không trộn loại nghiệp vụ (UAV Gateway/Sensor Gateway) với nhãn phần cứng.
3. `20261202141314_FarmScopedElectronicRentalAssets` — quyền tài sản điện tử cấp Farm.
4. `20261202164520_B2_2_2GatewaySensorRegistrations` và `20261202164857_B2_2_2GatewaySensorRegistrationIndexes` — bảng đăng ký lịch sử và ràng buộc một liên kết active cho mỗi SG/Node.

Các thay đổi trên là migration schema; không tạo tự động các đăng ký SG/Node cũ. Khi triển khai lên môi trường khác, cần backup/quy trình migration bình thường, rồi đăng ký các cặp thiết bị thực tế. Không chạy migration này trực tiếp trên production chỉ dựa vào tài liệu bàn giao.

**Lưu ý cho người tạo migration kế tiếp:** `has-pending-model-changes` đã báo model hiện tại khớp snapshot, nhưng Designer của migration `FarmScopedElectronicRentalAssets` cần được rà lại về `TargetModel` lịch sử trước khi dựa vào nó làm tham chiếu tạo script/rollback. Kiểm tra snapshot cuối không thay thế việc xác nhận từng migration designer cũ.


### Mission nhiều Zone — PENDING IMPLEMENTATION

**Hạn chế hiện tại:** Entity `Mission` mang một `ZoneId`; target Mission và kiểm tra quyền hiện tại được xác nhận trong phạm vi Zone đó. `MissionTests.Zone_scoped_missions_reject_another_farm_or_targets_outside_the_selected_zone` xác nhận target khác Farm hoặc ngoài Zone được chọn bị từ chối. Backend hiện chưa biểu diễn một chuyến bay có target thuộc nhiều Zone trong cùng Farm.

**Lý do cần thay đổi:** Nghiệp vụ UAV đã thống nhất một UAV/UAV Gateway cấp Farm có thể phục vụ nhiều Zone. Khi một Zone hết hạn, Zone còn hạn cần tiếp tục hoạt động; Mission và tuyến bay phải xác định quyền theo từng target/Zone. Mô hình một `ZoneId` không thể mô tả đầy đủ phạm vi Mission này.

**Nghiệp vụ mục tiêu (chưa triển khai):**

- Một Mission có thể phục vụ nhiều Zone trong cùng Farm, nhưng không vượt quyền Farm, hợp đồng chính hoặc phạm vi đã được duyệt/thanh toán.
- Mỗi target phải mang liên kết rõ tới `SensorGateway`, `SensorNode`, `Zone` và Farm; UAV/UAV Gateway tiếp tục được quản lý theo quyền thuê cấp Farm.
- Ba chuyến định kỳ mỗi ngày đã chốt vào 08:00, 12:00 và 16:00 giờ Việt Nam. Bộ lập lịch tự động thuộc B10/MF02 và chưa triển khai. Khi Zone hết hạn, kế hoạch tương lai phải loại target/waypoint hết quyền và sắp xếp tuyến mới trong giới hạn bay an toàn đã xác minh, không làm gián đoạn Zone còn hạn.
- Với chuyến bay mua thêm, toàn bộ phạm vi yêu cầu phải được kiểm tra trước báo giá, thanh toán và thực thi. Không tự ý thu hẹp phạm vi đã thanh toán. Lập lịch và thanh toán thuộc B10.
- Node/Gateway không phản hồi là tình trạng thiết bị/kết nối, không tự thu hồi entitlement. Thiết bị hết hạn thuê phải bị loại khỏi quyền thu thập.

**Các thành phần có thể bị ảnh hưởng khi triển khai:**

- **Backend/domain:** `Mission` và hợp đồng tạo/sửa Mission cần biểu diễn nhiều Zone; validation target phải đối chiếu từng Zone với cùng Farm và registration/entitlement hiện hành. `MissionRepository` và các bước Download, Launch Ready, Launch Consume, Start cần kiểm tra quyền theo toàn bộ target, không chỉ một `ZoneId`.
- **API:** API quản lý Mission, API Mission cho thiết bị/UAV Gateway và DTO response/download có thể cần thay đổi để truyền danh sách Zone cùng quan hệ target–SG–Node–Zone. Cần giữ tương thích hoặc có phiên bản hợp đồng rõ ràng cho firmware đang dùng.
- **Database:** Có khả năng cần chuẩn hóa quan hệ Mission–Zone (ví dụ bảng liên kết) và bổ sung Zone/Farm identity ở target hoặc waypoint. Đây mới là hướng cần khảo sát, không phải quyết định schema; phải xác định migration dữ liệu, lịch sử Mission cũ và rollback trước khi tạo migration.
- **Firmware:** Raspberry Pi cần hiểu Mission nhiều Zone, ánh xạ target với Sensor Gateway/SensorNode, nhận phạm vi tuyến mới và từ chối thực thi khi quyền hiện hành không còn hợp lệ. C++/Python firmware chưa có trong repo Backend này nên thành viên MF02 cần cập nhật hợp đồng và kiểm chứng trên thiết bị thật.
- **Điều hướng/an toàn bay:** B10/MF02 cần xác minh thuật toán waypoint, thời gian bay, pin, vùng cấm hay an toàn khi tái sắp xếp tuyến. Không được tự động bỏ waypoint hoặc đổi phạm vi chuyến đã thanh toán nếu chưa có quy tắc an toàn/nghiệp vụ và kiểm thử tương ứng.

**Đã triển khai:** entitlement Farm/Zone, collection-target API lọc quyền hiện hành, registration UAV Gateway–Sensor Gateway–SensorNode, kiểm tra quyền tại các bước thực thi và kiểm thử Zone hết hạn/Zone còn hạn. Những phần đó là nền tảng, chưa đồng nghĩa Backend đã hỗ trợ Mission nhiều Zone.

**Chưa triển khai:** schema và API Mission nhiều Zone; điều chỉnh/lập lịch tuyến định kỳ; tái tạo waypoint sau hết hạn Zone; báo giá/thanh toán chuyến bay mua thêm; đồng bộ hợp đồng với firmware; offline cache/revocation; và kiểm thử bay/phần cứng. Trạng thái toàn bộ hạng mục này là **PENDING IMPLEMENTATION**.

## Provisioning và cấu hình IoT

Mục này đối chiếu yêu cầu cấu hình/provisioning IoT với Backend source. `IMPLEMENTED` dưới đây có nghĩa là có code Backend (một số phần đã có Integration Test phần mềm); không có nghĩa firmware hoặc thiết bị thật đã được kiểm chứng. Những protocol provisioning và credential chưa có hợp đồng kỹ thuật được giữ ở trạng thái pending.

### Backend API đang có

| API | Request/response và xác thực thực tế | Hành vi Backend hiện có |
|---|---|---|
| `POST /api/gateways/{uavGatewayId}/sensor-gateways` | JWT người dùng theo policy `ManageDevices`; JSON `{ "sensorGatewayId": 12, "sensorNodeId": 34 }`; HTTP 201 với `GatewaySensorRegistrationResponse` gồm registration ID, IDs/codes của Gateway và Node, Farm/Zone, registered/revoked time và actor IDs. | Kiểm tra Gateway roles/active, Sensor Gateway có installation setup được duyệt và đã issue trong Zone của Node, cùng Farm/Zone phù hợp và entitlement hiện hành của UGV, SG, Node; từ chối liên kết active trùng/xung đột. Đây là API quản trị; KTV được nối đăng ký trong luồng field-work bên dưới, không được cấp `ManageDevices`. |
| `GET /api/gateways/{uavGatewayId}/sensor-gateways?includeHistory=false` | JWT người dùng theo `ManageDevices`; `includeHistory=true` trả cả lịch sử; response là danh sách `GatewaySensorRegistrationResponse`. | Đọc quan hệ registration active hoặc lịch sử; đây không phải API cấp cấu hình pin/driver cho thiết bị. |
| `DELETE /api/gateways/{uavGatewayId}/sensor-gateways/{sensorGatewayId}` | JWT người dùng theo `ManageDevices`; response chứa registration đã revoke. | Soft revoke bằng `RevokedAt`/`RevokedByUserId`, không xóa lịch sử. |
| `PUT /api/installation-jobs/{jobId}/field-work/devices/{serialId}` | JWT người dùng với policy `OperationalUser`; job scope xác minh KTV được phân công. Body `FieldSetup`: `expectedRevision`, `kind`, `hardwareCode`, `latitude`, `longitude`, `channels[]` (`measurementCode`, `channelCode`), `functionalCheck`, `notes`; có thể thêm `uavGatewayId` và `sensorGatewayId` cùng nhau khi cấu hình sensor. Thành công HTTP 204. | `serialId` là serial kho thuộc job. Với `kind="sensor"`, Backend tạo/tìm `SensorNode` theo `hardwareCode` và gắn các channel được duyệt; nếu có đủ hai Gateway ID thì KTV ghi registration trong transaction. Kiểm tra role/active, Node đúng Farm/Zone, SG có setup/serial được duyệt và issue trong Zone/job; UGV cũ được reuse trong flow hỗ trợ khi setup thuộc cùng Farm và entitlement Farm còn hạn. |
| `GET /api/device/gateways/{gatewayId}/collection-targets` | Device authentication; cần đúng một `X-Gateway-Code` và một `X-Api-Key`, không có body. HTTP 200 trả `ApiResponse<IReadOnlyList<CollectionTargetResponse>>`, item chỉ có `sensorGatewayId`, `sensorGatewayCode`, `sensorNodeId`, `sensorNodeCode`, `farmId`, `zoneId`. Sai/thiếu credential: 401; route ID khác identity hoặc không có quyền Farm: 403. | Xác minh UGV active và entitlement Farm hiện hành; chỉ trả registration active có roles/active devices, setup SG hợp lệ và entitlement hiện hành của SG/Node. Registration tạo trước activation để phục vụ lắp đặt không tự cấp quyền thu thập chính thức: target chưa đủ entitlement bị loại; UGV không có entitlement Farm thì request bị từ chối. |

**Phân biệt quyền trong thi công và quyền vận hành:** field-work của KTV có thể ghi registration trước khi hợp đồng/Zone được kích hoạt để hoàn tất cấu hình. Registration đó chỉ là liên kết cấu hình; collection-targets chỉ trả target khi quyền Farm/Zone đã hiệu lực. Ngược lại, API quản trị `POST /api/gateways/{uavGatewayId}/sensor-gateways` gọi `RequireCurrentRightsAsync`, nên chỉ tạo registration chính thức khi các entitlement liên quan đang hợp lệ.

Tham chiếu implementation: `GatewaySensorRegistrationsController`, `GatewaySensorRegistrationService`, `GatewaySensorRegistrationRepository`, `DeviceAuthenticationHandler`, `InstallationFieldController`, `InstallationFieldContracts.FieldSetup` và `InstallationFieldRepository.Devices`.

### Đối chiếu luồng lắp đặt/provisioning mục tiêu

| Hạng mục | Trạng thái | Căn cứ/giới hạn |
|---|---|---|
| KTV cấu hình Node và channel từ công việc/serial đã cấp | **IMPLEMENTED (Backend)** | Field-work API nhận stock `serialId`, vị trí, `hardwareCode`, danh sách measurement/channel và functional check. `channels` phải khớp measurement list đã duyệt cho dòng thiết bị. |
| KTV liên kết Sensor Gateway mới với UAV Gateway Farm | **IMPLEMENTED (Backend)** | Hai ID tùy chọn trong field setup; integration Zone Expansion xác minh reuse UGV Farm hợp lệ và từ chối Gateway Farm khác. Đây là ghi registration/authorization record, không gửi cấu hình xuống firmware. |
| Thêm Zone hoặc bổ sung thiết bị mà reuse UGV Farm | **IMPLEMENTED (Backend có điều kiện; Rental Supplement đã có Integration Test)** | Zone Expansion và Rental Supplement kiểm tra cùng Farm, serial hợp lệ và quyền hiện hành trước khi dùng lại UAV Gateway. Phần cứng thuộc phạm vi kiểm chứng B10/MF02. |
| Nhiều cảm biến vật lý sau một Sensor Gateway | **IMPLEMENTED trong cấu hình MF01** | Một Sensor Gateway có một Node đang được đăng ký. Nhiều serial cảm biến có vị trí và kênh riêng trên Node. Một Sensor Gateway có nhiều Node chưa thuộc hợp đồng này. |
| Serial cảm biến, driver, chân GPIO, loại board và xung đột chân | **IMPLEMENTED trong Backend/Frontend MF01** | KTV dùng field-work/connections để lưu cấu hình theo serial. Backend lấy driver và phép đo từ SKU, lấy profile board của Sensor Gateway và kiểm tra chân tương thích, chân đã sử dụng. Kiểm chứng driver và chân trên thiết bị thật thuộc B10/MF02. |
| Nhận cấu hình hiện trường và ACK | **IMPLEMENTED trong Backend** | API installation-configurations trả cấu hình đã lưu theo version/hash. Hai gateway dùng credential hiện có để lấy và ACK đúng phiên bản. ACK xác nhận đã nhận. Việc cấp hoặc đổi credential tại hiện trường và xác minh firmware đã áp dụng cấu hình thuộc B10/MF02. |
| Cấu hình từ website KTV | **IMPLEMENTED** | KTV cấu hình bằng luồng field-work. Bộ ACK xác nhận đã nhận phiên bản; kiểm chứng áp dụng cấu hình trên Pi/ESP thuộc B10/MF02. |
| Raspberry Pi thay danh sách `trusted_nodes` thủ công bằng đồng bộ Backend | **PENDING IMPLEMENTATION / VERIFICATION** | Firmware Python không có trong repo Backend. Không thể xác nhận hiện trạng hoặc cách `trusted_nodes` được nạp từ repo này. |
| ESP8266 cấu hình cảm biến động, ACK/failure và giữ offline buffer | **PENDING IMPLEMENTATION / VERIFICATION** | Firmware C++/ESP8266 không có trong repo Backend; không kết luận cơ chế offline/ACK hiện tại có hay hoạt động. |
| Kiểm thử kết nối và thu thập trên Raspberry Pi/ESP thật | **PENDING VERIFICATION** | Chưa có bằng chứng kiểm thử phần cứng. Integration tests chỉ xác minh API, persistence và quyền bằng TestServer/PostgreSQL tạm. |

### Việc cần thành viên IoT tiếp tục chốt

1. Xác định Sensor Gateway là một SensorNode nhiều channel hay cần một Gateway ánh xạ nhiều SensorNode/cảm biến; cập nhật data model và unique constraint nếu cần để hỗ trợ nhiều cảm biến vật lý.
2. Tích hợp firmware với API cấu hình và ACK hiện có. Chốt riêng việc cấp, đổi hoặc thu hồi credential tại hiện trường, chống replay, lưu secret và cách báo lỗi khi thiết bị không áp dụng được cấu hình.
3. Chốt cơ chế Pi đồng bộ allowlist/registration, cache khi mất mạng, xử lý revoke/entitlement đổi hạn và không làm gián đoạn SG khác còn quyền. `collection-targets` không được dùng như cấu hình đầy đủ hoặc nguồn cấp credential.
4. Chốt ESP provisioning và xác nhận áp dụng; kiểm tra loại board, driver, pin conflict, timeout, cấu hình lỗi, retry/idempotency và hành vi sau reboot.
5. Xác nhận Frontend KTV gửi đúng serial/measurement/channel/Gateway IDs; chứng minh trên UI và thiết bị, không suy ra từ việc API Backend tồn tại.
6. Chạy Integration Tests cho các ca liệt kê ở yêu cầu MF02 (lắp lần đầu, thêm sensor vào SG, thêm SG vào Zone, Zone Expansion reuse UGV, Farm khác, hết hạn từng Zone, offline, cấu hình không tương thích và retry), rồi kiểm thử end-to-end trên đúng branch/commit firmware và phần cứng thật.

Các mục provisioning/protocol/credential, cấu hình động và đồng bộ offline chưa chốt kỹ thuật được đánh dấu **PENDING IMPLEMENTATION** hoặc **PENDING VERIFICATION** như bảng trên. Mục Mission nhiều Zone ở trên vẫn giữ nguyên trạng thái **PENDING IMPLEMENTATION**.


### Luồng Operational Sync sau triển khai

`POST /api/device/gateways/{gatewayId}/sync` giữ nguyên request. Thiết bị gửi `batchKey`, `missionId` tùy chọn, `records[]` gồm NodeCode, ChannelCode, source key, value, `measuredAt`, `collectedAt`, quality; collection results chỉ đi kèm Mission; unresolved là payload thô cấp Node. Device Authentication cần `X-Gateway-Code` và `X-Api-Key`; gateway identity phải khớp route.

`SyncService.SynchronizeAsync` khóa/kiểm tra UAV Gateway active, rồi lấy danh sách target bằng `GatewaySensorRegistrationService.AuthorizedTargetsAsync`. Service này xác minh entitlement Farm của UAV Gateway (hỗ trợ MF01 `ElectronicRentalFarmSerial` và legacy assignments), sau đó giữ lại các liên kết active UAV Gateway → Sensor Gateway → SensorNode có thiết bị đúng loại, lắp đặt hợp lệ và quyền thuê còn hạn. Mỗi reading được đối chiếu target Farm/Zone, target Mission khi có Mission, trạng thái Node/Channel và entitlement riêng `SensorChannel` qua `IRentalEntitlementService.AuthorizeAsync`. Legacy MF02 ánh xạ quyền Channel theo SensorNode trong hợp đồng legacy; MF01 dùng binding channel đã cài đặt và thời hạn Zone.

Record hợp lệ được lưu `Purpose=Operational`, `InstallationJobId=null`. Request không cho client tự chọn TEST. Mỗi item trả `ACCEPTED`, `DUPLICATE` hoặc `REJECTED`; một channel/Node không được phép không làm mất record khác đủ quyền. Không có Mission vẫn phải đủ entitlement Farm và registration target. Có Mission, quyền Mission/target được cộng thêm, không thay thế quyền channel. UGV không có quyền Farm là HTTP 403; không có target hợp lệ thì các record bị từ chối theo item. Batch key giống payload trả response đã lưu; payload khác cùng batch key trả HTTP 409. Source key của record TEST/legacy không được nhận lại thành Operational.

Collection targets hiện trả Node-level target, không trả danh sách SensorChannel, driver, GPIO hay credential. `POST/GET/DELETE /api/gateways/{uavGatewayId}/sensor-gateways` là API quản trị registration; `GET /api/device/gateways/{gatewayId}/collection-targets` là API thiết bị lấy target. Không có API cấp secret hay provisioning firmware mới trong mục này.

### Tách purpose và giữ quy trình nghiệm thu

Model `SensorReading` có enum `SensorReadingPurpose` (`Operational`, `InstallationTest`) và `InstallationJobId`. Migration `20261202225054_B2231SensorReadingPurpose` thêm `purpose` nullable, `installation_job_id` nullable FK `installation_jobs` với RESTRICT, constraint cho phép legacy `(NULL,NULL)`, Operational chỉ với job NULL, InstallationTest bắt buộc job, và hai index purpose/channel/time, job/channel/time. Migration **không backfill** và không đổi/xóa record cũ; legacy NULL được giữ không phân loại.

Backend tự đặt purpose từ quyền đã xác minh. Operational dashboards/history/latest/comparison/crop support/alerts/Mission transfer/sensor reports chỉ lọc `Purpose=Operational`. Field-work (`InstallationFieldRepository.DevicesAsync`), report snapshot (`Reports`) và customer/admin acceptance chỉ đọc TEST thuộc đúng job; acceptance chỉ tính measurement nhận và đo trước `InstallationReport.CreatedAt`, nên số đo đến sau không thay đổi bằng chứng của report đã duyệt. Activation không chạy phép chuyển purpose. Các API HTTP, UI nghiệm thu và quy trình KTV → Admin → khách hàng → thanh toán → kích hoạt không được xây lại ở bước này.

Trong B9.4.3, màn chi tiết cảm biến của FarmOwner từng lỗi khi render liên kết đến nhiệm vụ vì thiếu import `Link`. Frontend đã bổ sung import để FarmOwner mở được lịch sử cảm biến sau khi dữ liệu đồng bộ. Fixture Edge dùng UAV Gateway, Sensor Gateway đã đăng ký và hợp đồng hiệu lực trong PostgreSQL tạm để kiểm tra luồng này.

InstallationTest trước kích hoạt đã có luồng quyền theo công việc và lần thử. KTV chuẩn bị lần thử trên cấu hình đã ACK; UAV Gateway được chỉ định dùng credential thiết bị để poll và gửi sự kiện theo attempt và execution ID. Backend kiểm tra gateway, snapshot cấu hình và trạng thái lần thử trước khi nhận dữ liệu. Quyền này tách khỏi offline grant của Mission vận hành và không mở quyền ghi Operational. Tích hợp Pi/ESP thật tiếp tục kiểm chứng ở B10/MF02.


## Thu thập offline, xác minh thời gian và phục hồi mất nguồn

### Mục tiêu và giới hạn audit

Sync trực tuyến kiểm tra quyền khi nhận. Đối với dữ liệu thu thập offline cần upload trễ, Backend dùng Backend-issued time anchor, Mission/launch-bound offline grant, per-record elapsed-time proof và kiểm tra quyền tại thời điểm thu thập. Mỗi record giữ riêng `MeasuredAt` (cảm biến đo), `CollectedAt` (Gateway nhận/thu thập) và `ReceivedAt` (Backend nhận). Không dùng giờ cất cánh, giờ đồng bộ Wi-Fi hoặc giờ upload làm thời gian chung cho các cảm biến.

Source Backend hiện có thể kiểm tra và mô phỏng contract. Không tìm thấy source firmware Raspberry Pi/Python hoặc ESP8266/C++ trong checkout hiện tại; do đó không xác nhận SQLite/outbox, save-before-ACK, NTP/monotonic clock, restart, power-loss recovery hoặc bất kỳ hành vi phần cứng nào. Không sửa firmware và không tuyên bố phần cứng đã chạy.

### Luồng Backend đã triển khai

1. Khi online, UAV Gateway dùng credential hiện có xin signed time anchor gắn gateway và `BootSessionId` (token sống 2 phút).
2. Trước phiên thu thập, Gateway xin offline grant cho Mission đang SCHEDULED và đúng owner-approved launch session. Backend yêu cầu UAV Gateway active, Mission còn trong cửa sổ, target có registration hiện hành; mỗi channel phải có quyền hiện hành cho UAV Gateway, Sensor Gateway, SensorNode và SensorChannel.
3. Grant đóng băng phạm vi từng channel (Farm/Zone/Sensor Gateway/Node/Channel/Registration, `ValidFrom`/`ValidUntil`), Mission `PlanRevision` và `LaunchSession`. Scope không sửa sau khi ký; thu hồi registration được ghi riêng. Thời hạn mỗi scope bị chặn bởi lịch Mission, entitlement và tối đa 24 giờ.
4. Khi offline, thiết bị phải dùng monotonic elapsed của đúng boot session, đóng proof theo record và lưu bền vững trước khi ACK upstream. Bước lưu bền vững/ACK này là yêu cầu firmware, chưa được xác minh.
5. Khi có mạng, thiết bị gửi từng record qua Sync hiện có cùng offline evidence. Backend tính lại `CollectedAt`, kiểm tra proof, grant, scope, registration, quyền tại thời điểm thu thập, sai số thời gian và trạng thái Mission. Record hợp lệ được ghi Operational; record lỗi chỉ bị từ chối riêng, không chặn Zone khác trong batch.
6. Record được thu thập hợp lệ trước expiry/revocation có thể được upload sau đó; record thu thập sau thời điểm hết quyền/thu hồi bị từ chối. Thu hồi credential vô hiệu hóa grant từ thời điểm thu hồi. Không có grant không cho phép bypass bằng timestamp client.

### API contract thực tế

Các endpoint thiết bị dùng authentication hiện có: `X-Gateway-Code` và `X-Api-Key`; route gateway phải khớp gateway trong credential. Response theo envelope `ApiResponse<T>`.

| Method và endpoint | Request/thành công | Từ chối chính |
|---|---|---|
| `POST /api/device/gateways/{gatewayId}/time-anchor` | `{ "bootSessionId": "<non-empty-guid>" }`; 200 trả `data.anchorToken`, `anchorId`, `gatewayId`, `bootSessionId`, server receive/send UTC, expiry (2 phút). | 400 body/session sai; 401 credential sai; 403 route/gateway mismatch hoặc Gateway không active UAV. |
| `POST /api/device/gateways/{gatewayId}/offline-grants` | `{ "missionId": 123, "timeAnchorToken": "<anchorToken>" }`; 201 trả `grantToken`, `proofKey`, IDs, anchor UTC, `issuedAt`, `expiresAt`, `planRevision`, `launchSession`, và `channels[]` với sensor IDs/codes, Farm/Zone, registration, `validFrom`/`validUntil`. | 401/403 auth/scope; 404 Mission; 409 scope grant đã tồn tại khác; 422 không đủ Mission/launch/registration/entitlement. Không có grant cho pending channel. |
| `GET /api/device/gateways/{gatewayId}/offline-grants/{grantId}` | Không body; 200 trả lại cùng grant và key để phục hồi sau restart. | 401 credential sai; 403 gateway khác; 404 grant không tồn tại. Grant đã revoked vẫn có thể đọc lại nhưng proof upload bị kiểm tra theo revoke time. |
| `POST /api/device/gateways/{gatewayId}/sync` | API/batch key hiện có; mỗi `records[]` có thể kèm `offlineEvidence:{bootSessionId,timeAnchorId,grantToken,elapsedMilliseconds,observedRoundTripMilliseconds,proof}`. `measuredAt`, `collectedAt` và `sourceRecordKey` là dữ liệu record hiện có. | HTTP 200 vẫn có thể chứa item REJECTED; firmware bắt buộc đọc `records[].status`/error từng item. Sai batch payload reuse có 409. HTTP success không đồng nghĩa mọi record đã đồng bộ. |

Các mã item offline gồm `INVALID_GRANT_SIGNATURE`, `GRANT_NOT_FOUND`, `GRANT_SCOPE_MISMATCH`, `INVALID_MONOTONIC_EVIDENCE`, `BOOT_SESSION_OR_ANCHOR_MISMATCH`, `CHANNEL_OUTSIDE_GRANT`, `COLLECTED_AT_DOES_NOT_MATCH_ANCHOR`, `COLLECTION_TIME_OUTSIDE_GRANT`, `INVALID_RECORD_PROOF`, `GRANT_REVOKED_BEFORE_COLLECTION`, `REGISTRATION_REVOKED_BEFORE_COLLECTION`, `REGISTRATION_NOT_VALID_AT_COLLECTION`, `GATEWAY_INACTIVE`, `MISSION_SCOPE_CHANGED`, `RENTAL_NOT_VALID_AT_COLLECTION`. Upload thiếu/không hợp lệ evidence không được chuyển thành Operational offline record.

Ví dụ shape thực tế (giá trị opaque/IDs rút gọn để dễ đọc):

```json
{
  "batchKey": "<stable-batch-guid>",
  "missionId": 123,
  "records": [{
    "sensorNodeCode": "NODE-A1",
    "channelCode": "temperature",
    "sourceRecordKey": "NODE-A1-420",
    "value": 30.1,
    "measuredAt": "2026-12-10T10:02:58.000000Z",
    "collectedAt": "2026-12-10T10:03:02.250000Z",
    "qualityStatus": "GOOD",
    "offlineEvidence": {
      "bootSessionId": "<grant-boot-session-guid>",
      "timeAnchorId": "<grant-anchor-guid>",
      "grantToken": "<signed-grant-token>",
      "elapsedMilliseconds": 483250,
      "observedRoundTripMilliseconds": 900,
      "proof": "<base64url-hmac-sha256>"
    }
  }],
  "collectionResults": []
}
```

Response envelope keeps the current Sync shape: `data:{batchKey,accepted,duplicates,rejected,records:[{index,sourceRecordKey,status,error}],collectionResults,unresolvedRecords}`. `ACCEPTED` confirms persistence; exact retry may return the cached prior status; `DUPLICATE` confirms same accepted source record; `REJECTED` must remain queued/quarantined by device policy until IoT decides retry/diagnostics. MF03-34 extends this response for verified records whose clock interval straddles removal of their original MF01 serial. A stored pending record returns `ACCEPTED` with `disposition: PENDING_TIME_REVIEW`. Exact batch replay follows the existing cache rules. A new batch with the same record can return `DUPLICATE` with `PENDING_TIME_REVIEW` or `EXCLUDED_AFTER_REVIEW`, or no disposition after approval. API/PostgreSQL integration covers removal with a shared registration and with registration revoked at removal, replay after both decisions and independent revocation. The field removal timestamp is seeded on the original setup. Firmware compatibility remains `UNVERIFIED`.

Canonical proof hiện tại là HMAC-SHA256: các trường theo thứ tự `MF02-OFFLINE-PROOF-V1`, GrantId GUID `N`, GatewayId, MissionId, BootSessionId GUID `N`, elapsed milliseconds, observed RTT milliseconds, SensorNodeCode, ChannelCode, SourceRecordKey, Value invariant `G29`, MeasuredAt UTC `yyyy-MM-dd'T'HH:mm:ss.ffffff'Z'`. Mỗi trường UTF-8 được base64url bỏ padding, nối bằng `|`, ký bằng `proofKey` đã dẫn xuất per grant. Backend so `CollectedAt` được gửi với anchor UTC + elapsed trong 1 microsecond; observed RTT cho uncertainty tối thiểu 100 ms, giới hạn RTT 1–30,000 ms; toàn khoảng sai số phải nằm trong scope và không quá 5 giây tương lai. `observedRoundTripMilliseconds` do Gateway báo rồi ký, Backend không đo độc lập RTT gốc; uncertainty là consistency bound chứ không phải đảm bảo sai số đồng hồ được attestation. Backend kiểm chứng thời gian CollectedAt; không attestation độc lập đồng hồ `MeasuredAt` của sensor. Đây là kiểm tra toàn vẹn/tính nhất quán phần mềm, không phải secure clock hay hardware attestation. Nếu firmware/OS có thể bị sửa, monotonic elapsed/boot ID/HMAC không chống được giả mạo tuyệt đối.

Online Sync không đổi contract bắt buộc; timestamp bình thường vẫn được gắn `CLIENT_REPORTED`. Offline accepted reading lưu `OfflineGrantId`, elapsed, uncertainty, `OFFLINE_GRANT_HMAC` và hash proof; giữ nguyên MeasuredAt/CollectedAt, server gán ReceivedAt. Retry đúng batch trả response cache; cùng source record ở batch khác là DUPLICATE nếu nội dung/evidence khớp; cùng key nhưng nội dung khác bị reject. Hiện Mission model vẫn một Zone; không bao gồm multi-Zone Mission.

### Schema và file Backend

Migration `20261203073605_B2232OfflineSyncGrant` tạo `offline_collection_grants` và bổ sung nullable metadata cho `sensor_readings`; migration chỉ thay schema, không backfill/xóa/ghi lại data. EF snapshot cập nhật cùng model. Chưa apply migration vào database ứng dụng.

Các thành phần chính: `GatewayOfflineSyncController`; `OfflineCollectionService` và contracts; `OfflineSyncCryptography`; `OfflineCollectionGrant` và EF configuration; repository grant/registration/credential revocation; SyncService/SyncContracts; SensorReading projection/repository; DI; migration/snapshot; integration test `OfflineSyncTests`. Chi tiết model ở `docs/architecture/DATABASE.md`, routes/proof contract ở `docs/api/API.md`, chính sách ở `docs/business/BUSINESS_RULES.md`.

### Công việc Trọng / IoT bắt buộc

**Raspberry Pi / UAV Gateway — IOT IMPLEMENTATION REQUIRED:**

1. Trước bay khi có Internet, gọi time-anchor rồi offline-grants, xác thực credential và lưu token/key/scope/session cần thiết an toàn. Không bắt đầu Operational collection nếu chưa có grant/anchor hợp lệ.
2. Khi offline, tạo/duy trì BootSessionId; đo elapsed bằng monotonic clock của boot session, không tái sử dụng elapsed của boot cũ. Không thu Operational mới sau restart khi chưa có time anchor/grant hợp lệ.
3. Với mỗi record, giữ thời gian đo ESP8266 nếu có nguồn đáng tin cậy; gắn chất lượng/độ tin cậy thời gian. Ghi riêng thời điểm Pi nhận. Tạo proof đúng canonical contract.
4. Persist record + metadata + outbox transactionally (SQLite/WAL nếu audit thấy phù hợp); chỉ ACK Sensor Gateway sau commit thành công. Không chỉ giữ RAM và không chờ cuối chuyến bay mới ghi.
5. Sau restart, phục hồi nguyên record/outbox/SourceRecordKey/timestamp/proof; không sinh ID mới hay sửa giờ. Có Internet thì gọi grant recovery khi cần, retry batch theo idempotency và chỉ đánh dấu xong khi item ACCEPTED/DUPLICATE hợp lệ; REJECTED tiếp tục được xử lý, không xóa nhầm.
6. Kiểm tra bảo vệ credential/key, dung lượng, tính bền của thẻ nhớ và hành vi mất nguồn; không cam kết chống hỏng vật lý storage.

**ESP8266 / Sensor Gateway — IOT IMPLEMENTATION REQUIRED:** nhận diện đúng SensorNode/Channel; dùng SourceRecordKey ổn định; giữ timestamp đo thực nếu có căn cứ hoặc đánh dấu chưa xác minh; giữ queue đến ACK hợp lệ; không tạo timestamp giả; phân biệt sensor MeasuredAt với Pi CollectedAt.

### HARDWARE VERIFICATION REQUIRED — checklist Trọng

- Nhiều cảm biến ở nhiều thời điểm; không Internet trong chuyến bay; đối chiếu thời gian với đồng hồ tham chiếu và đo drift.
- Thu xong, tắt/bật; mất nguồn giữa thu; thay pin rồi có Internet; thay pin nhưng chưa Internet; xác nhận record đã commit phục hồi nguyên vẹn, record chưa commit không bị bịa.
- Kiểm tra SQLite/outbox, ACK chỉ sau durable commit, retry nhiều lần, không trùng, không đổi timestamp, xử lý response từng item.
- Upload trước/sau thời điểm Zone hết hạn; xác nhận record trước expiry hợp lệ được nhận sau expiry, record sau expiry bị từ chối, Zone khác còn hạn vẫn hoạt động.
- Kiểm tra restart không dùng monotonic clock boot cũ; không thu mới khi không có anchor/grant đáng tin cậy.


## Quyền sở hữu và truy cập dữ liệu lịch sử

### Nghiệp vụ và quyết định đã triển khai

- Tách **quyền thu thập Operational** khỏi **quyền đọc lịch sử**. Sync chỉ ghi Operational sau khi Backend xác minh entitlement tại thời điểm thu thập. Hợp đồng/Zone hết hạn không xóa số đo và không tự chặn đọc số đo đã thu hợp lệ; FarmOwner còn được gán vào Farm có thể xem lịch sử của mình mà không cần hợp đồng vẫn Active.
- Historical ownership do Backend quyết định và lưu bất biến cùng `SensorReading`; payload online không nhận Owner/Farm/Zone do gateway khai báo. Snapshot gồm Farm, Zone, Owner, SensorNode, serial/channel, contract/setup/serial IDs, nguồn entitlement, khoảng hiệu lực và các timestamp/bằng chứng Sync đã có.
- Query history/latest/report/comparison lọc theo snapshot thay cho vị trí hiện tại của node/channel. Thay đổi registration, chuyển Zone/Farm, thu hồi hoặc dùng lại serial/channel không chuyển dữ liệu cũ sang khách hàng mới. Chủ mới chỉ xem record thuộc snapshot của mình.
- Quyền lịch sử vẫn bị thu hồi khi Farm membership của người dùng bị gỡ. Quyền đọc không cấp quyền chỉnh sửa thiết bị, tạo Mission hoặc thu thập mới. Zone comparison kiểm tra toàn bộ Zone được yêu cầu; không cho truy vấn hỗn hợp để lách quyền.
- Expiry, rental supplement và Zone expansion được đánh giá theo entitlement đã xác minh cho từng record. Zone hết hạn vẫn giữ history; Zone còn hạn vẫn hoạt động độc lập. Thời gian trống giữa hai kỳ entitlement không tự được bao phủ.
- Offline Sync dùng entitlement/serial snapshot đã lưu trong grant và proof được xác minh tại `CollectedAt`, không dùng `ReceivedAt`, vị trí node hoặc registration hiện tại để gán quyền. Thu trước expiry/revoke rồi upload muộn có thể được chấp nhận nếu grant, proof, scope, registration và entitlement hợp lệ; thu sau thời điểm hết quyền bị từ chối. Retry giữ nguyên provenance/idempotency.
- Thay thế thiết bị không biến record serial/node cũ thành thiết bị mới. Snapshot cho phép đọc lịch sử cũ; full lifecycle thay thế/gia hạn/chấm dứt hợp đồng vẫn ngoài B2.2.4.

### API contract và schema thực tế

- Không thêm route, request property hoặc response property. Các API đọc hiện có tiếp tục dùng contract cũ: `GET /api/sensor-readings`, `/api/sensor-channels/{id}/history`, `/api/sensor-nodes/{id}/latest`, `/api/zones/compare`, `/api/reports/sensor-data`, `/api/reports/alerts`, `/api/alerts`, dashboard và crop-support evidence routes.
- FarmOwner chỉ nhận `Purpose=Operational` với `HistoricalOwnerId` khớp và membership Farm còn hiệu lực. `FarmId`, `ZoneId`, `SensorNodeId`, channel grouping/search và alert/report scope được đối chiếu theo snapshot. Không còn yêu cầu rental đang Active chỉ để đọc history.
- Admin có thể kiểm tra `Operational` legacy thiếu provenance bằng quan hệ hiện tại. Legacy `Purpose=NULL` vẫn được giữ nhưng không được quảng bá thành Operational; khách hàng không được thấy record chưa xác định ownership. Không backfill/xóa dữ liệu trong phần này.
- Migration `20261203122022_B224HistoricalSensorOwnershipSnapshots` thêm nullable historical fields và index cho `sensor_readings`, historical scope fields/index cho `alerts`, cùng `offline_collection_grants.entitlement_snapshot_json` mặc định `[]`. Không thêm FK cascade từ snapshot tới các hàng có thể thay đổi/xóa. Migration là additive, không backfill/rewrite; chưa apply vào application database. Grant cũ có snapshot rỗng không được tự suy diễn quyền lịch sử.
- Chi tiết route xem `docs/api/API.md`; schema/migration xem `docs/architecture/DATABASE.md`; nghiệp vụ xem `docs/business/BUSINESS_RULES.md`.


## Vị trí, kết nối và InstallationTest

### Xác nhận vị trí hiện trường

- **IMPLEMENTED** — `GET /api/installation-jobs/{jobId}/field-work` trả lớp điểm AE bất biến trong `surveyGeometry.proposedDevicePoints` và dữ liệu lắp đặt theo serial trong `devices`. Mỗi điểm mang `key`, `proposalLineId`, `name`, `sku`, `equipmentScope`, `zoneId` và tọa độ nếu có. `devices` trả `proposedPointKey`, tọa độ thực tế, GPS gốc, lý do, `positionConfirmed`, `confirmedByUserId` và `confirmedAt`. Frontend vẽ ranh giới khảo sát/thực tế và hai lớp điểm, có bộ lọc Toàn Farm/từng Zone.
- **IMPLEMENTED** — `PUT /api/installation-jobs/{jobId}/field-work/devices/{serialId}` xác nhận serial đã xuất theo công việc. Backend đòi khóa điểm đúng dòng SKU và phạm vi khi phương án có điểm. Tọa độ thực tế phải trong ranh giới đã xác nhận. GPS gốc lưu riêng, sai khác với GPS gốc hoặc điểm AE cần lý do. Khi dùng spare đúng SKU, lỗi giữ khóa điểm để chuyển sang serial mới; setup cũ được giữ lịch sử. Hồ sơ legacy chưa có điểm vẫn tiếp tục cấu hình.
- **Fixture cũ** dùng điểm hạ cánh và `proposedPointKey`. MF01 hiện xác nhận cặp di động bằng `confirmFarm` như phần dưới. Không gửi tọa độ giả.
- **PENDING** — Kiểm chứng liên kết UAV ↔ UAV Gateway ↔ Sensor Gateway ↔ Sensor Node, ghi InstallationTest và thử bay trên phần cứng thật ở B10/MF02. Mission nhiều Zone chưa triển khai; luồng kích hoạt có thiết bị cấp Farm vẫn chịu guard. Các serial cảm biến cùng Node giữ vị trí riêng trong hiện trường. Công bố tọa độ Node dùng vị trí Sensor Gateway theo quy tắc dưới đây.

### Kết nối và nhận cấu hình hiện trường MF01

- **KTV** dùng Bearer JWT trên `/api/installation-jobs/{jobId}/field-work/connections`. GET trả thiết bị đã xác nhận, các cấu hình còn hiệu lực và quyền chỉnh sửa. PUT `/assign-uav` nhận `expectedRevision`, `uavSerialId` và `uavGatewaySerialId`. Hai ID là ID dòng serial xuất kho, không phải ID IoT. Backend dùng `Gateways.UavId` và lịch sử tài sản như API quản trị hiện có, nhưng kiểm quyền theo công việc. Thiết bị cấp Farm vẫn chỉ cấu hình trong fixture; xác nhận gắn vật lý không phải bằng chứng kết nối UAV.
- PUT `/sensor-gateways/{serialId}` nhận `expectedRevision`, `uavGatewaySerialId` và `sensors: [{serialId, signalPin?, channels: [{measurementCode, channelCode}]}]`. Một UAV Gateway phục vụ nhiều Sensor Gateway trong Farm. Một Sensor Gateway giữ một Node còn hiệu lực trong `gateway_sensor_registrations`. Mỗi sensor serial có setup vị trí riêng và các binding channel riêng. Với bổ sung hoặc mở rộng Zone, UAV Gateway cũ chỉ được dùng lại khi cùng Farm, có serial lắp đặt hợp lệ và entitlement hiện hành của hợp đồng.
- Lưu vị trí cảm biến qua PUT `/field-work/devices/{serialId}` với `kind: "sensor"`, `hardwareCode: null`, `channels: []` và `functionalCheck: false`, sau đó cấu hình Node, chân và kênh từ màn kết nối. Backend lấy `driverCode` và phép đo từ SKU cảm biến, `sensorBoardCode` từ SKU Sensor Gateway. Mỗi serial có tối đa một `signalPin` cho tất cả kênh. `wiringValidated` cho biết cấu hình đã khớp catalog Backend. SKU legacy chưa có driver giữ phép đo cũ và lưu kênh với `signalPin: null`. Màn KTV chỉ thao tác với serial, chân và mã kênh.
- **Thiết bị** dùng credential hiện có qua header `X-Gateway-Code` và `X-Api-Key`, với GET `/api/device/installation-configurations`. Kết quả gồm `id`, `jobId`, `version`, `hash`, thời điểm lưu và cấu hình gồm Farm/Zone, serial gateway/thiết bị, NodeCode, tọa độ Sensor Gateway, vị trí sensor, chức năng đo và mã kênh. Chỉ hai gateway trong registration đọc được cấu hình còn hiệu lực trong chuyến đang lắp. PUT từ KTV tạo phiên bản mới khi đổi nội dung; phiên bản trước và ACK được giữ lịch sử.
- POST `/api/device/installation-configurations/{id}/acknowledge` nhận `{version, hash}` qua cùng device credential. Backend chỉ ghi thời điểm báo nhận của gateway gọi khi phiên bản còn hiệu lực. Gửi lại cùng phiên bản là idempotent. Phiên bản mới bắt đầu với hai thời điểm ACK null. Bộ ACK này xác nhận **đã nhận phiên bản**, không xác nhận driver, wiring, dữ liệu đọc được hoặc kết nối vật lý. Firmware Raspberry Pi và ESP8266 vẫn cần tích hợp luồng nhận và trả ACK thật. Backend chưa nhận bằng chứng áp dụng driver/chân và không sinh ACK giả.
- **Vị trí và quyền.** Kích hoạt thuê ban đầu và mở rộng Zone công bố tọa độ Node từ setup Sensor Gateway đã nghiệm thu trong cùng Zone, thông qua registration hiện hành. Thiết bị dùng tọa độ riêng theo serial. Legacy chưa có registration giữ cách lấy điểm thống nhất của các setup, hoặc giữ tọa độ Node hiện tại nếu các điểm khác nhau. `collection-targets` chỉ trả Node cho thiết bị đã có quyền Operational. Cổng Farm hiện chỉ bật trong fixture và lưu cấu hình hay ACK đều giữ cổng quyền thu thập hiện có.

### Catalog driver và chân hiện trường

Màn KTV gửi danh sách `{serialId, signalPin?}` tới PUT `/field-work/connections/sensor-gateways/{serialId}`. Khi bỏ trường `channels`, Backend lấy phép đo từ SKU và driver, dùng lại mã từ binding hiện có hoặc phiên bản cũ của serial trên cùng Sensor Gateway, rồi mới sinh mã mới. Mã mới có dạng `mf01-<id dòng serial xuất kho>-<mã phép đo>`. Phép đo legacy ngoài catalog dùng hậu tố SHA-256 ổn định của mã phép đo đã chuẩn hóa. Client cũ có thể gửi `channels` rõ ràng theo hợp đồng hiện hành. Dữ liệu đọc cấu hình vẫn chứa serial, driver, một chân tín hiệu trên mỗi cảm biến và từng cặp `measurementCode/channelCode`.

Đổi chân hoặc lưu lại cùng cấu hình không đổi mã kênh. Serial xuất kho thay thế nhận định danh mới nếu chưa có binding tương ứng. Các kênh lịch sử vẫn thuộc Node và hồ sơ cũ. DHT11 có hai mã kênh cho hai phép đo cùng một chân. Một đầu dò đất dùng A0 và một mã kênh. Version/hash tiếp tục bao gồm payload đã chuẩn hóa sau khi sinh kênh. ACK và quyền thu thập dùng hành vi hiện hành. Firmware vẫn cần áp dụng ánh xạ này khi xử lý dữ liệu thật.

Đọc catalog qua GET `/api/installations/hardware-catalog`. Backend quản lý driver và profile board theo SKU. Profile `NODEMCU_V2_ESP12E` dựa trên target NodeMCU 1.0 / ESP-12E `nodemcuv2_physical` trong branch `origin/ESP6288`. Mã PCB, revision, sơ đồ chia áp ADC và module cảm biến của thiết bị thực tế cần được xác nhận tại lab.

| Driver | Tín hiệu | Chân dùng trong phương án | Kênh đo |
| --- | --- | --- | --- |
| `DHT11` | Digital | D1/GPIO5, D2/GPIO4, D5/GPIO14, D6/GPIO12, D7/GPIO13 | `air_temperature` và `air_humidity` dùng chung chân của một DHT11 |
| `SOIL_MOISTURE` | Analog AO | A0, một cảm biến trên mỗi ESP8266 | `soil_moisture` |

Danh sách Digital là các chân được chọn cho phương án, loại các chân boot strap, UART, flash và GPIO16. ADC trên chip ESP8266 có dải đầu vào 0–1,0 V. Dải tại đầu A0 của board phụ thuộc mạch chia áp của chính board. Đối chiếu schematic hoặc đo dải AO của module với A0 của board cụ thể trước khi đấu. Đo hai mốc khô và ướt với đất, nguồn và module thực tế. Các giá trị `800/350` trong source là mặc định thử nghiệm. Catalog giữ mã phép đo, chưa có phép chuyển giá trị ADC sang phần trăm đã được xác minh.

**Đối chiếu source chỉ đọc.** ESP8266 tại `19a489e60838bc2f5a999d25c95b4ccf4038b6f4` dùng một đối tượng DHT11 cố định trên D2/GPIO4 và đọc thô `analogRead(A0)`. Tài liệu recovery ghi nhận DHT có số đo trong lượt thử, còn độ ẩm đất chưa cho kết quả hợp lệ. Raspberry Pi tại `755dd16600a4381165b6451f329c2e2f3d117da2` đọc `temperature`, `humidity` và `soilMoisture` ở dạng phẳng, theo danh sách `trusted_nodes`. Chưa có xử lý cấu hình động nhiều DHT11, mã driver theo SKU, phiên bản/hash hoặc xác nhận áp dụng trong hai source đối chiếu.

**Việc cần làm trong firmware MF02.** Raspberry Pi và ESP8266 tích hợp nhận cấu hình qua phạm vi credential/registration đã có, đối chiếu định danh và `version/hash`, lưu và trả ACK nhận theo API. Cần chốt cơ chế phân phối từ UAV Gateway đến Sensor Gateway, lưu bền vững phiên bản đã nhận, kiểm tra board và chân trước khi áp dụng, xử lý phiên bản cũ và lỗi khi thay cấu hình. ESP8266 cần quản lý mỗi DHT11 theo một GPIO với hai giá trị đo, ánh xạ kết quả theo `channelCode`, giữ một A0 và sử dụng dữ liệu hiệu chuẩn thực tế. Raspberry Pi cần giữ nguyên định danh serial/kênh và thời điểm thu trong quá trình chuyển dữ liệu. Tín hiệu xác nhận đã áp dụng và kết quả đọc được cần thiết kế riêng, rồi kiểm tra trên đúng board, ADC/module, Raspberry Pi và UAV trước khi báo thành công. Backend hiện có ACK nhận phiên bản và kiểm tra tương thích theo catalog. Khi Admin đổi profile hoặc driver, phiên bản liên quan mất hiệu lực nhận và KTV phải lưu lại để sinh phiên bản mới.
### Đánh giá dữ liệu theo lần kiểm thử

Slice 2 bổ sung quy tắc lifecycle nội bộ. Chuẩn bị, xác nhận bắt đầu bay và xác nhận kết thúc bay là ba bước riêng. Xác nhận kết thúc mới tạo yêu cầu đồng bộ tự động số 0. Đồng bộ thất bại mới cho phép KTV yêu cầu đồng bộ lại, tối đa ba lần trong cùng lần bay. Mỗi yêu cầu có ID riêng, trạng thái và thời điểm. Gửi lại cùng ID không dùng thêm lượt. Kết quả đã đóng do hết lượt không được mở lại bằng thông báo muộn.

Tích hợp hiện hành được mô tả ở các mục deadline và API bên dưới. KTV chỉ yêu cầu đồng bộ lại sau khi Backend ghi nhận thất bại. Raspberry Pi cần cung cấp định danh mẫu chung cho các phép đo của cùng một DHT11 và giữ dữ liệu chưa được xác nhận trong outbox.

- Hiện trạng tiếp nhận. Sync và offline grant hiện hành dành cho Mission Operational. Schema số đo đã có `purpose` và `installation_job_id`, nhưng chưa có định danh lần thử để phân biệt thử lại trong cùng công việc. Bộ lọc lịch sử Operational giữ nguyên.
- Slice đánh giá nội bộ. `InstallationTestEvaluation` nhận phạm vi lần thử và snapshot các kênh cần kiểm tra theo serial, Zone và Sensor Gateway. Chỉ dùng số đo đúng lần, đúng kênh và trong cửa sổ đo của lần đó. DHT11 phải có đủ phép đo trên cùng một mẫu do tầng tích hợp xác minh. Khi dữ liệu chưa đủ và kết quả chưa đóng, trạng thái vẫn là chờ dữ liệu. Bộ đánh giá giữ giá trị gốc, không quy đổi tín hiệu đất và không suy diễn chất lượng vật lý.
- Phần còn thiếu. Chưa có lifecycle lưu từng lần, định danh mẫu được xác minh qua grant/sync, quyền ghi dữ liệu kiểm thử trước activation, xử lý và báo cáo theo từng lần, hay màn KTV/Admin dành cho kết quả kiểm thử. Chưa có API mới và chưa có thay đổi schema. Dữ liệu của lần cũ cần giữ association với chính lần đó khi đồng bộ muộn. Cần chốt tín hiệu kết thúc đồng bộ và cách đóng lần còn thiếu dữ liệu trước khi gắn bộ đánh giá vào báo cáo hoàn thành.
- Pixhawk, Home Point, waypoint và firmware nằm ở phần tích hợp tiếp theo. Unit test chỉ dùng dữ liệu fixture và không xác nhận kết nối hoặc chuyến bay vật lý.

### Deadline đồng bộ đã xác nhận

- Yêu cầu đang chờ Raspberry Pi bắt đầu chưa có deadline. Có thể hướng dẫn KTV kiểm tra Wi-Fi hoặc hotspot trong trạng thái này. Backend chưa đủ căn cứ kết luận Raspberry Pi mất Internet.
- Khi nhận xác nhận bắt đầu hợp lệ, Backend tính và lưu deadline, mặc định **120 giây**. Thời gian chờ kết nối không tính vào deadline. Xác nhận bắt đầu lặp và dữ liệu từng phần không gia hạn deadline. Hoàn tất tại hoặc sau deadline không thể đổi yêu cầu thành thành công.
- Tầng lưu trữ dùng `installation_test_attempts` với mã thực thi, số thứ tự theo công việc, các mốc bay, snapshot JSON, lịch sử đồng bộ JSON, deadline hiện hành và kết quả. Cập nhật trạng thái dùng khóa dòng PostgreSQL để nhất quán giữa worker hết hạn và cập nhật kết quả. Worker quét deadline mỗi 5 giây.
- Giữ tối đa ba yêu cầu đồng bộ lại do KTV tạo. Lần tự động không dùng lượt. Yêu cầu đang chờ không tự sinh thêm lượt. Raspberry Pi vẫn cần xác thực đúng gateway, định danh lần thử và yêu cầu, gửi biên nhận cùng định danh mẫu, và giữ outbox đến khi được xác nhận. Chưa xác nhận trên thiết bị thật.

### API KTV và Raspberry Pi

Snapshot kênh trả thêm `deviceName` và `unit` khi có metadata phù hợp. Kênh độ ẩm đất giữ đơn vị trống cho đến khi xác minh ý nghĩa giá trị từ firmware. Thay đổi hiển thị này không yêu cầu Raspberry Pi gửi thêm trường hoặc sửa logic đồng bộ.

- KTV được phân công chuẩn bị trên toàn bộ các Zone của hồ sơ lắp đặt ban đầu. Snapshot chỉ nhận cấu hình hiện hành có dây chân hợp lệ và đủ ACK, chứa phiên bản/hash, vị trí và serial, Node, kênh cùng gateway. Hiện một lần bay gắn với một UAV Gateway và có thể có nhiều Sensor Gateway ở nhiều Zone. Công việc mở rộng/bổ sung chưa sử dụng thử toàn Farm vì snapshot của công việc đó chỉ bao phủ phần bổ sung.
- Raspberry Pi dùng credential gateway để poll `GET /api/device/installation-tests` và gửi sự kiện qua `POST /api/device/installation-tests/{attemptId}/events`. Khi mất Internet, giữ mốc bay và mẫu gốc trong outbox rồi gửi theo đúng thứ tự khi kết nối lại. Tín hiệu bay đến từ UAV Gateway được xác thực. Cần MF02 nối tín hiệu này với bằng chứng của thiết bị bay thực tế. Payload và lỗi thực tế ghi trong `docs/api/API.md`.
- Gửi lại dữ liệu chưa nhận biên nhận theo đúng execution, request và sensor snapshot. Không đổi mã bản ghi khi gửi lại. Khi hoàn tất, gửi tập ID biên nhận của cả lần bay, bao gồm dữ liệu đã được nhận trước lần retry. Hệ thống đánh giá bằng dữ liệu đã ghi nhận và không chuyển dữ liệu sang Operational. Không dùng Mission thương mại, offline grant Operational hay quota khách hàng cho contract này.
- `InstallationTest:SyncTimeoutSeconds` cấu hình thời lượng, mặc định 120 giây từ `sync-start`. KTV yêu cầu tối đa ba lượt retry. Yêu cầu chờ gateway bắt đầu chưa có deadline. Lưu cấu hình mới và thay thiết bị bị chặn trong các trạng thái chuẩn bị, đang bay và đang đồng bộ.
- Giao diện KTV có lịch sử theo lần bay, trạng thái chờ kết nối, deadline, retry và kết quả theo Zone, Sensor Gateway và serial. Backend giữ cổng báo cáo hoàn thành của hồ sơ đã tham gia test đến slice báo cáo. Home Point, waypoint, MAVLink, firmware và kiểm chứng phần cứng tiếp tục nằm ngoài slice.

## Wi-Fi Provisioning and Internet Connectivity

**Trạng thái** — Yêu cầu handover để MF02 nghiên cứu, triển khai và kiểm chứng trên Raspberry Pi Zero 2 W gắn trên UAV.

### Mục tiêu và lựa chọn phần mềm

KTV và FarmOwner tự cấu hình Internet bằng trình duyệt trên điện thoại. Thao tác thực hiện khi Raspberry Pi vẫn gắn trên UAV, không cần màn hình, bàn phím, chuột, terminal, sửa source hoặc nhờ lập trình viên mỗi khi đổi mạng.

Ưu tiên phần mềm mã nguồn mở có trang cấu hình Wi-Fi qua trình duyệt. MF02 tự chọn và kiểm chứng tương thích với hệ điều hành, NetworkManager và kiến trúc IoT hiện tại. Chỉ phát triển thêm phần mà giải pháp có sẵn chưa đáp ứng. Việc chọn thư viện cụ thể phụ thuộc kết quả kiểm chứng.

### Luồng cấu hình và bàn giao

1. Raspberry Pi cung cấp mạng Wi-Fi nội bộ và trang cấu hình truy cập được bằng trình duyệt khi chưa có Internet. KTV hoặc FarmOwner kết nối điện thoại vào mạng nội bộ và mở trang.
2. Người dùng nhập tên mạng và mật khẩu. Raspberry Pi lưu cấu hình, tự kết nối khi mạng khả dụng và cho phép thêm, sửa, xóa nhiều mạng đã lưu.
3. Kiểm chứng trường hợp dùng chính điện thoại vừa cấu hình để phát hotspot sau đó. Nếu kết nối thất bại, người dùng phải có cách vào lại trang nội bộ để sửa hoặc chọn mạng khác.
4. KTV có thể dùng hotspot của mình khi lắp đặt. Sau bàn giao, FarmOwner có thể thêm hotspot Samsung và iPhone, rồi tự cập nhật khi đổi điện thoại hoặc đổi mật khẩu.

### Thu thập dữ liệu và bảo mật

- Kiểm chứng chuyển đổi giữa Wi-Fi nội bộ để giao tiếp với Sensor Gateway ESP8266 và mạng Internet để giao tiếp, đồng bộ với Backend. Ưu tiên dùng phần cứng hiện tại. Module 4G và USB Wi-Fi là tùy chọn.
- Chỉ cho phép thay đổi cấu hình mạng khi UAV ở mặt đất và không thực hiện chuyến bay. Việc chuyển mạng phải bảo toàn quá trình thu thập đang thực hiện. Dữ liệu chưa được xác nhận đồng bộ phải lưu an toàn khi mất Internet hoặc chuyển mạng.
- Bảo vệ quyền truy cập trang cấu hình để người lạ không thể đổi mạng. Mật khẩu Wi-Fi chỉ phục vụ kết nối tại thiết bị, không gửi lên Backend SmartFarm, ghi vào log hoặc commit vào repository.
- Có thao tác xóa mạng của KTV khi bàn giao và xóa mạng của khách hàng cũ khi thu hồi UAV.

### Liên quan đến InstallationTest

MF02 cần kiểm chứng thời điểm Raspberry Pi chuyển sang Internet sau chuyến bay, thời điểm bắt đầu đồng bộ, cách báo thành công hoặc thất bại và cách nhận yêu cầu đồng bộ lại từ Backend. Cần kiểm tra riêng tình huống Raspberry Pi mất Internet nên không thể phản hồi, đồng thời đo thời gian chuyển mạng và đồng bộ thực tế. Timeout đồng bộ vẫn chờ kết quả kiểm chứng.

Giữ tối đa **3 lượt đồng bộ lại do KTV yêu cầu cho mỗi lần bay thử**. Lần đồng bộ tự động ban đầu không tính vào ba lượt này.

### Sửa chữa, thay serial và kiểm thử lại

- KTV ghi nhận sửa chữa, thay spare hoặc chưa khắc phục theo kết quả đã đồng bộ mới nhất. Nhật ký gắn với attempt và cấu hình gốc. API sự kiện thiết bị giữ nguyên hợp đồng.
- Sửa chữa giữ nguyên serial. Nếu có thay đổi vị trí hoặc đấu nối, KTV xác nhận lại qua MF01. Thay spare giữ lịch sử serial cũ, serial mới và vị trí AE đề xuất. KTV xác nhận lại vị trí và kết nối. Cấu hình mới có version/hash mới và cần ACK từ cả Sensor Gateway và UAV Gateway.
- Lần bay thử mới dùng snapshot toàn Farm mới. Thiết bị gửi version/hash, serial, mã kênh và execution ID tương ứng. Mẫu hay serial cũ không dùng cho lần mới. Dữ liệu kiểm thử giữ riêng với Operational.
- Backend đối chiếu serial đã xử lý với kết quả của lần đồng bộ thành công mới hơn trong Zone tương ứng. Lần đang chuẩn bị, đang bay hoặc đồng bộ thất bại không xác nhận thao tác xử lý. Các trường trạng thái này chỉ phục vụ API dành cho người dùng.
- API cấu hình dành cho KTV trả revision cùng snapshot cấu hình và đánh dấu UAV Gateway có thể chọn. Các trường này không thuộc payload thiết bị. Quy tắc version/hash, ACK và API thiết bị giữ nguyên.
- Deadline, tối đa ba lượt đồng bộ lại và guard Farm giữ nguyên. Kiểm chứng trên thiết bị thật tiếp tục thuộc MF02.

### Báo cáo và nghiệm thu

- Báo cáo lắp đặt lưu snapshot kết quả và lịch sử kiểm thử, cấu hình đã ACK và lịch sử xử lý. Backend đối chiếu lần thử mới nhất với cấu hình hiện tại lúc KTV gửi và Admin duyệt. API thiết bị và hợp đồng version/hash, ACK, retry, deadline giữ nguyên.
- Sau duyệt, API nghiệm thu chỉ trả thiết bị bàn giao và số đo đã kiểm thử theo phiên bản báo cáo. Không trả lịch sử nội bộ, cấu hình, biên nhận hoặc thông tin kho. Quyền thu thập Operational vẫn theo luồng thanh toán và kích hoạt hiện có.


## Giao tiếp UAV và lịch bay

Kiểm chứng tại B10/MF02: kết nối Raspberry Pi với Pixhawk qua giao thức phù hợp, cách lấy Home Point, telemetry và bằng chứng hạ cánh trước khi bắt đầu đồng bộ. Không dùng mốc giờ định kỳ như lệnh tự động cất cánh khi điều kiện an toàn chưa được xác nhận.

## Video và lưu trữ

- Source hiện có: `Infrastructure/Integrations/Media/UavVideoStorage.cs` lưu MP4 trên thư mục riêng `App_Data/uav-videos` theo cấu hình, mặc định tối đa 100 MiB mỗi tệp. `UavServiceService.UploadAsync` lưu kích thước và thời hạn mặc định 30 ngày. `UavServicesController.Playback` cấp URL phát 5 phút qua token bảo vệ, endpoint content kiểm tra lại quyền theo dịch vụ và thời hạn, hỗ trợ HTTP Range. Đây là luồng phát nội dung, chưa thấy tuyến tải tệp riêng. Có xóa tệp khi upload thất bại; chưa thấy worker xóa video hết hạn hoặc quota tổng. Không tìm thấy tích hợp Google Drive trong luồng hiện tại.
- Trong suốt thời hạn thuê hợp lệ, Farm có 3 chuyến thu thập dữ liệu cảm biến mỗi ngày lúc 08:00, 12:00 và 16:00 giờ Việt Nam. Chỉ trong 7 ngày liên tiếp đầu tiên kể từ ngày chính thức kích hoạt thuê Farm, các chuyến này kết hợp quay video tổng quan miễn phí, tối đa 21 video. Ví dụ kích hoạt ngày 10/12 thì hết ngày 16/12 là hết ưu đãi; từ ngày 17/12 các chuyến định kỳ chỉ thu dữ liệu cảm biến.
- Áp dụng một lần theo Farm. Không chọn ngày, không cấp lại theo tháng, Zone, thiết bị, chủ Farm, gia hạn, thuê bổ sung thiết bị, bổ sung Zone hoặc chuyển đổi cây trồng.
- Dịch vụ UAV trả phí duy nhất là mua thêm chuyến bay theo yêu cầu. Không bán riêng quyền quay trong chuyến định kỳ, gói video tháng, ngày video miễn phí bổ sung hoặc nâng cấp trả phí chuyến định kỳ.
- MF02/B10 triển khai Google Drive, xem và tải xuống theo quyền Farm, hiển thị thời hạn và xóa tự động tệp hết hạn. Thời hạn tính từ ngày quay: 30 ngày với video miễn phí và 90 ngày với chuyến bay trả phí. Giữ dữ liệu cảm biến, lịch sử chuyến bay, thanh toán và hồ sơ liên quan khi xóa tệp. Xác định dung lượng, quota và phương thức tích hợp Drive khi triển khai.

<a id="mf02-chuyen-bay-tra-phi"></a>

## Chuyến bay trả phí theo yêu cầu (B10/MF02)

Đây là thiết kế nghiệp vụ bàn giao. API mua chuyến bay, tính giá, thực thi quyền lợi, lập lịch, Drive và kiểm chứng phần cứng thuộc phạm vi MF02. Giữ nguyên các giới hạn phần cứng ở trên.

#### Các hình thức bay

Một dịch vụ mua thêm chuyến bay theo yêu cầu hỗ trợ ba hình thức:

**A. Quay tổng quan Farm**

- Phạm vi là toàn bộ Farm thuộc quyền sử dụng hợp lệ của khách hàng.
- Sử dụng diện tích Farm đã được xác nhận trong hệ thống.
- Tính giá theo diện tích Farm.

**B. Quay theo vùng**

- Khách hàng khoanh vùng cần quay trên bản đồ.
- Backend tính diện tích polygon khách hàng lựa chọn.
- Kiểm tra phạm vi nằm trong khu vực khách hàng có quyền sử dụng hợp lệ.
- Tính giá theo diện tích vùng được chọn.

**C. Quay theo điểm**

- Khách hàng chọn vị trí cần quan sát trên bản đồ.
- Khách hàng đăng ký thời lượng quan sát tại điểm.
- Tính giá theo khoảng cách di chuyển dự kiến và thời lượng quan sát đăng ký trước.

Không bổ sung hình thức quay tổng quan nhiều góc máy đã loại bỏ trước đây.

#### Nguyên tắc tính giá

Sử dụng mô hình giá mở cửa tương tự dịch vụ xe công nghệ.

Giá mở cửa đã bao gồm một định mức sử dụng ban đầu.

Chỉ tính thêm tiền đối với phần vượt định mức.

Không cộng phí trên toàn bộ diện tích hoặc khoảng cách ngay từ đơn vị đầu tiên nếu phần đó đã nằm trong giá mở cửa.

Không sử dụng thời gian bay thực tế sau khi hoàn thành chuyến bay để tính lại giá.

Khách hàng phải biết số tiền trước khi thanh toán.

#### Công thức quay tổng quan và quay theo vùng

Ký hiệu:

- A: Diện tích cần quay, đơn vị m².
- A0: Diện tích đã bao gồm trong giá mở cửa.
- P0: Giá mở cửa.
- U: Đơn vị diện tích tính phí bổ sung.
- R: Đơn giá cho mỗi đơn vị diện tích bổ sung.

Công thức đề xuất:

ExcessArea = max(0, A - A0)

TotalPrice = P0 + (ExcessArea / U) × R

Ví dụ minh họa:

- Giá mở cửa: 30.000 VND.
- Bao gồm 1.000 m² đầu tiên.
- Đơn giá vượt mức: 10.000 VND/1.000 m².

Kết quả:

- 500 m²: 30.000 VND.
- 1.000 m²: 30.000 VND.
- 1.500 m²: 35.000 VND.
- 2.000 m²: 40.000 VND.
- 3.000 m²: 50.000 VND.
- 5.000 m²: 70.000 VND.

Công thức minh họa tính tỷ lệ theo phần diện tích thực tế vượt mức, không mặc định làm tròn lên thành từng block 1.000 m².

Đơn giá và định mức trên chỉ là ví dụ thiết kế, không phải giá kinh doanh chính thức.

#### Công thức quay theo điểm

Ký hiệu:

- P0: Giá mở cửa.
- D: Tổng khoảng cách di chuyển dự kiến đi và về.
- D0: Khoảng cách đã bao gồm trong giá mở cửa.
- Rd: Đơn giá khoảng cách vượt mức.
- T: Thời lượng quan sát khách đăng ký trước.
- T0: Thời lượng quan sát đã bao gồm trong giá mở cửa.
- Rt: Đơn giá thời lượng quan sát vượt mức.

Công thức đề xuất:

ExcessDistance = max(0, D - D0)

ExcessDuration = max(0, T - T0)

TotalPrice = P0 + ExcessDistance × Rd + ExcessDuration × Rt

Ví dụ minh họa:

- Giá mở cửa: 30.000 VND.
- Bao gồm 500 m di chuyển và 2 phút quan sát.
- Khoảng cách vượt mức: 20 VND/m.
- Thời lượng quan sát vượt mức: 5.000 VND/phút.

Khách hàng yêu cầu chuyến bay có tổng khoảng cách dự kiến đi và về là 800 m, thời lượng quan sát 5 phút:

- Giá mở cửa: 30.000 VND.
- Khoảng cách vượt mức: 300 × 20 = 6.000 VND.
- Thời lượng vượt mức: 3 × 5.000 = 15.000 VND.
- Tổng tiền: 51.000 VND.

Khoảng cách sử dụng để báo giá phải được xác định trước khi thanh toán.

Do UAV hỗ trợ vị trí cất cánh linh hoạt và Home Point thực tế chưa được kiểm chứng trên phần cứng, cần ghi rõ phương pháp xác định điểm tham chiếu báo giá và đường bay dự kiến là vấn đề tích hợp cần thống nhất ở MF02.

Không bắt buộc UAV phải cất cánh tại một tọa độ cố định chỉ để phục vụ tính giá.

#### Cấu hình giá dịch vụ

Thiết kế cho phép Admin quản lý trong khu vực Cấu hình giá dịch vụ hiện có.

Các thông số cần hỗ trợ:

- Giá mở cửa.
- Diện tích bao gồm.
- Đơn vị diện tích tính phí.
- Đơn giá diện tích vượt mức.
- Khoảng cách bao gồm.
- Đơn giá khoảng cách vượt mức.
- Thời lượng quan sát bao gồm.
- Đơn giá thời lượng quan sát vượt mức.
- Phiên bản và thời điểm hiệu lực của chính sách giá.

Cho phép cấu hình phù hợp với từng hình thức bay.

Backend là nguồn tính giá chính thức, không tin tưởng số tiền do Frontend gửi lên.

Ghi nhận đề xuất tính tiền theo tỷ lệ phần vượt mức và làm tròn số tiền cuối cùng đến đơn vị VND; quy tắc làm tròn chính thức cần thống nhất khi triển khai MF02.

Không hardcode các mức giá minh họa vào source code.

#### Phân biệt tính giá và kiểm tra khả năng bay

Tính giá:

- Dựa trên diện tích, khoảng cách dự kiến và thời lượng quan sát đăng ký.
- Mục đích là xác định số tiền khách hàng phải thanh toán trước.

Kiểm tra khả năng thực hiện:

- Tạo đường bay dự kiến.
- Tính quãng đường bay.
- Ước tính thời gian bay.
- Kiểm tra phạm vi quyền sử dụng và xung đột lịch bay.
- Kiểm tra khả năng thực hiện theo thông số UAV khi đã được xác nhận.

Không sử dụng thời gian bay thực tế làm căn cứ tính lại giá.

Không tự đặt tốc độ bay, độ cao, thời lượng pin, khoảng cách an toàn hoặc giới hạn kỹ thuật chưa được xác nhận trên phần cứng.

#### Luồng mua chuyến bay

Thiết kế nghiệp vụ dự kiến:

1. Khách hàng chọn Farm.
2. Chọn hình thức bay.
3. Chọn phạm vi hoặc điểm quan sát tương ứng.
4. Chọn ngày giờ thực hiện.
5. Nhập thời lượng quan sát nếu hình thức bay yêu cầu.
6. Backend kiểm tra quyền sử dụng, phạm vi, lịch và khả năng thực hiện theo các điều kiện đã xác nhận.
7. Backend tính giá và trả về chi tiết báo giá.
8. Khách hàng xem và xác nhận báo giá.
9. Thanh toán qua PayOS.
10. Sau khi xác minh thanh toán thành công, hệ thống cấp quyền thực hiện chuyến bay đã mua.
11. UAV thực hiện chuyến bay theo lịch và phạm vi đã mua.
12. Đồng bộ kết quả và video.
13. Khách hàng xem hoặc tải video trong thời hạn 90 ngày.

Không yêu cầu Admin duyệt thủ công từng chuyến bay thông thường.

Không triển khai ví tiền hoặc gói nạp tiền.

#### Snapshot báo giá và thanh toán

Thiết kế lưu snapshot gồm:

- Farm và hình thức bay.
- Phạm vi polygon hoặc điểm quan sát.
- Diện tích tính giá.
- Khoảng cách dự kiến tính giá.
- Thời lượng quan sát đăng ký.
- Giá mở cửa.
- Các định mức đã bao gồm.
- Các đơn giá vượt mức.
- Phiên bản chính sách giá.
- Chi tiết thành tiền.
- Tổng tiền thanh toán.
- Ngày giờ thực hiện.
- Thông tin liên kết giao dịch PayOS.

Sau khi thanh toán thành công:

- Không thay đổi giá do Admin cập nhật bảng giá.
- Không tự động thu thêm tiền nếu thời gian bay thực tế dài hơn dự kiến.
- Không tự động hoàn tiền chỉ vì thời gian bay thực tế ngắn hơn dự kiến.

Các trường hợp không thể thực hiện chuyến bay sau thanh toán, hủy chuyến, đổi lịch hoặc hoàn tiền cần tiếp tục thống nhất ở MF02. Không tự quyết định chính sách.

## Quyền thiết bị khi kích hoạt và hủy trước kích hoạt

- Luồng MF01 sau đặt cọc: KTV gửi báo cáo, Admin duyệt, khách nghiệm thu, thanh toán phần còn lại và kích hoạt hợp đồng khi đủ điều kiện. Nếu số dư bằng 0, kích hoạt khi đủ điều kiện mà không tạo link. MF02 dựa vào quyền đã kích hoạt để thu dữ liệu vận hành; dữ liệu kiểm thử vẫn tách riêng.

- Backend kiểm tra cọc, số dư, bản ký, nghiệm thu và báo cáo được duyệt trước khi cấp liên kết thiết bị. Snapshot có thiết bị dùng chung Farm phải có kết quả InstallationTest đồng bộ, đối chiếu riêng SKU/serial UAV, UAV Gateway cấp Farm và thiết bị mỗi Zone. EndAt của Farm lấy mốc Zone xa nhất; quyền thiết bị Zone hết theo kỳ của Zone đó.
- InstallationTest giữ đường dẫn, cấu hình và dữ liệu kiểm thử hiện có. Kích hoạt không chép kết quả InstallationTest vào dữ liệu Operational, không xuất kho lượt hai. Farm rental guard production giữ nguyên.
- API chi tiết hợp đồng bổ sung farmEndsAt, paymentStage, canCancel. Hủy trước kích hoạt sinh CANCELLED_AWAITING_RETRIEVAL, khóa checkout và kích hoạt, giữ danh sách serial ở Farm cho B9.8. Phân công, di chuyển, kiểm kê và hoàn kho tiếp tục ở B9.8.
- Triển khai lịch video, lưu video, Google Drive và chuyến trả phí vẫn thuộc B10/MF02.

## Xác minh danh mục phần cứng và firmware trước tích hợp chính thức

Đối chiếu source ngày 07/12/2026 trên Backend `2d936f6` và Frontend `d5a2271`. Đợt này đọc thêm các nhánh thiết bị trên GitHub. Trọng xác nhận nhánh, commit, build và cấu hình thực tế đang chạy trên từng thiết bị. Hai nhánh Pi có phạm vi khác nhau. `RaspberryPi` còn code Tello. Nhánh `pi` đã bỏ bộ điều khiển bay Tello. [ESP6288 `5548086`](https://github.com/ductrong1710/GFA26SE110/tree/5548086f21ec85c36211ec586a8077cd68bdb54c) · [RaspberryPi `755dd16`](https://github.com/ductrong1710/GFA26SE110/tree/755dd16600a4381165b6451f329c2e2f3d117da2) · [pi `cdb8d30`](https://github.com/ductrong1710/GFA26SE110/tree/cdb8d307c76b2a6073bf2044df120f5e5a161dd6) · [ESP32 `4e313ba`](https://github.com/ductrong1710/GFA26SE110/tree/4e313ba43d9ab2ca2a445e52b0e5daafea261ae6)

`IMPLEMENTED` có code cho phạm vi ghi trong bảng. `PARTIALLY_IMPLEMENTED` có một phần của luồng. `PENDING` còn bước chưa có trong source đã đọc. `UNVERIFIED` thiếu bằng chứng về bản đang chạy, thiết bị thật hoặc khả năng tương thích. Build, host test, mock và integration test chỉ cung cấp bằng chứng phần mềm.

### A. Danh mục thiết bị Trọng cần xác nhận

Trọng ghi một dòng cho mỗi model hoặc revision thực tế và ghi số lượng theo loại. Mỗi dòng cần có tên, model, revision, vai trò, SKU hoặc loại SKU, DriverCode/BoardProfile nếu áp dụng, thông số và chức năng liên quan, nhánh/commit/build firmware, trạng thái kiểm thử thật, thiết bị hoặc serial mẫu, ngày/người kiểm tra, đường dẫn bằng chứng và thông tin còn thiếu. Ví dụ SKU trong Excel và thiết bị trong fixture chỉ dùng để minh họa.

| Nhóm và vai trò | SKU/profile đối chiếu | Cần xác nhận và bằng chứng |
| --- | --- | --- |
| UAV và linh kiện bay | `UAV` cho bộ UAV. Ghi linh kiện thuộc bộ hay có SKU riêng theo cách quản lý thực tế. | Xác nhận model/revision Flight Controller, ArduPilot, GPS, ESC, động cơ, nguồn, pin và các module đi kèm. Thiết kế nêu Pixhawk 6C. Đối chiếu nhãn, firmware và danh mục linh kiện với biên bản lab. **UNVERIFIED**. |
| UAV Gateway | `UAV_GATEWAY` | Xác nhận Raspberry Pi Zero 2 W, revision, hệ điều hành, nguồn, lưu trữ, kết nối vật lý và giao thức thực với Pixhawk 6C. Ghi nguồn GPS/telemetry, sơ đồ kết nối và log giao tiếp theo build. **UNVERIFIED**. |
| Sensor Gateway | `SENSOR_GATEWAY` và BoardProfile đã đối chiếu | Xác nhận model, PCB, chip/module, pinout, nguồn, dải A0 và số cảm biến có thể đấu đồng thời. Đính kèm ảnh bo, schematic hoặc pinout và log kiểm tra. **UNVERIFIED**. |
| Cảm biến | `SENSOR` và DriverCode theo model | Kiểm số loại và số lượng, module, nguồn, giao thức, tín hiệu, phép đo, đơn vị, dải và hiệu chuẩn. Đính kèm thông số, ảnh module, mẫu đọc thật và giá trị tham chiếu. **UNVERIFIED**. |
| Thiết bị bổ sung | Đề xuất SKU/loại phù hợp vai trò thực tế | Liệt kê thiết bị hoặc phụ kiện thực sự dùng mà Backend chưa có, chức năng và lý do cần quản lý riêng. Đính kèm nhận dạng và đề nghị mapping catalog. **UNVERIFIED**. |

### B. DriverCode, BoardProfile và mã kênh

| Mã Backend | Source đã đối chiếu | Trọng cần xác nhận |
| --- | --- | --- |
| `DHT11` | Driver **IMPLEMENTED** trên ESP8266. Backend khai báo Digital với `air_temperature` và `air_humidity`. Manifest dùng `TEMPERATURE`/`HUMIDITY`, payload dùng `temperature`/`humidity`. Registry hiện có một instance DHT11. | Xác nhận module, chân và nguồn, bản driver, khả năng đọc thật và tương thích API. Đối chiếu °C, độ ẩm tương đối %, hai giá trị cùng mẫu và hai kênh của đúng serial. Ghi nhu cầu thêm instance/driver nếu cấu hình thực tế khác. |
| `SOIL_MOISTURE` | Tích hợp **PARTIALLY_IMPLEMENTED**. Mã driver đã thống nhất với manifest ESP8266. Payload firmware dùng `soilMoisture` và manifest ghi đơn vị `%`. Catalog Backend giữ phép đo `soil_moisture`. Mốc ADC mặc định thuộc cấu hình thử. | Xác nhận đầu dò có thật, tín hiệu, dải AO/A0 và hiệu chuẩn đo được. Phân biệt giá trị ADC thô với giá trị đã quy đổi, đối chiếu đơn vị/format và chứng minh Backend nhận đúng mã kênh. |
| `NODEMCU_V2_ESP12E` | Backend tham chiếu pin profile từ target `nodemcuv2`. `nodemcuv2_physical` trong `platformio.ini` là target build. PCB triển khai **UNVERIFIED**. | **Người dùng chưa xác nhận đây là board chính thức.** Trọng xác nhận NodeMCU V2/ESP-12E có đúng với bo thực tế. Nếu khác, cung cấp tên, revision PCB, chip, sơ đồ chân, nguồn, dải ADC và cấu hình build để thống nhất profile. |

Người dùng đã chốt `SOIL_MOISTURE` thay `SOIL_MOISTURE_ANALOG` để thống nhất DriverCode Backend và firmware. Catalog, mẫu Excel và dữ liệu SKU mới dùng mã chuẩn. Migration `20261207090000_NormalizeSoilMoistureDriverCode` chuẩn hóa mã trên SKU cũ. Form và Excel cũ vẫn được tiếp nhận theo mã tương đương. Cấu hình đã lưu và báo cáo lịch sử giữ payload, version/hash và ACK gốc. Backend coi hai mã là cùng driver khi đối chiếu với SKU, nên việc đổi tên không làm mất hiệu lực của cấu hình cũ. Trọng vẫn cần đối chiếu firmware đang chạy, wiring, phép đo, đơn vị và ánh xạ `channelCode` bằng mẫu thật.

Với các đề xuất đổi driver/profile khác, Backend/Frontend rà ảnh hưởng tới SKU, serial đã nhập, phiên bản cấu hình, ACK, binding Channel, entitlement và dữ liệu lịch sử. `InvalidateInstallationHardwareAsync` xử lý cấu hình ảnh hưởng khi thay đổi driver/profile của SKU. Các cấu hình đó cần được kiểm tra lại theo vòng đời lắp đặt. [Catalog](../../src/FarmMonitoring.Application/Features/Equipment/Contracts/InstallationHardwareCatalog.cs) · [Cập nhật SKU](../../src/FarmMonitoring.Infrastructure/Repositories/Equipment/InventoryRepository.cs) · [Manifest ESP8266](https://github.com/ductrong1710/GFA26SE110/blob/5548086f21ec85c36211ec586a8077cd68bdb54c/docs/protocol/DRIVER_MANIFEST.md)

### C. Ma trận công việc firmware

| Chức năng | Backend hiện có | Firmware hiện có | Còn thiếu | Trọng cần làm |
| --- | --- | --- | --- | --- |
| Nhận và áp dụng cấu hình | **IMPLEMENTED** cho KTV lưu cấu hình theo serial, board, driver, chân và kênh. GET `/api/device/installation-configurations` trả bản hiện hành cho gateway đúng phạm vi. | **PENDING** client của API này trong các nhánh Pi/ESP8266 đã đọc. ESP có manifest cục bộ và driver từ build. Pi dùng `trusted_nodes`. | Phân phối, lưu và áp dụng cấu hình theo từng Sensor Gateway. | Chốt đường truyền Pi ↔ ESP, kiểm danh tính, board, chân và tập kênh. Chứng minh áp dụng qua reboot, có lỗi rõ khi cấu hình không tương thích. |
| Version/hash và ACK | **IMPLEMENTED** cho ACK nhận cấu hình riêng của mỗi gateway qua `/api/device/installation-configurations/{id}/acknowledge`. | **PENDING** cho ACK cấu hình MF01. ESP có `/api/node/ack` cho bản ghi đo. | Thiếu ACK nhận từ thiết bị thực và bằng chứng đã áp dụng. | Kiểm phiên bản mới/cũ, hash sai, reboot và retry. Tách ACK nhận cấu hình, xác nhận áp dụng và ACK bản ghi đo. |
| Sensor Gateway, Sensor Node, Channel | **IMPLEMENTED** cho field-work/registration theo Farm/Zone. `collection-targets` trả target cấp Node được phép. | **PARTIALLY_IMPLEMENTED**. Pi đăng ký và thu theo `deviceCode` và allowlist cục bộ. | Chưa nối allowlist và ánh xạ serial/kênh với registration và hạn quyền hiện hành. | Kiểm đúng Farm/Zone, gateway, Node và serial/kênh. Kiểm thu hồi, hết hạn và các target còn quyền. |
| DriverCode, GPIO và mã phép đo | **IMPLEMENTED** cho loại tín hiệu/chân/xung đột và binding kênh theo serial. `SyncService` tra đúng NodeCode và `channelCode`. | **PARTIALLY_IMPLEMENTED**. ESP có registry DHT11/soil. Pi dùng field phẳng làm `channelCode`. | Pi chưa đối chiếu field với mã kênh MF01 có thể sinh dạng `mf01-<id dòng serial>-<mã phép đo>`. | Lập mapping driver/serial/pin/phép đo sang mã kênh snapshot. Kiểm hai kênh DHT11 cùng mẫu và ca thay serial. |
| Đọc vật lý | **IMPLEMENTED** phần tiếp nhận và lưu số đo theo quyền và kênh. | Driver có trong source. Module, wiring, hiệu chuẩn và dữ liệu thật **UNVERIFIED**. | Thiếu bằng chứng đọc đạt với board/module chính thức. | Kiểm mẫu thật, lỗi đọc và nhiều cảm biến. Ghi phép đo, đơn vị, dải và giá trị tham chiếu. |
| ESP8266 → Pi | Backend có registration và kênh đích. | **IMPLEMENTED** ở source cho đọc node data, commit SQLite rồi ACK theo ID. | Độ ổn định mạng, mất ACK và độ bền trên thiết bị thật **UNVERIFIED**. | So payload nguồn với record đã commit, thử mất ACK và xác nhận gửi lại cùng ID. |
| Pi → Backend và InstallationTest | **IMPLEMENTED** cho sync có quyền Operational và phản hồi từng item. Có poll/events InstallationTest theo attempt/execution với snapshot và deadline riêng. | **PARTIALLY_IMPLEMENTED**. Pi có sync client và outbox, xử lý `ACCEPTED`/`DUPLICATE`. Chưa thấy client `collection-targets` hoặc InstallationTest trong các nhánh Pi đã đọc. | Thiếu tích hợp quyền/kênh MF01 và chuỗi InstallationTest với execution, retry và biên nhận đúng. | Đối chiếu với API cô lập. Kiểm batch retry, lỗi từng item và mẫu TEST/Operational vào đúng luồng. |
| Giữ serial/kênh và thời gian | **IMPLEMENTED** cho `sourceRecordKey`, `measuredAt`, `collectedAt` và `ReceivedAt` do server gán, giữ lịch sử theo quyền. | **PARTIALLY_IMPLEMENTED**. ESP tạo `recordId`/sequence và giờ đo khi đã đồng bộ giờ. Pi lưu payload gốc và giờ thu đầu tiên, gửi unresolved khi thiếu dữ liệu/giờ. | Chưa chứng minh mapping MF01 và timestamp còn đúng sau retry, reboot hoặc đổi cấu hình. | Đối chiếu giờ đo/thu/nhận và ID trên cùng mẫu qua từng lớp. Kiểm khi đồng hồ chưa đồng bộ và khi đổi serial. |
| Mất mạng, outbox, mất nguồn | **IMPLEMENTED** cho anchor/grant, proof theo record và quyền tại thời điểm thu. | **PARTIALLY_IMPLEMENTED**. ESP có LittleFS queue, Pi có SQLite/outbox và retry. Chưa thấy client anchor/grant/proof hiện hành. | Thiếu offline proof và recovery theo boot session. Độ bền thật **UNVERIFIED**. | Dùng checklist offline đã bàn giao. Đo mất nguồn quanh commit/ACK, WAN quay lại, replay nguyên batch, expiry/revoke và xử lý từng item. |
| Mission UAV/Pixhawk | **IMPLEMENTED** cho device Mission, tải, launch ready/consume và kiểm quyền hiện hành. Mission nhiều Zone và lịch tự động **PENDING**. | **PARTIALLY_IMPLEMENTED**. Pi có Mission client và journal. `RaspberryPi` còn Tello. `pi` báo `AIRCRAFT_CONTROLLER_NOT_CONFIGURED`. Chưa thấy adapter Pixhawk/MAVLink. | Giao tiếp thực, Home Point, telemetry, bằng chứng hạ cánh và tương thích end-to-end **UNVERIFIED**. | Chốt nhánh và thiết bị đích. Đối chiếu an toàn, trạng thái, revision, quyền và bằng chứng tại lab trước khi đề xuất kiểm thử bay. |
| An toàn, credential, Wi-Fi | **IMPLEMENTED** cho tách JWT/device auth, phạm vi gateway/Farm/Zone, kiểm quyền và version. | **PARTIALLY_IMPLEMENTED**. Pi có device headers, registry và network profile. ESP xác thực API node. Provisioning Wi-Fi qua trình duyệt và cấp/thu hồi credential thực tế **UNVERIFIED**. | Thiếu xác nhận vòng đời credential và chuyển mạng bảo toàn dữ liệu. | Kiểm quyền sai phạm vi, revoke/replay, AP/hotspot và phục hồi Internet ở mặt đất. Loại mật khẩu, API key, token khỏi bằng chứng bàn giao. |

Căn cứ [field-work](../../src/FarmMonitoring.Infrastructure/Repositories/Installations/InstallationFieldRepository.Connections.cs), [API cấu hình và ACK](../../src/FarmMonitoring.Api/Controllers/DeviceIntegration/InstallationGatewayConfigurationsController.cs), [SyncService](../../src/FarmMonitoring.Application/Features/DeviceIntegration/Services/SyncService.cs), [device Mission](../../src/FarmMonitoring.Api/Controllers/DeviceIntegration/DeviceMissionsController.cs), [ESP node API](https://github.com/ductrong1710/GFA26SE110/blob/5548086f21ec85c36211ec586a8077cd68bdb54c/src/network/ApiServer.cpp), [Pi thu thập](https://github.com/ductrong1710/GFA26SE110/blob/cdb8d307c76b2a6073bf2044df120f5e5a161dd6/gateway/sensors/collection.py), [Pi sync](https://github.com/ductrong1710/GFA26SE110/blob/cdb8d307c76b2a6073bf2044df120f5e5a161dd6/gateway/backend/delivery.py) và [phạm vi flight Pi](https://github.com/ductrong1710/GFA26SE110/blob/cdb8d307c76b2a6073bf2044df120f5e5a161dd6/docs/architecture/architecture.md).

### D. DriverCode trên giao diện nhập kho

**CHƯA XÁC MINH TRÊN MÔI TRƯỜNG CHẠY.** Source giải thích DriverCode xuất hiện ở đâu. Chưa có bằng chứng về màn đang mở, build Docker đang phục vụ hoặc response trong lần người dùng gặp lỗi.

| Kiểm tra | Hành vi trong source |
| --- | --- |
| Catalog API | `GET /api/installations/hardware-catalog` trả `ApiResponse` với `data.drivers[]` gồm `code`, `label`, `signal`, `measurements[]` và `data.boards[]` gồm `code`, `label`, `pins[]` với `code`, `label`, `signal`. Nguồn là `InstallationHardwareCatalog.Options`. |
| Quyền | Catalog yêu cầu Bearer JWT theo `OperationalUser` gồm Admin, AE, FarmOwner và KTV còn hiệu lực. Tải mẫu, preview và xác nhận nhập dưới `/api/admin/inventory` yêu cầu `ManageUsers` của Admin. |
| File mẫu | `GET /api/admin/inventory/imports/template` sinh Excel từ cùng `InstallationHardwareCatalog.Options`. Dropdown cột F `DriverCode` và J `BoardProfile` ở `San_Pham` lấy vùng tên `InventoryDrivers`/`InventoryBoards`. Backend kiểm mã và tính phép đo khi preview/xác nhận. |
| Nhập tay và sửa SKU | `useInstallationHardware` gọi catalog. Hộp nhập tay tải khi tạo SKU mới. Màn sửa SKU hiện driver cho `SENSOR` và profile cho `SENSOR_GATEWAY`. Dropdown hiện `label` và lưu `code`. |
| Nhập Excel và preview | Tab Excel gọi tải mẫu, `POST .../imports/excel/preview` và `POST .../imports/excel`. Tab này không dùng GET catalog để dựng dropdown trên web. Cột `DriverCode`/`BoardProfile` lấy từ `preview.products` tại tab `San_Pham`. Nếu workbook chỉ có serial của SKU sẵn có, tab sản phẩm có thể trống vì API preview chỉ trả dòng có trong sheet sản phẩm. |

**Checklist Backend/Frontend kiểm tra trên Docker**

- [ ] Ghi nhận đúng origin, route, tab, vai trò, image/commit của `api` và `web`, và proxy `/api`. Mở DevTools trên origin đang phục vụ. Khi ghi bằng chứng, bỏ JWT, API key và cookie.
- [ ] Đăng nhập Admin, kiểm GET catalog. Nếu `200`, đối chiếu hai mảng trong `data` với catalog. Với `401/403`, kiểm đăng nhập/quyền. Với `404` hoặc HTML, kiểm version và proxy. Nếu response đúng, đối chiếu dữ liệu hook và điều kiện render.
- [ ] Thử Nhập tay → tạo SKU mới và Sửa SKU → `SENSOR`/`SENSOR_GATEWAY`. Kiểm request catalog, trạng thái tải/lỗi và label so với code lưu. Tải lại mẫu Excel từ đúng stack, kiểm ba sheet, dropdown cột F/J và named ranges.
- [ ] Dùng môi trường kiểm thử cô lập để preview file có dòng ở `San_Pham` và file chỉ thêm serial cho SKU có sẵn. Đối chiếu `products[].driverCode`/`boardProfile`, cột preview và lỗi theo sheet/dòng/cột. Hỏng route, danh mục, mẫu hoặc response thuộc Backend. Hỏng hook, dropdown hoặc hiển thị thuộc Frontend. Trọng cung cấp bằng chứng thiết bị/driver/profile và xử lý firmware tương thích.

Căn cứ [catalog controller](../../src/FarmMonitoring.Api/Controllers/Installations/InstallationHardwareCatalogController.cs), [InventoryController](../../src/FarmMonitoring.Api/Controllers/Equipment/InventoryController.cs), [mẫu Excel](../../src/FarmMonitoring.Api/Contracts/InventoryThreeSheetWorkbook.cs), [hook catalog](https://github.com/ductrong1710/GFA26SE110/blob/d5a2271296c33c482db22f71788b89f5c4d66fd9/src/services/api/installationHardware.js), [nhập tay/sửa SKU](https://github.com/ductrong1710/GFA26SE110/blob/d5a2271296c33c482db22f71788b89f5c4d66fd9/src/components/app/InventoryManagement.jsx) và [preview Excel](https://github.com/ductrong1710/GFA26SE110/blob/d5a2271296c33c482db22f71788b89f5c4d66fd9/src/components/app/InventoryWorkbookImport.jsx).

### E. Tiêu chí hoàn thành nhập kho và sẵn sàng lắp đặt

| Mốc | Checklist xác nhận | Phụ trách và bằng chứng |
| --- | --- | --- |
| **Mốc 1 — Hoàn thành nhập kho** | Danh mục và loại SKU khớp phần cứng thực tế. Mỗi SKU quản lý metadata dùng chung, mỗi serial là một thiết bị. Dòng `SENSOR` trong `San_Pham` cần DriverCode hợp lệ, dòng `SENSOR_GATEWAY` cần BoardProfile hợp lệ. Loại khác để trống trường không áp dụng. Nếu chưa có profile đúng, chốt catalog trước khi nhập dòng cần profile. | Trọng xác minh nhận dạng/mapping. Admin kho và Backend đối chiếu SKU, serial và catalog trước khi xác nhận. |
| **Mốc 1 — Kiểm tệp, preview và tồn** | `.xlsx` có đúng `Danh_Muc`, `San_Pham`, `Nhap_Kho_Serial`. Preview chỉ đúng lỗi theo sheet/dòng/cột, gồm mã ngoài catalog, sai loại, SKU hoặc serial không hợp lệ/trùng. Xác nhận kiểm lại dữ liệu, lưu phiếu và serial ở `Available`. Gửi lại chính file không tăng tồn lần nữa. Kiểm không sinh Node, Channel, gateway registration hay kích hoạt thiết bị từ nhập kho. | Backend/Frontend và Admin kho lưu kết quả preview, phiếu, serial và tồn. `InventoryApiTests` có ca danh mục, driver theo SKU và số lượng khả dụng. |
| **Mốc 2 — Sẵn sàng lắp đặt IoT** | Phần cứng, nguồn, chân, driver/profile, đơn vị và phép đo đã được xác nhận. Firmware thật nhận và áp dụng cấu hình, giữ đúng identity/version/hash/ACK. Kiểm thiết bị thật qua thu dữ liệu, retry, quyền, InstallationTest và đồng bộ. | Trọng bàn giao ảnh/schematic, commit/build, wiring và log ESP → Pi → Backend đã làm sạch. KTV và Backend/Frontend đối chiếu kết quả lắp đặt đúng workflow. Thiếu bằng chứng thật thì ghi **UNVERIFIED**. |

Mốc 1 có thể hoàn thành khi dữ liệu nhập kho hợp lệ và khớp thiết bị vật lý, kể cả khi công việc MF02 khác còn mở. `Available` thể hiện khả dụng trong kho. Chỉ đánh dấu sẵn sàng lắp đặt IoT khi đạt Mốc 2 cho cấu hình thực tế. [Import và validation](../../src/FarmMonitoring.Infrastructure/Repositories/Equipment/InventoryRepository.Workbook.cs) · [Trạng thái serial](../../src/FarmMonitoring.Infrastructure/Repositories/Equipment/InventoryRepository.cs) · [Kiểm thử nhập kho](../../tests/FarmMonitoring.IntegrationTests/Equipment/InventoryApiTests.cs)

### B9.5 · Tác động chuyển đổi cây trồng

**IMPLEMENTED / TESTED trong phần mềm.** Hai nhánh chuyển cây đã hoàn tất trên PostgreSQL cô lập với PayOS mock. Backend khóa SKU và số lượng sau khi Owner chấp nhận hoặc kho duyệt xuất serial. KTV có thể dùng spare cùng SKU đã xuất hợp lệ theo công tác hiện có. Quyết toán chuyển cây tách khỏi khoản cọc và hợp đồng thuê đã ký. [Luồng MF01 B9.5](../business/MF01_BUSINESS_WORKFLOWS.md#buoc-26)

Backend B9.5 sử dụng nhiệm vụ lắp đặt MF01 cho công tác chuyển cây. Node và kênh tạo cho công tác được giữ ở trạng thái chờ quyền. Khi hồ sơ đủ điều kiện hoàn tất, Backend ghi liên kết Zone/serial có thời điểm hiệu lực, kết thúc binding đã thu hồi và giữ lịch sử cấu hình. Cấu hình theo công tác dùng version/hash và ACK của gateway. Bản thử nghiệm cảm biến sử dụng đồng bộ số đo theo giao thức MF01. Việc xác nhận báo giá hoặc quyết toán riêng lẻ không cấp quyền vận hành.

**UNVERIFIED trên thiết bị thật.** Kiểm thử trình duyệt dùng thiết bị và PayOS mock. Việc xác minh firmware, phần cứng thật, DriverCode, BoardProfile và GPIO vẫn thực hiện theo checklist của Trọng ở trên.

Backend kiểm tra thiết bị chịu tác động theo Zone và đối chiếu Gateway cùng các liên kết còn hiệu lực. Nếu Gateway đang phục vụ Zone khác còn thuê hợp lệ, phương án gỡ, thay hoặc di chuyển có tác động tới Gateway bị chặn. KTV có thể báo cáo trở ngại qua công tác MF01. Luồng xử lý lỗi cho phép thay serial dự phòng cùng SKU đã cấp, lưu serial trước và sau, và kiểm lại cấu hình theo version/hash, ACK và số đo.

### B9.7 · Quyền thiết bị sau gia hạn Zone

**Backend — IMPLEMENTED / TESTED trong phần mềm.** Backend ghi kỳ mới và tính lại hạn hợp đồng chung từ các kỳ Zone. Quyền thiết bị riêng theo cả Zone và Farm. UAV/UAV Gateway dùng mốc hợp đồng chung và bị chặn trong khoảng toàn Farm đã hết quyền. Giữ lịch sử Mission, ACK, Gateway registration, cấu hình và số đo. Gia hạn giữ lịch sử và quyền kiểm tra hiện hành của Mission. [Kiểm thử quyền B9.7](../../tests/FarmMonitoring.IntegrationTests/Rentals/RentalRenewalTests.cs)

**Bàn giao B9.8 — Backend.** B9.8 dùng guard B9.7 trong transaction lập lịch và lúc KTV bắt đầu tháo. Link hỗ trợ còn chờ hoặc giao dịch cần đối soát giữ chặn. Khi xác minh gia hạn thành công, lịch chưa xuất phát bị hủy nếu xung đột phạm vi. Giữ thiết bị dùng chung khi Farm còn Zone hợp lệ.

**Trọng / firmware MF02 — UNVERIFIED.** Kiểm Gateway và Mission thật với một Zone được gia hạn và Zone khác hết hạn, quyền trong khoảng gián đoạn, đồng bộ dữ liệu trước và sau kỳ mới, ACK/version/hash và quy trình kiểm tra sau thu hồi. Dùng quyền Backend và thời điểm hiệu lực khi lập Mission, giữ dữ liệu cũ và thử ca gửi lại. Firmware hiện hành tiếp tục theo checklist phần cứng đã bàn giao.

### B9.8 · Tích hợp khi thu hồi Zone

**Backend nền tảng đã IMPLEMENTED / TESTED trong phần mềm.** Quyền theo Farm/Zone và kỳ thuê kiểm lúc xác định collection targets. Khi Zone hết hạn, Backend chặn thu mới ở Zone đó và vẫn trả target của Zone còn quyền. Có đăng ký Gateway, device Mission kiểm quyền, InstallationTest, ACK cấu hình và đồng bộ dữ liệu. Dữ liệu lịch sử và dữ liệu offline thu hợp lệ theo chính sách hiện hành tiếp tục được giữ. [Kiểm thử collection targets theo Zone](../../tests/FarmMonitoring.IntegrationTests/Rentals/RentalEntitlementTests.cs) · [Luồng thiết bị Mission](../../src/FarmMonitoring.Api/Controllers/DeviceIntegration/DeviceMissionsController.cs)

**Thu hồi theo Zone — Backend.** Đối chiếu liên kết và serial thực tế. Sensor Gateway mà Zone còn thuê phụ thuộc được giữ lại, cùng UAV/UAV Gateway cấp Farm. Sau khi KTV xác nhận tháo, Backend kết thúc setup, Channel binding và trạng thái cấu hình bị ảnh hưởng theo đúng phạm vi. Version/hash, ACK và số đo cũ được lưu. Kho thao tác riêng sau khi KTV về HQ. [MF01 Bước 29](../business/MF01_BUSINESS_WORKFLOWS.md#buoc-29)

<a id="b98-mf02-bay-kiem-tra"></a>

#### Chuyến bay kiểm tra kỹ thuật sau thu hồi Zone

**Nghiệp vụ.** Sau khi tháo serial của Zone hết hạn, KTV lập chuyến kiểm tra miễn phí cho các Zone còn quyền trên mạng UAV Gateway dùng chung. KTV đánh giá kết nối và số đo, khắc phục trong phạm vi công tác rồi lập lại Mission khi cần. Chuyến bay không qua PayOS và không trừ ba chuyến định kỳ 08:00, 12:00 và 16:00 giờ Việt Nam. [Luồng MF01 29.1](../business/MF01_BUSINESS_WORKFLOWS.md#b98-bay-kiem-tra) · [Chuyến bay trả phí theo yêu cầu](#mf02-chuyen-bay-tra-phi)

**Backend MF01/MF02 — tích hợp B9.8**

1. Xác định tập Zone còn hiệu lực, quyền UAV và các Gateway, SensorNode, Channel được phép thu. Kiểm xung đột lịch bay, quyền Mission, an toàn và tình trạng thiết bị trước khi cho phép bay.
2. `RENTAL_RETRIEVAL_CHECK` dùng bảng Mission, hàng đợi thiết bị và khóa FlightReservation hiện có. KTV được phân công lập và xác nhận an toàn, quyền tài nguyên lấy từ kỳ Zone đang hoạt động. Gateway tải và ACK kế hoạch, báo sẵn sàng rồi nhận xác nhận cất cánh theo revision và boot session. Chuyến B9.8 yêu cầu phiên xác nhận trực tuyến trước khi bắt đầu.
3. Gateway gửi trạng thái và đồng bộ như Mission vận hành. Duyệt báo cáo cần Mission hoàn thành sau lần tháo cuối cùng, đủ kết quả thu và số đo hợp lệ của các node đăng ký. Thiếu bằng chứng hoặc có lỗi vẫn chặn duyệt và lưu lần thử. Khi KTV đã về HQ, Admin có thể xếp lượt bay lại trên cùng hồ sơ.
4. Ghi nhận chuyến kiểm tra theo công tác thu hồi, ngoài nghiệp vụ mua thêm, thanh toán và hạn mức định kỳ.

**Trọng / firmware MF02 — PENDING IMPLEMENTATION / VERIFICATION**

- [ ] Chốt nhánh, commit và build thực tế. Kiểm Raspberry Pi Zero 2 W có thể nhận đúng yêu cầu bay kiểm tra hay cần bổ sung client. Xác minh gửi và nhận Mission với Pixhawk/ArduPilot trên thiết bị đích và ghi lại trạng thái chuyến bay.
- [ ] Kiểm Gateway dùng chung sau khi tháo thiết bị của Zone hết hạn. Chỉ thu dữ liệu từ Sensor Gateway, Node và kênh của Zone còn quyền. Đối chiếu cấu hình áp dụng, version/hash, ACK, serial, `channelCode` và số đo trước và sau khi khắc phục.
- [ ] Đồng bộ số đo, trạng thái chuyến bay và bằng chứng về Backend. Kiểm mất kết nối, retry, lỗi thiết bị, thiếu ACK, thiếu số đo và không thể bay. Chứng minh hồ sơ giữ trạng thái chưa đạt khi thiếu bằng chứng hợp lệ và lưu riêng từng lần kiểm tra lại.
- [ ] Bàn giao log đối chiếu trên đúng firmware và phần cứng thật, gồm Raspberry Pi, Pixhawk và Sensor Gateway/Node theo cấu hình thực tế. Checklist phần cứng, BoardProfile, GPIO và quyết định chuẩn hóa `SOIL_MOISTURE` ở trên tiếp tục áp dụng.

**Kiểm thử phần mềm.** Ca tích hợp PostgreSQL dùng Gateway mô phỏng qua API thiết bị để tải kế hoạch, xác nhận phiên cất cánh, ghi thất bại, lập lượt bay lại sau khi KTV về HQ, đồng bộ số đo và duyệt báo cáo. Kiểm thử xác nhận Zone hết hạn bị loại và chuyến kỹ thuật không sinh yêu cầu dịch vụ hay giao dịch PayOS. [Kiểm thử thu hồi](../../tests/FarmMonitoring.IntegrationTests/Rentals/RentalRetrievalTests.cs)

**Bằng chứng bay thật — UNVERIFIED.** Trọng cần ghi log từ firmware và phần cứng đích theo checklist trên.

### B9.9 · Kiểm thử lắp đặt khi thiếu thiết bị hoặc đổi serial

**MF03-24 · `DESIGNED`.** Backend lấy kết quả của lượt InstallationTest và vị trí đã xác nhận để tính số đạt/thiếu trước khi nộp. Khi đã nộp, dùng snapshot theo đúng job, chuyến và phiên bản báo cáo. MF02 tiếp tục cung cấp bằng chứng theo đúng serial, cấu hình và lần đồng bộ. Lượt kiểm một phần có thể làm căn cứ báo thiếu. Sau chuyến bổ sung vẫn cần kiểm lại toàn Farm. GET gợi ý chỉ đọc đã được kiểm qua API/DB ở MF03-25. Admin và KTV xem gợi ý trong tab Báo cáo, Admin có thể dùng giờ gợi ý khi trường cho sửa. Edge với fixture đã kiểm giao diện ở MF03-26. Tại MF03-27, ca Edge riêng dùng Backend thật đã ghi chuyến 2 theo báo cáo 2 trên cùng nhiệm vụ. Tuyến, email và thiết bị dùng fixture. [Thao tác trên giao diện](../business/MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-26) · [Bằng chứng lập chuyến](../business/MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-27). Khi nghiệm thu, đối chiếu cùng dòng, Zone, SKU, số đạt/thiếu, mốc về HQ và mã báo cáo nguồn trên chuyến mới. [Đặc tả nguồn dữ liệu và ca thiếu đầu vào](../business/MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-24)

**Backend.** KTV có thể đồng bộ lần thử một phần từ cấu hình hiện hành đã được Sensor Gateway và UAV Gateway ACK để chứng minh phần thiết bị đã lắp đạt. Kết quả một phần được lưu theo lần thử và không mở nghiệm thu. Khi thay serial, KTV cập nhật mapping, lấy ACK của version/hash mới rồi kiểm thử lại. Báo cáo hoàn thành cần lần thử toàn Farm hợp lệ. Các API thiết bị, BoardProfile và GPIO dùng quy tắc hiện hành.

**Kiểm thử phần mềm.** Kịch bản Playwright trên PostgreSQL cô lập dùng API thiết bị để đồng bộ thiếu dữ liệu, lưu sửa chữa, thay spare, ACK cấu hình mới, đồng bộ một phần và kiểm thử toàn Farm sau chuyến bổ sung. FarmOwner nghiệm thu điện tử và dùng PayOS mock. Hồi quy B9.8 gửi số đo từ các kênh gắn với thiết bị đang có quyền của Zone còn hạn. Quyết định mở bộ thiết bị dùng chung cấp Farm ở môi trường vận hành vẫn thuộc giai đoạn triển khai phần cứng.

**Trọng / firmware MF02 — chờ xác minh trên thiết bị thật.** Xác minh hai Gateway tải và ACK đúng cấu hình sau khi thay serial, ngừng nhận dữ liệu từ thiết bị cũ, gửi đúng kênh của serial mới và đồng bộ một phần khi còn thiếu cảm biến. Kiểm tiếp lần bay toàn Farm, ánh xạ Zone, số đo và retry. Ghi nhánh, phiên bản firmware, serial phần cứng, version/hash, ACK và log đồng bộ. Giữ các mục phần cứng và pin ở trên cho lần kiểm chứng thực tế.

### IoT Phase14 · Tích hợp sau khi ghép remote ngày 07/12/2026

**Phạm vi.** Giữ cả catalog lắp đặt và catalog firmware động theo quyết định C4–C5/K1–K7. Pi tại `Code/RaspberryPi`, ESP6288 và FrontEnd đã đối chiếu với Backend `03b0c70` cộng các Phase IoT. Người dùng đã cho phép push các nhánh sau khi ghép; chưa triển khai lên database nghiệp vụ hoặc phần cứng.

**Nhập kho — IMPLEMENTED.** Web và Excel dùng DriverCode từ `GET /api/installations/hardware-catalog`. Mẫu mới bỏ cột K, tệp cũ có FirmwareDriverId vẫn được kiểm tra. Không yêu cầu Admin chọn ID firmware. Danh mục nghiệp vụ không tự phát hành manifest hay tạo ACK. Luồng provisioning hiện vẫn cần định nghĩa ACTIVE khớp capability.

**PENDING · Trọng (MF02).** `ESP6288` tại `7f18f77`, `ConfigurationManager.cpp` giới hạn hai cảm biến và từ chối DHT11 thứ hai. Cần quản lý từng instance theo serial và GPIO. Kiểm tra ba DHT11 trên D1, D2, D5 cùng một ESP8266, đổi chân qua cấu hình động không nạp lại firmware, khởi động lại, đối chiếu từng cặp kênh nhiệt độ và độ ẩm theo serial cùng ACK đúng version/hash. SOIL_MOISTURE dùng A0. HARDWARE VERIFICATION REQUIRED.

**Video — IMPLEMENTED, TESTED bằng fixture/FFmpeg và PostgreSQL.** Pi dọn cả hai tiến trình capture/encoder khi một bên đã thoát hoặc ghi trạng thái FINALIZING lỗi; clip được giữ/quarantine, không ảnh hưởng queue cảm biến. Backend kiểm rental tại thời điểm bắt đầu và toàn khoảng quay trên Create/Append/Complete, vì chỉ kiểm GET policy không đủ chặn gọi trực tiếp API. Clip hợp lệ gửi muộn sau hết hạn tự nhiên vẫn được nhận; quyền tài nguyên bị thu hồi vẫn chặn. Khoản thu/lịch/nhiệm vụ không tự thay đổi. Xem [device media](DEVICE_MEDIA.md).

**Schema.** Snapshot EF ghép đủ hai phía; 39 thao tác từ scaffold kiểm tra đều đã tồn tại trong các migration IoT nên không thêm migration trùng. Không xóa/squash migration đã có. Giữ cả sửa dấu chấm phẩy trong `B913InstallationDriverCatalog` từ remote và migration `NormalizeSoilMoistureDriverCode` của remote; việc chuẩn hóa mã installation không đổi ID catalog firmware. Test nâng cấp SKU cũ giữ dữ liệu và binding null đã đạt; rollout trên staging thật còn UNVERIFIED.

**Bằng chứng phần mềm.** Lượt kiểm tra sau ghép: 12 test PostgreSQL tập trung media/inventory; Pi 458 test, simulate/dry-run, wheel cài riêng; firmware 17 lượt host test từ 13 nguồn, hai build demo/physical và bốn kiểm tra interop Pi↔C++ đã đạt. FrontEnd 132 Node +353 component tests, chín ca Edge fixture ở 1440/768/390 px đã đạt. Toàn bộ Backend Release trước lần ghép PR34 đạt 399 unit +499 integration =898 test, không fail/skip; integration 35,46 phút trên PostgreSQL cô lập. Sau đó đã ghép PR34 (`3a03700`) không có conflict. Người dùng yêu cầu không chạy thêm test/build và push trực tiếp, nên phần thay đổi PR34 trên model IoT hợp nhất chưa được build/test lại. FrontEnd sau PR35 (`62eba61`) đã đạt 132 Node +354 component tests, lint/build và 9 Edge fixture. Báo cáo chi tiết tại workspace `docs/development/IOT_INTEGRATION_REPORT.md`.

**Giới hạn/PENDING.** HTTP, hardware I/O, flash và Backend trong interop firmware được mock; không phải một phiên end-to-end trên toàn bộ thiết bị thật. Chưa đo heap đỉnh, mất nguồn thật, camera CSI, systemd permissions, WAN/routing, nhiệt/nguồn hoặc giải mã video từ camera thật trên website. Pi giữ unavailable-controller boundary, chưa có bộ điều khiển UAV thay thế; các chuyến B9.8 và readiness offline cần tích hợp/kiểm chứng riêng. Không triển khai Pixhawk/MAVLink hoặc bật bay trong Phase14. Những mục B9.7–B9.9 bên trên tiếp tục do nhóm MF02/phần cứng nghiệm thu, không được đánh dấu hoàn tất chỉ bằng mock.
### Phương án thuê từ báo cáo khảo sát cấp trang trại

MF01 có thể duyệt báo cáo chứa UAV và UAV Gateway cấp trang trại, đồng thời tạo phương án, giữ tồn theo SKU và ghi nhận tiền cọc trong cùng giao dịch. Các dòng cấp trang trại có `EquipmentScope = FARM` và `SurveyZoneId = null`. Điểm lắp đặt, serial, phân công KTV và kết quả kiểm thử lắp đặt thuộc các bước sau.

Phương án có thiết bị cấp Farm giữ tồn 48 giờ kể từ khi duyệt và gửi link PayOS đến email trên hồ sơ, kể cả khi khách chưa có tài khoản. Khi PayOS xác nhận đã hết hạn và chưa thu tiền, tồn tạm được giải phóng. Giao dịch chưa xác minh vẫn chờ đối soát. Webhook hợp lệ xác nhận giữ tồn và xếp hàng gửi biên nhận một lần theo giao dịch. Admin tiếp tục xác nhận hồ sơ đã đặt cọc để cấp tài khoản FarmOwner nếu cần và chuyển sang quy trình lắp đặt. Quyền thao tác thực địa MF02 áp dụng theo luồng lắp đặt hiện hành.

### Điều khoản mặc định MF01 V1.0

Admin khởi tạo hồ sơ và 19 điều khoản qua `POST /api/electronic-rentals/terms/initialize`. Khi đã có phiên bản, thao tác này trả phiên bản hiện hành. `GET /api/electronic-rentals/terms/history` và `GET /api/electronic-rentals/terms/{version}` phục vụ xem bản lưu. Các PDF tiếp tục dùng snapshot và ID phiên bản được ghi tại thời điểm phát hành.

Bộ điều khoản ghi ba chuyến UAV mỗi ngày, video miễn phí tối đa 21 video trong bảy ngày đầu, lưu video 30 hoặc 90 ngày và mua thêm chuyến bay. Việc khởi tạo bộ điều khoản không kích hoạt lịch bay, ghi video, lưu trữ hoặc thanh toán dịch vụ UAV. Phần tích hợp vận hành UAV và lưu trữ tiếp tục theo phạm vi MF02/B10. Bảo hành và lịch bảo trì lấy mốc từ luồng kích hoạt hiện hành. Thu hồi từng Zone dùng quy trình B9.8 hiện có.

### IoT Phase14 · Xác minh bổ sung sau PR34 — 07/12/2026

**SOFTWARE VERIFIED trên commit `5473f66d05c53cb7815c8c1b220afc562befb9d9`.** [Backend CI run47767769016](https://github.com/ductrong1710/GFA26SE110/actions/runs/47767769016) đã restore/build Release, kiểm EF và chạy399unit+506integration=905test thành công,0fail/skip, PostgreSQL18 cô lập. Build0warning/error, EF không có model changes; integration13m38s. Kết quả này khép khoảng trống sau PR34 được nêu ở phần lịch sử phía trên.

Local chạy lại restore/Release build (0warning/error,85,80s),399unit và EF đạt. Sau khi xác minh CI toàn suite đúng SHA đã hoàn tất, chủ động dừng lượt integration local trùng sau83ca; lượt local là ABORTED, không tính full PASS. Không thay source/API/schema/migration; không chạy DB nghiệp vụ. Frontend/Pi/ESP không đổi source nên giữ kết quả kiểm tra trước, không tuyên bố đã chạy lại trong lượt này.

**HARDWARE NOT VERIFIED.** Các giới hạn phần cứng/controller/rollout bên trên giữ nguyên. Roadmap dừng tại Phase14, không có Phase15. Lượt xác minh bổ sung chỉ cập nhật tài liệu, không commit/push/merge. Báo cáo đầy đủ tại workspace `docs/development/PHASE_14_POST_MERGE_VERIFICATION.md`, bằng chứng `.iot-phase14-final/`.


## Dynamic Configuration — MF01 bàn giao MF02 ngày 15/12/2026

Phần này thay thế hướng dẫn yêu cầu KTV mở wizard cho mỗi lần lắp đặt mới có khảo sát. Các API kỹ thuật và Quick Setup bên dưới vẫn phục vụ khởi tạo, bảo trì và đối soát. IMPLEMENTED chỉ xác nhận đã có mã trong phạm vi ghi rõ. PARTIAL là có một phần đường truyền. PENDING là phần tích hợp chưa thấy trong các phiên bản đã đọc. HARDWARE VERIFICATION REQUIRED cần thiết bị thật và biên bản thử.

### IMPLEMENTED — Backend và giao diện MF01

#### Liên kết từ kho và vòng đời thiết bị

**IMPLEMENTED trong MF01.** Nhập kho một lần. `InventoryDevice.Id` là ID ổn định của thiết bị vật lý. `InventoryDevice.DeviceCode` là serial duy nhất. Mỗi lần cấp phát tạo phạm vi riêng qua `InstallationStockSerial.Id` → `InventoryDeviceId`. Setup lưu `StockSerialId` và `UavId` hoặc `GatewayId`. Không dùng ID cấp phát của hợp đồng cũ để điều khiển thiết bị vừa cấp lại.

1. GET `/api/installation-jobs/{jobId}/field-work` trả `canLinkFarm` và `devices`. KTV chọn thiết bị chính còn hiệu lực thuộc Farm, đúng vai trò UAV và UAV_GATEWAY. Một ứng viên được điền sẵn. Nếu có nhiều ứng viên, KTV chọn một cặp cho chuyến kiểm thử. Thiết bị dự phòng chỉ thay thế sau khi xử lý sự cố. Không cần nhập lại serial hay chọn Pi cho từng Zone.
2. PUT `/api/installation-jobs/{jobId}/field-work/connections/assign-uav` dùng ID của hai dòng cấp phát, `confirmFarm=true` và `expectedRevision` mới đọc. Không cần tọa độ UAV hoặc Pi. `farmLinked` phản ánh liên kết đã lưu. Ví dụ dùng ID công việc #2, chỉ gửi sau khi KTV xác nhận.

```json
{"expectedRevision":49,"uavSerialId":6,"uavGatewaySerialId":7,"confirmFarm":true}
```

3. Backend kiểm tra quyền, chuyến, trạng thái cấp phát, SKU, thiết bị đang sử dụng và khóa bay. Backend tìm theo serial, tái sử dụng bản ghi phù hợp hoặc tạo UAV và bộ thu ở trạng thái OFFLINE. Mã nội bộ mới dùng MF01-UAV-{InventoryDeviceId} và MF01-PI-{InventoryDeviceId}. Không suy ra mã từ serial khi tích hợp. Hãy lấy mã Gateway thực và credential được cấp cho chính identity đó. `Gateway.UavId` lưu quan hệ gắn Pi trên UAV, AssetHistory lưu thay đổi. Pi không có tọa độ riêng. API cũ không kèm tọa độ vẫn phục vụ các setup có sẵn.
4. Pi phụ trách các Sensor Gateway thông qua GatewaySensorRegistration (UavGatewayId, SensorGatewayId, SensorNodeId). Mỗi Sensor Gateway thuộc Zone và có nhiều serial cảm biến, mỗi serial dùng chân riêng. Không gắn trực tiếp Sensor Gateway vào UAV. Nếu đã có FieldWiring, Backend xử lý lại từ bản nháp trong giao dịch xác nhận cặp, giữ nguyên tọa độ và chân đã lưu.
5. Khi SKU có DriverCode và BoardProfile hợp lệ nhưng còn thiếu định nghĩa driver firmware đã phát hành, cụm chỉ ghi nhận đấu nối vật lý. setupIssues cho biết cần bổ sung catalog và dùng Thử lại. Chưa có setupSensors thì chưa có cấu hình firmware sẵn sàng cho luồng tự động. Thiếu credential không ngăn lưu liên kết. Kiểm tra piCredential, credential và ACK trước khi vận hành. Việc KTV lưu ngoại tuyến ở đây nghĩa là phần cứng có thể chưa online, ứng dụng KTV vẫn phải gọi được Backend.

   **IMPLEMENTED ở Backend.** Mặc định Sensor Gateway dùng NodeMCU ESP8266 khi SKU chưa có board. Từ `DriverCode` của SKU, tra `GET /api/installations/hardware-catalog` để đối chiếu tín hiệu. Backend chọn đúng một định nghĩa ACTIVE khớp mã và giao diện trên ESP8266. Khi đã có báo cáo qua Pi liên kết, phải khớp cả firmware và manifest hash, loại báo cáo demo. Khi thiếu hoặc mơ hồ, bổ sung bản phát hành và báo cáo thật rồi thử lại. `FirmwareDriverId` chỉ dùng cho SKU cũ thiếu mã. Không yêu cầu chọn driver trong kho.

   **PARTIAL trên firmware, HARDWARE VERIFICATION REQUIRED.** Trọng xác minh Raspberry Pi Zero 2 W và revision ESP8266 thực tế. Tên Pi 4 trên SKU không xác nhận model. Mỗi DHT11 trên D1, D2, D5 cần instance và serial riêng theo BoardProfile. **PENDING** kiểm chứng nhận cấu hình, lưu sau mất nguồn, ACK đúng phiên bản/hash, thu thập và đồng bộ từng serial qua Pi. Trạng thái liên kết, xác thực, ACK nhận cụm, ACK áp dụng và kiểm thử đạt là các bước riêng.
6. Khi thay UAV hoặc Pi đã liên kết do lỗi, gỡ liên kết đang dùng, lưu lịch sử và đánh dấu cụm cũ hết hiệu lực. Xác nhận cặp với serial thay thế hợp lệ để tạo lại cấu hình cho các Zone. Giữ nguyên FieldWiring khi chỉ thay thiết bị cấp Farm. Khi thu hồi, hoàn tất quy trình thu hồi, giải phóng setup, liên kết và quyền cũ trước khi cấp lại. Khi sửa chữa cùng thiết bị, giữ ID kho và serial. Nếu thay phần cứng, dùng ID kho và serial của thiết bị thay thế. Kiểm tra lại quyền, khóa, cấu hình, ACK và dữ liệu đo trước nghiệm thu. Không sao chép bí mật của thiết bị cũ. Khi thay Sensor Gateway, thu hồi đăng ký cũ của công việc. Xác nhận serial thay thế và đấu nối thực tế trước khi đăng ký lại với Pi. Không đăng ký spare chưa dùng.

#### Từ FieldWiring đến cấu hình động

1. KTV được phân công xác nhận vị trí, chọn serial Sensor Gateway, serial cảm biến cùng Zone và chân một lần. Có thể lưu đấu nối trước khi ghép Pi.
2. PUT `/api/installation-jobs/{jobId}/field-work/reports/draft` lưu danh sách đấu nối hiện hành. Ví dụ tối giản cho một cặp dùng ID serial kho, không phải ID IoT.

```json
{"expectedRevision":7,"complete":false,"wiring":[{"gatewaySerialId":11,"sensorSerialId":21,"pin":"GPIO5"}]}
```

3. `InstallationFieldRepository.Reports.cs` và `.Automatic.cs` chuyển FieldWiring thành FieldClusterInput. `SaveClusterAsync` lưu InstallationGatewayConfiguration cho từng Sensor Gateway, gồm Farm, Zone, UAV, Pi, vị trí, danh sách sensor, signalPin và setupSensors. Backend kiểm tra BoardProfile, driver ACTIVE của SKU, chân, các kênh đo và phạm vi. Lỗi chuẩn bị từng gateway được tách bằng savepoint. Xem setupIssues theo gatewaySerialId. Sau khi khắc phục, PUT cùng route với `{"expectedRevision":8,"complete":false,"retryAutomaticSetup":true}` dùng lại bản đấu nối đã lưu.
4. Khi có registration và capability thật phù hợp, `SaveDynamicSensorsCoreAsync` sinh SensorConfigurationRevision. Nếu ESP chưa báo capability, Pi nhận cấu hình cụm trước và gọi reconcile sau. Không tạo manifest, credential, ACK hay dữ liệu đo giả. GET `/api/installation-jobs/{jobId}/device-setup/{serialId}` cho biết trạng thái cụm, revision, lỗi và các bước đang chờ. BootstrapReady chỉ phản ánh khả năng đọc bootstrap đúng mapping.
5. Cùng nội dung trong cùng bản lắp đặt được dùng lại. Khi đổi cảm biến, chuyển gateway hoặc đổi GPIO, cụm bị ảnh hưởng hết hiệu lực, các kênh không còn sử dụng được giải phóng. Khi thay thiết bị hỏng, xác nhận serial mới, vị trí và chân mới trước khi tạo lại cấu hình. Kiểm tra lại cả gateway nguồn và đích. Lịch sử vẫn còn nhưng snapshot cũ không chứng minh kết quả cho cấu hình mới. Kể cả khi byte firmware giống nhau, bản lắp đặt mới cần xác nhận lại sau khi cụm cũ hết hiệu lực.

### Hai lớp cấu hình và ACK

Dùng DeviceAuthentication với `X-Gateway-Code` và `X-Api-Key` của đúng thiết bị cho các API /api/device. Ví dụ bên dưới minh họa dữ liệu, bỏ lớp ApiResponse khi có. ID, serial, thời gian và chuỗi giữ chỗ phải lấy từ phản hồi thật. Không dùng hash minh họa để gửi ACK.

| Lớp | Tải và xác nhận | Ý nghĩa |
| --- | --- | --- |
| InstallationGatewayConfiguration | GET `/api/device/installation-configurations`, POST `/api/device/installation-configurations/{configurationId}/acknowledge` với `{"version":3,"hash":"<cluster-sha256>"}` | Mỗi identity xác nhận đúng phiên bản cụm. Backend ghi uavGatewayAcknowledgedAt cho Pi và sensorGatewayAcknowledgedAt cho Sensor Gateway. Pi không thể xác nhận hộ ESP bằng credential Pi. |
| SensorConfigurationRevision | GET `/api/device/gateways/{gatewayId}/sensor-configurations?afterId=0`, POST `/api/device/gateways/{gatewayId}/sensor-configurations/{configurationId}/ack` | Pi được liên kết chuyển kết quả áp dụng của ESP. SensorProvisioningReceipt ghi APPLIED hoặc ERROR cho revision, Sensor Gateway và Node cụ thể. Không thay thế ACK cụm. |

Ví dụ một phần tử cấu hình cụm. ConfigVersion và ConfigHash ở lớp này là version và hash. configurationId trong InstallationTest là id của cụm.

```json
{
  "id": 31, "jobId": 2, "version": 3, "hash": "<cluster-sha256>",
  "configuration": {
    "farmId": 1, "zoneId": 3, "mountedUavId": 4, "uavGatewaySerialId": 10, "uavGatewaySerial": "PI-01",
    "sensorGatewaySerialId": 11, "sensorGatewaySerial": "SG-01", "sensorGatewaySku": "PILOT-SENSOR-GW-01",
    "nodeCode": "MF01-SG-8", "latitude": 10.8784, "longitude": 106.6860, "wiringValidated": true,
    "sensorBoardCode": "NODEMCU_V2_ESP12E",
    "sensors": [{"setupId":41,"serialId":21,"serial":"DHT-01","sku":"PILOT-DHT11-01","driverCode":"DHT11",
      "latitude":10.87841,"longitude":106.68601,"signalPin":"GPIO5",
      "channels":[{"measurementCode":"air_temperature","channelCode":"mf01_21_air_temperature"},{"measurementCode":"air_humidity","channelCode":"mf01_21_air_humidity"}]}],
    "setupSensors": [{"serialId":21,"pins":{"data":"5"},"channels":{"TEMPERATURE":"mf01_21_air_temperature","HUMIDITY":"mf01_21_air_humidity"},"samplingIntervalMs":60000,"configuration":{"enabled":true,"pin":5}}]
  },
  "savedAt":"2026-12-15T01:00:00Z","uavGatewayAcknowledgedAt":null,"sensorGatewayAcknowledgedAt":null,"requiresReview":false,"servicePlanId":null
}
```

Lớp động có configurationId, jobId, version, payloadHash, payloadJson, status, errorCode, acknowledgedAt. ConfigVersion và ConfigHash của firmware là version và payloadHash riêng. Kiểm tra SHA-256 trên byte UTF-8 của chuỗi payloadJson nguyên gốc. Không parse rồi serialize lại để tính hash. Ví dụ nội dung **sau khi giải mã** payloadJson, trình bày lại cho dễ đọc.

```json
{
  "schemaVersion":1,"measurementSchemaVersion":2,"farmId":1,"zoneId":3,
  "sensorGatewayId":8,"sensorGatewayCode":"MF01-GW-11","sensorNodeId":9,"sensorNodeCode":"MF01-SG-8",
  "boardType":"ESP8266","firmwareVersion":"1.1.0","manifestHash":"<manifest-sha256>",
  "sensors":[{"serialId":21,"setupId":41,"serial":"DHT-01","driverId":6,"driverCode":"DHT11","driverVersion":"1.0.0",
    "pins":{"data":"5"},"channels":{"TEMPERATURE":"mf01_21_air_temperature","HUMIDITY":"mf01_21_air_humidity"},
    "samplingIntervalMs":60000,"configuration":{"enabled":true,"pin":5}}]
}
```

Đối chiếu `InstallationConnectionContracts.cs`, `DynamicSensorContracts.cs`, `AutomaticWiring.cs` và fixture `tests/FarmMonitoring.IntegrationTests/Fixtures/esp8266-driver-manifest.json`. Dùng mapping do Backend trả về. Profile NodeMCU nêu trên dùng D1/GPIO5, D2/GPIO4, D5/GPIO14, D6/GPIO12, D7/GPIO13 cho DHT11 theo manifest mẫu. SOIL_MOISTURE dùng `"pins":{"adc":"A0"}`, pin cấu hình là chuỗi A0, kèm enabled, dryAdc, wetAdc, disconnectedLow và disconnectedHigh từ schema. Không trùng chân trong cùng gateway. Kiểm tra lại trên board thật trước khi đấu.

### PARTIAL — Pi, bootstrap, truyền cục bộ và offline

Đối chiếu mã tại `origin/pi` (18d7f5f) và `origin/ESP6288` (7f18f77). Các nhận xét dưới đây giới hạn ở hai phiên bản đó.

- `gateway/backend/managed_setup.py` đọc GET `/api/device/gateways/{gatewayId}/installation-setup-targets`, publish PUT `/api/device/gateways/{gatewayId}/installation-jobs/{jobId}/sensor-bootstrap/{sensorGatewayId}`, POST `/api/device/gateways/{gatewayId}/installation-jobs/{jobId}/sensor-bootstrap/{serialId}/reconcile` với `{}` sau khi có capability. Phân biệt sensorGatewayId IoT với serialId kho. Khi 409, tải lại mapping và điều kiện hiện hành.
- Quản trị viên có ManageDevices dùng GET `/api/sensor-nodes/{nodeId}/bootstrap`. GET `/api/installation-jobs/{jobId}/field-work/sensor-gateways/{serialId}/bootstrap` và POST `/api/installation-jobs/{jobId}/device-setup/{serialId}/prepare` vẫn chịu quyền hiện có. Đề xuất nhân sự kỹ thuật được cấp quyền thực hiện Quick Setup lần đầu hoặc sau đổi identity/secret. Không đưa secret vào log, bảng trạng thái hay tài liệu.
- `gateway/backend/provisioning.py` kiểm tra đích và hash, trao đổi trực tiếp với ESP qua GET/PUT `/config` có nonce và X-Provisioning-Signature. Envelope PUT là `{"schemaVersion":1,"configurationId":52,"version":2,"payloadHash":"<revision-sha256>","payloadJson":"<chuỗi JSON nguyên gốc>"}`. ESP nhận qua Pi. Giới hạn envelope phía Pi 6144 byte có thể nhỏ hơn payload 65536 byte phía Backend.
- `src/provisioning/ConfigurationManager.cpp` có kiểm tra cấu hình, lưu và phục hồi bản cục bộ. Pi chuyển kết quả qua outbox SQLite provisioning-ack. Ví dụ body cho revision 52 sau khi ESP thực sự áp dụng là `{"version":2,"payloadHash":"<revision-sha256>","sensorGatewayId":8,"sensorNodeId":9,"status":"APPLIED","errorCode":null}`. Nếu thất bại, gửi ERROR với mã thực tế như APPLY_FAILED. Không coi HTTP tải thành công là đã áp dụng.
- Pi hiện yêu cầu offer online mới để tránh phát cấu hình bị thu hồi. Outbox ACK và lưu cấu hình trên ESP chưa bảo đảm chuyến bay mất mạng có thể cấp cấu hình mới. Cần thống nhất cơ chế tải trước, lưu an toàn, thời hạn, thu hồi và kiểm tra đúng target trước khi dùng offline.

### InstallationTest — điều kiện và đồng bộ

**IMPLEMENTED ở Backend.** KTV GET/POST `/api/installation-jobs/{jobId}/field-work/tests`, POST với executionId UUID và expectedRevision. Chỉ chuẩn bị bay MF01 sau khi xác nhận đủ vị trí, đấu nối khớp cấu hình cụm hợp lệ, Pi được khởi tạo và liên kết, có credential hoạt động và ACK đúng cụm. Giữ điều kiện quyền, trạng thái công việc, chuyến thực địa và khóa UAV. ESP có thể báo capability, nhận revision và ACK sau khi bắt đầu bay. Không áp dụng ngoại lệ này cho cấu hình cũ không có setupSensors hoặc luồng vụ mùa.

Pi GET `/api/device/installation-tests` lấy attempt, executionId, snapshot.configurations, channels và requests. POST `/api/device/installation-tests/{attemptId}/events` theo trạng thái flight-start, flight-end, sync-start, records, sync-complete hoặc sync-failed. Ví dụ một bản ghi trong lô, chưa đủ để kết luận DHT11 đạt.

```json
{"executionId":"de6d9050-66ef-4c93-b248-7cd54d12a71b","action":"records","requestId":"569d952e-8118-451b-8076-d35cd7aaf9e6",
 "records":[{"key":"k1","configurationId":31,"configurationHash":"<cluster-sha256>","serialId":21,"channelCode":"mf01_21_air_temperature","sampleKey":"s1","value":27.4,"measuredAt":"2026-12-15T01:15:00Z"}]}
```

Giữ executionId, requestId thật của lượt đồng bộ, khóa bản ghi ổn định khi gửi lại, cùng sampleKey cho các kênh của một mẫu. Lưu dữ liệu đến khi Backend trả receiptKeys. Đối chiếu đủ khóa khi sync-complete. KTV POST `/api/installation-jobs/{jobId}/field-work/tests/{attemptId}/retry` với requestId UUID khi trạng thái cho phép. Xem `InstallationTestContracts.cs` và `InstallationFieldRepository.Testing.cs`.

**Công nhận đạt** cần cả ACK cụm của hai identity, APPLIED đúng Pi, ESP, Node, revision, version và hash hiện hành khớp đấu nối, dữ liệu đo thật hợp lệ đúng kênh, mẫu và thời gian, đồng bộ hoàn tất và đủ các điều kiện kiểm thử hiện hành. Đẩy ACK trước khi chốt đồng bộ. Synchronized riêng lẻ chưa xác nhận mọi cảm biến Passed. Không dùng kết quả đã hết hiệu lực cho nghiệm thu.

### Việc Trọng cần thực hiện

| Trạng thái | Công việc và bằng chứng cần bàn giao |
| --- | --- |
| PENDING | Chưa thấy client đầy đủ cho installation-configurations và installation-tests trong mã Pi đã đọc. Hoàn thiện tải cụm, ACK Pi, đường ACK cụm xác thực của ESP, thực thi attempt, gửi sự kiện, đồng bộ sau bay và retry không nhân bản. Không dùng credential Pi thay ESP. |
| PARTIAL | Kiểm tra bật managed setup, tải, lưu, truyền offer, phát lại outbox khi nối mạng. Đối chiếu `gateway/sensors/collection.py`, `gateway/storage/migrations/003_offline_collection.sql` với snapshot và receiptKeys. Thử thu hồi cấu hình khi Pi mất mạng. |
| PARTIAL | Firmware ESP8266 **phải hỗ trợ nhiều cảm biến cùng loại trên một Sensor Gateway** trong giới hạn phần cứng, BoardProfile, driver và GPIO. Thay giới hạn dhtSeen/soilSeen bằng quản lý instance riêng theo serial, GPIO và channel mapping. Kiểm tra hai DHT11 trên GPIO5 và GPIO4 cùng lúc, mỗi cảm biến trả đúng hai kênh riêng. Profile chỉ có một A0 nên chỉ một đầu đo analog trên A0. Lưu bền, khôi phục sau mất nguồn, chỉ ACK APPLIED khi áp dụng đầy đủ. Nếu cấu hình vượt khả năng phần cứng, trả ERROR. |
| PENDING | Tích hợp Pixhawk trong MF02 với vòng đời InstallationTest. Đối chiếu `gateway/missions/engine.py` và `gateway/missions/ground.py`, kiểm tra điều kiện an toàn, thời điểm bay thật, hủy và kết thúc chuyến. |
| HARDWARE VERIFICATION REQUIRED | Xác minh model và revision ESP8266, model Raspberry Pi, BoardProfile, GPIO, điện áp A0, hiệu chuẩn đất, phiên bản firmware và manifest thực. Ghi bằng chứng Pi tải, ESP áp dụng, mất nguồn, đổi sensor, đổi chân, ACK sai bị từ chối, đo nhiều kênh và đồng bộ sau bay. Chưa xác nhận phần cứng hay chuyến bay thật. |

## One-click ESP8266 bootstrap
IMPLEMENTED: Pi publish trusted credential hiện có qua device-authenticated PUT sensor-bootstrap; Admin GET bootstrap để Copy; ESP Preview/Save dùng DeviceSettings. Contract và cấu hình kho: [API](../api/API.md#esp8266-bootstrap-schemaversion-1). Luồng đầy đủ: [MF01](../business/MF01_BUSINESS_WORKFLOWS.md#one-click-esp8266-bootstrap--implemented-hardware-unverified).
PENDING (người vận hành Pi/Backend): cấp AP profile thật, publish sau mọi rotation, persist/bảo vệ Data Protection key ring và volume bootstrap; không commit secrets. UNVERIFIED: AP/registration/signed ACK/measurement trên phần cứng thật và restart nhiều Backend instance. Không có quyền tự động cấp phát hoặc bỏ rental guard cho thiết bị chưa được lắp đặt. Cấu hình driver/GPIO tiếp tục theo signed runtime provisioning, không nằm trong bootstrap.


### Bằng chứng kiểm thử bootstrap (2026-12-11)
- Backend: 22 unit case mới đạt (validation, gateway/identity scope, role/pending scope, TTL, encrypted-file restart/corruption). API Release build đạt khi dùng override cục bộ `-p:NuGetAudit=false`; build thông thường bị NU1903 Microsoft.Bcl.Cryptography 10.0.2 và NU1902 Microsoft.Extensions.Identity.Core 10.0.12 chặn. Không sửa hoặc tắt audit trong repo/CI; dependency cần được xử lý riêng. Chưa chạy HTTP integration/PostgreSQL cho endpoint mới.
- Pi: 6 publication tests đạt; ESP: DeviceSettings/SetupPortal host tests đạt. PlatformIO nodemcuv2 và nodemcuv2_physical đều build đạt. RAM/flash tĩnh lần lượt 48144/416755 byte và 48552/419235 byte; không phải peak heap đo trên board.
- Frontend: 3 Vitest case đạt, build đạt (còn cảnh báo chunk), kiểm tra oxlint có mục tiêu không báo lỗi. Edge fixture browser kiểm Copy/masking/error/clipboard và firmware Paste/invalid JSON/Preview/Save ở 1440/768/390 px đạt; API đều intercepted. Không xác nhận trang chi tiết đầy đủ bằng backend thật hoặc phần cứng end-to-end. Hướng dẫn browser harness trong FrontEnd README.

### Installation-scoped Quick Setup handover
IMPLEMENTED: endpoint setup-targets và publish theo installation job; KTV copy ngay card ESP8266 bằng endpoint riêng. Pi CLI thêm --job-id, JSON firmware không thay đổi. Quy tắc cũ chỉ dùng collection-targets được giữ cho export vận hành; setup trước nghiệm thu dùng scope installation độc lập, không mở collection. Người vận hành cần cập nhật Backend/Frontend/Pi cùng phiên bản, lưu cấu hình cụm và publish lại theo job; không cần đổi ESP schema.
TESTED: Backend build; unit bootstrap/store; Pi bootstrap tests; frontend targeted tests và browser API fixtures ở 1440/768/390. BLOCKED: HTTP PostgreSQL integration mới do thiếu disposable PostgreSQL. UNVERIFIED: thiết bị thật, full job page với API thật, registration/signed ACK sau paste. Người vận hành chịu trách nhiệm AP profile/trusted-node/key ring thực tế và xác minh phần cứng trước triển khai.

### Wizard / managed enrollment handover
IMPLEMENTED: metadata/prepare/managed targets/reconcile, Pi opt-in managed credential store + lease, Wizard ba bước. Không EF/SQLite migration. Cần cập nhật Pi nhánh pi, không thay bằng RaspberryPi cũ. PENDING: executor installation ground test và telemetry lỗi enrollment cụ thể tới UI. UNVERIFIED: SQL integration và hardware. Checklist nâng cấp/cấu hình và phạm vi còn thiếu: [Device Setup Workflow](../DEVICE_SETUP_WORKFLOW.md). Không tuyên bố E2E đã đạt.

## MF01 · Thiết lập trước ghép UAV

Đã tách xác nhận Pi khỏi ghép UAV. Giữ API key, managed setup, bootstrap và provisioning ký số hiện hành. Không dùng installation-setup-targets thay collection-targets. Khi đổi sang cấu hình bay, lấy lại phiên bản cụm và ACK theo hash mới.

**IMPLEMENTED Giai đoạn 3–5 trên Pi** — Worker kiểm tra quyền online theo phiên, lưu mẫu trước ACK ESP và giữ payload qua restart trong outbox riêng. Đối soát theo receipt bản ghi, dừng khi mất phạm vi. Không chuyển bản ghi sang dữ liệu vận hành, không suy ra cảm biến đạt từ ACK.

### Giai đoạn 2 — Installation Ground Test

**IMPLEMENTED** trên Backend Development và Testing. Xem [hợp đồng đầy đủ](../api/API.md#mf01-installation-ground-test). Thêm migration InstallationGroundTests cho sessions, batches và records. Worker dùng installation-ground-tests/next, kiểm tra phạm vi online, start, records và complete hoặc failure. Gửi endCollection=true cùng lô cuối. Không gửi flight event. Không chuyển các mẫu sang outbox vận hành.

**UNVERIFIED** thiết bị thật, mất nguồn thực, chuyển mạng, độ lệch đồng hồ và tương thích qua mạng thật giữa Pi và Backend. Không mở trên hệ thống thật.

**TESTED Giai đoạn 2 (trước thay đổi 2.1)** 16/12/2026 trên Release. 17 ca unit về lifecycle, bằng chứng, hash và kiểm thử bay. Một kịch bản OnlineConsultationReportTests (groundTest=true) trên PostgreSQL 18 dùng một lần xác nhận Farm chờ kích hoạt bị chặn, sau đó dùng Farm hoạt động trong fixture để kiểm tra Pi chưa ghép, sai Zone/Farm, hai ACK, tranh chấp phiên, rollback lô lỗi, replay, niêm phong, thử lại, hết hạn và thu hồi. Chưa kiểm tra giới hạn HTTP 256 KiB trên Kestrel vì TestServer không hỗ trợ tính năng này.

### Giai đoạn 2.1 — Farm mới chưa kích hoạt

**IMPLEMENTED** trong Development và Testing. Thay thế giới hạn Farm chờ kích hoạt của Giai đoạn 2 với [phạm vi cấp cấu hình theo hồ sơ lắp mới](../api/API.md#mf01-21--provisioning-trước-kích-hoạt). Khi mất phân công, kết thúc chuyến, hủy hồ sơ, thay thiết bị, thu hồi registration/credential hoặc đổi cấu hình, dừng tải và ACK phiên bản cũ. Không suy từ setup-targets ra quyền thu, sync, bay hay quyền thuê. HTTP 403 ở collection-targets và sync online khi chưa có quyền thuê là điều kiện dự kiến. Không chuyển sang offline grant hoặc thử lại bằng danh tính khác.

Áp dụng migration ReleaseSealedGroundGateway sau InstallationGroundTests trong database kiểm thử. Worker phải lưu sessionId, executionId và requestId trước khi gọi complete. Khi mất phản hồi, replay hoặc GET theo ID dù /next trả null hay phiên khác. Phiên đã niêm phong nhả Pi và không hết hạn theo expiresAt. Từ Giai đoạn 6, kiểm tra receipt ngay cả khi complete trả FAILED. Dùng expiresAt từ Backend, không hardcode 15 phút. Không thay đổi hash, sample key, receipt hoặc nonce.

**TESTED 2.1** 16/12/2026. Build Release và EF snapshot đạt. 17 unit đạt. PostgreSQL 18 dùng một lần có 12/13 ca đạt ở lượt đầu, sau khi sửa assertion quyền vận hành thành HTTP 403, riêng ca còn lại groundTest=true đạt 1/1. Kiểm tra Farm chưa kích hoạt xuyên suốt, Pi không ghép UAV, managed targets, tải cấu hình, hai ACK, chặn sai Farm/Zone, hủy hồ sơ, thu hồi credential/registration, chặn sync online và collection-targets, nhả Pi và giữ sealedAt sau hạn thu. Có kiểm thử hồi quy cho Farm hoạt động và hai ca thay thế MF03.

**UNVERIFIED** chữ ký và nonce trên thiết bị thật, đua thu hồi đồng thời với ACK, toàn bộ MF03, rollback chỉ mục sau khi một Pi đã có nhiều phiên niêm phong. Trước khi hạ migration, kiểm tra dữ liệu vì chỉ mục cũ không cho phép nhiều phiên SYNCING trên cùng Pi.

### Giai đoạn 6 — Backend đánh giá từng cảm biến

**IMPLEMENTED trong Testing.** POST complete niêm phong, kiểm tra tập khóa và chốt VERIFIED hoặc FAILED trong một giao dịch. Không cần migration mới. Đọc [kết quả từng cảm biến](../api/API.md#mf01-installation-ground-test) từ GET chi tiết phiên của KTV. Backend lưu kết luận phiên và dựng lại kết quả theo snapshot, bản ghi đã khóa cùng receipt gốc. Khi bổ sung quy tắc mới cần bảo toàn cách đánh giá dữ liệu lịch sử.

**TESTED 16/12/2026.** Build Release, 28 kiểm thử đơn vị có liên quan và một kịch bản HTTP groundTest=true trên PostgreSQL 18 dùng một lần đạt. Kịch bản xác nhận chốt thành công, thiếu kênh, SENSOR_ERROR, replay, mất ACK và đổi cấu hình sau khi nhận mẫu, hết hạn, thu hồi registration và giữ lịch sử. Trong lúc khởi tạo database tạm, ConsultationAssignmentWorker và InstallationTestDeadlineWorker ghi SQLSTATE 42P01 trước khi các bảng tương ứng sẵn sàng. Không sửa fixture khởi động host trong giai đoạn này. Kiểm tra riêng Pi với SQLite tạm và transport giả lập cho cả VERIFIED và FAILED khi nhận phản hồi ngay hoặc mất phản hồi rồi khởi động lại.

### Giai đoạn 7 — Màn hình của KTV

**IMPLEMENTED** trong tab Kiểm thử của công việc lắp mới. Frontend hiển thị tiến độ và kết quả theo serial, kênh, giá trị, lý do lỗi và phạm vi còn hiệu lực. Không dùng kết quả này để hoàn tất kiểm thử bay. Điều kiện kết nối là của toàn nhóm đã chọn. Khi cần khoanh vùng, KTV chọn một bộ thu và xem lại trạng thái trước khi mở phiên. Web chỉ dùng quyền theo công việc. Không cấp cho trình duyệt khóa hoặc quyền của Pi.

**TESTED** bằng API giả lập. Xem [luồng MF01](../business/MF01_BUSINESS_WORKFLOWS.md) và `e2e/installation-ground-tests.spec.js` ở Frontend. **UNVERIFIED** liên thông Pi–Backend qua HTTP thật, phần cứng, chạy đồng thời và dữ liệu SYNCING đã niêm phong từ bản Testing cũ.

### Giai đoạn 8 — Đối chiếu giữa các thành phần

**TESTED trong môi trường cách ly.** Ca HTTP `OnlineConsultationReportTests` với `groundTest: True` dùng TestServer, PostgreSQL 18 tạm và thiết bị thử nghiệm. Kịch bản kiểm tra Farm chờ kích hoạt, Pi chưa ghép, PUT driver catalog, lỗi phạm vi, hash, thời gian, hai ACK, replay, đối soát và đánh giá từng kênh. Khi thu hồi đăng ký lúc RUNNING, phiên mất hiệu lực, ghi thêm bị từ chối, kết quả đã chốt giữ nguyên. Không có thêm bản ghi SensorReadings hoặc lượt kiểm thử bay.

**Cách tái lập** với các checkout Backend, Frontend và Pi cùng cấp. Dùng Release đã build từ đúng mã nguồn hiện tại, test dependencies của từng checkout và PostgreSQL 18 riêng qua harness. Chạy từ thư mục Backend bằng PowerShell. Thay đường dẫn các checkout và thư mục chứa initdb theo máy. Chỉ dùng file mới của một lượt đạt đúng một ca, không dùng lại file còn sót từ lần chạy trước.

```powershell
$env:SMARTFARM_EXPORT_GROUND_FIXTURE = '1'
$since = [DateTime]::UtcNow
./scripts/Test-Postgres.ps1 -PostgresBin D:/IDECode/PostgreSQL/18/bin -Configuration Release -NoRestore -NoBuild -TestProject FarmMonitoring.IntegrationTests -Filter 'FullyQualifiedName~OnlineConsultationReportTests.AssignedEngineerCan&DisplayName~groundTest: True' -LogName mf01-phase8.log
if (!$?) { throw 'Backend scenario failed' }
Remove-Item Env:SMARTFARM_EXPORT_GROUND_FIXTURE
$file = Get-Item tests/FarmMonitoring.IntegrationTests/bin/Release/net10.0/ground-wire.json -ErrorAction Stop
if ($file.LastWriteTimeUtc -lt $since) { throw 'Stale fixture' }
$env:SMARTFARM_GROUND_FIXTURE = $file.FullName
Push-Location ../RaspberryPi
try {
    .venv/Scripts/python.exe -B -m tests.verify_ground_contract $file.FullName
    if ($LASTEXITCODE) { throw 'Pi replay failed' }
} finally { Pop-Location }
$env:E2E_BUILD_PREVIEW = '1'
$env:E2E_SUITE = 'mock'
$env:E2E_BROWSER = 'msedge'
./scripts/Test-Postgres.ps1 -PostgresBin D:/IDECode/PostgreSQL/18/bin -Configuration Release -NoRestore -NoBuild -BrowserTests -FrontendPath ../PR51-FrontEnd -BrowserSpec installation-ground-tests.spec.js
```

Tệp JSON chỉ chứa dữ liệu fixture được chọn, không chứa thông tin xác thực HTTP. Dùng cửa sổ shell riêng và không đưa tệp vào Git. Worker Pi tính hash, ghi SQLite tạm, so receipt và phục hồi sau mất phản hồi complete. Ca lịch sử trên Edge dùng trực tiếp hai phản hồi KTV từ tệp. Khi không đặt `SMARTFARM_GROUND_FIXTURE`, ca này dùng fixture nội bộ của Frontend. Đường dẫn được chỉ định nhưng không hợp lệ sẽ làm ca thất bại.

**UNVERIFIED** trên phần cứng, truyền HTTP trực tiếp từ Pi, giới hạn request Kestrel, tính bền vững khi mất nguồn và tải đồng thời. Thực hiện [phiếu kiểm thử phòng lab](MF01_GROUND_TEST_CHECKLIST.md) trước khi xác nhận. Việc chạy lại bằng dữ liệu ghi sẵn không thay thế bước này.

## Công bố driver ESP8266 vật lý khi khởi động API

**Đã triển khai** cho manifest `ESP6288@e39cd204`, firmware `1.3.0`, profile `nodemcuv2_physical`. Áp dụng migration `20261217024051_SystemDriverPublisher`, sau đó khởi động lại Backend. Xem [quy tắc công bố](DRIVER_CATALOG.md#official-esp8266-release) và [quy trình thiết lập](../DEVICE_SETUP_WORKFLOW.md). Lịch sử `SYSTEM_PUBLISHED` có tác nhân hệ thống. Hai driver DHT11 và SOIL_MOISTURE có sẵn trước khi thiết bị kết nối. Giữ nguyên điều kiện registration, manifest thực tế, provisioning, ACK và quyền thu thập.

**Bằng chứng** gồm manifest xuất từ serializer C++ với stubs trên máy phát triển, kiểm tra model EF và 12 ca DriverCatalogApiTests trên PostgreSQL 18 tạm. **UNVERIFIED** trên thiết bị vật lý và database đang sử dụng.

## MF01 — Thiết lập trước nghiệm thu trong Development

**IMPLEMENTED.** Quy tắc chỉ dành cho Testing đã được thay thế. Cùng điều kiện môi trường áp dụng cho ngoại lệ Farm chưa kích hoạt và cả hai nhóm API kiểm thử. Xem [quy trình và cấu hình thư mục](../DEVICE_SETUP_WORKFLOW.md) cùng [API kiểm thử](../api/API.md#mf01-installation-ground-test). KTV và Pi không được cấp quyền vận hành qua luồng này. Giữ nguyên cơ chế ACK, hết hạn, lưu trữ mã hóa, đối soát và kiểm thử bay riêng.

**TESTED trên máy phát triển.** Build Release, 62 ca unit có liên quan và một kịch bản HTTP trên PostgreSQL 18 dùng một lần. Trên cùng một hồ sơ ở trạng thái chờ nghiệm thu, host Development nhận được setup target, cấu hình cảm biến, bootstrap mã hóa và phiên kiểm thử. Host Production chặn quyền trước nghiệm thu và hai nhóm API kiểm thử. Cả hai từ chối collection-targets khi chưa có quyền thuê. Kịch bản tạo, thu, đồng bộ và đánh giá phiên chạy trên host Testing với dữ liệu kiểm thử. Hai host bổ sung sử dụng kho tạm riêng, không truy cập kho của tài khoản vận hành.

**UNVERIFIED.** Vận hành thực tế qua HTTPS với Pi, ESP8266, cảm biến và việc đọc lại bootstrap sau khi khởi động lại trên máy triển khai. Người vận hành xác minh trên mạng được phép với đúng serial và kiểm tra từng receipt. Giữ nguyên trạng thái Farm và hợp đồng cho đến bước nghiệm thu hợp lệ.

## Cấp lại ESP8266 qua Pi đã quản lý

Cập nhật firmware và dịch vụ Pi trước khi duyệt cấp lại. Pi kiểm tra previousEnrollment từ installation-setup-targets qua HTTPS và so với trạng thái managed đã lưu. Trong lúc chuyển, đăng ký tạm trả 409 REDEPLOYMENT_PENDING chỉ để xác định địa chỉ nội mạng. GET và PUT /api/node/rebind yêu cầu xác thực thiết bị, chữ ký HMAC và thử thách một lần. ESP khởi động lại với định danh mới. Pi xác thực lại qua /api/node/config trước khi thay thế cấu hình cục bộ. Quá trình lấy configuration, driver report, ACK và kiểm thử vẫn áp dụng cho lần lắp mới. Không chuyển dữ liệu vận hành hoặc cấp quyền MF02 từ kết quả tái cấp phát.

## Ghép nối Pi trên website

**IMPLEMENTED** giao thức phiên ghép nối trong API.md, không thay đổi xác thực của MF02. Sau khi tải tệp, Pi tạo proof riêng, liên lạc lại mỗi 10 giây qua HTTPS. Backend gắn vé với proof đầu tiên, và sau khi duyệt dùng salt ngẫu nhiên của phiên cùng proof để giao lại cùng khóa khi mất phản hồi. Pi lưu khóa trước ACK. Pi cũ có GATEWAY_API_KEY giữ nguyên cơ chế hiện tại.

**TESTED** kiểm thử API với database tạm và kiểm thử Python mô phỏng mất điện, mất ACK, sai phạm vi và hết hạn. **UNVERIFIED** trên Pi thật. Khi nghiệm thu, Admin kiểm tra đúng sê-ri kho, thẻ và bo mạch, thử hủy một lượt, ghép lại, xác nhận heartbeat, tắt bật Pi và kiểm tra không phát sinh khóa thứ hai. Giữ nguyên phạm vi thu thập, kiểm thử mặt đất và bay.

**IMPLEMENTED** Auto Discovery trước khi cấp khóa đầu tiên. Triển khai migration AddPiDiscovery, Backend và web cùng phiên bản trước khi dùng image mới. Bật auto_discovery_enabled trong mẫu ghép nối của nhánh pi. Chuẩn bị WAN, CA, nhóm phụ thuộc discovery và quyền đèn ACT theo README Pi. Không chứa vé hoặc khóa của bo khác trong image. Ghép bằng tệp vẫn hoạt động.

**TESTED** Kiểm thử PostgreSQL tạm và Pi mô phỏng độc lập. **UNVERIFIED** kiểm tra phần cứng bằng hai thẻ sạch, xác minh hai fingerprint riêng, nháy đúng bo, thử mã sai, ngắt WAN khi giao khóa, khởi động lại, kiểm tra heartbeat, kiểm tra chỉ cấp một khóa. Với bo không dùng được ACT, kiểm tra đường dự phòng. Không thử trên Pi đang phục vụ Farm.

**IMPLEMENTED** Ghép lại qua ACT cho cùng bo sau khi cài lại. Áp dụng migration AddPiRePairing trước khi dùng Backend và web mới. Pi Auto Discovery hiện hành dùng nguyên challenge, announce và poll. Không thay đổi tác vụ MF02. **TESTED** API với PostgreSQL tạm, kiểm thử phần mềm Pi và giao diện mô phỏng. **UNVERIFIED** trên bo thật. Admin đối chiếu sê-ri, xác nhận ACT và kiểm tra heartbeat. Đối soát lại trạng thái ESP nếu thẻ mất dữ liệu. Không cấp quyền vận hành hoặc tự hoàn thành kiểm thử.

Web dùng pairedAt trong trạng thái khóa để hiển thị kết quả ghép đã được Backend xác nhận. Pi giữ nguyên giao thức xác nhận lưu khóa. Khi kiểm tra thực tế, đối chiếu thông báo với mã bộ thu, sau đó kiểm tra heartbeat riêng.

Kiểm tra trên bo thật khi triển khai thông báo ghép Pi (**UNVERIFIED**). Đối chiếu bốn nhóm ACT với đồng hồ web, kiểm tra nhận diện lại sau mã sai hoặc hết hạn, sau đó ngắt và khôi phục mạng trong môi trường thử riêng. Xác minh Thử lại chỉ đọc trạng thái và chỉ thấy kết quả thành công cho lượt mới sau khi Pi xác nhận lưu khóa. Không cần cập nhật phần mềm Pi cho thay đổi hiển thị này.

### MF01 → MF02 – Ghép ESP không dây

IMPLEMENTED trong source. Hai [API ghép nối](../api/API.md#mf01--ghép-esp8266-mới-qua-pi) dùng phiên tạm, không thêm bảng, quyền collection hoặc thay đổi schema đo. Worker nhánh pi cần ESP_WIRELESS_PAIRING, managed setup, radio helper và profile hai WLAN. ESP6288 dùng SmartFarm-Link khi chưa cấp phát, lưu cùng schemaVersion 1. Registration, capability, signed provisioning, ACK và kiểm thử vẫn diễn ra độc lập. TESTED giao thức trên host. UNVERIFIED với sóng thật. Kỹ thuật viên cần đối soát biên nhận, đăng ký, ACK và một phiên đo thật trước khi triển khai rộng.

### MF01 → MF02 – Chuyển ESP sang Pi khác

IMPLEMENTED. Thay yêu cầu tái sử dụng cùng Pi bằng hai luồng. Cùng Pi giữ previousEnrollment và rebind. Khác Pi dùng requiresWirelessTransfer tại installation-setup-targets và xác minh hai chiều qua wireless-setup. Giữ kho bootstrap mã hóa và khóa Data Protection qua các đợt triển khai. Không chuyển dữ liệu, quyền thu thập, khóa API Pi hoặc chứng cứ nghiệm thu. TESTED giao thức trên host, PostgreSQL tạm và giao diện với API mô phỏng. UNVERIFIED với phần cứng. KTV kiểm tra hai Pi, ESP phần cứng, đăng ký, ACK và đối soát mẫu mới theo DEVICE_SETUP_WORKFLOW trước khi vận hành.

## Theo dõi liên lạc ESP8266

Pi gửi riêng `sensor-presence` cho từng lô ESP đã xác thực gần đây. Không chuyển báo cáo thành số đo. `lastDataAt` là thời điểm máy chủ nhận số đo vận hành của Pi và nút trong phạm vi đăng ký. `lastGroundTestAt` là thời điểm nhận bản ghi kiểm thử mặt đất theo ID đăng ký. Cả hai đều có thể trống khi thiết bị trực tuyến. Chip ID chỉ phục vụ đối chiếu, không thay thế credential.

## MF01 — Xác nhận ESP8266 qua Raspberry Pi khi kiểm thử bay

IMPLEMENTED trong mã BE cho lắp mới qua Pi. Thay yêu cầu ACK ESP trực tiếp bằng kiểm tra ACK cụm của Pi và biên nhận APPLIED khớp thiết bị, firmware, phiên bản và hash khi đánh giá phiên bay và báo cáo. Không tự ghi SensorGatewayAcknowledgedAt. Dữ liệu mẫu không xác nhận bay. PENDING: nhóm Pi xác minh polling installation-tests và gửi events của phiên bay thật, thử cả phiên đúng và biên nhận sai hash. UNVERIFIED trên phần cứng.

## MF02 — Lịch sử đo theo công việc, báo cáo và lượt nghiệm thu

**FE đã triển khai** bản đồ, bộ lọc phạm vi, nhóm Gateway, thẻ cảm biến và biểu đồ theo đại lượng. Nguồn điểm nằm trong `installationReadings.js`. Hiện chỉ lọc các điểm đã tải. Một điểm không đại diện cho cả ngày. Thống kê tính trên các điểm trong khoảng đang xem.

- KTV dùng `GET /api/installation-jobs/{jobId}/field-work`, ưu tiên latestReadings mà BE đã kiểm tra. Chỉ dùng mẫu khi có samplePreviewId hợp lệ. Với inventorySample, readings có thể có trước khi có setup, GPIO hoặc vị trí. Với mẫu cấu hình, BE chọn theo phiên bản đã lưu và trả cờ simulated từng kênh.
- Admin xem `GET /api/installation-jobs/{jobId}/field-work/reports/{reportId}` dùng devices.readings và quan sát hợp lệ của basisTestId trong bản chụp. Báo cáo cũ thiếu bản chụp cần đánh dấu thiếu.
- Admin xem `GET /api/installation-acceptances/{jobId}?roundId=…` đối chiếu round.reportId và reportRevision trước khi dùng cấu hình của báo cáo. Khi không khớp, chỉ dùng checkedReadings và hình học của lượt đó. Cần trả thêm vai trò thiết bị, setup, BoardProfile, wiring và nguồn từng kênh đã đóng băng theo lượt.
- API giám sát `/api/sensor-channels/{id}/history` có phạm vi quyền riêng. FE chưa gọi API này cho công việc lắp đặt.

**Trọng cần bổ sung ở BE**. Các đường dẫn sau là đề xuất, FE chưa gọi.

| GET | Phạm vi kiểm tra trên server |
| --- | --- |
| `/api/installation-jobs/{jobId}/field-work/reading-history` | KTV có quyền xem công việc, đúng người được phân công, chuyến và cấu hình còn hiệu lực |
| `/api/installation-jobs/{jobId}/field-work/reports/{reportId}/reading-history` | Admin có quyền xem báo cáo của công việc, đúng revision và thời điểm chốt |
| `/api/installation-acceptances/{jobId}/rounds/{roundId}/reading-history` | Admin có quyền xem lượt, đúng job, báo cáo và phiên bản của lượt đó |

Xác minh liên kết quyền và thiết bị trên server với mọi truy vấn. Lưu các khoảng hiệu lực [validFrom, validTo) của serialId, setupId, gatewaySerialId, signalPin, configurationId, phiên bản, channelId, channelCode, measurementCode và đơn vị. SensorNodeId có thể dùng chung. Khi thay thiết bị, Gateway hoặc GPIO phải tách chuỗi. Giới hạn thời gian theo snapshot, không ghép sang chuyến sau. Mẫu cấp phát dùng attemptId, serialId, lineId và kênh snapshot, cho phép setupId null. Tách riêng operational, test, simulated-configured và simulated-inventory. Giữ ràng buộc Development và quyền hiện tại. Không ghi mẫu vào sensor_readings.

Nhận serialId, setupId nếu có, channelId, measurementCode, source, fromUtc, toUtc, cursor và limit. FE đổi ngày, tháng hoặc khoảng tùy chọn theo Asia/Ho_Chi_Minh sang UTC, lấy đầu khoảng và loại trừ cuối khoảng. Trả điểm hợp lệ theo thứ tự thời gian, khử trùng, trả mảng rỗng nếu không có. Khi phân trang cần thống kê toàn khoảng hoặc tải hết trước khi tính. Chỉ tải lúc mở popup hoặc áp dụng bộ lọc.

Ví dụ response đề xuất cho một kênh kiểm thử

```json
{"success":true,"data":{"jobId":41,"reportId":9,"reportRevision":4,"roundId":8,
"serialId":200,"setupId":17,"configurationId":24,"version":3,"gatewaySerialId":100,
"channelId":73,"channelCode":"temp","measurementCode":"air_temperature","unit":"°C",
"source":"test","attemptId":11,"points":[{"measuredAt":"2026-12-04T08:00:00Z","value":26.5}],"nextCursor":null}}
```

Khi có API, bổ sung bộ tải theo phạm vi vào lớp dữ liệu FE, hủy yêu cầu cũ khi đổi lượt, kênh hoặc khoảng thời gian. Giữ nguyên giao diện popup.

### Luồng xem và bằng chứng

1. IMPLEMENTED. KTV mở Thiết bị của công việc được phân công. Admin mở Thiết bị của báo cáo hoặc chi tiết lượt nghiệm thu được phép xem. Chọn toàn nông trại hoặc một khu vực. Chọn điểm cảm biến để mở nhóm và cuộn đến thẻ, chọn thẻ để xem điểm. Chỉ thay đổi trạng thái hiển thị.
2. Nếu màn hình công việc hiện tại thiếu wiring và có thiết bị đã liên kết, FE dùng sensorGatewayId và gatewayId cùng khu vực. Khi yêu cầu ranh giới thực tế, FE đọc thêm GET `/api/installation-jobs/{jobId}/field-work/connections` theo revision. Chỉ hiển thị chân từ cấu hình khớp serial Gateway, serial cảm biến, Zone và setupId, bỏ qua phiên bản cần rà soát. Không lấy cấu hình hiện tại cho báo cáo cũ.
3. Chọn Lịch sử đo, đại lượng, ngày và giờ, tháng hoặc khoảng tùy chọn rồi Áp dụng. Khoảng đảo chiều khóa nút và báo “Chọn khoảng thời gian hợp lệ.” Người xem sửa bộ lọc. Thiếu điểm thì hiện “Chưa có lịch sử đo trong khoảng đã áp dụng.” Thiếu vị trí thì giữ thẻ, không vẽ marker. Các thao tác này không lưu dữ liệu.
4. TESTED. Edge với API local của công việc #2 trước và sau tải lại có hai Gateway, ba cảm biến giả lập, Zone B có D5 · GPIO14 và D1 · GPIO5. Kiểm thử FE trong `tests/installation-readings.test.jsx` đối chiếu cấu hình, nguồn, biên ngày và phiên bản. `tests/installation-admin.test.jsx` kiểm tra duyệt và xử lý phản ánh với API mô phỏng.
5. DESIGNED / PENDING. Trọng bổ sung API lịch sử như trên và kiểm tra từ chối sai quyền, sai job, đổi chân, thay thiết bị cùng node, phiên bản cũ và khoảng trống. UNVERIFIED. Chưa có báo cáo và lượt nghiệm thu thật trên local để đối chiếu, chưa kiểm chứng phần cứng trực tiếp.

**Bộ lọc lịch sử — IMPLEMENTED / TESTED trên Edge.** Khi khoảng đã áp dụng không có điểm, popup căn giữa thông báo “Chưa có lịch sử đo trong khoảng đã áp dụng.” Chọn “Tắt bộ lọc” để khôi phục đại lượng ban đầu, chế độ Theo ngày, ngày mặc định khi mở và toàn bộ khung giờ trong ngày. Thao tác áp dụng ngay trong popup, không gọi API ghi hoặc tạo điểm đo. Đã kiểm tra trên công việc #2 ở 1440, 768 và 390 px.
