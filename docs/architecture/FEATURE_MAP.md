# ESP8266 feature map — IoT Phase 3

Paths are relative to ESP6288 repository root. Code moved without changing class names, signatures, packet format or persistent layout.

| Feature | Implementation | Tests / evidence |
|---|---|---|
| App | src/main.cpp; src/app/NodeApp.h/.cpp | Both PlatformIO builds; unchanged orchestration and yield |
| Shared configuration/core | include/Config.h, Credentials.h, Secrets.example.h, Models.h, ErrorCodes.h, Logger.h, RetryTimer.h | retry_test; unchanged headers/config bytes |
| Sensors | src/sensors/SensorManager.h/.cpp; SensorMath.h | sensor_test; demo/physical builds; DHT11 GPIO4/D2, soil A0 |
| Network | src/network/WiFiManager.h/.cpp, GatewayClient.h/.cpp, ApiServer.h/.cpp, HttpBounds.h | gateway_test, http_bounds_test; firmware builds |
| Protocol | src/protocol/MeasurementCodec.h, GatewayProtocol.h, JsonSafety.h | json_test, gateway_test, queue_test |
| Storage | src/storage/StorageManager.h/.cpp, MeasurementQueue.h/.cpp, RecordStore.h, FlashPartitionCheck.h | queue_test, flash_partition_test; tests/host/MemoryStore.h |
| Time | src/time/TimeManager.h/.cpp | time_test |
| HTTP bounds build integration | scripts/bound_webserver.py | Both builds patch the pinned ESP8266WebServer locally; no shared framework mutation |
| Hardware acceptance | tools/node_acceptance.py; docs/deployment/TESTING.md | Explicit board checks; not run in Phase 3 |

## Where to add changes

Put an implementation/header with its owning module and use qualified includes from src, e.g. `storage/MeasurementQueue.h`. Keep cross-feature configuration/identity and private Secrets.h at their existing include paths. PlatformIO recursively compiles src; the host runner explicitly lists portable queue/time sources and includes src/include. Header-only math/codec remain inline to avoid needless linkage changes. Do not duplicate classes or create empty modules to match a diagram.

No Driver Registry, driver manifest, provisioning or new measurement protocol exists in this phase. Those require their own authorized roadmap phases. `tests/host` is retained because the host runner discovers this exact directory; no reason to migrate to a different test framework.

Docs are grouped into architecture, protocol, deployment and development. Historical master prompt/plans/results retain banners and original evidence; current layout/results are in [ESP8266_REFACTOR_REPORT](../development/ESP8266_REFACTOR_REPORT.md). No empty wiring/drivers folders were created.
