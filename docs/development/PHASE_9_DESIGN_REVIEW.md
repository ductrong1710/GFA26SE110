# Phase 9 — Đề xuất mô hình cấu hình cảm biến để xác nhận

Ngày: 06/12/2026 (Asia/Saigon). Trạng thái: **APPROVED — người dùng xác nhận mô hình trong chat ngày 06/12/2026; bắt đầu implementation Phase 9**.

## Vì sao cần quyết định này

Master prompt Phase 9 yêu cầu: “Mô hình này phù hợp phần cứng hiện tại, nhưng phải xác nhận nghiệp vụ trước khi thay đổi quan hệ database.” Audit Phase 0 cũng ghi không migration trước quyết định mô hình SensorInstance. Sau checkpoint, người dùng đã trả lời “xác nhận”; mô hình sáu điểm dưới đây được chấp thuận.

Không cần quyết định lại C4–C5: giữ riêng installation catalog tĩnh và published firmware catalog; tên driver giống nhau không phải phép ánh xạ tự động.

## Phát hiện từ mã hiện hành

| Thành phần | Hiện trạng | Ý nghĩa cho Phase 9 |
|---|---|---|
| `GatewaySensorRegistrationConfiguration` | Active unique index riêng trên SensorGatewayId và SensorNodeId | Đã bảo vệ một Sensor Gateway ↔ một Node trong registration đang hiệu lực |
| `InstallationDeviceSetup` | StockSerialId, SensorNodeId, TripId, Zone/Farm, ReleasedAt, Channels | Đã có nhiều serial vật lý cùng một node và lịch sử binding theo đợt lắp đặt |
| `InstallationChannelBinding` | SetupId, SensorChannelId, ReleasedAt | Có thể giữ ownership/history hiện hành, không tạo node riêng cho từng DHT/soil |
| `InventoryDeviceType` | FirmwareDriverId nullable; DriverCode/SensorBoardCode legacy riêng | Chọn firmware động phải dùng chính xác release được duyệt, không tự đổi legacy binding |
| `InstallationGatewayConfiguration` | Version, immutable PayloadJson/Hash, SavedBy/At, SupersededAt, ACK fields | Tái sử dụng ý tưởng revision/hash, nhưng lưu legacy hiện gắn trực tiếp registration |
| `SaveClusterAsync` | Kiểm tra assignment/job/Zone/serial/pin/channel; tạo/rebind Node, channels và registration vật lý | Legacy registration vẫn bị kiểm tra entitlement, không tự cấp quyền thu. Bản nháp dynamic không nên thay binding đang dùng trước khi được áp dụng |
| Static installation catalog | GPIO/pin và measurement từ danh mục cố định | Chưa kiểm tra cấu hình theo dynamic manifest, interval/calibration và firmware capability |
| Pi Phase 8 | Chỉ collection-targets, không có provisioning client | Lưu web không đồng nghĩa thiết bị nhận/applied cấu hình |

Các đường dẫn nguồn:

- `src/FarmMonitoring.Infrastructure/Repositories/Installations/InstallationFieldRepository.Connections.cs`
- `src/FarmMonitoring.Domain/Entities/Installations/InstallationFieldWork.cs`
- `src/FarmMonitoring.Domain/Entities/Installations/InstallationGatewayConfiguration.cs`
- `src/FarmMonitoring.Infrastructure/Persistence/Configurations/DeviceIntegration/GatewaySensorRegistrationConfiguration.cs`
- `src/FarmMonitoring.Domain/Entities/Equipment/InventoryDevice.cs`
- `src/FarmMonitoring.Application/Features/DeviceIntegration/DriverCatalog/DriverManifestRules.cs`
- Frontend: `D:/Learning/SEP/.iot-audit/checkouts/FrontEnd/src/components/app/InstallationConnections.jsx`.

## Mô hình nghiệp vụ đề nghị xác nhận

1. Mỗi ESP8266 Sensor Gateway chỉ có **một SensorNode đang hiệu lực**. Không mở rộng một gateway thành nhiều node.
2. Node có nhiều **cảm biến vật lý (SensorInstance)**, mỗi cảm biến nhận diện bằng serial kho hiện có. DHT11 một serial tạo hai channel nhiệt độ/độ ẩm; soil analog một serial tạo một channel. Một channel không phải một cảm biến vật lý mới.
3. Serial chỉ có một binding lắp đặt đang hiệu lực; chuyển/thay thế thiết bị tạo lịch sử, không ghi đè ownership hay chuyển readings cũ sang chủ/node mới.
4. Tái sử dụng InventoryDevice/InstallationStockSerial/InstallationDeviceSetup/InstallationChannelBinding để nhận diện serial và lịch sử. Không cần tạo bảng SensorInstance trùng serial chỉ vì tên mô hình đề xuất; chỉ bổ sung cấu hình phiên bản và metadata thật sự thiếu.
5. Cấu hình mới lưu ở trạng thái **SAVED / chưa áp dụng**. Không tạo registration vận hành, không kích hoạt node/channel, không đổi quyền thuê và không báo APPLIED. Existing operational configuration giữ nguyên cho đến quy trình chuyển cấu hình được xác minh ở Phase 10.
6. Giữ dữ liệu và cấu hình legacy nguyên trạng. Không backfill driver/measurement/pin bằng cách đoán từ tên mã. Không ép serial cũ thành model động nếu chưa có binding published firmware rõ ràng.

