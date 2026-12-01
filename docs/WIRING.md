# Đấu nối GY-NEO-6M V2 với ESP32 DevKit

| GPS | ESP32 |
|---|---|
| TX | GPIO16 / RX2 |
| RX (tùy chọn) | GPIO17 / TX2 |
| GND | GND chung |
| VCC | Nguồn ổn áp phù hợp đúng carrier board đang dùng |

UART HardwareSerial(2), 9600 baud, 8N1. Code chỉ nhận NMEA; không cần nối GPS RX nếu không cấu hình receiver. Không đưa 5 V trực tiếp vào GPIO ESP32; xác minh mức logic UART của carrier là 3.3 V tương thích. Không mặc định mọi board NEO-6M nhận cùng điện áp VCC. Kiểm tra datasheet/sơ đồ carrier cụ thể trước khi cấp nguồn. Có thể đổi GPS_UART_RX/GPS_UART_TX/GPS_UART_BAUD qua build flags cho board nhỏ khác; esp32dev là profile đầu tiên đã build.

Pin độc lập, bộ ổn áp, dây và gá phải được cân cùng ESP32/GPS. Pi và USB Wi-Fi nằm dưới đất. Việc thay Pi bằng ESP32 không chứng minh Tello mang nổi tải mới: đo trọng lượng, trọng tâm, sụt áp, rung, nhiễu anten và thời lượng. Chưa thực hiện bay hoặc flash phần cứng trong thay đổi này.
