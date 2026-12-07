# Dynamic measurement v2 — firmware 1.3.0

Apply a correctly signed configuration for firmware1.3.0 with `measurementSchemaVersion:2`. Missing or1 keeps legacy v1. Compile-time drivers expose measurement codes; desired `channels` maps each code to the emitted channelCode, and `serial` becomes sensorInstanceCode. Supported hardware remains one DHT11 plus one SOIL_MOISTURE. Same sampling interval, existing pin/calibration validation and provisioning HMAC still apply.

The v2 record retains recordId/deviceCode/sequence/timeSynced/measuredAt/uptimeMs/PENDING and adds schemaVersion2, configurationId/configurationVersion/configurationHash, and measurements. Each point contains sensorInstanceCode/channelCode/value/qualityStatus. A finite sample is VALID; an unavailable sample is null/SENSOR_ERROR. The v2 path has no fixed temperature/humidity/soil fields. The v1 adapter retains them for compatibility.

Bounds: at most3 points; serial/channel ASCII `[A-Za-z0-9][A-Za-z0-9_.:-]{0,63}`; no duplicate channel across sensors; 2048-byte framed-record buffer and3072-byte JSON document. API streams records individually. Provisioning payload stays4096 bytes/envelope6144. Unsupported mappings fail explicitly.

Existing LittleFS record bytes, checksum, identity and sequence high-water files are preserved. Queue recovery reads mixed v1/v2 and never maps an old sample using the new config. Exact previous1.2.0 saved configuration may restore as v1; network provisioning must target1.3.0. Do not downgrade while pending v2 files exist. Corrupt files stop recovery without formatting.

Backend must separately authorize operational channel/physical serial/rental/registration. APPLIED is not permission to collect. Pi versions predating Phase11 cannot ingest v2; upgrade/test Pi before enabling the configuration flag.

Validation commands:

```text
python tests/run_host.py
pio run -e nodemcuv2 -e nodemcuv2_physical
<Pi Python> tests/pi_provisioning_interop.py --pi-root <Pi checkout>
```

Host mocks cover codec, mixed queue restart, preserved frames after remapping, signed provisioning, invalid/missing values and handler interop. Build RAM/flash totals are static only. Actual free heap/fragmentation during HMAC parsing and serving records, stack headroom, power loss, wiring and calibration require a bench test. No flash/erase/uploadfs or real device operation is part of this phase.
