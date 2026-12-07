# Phase13 — Device-authenticated mission video

## Contract

New endpoints use the existing DeviceKey authentication scheme (`X-Gateway-Code` + `X-Api-Key`), not human JWTs. Route root: `/api/device/missions/{missionId}/media`. Existing response envelope and error handling apply. Pure sensor and VIDEO-only requests without a linked Mission do not acquire recording permission.

| Method | Suffix | Request | Response |
|---|---|---|---|
| GET | `/policy` | none | missionId,gatewayId,serviceId,planRevision,recordVideo,validFrom,validUntil,maxBytes,maxDurationSeconds |
| POST | root | manifest below | session |
| GET | `/{id}` | none | session with durable offset |
| PATCH | `/{id}/content` | octet-stream, Upload-Offset and X-Chunk-SHA256 | session after chunk/offset commit |
| POST | `/{id}/complete` | totalBytes,sha256 | UPLOADED only after verified receipt commit |

Example manifest (fixture values; checksum must be the actual file SHA256):

```json
{
  "clientMediaId": "gateway-video-7-actualsha256",
  "serviceId": 9, "planRevision": 3,
  "contentType": "video/mp4", "codec": "h264",
  "startedAt": "2026-12-07T01:00:00Z",
  "endedAt": "2026-12-07T01:00:10Z",
  "durationSeconds": 10, "width": 1280, "height": 720,
  "totalBytes": 5000000,
  "sha256": "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"
}
```

Session fields: `id,missionId,clientMediaId,sha256,totalBytes,uploadedBytes,uploadStatus`. `uploadStatus` is UPLOADING or UPLOADED; partial files never appear in service videos. GET offset after a lost response; do not create another key. Identical manifest reuses the same session; altered manifest/revision409. Chunk size1–1048576 bytes, SHA256 lowercasehex, offset must equal stored offset; wrong offset409 with no write. Invalid checksum/manifest/MP4400; auth401, wrongscope403, missing404. Request body caps: create16KiB, chunk1MiB, complete4KiB.

## Authorization and lifecycle

- Policy requires active UAV gateway, a scheduled BOTH request linked to a Mission with identical farm/zone/UAV/gateway/schedule, and current UAV/gateway rental entitlement. `recordVideo=true` only for SCHEDULED/RUNNING Mission during the authorized time window; validUntil is capped by rental expiry. Acceptance already ACCEPTED denies new capture.
- Manifest must reference current service and plan revision; started/ended times must fit approved schedule, end cannot be in the future beyond5s. Max300s media and310s wall span, max1920×1080 declared dimensions and100MiB (or smaller UavVideos:MaxBytes). Server probes actual H264/MP4 frames/duration, compares duration within2s and verifies exact bytes/hash. Declared dimensions remain client metadata, not camera attestation.
- Session operations revalidate association, active gateway, Mission status and revision. Cancellation, reassignment or plan changes block publication. Delayed upload may use an ended schedule if recording timestamps were within that schedule. This is trusted-device evidence, not a signed time-anchor/camera attestation or offline recording grant.
- Completion requires linked Mission COMPLETED, like manual operator upload. It never transitions flight/launch states. A device cannot finalize accepted results or race an active human upload to replace them.
- Device-created video has `uploaded_by_gateway_id`; human `uploaded_by_id` is nullable. Check constraint requires exactly one actor source, preserving all old rows. The session stores manifest, gateway/mission/service/revision, creation time and final video ID. No synthetic user actor is introduced.
- Existing `UavServicesController` list/token/content endpoints expose completed device videos through the same permission checks, five-minute tokens and Range support. Farm membership is rechecked for token playback. No static-file URL/private StorageKey is exposed; frontend UavVideo needs no contract change.

## Durability / operational limits

Phase14 authorization correction: creating a new session, appending an unfinished session and completing an unfinished upload each recheck the capture interval against UAV and UAV-gateway rental entitlements. Calling POST directly without first fetching policy cannot bypass this check. `startedAt` must be authorized and `endedAt` must not exceed either entitlement's effective end. A clip captured wholly within a valid rental may be uploaded after natural expiry; current resource/farm/owner revocations still deny it. On denial the upload offset and receipt remain unchanged; the operator must reconcile the scope rather than change the immutable manifest. A completed, matching receipt remains idempotent. This does not grant flight permission or extend a rental.

Migration `20261206171917_DeviceMediaUploads` adds session/chunk tables and gateway attribution. Existing migrations/seed are retained. No application database was migrated by this task. Downgrade refuses device-authored receipts until explicit reconciliation; it never invents a human actor. Backup DB and private video directory together.

Chunks are PostgreSQL bytea rows (bounded1MiB), written in the same transaction as the durable offset. This avoids an acknowledged filesystem tail without matching DB state. Unique(gateway,mission,clientMediaId), unique(upload,offset), and existing reservation/service locks prevent duplicates/races. At most4 sessions per Mission; total declared bytes of unfinished sessions <=MaxBytes. Successful complete removes chunk bytes transactionally, retaining session metadata/receipt for retries. Stale failed sessions are retained for authorized reconciliation, not silently discarded or recharged.

Finalization streams ordered chunks into a temporary file, checks complete SHA256, calls existing private `UavVideoStorage` to validate/store H264 MP4, then atomically links one UavServiceVideo and updates service revision/READY. A crash between private file creation and DB commit can leave an orphan; uncertain commit must not delete a possibly committed file. Compare storage keys against DB/backup before manual cleanup. Scope locks can remain held during ffprobe (configured timeout120s default); measure operational latency before increasing limits or running concurrent large uploads. No staging files are web-playable.

## Verification / demo

`DeviceMediaValidationTests` checks manifest bounds. `DeviceMediaTests` uses disposable PostgreSQL and real MP4 fixture/ffprobe: device-vs-JWT authentication, wrongservice/revision/gateway, partial upload, duplicate offset, concurrent chunk/complete, bad checksum/MP4, before-flight completion block, accepted/expired policy, one gateway-attributed receipt, Range playback and revoked-farm denial. Existing manual UavVideo tests remain unchanged.

Pi requires CAMERA_ENABLED opt-in and a fresh policy before record-video; uploads use its existing persistent queue. Test camera source is synthetic/mock, not physical CSI. End-to-end deployment, actual lens/CSI/OS permissions and browser decoding of a physical capture remain hardware/staging checks. No livestream or aircraft control is added.
