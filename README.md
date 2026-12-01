# ESP32 GPS transmitter — GFA26SE110

ESP32 chỉ là ngoại vi GPS đặt trên UAV. Pi ở mặt đất giữ toàn bộ mission, Tello SDK/telemetry/video, sensor HTTP, SQLite và Backend. Firmware này không có lệnh bay, web portal, LittleFS, gateway API, thu sensor hay đồng bộ Backend.

## Build và cấu hình

1. Copy `include/Secrets.example.h` thành `include/Secrets.h` (đã gitignore).
2. Đặt SSID/password Pi AP, deviceId `UAV-GPS-01` và sharedSecret riêng giống `GPS_SHARED_SECRET` phía Pi (32–128 ký tự ASCII không khoảng trắng). Không dùng lại Backend API key hoặc sensor token. Bản mẫu compile được nhưng mạng bị tắt cho tới khi cấu hình hợp lệ.
3. `pio run -e esp32dev`. UART mặc định GPIO16 RX, GPIO17 TX, 9600 8N1; Pi `192.168.4.1:5005`. Xem docs để đổi qua build_flags.
4. `python tests/run_host.py` trên Windows có MinGW; script build actual C++ parser/session/transmitter/protocol với stub I/O và BCrypt HMAC độc lập, đối chiếu Python hashlib. Không có truy cập thiết bị trong host tests.

Chỉ người vận hành tự chạy upload khi đã chọn đúng cổng và tháo tải khỏi UAV:

```sh
pio run -e esp32dev -t upload --upload-port COM7
pio device monitor --port COM7 --baud 115200
```

Trên Linux thay COM7 bằng thiết bị serial thực tế. Không chạy erase/erase_flash/uploadfs; firmware không mount hoặc format LittleFS. Việc nạp phần mềm vẫn cần kiểm tra đúng board/cổng/nguồn.

GPS không có hàng đợi retransmit. UART luôn được đọc; mất Wi-Fi thì bỏ gói chưa gửi, kết nối lại chỉ gửi câu vừa đọc sau handshake mới. GGA/RMC/GSA/GSV checksum được giữ nguyên, no-fix vẫn chuyển tới Pi. Health mỗi 3 giây có danh tính, RSSI, UART/fix và counters; không log password/key.

Tài liệu: [Đấu nối](docs/WIRING.md), [Cấu hình](docs/CONFIGURATION.md), [UDP protocol](docs/UDP_PROTOCOL.md), [Test và rollback](docs/TESTING.md).
