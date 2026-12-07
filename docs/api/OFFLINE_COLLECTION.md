# Thu thập offline, time anchor và grant — Phase 12

## Phạm vi và điều kiện bật

Mặc định `OFFLINE_COLLECTION_ENABLED=false`. Khi tắt, giữ luồng collection-targets online hiện hành; mất WAN chặn đọc mẫu mới nhưng không xóa dữ liệu đã lưu. Khi bật, service chỉ thu cho **một** mission READY đã lưu, đúng revision và có grant hợp lệ. Không có mission hoặc có nhiều mission READY thì không tự chọn và không chuyển sang thu không gắn mission.

```dotenv
OFFLINE_COLLECTION_ENABLED=false
```

Tên JSON tương ứng là `offline_collection_enabled`. Dùng cùng cấu hình Backend HTTPS, gateway ID/code/API key, `trusted_nodes`, token ESP và mapping `sourceGatewayId`, farm/zone hiện có. Không ghi secret vào Git hoặc lệnh demo. Không thêm khóa ký chủ của Backend lên Pi.

Backend hiện yêu cầu mission SCHEDULED, owner đã duyệt launch session, revision hiện hành, readiness còn mới, gateway UAV active, đăng ký sensor và entitlement còn hiệu lực. Grant không thay thế launch approval/consume. Pi hiện chưa có aircraft controller nên không thể tự cung cấp readiness thật; **không bật tính năng để vượt qua điều kiện này**. Test sử dụng Backend API fixture và mock được cấp quyền rõ ràng. Service không tự gọi ready/consume để lấy grant, không bay và không tự báo nhiệm vụ hoàn thành.

## API sử dụng

Tất cả route dưới `/api/device/gateways/{gatewayId}`, dùng `X-Gateway-Code` và `X-Api-Key`, kiểm tra envelope `success/data` như các worker khác.

| Method / route | Dữ liệu và cách xử lý |
|---|---|
| POST `/time-anchor` | `{bootSessionId}`; đo RTT bằng monotonic, lưu anchor và midpoint local trước khi xin grant |
| POST `/offline-grants` | `{missionId,timeAnchorToken}`; kiểm tra gateway, mission, boot, anchor, revision, launch session, channel scope trước khi lưu |
| GET `/offline-grants/{grantId}` | Khôi phục grant; token/key/scope cũ bất biến, đọc thêm `revokedAt`, `scopeRevocations`, `collectionAllowed` |
| POST `/sync` | Giữ batchKey và toàn bộ payload; numeric record có thêm `offlineEvidence` đã đóng băng khi thu |

Service thử chuẩn bị/refresh grant mỗi 10 giây cho đúng một READY mission. Timeout/mất WAN không xóa grant cùng boot còn hạn. HTTP 401/403/404/409/422 hoặc metadata bất biến thay đổi sẽ khóa thu mới. `collectionAllowed=false`, scope hết hạn/thu hồi, sai revision hoặc mapping cũng chặn. Không tự thay grant đang bị khóa/hết hạn; cần xử lý nguyên nhân nghiệp vụ và thiết lập phiên/anchor mới được Backend cho phép. Restart service cùng Linux boot không xóa trạng thái khóa; không sửa SQLite để bỏ khóa.

Scope có `sensorInstanceCode` tùy chọn. V1 vẫn hoạt động với scope cũ không có serial; v2 yêu cầu serial vật lý khớp. Không suy serial từ node code. Quyền trong grant vẫn bị giới hạn bởi farm/zone, registration, channel và thời gian thuê; cấu hình firmware APPLIED không tự tạo quyền này.

## Đồng hồ và proof

- Linux: `/proc/sys/kernel/random/boot_id` + `CLOCK_BOOTTIME` (tính cả suspend). Nền tảng thiếu boot ID dùng UUID theo process và monotonic; restart process phải xin anchor/grant mới.
- Anchor UTC là midpoint hai timestamp server; local midpoint là midpoint lúc gửi/nhận HTTP. RTT 1–30000 ms; elapsed 0–604800000 ms.
- `CollectedAt = anchorUtc + elapsedMilliseconds`. Không dùng wall clock Pi để sửa thời gian. Backend gán thời điểm nhận; `MeasuredAt` giữ thời gian ESP gốc.
- Chặn đồng hồ đi ngược và boot khác. Sau reboot không thu mới bằng grant cũ, nhưng evidence/outbox đã commit vẫn gửi lại được.
- Kiểm tra toàn bộ khoảng sai số `max(100, floor((RTT - ceil(serverProcessingMs))/2) + 100)` ms nằm trong scope. Instant dùng kiểm tra scope cũng là instant đưa vào proof; không đọc lại clock rồi ký ngoài cửa sổ.
- HMAC-SHA256 với key per-grant: từng field UTF-8 → base64url không padding; nối bằng `|`, ký rồi base64url không padding. Thứ tự: `MF02-OFFLINE-PROOF-V1`, grant GUID N, gateway ID, mission ID, boot GUID N, elapsed ms, RTT ms, node code, channel code, sourceRecordKey, decimal G29 invariant, MeasuredAt UTC với 6 chữ số microsecond và `Z`.
- C# và Python cùng kiểm tra 6 vector độc lập trong `tests/fixtures/offline-proof-vectors.json`, gồm GUID, số nhỏ/exponent, zero, Unicode, dấu phân cách và timestamp. Python từ chối số không biểu diễn đúng giới hạn decimal/API thay vì âm thầm làm tròn proof.

