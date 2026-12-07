# Ground hardware acceptance — not yet executed

Target: Pi 4 Model B 4 GB, OS Lite 64-bit; NodeMCU ESP8266 with DHT11 GPIO4/D2 and soil A0. Phase13 implements opt-in Camera Rev1.3 capture and device upload in software; [camera checks](../api/CAMERA_VIDEO.md) remain unverified on hardware. No aircraft controller or physical camera acceptance is claimed.

- [ ] Verify OS, Python, supply voltage/current, storage free space, CPU/RAM/temperature and sustained write behavior.
- [ ] Confirm configured sensor interface by permanent MAC, its own PHY/AP support, DHCP and source route. Keep independent management access during AP changes.
- [ ] Confirm separate WAN or deliberately offline profile; never assume the AP provides Internet. Check `diagnose` and authenticated Backend heartbeat.
- [ ] Provision staging gateway/node identities and separate keys/tokens. Confirm farm/zone and `/api/node/info`; SSID alone is not identity.
- [ ] Collect actual DHT11/soil records. Verify SQLite commit before ACK, lost ACK replay, disk quota, restart and WAN restore with unchanged batch/payload.
- [ ] Verify rejected Backend outcomes stay retained. Review current authorization requirements; Phase 8 checks live collection-targets; offline grants are not implemented.
- [ ] Observe unknown-time data retained as unresolved; do not invent measurement time or offline proof.
- [ ] Run service/bench with no aircraft connected. Flight returns AIRCRAFT_CONTROLLER_NOT_CONFIGURED; both safe flags remain true.
- [ ] Check old recovery journal on a backup fixture; never erase actual uncertain intent to resume service.
- [ ] If GPS is enabled, check UART or authenticated UDP identity, freshness, quality, checksum, disconnect and three-second logs. No movement commands should exist.
- [ ] Validate retained FINALIZED media and hashes before manual human upload; quarantine partial files. Capture has no configured provider; automatic media upload remains disabled.
- [ ] Back up SQLite using the CLI, check integrity and restore an isolated copy. Keep each device's pending queue/identity separate during cutover.

Automated pytest/loopback results cannot validate hardware durability, Wi-Fi range, Linux/systemd permissions, camera compatibility or any aircraft flight envelope.
