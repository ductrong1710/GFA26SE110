# Phase 8 — Dynamic collection targets

Authorized 2026-12-06. Work only in the main `pi` checkout. No commit/push/merge, hardware operations, Offline Grants, provisioning or Phase 9 implementation.

1. Gate: inspect Phase 7 evidence/Git, capture hashes; rerun Pi baseline tests and simulation.
2. Add the existing authenticated collection-targets client and an in-memory, bounded-lifetime snapshot for diagnostics. Every collection/mission authorization refreshes from Backend; no offline authority cache.
3. Bind Backend SensorGatewayId to explicit local sourceGatewayId, SensorNodeCode to authenticated deviceCode, and farm/zone to trusted registration. Keep gateway/node codes distinct. Validate all mission targets and node IDs without editing plans.
4. Wire startup (first service tick), periodic refresh, mission download/readiness/consume and collection-before-I/O. Keep registration, metadata discovery and pending delivery available independently of collection permission.
5. Test empty/revoked/expired/mismatched/unauthorized/unavailable responses, missing mapping, mission preservation and queue durability. Update mocks, configuration and operational docs.
6. Run full Pi tests, simulate/dry-run, compile/package checks, inspect diff and protected repository hashes. Produce the final report/progress and stop before Phase 9.

Baseline: 296 passed / 1 skipped (FFmpeg unavailable), 2 existing alias warnings; simulate passes with zero consumes. Phase 7 recorded Backend 799 pass and Frontend 383 pass; no pending regression blocks Phase 8. Backend already owns rental expiry and registration entitlement filtering; this phase consumes that decision rather than recalculating lease durations on Pi.
