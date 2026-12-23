# Configuration provisioning (firmware 1.2.0)

Current firmware uses runtime DeviceSettings for installed identity and the provisioning
secret; the [local setup guide](../deployment/LOCAL_DEVICE_SETUP.md) supersedes source-header
credential installation and rotation instructions below. The HMAC request/response,
driver manifest and measurement contracts are unchanged. Rotation occurs in a physical
setup session authorized by the existing Device Secret, with matching Pi updates.

This documents the Phase10 contract. Firmware1.3.0 retains the wire/authentication contract and adds opt-in `measurementSchemaVersion:2`; new manifests/configurations must target1.3.0. See [Dynamic measurements](DYNAMIC_MEASUREMENTS.md). Stored1.2.0 configs can restore as legacy v1 without rewriting queued records.

Phase 10 adds GET/PUT `/api/node/config`; existing collection/ACK/time/drivers routes remain. Provisioning is disabled without a separate private key.

## Setup

Copy `include/ProvisioningSecret.example.h` to ignored `include/ProvisioningSecret.h`. Set `NODE_PROVISIONING_SECRET` to a random per-node 32..128 character ASCII key matching the Pi trusted node's `provisioning_secret_env`. Never reuse collection token, gateway key or Wi-Fi password. No key is supplied in the public example. Keep Config DEVICE_CODE/NODE_ID/FARM_ID/ZONE_ID equal to installed identity; provisioning refuses to change them. Publish the physical 1.2.0 driver manifest through the existing Backend catalog workflow before selecting it in a desired revision.

## Wire contract

Both routes require valid X-Device-Code/X-Device-Token plus X-Provisioning-Nonce (fresh 32 lowercase hex characters) and X-Provisioning-Signature. GET signs `GET\n<deviceCode>\n<nonce>`. PUT signs `PUT\n<deviceCode>\n<nonce>\n<configurationId>\n<version>\n<payloadHash>\n<payloadJson>`. HMAC-SHA256 over UTF-8, lowercase hex, no final newline. The key never appears in the request.

PUT JSON is `{schemaVersion:1,configurationId,version,payloadHash,payloadJson}`. `payloadJson` is the exact canonical string issued by Backend, not a reserialized object; hash is its SHA256. Limits: 4096 payload bytes, 6144 envelope bytes. Pin maps use canonical numeric strings (e.g. `"4"`) or A0. GPIO notation is also accepted for compatibility.

The handler budgets one JSON workspace, two body-sized strings and 8192 bytes of headroom for Wi-Fi, LittleFS and temporary allocations. A PUT that exceeds the budget returns 503 without APPLIED. The envelope and inner payload reuse the same JSON storage after the metadata and original payload have been copied. The staged readback buffer matches the exact packet length and is freed before driver initialization. The size limits do not guarantee that the current Wi-Fi heap can accommodate a maximum-size request.

For a 503 during installation, check the authenticated node health and the PUT response. A signed GET with status NONE means there is no applied configuration yet. Preserve the queue and LittleFS during a firmware update. Verify the signed APPLIED receipt for the requested version and hash before testing collection. The constrained-heap case in `tests/host/provisioning_api_test.cpp` exercises the DHT11 and soil mapping, restart and pending queue alongside the low-memory rejection case.

Response JSON: `{success:true,configurationId,version,payloadHash,status,errorCode,signature}`. Signature message is `RESPONSE\n<challenge>\n<id>\n<version>\n<hash>\n<status>\n<errorCode>`; challenge is GET nonce or PUT request signature. Status NONE only before a first applied configuration, with id/version 0 and empty hash. APPLIED has empty errorCode. ERROR codes: INVALID_PAYLOAD, HASH_MISMATCH, WRONG_TARGET, STALE_CONFIGURATION, UNSUPPORTED_DRIVER, UNSUPPORTED_CONFIGURATION, PAYLOAD_TOO_LARGE, STORAGE_FAILURE, APPLY_FAILED, CAPABILITY_MISMATCH. Authentication/framing errors use non-success HTTP and must never be forwarded as APPLIED.

## Apply and recovery

Validation checks installed identity, board/firmware, driver version, allowed pin/calibration/channel mapping and bounded intervals. Current v1 output supports one DHT11 and one SOIL_MOISTURE only, using temperature/humidity/soilMoisture. Selected drivers must share interval 2000..86400000 ms; absent drivers are disabled. For multiple instances use [measurement v2](DYNAMIC_MEASUREMENTS.md) and assign a distinct serial, GPIO and channel codes to each DHT11.

The node writes `/node-config.staged` with readback, initializes drivers, atomically writes `/node-config.json`, then sends APPLIED. Failure restores in-memory last-known-good settings; measurement files and reserved sequence remain unchanged. Power interruption before commit recovers the old committed file; interruption after commit recovers the new file. Same id/version/hash retries do not rewrite flash or reinitialize. Older ID or changed content at an existing ID is rejected. A newer global configuration ID may have a new job-local version.

Corrupt committed state is preserved and sampling stops; no filesystem format or guessed identity reset. Operator must inspect/restore a verified backup. DHT.begin cannot detect wiring failure; APPLIED acknowledges configuration initialization, not valid physical readings. Queue overflow/sensor health still use the existing checks.

## Verification and rollout

Run `python tests/run_host.py` and `pio run -e nodemcuv2 -e nodemcuv2_physical`. Host tests compile production handlers/storage orchestration/drivers with mock I/O and the **real SDK BearSSL** C implementation; no crypto stub. Test key under tests/host/stubs is a public fixture and excluded from firmware include paths.

After host compilation, run `python tests/pi_provisioning_interop.py --pi-root /path/to/pi` using the Pi venv. This connects the real Python relay to compiled C++ handlers through a mock transport, checks signed configuration/GET responses, lost node ACK, SQLite reopen and immutable Backend ACK retry in both build modes. Backend transport remains a fixture; separate Backend API tests use PostgreSQL. No Wi-Fi or physical devices are used.

First deployment uses a test identity and physical mode on the ground. Check free heap/stack during largest accepted request, pin changes, ADC calibration, sampling interval, queue continuity across restart, and measured power-loss behavior. Build success does not verify these hardware properties. Flash firmware only, never erase/uploadfs as a provisioning operation.

Rotation is separate maintenance: disable Pi relay, replace node private key and Pi environment key together, flash firmware without erasing LittleFS, restart Pi, verify signed GET with new key and rejection of old key, then enable relay. Keep IDs, config, queue, sequence and high-water unchanged. HTTP remains LAN plaintext: HMAC authenticates configuration and ACK but does not encrypt existing collection headers.
