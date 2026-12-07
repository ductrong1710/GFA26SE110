# Raspberry Pi feature map

Phase 2 organization; paths are relative to the repository root. Package remains gateway, CLI remains python -m gateway.main.

| Feature | Implementation | Tests | Responsibility |
|---|---|---|---|
| Core / CLI | gateway/main.py; gateway/core/config.py; gateway/core/runtime.py | tests/core | configuration, exclusive lock, worker lifecycle and commands |
| CSI camera / recording policy | gateway/video/camera.py; gateway/video/policy.py; gateway/video/media.py | tests/video; tests/integration/test_csi_pipeline.py | opt-in camera detection, bounded H264 pipe capture, fresh mission/service policy and durable resumable device delivery |
| Backend / Sync / Telemetry | gateway/backend/delivery.py | tests/backend; tests/integration | device API, frozen batches, outcomes, terminal results and pending telemetry |
| Offline collection (Phase12) | gateway/backend/offline.py; gateway/storage/migrations/003_offline_collection.sql | tests/backend/test_offline.py; tests/storage/test_storage.py; tests/fixtures/offline-proof-vectors.json | boot-bound time anchor/grant, frozen proof, scope/revocation and immutable delivery; default off, no launch permission |
| Collection permission | gateway/backend/targets.py; gateway/core/runtime.py | tests/backend/test_collection_targets.py; tests/core/test_collection_targets.py; tests/integration/test_collection_targets.py; tests/missions/test_collection_authorization.py | fresh Backend rights, explicit source/node binding, complete mission scope; no offline grant |
| Sensors / Devices | gateway/sensors/collection.py | tests/sensors; tests/integration | trusted registry, registration HTTP, identity/scope checks, read/store/ACK |
| Driver Manifest Sync | gateway/sensors/manifest.py; gateway/backend/catalog.py | tests/sensors/test_manifest.py; tests/backend/test_catalog.py; tests/integration/test_catalog.py; tests/core/test_catalog_runtime.py | bounded validation, authenticated observations, persistent retries; no publication |
| Missions | gateway/missions/engine.py | tests/missions; tests/helpers/mission_fixtures.py | plan validation/download, revision/approval/consume, cancellation and recovery |
| Aircraft | gateway/aircraft/safety.py | tests/aircraft | unavailable-controller boundary; no real flight implementation |
| Navigation / GPS | gateway/navigation/gps.py; gateway/navigation/gps_udp.py | tests/navigation; tests/helpers/gps_fixtures.py; tests/fixtures | NMEA quality/math, authenticated peripheral input; no aircraft correction |
| Network | gateway/network/http.py; gateway/network/routing.py | tests/network | bounded HTTP, source routes, AP diagnostics |
| Storage | gateway/storage/database.py; gateway/storage/migrations | tests/storage | SQLite transactions, quota, migration, backup/reopen |
| Video | gateway/video/media.py | tests/video; tests/integration/test_video_ffmpeg.py | local media validation/finalization, recovery and resumable upload; CSI provider listed above |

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

Phases6–13 implement manifest observations, collection-target authorization, secure provisioning, dynamic measurements, scoped offline collection and opt-in CSI recording/device upload. See the component contracts under api/. Defaults keep provisioning/offline/camera/upload disabled; no replacement aircraft controller or live hardware verification is implied. Preserve original data identities, schema, auth boundaries and retry/ACK semantics when extending them.
