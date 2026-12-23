# ESP8266 Sensor Node

## Two DHT11s and one soil sensor

Use the physical build and a signed schema-v2 installation configuration for three
distinct inventory serials. For example, assign DHT11 data to D1/GPIO5 and D2/GPIO4,
and the analog probe to A0. Each DHT11 needs its own data wire and two unique
channel codes. Use the same interval on all three drivers. Five points share one
record ID, time and configuration hash. The official manifest still lists two driver types.

Update the Pi worker before enabling direct installation tests. See the
[storage and signed test-read contract](docs/protocol/DYNAMIC_MEASUREMENTS.md).
Keep the existing partition. Do not erase flash, upload a filesystem image, or
downgrade readers while compact records are pending.

## Local Device Setup (current)

Use one physical firmware. A new board starts SmartFarm-Link on channel 6 for
[wireless enrollment via Pi](docs/deployment/LOCAL_DEVICE_SETUP.md#wireless-enrollment-via-pi).
The assigned technician compares the LED groups in SmartFarm and presses FLASH.
For the manual fallback, hold FLASH for five seconds after boot and use a phone at `http://192.168.4.1`, on `SmartFarm-Setup-{ChipID}`. Per the owner's updated
requirement this setup Wi-Fi is open, without a password. It expires after ten minutes
and closes after a successful save. Existing-device changes require the current
Device Secret; installed identity cannot be reassigned through this portal.

Follow [phone setup, flashing preparation, wiring and recovery](docs/deployment/LOCAL_DEVICE_SETUP.md).
Firmware no longer formats LittleFS automatically, including blank flash. Missing or
corrupt established settings preserve queue and sequence evidence and fail closed.
Settings live in `/device-settings.json`; signed sensor configuration stays separate
in `/node-config.json`. Historical implementation notes below do not override this flow.

Firmware for **UAV-Assisted IoT Platform for Farm Monitoring and Sensor Data Collection**.
The node samples sensors, stores measurements in LittleFS, joins the configured UAV_GATEWAY
AP (the Pi gateway in the current architecture) when available, and exposes records for collection. Only an authenticated exact-ID
ACK transitions a measurement out of PENDING. A GET, registration, timeout or lost
connection never ACKs data.

The `nodemcuv2` environment uses **DEMO_MODE=true**. The current default environment,
`nodemcuv2_physical`, uses physical sensors (currently DHT11).
Initial implementation verification is recorded in [verification evidence](docs/development/VERIFICATION.md).
The 2026-10-02 COM3 LittleFS fix and hardware checks are documented in
[LittleFS recovery](docs/deployment/LITTLEFS_RECOVERY.md). See the
[hardware acceptance procedures](docs/deployment/TESTING.md) for broader integration tests.

## Historical implementation checkpoints

[Secure configuration provisioning](docs/protocol/PROVISIONING_PROTOCOL.md) is available in firmware 1.2.0, disabled until a private provisioning key is installed. It preserves measurement identity and LittleFS queues; see [dynamic measurement v2](docs/protocol/DYNAMIC_MEASUREMENTS.md) for per-serial mappings.

| Phase | Implementation |
|---|---|
| 1 — Bootstrap + LittleFS | Pinned PlatformIO ESP8266 project, serial logger, configuration and ignored credentials, mount with blank-partition-only first-use initialization. |
| 2 — SensorManager + DEMO_MODE | Periodic sampling, simulated temperature/humidity/soil values, isolated DHT11 and analog input drivers, unavailable fields are null. |
| 3 — Persistent queue | Checksummed per-record files, atomic publication and ACK rename, persistent block-reserved sequences, bounded sorted index, reboot recovery and storage-full protection. |
| 4 — Local REST API | All five routes, device authentication, strict bounded JSON, oldest-first batches, idempotent exact-ID ACKs and real health data. |
| 5 — Gateway Wi-Fi | STA association/reconnect state machine; acquisition continues offline; credentials are not repeatedly written to SDK flash. |
| 6 — Registration | Real ESP32 headers/body, response validation, reconnect registration, retry/heartbeat and bounded HTTP transport. |
| 7 — Time integration | Gateway Unix time plus wrap-safe elapsed milliseconds, fractional remainder, unsynchronized zero timestamps, no direct NTP. |
| 8 — Reliability | Interrupted-write cleanup, missing/corrupt metadata fail-closed behavior, exhaustion protection, pre-allocation HTTP bounds, host fault tests, physical-mode build and final clean build. |

Every phase was built successfully before implementation continued to the next.
The master prompt was read completely before changes. ESP32 sources were inspected
before the API/Wi-Fi phases; [contract differences](docs/protocol/ESP32_CONTRACT.md) are recorded.

## Architecture and data safety

`main.cpp` only calls `NodeApp.begin()` and `NodeApp.update()`. NodeApp coordinates
SensorManager, MeasurementQueue, StorageManager, ApiServer, WiFiManager,
GatewayClient and TimeManager. Only StorageManager knows LittleFS. The same
measurement, queue, network, registration and ACK code serves both sensor modes. DeviceSettings loads identity first; SetupPortal runs only in a bounded setup window.

Persistent layout on the device:

```text
/identity                          device identity marker
/sequence0, /sequence1             checksummed reserved sequence high-water marks
/pending/0000000001.rec             checksum + immutable measurement JSON
/acked/0000000001.rec               same payload; directory denotes ACKED state
```

Each file begins with eight hexadecimal CRC32 digits and a newline, followed by
JSON. A new file is written to `.tmp`, flushed, closed, re-read and checked, then
atomically renamed. Pending records remain untouched during GET. An exact-ID ACK
renames that one file into `/acked`; maintenance removes one ACKED file per second,
then canonical uncommitted record `.tmp` files. The payload's original PENDING
field is immutable; the ACKED directory is the authoritative collected state.

Sequence identity is `DEVICE_CODE-sequence` with a uint32 sequence to match ESP32.
The node commits a reservation of 64 IDs before using any of them. Reboot skips the
unused portion: after record 1, a reboot normally starts at 65. This reduces sequence
metadata writes to one per 64 samples during continuous operation. Each sample still
needs its durable record write, each ACK one rename, and cleanup one deletion.
At uint32 exhaustion, new samples stop being stored rather than reusing IDs.

There are two metadata slots and an identity marker. Corrupt committed metadata,
missing established slots, invalid records or a changed DEVICE_CODE fail closed;
files are preserved for manual recovery. A low-space reserve allows metadata/ACK
operations. Full storage refuses new samples, logs the failure, and exposes
`STORAGE_FULL`; it never evicts PENDING records. Filesystem failures latch unhealthy
until reboot/recovery; they do not reboot the firmware automatically.

**Do not run uploadfs, erase flash, delete metadata or restore an old filesystem
backup on an established identity.** Those operations can erase pending data or
roll back historical IDs already stored at the gateway. If intentionally starting
fresh, provision a new deviceCode and matching gateway credential entry.

## Board and configuration

The current project target is NodeMCU ESP8266; the exact connected board and flash layout were not verified during this refactor. `nodemcuv2` is a **provisional compile target** for
NodeMCU 1.0 / ESP-12E with 4 MB flash and a 1 MB LittleFS partition. Confirm your
actual board and flash size before upload; adjust board and linker partition in
platformio.ini if necessary. This is not a claim that your hardware is NodeMCU.

Runtime identity and connection settings now come from the [Local Device Setup Portal](docs/deployment/LOCAL_DEVICE_SETUP.md). The following compile-time table describes the historical baseline; device identity, Gateway SSID/URL and credentials are no longer production defaults. Hardware, protocol bounds and timing constants remain in `include/Config.h`:

| Values | Default / action |
|---|---|
| DEVICE_CODE, NODE_ID, FARM_ID, ZONE_ID | SENSOR-001, 1, 1, 1. Set provisioned identity and farm/zone. Never change deviceCode over an existing queue. |
| FIRMWARE_VERSION, DEVICE_TYPE | 1.0.0, ESP8266_SENSOR; gateway metadata strings <=32 bytes. |
| DEMO_MODE | true. Physical environment overrides to false. |
| SENSOR_READ_INTERVAL_MS | 60000; use 5000 for temporary demo tests, minimum 2000. |
| GATEWAY_SSID, GATEWAY_BASE_URL | UAV_GATEWAY, http://192.168.4.1. Match the gateway. |
| GATEWAY_REGISTER_ENDPOINT, HTTP_PORT | /api/gateway/nodes/register, 80; match existing ESP32. |
| WIFI_RECONNECT_INTERVAL_MS / WIFI_CONNECT_TIMEOUT_MS | 15000 / 10000. |
| REGISTRATION_RETRY_INTERVAL_MS / REGISTRATION_HEARTBEAT_MS | 15000 / 20000; heartbeat must remain below ESP32's 30000ms node timeout. |
| HTTP_CONNECT_TIMEOUT_MS / HTTP_REQUEST_TIMEOUT_MS | 500 / 750. |
| HTTP_BODY_TIMEOUT_MS / HTTP_TOTAL_TIMEOUT_MS | 1000 / 2500; bounded synchronous registration, not fully asynchronous HTTP. |
| MAX_LOCAL_RECORDS / MAX_API_BATCH_SIZE | 512 / 10; actual usable capacity also depends on LittleFS free space. |
| MAX_API_BODY_BYTES / MAX_RECORD_BYTES | 1024 / 768; larger values require memory and gateway contract review. |
| MIN_FREE_STORAGE_BYTES / SEQUENCE_RESERVATION_SIZE | 16384 / 64. |
| REQUIRE_DEVICE_AUTH | true; matches the ESP32 client's node credentials. |
| REQUIRE_GATEWAY_AUTH / GATEWAY_CODE | false / GATEWAY-001. Leave disabled for current ESP32. |
| DHT_ENABLED / DHT_PIN | true / GPIO4 (NodeMCU D2). |
| SOIL_ENABLED / SOIL_DRY_ADC / SOIL_WET_ADC | true / 950 / 350 for local fallback. Signed settings take precedence. |
| SOIL_DISCONNECTED_LOW / HIGH | 2 / 1021; rail rejection is only a heuristic, not reliable unplug detection. |

Set disabled sensor flags to false for sensors not installed. Light, pH, water level
and battery fields remain null until real hardware/driver choices are made.

## Legacy credential headers

`include/Secrets.h` is ignored by Git. An empty local copy is provided; from a fresh
clone copy `include/Secrets.example.h` to `include/Secrets.h` without overwriting an
existing configured file. Builds also work without Secrets.h using empty defaults.

Provide these values inside namespace `Secrets`:

| Value | What to provide |
|---|---|
| GATEWAY_WIFI_PASSWORD | The ESP32 `Secrets::GATEWAY_AP_PASSWORD`, 8–63 characters. |
| DEVICE_SECRET | Exact secret in ESP32 `TRUSTED_DEVICES` for Config::DEVICE_CODE; use printable ASCII, preferably <=128 bytes to fit bounded HTTP headers. |
| GATEWAY_TOKEN | Empty for current gateway; configure only with REQUIRE_GATEWAY_AUTH and a gateway that sends X-Gateway-Code/Token. |

Production boot now requires valid DeviceSettings before sampling, queue recovery or registration. Legacy headers do not silently configure a new node. Tokens/passwords, registration response bodies and incoming request bodies
are never printed. Do not enable upstream HTTP debug logging in a secret-bearing build.

## Build and host verification (PowerShell)

Run from this repository root. These commands compile/test only; they do not open a serial port, flash firmware or format/upload LittleFS.

```powershell
$pio = "$env:USERPROFILE/.platformio/penv/Scripts/platformio.exe"
& $pio run -e nodemcuv2 -e nodemcuv2_physical
& "$env:USERPROFILE/.platformio/penv/Scripts/python.exe" tests/run_host.py
```

The existing Windows host runner requires toolchain-gccmingw32 in PlatformIO packages and ArduinoJson downloaded by the demo environment build. It discovers all `tests/host/*_test.cpp`: currently **17 executions from 13 test sources** (driver/API/provisioning handlers include demo and physical variants; flash_partition_test exits silently on success). No Unity/native PlatformIO test environment was added; `tests/run_host.py` remains the authoritative host suite. There is no `build_src_filter` override; PlatformIO recursively compiles all 13 firmware .cpp files under src. `-Isrc` permits qualified module headers in both application code and the generated bounded web-server library.

Use [hardware acceptance procedures](docs/deployment/TESTING.md) only when explicitly performing supervised board checks. Current firmware is DHT11 GPIO4/D2 plus soil A0; older implementation evidence can mention DHT22. No hardware checks were executed in Phase 3. Do not run uploadfs or erase an established node; the existing blank-partition-only initialization behavior was preserved.

## Project tree and file inventory

Current source layout after IoT Phases 3 and 4 is shown below. Historical implementation details remain in the linked reports. Build-generated files are excluded from this tree.

```text
src/
  main.cpp
  app/NodeApp.{h,cpp}
  sensors/SensorManager.{h,cpp}, SensorMath.h
  drivers/ISensorDriver.h, DriverDescriptor.h, DriverRegistry.{h,cpp}
  drivers/dht/Dht11Driver.{h,cpp}
  drivers/soil/SoilMoistureDriver.{h,cpp}
  network/ApiServer.{h,cpp}, GatewayClient.{h,cpp}, WiFiManager.{h,cpp}, HttpBounds.h
  protocol/MeasurementCodec.h, GatewayProtocol.h, JsonSafety.h, DriverManifest.{h,cpp}
  storage/StorageManager.{h,cpp}, MeasurementQueue.{h,cpp}, RecordStore.h, FlashPartitionCheck.h
  time/TimeManager.{h,cpp}
include/                       # shared Config, Credentials, Secrets, Models, errors/logging/retry
scripts/bound_webserver.py      # build-local bounded parser patch
tests/run_host.py, host/        # portable tests + memory storage fixture
tools/node_acceptance.py        # explicit physical-board acceptance tool
docs/architecture/, protocol/, deployment/, development/, superpowers/
```

[FEATURE_MAP](docs/architecture/FEATURE_MAP.md) lists feature ownership and tests. [ESP8266_REFACTOR_REPORT](docs/development/ESP8266_REFACTOR_REPORT.md) contains the Phase 3 old/new path mapping and actual build/test comparison. The umbrella IoT roadmap remains in workspace `D:/Learning/SEP/docs/development/IOT_IMPLEMENTATION_PROGRESS.md`. This phase changes organization only: no driver registry, dynamic configuration or protocol change.


## Known limitations

- Hardware and power-cut behavior remain unverified. Host storage tests replace the
  physical I/O boundary; they do not simulate the ESP8266 flash controller or prove
  LittleFS atomicity on a real board.
- HTTP and flash operations are bounded but synchronous. DHT reads also take time.
  Sampling may run late during a request; it never tries to backfill imaginary samples.
  Wi-Fi association has no waiting loop. Measure request latency under full queues.
- The index holds up to 512 readings (about 8h32m at one-minute intervals if every
  sample fits). Size the partition/interval/capacity for the real offline duration.
  Reaching capacity loses new sampling opportunities explicitly; it preserves older
  pending data. This firmware does not promise unlimited offline retention.
- Time after synchronization drifts with the oscillator; it resets to unsynchronized
  on reboot. Historical unsynchronized records are not assigned invented timestamps.
  update() must execute at least once per millis wrap (~49.7 days), which the loop does.
- The gateway currently discards node uptimeMs and state on ingestion; sequence still
  provides order. Gateway time must already be synchronized to send time to the node.
- The physical soil driver uses the median of seven A0 samples spaced 20 ms apart.
  Four or more readings at or beyond either rail in total yield a sensor error and a null value.
  The signed sampling interval is unchanged. Check the effective endpoints in the [SOIL] serial log.
  The published 1.3.0 manifest still suggests 800/350. For managed nodes, set dryAdc=950 and
  wetAdc=350 in the firmware configuration and wait for the new signed revision to be applied.
  Flashing the application preserves the saved configuration.
- Soil calibration is board/sensor/soil dependent. A floating ADC may look plausible;
  rail detection alone cannot prove a disconnected sensor. Battery cannot share the
  one ADC with soil without additional hardware; the battery field stays null.
- Shared device-token HTTP on a local Wi-Fi network is the existing prototype
  contract. No TLS/HMAC, MQTT, direct backend/database access or UAV control is added.
- Web-server bounds use a reproducible build-local patch of ESP8266 Arduino 3.1.2.
  Upgrading that pinned core requires re-review; unmatched patch sites fail the build.
- CRC detects accidental corruption; it is not cryptographic authentication. Failed
  committed storage requires manual recovery; firmware never formats away evidence.

## IoT Phase 4: Driver Registry

`SensorManager` reads the compiled DHT11 and SOIL_MOISTURE drivers through one registry.
`GET /api/node/drivers` uses the same device/gateway authentication as existing routes.
It describes supported drivers, their enabled state, configuration schema and last health;
it does not read sensors or acknowledge records. Demo firmware is explicitly labelled.
Firmware metadata version is now 1.1.0. Existing measurement keys and LittleFS layout are unchanged.

- [Driver manifest contract and adding a driver](docs/protocol/DRIVER_MANIFEST.md)
- [Phase 4 report and verification](docs/development/SENSOR_DRIVER_REGISTRY_REPORT.md)

The paragraph above describes the Phase4 baseline. Phase10 added signed runtime provisioning; Phase11 firmware1.3.0 adds explicit dynamic measurement v2 while retaining legacy v1 queues. See [Provisioning](docs/protocol/PROVISIONING_PROTOCOL.md) and [Dynamic measurements](docs/protocol/DYNAMIC_MEASUREMENTS.md) for the current contract and rollout limits.


Quick Setup now accepts schemaVersion 1 JSON copied from SmartFarm: paste, preview and Save. Manual Setup, current-secret authentication, identity locking and atomic DeviceSettings persistence remain unchanged. See [phone setup](docs/deployment/LOCAL_DEVICE_SETUP.md#quick-setup-from-smartfarm-schemaversion-1); no firmware recompile is needed per node and no GPIO configuration is placed in bootstrap.

## Tái cấp phát qua Raspberry Pi

Nạp firmware hỗ trợ rebind mà không xóa LittleFS. Portal vẫn khóa định danh. Với cặp thiết bị đã được quản lý, Pi xác thực thiết bị và gửi yêu cầu ký theo định danh cũ và mới qua GET rồi PUT /api/node/rebind. Thử thách có hiệu lực 30 giây. Giữ Wi-Fi hiện tại và dùng hai khóa ESP dẫn xuất riêng cho lần lắp mới. Không cần mở AP setup để chuyển.

Sau khi lưu và khởi động lại, mỗi node mới dùng thư mục /deployment-{nodeId} riêng. Giữ hàng đợi và cấu hình cũ tại chỗ, tiếp tục từ mốc sequence đã đặt trước. Không tự gửi bản ghi cũ sang Farm mới. Chỉ thu mẫu mới khi đã có cấu hình động. Cần kiểm tra còn dung lượng trống trước mỗi lần chuyển. Việc lưu giữ tại chỗ không thay thế sao lưu hoặc đối soát riêng cho Farm cũ.

Nếu chuyển sang Pi khác, giữ nguyên LittleFS. Sau khi kho duyệt từng sê-ri, thực hiện [ghép lại với Pi đích](docs/deployment/LOCAL_DEVICE_SETUP.md#moving-an-approved-returned-board-to-another-pi) bằng cách giữ FLASH khoảng 3 giây rồi thả sau khi khởi động. Chỉ xác nhận khi bảy nhóm đèn khớp. Không dùng firmware thử cảm biến độc lập cho quy trình này.

## Xem Chip ID trên SmartFarm

Khi đăng ký với Pi, firmware gửi thêm `chipId` gồm 6 ký tự hex in hoa, có cả số 0 ở đầu. Trường này dùng để nhận diện board trên màn hình chi tiết Pi. Xác thực vẫn dùng khóa thiết bị. Firmware cũ tiếp tục đăng ký mà không có trường này. Khi nâng cấp giữ nguyên LittleFS, không chạy erase hoặc uploadfs.
