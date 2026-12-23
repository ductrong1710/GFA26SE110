# Local Device Setup Portal

## Common firmware and safety boundary

Build one `nodemcuv2_physical` binary for physical ESP8266 nodes. Identity and Gateway
credentials come from the assigned Pi or the supervised phone fallback. Keep them out of source.
The demo environment remains explicitly simulated sensor input.

The manual phone fallback AP is **open, without a Wi-Fi password**.
Anyone nearby can connect while setup is active. HTTP on this AP is not encrypted;
configure only in a physically controlled area. Initial setup can be claimed by
any connected client. Existing-device updates additionally require its current
Device Secret, but this does not encrypt that secret over the radio.

## Prepare a genuinely new board

Firmware never formats LittleFS, even if the flash appears blank. A missing or
unmountable filesystem stops startup and preserves bytes. Prepare a filesystem
once, under technician control, before first boot. For the pinned NodeMCU 4 MB
`eagle.flash.4m1m.ld` layout only: filesystem offset `0x300000`, size `0xFA000`,
block 8192, page 256. Confirm the physical board and flash geometry first.

`tools/prepare_blank_littlefs.py --mklittlefs <mklittlefs executable> --output <new image path>`
creates an empty image on the PC. It does not open a serial port or write hardware.
A technician may flash that image to the verified filesystem partition of a
**new, unused board only**, using the supported board flashing procedure. Firmware
upload subsequently must preserve that partition. Never use erase/uploadfs/empty
images on an established node, even if its queue currently appears empty.

## Wireless enrollment via Pi

Power a new board with prepared LittleFS. The first ten minutes expose only
SmartFarm-Link-XXXXXX on channel 6 at 192.168.8.1. The AP is open. The local
link endpoints accept only a bounded enrollment exchange. The browser remains on SmartFarm.
Select the correct inventory serial and Chip ID. Compare seven groups of LED flashes,
each from one to five, starting after the long gap. If all match, confirm in the web UI
and press FLASH for about one second after a full cycle. Never press FLASH for
an unexpected session. A mismatch, cancellation or timeout requires a fresh exchange.
Power cycle an unconfigured board to try again. Do not hold FLASH during reset.

The Pi commits to its ephemeral public key before the board returns its own.
X25519 and HKDF-SHA256 bind the session, Chip ID and both public keys. The displayed
sequence must be compared by the operator. One AES-GCM ciphertext per ephemeral
key carries the schemaVersion 1 fields. A separate receipt follows successful
DeviceSettings readback. The Link AP closes on reboot. The normal registration,
manifest and signed provisioning steps still apply. The radio protocol has host
interoperability tests and needs hardware validation and independent security review.
A nearby station can disrupt enrollment. Never use the manual portal in an untrusted area.

## Configure from a phone

1. After boot, hold FLASH for five seconds to switch to the manual portal. Join `SmartFarm-Setup-{ChipID}` without a password.
2. Keep the phone on that Wi-Fi despite its “no internet” warning. Open
   `http://192.168.4.1` explicitly; captive-portal auto-opening is not required.
3. Enter the installed Device Code, Node ID, Farm ID, Zone ID, Gateway SSID and
   Wi-Fi password, Gateway Base URL, Device Secret and separate Provisioning Secret.
   Obtain these from the authorized installation record and Pi trusted-node setup.
4. Use the existing LAN HTTP Gateway URL. HTTPS is not supported by the current
   ESP registration transport; no silent TLS fallback is provided. Gateway Wi-Fi
   password remains required (8–63 characters); the open AP rule applies only to setup.
5. Save. Firmware validates and atomically persists settings with readback before
   acknowledging success. The AP closes and the board restarts into STA operation.
   A save acknowledgement confirms persistence, not successful Gateway association.
6. Verify registration and real sensor readings from the Pi. A wrong Gateway Wi-Fi
   password causes bounded STA retries, never an automatic setup AP or data deletion.

## Maintenance button and wiring

