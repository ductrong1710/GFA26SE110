# Bàn giao thiết kế Backend sau khi tích hợp MF-01 với nền MF-02

> **Mục đích:** giúp thành viên pull Backend về hiểu nền MF-02 ban đầu, các thay đổi đã tích hợp cho MF-01, cách quyền thuê/thiết bị/Mission đang được thiết kế và những phần chưa hoàn tất. Tài liệu phản ánh working tree `backend-merge-test` tại ngày **03/12/2026**. Đây là ghi chú thiết kế theo source hiện tại, không thay thế nghiệp vụ đã được chủ dự án xác nhận.

## 1. Bối cảnh và cách đọc tài liệu

Backend này bắt đầu từ nguồn MF-02 của thành viên khác, sau đó được hợp nhất với Backend MF-01 trên nhánh `backend-merge-test`. Tài liệu MF-02 trong repo ghi nguồn triển khai Backend bắt đầu tại commit `109e862`; hãy dùng lịch sử Git của repo để xác minh chính xác commit gốc đang có trong checkout của mình. Không merge lại hai nguồn khi chỉ pull working tree hiện tại.

Các lớp vẫn theo cấu trúc hiện hữu: Domain chứa entity, Application chứa use case/service, Infrastructure chứa EF Core/repository, API chứa controller/authentication. MF-02 vẫn là nền cho thiết bị, gateway, sensor, Mission, telemetry/sync, Flight Test và UAV service. MF-01 bổ sung quy trình thương mại/lắp đặt/thuê. Những thay đổi B2.2.1 và B2.2.2 nối quyền thuê đó với thiết bị và Mission.

Phân biệt ba trạng thái trong phần dưới:

- **Đã có code:** có implementation trong nhánh Backend hiện tại.
- **Đã kiểm thử bằng phần mềm:** có test chạy trên PostgreSQL tạm hoặc Unit Test.
- **Đã kiểm chứng trên thiết bị:** chỉ ghi khi có bằng chứng chạy trên Raspberry Pi/ESP thật. Lượt này không có kiểm chứng phần cứng.

## 2. Nền MF-02 có sẵn trước các thay đổi tích hợp

MF-02 đã cung cấp các khái niệm thiết bị và vận hành IoT: `Uav`, `Gateway`, `SensorNode`, credential thiết bị, Mission/lịch bay, telemetry, dữ liệu cảm biến, sync, Flight Test, lịch sử thiết bị và yêu cầu dịch vụ UAV/video. Tài liệu nền: [`docs/business/MF02.md`](../business/MF02.md) và [`docs/business/MF02-FILES.md`](../business/MF02-FILES.md).

Một số migration MF-02 tiêu biểu:

- `20261119160021_Mf02AssetsAndUavServices`: metadata/lịch sử tài sản và các bảng UAV service, quote, payment, video, history.
- Các migration quản lý sensor, gateway, UAV, credential, Mission và sync nằm trong `src/FarmMonitoring.Infrastructure/Persistence/Migrations/`.

MF-02 đã có xác thực thiết bị riêng bằng `X-Api-Key` và `X-Gateway-Code`; đây không phải JWT của người dùng website. Backend chỉ là API, không trực tiếp điều khiển động cơ hoặc đường bay vật lý của UAV.

## 3. Các bước thay đổi từ lúc pull đến thiết kế hiện tại

### Bước 1 — Hợp nhất nghiệp vụ MF-01 và MF-02

Sau khi lấy nguồn MF-02, hai Backend được hợp nhất trên `backend-merge-test`; code MF-02 về thiết bị/Mission được giữ làm nền, còn các quy trình kinh doanh MF-01 được tích hợp vào cùng Backend. Phạm vi MF-01 trong repo gồm tư vấn/khảo sát, đề xuất và báo giá, thanh toán/đặt cọc, hợp đồng thuê điện tử, bổ sung Zone hoặc thiết bị, công việc lắp đặt của KTV, nghiệm thu và kích hoạt.

Các luồng này được triển khai ở những nhóm API/Application/Infrastructure như `Consultations`, `ElectronicRentals`, `Installations`, `RentalEntitlements`, `ZoneExpansions` và các controller tương ứng. Danh sách đầy đủ endpoint và nghiệp vụ xem [`docs/api/API.md`](../api/API.md), [`docs/business/BUSINESS_RULES.md`](../business/BUSINESS_RULES.md), [`docs/architecture/DATABASE.md`](../architecture/DATABASE.md) và [`docs/archive/BE_FLOW_CHANGES_2026-11-03.txt`](../archive/BE_FLOW_CHANGES_2026-11-03.txt).

### Bước 2 — B1 Fix & Verify sau hợp nhất

B1 tập trung kiểm tra regression của Backend đã hợp nhất: build, Unit/Integration, startup, migration/schema và cấu hình môi trường. Đây là bước ổn định và xác minh luồng MF-01/MF-02, không phải thiết kế thêm firmware.

Video UAV cần `ffprobe` để xác minh nội dung MP4. Validation không được bỏ qua nếu executable thiếu. Ở lượt B2.2.2 gần nhất, môi trường Windows không tìm thấy `ffprobe`; chi tiết được ghi ở mục 10.

### Bước 3 — B2.2.1: thống nhất quyền thuê, tách phạm vi Farm và Zone

Quyết định nghiệp vụ đã chốt:

- UAV và UAV Gateway (Raspberry Pi) là tài sản dùng chung cấp **Farm**, quyền kéo dài theo hợp đồng chính.
- Sensor Gateway và cảm biến là tài sản phục vụ **Zone**, quyền theo thời hạn thuê Zone.
- `ZoneId` trong hồ sơ lắp đặt mô tả vị trí/lắp đặt; nó không được làm UAV mất quyền khi Zone đó hết hạn.
- Thời gian entitlement dùng khoảng nửa mở **`[StartAt, EndAt)`**: ngay tại `EndAt` thì quyền đã hết.
- Thuê thêm Zone không tự kéo dài hợp đồng chính và không bắt buộc thuê thêm UAV/UAV Gateway.

`RentalEntitlementService` là điểm kiểm tra quyền dùng chung cho tài nguyên MF-01 và MF-02. `RentalEntitlementRepository` đọc nguồn quyền từ hồ sơ hợp đồng/thuê và các liên kết thiết bị; Mission và các use case thiết bị gọi service thay vì tự coi một bản ghi phân bổ thiết bị là đủ quyền. Migration `20261202141314_FarmScopedElectronicRentalAssets` hỗ trợ phạm vi tài sản điện tử cấp Farm.

Ví dụ: Farm có hợp đồng chính 5 tháng; Zone A thuê 3 tháng và Zone B thuê 5 tháng. Hết tháng thứ 3, thiết bị ở Zone A mất quyền thu thập chính thức; UAV/UAV Gateway và Zone B vẫn được dùng trong thời gian hợp đồng chính còn hiệu lực.

### Bước 4 — B2.2.2: đăng ký Sensor Gateway và bảo vệ Mission

Trước B2.2.2, các entity cảm biến/gateway và Mission đã tồn tại nhưng Backend chưa có liên kết lịch sử rõ ràng giữa UAV Gateway được phép thu thập, Sensor Gateway và SensorNode mục tiêu. B2.2.2 thêm `GatewaySensorRegistration` để lưu liên kết này và kiểm tra đồng thời **đăng ký còn hiệu lực + entitlement hiện hành**.

Luồng quyền hiện tại:

```text
Hợp đồng chính của Farm ──> entitlement UAV + UAV Gateway
Thuê Zone ────────────────> entitlement Sensor Gateway + SensorNode trong Zone
Đăng ký đang hiệu lực ────> UAV Gateway được phép nhắm tới SG/SensorNode đó
                               │
                               ▼
             Tạo/lập lịch/tải Mission: kiểm tra lại quyền và thời hạn
```

Đăng ký không tự cấp quyền thuê. Sensor Gateway và SensorNode vẫn phải có quyền thuê hợp lệ, thuộc Farm/Zone phù hợp và có thông tin setup xác định Zone thực tế. Một Sensor Gateway/Node chỉ có một đăng ký đang hiệu lực; thu hồi ghi `RevokedAt`/người thu hồi và giữ lịch sử.

## 4. Các API đăng ký được thêm

### Quản trị bởi người dùng có quyền quản lý thiết bị

Controller: [`GatewaySensorRegistrationsController.cs`](../../src/FarmMonitoring.Api/Controllers/DeviceIntegration/GatewaySensorRegistrationsController.cs).

- `GET /api/gateways/{uavGatewayId}/sensor-gateways?includeHistory=false` — xem liên kết hiện tại; `includeHistory=true` gồm lịch sử.
- `POST /api/gateways/{uavGatewayId}/sensor-gateways` — đăng ký Sensor Gateway và SensorNode.
- `DELETE /api/gateways/{uavGatewayId}/sensor-gateways/{sensorGatewayId}` — thu hồi đăng ký, không xóa lịch sử.

Các route này yêu cầu policy `ManageDevices`. Đây là API Backend; **chưa có bằng chứng giao diện Frontend mới đã được thêm để gọi chúng**.

### API cho thiết bị

- `GET /api/device/gateways/{gatewayId}/collection-targets` — xác thực credential thiết bị, đối chiếu gateway trong route với identity đã xác thực, rồi trả các target còn đăng ký và đủ entitlement tại thời điểm gọi.
- API này là điểm tích hợp để firmware Raspberry Pi lấy cấu hình target. Firmware hiện tại chưa được sửa trong nhánh Backend này để gọi hoặc áp dụng response.

## 5. Mission kiểm tra gì

Logic nằm trong [`MissionRepository.cs`](../../src/FarmMonitoring.Infrastructure/Repositories/Missions/MissionRepository.cs) và dùng `RentalEntitlementService`.

Backend kiểm tra thiết bị cấp Farm, quyền của target theo Zone và thời hạn bao phủ lịch Mission. Mission đã lập lịch được kiểm tra lại khi Gateway lấy Mission; thao tác lập lịch/tải/bắt đầu không được dựa riêng vào việc thiết bị từng có quyền lúc tạo lịch. Nếu Mission chứa một target Zone đã hết hạn hoặc đăng ký đã bị thu hồi, Mission bị từ chối nguyên trạng; Backend không tự cắt target hoặc sửa lịch. Lịch sử Mission và quan hệ đăng ký cũ vẫn được giữ.

Kiểm tra này không thay thế xác minh chuyến bay thực tế. Backend hiện không chứng minh rằng UAV đã bay đúng waypoint hoặc Raspberry Pi đã thu thập đúng SensorNode.

## 6. Các thay đổi dữ liệu/migration quan trọng

Các migration liên quan đến thiết kế hiện tại:

1. `20261128121000_PreserveGatewayHardwareTypes` — lưu nhãn loại phần cứng Gateway trước khi chuẩn hóa loại Gateway nghiệp vụ.
2. `20261201020200_SeparateGatewayHardwareMetadata` — tách `hardware_model`/`legacy_gateway_type` khỏi `gateway_type` để không trộn loại nghiệp vụ (UAV Gateway/Sensor Gateway) với nhãn phần cứng (Raspberry Pi/ESP32/ESP8266).
3. `20261202141314_FarmScopedElectronicRentalAssets` — quyền tài sản điện tử cấp Farm.
4. `20261202164520_B2_2_2GatewaySensorRegistrations` và `20261202164857_B2_2_2GatewaySensorRegistrationIndexes` — bảng đăng ký lịch sử và ràng buộc một liên kết active cho mỗi SG/Node.

Các thay đổi trên là migration schema; không tạo tự động các đăng ký SG/Node cũ. Khi triển khai lên môi trường khác, cần backup/quy trình migration bình thường, rồi đăng ký các cặp thiết bị thực tế. Không chạy migration này trực tiếp trên production chỉ dựa vào tài liệu bàn giao.

**Lưu ý cho người tạo migration kế tiếp:** `has-pending-model-changes` đã báo model hiện tại khớp snapshot, nhưng Designer của migration `FarmScopedElectronicRentalAssets` cần được rà lại về `TargetModel` lịch sử trước khi dựa vào nó làm tham chiếu tạo script/rollback. Kiểm tra snapshot cuối không thay thế việc xác nhận từng migration designer cũ.

## 7. Những gì chưa được triển khai trong Backend này

- Không có source C++/ESP6288 hoặc Python/Raspberry Pi trong repo Backend này. Audit trước xác định firmware nằm ở nhánh IoT riêng; phải đối chiếu đúng branch/commit của thành viên IoT khi tích hợp.
- Chưa triển khai firmware pull collection targets, lưu cấu hình được cấp, xác minh target tại chỗ, hoặc kiểm thử phần cứng.
- Chưa bổ sung kiểm tra registration/entitlement vào đường ingest Sync/telemetry trong B2.2.2. Thu hồi đăng ký không bảo đảm dừng thiết bị vật lý đang hoạt động và không tự chứng minh dữ liệu gửi lên sau đó bị từ chối.
- Chưa triển khai đồng bộ offline B2.2.3: hàng đợi, retry, idempotency/deduplication, bằng chứng lưu offline và xử lý mất kết nối vẫn cần được xác minh theo firmware/API hiện có.
- Không có bằng chứng luồng tạo/cấp cấu hình Sensor Gateway trên thiết bị tự động từ website. API registration hiện lưu liên kết Backend; firmware cần phần đồng bộ cấu hình tương ứng.
- Chưa có kiểm thử nghiệm thu trên UAV, Raspberry Pi hoặc ESP thật. PASS trong xUnit/PostgreSQL chỉ là kiểm thử phần mềm.

## 8. Những nguyên tắc cần giữ khi tiếp tục phát triển

1. Dùng `RentalEntitlementService` làm nguồn chung để hỏi quyền hiện tại; không thêm đường tắt cho phép quyền MF02 cũ vượt qua hợp đồng MF01.
2. Giữ riêng `GatewayType` (vai trò Backend) và `HardwareType/HardwareModel` (phần cứng).
3. Giữ phân biệt Farm-scope và Zone-scope; vị trí lắp đặt không tự quyết định thời hạn quyền.
4. Chỉ cho Mission chính thức thu thập target có entitlement và registration hiệu lực; tiếp tục kiểm tra tại thời điểm thực thi, không chỉ lúc tạo lịch.
5. Giữ lịch sử bằng thu hồi mềm; không xóa Mission/registration để “sửa” quyền hiện tại.
6. Không coi API trả collection targets là firmware đã nhận cấu hình. Cần hợp đồng request/response, credential và kiểm thử tích hợp với đúng branch IoT.
7. Không thay đổi validation video để làm test pass khi `ffprobe` vắng mặt. Cài/cấu hình executable theo môi trường test/production riêng.
8. Khi chạy Integration/migration test, dùng PostgreSQL tạm riêng; không dùng database ứng dụng.

## 9. File/nhóm source cần xem trước khi sửa tiếp

- Entitlement: `src/FarmMonitoring.Application/Features/Rentals/Rules/RentalEntitlements.cs`, `src/FarmMonitoring.Infrastructure/Repositories/Rentals/RentalEntitlementRepository.cs`.
- Registration API/use case: `src/FarmMonitoring.Api/Controllers/DeviceIntegration/GatewaySensorRegistrationsController.cs`, `src/FarmMonitoring.Application/Features/DeviceIntegration/Services/GatewaySensorRegistrations.cs`.
- Registration entity/schema: `src/FarmMonitoring.Domain/Entities/DeviceIntegration/GatewaySensorRegistration.cs`, `src/FarmMonitoring.Infrastructure/Persistence/Configurations/DeviceIntegration/GatewaySensorRegistrationConfiguration.cs`, `src/FarmMonitoring.Infrastructure/Repositories/DeviceIntegration/GatewaySensorRegistrationRepository.cs`.
- Mission: `src/FarmMonitoring.Infrastructure/Repositories/Missions/MissionRepository.cs`, `src/FarmMonitoring.Api/Controllers/DeviceIntegration/DeviceMissionsController.cs`.
- Sync/data ingest cần đánh giá khi làm B2.2.3: `src/FarmMonitoring.Infrastructure/Repositories/DeviceIntegration/SyncRepository.cs`, `src/FarmMonitoring.Infrastructure/Repositories/Monitoring/SensorDataRepository.cs`, các controller sync/telemetry.
- Test: `tests/FarmMonitoring.UnitTests/Rentals/RentalEntitlementTests.cs`, `tests/FarmMonitoring.IntegrationTests/Rentals/RentalEntitlementTests.cs`, `tests/FarmMonitoring.IntegrationTests/DeviceIntegration/DeviceMissionTests.cs`, `tests/FarmMonitoring.IntegrationTests/Missions/MissionTests.cs`, `tests/FarmMonitoring.IntegrationTests/UavServices/UavServiceTests.cs`.

## 10. Trạng thái xác minh mới nhất

Lượt xác minh B2.2.2 gần nhất trên PostgreSQL tạm riêng, ngày 03/12/2026. Kết quả cũ 376/377 bên dưới đã được thay thế bởi kết quả sau khi cấu hình `ffprobe` portable theo process và chạy lại toàn bộ suite:

| Kiểm tra | Kết quả |
|---|---:|
| Release Build | PASS, 0 warning / 0 error |
| Targeted Unit (RentalEntitlement + GatewayValidator) | 27/27 PASS |
| Targeted Integration trước fix (UAV mission variants) | 2/2 PASS |
| Targeted Integration sau fix (Mission, registration, device API) | 58/58 PASS |
| Targeted Integration KTV sau khi siết serial/setup cùng job | 1/1 PASS |
| Test UAV video với ffprobe portable | 1/1 PASS |
| Full Unit | 330/330 PASS |
| Full Integration | 379/379 PASS |
| Startup tests trong Integration | 2/2 PASS |
| EF pending model changes | Không có thay đổi model kể từ migration cuối |

`ffprobe` 9.1 được tái sử dụng từ `.local\\b1-ffprobe-9.1\\ffprobe.exe` (SHA-256 `DF0199F606FAA88E9AD192732A7C3987ACFB647663534C297772E17730611A08`). Chỉ đặt `UavVideos__FfprobePath` trong process test; không sửa validation, test expectation, PATH hệ thống, Docker hay cấu hình Production. Test `UavServiceTests.Mp4_upload_retry_range_playback_and_membership_revocation_are_enforced` và full Integration đều PASS. Full Unit + Integration sau chỉnh sửa cuối: 709/709 PASS. Full Integration chạy trên PostgreSQL tạm bằng `scripts/Test-Postgres.ps1`, không dùng database ứng dụng.

Kết luận trạng thái Backend B2.2.2 sau lượt này: **PARTIAL**. Source Backend đã có các kiểm tra và toàn bộ regression đạt; tuy vậy chưa có test Integration riêng cho mọi trường hợp bắt buộc nêu dưới đây, nên chưa đánh dấu đã xác minh đầy đủ. Đây không phải kết luận firmware/Sync/thiết bị thật hỏng; các phần đó là phụ thuộc/ngoài phạm vi như mục 7.

## 11. Hướng đi tiếp theo

Trước khi gọi toàn bộ luồng là hoàn tất, nhóm cần chốt hợp đồng với IoT và xử lý riêng các phần còn thiếu:

1. Thành viên IoT xác nhận endpoint, schema, credential và cách Pi lưu/refresh target; thử một SG/Node thuộc Farm khác và một target hết hạn/đã thu hồi.
2. Backend bổ sung authorization tại ingress Sync/telemetry nếu nghiệp vụ yêu cầu thu hồi có hiệu lực với cả dữ liệu gửi lên sau đó.
3. Làm B2.2.3 riêng cho offline queue, retry, duplicate/idempotency và bằng chứng dữ liệu offline.
4. Frontend bổ sung màn hình đăng ký/thu hồi và trạng thái cấu hình thiết bị nếu chủ sản phẩm yêu cầu UI quản trị thay cho gọi API.
5. Môi trường test Windows hiện có thể dùng `ffprobe` portable trong `.local` qua biến process `UavVideos__FfprobePath`; các máy khác cần cấu hình executable riêng, không hardcode đường dẫn cá nhân vào source.
6. Rà soát Designer lịch sử của migration Farm-scoped trước lần tạo migration kế tiếp.

**Không tự động gộp các bước trên vào B2.2.2.** Chốt giao thức/firmware và phạm vi B2.2.3 trước khi triển khai tiếp.

## 12. B2.2.2 Fix & Verify — ghi nhận ngày 03/12/2026

Lượt này hoàn thiện phần Backend nối cấu hình của KTV với registration và bổ sung kiểm tra physical setup tại các điểm cấp quyền:

- `InstallationFieldContracts.FieldSetup` nhận thêm `uavGatewayId` và `sensorGatewayId` tùy chọn. API hiện hữu `PUT /api/installation-jobs/{jobId}/field-work/devices/{serialId}` vẫn dùng token người dùng; KTV được xác thực theo phân công và trạng thái công việc. Khi cấu hình SensorNode, KTV có thể gửi đồng thời hai ID Gateway để Backend ghi registration trong transaction cấu hình. Không cấp `ManageDevices` cho KTV và không thêm bước Admin duyệt registration.
- `InstallationFieldRepository.Devices` kiểm tra hai ID phải đi cùng nhau, chỉ áp dụng cho cấu hình sensor; xác minh Uav Gateway/Sensor Gateway đúng role và active; SensorNode thuộc Farm/Zone thực; Sensor Gateway có setup/trip và serial trên stock report được duyệt của đúng job, đúng Zone; UAV Gateway có setup/trip và serial đã cấp của đúng job trong cùng Farm; từ chối liên kết active xung đột, cho phép retry đúng liên kết theo tính idempotent. KTV đúng người được phân công là điều kiện scope hiện hữu.
- Registration được lưu cả trước khi MF01 kích hoạt, nhưng collection-target API vẫn trả 403 nếu chưa có entitlement. Test `PaidInstallationWorkflowTests.B2_2_2_assigned_technician_records_gateway_registration_during_field_configuration` xác nhận cả KTV đúng/sai phân công, role không khớp, ghi nhận liên kết và không cấp quyền trước kích hoạt; test chạy lại sau khi siết điều kiện serial/setup cùng job, 1/1 PASS.
- `GatewaySensorRegistrations`/`GatewaySensorRegistrationRepository` kiểm tra Sensor Gateway có role phù hợp và installation setup được duyệt/cấp serial trong Farm/Zone thực của SensorNode. `MissionRepository` áp dụng điều kiện đó khi xác minh target Mission để registration legacy thiếu vị trí đáng tin cậy không được cấp quyền.
- Test `DeviceMissionTests.Registration_revoked_after_download_and_launch_ready_denies_launch_consume` chứng minh thu hồi sau Download và Launch Ready làm Launch Consume trả 422, Mission không chuyển sang STARTED và lịch sử registration vẫn còn. Test collection-target hiện hữu cũng kiểm tra gateway credential, entitlement hiện hành và từ chối registration thiếu setup thực.
- Không có migration mới trong lượt Fix & Verify này; schema/snapshot hiện tại giữ nguyên. `has-pending-model-changes` báo không có thay đổi model. Không chạy migration vào database ứng dụng.

### Phạm vi chưa được chứng minh bởi các test mới

Các test mới trực tiếp bao phủ KTV được phân công, KTV không được phân công, gateway role không khớp, registration trước kích hoạt nhưng không được cấp collection target, setup Zone thiếu bị từ chối và thu hồi ở Launch Consume. Full suite 379/379 PASS, nhưng con số tổng không tự chứng minh riêng mọi ca nghiệp vụ trong checklist. Còn thiếu các kiểm thử Integration tách riêng: Gateway/serial chỉ được lắp ở job khác bị từ chối trong job hiện tại; collection-target API loại Zone A hết hạn nhưng vẫn giữ Zone B; rental entitlement hết hạn sau Download nhưng trước Launch Consume/Start; và Mission thử chứa target Zone hết hạn cùng Zone còn hạn bị từ chối nguyên trạng. Service entitlement và kiểm tra phạm vi Mission có test nền tảng liên quan, nhưng chưa thay thế các assertion đầu-cuối trên các điểm này. Vì vậy trạng thái tổng thể là PARTIAL cho đến khi bổ sung các ca đó. Không có kiểm chứng firmware.

### Lưu ý schema kho và hợp đồng Mission

Source kho hiện không có trường phân loại SKU inventory theo `GatewayRole`; lượt này kiểm tra role từ `GatewayType` thực tế và installation setup/serial được duyệt, không tuyên bố SKU tự nó chứng minh role. Source Mission hiện có nền tạo/lập lịch/thực thi có kiểm tra quyền nhưng chưa mô hình hóa đầy đủ riêng chuyến định kỳ 3 chuyến/ngày và Mission dịch vụ mua thêm. Bộ lập lịch, điều chỉnh waypoint, báo giá/thanh toán chuyến bổ sung thuộc B10 và không được thêm trong lượt này. Việc từ chối một Mission có target không hợp lệ không xóa quyền Farm hoặc các target Zone khác còn hiệu lực.

