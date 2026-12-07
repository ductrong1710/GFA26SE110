# Phase 6 — Pi Driver Manifest Synchronization

**Goal:** Relay authenticated ESP8266 capabilities as untrusted Backend observations with durable retry.
**Architecture:** Extend SensorClient and BackendClient. Reuse outbox kind driver-catalog; no SQLite migration. Bounded worker polls one configured/online source per invocation under collector lock, validates identity/scope/board/version, strips runtime fields, persists before sending. Separate delivery invocation verifies scope and acknowledgement. Existing workers run first; feature defaults off.
**Tech stack:** Python 3.11+, standard library, SQLite, existing bounded routed HTTP.
**Spec:** workspace master Phase6; ESP6288 DRIVER_MANIFEST.md; BackEnd DRIVER_CATALOG.md. User authorized this phase only and main Pi checkout; no commit/push/merge or other phases.

## Constraints and decisions
- Existing Settings trusted_nodes gains optional sourceGatewayId and boardType; both required only when driver_catalog_enabled=true. Mapping is operator-provisioned, not inferred from nodeId/SSID or self-reported manifest. Backend still authorizes registration. No new collection-targets/provisioning client.
- Read /info before /drivers on the same authenticated client/address with one2s deadline and collector lock. Firmware must match info/registration; board must match configured board. No driver allowlist. Report is not proof of compiled code; firmware registry and Admin publication remain authority.
- New gateway/sensors/manifest.py validates bounded schema1 metadata, nested schema and no secrets; returns only static fields+demoMode. Never forward credentials/health. Existing HttpClient gains duplicate JSON property rejection.
- New gateway/backend/catalog.py owns polling/delivery using existing outbox. Persist unchanged body, source scope and reporter Backend origin/gateway binding; local normalized fingerprint only (not Backend canonical hash). Reject downgrade or same-version changed static metadata; do not overwrite pending payloads. Duplicate polls do not grow queue. Done rows remain history. Permanent HTTP/schema/scope failures HELD; transient failures retry with backoff via existing _failure. Higher release can queue after held old release; FIFO pending delivery. Retry-held preserves payload and rechecks mapping.
- Runtime adds opt-in poll30s/send5s after existing workers; one source per poll, no scanning/route changes. A failed source rotates so other nodes progress. Serial bounded overhead2s sensor + existing4s Backend per due invocation. No threads or alternate HTTP stack.
- No CSI, flight, dynamic measurement/channel changes, inventory mapping or automatic catalog publication.

## Tasks
- [x] Gate previous phase, snapshot all checkouts, Pi baseline251PASS/1skip; Backend793PASS. Preserve existing uncommitted Phase1/2.
- [x] Write tests in tests/sensors/test_manifest.py and tests/backend/test_catalog.py using actual Phase4 fixture. Run pytest to observe missing API/module RED.
- [x] Implement manifest validation + SensorClient.drivers, BackendClient.report_driver_catalog and bounded durable worker. Cover invalid schema, secrets, wrong identity, downgrade, retries/reopen/lost response, duplicates, response validation and mapping revocation.
- [x] Test opt-in config and runtime order/failure isolation in tests/core; implement Settings/runtime/example env/config. Existing legacy config remains valid with feature disabled.
- [x] Add loopback HTTP/auth integration using existing mock server and real fixture. Verify immutable retry, no fake publication and unchanged collection. Run complete pytest/simulate/dry-run, compileall, wheel/install smoke; review diff and source hashes.
- [x] Update README/API/feature map, full10section report and workspace progress with actual results/limits. Stop before Phase7.

Commands: .venv/Scripts/python.exe -m pytest -q -ra; -m gateway.main simulate; -m gateway.main dry-run; -m compileall -q gateway mocks; -m pip wheel . --no-deps --no-build-isolation. Evidence under D:/Learning/SEP/.iot-phase6/logs. Full Backend gate uses disposable PostgreSQL only. Review evidence before claiming completion; no stage/commit step.

Final evidence:296PASS/1environment skip,45newcases,793Backend gatePASS. Wheel required isolated build because existing venv lacked setuptools; no dependency edit. Review findings resolved via RED/GREEN tests. Full report: [PI_DRIVER_CATALOG_SYNC_REPORT](../../development/PI_DRIVER_CATALOG_SYNC_REPORT.md). No Phase7 or Git publication.
