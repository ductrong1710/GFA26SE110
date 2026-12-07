# Driver capability synchronization — Phase 6

## Scope and trust

Pi reads ESP8266 GET `/api/node/drivers` through the existing SensorClient, then PUTs `/api/device/gateways/{piGatewayId}/driver-catalog` through BackendClient. This is an untrusted observation, never a published release. Admin must review/publish the firmware artifact separately. A report matching a published hash does not prove hardware identity or compiled firmware. The actual firmware registry exposes only compiled implementations; Pi forwards that authenticated metadata and does not synthesize a driver list. A compromised authenticated node cannot be proven honest by this protocol.

Keep both catalogs as explicitly chosen: installation SKU/pin validation uses the existing Backend installation catalog; Phase5 stores dynamic releases/reports. `SOIL_MOISTURE_ANALOG`/`NODEMCU_V2_ESP12E` and firmware `SOIL_MOISTURE`/`ESP8266` are unchanged. There is no implicit mapping, new channel creation, provisioning, measurement format change or publication from device credentials.

## Configuration

Defaults: `driver_catalog_enabled: false`, `DRIVER_CATALOG_ENABLED=false`. Existing configurations without these fields retain their behavior. Process environment overrides private .env/config through the existing loader. Do not overwrite a deployed .env with the sample.

To opt in, set JSON `driver_catalog_enabled` to true (or environment `DRIVER_CATALOG_ENABLED=true`) and add an explicit Backend Sensor Gateway ID and expected firmware board to **each** trusted node:

```json
{
  "deviceCode": "SENSOR-001",
  "farmId": 1,
  "zoneId": 2,
  "token_env": "SENSOR_001_TOKEN",
  "sourceGatewayId": 42,
  "boardType": "ESP8266"
}
```

IDs1/2/42 above are illustrative; retrieve the actual IDs from the authorized deployment records. sourceGatewayId is a Gateway table ID, **not** SensorNode ID, serial ID, SSID or `/info.nodeId`. It must be unique within trusted_nodes, positive integer and different from Pi gateway_id. BoardCode is case-sensitive. Backend requires active UAV_GATEWAY→SENSOR_GATEWAY registration and active SensorNode; local mapping never grants registration or collection rights. Configure the corresponding Backend origin, Pi gateway ID/code/key using the existing mechanism. Secrets remain in token_env/GATEWAY_API_KEY, never in manifest or URL. The optional ESP firmware REQUIRE_GATEWAY_AUTH mode is not newly implemented; current false/node-token mode is the verified contract.

## Local discovery and validation

A poll selects at most one online, authenticated registered node and acquires the collector lock without waiting. It rotates sources even after an error. Address/registration freshness is rechecked before/after each HTTP call. GET `/info` must match deviceCode/farmId/zoneId and registered firmware. GET `/drivers` uses the same address and node credentials, with a shared2second deadline for both calls. Expected board and numeric firmware must match. Polling does not read/ACK measurements, configure pins or change network routes.

Manifest response limit64KiB; the ordinary sensor12KiB limit is restored afterward. Schema1, finite bounded JSON, numeric three-part versions, unique codes, board membership, measurements/pins and documented Backend JSON Schema subset are validated. Unknown fields/remote `$ref`, unsupported schema, bad defaults, duplicates and NUL are rejected. Known configured credentials embedded in metadata are rejected. Only static metadata plus demoMode goes into the outbox; success/configured/health are not forwarded. UTF-8 wire JSON avoids Unicode escape expansion. Backend remains the final validation/authorization authority.

Shared bounded HTTP now rejects duplicate JSON properties and nesting beyond64 levels. Manifest validation further bounds nesting16/schema6. No redirects or external schema retrieval. A failed manifest is not queued and runtime logs the exception type without payload/secrets. Node HTTP remains the established protected LAN protocol; WAN uses configured HTTPS.

## Durable delivery and recovery

Existing SQLite schema2/outbox stores kind=`driver-catalog`, immutable body, identity and scope snapshot (deviceCode, sourceGatewayId, farmId, zoneId, boardType, Pi gatewayId, Backend origin). No migration or rewriting of old rows. Hash is a local retry identity; it is not the Backend canonical manifestHash. Exact repeated polls do not add rows or send periodic heartbeats; LastReportedAt is the time of the last delivered observation, not proof that a node is currently online.

