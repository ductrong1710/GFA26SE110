> Historical pre-Phase-1 report. Tello flight/navigation instructions and results below describe retired code, not current capabilities. Use [current README](../../README.md), [deployment](../deployment/deployment.md) and [safety](../hardware/flight-safety.md). Preserved for traceability.

# Bàn giao ESP32 GPS transmitter + Raspberry Pi ground station

Ngày 2026-12-01. Không push, merge, force-push, flash thiết bị hoặc kích hoạt bay.

## Kiến trúc cũ và mới

Trước đây ESP32 có toàn bộ vai trò UAV Gateway; sau đó Pi/GPS được dự kiến gắn Tello. Theo kết quả phần cứng do người dùng cung cấp, Tello không cất cánh được với tải Pi. Bản này thay vai trò ESP32 thành ngoại vi GPS, còn Pi luôn ở mặt đất.

- Trên UAV: ESP32 + GY-NEO-6M V2 + nguồn độc lập đã kiểm chứng. Chỉ đọc UART, quản lý Wi-Fi station, gửi NMEA/health có HMAC UDP.
- Dưới đất: Pi Zero 2 W chạy MissionEngine/GpsNavigator/SafetyController, nhận GPS và điều khiển Tello qua radio riêng, giữ video, sensor HTTP, SQLite/outbox và giao tiếp Backend.
- ESP8266 tiếp tục giao thức register/info/data/ack/health/time với token riêng. ESP32 GPS không được đăng ký như sensor hay gateway Backend.
- Chỉ SafetyController phát lệnh bay. Giữ planRevision, owner approval, one-shot launch/consume, battery/telemetry/heading guards, confirmed landing và RECOVERY_REQUIRED.

## Theo nhánh và bảo toàn công việc

| Worktree | Nhánh đang sửa | Nền đối chiếu |
|---|---|---|
| Code/ESP32 | codex/esp32-gps-transmitter | origin/ESP32 4e313ba |
| Code/RaspberryPi | pi | origin/RaspberryPi 755dd16 + toàn bộ thay đổi GPS/Wi-Fi trước đó |
| Code/FrontEnd | FrontEnd | origin/FrontEnd 687d5ab |
| Code/BackEnd | BackEnd, chỉ đọc source | origin/BackEnd 7774fd8 |
| ESP6288 | Chỉ đọc remote, không sửa | origin/ESP6288 19a489e |

Đã fetch và kiểm tra các working directory riêng. Firmware cũ giữ tại local branch `backup/esp32-uav-gateway-20261201`, commit4e313ba; không sửa lịch sử. Pi có archive trước thay đổi UDP tại `D:/Learning/SEP/backups/pi-before-udp-20261201.tar.gz`, gồm công việc chưa commit từ nhiệm vụ trước. Không xóa .git, branch khác hoặc flash/LittleFS.

Danh sách chính xác file thêm/sửa/xóa theo repo nằm trong [ground-station-files.md](ground-station-files.md). Phần ESP32 bỏ các module Tello, mission, web gateway, sync, measurement/storage và test/tài liệu kiến trúc cũ; thay bằng Config/Secrets, GpsReader, GpsTransmitter, Protocol, WiFiManager, DeviceHealth và test/docs dành riêng GPS.

## Giao thức và các thay đổi quan trọng

UDP5005, packet tối đa768 byte, NMEA tối đa128 byte. HMAC-SHA256 trên canonical ASCII/LF, signature hexlowercase, secret32–128 ký tựASCII không khoảng trắng. Hợp đồng đầy đủ ở gps-udp-protocol.md và bản copy ESP32/docs/UDP_PROTOCOL.md; bốn vector ký nằm trong fixture cả hai dự án.

Hello có bootId ngẫu nhiên; Pi cấp nonce phiên mới và chỉ kích hoạt khi nhận proof có chữ ký, đúng peer/boot/sequence/uptime. Cơ chế này không tin một gói hello cũ để tái tạo phiên cũ. Có giới hạn packet/rate, allowlist mộtdevice, sourceprivate subnet/interface, số thứ tự tăng, cửa sổ uptime, TTLchallenge3s, renewal30s, heartbeat3s/timeout7s. GPS UTC/fix vẫn phải mới trong3s; heartbeat không làm mới tọa độ.

