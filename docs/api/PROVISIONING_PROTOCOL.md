# Secure sensor provisioning — Phase 10

Provisioning mặc định tắt. Không thay đổi quyền collection, batchKey, SQLite measurement/outbox, lịch sử hoặc cấu hình lắp đặt legacy. Chỉ chạy khi có kết nối HTTPS tới Backend và node đúng mapping đã đăng ký. Không cache lệnh để tự áp dụng sau khi mất WAN.

## Cấu hình

Đặt `PROVISIONING_ENABLED=true` trong `.env` riêng sau khi kiểm thử mặt đất. Mỗi trusted node trong `config/gateway.json` bổ sung `sourceGatewayId` đúng ID Sensor Gateway, `boardType: "ESP8266"` và `provisioning_secret_env: "SENSOR_001_PROVISIONING_SECRET"`. Không đặt secret trực tiếp trong JSON. Đặt biến đó thành chuỗi ngẫu nhiên riêng 32–128 ký tự ASCII không khoảng trắng, khớp `NODE_PROVISIONING_SECRET` trong file private `include/ProvisioningSecret.h` của node. Key phải khác API key, token thu thập và key của node khác.

Firmware Phase11 hiện là 1.3.0, hỗ trợ tùy chọn measurement v2; xem [Dynamic measurements](DYNAMIC_MEASUREMENTS.md). Báo cáo capability mới qua luồng catalog hiện hữu, Admin phát hành manifest đúng phiên bản và chọn firmware driver tương ứng trước khi lưu revision mới. Không sửa hash/phiên bản của release cũ.

## Backend

GET `/api/device/gateways/{gatewayId}/sensor-configurations?afterId=0`: Device Authentication `X-Gateway-Code` + `X-Api-Key`. Envelope hiện hữu; data là mảng 0 hoặc 1 offer. Offer gồm `configurationId,jobId,version,payloadHash,payloadJson,status,errorCode,acknowledgedAt`. Dùng ID trả về làm afterId; mảng rỗng thì vòng sau trở về 0. JSONB được Backend canonical hóa lại đúng bytes đã hash. Không parse rồi serialize lại `payloadJson` khi relay.

POST `.../{configurationId}/ack`: `{version,payloadHash,sensorGatewayId,sensorNodeId,status,errorCode}`. Status `APPLIED` hoặc `ERROR`; errorCode rỗng với APPLIED. Backend kiểm tra lại revision/authorization hiện hành, lưu audit idempotent. `ERROR` có thể chuyển APPLIED khi thử lại thành công; APPLIED không bị hạ về ERROR. ACK revision đã bị thay thế hoặc thu hồi bị giữ `HELD` trên Pi; không tự gán sang revision mới.

## ESP và chữ ký

GET/PUT `/api/node/config` dùng collection headers hiện hữu cộng `X-Provisioning-Nonce` (32 ký tự hex ngẫu nhiên mới cho **mỗi request**) và `X-Provisioning-Signature` (HMAC-SHA256 lowercase hex). Secret provisioning không truyền trên mạng. PUT body: `{schemaVersion:1,configurationId,version,payloadHash,payloadJson}`.

- GET ký chuỗi UTF-8 `GET\n<deviceCode>\n<nonce>`.
- PUT ký `PUT\n<deviceCode>\n<nonce>\n<configurationId>\n<version>\n<payloadHash>\n<payloadJson>`.
- Response: `{success:true,configurationId,version,payloadHash,status,errorCode,signature}`. Ký `RESPONSE\n<challenge>\n<id>\n<version>\n<hash>\n<status>\n<errorCode>`, challenge là nonce với GET, request signature với PUT. Không newline cuối.
- GET chưa có cấu hình trả NONE/id0/version0/hash rỗng. GET sau lỗi restore trả ERROR. Chỉ PUT đúng id/version/hash mới có thể được relay APPLIED.
- ErrorCode: `INVALID_PAYLOAD,HASH_MISMATCH,WRONG_TARGET,STALE_CONFIGURATION,UNSUPPORTED_DRIVER,UNSUPPORTED_CONFIGURATION,PAYLOAD_TOO_LARGE,STORAGE_FAILURE,APPLY_FAILED,CAPABILITY_MISMATCH`.

HMAC bảo vệ integrity/authentication; HTTP LAN không mã hóa nội dung cấu hình và token collection hiện hữu. Bảo vệ Wi-Fi/mạng quản trị như kiến trúc hiện tại. Pi là trusted relay, không phải chứng thực end-to-end độc lập với Pi. Nonce ngăn tái sử dụng response cũ; ID/version/hash bền vững ngăn rollback/lệnh trùng làm ghi flash lại. Request đã ký nhưng chưa từng áp dụng không có thời hạn server độc lập: provisioning yêu cầu Pi online, và quyền được kiểm tra lại khi ACK; không có transaction xuyên WAN và flash. Không dùng ACK để tự cấp quyền thu thập.

