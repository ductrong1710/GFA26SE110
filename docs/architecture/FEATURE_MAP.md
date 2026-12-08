# ESP8266 feature map — IoT Phases 3–4

Current additions: `src/settings/DeviceSettings.*` owns persisted identity/connections;
`RuntimeSettings.h` supplies the validated runtime values. `src/setup/SetupPortal.*`
and `SetupPage.h` serve the bounded phone setup session. NodeApp switches exclusive
setup/operational networking and handles the physical button. See
[Local Device Setup](../deployment/LOCAL_DEVICE_SETUP.md) for current behavior.

Paths are relative to ESP6288 repository root. Phase 3 organized modules; Phase 4 adds drivers and an authenticated manifest while preserving measurement packets and persistent layout.

| Feature | Implementation | Tests / evidence |
|---|---|---|
| App | src/main.cpp; src/app/NodeApp.h/.cpp | Both PlatformIO builds; unchanged orchestration and yield |
| Shared configuration/core | include/Config.h, Credentials.h, Secrets.example.h, Models.h, ErrorCodes.h, Logger.h, RetryTimer.h | retry_test; unchanged headers/config bytes |
| Sensors | src/sensors/SensorManager.h/.cpp; SensorMath.h | sensor_test; demo/physical builds; DHT11 GPIO4/D2, soil A0 |
| Drivers | src/drivers/DriverRegistry.h/.cpp, ISensorDriver.h, DriverDescriptor.h; dht/Dht11Driver.h/.cpp; soil/SoilMoistureDriver.h/.cpp | driver_read_test, driver_manifest_test, both demo/physical |
| Network | src/network/WiFiManager.h/.cpp, GatewayClient.h/.cpp, ApiServer.h/.cpp, HttpBounds.h | gateway_test, http_bounds_test, driver_api_test; firmware builds |
| Protocol | src/protocol/MeasurementCodec.h, GatewayProtocol.h, JsonSafety.h, DriverManifest.h/.cpp | driver_manifest_test, json_test, gateway_test, queue_test |
| Storage | src/storage/StorageManager.h/.cpp, MeasurementQueue.h/.cpp, RecordStore.h, FlashPartitionCheck.h | queue_test, flash_partition_test; tests/host/MemoryStore.h |
| Time | src/time/TimeManager.h/.cpp | time_test |
| HTTP bounds build integration | scripts/bound_webserver.py | Both builds patch the pinned ESP8266WebServer locally; no shared framework mutation |
| Hardware acceptance | tools/node_acceptance.py; docs/deployment/TESTING.md | Explicit board checks; not run in Phase 3 |

## Where to add changes

Put an implementation/header with its owning module and use qualified includes from src, e.g. `storage/MeasurementQueue.h`. Keep cross-feature configuration/identity and private Secrets.h at their existing include paths. PlatformIO recursively compiles src; the host runner explicitly lists portable queue/time sources and includes src/include. Header-only math/codec remain inline to avoid needless linkage changes. Do not duplicate classes or create empty modules to match a diagram.

Driver Registry and manifest were added in Phase4. Phases10–11 add [signed provisioning](../protocol/PROVISIONING_PROTOCOL.md) in src/provisioning/ConfigurationManager and [dynamic v2 measurements](../protocol/DYNAMIC_MEASUREMENTS.md) in protocol/MeasurementCodec and storage/MeasurementQueue. Firmware1.3 preserves legacy v1 and immutable queued records. `tests/host` remains the authoritative portable suite; host MemoryStore and mocked hardware do not prove physical LittleFS/power-loss behavior.

Docs are grouped into architecture, protocol, deployment and development. Historical master prompt/plans/results retain banners and original evidence; current layout/results are in [ESP8266_REFACTOR_REPORT](../development/ESP8266_REFACTOR_REPORT.md). Driver onboarding and manifest details: [DRIVER_MANIFEST](../protocol/DRIVER_MANIFEST.md).
