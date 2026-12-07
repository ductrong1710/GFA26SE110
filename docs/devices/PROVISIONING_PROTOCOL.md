# Secure sensor provisioning — IoT Phase 10

Giữ riêng API cấu hình lắp đặt legacy và revision động Phase 9. Lưu desired configuration không cấp quyền vận hành, không sửa registration/channel/rental hoặc measurement lịch sử. Phase 10 bổ sung relay/ACK; form Phase 9 tiếp tục thể hiện bản desired SAVED. Trạng thái áp dụng thiết bị được đọc qua API mới; dashboard tổng hợp thuộc phase sau.

## API

Authentication: Device scheme `X-Gateway-Code` + `X-Api-Key`; JWT không thay thế. Gateway trong route phải trùng principal. No-store, envelope ApiResponse hiện hữu.

- GET `/api/device/gateways/{gatewayId}/sensor-configurations?afterId=0`: data là mảng 0–1 offer kế tiếp theo ID. Khi hết mảng, Pi bắt đầu vòng mới từ 0. Offer `{configurationId,jobId,version,payloadHash,payloadJson,status,errorCode,acknowledgedAt}`. Status SAVED/APPLIED/ERROR; errorCode rỗng khi không lỗi. Giữ `payloadJson` đúng chuỗi canonical UTF-8 để hash không đổi qua JSONB.
- POST `/api/device/gateways/{gatewayId}/sensor-configurations/{configurationId}/ack`: body `{version,payloadHash,sensorGatewayId,sensorNodeId,status,errorCode}`. Request tối đa 2048 bytes; không trường lạ. `status` APPLIED hoặc ERROR. ErrorCode allowlist: INVALID_PAYLOAD, HASH_MISMATCH, WRONG_TARGET, STALE_CONFIGURATION, UNSUPPORTED_DRIVER, UNSUPPORTED_CONFIGURATION, PAYLOAD_TOO_LARGE, STORAGE_FAILURE, APPLY_FAILED, CAPABILITY_MISMATCH. Không nhận free-text để tránh ghi secret vào audit.
- 401 thiếu/sai credential, 403 sai gateway route, 404 cấu hình không thuộc tập hiện hành của gateway, 409 hash/version/identity không khớp hoặc scope không còn hợp lệ/APPLIED bị hạ trạng thái, 400 input không hợp lệ.

Ví dụ ACK thành công (ID chỉ minh họa):

```json
{"version":1,"payloadHash":"<64 lowercase hex từ offer>","sensorGatewayId":42,"sensorNodeId":7,"status":"APPLIED","errorCode":""}
```

ACK lỗi áp dụng: giữ nguyên identity/hash/version, `status: "ERROR", errorCode: "STORAGE_FAILURE"`. Cùng kết quả retry không thêm receipt. ERROR có thể chuyển sang APPLIED sau thử lại; APPLIED không bị hạ. Retry một lỗi đã ghi trả đúng receipt lỗi đó, còn GET trả receipt mới nhất. Receipt ghi actor gateway và thời điểm UTC từ server trong transaction.

## Scope và đồng thời

Chỉ latest revision tại setup, job IN_PROGRESS, chuyến mới nhất đang lắp đặt, Farm active, issued/approved setup chưa thu hồi. UAV Gateway đang được cấp cho đúng Farm/job (hoặc được phép tái sử dụng theo rental), có UAV active được gắn. Registration UAV→Sensor Gateway→Node còn hiệu lực, target/farm/zone khớp snapshot. Serial/sensor setup và published driver ACTIVE còn hợp lệ; capability physical/board/firmware/hash không đổi. ACK kiểm tra lại cùng điều kiện, khóa catalog→flight reservation→job→registration trước khi ghi. Unique constraint chống receipt trùng.

Không có atomic transaction xuyên WAN/Pi/flash: revision hoặc quyền có thể bị thu hồi sau GET và trước khi node áp dụng. Pi không dùng cached offer khi mất WAN; Backend từ chối ACK cũ để operator đối soát. APPLIED không tự cấp quyền collection nên không bỏ qua entitlement hiện hữu.

## Pi/ESP contract và credential

Pi relay tắt mặc định (`PROVISIONING_ENABLED=false`). Khóa API vẫn chỉ tới Backend. Per-node provisioning key riêng trong môi trường Pi và firmware header private; không gửi trong collection-targets, payload, receipt hoặc log. ESP local HTTP giữ Wi-Fi hiện hữu, HMAC-SHA256 trên request và response, nonce mới từng request. Nó bảo vệ integrity, không mã hóa HTTP. Pi là trusted relay.

PUT ESP body `{schemaVersion:1,configurationId,version,payloadHash,payloadJson}`. Ký `PUT\n<deviceCode>\n<nonce>\n<id>\n<version>\n<hash>\n<payloadJson>` với header X-Provisioning-Signature; X-Provisioning-Nonce 32 hex mới. GET ký `GET\n<deviceCode>\n<nonce>`. Response ký `RESPONSE\n<challenge>\n<id>\n<version>\n<hash>\n<status>\n<errorCode>`; challenge là request signature cho PUT và nonce cho GET. HMAC UTF-8 lowercase hex, không newline cuối.

Firmware 1.2.0 giới hạn payload4096/envelope6144 bytes; Backend desired lưu tối đa64KiB như Phase9, Pi báo PAYLOAD_TOO_LARGE thay vì cắt dữ liệu. Một DHT11, một SOIL_MOISTURE, cùng interval. Firmware1.3.0 giữ giới hạn này, mặc định v1; bật rõ `measurementSchemaVersion:2` để dùng channel mapping động theo [Dynamic measurement protocol](DYNAMIC_MEASUREMENT_PROTOCOL.md). ESP validates→staged file→readback→driver init→atomic commit→ACK. Queue/sequence/identity cũ giữ nguyên. Corrupt committed file dừng sampling để bảo trì, không tự format. Driver init không chứng minh dây/cảm biến hoạt động.

Rotation là bảo trì riêng: tắt relay, cập nhật private per-node key ở Pi và firmware, flash không erase/uploadfs, kiểm tra GET ký mới và key cũ bị từ chối, bật lại. Giữ identity/queue/config/high-water. Không dùng provisioning endpoint để đổi token thu thập hoặc credential Backend.

## Triển khai thử

Migration `20261206054604_SecureSensorProvisioning` chỉ thêm receipt table; chạy qua quy trình deployment bình thường, không tự migrate DB ứng dụng trong tác vụ này. Phát hành manifest physical đúng firmware đang dùng (1.3.0 cho Phase11), tạo desired config từ đúng serial/driver, bật relay trên Pi thử, kiểm tra receipt và dữ liệu cảm biến. APPLIED không thay thế nghiệm thu phần cứng. Không yêu cầu sửa FrontEnd hoặc protocol measurement v1; Phase11 không thêm migration.