## Giới hạn và phục hồi

Payload tối đa 4096 bytes, envelope 6144 bytes. Chế độ measurement v1 nhận tối đa một DHT11 + một SOIL_MOISTURE; DHT channels bắt buộc TEMPERATURE→temperature và HUMIDITY→humidity, soil SOIL_MOISTURE→soilMoisture. Các driver cùng sampling interval 2000–86400000ms. Firmware1.3 hỗ trợ mapping channel/serial của measurement v2 như [Dynamic measurements](DYNAMIC_MEASUREMENTS.md); vẫn không hỗ trợ driver thứ hai cùng loại. Cấu hình ngoài khả năng phải trả ERROR, không giả APPLIED.

Giới hạn kích thước không bảo đảm heap đủ trong mọi điều kiện Wi-Fi. ESP kiểm tra headroom trước cấp phát PUT và trả 503 khi thiếu; Pi giữ trạng thái chưa rõ và thử lại, không tạo APPLIED.

ESP kiểm tra target, hash, pin/calibration; lưu staged/readback; khởi tạo driver; atomic commit; rồi ACK. Power cut trước commit dùng bản cũ, sau commit dùng bản mới. Corrupt committed file dừng sampling và giữ file/queue để bảo trì; không tự format hoặc xóa high-water. DHT begin không xác nhận dây/cảm biến thực sự hoạt động: APPLIED chỉ có nghĩa cấu hình/khởi tạo thành công, không thay thế kiểm tra dữ liệu.

Pi lưu kết quả đã xác thực vào SQLite outbox trước ACK Backend. Timeout không sinh APPLIED; retry lại cùng revision với nonce mới. ACK bị lỗi mạng giữ nguyên payload để thử lại; 401/403/404/409/422 chuyển HELD. Không tự xóa HELD hoặc sửa revision của ACK.

## Demo và rotation riêng

1. Dùng môi trường thử, Gateway/Node/Farm/Zone đúng identity; mở cửa sổ lắp đặt hiện hành, đúng assignment và capability physical.
2. Trên form Phase 9 lưu cấu hình với channel mặc định ở trên. Bật relay bằng `.env` rồi restart service. Không có lệnh bay.
3. Theo dõi `journalctl -u <service-name> -f`, device GET config ký, Backend GET offer và bảng receipt trên DB thử. Kiểm tra interval/pin/calibration bằng dữ liệu thật trước nghiệm thu.
4. Thử tắt WAN, restart Pi, khôi phục WAN; kiểm tra ACK không nhân bản, record/batch cũ giữ nguyên. Không cắt nguồn khi chưa có phương án kiểm tra queue trên bàn thử.
5. Rotation: tắt relay/dừng service, cấp key mới riêng qua kênh quản trị cục bộ; cập nhật firmware private header + biến môi trường Pi trong cùng cửa sổ bảo trì. Flash **chỉ firmware**, không erase flash/uploadfs; giữ identity, LittleFS/SQLite/high-water. Kiểm tra GET ký bằng key mới, key cũ bị từ chối, rồi bật relay. Không đổi token collection qua endpoint này; token đó và API key có quy trình bảo trì/rotation riêng hiện hữu.

Service trong repo là `gateway.service`, dùng `/opt/pi-gateway`, environment `/etc/pi-gateway/gateway.env`, config `/etc/pi-gateway/gateway.json`, data `/var/lib/pi-gateway`. Sau backup và cập nhật code trong cửa sổ bảo trì: cài lại package bằng venv hiện hữu, `sudo systemctl restart gateway.service`, xem `sudo journalctl -u gateway.service -f`. Không chép đè file môi trường, database hoặc identity bằng file example. Tắt riêng provisioning bằng `PROVISIONING_ENABLED=false` và restart service để dừng cấp revision mới; cấu hình ESP đã commit vẫn giữ qua reboot.

Build/test mô phỏng không chứng minh RAM peak, flash atomicity khi nguồn yếu, dây GPIO hoặc cảm biến thực tế. Các điểm này cần đo trên NodeMCU thật.

## Managed setup before signed configuration
Opt-in managed_setup_enabled receives metadata-only installation-setup-targets under gateway authentication. Pi creates keys only for Backend-approved, technician-confirmed new identity; durable managed-setup.json owns those keys, never overwrite manual trusted_nodes. Publish uses existing job-scoped sensor-bootstrap schema1. Reconcile endpoint turns saved intent into desired sensor-configurations only after real manifest validation; signed config and ACK wire formats unchanged. A 60-second online lease gates managed registration; no offline enrollment fallback. Installation credentials do not grant collection entitlement. Corrupt store/scope mismatch/identity remap fails closed. Hardware and installation measurement executor remain unverified/pending; no fake flight events.
