# Aircraft unavailable and mission recovery

As of IoT Phase 1, Tello SDK transport, telemetry/landing controller, movement planner and GPS correction are retired. There is **no supported aircraft controller**. `SafetyController` in `gateway/aircraft/safety.py` is the fail-closed boundary. `prepare`, `preflight` and `confirm_ground` raise `AIRCRAFT_CONTROLLER_NOT_CONFIGURED` without opening a socket.

- `flight ID --confirm 'FLY ID'` returns exit 2 before loading configuration or opening Runtime.
- Service and bench cannot take off. `DRY_RUN=false` and `GROUND_TEST_MODE=false` do not bypass the missing controller.
- Download/ACK, planRevision/session checks and authorization/consume logic stay in MissionEngine. Readiness fails before advertising ready or consuming approval.
- A boot with TAKEOFF_INTENT, CONSUME_INTENT or another uncertain execution state retains RECOVERY_REQUIRED. Missing telemetry is not landing evidence.
- Reconciliation requires the existing confirmation phrase `LANDED ID` and controller ground evidence. With no controller, it fails and preserves the journal/result. Do not edit SQLite to clear it.
- An unconsumed READY/DOWNLOADED plan may be cancelled explicitly. Cancellation acknowledgment precedes its retained sync, preserving existing Backend rules.
- Normal legacy result/telemetry delivery remains, but no new flight telemetry/completion is fabricated.

The service process lock, durable intent, operator authorization, identity validation, bounded networking/storage and recovery remain safety principles for a later explicitly authorized controller implementation. The old aircraft envelope is not a generic envelope for another UAV. Download validation checks plan data; it does not authorize flight. No RTH, autonomous landing, battery monitor or command-timeout recovery is claimed without a supported aircraft. This phase must be tested on the ground only.