API `GET /api/device/gateways/{gatewayId}/collection-targets` dùng đồng thời header `X-Gateway-Code` và `X-Api-Key`; không có request body. Thành công là HTTP 200 với `ApiResponse<IReadOnlyList<CollectionTargetResponse>>`, JSON camelCase dạng `{"success":true,"data":[{"sensorGatewayId":12,"sensorGatewayCode":"SG001","sensorNodeId":34,"sensorNodeCode":"SN034","farmId":5,"zoneId":8}],"message":null}` (ID/mã ở đây minh họa cấu trúc, không phải dữ liệu môi trường). Danh sách rỗng trả `data: []`; Gateway không có quyền Farm hiện hành trả 403; thiếu/sai credential trả 401; GatewayId khác identity trong credential trả 403. Registration đã thu hồi hoặc target Zone hết hạn bị loại khỏi danh sách; Farm hết hạn khiến UAV Gateway không còn đủ điều kiện và trả 403. Kết quả endpoint chỉ là danh sách target có thể thu thập theo quyền hiện tại; Mission đã lập lịch vẫn là phạm vi cho phép tác vụ cụ thể.

Trong test log full Integration, worker nền có một số truy vấn `consultations` trước khi migration của database tạm tạo bảng, gây `42P01 relation "consultations" does not exist`. Đây là lỗi truy vấn thật trong giai đoạn khởi tạo TestServer/migration, không phải cảnh báo bị bỏ qua. Các test Startup 2/2 và Integration 379/379 kết thúc PASS; lỗi này không làm fail test trong lượt chạy. Cần tiếp tục xử lý riêng nếu muốn làm sạch test bootstrap/log; không đổi schema hay worker trong phạm vi MF02 này.

Git khi bắt đầu lượt sửa: branch `backend-merge-test`, HEAD `7774fd8a70e9ad047ea6a33c52db778d5580fe30`, 363 status paths (328 staged, 34 unstaged, 21 untracked). Sau lượt: cùng branch/HEAD, 363 paths (328 staged, 36 unstaged, 21 untracked). SHA-256 `.git/index` trước và sau đều `0D2689702959DB0ACE22025EAA01312D7430B64EDA69CC5DD67DBCDEC09D537B`; không có commit/push và không ghi vào Git index.

## 13. Quy tắc duy trì tài liệu

Mỗi khi có thay đổi liên quan đến luồng MF-02 trong Backend, cập nhật file này trong cùng lượt công việc. Ghi rõ phạm vi và lý do thay đổi, nghiệp vụ trước/sau, file/API/entity/migration bị ảnh hưởng, tác động dữ liệu, kết quả kiểm thử và phần còn phụ thuộc Frontend/firmware. Phân biệt nội dung đã có code với nội dung mới chỉ là đề xuất hoặc chưa kiểm thử trên thiết bị thật. Không để tài liệu mô tả lỗi thời so với source sau thay đổi.

## 14. B2.2.2 Final Fix & Verify — 03/12/2026

### Phạm vi và thay đổi lượt cuối

- KTV cấu hình SensorNode qua `PUT /api/installation-jobs/{jobId}/field-work/devices/{serialId}` có thể gửi cặp `uavGatewayId` và `sensorGatewayId`. Sensor Gateway mới phải có serial/setup được duyệt, đã xuất kho, thuộc đúng Installation Job và Zone hiện tại. UAV Gateway đang dùng của Farm không cần xuất kho/setup giả trong job mới; Backend yêu cầu physical setup/serial còn hiệu lực từ job cũ đúng Farm và xác nhận entitlement `UavGateway` ở cấp hợp đồng Farm.
- Kiểm tra lại cả Zone Expansion lẫn Rental Supplement. Đường Rental Supplement hiện có thể thêm Node/thiết bị vào Zone đang thuê; điều kiện tái sử dụng UAV Gateway cũ được mở rộng từ chỉ `scope.Expansion` sang `scope.Expansion || scope.Request.RentalSupplementId`. Validation entitlement Farm và setup vật lý cũ vẫn bắt buộc. Luồng này chưa có Integration Test riêng mô phỏng reuse Gateway trong Rental Supplement; cần bổ sung trước khi tuyên bố trường hợp đó đã được xác minh đầu-cuối.
- Không thêm migration/schema, không đổi quyền collection trước activation, không thay đổi Docker/Production, Frontend hay firmware. `dotnet ef migrations has-pending-model-changes` xác nhận model không đổi so với migration cuối.

### Kiểm thử cuối

| Chạy kiểm thử | Kết quả |
|---|---:|
| Release build trong test runner | PASS, 0 warning / 0 error |
| Targeted Integration — Zone Expansion reuse Farm UAV Gateway, Zone expiry/offline target, Farm expiry sau Download và registration revoke sau Ready | 4/4 PASS |
| Full Integration đầu tiên | 381/382 PASS; một lần `B12_Stops_activation_when_paid_at_the_wrong_time(edge: "late-payment")` trả HTTP 500 ở assertion race hai quyết định nghiệm thu đồng thời (kỳ vọng một 204/một 409). Không sửa test hoặc đổi nghiệp vụ để che lỗi này. |
| Chạy lại riêng các biến thể thời điểm thanh toán B12 | 2/2 PASS |
| Full Integration chạy lại | 382/382 PASS |
| Full Unit | 330/330 PASS |
| Startup trong Full Integration | 2/2 PASS |
| EF pending model changes | Không có thay đổi |
| `git diff --check` | PASS; chỉ có cảnh báo chuyển LF/CRLF từ các file làm việc đã tồn tại |

Integration mới `PaidInstallationWorkflowTests.B2_2_2_zone_expansion_reuses_active_farm_gateway_for_new_zone_registration` kiểm tra serial Gateway cũ không được dùng làm serial thiết bị của job mới; từ chối UAV Gateway Farm khác; cho phép đăng ký SG mới Zone B với UAV Gateway cũ cùng Farm; registration trước activation chưa cấp target Zone B; target Zone A hiện hữu còn nguyên; retry idempotent. `RentalEntitlementTests.Collection_targets_keep_active_zone_b_when_zone_a_expires_and_node_is_offline` chứng minh Zone A hết hạn bị lọc, Zone B còn hạn vẫn là target dù Node báo `OFFLINE`, và Mission Zone B được lập lịch. `DeviceMissionTests.Farm_rental_expiry_after_download_denies_launch_consume_and_start` và `Registration_revoked_after_download_and_launch_ready_denies_launch_consume` kiểm tra lại quyền trước lúc thực thi.

### API để bàn giao cho Trọng

`GET /api/device/gateways/{gatewayId}/collection-targets` cần hai header `X-Gateway-Code` và `X-Api-Key`, không có body. Response thành công là HTTP 200 theo `ApiResponse<IReadOnlyList<CollectionTargetResponse>>`; mỗi item có `sensorGatewayId`, `sensorGatewayCode`, `sensorNodeId`, `sensorNodeCode`, `farmId`, `zoneId`, ví dụ:

```json
{"success":true,"data":[{"sensorGatewayId":12,"sensorGatewayCode":"SG001","sensorNodeId":34,"sensorNodeCode":"SN034","farmId":5,"zoneId":8}],"message":null}
```

Đây là danh sách target được phép theo entitlement và registration Backend hiện tại, không phải mission plan. Pi cần đối chiếu ID SG/Node này với target ID của Mission đã tải và chỉ chạy phạm vi Mission; refresh API trước khi thực thi để phát hiện thu hồi/quyền hết hạn. Target không phản hồi là trạng thái kết nối/telemetry (không tự làm mất quyền thuê); target bị loại hoặc Mission bị từ chối do entitlement/registration là vấn đề quyền. Cache cũ khi Pi offline không thể phát hiện thu hồi mới. Chưa có mã C++/Python trong repo Backend để xác nhận Pi làm các bước trên; cần Trọng tích hợp và thử trên thiết bị.

### Mission nhiều Zone — PENDING IMPLEMENTATION

**Hạn chế hiện tại:** Entity `Mission` mang một `ZoneId`; target Mission và kiểm tra quyền hiện tại được xác nhận trong phạm vi Zone đó. `MissionTests.Zone_scoped_missions_reject_another_farm_or_targets_outside_the_selected_zone` xác nhận target khác Farm hoặc ngoài Zone được chọn bị từ chối. Backend hiện chưa biểu diễn một chuyến bay có target thuộc nhiều Zone trong cùng Farm.

**Lý do cần thay đổi:** Nghiệp vụ UAV đã thống nhất một UAV/UAV Gateway cấp Farm có thể phục vụ nhiều Zone. Khi một Zone hết hạn, Zone còn hạn cần tiếp tục hoạt động; Mission và tuyến bay phải xác định quyền theo từng target/Zone. Mô hình một `ZoneId` không thể mô tả đầy đủ phạm vi Mission này.

**Nghiệp vụ mục tiêu (chưa triển khai):**

- Một Mission có thể phục vụ nhiều Zone trong cùng Farm, nhưng không vượt quyền Farm, hợp đồng chính hoặc phạm vi đã được duyệt/thanh toán.
- Mỗi target phải mang liên kết rõ tới `SensorGateway`, `SensorNode`, `Zone` và Farm; UAV/UAV Gateway tiếp tục được quản lý theo quyền thuê cấp Farm.
- Ba chuyến định kỳ mỗi ngày là yêu cầu nghiệp vụ mục tiêu; giờ cụ thể chưa chốt. Khi Zone hết hạn, kế hoạch tương lai phải loại target/waypoint hết quyền và sắp xếp tuyến mới trong giới hạn bay an toàn đã xác minh, không làm gián đoạn Zone còn hạn.
- Với chuyến bay mua thêm, toàn bộ phạm vi yêu cầu phải được kiểm tra trước báo giá, thanh toán và thực thi. Không tự ý thu hẹp phạm vi đã thanh toán. Lập lịch và thanh toán thuộc B10, không được xem là đã có trong B2.2.2.
- Node/Gateway không phản hồi là tình trạng thiết bị/kết nối, không tự thu hồi entitlement. Thiết bị hết hạn thuê phải bị loại khỏi quyền thu thập.

**Các thành phần có thể bị ảnh hưởng khi triển khai:**

- **Backend/domain:** `Mission` và hợp đồng tạo/sửa Mission cần biểu diễn nhiều Zone; validation target phải đối chiếu từng Zone với cùng Farm và registration/entitlement hiện hành. `MissionRepository` và các bước Download, Launch Ready, Launch Consume, Start cần kiểm tra quyền theo toàn bộ target, không chỉ một `ZoneId`.
- **API:** API quản lý Mission, API Mission cho thiết bị/UAV Gateway và DTO response/download có thể cần thay đổi để truyền danh sách Zone cùng quan hệ target–SG–Node–Zone. Cần giữ tương thích hoặc có phiên bản hợp đồng rõ ràng cho firmware đang dùng.
- **Database:** Có khả năng cần chuẩn hóa quan hệ Mission–Zone (ví dụ bảng liên kết) và bổ sung Zone/Farm identity ở target hoặc waypoint. Đây mới là hướng cần khảo sát, không phải quyết định schema; phải xác định migration dữ liệu, lịch sử Mission cũ và rollback trước khi tạo migration.
- **Firmware:** Raspberry Pi cần hiểu Mission nhiều Zone, ánh xạ target với Sensor Gateway/SensorNode, nhận phạm vi tuyến mới và từ chối thực thi khi quyền hiện hành không còn hợp lệ. C++/Python firmware chưa có trong repo Backend này nên thành viên MF02 cần cập nhật hợp đồng và kiểm chứng trên thiết bị thật.
- **Điều hướng/an toàn bay:** B2.2.2 không xác minh thuật toán waypoint, thời gian bay, pin, vùng cấm hay an toàn khi tái sắp xếp tuyến. Không được tự động bỏ waypoint hoặc đổi phạm vi chuyến đã thanh toán nếu chưa có quy tắc an toàn/nghiệp vụ và kiểm thử tương ứng.

**Đã có từ B2.2.2:** entitlement Farm/Zone, collection-target API lọc quyền hiện hành, registration UAV Gateway–Sensor Gateway–SensorNode, kiểm tra quyền tại các bước thực thi và kiểm thử Zone hết hạn/Zone còn hạn. Những phần đó là nền tảng, chưa đồng nghĩa Backend đã hỗ trợ Mission nhiều Zone.

**Chưa triển khai:** schema và API Mission nhiều Zone; điều chỉnh/lập lịch tuyến định kỳ; tái tạo waypoint sau hết hạn Zone; báo giá/thanh toán chuyến bay mua thêm; đồng bộ hợp đồng với firmware; offline cache/revocation; và kiểm thử bay/phần cứng. Trạng thái toàn bộ hạng mục này là **PENDING IMPLEMENTATION**.

**Integration Tests cần bổ sung khi bắt đầu triển khai:**

1. Một Farm có ít nhất hai Zone còn hạn: tạo Mission đa Zone, xác nhận mỗi target giữ đúng SG/Node/Zone/Farm và collection target hợp lệ.
2. Từ chối target thuộc Farm khác, Zone khác Farm, registration sai/đã thu hồi, Zone chưa kích hoạt hoặc đã hết hạn; giữ nguyên quyền của Zone còn hạn.
3. Tạo kế hoạch gồm Zone A hết hạn và Zone B còn hạn: không phát lệnh thu thập ở A, B tiếp tục được phục vụ; kiểm tra kế hoạch cũ bị từ chối hoặc cập nhật theo chính sách đã chốt.
4. Hết quyền sau Download, Launch Ready hoặc sau khi kế hoạch đã được tạo: kiểm tra lại ở Consume/Start và bảo toàn lịch sử Mission/flight đã hoàn thành.
5. Thiết bị A offline nhưng còn entitlement: không giả lập dữ liệu, không chặn target B; phân biệt trạng thái offline với hết quyền.
6. Hết hợp đồng chính cấp Farm: UAV/UAV Gateway và mọi Zone/target thuộc Farm không còn quyền, kể cả khi một Zone term còn ngày hiệu lực.
7. KTV mở rộng Zone hoặc thêm thiết bị vào Zone đang hoạt động: tái sử dụng UAV Gateway hợp lệ của Farm; xác minh serial/setup, registration và target mới sau kích hoạt.
8. Mission mua thêm: kiểm tra toàn bộ phạm vi/Zone và thời gian thuê trước báo giá, thanh toán, Download và thực thi; bảo đảm không tự giảm phạm vi đã thanh toán.
9. Waypoint/tuyến sau khi một Zone hết hạn: chỉ đổi kế hoạch tương lai theo chính sách đã duyệt; kiểm tra giới hạn bay/an toàn, plan revision và không sửa lịch sử.
10. Tương thích firmware: Pi nhận DTO Mission nhiều Zone và collection targets, đối chiếu target, xử lý quyền đổi khi online; thử đồng bộ/cache/retry trên Raspberry Pi và ESP thật theo hợp đồng firmware.
11. Migration/tương thích dữ liệu: nâng cấp Mission một Zone hiện có, đọc lại Mission cũ và lịch sử, kiểm tra rollback/backup trên PostgreSQL kiểm thử.

### Giới hạn xác minh và trạng thái

- Mission hiện được gắn một `ZoneId`; `MissionTests.Zone_scoped_missions_reject_another_farm_or_targets_outside_the_selected_zone` xác nhận target ngoài Zone của Mission bị từ chối. Vì vậy mô hình Backend không thể tạo Mission chứa đồng thời Zone A hết hạn và Zone B còn hạn; chưa có Integration Test đúng nguyên dạng ca đó. Kiểm tra quyền Zone còn hạn/hết hạn và quyền Mission chạy sau Download đã được kiểm chứng riêng.
- Full suite lần chạy lại đều đạt, nhưng có một lần lỗi không ổn định ở cạnh tranh hai quyết định nghiệm thu trong B12. Đây nằm ngoài thay đổi MF02; nếu tái diễn cần điều tra riêng, không xem một lần rerun PASS là đã chứng minh hết race.
- TestServer vẫn ghi lỗi thật `42P01 relation "consultations" does not exist` do `ConsultationAssignmentWorker` query trước lúc migration tạo bảng. Các startup/full tests vẫn kết thúc PASS. Không sửa theo giới hạn yêu cầu.
- Chưa test phần cứng, firmware, Sync/offline persistence, ingest sau revoke hay Rental Supplement reuse Gateway đầu-cuối.
- Kết luận lượt Final Fix & Verify: **PARTIAL**. B2.2.2 Backend cốt lõi và regression đã qua, nhưng chưa đánh dấu PASS do các ca Rental Supplement reuse và Mission liên quan nhiều Zone chưa được kiểm thử/không biểu diễn được bằng model hiện tại; lần lỗi concurrency B12 cũng cần theo dõi nếu lặp lại. Không tự chuyển sang B2.2.3.

## 15. Đăng ký và đồng bộ cấu hình IoT — trạng thái triển khai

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
| Thêm Zone hoặc bổ sung thiết bị mà reuse UGV Farm | **IMPLEMENTED (Backend có điều kiện; Rental Supplement đã có Integration Test)** | Path Zone Expansion đã được kiểm thử. Rental Supplement reuse UGV cùng Farm cũng đã được kiểm thử bổ sung trong mục 16; phạm vi test không bao gồm cấu hình/provisioning firmware hoặc Sync ingest. |
| Nhiều cảm biến vật lý sau một Sensor Gateway | **PENDING IMPLEMENTATION (data contract)** | Một SensorNode hiện có thể chứa nhiều `SensorChannel`, nhưng `GatewaySensorRegistration` chứa một `SensorNodeId`; unique filtered index cũng chỉ cho phép một registration active trên mỗi `SensorGatewayId`. Chưa có quan hệ SG→nhiều SensorNode/serial cảm biến vật lý. Vì vậy không thể tuyên bố Backend hiện biểu diễn đầy đủ một SG nối nhiều cảm biến vật lý. |
| Serial cảm biến vật lý, driver, chân GPIO, loại board và kiểm tra xung đột chân | **PENDING IMPLEMENTATION** | `FieldSetup` hiện không có các trường này. `hardwareCode` dùng để ánh xạ SensorNode; channel chỉ có `measurementCode`/`channelCode`. Backend không provisioning driver/pin map. |
| API phân phối cấu hình/credential an toàn tới Raspberry Pi và provisioning Sensor Gateway | **PENDING IMPLEMENTATION** | Collection-targets chỉ trả identity/scope target, không trả cấu hình đầy đủ, pin/driver, secret hay credential cho SG. Chưa có API provisioning, key rotation, signed configuration, delivery ACK hoặc giao thức ESP provisioning trong source đã kiểm tra. |
| Website KTV gửi fields mới và kiểm tra config vật lý | **PENDING VERIFICATION** | Backend endpoint nhận dữ liệu, nhưng lượt này không đối chiếu Frontend form hoặc kiểm thử từ trình duyệt. Backend response `204`/functional check không chứng minh Pi/ESP đã áp dụng cấu hình. |
| Raspberry Pi thay danh sách `trusted_nodes` thủ công bằng đồng bộ Backend | **PENDING IMPLEMENTATION / VERIFICATION** | Firmware Python không có trong repo Backend. Không thể xác nhận hiện trạng hoặc cách `trusted_nodes` được nạp từ repo này. |
| ESP8266 cấu hình cảm biến động, ACK/failure và giữ offline buffer | **PENDING IMPLEMENTATION / VERIFICATION** | Firmware C++/ESP8266 không có trong repo Backend; không kết luận cơ chế offline/ACK hiện tại có hay hoạt động. |
| Kiểm thử kết nối và thu thập trên Raspberry Pi/ESP thật | **PENDING VERIFICATION** | Chưa có bằng chứng kiểm thử phần cứng. Integration tests chỉ xác minh API, persistence và quyền bằng TestServer/PostgreSQL tạm. |

### Việc cần thành viên IoT tiếp tục chốt

1. Xác định Sensor Gateway là một SensorNode nhiều channel hay cần một Gateway ánh xạ nhiều SensorNode/cảm biến; cập nhật data model và unique constraint nếu cần để hỗ trợ nhiều cảm biến vật lý.
2. Chốt API/schema provisioning: cấu hình sensor identity, driver, GPIO/pin map, channel, phiên bản cấu hình, trạng thái ACK/lỗi và tương thích firmware; xác định cơ chế bảo mật, cấp/rotate/revoke credential, chống replay và lưu secret.
3. Chốt cơ chế Pi đồng bộ allowlist/registration, cache khi mất mạng, xử lý revoke/entitlement đổi hạn và không làm gián đoạn SG khác còn quyền. `collection-targets` không được dùng như cấu hình đầy đủ hoặc nguồn cấp credential.
4. Chốt ESP provisioning và xác nhận áp dụng; kiểm tra loại board, driver, pin conflict, timeout, cấu hình lỗi, retry/idempotency và hành vi sau reboot.
5. Xác nhận Frontend KTV gửi đúng serial/measurement/channel/Gateway IDs; chứng minh trên UI và thiết bị, không suy ra từ việc API Backend tồn tại.
6. Chạy Integration Tests cho các ca liệt kê ở yêu cầu MF02 (lắp lần đầu, thêm sensor vào SG, thêm SG vào Zone, Zone Expansion reuse UGV, Farm khác, hết hạn từng Zone, offline, cấu hình không tương thích và retry), rồi kiểm thử end-to-end trên đúng branch/commit firmware và phần cứng thật.

Các mục provisioning/protocol/credential, cấu hình động và đồng bộ offline chưa chốt kỹ thuật được đánh dấu **PENDING IMPLEMENTATION** hoặc **PENDING VERIFICATION** như bảng trên; không xem đây là phần đã hoàn tất của B2.2.2. Mục Mission nhiều Zone ở trên vẫn giữ nguyên trạng thái **PENDING IMPLEMENTATION**.

## 16. B2.2.2 Final Verification — Rental Supplement (03/12/2026)

Phần này cập nhật kết quả xác minh Rental Supplement; giữ nguyên các mục bàn giao Mission nhiều Zone và provisioning ở trên. Các test dùng TestServer và PostgreSQL tạm do `scripts/Test-Postgres.ps1` tạo riêng, không dùng database ứng dụng và không kiểm thử trên phần cứng thật.

### Hành vi và phạm vi đã xác minh

- **TC01 — Bổ sung channel trên Sensor Gateway/Node hiện có: PASS.** Test cấu hình serial được cấp cho công việc vào SensorNode đang hoạt động, thêm channel ở trạng thái chờ kích hoạt, giữ nguyên channel và Gateway registration cũ, không tạo UAV/Sensor Gateway mới. Sau khi kích hoạt, lịch sử channel mới được cấp quyền.
- **TC02 — Bổ sung Sensor Gateway và Node mới, tái sử dụng UGV cấp Farm: PASS.** Test tạo SG/Node từ serial hợp lệ trong công việc và đăng ký với UGV hiện có cùng Farm. Gateway thuộc Farm khác và serial UGV không thuộc phạm vi job bị từ chối; gửi lặp cấu hình không tạo registration active trùng. Không tạo UGV mới.
- **TC03 — Quyền trước/sau kích hoạt: PASS ở API quyền đã kiểm tra.** Trước kích hoạt, lịch sử channel mới trả 403. Với SG/Node mới, collection-targets không trả target mới; target cũ còn hợp lệ vẫn được trả. Sau kích hoạt, history channel mới được phép, collection-targets có target mới theo SensorNode và Mission schedule được chấp nhận cho Node có quyền.
- **TC04 — Không ảnh hưởng thiết bị đang hoạt động: PASS trong fixture kiểm thử.** Registration/channel cũ vẫn active, liên kết không bị thay thế hoặc thu hồi, entitlement Farm của UGV không bị nhân đôi, retry cấu hình giữ một registration active. Test xác nhận trạng thái thiết bị cũ trước và sau kích hoạt.

Test thêm vào `tests/FarmMonitoring.IntegrationTests/Installations/PaidInstallationWorkflowTests.cs`:
`B2_2_2_rental_supplement_reuses_farm_gateway_without_affecting_existing_registration` (2 scenario). Regression targeted gồm hai giá trị B12, B133 và hai scenario supplement: **5/5 PASS**.

### Granularity và giới hạn kết luận

- Backend registration và collection-targets gắn quyền ở cấp **SensorNode**; collection-target item hiện có `sensorGatewayId`, `sensorNodeId`, Farm và Zone, không có `SensorChannelId`.
- TC01 thêm một `SensorChannel` cho SensorNode đã có quyền. Vì vậy target Node hiện hữu vẫn được trả trước activation; việc đó không chứng minh channel mới đã có quyền ingest. Endpoint đọc lịch sử channel mới trả 403 khi channel còn pending và 200 sau activation.
- Ở TC02, Node mới không được trả làm collection target trước activation và xuất hiện sau activation. Mission authorization/scheduling cho Node đó cũng được gọi sau kích hoạt.
- Các test đang kiểm tra API quyền, persistence, history và Mission. Một số `SensorReading` được seed trực tiếp trong database kiểm thử để kiểm tra history; không gửi payload qua Sync API. **Sync ingest authorization, idempotency/offline replay và thu hồi quyền channel ở luồng Sync: PENDING VERIFICATION — B2.2.3.** Không tuyên bố thiết bị thật đã thu thập dữ liệu.
- Mô hình test không bổ sung serial riêng cho từng cảm biến vật lý, ánh xạ driver/GPIO hoặc provisioning động. Các giới hạn ở mục 15 vẫn **PENDING IMPLEMENTATION / PENDING VERIFICATION** theo phần tương ứng.

### Final verification

