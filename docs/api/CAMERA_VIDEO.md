# Phase13 — CSI camera, device upload và phát video

## Trạng thái và phạm vi

Camera Rev1.3/OV5647 trên Pi4/OS Lite64, dùng camera stack `rpicam-vid`. Chỉ SOFTWARE VERIFIED bằng mock và MP4 fixture; chưa SSH, deploy, phát lệnh camera thật hoặc kiểm tra dây CSI/nguồn/driver. Không có Tello stream, livestream, aircraft controller hoặc quyền bay mới.

Giữ recorder/state SQLite và hàng đợi upload cũ. Provider mới gửi H264 qua pipe vào FFmpeg để tạo MP4; dùng process arguments, không shell. Local quota, SHA256, ffprobe và rename/fsync phải thành công trước FINALIZED. RECORDING/FINALIZING bị gián đoạn được QUARANTINED, không tự upload file dở dang.

## Cấu hình

```dotenv
CAMERA_ENABLED=false
CAMERA_EXECUTABLE=rpicam-vid
CAMERA_WIDTH=1280
CAMERA_HEIGHT=720
CAMERA_FPS=24
CAMERA_BITRATE=4000000
```

Tên JSON tương ứng viết thường. Width320–1920, height240–1080, FPS1–30, bitrate100000–10000000; đây là giới hạn phần mềm, không chứng minh Pi/camera đã chạy được mọi tổ hợp. Backend giới hạn mỗi clip100MiB (hoặc UavVideos:MaxBytes nhỏ hơn) và300giây. Profile mặc định1280×720@24,4Mbps cần đo thực tế. `media_contract_enabled` trong JSON mặc địnhfalse, chỉ bật sau khi Backend Phase13 đã migrate và kiểm thử staging. Không thêm JWT người dùng vào Pi.

`DRY_RUN` vẫn là cờ ngăn vận hành aircraft, không phải công tắc giả lập camera. Camera thực chỉ được mở khi `CAMERA_ENABLED=true` và operator gọi `record-video` có policy hợp lệ. Lệnh `simulate`/`dry-run` dùng mock như trước. Service không tự bắt đầu quay.

## Lệnh và quyền quay

```bash
python -m gateway.main --config /etc/pi-gateway/gateway.json camera-status
python -m gateway.main --config /etc/pi-gateway/gateway.json record-video 123 --seconds 10
```

`camera-status` chỉ chạy detection có timeout10s. `record-video` yêu cầu system time đã đồng bộ, lấy policy mới từ Backend, đối chiếu mission/gateway/service/planRevision, kiểm tra cửa sổ thời gian còn đủ 22s cho detection, dừng tiến trình và dự phòng. Cần mission READY/EXECUTING đã được tải bằng luồng hiện tại. Không sửa SQLite để thêm quyền. Camera phải bật rõ ràng; thiếu policy/WAN/camera/mismatch chặn trước recording. API policy không cấp quyền launch-ready/consume.

Lệnh record-video dùng process lock như service, vì vậy dừng service trước khi chạy. Trong lúc quay nó mở listener Sensor và chạy worker tick để thu/sync dữ liệu; timer riêng giới hạn thời gian quay ngay cả khi request WAN chậm. Kết thúc cần khởi động lại service để tiếp tục delivery. Capture process còn có timeout310s nếu parent bị gián đoạn; systemd control group phải dọn toàn bộ children khi unit kết thúc. Không dùng lệnh bench cũ để bỏ qua policy CSI.

Policy chỉ cấp cho yêu cầu **BOTH** đã xếp lịch, liên kết Mission cùng farm/zone/UAV/gateway và rental hiện hành. SENSOR không quay; VIDEO-only không có sensor Mission tiếp tục manual upload, không tự tạo target giả. Scope/rental hết hạn hoặc đã nghiệm thu không cho quay mới. Quay mặt đất không chứng minh nhiệm vụ bay đã hoàn thành; backend vẫn yêu cầu Mission COMPLETED trước khi xuất bản video.

## API transport

Headers mọi endpoint: `X-Gateway-Code`, `X-Api-Key`; chỉ origin HTTPS cấu hình (mock cho phép loopback HTTP). Envelope `success/data`. Không theo redirect/copy credentials tới host khác.

| Method / route | Dữ liệu / hành vi |
|---|---|
| GET `/api/device/missions/{missionId}/media/policy` | missionId,gatewayId,serviceId,planRevision,recordVideo,validFrom,validUntil,maxBytes,maxDurationSeconds |
| POST `/api/device/missions/{missionId}/media` | clientMediaId,serviceId,planRevision,contentType,startedAt,endedAt,durationSeconds,width,height,codec,totalBytes,sha256 |
| GET `/api/device/missions/{missionId}/media/{id}` | Đọc offset durable; chưa ghi thêm bytes trước khi reconcile response bị mất |
| PATCH `.../{id}/content` | Binary octet-stream; Upload-Offset và X-Chunk-SHA256; tối đa1MiB/chunk, Pi mặc định256KiB |
| POST `.../{id}/complete` | totalBytes,sha256; đủ bytes/checksum/MP4 H264 và Mission COMPLETED mới xuất bản |

Response session giữ `id,missionId,clientMediaId,sha256,totalBytes,uploadedBytes,uploadStatus`. UPLOADING không có video phát. UploadStatus=UPLOADED chỉ sau receipt commit. Mở lại GET để lấy offset sau lost ACK/restart; cùng key+manifest trả session cũ, khác manifest409. Wrong offset409 không ghi byte. Bad checksum/format400, wrong scope403, missing association404. Session/byte quotas409. Chưa hoàn thành Mission trả409 cho complete; Pi giữ queue và backoff, không tự thay status flight.

