# ESP32 GPS UDP v1

This is a GPS peripheral link. Pi retains the Backend gateway identity; no aircraft controller is currently configured. ESP32 never registers as a sensor or Backend gateway. UDP destination defaults to 192.168.4.1:5005. GPS stays disabled by default. Serial remains supported; UDP is selected explicitly with source UAV_LINK.

## Envelope and signing

One UTF-8 JSON object per datagram, maximum 768 bytes. Reject duplicate JSON keys, unknown fields, non-integer integer fields, non-finite values, trailing data and non-ASCII payloads. Exact common keys: version, type, deviceId, bootId, sessionId, sequence, uptimeMs, signature. GPS adds nmea. Health adds gpsConnected, gpsFix, wifiRssi. Hello/challenge have no additional fields.

version is integer 1. Types are hello, challenge, gps, health. deviceId matches [A-Za-z0-9_-]{1,32}; bootId is 32 lowercase hex characters from 128 random boot bits. sessionId is empty only for hello; otherwise 32 lowercase hex characters. sequence is integer 1..4294967295, increasing per boot across hello/gps/health. uptimeMs is integer 0..9007199254740991, nondecreasing per boot (ESP32 uses esp_timer_get_time/1000 to avoid millis wrap). Firmware renews boot/session before sequence exhaustion. wifiRssi is integer -127..0. gpsConnected/gpsFix are JSON booleans; fix=true requires connected=true. nmea is an original printable ASCII sentence, length 9..128, without CR/LF. GGA/RMC/GSA/GSV GP/GN sentences are forwarded; invalid quality/no-fix sentences retain their original checksum and reach the Pi parser.

Canonical bytes are ASCII fields joined by LF, with NO trailing LF:

    GPSUDP1
    type
    deviceId
    bootId
    sessionId
    sequence
    uptimeMs
    payload

The version is represented only by GPSUDP1. Decimal integers have no padding/sign except negative RSSI. Payload is nmea for gps; gpsConnected,gpsFix,wifiRssi with booleans encoded 1/0 for health (example 1,0,-62); empty for hello/challenge. Thus hello/challenge canonical bytes end in LF because their final payload field is empty. signature is lowercase hex HMAC-SHA256 over those bytes, using shared secret literal ASCII bytes, 32..128 non-whitespace ASCII characters (codes 33..126). The signature field is not signed. JSON property order is irrelevant. There is no encryption; protect the AP and key separately. Production secrets are never included in vectors/logs.

## Fresh session handshake

ESP32 starts with random bootId and no session. It sends signed hello (empty sessionId) every 2 seconds while awaiting a session; it continuously drains UART and discards GPS not delivered immediately. Pi replies with a signed challenge containing the SAME deviceId, bootId, sequence and uptimeMs as hello and a fresh cryptographic sessionId. Challenge lifetime is 3 seconds. Only the configured allowlisted ID and shared secret can use the receiver. The challenge goes back to the request source IP/port.

ESP32 accepts a challenge only from the configured Pi IP/port, matching the latest outstanding hello bootId/sequence/uptimeMs, with valid HMAC and before its 3-second request deadline. It then uses sessionId in future health/GPS packets. No historical sentences are replayed. Pi promotes a pending session only on a valid signed GPS/health response with the nonce, source peer, sequence strictly greater than hello and nondecreasing uptime. Promotion invalidates the previous fix and starts a fresh NMEA stability window. Sequence is global across health and GPS. Duplicate/out-of-order packets are discarded without refreshing liveness.

A connected ESP32 renews its session every 30 seconds using the same bootId. During renewal it continues the existing session; Pi keeps the active session until proof of the new challenge. Same-boot renewal does not clear a healthy NMEA stream, and promotion must advance the active sequence/uptime too. A new boot or a previously expired link ALWAYS clears the previous fix and increments the receiver fault counter, requiring recalibration for navigation. ESP32 drops its session immediately when Wi-Fi disconnects. Pi restart loses all active sessions and requires a fresh challenge. Old signed hello packets cannot activate a session because the new nonce cannot be answered by captured old packets. Pending challenges are bounded to one per allowed device; at most one challenge per second is issued. Rejected hello requests never clear the current fix.

## Freshness and safety

Health is sent every 3 seconds. Both link traffic and health must remain fresh (default 7 seconds); neither replaces GPS UTC/fix freshness (default 3 seconds). Packet gaps are allowed but never extend GPS age. Pi compares uptime progression with monotonic elapsed time: reject packets lagging by more than 3 seconds or jumping ahead by more than 3 seconds relative to the session anchor; periodically re-anchor through fresh challenge renewal. Delayed data cannot masquerade as current position; existing NMEA UTC checking remains mandatory.

Only authenticated packets from the configured private subnet and actual configured interface enter the NMEA parser. A valid envelope with invalid checksum/coordinates/no-fix/high HDOP is processed by the existing GPS fault mechanism. An authentication failure claiming the ACTIVE device/boot from its bound peer invalidates the fix. Unknown peers/IDs, replayed packets and malformed unauthenticated input are dropped and rate-limited in logs; they do not grant liveness. Missing health, link loss or gpsConnected=false/gpsFix=false invalidate current navigation evidence. No fallback to gateway coordinates or serial is automatic. Receipt of a fresh session is not flight authorization.

UDP uses a single bounded receiver thread and a bounded datagram rate per receiver; never sends flight commands. Start/close are idempotent. Production requires source UAV_LINK, private non-wildcard bind address matching the sensor interface/address/subnet and a separate secret. Loopback is allowed only by explicit test construction, not deployment configuration. Port 5005 must not overlap 8889/8890/11111 or sensor port 80.