- Targeted Integration: **5/5 PASS**.
- Full Unit: **330/330 PASS**.
- Full Integration: **384/384 PASS**, gồm Startup **2/2 PASS**.
- Release build từ full Integration run: **PASS**, 0 warning, 0 error.
- `dotnet ef migrations has-pending-model-changes` (design-time, dùng giá trị connection string giả; không kết nối database): **PASS — không có thay đổi EF model kể từ migration cuối**.
- `git diff --check`: **PASS**. Git index hash trước/sau xác minh không đổi.
- Không sửa production Backend source, schema/migration, Frontend hoặc firmware trong lượt final verification này; thay đổi lượt này là Integration Test và handover này.

### Trạng thái bàn giao

Các ca Backend Rental Supplement TC01–TC04 thuộc phạm vi test nêu trên đã được xác minh: **PASS**. Phần provisioning IoT, xác thực/ingest Sync, offline/revoke trên firmware và Mission nhiều Zone vẫn được bàn giao ở trạng thái **PENDING IMPLEMENTATION** hoặc **PENDING VERIFICATION** trong các mục trước; kết quả test supplement không đóng các phạm vi đó và không tự mở B2.2.3.

## 17. B2.2.3.1 Audit Sync và dữ liệu nghiệm thu (03/12/2026)

### Phạm vi và trạng thái

Đây là audit source và đề xuất thiết kế, chưa sửa production logic, Frontend, firmware, schema hoặc migration; không chạy test hay dùng database ứng dụng. Nội dung hiện trạng dưới đây dựa trên Backend và Frontend source trong checkout. `IMPLEMENTED` nghĩa là có code, không chứng minh đã chạy trên firmware/phần cứng thật.

### Luồng Sync hiện tại

API đang có là `POST /api/device/gateways/{gatewayId}/sync` trong `SyncController.Synchronize`. API chỉ nhận Device Authentication: đúng một `X-Gateway-Code` và `X-Api-Key`; identity đã xác thực phải trùng `{gatewayId}`. Human JWT không thay thế credential thiết bị.

Body theo `SyncRequest` hiện có: `batchKey`, `missionId` nullable, `records[]` (`sensorNodeCode`, `channelCode`, `sourceRecordKey`, `value`, `measuredAt`, `collectedAt`, `qualityStatus`), `collectionResults[]` và `unresolvedRecords[]` tùy chọn. Collection results yêu cầu Mission; giới hạn hiện tại tối đa 1.000 readings, 1.000 outcomes và 100 unresolved records. API trả HTTP 200 với `ApiResponse<SyncResponse>`; response có Accepted/Duplicates/Rejected và status/error theo từng record. Record bị từ chối không làm mất các record hợp lệ khác trong batch.

Trong `SyncService.SynchronizeAsync` có hai nhánh quyền khác nhau:

1. **Không có MissionId:** `SyncRepository.ActiveGatewayFarmsAsync` chỉ tìm Farm theo `RentalDeviceAssignments` còn hiệu lực, Farm/Owner đang hoạt động và membership Owner; mỗi reading sau đó chỉ cần Node thuộc một Farm trong tập đó. Code không kiểm tra Zone còn hạn, entitlement của SensorNode/SensorChannel, `GatewaySensorRegistration` active hoặc Sensor Gateway nguồn.
2. **Có MissionId:** Backend yêu cầu Mission tồn tại, Mission gán đúng UAV Gateway và đã bắt đầu (không còn PENDING/SCHEDULED); record cần Node thuộc Farm/Zone Mission và Node nằm trong Mission targets. Đây là target ở cấp SensorNode; không kiểm tra registration Sensor Gateway hoặc entitlement riêng của channel tại lúc nhận. Nhánh này không gọi `ActiveGatewayFarmsAsync`/`RentalEntitlementService` lúc nhận dữ liệu; terminal/historical mission có thể gửi delayed upload theo quy tắc hiện hành. Vì vậy không thể dùng thời điểm request nhận để kết luận dữ liệu offline được thu trước hay sau khi Zone hết hạn.

Ở cả hai nhánh, channel cần tồn tại, channel và Node phải `IsActive`; đó là kiểm tra trạng thái bật, không phải kiểm tra quyền thuê. `ProcessUnresolved` cũng chỉ xác định Node và áp dụng scope Farm hoặc Mission target; record archive chưa ánh xạ channel nên không có quyền channel để xác minh. Payload unresolved được lưu trong `archived_sensor_records`, không phải SensorReading hợp lệ.

Idempotency hiện có: cùng gateway + batchKey + payload hash hoàn chỉnh trả lại response đã lưu; dùng batchKey với payload khác trả 409. Reading có unique key theo SensorChannel + SourceRecordKey. Batch một phần giữ kết quả từng record và có thể xử lý lại record bị reject khi retry cùng payload.

**Phát hiện cần xử lý trước khi coi là quyền thu thập chính thức:**

- Channel bổ sung còn `PendingRentalSupplementId` nhưng `IsActive=true` trên Node đang có quyền vẫn có thể được Sync ghi nếu Gateway qua được scope hiện tại. Backend chưa gọi `IRentalEntitlementService.AuthorizeAsync` với `SensorChannel`.
- Sensor Gateway đã bị revoke registration không được kiểm tra ở Sync. Contract Sync chỉ nhận NodeCode + ChannelCode và xác thực UAV Gateway; Backend không biết Sensor Gateway vật lý nào đã phát dữ liệu. Với Node thuộc đúng Farm/mission, dữ liệu vẫn có thể qua dù registration đã revoke.
- UGV thuê cấp Farm qua MF01 được lưu bằng `ElectronicRentalFarmSerial`; nhánh Sync không Mission hiện chỉ đọc `RentalDeviceAssignments`. Do đó chưa có bằng chứng nhánh này nhận diện entitlement UGV MF01 mới. Đây là điểm tích hợp cần xác minh/sửa, không suy ra từ collection-targets hoặc Mission Sync.
- Mission Sync xác thực Mission gateway và target Node, nhưng không tái kiểm tra registration UGV↔SG↔Node hay quyền channel. Node Farm khác bị từ chối theo Farm/Zone Mission; nguồn SG Farm khác không thể phân biệt nếu payload không mang/không chứng minh identity SG.

Các bằng chứng code chính: `src/FarmMonitoring.Api/Controllers/DeviceIntegration/SyncController.cs`; `src/FarmMonitoring.Application/Features/DeviceIntegration/Services/SyncService.cs` (`SynchronizeAsync`, `ProcessRecord`, `ProcessUnresolved`, `CanCollect`); `src/FarmMonitoring.Application/Features/DeviceIntegration/Contracts/SyncContracts.cs`; `src/FarmMonitoring.Infrastructure/Repositories/DeviceIntegration/SyncRepository.cs` (`ActiveGatewayFarmsAsync`, `LockChannelsAsync`); `src/FarmMonitoring.Application/Features/Rentals/Rules/RentalEntitlements.cs`; `src/FarmMonitoring.Infrastructure/Repositories/Rentals/RentalEntitlementRepository.cs`; `src/FarmMonitoring.Infrastructure/Repositories/DeviceIntegration/GatewaySensorRegistrationRepository.cs`.

> Mục 17 ghi nhận trạng thái trước khi triển khai trong mục 18; các phát hiện được xử lý ở mục 18 không còn mô tả trạng thái source hiện tại.

## 18. B2.2.3.1 Operational Sync và dữ liệu nghiệm thu

### Trạng thái

- **IMPLEMENTED (Backend source/migration):** quyền Operational Sync ở cấp Farm/Zone/Node/Channel; role UAV Gateway; registration active; phân biệt purpose; bộ lọc dữ liệu vận hành; snapshot acceptance có mốc thời gian; batch/replay giữ idempotency và không đổi purpose.
- **BACKEND VERIFICATION (cập nhật tại Mục 19):** Release build PASS; Unit 330/330 PASS; full Integration 392/392 PASS; B12 concurrence 10/10 PASS; EF pending-model check không có thay đổi; migration script không có backfill. Chưa xác nhận phần cứng thật.
- **PENDING IMPLEMENTATION (B3):** quyền TEST theo Installation Job, Technician, serial/setup/Node/Channel và thời hạn; cấp quyền UAV Gateway/Mission; tiếp nhận TEST thật; thu hồi quyền.
- **PENDING IMPLEMENTATION (B2.2.3.2):** bằng chứng offline tin cậy, chống replay và chính sách delayed upload qua thời điểm hết quyền.
- **PENDING VERIFICATION (IoT):** danh tính Sensor Gateway vật lý trên payload/truyền thông, cấu hình Raspberry Pi/ESP8266 và thử nghiệm phần cứng.

### Luồng Operational Sync sau triển khai

`POST /api/device/gateways/{gatewayId}/sync` giữ nguyên request. Thiết bị gửi `batchKey`, `missionId` tùy chọn, `records[]` gồm NodeCode, ChannelCode, source key, value, `measuredAt`, `collectedAt`, quality; collection results chỉ đi kèm Mission; unresolved là payload thô cấp Node. Device Authentication cần `X-Gateway-Code` và `X-Api-Key`; gateway identity phải khớp route.

`SyncService.SynchronizeAsync` khóa/kiểm tra UAV Gateway active, rồi lấy danh sách target bằng `GatewaySensorRegistrationService.AuthorizedTargetsAsync`. Service này xác minh entitlement Farm của UAV Gateway (hỗ trợ MF01 `ElectronicRentalFarmSerial` và legacy assignments), sau đó giữ lại các liên kết active UAV Gateway → Sensor Gateway → SensorNode có thiết bị đúng loại, lắp đặt hợp lệ và quyền thuê còn hạn. Mỗi reading được đối chiếu target Farm/Zone, target Mission khi có Mission, trạng thái Node/Channel và entitlement riêng `SensorChannel` qua `IRentalEntitlementService.AuthorizeAsync`. Legacy MF02 ánh xạ quyền Channel theo SensorNode trong hợp đồng legacy; MF01 dùng binding channel đã cài đặt và thời hạn Zone.

Record hợp lệ được lưu `Purpose=Operational`, `InstallationJobId=null`. Request không cho client tự chọn TEST. Mỗi item trả `ACCEPTED`, `DUPLICATE` hoặc `REJECTED`; một channel/Node không được phép không làm mất record khác đủ quyền. Không có Mission vẫn phải đủ entitlement Farm và registration target. Có Mission, quyền Mission/target được cộng thêm, không thay thế quyền channel. UGV không có quyền Farm là HTTP 403; không có target hợp lệ thì các record bị từ chối theo item. Batch key giống payload trả response đã lưu; payload khác cùng batch key trả HTTP 409. Source key của record TEST/legacy không được nhận lại thành Operational.

Collection targets hiện trả Node-level target, không trả danh sách SensorChannel, driver, GPIO hay credential. `POST/GET/DELETE /api/gateways/{uavGatewayId}/sensor-gateways` là API quản trị registration; `GET /api/device/gateways/{gatewayId}/collection-targets` là API thiết bị lấy target. Không có API cấp secret hay provisioning firmware mới trong mục này.

### Tách purpose và giữ quy trình nghiệm thu

Model `SensorReading` có enum `SensorReadingPurpose` (`Operational`, `InstallationTest`) và `InstallationJobId`. Migration `20261202225054_B2231SensorReadingPurpose` thêm `purpose` nullable, `installation_job_id` nullable FK `installation_jobs` với RESTRICT, constraint cho phép legacy `(NULL,NULL)`, Operational chỉ với job NULL, InstallationTest bắt buộc job, và hai index purpose/channel/time, job/channel/time. Migration **không backfill** và không đổi/xóa record cũ; legacy NULL được giữ không phân loại.

Backend tự đặt purpose từ quyền đã xác minh. Operational dashboards/history/latest/comparison/crop support/alerts/Mission transfer/sensor reports chỉ lọc `Purpose=Operational`. Field-work (`InstallationFieldRepository.DevicesAsync`), report snapshot (`Reports`) và customer/admin acceptance chỉ đọc TEST thuộc đúng job; acceptance chỉ tính measurement nhận và đo trước `InstallationReport.CreatedAt`, nên số đo đến sau không thay đổi bằng chứng của report đã duyệt. Activation không chạy phép chuyển purpose. Các API HTTP, UI nghiệm thu và quy trình KTV → Admin → khách hàng → thanh toán → kích hoạt không được xây lại ở bước này.

Do chưa có grant TEST B3, KTV chưa có luồng thiết bị hợp lệ để thu số đo thật của thiết bị chưa kích hoạt. Việc seed `InstallationTest` trong integration fixture chỉ kiểm tra bộ lọc, job binding, snapshot và tính bất biến; **không chứng minh** quyền TEST hoặc thiết bị thật hoạt động. Không tạo chế độ TEST giả.

### Offline và firmware

Trong B2.2.3.1, backend đánh giá quyền tại thời điểm nhận batch. Backend không tin riêng `MeasuredAt`/`CollectedAt` để nhận upload sau khi quyền hết hạn; delayed upload hợp lệ có thể bị từ chối cho đến khi B2.2.3.2 bổ sung bằng chứng thời điểm tin cậy. Thiết bị phải giữ batch chưa được chấp nhận và retry theo contract hiện tại; không coi HTTP 200 cho batch có item REJECTED là đã đồng bộ hết.

Raspberry Pi cần tiếp tục đồng bộ cấu hình target và registration từ Backend, phân biệt item ACCEPTED/DUPLICATE/REJECTED, lưu bản ghi chưa được chấp nhận và phát lại batch theo cùng `batchKey`/payload. ESP8266 cần đảm bảo NodeCode/ChannelCode/source key ổn định và chỉ ACK dữ liệu sau khi có kết quả chấp nhận tương ứng. Đây là yêu cầu bàn giao firmware; chưa sửa hay xác minh source Python/C++ hoặc thiết bị trong mục này. Backend hiện không có bằng chứng xác thực Sensor Gateway vật lý trong từng record; thiết kế identity đó cần thống nhất với thành viên IoT trước khi tuyên bố chống giả mạo nguồn hoàn chỉnh.

### Thay đổi code và kiểm thử

- `SensorReading.cs`, `SensorReadingConfiguration.cs`, snapshot EF và migration trên: purpose, FK job, integrity constraint/index.
- `SyncService.cs`: chỉ UAV Gateway; target active registration; entitlement channel; server-set Operational; replay không phân loại lại record.
- `RentalEntitlementRepository.cs`: legacy channel permission lấy Zone của Node khi ánh xạ từ Node-level assignment.
- `SensorDataRepository.cs`, `ReportRepository.cs`, `MissionRepository.cs`, `CropSupportRepository.cs`, `AlertMonitoringRepository.cs`: chỉ expose/aggregate Operational.
- `InstallationFieldRepository.Devices.cs`, `InstallationFieldRepository.Acceptance.cs`: hiển thị TEST đúng job trong nghiệm thu và đóng băng latest theo thời điểm report.
- Integration test bao gồm MF01 UGV cấp Farm, Zone hết hạn/còn hạn, batch hỗn hợp, channel không có quyền, registration revoke, TEST/legacy isolation, activation giữ purpose và snapshot acceptance. Unit fixtures bao gồm retry/partial batch và unresolved authorization.

**Kết quả xác minh ban đầu** ở đây đã được thay bằng kết quả Final Fix tại Mục 19. Bảng trạng thái audit ở phần sau vẫn là ảnh chụp trước khi triển khai; Mục 19 là trạng thái Backend hiện hành.

### Roadmap tiếp theo

1. **B2.2.3.2 — Offline, trusted collection-time evidence, delayed upload và replay**; không dựa vào timestamp tự khai của thiết bị.
2. **B2.2.3.3 — Final Verification Sync** sau B2.2.3.2.
3. **B2.2.4 — Quyền xem dữ liệu lịch sử** và chính sách dữ liệu sau khi Zone/hợp đồng hết hạn.
4. **B3 — Installation Test grant** gắn KTV, job, serial/setup/Node/channel, hạn dùng, UAV Gateway/Mission và thu hồi quyền.

Không coi Firmware offline, TEST end-to-end hoặc phần cứng xác minh là hoàn tất cùng Backend change này.

> Các mục bên dưới (từ “Luồng dữ liệu field-work...” đến “Kết luận audit”) là phần tiếp nối lịch sử của Mục 17 — trạng thái trước triển khai Mục 18. Nếu mô tả trái với Mục 18, Mục 18 là trạng thái source mới hơn.

### Luồng dữ liệu field-work và nghiệm thu MF01 hiện tại — audit trước Mục 18

1. KTV được phân công thao tác qua `PUT /api/installation-jobs/{jobId}/field-work/devices/{serialId}`. `FieldSetup` nhận serial route, `hardwareCode`, vị trí, các cặp `measurementCode`/`channelCode`, `functionalCheck`, notes và tùy chọn cặp `uavGatewayId`/`sensorGatewayId`. Backend kiểm tra serial thuộc job/setup được duyệt, Zone, vị trí và mapping; tạo/liên kết `SensorNode`, `SensorChannel`, `InstallationDeviceSetup`, `InstallationChannelBinding` và có thể ghi `GatewaySensorRegistration`. Đây là cấu hình/backend authorization record, không provision firmware.
2. `InstallationFieldRepository.DevicesAsync` lấy số đo mới nhất từ `sensor_readings` của channel đã bind, sau thời điểm setup; `Connected` yêu cầu node active và có đủ measurement đã đọc. Cờ `functionalCheck` và notes do KTV gửi; số đo trong field-work là giá trị đã nhận/lưu, không phải ô nhập giá trị đo thủ công. Tuy nhiên, Sync chưa có chế độ TEST hay quyền theo Installation Job nên source hiện không chứng minh rằng số đo này được nhận bằng một grant nghiệm thu có phạm vi job.
3. Khi KTV gửi `POST /api/installation-jobs/{jobId}/field-work/reports`, Backend chạy lại kiểm tra thiết bị/đọc số đo, rồi lưu snapshot thiết bị, cờ passed và `FieldReading[]` trong `installation_reports.FieldSnapshotJson`. Admin xem và duyệt/trả báo cáo qua `POST /api/installation-jobs/{jobId}/field-work/reports/review`. Trước luồng field-work điện tử, `InstalledDeviceCheck.TestResults` là text/bool do người lập report cung cấp; không đồng nhất với readings từ Sync.
4. Khi report được duyệt, Backend mở lượt acceptance. `GET /api/installation-acceptances/{jobId}` cho phép Owner đúng farm, Admin và Technician được phân công; Owner có thể quyết định khi đúng trạng thái. Admin có quyền xử lý dispute. Backend trả `checkedReadings` từ snapshot report và `latest` bằng truy vấn `sensor_readings` liên kết channel/setup. Frontend `InstallationAcceptancePage.jsx` render cả hai; Admin xem FieldReport detail qua `InstallationAdminPages.jsx`/`InstallationFieldWork.jsx`.
5. Payment/activation là bước sau acceptance. Supplement finalization xóa `PendingRentalSupplementId` khỏi Node/channel được kích hoạt. Không có loại bản ghi riêng để giữ SensorReading ở trạng thái “test” sau bước này.

Các bảng liên quan: `sensor_readings` (`SensorReading`, có `GatewayId`, `MissionId`, source key/timestamps nhưng không có installation job/purpose); `sync_batches` (`SyncBatch`); `sensor_nodes`; `sensor_channels`; `gateway_sensor_registrations`; `installation_device_setups`; `installation_channel_bindings`; `installation_reports` (snapshot JSON); `installation_acceptances`; `installation_trips`; `archived_sensor_records`.

Frontend liên quan gồm `FE/src/components/app/InstallationFieldWork.jsx`, `FE/src/components/app/InstallationReports.jsx`, `FE/src/pages/app/InstallationAdminPages.jsx`, `FE/src/pages/app/InstallationAcceptancePage.jsx` và `FE/src/components/app/InstallationAcceptanceTile.jsx`. `docs/api/FRONTEND_API_INTEGRATION.md` đánh dấu Sync là DEVICE_ONLY, không gọi từ browser người dùng; màn nghiệm thu đọc API nghiệm thu riêng. Audit source không kiểm thử tương tác UI trên trình duyệt.

### Phân biệt dữ liệu đang có và rủi ro hiển thị

- `SensorReading` là một kho chung; hiện không gắn Purpose/InstallationJob/AcceptanceRound. `missionId=null` cũng không có nghĩa chắc chắn là TEST, vì API cho phép Sync không Mission.
- Các query của Farm Owner lọc Zone hết hạn và channel/Node đang pending; `SensorDataRepository.LatestAsync` loại channel pending. Do đó channel bổ sung pending hiện không được trả qua dashboard/customer sensor APIs thông thường.
- Khi activation xóa cờ pending, các query latest/history dùng lại toàn bộ `sensor_readings` hợp lệ của channel, không lọc theo thời điểm activation hoặc nguồn “test”. Nếu dữ liệu nghiệm thu đã được nhận vào bảng này trước activation thì số đo test cũ có thể trở thành latest/history vận hành sau activation. Điều này không đáp ứng yêu cầu “test không tự động thành operational”.
- `AcceptanceDevicesAsync` lấy latest SensorReading từ sau `ConfiguredAt` nhưng không giới hạn `ReceivedAt`/`MeasuredAt` tại thời điểm report tạo. Vì vậy phần `latest` trên trang acceptance có thể thay đổi sau khi chụp report; `checkedReadings` mới là phần snapshot. Cần chốt có chủ đích hiển thị live latest hay snapshot cố định trong acceptance.
- Source có đường hiển thị số đo thật trong nghiệm thu, nhưng chưa có quyền test tạm thời cho Sync. Không tuyên bố luồng “KTV được phép test trước activation” đã được bảo đảm an toàn bởi Backend.

### Hướng thiết kế đề xuất (chưa triển khai/chưa chốt contract)

**Operational:** giữ endpoint và response per-record hiện có nếu tương thích; Backend cần authorize từng channel bằng entitlement hiện hành, kiểm tra Farm/Zone/Node/Channel, UGV cấp Farm và registration active UGV↔SensorGateway↔SensorNode. Khi có Mission, ngoài Mission gateway/status/target Node cần kiểm tra phạm vi registration/channel của từng reading. Dữ liệu không quyền phải có per-record REJECTED, còn record được quyền trong batch vẫn tiếp tục. Kết nối luồng này với nguồn entitlement MF01 `ElectronicRentalFarmSerial` và MF02 hiện hành; không để firmware hoặc body tự quyết định được quyền.

**Acceptance test:** tái sử dụng setup/serial/channel binding và job assignment hiện có; Backend cần một grant kiểm thử server-authorized, giới hạn đúng Installation Job, serial/setup/channel, KTV được phân công và thời gian/trạng thái công việc. Không chấp nhận cờ TEST tự khai báo từ Pi/ESP như cơ chế bỏ qua authorization. Chưa có contract cấp grant/session hoặc nguồn credential test trong source. Dữ liệu test phải được lưu/đánh dấu tách biệt với readings vận hành, truy vấn theo Installation Job/report; admin và Owner chỉ xem trong đúng phạm vi nghiệm thu. Khi activation không tự chuyển test readings thành readings chính thức. Việc chọn bảng/kiểu discriminator, response và endpoint cần quyết định trước khi code vì có thể cần schema/migration.

Đối với dữ liệu offline, không chỉ tin `CollectedAt` do thiết bị gửi: cần hợp đồng bằng chứng thời điểm thu thập có tính chống sửa và cho phép kiểm tra quyền tại thời điểm thu. Thiết kế/bằng chứng offline thuộc **B2.2.4**; không giải quyết trong audit này. Quyền kiểm thử tạm thời đầy đủ thuộc **B3**. Firmware Pi/ESP cần nhận đúng capability/credential Backend cấp, báo trạng thái kết nối/revoke và không tự bật chế độ test hoặc đổi scope.

Ví dụ thuê thêm 2 từ 5 channel đang chạy: trong Acceptance, KTV/Admin/Owner được đọc 7 channel qua dữ liệu nghiệm thu đã được cấp quyền; dashboard chính thức chỉ đọc 5 channel đang active. Sau activation, 7 channel có quyền operational; các bản ghi test trước activation vẫn phải ở kho/ngữ nghĩa test và không tự xuất hiện như dữ liệu vận hành. Hiện trạng code che 2 channel pending cho Owner trước activation, nhưng có nguy cơ lộ lại SensorReading test cũ sau khi pending flag bị xóa.

### Ma trận trạng thái và công việc tiếp theo

