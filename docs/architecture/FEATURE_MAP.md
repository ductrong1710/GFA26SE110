# Raspberry Pi feature map

Phase 2 organization; paths are relative to the repository root. Package remains gateway, CLI remains python -m gateway.main.

| Feature | Implementation | Tests | Responsibility |
|---|---|---|---|
| Core / CLI | gateway/main.py; gateway/core/config.py; gateway/core/runtime.py | tests/core | configuration, exclusive lock, worker lifecycle and commands |
| Backend / Sync / Telemetry | gateway/backend/delivery.py | tests/backend; tests/integration | device API, frozen batches, outcomes, terminal results and pending telemetry |
| Sensors / Devices | gateway/sensors/collection.py | tests/sensors; tests/integration | trusted registry, registration HTTP, identity/scope checks, read/store/ACK |
| Missions | gateway/missions/engine.py | tests/missions; tests/helpers/mission_fixtures.py | plan validation/download, revision/approval/consume, cancellation and recovery |
| Aircraft | gateway/aircraft/safety.py | tests/aircraft | unavailable-controller boundary; no real flight implementation |
| Navigation / GPS | gateway/navigation/gps.py; gateway/navigation/gps_udp.py | tests/navigation; tests/helpers/gps_fixtures.py; tests/fixtures | NMEA quality/math, authenticated peripheral input; no aircraft correction |
| Network | gateway/network/http.py; gateway/network/routing.py | tests/network | bounded HTTP, source routes, AP diagnostics |
| Storage | gateway/storage/database.py; gateway/storage/migrations | tests/storage | SQLite transactions, quota, migration, backup/reopen |
| Video | gateway/video/media.py | tests/video; tests/integration/test_video_ffmpeg.py | local media validation/finalization and gated upload; no CSI provider |

## Documentation

- architecture/: topology, compatibility and this map.
- api/: Backend/sensor/GPS UDP/video contracts.
- hardware/: receiver setup, recovery limitations and hardware checklist.
- deployment/: installation, private environment and systemd/network runbook.
- testing/: historical verification (clearly labeled).
- development/: refactor report and historical handoffs.
- superpowers/plans/: implementation plans retained at their original tooling path.

## Extending a feature

Edit the owning implementation and its feature tests; use explicit absolute gateway imports. Keep CLI parsing in main.py and runtime scheduling in core/runtime.py. Do not introduce empty folders or split shared classes just to match a diagram. Backend delivery/telemetry and sensor registration/collection remain together intentionally; tests guard these coupled operations. Package __init__ files expose selected existing public interfaces and contain no behavior.

Driver Registry, collection-target client, provisioning, offline grant and CSI capture are not implemented here. Their later phases require separate authorization. Preserve original data identities, schema, auth boundaries and retry/ACK semantics when extending them.
