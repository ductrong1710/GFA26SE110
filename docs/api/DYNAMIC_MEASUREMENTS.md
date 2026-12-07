# Dynamic measurement v2

Pi accepts both legacy v1 (missing schemaVersion or explicit 1) and `schemaVersion:2` from authenticated Sensor Nodes. v2 keeps deviceCode/recordId/sequence/measuredAt/timeSynced/uptimeMs/state, plus configurationId/configurationVersion/configurationHash and a `measurements` array. Every point has exact physical sensorInstanceCode, configured channelCode, numeric VALID value or null SENSOR_ERROR. Channel/instance codes use `[A-Za-z0-9][A-Za-z0-9_.:-]{0,63}`; duplicate channels and unknown schemas fail closed. Pi permits up to32 points/16KiB, independent of compiled driver names. Firmware1.3 currently emits at most3 points.

Before writing v2, `AuthorizedCollectionTargets.require_records` fetches current Backend authority and matches every channel/serial against `channels[{sensorChannelId,channelCode,sensorInstanceCode}]`. Missing metadata or null physical serial cannot authorize v2. Existing v1 remains compatible with older target metadata. Phase12 adds a separately gated [offline grant](OFFLINE_COLLECTION.md); a stale online cache is never an offline permission fallback.

Collection still commits raw payload to SQLite before node ACK. Original IDs, timestamp, mission and collectedAt survive retries. Numeric valid points are projected into generic Backend sync records with optional sensorInstanceCode and the original sourceRecordKey. Unknown time and null sensor errors archive the original payload; partial valid points can sync alongside that archive. Sync completion requires all associated outcomes accepted/duplicate.

No SQLite migration, new environment variable or driver list is required. Batch size obeys Backend's1000 readings/100 raw records/2MB limits without splitting a source record. Existing outbox payload/batchKey is never rebuilt after a remapping or restart. Rejected records remain retained.

Activation is an explicit Backend desired configuration `measurementSchemaVersion:2`, provisioned to firmware1.3.0, after a physical manifest is published. Omission keeps v1. APPLIED alone does not create operational channels/bindings or grant collection rights. Keep provisioning disabled until the installation and operational bindings are ready.

Tests: `python -m pytest -q`, `python -m gateway.main simulate`; from firmware checkout with this Pi virtualenv: `python tests/pi_provisioning_interop.py --pi-root <Pi checkout>`. That interop uses compiled firmware handlers and mock hardware/Backend. Actual Pi/ESP networking, power-loss and free heap need bench verification. Never erase identity/queue to make a test pass.
