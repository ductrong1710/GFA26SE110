# Ground station GPS implementation plan

Goal: replace ESP32 flight gateway with a bounded authenticated GPS peripheral; preserve Pi navigation, sensor protocol and flight ownership.
Spec: user attachment 738b350b-53eb-4bfe-ad8e-26688f038e93 and docs/gps-udp-protocol.md.

- [x] Fetch all five upstream branches, inspect dirty trees and preserve Pi changes in D:/Learning/SEP/backups/pi-before-udp-20261201.tar.gz. Preserve old ESP32 at backup/esp32-uav-gateway-20261201; fresh worktree Code/ESP32 on codex/esp32-gps-transmitter.
- [x] ESP32: replace obsolete tracked firmware with GpsReader/GpsTransmitter/WiFiManager/DeviceHealth, bounded UART extraction, mbedTLS HMAC and fresh session handshake. Host tests cover checksum, overflow, signing, challenge replay, reconnect/no-stale queue; pio run -e esp32dev. Never flash.
- [x] Pi: add gps_udp.py with canonical encoding/signature/session validation and loopback tests. Adapt NmeaReceiver transport start/close with explicit invalidation; preserve GpsNavigator. Test valid pairing, replay/reboot, missing heartbeat, false fix, expiry, socket shutdown and watchdog landing.
- [x] Configuration/network: retain serial default, add secret-redacted UDP fields; implement full_online/two_interface_offline/shared_infrastructure profiles and fail-closed offline HTTP. Add AP capability diagnosis and safe deployment scripts; test profile constraints and launch rejection.
- [x] Backend/FrontEnd contract: read actual telemetry and mission launch contracts. Prefer existing coordinates; expose only evidence actually available. Correct dual-radio guidance without changing authorization or local route map. Run relevant frontend tests/lint/build.
- [x] Integrate authenticated loopback transmitter with simulator; run Pi full pytest, simulate and dry-run. Validate cross-language HMAC vectors independently; preserve sensor/video/recovery tests.
- [x] Review diffs, update Vietnamese wiring/deployment/rollback report, list changed/removed files and actual test outputs. No push/merge or physical aircraft commands.
