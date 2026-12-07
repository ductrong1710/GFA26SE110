# Ground gateway architecture — IoT Phase 2

> Phase12 update: [offline collection](../api/OFFLINE_COLLECTION.md) extends this structure with `gateway/backend/offline.py` and additive SQLite schema3. Existing SQL001/002 remain unchanged. The folder-only Phase2 description below is historical; aircraft remains unavailable.

The `gateway` package on branch `pi` is grouped by feature. See [FEATURE_MAP](FEATURE_MAP.md) for module/test locations. Runtime and process locking live in core/runtime.py; gateway/main.py retains the CLI. Existing modules otherwise move intact. Backend delivery keeps its client/sync/result/telemetry workers together, and sensor collection keeps trusted registration/authentication with collection; separate empty devices/sync/telemetry folders would add no implementation boundary today.

```text
ESP8266 -- authenticated HTTP --> Collector --> SQLite WAL --> durable outbox --> Backend
ESP32 GPS -- authenticated UDP --> NmeaReceiver --> local position/quality logs
UART GPS ----------------------> NmeaReceiver
Backend --> MissionEngine --> persisted plan/revision/recovery journal
                         --> SafetyController: AIRCRAFT_CONTROLLER_NOT_CONFIGURED
Existing media --> validation/finalization/recovery --> gated resumable queue (mock API only)
```

`gateway/aircraft/safety.py` is a closed boundary, not a mock or replacement autopilot. Preparation, preflight and ground confirmation raise a named error. It opens no sockets and cannot manufacture landing evidence. `MissionEngine` still owns download/ACK, revision/session checks, consume intent, cancellation and results. Even an accepted consume reaching the absent executor persists `RECOVERY_REQUIRED`, never COMPLETED. Service never calls ready/launch. Startup with uncertain flight intent retains recovery and pauses ordinary worker ticks until evidence can be reconciled through an authorized future controller. Do not erase the journal to resume.

Ground collection preserves the existing registration, trusted-node binding, request limits, identity validation, SQLite save-before-ACK and frozen outbox behavior. The pending mission does not own ground samples. Rejected synchronization stays pending/held; unknown measurement time remains unresolved. Existing telemetry uncertainty and result ordering are unchanged.

Network profiles separate the sensor network from optional WAN. There is no aircraft radio requirement or automatic radio switching. Settings use JSON and literal environment overrides; secrets never appear in repr/logs. UDP GPS keeps nonce sessions/HMAC/identity/replay checks; UART keeps NMEA quality/freshness checks. Shared GPS math is retained without a navigation executor.

Video storage/probing/quota/finalization and upload recovery are independent of flight. Runtime supplies no capture source and the proposed device-media contract stays disabled. No CSI provider, camera detection, MAVLink adapter or driver registry was added. Physical resource and RF behavior on Pi 4 remains unverified.

SQLite migrations move with storage/database.py; SQL bytes and user_version remain unchanged. Configuration now resolves the project .env two parents above core/config.py, preserving the original lookup root. Tests/fixtures and documentation links follow the new structure; systemd and scripts still invoke gateway.main. No Phase 3 firmware work or later feature was implemented.

Phase 8 uses gateway/backend/targets.py for mandatory current Backend authority, distinct from trusted-node credentials and complete mission scope. Runtime refreshes on its first tick/periodically, and collection/mission operations fetch fresh permissions. No permission is persisted for offline use; existing data/outbox remain unchanged. See [collection targets](../api/COLLECTION_TARGETS.md).