| Hạng mục | Trạng thái hiện tại | Công việc tiếp theo / phụ trách |
|---|---|---|
| Device auth, payload Sync, per-record outcomes, batch idempotency | **IMPLEMENTED** | Giữ contract tương thích; bổ sung test quyền theo từng record và retry partial khi thay đổi. Backend. |
| Mission gateway + Farm/Zone + target Node check | **IMPLEMENTED (Node-level)** | Thêm kiểm tra Sensor Gateway registration và SensorChannel entitlement cho từng record; không làm mất delayed upload được phép. Backend/MF02. |
| No-Mission current Farm check theo `RentalDeviceAssignments` | **IMPLEMENTED (legacy MF02 only)** | Hợp nhất với MF01 Farm-level ElectronicRental entitlement; kiểm tra UGV vừa kích hoạt qua MF01 có thể Sync không Mission. Backend. |
| Authorization channel trong Sync; Zone rental expiry; registration revoke/foreign SG | **PENDING IMPLEMENTATION** | Thiết kế và triển khai kiểm tra trên cả Mission/no-Mission và unresolved data; phân biệt Node Farm hợp lệ với physical SG identity. Backend + thành viên IoT chốt danh tính SG trong payload/transport. |
| Nhận dữ liệu kiểm thử qua Sync với quyền Installation Job | **PENDING IMPLEMENTATION** | Thiết kế grant/backend flow có scope serial/setup/channel + assigned KTV + thời hạn; không nhận quyền từ mode client. Backend (B3) và IoT cho protocol/device behavior. |
| Cô lập test data, không tự chuyển sang operational khi activation | **PENDING IMPLEMENTATION** | Chốt data model/API/read projections để test rows chỉ gắn job/acceptance; activation không promote chúng. Backend (có thể cần migration); Frontend cập nhật sau khi contract chốt. |
| Snapshot số đo acceptance và quyền xem của Admin/Owner/KTV | **IMPLEMENTED (một phần)** | API/UI có snapshot `checkedReadings`, latest readings và role checks. Chốt semantics live-vs-snapshot, thời gian chụp và test data source; không dùng chung lịch sử operational. Backend + Frontend. |
| CollectionTargets | **IMPLEMENTED (Node-level)** | Không coi đây là cấp quyền mỗi channel hay provisioning/credential. Cần đồng bộ kỳ vọng với per-channel Sync authorization. Backend/MF02 + IoT. |
| Offline evidence/thu thập trước hay sau hết hạn | **PENDING IMPLEMENTATION / B2.2.4** | Chốt cơ chế timestamp evidence chống sửa, replay và xác minh khi online; không authorize chỉ dựa trên timestamp client. Backend + firmware. |
| Kiểm thử thật Pi/ESP và giao diện Acceptance | **PENDING VERIFICATION** | Sau khi contract và firmware có, kiểm thử online/offline, revoke, expiry, test session, payment/activation và hiển thị từng role trên thiết bị/UI. IoT + Backend + Frontend. |

### Test cases cần bổ sung khi triển khai

1. Active channel hợp lệ được nhận; pending channel trên Node active bị reject trong Operational mode; mixed batch vẫn accept record hợp lệ.
2. Node/Channel mới pending; Zone hết hạn; Farm khác; inactive channel/Node; UGV entitlement MF01 và MF02; các nguồn quyền không được mở rộng chéo.
3. Sensor Gateway registration active cho đúng UGV/Farm/Node; bị revoke, registration khác UGV hoặc SG Farm khác thì record bị reject; xác minh contract nhận biết physical SG an toàn.
4. Mission/no-Mission cùng bộ ca; Mission chưa bắt đầu bị chặn; terminal Mission/delayed record phân biệt theo thời điểm thu thập có bằng chứng; không phá exact retry và partial retry.
5. UnresolvedRecords không được dùng để archive dữ liệu ngoài scope hoặc né kiểm tra channel; archive cũ và idempotency vẫn giữ nguyên.
6. Job/KTV được cấp test scope chỉ cho serial/channel/setup công việc hợp lệ, đúng cửa sổ trạng thái; job khác, KTV khác, hết hạn/đóng job, channel ngoài job, credential bị thu hồi đều bị chặn.
7. Acceptance report giữ snapshot; Owner/Admin/assigned Technician xem đúng scope; customer không đọc test rows của job khác; UI phân biệt rõ test snapshot và operational latest/history.
8. Trước activation chỉ channel active trong 5 channel xuất hiện ở dashboard vận hành; 2 channel test chỉ hiện trong acceptance. Sau activation 7 channel vận hành, nhưng readings test cũ không nhập vào official history/latest.
9. Race/Retry giữa revoke entitlement và nhận batch; payload hash conflict 409; cùng batch retry không nhân đôi readings/archive; nguồn dữ liệu lịch sử hợp lệ không bị sửa/xóa.

### Kết luận audit

Luồng MF01 hiện đã dùng số đo thật từ `sensor_readings` để kiểm tra kết nối và chụp vào báo cáo/acceptance, nhưng chưa có chế độ/entitlement test riêng. Sync chưa phân quyền đến channel và registration, hai nhánh có khác biệt; hơn nữa MF01 Farm-level entitlement chưa được đọc trong nhánh no-Mission. Dữ liệu pending được ẩn với Owner trước activation nhưng có thể lộ vào operational latest/history sau khi activation bỏ cờ pending. Đây là vấn đề logic/kiến trúc cần xử lý, chưa sửa vì yêu cầu B2.2.3.1 chỉ audit và chờ xác nhận.

Đề xuất phạm vi tiếp theo: xác nhận contract/policy phân biệt TEST và OPERATIONAL cùng việc cô lập lưu trữ; sau đó triển khai per-channel + registration authorization và quyền test có scope job ở Backend, với test cases ở trên. Giữ offline proof cho B2.2.4 và không thay đổi Mission nhiều Zone trong phần này.


## 19. B2.2.3.1 Final Fix & Verification (03/12/2026)

Mục này là kết quả hiện hành, thay thế tình trạng `383/384` và ma trận trạng thái ban đầu đã ghi tại Mục 18. Kiểm thử dùng PostgreSQL tạm do `scripts/Test-Postgres.ps1` tạo; không kết nối database ứng dụng và không apply migration lên database ứng dụng.

### Nguyên nhân deadlock — đã xác minh bằng PostgreSQL server log

Test `PaidInstallationWorkflowTests.B12_Uses_existing_zone_and_publishes_only_after_rent_payment(zeroService: False)` gửi hai `POST /api/installation-acceptances/{jobId}/decision` đồng thời. Cả hai request là của cùng một khách hàng/Farm Owner, cùng hồ sơ/lượt nghiệm thu và cùng quyết định `Agree=true`; đây không phải cuộc đua giữa Admin với khách hàng.

PostgreSQL ghi nhận hai transaction và chu trình khóa cụ thể:

1. Request quyết định nghiệm thu khóa `users` của khách hàng rồi khóa `installation_jobs` bằng `FOR UPDATE`. Sau đó request này cần khóa `electronic_rentals` để kiểm tra/cập nhật acceptance.
2. Request đồng thời đầu tiên đã commit acceptance và đi vào `ElectronicRentalRepository.TryActivateAsync`. Luồng cũ khóa `electronic_rentals` trước, rồi `INSERT rental_contracts`; khóa ngoại `rental_contracts.installation_job_id` cần khóa tham chiếu trên chính `installation_jobs`.
3. Transaction 1 giữ job và chờ rental; transaction 2 giữ rental và chờ job để insert. PostgreSQL hủy một transaction với SQLSTATE `40P01`. Test thấy một response 204 và một response 500 thay vì 204/409.

### Cách sửa và hành vi cạnh tranh

`TryActivateAsync` nay lấy khóa theo cùng thứ tự với quyết định nghiệm thu: **Owner (`users`) → Installation Job → Electronic Rental**. Sau khi lấy khóa, service đọc lại và xác thực job/request trước khi kiểm tra acceptance, payment rồi mới tạo hợp đồng. Điều này loại bỏ chu trình job↔rental đã thấy trong log, giữ nguyên transaction và state transition. Không bỏ authorization, không bỏ transaction và không nuốt deadlock để giả lập thành công.

- Request đồng ý thắng: trả 204 và commit tối đa một acceptance, một `RentalContract`, một lịch sử `ACTIVATED`; request trùng hoặc đối nghịch sau đó đọc trạng thái đã commit và trả 409.
- Request từ chối thắng: chỉ quyết định từ chối được commit; quyết định đồng ý cạnh tranh trả 409; không tạo hợp đồng/không kích hoạt.
- Thanh toán cọc đã xác minh không bị tạo lặp. Test xác nhận một transaction cọc, số `RentalContract` chính xác theo kết quả acceptance và chỉ một history `ACTIVATED` khi đủ điều kiện.
- Admin duyệt báo cáo vẫn là bước trước customer acceptance. Quyết định nghiệm thu không thay đổi việc theo dõi chuyến trở về của KTV.

### Dữ liệu cảm biến legacy chưa phân loại

Migration `20261202225054_B2231SensorReadingPurpose` chỉ thêm cột nullable, FK, constraint và index. Script đã kiểm tra không có `UPDATE sensor_readings`/backfill. Bản ghi cũ tiếp tục còn trong `sensor_readings`, giá trị và timestamp không bị xóa/ghi đè; `Purpose` của các dòng này vẫn NULL.

Do không có bằng chứng an toàn để phân biệt dữ liệu Operational cũ với dữ liệu kiểm thử cũ, backend **không** tự gán Purpose. Hệ quả được xác nhận từ các query hiện tại:

- Dashboard/overview readings, history, latest, comparison, sensor report, crop support, alert measurement và thống kê Mission chỉ lấy `Purpose=Operational`. Dòng cũ `Purpose=NULL` vẫn được lưu nhưng không xuất hiện trong các projection vận hành này. Điều này có thể làm thiếu hiển thị lịch sử MF01/MF02 hợp lệ được thu trước migration; đây là khả năng mất khả dụng ở màn hình, không mất dữ liệu gốc.
- Dòng TEST không được hiển thị nhầm như dữ liệu dashboard chính thức.
- Snapshot đã tạo trong `InstallationReport.FieldSnapshotJson` và các bản ghi acceptance/snapshot vẫn được đọc theo quyền và lịch sử hiện có; snapshot không được dựng lại từ sensor readings mới. Nếu một acceptance cũ chỉ dựa vào `Purpose=NULL` để dựng `latest`, giá trị đó không còn được suy ra như Operational; bản snapshot kiểm thử (`checkedReadings`) vẫn là bằng chứng cố định.
- Integration fixture xác nhận row NULL còn trong DB và không bị đổi khi Sync xử lý source key trùng; API history/latest operational loại row NULL và row `InstallationTest`. Fixture không thay thế kiểm tra dữ liệu Production và không cung cấp căn cứ backfill.

Không mở toàn bộ dữ liệu NULL cho khách hàng và không thực hiện backfill. Nếu muốn phục hồi hiển thị số đo lịch sử operational, cần một chính sách đã được xác nhận và bằng chứng nguồn/quan hệ đủ tin cậy để phân loại từng lô; quyền xem lịch sử theo chủ sở hữu/thời hạn thuê vẫn thuộc B2.2.4.

### API, thiết bị và phạm vi MF01 đã thống nhất

- Không đổi request/response của `POST /api/device/gateways/{gatewayId}/sync`; không thêm endpoint, field TEST hoặc API giả định. Raspberry Pi/ESP8266 hiện không phải đổi schema payload vì fix này chỉ điều chỉnh thứ tự khóa Backend. Firmware vẫn phải xử lý Accepted/Duplicate/Rejected theo item và giữ retry theo batch contract.
- API acceptance/field-work hiện có và `FieldSnapshotJson` được tái sử dụng. Không sửa Frontend trong lượt này. Frontend chưa được xác minh trên trình duyệt hoặc thiết bị.
- Yêu cầu nghiệp vụ MF01 về báo cáo/hiển thị được bổ sung vào `docs/business/BUSINESS_RULES.md`: Admin view định hướng 4 tab (tiến độ/timestamp, thiết bị & serial/liên kết, kết quả kiểm thử, báo cáo/ảnh/sự cố); sau Admin duyệt, đúng khách hàng chỉ xem kết quả/số đo đã duyệt và quyết định acceptance, không xem thông tin nội bộ. Backend authorization là bắt buộc; không cần chụp màn hình hay tạo báo cáo thủ công thứ hai.
- Đây là yêu cầu mục tiêu, chưa phải giao diện đã triển khai: quyền TEST thực tế theo Job/KTV/serial/setup/Channel thuộc **B3**; tích hợp Frontend thuộc **B7**; audit/hoàn thiện lắp đặt, timestamp, báo cáo và nghiệm thu MF01 thuộc **B9.3**; luồng UAV/firmware tương ứng thuộc **B10**. Offline proof vẫn thuộc **B2.2.3.2**.

### Final verification

- B12 same-decision và conflicting-decision concurrency tests: **10/10 PASS**, gồm 3 lượt cho mỗi biến thể `zeroService` của same-decision race và 2 lượt mỗi biến thể của conflicting race. Mỗi lượt tạo hồ sơ riêng; test còn gửi replay sau thành công và xác nhận Conflict/idempotency, payment/activation không nhân đôi.
- Nhóm Sync + RentalEntitlement targeted: **4/4 PASS** sau khi fixture legacy NULL-purpose kiểm tra cả giá trị/thời điểm gốc. So sánh `timestamptz` cho phép sai số dưới 1 microsecond do PostgreSQL lưu độ chính xác microsecond; không thay đổi dữ liệu ứng dụng.
- Full Unit: **330/330 PASS**.
- Full Integration trên source cuối: **392/392 PASS**, bao gồm B12 lặp, Sync authorization, channel pending/expiry, registration revoke, legacy NULL isolation, activation giữ Purpose và acceptance snapshot.
- Release build: **PASS**, 0 warning, 0 error.
- EF `has-pending-model-changes`: không có thay đổi model kể từ migration cuối. Migration script: **PASS**, không backfill.
- `git diff --check`: **PASS** (có cảnh báo cấu hình line-ending CRLF từ Git, không có whitespace error). Git index SHA-256 trước/sau: `0D2689702959DB0ACE22025EAA01312D7430B64EDA69CC5DD67DBCDEC09D537B`; không stage/commit/push/merge.
- Final Integration PostgreSQL log không ghi deadlock; toàn bộ tests chỉ dùng cluster tạm.

### Trạng thái

**B2.2.3.1: COMPLETE** — phạm vi Backend Operational Sync, phân biệt purpose/snapshot nghiệm thu, sửa deadlock đã xác minh và các kiểm tra nêu trên hoàn tất. Không có migration cần apply trong database ứng dụng. Chưa hoàn tất và không thuộc kết luận này: backfill/khôi phục hiển thị dữ liệu legacy chưa phân loại, quyền TEST B3, offline/delayed Sync B2.2.3.2, Frontend B7/B9.3 và firmware/phần cứng B10.

## 20. B2.2.3.2 — Offline Collection, Time Verification & Power-loss Recovery (03/12/2026)

### Mục tiêu và giới hạn audit

B2.2.3.1 chỉ đánh giá quyền tại thời điểm nhận upload, vì timestamp do thiết bị tự khai chưa đủ căn cứ nhận dữ liệu trễ sau khi hết quyền. B2.2.3.2 bổ sung Backend-issued time anchor, Mission/launch-bound offline grant, per-record elapsed-time proof và kiểm tra quyền tại thời điểm thu thập. Mỗi record giữ riêng `MeasuredAt` (cảm biến đo), `CollectedAt` (Gateway nhận/thu thập) và `ReceivedAt` (Backend nhận). Không dùng giờ cất cánh, giờ đồng bộ Wi-Fi hoặc giờ upload làm thời gian chung cho các cảm biến.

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

Response envelope keeps the current Sync shape: `data:{batchKey,accepted,duplicates,rejected,records:[{index,sourceRecordKey,status,error}],collectionResults,unresolvedRecords}`. `ACCEPTED` confirms persistence; exact retry may return the cached prior status; `DUPLICATE` confirms same accepted source record; `REJECTED` must remain queued/quarantined by device policy until IoT decides retry/diagnostics. No Backend quarantine table or manual approval policy is added here.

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

### Verification và trạng thái

**BACKEND IMPLEMENTED:** signed time anchor/grant, grant scope per channel, historical entitlement/registration checks, proof validation, delayed Sync, idempotency integration và time metadata. **BACKEND VERIFIED:** Unit/Integration/API contract/migration checks listed below. **IOT IMPLEMENTATION REQUIRED:** firmware client, persistent SQLite/outbox, ACK/retry, boot/clock behavior. **HARDWARE VERIFICATION REQUIRED:** drift, replay/tamper, offline collection, restart, sudden power loss, storage durability.

#### Final verification (03/12/2026)

- Full Unit: **330/330 PASS**.
- Targeted Offline Sync + Sync + Mission + Gateway/Farm authorization + Gateway credential + HumanRole regressions: **82/82 PASS** on a temporary PostgreSQL cluster.
- Targeted Service Replacement + OnSite Report authentication regressions: **5/5 PASS** after the fixture fix, across all parameterized cases.
- Full Integration with the verified local ffprobe configured only for the test process: **393/393 PASS** on the final source. This resolves the prior 391/393 run.
- **Root cause of the two prior Full Integration 401s:** `JwtOptions.AccessTokenExpirationMinutes` defaults to 15 minutes (`src/FarmMonitoring.Infrastructure/Options/JwtOptions.cs`); `ApiFactory` does not override it. Both tests acquired tokens at method start and kept them for late requests. The prior failed Full Integration lasted 1.1947 hours; its TRX shows the Service Replacement failure at the service-plan review request (`ServiceReplacementTests.cs:42`) and the OnSite Report failure at `GET /api/consultations/{probeId}/assignment-candidates` (`OnlineConsultationReportTests.cs:822`), both returning the API's `Authentication required` challenge. The tests also passed when isolated. This evidence identifies stale test access tokens during long-running suite execution; it was not a Backend authorization defect.
- **Fix:** test infrastructure now refreshes the same actor's signed-in token immediately before late requests. OnSite Report retains the dynamically assigned engineer identity when refreshing. Application JWT lifetime, signature/lifetime validation, authorization rules and business behavior were not changed.
- `UavServiceTests.Mp4_upload_retry_range_playback_and_membership_revocation_are_enforced`: **1/1 PASS** with the already-present `.local/b1-ffprobe-9.1/ffprobe.exe` (SHA-256 `DF0199F606FAA88E9AD192732A7C3987ACFB647663534C297772E17730611A08`) passed as `UavVideos__FfprobePath` only to the test process. No PATH, Docker, Production or machine install/configuration was changed; video validation stayed enabled.
- Release solution build: **PASS**, 0 warnings, 0 errors (the final Integration script built the current source).
- EF `has-pending-model-changes`: **no model drift**. Incremental SQL review from `20261202225054_B2231SensorReadingPurpose` to `20261203073605_B2232OfflineSyncGrant`: **schema-only**, no UPDATE/DELETE and the only INSERT is EF migration history; no business-data backfill. No migration was applied to an application database.
- `git diff --check` working tree: **PASS** (Git reports configured LF→CRLF normalization warnings). Cached diff check reports one existing staged whitespace issue at `src/FarmMonitoring.Application/Features/Consultations/Contracts/OnlineReportContracts.cs:67` (blank line at EOF), outside B2.2.3.2; it was not changed. `.git/index` SHA-256 before/after remains `0D2689702959DB0ACE22025EAA01312D7430B64EDA69CC5DD67DBCDEC09D537B`; nothing was staged, committed, merged or pushed.
- Hardware: **NOT VERIFIED**. Raspberry Pi/Python and ESP8266/C++ source were not available in this checkout; no device simulation is claimed as hardware validation.

**B2.2.3.2: COMPLETE (Backend scope).** Backend implementation and all required Backend verification now pass; the prior Full Integration failures were stale test access tokens and are fixed in test infrastructure without changing production JWT policy. This status does not claim firmware, SQLite/outbox durability, restart/power-loss recovery, Sensor Gateway ACK, or device clock accuracy are implemented or hardware-verified. Trọng/IoT work remains documented above for B10; B3 temporary InstallationTest entitlement, B2.2.4, Frontend, multi-Zone Mission, and quarantine/lifecycle policy remain outside this scope.

## 21. B2.2.3.3 End-to-End Sync Integration Verification (03/12/2026)

### Phạm vi và kết quả audit

Mục này xác minh liên thông các quyền MF01 với API/logic thu thập MF02 đang có. Không triển khai lại Shared Rental Entitlement, electronic rental, gateway registration, mission authorization hoặc Offline Sync. Không thay đổi production Backend code, API contract hay migration trong lượt này.

| Nhóm nghiệp vụ | Test hiện có được tái sử dụng | Kết quả được xác minh |
| --- | --- | --- |
| A — Thiết bị/hợp đồng pending và activation | `RentalEntitlementTests.Collection_targets_keep_active_zone_b_when_zone_a_expires_and_node_is_offline`; `PaidInstallationWorkflowTests.B11_owner_signs_before_installation_and_activates_after_acceptance`; `PaidInstallationWorkflowTests.B12_Uses_existing_zone_and_publishes_only_after_rent_payment` | Zone/channel hết quyền hoặc pending không được trả trong collection targets và không được ghi Operational; channel hợp lệ vẫn sync. Quy trình MF01 có acceptance, payment, activation; dữ liệu `InstallationTest` giữ Purpose riêng. |
| B — Thuê bổ sung cảm biến/registration | `RentalEntitlementTests` unit cases `Pending_add_on_is_denied_for_its_new_resource` và `Existing_resource_keeps_access_while_another_add_on_is_pending`; `PaidInstallationWorkflowTests.B2_2_2_rental_supplement_reuses_farm_gateway_without_affecting_existing_registration` | Quyền cũ tiếp tục hoạt động khi add-on pending; thiết bị mới chỉ xuất hiện sau activation; registration, gateway Farm-scope và dữ liệu cũ được giữ; Mission được tạo theo Zone hiện có. |
| C — Zone/Farm hết hạn | `RentalEntitlementTests.Collection_targets_keep_active_zone_b_when_zone_a_expires_and_node_is_offline`; `RentalEntitlementTests.Activated_mf01_farm_assets_outlive_zone_terms_but_remain_bounded_by_main_contract`; `PaidInstallationWorkflowTests.B13_uses_active_farm_through_scoped_installation_and_payment`; `MissionTests` expiry cases | Zone hết hạn không dừng Zone còn quyền; UAV/UAV Gateway tiếp tục trong thời hạn hợp đồng Farm; Farm contract hết hạn chặn quyền mới. Mission hiện vẫn có một `ZoneId`; không kiểm thử hoặc triển khai multi-Zone Mission. |
| D — Offline Sync/delayed upload | `OfflineSyncTests.Grant_proves_record_time_and_accepts_a_valid_pre_expiry_upload_after_rental_expiry`; `SyncTests.Sync_retries_partial_results_and_collection_attempts_preserve_data` | Anchor/grant/proof, timestamp thu thập, upload sau khi hết hạn, registration revoke, tamper/wrong boot, retry và duplicate được kiểm tra trên API Backend. Record hợp lệ trước expiry được nhận; record không hợp lệ bị từ chối. |
| E — Sai phạm vi/credential | `DeviceMissionTests`, `MissionTests`, `GatewayCredentialTests`, `OfflineSyncTests`, `SyncTests` | Có kiểm tra gateway/farm/mission/registration, credential sai hoặc bị thu hồi, Channel và proof sai; response theo từng record và quyền Operational được giữ đúng. |
| F — Idempotency/tính nhất quán | `SyncTests.Sync_retries_partial_results_and_collection_attempts_preserve_data`; `OfflineSyncTests.Grant_proves_record_time_and_accepts_a_valid_pre_expiry_upload_after_rental_expiry`; `DeviceMissionTests.Download_start_sync_complete_are_idempotent_and_preserve_actor_and_outcomes` | Cùng batch/source record không nhân đôi, payload khác key cũ không ghi đè, timestamp gốc và outcome đã nhận được giữ nguyên. |

### Bổ sung regression test

Audit phát hiện chưa có assertion trực tiếp rằng grant đã cấp không tự mở rộng khi có thêm Channel sau thời điểm cấp. Bổ sung assertion trong `tests/FarmMonitoring.IntegrationTests/DeviceIntegration/OfflineSyncTests.cs` vào test Offline Sync hiện hữu:

1. Cấp grant với Channel `temperature`.
2. Tạo thêm Channel sau khi grant đã phát hành.
3. Recovery grant cũ vẫn trả đúng một Channel `temperature`; Channel mới không bị thêm vào scope snapshot.
4. Yêu cầu cấp lại grant với cùng Gateway/Mission/BootSession/TimeAnchor nhưng scope đã đổi bị từ chối `409 Conflict`.

Đây là regression cho tính bất biến của grant; không cấp thêm quyền, không sửa validation hoặc bỏ qua activation. Test không giả định thiết bị thật. Các test entitlement/installation còn lại tiếp tục xác minh pending/activated Channel và registration ở các API liên quan.

### API, database và giới hạn

- API contract không thay đổi. Các route đã được xác minh gồm `GET /api/device/gateways/{gatewayId}/collection-targets`, `POST /api/device/gateways/{gatewayId}/sync`, `POST /api/device/gateways/{gatewayId}/time-anchor`, `POST /api/device/gateways/{gatewayId}/offline-grants` và recovery grant theo ID.
- Production Backend không sửa; không thêm migration/schema/data backfill. Test dùng PostgreSQL cluster tạm riêng trong `%TEMP%`; không dùng database ứng dụng.
- Grant lưu scope bất biến theo channel. Channel/Zone/registration mới cần scope/grant mới theo quy trình hiện có; grant đã phát hành không được âm thầm mở rộng.
- API sync vẫn trả kết quả từng record; firmware cần giữ retry/idempotency và không xóa dữ liệu chỉ vì một phần batch bị từ chối.
- Mission model vẫn một Zone. Multi-Zone Mission và tái tối ưu waypoint vẫn là **PENDING IMPLEMENTATION** ở mục 20; không được coi là đã giải quyết trong B2.2.3.3.
- Backend test không thay thế kiểm thử Raspberry Pi, ESP8266, Wi-Fi/offline thực tế, lưu bền qua mất nguồn, đồng hồ thiết bị, firmware provisioning hoặc ACK sensor. Các việc này tiếp tục là **IOT IMPLEMENTATION REQUIRED** / **HARDWARE VERIFICATION REQUIRED**.
- Dữ liệu SensorReading legacy có `Purpose=NULL` không được backfill; chính sách truy cập lịch sử thuộc phạm vi riêng, không được mở rộng ở lượt này.

