# GPS input and local monitoring

GPS remains optional and disabled by default. IoT Phase 1 removes GpsNavigator and aircraft position correction; receiver fixes do not issue movement commands. `dry-run` is now the ground collection demo, not a GPS flight simulator. Standalone NMEA/UDP unit tests preserve receiver coverage.

Configure JSON or `.env` (project file, adjacent file, then process environment precedence). Production systemd uses private `/etc/pi-gateway/gateway.env`. Never log or commit credentials.

| Setting | Default |
|---|---|
| GPS_ENABLED / GPS_SOURCE / GPS_TRANSPORT | false / GATEWAY / serial |
| GPS_SERIAL_PORT / GPS_BAUD_RATE | /dev/serial0 / 9600, 8N1 |
| GPS_MIN_SATELLITES / GPS_PREFERRED_SATELLITES | 4 / 5 used satellites |
| GPS_MIN_FIX_QUALITY / GPS_REQUIRE_3D_FIX | 1 / true |
| GPS_MAX_HDOP / GPS_PREFERRED_HDOP | 4 / 3 |
| GPS_STABLE_SECONDS / GPS_MAX_AGE_SECONDS | 10 / 3 |
| GPS_FILTER_WINDOW_SIZE | 5 |
| GPS_BIND_HOST / GPS_UDP_PORT | 192.168.4.1 / 5005 |
| GPS_DEVICE_ID / GPS_HEARTBEAT_TIMEOUT_SECONDS | UAV-GPS-01 / 7 |

UART validates checksum, paired GGA/RMC UTC, active RMC, GSA 3D, GSV visibility/signal, bounds, age, monotonic timestamps and unreasonable jumps before filtering. HDOP is not meters; COG is not stationary nose heading. GPS altitude is not used to control aircraft. Five used satellites and HDOP 2.1 are accepted after the other quality/stability checks pass.

For serial, verify supply/3.3 V logic/common ground, GPS TX to Pi RX, actual tty, enabled UART and disabled serial login console. Install the existing `systemd/gps.conf.example` drop-in with the resolved device path and permissions. Hardware wiring has not been tested in this phase.

UDP uses the existing separate ESP32 GPS identity and secret, source UAV_LINK and sensor subnet/interface binding. Use `config/gateway.udp.example.json` and explicitly enable GPS only after configuring a separate 32–128 ASCII secret. Keep systemd PrivateDevices=true for UDP; it opens no UART. See [wire contract](../api/gps-udp-protocol.md) for HMAC, challenge, session, replay and bounded datagram rules. GPS never becomes a sensor measurement or Backend gateway identity.

`GATEWAY`, `UAV` and `UAV_LINK` retain their source labels for compatibility and observation only. Physical placement must match the label; none enables flight. `gps-status` waits for valid receiver data; service logs position/quality or rejection every three seconds. Stop service before standalone status to avoid sharing the port/process lock. Test disconnect, stale data, wrong secret and reboot on the ground.

Legacy GPS correction fields `max_radius_m`, `sample_count`, `max_steps` in JSON are ignored with deprecation warnings. Shared quality/math and navigation budget configuration remain for compatibility; TARGET_RADIUS_METERS and Wi-Fi/error budgets currently drive no flight. USE_GPS_ALTITUDE must remain false. Future navigation requires its own approved controller and safety envelope.
