# MF01 · Phiếu kiểm thử IoT mặt đất trên phần cứng

**UNVERIFIED** cho đến khi KTV và QA chạy trên thiết bị thật và lưu bằng chứng từng dòng. Mỗi lần kiểm thử dùng một bản sao phiếu này. Ghi ngày giờ UTC, người thực hiện, phiên bản Backend, Frontend, Pi, firmware và mã môi trường. Không lưu token, mật khẩu, nội dung bootstrap hoặc dữ liệu khách hàng.

## Chuẩn bị phòng thử

- [ ] Dùng Backend Testing, PostgreSQL 18 riêng có hai migration `InstallationGroundTests` và `ReleaseSealedGroundGateway`, HTTPS được Pi tin cậy và tài khoản KTV thử nghiệm. Giữ nguyên cấu hình production. Kiểm tra trạng thái ban đầu của Farm, quyền vận hành, số bản ghi vận hành và kết quả kiểm thử bay.
- [ ] Ghi job, chuyến đang mở, Farm, Zone, Pi đã xác nhận, serial ESP và serial từng cảm biến. Dùng hồ sơ lắp mới đã duyệt và Farm chờ kích hoạt. Pi chưa ghép UAV, `uav_id` là null. Không kết nối bộ điều khiển bay.
- [ ] Kiểm tra NTP, đường mạng tới Backend và ESP, dung lượng đĩa, quyền thư mục và đúng gateway key. Dùng một tiến trình Pi với dữ liệu riêng, giữ nguyên danh tính và hàng đợi. Xác nhận SQLite đã áp dụng 005 và 006. Sao lưu dữ liệu lab trước khi kiểm tra phục hồi.
- [ ] Dùng `full_online` hoặc `shared_infrastructure`. Bật `INSTALLATION_GROUND_TEST_ENABLED`, `DRIVER_CATALOG_ENABLED`, `PROVISIONING_ENABLED`, `DRY_RUN`, `GROUND_TEST_MODE`. Tắt `GROUND_COLLECTION_ENABLED` và `OFFLINE_COLLECTION_ENABLED`. Dùng đăng ký có quản lý hoặc trusted node đã cấp đúng khóa. Kiểm tra bằng `pi-gateway --config /etc/pi-gateway/gateway.json status`. Dịch vụ chạy bằng `pi-gateway --config /etc/pi-gateway/gateway.json service`.
- [ ] Dùng ESP8266 firmware vật lý, tắt demo. Đối chiếu tem, driver, GPIO và hiệu chuẩn đầu vào analog với cấu hình được duyệt. Kiểm tra đăng ký, heartbeat, manifest, ACK cụm Pi và chữ ký APPLIED từ ESP. Ghi phiên bản và hash cấu hình. Ghi ID các mẫu cũ còn chờ ACK, tuyệt đối không format LittleFS hay đặt lại sequence.

## Thực hiện và lưu bằng chứng

Mỗi tình huống lỗi dùng phiên lab riêng. Đối chiếu [hợp đồng API](../api/API.md#mf01-installation-ground-test), màn hình **Lắp đặt → Kiểm thử → Kiểm thử IoT mặt đất**, và view SQLite `installation_evidence` trên bản sao chỉ đọc theo hướng dẫn trong `docs/api/installation-ground-test.md` của Pi.

| Ca | Thao tác và tiêu chí đối chiếu | Kết quả và chứng cứ |
| --- | --- | --- |
| 01 | Chọn đúng Zone và ESP. Chuẩn bị phiên, xác nhận PREPARED, RUNNING rồi SYNCING. Chỉ Pi đã xác thực được thu khi canCollect còn hiệu lực. | UNVERIFIED |
| 02 | Chờ ít nhất một chu kỳ lấy mẫu mới. So khớp recordId, sequence, measuredAt sau khi bắt đầu, collectedAt, serial và kênh. Hai giá trị DHT11 phải cùng mẫu, kể cả khi có hai DHT11. Đối chiếu cảm biến đất với driver, kênh và hiệu chuẩn thực tế. Không đặt ngưỡng đạt tùy ý. | UNVERIFIED |
| 03 | Đối soát từng receipt với sampleKey, requestId, cấu hình và dữ liệu bền vững của Pi. Kiểm tra VERIFIED chỉ khi Backend chốt đủ, không có kênh lỗi. Đối chiếu kết quả trên điện thoại và máy tính. | UNVERIFIED |
| 04 | Với mẫu cũ và mẫu lỗi, kiểm tra không lấy mẫu trước phiên làm bằng chứng. Thiếu kênh không được tính đạt. Phân biệt worker đang chờ mẫu đủ với SENSOR_ERROR được Backend đánh giá FAILED. Kiểm tra các mẫu tồn đọng khác vẫn còn nguyên. | UNVERIFIED |
| 05 | Với thiết bị lab ngoài phạm vi, sai Zone hoặc Farm, đổi cấu hình hoặc thu hồi đăng ký giữa phiên, kiểm tra dừng thu và không cấp thêm quyền. Xem lại kết quả đã chốt trong lịch sử. | UNVERIFIED |
| 06 | Ngắt WAN trong lab và khởi động lại dịch vụ lần lượt trước ACK ESP, sau ACK và sau khi máy chủ đã nhận lô. Kiểm tra phục hồi cùng payload và khóa, mỗi mẫu chỉ lưu một lần. Kiểm tra mất phản hồi complete không đọc lại cảm biến. | UNVERIFIED |
| 07 | Cho phiên hết hạn khi WAN gián đoạn. Xác nhận giữ dữ liệu chờ đối soát, không chuyển sang phiên mới. Kiểm tra các mục HELD trước khi đổi chế độ. Kiểm tra mất nguồn chỉ trên bộ lab có sao lưu và phương án phục hồi được duyệt. | UNVERIFIED |
| 08 | So với trạng thái ban đầu, không phát sinh dữ liệu vận hành, kích hoạt hợp đồng, nghiệm thu, nhiệm vụ hoặc sự kiện bay. Không gửi lệnh bay để thử. | UNVERIFIED |

Ghi cho mỗi dòng mã phiên và execution, thời điểm, mã lỗi nếu có, đường dẫn bằng chứng đã che dữ liệu nhạy cảm và kết luận của QA. Giữ UNVERIFIED với tình huống chưa quan sát được. Dừng dịch vụ lab sau khi đối soát và bảo toàn outbox chưa xử lý.