UDP chuyển câu gốc vào NmeaReceiver; giữ checksum, matching GGA/RMC, GSA3D/GSVdiagnostics, HDOP, median, nhảy tọa độ và lỗi latch. UART serial vẫn dùng được; UDP không mở tty/pyserial. Boot mới/mất link/lỗi xác thực từpeer hiện hành/no-fix làm mất bằng chứng vị trí; lỗi trong lúc hiệu chuẩn không thể ghép mốc cũ với phiên mới. Vị trí quay về vẫn tính lại từ GPS/yaw hiện tại, không đảo đường kế hoạch và không giả định Tello có GPS RTH.

Firmware không giữ queue GPS, không gửi lại tọa độ offline. Wi-Fi reconnect2/4/8/16/30s vẫn đọc UART. Health phân biệt UART/fix; câu GLL/VTG hợp lệ không xóa fix GGA/RMC. Mất GPS hoặc câu supported sai sẽ báo no-fix; Pi tự kiểm tra chất lượng đầy đủ.

Backend giữ API hiện hữu; telemetry latitude/longitude và recordedAt dùng fix UAV/UAV_LINK đã được guard chấp nhận, không dùng vị trí gateway mặt đất hay thời gian upload. Không có field HDOP/satellite/GPS link/backend-attestation: xem các mục này ở Pi CLI/log. FrontEnd giữ bản đồ localX/localY, thêm evidence GPS đã ghi nhận và lời hướng dẫn Pi hai radio có điều kiện; không gán online hoặc current từ tọa độ cũ. Không có backend migration hoặc thay đổi thanh toán/thuê/cọc.

## Kết quả kiểm thử

Kết quả cuối: Pi **287 test đạt trong 61,48 giây**, không skip; ESP32 build thành công (RAM 45.424 byte, flash 731.037 byte), host tests và 4 vector HMAC đạt; FrontEnd **307 test đạt**, lint/build exit 0. Chi tiết ở docs/verification.md. Test dùng loopback GPS/ESP32/Tello/Backend hoặc stub C++ I/O; không kết nối máy bay thật.

- ESP32: PlatformIO `pio run -e esp32dev`; `python tests/run_host.py` kiểm tra actual C++ parser/session/transmitter/backoff và ký đối chiếu BCrypt/Pythonhashlib. Firmware dùng mbedTLS của ArduinoESP32, compile/link riêng.
- Pi: `python -m pytest -q`, `python -m gateway.main simulate`, `python -m gateway.main dry-run`. Bao gồm UDPđúng/sai/replay/boot/health/UTC/packetloss, loopbacknavigation, watchdog mấtGPS khi blockedcollection, serial và toàn bộ sensor/video/outbox/recovery tests cũ.
- FE: `npm test`, `npm run lint`, `npm run build`. Lint có2warning ở file có sẵn DataTable.jsx/PaperEvidence.jsx; build có cảnh báo chunk>500kB. Không dùng warning để che lỗi test.
- Backend không sửa nên không phát sinh build/migration; đối chiếu trực tiếp controller/DTO/service.
- Thử SSH Pi `192.168.137.252` cho bản mới bị timeout. Lần231test trên Pi ngày30/11 thuộc bản trước UDP, không dùng làm chứng cứ cho bản này.

## Đấu nối và cấu hình ESP32

| GPS | ESP32 DevKit |
|---|---|
| TX | GPIO16/RX2 |
| RX tùy chọn | GPIO17/TX2 |
| GND | GND chung |
| VCC | Nguồn ổn áp đúng thông số carrier thực tế |

9600 baud8N1, HardwareSerial2. Xác minh logic3.3V và VCCcarrier; không đưa5V vào GPIO. Pi không có dâyUART khi dùngUDP. Cân toàn bộ ESP32/GPS/pin/regulator/dây/gá trước khi gắnUAV.

Tại Code/ESP32: copy include/Secrets.example.h thành include/Secrets.h, đặt SSID/password Pi AP và sharedSecret riêng; file đãgitignore. Pi mặc định192.168.4.1 UDP5005, deviceId UAV-GPS-01. Config.h cho phép đổi pin/baud/IP/port qua build_flags; xem ESP32/docs/CONFIGURATION.md.