Đề nghị xác nhận trọn bộ sáu điểm này trước migration/quan hệ lưu cấu hình. Nếu nghiệp vụ cần một gateway nhiều Node hoặc một serial đại diện nhiều thiết bị vật lý độc lập, phải chỉnh thiết kế trước khi coding.

## Thiết kế kỹ thuật dự kiến sau xác nhận

### Lưu trữ

- Thêm aggregate cấu hình phiên bản cho job + SensorGateway setup; tham chiếu job/actor/setup/target identity bằng FK Restrict, không đổi FK hoặc IDs hiện có của SensorNode/SensorChannel/readings.
- Payload snapshot chứa explicit gateway/node identity, farm/zone, serial/setup IDs, firmware release/driver/board, pin map, channel map, sampling interval và calibration; SHA-256 do Backend tính từ serialization xác định, không tin hash từ client.
- Revision tăng trong transaction và dùng cơ chế khóa hiện có; request expectedRevision cũ trả conflict. Retry payload giống nhau trả revision cũ, không nhân bản. Không sửa nội dung revision đã lưu.
- Nếu target node chưa có identity được cấp rõ ràng, không đoán node code từ gateway code; trả trạng thái yêu cầu hoàn thành bước identity. Không sử dụng bảng cấu hình legacy để ngầm tạo registration.
- Không sửa migration cũ, seed hoặc dữ liệu ứng dụng. Migration additive chỉ được tạo sau xác nhận và kiểm thử trên PostgreSQL cô lập; không tự chạy update vào database đang vận hành.

### API/UI dự kiến, chưa phải hợp đồng đã phát hành

- Tái sử dụng ngữ cảnh `installation-jobs/{jobId}/field-work` và màn `InstallationConnections`.
- Nhánh API dynamic riêng cho đọc lựa chọn hợp lệ, xem current/history và lưu phiên bản theo Sensor Gateway serial; giữ nguyên routes/request/response legacy.
- Backend trả serial thuộc job, target identity, published driver binding, manifest constraints và quyền chỉnh sửa. KTV không nhập lại farm/zone/driver ID có thể lấy từ hồ sơ.
- KTV được phân công chỉnh trong bước lắp đặt hợp lệ. Admin xem theo chính sách hiện có; không mở generic farm access cho KTV/Engineer. API tự kiểm tra lại mọi ID từ request.
- UI hiển thị rõ “đã lưu — chưa áp dụng lên thiết bị”; giữ bản nháp khi lỗi, hiển thị conflict/retry/history. Không có nút provisioning hay giả ACK trong Phase 9.

### Validation

Fixture firmware 1.1.0 hiện công bố pin `data` và measurements TEMPERATURE/HUMIDITY cho DHT11; pin `adc=A0`, dryAdc/wetAdc và ngưỡng rail cho SOIL_MOISTURE. Sampling interval chưa là trường trong configurationSchema của manifest. Backend cần quy định/kiểm thử interval dự kiến ở lớp cấu hình và đánh dấu chưa áp dụng; không được tự khẳng định firmware đã hỗ trợ đổi chu kỳ. Cross-field calibration phải đối chiếu C++ thực tế, không thực thi chuỗi description như code. Các thiếu sót này không được che bằng ánh xạ tên từ installation catalog tĩnh.

| Nhóm | Quy tắc dự kiến |
|---|---|
| Phạm vi | Đúng job, technician assignment, serial đã xuất/nhận/chưa thu hồi, Farm/Zone của setup |
| Driver | SKU bound đúng FirmwareDriverId, ACTIVE published release, board/firmware tương thích; report không tự publish |
| Capability | Đối chiếu đúng source Sensor Gateway và firmware manifest đã quan sát; thiếu/không khớp thì không lưu cấu hình có thể triển khai |
| GPIO | Normalize alias về pin vật lý rồi kiểm tra allowed pins và xung đột giữa mọi instance; không suy GPIO từ nhãn D-pin |
| ADC | NodeMCU/ESP8266 hiện tại chỉ một A0; tối đa một analog instance dùng A0 |
| Channel | Đủ measurement của driver, code hợp lệ/duy nhất trong node, không chiếm channel của serial khác; giữ mapping/history đã phát hành |
| Sampling/calibration | Numeric hữu hạn, kiểu/range/required theo manifest; không nhận tùy ý field ngoài schema; xác định đơn vị rõ ràng |
| Revision/hash | Backend canonicalizes và hash; transaction/lock/unique revision; stale write bị conflict |
| Quyền vận hành | Save không sửa active registration, rental entitlement, applied ACK hoặc operational channel mapping |

### Kiểm thử phải hoàn tất sau khi được xác nhận

Backend unit/API/PostgreSQL: một DHT + một soil hợp lệ, pin alias collision, hai analog A0, thiếu/khác capability, driver deprecated, calibration/interval sai, trùng channel, serial khác job/Zone, KTV khác assignment, stale revision và request đồng thời/retry, đọc history, không cấp operational permission từ save, legacy ownership/installation/sync regression. EF không drift ngoài migration mới được dự kiến.

Frontend: chọn đúng cụm/serial, cấu hình pins/channel/interval/calibration, dữ liệu Backend cung cấp sẵn, lỗi API giữ draft, stale conflict/history, permission/loading/empty/error, thao tác Edge 1440/768/390 bằng fixture, ghi rõ chưa live E2E nếu không chạy với Backend thật.

Phase 10 provisioning/ACK, Phase 11 measurement v2 và Phase 12 offline grants chỉ là ranh giới cần giữ; không thực hiện chúng trong Phase 9.
