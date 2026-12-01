# Aircraft GPS: ESP32 UDP and compatible serial input

GPS is disabled by default; `DRY_RUN=true` and `GROUND_TEST_MODE=true` are the deployment defaults. Run `python -m gateway.main dry-run` without credentials for mock GPS approach and sensor collection using temporary SQLite, synthetic GPS and loopback devices. It does not open a physical aircraft connection. Enabling the receiver makes fixes available locally. Navigation is selected separately for one downloaded mission and revision. Existing Backend approval, session, launch consume and restart recovery still apply.

Copy `.env.example` to the project `.env`, or place `.env` beside the selected JSON. Settings read the project file first, then the adjacent file; process environment overrides both and matching JSON settings. Values are literal without shell expansion. Never commit or print `.env`. Production systemd uses private `/etc/pi-gateway/gateway.env` (0600) through `EnvironmentFile`.

## ESP32 on the aircraft, Pi on the ground

Use `config/gateway.udp.example.json`, then explicitly set GPS_ENABLED=true, GPS_SOURCE=UAV_LINK, GPS_TRANSPORT=udp and the private GPS_SHARED_SECRET. Bind host matches the sensor/AP address; UDP5005 is separate from Tello ports. The GPS device ID is an allowlist entry, not a Backend gateway or sensor ID. ESP32 TX/RX configuration and firmware wiring are documented in the ESP32 worktree. It forwards GGA/RMC/GSA/GSV at the receiver's actual rate and health every3s.

The signed challenge exchange prevents captured packets establishing a live session after reboot. Device loss, stale GPS or missing heartbeat invalidates navigation evidence. Receiver logs GPS_UDP_STARTED, GPS_DEVICE_CONNECTED/DISCONNECTED, GPS_FIX_VALID/INVALID, GPS_STALE, GPS_PACKET_REJECTED, GPS_AUTH_FAILED; repetitive events are limited to one per3s per type. GPS_POSITION remains every3s. See [wire protocol](gps-udp-protocol.md).

UDP never opens /dev/serial0; Pi needs no UART wiring or serial device permissions. Keep PrivateDevices=true; install the optional serial systemd drop-in only for serial. `gps-status` waits for a stable authenticated fix and includes link identity/last packet/RSSI; absence or failure is not fabricated as a current position. Stop the service before running it because commands share the data-directory lock and UDP port.

Pi remains stationary. Its sensor radio must directly reach ESP8266; the UAV's GPS approach does not improve Pi-to-sensor coverage. Keep the existing arrival/collection distinction and bounded retries.

## UART compatibility and source

