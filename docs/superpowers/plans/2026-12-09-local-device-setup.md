# Local Device Setup implementation plan

**Goal:** One common ESP8266 firmware, configured through a phone without rebuilding per-node identity.

**Architecture:** DeviceSettings owns immutable installed identity and mutable connection credentials; ConfigurationManager retains signed sensor provisioning. NodeApp loads settings before queue recovery. SetupPortal owns an exclusive, bounded SoftAP session and never exposes operational API secrets. Existing RecordStore atomic publication is reused.

**User-approved constraints:** Preserve queue, sequence reservations, provisioning signatures, driver registry and measurement v2. Never automatically format LittleFS. Both PlatformIO environments remain supported. No hardware deployment or fabricated hardware results.

**Updated decision:** The user explicitly requested an open setup AP with no Wi-Fi password. This supersedes the original WPA2/password requirement. First installation is physically supervised; subsequent saves require the existing device secret as well as a physical setup window. HTTP over this open network does not provide confidentiality against nearby observers.

## Tasks

- [x] DeviceSettings: bounded JSON, integrity validation, atomic staged/readback save, immutable identity, corrupt/legacy fail-closed behavior; MemoryStore fault and restart tests.
- [x] Runtime: replace direct identity/credential references throughout authentication, signing, registration and record/queue serialization. Gate startup on validated settings; physical button, AP/STA lifecycle, no automatic AP on network failure. Remove auto-format.
- [x] Portal: self-contained accessible phone form, AP-only HTTP, CSRF and host checks, no secret readback/logs, authenticated maintenance updates, bounded request sizes and session lifetime; handler tests.
- [x] Integration: host regression suite, both demo/physical firmware builds, static RAM/flash measurements, docs and physical acceptance checklist. Preserve local user changes in the original checkout.

## Recovery policy

Missing settings on a genuinely new initialized filesystem enters setup. Existing queue/provisioning evidence without settings requires supervised legacy migration; no identity guess or reset. Corrupt committed settings stop operation and preserve files. A successful save persists before restart; lost HTTP response is reconciled after reboot. A bad Gateway password retains settings and queue, retries STA, and requires physical setup reentry for correction.

## Evidence

Implemented and source-reviewed. Host suite: 22 executions from 17 sources passed; settings/portal rerun after final fix passed. Pi interop: four scenarios passed with mocked I/O. Both firmware builds passed. Detailed evidence and hardware limits are in docs/deployment/LOCAL_DEVICE_SETUP.md. No hardware tests, flash erase, filesystem upload, push or CI dispatch performed.