Use the NodeMCU FLASH button / GPIO0 to GND with the pull-up retained. Hold it for
five seconds **after normal boot**, then release, to open a ten-minute setup window.
Holding GPIO0 low during power-on/reset enters the ESP ROM bootloader instead.
Do not connect 5 V to a GPIO. Existing DHT11 remains GPIO4/D2 and soil input A0;
confirm board-specific ADC voltage limits and wiring before power is applied.

After installation the four identity fields are immutable through the portal.
Leave secret inputs blank to retain them when updating a configured node; supply
the current Device Secret to authorize the update. Coordinate credential rotation
with the Pi trusted-node configuration, and verify signed configuration GET after
rotation. Stored sensor configuration and measurement schema are unchanged.

## Corruption, legacy devices and reassignment

`/device-settings.json` contains versioned JSON and integrity metadata. Staged and
temporary files are not authoritative. Corrupt committed settings stop operation;
the portal cannot overwrite them as a fresh installation. Queue files, `/identity`,
`/sequence0`, `/sequence1` and signed sensor configuration remain intact.

An existing pre-portal device without DeviceSettings is deliberately locked when
queue/sequence/provisioning evidence exists. It must not be treated as a new board.
Before upgrading such a device, export and verify a full filesystem backup and
record its exact original identity and Pi credentials. A supervised migration
must add matching settings to that preserved filesystem; this release does not
provide an automatic legacy migration or identity-reassignment endpoint.

Reassignment is a separate administrative operation: retire the old installation,
retain its backup/history and reconcile outstanding records before provisioning
a distinct new identity. Do not relabel pending records or reset sequence high-water.
If those steps cannot be completed, keep the original device blocked.

## Physical acceptance — not yet executed

- Test phone layout and keyboard on Android/iOS; verify AP open and ten-minute expiry.
- Validate first setup, reboot after save, wrong password, Gateway loss and physical reopening.
- Verify the operational API is absent on the setup session and secrets are absent from GET/logs.
- Compare queue bytes and sequence reservations before/after maintenance and power interruption.
- Exercise signed provisioning and mixed v1/v2 collection/ACK through the actual Pi.
- Measure live heap, fragmentation and stack watermark while serving the form, saving maximum
  inputs and subsequently applying maximum-size signed sensor configuration.
- Power-cut during staged write and final rename, using a dedicated test node and retained backup.

Host tests and compiler RAM/flash reports do not prove physical flash atomicity,
radio behavior, sensor wiring, phone rendering or end-to-end field operation.

## Software verification — 2026-12-09

- `python tests/run_host.py`: 22 executions from 17 sources passed, including new
  persistence, portal, runtime identity and Wi-Fi retry tests. After the final
  whitespace-token fix, settings and portal tests were rerun and passed.
- `python tests/pi_provisioning_interop.py --pi-root <current Pi checkout>`:
  four scenarios passed (demo/physical signed relay recovery and v2 collection).
  This uses the real Pi relay and compiled firmware handlers with mock transport
  and temporary SQLite, not a physical radio or Backend server.
- `platformio run -e nodemcuv2 -e nodemcuv2_physical`: both final builds passed.
  Demo static RAM 48,080/81,920 bytes; flash 413,779/1,044,464 bytes.
  Physical static RAM 48,488/81,920 bytes; flash 416,243/1,044,464 bytes.
- Offline filesystem preparation produced a 1,024,000-byte empty image in a
  temporary PC directory. No serial port was opened and no image was flashed.
- Independent source review found and fixed whitespace-padded Device Secret
  acceptance (HTTP headers trim whitespace). Regression rejects the input without
  silently changing it or writing files. Final diff whitespace check passed.

The button/NodeApp restart interaction has build and source-review coverage only;
portal lifetime and Wi-Fi retry behavior have host coverage. Live heap/stack under
Wi-Fi load, physical power interruption and mobile browser usability remain UNVERIFIED.


## Quick Setup from SmartFarm (schemaVersion 1)