Đây là evidence phần mềm, không phải hardware attestation. RTT do gateway khai báo; không thể chứng minh đồng hồ sensor hoặc máy gateway bị xâm nhập là đúng. Thu hồi xảy ra trong lúc mất WAN chỉ được biết khi refresh hoặc khi Backend kiểm tra upload.

## Lưu trữ và xử lý lỗi

SQLite migration `003_offline_collection.sql` nâng `user_version` lên 3, thêm `offline_grants` và `measurement_evidence`; không đổi dữ liệu hoặc batch cũ. Linux dùng directory 0700 và DB/WAL/SHM 0600. Backup chứa key/token phải được bảo vệ tương tự DB, không gửi nguyên file vào chat/log.

```text
ESP LittleFS → raw measurement + frozen evidence trong cùng SQLite transaction
             → COMMIT → ACK ESP
             → persistent outbox → từng outcome Backend → delivery complete
```

Mất ACK: ESP gửi lại record cũ, Pi giữ payload, mission, thời gian và proof của lần commit đầu. Mất nguồn trước commit: raw và evidence cùng rollback, chưa ACK. Mất WAN/restart: giữ nguyên batchKey/body. Chỉ ACCEPTED/DUPLICATE đúng identity được coi là giao thành công; REJECTED/missing/partial outcome không xóa record hoặc ký lại. HTTP 200 không đủ để hoàn tất batch.

Record chưa đồng bộ thời gian, timestamp tương lai so với anchor, null/error point dùng unresolved raw payload. Không tạo thời gian giả hoặc numeric proof cho chúng. Unresolved API hiện vẫn có thể yêu cầu quyền online tại lúc gửi; nếu bị từ chối, giữ nguyên để đối soát. Offline mode không gọi `/time/sync` của sensor từ wall clock Pi.

Backend chấp nhận retry batch legacy trước khi DTO có `OfflineEvidence` chỉ khi hash của **đúng serialization cũ** khớp, request không có evidence hoặc serial mới. Không đổi hash đã lưu và không bỏ kiểm tra thay đổi giá trị/identity/thứ tự.

## Kiểm thử trên máy phát triển và mặt đất

Từ gốc checkout:

```bash
python -m pytest -q
python -m pytest -q tests/backend/test_offline.py tests/storage/test_storage.py
python -m gateway.main simulate
```

Full simulation giữ chế độ mặc định online, xác nhận zero consume và queue nguyên vẹn. Suite offline riêng dùng mock clock, Backend và Sensor HTTP: grant, mất WAN/ACK, restart khác boot, expiry, revoke, serial sai, partial reject, rollback và scope boundary. Backend chạy API tests với PostgreSQL cô lập; vector C# kiểm tra cùng bytes proof. Không cần drone cất cánh.

Trước triển khai Pi: dừng service, backup SQLite bằng cơ chế Store backup, bảo vệ file backup; cập nhật checkout và cài package vào venv, giữ file môi trường riêng. Khởi động với offline flag **false**, xem `journalctl -u gateway.service -f` theo [deployment](../deployment/deployment.md). Lần mở DB tự chạy migration additive; không downgrade binary schema2 trên DB schema3. Nếu cần rollback dùng bản backup trước nâng cấp sau khi đối soát mọi bản ghi phát sinh, không xóa queue mới.

Khi có Backend test và readiness thật hợp lệ: cấp identity riêng, owner duyệt lịch, bật flag, xác minh grant không lộ secret; ngắt riêng WAN (giữ LAN Sensor), thu và kiểm tra commit trước ACK; bật WAN và kiểm tra unique reading/outcomes. Restart service cùng boot và reboot Pi là hai ca riêng: reboot khi mất WAN phải chặn mẫu mới nhưng vẫn giữ outbox cũ. Kiểm tra scope hết hạn/thu hồi và đồng hồ ESP thực tế. Không tạo readiness giả hoặc sửa DB để chạy demo trên hệ thống thật.

Chưa kiểm chứng trên phần cứng: Linux boot/suspend/power-loss thực, độ chính xác clock/RTT, dung lượng LittleFS/SD, quyền file trên image triển khai, mạng LAN/WAN, throughput và cấp grant end-to-end có owner readiness thật. Camera/aircraft/UI thuộc phase khác.
