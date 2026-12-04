> Historical pre-Phase-1 report. Tello flight/navigation instructions and results below describe retired code, not current capabilities. Use [current README](../../README.md), [deployment](../deployment/deployment.md) and [safety](../hardware/flight-safety.md). Preserved for traceability.

# Bàn giao GPS và tiếp cận Gateway Sensor — 2026-11-30

Triển khai tại gốc repo trên nhánh local `pi`, dựa trên `RaspberryPi` commit `755dd16`. Không chuyển code vào thư mục con. Backend đối chiếu: `7774fd8`; FrontEnd: `687d5ab`. Kiểm tra thêm firmware `origin/ESP6288` và `origin/ESP32`. Bản thay đổi này không sửa API Backend, FrontEnd hoặc firmware, không thêm dependency runtime và không cần migration SQLite.

## Vấn đề trước khi sửa

- GPS chỉ phân tích GGA/RMC, chưa có xác nhận GSA 3D, chẩn đoán GSV, thời gian ổn định 10 giây hoặc bộ lọc vị trí. HDOP mặc định 2.5 và trần cấu hình 3 không đáp ứng trường hợp 4 vệ tinh/HDOP 3.5.
- Tiếp cận waypoint theo sai số hiệu chuẩn, chưa dừng sớm theo liên lạc sensor đã xác thực, chưa tách bán kính thu dữ liệu khỏi độ chính xác quay về.
- Collector dừng sau tối đa ba batch dù sensor còn dữ liệu; đường mission có thể báo thành công cho một phần cohort.
- Chưa có phép thử chất lượng liên lạc qua nhiều request, RSSI tham khảo hoặc chế độ dry-run cho toàn bộ nhánh GPS/thu thập.
- Kiểm tra cấu hình mạng đòi ba interface riêng, không phù hợp cấu hình hai radio nếu mạng thực tế có đường WAN dùng chung interface sensor.
- Kiểm tra thời hạn trong vòng điều khiển chưa chặn trường hợp lịch hết hạn ngay sau preflight và trước takeoff. Đã thêm test tái hiện và sửa.

## Logic mới

NMEA kiểm tra checksum, tọa độ, UTC và tuổi nhận, GGA quality/satellites/HDOP, RMC A và GSA 3D. Mẫu trùng hoặc lùi thời gian không gia hạn freshness; mất chất lượng làm mất thời gian ổn định. GSV phân biệt vệ tinh nhìn thấy/có tín hiệu với số thực sự sử dụng trong GGA. Kiểm tra tọa độ nhảy trên vị trí thô trước median; khi có vận tốc thực, không giữ lại tọa độ hover cũ. HDOP không được chuyển thành mét, VDOP không điều khiển cao độ và COG không thay cho hướng mũi.

Sau launch/consume hiện hữu, MissionEngine điều phối, SafetyController là nơi duy nhất phát lệnh bay. GPS chỉ bật theo mission qua `--gps`, cần vị trí gốc, phương vị Bắc thật và dấu yaw đã kiểm chứng. GPS_SOURCE=GATEWAY không được dùng điều hướng Tello.

Haversine đo khoảng cách tới vùng thu thập. Backend hiện cung cấp deviceCode/waypointId và localX/localY đã duyệt, chưa có GPS riêng của sensor trong target: vị trí đích được suy ra từ waypoint, mốc xuất phát và hướng hiệu chuẩn. Operator phải xác minh waypoint đại diện đúng vùng sensor.

Mỗi lần tiếp cận kiểm tra chất lượng GPS và liên lạc node đã đăng ký. Đủ 10 trao đổi xác thực trong 5 giây với tỷ lệ >=90% thì dừng tiếp cận sớm, kể cả ngoài bán kính. Trong bán kính nhưng chưa có liên lạc thì thử có thời hạn; không bay tìm kiếm thêm. Xác thực deviceCode/token và farm/zone, không lấy SSID làm danh tính. RSSI thấp không bác bỏ liên lạc đang hoạt động.

Collection chỉ thành công sau khi xử lý đủ cohort pending ban đầu qua giao thức hiện hữu: lưu SQLite trước ACK. pendingRecords=0 đã được xác thực là cohort rỗng hợp lệ; không tạo mẫu giả. Batch rỗng bất thường, lặp hoặc timeout đều thất bại. Record đã lưu vẫn được giữ để đồng bộ/retry với batchKey/payload cũ.