### Verification cuối cùng

- Targeted MF01/MF02 regression: **152/152 PASS** trên PostgreSQL tạm.
- Assertion scope snapshot mới: `OfflineSyncTests` **1/1 PASS**.
- Full Unit: **330/330 PASS**.
- Full Integration, trên source cuối sau assertion mới: **393/393 PASS**.
- Tổng Full Unit + Integration: **723/723 PASS**.
- Release build: **PASS**, 0 warning, 0 error.
- EF `migrations has-pending-model-changes`: **không có model drift**. Công cụ chỉ dùng connection string dummy ở design-time để dựng model; không kết nối hoặc migrate database.
- `git diff --check` working tree: không có whitespace error (chỉ có cảnh báo chuẩn hóa LF/CRLF). Cached diff tiếp tục báo blank line EOF đã tồn tại tại `src/FarmMonitoring.Application/Features/Consultations/Contracts/OnlineReportContracts.cs:67`; không chỉnh sửa vì ngoài phạm vi.
- Branch vẫn là `backend-merge-test`. Git index SHA-256 trước/sau: `0D2689702959DB0ACE22025EAA01312D7430B64EDA69CC5DD67DBCDEC09D537B`. Không stage, commit, merge hoặc push.

**B2.2.3.3: COMPLETE (Backend verification scope).** Các hợp đồng Backend MF01/MF02 và regression suite mục tiêu/full pass. Trạng thái này không tuyên bố toàn bộ MF02 hoàn thành và không chứng minh firmware hoặc phần cứng đã được kiểm thử.
## 22. B2.2.4 Historical Sensor Data Ownership & Access Control (03/12/2026)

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

### Thành phần Backend đã thay đổi

- Sync online và delayed offline ghi provenance từ entitlement do Backend xác minh; duplicate không thay đổi snapshot. Offline grant giữ snapshot entitlement tách khỏi mutable revocation metadata và ràng buộc snapshot vào scope hash.
- Thêm historical authorization cho sensor reading filters/history/latest/compare, reports, alerts và crop-support reading/alert evidence. Alert sensor được snapshot owner/Farm/Zone; alert legacy fallback quan hệ hiện tại vẫn tuân thủ membership. Unresolved archived payload không cấp cho FarmOwner khi chưa có ownership provenance.
- Integration coverage được bổ sung trong `HistoricalSensorDataTests`; Sync/OfflineSync assertions kiểm tra provenance và upload trễ sau khi node chuyển Farm/revocation. Fixture tests cũ được điều chỉnh để phân biệt record có snapshot với legacy chưa xác định.

### Trạng thái và việc còn lại

- **IMPLEMENTED (Backend source):** ownership/entitlement snapshot, quyền lịch sử theo API hiện có, membership revoke, xử lý expiry/chuyển Farm/offline upload muộn, migration/index và test regression.
- **VERIFIED (Backend):** Release Build 0 warning/0 error; full Unit 330/330 PASS; full Integration 394/394 PASS; Startup scenarios 2/2 PASS (included in Integration); targeted historical/membership/report/alert regression 33/33 PASS; UAV MP4 upload/retry/range/membership test PASS with existing ffprobe passed only to the test process.
- **PENDING IMPLEMENTATION (Frontend):** chưa sửa. Kiểm tra màn hình history/dashboard/report để người dùng còn truy cập được Farm/Zone/Node đã hết hạn khi danh sách thiết bị đang hoạt động không còn hiển thị chúng; hiển thị empty state rõ cho legacy không có provenance. Không dựa UI để phân quyền.
- **PENDING VERIFICATION (hardware):** không thay đổi API/firmware trong B2.2.4. Firmware Pi/ESP tiếp tục thực hiện contract Offline Sync B2.2.3.2 đã bàn giao; chưa xác minh trên phần cứng.
- **Ngoài phạm vi / pending các bước sau:** workflow đầy đủ gia hạn/chấm dứt, thay thế thiết bị, backfill/quarantine hoặc retention policy legacy, frontend, firmware, Mission nhiều Zone, B3. Không migration trên application DB.

### Test cases B2.2.4

- Owner đang thuê/hết hạn; không xem trước entitlement; giữ lịch sử Zone A hết hạn trong khi Zone B còn quyền.
- Chuyển cùng node/channel/serial từ Farm A sang Farm B; Owner A xem chỉ record A; Owner B xem chỉ record B; direct channel/node/history/latest/report/compare/alerts không vượt quyền.
- Thiết bị bị thu hồi/thay thế; record cũ giữ nguyên nguồn gốc; membership bị gỡ thu hồi quyền xem.
- Sensor data history/latest/compare, dashboard/reports/alerts/crop-support; `InstallationTest` và `Purpose=NULL` không lọt vào Operational; legacy không có provenance không lộ cho customer.
- Offline collect trước expiry/revoke rồi upload muộn sau khi node chuyển Farm; xác minh grant/proof, ownership cũ, retry không đổi provenance và không nhân đôi. Thu sau expiry/revoke hoặc không đủ proof bị từ chối.
- Rental Supplement/Zone Expansion không gộp record của thiết bị mới vào lịch sử cũ; kiểm thử entitlement từng khoảng thời gian. Gia hạn qua khoảng trống và full replacement lifecycle cần workflow riêng, không tuyên bố hoàn tất ở đây.

### Final verification (03/12/2026)

- Release solution Build: **PASS**, 0 warning, 0 error. Full Unit: **330/330 PASS**. Full Integration: **394/394 PASS**. Startup: **2/2 PASS** within Integration. Final targeted historical authorization, membership revocation, reports and alerts: **33/33 PASS**.
- Full Integration ran on the disposable PostgreSQL cluster from `scripts/Test-Postgres.ps1`. `UavServiceTests.Mp4_upload_retry_range_playback_and_membership_revocation_are_enforced` passed; verified ffprobe was supplied only through `UavVideos__FfprobePath` in that test process. Video validation stayed enabled. No production/Docker configuration was changed.
- EF `has-pending-model-changes`: **no model drift**. SQL review from `20261203073605_B2232OfflineSyncGrant` to `20261203122022_B224HistoricalSensorOwnershipSnapshots`: only nullable/additive columns, indexes and `entitlement_snapshot_json DEFAULT '[]'`; no data UPDATE/DELETE, DROP or business-data INSERT (apart from EF migration history). Migration was not applied to an application database.
- `git diff --check` working tree: **PASS**. `git diff --cached --check` reports the pre-existing staged whitespace issue at `src/FarmMonitoring.Application/Features/Consultations/Contracts/OnlineReportContracts.cs:67`; it is outside B2.2.4 and was left untouched. `.git/index` SHA-256 remains `0D2689702959DB0ACE22025EAA01312D7430B64EDA69CC5DD67DBCDEC09D537B`; no staging, commit, merge or push was performed.
- Test logs contain expected `42P01 relation "consultations" does not exist` noise when the consultation background worker starts against test cases that intentionally use an older partial migration schema; this did not fail the final full suite. All test databases were disposable; no application database was used.
- No Frontend, firmware or hardware test was performed. Frontend access to expired Farm/Zone history and physical device behavior remain pending; no API contract or firmware change is required by this Backend implementation.

**B2.2.4: COMPLETE (Backend scope).** Historical ownership snapshots, historical-read authorization and the additive migration are implemented and verified by the complete Backend test suite. This does not mark Frontend integration, firmware/hardware validation, legacy backfill, full renewal/termination or replacement workflows as complete. Legacy rows/grants without reliable provenance are preserved without inferred ownership; B3, Mission nhiều Zone and deployment of the migration to any application database remain outside this scope.

## 23. B2.3 Final Integration Conflict Fix & Verification (03/12/2026)

### Mục tiêu và kết luận phạm vi

B2.3 rà soát các điểm giao Backend MF01/MF02 đã có trong source, giữ nguyên các giới hạn đã thống nhất và chạy lại regression. Không phát hiện xung đột logic trực tiếp mới cần sửa production code. Đây là kết luận cho **Backend integration conflict scope**, không phải xác nhận toàn bộ MF01/MF02, Frontend hoặc phần cứng đã hoàn thành.

### Tổng hợp các điểm xung đột đã được xử lý từ B0 đến B2.2.4

| Điểm giao / sai khác ban đầu | Cách thiết kế hiện tại | Bằng chứng source và regression | Trạng thái |
|---|---|---|---|
| Hai nguồn Backend, schema và migration khác nhau sau khi hợp nhất | Dùng chung Backend/API và migration history; các migration tích hợp được giữ trong chuỗi EF hiện tại. B2.3 không tạo migration mới. | `src/FarmMonitoring.Infrastructure/Persistence/Migrations/`; các migration checkpoint/migration tests trong Integration suite. | IMPLEMENTED; VERIFIED bằng full suite và EF model check. |
| MF01 và MF02 có thể quyết định quyền thuê thiết bị khác nhau | `RentalEntitlementService` hợp nhất hai nguồn bằng Farm, owner, tài nguyên, serial, activation và thời gian hiệu lực; khi MF01 đã claim tài nguyên, dữ liệu legacy không được mở rộng Zone/serial/thời hạn của claim đó. | `src/FarmMonitoring.Application/Features/Rentals/Rules/RentalEntitlements.cs`; `tests/FarmMonitoring.UnitTests/Rentals/RentalEntitlementTests.cs`; `tests/FarmMonitoring.IntegrationTests/Rentals/RentalEntitlementTests.cs`. | IMPLEMENTED; VERIFIED bằng entitlement regression. |
| UAV/UAV Gateway và thiết bị Zone bị ràng buộc lẫn nhau | UAV/UAV Gateway được xét ở phạm vi Farm và thời hạn hợp đồng chính; Sensor Gateway/Node/Channel và serial được xét theo Farm, Zone, quyền, trạng thái lắp đặt và channel binding tương ứng. Zone hết hạn không tự thu hồi Zone còn hạn. | `RentalEntitlementService`; `src/FarmMonitoring.Infrastructure/Repositories/Rentals/RentalEntitlementRepository.cs`; `RentalEntitlementTests`. | IMPLEMENTED; VERIFIED bằng expiry/pending/Zone-isolation cases. |
| Gateway registration có thể vượt quyền hoặc làm mất liên kết hiện hữu | Registration được giới hạn bởi installation Farm/Zone và quyền tương ứng; thêm thiết bị/Zone sử dụng lại UAV Gateway hợp lệ ở Farm khi workflow đã cấp quyền. Pending add-on không cấp quyền Operational mới và không làm ngừng quyền cũ. | `src/FarmMonitoring.Application/Features/DeviceIntegration/Services/GatewaySensorRegistrations.cs`; `src/FarmMonitoring.Api/Controllers/DeviceIntegration/GatewaySensorRegistrationsController.cs`; `GatewayCredentialTests`, `PaidInstallationWorkflowTests`, `ZoneExpansionTests`. | IMPLEMENTED; VERIFIED bằng API regression. |
| Mission/collection có nguy cơ dùng thiết bị ngoài quyền | Collection targets và các bước Mission/launch hiện có tái kiểm tra gateway, Farm/Zone, registration và quyền tại thời điểm tương ứng; dữ liệu Sync được xét đến SensorChannel. Thiết bị pending không có Operational entitlement. | `src/FarmMonitoring.Application/Features/Missions/`; `src/FarmMonitoring.Application/Features/DeviceIntegration/`; `DeviceMissionTests`, `MissionTests`, `SyncTests`. | IMPLEMENTED; VERIFIED bằng full suite. Mission vẫn giới hạn một `ZoneId`. |
| Offline upload có thể làm mất thời điểm thu thập, được mở rộng quyền hoặc tạo record trùng | Offline grant giữ scope và entitlement snapshot; proof được đánh giá tại thời điểm thu thập, delayed upload hợp lệ có thể đến sau expiry, retry idempotent và provenance/timestamps được giữ. Quyền/revoke được đánh giá theo dữ liệu đã cấp, không tự suy diễn từ vị trí hiện tại. | `src/FarmMonitoring.Application/Features/DeviceIntegration/Services/OfflineCollectionService.cs`; `OfflineSyncTests`, `SyncTests`. | IMPLEMENTED; VERIFIED trên Backend test, chưa xác minh firmware/hardware. |
| Dữ liệu lịch sử có thể đổi chủ khi chuyển/thu hồi thiết bị hoặc hết hạn | `SensorReading` và alert dùng ownership snapshot do Backend xác minh; quyền đọc lịch sử tách khỏi quyền thu thập mới, membership bị gỡ thu hồi đọc, dữ liệu legacy không rõ provenance không tự gán cho khách hàng. | `src/FarmMonitoring.Application/Features/Farms/Services/FarmAccessService.cs`; `SensorDataService.cs`; `HistoricalSensorDataTests`; migration `20261203122022_B224HistoricalSensorOwnershipSnapshots`. | IMPLEMENTED; VERIFIED bằng historical authorization regression. |
| Dữ liệu nghiệm thu có thể bị trộn thành dữ liệu chính thức hoặc báo cáo cũ bị ghi đè | `SensorReadingPurpose.InstallationTest` được tách khỏi `Operational`; acceptance report có snapshot/revision riêng và activation không chuyển InstallationTest thành Operational. | `src/FarmMonitoring.Domain/Entities/Monitoring/SensorReading.cs`; `src/FarmMonitoring.Infrastructure/Repositories/Installations/InstallationFieldRepository.Acceptance.cs`; `PaidInstallationWorkflowTests`, `HistoricalSensorDataTests`. | IMPLEMENTED một phần theo các luồng hiện có; VERIFIED bằng Backend tests. Quy trình lặp sửa lỗi/đổi thiết bị bên dưới vẫn là PENDING MF01 INSTALLATION. |

### Quy trình kiểm thử lắp đặt MF01 đã thống nhất — chưa triển khai trong B2.3

Khi hoàn thiện luồng lắp đặt MF01, KTV cấu hình thiết bị, cho UAV bay kiểm thử các Zone nằm trong phạm vi công việc, và website phải chỉ rõ cảm biến nào đã nhận dữ liệu, cảm biến nào chưa nhận. Không bắt buộc gộp mọi Zone vào một chuyến bay nếu điều kiện kỹ thuật/an toàn không cho phép. Nếu tất cả thiết bị đạt ngay lần đầu thì không bay lại. Nếu có lỗi, KTV đến vị trí trên bản đồ để sửa; nếu không sửa được thì thay bằng spare cùng SKU đã được cấp phát/phê duyệt trong phạm vi công việc, không cần Admin duyệt lại cho spare đó. KTV bay kiểm thử lại; chỉ hoàn tất/gửi báo cáo khi mọi thiết bị bắt buộc đạt. Nếu không khắc phục được hoặc thiếu spare thì escalates cho Admin. Thiết bị lỗi được mang về kiểm tra, không tự động nhập lại kho thiết bị tốt.

Ghi nhận cho mỗi thiết bị lỗi: chọn từ danh sách thiết bị đã cấp; mô tả bằng chữ là bắt buộc; cách xử lý là sửa chữa hoặc thay thế; replacement serial bắt buộc nếu thay; ảnh không bắt buộc; kết quả kiểm thử sau xử lý phải đạt. Không tạo catalog/API loại lỗi và không bắt KTV gửi Admin báo cáo riêng sau từng lượt bay lỗi. Có thể giữ các lần kiểm thử trước để truy xuất; báo cáo nghiệm thu cuối chỉ cần kết quả đạt cùng thông tin lỗi/cách khắc phục. Nếu Admin trả báo cáo, KTV sửa và tạo kết quả/báo cáo mới; bản cũ không bị ghi đè. Admin duyệt bản cuối rồi chuyển snapshot đã duyệt cho khách hàng. `InstallationTest` không được đổi thành `Operational` sau activation.

Các yêu cầu trên là **PENDING MF01 INSTALLATION**. Quyền test đầy đủ của KTV/B3 cũng còn pending. Backend hiện có tách Purpose và một số luồng field test/acceptance, nhưng chưa được coi là đã triển khai toàn bộ vòng lặp phát hiện–sửa/thay spare–bay lại–báo cáo đạt theo quy trình trên.

### Mission nhiều Zone — giới hạn phải giữ và việc cần tiếp tục

Entity/API Mission hiện có một `ZoneId`; một mission không đại diện chuyến bay qua nhiều Zone. Không thay đổi model/API/database/firmware ở B2.3. Nghiệp vụ KTV cần kiểm thử các Zone thuộc job làm cho phần mở rộng nhiều Zone có thể cần thiết trong bước MF01 tương ứng: phải truy được target về Sensor Gateway, SensorNode và Zone; hiển thị kết quả theo Zone/thiết bị; xác định thiết bị không có dữ liệu; chỉ đưa target còn quyền vào chuyến bay; có thể tách thành nhiều chuyến theo an toàn. Thay đổi tuyến/waypoint sau khi Zone hết hạn hoặc được gia hạn cần giới hạn an toàn đã xác minh. Đây là **PENDING MF01 INSTALLATION / PENDING MF02**, không phải conflict đã giải quyết.

### Phân loại công việc còn lại

- **PENDING MF01:** tìm hiểu và hoàn thiện lại MF01; triển khai vòng lặp kiểm thử lắp đặt/khắc phục/spare/bay lại/báo cáo cuối; quyền kiểm thử KTV đầy đủ; tích hợp các năng lực MF02 cần thiết đúng tại nghiệp vụ lắp đặt; hoàn thiện Backend/Frontend và nghiệm thu theo business flow. Workflow gia hạn, chấm dứt, thay thế và CropFlex vẫn theo phạm vi riêng, không được B2.3 triển khai.
- **PENDING MF02:** Mission nhiều Zone; lập/chỉnh tuyến bay an toàn; lịch bay định kỳ theo quyền; chuyến bay mua thêm và kiểm tra toàn bộ phạm vi trước báo giá/thanh toán/thực thi; các nội dung video/UAV service và các mục khác đã mô tả chi tiết ở các phần Handover trước. Tài liệu provisioning/cấu hình không có nghĩa firmware đã thực hiện.
- **PENDING FRONTEND:** hiển thị trạng thái test theo thiết bị/Zone, xử lý spare và báo cáo/snapshot được duyệt; màn hình lịch sử theo ownership snapshot và dữ liệu legacy không rõ provenance. Authorization vẫn do Backend kiểm tra.
- **PENDING IOT/HARDWARE:** đồng bộ danh sách registration/credential, provisioning ESP, lưu offline bền vững, ACK/outbox và phục hồi sau mất nguồn; xác minh protocol, mạng nội bộ, dữ liệu offline, thời gian thiết bị, đường bay và kiểm thử trên Raspberry Pi/ESP/UAV thật.
- **PENDING DEPLOYMENT/DATA POLICY:** migration B2.2.4 chưa được apply vào application database; không tự backfill/quarantine dữ liệu legacy hoặc đổi retention/membership policy. Migration, backup/rollout/rollback phải được xử lý trong bước triển khai có phê duyệt riêng.

### Verification B2.3

- Targeted MF01/MF02 integration conflict selection: **112/112 PASS** trên PostgreSQL cluster dùng một lần; Release build trong runner: **PASS, 0 warning, 0 error**. Bộ lọc gồm entitlement, gateway credential/registration, mission/device mission, online/offline sync, historical data, paid installation/acceptance, rental supplement và Zone expansion.
- Full Unit: **330/330 PASS**. Full Integration: **394/394 PASS**, bao gồm Startup **2/2 PASS**. Tổng: **724/724 PASS**. UAV ffprobe path được truyền riêng trong process test; không thay cấu hình Docker/Production.
- EF `migrations has-pending-model-changes`: **No changes have been made to the model since the last migration**. Design-time connection string là giá trị local dummy; không mở kết nối và không apply migration.
- B2.3 không tạo migration. Migration B2.2.4 trước đó là additive và chưa áp dụng vào application database; xem phân tích chi tiết ở mục 22.
- `git diff --check` working tree: **PASS** (cảnh báo chuẩn hóa LF/CRLF). Cached diff tiếp tục báo blank line cuối file đã tồn tại tại `src/FarmMonitoring.Application/Features/Consultations/Contracts/OnlineReportContracts.cs:67`; không sửa vì ngoài phạm vi.
- `.git/index` SHA-256 vẫn là `0D2689702959DB0ACE22025EAA01312D7430B64EDA69CC5DD67DBCDEC09D537B`. Không stage, commit, merge hoặc push. Không dùng application database.
- Test logs có các lỗi `42P01 relation "consultations" does not exist` từ Consultation worker khi một số migration tests chủ ý dựng schema cũ/rút gọn. Full/targeted test runs vẫn pass; đây là nhiễu test môi trường đã biết, không được coi là xung đột MF01/MF02 mới.

**B2.3: COMPLETE (Backend integration conflict scope).** Không còn lỗi xung đột logic trực tiếp nào được tái hiện và ngăn cản việc tiếp tục MF01. Bước kế tiếp là tìm hiểu lại source MF01 và hoàn thiện nghiệp vụ MF01 theo từng luồng; triển khai các phần MF02 cần thiết ngay trong luồng MF01 tương ứng, sau đó hoàn tất Backend/Frontend/MF01 verification rồi mới tiếp tục các chức năng MF02 độc lập. Không chờ thành viên MF02 khác để bắt đầu MF01. Kết luận này không xác nhận toàn bộ MF01/MF02, Frontend hoặc phần cứng đã hoàn thành.

## 24. B6.1 — Runtime Environment Integration Fix & Verification

### Kết quả đối chiếu môi trường sau merge

- **Compose được sử dụng:** `compose.yaml` khai báo `api`, `web`, `proxy` (Caddy) và `cloudflared` trên Docker network `app`. PostgreSQL vẫn chạy trên Windows host; API dùng `host.docker.internal:${DB_PORT:-5432}`. `proxy` bind `127.0.0.1:8081` và Caddy chuyển `/api/*` đến `api:8080`, route còn lại đến `web:80` (`Caddyfile`). Frontend dùng API cùng origin (`FE/src/config/api.js`, `API_BASE_URL=''`).
- **Phân chia cấu hình:** `.env` cung cấp DB/JWT và `PUBLIC_BASE_URL` cho Compose. PayOS/SMTP secrets đọc từ Development User Secrets được bind mount vào API; Compose không chuyển bộ biến SMTP trực tiếp. Mặc định gửi email tắt khi `Email:Enabled` không được bật. Không ghi secret vào handover.
- **PayOS local startup:** trước đây `PayOsSettings.IsValid()` yêu cầu ReturnUrl/CancelUrl HTTPS ngay cả khi không có PayOS credentials, khiến Compose local dùng URL HTTP không qua được validation khởi động. Đã đổi để không credentials thì cấu hình hợp lệ nhưng `IsConfigured=false`; nếu khai báo credentials thì phải đủ bộ và callback phải HTTPS (trừ cấu hình credentials không có callback, dùng cho xác minh webhook/reconciliation). Checkout vẫn yêu cầu đủ credentials và hai URL HTTPS. Không nới validation Production.
- **UAV video:** `Dockerfile` cài ffmpeg, cung cấp `ffprobe` trên Linux ở PATH, tạo `/app/App_Data/uav-videos` và cấp quyền cho user `app`. Compose trước đây chưa mount thư mục video bền vững; đã thêm named volume `farm-monitoring-payos-test_uav_videos`. Data Protection tiếp tục dùng volume riêng `farm-monitoring-payos-test_data_protection_keys`. Không xóa dữ liệu video.
- **Migrations/workers:** API không tự chạy migration khi startup (`src/FarmMonitoring.Api/Program.cs`). Nếu worker consultation chạy khi schema chưa có bảng `consultations`, truy vấn lỗi `42P01`; worker bắt lỗi và retry, không làm host ngừng chạy. Log container đang chạy có 102 lần `42P01` trong khoảng 2026-12-02 07:55–13:55 UTC, không có unhandled/startup exception; truy vấn read-only hiện tại xác nhận bảng `consultations` tồn tại. Log lịch sử không đủ để xác định chính xác thay đổi schema nào/giờ nào đã làm lỗi dừng. Integration fixture trên schema rỗng/cũ cũng tái hiện `42P01` có chủ đích. Không đổi logic worker hoặc tự apply migration.

### Migration history và safe upgrade check

Application database PostgreSQL `UAV` đang có **87** dòng `__EFMigrationsHistory`, mới nhất `20261130232155_RentalZoneExpansions`. Repository hiện có 100 migration; còn thiếu 13 migration:

