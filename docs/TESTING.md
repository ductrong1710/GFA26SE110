# Kiểm thử và rollback

## Tự động, không phần cứng

```sh
pio run -e esp32dev
python tests/run_host.py
```

Host runner Windows tìm g++ trong PATH hoặc `~/.platformio/packages/toolchain-gccmingw32/bin/g++.exe`; cần ArduinoJson được tải bởi PlatformIO trước. Firmware dùng mbedTLS thật của ESP32. Host thay đúng crypto primitive bằng Windows BCrypt và so sánh chữ ký với Python hashlib độc lập; packet/canonical/parser/session code là code production. Fixtures tại tests/protocol-vectors.json được copy đồng nhất sang Pi tests/fixtures/gps-protocol-vectors.json. Host tests không chứng minh radio, UART driver hoặc crypto firmware đã chạy trên chip; firmware được compile/link riêng.

Test gồm câu đầy đủ/partial/checksum/no-fix/overflow/timeout GP/GN, fix giữa GGA/RMC, bounded backoff, session timeout/wrap/reconnect, challenge sai key/replay/fieldtrùng, encode bốn loại packet, health disconnected và không retransmit GPS đã nhận offline. I/O stub chỉ dùng host; pio không include tests/host.

## Kiểm tra tay trước bay

- Cấp nguồn ESP32/GPS trên bàn, chưa gắn UAV; quan sát log115200 không có secret.
- Xác minh NMEA TX->GPIO16, 9600 8N1 và nguồn/logic đúng board.
- ESP32 nhận DHCP từ Pi AP, đúng IP đích; Pi log GPS_UDP_STARTED, GPS_DEVICE_CONNECTED, GPS_FIX_VALID sau10s ngoài trời.
- Di chuyển ESP32/GPS dưới đất trong khi Pi đứng yên; xác minh vị trí thay đổi đúng nguồn UAV_LINK.
- Rút GPS: health no-fix/disconnected, Pi không dùng vị trí cũ. Tắt Wi-Fi/reboot ESP32: phiên mới và không phát lại data cũ. Chỉ kiểm tra mặt đất.
- Tello bench và sensor HTTP vẫn hoạt động song song; sensor phải trong tầm radio Pi dưới đất.
- Đo phạm vi Wi-Fi, sai số GPS, tải trọng và pin trước khi xin phép bay thật theo quy trình hiện hữu.

## Rollback không mất dữ liệu

Code cũ giữ nguyên tại local branch `backup/esp32-uav-gateway-20261201`, commit `4e313ba`. Worktree rewrite đang ở `codex/esp32-gps-transmitter`, chưa push/merge.

Từ repo BackEnd (chung git metadata), tạo thư mục riêng để lấy code cũ:

```sh
git worktree add ../ESP32-legacy backup/esp32-uav-gateway-20261201
```

Không reset hoặc xóa worktree hiện tại khi còn thay đổi chưa commit. Dùng secret cũ được quản lý riêng, build profile cũ phù hợp và tự chọn cổng upload sau kiểm tra mặt đất. Không tự erase flash/LittleFS. Khi quay lại kiến trúc gateway cũ, dừng Pi khỏi vai trò gateway hiện hành sau khi hạ cánh và đối soát backlog; tránh hai thiết bị dùng đồng thời cùng danh tính Backend. ESP32 transmitter mới không có dữ liệu sensor/outbox cần migrate.

## Kết quả 2026-12-01

`pio run -e esp32dev`: SUCCESS, RAM 45.424 byte (13,9%), flash 731.037 byte (55,8%). `python tests/run_host.py`: ba chương trình host build/chạy thành công, 4 vector ký C++/Python khớp. Có regression giữ fix hợp lệ khi GLL/VTG xen kẽ hoặc heartbeat nằm giữa GGA/RMC. Chưa nạp firmware hoặc kiểm tra trên chip thật.
