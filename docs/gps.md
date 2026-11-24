# GY-NEO6MV2 on the Pi gateway

GPS is disabled by default. Enabling the receiver makes fixes available locally. The operator selects navigation separately for one downloaded mission and revision. Existing Backend approval, session, launch consume and restart recovery still apply. The local mode selection is recorded with calibration and does not modify the Backend DTO.

## UART and source

Use the `gps` section of `config/gateway.example.json`. UART defaults to `/dev/serial0`, 9600 baud, 8 data bits, no parity, one stop bit. Set the port and baud to match the receiver. It must emit GGA and RMC with matching UTC epochs. The Pi clock must be synchronized. Enable the UART and disable its serial login console in Raspberry Pi OS. Verify the carrier board supply and 3.3 V logic compatibility, common ground and GPS TX to Pi RX before powering the board. Check the actual device with `readlink -f /dev/serial0`. [Raspberry Pi UART documentation](https://www.raspberrypi.com/documentation/computers/configuration.html#configuring-uarts)

| Configured source | Physical arrangement | Use |
|---|---|---|
| GATEWAY | Antenna remains with a ground gateway | Records gateway position locally. Aircraft correction is rejected before consume. |
| UAV | Pi and antenna both travel on the aircraft | Local UART supplies aircraft fixes. |
| UAV_LINK | An aircraft-mounted receiver feeds a dedicated serial bridge at the ground Pi | Configure the bridge's actual Linux tty. Check that moving the aircraft moves the reported position and disconnecting the link stops fresh fixes. |

Source selection is a provisioning assertion. NMEA has no aircraft identity. Use a dedicated, verified link for UAV_LINK. For ground service access, install the example `systemd/gps.conf.example` as a drop-in and replace its device path with the resolved tty. Reload systemd and restart the grounded service after editing its configuration. Use the same environment, UART permissions and exclusive process lock as the existing bench workflow.

## Ground checks

1. Keep aircraft motors stopped. With service stopped, run `python -m gateway.main --config /etc/pi-gateway/gateway.json gps-status`. Inspect source, latitude/longitude, UTC epoch, HDOP and COG. In service mode, GPS_POSITION journal entries retain samples with their source.
2. Measure position error at a known reference at the site across repeated observations and realistic antenna/link conditions. Use a conservative horizontal error in metres, including variation over time. The configured flight uses at least 2.5 m plus the observed departure spread. HDOP alone cannot provide this measurement. The manufacturer's 2.5 m figure is a statistical specification, not a guaranteed bound. [NEO-6 data sheet](https://content.u-blox.com/sites/default/files/products/documents/NEO-6_DataSheet_%28GPS.G6-HW-09005%29.pdf)
3. Mark the approved mission forward axis using a measured bearing relative to true north. With Tello powered and grounded, use the existing ground `bench` telemetry to observe yaw before and after turning the nose clockwise by hand through 90°. Account for wrap at ±180°. A positive wrapped change selects yaw sign +1, a negative change selects −1. Return the nose to the marked axis before departure calibration. COG describes travel direction and can remain fixed or noisy at low speed. It is logged separately from nose heading. [u-blox receiver protocol](https://content.u-blox.com/sites/default/files/products/documents/u-blox6_ReceiverDescrProtSpec_%28GPS.G6-SW-10018%29_Public.pdf)
4. For a mission selected for GPS correction, the existing explicit flight invocation additionally accepts `--gps`, `--heading-deg`, `--yaw-sign` and `--gps-error-m`. Supply the measured values. With the aircraft still on its departure mark the gateway averages consecutive fixes, records the origin, yaw and heading in SQLite, and checks the mission ID/revision. Calibration expires after 120 s before takeoff. A revised plan or a positioning fault requires fresh calibration. The service and bench commands stay grounded.

## Interpreting a GPS mission

With GPS enabled, the service and explicit GPS flights log `GPS_POSITION` every 3 seconds on a separate thread. Each valid fix is also saved to SQLite. A missing or stale fix produces a status message without coordinates. Follow the service log with `journalctl -u gateway.service -f -g GPS_POSITION`; an explicit foreground GPS flight writes to its console.

The default setting requires three distinct paired fixes. The navigator transforms each error into the mission frame, checks consecutive observations agree and then uses fresh relative yaw to choose one body-axis movement. Each horizontal command is 20–100 cm. After acknowledgment it waits for GPS measurement time and arrival time after the step, and a subsequent yaw sample. The 32-step default budget includes the return leg. The 20 m default radius includes a margin for the measured uncertainty. Limits are in the sample config. Step intent, measured position, COG and arrival evidence are recorded in `recovery_journal`.

Arrival means the position is within the measured error around a target. Two close waypoints can have overlapping arrival regions. A 20 cm target can therefore be accepted with zero horizontal motion. Use GPS mode only where this tolerance satisfies the mission. It provides neither obstacle detection nor exact landing-pad positioning. The watchdog checks position freshness, fault state and operating radius during flight, including holds and sensor collection. The existing controller handles landing and uncertain-command recovery.

## Verification

Run `python -m pytest -q` and `python -m gateway.main simulate` at the repository root. The simulation uses temporary SQLite, synthesized NMEA and loopback UDP. The GPS example starts 5 m left of the departure axis with the nose turned 90° clockwise. Its JSON reports SDK corrections, final position and arrival tolerance. The test suite also exercises opposite yaw signs, a target 8 m away with a changed heading before the return, noise, old timestamps, signal loss, jump rejection, missing telemetry, range and command budgets, loss of ACK, and a blocked sensor request.

On the Windows host on 2026-11-21, all 178 tests passed in 43.67 s. The legacy simulation completed and synchronized two measurements. The GPS simulation issued three 1 m forward commands and landed 2.0 m from the simulated home point with a 2.5 m tolerance.

Hardware acceptance is pending. Verify actual UART timing, antenna location, GPS error and yaw sign on the ground. If Pi and GPS are aircraft-mounted, measure total payload, mounting stability, center of gravity, power draw, available flight time, interference and antenna reception before any supervised flight. Simulation supplies no measurements for these items.

## Files for this change

| Area | Files |
|---|---|
| Runtime | `gateway/gps.py`, `gateway/config.py`, `gateway/main.py`, `gateway/missions.py`, `gateway/tello.py` |
| Simulation | `mocks/gps.py`, `mocks/tello.py`, `mocks/demo.py` |
| Tests | `tests/test_gps.py`, `tests/test_gps_flight.py`, `tests/test_tello.py`, `tests/test_missions.py`, `tests/test_e2e.py` |
| Configuration and documentation | `config/gateway.example.json`, `systemd/gps.conf.example`, `README.md`, `docs/flight-safety.md`, `docs/gps.md` |
