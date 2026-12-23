# Raspberry Pi sensor gateway

Ground gateway for GFA26SE110, branch `pi`, with code at the repository root. The current hardware target is Raspberry Pi 4 Model B 4 GB running Raspberry Pi OS Lite 64-bit. Runtime uses Python 3.11+, SQLite WAL and bounded HTTP/UDP from the standard library.

**Current scope: Phase 2 Ground Collection missions plus IoT roadmap Phase13 CSI capture/device video, provisioning, dynamic measurements and opt-in offline grants.** DJI Tello SDK, flight correction, route execution and video stream control remain removed. No replacement aircraft controller exists. Flight commands return `AIRCRAFT_CONTROLLER_NOT_CONFIGURED`; neither configuration flags nor an approved Backend plan enable flight. Optional CSI recording uses an explicit ground command and fresh Backend policy; real camera hardware is not yet verified.

Manifest synchronization is disabled by default. [Driver catalog setup and recovery](docs/api/driver-catalog.md) explains authenticated discovery, explicit source mapping and durable retry. Reports never publish trusted releases or authorize sensor collection. Existing installation catalog identifiers are retained.

[Collection targets](docs/api/COLLECTION_TARGETS.md) adds mandatory online authorization before collection and mission preparation. Set the explicit Sensor Gateway mapping and WAN configuration. During WAN loss, registration and existing pending data remain available; new operational collection is blocked. Cached targets do not grant offline permission.

## Two Wi-Fi adapters

