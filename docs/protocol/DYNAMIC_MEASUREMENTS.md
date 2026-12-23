# Dynamic measurement v2 — firmware 1.3.0

Apply a correctly signed configuration for firmware1.3.0 with `measurementSchemaVersion:2`. Missing or1 keeps legacy v1. Compile-time drivers expose measurement codes; desired `channels` maps each code to the emitted channelCode, and `serial` becomes sensorInstanceCode. One board supports up to two DHT11 instances on distinct GPIOs and one SOIL_MOISTURE on A0. Same sampling interval, existing pin/calibration validation and provisioning HMAC still apply.

The v2 record retains recordId/deviceCode/sequence/timeSynced/measuredAt/uptimeMs/PENDING and adds schemaVersion2, configurationId/configurationVersion/configurationHash, and measurements. Each point contains sensorInstanceCode/channelCode/value/qualityStatus. A finite sample is VALID; an unavailable sample is null/SENSOR_ERROR. The v2 path has no fixed temperature/humidity/soil fields. The v1 adapter retains them for compatibility.

Bounds: at most 5 points; serial/channel ASCII `[A-Za-z0-9][A-Za-z0-9_.:-]{0,63}`; no duplicate channel across sensors; 2048-byte framed-record buffer and3072-byte JSON document. API streams records individually. Provisioning payload stays4096 bytes/envelope6144. Unsupported mappings fail explicitly.

Existing LittleFS record bytes, checksum, identity and sequence high-water files are preserved. Queue recovery reads mixed v1/v2 and never maps an old sample using the new config. Exact previous1.2.0 saved configuration may restore as v1; network provisioning must target1.3.0. Do not downgrade while pending v2 files exist. Corrupt files stop recovery without formatting.

Backend must separately authorize operational channel/physical serial/rental/registration. APPLIED is not permission to collect. Pi versions predating Phase11 cannot ingest v2; upgrade/test Pi before enabling the configuration flag.

## Persistence and installation sampling

Scheduled samples enter LittleFS before collection, even when the Pi is reachable.
The ESP keeps them until an exact ACK. A test request never appends a sample to
this queue. Do not infer operational permission from provisioning, registration
or a successful installation test. Normal scheduled acquisition is independent.

Each deployment keeps its own immutable CRC-protected JSON layout under
`/layouts/<configurationId>.map`. The layout contains the device code, revision,
hash and ordered serial/channel pairs. Publish the layout atomically before its
first record. A new v2 .rec stores a CRC line and a MessagePack array of layout
ID, layout CRC, sequence, measuredAt (zero when unsynced), uptimeMs and values
in layout order. Nil preserves SENSOR_ERROR. Device code and sequence reconstruct
the original recordId, checked against the pending filename. Old JSON records
remain readable. A missing, corrupt or mismatched mapping fails recovery closed.
Remove obsolete layouts only after the pending queue drains. Back up the whole
deployment including layouts and sequence files, never just the .rec files.

The index limit is 512. Free space, metadata, old deployments and the storage
reserve can reduce it. At 60 s, 300 s or 600 s the respective upper bounds are
8 h 32 min, 42 h 40 min or 85 h 20 min. The signed interval wins. Increase it
only when monitoring requirements permit. Queue saturation retains older data.

Authenticated GET /api/node/info advertises installationSampleVersion=1.
During an authorized RUNNING ground session the Pi sends POST
/api/node/installation-sample with JSON cursor and expiresAt (Unix seconds).
Use existing node credentials and provisioning headers. Sign the following
newline-separated fields with the existing provisioning HMAC, no trailing LF.

- GROUND, deviceCode, nonce, configurationId, version, payloadHash, cursor, expiresAt
- Response signature covers SAMPLE, request signature, and the exact recordJson string.

Only an applied v2 revision and synced clock are eligible. The Pi limits each
request to 20 seconds or the session deadline, whichever is earlier. The ESP
rejects windows over 30 seconds. An occupied cursor or cached DHT value returns
busy. Obtain new online permission before trying again. A direct read may defer
the scheduled sampler briefly to avoid reusing a cached DHT value. Only shared
sequence reservation metadata may need a flash write. The test payload resides
in RAM until sent, with no ESP fetch, ACK or replay. If power fails before the
Pi transaction, obtain a fresh authorized reading. Once committed, Pi SQLite
owns retry and receipt reconciliation.

## Hardware verification

1. Check prior pending IDs, free space, sequence cursor and the active configuration.
2. Apply the signed three-serial mapping. Inspect GPIO5, GPIO4, A0 and both DHT pairs.
3. Start an MF01 ground session. Verify the Pi evidence and five channels on the server.
   The test record ID must be absent from /data. Check that earlier pending IDs remain.
4. Check one disconnected DHT independently, soil rail errors and calibrated recovery.
5. In an isolated setup, power-cycle with mixed old/new records. Check old hashes,
   full-queue protection, stack watermark and actual free bytes before testing ACK.

Validation commands:

```text
python tests/run_host.py
pio run -e nodemcuv2 -e nodemcuv2_physical
<Pi Python> tests/pi_provisioning_interop.py --pi-root <Pi checkout>
```

Host mocks cover codec, mixed queue restart, preserved frames after remapping, signed provisioning, invalid/missing values and handler interop. Build RAM/flash totals are static only. Actual free heap/fragmentation during HMAC parsing and serving records, stack headroom, power loss, wiring and calibration require a bench test. No flash/erase/uploadfs or real device operation is part of this phase.