Backend lưu chunk/offset cùng transaction PostgreSQL, unique offset và unique(gateway,mission,clientMediaId); đã complete thì gọi lại không tạo thêm video. Tối đa4session/mỗi Mission và tổng số bytes khai báo của session còn pending không vượt MaxBytes. Không tự tạo session mới để né lỗi; các session dở/quá hạn cần Admin đối soát. Khi complete, file được ghép qua temp stream, kiểm tra SHA256/ffprobe và đưa vào private video storage hiện hữu; chunks được xóa chỉ trong transaction đã gắn receipt. Đồng thời manual upload/acceptance dùng cùng cơ chế khóa nghiệp vụ, không thay kết quả đã được nghiệm thu.

Device receipt lưu `uploadedByGatewayId`, `uploadedById=null`; không giả actor con người. Manual receipt cũ giữ userId. Hàng đợi Pi kiểm tra hash cả khi resume, giữ nguyên file nếu lỗi. 401/403/404/400/422 giữ HELD; lỗi mạng/409 backoff và reconcile cùng session. Không chuyển file cũ thiếu serviceId/planRevision sang upload được cấp quyền mới; giữ manual handoff.

## Cài trên Pi và systemd

Tham khảo [camera software chính thức](https://www.raspberrypi.com/documentation/accessories/camera-software.html). Cài camera tools/FFmpeg từ distro phù hợp image thực tế (`rpicam-apps`, `ffmpeg`), giữ camera auto-detection của OS và kiểm tra `rpicam-vid --list-cameras` khi service đã dừng. Không dùng camera legacy `raspivid` hoặc giả camera đang có vì executable tồn tại.

1. Backup SQLite/video, dừng service, cài wheel đã review, giữ `.env` và API key riêng. Không đổi DB/outbox theo môi trường mới.
2. Tài khoản `pi-gateway` cần quyền các camera node. [camera.conf.example](../../systemd/camera.conf.example) là drop-in mẫu, phải đối chiếu `/dev/media*`, `/dev/video*`, `/dev/vchiq`, dma_heap và groupvideo/render trên image thật. Không bật PrivateDevices=false cho image chưa cấu hình DevicePolicy/DeviceAllow. Không xóa drop-in GPS nếu đang dùng UART.
3. Lệnh record-video nên chạy bằng one-shot unit cùng User/EnvironmentFile/WorkingDirectory/StateDirectory/ReadWritePaths và sandbox với service; thay ExecStart thành lệnh record-video cụ thể, bỏ Restart=on-failure cho capture. Giữ KillMode=control-group mặc định, timeoutstop30s; không chạy capture trong unit service tự restart để tránh quay lặp.
4. Xem `journalctl -u gateway.service -f` hoặc log của capture unit. Không in env/token. Kiểm tra status video và file đã FINALIZED; không phát QUARANTINED/partial.
5. Backend chạy migration additive DeviceMediaUploads trên staging trước khi bật upload. Chưa migrate DB ứng dụng trong phase này. Backup PostgreSQL và private video root cùng nhau; rollback cần đối soát device receipt, không chuyển actor sang user giả.

## Demo / kiểm tra mặt đất

- Owner tạo BOTH service, Admin báo giá/xác nhận khoản thu/xếp lịch và gắn Mission theo workflow hiện có. Download Mission qua gateway credential riêng. Không dùng database production hoặc sửa trạng thái trực tiếp để demo thật.
- Trong cửa sổ được cấp quyền, camera-status rồi record-video10s. Xác minh đường Sensor/Backend vẫn hoạt động; không gọi aircraft. MP4 local phải hash/probe được, lỗi camera không đánh dấu sensor delivery thất bại.
- Ngắt riêng WAN lúc upload, giữ SD và LAN; nối lại, GET offset và upload tiếp. So SHA256 với Backend. Gửi lại manifest/complete phải một receipt. Kiểm tra file mất/đổi hash bị QUARANTINED.
- Việc Mission COMPLETED phải do quy trình vận hành hợp lệ; mô phỏng/API fixture trong automated tests thay thế chuyến bay thật. Khi chưa completed, upload có thể giữ bytes nhưng không xuất bản.
- Owner mở chi tiết UAV Services trên web, nhận playback token ngắn hạn, tua video. Người farm khác không lấy token; token cũ bị từ chối nếu quyền xem bị thu hồi. Phát video thật trên browser cần môi trường deploy, không suy từ mock camera.
- Mất nguồn khi RECORDING/FINALIZING → QUARANTINED; giữ file để đối soát. Mất nguồn sau FINALIZED → uploader resume. Kiểm tra dung lượng SD, process cleanup, latency, thermal/throttling và bộ nhớ trên Pi thật trước bật dài hơn.

## Giới hạn vận hành

Chưa có automated video-only device upload, livestream, camera flight orchestration hoặc offline recording authority. CSI/sensor hình ảnh thực tế, OS device permissions và hiệu năng chưa HARDWARE VERIFIED. File server có thể thành private orphan nếu tiến trình chết giữa SaveAsync và DB commit; không tự xóa khi commit không rõ vì có thể đã có receipt. Đối soát StorageKey với DB/backup trước cleanup. Session/chunk tồn tại cho đến complete hoặc Admin đối soát; cần theo dõi PostgreSQL dung lượng. Verification hiện dùng khóa reservation/service như luồng có sẵn, nên clip lớn/ffprobe chậm có thể giữ khóa nghiệp vụ đến timeout; cần đo tải thật trước tăng limits.