The network examples use `full_online`. Connect `wlan0` to the uplink using NetworkManager. `WAN_IP=auto` reads its current IPv4 before each Backend request. The dedicated `wlan1` AP serves ESP8266 nodes at `192.168.4.1/24`. Use separate subnets. Follow the [two-adapter setup and checks](docs/deployment/deployment.md#two-adapter-setup) before starting the service. Existing private environment variables override the JSON example.

## Local verification

[Secure provisioning](docs/api/PROVISIONING_PROTOCOL.md) describes the opt-in relay, signed ESP configuration/ACK, durable retry and separate credential rotation. Existing v1 measurement/channel mappings remain fixed; unsupported desired configurations return an error instead of being reported applied.

```sh
python -m venv .venv
# Linux: .venv/bin/python; Windows: .venv/Scripts/python.exe
python -m pip install -e '.[test]'
python -m pytest -q
python -m gateway.main simulate
python -m gateway.main dry-run
```

Use the venv interpreter for all commands. The demonstrations need no credentials: ephemeral loopback HTTP, mock ESP8266/Backend and temporary SQLite exercise registration, authenticated ground collection, save-before-ACK, WAN outage, immutable batch retry after database reopen and explicit cancellation of a downloaded plan. They do not execute a mission, generate aircraft telemetry or simulate successful flight. Mock Backend acceptance is not proof of compatibility with operational authorization on a deployed Backend.

## Commands

| Command | Current behavior |
|---|---|
| `simulate`, `dry-run` | Ground-only loopback demo; no physical network/device |
| `service` | Sensor registration/collection, heartbeat, plan download, opt-in ground mission execution and durable delivery; no aircraft launch |
| `bench` | Reports controller unavailable without opening an aircraft connection |
| `diagnose` | Checks configured sensor/WAN address, route, AP capability and Backend heartbeat; flight always blocked |
| `gps-status` | Optional receiver position/quality; no aircraft control |
| `status`, `backup /absolute/new.db` | Inspect state or make a consistent SQLite backup |
| `cancel ID --reason TEXT` | Cancel an unconsumed local plan; service sends its persisted result |
| `retry-held ID` | Retry the original held request after fixing its cause |
| `flight ID --confirm 'FLY ID'` | Exit 2 with controller-not-configured before opening Runtime |
| `reconcile ID --confirm 'LANDED ID'` | Retained recovery contract; unavailable controller cannot prove landing, so recovery stays blocked |

Physical ground commands take `--config /etc/pi-gateway/gateway.json` before the command. Stop service before commands sharing its exclusive process lock. Keep `DRY_RUN=true`, `GROUND_TEST_MODE=true` and `media_contract_enabled=false`. `bench --video-mission ID` requires `recordVideo=true` but currently fails with `VIDEO_SOURCE_NOT_CONFIGURED`; there is no CLI capture source.

## Preserved data contracts

- Sensor identity/token/farm/zone checks and SQLite commit before ACK remain unchanged.
- Background samples retain `missionId=null`; explicitly authorized `GROUND_COLLECTION` samples carry their real mission ID. Both retain original measurement identity/time/payload and unresolved time handling.
- Persisted outbox bodies/batch keys remain immutable; each returned identity/index is checked. Rejected data is retained.
- Mission download/revision, launch approval/consume protocol and recovery journal remain; production readiness/consume cannot proceed without a controller. Existing uncertain launch/flight intent is never cleared automatically.
- Pending telemetry/result delivery and video metadata/files/upload sessions remain readable. Additive SQLite migration004 records ground attempt intent; migrations001–003 are unchanged.
- GPS UART and authenticated ESP32 UDP input remain optional, with three-second local GPS logs. They no longer drive aircraft correction.

## Ground Collection missions

Set `ground_collection_enabled: true` (or `GROUND_COLLECTION_ENABLED=true`) only
with an online network profile, current Backend credentials and explicit trusted
ESP8266 mappings. The default remains false. `uav_id` may be null in this mode;
keep `GROUND_TEST_MODE=true`, `DRY_RUN=true`, and offline collection disabled.
These safety flags block aircraft control, not real authorized sensor reads.

The service downloads `GROUND_COLLECTION` plans, acknowledges their revision,
starts through `/ground/start` inside the scheduled window, collects only mission
targets, and completes only after data and attempt ACKs. It resumes ground work
after restart without aircraft recovery. Existing UAV plans remain blocked by
`AIRCRAFT_CONTROLLER_NOT_CONFIGURED`. See [Ground mission contract and deployment
checklist](docs/api/GROUND_COLLECTION.md) for outcomes, recovery and limitations.

## Documentation

- [CSI camera, device upload, deployment and ground verification (Phase13)](docs/api/CAMERA_VIDEO.md). `CAMERA_ENABLED=false` and `media_contract_enabled=false` by default; explicit `camera-status` / `record-video` commands require configured hardware and fresh Backend policy. Service never starts capture or flight by itself.

- [Architecture](docs/architecture/architecture.md) and [safety/recovery](docs/hardware/flight-safety.md)
- [Deployment, configuration and systemd](docs/deployment/deployment.md)
- [GPS receiver](docs/hardware/gps.md) and [UDP wire protocol](docs/api/gps-udp-protocol.md)
- [Sensor contract](docs/api/sensor-contract.md) and [Backend integration](docs/api/backend-integration.md)
- [Compatibility](docs/architecture/compatibility.md) and [video storage/proposed API](docs/api/video-contract.md)
- [Verification](docs/testing/verification.md) and [ground hardware checklist](docs/hardware/hardware-checklist.md)

Earlier handoff reports are preserved with historical banners. Workspace-wide roadmap/progress lives at `D:/Learning/SEP/docs/development/IOT_IMPLEMENTATION_PROGRESS.md`; Phase 1 historical report is `D:/Learning/SEP/docs/development/IOT_PHASE_1_REPORT.md`. Current [Phase 2 refactor report](docs/development/PI_REFACTOR_REPORT.md) and [feature map](docs/architecture/FEATURE_MAP.md) describe the source layout. Backend/Frontend/ESP branches were not edited in this phase.

## Find code by feature

```text
gateway/
  main.py                    # unchanged CLI/module entrypoint
  core/                      # configuration and worker runtime
  backend/                   # device API client, sync/result/telemetry delivery
  sensors/                   # registration, trusted identity, collection and ACK
  missions/                  # validation, lifecycle, durable recovery
  aircraft/                  # explicit unavailable controller boundary
  navigation/                # GPS parser, math and authenticated UDP input
  network/                   # bounded HTTP and Linux route/AP diagnostics
  storage/                   # SQLite WAL and additive SQL migrations
  video/                     # existing media storage/probing/upload queue
mocks/                       # loopback sensor/Backend/GPS/media fixtures
tests/                       # feature suites, helpers, integration and shared fixtures
docs/                        # architecture, api, hardware, deployment, testing, development
```

Use [FEATURE_MAP](docs/architecture/FEATURE_MAP.md) for exact file/test paths. Implementations use explicit feature-module imports; package exports retain common imports such as `from gateway.storage import Store`. Module paths `gateway.config`, `gateway.gps`, `gateway.gps_udp` and `gateway.http` have moved; local scripts must use their mapped locations. There are no sys.modules aliases or parallel legacy implementation files. Config names, CLI/systemd entrypoint, database runtime path and HTTP contracts are unchanged.

Phase11 supports mixed v1/v2 sensor records with current channel/physical-instance authorization and immutable sync batches. See [Dynamic measurements](docs/api/DYNAMIC_MEASUREMENTS.md). Enabling v2 is an explicit firmware1.3.0 configuration choice; it does not grant collection rights.

Phase12 adds opt-in [offline collection with boot-bound grants](docs/api/OFFLINE_COLLECTION.md), frozen evidence and SQLite schema3. Default online behavior remains. Existing migrations001/002 are preserved; migration003 adds grant/evidence storage. A grant never grants flight permission, and real issuance still needs Backend-approved readiness unavailable from the current aircraft boundary.

Run the full test suite from the repository root. A feature can be checked alone, e.g. `python -m pytest tests/navigation -q`. Build a distributable wheel using `python -m pip wheel . --no-deps --wheel-dir dist`. When updating an existing checkout, keep a backup of generated build artifacts outside the project before rebuilding so stale pre-refactor modules cannot enter the wheel. Do not copy a working `.env`, database or venv into a package.


## One-click ESP8266 setup publication

An operator may explicitly publish an installed ESP8266's existing trusted credentials for Administrator Copy on SmartFarm. This is not key generation or rotation. Enable signed provisioning, configure boardType=ESP8266 and the correct sourceGatewayId/farmId/zoneId/token environment variable/separate provisioning secret in trusted_nodes. The node must already be authorized in Backend collection-targets; bootstrap does not bypass installation or entitlement.

Provide `ESP_SETUP_GATEWAY_SSID` and `ESP_SETUP_GATEWAY_PASSWORD` in the protected process environment from the **actual** sensor AP profile. The command does not read NetworkManager automatically or infer sample passwords. Use the same protected environment used by the service; do not put secrets in command arguments, Git or shell history. Gateway URL is `http://` plus configured sensor_ip, where registration listens on port 80.

```sh
python -m gateway.main --config /etc/pi-gateway/gateway.json publish-setup DEVICE_CODE
```

The command checks trusted identity against authenticated GET collection-targets, then PUTs `/api/device/gateways/{id}/sensor-bootstrap/{sourceGatewayId}` using the existing gateway API key over HTTPS. Backend must configure DeviceBootstrap__Directory and persistent Data Protection keys. A generic failure prints no payload/secrets; inspect configuration and scope without enabling HTTP-body logging. A successful response means Backend stored the export, not that ESP hardware is connected. It never modifies trusted_nodes, SQLite, outbox, registration, signed provisioning or ACK.

Publish again before setup and after changing AP credentials/token/signing key. Backend rejects exports older than 24 hours, but cannot detect an out-of-band credential rotation immediately; coordinate rotation explicitly. Administrator opens the installed Sensor Node, Copy configuration; technician pastes into ESP Quick Setup, previews and saves. No GPIO/driver config is included. Validate registration, signed provisioning ACK and actual measurements separately. Hardware end-to-end remains unverified.

### Installation setup before acceptance
For an assigned technician's active installation job, explicitly use:
```sh
python -m gateway.main --config /etc/pi-gateway/gateway.json publish-setup DEVICE_CODE --job-id JOB_ID
```
Keep the same trusted-node configuration and real ESP_SETUP_GATEWAY_SSID / ESP_SETUP_GATEWAY_PASSWORD. Save the installation cluster mapping and confirmed position on SmartFarm first. This mode checks authenticated installation bootstrap-targets and publishes to the installation-jobs scope, rather than operational collection-targets. It never falls back between scopes. Backend checks job, stock serial, Node, Farm/Zone, Pi and the current configuration. The JSON schema, registration, signed provisioning and collection/ACK are unchanged. A setup authorization does not authorize operational collection or activate rental devices. A retained serial belonging to another job is not eligible for this export. Re-publish with the job ID if the prior export was operational, expired or the mapping changed. The assigned technician then copies from the installation device card. Device hardware and real installation HTTP integration remain unverified.

### Managed installation enrollment (opt-in)
Set MANAGED_SETUP_ENABLED=true with PROVISIONING_ENABLED=true and DRIVER_CATALOG_ENABLED=true. Configure the existing gateway API key, HTTPS Backend, real ESP_SETUP_GATEWAY_SSID/ESP_SETUP_GATEWAY_PASSWORD and protected data_dir once. Runtime polls installation-setup-targets every 30 seconds, keeps manual nodes intact, atomically persists per-node managed credentials to managed-setup.json (0600 on Linux) before publishing, and reconciles saved intent after actual capability reporting. Never commit this file; Windows lab runs require appropriate directory ACLs. A restart requires online authorization before managed registration; 60-second leases fail closed during outages. Operational collection still needs collection-targets. Old identities or unknown existing keys require explicit recovery, not rotation. Existing publish-setup is retained for manual nodes. New ESPs learn their credentials only through authenticated-scoped human Copy/Quick Setup. Enrollment does not start a test. The separate MF01 installation worker below is opt-in. Full installation hardware verification and detailed enrollment error reporting to web remain outstanding. See ../BackEnd/docs/DEVICE_SETUP_WORKFLOW.md.

## MF01 installation ground test (Backend 2.1 Testing only)

Use an isolated online lab Pi with the same gateway identity and protected data directory throughout the session. Apply both Backend test migrations in a disposable environment. The paired implementation is on feature/mf01-rental-workflow with the local Stage 2 and 2.1 changes. This is a pre-acceptance test, separate from operational Ground Collection. See [the protocol and hardware checklist](docs/api/installation-ground-test.md).

Keep the real WAN/sensor interface settings, trusted credentials, HTTPS origin and gateway identity in your existing configuration. The examples use full_online with installation testing disabled. For an unmounted Pi set `uav_id` to `null` and enable the flags below. For a fresh managed installation replace the placeholder SENSOR-001 entry with `"trusted_nodes": []` and set `MANAGED_SETUP_ENABLED=true`. Preserve real manual entries and previously enrolled nodes.

```dotenv
INSTALLATION_GROUND_TEST_ENABLED=true
DRIVER_CATALOG_ENABLED=true
PROVISIONING_ENABLED=true
GROUND_COLLECTION_ENABLED=false
OFFLINE_COLLECTION_ENABLED=false
GROUND_TEST_MODE=true
DRY_RUN=true
```

Use MANAGED_SETUP_ENABLED=true for managed enrollment or configure matching trusted nodes manually. Start the existing service using `pi-gateway --config /etc/pi-gateway/gateway.json service`. The installation flag defaults to false. When true the service schedules heartbeat, setup, catalog, signed provisioning and installation tests only. Existing mission, telemetry, video and operational outboxes are retained but their delivery is paused. Finish outstanding missions before switching modes. Review `pi-gateway --config /etc/pi-gateway/gateway.json status` and reconcile the session before turning the flag off. Do not run concurrent collectors or clear a queue to make a test pass.

SQLite migration 006 retains installation requests, delivery attempts and per-record receipts separately from operational sync. Back up the database before upgrading. Check `installation_outbox` in `status` and follow the [reconciliation and held-request procedure](docs/api/installation-ground-test.md#operator-checks) before retrying an open session.

## Tái cấp phát ESP8266 đã được Pi quản lý

Giữ nguyên gateway ID, API key, managed-setup.json, SQLite và mạng Wi-Fi của Pi. Bật managed_setup_enabled, provisioning_enabled và driver_catalog_enabled. Sau khi kho duyệt và KTV lưu thiết lập mới, Pi chỉ nhận chuyển đúng thiết bị có previousEnrollment khớp trên HTTPS. Hai địa chỉ đăng ký tạm không cấp quyền thu thập. Pi xác minh cấu hình có chữ ký sau khi ESP khởi động lại rồi mới thay bản ghi managed. Khi mất phản hồi, Pi có thể tính lại khóa ESP từ phạm vi chuyển và khóa cũ. Bản ghi SQLite cũ không đổi mã hoặc chuyển Farm.

Cần cập nhật dịch vụ và firmware hỗ trợ /api/node/rebind trước lần chuyển đầu tiên. Thiết bị khai báo thủ công hoặc mất trạng thái managed cần bảo trì riêng. Khi khóa đã lộ, xử lý sự cố và cấp lại khóa riêng trước khi đưa vào sử dụng.

## Ghép nối Pi lần đầu, không nhập API Key

**Pi đã hoạt động** tiếp tục dùng GATEWAY_API_KEY và gateway_id, gateway_code hiện có. Không xóa khóa, SQLite hay managed-setup.json. Tái cấp phát sang Farm khác vẫn dùng đúng khóa.

**Chuẩn bị image mới một lần**

- Cài dịch vụ gateway.service hiện hành, kết nối Internet, đồng bộ giờ và cài CA cho Backend HTTPS. Chọn cấu hình mẫu config/gateway.pairing.example.json làm /etc/pi-gateway/gateway.json. Thay backend_url bằng origin HTTPS tin cậy. Tệp tải từ web không có quyền đổi origin. Dùng thẻ sạch, không sao chép /var/lib/pi-gateway từ máy đã chạy.
- Mẫu dùng wlan1 cho Internet (WAN_IP=auto), wlan0 cho AP cảm biến. Kiểm tra tên interface thực tế. Cấu hình /etc/pi-gateway/gateway.env riêng với GATEWAY_API_KEY trống, thông tin AP thực và các cờ như trong mẫu. Biến môi trường có ưu tiên cao hơn JSON. Không dùng nguyên .env.example nếu chưa chỉnh WAN_INTERFACE, SENSOR_INTERFACE, DRIVER_CATALOG_ENABLED, PROVISIONING_ENABLED, MANAGED_SETUP_ENABLED và INSTALLATION_GROUND_TEST_ENABLED tương ứng.
- Mẫu ghép nối bật \`auto_discovery_enabled\` và giữ \`pairing_file\` làm đường dẫn dự phòng. Các cấu hình không khai báo cờ vẫn dùng cách cũ. Dịch vụ cần đọc được \`/proc/device-tree/serial-number\` và \`/proc/device-tree/model\`. Chỉ dùng mẫu cho Pi chưa có ID, chưa có khóa, không có SQLite hoặc dữ liệu cài đặt cũ.
- Trong lúc chuẩn bị image Raspberry Pi OS, sau khi tạo tài khoản và nhóm pi-gateway, chạy từ thư mục mã nguồn trên image. Cài phụ thuộc vào đúng môi trường Python của dịch vụ và cấp quyền hạn chế cho đèn hoạt động.

\`\`\`sh
sudo /opt/pi-gateway/venv/bin/python -m pip install '.[discovery]'
sudo install -m 0644 systemd/80-smartfarm-identify.rules /etc/udev/rules.d/
sudo install -m 0644 systemd/gateway.service /etc/systemd/system/
sudo systemctl daemon-reload
sudo systemctl enable gateway.service
\`\`\`

- Chụp image **trước khi khởi động dịch vụ lần đầu**. Thư mục \`/var/lib/pi-gateway\` phải trống. Không đóng gói vé, khóa API, định danh hệ điều hành đã khởi tạo, khóa SSH máy chủ hay thông tin node của máy mẫu. Không dùng chung khóa thiết bị cho cả lô. Cấu hình WAN và chính sách mạng AP vẫn cần chuẩn bị trước. Discovery không tự cấp Internet. Quy tắc udev có hiệu lực khi thiết bị LED xuất hiện lúc khởi động. Kiểm tra ACT/led0 đúng là đèn hoạt động của model sử dụng. Không cấp quyền GPIO, đèn nguồn hay chạy gateway dưới quyền root.

**Ghép tự động từ image chung**

1. Bật Pi có kết nối đến Backend. Mỗi thẻ sạch tự tạo khóa P-256 và bằng chứng riêng trong \`pi-discovery.json\` quyền 0600. Pi ký yêu cầu qua HTTPS mỗi 10–14 giây trong lúc chờ. Không chép tệp từ web. Mỗi Pi phải dùng cùng Backend mà Admin đang truy cập.
2. Admin mở Bộ thu dữ liệu → Ghép nối Raspberry Pi. Chọn bộ thu đã đăng ký từ kho và chưa từng cấp khóa. Trong Pi mới phát hiện, chọn Nhận diện bằng đèn ACT. Đối chiếu bo thật, đếm bốn nhóm nháy cách nhau bằng khoảng nghỉ. Ví dụ nháy một, ba, hai, bốn lần thì nhập 1324. Dùng số quan sát được trên bo cần ghép. Chỉ xác nhận trong hai phút sau khi Pi báo đã nháy xong. Mã sai yêu cầu nhận diện lại.
3. Pi nhận khóa qua phiên giao khóa hiện hành, lưu bền vững trước khi xác nhận. Admin kiểm tra heartbeat sau khi kết nối. Không cần chép tệp hay nhập khóa khi chuyển Farm. Trạng thái đã ghép có ưu tiên hơn tệp trên phân vùng boot. Khi bị hủy hoặc hết hạn, dịch vụ khởi động lại với cùng định danh sau khi máy chủ từ chối phiên. Nếu mất kết nối, Pi giữ trạng thái chờ.
4. Nếu không thấy Pi, kiểm tra giờ, chứng chỉ HTTPS, đường WAN và quyền đọc thông tin bo. Nếu không dùng được ACT, có thể dùng tệp dự phòng bên dưới. Trên Pi chưa ghép, tệp có sẵn khi khởi động sẽ được kiểm tra trước Auto Discovery. Tệp sai hoặc hỏng cần được xử lý, dịch vụ không tự bỏ qua.

**Ghép bằng tệp dự phòng**

1. Admin đăng ký bộ thu theo sê-ri kho. Trong Bộ thu dữ liệu → Ghép nối Raspberry Pi chọn đúng thiết bị, tải smartfarm-pairing.json và chép vào gốc phân vùng boot. Giữ nguyên tên, không thêm hậu tố tải trùng. Vé có hạn một giờ. Giữ kín tệp và xóa bản tải về sau khi đã chép.
2. Bật Pi. Khi thấy Chờ xác nhận, kiểm tra đúng thẻ, sê-ri kho và số bo mạch Pi báo. Không duyệt thiết bị lạ. Bấm Xác nhận ghép nối. Pi có 5 phút để nhận và xác nhận khóa qua HTTPS.
3. Kiểm tra thời điểm dùng khóa gần nhất và heartbeat trên web. Sau khi ghép, Pi đọc pi-pairing-state.json trong data_dir, không cần thẻ chứa vé mới, QR hoặc SSH. Tệp trạng thái có quyền 0600, chứa khóa thật, không đưa vào Git, log hoặc ảnh hệ điều hành dùng chung.

Nếu màn hình báo hết hạn hoặc đã hủy, chuẩn bị tệp mới cho đúng bộ thu, thay tệp cũ khi Pi đã tắt và bật lại. Mất mạng tạm thời không cần cấp khóa khác. Pi từ chối dùng trạng thái trên bo khác hoặc máy chủ khác. Đây là ghép nối lần đầu, không phải cơ chế khôi phục khóa bị thu hồi. Dữ liệu ghép nối chưa cho phép thu thập hoặc điều khiển UAV.

**Ghép lại sau khi cài hệ điều hành hoặc thay thẻ nhớ**

Nếu bộ thu đã có lịch sử cấp khóa, dùng image sạch có Auto Discovery và đèn ACT, không chép vé ghép lần đầu. Admin chọn đúng bộ thu trong kho, chọn **Ghép nối lại Raspberry Pi** và xác nhận bốn nhóm nháy trên cùng bo. Pi dùng giao thức hiện tại. Khóa cũ còn hoạt động được thay khi Backend nhận xác nhận lưu khóa mới. Không xóa trạng thái Pi đang hoạt động chỉ để chuyển Farm. Ghép lại không khôi phục dữ liệu SQLite hoặc khóa ESP đã bị xóa.

## Ghép ESP8266 không dây theo yêu cầu MF01

Tính năng mặc định tắt. Cài trên image Pi một lần trong lúc bảo trì. KTV sau đó chỉ cần dùng web và nút FLASH của ESP. Pi đã ghép Backend qua HTTPS. Giữ nguyên khóa Pi và mật khẩu AP đang hoạt động. Cần chip hỗ trợ AP + client đồng kênh, NetworkManager, iw, iproute2, nftables và udev. Kiểm tra wlan0 đang phát mạng cảm biến 2,4 GHz ở kênh 6, wlan1 ra Internet, không trùng mạng 192.168.8.0/24. Không đổi interface đang giữ SSH. Ví dụ mặc định của dự án dùng thứ tự WLAN khác.

Cài từ bản source đã rà soát, với tài khoản hệ thống pi-gateway hiện có. Thư mục chứa helper và các file dịch vụ phải do root quản lý. Chỉ chạy trong cửa sổ bảo trì hoặc khi chuẩn bị image.

```sh
sudo /opt/pi-gateway/venv/bin/python -m pip install '.[discovery]'
sudo install -D -o root -g root -m 0755 scripts/esp-radio.py /usr/local/libexec/smartfarm-esp-radio.py
sudo install -D -m 0644 systemd/90-smartfarm-radio.conf /etc/NetworkManager/conf.d/90-smartfarm-radio.conf
sudo install -m 0644 systemd/smartfarm-radio.socket systemd/smartfarm-radio@.service /etc/systemd/system/
sudo systemctl daemon-reload
sudo nmcli general reload conf
sudo systemctl enable --now smartfarm-radio.socket
```

Trong /etc/pi-gateway/gateway.env giữ các giá trị thật của ESP_SETUP_GATEWAY_SSID và ESP_SETUP_GATEWAY_PASSWORD. Dùng cấu hình sau khi phần cứng và đấu mạng đã đúng. Với Pi chưa gắn UAV dùng profile kiểm thử lắp đặt đã hướng dẫn ở trên. Cài source mới tại WorkingDirectory của gateway.service trước khi khởi động lại dịch vụ trong lúc bảo trì.

```env
NETWORK_PROFILE=full_online
SENSOR_INTERFACE=wlan0
WAN_INTERFACE=wlan1
WAN_IP=auto
DRIVER_CATALOG_ENABLED=true
PROVISIONING_ENABLED=true
MANAGED_SETUP_ENABLED=true
ESP_WIRELESS_PAIRING=true
```

Worker hỏi Backend mỗi 10 giây khi rảnh. Sau khi KTV bấm **Ghép nối ESP8266 không dây**, helper tạo sfesp0 trên cùng phy, giới hạn kênh 6, chỉ định tuyến 192.168.8.1/32 qua IP nguồn 192.168.8.2. nftables chặn chuyển tiếp và truy cập dịch vụ khác qua interface này. Helper tự gỡ interface và bảng riêng khi đóng socket. Không chạy gateway bằng root. Tránh ghép khi có tác vụ đang chạy. Worker chặn nếu thấy nhiệm vụ, trạng thái bay có thể đang hoạt động hoặc phiên kiểm thử chưa đóng.

Chọn Chip ID, so đèn trên ESP và bấm FLASH theo hướng dẫn web. Thông tin đăng nhập chỉ lấy từ managed setup đã lưu và được kiểm tra lại với Backend. Không có cấu hình hợp lệ, trùng Chip ID, khóa không còn hiệu lực hoặc hủy phiên thì không cấp cấu hình. Khi bắt đầu truyền, Pi lưu wireless-<sensorNodeId>.json trong data_dir riêng để ngăn gửi lại sau mất phản hồi. Nếu UNKNOWN_SAVE, kiểm tra đăng ký và trạng thái của chính board đó. Không xóa dấu hoặc gửi khóa cho board khác. Khi mất biên nhận cần người vận hành đối soát. Tắt ESP_WIRELESS_PAIRING để ngừng worker ở lần khởi động dịch vụ sau.

**Checklist phần cứng (UNVERIFIED)**. Dùng board mới, một mạng tách biệt và KTV thử nghiệm. Theo dõi kênh wlan0, SSH và default route wlan1 trước, trong, sau khi quét. Kiểm tra sai đèn, không bấm FLASH, hủy, mất WAN và mất phản hồi khi lưu. Kiểm tra sfesp0 và bảng nft tạm đã được gỡ, không có đường chuyển tiếp hoặc log khóa. Xác nhận đăng ký, capability, ACK đúng phiên bản, rồi chạy phiên kiểm thử mặt đất riêng và đối chiếu mẫu thật. Chưa xác nhận độ ổn định khi có client khác trên AP.

### Nhận một ESP8266 đã thu hồi từ Pi khác

Cần Backend có kho bootstrap được bảo vệ của lần cấp cũ và cấu hình ghép không dây ở Pi đích. Không cần Pi cũ trực tuyến. Chỉ khi Backend cấp requiresWirelessTransfer cho đúng nhiệm vụ, Pi đích chuẩn bị khóa ESP mới, công bố bootstrap, chuyển chứng minh từ ESP sau khi KTV so đèn và nhấn FLASH, rồi gửi giấy phép một lần trong gói mã hóa. Không nhập khóa từ Pi cũ. Nếu thiết bị quay lại Pi từng dùng trước đó, lưu riêng hồ sơ managed cũ của cùng Gateway tại retired-{gatewayId}-{nodeId}.json với quyền riêng tư, không đưa hồ sơ đó vào danh sách tin cậy. Không sửa SQLite, khóa API Pi hoặc các ESP khác. Nếu không xác định được lần lưu, giữ wireless-{nodeId}.json và đối soát trước khi xử lý. Không dùng thao tác ghép để cấp quyền vận hành.

## Báo cáo liên lạc ESP8266

Mỗi 30 giây, khi dịch vụ hoạt động, Pi gửi `POST /api/device/gateways/{gatewayId}/sensor-presence` theo lô tối đa 20 nút. Chỉ lấy ESP8266 có mã bộ thu nguồn, đúng phạm vi tin cậy còn hạn và đã xác thực trong 30 giây gần nhất. Đồng bộ giờ Pi trước khi kiểm tra. Không gửi token, IP hoặc mật khẩu. Không phát lại báo cáo cũ. Chức năng này không thay thế cấp quyền thu thập. Cập nhật Backend và migration trước Pi để tránh lỗi endpoint chưa tồn tại.
