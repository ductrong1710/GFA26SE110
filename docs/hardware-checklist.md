# Hardware acceptance record

All items below are NOT TESTED in this session. Record date, firmware/OS versions, operator, observations and retained logs for every completed item. The user requested continued simulation.

- [ ] Pi Zero2W boots Raspberry Pi OS Lite64-bit, SSH keys work, service runs as dedicated user.
- [ ] `iw phy <usb_phy> info` lists AP mode. AP survives reboot and issues DHCP leases to the ESP8266.
- [ ] Stable adapter MAC mappings match configuration. Tello retains its exclusive interface. Sensor/WAN may share the other radio only with an actual verified upstream route; an AP alone has no Internet uplink. Profile A needs a separately verified WAN interface; profile B is explicitly offline; profile C requires a reachable external LAN.
- [ ] Firewall rejects WAN registration and sensor-to-Tello forwarding. Management SSH remains reachable.
- [ ] Real ESP8266 registration succeeds every20s. Disconnect is visible after30s. Invalid token and changed farm/zone fail.
- [ ] All seven readings preserve nulls. Saved record IDs and timestamps match sensor output.
- [ ] Controlled power interruption before/after commit and before ACK causes no missing records. Restore verified SQLite backup on a spare card.
- [ ] Remove WAN, collect offline, restore WAN and verify same batch key, per-record ACK and no duplicate readings.
- [ ] SDK battery and telemetry work in ground mode. Takeoff remains inhibited during boot/restart/bench.
- [ ] Verify Tello height/ToF readings against physical height and surface conditions. Measure command latency and stable landing evidence.
- [ ] Ground video test produces a valid H.264 file using installed FFmpeg/ffprobe. No file or stream appears with recording disabled.
- [ ] Interrupted capture stays quarantined. Disk reserve and video quota stop capture while preserving sensor data.
- [ ] Measure RSS, CPU, microSD writes, temperature and power draw over an extended run. Include20 registered sensors, backlog synchronization and video capture. Compare against512MB RAM and systemd limits.
- [ ] Explicit supervised flight only after ground checks, physical area clearance, sufficient battery and matching Web approval. Test low battery, stale telemetry, abort and recovery in a controlled environment.
- [ ] Observe safe return/landing at route limits and confirm no radio switch while landing is uncertain.
- [ ] Retrieve a FINALIZED short MP4, compare hash, upload as the assigned MF-02 operator, and verify scoped playback/Owner acceptance. Keep automatic device upload OFF until its separate API/recordVideo contract exists.
- [ ] Run `diagnose` with the actual JSON and private environment; retain reports for connected WAN, disconnected WAN, DHCP/address mismatch and wrong route. Confirm ground collection continues while a READY plan waits offline.
- [ ] Test using a separate Pi gateway ID/key and staging farm first; perform staged cutover and ESP32 rollback from `mf02-handoff.md` without sharing an active identity or discarding either gateway's pending queue.
- [ ] Aircraft-mounted use separately validates payload capacity, attachment, center of gravity, interference, supply, endurance and link stability.
- [ ] Keep `DRY_RUN=true` and `GROUND_TEST_MODE=true` initially. Run mock `dry-run` and `simulate`; confirm no physical aircraft connection is used.
- [ ] Verify UART tty, 9600 8N1 default, disabled serial console, board supply/logic levels and common ground. Confirm checksum-valid GGA/RMC/GSA/GSV.
- [ ] Confirm physical source: `GATEWAY` cannot correct aircraft motion. For `UAV`/`UAV_LINK`, moving the grounded aircraft changes the fix and breaking the link stops fresh fixes.
- [ ] Observe >=4 used satellites, GGA quality >=1, fresh GSA 3D mode, HDOP <=4, age <=3 s and 10 s stable data; preferred >=5 satellites / HDOP <=3. Test stale data, checksum faults, impossible jumps and loss without motion.
- [ ] Measure horizontal error and packet range at the site; validate provisional 40 m Wi-Fi range - 15 m error - 10 m margin = 15 m approach radius. Record conditions; assumptions are not guarantees.
- [ ] Verify true-north mission bearing and relative yaw sign. COG is not nose heading. Keep `USE_GPS_ALTITUDE=false`; verify Tello height/ToF separately.
- [ ] Verify 10 identity-checked exchanges over 5 s at >=90% success before collection, successful store-before-ACK and 30 s timeout. Missing RSSI stays unknown; advisory RSSI alone never authorizes collection.
- [ ] Remove WAN and confirm scheduled launch is blocked while ground collection persists. Restore the actual route without releasing Tello, then verify backlog delivery.

## ESP32 GPS peripheral acceptance (not yet hardware-verified)

- [ ] ESP32 HardwareSerial2 RX16/TX17,9600,8N1 reads checksum-valid GPS NMEA; board voltage/logic/common ground verified.
- [ ] ESP32 joins Pi AP and obtains DHCP; UDP5005 reaches intended Pi interface without Tello route changes.
- [ ] Pi authenticates UAV-GPS-01 through fresh nonce session; invalid key/unknown device/replay never gives a usable fix.
- [ ] Outdoors, >=4 satellites, 3D GSA, HDOP<=4 and fresh GGA/RMC stabilize for10s; measure actual horizontal error separately.
- [ ] Move ESP32/GPS on ground while Pi stays fixed; only aircraft-source coordinate changes.
- [ ] Disconnect/reboot ESP32 and unplug GPS; link/health/fix expire, no stale coordinate retransmission; reconnect requires new fix/calibration.
- [ ] Tello SDK bench telemetry and optional video work concurrently on its own Wi-Fi; no takeoff requested.
- [ ] ESP8266 registers and data save-before-ACK works from actual field location. Tello reaching a waypoint does not substitute for ground Pi coverage.
- [ ] Full online or verified shared infrastructure syncs Backend; offline profile stores data and refuses unavailable launch/consume. Restore network only after confirmed ground state.
- [ ] Ground service starts after Pi reboot, starts UDP receiver when enabled, never launches a mission automatically.
- [ ] Synchronize Pi UTC/NTP before GPS validation; recorded prior Pi test found NTP unsynchronized.
- [ ] Weigh ESP32+GPS+independent battery/regulator+wires/mount, measure center of gravity, power sag and flight endurance. Removing Pi does not establish payload suitability.
- [ ] Measure ESP32-to-Pi radio range, GPS precision and Pi-to-ESP8266 reachability separately; preserve verified flight envelope.
- [ ] All ground acceptance complete before explicitly authorized, manually supervised flight. No automatic flight tests.