```text
20261119160021_Mf02AssetsAndUavServices
20261128121000_PreserveGatewayHardwareTypes
20261128122510_NormalizeGatewayTypes
20261201004004_CropConversion
20261201005745_CropConversionPlansAndEstimates
20261201020122_CropConversionEstimateResponses
20261201020200_SeparateGatewayHardwareMetadata
20261202141314_FarmScopedElectronicRentalAssets
20261202164520_B2_2_2GatewaySensorRegistrations
20261202164857_B2_2_2GatewaySensorRegistrationIndexes
20261202225054_B2231SensorReadingPurpose
20261203073605_B2232OfflineSyncGrant
20261203122022_B224HistoricalSensorOwnershipSnapshots
```

Migration chain được thử trên PostgreSQL temporary database chỉ chứa schema và `__EFMigrationsHistory` đã dump từ application database; không sao chép business rows. Lần đầu kiểm tra idempotent script phát hiện câu SQL thiếu dấu kết thúc ở `UpdatedOperationalRoles`, `IndependentServiceJobAssignments` và một số `UPDATE`/`INSERT` trong `OperationalWorkflow`; đã sửa terminator trong source migration. Chạy lại idempotent script trên bản sao thành công: history tăng **87 → 100**, latest là `20261203122022_B224HistoricalSensorOwnershipSnapshots`; database clone được xóa sau test.

Phần lớn chuỗi thêm bảng/cột/index, nhưng không coi toàn bộ là additive thuần: các migration `PreserveGatewayHardwareTypes`, `NormalizeGatewayTypes` và `SeparateGatewayHardwareMetadata` có cập nhật giá trị gateway/hardware đang lưu. Trước nâng database thật phải xem lại data transform, backup toàn database, và có xác nhận của chủ database. **B6.1 chưa apply migration vào `UAV`; history vẫn 87.**

### Thay đổi source/tài liệu trong B6.1

- `src/FarmMonitoring.Infrastructure/Integrations/Payments/PayOs/PayOsSdkClient.cs`: chấp nhận Compose HTTP local chỉ khi không có credential; giữ HTTPS bắt buộc cho checkout PayOS có credential.
- `tests/FarmMonitoring.UnitTests/Payments/PayOsServiceTests.cs`: thêm kiểm thử optional config không credential và credential/HTTPS.
- `src/FarmMonitoring.Infrastructure/Persistence/Migrations/20261028065024_UpdatedOperationalRoles.cs`, `20261030071640_IndependentServiceJobAssignments.cs`, `20261103084905_OperationalWorkflow.cs`: thêm dấu kết thúc câu SQL để idempotent PostgreSQL script biên dịch/áp dụng đúng.
- `compose.yaml`: mount named volume lâu bền cho video.
- `README.md`, `docs/development/RUN_BACKEND_LOCAL.md`: hướng dẫn khác biệt config, PayOS HTTPS, Docker Desktop, backup và không tự migrate. Hướng dẫn Compose không dùng `down -v`.
- Không sửa Frontend, firmware, logic nghiệp vụ MF01/MF02, hoặc cấu hình/tunnel đang hoạt động.

### Runtime và regression verification

- Docker Compose validation: **PASS** (`docker compose config --quiet`). Build cả `api` và `web`: **PASS**. API image mới có `/usr/bin/ffmpeg`, `/usr/bin/ffprobe` (ffprobe 6.1.1) và thư mục video writable. Không recreate container đang chạy để tránh đổi cấu hình/tunnel hoặc trỏ API sang database đang thiếu migration.
- Stack hiện hữu: `api`, `web`, `proxy`, `cloudflared` đều đang chạy. `http://localhost:8081/` trả 200; `/api/auth/me` trả 401 khi chưa đăng nhập. Đây là smoke test của container đang chạy (image cũ), không phải deploy image vừa build. Tunnel không bị restart; không kiểm tra/đổi webhook PayOS bên ngoài.
- Image API vừa build được chạy riêng với database clone đã migrate đủ 100 history rows, volume video tạm, PayOS credentials rỗng và Email disabled: log xác nhận `Application started`; `GET /api/auth/me` trả 401 như kỳ vọng. Container, volume và database tạm đã được xóa. Không gửi email hoặc tạo giao dịch.
- Release build sau sửa: **PASS, 0 warning / 0 error**. Unit: **332/332 PASS**. Full Integration lần cuối: **393/394 PASS**; test `PayOsRentalDepositTests.Schema76_upgrade_adds_shared_transaction_type_without_new_payment_store` timeout khi `ApiFactory.DisposeAsync` drop database disposable sau 33 giây. Integration-only retry: **382/394 PASS**, 12 lỗi đều cùng `NpgsqlException: Timeout during reading attempt` tại `ApiFactory.DisposeAsync()` dòng 92 khi chạy `DROP DATABASE ... WITH (FORCE)`; test bodies không báo assertion/migration failure. Chạy riêng lại `Schema76_upgrade_adds_shared_transaction_type_without_new_payment_store` và `FarmMembershipMigrationTests.Upgrade_adds_identity_foreign_keys_unique_indexes_and_no_automatic_assignments`: **1/1 PASS** mỗi test. Không sửa test/cleanup để che timeout. Full Integration chưa có lượt cuối 394/394 sau các migration terminator edits.
- EF `migrations has-pending-model-changes`: **không có model changes**. `git diff --check`: **PASS**; cảnh báo staged whitespace cũ ở `OnlineReportContracts.cs:67` không sửa. `.git/index` giữ đúng SHA-256 `0D2689702959DB0ACE22025EAA01312D7430B64EDA69CC5DD67DBCDEC09D537B`.
- Background worker `42P01` còn thấy trong full test log khi một số test cố ý khởi động host trên schema rỗng/thiếu consultations. Isolated API trên schema clone sau migration không được coi là bằng chứng cho luồng MF01/MF02 đã xác minh nghiệp vụ; chưa đăng nhập/tạo dữ liệu business trên runtime.

### Trạng thái và yêu cầu tiếp theo

- **IMPLEMENTED:** PayOS optional local configuration, persistent video volume, Linux ffmpeg/ffprobe Docker dependency, SQL terminators cho idempotent migration script, hướng dẫn Docker/backup/migration.
- **VERIFIED:** compose config/build; ffmpeg/ffprobe trong image; local website + proxy API route; isolated latest API startup với schema clone đã migrate; 87→100 idempotent migration clone; Release build và Unit 332/332.
- **PENDING:** application database migration (13 migrations); redeploy image API mới sau khi database được backup và chủ database xác nhận nâng cấp; full Integration rerun đạt 394/394; kiểm tra đăng nhập và API nghiệp vụ MF01/MF02 sau migration; xác minh URL public/tunnel, webhook PayOS và gửi email trong kênh test có phê duyệt; test video upload/playback trên Docker volume và phần cứng UAV.

**B6.1: PARTIAL.** Có thể truy cập website local hiện tại và image mới build/runtime smoke đã chạy riêng, nhưng stack đang phục vụ dùng image cũ và application database còn thiếu 13 migration. Chưa được phép cập nhật database thật trong phạm vi này. Chủ database cần review data transforms, tạo backup và xác nhận migration; sau đó deploy image mới và chạy full Integration thêm một lượt trước khi tuyên bố hoàn thành runtime rollout.

## 25. B6.2 — Database Migration Safety & Runtime Preparation (04/12/2026)

### Kết quả review 13 migration còn thiếu

| Migration | Thay đổi chính và ảnh hưởng dữ liệu |
|---|---|
| `20261119160021_Mf02AssetsAndUavServices` | Thêm metadata nullable cho UAV/SensorNode/Gateway (`commissioned_at`, manufacturer, serial, warranty); thêm asset history và các bảng yêu cầu/lịch sử/báo giá/video/thanh toán dịch vụ UAV. Không cập nhật business rows. |
| `20261128121000_PreserveGatewayHardwareTypes` | Thêm `gateways.hardware_type`; UPDATE nhãn phần cứng đã biết (`RASPBERRY_PI`, `ESP32`, `ESP8266`, `MOBILE_COMPUTER`) từ `gateway_type`. Không xóa dữ liệu. |
| `20261128122510_NormalizeGatewayTypes` | UPDATE `gateway_type` dựa trên UAV, mission, flight-test và service evidence; thiết bị phần cứng bay được nhận diện chuyển thành `UAV_GATEWAY`, trường hợp Sensor Gateway xuất hiện trong luồng bay được gắn `REVIEW: SENSOR_GATEWAY`. Thêm index và constraint Sensor Gateway không có `uav_id`. `ESP8266` không nằm trong tập phần cứng bay được tự nhận diện; nhãn cũ vẫn cần giữ/đối chiếu. |
| `20261201004004_CropConversion` | Thêm bảng crop conversion và flex allocation, FK/index/constraint. Không backfill hay đổi business rows. |
| `20261201005745_CropConversionPlansAndEstimates` | Thêm plan/estimate, cancellation metadata và FK nullable từ hold/installation request; thay check constraint nguồn để cho phép loại mới. Không chuyển đổi rows hiện có. |
| `20261201020122_CropConversionEstimateResponses` | Thêm metadata phản hồi/từ chối estimate, FK người thao tác và index. Không backfill. |
| `20261201020200_SeparateGatewayHardwareMetadata` | Thêm `hardware_model`, `legacy_gateway_type`; UPDATE gateway không được nhận dạng sang `UNCLASSIFIED`, lưu nhãn trước đó trong `legacy_gateway_type`. `hardware_model` để nullable, không tự đoán model vật lý. |
| `20261202141314_FarmScopedElectronicRentalAssets` | Thêm bảng liên kết serial tài sản thuê cấp Farm với electronic rental, FK/index/unique. Không backfill các rental cũ; bảng liên kết mới có thể rỗng. |
| `20261202164520_B2_2_2GatewaySensorRegistrations` | Thêm đăng ký UAV Gateway–Sensor Gateway–SensorNode, thời điểm/người đăng ký/thu hồi, FK/check/index và unique cặp active ban đầu. Không backfill thiết bị. |
| `20261202164857_B2_2_2GatewaySensorRegistrationIndexes` | Thay unique index cặp active bằng unique active Sensor Gateway và SensorNode để một thiết bị không được đăng ký đồng thời nhiều nơi. Migration có thể thất bại nếu một môi trường triển khai từng phần đã có active duplicates. |
| `20261202225054_B2231SensorReadingPurpose` | Thêm `installation_job_id` và `purpose` nullable cho sensor reading cùng FK/index/check. Legacy rows giữ null; không backfill. |
| `20261203073605_B2232OfflineSyncGrant` | Thêm offline collection grant và metadata proof/elapsed/grant trên readings; gồm scope, boot/time anchor, expiry, nonce, revocation, FK/check/index. Không backfill. |
| `20261203122022_B224HistoricalSensorOwnershipSnapshots` | Thêm ownership/entitlement snapshot nullable cho readings/alerts và JSON snapshot cho grant với default `[]`. Không backfill lịch sử cũ; grants đã có trước migration sẽ có snapshot rỗng, không thể suy diễn quyền lịch sử. |

Không migration `Up` nào trong 13 migration thực hiện `DELETE`, `DROP TABLE` hoặc `DROP COLUMN`; thay đổi dữ liệu là các UPDATE gateway nêu trên. Một số migration thay check/index/constraint; rollback `Down` sau khi hệ thống đã ghi dữ liệu mới có thể làm mất cấu trúc/dữ liệu mới, nên không dùng rollback như kế hoạch khôi phục.

Ba migration Gateway/hardware là nơi có chuyển đổi nhãn thực. Snapshot application DB hiện tại có **0 Gateway, 0 SensorNode, 0 SensorChannel, 0 SensorReading và 0 Mission**, vì vậy các UPDATE phần cứng không tác động dòng nào trong snapshot này. Nếu trước rollout đã có thiết bị ở môi trường khác, cần đối chiếu serial/model và evidence trước/sau từng UPDATE; không tự gán `hardware_model` hoặc backfill quan hệ thuê/registration.

### Nâng cấp clone có business data

- Tạo temporary `pg_dump -Fc` từ database `UAV`, restore sang PostgreSQL 18 cluster riêng dưới `.local`, xác nhận tên DB đích và migration history ban đầu, rồi chạy `dotnet ef database update` chỉ trên clone. Dump tạm đặt trong thư mục `private-db-backups` đang có với ACL riêng; dump và cluster tạm được dọn sau kiểm tra.
- Clone nâng từ **87 lên 100 migration**, mới nhất `20261203122022_B224HistoricalSensorOwnershipSnapshots`; có 97 bảng cũ trước và 110 bảng sau (13 bảng mới). Không có bảng cũ bị mất.
- Đối chiếu không ghi PII: users 23, roles 5, user_roles 23, farms 1, user_farms 1, zones 1, electronic_rentals 2, electronic_rental_zones 0, rental_deposits 3, stock_movements 80, installation_requests 1, consultations 18, consultation_history 85. Mọi row count/hash của các bảng cũ so sánh được đều khớp; 0 FK chưa validate. Gateway/sensor/mission/offline grant vẫn 0.
- Clone restore rồi nâng migration đã chứng minh backup archive đọc/restore được và data của snapshot hiện tại được bảo toàn. Đây không thay thế backup mới ngay trước ngày rollout.
- Application DB được kiểm tra riêng bằng transaction `READ ONLY` sau mọi lượt test: history vẫn **87**, mới nhất `20261130232155_RentalZoneExpansions`. Không migration nào được apply vào DB thật và không sửa business rows.

### Integration timeout và test environment

- `ApiFactory.DisposeAsync()` trước đây gọi `NpgsqlConnection.ClearAllPools()` toàn tiến trình trước `DROP DATABASE ... WITH (FORCE)`. Vì xUnit chạy test song song, thao tác này có thể làm ảnh hưởng pool của factory khác. Đổi thành clear pool chỉ cho connection string database riêng của factory.
- Full parallel run trên PostgreSQL dùng một lần sau thay đổi: Release build PASS, Unit **332/332 PASS**, Integration **392/394 PASS**. `FarmMembershipMigrationTests.Upgrade_adds_identity_foreign_keys_unique_indexes_and_no_automatic_assignments` chỉ lỗi tại teardown/drop với Npgsql read timeout; chạy riêng PASS. Điều này cho thấy concurrency/resource contention của nhiều database test là nguyên nhân có bằng chứng, nhưng timeout song song chưa được loại bỏ hoàn toàn chỉ bằng per-database pool clear.
- `UavServiceTests.Mp4_upload_retry_range_playback_and_membership_revocation_are_enforced` nhận 422 vì Windows process test không tìm thấy `ffprobe` trên PATH. Chạy riêng với `UavVideos__FfprobePath` trỏ tới executable local có sẵn: **1/1 PASS**; không hardcode đường dẫn vào source. Dockerfile cài ffmpeg/ffprobe trong image Linux và giữ `FfprobePath: ffprobe` dùng PATH trong container.
- Chạy lại toàn bộ suite tuần tự trên PostgreSQL temporary, chỉ cấu hình ffprobe cho process test: Release build **0 warning/0 error**, Unit **332/332 PASS**, Full Integration **394/394 PASS** trong khoảng 21 phút. Test assertions không bị đổi hay bỏ qua. Log `42P01 consultations does not exist` vẫn xuất hiện khi fixture migration cố ý dựng schema cũ/rỗng; suite vẫn pass.
- `scripts/Test-Postgres.ps1` nay chỉ xóa workspace `postgres-<guid>` do lượt hiện tại tạo, sau khi server dừng thành công và sau khi xác thực đường dẫn nằm dưới `.local`. Không xóa các workspace lịch sử.

### Backup, evidence và thư mục tạm (read-only inventory)

- `D:\CN9\capstone project\private-db-backups`: 13 file, khoảng 15.8 MiB, gồm dump/baseline/migration snapshot cũ. ACL thư mục hiện kế thừa quyền rộng cho Authenticated Users/Users; trước khi lưu backup mới phải khóa ACL của file backup cho account vận hành, Administrators và SYSTEM. Không đặt credential trong báo cáo.
- `private-backend-backup-20261201-173034`: 58 thư mục/790 file, khoảng 22.6 MiB, gồm worktree/index/patch/bundle và file secrets; nội dung secrets không được mở. Giữ lại; giới hạn quyền truy cập trước khi chia sẻ hoặc archive.
- `GFA26SE110-separated.local/uav-migration-85`: 9 file, khoảng 2.5 MiB; SQL, before/after evidence và backup migration.
- `GFA26SE110-separated.local/uav-migration-86`: 15 file, khoảng 7.6 MiB; SQL, dumps, manifest và log migration.
- `GFA26SE110-separated.local/uav-migration-87-20261201-064504`: 34 file, khoảng 329.8 MiB; backup trước migration, SQL review, snapshot rootfs service/web và fixture build cache. Giữ để đối chiếu cho đến khi chủ dự án xác nhận retention.
- Các evidence folder hiện có: `CONSULTATION_LOCATION_EVIDENCE`, `CONSULTATION_PROCESS_EVIDENCE`, `CONSULTATION_ZOOM_EVIDENCE`, `ONLINE_CONSULTATION_UI_EVIDENCE`, `ONLINE_CONSULTATION_UI_EVIDENCE_REDESIGN`; không đọc nội dung và đề xuất giữ để owner phân loại.
- Có 376 thư mục `.local/postgres-*` lịch sử (khoảng 23.5 GiB) từ các lượt test cũ; không có cluster mới nào còn sống sau lượt test hiện tại. Giữ nguyên các thư mục này trong B6.2 theo giới hạn không xóa/di chuyển. Các lần chạy mới sẽ tự dọn đúng workspace riêng.
- Các đường dẫn `uav-migration-85`, `uav-migration-86`, `uav-migration-87-20261201-064504` ở root không tồn tại; bản thực tế nằm dưới `GFA26SE110-separated.local`. Không có file handover/evidence folder mới được tạo ngoài mục 25 trong tài liệu hiện có.

### Trạng thái môi trường và quy trình nâng cấp thật

- Compose services `api`, `web`, `proxy`, `cloudflared` đều đang `running`; `api` vẫn dùng image hiện hữu, chưa thay sang image mới. `http://localhost:8081` trả **200**. Không recreate/restart stack trong B6.2, không đổi URL Cloudflare/PayOS. `docker compose exec -T api ffprobe -version` trên API đang chạy báo executable không có trong PATH — xác nhận container hiện tại là image cũ. Dockerfile source cài ffmpeg (bao gồm ffprobe) vào image Linux mới và `FfprobePath: ffprobe` dùng PATH; sau lần triển khai được duyệt phải xác minh lại trong container mới trước upload video.
- Cấu hình Compose hiện dùng PostgreSQL Windows host `127.0.0.1`, port **5432**, database **UAV**, user **postgres**; password lấy từ `.env` và không được ghi ra output. API không tự migrate khi startup. Không gọi `docker compose down -v`.
- Trước rollout: (1) khóa ACL file mới trong `private-db-backups`; (2) tạo fresh `pg_dump -Fc` và xác minh restore đầy đủ trên cluster riêng; (3) lưu manifest row counts/checksums; (4) bảo đảm cửa sổ bảo trì và dừng API để worker/request không ghi trong migration; (5) kiểm tra lại Gateway hardware rows nếu môi trường khác snapshot này.
- Lệnh migration từ thư mục Backend sau khi người có thẩm quyền duyệt, dùng connection string tạo trong memory từ các giá trị `.env` (không echo ra terminal):

```powershell
$cfg = @{}
foreach ($line in Get-Content .env) {
    if ($line -match '^\s*([^#=]+)=(.*)$') { $cfg[$matches[1].Trim()] = $matches[2].Trim().Trim('"') }
}
$old = $env:ConnectionStrings__DefaultConnection
try {
    $env:ConnectionStrings__DefaultConnection = "Host=127.0.0.1;Port=$($cfg.DB_PORT);Database=$($cfg.DB_NAME);Username=$($cfg.DB_USER);Password=$($cfg.DB_PASSWORD)"
    dotnet ef database update --project src/FarmMonitoring.Infrastructure/FarmMonitoring.Infrastructure.csproj --startup-project src/FarmMonitoring.Api/FarmMonitoring.Api.csproj --configuration Release
} finally {
    $env:ConnectionStrings__DefaultConnection = $old
}
```

- Trình tự dịch vụ sau migration: `docker compose up -d --build` (cách khởi động đã thống nhất); website `http://localhost:8081`. Kiểm tra login, `/api/auth/me`, các API MF01/MF02, API readiness, background workers, PayOS config/callback không đổi, tunnel Cloudflare vẫn hoạt động và video volume. Không tạo giao dịch PayOS/email thật trong smoke test.
- Chỉ khi owner xác nhận sau khi xem backup/restore, manifest và kế hoạch rollback mới chạy migration thật hoặc thay image đang phục vụ.

### Kết luận B6.2

- **Migration/data safety trên snapshot đã kiểm tra: PASS** — toàn bộ 13 migration nâng clone có business data từ 87 lên 100, không mất/đổi rows hiện có và không có FK chưa validate. Điều này chỉ chứng minh snapshot hiện tại; Gateway classification trên rows khác 0 chưa được thử.
- **Release/Unit/Integration: PASS trong chế độ test tuần tự**. Chạy mặc định song song vẫn có một timeout teardown tái hiện một lần; per-database pool fix đã loại bỏ global pool interference nhưng không chứng minh hết mọi contention. Ưu tiên dùng runner tuần tự cho full regression tới khi có điều tra riêng về mức parallelism/resource.
- **Database ứng dụng chưa sẵn sàng để tự nâng cấp ngay**: cần fresh backup có ACL phù hợp, restore verification riêng, kiểm tra snapshot hardware của môi trường đích và phê duyệt maintenance window. Application DB vẫn migration 87. B6.2 không triển khai image mới và không thay đổi stack.
- **MF02 handover:** các migration thêm offline grant và historical ownership snapshot là IMPLEMENTED trong source nhưng chưa apply vào DB thật; dữ liệu legacy không được tự backfill. Gateway serial/model classification phải được xác minh theo dữ liệu môi trường trước rollout; clone hiện tại không có Gateway rows. Mọi provisioning/firmware/hardware validation vẫn là PENDING ngoài phạm vi B6.2.

## 26. B6.3 — Application Database Migration & Runtime Deployment (04/12/2026)

### Backup và migration local

- Sau xác nhận trực tiếp của chủ dự án, dừng riêng API và xác nhận không còn client khác kết nối database UAV. PostgreSQL 18 trên Windows tiếp tục chạy tại `127.0.0.1:5432`.
- Tạo một custom dump mới `private-db-backups/UAV-before-100-20261204-030106-155428a4ba.dump` (2.576.032 byte). SHA-256 `44FDC9A633A9772E8C39872C747253A72221A436189073B9F8A47C6F83616486`. File có ACL riêng, tắt kế thừa và chỉ cấp quyền cho tài khoản vận hành, SYSTEM và Administrators. Checksum khớp sau restore và sau triển khai.
- Restore trên PostgreSQL tạm dùng port và data directory riêng. Clone khớp 87 migration, số lượng/hash bản ghi và giá trị sequence. Sau khi clone nâng thành công lên 100 và dữ liệu khớp, chạy EF trên UAV local tới `20261203122022_B224HistoricalSensorOwnershipSnapshots`.
- UAV local hiện có **100/100 migration**. Đối chiếu **931 bản ghi trên 96 bảng nghiệp vụ cũ** bằng số lượng và hash theo các cột gốc, chưa tính bảng `__EFMigrationsHistory`. Schema thêm 13 bảng. Sau nâng, local và clone khớp danh sách migration, cột, dữ liệu và sequence. Có 0 FK/check constraint chưa validate. Gateway, SensorNode, SensorChannel, SensorReading và Mission vẫn rỗng, nên không có dòng phần cứng bị chuyển đổi hay dữ liệu legacy được backfill.
- EF xác nhận model không có thay đổi chờ tạo migration. Bản regression trước triển khai đạt 332/332 Unit và 394/394 Integration tuần tự. Lượt triển khai dùng kết quả đó vì source nghiệp vụ giữ nguyên.
- Đã dọn clone và workspace tạm. Giữ dump mới vì chưa có bản khôi phục khác được xác minh tương đương với snapshot 87 ngay trước lần nâng này. Kế hoạch phục hồi cần được chủ dự án xác nhận trước khi ghi đè database.

### Docker và kiểm tra runtime

- Build API/Web bằng cache rồi cập nhật riêng hai service. API image `2e944fa151ae`, Web image `eb5155946bd9`. Giữ image cũ dưới tag `before-b63-20261204`. Caddy, Cloudflare và hai named volume giữ nguyên.
- Website local `http://localhost:8081`, API public-devices và public-contacts đều trả 200. Login body rỗng trả 400. Các route bảo vệ của Consultation, Farm, Inventory, Electronic Rental, Gateway, Mission và SensorReading trả 401 đúng khi chưa có JWT. Còn cần phiên đăng nhập kiểm thử có quyền phù hợp để xác minh kết quả đọc dữ liệu thật. Log API sau khởi động ghi nhận 0 lỗi schema `42P01`/`42703`.
- FFmpeg và ffprobe 6.1.1 có tại `/usr/bin`. Đã tạo và probe video H.264 qua pipe trong container. Volume `farm-monitoring-payos-test_uav_videos` gắn đọc/ghi tại `/app/App_Data/uav-videos` và API user có quyền đọc/ghi. Volume Data Protection vẫn gắn như trước.