GPS return tính lại từ vị trí/yaw hiện tại về mốc gốc trong dung sai đã đo. Không đảo ngược đường kế hoạch sau khi đã hiệu chỉnh. GPS/telemetry cũ, mất fix, nhảy tọa độ, hết lịch, quá phạm vi, pin yếu hoặc lệnh không rõ kết quả đi vào landing/recovery hiện hữu. Đến vùng, liên lạc đúng node, thu đủ và báo Backend là các bước riêng; xem bảng ánh xạ trong flight-safety.md.

## Cấu hình

Mẫu đầy đủ: `.env.example` và `config/gateway.example.json`. `.env` được ignore; secret chỉ nằm trong file private/env, không có token thật trong diff.

| Nhóm | Biến và mặc định |
|---|---|
| UART | GPS_SERIAL_PORT=/dev/serial0, GPS_BAUD_RATE=9600; 8N1 |
| Chất lượng | GPS_MIN_SATELLITES=4, GPS_PREFERRED_SATELLITES=5, GPS_MIN_FIX_QUALITY=1, GPS_REQUIRE_3D_FIX=true |
| HDOP | GPS_MAX_HDOP=4, GPS_PREFERRED_HDOP=3 |
| Thời gian/lọc | GPS_STABLE_SECONDS=10, GPS_MAX_AGE_SECONDS=3, GPS_FILTER_WINDOW_SIZE=5 |
| Tiếp cận | TARGET_RADIUS_METERS=15, WIFI_RELIABLE_RANGE_METERS=40, GPS_ERROR_BUDGET_METERS=15, NAVIGATION_SAFETY_MARGIN_METERS=10 |
| Wi-Fi | WIFI_STABLE_SECONDS=5, WIFI_TEST_PACKET_COUNT=10, WIFI_MIN_PACKET_SUCCESS_RATE=0.90, WIFI_DATA_TIMEOUT_SECONDS=30 |
| RSSI tham khảo | WIFI_PREFERRED_RSSI_DBM=-65, WIFI_TARGET_RSSI_DBM=-70, WIFI_REFERENCE_RSSI_DBM=-75 |
| An toàn mặc định | DRY_RUN=true, GROUND_TEST_MODE=true, GPS_ENABLED=false, GPS_SOURCE=GATEWAY, USE_GPS_ALTITUDE=false |

Bán kính phải dương và không vượt WiFi range - GPS budget - margin. GPS budget gồm sai số cả UAV và tọa độ vùng sensor. Các giá trị 40/15/10 là giả định ban đầu cần đo. Trần bay quanh gốc vẫn mặc định 20 m, tách biệt bán kính tiếp cận; test đích 25 m dùng envelope giả lập 50 m, không nới giới hạn production.

## Kiểm chứng

Kết quả thực tế trên Windows, Python trong `.venv`, ngày 2026-11-30:

- `python -m pytest -q`: **231 passed in 54.76s**, không skip. PATH có FFmpeg/ffprobe từ bản local `ffmpeg-9.0.2-essentials_build/bin`; test video nhận H.264 qua loopback, finalize MP4 và upload mock đạt.
- `python -m gateway.main simulate`: exit 0, mission COMPLETED/REPORTED, 2 measurement đã sync, 1 collection attempt, 1 consume, mock đã hạ cánh. Mô phỏng lệch trái 5 m/yaw 90 độ tạo đúng chiều hiệu chỉnh và hoàn tất.
- `python -m gateway.main dry-run`: exit 0, radiusM=15, authenticatedLink=true, horizontalCommands=[], 2 measurement đã sync, mission COMPLETED/REPORTED. Đây là nhánh đến được sensor sớm; ca 15/25 m và mất link nằm trong test suite.
- `git diff --check`: kiểm tra khoảng trắng của diff.

Các fixture rút ngắn timing chỉ dùng test; test riêng dùng đồng hồ giả kiểm tra đủ 10 giây GPS và 5 giây liên lạc theo mặc định. Môi trường không có FFmpeg/ffprobe sẽ skip riêng bài video tích hợp, không được diễn giải là video đã được kiểm chứng ở môi trường đó.

