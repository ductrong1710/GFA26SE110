# Cấu hình local

`Secrets.h` riêng, không commit:

```cpp
#pragma once
namespace Secrets {
constexpr const char* wifiSsid = "UAV_GATEWAY";
constexpr const char* wifiPassword = "CHANGE_ME";
constexpr const char* deviceId = "UAV-GPS-01";
constexpr const char* sharedSecret = "CHANGE_ME";
}
```

Thay hai giá trị CHANGE_ME bằng thông tin riêng. Shared secret 32–128 byte ASCII 33..126, khuyến nghị chuỗi hex ngẫu nhiên 64 ký tự; nhập cùng giá trị vào `GPS_SHARED_SECRET` trên Pi. Đây là khóa ngoại vi riêng, không đăng ký ESP32 vào SensorNode/Backend Gateway. Mạng không hoạt động khi mẫu chưa được cấu hình.

Default Pi private IPv4 `192.168.4.1`, UDP5005; không gửi vào Tello subnet 192.168.10.0/24 hoặc các port80/8889/8890/11111. Khi dùng router/hotspot ngoài phải đặt đúng IP cố định của Pi, SSID và cấu hình gateway address của ESP8266 đồng bộ.

Thêm vào build_flags (giữ CORE_DEBUG_LEVEL=0):

```ini
build_flags =
    -DCORE_DEBUG_LEVEL=0
    -DGPS_UART_RX=16
    -DGPS_UART_TX=17
    -DGPS_UART_BAUD=9600
    -DGPS_PI_IP=\"192.168.4.1\"
    -DGPS_UDP_PORT=5005
```

UART đọc liên tục, tối đa 512 byte mỗi lượt loop; câu tối đa128 byte, datagram tối đa768 byte. GPS rate là rate thực của receiver (thường1Hz), không tự nội suy hoặc phát lại tọa độ. Health và Serial log mỗi3s; UART/fix hết hạn3s. Reconnect backoff2/4/8/16/30s, không lưu credentials qua WiFi.persistent. Boot ID ngẫu nhiên128bit; hello2s khi chờ, challenge3s, renewal30s; sequence toàn cục kể cả health. Uptime64bit từ esp_timer tránh wrap millis. Chỉ token phiên mới được dùng sau mất Wi-Fi.

Để Pi nhận fix3D, giữ GSA trong output receiver. GSV là chẩn đoán số vệ tinh, không thay GGA satellites-used. COG không được dùng thay hướng mũi, GPS altitude không điều khiển cao độ.