Manual Setup remains available. For an installed and authorized node, the Pi operator first publishes its current trusted-node configuration using `python -m gateway.main --config /etc/pi-gateway/gateway.json publish-setup DEVICE_CODE`. An Administrator opens the Sensor Node detail page and selects **Copy cấu hình ESP8266**, then **Sao chép JSON cấu hình**. Website clipboard requires HTTPS (or localhost).

1. Open the existing bounded setup window using the documented physical/authenticated maintenance procedure. Connect to SmartFarm-Setup-{ChipID} and browse http://192.168.4.1. The AP remains open under the existing configuration; perform setup in a trusted location.
2. Paste the entire JSON into Quick Setup. Required keys: schemaVersion (integer 1), deviceCode, nodeId, farmId, zoneId, gatewaySsid, gatewayPassword, gatewayBaseUrl, deviceSecret, provisioningSecret. IDs must be integers. No pins, driver definition or measurement mapping belong here.
3. On an already configured device, enter its current Device Secret in the authorization field. Preview uses POST /api/setup/preview with the same origin, CSRF, rate limit, heap guard, authentication and DeviceSettings validation as Save. It performs no write and returns no secrets. JSON is limited to 2048 bytes. Preview fills the manual fields, masks credentials and clears pasted text; verify node/farm/zone before Save.
4. Select Save and restart device. The existing atomic write/readback commits /device-settings.json, then AP stops and the device reboots into STA. Identity fields cannot change. Invalid JSON/version/identity/authorization/persistence leaves existing settings and pending measurements intact. Manual Save remains backwards-compatible without schemaVersion; Quick Preview requires version 1.
5. Clear the phone clipboard. Check actual STA connection, Pi registration, signed configuration ACK and measurements on SmartFarm. Wrong AP password requires the existing physical/authenticated setup procedure, not an automatic unsecured fallback. Do not format LittleFS or uploadfs to retry.

Preview is not proof of Wi-Fi reachability or provisioning success. There is no hardware end-to-end result yet. ESP8266 RAM/flash build reports and host tests are software evidence only; validate power-loss recovery and queued-data preservation on a supervised test board before deployment.

### Copy from an installation job
The assigned technician can obtain the same schemaVersion 1 JSON from Installation → Devices → Connections → the ESP8266 card in its Zone. First confirm placement and save the sensor cluster mapping. The Pi operator publishes existing trusted credentials using `python -m gateway.main --config /etc/pi-gateway/gateway.json publish-setup DEVICE_CODE --job-id JOB_ID`. The Backend limits this export to the current installation; it does not activate operational collection. Paste/Preview/Save, current-secret authentication, identity locking and queue preservation are unchanged. Hardware verification is still required; no firmware protocol change is needed for this integration.

### Simplified installation wizard
The technician now uses Configure → Connect → Verify in SmartFarm. With the Pi managed setup feature enabled by the administrator, no per-device SSH/publish command is needed. The same ten-field JSON reaches Quick Setup; DeviceSettings validation, current-secret authorization for an already configured device, identity lock, atomic persistence and signed configuration remain unchanged. In Quick Setup, installation requires the deliberate Preview/Save action. Nothing in this change proves physical registration or ACK; test on a supervised board before deployment. No LittleFS format or queue reset is needed.

## Moving an approved returned board to another Pi

Keep LittleFS intact. After boot, hold FLASH for 2.5 to under 4 seconds and release. A healthy queue is required. This opens a temporary SmartFarm-Link AP and pauses the old connection and sampling. The normal five-second manual portal still locks identity. Compare all seven LED groups with the assigned technician's page, confirm online and briefly press FLASH after one complete cycle. Only then can the board prove its prior enrollment and accept an encrypted transfer permit bound to that exchange and all destination fields. Missing approval, a different board, an invalid permit or storage failure blocks the move. On timeout the previous configuration resumes. A successful move reboots with a higher node ID, a separate storage namespace and the previous sequence reservation. Do not erase the filesystem or resend old readings to the new farm. Verify registration, signed configuration and a new measurement separately. Hardware and power-cut validation remain outstanding.
