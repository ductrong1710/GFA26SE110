# Phase 7 — Chọn driver firmware theo SKU

Màn hình: `/app/inventory`, tạo loại thiết bị mới hoặc chỉnh sửa loại cảm biến. Admin chọn **Driver IoT tương thích** từ API `/api/admin/sensor-drivers` (đọc hết các trang). BoardType, FirmwareVersion, DriverVersion được hiển thị để chọn đúng bản đã phát hành; không có danh sách DriverCode hardcode.

## Cách dùng

1. Admin phát hành manifest đã kiểm tra qua API catalog của Phase 5. Report thiết bị gửi về không tự thành catalog công khai.
2. Tạo SKU, chọn driver firmware phù hợp; ảnh, tên và serial đầu tiên theo form kho hiện tại. Có thể để chưa cấu hình khi chưa có driver.
3. Các serial nhập thêm kế thừa binding của SKU. Đổi binding tại **Chỉnh sửa loại thiết bị**, không trong form serial.
4. Driver DEPRECATED vẫn hiện với trạng thái ngừng chọn mới; binding cũ được giữ. API kiểm tra lại khi lưu. Khi lỗi, form giữ nội dung để sửa/thử lại.
5. Mẫu Excel hiện hành có ba sheet `Danh_Muc`, `San_Pham`, `Nhap_Kho`. Cột D của `San_Pham` nhận một ảnh PNG hoặc JPEG đặt trên ô cùng dòng SKU. Để trống nếu chưa có ảnh hoặc muốn giữ ảnh hiện tại. DriverCode ở F, chức năng đo ở G, BoardProfile ở J. `FirmwareDriverId` ở cột K của `San_Pham`, một dòng mỗi SKU. Mở **Tra cứu driver firmware cho Excel**, lấy ID hiện bên dưới lựa chọn rồi tự điền vào workbook; việc chọn chỉ tra cứu và không tự gửi form. SKU có sẵn để trống để kế thừa. Preview tab `San_Pham` hiện binding, các serial kế thừa cùng SKU. Preview/confirm đều do Backend xác thực; confirm có thể từ chối nếu driver vừa bị deprecated. Khi lỗi, giữ file/bản xem trước để sửa hoặc thử lại. Trong `Nhap_Kho`, điền SKU, mã lô, số lượng, đơn giá nhập và ngày nhập. Khi xác nhận, hệ thống tự cấp mã nội bộ theo SKU và lô. Mẫu cũ `Nhap_Kho_Serial` chỉ dùng để xem trước.

## Hợp đồng

- Import entry: `firmwareDriverId?: number | null` (ID dương hoặc không gửi).
- Update SKU: bỏ qua/null giữ nguyên, `0` xóa, ID dương chọn driver mới; SKU phải là SENSOR.
- GET products: `firmwareDriverId`, `firmwareDriver {id, driverCode, driverVersion, boardType, firmwareVersion, displayName, interfaceType, status}`.
- `driverCode`/`sensorBoardCode` hiện hữu tiếp tục phục vụ catalog lắp đặt cũ. Binding firmware không tự chuyển mã, cấu hình GPIO/ChannelCode hay kích hoạt vận hành. Chọn board/firmware chỉ là đối chiếu bản công bố, không thay kiểm thử phần cứng.

## Kiểm thử

`npm test` đã bao gồm `inventory-firmware.test.jsx` và test tồn kho hiện hữu `inventory-holds.test.jsx`. `npx playwright test e2e/inventory-firmware.spec.js` dùng Edge mặc định theo config, API giả lập, ba viewport 1440/768/390. Các ca: catalog lỗi/rỗng/reload/new driver, retry giữ bản nháp, deprecated, vai trò không tương thích, nhập serial không gửi binding và điều hướng trở về kho. Đây không phải E2E mạng tới Backend thật. API Backend được kiểm thử riêng trên PostgreSQL cô lập.

Không cần thay `.env` hoặc thêm secret. Deploy phần Backend/migration additive tương ứng trước khi sử dụng binding mới. Phase 7 chưa triển khai provisioning hay collection-targets.