Capabilities are compared within source scope: firmware/driver downgrade or changed static metadata at the same version is rejected. A firmware upgrade queues a new snapshot. demoMode changes can create observations even when static capability hash is unchanged. Queue identity includes the predecessor so toggling demo back to an older value still delivers the change. History is retained; existing database/free-space quota bounds ingestion. No pruning of old reports is introduced.

Delivery verifies the local mapping/origin/reporter still matches, then Backend rechecks current registration. PENDING rows are FIFO per reporter/source/board/origin, including backoff; other sources can proceed. Lost WAN, timeout,5xx and429 retry the original body after5s exponential backoff up to300s (bounded Retry-After supported). Process restart preserves pending payload, order and retry time. Existing process lock prevents concurrent service owners.

400/401/403/404/409/413/422 are HELD. Invalid acknowledgment or revoked/changed local mapping is HELD without claiming success. Backend acknowledgment must match gateway/source/board/firmware/demoMode and contain positive report ID, valid hash, timezone-aware server timestamp and boolean publication-match flag. Only then is the row DONE. Admin publication is never invoked.

Inspect outbox through existing status command or private SQLite inspection; outbox contains no credentials. Stop service before CLI retry/backup. After correcting the actual cause, use the existing command:

```sh
python -m gateway.main --config /etc/pi-gateway/gateway.json retry-held OUTBOX_ID
```

The command retries the same body, not a replacement. Old rows with a newer DONE observation remain HELD with `CATALOG_SUPERSEDED` so manual retries cannot revert Backend state. Do not edit/delete payloads to bypass this. Mapping changes need operator review; restore the original mapping only when still authorized. A newly discovered upgraded manifest can proceed beyond a HELD older observation; permanently rejected history remains available.

## Runtime impact

When enabled, discovery runs every30s and delivery every5s after heartbeat/mission/collection/sync/results/telemetry/video workers. Existing _every backoff applies on discovery error (up to300s). Each invocation handles one node/report; sensor work is bounded2s and Backend request by existing4s deadline. The serial loop can therefore incur bounded extra latency; this is not a real-time guarantee and must be measured on Pi. No network scan, route change, new HTTP client or background thread is added. Aircraft recovery still blocks runtime tick; no readiness/consume/flight behavior changed.

## Deployment and ground acceptance

1. Back up the existing SQLite database with the existing backup command and retain current application/venv/config. Deploy only reviewed Pi code/package; install on Python3.11+ in the existing service venv. This task did not SSH or deploy hardware.
2. Keep the current systemd unit and private EnvironmentFile. Confirm `DRY_RUN=true`, `GROUND_TEST_MODE=true`, camera/media automation disabled. Set source mapping using test gateway identities and an active authorized registration. Enable DRIVER_CATALOG_ENABLED only after that review.
3. Run pytest and `python -m gateway.main simulate` on the bench first. The default demo remains the existing ground sensor/outbox flow. The additional full manifest loopback check is `python -m pytest tests/integration/test_catalog.py -q`.
4. Start the existing service; inspect logs with `journalctl -u pi-gateway -f` (use the installed unit name). Check Admin `/api/admin/sensor-drivers/reports/latest`; a report can legitimately have matchesPublishedManifest=false and must not create a published release.
5. Disconnect WAN while leaving the sensor AP intact; verify local samples/ACK continue and catalog row stays PENDING. Restart service, reconnect WAN, verify one server observation and the unchanged local payload. Test wrong token and revoked registration using isolated identities; ensure no unauthorized observation succeeds.
6. Verify firmware upgrade/downgrade, demo toggle and superseded held retry. Measure sensor collection latency, heap/storage growth and WAN/auth failure logs on actual Pi4/ESP8266. No drone or camera operation is part of acceptance.
7. Rollback: disable DRIVER_CATALOG_ENABLED and stop service before deploying the prior package. SQLite version remains2; prior workers filter outbox by kind and ignore catalog rows. Preserve those rows and backups; do not reset DB or credentials.

Automated tests use mocks/loopback and disposable SQLite/PostgreSQL. They do not prove a real ESP→Pi→deployed Backend network exchange, firmware provenance or hardware performance. See [Phase6 report](../development/PI_DRIVER_CATALOG_SYNC_REPORT.md).
