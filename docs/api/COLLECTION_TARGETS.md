# Collection targets — Phase 8

> Phase12: this document describes the default online path. Explicit [offline-grant mode](OFFLINE_COLLECTION.md) adds separate boot-bound authority for one READY mission; it never treats this endpoint's cached response as an offline grant. Local identity and sync validation remain mandatory.

Pi uses `GET /api/device/gateways/{gatewayId}/collection-targets` with existing `X-Gateway-Code` / `X-Api-Key` headers over the configured HTTPS Backend origin. No endpoint, database schema or ESP8266 protocol changes are required.

The current Backend DTO is `CollectionTargetResponse(sensorGatewayId, sensorGatewayCode, sensorNodeId, sensorNodeCode, farmId, zoneId, latitude?, longitude?)`, inside `{ "success": true, "data": [...] }`. Coordinates are metadata, not flight instructions. The response contains no device token or offline grant.

## Three separate checks

1. **Local trusted devices:** `trusted_nodes` retains `deviceCode`, private `token_env`, `farmId`, `zoneId` and explicit `sourceGatewayId`. Registration and `/info` still verify token and device/farm/zone; peer IP is only a transport address.
2. **Backend collection permission:** the returned `sensorNodeCode` must equal the authenticated local `deviceCode`, `sensorGatewayId` must equal configured `sourceGatewayId`, and farm/zone must match. Never substitute `sensorGatewayCode` for node code. This mapping uses the same explicit source identity as Phase 6 catalog reporting; catalog publication itself grants no collection permission.
3. **Mission scope:** every downloaded target must match an authorized node ID and code, including its local farm/zone binding. One missing target blocks the whole plan without removing targets or changing waypoints. Collection with a mission ID additionally requires that persisted mission to be EXECUTING and contain that node. Ground collection retains `missionId=null`.

Current device mission DTO has no farm/zone fields. These are verified through node identity against the authoritative collection-target response and local registration; Pi does not invent new mission fields. Backend remains responsible for mission/rental/assignment correctness and rechecks sync permissions.

## Refresh and failure behavior

- First service tick after startup and every `COLLECTION_TARGETS_REFRESH_SECONDS` (default 30, integer 1–300), using existing worker retry/backoff on failure.
- Fresh fetch for each mission download, before launch ready, and again before consume intent.
- Fresh fetch before any sensor collection I/O and before each read batch. This is mandatory even if a recent diagnostic snapshot exists.
- Snapshot lives only in memory, expires after the configured interval and is cleared before refresh. It is never an offline permission source or persisted grant.
- Empty 200 means no targets. 401/403, timeout, 5xx, malformed/duplicate identities and missing mappings block new collection. There is no fallback to static trusted-node permission.
- Registration, authenticated metadata/catalog discovery and retry of already committed delivery remain separate. WAN loss keeps existing SQLite/outbox records and leaves new samples on the ESP8266 queue; no ACK is sent for uncollected data. Reconnect permits a new online check. Queue capacity still needs hardware sizing.
- When Backend omits expired Zone A but retains Zone B, only B can be collected. Farm expiry or revoked gateway credentials block both. Pi does not calculate lease dates from a cached list.

The Backend decision is checked at request time; this API has no signed lease/revocation push. An in-flight read cannot be atomically coordinated with a later server-side revoke. Backend sync remains the final check; rejected records are retained, not discarded. Offline collection requires the separate Phase12 grant mechanism, disabled by default.

## Configuration and deployment

Use actual inventory/registration IDs, not these fixture values:

```json
{
  "collection_targets_refresh_seconds": 30,
  "trusted_nodes": [
    {"deviceCode":"SN034","sourceGatewayId":12,"boardType":"ESP8266",
     "farmId":5,"zoneId":8,"token_env":"SENSOR_001_TOKEN"}
  ]
}
```

`sourceGatewayId` is the SENSOR_GATEWAY record, not the UAV gateway or SensorNode ID. `boardType` follows the existing local source mapping validator; driver catalog reporting remains independently disabled by default. Old config without mapping can still start for diagnostics/registration/pending delivery, but operational collection and mission preparation are blocked until the explicit mapping is supplied.

Stop `pi-gateway.service`, preserve the private environment/config and SQLite directory, install the updated Python package, set the mapping and a working WAN profile, then run host tests/simulate before restarting the service. Do not overwrite real `.env`, database or Wi-Fi profiles with samples. See [deployment](../deployment/deployment.md) for systemd paths and commands.

The default `sensor_offline` sample intentionally cannot collect operational data. Set `full_online` or `shared_infrastructure` with measured interface/source addresses for the online check. `diagnose` tests connectivity/heartbeat, not rental permission; an AVAILABLE local AP does not imply authorized collection. Inspect `journalctl -u pi-gateway.service -f` for `COLLECTION_TARGETS_REFRESHED`, `COLLECTION_AUTHORITY_UNAVAILABLE` and identity/scope rejection codes. Logs omit tokens, headers and response bodies.

## Ground acceptance

Run `python -m pytest -q`, `python -m gateway.main simulate` and `python -m gateway.main dry-run`. The demo verifies online-authorized collection, then denied collection during WAN loss, immutable pending delivery after database reopen and no launch consume. Host mocks do not prove hardware performance or live entitlements.

On an isolated test farm with assigned devices: verify the distinct gateway/node codes, valid B vs expired A, revoked registration, wrong credential and disconnect/reconnect. Confirm denied reads leave samples on ESP8266 and that existing pending batches retry with the same key/payload. Validate storage capacity, Linux source routing and real API latency. No actual flight is required or enabled; `AIRCRAFT_CONTROLLER_NOT_CONFIGURED` still blocks flight. Phase 9 provisioning and Phase 12 offline grants are not implemented here.