### Cloudflare, PayOS và việc còn lại

- URL Quick Tunnel cũ không phân giải DNS. Container hiện có đã đăng ký URL mới `https://succeed-aerial-reception-lamps.trycloudflare.com`. Giữ container đó và đặt `PUBLIC_BASE_URL` trong `.env` theo URL đang hoạt động. HTTPS public trả 200 cho website và hai route PayOS return/cancel, 401 cho API yêu cầu JWT. GET webhook trả 405 vì endpoint nhận POST.
- Chủ dự án xác nhận đăng nhập trên `http://localhost:8081` thành công và đã lưu thành công webhook `https://succeed-aerial-reception-lamps.trycloudflare.com/api/payments/payos/webhook` trong PayOS. Chưa kiểm thử callback bằng giao dịch thanh toán thật.
- Đối chiếu chỉ đọc với PayOS trước và sau khi chạy worker. Mã đơn, ID link và số tiền khớp. PayOS trả `EXPIRED`, đã nhận 0 đồng. Worker xử lý theo luồng có sẵn. Giao dịch chuyển `PENDING` → `EXPIRED`, phiếu giữ kho `Temporary` → `Released`, phương án `WAITING_DEPOSIT` → `WAITING_CUSTOMER_RESPONSE`. Giữ kho giảm từ 2 xuống 0 thiết bị, hai dòng gốc còn để truy vết.
- Sau chu kỳ kế tiếp, trạng thái và thời điểm xác minh/giải phóng giữ nguyên. Số giao dịch thanh toán vẫn là 4, giao dịch này vẫn có 1 lần thử và hệ thống chỉ tạo 1 thông báo giải phóng kho. Không ghi nhận lỗi worker. Đã bỏ interval tạm và đặt `RENTAL_EXPIRATION_ENABLED=true` trong `.env` local. Worker trở lại chu kỳ mặc định 3.600 giây. Không tạo thanh toán, hoàn tiền hoặc đổi URL tunnel.
- Khi khởi động thông thường dùng `docker compose up -d`. Sau khi sửa source dùng `docker compose up -d --build`. Nếu source có migration mới, chạy backup, restore thử và nâng database trước khi đưa image yêu cầu schema mới lên. Chỉ cập nhật `PUBLIC_BASE_URL` và webhook khi URL Quick Tunnel thực sự đổi. Xem URL bằng `docker compose logs cloudflared`.
- Branch `backend-merge-test` và Git index SHA-256 `0D2689702959DB0ACE22025EAA01312D7430B64EDA69CC5DD67DBCDEC09D537B` khớp trước và sau. **B6.3 hoàn tất trong phạm vi nâng cấp local, xác nhận đăng nhập và lưu webhook, xử lý giao dịch quá hạn và bật lại worker.** Kiểm thử đầy đủ từng luồng MF01/MF02 theo vai trò và thanh toán thật nằm ngoài kết quả này.

## B9.1.3 — Điểm thiết bị dự kiến và bàn giao xác minh

- **IMPLEMENTED** — Danh mục SKU có `deploymentRole`. Các migration bổ sung cột nullable cho loại SKU, GPS gốc, lý do điều chỉnh và khóa điểm đề xuất. Không suy loại của SKU legacy. Điểm AE lưu trong JSON phiên bản báo cáo, gắn SKU/Zone, kiểm số lượng, phạm vi và liên kết cảm biến → điểm Sensor Gateway dự kiến. Dữ liệu này không tạo serial, SensorNode, SensorChannel, Gateway registration hay entitlement.
- **IMPLEMENTED** — API lưu báo cáo nhận `devicePoints`. API KTV `PUT /api/installation-jobs/{jobId}/field-work/devices/{serialId}` có dữ liệu GPS gốc riêng. Vẫn kiểm tọa độ xác nhận bằng hình học thực tế và quyền theo job. Checklist dùng báo cáo nguồn để tạo mục vị trí/kết nối cho KTV, lưu kết quả trong dữ liệu thực tế.
- **PENDING IMPLEMENTATION** — Phương án Farm dùng chung cho UAV/UAV Gateway và tính thời hạn theo Zone dài nhất từ lúc lập báo cáo. Cần nối snapshot, tổng tiền, giữ kho, lắp đặt và hợp đồng theo phạm vi Farm. Không đưa SKU Farm mới đã phân loại vào dòng Zone để thay thế. KTV có thể đối chiếu serial với điểm đề xuất cùng dòng SKU/Zone. Yêu cầu bắt buộc nối toàn bộ liên kết thực tế và UI pin/cặp Gateway trước kiểm thử còn pending.
- **Điểm tích hợp cần xử lý** — Registration hiện giữ một SensorNode cho một Sensor Gateway đang hoạt động. Nhiều cảm biến có thể có các kênh khác nhau, nhưng logic công bố vị trí SensorNode hiện đòi các setup cùng Node có một vị trí. Cần giữ vị trí thiết bị vật lý và vị trí node/gateway riêng trước khi xác nhận chạy nhiều vị trí cảm biến cùng cụm. Không nới lỏng phân quyền Farm/Zone hoặc lấy tọa độ đề xuất để cấp quyền vận hành.
- **PENDING VERIFICATION** — Chưa thử firmware hoặc thiết bị thật. Quy định 48 giờ tính từ duyệt đã được thay thế bằng quy định đặt cọc bên dưới. Không áp dụng migration lên UAV trong lượt triển khai này.
- **VERIFIED trong phạm vi kiểm thử** — Release Backend và production build Frontend. Bốn unit test điểm/checklist và năm integration test trên PostgreSQL tạm, gồm duyệt trước khi AE về và tranh chấp giữ cùng SKU. Hai ca Edge với API giả lập kiểm tra Admin nhiều Zone ở 390 px và 1440 px, giữ lựa chọn Zone và tải nội dung phiên bản cũ theo yêu cầu. Chưa kiểm thử đầu-cuối từ bản đồ AE qua cấu hình KTV đến IoT vận hành.
- **IMPLEMENTED trong lượt tiếp tục** — `field-work` trả `surveyGeometry.proposedDevicePoints` và `devices[].proposedPointKey`. KTV có thể chọn điểm đã duyệt cho đúng dòng phương án/Zone, giữ hoặc sửa vị trí, kèm lý do khi thay đổi. Backend từ chối đối chiếu một điểm với hai serial đang hoạt động trong cùng công việc. Khóa này chỉ phục vụ truy vết, chưa được dùng làm liên kết IoT.
- **VERIFIED sau khi bổ sung đối chiếu** — Build Backend Release và Frontend thành công. Kiểm thử mục tiêu đạt 4/4 unit, 1/1 integration về quyền thao tác hiện trường và 5/5 test Frontend về lắp đặt có phí. Workspace PostgreSQL của lượt này đã được dọn. Cần bổ sung ca tích hợp gửi `proposedPointKey` để xác minh riêng việc từ chối trùng điểm và lưu lý do đổi vị trí.

### Giữ kho và nhắc Admin đặt cọc

- **IMPLEMENTED** — Duyệt báo cáo giữ kho ngay, độc lập với mốc AE về công ty. Admin tạo link qua API đặt cọc hiện có; hạn được đồng bộ sang phiếu giữ kho khi link được xác nhận. Retry và gửi lại link giữ nguyên hạn hiện tại.
- **IMPLEMENTED** — Worker nhắc Admin tạo link sau 12 giờ và nhắc Admin liên hệ khách trước hạn thanh toán 12 giờ, kèm giờ hết hạn tại Việt Nam. Cả hai thông báo mở được hồ sơ liên quan. Chậm tạo link và kết quả đối soát chưa rõ giữ nguyên thiết bị. Link đóng và PayOS xác nhận chưa nhận tiền mới cho phép giải phóng kho.
- **PENDING VERIFICATION** — Chưa kiểm tra PayOS thực tế. SDK gửi hạn tuyệt đối ngay trong yêu cầu tạo link, nên thời gian chờ phản hồi làm giảm khoảng thời gian còn lại khi Admin nhận link. Cần xác nhận thêm khả năng đặt hạn theo thời điểm PayOS ghi nhận thành công nếu yêu cầu đúng đủ 48 giờ đến từng giây.
- **VERIFIED** — Release Backend và build Frontend thành công. Trên PostgreSQL cô lập và PayOS giả lập, 46/49 integration đạt ở lượt rộng; ba ca còn lại đạt khi chạy lại bốn ca điều chỉnh sau khi đồng hồ giả dùng độ chính xác theo giây. 22/22 test Frontend mục tiêu đạt, gồm hai liên kết từ thông báo tới hồ sơ. Workspace PostgreSQL của các lượt chạy đã được dọn. Không cần migration mới cho phần giữ kho và nhắc thanh toán.

### Thiết bị dùng chung cấp Farm

- **VERIFIED trong source hiện tại** — `ElectronicRentalRepository.Activation.cs` đưa serial gắn UAV hoặc UAV Gateway vào `FarmSerials` và lấy ngày hết hạn hợp đồng chính từ `Max(EndsAt)` của các Zone. Bộ `RentalEntitlementTests` xác minh quyền UAV/UAV Gateway theo hợp đồng chính và việc `collection-targets` giữ Zone B khi Zone A hết hạn. Kết quả kiểm thử cô lập đạt 20/20 unit và 3/3 integration.
- **PENDING IMPLEMENTATION** — Đề xuất AE hiện lưu thiết bị dưới `Zones[].DeviceRecommendations`. `MaterializeApprovedRentalAsync` tạo `ProposalLine.SurveyZoneId` bắt buộc và giữ kho từ snapshot các Zone. `InstallationStockRepository` dùng khóa đó để tìm dòng SKU và đối chiếu số lượng. `InstallationDeviceSetup.ZoneId` cũng bắt buộc. Cần biểu diễn phạm vi Farm xuyên suốt các bước này, đồng thời giữ khả năng đọc hồ sơ Zone legacy. Việc gắn thiết bị Farm vào một Zone đại diện sẽ làm sai ý nghĩa của dữ liệu lắp đặt và vị trí.
- **DECIDED** — Chủ dự án xác nhận CropFlex chỉ tính trên thiết bị của từng Zone theo công thức hiện tại. Tiền thuê UAV/UAV Gateway cấp Farm cộng một lần vào tổng tiền thuê để tính cọc và số dư.
- **IMPLEMENTED tại tầng tính toán** — `PriceFarmAssets` chấp nhận SKU có `deploymentRole` là `UAV` hoặc `UAV_GATEWAY`, kiểm tra đơn giá, số lượng và SKU trùng, lấy số tháng lớn nhất của các Zone và tính mỗi dòng một lần. `RentalDepositCalculator.Establish` có thể nhận kết quả Farm để cộng vào tiền thuê, giữ nguyên các khoản CropFlex của Zone. Bộ `RentalDepositTests` đạt 6/6, gồm ca một Zone và nhiều Zone. Chưa nối phép tính vào API duyệt, giữ kho hoặc hợp đồng.
- **VERIFIED quyền lịch sử** — `HistoricalSensorDataTests` đạt 1/1 trên PostgreSQL cô lập. Chủ sở hữu lịch sử hợp lệ vẫn đọc được dữ liệu sau khi Zone hết hạn và khi thiết bị chuyển phạm vi. Các workspace PostgreSQL tạo cho hai lượt kiểm thử quyền đã được dọn.
- **Kết quả điều tra Frontend** — Ba ca cũ tái hiện trong `FE/tests/permissions.test.js`. Danh sách kỳ vọng FarmOwner và Admin thiếu các mục điều hướng hiện có. Ca AE suy quyền route từ mục menu, trong khi route ngữ cảnh `zone-expansions/:id` dùng quyền tư vấn và không có mục menu tương ứng. Chưa thay đổi phân quyền hoặc điều hướng ở phần thiết bị dùng chung.
- **PENDING VERIFICATION** — Sau khi nối snapshot Farm, cần kiểm tra ở luồng thật từ đề xuất đến hợp đồng rằng chi phí, số lượng giữ kho, cấp phát serial và dữ liệu hợp đồng chỉ tính thiết bị Farm một lần theo thời hạn Zone dài nhất. Cần kiểm tra giao diện AE/Admin/KTV nhiều Zone. Firmware, checklist KTV mở rộng và liên kết IoT vật lý trước kiểm thử vẫn chờ các bước riêng.

#### Điểm cất/hạ cánh và liên kết UAV Gateway

- **IMPLEMENTED tại tầng validation** — `ProposedUavLandingPoint` chứa khóa điểm, ID danh mục SKU UAV, vĩ độ và kinh độ. `ProposedUavGatewayMount` chứa ID danh mục SKU UAV Gateway và khóa điểm của UAV mang nó. Backend kiểm tra mã điểm, khoảng tọa độ, số điểm hoặc số liên kết trên từng SKU và việc khóa tham chiếu tồn tại trong cùng đề xuất. Liên kết Gateway dự kiến không chứa tọa độ riêng. Điểm Sensor Gateway/cảm biến tiếp tục dùng quy tắc Zone hiện có.
- **PENDING IMPLEMENTATION** — Các cấu trúc trên chưa có trong request/response API báo cáo. Chưa có snapshot Farm được lưu khi duyệt, dòng cấp phát Farm, cấu hình xác nhận serial UAV ↔ UAV Gateway của KTV hoặc dữ liệu hợp đồng đi qua luồng mới. Hai quan hệ IoT UAV Gateway ↔ Sensor Gateway và Sensor Gateway ↔ cảm biến vẫn dùng các cơ chế hiện có. Chưa sửa firmware.
- **VERIFIED trong phạm vi kiểm thử** — 9/9 unit test vị trí và tiền cọc. `FE/tests/permissions.test.js` đạt 10/10 sau khi cập nhật kỳ vọng menu cũ và liệt kê rõ route theo ngữ cảnh. Không có thay đổi chính sách quyền hoặc menu chạy thật. Chưa chạy integration xuyên suốt hoặc kiểm thử trình duyệt cho tính năng Farm mới.

#### API báo cáo và màn hình đọc phương án Farm

- **IMPLEMENTED** — `PUT /api/consultations/{id}/online-report/draft` nhận `content.farmDevices` với `devices[{publicContentId,quantity}]`, `landingPoints[{key,publicContentId,latitude,longitude}]` và `gatewayMounts[{publicContentId,uavLandingPointKey}]`. Dữ liệu nằm trong JSON của phiên bản báo cáo, tách khỏi `zones`. Backend tra `deploymentRole`, SKU và giá từ danh mục kho; response trả thêm `farmDevices.pricing` khi đã xác định được thời hạn. Giá và loại thiết bị do client truyền không cấp quyền hoặc xác lập giá.
- **IMPLEMENTED** — `POST /api/consultations/{id}/online-report/submit` kiểm tra giá hiện hành, số lượng còn khả dụng trên cả Farm và Zone, số điểm UAV và liên kết Gateway. Khi gửi thành công, snapshot báo cáo lưu thời hạn Farm bằng số tháng lớn nhất của các Zone. Tab Phương án thuê của Admin hiển thị nhóm Farm riêng, bao gồm số lượng, giá và điểm/liên kết dự kiến.
- **PENDING IMPLEMENTATION** — API duyệt trả 409 cho báo cáo có dòng Farm để tránh tạo khoản đặt cọc thiếu tiền hoặc phiếu kho thiếu thiết bị. `ProposalLine.SurveyZoneId`, yêu cầu của `InstallationStockRepository` và `InstallationDeviceSetup.ZoneId` vẫn cần biểu diễn phạm vi Farm. Chưa nối hai lần duyệt cấp phát, xác nhận serial Gateway gắn UAV, dữ liệu hợp đồng và màn hình nhập của AE/KTV. Các worker thanh toán, quyền MF02 và firmware chưa có thay đổi trong lượt này.
- **VERIFIED** — Release Backend và build Frontend đạt. PostgreSQL cô lập đạt 3/3 ca API báo cáo, gồm một Farm có hai Zone thuê ba và sáu tháng, một UAV và một UAV Gateway chung. Snapshot trả 144.000 đồng tiền thuê Farm cho sáu tháng và lưu khóa UAV dự kiến. API duyệt trả 409 và không tạo survey hay phương án thuê khi gặp dòng Farm. Hai ca hồ sơ cũ vẫn qua luồng duyệt. Edge đạt 2/2 với API giả lập tại 390 px và 1.440 px. Workspace PostgreSQL tạm đã được dọn.

#### Migration phạm vi thiết bị và đọc snapshot Farm

- **IMPLEMENTED** — `20261204073244_B913EquipmentScope` bổ sung `equipment_scope` và khóa SurveyZone tùy theo phạm vi trong `proposal_lines`. `installation_device_setups` thêm `EquipmentScope` và FK `FarmId`. Setup Zone giữ FK Zone, setup Farm dùng FK Farm và không được mang SensorNode. Các ràng buộc giữ nguyên quan hệ của dữ liệu cũ với mặc định `ZONE`. Downgrade từ chối nếu có dữ liệu Farm để bảo toàn dữ liệu.
- **IMPLEMENTED trên các đường đọc và đối chiếu** — `approved_rental_farm_json` tách khỏi snapshot Zone. Đường đọc yêu cầu kho và hiện trường xác định SKU Farm từ snapshot riêng. Tạo lại lượt giữ kho có thể cộng lượng Farm từ snapshot. `ElectronicRentalFlow` đối chiếu tiền thuê Farm cộng tiền thuê Zone và giữ phí CropFlex theo Zone. Snapshot và nội dung hợp đồng hỗ trợ nhóm Farm riêng. Kích hoạt vẫn dùng `electronic_rental_farm_serials` hiện có.
- **PENDING IMPLEMENTATION** — Chốt duyệt 409 vẫn còn. Chưa có đường vật chất hóa dòng Farm từ báo cáo được duyệt hoặc ghi nhận serial UAV Gateway gắn UAV theo cùng công việc. `ConfigureAsync` còn chặn dòng Farm, và schema tọa độ setup vẫn yêu cầu vị trí. Hai lượt duyệt xuất kho cho Farm, đăng ký quan hệ serial thực tế, phép đối chiếu Farm của setup với nhiệm vụ và Frontend nhập liệu chưa được kiểm thử hoặc phát hành. Không coi thay đổi này là luồng thu tiền hoặc lắp đặt hoàn chỉnh. Firmware và phần cứng chưa kiểm chứng.
- **VERIFIED** — 4/4 integration chọn lọc trên PostgreSQL tạm. Ca nâng cấp từ `20261204061237_B913InstallationProposalPoint` giữ liên kết proposal/Zone/Node và hai bản ghi Farm serial legacy, đồng thời xác minh hai ràng buộc từ chối kết hợp phạm vi sai. EF không phát hiện thay đổi model còn chờ. Các ca hồi quy xác minh tạo hợp đồng sau cọc, thao tác lắp đặt/cấp phát legacy và collection-targets vẫn phục vụ Zone B khi Zone A hết hạn. Chưa chạy ca Farm xuyên suốt hoặc kiểm thử trình duyệt cho các màn hình còn chờ.

#### Duyệt, đặt cọc và xác nhận hợp đồng trong môi trường kiểm thử

- **IMPLEMENTED trong fixture cô lập** — `MaterializeApprovedRentalAsync` tạo dòng Farm tách khỏi Zone, lưu `approved_rental_farm_json` và cộng thiết bị vào lần giữ kho của phương án. Khóa đề xuất, tồn kho, chính sách cọc và snapshot báo cáo nguồn được dùng lại. Cọc tính trên giá thuê Farm cộng các Zone. CropFlex lấy từ các Zone đăng ký. Không đổi worker, mốc PayOS hay reconciliation.
- **IMPLEMENTED** — Xác minh cọc tạo snapshot hợp đồng chưa kích hoạt. Admin dùng API `confirm-paid` hiện có để chuẩn bị hồ sơ và liên kết FarmOwner, ưu tiên OwnerId đã gắn và dùng email hợp lệ cho khách chưa liên kết. Tài khoản hiện hữu giữ mật khẩu. Tài khoản mới khởi tạo mật khẩu ngẫu nhiên dạng hash và đặt mật khẩu qua luồng khôi phục. Không có tự gửi mật khẩu hoặc ký thay khách hàng.
- **IMPLEMENTED** — API phương án đọc `farmEquipment`, API hợp đồng đọc `snapshot.farmEquipment`. PDF và màn FarmOwner hiển thị nhóm Farm một lần. Sau xác nhận hiển thị chờ phân công hoặc lắp đặt. API kiểm tra phân công vẫn yêu cầu chữ ký hợp lệ cho hợp đồng từ báo cáo.
- **PENDING IMPLEMENTATION** — Ứng dụng thông thường giữ chốt 409 khi duyệt hoặc mở checkout Farm. Chỉ fixture tích hợp đăng ký dịch vụ bật luồng này. Chưa mở xuất kho Farm, liên kết serial thực tế, cấu hình IoT, nghiệm thu, số dư và kích hoạt. SMTP thật và phần cứng chưa kiểm chứng.
- **VERIFIED** — PostgreSQL cô lập đạt 4/4 integration gồm hai ca legacy và hai ca Farm. Farm thuê 144.000 đồng, các Zone thuê 108.000 đồng, cọc 75.600 đồng, CropFlex 3.600 đồng, thanh toán lần đầu 79.200 đồng, tiền thuê còn lại 176.400 đồng. Xác minh hai lần webhook và xác nhận hồ sơ không tạo bản ghi trùng; FarmOwner hiện hữu giữ mật khẩu, tài khoản mới đặt mật khẩu qua hộp thư giả lập và đăng nhập. Hai chủ hợp đồng ký đúng PDF/hash, tài khoản ngoài phạm vi bị từ chối mở tài liệu và ký. Cổng phân công đổi trạng thái sau ký, hợp đồng chưa kích hoạt. Release Backend, build Frontend và 4/4 ca Edge Admin/FarmOwner ở 390/1.440 px đạt. Edge dùng API giả lập, còn kiểm thử tích hợp chạy Backend với PostgreSQL cô lập. Không thử SMTP thật.

#### Phân công và hai lần duyệt kho trong kiểm thử

- **IMPLEMENTED** — Luồng phân công, lập lịch và tiếp nhận hiện có giữ điều kiện hợp đồng đã được FarmOwner ký. Nhiệm vụ trả dòng Farm có `surveyZoneId: null`, và API kho trả `zoneId: null` cho cùng dòng. Dòng Zone tiếp tục chỉ rõ Zone theo phương án. Không nhân UAV/UAV Gateway theo số Zone.
- **IMPLEMENTED trong fixture Farm** — `POST /api/installation-jobs/{jobId}/stock-preparation/quantities` nhận phiên bản nhiệm vụ và danh sách dự phòng theo SKU, mỗi mục có số lượng và lý do. Migration `20261204075554_B913FarmStockQuantityApproval` lưu số lượng dự phòng theo báo cáo và SKU. Duyệt `QuantityPending` biến số lượng dự phòng thành phần giữ bổ sung; lượng chính vẫn dùng phiếu giữ kho hợp đồng. Sau khi đến giờ chuẩn bị và KTV đã về từ chuyến khác, gửi serial thay thế phần giữ bổ sung bằng khóa serial trong cùng transaction. Trả lại báo cáo serial thì trả về giữ số lượng theo phê duyệt đầu.
- **IMPLEMENTED** — Duyệt báo cáo serial `Pending` kiểm tra lại khóa serial, đúng dòng, SKU, trạng thái kho và nhiệm vụ. Sau duyệt mới ghi chuyển động kho và `Issued`; xử lý lặp không ghi thêm. Màn kho Admin tách hai thao tác. KTV thấy nhóm Farm và Zone, số lượng dự phòng duyệt và giờ bắt đầu nhận thiết bị. Phần dự phòng quản lý theo SKU trong cùng nhiệm vụ; serial chính có định danh dòng Farm hoặc Zone cụ thể.
- **GIỚI HẠN** — Chốt Farm ngoài fixture giữ nguyên. Sau xuất kho chỉ chuyển `READY_TO_TRAVEL`, chưa có setup thực tế, liên kết UAV ↔ Gateway, cấu hình IoT, dữ liệu thu thập chính thức, nghiệm thu hoặc kích hoạt. Không sửa firmware.
- **VERIFIED** — Release Backend, build Frontend, EF không có thay đổi model còn chờ. PostgreSQL cô lập và PayOS giả lập đạt 5/5 integration, gồm ca Farm hai Zone 3/6 tháng từ xác nhận hợp đồng đến phân công, duyệt số lượng, nhập serial đúng giờ và duyệt xuất kho. Ca này từ chối serial sai SKU, trùng serial và nhập sớm. Với SKU Farm có hai serial, trước duyệt số lượng có hai vật lý và một khả dụng; sau duyệt một dự phòng còn hai vật lý và không khả dụng; sau xuất cả hai, vật lý và khả dụng đều bằng không. Duyệt lặp không phát sinh chuyển động kho. Ca hồi quy kho legacy đạt. Edge đạt 4/4 với API giả lập ở 390/1.440 px cho KTV gửi số lượng và Admin xem hai bước. Chưa kiểm tra trình duyệt kết nối Backend thật hoặc ca tranh chấp đồng thời hai nhiệm vụ cùng một serial.

#### Xác nhận vị trí hiện trường

