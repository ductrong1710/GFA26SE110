# Dynamic measurements v2 — Phase 11

## Activation and authority

The existing installation configuration PUT accepts optional `measurementSchemaVersion: 2` alongside `expectedRevision`, `expectedConfigurationVersion` and `sensors`. Omit it for the legacy protocol, or explicitly use `1`. Other values are rejected. The selected version is part of the canonical desired payload/hash and immutable revision history. No new route, database migration or automatic channel creation is introduced.

Firmware 1.3.0 implements v2 for the compiled DHT11 and SOIL_MOISTURE drivers. Publish the matching physical manifest and provision a new revision targeted to that firmware. Each `sensors[].channels` maps a compiled measurement code to a configured channel code; `sensors[].serial` is the physical sensor instance identity. Firmware supports one instance of each driver, at most three emitted points, 64-character ASCII instance/channel codes (`[A-Za-z0-9][A-Za-z0-9_.:-]{0,63}`), one sampling interval, and the existing pin/calibration limits. Backend desired configuration remains more general; an unsupported firmware request fails with an explicit provisioning error, never a silent fallback.

SAVED/APPLIED alone grants no collection right. The operational SensorChannel, InstallationChannelBinding, accepted installation/rental, registration and farm/zone must all permit collection. A dynamic mapping that has no operational binding cannot produce accepted operational readings. Legacy catalog/configuration and dynamic desired configuration remain separate.

## Device record

```json
{
  "schemaVersion": 2,
  "deviceCode": "SENSOR-001",
  "recordId": "SENSOR-001-42",
  "sequence": 42,
  "timeSynced": true,
  "measuredAt": 1796392800,
  "uptimeMs": 9000,
  "state": "PENDING",
  "configurationId": 10,
  "configurationVersion": 2,
  "configurationHash": "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
  "measurements": [
    {"sensorInstanceCode":"DHT-001","channelCode":"canopyTemperature","value":29.5,"qualityStatus":"VALID"},
    {"sensorInstanceCode":"DHT-001","channelCode":"canopyHumidity","value":null,"qualityStatus":"SENSOR_ERROR"}
  ]
}
```

The hash above is illustrative. Record IDs keep the existing non-padded decimal sequence format. No GPS or receipt time substitutes for measuredAt. An unsynchronized sample keeps `timeSynced:false, measuredAt:0`.

## Collection metadata and sync

Device-authenticated `GET /api/device/gateways/{gatewayId}/collection-targets` adds:

```json
{"channels":[{"sensorChannelId":81,"channelCode":"canopyTemperature","sensorInstanceCode":"DHT-001"}]}
```

This array contains currently active, entitled channels. The serial comes from the operational physical binding. A legacy MF02 entitlement without such a binding returns a null instance; it continues to support v1 and cannot authorize v2 by inventing a serial. Pi requires the exact channel/instance pair before committing or ACKing v2. Node credentials and SSID alone are insufficient.

The existing sync route/envelope remains unchanged. Each numeric VALID point becomes one record with optional `sensorInstanceCode`; no Backend driver-name switch is required:

```json
{
  "batchKey":"pi-example-generated-once",
  "missionId":null,
  "records":[{
    "sensorNodeCode":"SENSOR-001","channelCode":"canopyTemperature",
    "sensorInstanceCode":"DHT-001","sourceRecordKey":"SENSOR-001-42",
    "value":29.5,"measuredAt":"2026-12-04T14:00:00Z",
    "collectedAt":"2026-12-04T14:00:01Z","qualityStatus":"VALID"
  }],
  "collectionResults":[],
  "unresolvedRecords":[]
}
```

Backend verifies the real SensorChannel and entitlement at collection time, compares the optional serial, and freezes setup/serial/channel/farm/zone/owner provenance in existing historical fields. The optional property is omitted when null during hash serialization, preserving pre-v2 batch hashes. Existing offline grants retain their original semantics; v2 cannot use an old grant lacking a frozen physical instance. No new Pi offline-grant flow is implemented here.

For unknown time, Pi sends the original v2 object as `unresolvedRecords[].payload`. Null SENSOR_ERROR points also cause the full original object to be archived; valid points in the same record may sync normally. Backend checks every archived v2 point against current authorized channel/instance bindings. Archiving does not manufacture a reading or trigger threshold alerts. Pi marks a source record synced only after all its normal and unresolved outcomes are accepted/duplicate.

## Durability and limits

- Existing v1 queue, SQLite schema, source keys, sequence reservation, original timestamps and mission association stay intact. Firmware 1.3.0 can restore the exact previous 1.2.0 saved configuration as v1; new provisioning must match current firmware. Old queued bytes are not rewritten.
- Pi reads v1 and v2 in the same fetch. It commits SQLite before ACK. Lost ACK, restart or lost WAN response retries the same record/batch identity and payload.
- Pi v2 transport validation allows up to 32 points/16 KiB for future compiled capabilities; current ESP has only three points and a 2 KiB record buffer. Unknown versions, duplicate channel codes, malformed quality/value pairs and missing physical authority are rejected.
- Sync batches are bounded to 1,000 normal records, 100 original records and under the 2 MB HTTP limit. Pi never splits one original measurement across batches. Saved outbox requests are never reprojected after configuration changes; rejected outcomes remain pending/held for investigation.
- Provisioning remains opt-in and uses the separate existing HMAC secret. No secrets are added to records, collection metadata or public configuration.

## Verification and rollout

Run Backend `scripts/Test-Postgres.ps1` with disposable PostgreSQL; Pi `python -m pytest -q` and `python -m gateway.main simulate`; firmware `python tests/run_host.py`, both PlatformIO environments, then `python tests/pi_provisioning_interop.py --pi-root <Pi checkout>` using Pi's virtual environment. The interop uses real compiled handlers but mock transport, sensor hardware and Backend.

Before hardware rollout: back up LittleFS and SQLite, keep identity and sequence files, do not erase flash/uploadfs, verify new physical manifest, provisioning receipt and operational bindings, then fetch one v2 record and inspect per-record Backend outcomes. Retain pending records through failures. Do not downgrade to firmware 1.2.0 while v2 records remain queued: the old codec cannot read them. Power-loss, actual free heap/fragmentation, flash wear, wiring/calibration and RF behavior still need hardware verification. No flight, device flashing or application database migration is performed by Phase 11.
