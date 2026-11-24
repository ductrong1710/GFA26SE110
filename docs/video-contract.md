# Mission video and resumable upload

**Gateway capture and proposed automatic device API.** Rechecked 2026-11-20 against BackEnd `109e862` plus local MF-02 changes. Current human service APIs support manual MP4 upload and scoped playback, but `DeviceMissionResponse` still has no `recordVideo` and `/api/device/missions/{id}/media` does not exist. Keep `media_contract_enabled=false`. This gateway exercises the proposed transport against `mocks/media.py`, a loopback-only HTTP service that holds fixtures in memory. Do not enable it merely because the manual human upload API is present.

## Capture on the Pi

A proposed `recordVideo` boolean on the human and device mission DTOs defaults to false when absent. An enabled mission calls `VideoRecorder.start(mission_id, requested=True)` with the single flight-safety owner. SQLite records intent before `streamon` or FFmpeg launch. FFmpeg listens for the Tello H.264 stream on UDP 11111, copies the compressed stream into a fragmented MP4 and uses a `.partial.mp4` filename. For hardware deployment select the Tello-facing local IP and restrict inbound UDP 11111 to the aircraft. Install both `ffmpeg` and `ffprobe` on the Pi. Keep camera start, capture failure and finalization independent from flight safety and mission outcomes.

On normal stop the recorder closes the capture process, calls `streamoff`, inspects H.264 codec, dimensions and duration, flushes the file, calculates SHA-256 and atomically renames it. On Linux it also flushes the directory before committing `FINALIZED`. The monitor checks video directory size, free-space reserve, database space and recorder process health. An interruption or quota stop sets `QUARANTINED` and retains the partial file for manual inspection. Startup `recover()` also reconciles a crash between rename and database commit. Local retention includes confirmed uploads. An operator must free space by archiving verified clips. Recording stops when the quota is reached.

## Proposed transport

The media worker has its own queue in `videos`. It requires `contract_enabled=True`. Production requires a matching implementation on the configured HTTPS Backend origin. The proposed API uses the existing `X-Gateway-Code` and `X-Api-Key` scheme, authorizes the gateway assigned to each mission, and returns the existing `success`/`data` JSON envelope. Use an integer server media ID. Treat the client identifier as an idempotency key scoped to gateway and mission.

| Request | Body or headers | Successful result |
|---|---|---|
| `POST /api/device/missions/{missionId}/media` | JSON `clientMediaId`, `contentType`, `startedAt`, `endedAt`, `durationSeconds`, `width`, `height`, `codec`, `totalBytes`, `sha256` | Create a session or return the existing one for an identical manifest. Conflicting immutable metadata returns 409. |
| `GET /api/device/missions/{missionId}/media/{id}` | None | Return authoritative session state and durable byte offset. |
| `PATCH /api/device/missions/{missionId}/media/{id}/content` | Binary data, `Content-Type: application/octet-stream`, decimal `Upload-Offset`, lowercase hex `X-Chunk-SHA256` | Verify checksum, append at the requested offset, persist and acknowledge the updated offset. Wrong offset returns 409. Oversize or checksum failure returns 422. |
| `POST /api/device/missions/{missionId}/media/{id}/complete` | JSON `totalBytes`, `sha256` | Verify the stored file's size and SHA-256, then mark `UPLOADED`. Repeating verified completion succeeds. |

All responses echo `id`, `missionId`, `clientMediaId`, `sha256`, `totalBytes`, `uploadedBytes` and `uploadStatus` (`UPLOADING` or `UPLOADED`). The gateway validates them on each request. It advances local byte progress only after a matching acknowledgment. If a receipt is lost it reuses the same session or creation key and fetches the server's offset before reading the next chunk. Whole-file hashing uses bounded memory. Files remain available locally after confirmation.

## Backend and Web work required for automatic device upload

1. Add an unchecked recording option to the mission wizard and include the optional field in mission create, edit, read and device-download DTOs. Include changes in plan revision tracking. Existing plans continue with recording disabled.
2. Persist media metadata and resumable sessions, store binary files separately, and advertise the supported contract to the operator. Report capture failure separately from upload progress and sensor collection success. Apply upload size limits and verify actual media before exposing it.
3. Connect completed device uploads to MF-02 service metadata and its existing scoped playback/short-lived-token workflow. Resolve Mission/service association explicitly and expose device upload progress; a sensor Mission ID is not a UAV service ID.

`tests/test_video.py` exercises a local SQLite database, a fake capture process and the HTTP mock. Physical Tello capture, camera timing, SD write durability and deployed Backend/Web playback require separate acceptance checks.

## Manual MF-02 handoff

The current backend cannot authorize recording via its device plan. Therefore the shipped service will not spontaneously record production missions. Acceptance of the recorder uses `tests/test_video_ffmpeg.py` (synthetic H.264 over loopback), capture fixtures and mock upload. Do not edit a production plan directly in SQLite to invent recording permission. Real camera capture awaits an approved device-plan extension or an isolated ground bench fixture.

For an already finalized bench clip, inspect metadata without modifying the database:

```sh
sudo -u pi-gateway sqlite3 -header -column /var/lib/pi-gateway/gateway.db \
  "SELECT id,mission_id,state,path,json_extract(metadata,'$.sha256') AS sha256,json_extract(metadata,'$.totalBytes') AS bytes FROM videos WHERE state='FINALIZED';"
```

Only choose `FINALIZED` clips whose current size/hash match metadata. Never upload `.partial.mp4`, `RECORDING`, `FINALIZING` or `QUARANTINED` files. With authorized administrator access, copy the exact selected path to a private staging directory owned by the SSH administrator (directory 0700, file 0600); use `scp` from that directory to the operator's laptop. Do not change permissions on `/var/lib/pi-gateway` or publish the video directory. Compare `sha256sum` on Pi with `Get-FileHash -Algorithm SHA256 <local.mp4>` on Windows, then verify with `ffprobe -v error -show_streams -show_format <local.mp4>`.

The assigned operator opens the completed VIDEO/BOTH request on the MF-02 UAV services page and uploads that MP4. The frontend calls `POST /api/uav-services/{serviceId}/videos` with multipart `expectedRevision` and `file` using its human JWT. Match the farm/zone/request and optional linked Mission manually. Backend validates assignment, completed flight, H.264/MP4 and size (default 100 MiB); use short bench captures, since the Pi's total video storage quota is not a per-upload limit. Only successful backend upload enables playback. Farm Owner then reviews and accepts or reports a discrepancy. Keep the local original until upload/playback has been verified; manual upload does not mark the Pi's proposed automatic queue UPLOADED.
