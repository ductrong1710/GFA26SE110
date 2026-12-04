# Ground gateway architecture — IoT Phase 1

Code remains in the flat `gateway/` package on branch `pi`; feature-folder refactoring is Phase 2 and has not started.

```text
ESP8266 -- authenticated HTTP --> Collector --> SQLite WAL --> durable outbox --> Backend
ESP32 GPS -- authenticated UDP --> NmeaReceiver --> local position/quality logs
UART GPS ----------------------> NmeaReceiver
Backend --> MissionEngine --> persisted plan/revision/recovery journal
                         --> SafetyController: AIRCRAFT_CONTROLLER_NOT_CONFIGURED
Existing media --> validation/finalization/recovery --> gated resumable queue (mock API only)
```

`gateway/aircraft.py` is a closed boundary, not a mock or replacement autopilot. Preparation, preflight and ground confirmation raise a named error. It opens no sockets and cannot manufacture landing evidence. `MissionEngine` still owns download/ACK, revision/session checks, consume intent, cancellation and results. Even an accepted consume reaching the absent executor persists `RECOVERY_REQUIRED`, never COMPLETED. Service never calls ready/launch. Startup with uncertain flight intent retains recovery and pauses ordinary worker ticks until evidence can be reconciled through an authorized future controller. Do not erase the journal to resume.

Ground collection preserves the existing registration, trusted-node binding, request limits, identity validation, SQLite save-before-ACK and frozen outbox behavior. The pending mission does not own ground samples. Rejected synchronization stays pending/held; unknown measurement time remains unresolved. Existing telemetry uncertainty and result ordering are unchanged.

Network profiles separate the sensor network from optional WAN. There is no aircraft radio requirement or automatic radio switching. Settings use JSON and literal environment overrides; secrets never appear in repr/logs. UDP GPS keeps nonce sessions/HMAC/identity/replay checks; UART keeps NMEA quality/freshness checks. Shared GPS math is retained without a navigation executor.

Video storage/probing/quota/finalization and upload recovery are independent of flight. Runtime supplies no capture source and the proposed device-media contract stays disabled. No CSI provider, camera detection, MAVLink adapter or driver registry was added. Physical resource and RF behavior on Pi 4 remains unverified.