| Tình huống yêu cầu | Bằng chứng tự động |
|---|---|
| 5 vệ tinh/HDOP 2.1 và 4 vệ tinh/HDOP 3.5/3D | test_gps: usable_quality_requires_ten_seconds... |
| HDOP quá cao, quality 0, RMC V, mẫu cũ | test_gps: bad_fix, old_or_mismatched, missing_stale_and_invalid_gsa |
| Nhảy hàng chục mét, nhiễu, timestamp lùi/trùng | test_gps: jump..., stationary_median..., duplicate_backwards... |
| 15 m hoặc 25 m, đúng node đã liên lạc | test_gps_flight: working_target_link_stops_approach... |
| Trong bán kính nhưng không kết nối | test_gps_flight: inside_radius_without_target_link... |
| Nhầm node hoặc farm/zone | test_sensors: link_rejects_wrong_identity..., info_scope... |
| Có link nhưng thiếu dữ liệu | test_gps_flight: working_link_with_incomplete_data...; test_sensors: premature_empty/repeated_batch |
| GPS mất fix, telemetry/yaw cũ, mất ACK lệnh | test_gps_flight: navigation_fault... và gps_loss_during_blocking_collection... |
| Không ảnh hưởng đường điều khiển Tello | test_network: numeric_sensor_route_checks..., RSSI chỉ đọc; cấu hình bác bỏ dùng chung radio Tello |
| GPS tắt, lưu trước ACK, WAN mất rồi phục hồi, video | suite hiện hữu và simulate |
| Lệch trái/phải, đổi hướng mũi 90 độ, quay về | test_gps_flight: lateral_drift..., return_home_uses_new_position... |

## File thay đổi

- Runtime: gateway/gps.py, gateway/missions.py, gateway/tello.py, gateway/main.py, gateway/sensors.py, gateway/network.py, gateway/config.py.
- Fixture: mocks/gps.py, mocks/demo.py.
- Test: tests/test_gps.py, tests/test_gps_flight.py, tests/test_sensors.py, tests/test_network.py, tests/test_missions.py, tests/test_runtime.py, tests/test_config.py, tests/test_e2e.py.
- Cấu hình: .env.example, config/gateway.example.json.
- Tài liệu: README.md, docs/gps.md, docs/deployment.md, docs/flight-safety.md, docs/hardware-checklist.md và báo cáo này.

## Deploy và thử mặt đất

1. Chuyển bản source đã review sang Pi bằng Git sau khi commit/push hoặc scp vào thư mục staging. Dừng service khi đã xác nhận máy bay trên mặt đất; backup SQLite bằng lệnh backup hiện hữu. Không ghi đè database/config/secret khi chép source.
2. Cài vào venv hiện hữu: `sudo /opt/pi-gateway/venv/bin/pip install /path/to/staged-source`. Nếu cài mới, làm theo deployment.md để tạo user/service, quyền UART, bind và thư mục dữ liệu.
3. Hợp nhất các trường mẫu vào `/etc/pi-gateway/gateway.json`, đặt biến trong `/etc/pi-gateway/gateway.env` với mode 0600. Giữ DRY_RUN và GROUND_TEST_MODE bằng true. UART /dev/serial0 9600 8N1; bật UART và tắt serial login console. Xác minh nguồn và mức logic trước đấu nối.
4. Chạy `python -m pytest -q`, `python -m gateway.main simulate`, `python -m gateway.main dry-run` từ source/venv. Hai lệnh mô phỏng chỉ dùng loopback, không đụng thiết bị thật. Các số takeoffs/landed trong JSON là của mock.
5. Trên Pi chạy `diagnose` và `gps-status` với `--config /etc/pi-gateway/gateway.json` và env/quyền tương ứng. Tello giữ radio riêng; chỉ chọn tên interface thực tế. Không tự chuyển association hoặc default route. Xác minh `iw`/driver USB có AP mode.
6. Giữ động cơ tắt, xem log GPS mỗi 3 giây và giữ đủ 10 giây mẫu tốt. Di chuyển anten trên mặt đất để đo sai số; xoay thân Tello 90 độ trên mặt đất để xác nhận dấu yaw theo gps.md. Bench không cất cánh.
7. Dùng sensor đúng identity, thử khoảng cách thực, mất WAN, sai token và retry ACK. Đọc journal để tách APPROACHING_GATEWAY, GATEWAY_CONNECTED, COLLECTION_COMPLETED và kết quả cuối. Không đánh giá thành công chỉ bằng GPS hoặc RSSI.
8. Khởi động lại service mặt đất, xem `journalctl -u gateway.service -f`. GPS_POSITION có fix quality/type, used/visible/signal, HDOP/PDOP/VDOP, tuổi mẫu; GPS_APPROACH distanceM/radiusM nằm trong recovery_journal; log liên lạc có RSSI và tỷ lệ trao đổi. Kiểm tra lại backlog sau restart.

