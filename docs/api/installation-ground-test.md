# MF01 installation ground test worker

**IMPLEMENTED for an isolated Testing environment.** The worker requires the Backend 2.1 installation scope, including the ReleaseSealedGroundGateway migration. Enable it using the [Pi configuration instructions](../../README.md#mf01-installation-ground-test-backend-21-testing-only). Keep HTTPS and gateway device authentication enabled. The ESP data endpoint supports an optional sequence cursor. No change to schema v2, operational permission or aircraft commands is needed.

## Session and device checks

1. The assigned technician prepares a session for selected ESP inventory serials in an open installation trip. The Backend validates the pending Farm dossier and registrations. The Pi cannot create sessions, extend the window or change the selection.
2. In commissioning mode the managed enrollment worker uses installation-setup-targets only. It does not query collection-targets to authorize enrollment. A pending Farm normally gets HTTP 403 from operational collection and sync. Registration, capability reporting and signed provisioning use their existing workers.
3. The Pi polls GET /api/device/gateways/{gatewayId}/installation-ground-tests/next and persists the PREPARED snapshot. Subsequent polls use /{sessionId}, including after restart. A different origin, execution, job, trip, Farm, Zone, target, registration, mapping or configuration fails closed. A clean database cannot take over an unknown RUNNING session.
4. For each target the worker checks the authenticated ESP registration, /info, /health, /drivers and signed GET /config. It verifies real firmware, non-demo status, node ID, current driver catalog hash, cluster and dynamic configuration IDs, versions and hashes. It compares sensor serial, pins, calibration settings and channel mappings. Firmware APPLIED must agree with the Backend offer. Only the Pi cluster ACK goes to /api/device/installation-configurations/{id}/acknowledge. An outstanding firmware ACK still belongs to the signed provisioning relay.
5. Pi time must be synchronized. The worker sends the real time to the ESP before requesting start. Only a current RUNNING session with canCollect=true, no blockers and a valid server window permits a direct sample or legacy /data read. It checks online authority again before fetching and ACKing. There is no offline fallback. The Backend controls expiry. A network failure delays work, while an explicit invalidation stops new collection.
6. For each ESP the worker requests one new, complete schema-v2 record. Legacy firmware uses the scheduled sampler. It rotates among targets while waiting. A valid record preserves recordId, sequence, measuredAt, configuration provenance, quality and values. All configured serial/channel pairs must occur exactly once in that record. Temperature and humidity must come from the same DHT11. A soil value cannot make an incomplete DHT11 record eligible for ACK. A missing point is different from an explicit SENSOR_ERROR with a null value. The latter is real failure evidence for Backend evaluation. The worker never grades a sensor.
7. The final nonempty records request includes endCollection=true. The worker checks the request ID, canonical payload hash and exact record receipts (r{registrationId}:s{sequence}). Only after every target has a durable batch, every batch has its matching receipts and the server shows SYNCING does it send complete with the full receipt set. A confirmed complete response carries sealedAt. Backend Stage 6 evaluates the sensors and returns VERIFIED or FAILED. Older sealed SYNCING responses remain closed without a pass verdict. A seal alone grants neither flight acceptance nor activation.

## Signed direct sample

When /api/node/info advertises installationSampleVersion 1, the worker checks
the current session online, then calls POST /api/node/installation-sample.
The signed request binds the device, nonce, current configuration ID, version,
hash, cursor and a deadline of at most 20 seconds. The response proof binds
the signed request and exact record JSON. The worker checks the next sequence,
identity, clock and every serial/channel pair. A busy response requires another
online check. An invalid proof cannot trigger a fallback to the operational queue.

The test sample stays in ESP RAM. Pi commits the source and immutable command
together to SQLite before upload. Migration 007 adds node_ack_required, default
1 for all previous samples. Direct samples have node_ack_required=0 and
node_acked=0. They never call /data or /ack. A lost response before local
persistence needs a new authorized sample. After persistence retry uses the
same request ID, payload, timestamps and receipt keys. Keep schema 7 when
updating the service. Back up SQLite with the gateway stopped before upgrading.

## Legacy scheduled sample

- After RUNNING, authenticated GET /api/node/info supplies sequenceCursor. It is an exclusive lower bound for subsequent samples, including any unused sequence reservation skipped by a reboot. It is neither a record count nor permission to ACK a range.
- GET /api/node/data?limit=10&afterSequence=42 returns pending records with sequence greater than 42 in ascending order. The worker checks the echoed afterSequence, each ID and the server time window. Pending records below the cursor remain untouched. A sample before startedAt, including the partial first second, or with timeSynced=false is left in place. A future timestamp triggers CLOCK_UNSYNCED. A full store without a usable sample triggers STORAGE_FAILURE.
- Without a cursor on older firmware, the first read establishes a baseline. A full first page blocks safe access to subsequent samples and returns QUEUE_BLOCKED_BY_OLDER_RECORDS. Do not clear the queue. With a shorter page the worker waits for a new sequence. If an advertised cursor is ignored or changes type, the worker refuses the response.
- The Pi verifies the NodeMCU profile, inventory driver, reported driver version and interface, supported pin, actual field signalPin, signed settings and live configured/health status. A DHT11 needs its digital GPIO and both channels. A soil probe needs adc=A0 and distinct integer wet/dry calibration values strictly within the signed disconnected rails (0..1023). No raw ADC or physical serial is inferred from a percentage. Sensor identity comes from the installation binding and applied configuration. A wiring inspection is still essential.
- Updated ESP firmware supports two DHT11s on separate GPIOs and one analog probe on A0. All three need unique serials and channel names and the same sampling interval. Only READY or READ_ERROR on enabled target drivers is eligible. Live driver health is kept separate from the static catalog hash.

## Recovery and isolation

Migration 005 adds installation_sessions, installation_commands and installation_samples to the same SQLite file. No operational measurement, mission, credential or old outbox row is migrated into a test. The source record and immutable request are committed together before any ESP ACK. Before persistence, a restart establishes a fresh lower bound and may require another sampling period. For legacy queued sources the worker rechecks live configuration, seeks the saved sequence minus one on cursor-capable firmware and only ACKs exact matches. Missing IDs after a lost ACK are not resent to the ESP. The Backend request is replayed with its original ID, content and collectedAt. A missing or incorrect receipt cannot advance completion.

After a lost complete response the worker polls by saved session ID and replays complete to verify its receipt even when /next has moved on. Revoked or expired data stays with the old session. The service never migrates it into a retry. The operational collector refuses an unresolved installation session and refuses a known installation record ID. Inspect identity collisions after a device reset manually. Do not delete SQLite state to bypass them.

The status command reports open_sessions, records, unconfirmed_commands and sealed under installation_ground. Counts include historical rows. Unconfirmed commands on closed sessions are retained for investigation. Resolve the Backend session and credentials with the technician before switching modes. An unavailable session, invalid signature, mismatched configuration or malformed response is never evidence of success.

## Durable outbox and reconciliation (Phase 5)

Back up the gateway database before upgrading. SQLite migration 006 adds delivery and ACK metadata, indexes, integrity triggers and the read-only installation_evidence view. V5 payloads, request IDs, receipts and source records stay in place. Previous receipts have no local confirmation timestamp. Closed unconfirmed commands are held. The older gateway binary rejects a v6 database. Keep the original database, WAL and device identity together. Do not restore an outdated database over newer evidence.

The service owns the data directory. Each logical command has one UUID and immutable JSON, stored in a WAL transaction with synchronous FULL. Session ID, execution ID and origin are frozen. A retry never recalculates collectedAt, remaps a channel or creates another record. There can be at most one unconfirmed command per session.

| Local state | Meaning |
|---|---|
| PENDING | Committed before network I/O, or explicitly released after review |
| SENDING | The attempt has started. A crash here leaves an uncertain result |
| RETRY | A transient error or invalid receipt requires another online check |
| HELD | A rejected POST, missing source before ACK intent, or an unconfirmed closed session needs review |
| RECEIVED | Request ID, command hash, scope, state, batch keys and total session keys were checked and committed together |

1. The Pi checks the frozen source against the stored request and the live Backend session. It saves ACK intent only after re-reading the exact pending source. After response loss it checks the same sequence again. An absent ID without recorded intent stops delivery. This includes ambiguous ACKs during a v5 upgrade. Preserve those records for inspection.
2. The Pi checks online permission after ACK before uploading new records. A reboot during SENDING resumes the same command. Delivery failures use persisted backoff from 2 seconds to 60 seconds, also respecting numeric Retry-After up to one hour. The service scheduler can defer a poll longer. An invalid first receipt can be checked again on the next tick. Definitive 4xx POST responses are held, except 408, 425 and 429. A failed GET never authorizes an upload.
3. A receipt is per source record. The Pi compares both the exact batch keys and the exact cumulative set, including prior confirmed commands. A session GET alone cannot confirm delivery. Only a complete set covering all targets can request sealing. The sealed count reflects confirmed complete commands. Sensor evaluation remains the responsibility of the Backend.
4. When the session closes, the service only replays the original command if the session shows evidence of prior acceptance. It never accesses ESP data for this replay. Otherwise it retains the unconfirmed row with the original session and stops. A new technician retry gets its own session and execution ID.

### Operator checks

Run `pi-gateway --config /etc/pi-gateway/gateway.json status`. The installation_outbox section lists counts and up to 20 unconfirmed commands with open sessions first. It excludes payloads, measured values and credentials. Attempt times are local Unix seconds. Codes include POST_HTTP_409, POST_TRANSPORT, ESP_ACK_INVALID and RECEIPT_INVALID.

Check the Backend history by session and execution ID. Investigate 409 conflicts, the registration, applied firmware hash and saved request ID. Never change a payload or sequence to clear a conflict. For a resolvable failure such as restored authorization on the same open session, stop the service and run `pi-gateway --config /etc/pi-gateway/gateway.json retry-installation REQUEST_UUID`. Restart the service. The command only queues the original held request for the original origin. The next service tick checks the online session before any delivery. Closed held sessions cannot be released this way.

Inspect a protected SQLite backup in read-only mode when a per-channel audit is needed. This view only joins source data and the original session snapshot. Each channel shares the receipt of its source record.

```sql
SELECT execution_id, request_id, record_id, sample_key, serial_id, channel_id,
       configuration_id, configuration_hash, measured_at, collected_at,
       node_acked, delivery_state, receipt_key
FROM installation_evidence
WHERE session_id = :session_id
ORDER BY measured_at, record_id, channel_id;
```

## Replay a paired Backend fixture

Run the isolated Backend installation scenario with SMARTFARM_EXPORT_GROUND_FIXTURE=1 as described in the Backend MF02 handover. From this checkout, use the test environment with assertions enabled and run `python -m tests.verify_ground_contract PATH_TO_GROUND_WIRE_JSON`. Use only the newly generated test export, never a capture from a real gateway.

The replay checks the driver report, applied configuration, DHT11 record, hashes and per-channel SQLite evidence against the Backend responses. It drops the completion response, reopens the temporary database and verifies reconciliation without another sensor fetch. Both transports are simulated. This cannot validate TLS, real radio links, power-loss durability or a physical reading.

## Hardware checklist — UNVERIFIED

- Use an isolated Backend Testing database, a Pi without a mounted UAV, a real approved installation, and separately authenticated ESPs. Confirm WAN routing, HTTPS trust, NTP, storage headroom, AP connectivity and per-node credentials. Never expose credentials in logs or screenshots.
- Check the ESP physical firmware with demo disabled, the actual GPIO and soil calibration, the published manifest and displayed serial. Confirm both cluster ACK and signed APPLIED, then prepare a session through the technician API if the web UI is unavailable.
- Allow at least one configured sampling interval after the Pi first sees RUNNING. Compare the inventory labels with the wiring, check the selected GPIO and board-specific A0 input limits, and compare the reading against an independent reference. Use an isolated lab queue with more than ten retained readings to verify the cursor. Confirm the count and identities of old records are unchanged. Record the firmware build, session, serial, channel, source sequence, measurement time and receipt without credentials.
- Confirm a fresh DHT11 pair and soil reading with original record IDs and timestamps. Compare the Backend record receipts with SQLite. Confirm that unrelated zones, old ESP records and operational readings stay untouched.
- In a controlled lab, interrupt WAN after a saved batch and restart the service. Check exact replay, no duplicate evidence and recovery after a lost complete response. Revoke a registration in a separate session and verify collection stops.
- On a backed-up isolated lab unit, test a controlled restart before ESP ACK, after ESP ACK, and after Backend receipt. Confirm the same request ID and source bytes survive. Test expiry during a WAN outage and verify retained HELD rows do not appear in a technician retry. Physical power loss and SD-card flush behavior need independent validation.
- Verify no operational collection entitlement, flight events or activation. Inspect sealedAt, then disable installation mode only after reconciliation. Hardware power loss, actual RF conditions, the real firmware timing and end-to-end HTTP behavior still need lab validation.