```sh
pio run -e esp32dev
# Chỉ người vận hành chạy sau khi xác minh đúng thiết bị, không thực thi tự động:
pio run -e esp32dev -t upload --upload-port COM7
pio device monitor --port COM7 --baud 115200
```

Thay COM7 bằng cổng thực tế (/dev/ttyUSB0 trên Linux nếu đúng). Không dùng erase hoặc uploadfs.

## Cấu hình Pi và cài service

Dùng hướng dẫn tạo user/venv/thư mục/capabilities trong docs/deployment.md. Với hệ thống đã cài, sao lưu SQLite và xác nhận trên mặt đất trước khi dừng service, cài source đãreview vào venv:

```sh
sudo systemctl stop gateway.service
sudo /opt/pi-gateway/venv/bin/pip install /path/to/reviewed/RaspberryPi
sudo install -m 0644 systemd/gateway.service /etc/systemd/system/gateway.service
sudo systemctl daemon-reload
```

Hợp nhất `config/gateway.udp.example.json` vào `/etc/pi-gateway/gateway.json`; không ghi đè credential/ID cũ bằng mẫu. File env `/etc/pi-gateway/gateway.env` mode0600. Đặt gateway identity/key, trusted sensors/channel config theo flow đã có. Thêm/chỉnh:

```dotenv
DRY_RUN=true
GROUND_TEST_MODE=true
GPS_ENABLED=true
GPS_SOURCE=UAV_LINK
GPS_TRANSPORT=udp
GPS_BIND_HOST=192.168.4.1
GPS_UDP_PORT=5005
GPS_DEVICE_ID=UAV-GPS-01
GPS_SECRET_ENV=GPS_SHARED_SECRET
GPS_SHARED_SECRET=CHANGE_ME
NETWORK_PROFILE=two_interface_offline
WAN_INTERFACE=
WAN_IP=
```

CHANGE_ME phải được thay bằng cùng secret riêng trên ESP32; giữ mẫu chưa cấu hình để failclosed, không commit secret. GPS mặc định trong repo vẫn disabled; env có độ ưu tiên cao hơn JSON, nên sửa cả GPS_TRANSPORT/GPS_SOURCE và profileWAN khi copy env. Giữ PrivateDevices=true choUDP, không cài serial gps.conf; nếu đã có drop-in serial cũ thì quản lý bỏ riêng nó sau kiểm tra cấu hình. Giữ UTC/NTP đúng; Pi trước đó báo sai ngày và chưa sync.

```sh
sudo systemctl enable --now gateway.service
sudo systemctl status gateway.service
sudo journalctl -u gateway.service -f
```

Service tự khởi động receiverGPS khi enabled nhưng luôn ground-safe, không tự launch khi boot/reconnect. Không bật flight flags trong bước deploy mặt đất.

## Ba profile mạng

| Profile | Đường mạng | Hành vi |
|---|---|---|
| full_online | Tello Wi-Fi riêng; AP riêng cho ESP32/ESP8266; WAN thứba đã kiểm chứng | Có Backend ready/consume, vẫn cần owner/operator approval |
| two_interface_offline | Tello Wi-Fi + Pi AP; wan_interface/wan_ip=null | GPS, bench, collection/store hoạt động; không cấp launch thiếu Backend |
| shared_infrastructure | Tello riêng; Pi/ESP32/ESP8266 chung router/hotspot, sensorWAN cùngif/IP | Chỉ dùng khi ESP8266gatewayaddress và peerroute thực tế đúng |

Không mặc định tên wlan0/wlan1; xác định bằng MAC và config thực tế. APdefault192.168.4.1/24, sensor HTTP80, GPS UDP5005. Tello192.168.10.1 với route/sourcebound trên radio riêng, never-default. WAN giữ default Internet route. Không tự đổi Wi-Fi trong bay. ProfileA cần thêm đườngWAN thực; profileB không giả vờ cóInternet. ProfileC phải sửa gatewaybaseURL/SSID trên firmwareESP8266 nếu địa chỉPi khác; không có tự discovery thay thế.