## Giới hạn còn lại

Đã kiểm chứng suite và mô phỏng trên máy phát triển lẫn Pi Zero 2 W qua SSH (chi tiết bên dưới). Chưa đọc UART thật, chưa đo Wi-Fi/nguồn/tải trọng và chưa bay. Chưa nghiệm thu Linux interface binding, DHCP/route, tương thích RTL8188EUS AP, pin và hành vi ACK Tello ngoài thực địa. Giữ hai radio không tự tạo WAN: nếu radio sensor không có đường ra Backend hợp lệ, chỉ thu offline mặt đất; live launch/consume vẫn bị chặn.

API target chưa có GPS sensor độc lập, nên độ đúng của waypoint và phương vị là điều kiện triển khai. Không có tránh vật cản hoặc bảo đảm đáp chính xác. Nếu gắn Pi/GPS/pin lên Tello phải kiểm chứng tải, trọng tâm, nguồn 5 V, rung, anten và thời lượng trước bay có người giám sát. GATEWAY/UAV/UAV_LINK là khai báo nguồn cần xác minh ngoài thực tế, NMEA không tự chứng minh sensor nằm trên UAV.


## Kiểm thử trực tiếp trên Pi qua SSH — 2026-11-30

- Máy: `uav@192.168.137.252`, Raspberry Pi Zero 2 W Rev 1.0, Linux aarch64 `6.18.50+rpt-rpi-v8`, Python 3.13.5, RAM hệ điều hành báo 415 MiB. FFmpeg/ffprobe có sẵn.
- Source tại `/home/uav/pi-gateway-tests/gps-20261130-c756ef42`; venv riêng `.venv`, pytest 9.2.0 cài từ wheel offline. Gói gồm 59 file, cả thay đổi chưa commit, không chứa .env thật, private key, database hoặc video người dùng.
- SHA-256 gói source đã đối chiếu sau SCP: `c756ef4287f3639c6d9c44b9ee54300db51287e31f76aceb9c1986a18cf9776f`. Báo cáo này được bổ sung sau lần chạy; code thực thi không đổi.
- `DRY_RUN=true GROUND_TEST_MODE=true .venv/bin/python -m pytest -q`: **231 passed in 60.85s**, exit 0, không skip; gồm FFmpeg synthetic capture/finalize/upload.
- `.venv/bin/python -m gateway.main simulate`: exit 0, COMPLETED/REPORTED, 2 measurement synced, 1 collection attempt, 1 consume; mock landed.
- `.venv/bin/python -m gateway.main dry-run`: exit 0, radiusM=15, authenticatedLink=true, horizontalCommands=[], COMPLETED/REPORTED; mock landed.
- Log trên Pi: `pytest.log`, `pytest.exit` (0), `simulate.log`, `dry-run.log` trong thư mục source trên. Không kích hoạt service hoặc gửi lệnh bay thật. `gateway.service` báo inactive khi kiểm tra.
- Đồng hồ Pi lúc kiểm tra hiển thị **2026-11-27**, trong khi ngày phiên làm việc là **2026-11-30**; NTP active nhưng `NTPSynchronized=no`, timesync packet count 0. Chưa thay đổi giờ hệ thống. Cần đồng bộ UTC trước khi nghiệm thu UART/GPS thật và launch, vì kiểm tra freshness sẽ bác bỏ timestamp lệch giờ. NMEA trong test được tạo theo đồng hồ mock/host nên kết quả test không chứng minh đồng hồ thực đã đúng.

Chạy lại trên Pi:

```sh
cd /home/uav/pi-gateway-tests/gps-20261130-c756ef42
.venv/bin/python -m pytest -q
.venv/bin/python -m gateway.main simulate
.venv/bin/python -m gateway.main dry-run
```

Đây là kiểm chứng phần mềm trên CPU/OS Pi với GPS, sensor, Tello và Backend giả lập; chưa phải nghiệm thu các thiết bị ngoại vi hoặc chuyến bay.