Use the `gps` section of `config/gateway.example.json`, overridden by `GPS_ENABLED`, `GPS_SOURCE`, `GPS_SERIAL_PORT` and `GPS_BAUD_RATE` in `.env`. UART defaults to `/dev/serial0`, 9600 baud, 8 data bits, no parity, one stop bit. Set the port and baud to match the receiver. It must emit GGA and RMC with matching UTC epochs, GSA for 3D mode and GSV for visible satellite/signal reporting. The Pi clock must be synchronized. Enable UART and disable its serial login console. Verify carrier board supply and 3.3 V logic compatibility, common ground and GPS TX to Pi RX before powering the board. Check the actual device with `readlink -f /dev/serial0`. [Raspberry Pi UART documentation](https://www.raspberrypi.com/documentation/computers/configuration.html#configuring-uarts)

| Configured source | Physical arrangement | Use |
|---|---|---|
| GATEWAY | Antenna remains with a ground gateway | Records gateway position locally. Aircraft correction is rejected before consume. |
| UAV | Pi and antenna both travel on the aircraft | Local UART supplies aircraft fixes. |
| UAV_LINK | Aircraft ESP32/GPS sends authenticated UDP to ground Pi; legacy dedicated serial bridge remains supported | Select transport=udp for ESP32, or serial for the bridge. Verify moving the aircraft changes the fix and disconnecting the link stops freshness. |

Source selection is a provisioning assertion. NMEA alone has no aircraft identity; UDP authenticates the provisioned ESP32 identity, which still requires physical installation verification. Use a dedicated verified link for the legacy serial UAV_LINK. For ground service access, install the example `systemd/gps.conf.example` as a drop-in and replace its device path with the resolved tty. Reload systemd and restart the grounded service after editing its configuration. Use the same environment, UART permissions and exclusive process lock as the existing bench workflow.

## Ground checks

The default quality gate requires at least 4 used satellites, GGA fix quality >=1, fresh GSA 3D mode, HDOP <=4, fix age <=3 seconds and 10 seconds of stable acceptable data. Preferred quality is >=5 satellites and HDOP <=3. Four satellites alone do not prove a 3D fix. The receiver checks checksums, bounds, speed, jumps and freshness before applying the 5-sample median position filter; a filter cannot make an invalid observation valid. GSV visibility and signal values are diagnostic. Configure `GPS_MIN_SATELLITES`, `GPS_PREFERRED_SATELLITES`, `GPS_MIN_FIX_QUALITY`, `GPS_REQUIRE_3D_FIX`, `GPS_MAX_HDOP`, `GPS_PREFERRED_HDOP`, `GPS_STABLE_SECONDS`, `GPS_MAX_AGE_SECONDS` and `GPS_FILTER_WINDOW_SIZE` in `.env`.

`USE_GPS_ALTITUDE=true` is rejected. Altitude commands continue to use the existing Tello height/ToF path. A real flight additionally requires explicitly setting both `DRY_RUN=false` and `GROUND_TEST_MODE=false`; ground status, diagnose and bench commands remain available with dry-run enabled.

1. Keep aircraft motors stopped. With service stopped, run `python -m gateway.main --config /etc/pi-gateway/gateway.json gps-status`. Inspect source, latitude/longitude, UTC epoch, HDOP and COG. In service mode, GPS_POSITION journal entries retain samples with their source.
2. Measure position error at a known reference at the site across repeated observations and realistic antenna/link conditions. Use a conservative horizontal error in metres, including variation over time. The configured flight uses at least 2.5 m plus the observed departure spread. HDOP alone cannot provide this measurement. The manufacturer's 2.5 m figure is a statistical specification, not a guaranteed bound. [NEO-6 data sheet](https://content.u-blox.com/sites/default/files/products/documents/NEO-6_DataSheet_%28GPS.G6-HW-09005%29.pdf)
3. Mark the approved mission forward axis using a measured bearing relative to true north. With Tello powered and grounded, use the existing ground `bench` telemetry to observe yaw before and after turning the nose clockwise by hand through 90°. Account for wrap at ±180°. A positive wrapped change selects yaw sign +1, a negative change selects −1. Return the nose to the marked axis before departure calibration. COG describes travel direction and can remain fixed or noisy at low speed. It is logged separately from nose heading. [u-blox receiver protocol](https://content.u-blox.com/sites/default/files/products/documents/u-blox6_ReceiverDescrProtSpec_%28GPS.G6-SW-10018%29_Public.pdf)
4. For a mission selected for GPS correction, the existing explicit flight invocation additionally accepts `--gps`, `--heading-deg`, `--yaw-sign` and `--gps-error-m`. Supply the measured values. With the aircraft still on its departure mark the gateway averages consecutive fixes, records the origin, yaw and heading in SQLite, and checks the mission ID/revision. Calibration expires after 120 s before takeoff. A revised plan or a positioning fault requires fresh calibration. The service and bench commands stay grounded.

## Interpreting a GPS mission

With GPS enabled, the service and explicit GPS flights log `GPS_POSITION` every 3 seconds on a separate thread. Each valid fix is also saved to SQLite. A missing or stale fix produces a status message without coordinates. Follow the service log with `journalctl -u gateway.service -f -g GPS_POSITION`; an explicit foreground GPS flight writes to its console.

After the initial 10-second stability gate, each correction requires three distinct paired fixes. The navigator transforms each error into the mission frame, checks consecutive observations agree and then uses fresh relative yaw to choose one body-axis movement. Each horizontal command is 20–100 cm. After acknowledgment it waits for GPS measurement time and arrival time after the step, and a subsequent yaw sample. The 32-step default budget includes the return leg. The 20 m default radius includes a margin for the measured uncertainty. Limits are in the sample config. Step intent, measured position, COG and arrival evidence are recorded in `recovery_journal`.

The collection approach radius is separate from the operating limit around departure. Its default is `15 m = 40 m Wi-Fi reliable range - 15 m combined UAV-and-sensor GPS error budget - 10 m safety margin`. Set `TARGET_RADIUS_METERS`, `WIFI_RELIABLE_RANGE_METERS`, `GPS_ERROR_BUDGET_METERS` and `NAVIGATION_SAFETY_MARGIN_METERS` in `.env`. If the radius is omitted it is derived; an explicit value must be positive and no larger than that bound. These are provisional site assumptions, not guaranteed GPS accuracy or Wi-Fi coverage. Measure horizontal error and reliable packet delivery with the actual antenna, obstructions and orientation. HDOP is dimensionless and does not establish metre accuracy.

The current Backend target contract identifies deviceCode and waypointId, without a separate sensor GPS coordinate. The navigator derives the target latitude/longitude from the approved localX/localY waypoint, calibrated departure origin and true-north heading. The operator must verify that waypoint represents the sensor collection area. It does not substitute an unapproved sensor position.

GPS guides an approach into expected communication range. The gateway can stop approach early when the intended registered sensor passes communication probes. Reaching the radius alone does not establish successful collection: the gateway waits for a usable link, retrieves records, stores them durably and acknowledges them. Defaults are 10 identity-checked exchanges spanning 5 seconds, at least 90% success, and a 30-second data timeout. Configure `WIFI_STABLE_SECONDS`, `WIFI_TEST_PACKET_COUNT`, `WIFI_MIN_PACKET_SUCCESS_RATE` and `WIFI_DATA_TIMEOUT_SECONDS`. Advisory RSSI levels are -65/-70/-75 dBm via `WIFI_PREFERRED_RSSI_DBM`, `WIFI_TARGET_RSSI_DBM` and `WIFI_REFERENCE_RSSI_DBM`; unavailable RSSI is reported as unknown and never fabricated. Existing AP-client registration is used without association switching.

Return-to-home retains the measured arrival uncertainty rather than the collection approach radius. Neither approach nor return provides obstacle detection or exact landing-pad positioning. The watchdog checks freshness, fault state and operating radius throughout flight, including holds and collection; the controller retains landing and uncertain-command recovery.

## Verification

Run `python -m pytest -q` and `python -m gateway.main simulate` at the repository root. The simulation uses temporary SQLite, synthesized NMEA and loopback UDP. The GPS example starts 5 m left of the departure axis with the nose turned 90° clockwise. Its JSON reports SDK corrections, final position and arrival tolerance. The test suite also exercises opposite yaw signs, a target 8 m away with a changed heading before the return, noise, old timestamps, signal loss, jump rejection, missing telemetry, range and command budgets, loss of ACK, and a blocked sensor request.

Also run `python -m gateway.main dry-run` to exercise the GPS-assisted collection path with mock devices and shortened test timing. Inspect its reported approach, connection, stored readings and landing results. Test timing does not validate real UART, Wi-Fi or aircraft timing.

Hardware acceptance is pending. Verify actual UART timing, antenna location, GPS error and yaw sign on the ground. If Pi and GPS are aircraft-mounted, measure total payload, mounting stability, center of gravity, power draw, available flight time, interference and antenna reception before any supervised flight. Simulation supplies no measurements for these items.

## Files and current verification

See [GPS/Wi-Fi approach handoff](gps-approach-handoff.md) for the exact changed-file inventory, tests and remaining hardware checks. `recovery_journal` records GPS_APPROACH distanceM/radiusM, calibrated coordinates, link acquisition, collection counts and mission transitions. Periodic GPS_POSITION logs include used/visible/signal satellite counts, fix quality/type, HDOP/PDOP/VDOP and sample age. Sensor-link logs include identity, success rate and advisory RSSI.
