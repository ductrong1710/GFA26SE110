# Cấu hình cảm biến động — Phase 9

Ngày 06/12/2026, mô hình đã được chủ dự án xác nhận: một Sensor Gateway có một SensorNode active, nhiều cảm biến vật lý theo serial kho, mỗi serial có thể có nhiều channels. Tái sử dụng InventoryDevice → InstallationStockSerial → InstallationDeviceSetup; không tạo SensorInstance trùng serial.

## Phạm vi và điều kiện

KTV được phân công cấu hình trong lúc chuyến lắp đặt hiện hành đã bắt đầu và chưa hoàn tất, không có test bay đang chạy. Admin xem lịch sử. FarmOwner, Engineer và KTV khác assignment không truy cập. Dùng JWT/policy hiện có; hai endpoint mới không dùng Gateway API Key.

Serial phải đã xuất theo báo cáo kho được duyệt, có setup đúng job/Farm/Zone và chưa thu hồi. Gateway phải là SENSOR_GATEWAY active, có registration active tới Node active cùng Zone và UAV_GATEWAY active. Nếu identity chưa tồn tại, hoàn tất luồng identity hiện có; không tự đoán Node code từ Gateway code.

SKU cảm biến có FirmwareDriverId published ACTIVE, đúng board/firmware/manifest hash đã báo cáo bởi đúng cặp UAV Gateway/Sensor Gateway. Chỉ ESP8266 ở Phase này. Báo cáo demo, timestamp tương lai hoặc thiếu capability đều chặn lưu. Báo cáo capability là quan sát đã lưu, **không phải kiểm tra thiết bị đang online**; Phase 10 phải kiểm tra lại trước áp dụng. Không tự ánh xạ catalog installation tĩnh sang firmware catalog.

## API

Base: `/api/installation-jobs/{jobId}/field-work/sensor-configurations/{serialId}`.
`serialId` là **InstallationStockSerial.Id của Sensor Gateway**, không phải InventoryDevice.Id hay Gateway.Id.

| Method | Chức năng | Kết quả data |
|---|---|---|
| GET | Lựa chọn cảm biến, quyền sửa, cấu hình đã lưu | DynamicSensorView |
| PUT | Lưu snapshot mới hoặc trả lại retry cùng payload | DynamicSensorRevision |

Giữ envelope `{success,data,message,...}` và mã lỗi chung: 400 sai input/schema, 401 chưa đăng nhập, 403 ngoài assignment/role, 404 serial ngoài job/đã thu hồi khi ghi, 409 stale revision hoặc điều kiện nghiệp vụ không còn hợp lệ.

GET trả `jobRevision`, `canEdit`, `blockedReason`, `sensorNodeId`, `sensorNodeCode`, `boardType`, `firmwareVersion`, `sensors`, `history`. Mỗi option gồm serial/setup ID, serial thực tế, tên SKU, driver ID/code/version, `definition` JSON từ catalog, `available`, `unavailableReason`. History tối đa 50 phiên bản mới nhất, thứ tự giảm dần; toàn bộ phiên bản vẫn lưu DB. Gateway đã thu hồi/thay binding vẫn đọc được history theo quyền job, chỉ xem.

Ví dụ PUT với driver DHT11 của firmware manifest 1.1.0 (các ID/revision chỉ minh họa; lấy từ GET):

```json
{
  "expectedRevision": 8,
  "expectedConfigurationVersion": 0,
  "sensors": [{
    "serialId": 6,
    "pins": {"data": "GPIO4"},
    "channels": {"TEMPERATURE": "temperature", "HUMIDITY": "humidity"},
    "samplingIntervalMs": 60000,
    "configuration": {"pin": 4, "enabled": true}
  }]
}
```

Chỉ gửi các field trên; không nhận driver/board/Farm/Zone/target/hash/actor từ client. Backend suy ra từ hồ sơ. Response data:

```text
id, version, payloadHash (SHA-256 hex lowercase), status="SAVED",
savedByUserId, savedAt (server UTC), configuration:
  schemaVersion=1, farmId, zoneId, sensorGatewayId, sensorGatewayCode,
  sensorNodeId, sensorNodeCode, boardType, firmwareVersion, manifestHash,
  sensors[]: serialId, setupId, serial, driverId, driverCode, driverVersion,
             pins, channels, samplingIntervalMs, configuration
```

