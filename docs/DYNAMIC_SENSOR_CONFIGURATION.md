# Phase 9 — Cấu hình firmware cảm biến

Mở hồ sơ `/app/installation-jobs/{id}?work=devices`, phần **Kết nối thiết bị**, chọn **Cấu hình firmware cảm biến** trên Sensor Gateway của Zone. Giữ riêng nút cấu hình installation catalog cũ; không tự map driver giữa hai catalog.

- Backend cấp danh sách serial đã xuất/nhận thuộc job và Zone, Node, board/firmware, driver/schema và quyền sửa. Không nhập lại Farm/Zone/driver ID.
- KTV được giao chọn serial, GPIO/A0, channels, chu kỳ ms và hiệu chuẩn. Backend kiểm tra lại assignment, identity, capability, driver, xung đột chân/channel và revision trong transaction.
- Với driver một chân có field `configuration.pin`, form lấy field này từ lựa chọn GPIO/A0, không yêu cầu nhập lại hai nơi. Backend vẫn kiểm tra hai giá trị khớp nhau để chặn client giả mạo.
- Admin chỉ xem. `SAVED` nghĩa là lưu snapshot mong muốn; chưa gửi xuống Pi/ESP, chưa áp dụng, không kích hoạt quyền thu hoặc thuê.
- GET/PUT `/api/installation-jobs/{id}/field-work/sensor-configurations/{gatewayStockSerialId}` dùng `api.request`. PUT gửi `expectedRevision`, `expectedConfigurationVersion`, `sensors[]`; mỗi sensor có `serialId,pins,channels,samplingIntervalMs,configuration`. Không gửi hash/driver/board/actor tự khai báo.
- Lỗi tạm giữ nguyên form để thử lại. 409 giữ bản nháp và chặn ghi đè; đóng/mở để tải lại phiên bản mới. Cảnh báo rời hồ sơ dùng `ConsultationDraftGuard` có sẵn. Lịch sử hiển thị version, người/thời điểm lưu, SHA-256, serial/driver/pins/channels/calibration.
- Legacy SKU thiếu FirmwareDriverId và thiết bị thiếu capability/registration không được suy đoán thành cấu hình động. Firmware hiện chưa áp dụng sampling runtime; Phase 10 mới xử lý provisioning/ACK.

Backend contract chuẩn: `docs/devices/DYNAMIC_SENSOR_CONFIGURATION.md` trên checkout BackEnd. Migration chỉ thêm bảng history, không đổi endpoints/contracts legacy.

## Kiểm thử

```text
npm run lint
npm test
npm run build
npx playwright test e2e/dynamic-sensor.spec.js e2e/b913-field-placement.spec.js
```

Test component bao phủ payload/revision chính xác, retry giữ draft, GPIO/channel trùng, role/capability, lỗi tải và conflict. Edge fixture 1440/768/390 bao phủ form/validation/error/retry/history và Admin chỉ đọc; suite legacy kiểm tra luồng vị trí/đấu nối cũ vẫn hoạt động. Đây là API fixture; kiểm thử PostgreSQL backend chạy độc lập, chưa phải end-to-end browser → API thật → thiết bị.

Modern Web Guidance đã áp dụng: `forms` — “use visible labels”, `type="button"` cho nút phụ; `validate-input-after-interaction` — native constraint validation, báo lỗi sau submit, không xóa draft. Dùng lại ManagementDialog và guard của repo, không thêm dependency.

## Lắp mới trước khi ghép UAV

KTV vào **Lắp đặt → Thiết bị → Thiết bị cấp nông trại**, chọn Pi theo serial và SKU đã cấp rồi bấm **Xác nhận Raspberry Pi**. Nếu chưa thấy lựa chọn, kiểm tra xuất kho và serial lỗi. Cấu hình ESP8266 tại đúng Zone, kiểm tra heartbeat, capability và ACK. Chưa hỗ trợ đối soát mẫu đo mặt đất. Sau khi gắn UAV thật, chọn UAV và bấm **Xác nhận liên kết**. Kiểm tra phiên bản mới và ACK trước khi bay. Luồng, ngoại lệ và bằng chứng kiểm thử nằm ở MF01-UC-016 của Backend.