- **IMPLEMENTED** — `GET /api/installation-jobs/{jobId}/field-work` trả lớp điểm AE bất biến trong `surveyGeometry.proposedDevicePoints` và dữ liệu lắp đặt theo serial trong `devices`. Mỗi điểm mang `key`, `proposalLineId`, `name`, `sku`, `equipmentScope`, `zoneId` và tọa độ nếu có. `devices` trả `proposedPointKey`, tọa độ thực tế, GPS gốc, lý do, `positionConfirmed`, `confirmedByUserId` và `confirmedAt`. Frontend vẽ ranh giới khảo sát/thực tế và hai lớp điểm, có bộ lọc Toàn Farm/từng Zone.
- **IMPLEMENTED** — `PUT /api/installation-jobs/{jobId}/field-work/devices/{serialId}` xác nhận serial đã xuất theo công việc. Backend đòi khóa điểm đúng dòng SKU và phạm vi khi phương án có điểm. Tọa độ thực tế phải trong ranh giới đã xác nhận. GPS gốc lưu riêng, sai khác với GPS gốc hoặc điểm AE cần lý do. Khi dùng spare đúng SKU, lỗi giữ khóa điểm để chuyển sang serial mới; setup cũ được giữ lịch sử. Hồ sơ legacy chưa có điểm vẫn tiếp tục cấu hình.
- **IMPLEMENTED trong fixture Farm** — UAV cấp Farm xác nhận tọa độ cất/hạ cánh. UAV Gateway xác nhận một lượt gắn đã duyệt qua `proposedPointKey`. Lượt gắn có `uavLandingPointKey` để tìm điểm đề xuất của UAV, tọa độ của gateway để null. `installation_device_setups` dùng `EquipmentScope=FARM`, `FarmId` và `ZoneId=null`. Hai thiết bị dùng chung được hiển thị một lần. Cấu hình này chưa gán `Gateway.UavId`; quyền cấu hình Farm vẫn do fixture cung cấp và guard duyệt, checkout, kho vẫn giữ.
- **PENDING** — Liên kết UAV ↔ UAV Gateway ↔ Sensor Gateway ↔ Sensor Node trên thiết bị thật, quyền ghi `InstallationTest`, kiểm thử UAV, Mission nhiều Zone và kích hoạt hợp đồng Farm. Các serial cảm biến cùng Node giữ vị trí riêng trong hiện trường. Công bố tọa độ Node dùng vị trí Sensor Gateway theo quy tắc dưới đây.
- **VERIFIED** — API được kiểm thử trên PostgreSQL tạm với Farm hai Zone, guard tắt/bật trong fixture, GPS gốc ngoài ranh giới, từ chối sai điểm và chuyển điểm sang spare. Ca nâng cấp từ schema cũ giữ dữ liệu Zone và mô hình EF khớp snapshot. Kiểm thử Edge dùng API giả lập tại 390, 768 và 1.440 px, gồm trường hợp không tải được lớp nền.

#### Kết nối và nhận cấu hình hiện trường MF01

- **KTV** dùng Bearer JWT trên `/api/installation-jobs/{jobId}/field-work/connections`. GET trả thiết bị đã xác nhận, các cấu hình còn hiệu lực và quyền chỉnh sửa. PUT `/assign-uav` nhận `expectedRevision`, `uavSerialId` và `uavGatewaySerialId`. Hai ID là ID dòng serial xuất kho, không phải ID IoT. Backend dùng `Gateways.UavId` và lịch sử tài sản như API quản trị hiện có, nhưng kiểm quyền theo công việc. Thiết bị cấp Farm vẫn chỉ cấu hình trong fixture; xác nhận gắn vật lý không phải bằng chứng kết nối UAV.
- PUT `/sensor-gateways/{serialId}` nhận `expectedRevision`, `uavGatewaySerialId` và `sensors: [{serialId, signalPin?, channels: [{measurementCode, channelCode}]}]`. Một UAV Gateway phục vụ nhiều Sensor Gateway trong Farm. Một Sensor Gateway giữ một Node còn hiệu lực trong `gateway_sensor_registrations`. Mỗi sensor serial có setup vị trí riêng và các binding channel riêng. Với bổ sung hoặc mở rộng Zone, UAV Gateway cũ chỉ được dùng lại khi cùng Farm, có serial lắp đặt hợp lệ và entitlement hiện hành của hợp đồng.
- Lưu vị trí cảm biến qua PUT `/field-work/devices/{serialId}` với `kind: "sensor"`, `hardwareCode: null`, `channels: []` và `functionalCheck: false`, sau đó cấu hình Node, chân và kênh từ màn kết nối. Backend lấy `driverCode` và phép đo từ SKU cảm biến, `sensorBoardCode` từ SKU Sensor Gateway. Mỗi serial có tối đa một `signalPin` cho tất cả kênh. `wiringValidated` cho biết cấu hình đã khớp catalog Backend. SKU legacy chưa có driver giữ phép đo cũ và lưu kênh với `signalPin: null`. Màn KTV chỉ thao tác với serial, chân và mã kênh.
- **Thiết bị** dùng credential hiện có qua header `X-Gateway-Code` và `X-Api-Key`, với GET `/api/device/installation-configurations`. Kết quả gồm `id`, `jobId`, `version`, `hash`, thời điểm lưu và cấu hình gồm Farm/Zone, serial gateway/thiết bị, NodeCode, tọa độ Sensor Gateway, vị trí sensor, chức năng đo và mã kênh. Chỉ hai gateway trong registration đọc được cấu hình còn hiệu lực trong chuyến đang lắp. PUT từ KTV tạo phiên bản mới khi đổi nội dung; phiên bản trước và ACK được giữ lịch sử.
- POST `/api/device/installation-configurations/{id}/acknowledge` nhận `{version, hash}` qua cùng device credential. Backend chỉ ghi thời điểm báo nhận của gateway gọi khi phiên bản còn hiệu lực. Gửi lại cùng phiên bản là idempotent. Phiên bản mới bắt đầu với hai thời điểm ACK null. Bộ ACK này xác nhận **đã nhận phiên bản**, không xác nhận driver, wiring, dữ liệu đọc được hoặc kết nối vật lý. Firmware Raspberry Pi và ESP8266 vẫn cần tích hợp luồng nhận và trả ACK thật. Backend chưa nhận bằng chứng áp dụng driver/chân và không sinh ACK giả.
- **Vị trí và quyền.** Kích hoạt thuê ban đầu và mở rộng Zone công bố tọa độ Node từ setup Sensor Gateway đã nghiệm thu trong cùng Zone, thông qua registration hiện hành. Thiết bị dùng tọa độ riêng theo serial. Legacy chưa có registration giữ cách lấy điểm thống nhất của các setup, hoặc giữ tọa độ Node hiện tại nếu các điểm khác nhau. `collection-targets` chỉ trả Node cho thiết bị đã có quyền Operational. Cổng Farm hiện chỉ bật trong fixture và lưu cấu hình hay ACK đều giữ cổng quyền thu thập hiện có.

#### Catalog driver và chân hiện trường

Màn KTV gửi danh sách `{serialId, signalPin?}` tới PUT `/field-work/connections/sensor-gateways/{serialId}`. Khi bỏ trường `channels`, Backend lấy phép đo từ SKU và driver, dùng lại mã từ binding hiện có hoặc phiên bản cũ của serial trên cùng Sensor Gateway, rồi mới sinh mã mới. Mã mới có dạng `mf01-<id dòng serial xuất kho>-<mã phép đo>`. Phép đo legacy ngoài catalog dùng hậu tố SHA-256 ổn định của mã phép đo đã chuẩn hóa. Client cũ có thể gửi `channels` rõ ràng theo hợp đồng hiện hành. Dữ liệu đọc cấu hình vẫn chứa serial, driver, một chân tín hiệu trên mỗi cảm biến và từng cặp `measurementCode/channelCode`.

Đổi chân hoặc lưu lại cùng cấu hình không đổi mã kênh. Serial xuất kho thay thế nhận định danh mới nếu chưa có binding tương ứng. Các kênh lịch sử vẫn thuộc Node và hồ sơ cũ. DHT11 có hai mã kênh cho hai phép đo cùng một chân. Một đầu dò đất dùng A0 và một mã kênh. Version/hash tiếp tục bao gồm payload đã chuẩn hóa sau khi sinh kênh. ACK và quyền thu thập dùng hành vi hiện hành. Firmware vẫn cần áp dụng ánh xạ này khi xử lý dữ liệu thật.

Đọc catalog qua GET `/api/installations/hardware-catalog`. Backend quản lý driver và profile board theo SKU. Profile `NODEMCU_V2_ESP12E` dựa trên target NodeMCU 1.0 / ESP-12E `nodemcuv2_physical` trong branch `origin/ESP6288`. Mã PCB, revision, sơ đồ chia áp ADC và module cảm biến của thiết bị thực tế cần được xác nhận tại lab.

| Driver | Tín hiệu | Chân dùng trong phương án | Kênh đo |
| --- | --- | --- | --- |
| `DHT11` | Digital | D1/GPIO5, D2/GPIO4, D5/GPIO14, D6/GPIO12, D7/GPIO13 | `air_temperature` và `air_humidity` dùng chung chân của một DHT11 |
| `SOIL_MOISTURE_ANALOG` | Analog AO | A0, một cảm biến trên mỗi ESP8266 | `soil_moisture` |

Danh sách Digital là các chân được chọn cho phương án, loại các chân boot strap, UART, flash và GPIO16. ADC trên chip ESP8266 có dải đầu vào 0–1,0 V. Dải tại đầu A0 của board phụ thuộc mạch chia áp của chính board. Đối chiếu schematic hoặc đo dải AO của module với A0 của board cụ thể trước khi đấu. Đo hai mốc khô và ướt với đất, nguồn và module thực tế. Các giá trị `800/350` trong source là mặc định thử nghiệm. Catalog giữ mã phép đo, chưa có phép chuyển giá trị ADC sang phần trăm đã được xác minh.

**Đối chiếu source chỉ đọc.** ESP8266 tại `19a489e60838bc2f5a999d25c95b4ccf4038b6f4` dùng một đối tượng DHT11 cố định trên D2/GPIO4 và đọc thô `analogRead(A0)`. Tài liệu recovery ghi nhận DHT có số đo trong lượt thử, còn độ ẩm đất chưa cho kết quả hợp lệ. Raspberry Pi tại `755dd16600a4381165b6451f329c2e2f3d117da2` đọc `temperature`, `humidity` và `soilMoisture` ở dạng phẳng, theo danh sách `trusted_nodes`. Chưa có xử lý cấu hình động nhiều DHT11, mã driver theo SKU, phiên bản/hash hoặc xác nhận áp dụng trong hai source đối chiếu.

**Việc cần làm trong firmware MF02.** Raspberry Pi và ESP8266 tích hợp nhận cấu hình qua phạm vi credential/registration đã có, đối chiếu định danh và `version/hash`, lưu và trả ACK nhận theo API. Cần chốt cơ chế phân phối từ UAV Gateway đến Sensor Gateway, lưu bền vững phiên bản đã nhận, kiểm tra board và chân trước khi áp dụng, xử lý phiên bản cũ và lỗi khi thay cấu hình. ESP8266 cần quản lý mỗi DHT11 theo một GPIO với hai giá trị đo, ánh xạ kết quả theo `channelCode`, giữ một A0 và sử dụng dữ liệu hiệu chuẩn thực tế. Raspberry Pi cần giữ nguyên định danh serial/kênh và thời điểm thu trong quá trình chuyển dữ liệu. Tín hiệu xác nhận đã áp dụng và kết quả đọc được cần thiết kế riêng, rồi kiểm tra trên đúng board, ADC/module, Raspberry Pi và UAV trước khi báo thành công. Backend hiện có ACK nhận phiên bản và kiểm tra tương thích theo catalog. Khi Admin đổi profile hoặc driver, phiên bản liên quan mất hiệu lực nhận và KTV phải lưu lại để sinh phiên bản mới.
#### B9.3.1 — Đánh giá dữ liệu theo lần kiểm thử

Slice 2 bổ sung quy tắc lifecycle nội bộ. Chuẩn bị, xác nhận bắt đầu bay và xác nhận kết thúc bay là ba bước riêng. Xác nhận kết thúc mới tạo yêu cầu đồng bộ tự động số 0. Đồng bộ thất bại mới cho phép KTV yêu cầu đồng bộ lại, tối đa ba lần trong cùng lần bay. Mỗi yêu cầu có ID riêng, trạng thái và thời điểm. Gửi lại cùng ID không dùng thêm lượt. Kết quả đã đóng do hết lượt không được mở lại bằng thông báo muộn.

Tích hợp hiện hành được mô tả ở các mục deadline và API bên dưới. KTV chỉ yêu cầu đồng bộ lại sau khi Backend ghi nhận thất bại. Raspberry Pi cần cung cấp định danh mẫu chung cho các phép đo của cùng một DHT11 và giữ dữ liệu chưa được xác nhận trong outbox.

- Hiện trạng tiếp nhận. Sync và offline grant hiện hành dành cho Mission Operational. Schema số đo đã có `purpose` và `installation_job_id`, nhưng chưa có định danh lần thử để phân biệt thử lại trong cùng công việc. Bộ lọc lịch sử Operational giữ nguyên.
- Slice đánh giá nội bộ. `InstallationTestEvaluation` nhận phạm vi lần thử và snapshot các kênh cần kiểm tra theo serial, Zone và Sensor Gateway. Chỉ dùng số đo đúng lần, đúng kênh và trong cửa sổ đo của lần đó. DHT11 phải có đủ phép đo trên cùng một mẫu do tầng tích hợp xác minh. Khi dữ liệu chưa đủ và kết quả chưa đóng, trạng thái vẫn là chờ dữ liệu. Bộ đánh giá giữ giá trị gốc, không quy đổi tín hiệu đất và không suy diễn chất lượng vật lý.
- Phần còn thiếu. Chưa có lifecycle lưu từng lần, định danh mẫu được xác minh qua grant/sync, quyền ghi dữ liệu kiểm thử trước activation, xử lý và báo cáo theo từng lần, hay màn KTV/Admin dành cho kết quả kiểm thử. Chưa có API mới và chưa có thay đổi schema. Dữ liệu của lần cũ cần giữ association với chính lần đó khi đồng bộ muộn. Cần chốt tín hiệu kết thúc đồng bộ và cách đóng lần còn thiếu dữ liệu trước khi gắn bộ đánh giá vào báo cáo hoàn thành.
- Pixhawk, Home Point, waypoint và firmware nằm ở phần tích hợp tiếp theo. Unit test chỉ dùng dữ liệu fixture và không xác nhận kết nối hoặc chuyến bay vật lý.

#### B9.3.1 — Deadline đồng bộ đã xác nhận

- Yêu cầu đang chờ Raspberry Pi bắt đầu chưa có deadline. Có thể hướng dẫn KTV kiểm tra Wi-Fi hoặc hotspot trong trạng thái này. Backend chưa đủ căn cứ kết luận Raspberry Pi mất Internet.
- Khi nhận xác nhận bắt đầu hợp lệ, Backend tính và lưu deadline, mặc định **120 giây**. Thời gian chờ kết nối không tính vào deadline. Xác nhận bắt đầu lặp và dữ liệu từng phần không gia hạn deadline. Hoàn tất tại hoặc sau deadline không thể đổi yêu cầu thành thành công.
- Tầng lưu trữ dùng `installation_test_attempts` với mã thực thi, số thứ tự theo công việc, các mốc bay, snapshot JSON, lịch sử đồng bộ JSON, deadline hiện hành và kết quả. Cập nhật trạng thái dùng khóa dòng PostgreSQL để nhất quán giữa worker hết hạn và cập nhật kết quả. Worker quét deadline mỗi 5 giây.
- Giữ tối đa ba yêu cầu đồng bộ lại do KTV tạo. Lần tự động không dùng lượt. Yêu cầu đang chờ không tự sinh thêm lượt. Raspberry Pi vẫn cần xác thực đúng gateway, định danh lần thử và yêu cầu, gửi biên nhận cùng định danh mẫu, và giữ outbox đến khi được xác nhận. Chưa xác nhận trên thiết bị thật.

#### B9.3.1 — API KTV và Raspberry Pi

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

### B9.3.1 Slice 3 — Sửa chữa, thay serial và kiểm thử lại

- KTV ghi nhận sửa chữa, thay spare hoặc chưa khắc phục theo kết quả đã đồng bộ mới nhất. Nhật ký gắn với attempt và cấu hình gốc. API sự kiện thiết bị giữ nguyên hợp đồng.
- Sửa chữa giữ nguyên serial. Nếu có thay đổi vị trí hoặc đấu nối, KTV xác nhận lại qua MF01. Thay spare giữ lịch sử serial cũ, serial mới và vị trí AE đề xuất. KTV xác nhận lại vị trí và kết nối. Cấu hình mới có version/hash mới và cần ACK từ cả Sensor Gateway và UAV Gateway.
- Lần bay thử mới dùng snapshot toàn Farm mới. Thiết bị gửi version/hash, serial, mã kênh và execution ID tương ứng. Mẫu hay serial cũ không dùng cho lần mới. Dữ liệu kiểm thử giữ riêng với Operational.
- Backend đối chiếu serial đã xử lý với kết quả của lần đồng bộ thành công mới hơn trong Zone tương ứng. Lần đang chuẩn bị, đang bay hoặc đồng bộ thất bại không xác nhận thao tác xử lý. Các trường trạng thái này chỉ phục vụ API dành cho người dùng.
- API cấu hình dành cho KTV trả revision cùng snapshot cấu hình và đánh dấu UAV Gateway có thể chọn. Các trường này không thuộc payload thiết bị. Quy tắc version/hash, ACK và API thiết bị giữ nguyên.
- Deadline, tối đa ba lượt đồng bộ lại và guard Farm giữ nguyên. Kiểm chứng trên thiết bị thật tiếp tục thuộc MF02.

### B9.3.1 Slice 4 — Báo cáo và nghiệm thu

- Báo cáo lắp đặt lưu snapshot kết quả và lịch sử kiểm thử, cấu hình đã ACK và lịch sử xử lý. Backend đối chiếu lần thử mới nhất với cấu hình hiện tại lúc KTV gửi và Admin duyệt. API thiết bị và hợp đồng version/hash, ACK, retry, deadline giữ nguyên.
- Sau duyệt, API nghiệm thu chỉ trả thiết bị bàn giao và số đo đã kiểm thử theo phiên bản báo cáo. Không trả lịch sử nội bộ, cấu hình, biên nhận hoặc thông tin kho. Quyền thu thập Operational vẫn theo luồng thanh toán và kích hoạt hiện có.

### Thông tin UAV do thành viên phụ trách cung cấp

- **Đã thống nhất:** UAV tự lắp sử dụng Flight Controller Pixhawk 6C chạy ArduPilot. Vị trí cất cánh linh hoạt, không yêu cầu Home Point cố định.
- **Chờ kiểm chứng:** Phương thức kết nối Raspberry Pi với Pixhawk, khả năng đọc Home Point từ ArduPilot, và khả năng nhận biết UAV kết thúc chuyến bay và đã hạ cánh để tự bắt đầu đồng bộ. Thành viên phụ trách cho biết có thể thực hiện về lý thuyết, hiện chưa build và thử phần cứng.
- Slice 4 tiếp tục dùng hợp đồng kiểm thử và Raspberry Pi mock hiện có. Giao thức MAVLink, Home Point, telemetry, nhận biết kết thúc chuyến bay và điều khiển chuyến bay chưa được thiết kế trong slice này.

Final Fix: Slice 4 keeps the same device polling, synchronization, acknowledgement and sample-identity contracts. Warehouse reconciliation is performed through the assigned technician’s trip endpoint and does not trigger a device command. Report completion still requires the latest valid full-Farm result on the acknowledged configuration. Historical actions remain auditable separately from current failures.

### B9.4.1 — Audit lưu trữ video và yêu cầu B10

- Source hiện có: `Infrastructure/Integrations/Media/UavVideoStorage.cs` lưu MP4 trên thư mục riêng `App_Data/uav-videos` theo cấu hình, mặc định tối đa 100 MiB mỗi tệp. `UavServiceService.UploadAsync` lưu kích thước và thời hạn mặc định 30 ngày. `UavServicesController.Playback` cấp URL phát 5 phút qua token bảo vệ, endpoint content kiểm tra lại quyền theo dịch vụ và thời hạn, hỗ trợ HTTP Range. Đây là luồng phát nội dung, chưa thấy tuyến tải tệp riêng. Có xóa tệp khi upload thất bại; chưa thấy worker xóa video hết hạn hoặc quota tổng. Không tìm thấy tích hợp Google Drive trong luồng hiện tại.
- Trong suốt thời hạn thuê hợp lệ, Farm có 3 chuyến thu thập dữ liệu cảm biến mỗi ngày lúc 08:00, 12:00 và 16:00 giờ Việt Nam. Chỉ trong 7 ngày liên tiếp đầu tiên kể từ ngày chính thức kích hoạt thuê Farm, các chuyến này kết hợp quay video tổng quan miễn phí, tối đa 21 video. Ví dụ kích hoạt ngày 10/12 thì hết ngày 16/12 là hết ưu đãi; từ ngày 17/12 các chuyến định kỳ chỉ thu dữ liệu cảm biến.
- Áp dụng một lần theo Farm. Không chọn ngày, không cấp lại theo tháng, Zone, thiết bị, chủ Farm, gia hạn, thuê bổ sung thiết bị, bổ sung Zone hoặc chuyển đổi cây trồng.
- Dịch vụ UAV trả phí duy nhất là mua thêm chuyến bay theo yêu cầu. Không bán riêng quyền quay trong chuyến định kỳ, gói video tháng, ngày video miễn phí bổ sung hoặc nâng cấp trả phí chuyến định kỳ.
- MF02/B10 triển khai Google Drive, xem và tải xuống theo quyền Farm, hiển thị thời hạn và xóa tự động tệp hết hạn. Thời hạn tính từ ngày quay: 30 ngày với video miễn phí và 90 ngày với chuyến bay trả phí. Giữ dữ liệu cảm biến, lịch sử chuyến bay, thanh toán và hồ sơ liên quan khi xóa tệp. Xác định dung lượng, quota và phương thức tích hợp Drive khi triển khai.

### B9.4.1 — Thiết kế MF02 cho chuyến bay trả phí theo yêu cầu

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

### B9.4.2 — Quyền thiết bị khi kích hoạt và hủy trước kích hoạt

- Backend kiểm tra cọc, số dư, bản ký, nghiệm thu và báo cáo được duyệt trước khi cấp liên kết thiết bị. Snapshot có thiết bị dùng chung Farm phải có kết quả InstallationTest đồng bộ, đối chiếu riêng SKU/serial UAV, UAV Gateway cấp Farm và thiết bị mỗi Zone. EndAt của Farm lấy mốc Zone xa nhất; quyền thiết bị Zone hết theo kỳ của Zone đó.
- InstallationTest giữ đường dẫn, cấu hình và dữ liệu kiểm thử hiện có. Kích hoạt không chép kết quả InstallationTest vào dữ liệu Operational, không xuất kho lượt hai. Farm rental guard production giữ nguyên.
- API chi tiết hợp đồng bổ sung farmEndsAt, paymentStage, canCancel. Hủy trước kích hoạt sinh CANCELLED_AWAITING_RETRIEVAL, khóa checkout và kích hoạt, giữ danh sách serial ở Farm cho B9.8. Phân công, di chuyển, kiểm kê và hoàn kho tiếp tục ở B9.8.
- Triển khai lịch video, lưu video, Google Drive và chuyến trả phí vẫn thuộc B10/MF02.

### B9.4.2 Fix & Verify — Kiểm chứng quyền sau kích hoạt

- Kiểm thử PostgreSQL cách ly thực hiện InstallationTest qua API thiết bị mô phỏng trên một Farm có UAV, UAV Gateway và ba Zone thuê 3, 6 và 9 tháng. Hai ca đi qua thanh toán số dư và số dư 0. Kiểm tra trước/sau kích hoạt và các mốc hết hạn cho thấy collection targets chỉ mở đúng Zone còn hiệu lực. Ca thiếu setup UAV chặn kích hoạt, giữ kết quả thanh toán và cho phép thử kích hoạt lại sau khi dữ liệu được khôi phục.
- Khi nghiệm thu dùng InstallationTest, Backend kiểm tra lần đồng bộ làm căn cứ, thiết bị đã xác nhận vị trí và khớp snapshot thuê. Trong transaction kích hoạt, Backend công nhận kiểm tra chức năng trên các setup đã xác minh để áp dụng quyền MF02. Dữ liệu đo InstallationTest vẫn giữ mục đích InstallationTest. Backend không dùng dữ liệu này thay cho lần thu thập Operational.
- API collection targets và API đồng bộ InstallationTest giữ nguyên request/response. API thanh toán có thêm trạng thái tạo link chưa thực hiện và lỗi cấu hình lưu trên hồ sơ. PayOS được mô phỏng. Chưa kiểm chứng UAV, Raspberry Pi hoặc cảm biến vật lý. Farm rental guard production, Google Drive, chính sách lưu video và các phụ thuộc B9.8/B10 giữ theo handover hiện có.