Payload hash tính trên UTF-8 JSON đã sắp xếp object keys theo ordinal, serials theo serialId, normalize GPIO về số chuỗi (`GPIO4` → `4`), số decimal về dạng G29. Không đổi thứ tự arrays có ý nghĩa. Hash dùng để nhận diện snapshot, không phải chữ ký cấp quyền.

Transaction dùng khóa catalog → flight reservation → user/job và unique `(job_id,sensor_gateway_setup_id,version)`. Hai PUT cùng snapshot/actor/expected version trả cùng bản ghi; payload khác với version cũ trả 409. Lưu payload không đổi ở version hiện hành cũng trả bản cũ. Khi tạo mới, jobRevision tăng một; FE phải lấy GET mới sau thành công. Sau khi điều kiện/quyền thay đổi, retry có thể bị chặn thay vì nhận bản cũ.

## Validation

- 1–20 serial khác nhau; đúng job/Zone và Node hiện tại, không chiếm serial của cấu hình mới nhất trên Gateway khác trong job.
- Đủ đúng `requiredPins` và measurements được firmware khai báo. Pin đúng allowlist; không dùng nhãn D0/D1/D2 để suy GPIO. Normalize aliases; một chân vật lý chỉ dùng một lần, đặc biệt chỉ một A0.
- Channel `[A-Za-z][A-Za-z0-9_]{0,99}`, duy nhất trong payload Node; không chiếm channel đang bound với setup khác. Không tự đổi chữ hoa/thường hay tên measurement.
- `samplingIntervalMs`: integer 2.000–86.400.000. Đây là chu kỳ mong muốn, firmware hiện tại chưa xác nhận hỗ trợ đổi chu kỳ runtime.
- Configuration theo subset schema published: object/array/string/boolean/integer/number, required, enum, bounds. Chỉ nhận field đã công bố, object tối đa 32 fields, array tối đa 64, string tối đa 1000, nesting tối đa 6. Payload chuẩn hóa tối đa 64 KiB, HTTP request giới hạn 72 KiB.
- SOIL_MOISTURE: dryAdc và wetAdc khác nhau, trong 0–1023 và nằm giữa disconnectedLow/High. `pin` trong configuration phải khớp pin map.
- Không thay active registration, Node, SensorChannel, InstallationChannelBinding, rental, historical readings hoặc legacy configuration/ACK.

## Migration và chạy thử

Migration `20261205235812_DynamicSensorConfiguration` chỉ thêm `sensor_configuration_revisions`, JSONB snapshot, FK Restrict và unique version. Không backfill, không sửa migration cũ. Đã dùng database tạm cho test; chưa migrate DB ứng dụng. Khi triển khai, backup và áp dụng migration qua quy trình deploy hiện có trước khi bật UI mới.

1. Admin dùng quy trình Phase 5–7 để publish manifest đúng board/firmware và gắn FirmwareDriverId vào SKU; Pi báo capability thật theo Phase 6.
2. Phân công/nhận serial/xác nhận vị trí và identity qua luồng lắp đặt hiện có. Không tự tạo registration để demo. Fixture integration có dữ liệu riêng để mô phỏng điều kiện này.
3. KTV mở `/app/installation-jobs/{jobId}?work=devices` → Kết nối thiết bị → Sensor Gateway → **Cấu hình firmware cảm biến**.
4. Chọn serial, GPIO, channels, chu kỳ và calibration theo schema. Lưu, xem version/hash/history. Khi API lỗi, bản nháp còn nguyên; conflict yêu cầu mở lại dữ liệu mới, không tự overwrite.
5. Admin mở cùng hồ sơ để xem; không có quyền PUT. Thử KTV ngoài assignment và FarmOwner sẽ bị server chặn.
6. Kiểm tra dữ liệu vận hành cũ không đổi. Không có push cấu hình, ACK, nút apply hay cấp quyền offline ở Phase 9.

Build/test theo README backend; runner PostgreSQL cần ffprobe trên PATH để chạy test MP4 hiện có. Frontend `npm run lint`, `npm test`, `npm run build`; browser fixture `npx playwright test e2e/dynamic-sensor.spec.js` bằng Edge ở 1440/768/390. Browser fixture không thay thế E2E với API/thiết bị thật.