Khi trên mặt đất và có đường quản trị dự phòng:

```sh
sudo bash scripts/setup-ap.sh --trên mặt đất /etc/pi-gateway/gateway.json
```

Script kiểm tra PHY của đúng interface có APmode; RTL8188EUS cần driver hỗ trợ thực tế. Password nhập tương tác bằngnmcli; lưuprivately bằngnmtui cho reboot. Shared infrastructure không chạysetupAP. Firewall mẫu theo deployment.md: chỉ sensorinterface/private subnet được vàoUDP5005/TCP80; Telloports chỉ peerTello, không forwardGPS từInternet. Không thay firewall/route/SSH tự động.

## Kiểm tra GPS và Tello trên mặt đất

Khi có env và quyền đúng, CLI là:

```sh
python -m gateway.main --config /etc/pi-gateway/gateway.json diagnose
python -m gateway.main --config /etc/pi-gateway/gateway.json gps-status
python -m gateway.main --config /etc/pi-gateway/gateway.json bench
```

`diagnose` không mở receiver/aircraft hay consume; kiểm tra route/AP/backendheartbeat. Offline profile trả launchConnectivity=BLOCKED là đúng. `gps-status` vàbench cần dừng service để lấy processlock/UDPport. Dùng cùng user/env/capabilities củaservice; ví dụ lệnh chạyGPS status có envfile và quyền interface:

```sh
sudo systemctl stop gateway.service
sudo systemd-run --unit=pi-gps-check --wait --pipe --collect \
  -p User=pi-gateway -p Group=pi-gateway \
  -p EnvironmentFile=/etc/pi-gateway/gateway.env \
  -p 'AmbientCapabilities=CAP_NET_BIND_SERVICE CAP_NET_RAW' \
  /opt/pi-gateway/venv/bin/python -m gateway.main --config /etc/pi-gateway/gateway.json gps-status
sudo systemctl start gateway.service
```

Để kiểm traTello không cất cánh, dùng cùng lệnhsystemd-run với unit=pi-tello-bench và subcommandbench thaygps-status (dừng service trước). Không dùngflight. Theo dõi GPS_POSITION mỗi3s, link/fix/lỗi xác thực/stale và journal. Di chuyển ESP32/GPS trên mặt đất trong khiPi đứng yên; cắtGPS/Wi-Fi và kiểm tra không dùng mẫu cũ. Kiểm traheadingBắc thật và dấu yaw theo docs/gps.md, không lấy COG làm hướng mũi.

## Giới hạn và nghiệm thu thực địa

Pi mặt đất phải trực tiếp phủ sóng đượcESP8266; Tello tới gần sensor không tạo relay. Đây là giới hạn vật lý của kiến trúc mới. Chưa flash ESP32, thửUART/radio/driver thật, payloadmới hoặc bay. Test mock không chứng minh độ chính xácNEO6, thời gianbay hoặc safe landing thực tế. Cần đo radioGPS → Pi và Pi → sensor riêng, sai số GPS/heading, pin/regulator/mount/trọngtâm, TelloSDKtelemetry/video, NTPvàserviceboot. Checklist14mục cụ thể tại docs/hardware-checklist.md.

## Rollback

Lấy firmware cũ trong worktree riêng, giữ các thay đổi hiện tại:

```sh
# Từ Code/BackEnd, dùng cùng git common repo:
git worktree add ../ESP32-legacy backup/esp32-uav-gateway-20261201
```

Build/profile/secret của bảncũ cần được kiểmtra lại; chỉ người vận hành chọn upload và khôngeraseLittleFS. Không dùngreset--hard/clean/forcepush.

Pi: archive `D:/Learning/SEP/backups/pi-before-udp-20261201.tar.gz` giữ source trướcUDP kểcảdirtychanges. Giải nén vào thư mụcstaging mới, review rồi cài vào venv khi đãtrên mặt đất; không ghiđèdatabase/.env. Serialcompatibility vẫn có nếu muốn chuyểntransport lại nhưng nguồnUART/heading cần đúngvật lý. FE có diff riêng trênFrontEnd; lưu patch/commit trước khi hoànnguyên các file đãliệt kê, không ảnhhưởng source BE.
