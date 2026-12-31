# API.md

### Hình thức xử lý và báo cáo khảo sát
- `POST /api/consultation-location/reverse` nhận `{latitude,longitude}` và trả `{address,approximateAddress}`. Docker local và production đọc `CONSULTATION_NOMINATIM_BASE_URL` cho dịch vụ riêng. API chặn Nominatim công cộng. Khi chỉ xác định được khu vực, AE có thể dùng gợi ý để bổ sung địa chỉ. Nếu để trống URL hoặc thiếu dữ liệu, AE nhập thủ công. Cache 24 giờ và bộ đếm lưu theo tiến trình API. Mặc định cách nhau 1,05 giây và tối đa 200 lượt gọi upstream theo ngày Việt Nam. Một cache miss có thể cần hai lượt gọi.
- `POST /api/consultations/{id}/site-visit/proposals` nhận `visitNotes` tùy chọn, tối đa 1000 ký tự, cùng `gardenAddress`. Báo cáo hiện tại và lịch sử trả ghi chú theo từng phiên bản.
- `POST /api/consultations/{id}/site-visit/fee-preview` nhận `officeCode` và `destination: {latitude,longitude}` để tính tuyến. Phản hồi chứa `quoteId`, giá và snapshot `route`. Khi OSRM không khả dụng, API trả `ROUTE_UNAVAILABLE`, `routeError` và `quoteId` để nhập kết quả tham khảo.
- Gửi lại preview với `baseQuoteId` và `adjustment: {distanceKm,durationSeconds,source,reason}` để tính giá theo điều chỉnh. Gửi `baseQuoteId` với `adjustment: null` để khôi phục giá hệ thống. `POST …/site-visit/proposals` dùng `quoteId`, `destination` và các phiên bản hồ sơ. Quote tồn tại tối đa 30 phút trong bộ nhớ API và phải khớp AE, revision, trụ sở và điểm đến.
- `PUT /api/consultations/{id}/channel` nhận `{channel, expectedRevision, expectedProcessingVersion, reason?}`. Chỉ AE được giao hồ sơ đang xử lý mới có quyền đổi. `preferredChannel` giữ nguyên. Khi khách giữ nguyên lựa chọn, không gọi PUT. `channel` trong hồ sơ và `processingChannel` trong trạng thái khảo sát sử dụng hình thức đang áp dụng. Phiên bản xử lý có thể bằng 0.
- Khi chuyển sang `ONLINE` với đề xuất đang chờ duyệt, `reason` bắt buộc, tối đa 1.000 ký tự. Đề xuất phí đủ điều kiện được trả với `reviewStatus: "WITHDRAWN"`. Phiên bản và các trường đã duyệt/chốt được giữ để xem lịch sử, lịch đặt chỗ được giải phóng. UI cần hiển thị nhãn “Đã thu hồi” và ẩn nút duyệt, thanh toán, chốt, xuất phát đối với phiên bản này.
- Với link PayOS còn chờ, Backend xác minh order, link, số tiền và kết quả chưa thu tiền. Nếu còn mở, Backend yêu cầu đóng link và kiểm tra lại trước khi đổi hình thức. Trả 409 nếu đã thu tiền, chưa xác minh được, AE đã xuất phát, hồ sơ đã qua mốc bảo vệ hoặc phiên bản thay đổi. UI tải lại hồ sơ khi gặp 409. Đề xuất tạo link phí mới và thao tác xuất phát chỉ áp dụng cho phiên bản tại vườn còn hiệu lực.
- `fee-preview` và `proposals` chỉ xử lý báo giá theo hình thức đang áp dụng là `ON_SITE`. `POST /api/consultations/{id}/surveys` chỉ ghi dữ liệu thực địa khi AE được giao có chuyến đã duyệt, đã chốt, có biên nhận nếu phát sinh phí, đã xác nhận đến nơi bằng ảnh và đã bắt đầu khảo sát. Tư vấn online dùng `online-report`.
- `GET /api/consultations/{id}/site-visit` trả `processingChannel`, `processingVersion`, `canChangeProcessingChannel`, `completedAt`, `canComplete` và `current.departedLate`. Xuất phát muộn vẫn được phép nếu đủ các điều kiện khác. `departedLate` so sánh giờ xuất phát thực tế với giờ rời trụ sở dự kiến.
- Báo cáo khảo sát sử dụng API `online-report` hiện có. Lưu nháp và gửi báo cáo kèm `expectedProcessingVersion` từ trạng thái lúc mở bản soạn. Backend lưu `surveyChannel` trong nội dung mỗi phiên bản và chỉ cho phép nguồn `ON_SITE_OBSERVED` khi khảo sát tại vườn đã hoàn thành. Phiên bản cũ mặc định là `ONLINE`.

- `POST /api/consultation-location/google-maps` nhận `{ link }` (tối đa 2048 ký tự), dành cho AE. Trả `{ latitude, longitude, isValid }` khi xác định được điểm ghim. Mã 400 cho liên kết không hợp lệ, 422 khi thiếu tọa độ đáng tin cậy, 502 khi lỗi kết nối và 504 khi quá thời gian. Endpoint chỉ phân giải vị trí và không sửa hồ sơ tư vấn.
- `GET /api/consultation-location/search?q=...` dành cho AE với từ khóa 3–200 ký tự. Trả tối đa 6 mục `{ name, address, latitude, longitude, extent }`, ưu tiên Việt Nam. `extent` có thể rỗng hoặc chứa `[west, north, east, south]` theo Photon. Mã 200 với danh sách rỗng khi không có kết quả, 400 khi từ khóa không hợp lệ, 429 khi bận hoặc upstream giới hạn, 502 khi upstream lỗi, 503 khi thiếu cấu hình và 504 khi quá thời gian. Docker local và dotnet run trong Development dùng Photon demo theo mặc định. Đặt `CONSULTATION_PHOTON_SEARCH_URL` khi chạy Compose hoặc `ConsultationGeocoding__PhotonSearchUrl` khi chạy ASP.NET trực tiếp để dùng dịch vụ riêng. Khởi động lại API sau khi đổi cấu hình. Production cần cấu hình endpoint riêng. API cache theo tiến trình và gửi các request upstream cách nhau ít nhất 1,05 giây.

- `GET /api/consultations` trên danh sách Admin trả thêm `siteVisitAppointmentAt` (giờ hẹn tại vườn đã chốt của phiên bản mới nhất được duyệt) và `siteVisitWorkStatus` (tiến độ chuyến đi). Hai trường có thể rỗng. Khi chuyến đi kết thúc, giờ hẹn vẫn được giữ dù `schedule` không còn dữ liệu điều phối. Không dùng ngày gửi báo cáo làm giờ hẹn.
- `GET /api/consultations?pendingOnlineReview=true` lọc hàng đợi Admin. Danh sách Admin kèm thông tin khách, địa điểm, AE, kênh, trạng thái báo cáo, ngày gửi và `onlineReportSubmittedByName` của phiên bản báo cáo đang hiển thị. Tên lấy từ lịch sử gửi hoặc từ kỹ sư lưu trong phiên bản cũ. Trường rỗng nếu phiên bản chưa được gửi.
- `GET /api/consultations/{id}/online-report` trả các phiên bản mới nhất trước cho Admin hoặc AE được giao. Bản nháp riêng của AE không xuất hiện trong lịch sử đọc của Admin.
- `GET /api/consultations/rental-catalog` trả thiết bị đủ điều kiện cho thuê và còn tồn. `id` và `publicContentId` cùng xác định nội dung cho thuê. `inventoryDeviceTypeId` xác định loại thiết bị trong kho, là nguồn của `measurementsJson`.
- `PUT /api/consultations/{id}/online-report/draft` nhận `{ expectedVersion, content }`. Phiên bản lưu đồng thời bắt đầu từ 0. Nội dung gồm farm, polygon GeoJSON, ảnh, khu vực và các trường giám sát.
- Trong báo cáo tại vườn, AE có thể lưu trạng thái xác minh từng mục trang trại trong `content.verifiedFarmChecks` và từng mục khu vực trong `zones[].verifiedChecks`. Bỏ mã khỏi danh sách để ghi nhận chưa xác minh. Backend chỉ hiển thị mục đã xác minh khi mục đó có dữ liệu, và giữ riêng kết quả xác minh của kỹ thuật viên ở bước lắp đặt.
- Khi nguồn thông tin khu vực đã lưu là `ON_SITE_OBSERVED`, tên khu vực, loại cây trồng, giai đoạn sinh trưởng, mô tả khu vực và tình trạng cây trồng có dữ liệu được ghi nhận là AE đã xác minh từ nguồn này. Ranh giới và nguồn điện vẫn có trạng thái riêng.
- Mỗi đề xuất thiết bị lưu `priceRevision` và `monthlyRentVnd` snapshot. Nếu giá hiện hành khác snapshot, lưu nháp/gửi báo cáo trả 409 cho tới khi AE chọn “Dùng giá mới”; báo cáo đã gửi giữ nguyên snapshot.
- `POST /api/consultations/{id}/online-report/submit` nhận `{ expectedVersion, expectedProcessingVersion }`. AE được giao có thể gửi bản nháp cho hồ sơ trực tuyến hoặc hồ sơ tại vườn đã đủ điều kiện và đã xác nhận hoàn thành khảo sát.
- Khi gửi báo cáo tư vấn tại vườn, AE có thể bỏ trống `content.description` (Tình trạng trang trại). Backend giữ mô tả đã lưu ở các báo cáo cũ và chỉ đưa mục này vào danh sách kiểm tra lắp đặt khi báo cáo tại vườn có mô tả. Quy tắc báo cáo chuyển đổi cây trồng áp dụng riêng.
- `POST /api/consultations/{id}/online-report/review` nhận `{ expectedVersion, approve, note }`. Chỉ Admin được quyết định và lý do là bắt buộc nếu trả sửa. Xung đột phiên bản hoặc trạng thái trả 409.
- `GET /api/consultations/{id}/site-visit` trả `current.workStatus`, `canDepart`, `canDepartReason`, `workStartAt` và `expectedDepartureAt`. Lịch cũ có `work_status` null được suy ra chỉ để đọc từ các timestamp và điều kiện lịch; GET không ghi database. Khi thiếu `workStartAt`, Backend tính lại từ `proposedAt`, `preparationDurationSeconds` và `drivingDurationSeconds`; nếu thiếu dữ liệu thì không cho xuất phát. `POST …/depart` áp dụng cùng điều kiện, quyền AE, revision, duyệt/chốt và thanh toán; AE có thể xuất phát trước `workStartAt`. Backend ghi `departedAt` theo giờ máy chủ.
- Luồng tại vườn là `WAITING_DEPARTURE → TRAVELING → ARRIVED → SURVEYING → COMPLETED`. `POST /api/consultations/{id}/site-visit/arrive` lưu ảnh minh chứng do AE cung cấp và `arrivedAt`, nhưng chưa ghi `surveyStartedAt` hoặc mở báo cáo. `ARRIVED` được suy ra từ `arrivedAt` khi chưa có `surveyStartedAt`, nên không cần cột hoặc migration mới. `POST …/start-survey` nhận `{expectedRevision}`, ghi `surveyStartedAt` và chuyển sang `SURVEYING`; báo cáo dùng endpoint chung chỉ mở từ bước này. Báo cáo khảo sát gửi thành công lần đầu chuyển tiến độ sang `COMPLETED` trong cùng transaction với lưu báo cáo.
- Khi lịch đang ở `ARRIVED`, AE được phân công có thể gửi `POST …/arrive` với `expectedRevision`, `updateEvidence: true` và bộ `images` đầy đủ (1–5 ảnh hợp lệ) để thêm hoặc thay ảnh trước khi khảo sát. Thao tác giữ nguyên giờ đến và trạng thái công tác. Yêu cầu đến nơi thông thường vẫn có thể gửi lại an toàn.

The dated phase-checkpoint sections preserve implementation history. Their statements about work pending at that checkpoint must be read with the subsequent workflow sections and the current verification table in [Current functional evidence](../superpowers/plans/2026-11-04-srs-current-evidence.md). The current code includes installation reports and approval, rental activation and scope, service plans and replacement, maintenance scheduling, crop support and crop seasons.

### External consultation dossier — 2026-11-03

- `POST /api/installation-dossiers/{proposalId}/submit` (assigned FarmEngineer):
  `{ expectedRevision, note, bills: [{contentType,dataBase64}], customer: {fullName,email} }`.
  Requires the latest proposal to have both plan and deposit confirmations already recorded. Submission preserves their actors, timestamps and references. Requires 1–5 valid
  JPEG/PNG bills (2 MiB each). For an unlinked lead, stores the proposed owner name and email for Admin review.
  `customer` may be omitted for an already linked authorized owner/farm. No online
  payment or customer confirmation occurs. New accounts use an unknown random
  password; the customer sets one through the existing password recovery flow.
- `GET /api/installation-dossiers` (Admin, standard paging/search): pending complete
  dossiers, with customer and farm information; no date window hides old pending work.
- `POST /api/installation-dossiers/{proposalId}/review` (Admin):
  `{expectedRevision,approve,note}`. Approval atomically provisions the eligible owner and farm if needed and creates one APPROVED installation
  request and returns `installationRequestId`; assign through the existing jobs API.
  Return preserves the old bill and requires a new proposal revision before resubmission.
- Proposal detail includes `depositBills`, `dossierSubmittedAt`, `dossierReviewNote`;
  installation request detail also exposes authenticated `depositBills`.
- Legacy `.../submit-installation` returns 409 with the new endpoint; it cannot bypass
  the bill/review requirement. Old plan/deposit confirmation APIs remain readable/
  callable for compatibility but are not required by the new flow or shown in FE.


### Operational workflow revision — 2026-11-03 (supersedes older claim/paper/replacement descriptions)

See `docs/archive/BE_FLOW_CHANGES_2026-11-03.txt` for exact payloads and FE migration notes.
New authenticated `/api/operations` endpoints: `calendar`, `available-technicians`,
`dashboard`, `consultation-requests`, `device-history`,
`{installation|service}/{jobId}/installed-devices`, `service-jobs/{id}/plans` (GET/POST),
`service-plans/{id}/review` and `/execute` (POST). Calendar is Admin/global or
Technician/self; dashboard/history/availability/review are Admin-only. Leads also
permit active Engineers. Plans and installed equipment require current job context.
Periods are `[from,to)` and at most 366 days. Availability appointments max 24h.
Assignment payloads add optional `scheduledEndAt` (default start +2h), cross-type
conflicts include 30-minute travel buffer; Admin may reassign an eligible open job.

Homepage device content supports a monthly rental price (`estimatedMonthlyRentVnd`); device entries no longer accept or return replacement pricing. The separate `COMPONENT` resource retains `replacementPriceVnd` for the service-job spare-component workflow. Published entries expose `priceRevision` for proposal price snapshots.
Proposal lines require a published rental `publicContentId`; responses retain price
revision/name/monthly-price snapshots. Engineer surveys no longer capture age or
installation position. The first recorded survey/follow-up can establish context
without a separate claim. The new lead list/dashboard expose no claim/shift KPI.

Installation reports require `paperwork.contract` and `.handover` image arrays;
optional `.bills`, `.paperContractNumber`, and `completedAt`. The linked owner must confirm the submitted handover before Admin approval. Successful final approval creates a rental
atomically with a suggested start at midnight UTC+7 after handover. Admin may activate a due draft immediately, or schedule it via `POST /api/rental-contracts/{id}/confirm-start` with `expectedRevision`, `startAt` and `note`. Confirming a start recalculates the end using the agreed number of calendar months. The worker activates due drafts only after a recorded Admin confirmation. Detail adds `priceLines`, initial-period `totalRentVnd`, `paperworkJson`.

Device incidents accept a null assignment with required `farmId`; no serial/photo
required. Admin must identify a current assignment before creating its service job.
Immediate `/replacements` now rejects with 409. Create a plan (published price lines,
quantity, warranty reason and optional typed device target), Admin review, then
execute with signed paper agreement and old/new device images for a physical
exchange. Service reports require an EXECUTED plan. Paper workflows also require `signedHandover`. After the linked owner confirms operation, final Admin
approval alone applies equipment changes and closes the job atomically. Plan actions
use the job's `expectedRevision`, not a separate plan revision. No online signature,
stock mutation, payment processing or accounting is introduced.

### Operational dashboard summary

`GET /api/dashboard/overview?farmId={id}` additionally returns `operations`: `openInstallations`, `openMaintenance`, `openRepairs`, `activeRentals`, `expiringRentals`, `expiredRentals`, `warningDays`, `activeSeasons`, and `recentCultivation` (up to five `{id, seasonId, seasonName, date, type, description}` entries ordered by activity date then ID). Existing overview fields are unchanged. Counts are computed in the same repeatable-read snapshot as device/alert/mission totals. Owner results require current farm membership and the linked owner identity; Admin can view all or filter to one farm. Expiring contracts use the configured `RentalExpiration:WarningDays`; dates and status are evaluated on the server. Missing cultivation data returns an empty array, never estimated activities or harvest values.

## Cancel a manually claimed, never-started flight test

Admin-only `POST /api/gateways/{gatewayId}/flight-tests/{id}/cancel` accepts
`{ "reason": "Manually claimed; never started", "confirmAircraftGrounded": true, "confirmNeverStarted": true }`.
The confirmations mean the aircraft is physically grounded and no firmware is
executing this test or has issued a takeoff command. This endpoint is not a landing command.
Reason is required, max 60 characters, with no control characters.
QUEUED, CLAIMED and EXPIRED tests without flight evidence can become CANCELLED.
Recovery and completed/failed results cannot be overwritten. Retrying CANCELLED
is idempotent. The response uses the existing flight-test envelope. Cancellation
releases reservations, preserves existing telemetry, and records administrator ID
and reason in `errorCode` (`ADMIN_CANCELLED:<userId>:<reason>`) with server `reportedAt`.

Reservation conflicts return HTTP 409 with a `message` identifying visible blocking
missions (ID, name, status, matched UAV/gateway IDs and planned window in UTC).
Active flight tests include ID/status for administrators and their assigned device.
Other users receive a generic flight-test reservation notice. Inaccessible-farm
mission details are redacted; reservations still block the operation. At most ten
mission and ten flight-test details are included, with an additional-reservations notice.

## Gateway heartbeat

`POST /api/device/gateways/{gatewayId}/heartbeat` requires `X-Gateway-Code` and
`X-Api-Key`. No request body is required. Returns HTTP 200 with
`{ "success": true, "data": { "gatewayId": 1, "status": "ONLINE", "lastSeenAt": "<UTC server time>" }, "message": null }`.
Missing/invalid/revoked credentials or inactive gateways return 401; a route ID
different from the authenticated gateway returns 403. Heartbeats remain allowed
while equipment is reserved; they never change assignments or flight state.

Gateway catalog/detail and device reports derive `status` from `isActive` and
`lastSeenAt`: ONLINE through 90 seconds after contact, otherwise OFFLINE.
Sync and telemetry also refresh contact. Gateway metadata writes no longer accept
client-provided `lastSeenAt` as evidence of contact. No database migration is needed.

## 1. API Standard

Base URL:

```text
/api
```

Protocol:

```text
HTTPS
```

Content type:

```text
application/json
```

Authentication:

```text
Human endpoints:
JWT Bearer Access Token

Gateway/device endpoints:
Device Authentication: X-Api-Key + X-Gateway-Code (both required; human JWTs are not device credentials)
```

Do not expose EF entities directly.

---

## 2. Standard Success Response

For simple operations:

```json
{
  "success": true,
  "data": {},
  "message": null
}
```

For collection/list APIs:

```json
{
  "success": true,
  "data": [],
  "pagination": {
    "page": 1,
    "pageSize": 20,
    "totalItems": 100,
    "totalPages": 5
  }
}
```

---

## 3. Standard Error Response

Ứng dụng hiển thị thông báo nghiệp vụ và lỗi nhập liệu bằng tiếng Việt. Ví dụ sau minh họa lỗi đọc giá trị của trường JSON. Khi xử lý lỗi, dùng mã HTTP và khóa trường trong `errors[].field`. Câu chữ trong `message` có thể thay đổi.

```json
{
  "success": false,
  "message": "Dữ liệu chưa hợp lệ.",
  "errors": [
    {
      "field": "name",
      "message": "Giá trị trong yêu cầu chưa hợp lệ."
    }
  ],
  "traceId": "..."
}
```

---

## 4. Authentication

Login accepts only `email` and `password`; no role selection is accepted as part of authentication. Roles are loaded from the database and returned in the JWT, login response and `/api/auth/me`. Active users with correct passwords and any of the three supported roles can authenticate. Accounts with no supported role are denied login/refresh/me until an administrator assigns one.

CreateUser rejects `FarmAdministrator`, including mixed-role requests; it accepts `FarmOwner` and `FarmEngineer`. SetRoles retains the three supported role names. Both require unique roles and reject unknown or deprecated names. Existing email/password validation remains in effect.

### POST `/api/auth/login`

Request:

```json
{
  "email": "admin@example.com",
  "password": "..."
}
```

Response:

```json
{
  "success": true,
  "data": {
    "accessToken": "...",
    "refreshToken": "...",
    "expiresIn": 900,
    "user": {
      "id": 1,
      "fullName": "Admin",
      "email": "admin@example.com",
      "roles": ["FarmAdministrator"]
    }
  }
}
```

---

### POST `/api/auth/refresh`

Request:

```json
{
  "refreshToken": "..."
}
```

Behavior:

- verify token
- verify not expired/revoked
- rotate refresh token
- revoke old refresh token
- return new token pair

---

### POST `/api/auth/logout`

Revoke current refresh token/session.

Auth required.

### Password recovery and change

| Endpoint | Authentication | JSON body |
|---|---|---|
| POST `/api/auth/forgot-password` | Public | `{"email":"owner@example.com"}` |
| POST `/api/auth/reset-password` | Public | Mã khôi phục: `{"email":"owner@example.test","token":"001234","newPassword":"<6–1024 ký tự>"}`. Link thiết lập hoặc mã dài còn hạn: `{"token":"<64 ký tự hex>","newPassword":"<6–1024 ký tự>"}` |
| POST `/api/auth/change-password` | Bearer JWT | `{"currentPassword":"<current password>","newPassword":"<6–1024 characters>"}` |

Successful responses use the standard `success/data/message` envelope with HTTP 200. Forgot-password validates and normalizes the email before queuing it. The same 200 response applies to eligible, unknown, inactive and account-throttled addresses. The response arrives before account lookup and SMTP, with no token or delivery status. Invalid input, invalid/expired/used reset credentials and an incorrect current password return 400. Missing or revoked authentication on password change returns 401. The IP rate limits below return 429.

The background queue holds at most 100 addresses in memory. A server restart drops unprocessed requests; overload also drops requests with the same generic response. Users can request again if an email does not arrive. No raw reset token is stored in a queue/database/log. Delivery failures and queue overload emit generic operational warnings without account or token details.

Mã khôi phục mới có đúng 6 chữ số ASCII, truyền dưới dạng chuỗi để giữ số 0 ở đầu. Mã chỉ dùng một lần, hết hạn sau 15 phút và mất hiệu lực sau 5 lần xác minh sai. Mã mới thay mã hoặc link trước đó. Mỗi tài khoản nhận tối đa 3 lượt cấp trong 60 phút, cách nhau ít nhất 60 giây. Sau 10 lần sai trong một giờ kể từ lần sai đầu tiên, hệ thống tạm dừng cấp và xác minh mã số trên tài khoản đến hết cửa sổ đó. Đăng nhập bằng mật khẩu vẫn khả dụng. Link thiết lập tiếp tục dùng token 64 ký tự hex, có hạn 24 giờ từ lúc tạo tài khoản. Mã dài đã phát hành vẫn dùng được đến hạn gốc hoặc đến khi bị thay thế. Bản HTML và văn bản thuần dùng cùng mã hoặc link.

Hai tuyến công khai có giới hạn riêng theo IP trong cửa sổ trượt 5 phút, tối đa 30 yêu cầu cấp mã và 100 yêu cầu xác minh. Khi vượt giới hạn IP, API trả HTTP 429 với thông báo chung. Trong Docker, Caddy lấy địa chỉ khách từ `CF-Connecting-IP` trên kết nối của cloudflared đã cấu hình. Caddy ghi đè `X-Forwarded-For` bằng một địa chỉ và Backend chỉ nhận header đó từ địa chỉ Caddy đã cấu hình. Kết nối trực tiếp dùng địa chỉ của đầu bên kia. Giới hạn theo tài khoản vẫn áp dụng độc lập.

Successful reset/change revokes all existing refresh tokens, invalidates previously issued access JWTs, and invalidates outstanding reset tokens. The user must sign in again. Each authenticated request checks the JWT password version against the account. Pre-migration tokens are version zero and remain valid until a password change or their normal expiry.

`POST /api/users` returns 400 if `roles` includes `FarmAdministrator`, even alongside another role. Existing administrator accounts, administrator seeding and the separate role-update endpoint retain their existing behavior.

---

## 5. User Management

Role:

```text
FarmAdministrator
```

Endpoints:

```text
GET    /api/users
GET    /api/users/{id}
POST   /api/users
PUT    /api/users/{id}
PATCH  /api/users/{id}/status
PUT    /api/users/{id}/roles
```

`PUT /api/users/{id}` is administrator-only and accepts `email`, `fullName`,
and optional `roles`. When supplied, `roles` must contain exactly one
supported non-administrator role; profile and role changes are saved together.
Omitting `roles` leaves current roles unchanged. The separate role endpoint
remains administrator-only for its existing role-management behavior.

`POST /api/users` accepts `email`, `fullName` and exactly one supported non-administrator role in `roles`.
The server creates a random initial credential and returns HTTP 201 with the user profile.
Older request bodies with a `password` member are accepted, and the server ignores that member.
The account's setup email uses the public HTTPS origin configured by `PUBLIC_BASE_URL`.
Email delivery happens after the account transaction commits. The account response contains the user profile. The email uses the recipient's full name, login email, localized role and a one-time setup link at `/dat-lai-mat-khau#setup=<token>`. The link expires 24 hours after provisioning. Setup and recovery use the same reset endpoint with the request shapes above. For a paid MF01 dossier, `POST /api/installation-dossiers/{id}/confirm-paid` preserves eligible existing credentials and queues a setup email only for a new account. The worker records account email state separately from the response to account creation or dossier confirmation.

---

## 6. Farm Management

### Farms

```text
GET    /api/farms
GET    /api/farms/{id}
POST   /api/farms
PUT    /api/farms/{id}
PATCH  /api/farms/{id}/status
```

### Farm members (FarmAdministrator only)

```text
GET    /api/farms/{farmId}/members?page=1&pageSize=20&search=...
POST   /api/farms/{farmId}/members
DELETE /api/farms/{farmId}/members/{userId}
```

POST body: `{ "userId": 3 }`. Returns 201 with the standard data envelope; GET returns a paginated envelope. Member data contains `userId`, `email`, `fullName`, `roles`, `assignedAt` (UTC), never password/token material. DELETE returns 204 and removes only the assignment. Duplicate assignment is 409; missing farm/user/assignment is 404; inactive, roleless or administrator target is 422. Non-admin callers get 403 and cannot assign themselves.

GET farms automatically scopes non-admin results. GET/PUT/status and zone endpoints authorize the relevant farm; an existing unassigned farm returns 403, nonexistent farm returns 404. Owner POST farms creates its assignment transactionally; Engineer POST remains forbidden.

### Zones

```text
GET    /api/farms/{farmId}/zones
POST   /api/farms/{farmId}/zones
GET    /api/zones/{id}
PUT    /api/zones/{id}
```

---

## 7. Sensor Management

Endpoints:

```text
GET    /api/sensor-nodes
GET    /api/sensor-nodes/{id}
POST   /api/sensor-nodes
PUT    /api/sensor-nodes/{id}
PATCH  /api/sensor-nodes/{id}/status

GET    /api/sensor-types
POST   /api/sensor-types

GET    /api/sensor-nodes/{sensorNodeId}/channels
POST   /api/sensor-nodes/{sensorNodeId}/channels
PUT    /api/sensor-channels/{id}

GET    /api/sensor-channels/{id}/threshold
PUT    /api/sensor-channels/{id}/threshold
```

GET `/api/sensor-nodes` includes an optional `installedGateway` with the registered gateway’s setup ID, name, serial and coordinates from its current installation in the same zone. Use it to map the physical gateway. The logical node coordinates may match a probe.

Each item returned by GET `/api/sensor-nodes/{sensorNodeId}/channels` may include `installedSensor` with `setupId`, `name`, `serial`, `latitude` and `longitude`. Channels sharing a physical sensor share its setup ID. This read-only position requires a non-released sensor binding, setup and serial in the node's zone, coordinates, and either an approved installation job or an activated rental linked to the setup. Farm administrators can also see positions after acceptance while awaiting contract confirmation or rental balance. Treat a missing or null value as unavailable. Node coordinates remain the node's own position.

---

## 8. Sensor Data

### GET `/api/sensor-readings`

Suggested query:

```text
sensorNodeId
sensorChannelId
farmId
zoneId
missionId
from
to
page
pageSize
```

Example:

```text
GET /api/sensor-readings?sensorChannelId=12&from=2026-09-01T00:00:00Z&to=2026-09-18T00:00:00Z
```

---

### GET `/api/sensor-nodes/{id}/latest`

Returns latest value for every channel on the node.

---

### GET `/api/sensor-channels/{id}/history`

Returns historical readings.

---

### GET `/api/zones/compare`

Example:

```text
GET /api/zones/compare?zoneIds=1,2&sensorTypeId=3&from=...&to=...
```

Supports the requirement to compare environmental conditions between zones.

#### Historical sensor access — B2.2.4

These read routes keep their existing request/response contracts. For FarmOwner, `GET /api/sensor-readings`, `GET /api/sensor-channels/{id}/history`, `GET /api/sensor-nodes/{id}/latest`, `GET /api/zones/compare`, `GET /api/reports/sensor-data`, and sensor-alert/report reads return only `Operational` rows whose immutable historical owner matches the caller and whose historical Farm remains assigned to that caller. The rental/Zone may have expired; the current contract does not have to remain active. Removing the Farm membership revokes access. Filter IDs and grouping use the historical Farm/Zone/Node/channel snapshot rather than a device's later location.

Zone comparison validates access to every requested Zone; an unauthorized Zone in a mixed request is not silently treated as an empty result. Latest/history can therefore show a former sensor's records to the historical owner even after that sensor has moved, while another customer sees only records captured under their own entitlement. Admin reads retain current-relation fallback for legacy `Operational` rows without snapshots. Rows with `Purpose=NULL` remain legacy and are not returned as Operational data. No ownership fields are accepted from a device request and no new API or response field was added.

---

## 9. UAV Management

```text
GET    /api/uavs
GET    /api/uavs/{id}
POST   /api/uavs
PUT    /api/uavs/{id}
PATCH  /api/uavs/{id}/status
```

---

## 10. Gateway Management

```text
GET    /api/gateways
GET    /api/gateways/{id}
POST   /api/gateways
PUT    /api/gateways/{id}
PATCH  /api/gateways/{id}/status
POST   /api/gateways/{id}/assign-uav
```

`GET /api/gateways?gatewayType=SENSOR_GATEWAY&page=1&pageSize=20` filters within the caller's equipment scope before pagination. Omit the filter for all visible gateways, including unclassified legacy hardware. The supported values for the filter and for `gatewayType` on create/update are `UAV_GATEWAY` and `SENSOR_GATEWAY`.

Example Admin create body, using the existing gateway endpoint:

```json
{"code":"FIELD-01","name":"Field collector","gatewayType":"SENSOR_GATEWAY","hardwareType":"RASPBERRY_PI","hardwareModel":"Raspberry Pi Zero 2 W","status":"OFFLINE","uavId":null,"batteryPercent":null,"firmwareVersion":"1.0"}
```

For a mobile collector use `UAV_GATEWAY`. Leave `uavId` null or supply an existing active UAV ID. The fixed type requires null. An invalid type or a fixed type with a UAV returns 400. Direct assignment to a fixed gateway or an incompatible change during a reservation returns 409. Use the existing installation/rental workflow to assign a farm. The catalog exposes it as `rental.farmId`. Gateway presence uses the last authenticated device activity.

`hardwareType` accepts `RASPBERRY_PI`, `ESP32`, `ESP8266`, `MOBILE_COMPUTER` or `OTHER`. `hardwareModel` accepts up to 150 characters. Both are optional and returned in catalog, detail and write responses. A missing or null value preserves existing hardware metadata on update. A non-null blank model clears the model. Hardware metadata does not set the role. Legacy records awaiting a decision return `gatewayType: "UNCLASSIFIED"` and expose the previous label in read-only `legacyGatewayType`. To review them, use the list without a role filter.

The heartbeat, credential headers, sync request/response and mission download protocol are unchanged. For `POST /api/device/gateways/{id}/sync` without a mission, the node's zone must belong to a farm covered by the gateway's current unreturned, active rental and active owner membership. Out-of-scope readings and unresolved records receive per-item `REJECTED`. Within a started or historical mission the assigned UAV gateway can submit its original target records, including delayed uploads. The target must still belong to the mission farm and its specified zone. An exact retry of a completed batch returns the stored acknowledgement. A fixed gateway receives 403 from device mission next/downloaded/ready/consume/start. Human flight planning with a fixed gateway returns 422.

---

## 11. Mission APIs

### GET `/api/missions`

Filters:

```text
farmId
uavId
gatewayId
status
scheduledFrom
scheduledTo
page
pageSize
```

---

### GET `/api/missions/{id}`

Returns:

- mission info
- farm
- assigned UAV
- assigned gateway
- targets
- waypoints
- current status
- progress summary

---

### POST `/api/missions`

Role:

```text
FarmOwner (ManageMissions)
```

Example request:

```json
{
  "name": "Morning collection - Farm A",
  "farmId": 1,
  "uavId": 2,
  "gatewayId": 3,
  "scheduledStartAt": "2026-09-20T01:00:00Z",
  "sensorNodeIds": [10, 11, 12],
  "targetAssignments": [
    { "sensorNodeId": 10, "waypointSequenceNo": 1, "sequenceNo": 1 },
    { "sensorNodeId": 11, "waypointSequenceNo": 2, "sequenceNo": 2 },
    { "sensorNodeId": 12, "waypointSequenceNo": 2, "sequenceNo": 3 }
  ],
  "waypoints": [
    {
      "sequenceNo": 1,
      "latitude": 10.1234567,
      "longitude": 106.1234567,
      "altitudeM": 10
    },
    {
      "sequenceNo": 2,
      "latitude": 10.1235000,
      "longitude": 106.1236000,
      "altitudeM": 10
    }
  ]
}
```

Rules:

- farm must exist
- selected sensors must belong to the selected farm
- assigned UAV/gateway must be active
- waypoint sequence must be unique
- scheduled time cannot violate system scheduling rules

---

### PUT `/api/missions/{id}`

Allowed only before mission starts.

Do not allow editing completed/failed/cancelled mission structure.

---

### POST `/api/missions/{id}/schedule`

Request:

```json
{
  "scheduledStartAt": "2026-09-20T01:00:00Z"
}
```

Moves mission to `SCHEDULED` when valid.

---

### POST `/api/missions/{id}/start`

Moves valid mission to:

```text
RUNNING
```

The endpoint records tracking status. It does not directly send low-level flight-control commands unless a later project phase explicitly adds such an integration.

---

### POST `/api/missions/{id}/complete`

Request:

```json
{
  "operatorNotes": "Mission completed successfully."
}
```

---

### POST `/api/missions/{id}/fail`

```json
{
  "failureReason": "Gateway lost communication.",
  "operatorNotes": "Returned UAV manually."
}
```

---

### POST `/api/missions/{id}/cancel`

Valid only when mission is not terminal.

---

### PATCH `/api/missions/{id}/status`

Use only if manual status update is required by operator workflow.

Request:

```json
{
  "status": "RUNNING",
  "note": "Mission started manually."
}
```

Business rules still validate transition.

---

### GET `/api/missions/{id}/results`

Returns:

```json
{
  "success": true,
  "data": {
    "missionId": 100,
    "status": "COMPLETED",
    "totalTargets": 5,
    "successfulTargets": 4,
    "failedTargets": 1,
    "targets": []
  }
}
```

---

### GET `/api/missions/{id}/waypoints`

Returns route/waypoint plan.

---

### GET `/api/missions/{id}/logs`

Returns operational history.

---

## 12. Collection Attempt APIs

```text
GET /api/missions/{missionId}/collection-attempts
```

Gateway/internal API may create attempt data through sync payload rather than a public human endpoint.

---

## 13. Telemetry APIs

### POST `/api/device/telemetry`

Device-authenticated.

Example:

```json
{
  "missionId": 100,
  "uavId": 2,
  "gatewayId": 3,
  "recordedAt": "2026-09-20T01:05:00Z",
  "latitude": 10.1234567,
  "longitude": 106.1234567,
  "altitudeM": 12.4,
  "batteryPercent": 74,
  "currentWaypointNo": 2,
  "flightStatus": "AUTO"
}
```

Telemetry is optional and stored when available.

---

### GET `/api/missions/{id}/telemetry/latest`

Returns latest mission telemetry.

---

### GET `/api/missions/{id}/telemetry`

Returns historical telemetry.

---

## 14. Gateway Offline Sync API

### POST `/api/device/gateways/{gatewayId}/sync`

Device-authenticated.

Example request:

```json
{
  "batchKey": "gw3-20260920-000001",
  "missionId": 100,
  "records": [
    {
      "sensorNodeCode": "SN-001",
      "channelCode": "temperature",
      "sourceRecordKey": "SN-001-temperature-1726794300",
      "value": 31.5,
      "measuredAt": "2026-09-20T01:04:00Z",
      "collectedAt": "2026-09-20T01:05:10Z"
    }
  ],
  "collectionResults": [
    {
      "sensorNodeId": 10,
      "status": "SUCCESS",
      "attemptNo": 1,
      "recordsReceived": 1
    }
  ]
}
```

Server behavior:

1. authenticate gateway
2. verify batch
3. detect already-processed `batchKey`
4. validate each record
5. prevent duplicates using `sourceRecordKey`
6. save accepted readings
7. save collection results
8. evaluate alerts
9. return per-record outcome

Example response:

```json
{
  "success": true,
  "data": {
    "batchKey": "gw3-20260920-000001",
    "accepted": 1,
    "duplicates": 0,
    "rejected": 0,
    "records": [
      {
        "sourceRecordKey": "SN-001-temperature-1726794300",
        "status": "ACCEPTED",
        "error": null
      }
    ]
  }
}
```

The endpoint MUST be idempotent.

---

## 15. Alerts

### GET `/api/alerts`

Filters:

```text
status
severity
alertType
farmId
zoneId
sensorNodeId
gatewayId
missionId
from
to
```

---

### GET `/api/alerts/{id}`

Returns alert plus handling history.

---

### POST `/api/alerts/{id}/acknowledge`

```json
{
  "note": "Operator is checking the sensor."
}
```

---

### POST `/api/alerts/{id}/notes`

Adds handling note without closing alert.

---

### POST `/api/alerts/{id}/close`

```json
{
  "note": "Issue resolved."
}
```

---

## 16. Notification APIs

```text
GET   /api/notifications
PATCH /api/notifications/{id}/read
```

Email sending is backend-driven based on alert/notification rules.

---

## 17. Dashboard

### GET `/api/dashboard/overview`

`operations.recentOwnedSeasonIds` contains up to two season IDs owned by the caller within the authorized farm filter, most recently created first. The Owner dashboard passes these IDs to `GET /api/crop-seasons/compare` to display recorded results. The array may contain fewer than two IDs.

For administrators, `history` contains daily event counts over the current UTC day and the preceding 29 days, through the time of the request. Each row contains `date`, `category` and `count`. Categories are `ALERT_OPENED`, `MISSION_{terminal status}`, and `{INSTALLATION|MAINTENANCE|REPAIR}_{job action}`. Only recorded events appear, ordered by date and category. The optional farm filter applies to every category. Owners receive no administrative history.


Example response data:

```json
{
  "farms": 1,
  "sensorNodes": {
    "total": 20,
    "online": 18,
    "offline": 2
  },
  "gateways": {
    "total": 2,
    "online": 1,
    "offline": 1
  },
  "missions": {
    "scheduled": 2,
    "running": 1,
    "failed": 0
  },
  "alerts": {
    "open": 3,
    "critical": 1
  }
}
```

---

## 18. Reports

Suggested endpoints:

```text
GET /api/reports/sensor-data
GET /api/reports/devices
GET /api/reports/alerts
GET /api/reports/missions
```

Possible formats:

```text
JSON initially
CSV optional
PDF optional if required by report deliverables
```

---

## 19. HTTP Status Code Rules

```text
200 OK
201 Created
204 No Content

400 Bad Request
401 Unauthorized
403 Forbidden
404 Not Found
409 Conflict
422 Unprocessable Entity

500 Internal Server Error
```

Examples:

```text
409:
duplicate device code
invalid current-state conflict
sync batch already processed with conflicting payload

422:
valid JSON but business rule failed
```

---

## 20. Authorization Matrix

| Policy | FarmAdministrator | FarmOwner | FarmEngineer | Technician |
|---|---|---|---|---|
| ManageUsers | Yes | No | No | No |
| ManageFarms | Yes | No | No | No |
| ReadFarmData | Yes | Yes | No | No |
| CreateDevices | Yes | No | No | No |
| ManageDevices | Yes | No | No | No |
| ConfigureThresholds | Yes | No | No | No |
| ManageMissions | No | Yes | No | No |

Human users authenticate with JWT Bearer. Gateway/device endpoints use independent Device Authentication with both `X-Api-Key` and `X-Gateway-Code`; human JWTs never substitute for device credentials. Device credentials do not grant access to human endpoints.

Administrator and assigned FarmOwner may read general farm data. Administrator manages farms, devices, thresholds and alert resolution; FarmOwner operates routine missions. All four supported roles may access their own notifications. Engineer/Technician contextual workflow modules are pending implementation.

FarmAdministrator has global farm access without membership. FarmOwner requires a current `user_farms` assignment to access a farm. Engineer and Technician require contextual workflow authorization; farm membership alone grants neither role general farm access. Roles still come exclusively from `user_roles`/`roles`.

UavDeviceOperator is retired from supported authentication and assignment. Historical mission fields such as `operatorNotes` remain operational notes, not authorization roles.

---

## 21. API Base Route Rule

All public endpoints must start at:

```text
/api
```

Do NOT add a version segment such as:

```text
/api/v1
/api/v2
```

unless the project explicitly decides to introduce API versioning later.

Current examples:

```text
/api/auth/login
/api/farms
/api/sensor-nodes
/api/missions
/api/alerts
```


## Farm-level access control

ROLE AUTHORIZATION answers "What is the user allowed to do?" FARM AUTHORIZATION answers "Which farm is the user allowed to do it on?" Both checks apply to human farm-scoped endpoints; the six-role-policy matrix above remains unchanged.

- FarmAdministrator has global access, with no `user_farms` row required.
- FarmOwner accesses assigned farms only. Engineer and Technician cannot use general farm endpoints. No assignments means empty scoped lists and aggregates; explicit existing resources outside access return 403.
- Only FarmAdministrator manages assignments through GET/POST `/api/farms/{farmId}/members` and DELETE `/api/farms/{farmId}/members/{userId}`.
- Assignment requires an existing active FarmOwner user. Administrators (including mixed admin/owner roles) cannot be assigned. Assigning/removing membership never changes global roles.
- Only administrators create farms; owner membership is assigned explicitly afterward. Existing farms/users receive no automatic assignments during migration.
- Current database roles and memberships are checked per operation. Removing a membership immediately denies subsequent requests using the same JWT. Stale memberships cannot grant access without a permitted current role.
- Farms, zones, nodes/channels, readings/history/latest/comparison, thresholds, missions and their child data/telemetry, alerts and farm-derived dashboard/report aggregates are scoped. Lists are filtered in SQL before paging/counting/aggregation. Every explicit farm/resource filter is authorized.
- Alerts resolve their farm through SensorChannel -> SensorNode -> Zone -> Farm, otherwise SensorNode -> Zone -> Farm, otherwise Mission -> Farm. Alerts without such an association are administrator-only. Gateway/UAV identity alone does not establish a farm.
- New alert notifications target administrators and eligible members of the resolved farm. Notification APIs retain user-specific ownership checks, including historical notifications after membership removal; they never expose another user's notification.
- Historical mission target IDs, outcome/status and sequence remain part of mission history. If a target sensor has since moved outside the viewer's accessible farms, its current `sensorName` is null rather than exposing live metadata from another farm.

UAV/Gateway catalog access and mission eligibility now use explicit RentalDeviceAssignment records linked to farms and rental periods; the physical equipment entities remain separate from farm ownership.

Direct UAV/Gateway catalog APIs scope FarmOwner reads to unreturned rental assignments with current linked owner/farm access; Admin retains global catalog access. Farm-scoped device reports/dashboard gateway counts use unreturned rental assignments in accessible farms (or the requested authorized farm), requiring the linked Owner for non-admin reads. Historical missions do not grant current equipment access; new assignments appear before any mission. An administrator's unfiltered aggregate remains global. Sensor-type definitions are a global catalog.

Gateway/device authentication remains X-Api-Key + X-Gateway-Code. `user_farms` is only for human users and is never applied to device identity or required for telemetry/sync ingestion. Human telemetry reads require mission-farm access.

Response conventions: 401 without valid authentication; 403 for denied role/farm access; 404 for nonexistent resources; 409 for duplicate membership; 400 for invalid request data; 422 for ineligible membership targets.

### Farm filters on aggregates

`GET /api/dashboard/overview` and `GET /api/reports/devices` also accept optional `farmId`. Existing sensor/mission/alert reports retain their farm/date/pagination filters. Explicit unauthorized farmId returns 403; absent farmId aggregates only assigned farms for Owner. Device reports associate UAV/gateway equipment via current rental assignments. Engineer/Technician general report access is denied.

## Device mission execution

Web users create and schedule through the existing human mission endpoints.
`MissionRequest.targetAssignments` contains `sensorNodeId`, `waypointSequenceNo`
and `sequenceNo`. IDs and sequences must be positive; sensor IDs and target
sequences must be unique. The waypoint sequence must exist in the submitted
waypoints. Multiple different sensors may share a waypoint.

`sensorNodeIds` is deprecated for scheduled plans, but remains supported for
legacy drafts. It may be omitted when assignments are supplied. If both fields
are supplied, their sensor ID sets must match exactly (including empty arrays).
Scheduling/starting requires every target to be mapped to this mission's
waypoint, and active sensors in the mission farm. Old unmapped drafts/scheduled
plans must be updated with explicit assignments before scheduling/starting.
Mappings are stored using the existing `MissionTarget.WaypointId`; nothing is
inferred from array position, sensor ID or coordinates. PUT replaces the plan,
including mappings, transactionally.

All endpoints below require **both** `X-Gateway-Code` and `X-Api-Key` through the
existing DeviceKey authentication scheme. Human JWT alone returns 401. Route
gateway ID must equal the authenticated `gateway_id` claim; the mission must
belong to that gateway. Mismatches return 403. Missing missions return 404.
Inactive/unrecognized gateway credentials return 401 at authentication; a
gateway deactivated during a write is rejected by the service with 403.

Base route: `/api/device/gateways/{gatewayId}/missions`

| Method and suffix | Behavior |
| --- | --- |
| GET `next` | At most one assigned SCHEDULED mission, ordered by scheduledStartAt then id ascending; no due-time filter. HTTP 200 with data=null if absent. |
| POST `{missionId}/downloaded` | Acknowledge only after gateway validation, verified local persistence. Requires SCHEDULED; status remains SCHEDULED. One gateway-origin DOWNLOADED log, even on concurrent retries. |
| POST `{missionId}/start` | SCHEDULED -> RUNNING, sets startedAt; shared resource, mapping, schedule and overlap checks. Already RUNNING returns success without changing timestamps/logs. |
| POST `{missionId}/complete` | RUNNING -> COMPLETED only with nonempty targets and no PENDING target; sets completedAt. Already COMPLETED is a successful retry. |
| POST `{missionId}/fail` | RUNNING -> FAILED; required nonblank failureReason, optional note. Sets failureReason/completedAt, raises existing MISSION_ERROR alert. Already FAILED succeeds only with the same trimmed reason; different reason is 409. |
| POST `{missionId}/cancel` | Existing PENDING/SCHEDULED/RUNNING -> CANCELLED semantics; optional reason. Already CANCELLED succeeds without rewriting original reason/log. Reports a locally handled physical abort, never controls motors. |

For UAV_FLIGHT, downloaded/start/complete require no JSON body. Ground missions use the revision-aware routes described below. Fail body:
`{"failureReason":"SENSOR_TIMEOUT","note":"Sensor SENSOR-002 was not discovered."}`.
Cancel body: `{"reason":"Operator aborted mission."}` (or `{}`).
Action text is bounded to 10,000 characters by existing action validation.
Invalid input is 400, invalid transition/incompatible retry is 409, and failed
resource/target-completion business rules are 422. Retrying a different terminal
action cannot reopen or overwrite a terminal mission.

Next response (only device-facing plan data; DeviceCode comes from SensorNode):

```json
{
  "success": true,
  "data": {
    "id": 15, "name": "FARM-MISSION-001", "status": "SCHEDULED",
    "gatewayId": 1, "uavId": 1,
    "scheduledStartAt": "2026-10-09T01:00:00Z",
    "scheduledEndAt": "2026-10-09T01:30:00Z",
    "waypoints": [{"id":100,"sequenceNo":1,"latitude":null,"longitude":null,
      "localX":0.5,"localY":0,"altitudeM":0.35,"actionType":"COLLECT","plannedHoldSeconds":10}],
    "targets": [{"id":22,"sensorNodeId":5,"deviceCode":"SENSOR-001",
      "waypointId":100,"waypointSequenceNo":1,"sequenceNo":1,"status":"PENDING"}]
  },
  "message": null
}
```

Action responses are HTTP 200 with standard envelope:

```json
{"success":true,"data":{"id":15,"status":"RUNNING","startedAt":"2026-10-09T01:00:00Z","completedAt":null,"failureReason":null},"message":null}
```

Legacy UAV gateway workflow: pull -> validate/persist/verify -> downloaded ACK ->
local START -> await backend start success -> switch STA to Tello -> execute
offline -> safely land -> reconnect Internet -> existing `/sync` with missionId,
readings and collectionResults -> inspect per-item outcomes/retry failures ->
complete/fail/cancel. Download is not flight authorization. Backend cannot verify
LittleFS persistence or physical landing; those are gateway responsibilities.

Both GPS and local coordinates remain supported. AltitudeM is checked for
nonnegative supported storage range; no backend 0.40 m ceiling exists. ESP32
enforces its configurable ceiling and rejects plans incompatible with Tello.
Device responses never expose API keys, hashes, Wi-Fi secrets or human JWTs.

### PowerShell examples

Use a provisioned gateway and mission ID. The create/schedule request is sent
separately using a human account. Execute each next step only after the prior
response and corresponding local persistence/flight/sync operation succeed.

```powershell
$base = 'https://localhost:5001/api'
$gatewayId = 1
$missionId = 15
$headers = @{ 'X-Gateway-Code' = 'GATEWAY-001'; 'X-Api-Key' = $env:GATEWAY_API_KEY }
$root = "$base/device/gateways/$gatewayId/missions"
Invoke-RestMethod "$root/next" -Headers $headers
# After verified local persistence:
Invoke-RestMethod "$root/$missionId/downloaded" -Method Post -Headers $headers
# After explicit local START, while still online:
Invoke-RestMethod "$root/$missionId/start" -Method Post -Headers $headers
# After local flight, safe landing and reconnection; sync.json uses existing contract:
Invoke-RestMethod "$base/device/gateways/$gatewayId/sync" -Method Post -Headers $headers -ContentType 'application/json' -InFile .\sync.json
# Choose one terminal outcome after processing sync acknowledgements:
Invoke-RestMethod "$root/$missionId/complete" -Method Post -Headers $headers
# Alternatives to complete:
# Invoke-RestMethod "$root/$missionId/fail" -Method Post -Headers $headers -ContentType 'application/json' -Body '{"failureReason":"SENSOR_TIMEOUT","note":"Sensor unavailable"}'
# Invoke-RestMethod "$root/$missionId/cancel" -Method Post -Headers $headers -ContentType 'application/json' -Body '{"reason":"Operator aborted mission."}'
```

There is no generic `/result` endpoint or fingerprint acknowledgement in this
contract. Existing ESP32 firmware needs a subsequent integration update to use
the envelope, downloaded/start gates, mission-associated sync and these terminal
endpoints. This backend task does not change firmware or validate physical flight.

## Gateway credential management

All four routes require JWT Bearer and the existing **ManageDevices** policy (FarmAdministrator). Responses use the usual `{ data: ... }` envelope and `Cache-Control: no-store`. DeviceKey credentials cannot call these human routes.

| Method | Route | Result |
|---|---|---|
| POST | /api/gateways/{gatewayId}/credential | 201, one-time credential |
| POST | /api/gateways/{gatewayId}/credential/rotate | 200, one-time replacement credential |
| DELETE | /api/gateways/{gatewayId}/credential | 204, idempotent soft revocation |
| GET | /api/gateways/{gatewayId}/credential/status | 200, metadata only |

No request body is required. Issuance returns `{ gatewayId, gatewayCode, apiKey, createdAt }`. The raw `apiKey` appears only in this create/rotate response and must be copied immediately. There is no key-retrieval endpoint. Status returns `{ gatewayId, gatewayCode, hasCredential, isActive, createdAt, lastUsedAt, revokedAt, keyPrefix, pairedAt }`. Dates and prefix are null before first issuance. The optional timestamp `pairedAt` reports when the Pi acknowledged saving the current active credential for the matching gateway ID, code and inventory serial. Manual credentials and revoked keys have no pairing timestamp. `hasCredential` includes revoked history; `isActive` also requires an active gateway. Status never contains `apiKey` or `keyHash`.

Missing gateway: 404. Create/rotate on inactive gateway: 422. Create while a credential is active: 409. Rotate without an active credential: 409 (create instead). Revoke works on inactive gateways and is idempotent. Creating again after revocation is supported. Concurrent changes are serialized and cannot leave multiple active credentials.

Device authentication still uses `X-Gateway-Code` and `X-Api-Key` with the **DeviceKey** scheme for all existing `/api/device/...` routes. It now reads only database credentials; old `DeviceAuthentication:Credentials` configuration no longer authenticates. Use the management API/UI to provision each physical gateway after migration. Successful authentication updates `lastUsedAt`; invalid keys do not. Revocation/rotation takes effect for subsequent authentication immediately, with no cached key/configuration fallback. Human JWT alone never substitutes for the two device headers.

ESP32 sync request (body must follow the existing sync contract):

```http
POST /api/device/gateways/{gatewayId}/sync
X-Gateway-Code: GW-ESP32-01
X-Api-Key: <one-time generated API key>
Content-Type: application/json
```
# Admin gateway/UAV flight tests

`POST /api/gateways/{gatewayId}/flight-tests` accepts `{ "requestKey": "unique-client-key" }`
and returns HTTP 202 with the normal `success/data` envelope. Only a current active
`FarmAdministrator` may create or read tests. `GET /api/gateways/{gatewayId}/flight-tests/{id}`
returns status and connection/flight evidence. Repeating a request key for that gateway
returns the original test, including after completion/expiry; use a new key for a new test.
The gateway must have an assigned active UAV. Equipment reserved by a scheduled/running
mission or another active flight test cannot be used. Target100cm and hold3000ms are fixed.

Device-only routes require `X-Gateway-Code` and `X-Api-Key`, with route identity matching
the authenticated gateway. Human JWTs cannot substitute:

- `GET /api/device/gateways/{gatewayId}/flight-tests/next`: data is null or a queued command.
- `POST /api/device/gateways/{gatewayId}/flight-tests/{id}/claim`: claims an unexpired command.
- `POST /api/device/gateways/{gatewayId}/flight-tests/{id}/result`: reports
  `{status,gatewayConnected,uavConnected,landed,takeoffAttempted,observedAltitudeCm,heldMs,errorCode}`.

Command/response data includes `id,gatewayId,uavId,status,altitudeCm,holdMs,expiresAt` and
nullable result fields. Results are idempotent only for identical evidence. COMPLETED
requires takeoffAttempted, both connections, landed=true, altitude97..103cm, heldMs>=3000,
and errorCode=null. FAILED after a takeoff requires confirmed landing; otherwise report
RECOVERY_REQUIRED. A pre-takeoff interrupted claim may report FAILED with takeoffAttempted=false,
zero altitude/hold and an error code even if the claim did not reach the backend.
Queued commands expire after120seconds. Claimed/recovery commands never auto-requeue or
auto-release reservations. See [setup and hardware boundaries](../devices/FLIGHT_TEST_RUNBOOK.md).

## Geographic Farm and Zone boundaries

FarmRequest/ZoneRequest and their responses accept a nullable `boundary` GeoJSON object:
`{"type":"Polygon","coordinates":[[[106,10],[107,10],[107,11],[106,11],[106,10]]]}`.
Coordinates use longitude then latitude. One exterior ring is supported; holes and non-Polygon geometries are rejected. An unclosed input ring is closed before storage. At least three distinct vertices, valid coordinate ranges, non-zero area and no self-intersections are required (400 on invalid input).

POST/PUT and list/detail responses retain existing center fields. When boundary is supplied the server calculates the vertex centroid (same as Turf.centroid), overriding supplied center values. Null/omitted boundary retains the legacy center-only representation; PUT with null/omitted boundary clears a prior boundary. The frontend always sends its current boundary explicitly.

A Zone with a boundary must be covered by its parent Farm boundary, including shared edges. Without a parent boundary, containment cannot be checked. Updating a Farm boundary also validates existing Zone boundaries. Existing role and farm-access policies are unchanged.
# Tello mission compatibility

Mission schedule and start operations apply the ESP32 `mission_flight` contract when the assigned UAV's `model` contains `Tello` (case insensitive). Draft plans may remain incomplete. Unsupported ready plans return 422:

- 1–16 waypoints and 1–8 explicitly mapped targets.
- `localX` and `localY` are required meters relative to the takeoff origin, within ±100m, at whole-centimeter precision. GPS-only plans are rejected; no GPS conversion is performed.
- `altitudeM` is required, 0.8–1.2m with whole-centimeter precision; nominal takeoff/mission altitude is 1m.
- Actions are normalized to `MOVE`, `HOLD`, or `COLLECT`; `WAIT` and `COLLECT_SENSOR` are accepted aliases. Missing action defaults to `MOVE`. `plannedHoldSeconds` is 0–30, default 0.
- Targets must map to `COLLECT` waypoints, and each `COLLECT` waypoint must have at least one target.
- Each nonzero X/Y axis displacement must be at least 0.2m. The route includes automatic return to local origin at the final waypoint altitude. The 128-step capacity includes one altitude step and one waypoint marker per waypoint plus all outbound/return axis movements, split into segments up to 1m (short remainders are redistributed).

Device `POST /api/device/gateways/{gatewayId}/missions/{id}/start` requires an existing `DOWNLOADED` acknowledgment for Tello missions; otherwise it returns 409. A repeat `/downloaded` during `RUNNING` succeeds only when the same gateway already has a download log, returns the current state and creates no log. Terminal missions reject `/downloaded`. Existing response envelopes and generic UAV planning behavior remain unchanged.

Human `/api/missions/{id}/start` returns 409 for Tello missions. Use scheduled launch
approval or start locally on the assigned gateway, which acknowledges RUNNING before switching Wi-Fi.
Changing status manually would otherwise remove the mission from the scheduled
download queue without commanding the aircraft.

## Scheduled mission launch
Human GET `/api/missions/{id}/launch` requires ReadFarmData plus mission-farm access.
POST `/api/missions/{id}/launch/approve` requires ManageMissions plus farm access;
body `{ "confirmAircraftReady": true, "confirmAreaClear": true, "planRevision": 2, "session": "<32 hex characters from launch status>" }`.
Approval requires fresh gateway readiness (30s), the displayed plan revision/session,
and time from start minus 10 minutes up to (exclusive) min(start plus 60s, scheduled end).
Device POST `/api/device/gateways/{gatewayId}/missions/{id}/launch/ready` and
`/launch/consume` require DeviceKey authentication; body `{ "session": "<random per-boot 32 hex characters>", "planRevision": 2 }`.
Readiness response includes state, planRevision, scheduledStartAt, expiresAt, readyAt,
approvedAt and session. States: WAITING_FOR_GATEWAY, AWAITING_CONFIRMATION,
WAITING_FOR_TIME, READY_TO_START, CONSUMED, MISSED, TERMINAL, UNAVAILABLE.
Only the first successful consume returns START_ACCEPTED and atomically transitions
RUNNING. Retries return CONSUMED, never another flight authorization. Expired readiness
cancels an unstarted mission and returns MISSED. Identity/role/farm denial is 401/403;
stale plans or invalid launch gates return 409; invalid confirmations/session return 400.
Mission detail and device next include planRevision. Replanning/rescheduling invalidates
readiness and approval. Local explicit device start remains supported separately.






User creation (`POST /api/users`) requires exactly one supported non-administrator role in `roles`.
Missing/null, empty, duplicate or unsupported roles are rejected with HTTP 400.
The existing prohibition on creating FarmAdministrator accounts remains.


### Audit remediation: unresolved sensor records
Device sync accepts optional `unresolvedRecords` (maximum 100), each with
`sensorNodeCode`, `sourceRecordKey`, and `payload` containing the original record
object (`deviceCode`, canonical `recordId`, positive uint32 `sequence`). Original
uncertain timestamps remain unchanged. Records are stored separately from validated
channel readings and do not generate threshold alerts. `data.unresolvedRecords`
returns index/sourceRecordKey/status/error outcomes. Only ACCEPTED/DUPLICATE
acknowledges durable archival. A partial batch reconsiders rejected indexes on retry,
while accepted indexes retain their original outcome. Normal reading counts remain
in accepted/duplicates/rejected; archive outcomes are counted separately in that array.

GET `/api/sensor-nodes/{id}/unresolved-records?page=1&pageSize=20` returns a standard
paginated envelope with id, sensorNodeId, gatewayId, missionId, sourceRecordKey,
payload and receivedAt. ReadFarmData and current node-farm access are required.
The sensor detail page displays these separately as readings needing review.

Flight-test result recovery: RECOVERY_REQUIRED may resolve to FAILED only with
landed=true and uavConnected=true, keeping the original takeoffAttempted,
observedAltitudeCm, heldMs and errorCode. Completion cannot be fabricated during
recovery. Identical result retries remain idempotent.

### Updated SRS role migration (2026-10-28)

Migration `20261028065024_UpdatedOperationalRoles` adds Technician without converting legacy operator accounts. Legacy role rows and memberships remain inert audit data. Only explicit administrator assignment grants Technician. Downgrade preserves assigned Technician rows; re-upgrade is idempotent. No application database migration has been run by this task.

Engineer/Technician job context and rental-based device scoping remain pending subsequent phases; the current generic farm API intentionally denies these roles. Device credentials are preserved.

### Consultation intake and follow-up (Phase 2, partial)

- `GET /api/consultations/{id}` trả `engineerTaskCompleted`, `canRequestReturn`, `canRequestCancellation` và `canApproveAssignmentRequest` theo vai trò và trạng thái hiện tại.
- AE được phân công gửi `POST /api/consultations/{id}/return-requests` với `{ reason }` để xin trả hoặc `{ reason, cancelConsultation: true }` để yêu cầu kết thúc tư vấn khi khách hàng không còn nhu cầu. Lý do bắt buộc, tối đa 1.000 ký tự.
- Admin xử lý cả hai loại qua `POST /api/consultations/{id}/return-requests/review` với `{ requestId, approve }`. Duyệt trả đưa hồ sơ về `NEW` và gỡ phân công. Xác nhận kết thúc chuyển hồ sơ sang `CANCELLED` và ghi `CANCEL_APPROVED` để phân biệt với hồ sơ đã hủy trước đây. Yêu cầu trùng hoặc thao tác không còn đủ điều kiện trả 409. Tuyến `POST /api/consultations/{id}/close` đã được gỡ.

`POST /api/consultations` is anonymous and returns only `{ id, status }` in the data envelope. Required fields are `customerName`, `phone`, `email`, `farmLocation`, `farmArea` (hectares), `cropType`, `serviceNeed`, `content` and `preferredChannel` (`ONLINE` or `ON_SITE`). Submission persists NEW plus history and queues WEB/EMAIL notifications for administrators. The confirmed `channel` starts unset.

Administrators use `GET /api/consultations?inbox=true` for unassigned summaries. Engineers see their own assigned work, including `customerName` in list responses. Summaries omit phone and email. Administrators read `GET /api/consultations/{id}/assignment-candidates` for active engineers ordered by open count, including capacity and any blocking reason. `POST /api/consultations/{id}/assign` takes `{engineerId}`, transitions NEW to IN_PROGRESS, and rechecks capacity and prior returns atomically. Detail GET allows administrators and the assigned engineer. Follow-up accepts required `notes`, `contactResult`, `nextAction` from the assigned engineer.

Consultation detail responses include the current `engineerName`. History entries include `actorName` and, where applicable, `previousEngineerName`, `assignedEngineerName`, or `linkedOwnerName`. These fields are nullable when a name cannot be resolved. Existing IDs and history notes remain available to API consumers.

New assignments enter `PENDING_ACCEPTANCE`. The detail response includes the latest `assignment` with its ID, engineer name, UTC assignment time, five-hour response deadline, status and any recorded outcome. The assigned engineer responds with `POST /api/consultations/{id}/assignment-response` and `{assignmentId, accept, reason}`. Rejection requires a reason. Success returns 204. Acceptance changes the case to `IN_PROGRESS`. Rejection or expiry changes it to `NEEDS_REASSIGNMENT` and places it in the administrator inbox. The deadline is enforced by the API and a startup and minute-based background check. Cases already in progress retain their existing assignments.

To transfer an IN_PROGRESS case directly, the administrator sends `{engineerId,expectedEngineerId}` to the same assignment endpoint, where `expectedEngineerId` is the current assignee. A stale assignment or a pending return request returns 409. Both engineers are notified, and the transfer is recorded in history.

The assigned engineer can POST `/{id}/return-requests` with `{reason}`. The administrator reviews it at `/{id}/return-requests/review` with `{requestId,approve}`. Approval clears the assignment and blocks reassigning that case to the same engineer. Rejection retains the assignment. The assigned engineer can POST `/{id}/close` with `{status:"COMPLETED"|"CANCELLED",reason?}`. Return approval and closure are blocked while a PayOS payment result is unresolved.

### Farm survey revisions (Phase 2, partial)
The assigned Agricultural Engineer records a survey with POST `/api/consultations/{id}/surveys`. Body: `expectedRevision` (0 initially), `farmName`, `farmLocation`, optional `farmArea` in hectares, `monitoringNeeds`, optional `notes`, and 1–100 relational `zones`. Each zone has `name`, optional `crop`, optional `cropAgeDays`, optional `symptoms`, and required `installationLocation`. Optional unknown values stay null; zero crop age is distinct from unknown.

GET on the collection returns paged revision summaries, newest first. GET `/{surveyId}` returns a specific immutable revision. Every save appends a revision and consultation history event in one transaction. A stale expectedRevision returns 409 without overwriting history. Writes require an IN_PROGRESS consultation and its assigned active Engineer; owner identity is not inferred from a public email or phone. Admin/owner contextual survey reads, survey image uploads and linkage to an administered farm are still pending. Existing farm/zone inventory is not created or modified by recording a survey.

Implementation assumptions: survey revisions are snapshots per consultation, area uses hectares, crop age uses days, zone names are unique within a revision. These units and limits are not prescribed literally by the SRS. SRS optional survey images remain an open requirement, not represented by arbitrary external URLs.

### Consultation customer/farm binding and survey sharing
Administrator may read consultation summaries/details through the existing GET endpoints, but cannot claim work, record surveys or add engineer follow-up solely by holding the administrator role. PUT `/api/consultations/{id}/customer-farm` accepts `{ ownerId, farmId }`, requires an active FarmOwner with current membership in that farm, and appends CUSTOMER_BOUND history. Binding is only permitted during IN_PROGRESS. Repeating the same binding is idempotent; changing an existing binding returns 409 to prevent sharing earlier customer records with a different account. This one-time binding is an implementation assumption until a separately authorized correction flow is specified.

GET `/api/farms/{farmId}/survey-consultations` returns paginated linked consultation summaries; owners see only their own linked records and must retain current farm membership. GET consultation survey list/detail permits Admin, assigned Engineer, or explicitly linked Owner with current membership. Owner access does not include internal consultation contact/follow-up details and never permits survey edits. Public email/phone values grant no account or farm access. Admin performs binding in the consultation detail UI; Admin/Owner access shared surveys from the farm page.

Migration `20261028122649_ConsultationCustomerFarm` adds nullable owner/farm references with RESTRICT foreign keys and owner/farm index. Existing requests remain unbound. No application database migration was executed. Survey images and downstream proposal/deposit/installation workflows remain pending.

### Device proposals and installation submission (Phase 2 checkpoint)
GET `/api/consultations/{id}/proposals` (paged newest first) and `/{proposalId}` allow Administrator, assigned Engineer, or linked Owner retaining current farm membership. POST collection requires assigned Engineer and body `{ expectedRevision, surveyId, rentalMonths, requestedInstallationAt, notes, lines: [{ surveyZoneId, deviceType, quantity, installationLocation }] }`. Each save appends an immutable revision; survey and all referenced zones must belong to this consultation. A stale expectedRevision returns 409.

POST `/{proposalId}/confirm-plan` records customer agreement by the assigned Engineer. POST `/{proposalId}/confirm-deposit` records external deposit confirmation by that Engineer or Administrator. Both require `{ note }` evidence/reference; no payment gateway is involved. Transitions are DRAFT -> PLAN_CONFIRMED -> DEPOSIT_CONFIRMED -> SUBMITTED; confirmation/submission requires the newest proposal and newest survey. Earlier versions and confirmation history remain intact. A revision does not inherit confirmations.

POST `/{proposalId}/submit-installation` requires assigned Engineer, confirmed plan/deposit, a linked currently authorized Owner/farm, an active farm and future requested installation time. Creates a separate SUBMITTED installation request and administrator WEB/EMAIL notifications atomically. Duplicate submission returns 409. Admin review/assignment and downstream rental activation are still pending Phase 3/4, not implied by submission.

Assumptions where the SRS gives no literal limits: rental duration 1–120 months, 1–100 relational proposal lines, quantity 1–10000, confirmation note required up to 2000 characters. Device type is a descriptive proposal value; inventory assignment occurs in the later installation/rental workflow. No application database migration has been run.

### Installation request review
GET `/api/installation-requests` returns paginated scoped summaries: all for Administrator, assigned consultation requests for Engineer, linked requests for Owner with current farm membership. GET `/{id}` includes submitted proposal devices, rental duration, requested appointment, plan/deposit confirmation evidence and review decision. Technician has no request access merely through the technician role.
POST `/{id}/approve` or `/{id}/return` requires Administrator and `{ note }` (nonblank, max 2000). Only SUBMITTED may transition to APPROVED or RETURNED. Approval rechecks confirmed proposal evidence, future requested appointment, active farm and current owner membership. Approval authorizes scheduling only; it creates neither a job nor a rental. Return and approval both retain reviewer/time/note, append consultation history, and notify the submitting engineer through WEB/EMAIL.
A returned request remains immutable history. The assigned engineer creates a new proposal revision, records plan/deposit confirmations for that revision, and submits a separate request. Existing pending/approved requests block duplicate submissions. Repeated or conflicting review returns 409. All review writes serialize on the consultation/request; authorization is rechecked from current database roles.
Implementation assumption: review notes are required for approval as well as return. SRS explicitly requires a return reason and does not prescribe literal enum names or note length. Technician assignment/report/owner confirmation/final approval remain Phase 3 follow-up work.

### Installation job assignment and work queue
POST `/api/installation-requests/{id}/jobs` requires current Administrator, an APPROVED request, active Technician and future appointment; body `{ technicianId, scheduledAt, note }`. There is at most one job per request. GET `/api/installation-jobs/technicians` is an administrator-only paginated list of active technician IDs/names. GET `/api/installation-jobs` returns scoped paginated jobs; GET `/{id}` includes the submitted survey location, proposed device lines and append-only job history. Admin sees all; Engineer requires assigned consultation; Owner requires linked identity/current farm membership; Technician requires current assignment. For jobs with a linked survey, GET /api/installation-jobs/{id} includes nullable survey.email from the consultation for the assigned technician and Admin. Other readers receive no email value. The list omits email. Job access grants no general farm access or access to deposit records.
POST `/api/installation-jobs/{id}/assignment` requires Admin and `{ expectedRevision, technicianId, scheduledAt, note }`; changes assignment/appointment on ASSIGNED or IN_PROGRESS work, resets ASSIGNED, advances revision and preserves previous events. POST `/{id}/start` requires current assigned Technician and `{ expectedRevision }`, changes ASSIGNED to IN_PROGRESS and advances revision. Stale revisions and invalid transitions return 409; nonassigned technicians return 403. Assignment checks current role/status under ordered user locks and serializes job mutations. Notifications inform the assigned technician, displaced technician and linked owner when appointment/assignment changes.
Implementation assumptions: appointment is a single UTC instant (no duration or invented calendar conflict policy); reassignment/rescheduling resets work to ASSIGNED and requires technician start again. Starting before the appointment is allowed because SRS specifies no start-time window. Notes required, max 2000. Reports, checks, evidence images, owner confirmation and final Admin approval remain pending; IN_PROGRESS is not completion or rental activation.

### Installation report versions and handover decisions (backend checkpoint)
GET `/api/installation-jobs/{jobId}/reports` and `/reports/{id}` use the same current job read scope. POST `/reports` requires current assigned Technician, IN_PROGRESS/REWORK and expected job revision. Body: `{ expectedRevision, notes, issues?, devices: [{ proposalLineId, sensorNodeId?, uavId?, gatewayId?, installationLocation, accessoriesChecked, connectivityPassed, operationPassed, testResults }] }`. Each device row references exactly one registered active asset, each physical device appears once, and every proposed line quantity must be covered. Sensor nodes must belong to the job farm. Outcomes are required booleans (omitted is invalid); failed checks require issue details. Persisted reports/checks are immutable revisions; report submission changes job to REPORT_SUBMITTED and notifies Owner/Admin.
POST `/confirm-handover`, `/approve`, `/return` take `{ expectedRevision, reportId, note }` and require the latest report and current job revision. Linked current FarmOwner confirms REPORT_SUBMITTED -> OWNER_CONFIRMED. Admin approves OWNER_CONFIRMED -> APPROVED only if all checks pass, or returns REPORT_SUBMITTED/OWNER_CONFIRMED -> REWORK with reason. Decisions and confirmations retain actor/time/note on the precise report; subsequent report versions do not inherit confirmation. All changes append job history and queue notifications transactionally. Approval does not activate rental.
Assumptions: all three checks apply to every reported device; up to 1000 checks per report; issues are descriptive, failed checks are the mechanical approval gate. Device types are the proposal's free-text descriptions, not a new catalogue taxonomy. UAV/gateway exclusivity and actual farm assignment are still required in the rental phase. Secure images, a technician asset-selection/report-entry UI, broader concurrency/negative regression cases and live browser E2E remain incomplete; this checkpoint is not full UC11–13 completion.

### Administrator device allocation and technician report entry
PUT `/api/installation-jobs/{id}/devices` requires current Admin and `{ expectedRevision, note, devices: [{ proposalLineId, sensorNodeId?, uavId?, gatewayId? }] }`. Exactly one typed active registered device per entry, no duplicate physical devices, exact proposal quantities, sensor farm scope. Only ASSIGNED/IN_PROGRESS/REWORK accept changes. Prior active allocation records receive released_at, new rows retain device code/name snapshots and allocating actor/time; job revision/history advance atomically. Filtered unique indexes prevent overlapping active allocations across jobs, including concurrent requests; conflicts return 409 and roll back replacement.
GET the same route uses current job read scope and exposes only current allocated device names/codes/typed IDs. Technician report submission must exactly match this allocation, closing the earlier broad UAV/gateway input eligibility. Frontend admin selects from existing registered catalogs (sensors filtered to farm), technician form loads only job allocation and requires explicit accessory/connectivity/operation results, locations, evidence and notes. Failed checks require issues. Successful submission returns to persisted job/report state; errors keep draft values. No arbitrary device-ID entry in the technician form.
Reservations are retained after installation approval for the upcoming rental lifecycle; rental activation/return/replacement must integrate these records before Phase 4 is complete. Existing pre-allocation reports remain historical but new submissions require explicit allocation. No automatic inferred device assignment or production database migration occurs.

Proposal capacity correction: device quantities now have a per-line maximum of 1000 and a total proposal maximum of 1000, matching allocation/report limits. This replaces the earlier 10000-per-line assumption and prevents an accepted proposal becoming impossible to report. Tests cover single-line overflow and aggregate overflow; SRS does not prescribe these numerical limits.

### Survey and installation image evidence
Survey creation and installation-report submission accept optional `images: [{contentType, dataBase64}]`. Supported MIME types are `image/png` and `image/jpeg`; at most five images, each at most 2 MiB decoded. Invalid encoding, mismatched signatures and excess limits return 400. These two write endpoints allow at most 20 MiB JSON bodies including base64 overhead and existing fields. Omitted/null images mean no images in the new revision.
Scoped detail responses include `images` with the same fields; list responses do not include image content. Detail access uses current survey/job permissions, with no public image URL or standalone upload. Responses disable caching. Images are saved atomically with the immutable survey/report revision; new versions do not automatically inherit evidence unless explicitly supplied.

### Rental contracts (updated SRS)
GET `/api/rental-contracts` is paginated and scoped to current Admin, linked Owner with farm membership, or the consultation's Engineer. GET `/{id}` includes assigned devices, actual installation locations, return timestamps and dated audit history; Technician has no general contract access.
Admin POST `/api/installation-jobs/{jobId}/rental-contract` accepts `{startAt,endAt,note}` after final installation approval, creating one DRAFT per job. POST `/api/rental-contracts/{id}/activate` accepts `{expectedRevision,note}` and requires the agreed period to have begun and not expired. POST `/{id}/extend` accepts `{expectedRevision,endAt,note}` for a later externally confirmed end. POST `/{id}/end` requires `{expectedRevision,note,devicesReturned:true}`; records retrieval and releases reservations. All dates are UTC. Owner handover/installation approval never activates a rental automatically.
Stale revision, wrong state and duplicate creation return 409; invalid dates/missing evidence/return confirmation return 400; inactive or unassigned farm/devices return 422. Current linked owner and active devices are checked on creation/activation/renewal. Expiration does not release devices. Ended contracts retain all history and cannot be renewed.

### Mission rental eligibility
Existing mission plan/schedule/start and launch-readiness/approval APIs now return 422 when selected UAV/gateway lacks a current assigned rental covering the mission period. Changing farm membership does not create a device assignment. Cancellation and terminal result/sync APIs remain available under existing access rules after rental expiration. Rental end returns 409 while related flight operations remain active or need recovery.

### Equipment catalog rental scope
GET `/api/uavs` and `/api/gateways` filter Owner rows before count/pagination to unreturned rental assignments linked to that owner with current farm membership. Detail endpoints reject existing but unassigned equipment with403. Admin retains full catalog access. Both list/detail add nullable `rental: {farmId,startAt,endAt,status}`; ACTIVE past end is reported EXPIRED immediately. DRAFT/EXPIRED unreturned equipment remains visible for tracking but is not eligible for missions. Returned devices remain in contract history and leave the Owner's live catalog. Device heartbeat and internal equipment lookup retain their separate authentication paths.

### Mission operational notes
`POST /api/missions/{id}/notes` accepts `{ "note": "Field observation" }` (nonblank, maximum2000 characters) and returns204. Current FarmOwner mission-management permission and farm membership are required. Appends an `OPERATIONAL_NOTE` mission log with authenticated user/time; does not replace planning notes, change status/plan revision, create collection outcomes or send flight commands. Notes may be appended to terminal missions for follow-up observations. Existing scoped/paginated mission logs expose the history. No new table or migration.

### Mission note image evidence
Mission note POST optionally accepts `images: [{ contentType, dataBase64 }]`, using the existing limit of five PNG/JPEG images, two MiB each and a20MiB request ceiling. Images and note are committed atomically. Mission log list adds `imageCount`, not image bytes. `GET /api/missions/{id}/notes/{noteId}/images` returns the evidence array under current mission read authorization, checks the note belongs to this mission, and disables response caching. Unknown/mismatched note returns404; loss of farm access returns403. Existing result counts and lifecycle are unchanged.

### Device incident intake
The owner’s paginated GET /api/farms response includes awaitingActivation and optional supportDevices (setupId, zoneId, name, serial). Preview records belong to the owner's accepted, unreleased installations. They do not grant reporting rights. When awaitingActivation is true, farm-only incident submissions and crop condition report creation are blocked, including when no device was selected. Existing active-rental checks still apply to an identified rental device.

`GET /api/device-incidents/reportable-contracts` returns a paginated list for the current FarmOwner with contract `id`, `farmId`, `farmName`, `status` and nullable `electronicRentalId`. `GET /api/device-incidents/reportable-contracts/{id}/devices` returns the device selection for that contract. For MF01, each entry uses the stock serial ID and includes the catalog name, SKU, serial, device status, Farm and optional Zone. Farm-scoped UAVs and UAV gateways use the main rental period. Other hardware also requires a current Zone term. Released equipment and expired or unactivated MF01 contracts are ineligible. Offline or faulty hardware remains reportable while still rented. Eligible legacy entries use the assignment ID.

`GET /api/device-incidents` lists scoped incidents. `GET /api/device-incidents/{id}` returns evidence and reporter. `POST /api/device-incidents` accepts `rentalContractId` with `stockSerialId` for an active MF01 rental, `rentalDeviceAssignmentId` for a legacy rental, or `farmId` for a report without identified equipment. For MF01, supplied `farmId` or `zoneId` must match the installation. Description is optional (max 4,000 characters). Blank input is stored as “Không có mô tả”. Optional fields include `missionId` and `images` with Base64 evidence. Send up to five PNG/JPEG images (2 MiB each) or one MP4 video (10 MiB, contentType video/mp4). Video is limited to incidents. Only the current FarmOwner can submit. A linked mission must belong to the reporter and the same farm. A farm-only report requires an active farm within the reporter's current membership. If the request identifies equipment, the mission must also include it. Legacy paper rentals can report assigned, unreturned equipment after approved handover, including drafts that start the next day and expired rentals awaiting return. The legacy path excludes ended rentals, released allocations and equipment claimed by MF01. Success is `201 OPEN`. Report and active-admin notifications commit together. Incident and service job detail include `installedDevice` for MF01 with contract, stock serial, Farm and optional Zone.

#### Optional observations on incident intake and detail

The following fields apply to all three sources. The reporter can omit any field or send `null`. Both the `201` response and the scoped detail response return the stored values.

| Field | Accepted value |
|---|---|
| `reportedZoneId` | Positive Zone ID belonging to the Farm resolved from the authorized report source. A farm-wide UAV may have a reported Zone even when `installedDevice.zoneId` is null. |
| `detectedAt` | ISO date and time with `Z` or an explicit `±HH:mm` offset. Must be at or before the server time. Returned in UTC. The server supplies `reportedAt` separately. |
| `symptomCode` | One of `DATA_LOSS`, `ABNORMAL_DATA`, `OPERATIONAL_ERROR`, `OTHER`. Codes are case-sensitive. |
| `reportedImpact` | Up to 1,000 characters before trimming. Blank text is stored as null. |

This example reports a symptom at Zone 8 for a farm-wide device. Use IDs from the current owner's rental and farm.

```json
{"rentalContractId":14,"stockSerialId":52,"description":"Thiếu số đo sau chuyến bay","reportedZoneId":8,"detectedAt":"2026-12-07T17:30:00+07:00","symptomCode":"DATA_LOSS","reportedImpact":"Chưa xác định được khu vực cần tưới."}
```

Invalid field values return `400`. A positive observed Zone ID missing from the authorized Farm returns `422`, including a Zone on another Farm owned by the same reporter. These errors create no incident or notification. The current reporter with farm access and administrators may read the details. Another owner of the same farm receives `403`.

The owner and administrator detail reads, evidence, and retry behavior were verified against the real API for MF03 intake. [MF03-08 acceptance results](../business/MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-08)

#### Retrying an incident report

`POST /api/device-incidents` accepts an optional JSON string `clientRequestId` for all three incident sources. Use one key per report. It is scoped to the authenticated reporter, case-sensitive and trimmed at both ends. A supplied key must contain non-whitespace text, have at most 100 characters before trimming and contain no control characters.

| Request | Result |
|---|---|
| First valid submission with a key | `201` with the created detail and Location. The transaction saves the incident, evidence, key, payload digest and one set of active-admin notifications. |
| Same reporter, key and equivalent content, including concurrent submissions | `200` with current detail for the original ID and original `reportedAt`. Use this to recover after a lost response. |
| Same reporter and key with different valid content | `409` with “Khóa gửi đã được dùng cho nội dung báo sự cố khác.” Check the existing report before submitting a separate report with a new key. |
| Key omitted or null | Each valid request creates an incident and returns `201`. |
| Invalid key, lost access or ineligible source | Invalid fields return `400`. Every submission rechecks current role, farm, equipment and linked Mission as applicable. A revoked farm membership returns `403`. A returned paper-rental device returns `422`. A rejected request writes no incident, key, evidence or notifications. |

Comparison uses the report source (Farm, assignment or contract/stock serial), Mission, trimmed description, observed Zone, detection instant in UTC at microsecond precision, symptom code, trimmed impact and ordered images. Blank impact is equivalent to null. An omitted or null image list is equivalent to an empty list. Each image is compared by its validated media type and decoded bytes. For equipment reports, a supplied Farm or installation Zone must still match the selected source.

### Service job assignment and start

**MF03-09 · Danh mục thiết bị cho sự cố chưa xác định thiết bị**

`GET /api/device-incidents/{id}/eligible-assignments?page=1&pageSize=20` yêu cầu quyền quản trị viên hiện tại. Backend lấy nông trại từ sự cố. `page` mặc định 1, phạm vi 1–21.474.836. `pageSize` mặc định 20, phạm vi 1–100. Các dòng được sắp theo ID lượt cấp thiết bị tăng dần.

```json
{"success":true,"data":[{"id":42,"code":"GW-01","name":"Cổng kết nối"}],"pagination":{"page":1,"pageSize":20,"totalItems":1,"totalPages":1}}
```

Danh mục dùng khi sự cố `OPEN`, chưa rõ thiết bị và chưa có công việc. Thiếu ứng viên hoặc hồ sơ đã xác định thiết bị, đã có công việc hay đã đóng thì trả `200`, `data: []`, `totalItems: 0`. Trang vượt trang cuối cũng có mảng rỗng nhưng giữ tổng sau lọc. Lỗi phân trang trả `400`, thiếu đăng nhập `401`, thiếu quyền `403`, mã sự cố không tồn tại `404`.

Khi tạo công việc cho hồ sơ chưa biết thiết bị, gửi giá trị `data[].id` trong `rentalDeviceAssignmentId` của lệnh POST bên dưới. Lệnh tạo kiểm lại điều kiện ngay lúc ghi. Nếu thiết bị vừa được trả, phản hồi `422` cho phép tải lại và chọn thiết bị khác. [Luồng và ngoại lệ MF03-09](../business/MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-09)

MF03-32 supersedes direct administrator assignment. `POST /api/device-incidents/{id}/jobs` creates one service job per incident. `POST /api/service-jobs/{id}/assignment` changes its assignment. Both require `type` (MAINTENANCE/REPAIR), an active `technicianId`, a nonblank `note` (max 2,000 characters), `expectedRevision` (0 on create) and three timestamps. Future `departureAt` ≤ farm appointment `scheduledAt` ≤ return `scheduledEndAt`. Return must be later than departure and within 24 hours of arrival. Missing times return 400. The availability query uses departure and return as `from` / `to`, `installationTrip=true` and arrival as `fieldAppointment`. Exclude the current service job on reassignment. Saving checks the shared calendar and creates a `PENDING_ACCEPTANCE` invitation. The earlier of departure and five hours after issue sets `responseDeadlineAt`.

Only the active invited technician may call `POST /api/service-jobs/{id}/assignment-response` with `{expectedRevision, accept, reason?}`. Declining requires a nonblank reason of up to 2,000 characters. Success returns 200 with updated detail and increments revision. `ACCEPTED` retains the reservation. `DECLINED` releases it and excludes that technician from future invitations for the same job. At the deadline `INVITATION_EXPIRED` releases the reservation and allows reinvitation. Stale revisions, conflicting bookings and expired invitations return 409. Other actors receive 403. Start requires current revision, the assigned active technician and `ACCEPTED` or an existing `ASSIGNED` job, then enters `IN_PROGRESS`.

`GET /api/service-jobs` and its detail route remain scoped to Admin, assigned Technician or linked current FarmOwner. Detail includes incident evidence, installation location and history. Invitation timestamps are nullable for historical assignments.

### Independent service jobs

Administrators can reopen a CLOSED service job through `POST /api/service-jobs/{id}/assignment` with `reopen: true`, its current `expectedRevision`, a future appointment, active technician and a reason in `note`. The current device (including its replacement successor) must remain assigned under a non-ended rental. Reopening records REOPENED and INVITED, sets the job to PENDING_ACCEPTANCE and its incident to OPEN, and sends the usual assignment notifications. Earlier approved reports and replacement history remain unchanged. The technician starts work and submits a new service plan and report through the normal owner-confirmation and administrator-approval flow. `reopen` is rejected for new or non-closed jobs; ordinary reassignment cannot reopen a closed job.
Service-job list/detail `incidentId` is nullable for jobs created by the maintenance scheduler. Legacy jobs resolve farm, owner and installation location through the rental device assignment. MF01 jobs resolve the contract and equipment from their incident and return `installedDevice`; the legacy assignment may be null. A job without an incident returns description `Bảo trì định kỳ` and empty incident images. Start, reassignment, reports and acceptance use the same routes for both sources. Approval resolves a linked incident. Periodic schedule creation and due processing are described below.

### Service job material requests (MF03-17)

Collection route `/api/service-jobs/{jobId}/material-requests`. Active Admin and the currently assigned active Technician can read. Only the assigned Technician can submit.

- **GET collection/products (MF03-21)** returns `data: [{productId,sku,title}]` for active inventory device types ordered by title then ID. The active Technician assigned to this job uses these IDs for quantity requests. The catalog includes active items with zero available units. Stock is checked at quantity review. An unknown job returns 404, other callers without the assigned Technician role return 403, and unauthenticated calls return 401.

- **POST collection** accepts e.g. `{"requestId":"mobile-17","reason":"Thay cảm biến.","lines":[{"productId":42,"quantity":2}]}`. Use the inventory device type ID for `productId`. Supply a nonblank client key (up to 100 characters), a nonblank reason (up to 2,000) and one or more distinct active products with positive integer quantities. Length limits apply before trimming.
- A new request requires an `IN_PROGRESS` or `REWORK` job. It returns **201**, a detail URL in `Location`, and the detail envelope. The server commits a `QuantityPending` header with revision 1, submission version 1, server time, actor and lines together. Stock reservation and serial issue have separate steps.
- The client key is case-sensitive within the job. A retry with the same trimmed reason and product quantities returns **200** and current detail, even after the job state or catalog activity changes, provided the caller still has submission access. Line order and outer whitespace in key/reason are ignored. Changed content for the same key returns **409**.
- **GET collection** accepts `page` and `pageSize` (defaults 1 and 20, maximum size 100). Each row has `{id,jobId,requestId,revision,status}`. Results use the standard `data` and `pagination` envelope, newest request ID first.
- **GET collection/{id}** uses the numeric request ID and the job in the URL. Its `data` adds `versions[]` in ascending version order. Each contains `version,submittedById,submittedAt,reason,lines[]`. Each line returns `productId,quantity` and the current catalog labels `sku` (nullable) and `title`. Original quantities, author and submission time remain readable after reassignment.
- Errors include **400** for malformed or duplicate lines or invalid fields, **401** for unauthenticated access, **403** for denied access, **404** for unknown job or request outside this job, **409** for an ineligible job state or conflicting retry, and **422** for a missing or inactive product.

### Service material quantity review (MF03-18)

Both actions return HTTP 200 with the same detail envelope as GET. Use `expectedVersion` from the latest entry in `versions[]`. Header `revision` counts all successful transitions, including a review. New decisions and corrections require the job to be `IN_PROGRESS` or `REWORK`.

- **POST `/api/service-jobs/{jobId}/material-requests/{id}/quantity-review`** accepts `{"expectedVersion":1,"approve":false,"reason":"Kiểm tra lại số lượng."}`. An active Admin reviews the whole pending proposal. Supply an explicit boolean. The optional note is limited to 2,000 characters and must be nonblank for a return. Approval sets `QuantityApproved` and reserves all lines against shared MF01/MF03 stock. A shortage returns 409 with the SKU, demand and available quantity. The request stays pending and all stock remains available to the same extent as before the attempt. Return sets `QuantityReturned` and records the reason.
- **POST `/api/service-jobs/{jobId}/material-requests/{id}/versions`** accepts e.g. `{"expectedVersion":1,"reason":"Điều chỉnh số lượng.","lines":[{"productId":42,"quantity":1}]}`. Only the currently assigned active Technician can revise a quantity-returned proposal. Use the same line and reason validation as creation. Success appends a new version to the same request and returns it to `QuantityPending`.
- Each version includes nullable `quantityReview` with `approved,reason,reviewedById,reviewedAt`. Retrying the same decision by the same Admin on the latest version returns the existing detail. Another reviewer, a changed decision, stale version or invalid transition returns 409. Retrying a successful correction with the old version also returns 409. Reload the detail to obtain the committed result. Invalid fields return 400, denied access 403 and an unknown or cross-job request 404. An inactive or missing SKU in a correction returns 422.

### Service material serial selection and issue review (MF03-19)

Both endpoints are under `/api/service-jobs/{jobId}/material-requests/{id}`. Successful submissions return HTTP 200 and current request detail. Each version includes nullable `issueReview` with `approved,reason,reviewedById,reviewedAt`. Each line includes `serials[]` with `id,inventoryDeviceId,serial,selectedById,selectedAt,releasedAt,issueMovementId`. The last two fields are nullable.

- **POST `/serials`** accepts e.g. `{"expectedVersion":1,"serials":[{"productId":42,"serial":"SN-042"}]}` from the assigned active Technician. Submit the complete list with a positive product ID per entry and exactly the approved count per product. Serial codes are case-sensitive, nonblank, at most 120 characters after trimming, unique across the list and free of control characters. Each device must be available, match an active SKU and have no competing installation or service claim. Success records all selections and sets `IssuePending`.
- **Version on selection.** The first selection uses the quantity-approved version. After an issue return, send the **target** version (returned version + 1) with the entire corrected list. For example, if version 1 was returned, submit version 2. Success copies the previous reason and quantities. The original quantity approval remains on the earlier version. Repeating the same selection for the current version by the same Technician returns current detail, including a return or approval recorded since submission.
- **POST `/issue-review`** accepts e.g. `{"expectedVersion":2,"approve":false,"reason":"Đổi serial thứ hai."}` from an active Admin. Use the current version and an explicit boolean. A return requires a nonblank reason. Any reason is limited to 2,000 characters. Returning sets `IssueReturned`, releases the serials and retains the approved quantities. Approval rechecks the selected devices and current technician under lock. It sets `Issued`, ends the quantity hold and writes one linked stock movement per device in one transaction. Repeating the same decision on the current version by the same Admin returns the recorded result.
- New actions require an `IN_PROGRESS` or `REWORK` job. Selection and approval also require the technician to have returned from any applicable prior trip. Stock is checked against the shared inventory. A pickup appointment and a site-specific warehouse are outside the current data model.
- Invalid fields return **400**, unauthenticated access **401**, denied access **403**, and unknown or cross-job IDs **404**. A stale version, conflicting retry, ineligible state, open trip, mismatched quantities or unavailable serial returns **409**. The failed action commits no stock or review changes. Reload the detail, then correct the list or return it for revision.

### Service issue receipt lookup (MF03-22)

An authenticated Admin opens a serial's receipt using its positive `issueMovementId` from the request detail. **GET `/api/admin/inventory/history?movementId={issueMovementId}&pageSize=1`** returns the standard history envelope with `data[]` and `pagination`. The optional integer filter matches the stock movement primary key, combines with the existing serial search, and applies before counting and paging. With the first page selected, an unknown ID returns **200** with an empty list. The row includes `id,deviceCode,actorId,createdAt,status,reason`. The request detail supplies the SKU. This is an Admin inventory read. The service-job UI only links movement IDs recorded on serials of the open request.

### Service material cancellation and reconciliation (MF03-20)

**POST `/api/service-jobs/{jobId}/material-requests/{id}/cancel`** accepts e.g. `{"expectedRevision":3,"reason":"Không cần cấp thêm thiết bị."}`. The active assigned Technician or an active Admin can cancel an unissued request. Use the positive header `revision`. The reason must be nonblank and at most 2,000 characters before trimming. HTTP 200 returns current detail with status `Cancelled`. All unissued serial selections are released and the quantities become available in the shared stock balance.

- Detail adds nullable `disposition` with `kind,actorId,recordedAt,reason`. `ManualCancellation` records the caller and reason. Replaying the original revision and reason as the same authorized caller returns the saved detail. Invalid fields return 400, unauthenticated access 401, denied access 403, an unknown or cross-job ID 404, and an issued request, stale revision or conflicting retry 409.
- A change of assigned Technician automatically returns an `IssuePending` list with a reason in `issueReview` and releases its serials. Approved quantities remain reserved. After starting work, the new Technician can resubmit as described in MF03-19. A reschedule with the same Technician preserves the list.
- Final job approval cancels every remaining unissued request with `JobClosedCancellation`. A reassignment or closure flags an issued request with `ReconciliationRequired` on its first such event. Follow its `versions[].lines[].serials[]` and `issueMovementId` to reconcile the physical handover. Neither event posts an inventory return. Returning a service report for rework keeps the requests open.

### MF03-33 electronic repair quotes

Job detail exposes `electronicAcceptance` (fixed at creation) and `canDecideAsOwner` for the current actor. A new in-place REPAIR on an installed electronic rental uses electronic acceptance, including on rework or reopening. Paper jobs and jobs created before this migration keep their original evidence requirements.

1. The assigned technician proposes price lines. Admin reviews the price snapshot. An approved zero-total plan can execute immediately. For a positive total, the current contract owner with Farm membership reads `GET /api/operations/service-jobs/{jobId}/quotes` and posts `{expectedRevision,approve,note?}` to `/api/operations/service-plans/{planId}/quote-response`. A refusal requires a nonblank reason, up to 2,000 characters. Approval records consent to this plan. Refusal sets REJECTED.
2. Before execution Admin may withdraw an approved plan through `/review` with `{expectedRevision,approve:false,note}`. The plan becomes SUPERSEDED and retains its price and decision. A replacement proposal requires fresh approval. Wrong owner or lost membership returns 403. Stale revision, repeat decision or execution before consent returns 409.
3. Electronic execution accepts `{expectedRevision}`. Report submission requires both checks to pass (422 otherwise). The contract owner can post `/api/service-jobs/{jobId}/dispute-operation` and Admin can respond at `/resolve-dispute`, both with `{expectedRevision,reportId,note}`. A missing reason returns 400. The current report moves the job to REPORT_DISPUTED, then REWORK. A new report requires new confirmation before approval. The old report detail retains `disputedByUserId, disputedAt, disputeNote`. No payment is recorded.

### Service result reports and review
GET `/api/service-jobs/{jobId}/reports` returns paginated version summaries. GET `/reports/{id}` returns the immutable evidence and recorded review under current service-job scope. Detail disables caching. POST `/reports` accepts `{expectedRevision,cause,work,components,testResults,notes,connectivityPassed,operationPassed,signedHandover,images?}`. Cause, work, components and notes each require 1–4,000 characters. Use an explicit “None” for unused components. Test results require 1–2,000 characters. Both check flags and an executed plan are required. For paper workflows a check may be false and a signed handover is required. Images use the existing PNG/JPEG evidence limits. Invalid evidence rolls back submission.

The assigned active Technician can submit at `IN_PROGRESS` or `REWORK`. Submission creates an immutable report revision and sets `REPORT_SUBMITTED`. POST `/confirm-operation` accepts `{expectedRevision,reportId,note}` from the linked FarmOwner with current farm access and sets `OWNER_CONFIRMED`. Admin POST `/approve` requires the current report's confirmation, signed handover for paper workflows, and both checks passed, then sets `CLOSED`. Admin POST `/return` can move a submitted or owner-confirmed report to `REWORK`. Decisions require current revision, latest report ID and a note of at most 2,000 characters. Stale versions or transitions return 409, failed-check closure returns 422 and unauthorized actors return 403. A corrected submission creates a new report and requires fresh owner confirmation.

Service approval also updates the linked device incident status from OPEN to RESOLVED atomically. Incident list/detail expose the final status; historical evidence remains readable under current scope. Returning service work leaves the incident OPEN. No incident status-write endpoint is added.

### Legacy service-device replacement
GET `/api/service-jobs/{id}/replacement-options` is paginated/searchable and limited to Admin or the currently assigned Technician. It returns `{sensorNodeId,uavId,gatewayId,code,name}` for active, same-kind equipment without live rental/allocation reservations; sensors must belong to the job's farm. Options are advisory; mutations recheck availability and flight safety.
The immediate replacement endpoint returns 409. The assigned technician proposes a replacement through `POST /api/operations/service-jobs/{jobId}/plans`. Admin reviews the plan, the technician records execution with signed evidence and submits the report, and the linked owner confirms operation. Final Admin approval applies the exchange and closes the job in one transaction. The successor allocation retains the contract and installation location. The old device is retrieved and deactivated. The job exposes its current device and ordered replacement history.

A report's nullable `replacement` identifies the most recent exchange captured by that report. An inspection after reopening can reference the same historical exchange as the prior report. Only an approved plan with a new physical target adds a replacement row. Earlier reports retain their saved references.

For an electronic MF01 job, legacy target IDs are invalid. Same-SKU service stock follows the MF03-34 contract below. For in-place work, the assigned Technician submits `{expectedRevision,note,lines}` at `POST /api/operations/service-jobs/{jobId}/plans` with the replacement IDs omitted. Admin reviews at `POST /api/operations/service-plans/{id}/review`. The assigned Technician records execution at `POST /api/operations/service-plans/{id}/execute` with `expectedRevision`. For a paper workflow, attach `signedAgreement` at execution and `signedHandover` at submission. For new electronic repairs, follow MF03-33 above.

### MF03-34 · Thay serial trên hợp đồng điện tử

1. Admin hoặc KTV phụ trách đọc `GET /api/service-jobs/{jobId}/replacement-options` (phân trang, tìm kiếm). Với sửa chữa điện tử, mỗi lựa chọn có `materialSerialId,code,name`. KTV gửi `POST /api/operations/service-jobs/{jobId}/plans` với `expectedRevision,note,lines,materialSerialId`. Duyệt phương án và chấp thuận khoản phí theo MF03-33.
2. KTV dùng `POST /api/operations/service-plans/{id}/execute` với revision hiện tại của công việc cho mỗi bước. Backend ghi người và giờ UTC. Đọc `GET /api/operations/service-jobs/{jobId}/plans` để lấy `spareCode,removedAt,installedAt,sensorTest,awaitingAck,checkedAt,verifiedById,fieldVerification`.

| `replacementStep` | Trường và điều kiện | Kết quả |
|---|---|---|
| `remove` | `fieldNote` sau cắt khoảng trắng dài 1–2.000 ký tự, ghi tình trạng, vị trí và người giữ | Đóng setup cũ và binding bị ảnh hưởng. Trong chi tiết việc, `currentDeviceCode` là null đến khi lắp. |
| `install` | UAV/gateway cần `hardwareCode` đã đăng ký, tối đa 100 ký tự. Cảm biến dùng lại node. Tọa độ có thể bỏ cả cặp để kế thừa hoặc gửi `latitude` từ −90 đến 90 và `longitude` từ −180 đến 180. | Tạo setup theo phiếu xuất. Cụm bị ảnh hưởng nhận phiên bản và hash mới. `installedDevice` mô tả thiết bị lúc báo, `kind` là SENSOR, UAV hoặc GATEWAY. |
| `test` | Áp dụng khi `sensorTest=true`. Cả hai gateway ACK đúng cấu hình và lịch bay còn trống. | Chuẩn bị một lần kiểm MF02. Hai gateway xác nhận qua `POST /api/device/installation-configurations/{id}/acknowledge`. Gateway UAV gửi sự kiện và số đo vào `/api/device/installation-tests/{id}/events`. |
| `verify` | `fieldNote` 1–2.000 ký tự. Cảm biến có phép kiểm cần kết quả đạt đúng setup, serial và hash. SKU thiếu phép kiểm dùng biên bản thực địa MF02/KTV. Tất cả cụm có cấu hình phải đủ ACK. | Phương án sang `EXECUTED`. |

3. KTV nộp báo cáo. Chi tiết từng bản trả `serialReplacementJson`. Owner xác nhận đúng `reportId`, Admin duyệt cuối. Giao dịch duyệt mở quyền từ `EffectiveAt`, ghi lịch sử và đóng việc. Gửi lại cùng quyết định duyệt cuối đã ghi trả thành công.
4. Sai vai trò trả 403. Revision cũ, sai nguồn spare, lịch bay bận, thiếu ACK hoặc kết quả MF02 chưa đạt trả 409. Giữ bước đã ghi. KTV đọc lại hồ sơ, đối chiếu hiện trường và sửa đúng nguyên nhân trước khi gửi bước tiếp.

<a id="mf03-service-visits"></a>

### MF03-35 · Chuyến dịch vụ và thực nhận

`J = /api/service-jobs/{id}`. Chi tiết công việc có `visitNumber` (từ 1). Mỗi lệnh ghi dưới đây trả chi tiết công việc sau khi ghi. Dùng revision mới nhất của công việc, kể cả khi nhận hàng của lượt trước.

| Method và đường dẫn | Quyền và dữ liệu | Kết quả |
|---|---|---|
| GET `J/visits` | Admin, KTV phụ trách hoặc Owner trong phạm vi | Danh sách từ lượt mới về cũ, gồm lịch, tiến độ, nhu cầu và mốc về. `items` chỉ có dữ liệu cho nhân sự có quyền. Lượt đang mở có thể chưa có dòng lưu trong DB. |
| POST `J/visits/{number}/progress` | KTV. `expectedRevision, completedWork, remainingWork, stopReason` bắt buộc. Ba trường chữ tối đa 2.000 ký tự. Tùy chọn `materialsNeeded` (2.000), `proposedAt` trong tương lai, `needs: [{productId,quantity}]` tối đa 100 SKU hoạt động khác nhau, mỗi lượng 1–1.000. | Ghi mốc dừng và thông báo. Công việc chuyển `RETURNING_TO_HQ`. |
| POST `J/visits/{number}/return` | KTV. `expectedRevision, items: [{deviceId,disposition,note}]`. Mỗi serial đúng một dòng. `installed/unused/damaged/missing`. Thiếu/hỏng cần ghi chú, tối đa 1.000 ký tự. Khai đã lắp ngoài gợi ý cần ghi chú. Serial lỗi đã tháo chỉ nhận `damaged/missing`. | Ghi giờ về HQ và đóng các phiếu chưa xuất của lượt. Còn việc thì chuyển `WAITING_FOLLOW_UP`. Chấp nhận bảng kê rỗng khi thực tế không có serial. |
| POST `J/visits/{number}/items/{device}/receive` | Admin. `device` là ID thiết bị kho. `expectedRevision, condition, evidence`. Chọn `good/damaged`, chứng từ bắt buộc tối đa 900 ký tự. | Ghi người nhận, mốc nhận, trạng thái và movement. Cho phép nhận trễ. Cùng Admin gửi lại biên nhận giống hệt trả 200. |
| POST `J/assignment` | Admin. Từ `WAITING_FOLLOW_UP`, gửi hợp đồng phân công MF03-32 gồm KTV, loại dịch vụ hiện hành, ba mốc lịch, ghi chú và `expectedRevision`. | Kiểm lượt trước đã về, lịch, phạm vi và tồn SKU đã kê. Tạo lời mời `PENDING_ACCEPTANCE`, tăng `visitNumber` trên cùng công việc. KTV dùng `assignment-response` rồi `start`. |

Lượt trước có thể đọc lại theo số lượt. `items` đã kê trả `deviceId, serial, disposition, note, issueMovementId, receiptMovementId, receiptEvidence, receivedAt, receivedById, receivedCondition`. Client hiển thị lịch sử khi có chứng từ. Số giờ và người ghi do Backend xác định. Sai trường trả 400, sai quyền 403, dòng thực nhận không tồn tại 404. Lịch, kho, revision hoặc chứng từ bị xung đột trả 409. Bảng kê không khớp hoặc điều kiện hoàn tốt không đạt trả 422. Gửi lặp cùng nội dung tiến độ/bảng kê của người có quyền giữ nguyên kết quả. [Luồng và bằng chứng](../business/MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-35)

### Maintenance schedule administration
Admin-only `GET /api/maintenance-schedules` lists legacy device schedules. Electronic rental Zone reminders are excluded before pagination and counting. The endpoint supports page/pageSize and policy search; `GET /{id}` returns the schedule and creator/updater metadata. `POST` creates (expectedRevision0); `PUT /{id}` edits using current expectedRevision. Body: exactly one of `rentalDeviceAssignmentId` or `deviceType` (SENSOR/GATEWAY/UAV), required policy<=2000, intervalDays1..3650, future nextDueAt, active technicianId, enabled and expectedRevision. Eligibility follows recorded replacement successors while retaining the original schedule assignment. A current successor that has been returned, an ended contract, or missing active farm/current linked Owner is ineligible. `POST /{id}/disable` takes expectedRevision, works without rescheduling an overdue date and retains all history. No hard-delete endpoint. Stale revisions return409; invalid request400; ineligible technician/assignment422; missing schedule/assignment404. Current roles are checked on every operation, including when using an older JWT. Administrators create, edit and disable schedules at `/app/maintenance-schedules` and can open the occurrence history for the selected schedule.

### Maintenance due processing
`MaintenanceScheduler:Enabled` defaults true; `IntervalSeconds` defaults60 and accepts1..86400. The hosted worker scans due enabled schedules in ID pages of50 and processes each in its own scope/transaction; a failed schedule does not stop later IDs. For legacy assignments it creates MAINTENANCE service jobs, occurrence/policy snapshots and WEB/EMAIL notifications for the responsible Technician and linked Owner. A specific assignment follows recorded replacement successors; a type schedule selects current unreturned assignments under non-ended contracts with active farm/current linked Owner. Expired unreturned equipment remains serviceable. No eligible assignment or inactive Technician leaves the schedule overdue for Admin correction. Disable remains available without changing the date. Processing advances nextDueAt to the first future anchored interval and increments revision; UI updates must reload after worker changes. No public trigger endpoint is exposed.

For an electronic rental Zone schedule, the worker records one reminder per schedule and due date during the seven days preceding an eligible due date. Active Admins and the contract Owner receive WEB notifications. The reminder has no service job, assignment or email. [Verified worker behavior](../business/MF03_MAINTENANCE_REPLACEMENT_DESIGN.md#mf03-12)

### Maintenance occurrence history
Admin-only `GET /api/maintenance-schedules/{id}/occurrences` returns standard paginated history ordered by dueAt/id descending. Each row includes occurrence id, jobId, rentalDeviceAssignmentId, recorded assignment deviceCode, dueAt, createdAt, policy snapshot and current job status. Editing the schedule does not rewrite its previous occurrence policies or original assignment identities. Missing schedule404, invalid pagination400, non-Admin403. The query joins each occurrence to its service job and legacy assignment, so Zone reminders without a job are excluded from the page and its total. The UI opens `/app/service-jobs/{id}` and preserves the selected schedule and history page on return. The older `?jobId={id}` link redirects to the same job under the same access rules.

### MF-04 crop support (mandatory manual consultation)

All routes below are under `/api/crop-condition-reports`. Responses use `ApiResponse<T>` / `ApiPageResponse<T>`; page defaults 1/20, maximum pageSize 100. Every operation checks current active database roles, current report assignment and, for the reporter, current farm membership. General Farm/Season/Sensor/Alert/Incident permissions are unchanged.

`POST /` retains the old payload: `{farmId, zoneId?, crop, description, sensorChannelIds?, images?}`. It additionally accepts nullable `cropSeasonId` and `observedAt`. Crop is required (max 200), description max 4000, up to 50 distinct positive sensor channel IDs, existing bounded PNG/JPEG evidence rules. `observedAt` is ISO 8601 text with `Z` or an explicit offset, normalized to UTC/microsecond precision, between 1900-01-08 and server now + 5 minutes. New UI submissions require the owner's observation time; old clients may omit it. `reportedAt` always comes from the server. No historical timestamp is inferred.

When linking a season, the reporter must own it and retain membership; farm, nullable zone (including whole-farm scope) and trimmed crop must exactly match the season. Crop is copied from the season as an immutable report snapshot. Completed seasons are eligible. Wrong owner/current membership:403; missing season:404; contradictory scope/crop:422. New reports also require an active farm and same-farm/zone channels. Creates return201/NEW/revision1; history and Engineer notifications commit atomically.

`GET /` is a paged inbox, without evidence bytes. `GET /{id}` returns `cropSeasonId`, nullable `observedAt`, `linkedSeason` (id/name/crop/dates/status only, nullable if current scope no longer matches), `canReadEvidence`, `allowedActions`, `historyCount`, and the latest 20 `updates` in ascending order. Admin monitors all reports; the reporter reads with current Owner role/membership; assigned Engineer reads their reports. An unassigned Engineer can classify unclaimed NEW reports but receives empty images/sensorChannelIds/updates, no linked-season detail, and `canReadEvidence=false`. All evidence child endpoints deny that engineer with403.

| POST child route | Request | Actor / transition |
|---|---|---|
| `/{id}/claim` | No body (legacy compatible) | Active Engineer; unassigned NEW -> IN_REVIEW |
| `/{id}/assign` | `{expectedRevision, engineerId}` | Admin assigns an active FarmEngineer; unassigned NEW -> IN_REVIEW |
| `/{id}/request-information` | `{expectedRevision, content, images?}` | Assigned Engineer; IN_REVIEW -> AWAITING_INFORMATION |
| `/{id}/reply` | `{expectedRevision, content, images?}` | Reporter + current Owner/membership; AWAITING_INFORMATION -> IN_REVIEW |
| `/{id}/recommend` | `{expectedRevision, content, recommendSiteSurvey?, images?}` | Assigned Engineer; IN_REVIEW unchanged |
| `/{id}/follow-ups` | `{expectedRevision, type, content, images?, cultivationActivityId?}` | Reporter + current Owner/membership; after recommendation, or legacy RESOLVED |
| `/{id}/resolve` | `{expectedRevision, content, images?}` | Assigned Engineer; IN_REVIEW -> RESOLVED; content records outcome/reason |
| `/{id}/reopen` | `{expectedRevision, content, images?}` | Assigned Engineer; RESOLVED -> IN_REVIEW; content records reason |
| `/{id}/referrals` | `{expectedRevision, type, content, deviceIncidentId?, images?}` | Assigned Engineer requests referral; reporter links permitted incident; IN_REVIEW or AWAITING_INFORMATION unchanged |

All notes are required and <=4000 characters. `recommendSiteSurvey=true` belongs only to `recommend` (else422). Feedback types: `ACKNOWLEDGED`, `AGREED`, `QUESTION`, `ACTION_TAKEN`, `IMPROVED`, `NOT_IMPROVED`. Open-case feedback appends `FOLLOW_UP` and preserves status (does not substitute for an information reply). On RESOLVED, only NOT_IMPROVED is accepted: append `REVIEW_REQUESTED`, notify assigned Engineer and keep RESOLVED. Legacy resolved reports need no newly structured recommendation to request review. A care activity is optional; if supplied it must belong to the explicitly linked season still in the report farm/zone and owned by the reporter. Completed seasons allow feedback; feedback never requires creating a new log entry.

Assignment and claim serialize on the same report row; exactly one wins. Every new mutation requires expectedRevision (1..2147483646), increments once, appends actor/UTC history, and commits notifications in the same transaction. A retry with the old revision returns409 with no duplicate event or notification. Admin assignment records actor and `assignedEngineerId`, and notifies both reporter and assignee. Invalid state/stale revision409, invalid fields400, role/scope403, nonexistent resource404, ineligible linked resource422. UI retains entered data on error/reload and requires explicit reconciliation of a stale draft. Support actions never write season status/revision/results. `POST /api/crop-seasons/{id}/complete` remains separate.

### Report-scoped evidence and referrals

These GET children require Admin, assigned current Engineer, or reporter with current Owner role/membership. They never grant management API access:

- `/{id}/sensor-readings`: paged attached channels still in the report farm/zone, newest measuredAt/id first. Returns id/channelId/code/unit/value/measuredAt/isValid/qualityStatus. Invalid readings remain flagged; missing records return an empty page, never fabricated zero.
- `/{id}/alerts`: paged alerts opened in the window, limited to attached channels (or their node when an alert has no channel), still in the same farm/zone; no mission/device-only alerts. Includes nullable triggeredValue, type/severity/status/message/openedAt.
- `/{id}/care-activities`: paged linked-season activities, date/id descending; summary/notes/author/imageCount, with cost omitted as null. No linked season means an empty page. Only the linked season still owned by the reporter and matching farm/zone qualifies.
- `/{id}/care-activities/{activityId}/images`: existing shared evidence DTO array for that linked season; missing/out-of-scope activity404. Allows explicitly reading an activity outside the default observation window, but never outside the season.
- `/{id}/history`: full preserved history paged newest first. Events additionally expose nullable followUpType, cultivationActivityId, assignedEngineerId, referralType, deviceIncidentId. Images use existing evidence encoding.
- Existing `/{id}/crop-seasons`: assigned Engineer only; paged related season summaries by reporter/farm/optional zone, retained for compatibility. It is not a grant to every season's journal.

Readings, alerts and care activities accept `from`, `to` ISO 8601 offset timestamps together, ordered and at most31 days apart. With neither, the default is observedAt minus7 days through plus1 day (inclusive); if observedAt is null, retain all-time legacy context. Activities compare inclusive UTC calendar dates. `sensorChannelId` optionally narrows readings/alerts within attached scope; an unrelated ID yields no data. All filters execute before count/paging. UI displays the selected/default/legacy scope, labels invalid readings, and displays unknown/missing values explicitly.

Referral `type=DEVICE_INCIDENT`: Engineer records a request without incident ID. The reporter then creates the incident through existing `/api/device-incidents`, and may link its ID in another referral event. Linking reuses incident read authorization (own incident + membership), requires the same farm, and validates the current node's zone and attached channel identity when a sensor device is identifiable. Unknown-device incidents can be linked by farm. Engineer sees only the referral note and linked ID; no incident details/service job/device privileges are added.

Referral `type=UAV_VIDEO`: records need for footage with no external ID; integration is pending because this branch has mission APIs but no verified ready-video/UAV-service resource. No mission ID stands in for video, no mission/quote/payment/job is created. Manual advice remains available. AI is not implemented: OD-02 is still open, and OPT-01 is optional.

### Crop seasons
POST /api/crop-seasons creates an ACTIVE season at revision 1. Submit expectedRevision 0, farmId, optional zoneId, name and crop. Optional metadata includes areaHectares, startDate, expectedEndDate, cropAgeDays and notes. Missing values remain null. PUT /api/crop-seasons/{id} replaces the editable metadata and requires the current revision and original farm/zone. Concurrent edits at one revision have one winner. A completed season rejects edits. Writes require the recorded Owner, current membership and an active farm. GET /api/crop-seasons lists visible seasons with standard pagination. GET /api/crop-seasons/{id} returns details. Admin may monitor all seasons. Owner reads require current membership and ownership. POST /api/crop-seasons/{id}/complete accepts the current expectedRevision plus optional endDate, yieldKg, totalCostVnd, revenueVnd and notes. Only the recorded Owner with current membership can complete an active season. An actual end date before a recorded start returns 422. Successful completion advances the revision and closes the season to further edits. Unknown results remain null and supplied zero values are retained.

POST /api/crop-seasons/{id}/activities appends a dated cultivation log to an active season and returns the updated season. Send expectedRevision, date, type and description with optional costVnd, notes and images. Image limits are five JPEG/PNG files up to 2 MiB each. The activity, images and season revision are saved together. GET /api/crop-seasons/{id}/activities lists activities by date and ID descending with standard pagination and imageCount. GET /api/crop-seasons/{id}/activities/{activityId}/images returns evidence for that activity. Both reads enforce current season access, including after completion.

GET /api/crop-seasons/compare?ids=1&ids=2 returns the selected seasons in request order. A Farm Owner may select 2 through 50 distinct seasons within current farm membership. Each row includes recorded area, yield, total cost, revenue, activity counts by type, elapsed days between actual start and end dates, and revenue less total cost. Missing inputs leave the derived result null. A selection containing an inaccessible season returns 403 for the whole comparison. An unknown season returns 404.

### Public homepage content

Homepage resources have separate public endpoints: `GET /api/public-devices`, `GET /api/public-components` and `GET /api/public-contacts`. `public-devices` is backed by the same `public_content` records used by admin and AE proposals; its public DTO includes SKU, model, measurement codes, technical specifications, rental eligibility and supply availability, and excludes unavailable devices. Device images are served from `GET /api/public-devices/{id}/image`; a missing, draft or withdrawn image returns 404.

Administrators manage each category through its own API: `/api/admin/public-devices`, `/services`, `/components`, `/installations`, `/warranties`, `/maintenance` and `/returns` (each path is prefixed by `/api/admin/public-`). GET lists that category; POST creates a draft; PUT `/{id}` edits it; POST `/{id}/publish` or `/unpublish` changes visibility. Device writes also accept `sku`, `model`, `measurementsJson` (JSON array limited to `soil_moisture`, `air_temperature`, `air_humidity`), `technicalSpecifications`, `allowRental` and `available`. SKU is unique across DEVICE entries. A rentable device needs a positive whole-VND monthly price. Publishing a DEVICE requires SKU, model, description, image, measurements, availability and rental price. Requests use the current `expectedRevision`. A category endpoint only accepts its own entries. Omitting the image retains it; set `removeImage` to remove it. A concurrent edit or repeated publication transition returns 409. Quick contacts remain managed through `/api/admin/public-contacts`.

An incident detail response includes nullable `serviceJobId`. After assignment, the Admin or the authorized Farm Owner can open that service job from the incident detail. The incident remains OPEN during repair and changes to RESOLVED when the Admin approves the owner-confirmed service report.

### Operator-confirmed mission completion

`POST /api/missions/{id}/complete` accepts optional `manualCompletion: true` together with a required nonblank `note`. The normal Farm Owner authorization, farm access and RUNNING-to-COMPLETED transition still apply. This records a human observation when collection outcomes are unavailable. A `MANUAL_COMPLETION` log retains the actor, timestamp and statement. Existing pending targets remain pending and no collection attempt, reading or successful target is synthesized.

Requests without the flag continue to require recorded outcomes for every target. The flag is invalid for other lifecycle actions or device actors. A late result is handled by the existing ingestion rules. This implementation treats the mission's terminal state as the flight outcome and its per-target result as the separately recorded collection outcome.

Mission create and edit requests accept an optional purpose of up to 2,000 characters. Mission detail returns purpose independently of operatorNotes and appended operational observations.
Mission requests also accept an optional zoneId. The zone must belong to the selected farm and contain all target sensors. Mission detail returns zone as {id, name} or null for a farm-wide plan.

### Threshold history

Administrators can read GET /api/sensor-channels/{id}/threshold/history with the standard page/pageSize query. Results contain the persisted settings, changedAt and changedByUserId, newest first. Migrated legacy snapshots have a null actor. Each successful threshold update records one immutable history row in the same transaction.

### Mission ownership on shared farms

An owner must be the recorded mission creator and a current member of its farm to read a mission, its launch state, results, telemetry or collection attempts. The same scope applies to mission filters, lists, mission reports and dashboard counts. Admin reads across owners. A device support request may only link a mission created by the reporting owner.

MF-04 season picker: GET /api/crop-seasons additionally accepts farmId, zoneId and wholeFarmOnly=true (mutually exclusive with zoneId). Owner lists are always restricted to their seasons and current membership; filters apply before pagination. An explicitly inaccessible farm or zone returns403; a missing zone returns404 and a mismatched farm/zone returns422.

## MF-01: phí di chuyển và lịch khảo sát tại vườn

Nguồn: Report 3 SRS §5.11, §5.13–5.17 (BR-001/002, FR-003–005, AT-001, OD-01); Project Register MF-01 F02/F04/F06/F08. Đối chiếu BackEnd `4f4f80d`, FrontEnd `ebf7604`, snapshot review-2 `e7438df`. Đây là khoản thu trước khảo sát, độc lập với `confirm-deposit` và bill hồ sơ lắp đặt.

`preferredChannel` là mong muốn ban đầu. Kỹ sư được phân công xác nhận trực tuyến qua PUT channel, hoặc nộp báo cáo tại vườn gồm `channel: "ON_SITE"` và `gardenAddress` cùng thông tin tuyến đường và lịch. Admin duyệt báo cáo miễn phí sẽ chốt lịch và thông báo cho kỹ sư trong cùng giao dịch. Với báo cáo có phí, admin duyệt trước rồi tạo link PayOS bằng endpoint checkout. Kỹ sư lấy link trong chi tiết để gửi khách. Admin chốt lịch sau khi Webhook PayOS đã xác nhận thanh toán hoặc Admin đã đối soát trạng thái qua PayOS. Đặt `L=/api/consultations/{id}`, `V=L/site-visit`:

| Method/path | JWT và điều kiện | Body |
|---|---|---|
| PUT L/channel | Kỹ sư phụ trách, IN_PROGRESS, trước đề xuất đầu | {expectedRevision:0,channel} |
| GET V | Admin hoặc kỹ sư phụ trách | Không; trả {channel,revision,current,history,offices}. Ban đầu revision=0, current=null. History chỉ gồm phiên bản cũ. |
| POST V/fee-preview | Admin hoặc kỹ sư phụ trách | {officeCode,distanceKm}; chỉ đọc, không phải báo giá đã duyệt |
| GET /api/site-visit-offices | Admin | Danh sách trụ sở đã tạo, mỗi mục có code, label và mapsUrl |
| POST /api/site-visit-offices | Admin | {name,mapsUrl}; mapsUrl phải là link HTTPS Google Maps hợp lệ |
| POST V/proposals | Kỹ sư phụ trách | Tạo phiên bản đề xuất tại vườn khi hình thức đang áp dụng là ON_SITE. Gửi expectedRevision, expectedProcessingVersion, dữ liệu tuyến, proposedAt, preparationHours và surveyDurationMinutes. Đổi hình thức qua PUT /api/consultations/{id}/channel. |
| POST V/review | Admin | {expectedRevision,decision:"APPROVE" hoặc "RETURN",reason}; trả sửa bắt buộc có lý do |
| POST V/payments/confirm | Admin | {expectedRevision,paidAmountVnd,paidAt,reference,bills:[{contentType,dataBase64}]} |
| POST V/schedule | Admin (phục hồi) | {expectedRevision}; chốt đúng proposedAt ở revision đã duyệt, còn trong tương lai |

Dùng `api.request` (trả về data đã bóc envelope). Preview trả 200; các mutation trong bảng trả 200 và cùng cấu trúc với GET V. Envelope HTTP thành công: `{"success":true,"data":{...},"message":null}`. 400: sai định dạng, km, URL, bill hoặc thiếu lý do; 401: chưa đăng nhập; 403: sai quyền/phân công; 404: không có lead; 409: xung đột phiên bản, biểu phí đã đổi hoặc sai bước; 422: số tiền không khớp hoặc chưa cấu hình được mức phí. Lỗi dùng envelope chung success=false/message/errors/traceId. Giữ nội dung form khi lỗi. Sau 409 đọc lại GET V; nếu biểu phí đổi, lấy preview mới rồi chủ động gửi lại. Không tự retry xác nhận tiền.

**Biểu phí.** Dùng khoảng cách lái xe một chiều. Dưới 40 km miễn phí, 40–65 km là 100.000 VND, trên 65 đến 100 km là 200.000 VND, trên 100 km cộng 3.000 VND cho mỗi kilômét vượt mốc theo khoảng cách thực tế, làm tròn kết quả tiền đến đồng gần nhất. Khoảng cách nhập tay hỗ trợ ba chữ số thập phân. GET V trả `tariff`. Backend tính phí từ khoảng cách áp dụng và chỉ chấp nhận báo giá hợp lệ khi nộp.

**Ví dụ phí tự động**

1. **165 km**: POST V/fee-preview với `distanceKm: 165` trả `status: CALCULATED` và `amountVnd: 395000`.
   POST V/proposals gửi `pricingVersion` từ preview cùng thông tin tuyến đường và lịch. Backend lưu phí 395.000 VND, với `pricingMethod: CALCULATED`.
2. **Tại vườn 0 đồng**: Preview `{"officeCode":"OFFICE_1","distanceKm":5}` → `{"status":"CALCULATED","amountVnd":0,"pricingVersion":"<token>"}`. Submit như trên với distanceKm=5, bỏ hai trường manual. Admin POST V/review `{"expectedRevision":1,"decision":"APPROVE"}` → current.reviewStatus=APPROVED, paymentStatus=NOT_REQUIRED, payment=null. Admin duyệt đồng thời chốt, current.scheduledAt khác null. Chuyến miễn phí không gọi schedule hoặc payment. Thiếu cấu hình biểu phí phải hiển thị **Chưa cấu hình biểu phí**, không hiển thị 0 đồng.
3. **Báo giá có phí**: admin duyệt, sau đó tạo link PayOS bằng endpoint checkout. Chỉ Webhook PayOS đã xác minh hoặc thao tác đối soát Admin mới ghi nhận đã thanh toán; return URL không xác nhận giao dịch. B03.1 tự chốt nếu đủ điều kiện, cả khi duyệt hẹn lại có biên nhận hợp lệ. `proposedAt` là giờ hẹn, `scheduledAt` là thời điểm chốt. Khi hệ thống chốt, `scheduledBy` là null. Giữ POST V/schedule cho Admin phục hồi.

Phiên bản đề xuất tăng khi gửi đề xuất mới. Duyệt, xác nhận thu và chốt áp dụng trên đúng revision. Thu hồi khi đổi sang online giữ revision cũ với trạng thái WITHDRAWN, giữ mốc phê duyệt và chốt để đối chiếu. Không có thao tác tự hoàn tiền. API khảo sát thực tế yêu cầu chuyến ON_SITE đã đến nơi có ảnh và đã bắt đầu khảo sát.

### MF-01: PayOS

Định tuyến và chính sách chuẩn bị dùng cấu hình `SiteVisitLeadTime:Enabled` (mặc định bật) và `SiteVisitRouting`. Admin tạo hoặc cập nhật trụ sở qua POST `/api/site-visit-offices` hoặc PUT `/api/site-visit-offices/{officeId}`. Backend tự xác định tọa độ từ link và trả HTTP 400 nếu không xác định được điểm ghim. AE lấy báo giá tuyến từ `fee-preview`. Khi gửi proposal, AE gửi báo giá tuyến, `pricingVersion`, `preparationHours` lớn hơn 0 và `surveyDurationMinutes`. Backend xác thực lại báo giá, kiểm tra lịch theo ngày Việt Nam và lưu các mốc thời gian theo UTC.

Backend dùng payOS SDK 2.1.1. Cấu hình bí mật nằm ở `PayOS:ClientId`, `PayOS:ApiKey`, `PayOS:ChecksumKey` trong secret store hoặc environment; không đưa secret vào frontend hoặc log. Admin duyệt đề xuất có phí rồi chủ động tạo link. Số tiền luôn lấy từ đề xuất đã duyệt. Một link đang hoạt động được tái sử dụng; kết quả không rõ sẽ khóa tạo link mới và yêu cầu đối soát. Checkout không tự xác nhận thanh toán.

Đặt V=/api/consultations/{id}/site-visit.

| Method/path | Quyền | Request / response data |
|---|---|---|
| POST `/api/consultations/{id}/site-visit/payments/payos/checkout` | Admin | `{"expectedRevision":1}` → `{orderCode,paymentLinkId,checkoutUrl,qrCode,amountVnd,status,expiresAt}` |
| POST `/api/payments/payos/webhook` | Công khai, HTTPS, chữ ký payOS | Raw JSON callback; SDK xác minh chữ ký trước khi xử lý. Trả ACK payOS sau commit/ACK an toàn |
| GET `/api/payments/payos/{orderCode}` | Admin | Trạng thái và dữ liệu đối soát của giao dịch |
| POST `/api/payments/payos/{orderCode}/reconcile` | Admin | Hỏi payOS trạng thái hiện tại và áp dụng quy tắc xác nhận |
| GET `/api/payments/payos/public/{token}` | Công khai | Chỉ trả `{status}` theo token opaque 64 ký tự hex; không nhận orderCode và không lộ số tiền/hồ sơ |
| GET `/api/payments/payos/public/{token}/receipt` | Người giữ token thanh toán | Chỉ trả `orderCode`, `amountVnd`, `paymentType` và `paidAt` cho giao dịch đã xác nhận thành công. Token sai hoặc giao dịch chưa thành công trả 404. Không trả dữ liệu khách hàng hay thông tin ngân hàng. |

Trong Docker, `PayOS__ReturnUrl` và `PayOS__CancelUrl` lấy từ `PUBLIC_BASE_URL` với lần lượt `/payments/payos/return` và `/payments/payos/cancel`. Giá trị `checkoutUrl` vẫn là URL do PayOS trả. Webhook phải xác minh chữ ký. Payload đăng ký có `orderCode <= 0` được xác nhận bằng ACK `error: 0`. Callback hợp lệ của đơn chưa biết, kể cả mẫu đăng ký dùng mã dương, được ACK mà không tạo phiếu thu. Callback thanh toán phải được đối chiếu trước khi đổi trạng thái. Trình duyệt quay về hoặc hủy từ PayOS chỉ hiển thị kết quả theo Backend. Với email thông báo, đường dẫn hồ sơ cọc/hợp đồng được nhận diện trong nội dung cũ chỉ chuyển thành link tuyệt đối khi cấu hình có origin HTTPS hợp lệ.

Checkout trả HTTP 409 trong `message` theo điều kiện chặn đầu tiên trước khi gọi PayOS: chưa có báo giá, sai phiên bản, sai hình thức tư vấn, báo giá chưa duyệt, không có phí, đã thanh toán, đã chốt lịch, giờ hẹn đã đến hoặc đã qua, hoặc còn đơn PayOS cần đối soát.

Admin có thể POST `V/review` với `{expectedRevision, decision:"REQUEST_RESCHEDULE"}` cho báo giá tại vườn đã duyệt, có phí, đã qua giờ hẹn, chưa thanh toán, chưa chốt lịch và không còn đơn PayOS cần đối soát. Trạng thái chuyển sang `RESCHEDULE_REQUESTED` và kỹ sư phụ trách nhận thông báo. Kỹ sư POST `V/proposals` với `{expectedRevision, proposedAt}` để tạo phiên bản chờ duyệt, giữ địa điểm, lộ trình và phí của báo giá trước.

GET V trả `payOsEnabled` và `payOs: {orderCode,paymentLinkId,status,expiresAt,checkoutUrl,qrCode} | null` cho Admin và kỹ sư phụ trách. Receipt ghi FK giao dịch payOS; dữ liệu receipt thủ công cũ vẫn được bảo toàn. Webhook chỉ xác nhận khi chữ ký SDK hợp lệ, order code/số tiền/payment link khớp, trạng thái thành công và revision vẫn phù hợp. Webhook trùng lặp được ACK idempotent. Kết quả muộn, hết hạn, revision cũ hoặc mâu thuẫn vào `RECONCILIATION_REQUIRED`; không tạo receipt tự động. Return URL chỉ phục vụ điều hướng, không phải bằng chứng thanh toán.

Trạng thái PENDING/CREATING/RECONCILIATION_REQUIRED chưa rõ sẽ chặn link khác, bill thủ công và chốt lịch. Link lỗi khi chưa rõ kết quả không được tạo lại trước khi đối soát. Receipt tối đa một bản cho đề xuất; Webhook/reconcile và thao tác lịch/bill dùng chung khóa hồ sơ. Webhook không yêu cầu JWT nhưng bắt buộc HTTPS ngoài môi trường local và chữ ký hợp lệ.

### Thời gian khảo sát tại vườn

Mỗi revision định tuyến mới trả `workStartAt`, `paymentDeadlineAt`, `paymentScheduleType` (`SAME_DAY` hoặc `STANDARD`), `paymentBufferMinutes` và `paymentLinkValidityMinutes`. Timestamp dùng UTC. Báo cáo miễn phí có `paymentDeadlineAt: null`. `paymentDeadlineDate` là ngày khảo sát theo giờ Việt Nam trừ số ngày chuẩn bị và `paymentDeadlineAt` là giới hạn giờ thanh toán khi có phí. `payOs.createdAt`, `payOs.amountVnd` và `payOs.expiresAt` mô tả từng giao dịch. Các bản cũ vẫn đọc `paymentDeadlineDate` nếu có. GET SiteVisit trả `preparationBands` với `upperSecondsExclusive` và `days` từ chính sách Backend. API kiểm tra lại mốc công tác khi duyệt và chốt lịch.


**Chính sách AE-HOURS-v1.** Gửi hoặc hẹn lại qua POST site-visit/proposals với preparationHours (số dương, có thể là số thập phân). Snapshot trả preparationDurationSeconds cùng thời gian OSRM gốc và paymentDeadlineAt. PreparationReason và các trường ngày cũ chỉ dành cho revision lịch sử.

Kỹ sư phụ trách có thể gửi chuỗi `preparationDuration` và `surveyDuration` theo định dạng `HH.mm` hoặc `HHmm`. Backend ưu tiên từng trường chuỗi khi có, quy đổi thời lượng chuẩn bị sang số giờ và thời lượng khảo sát sang tổng số phút. Các trường số `preparationHours` và `surveyDurationMinutes` vẫn được hỗ trợ. Chuỗi sai định dạng hoặc có phần phút ngoài 00–59 trả HTTP 400. Quy tắc lập lịch, giới hạn thời lượng và dữ liệu lưu giữ nguyên.
# B06.2 — Chính sách đặt cọc thuê thiết bị

Admin xem lịch sử tại `GET /api/admin/rental-deposit-policies` và phiên bản hiện hành tại `GET /api/admin/rental-deposit-policies/current`. Chỉ phát hành qua Word mới được đổi tỷ lệ từ 1 đến 10000 bps. Snapshot đã tồn tại giữ số tiền ban đầu để đối soát.

Khi Admin khởi tạo giữ kho qua `POST /api/consultations/{id}/proposals/{proposalId}/stock-hold`, hệ thống lấy các tổng giá từ snapshot Zone của DeviceProposal đã duyệt và ghi một `rental_deposit` gắn với hold. API khởi tạo hiện hữu vẫn trả 204; gọi lại không tạo hoặc tính lại snapshot cọc.

## B06.3 — PayOS đặt cọc thuê thiết bị

Duyệt báo cáo thuê giữ kho ngay. Admin dùng `POST /api/consultations/{id}/proposals/{proposalId}/deposit-payment` để tạo link PayOS; `GET` cùng tuyến đọc giao dịch. Retry đối soát orderCode trước và giữ nguyên hạn của link đang dùng. API khởi tạo hold dành cho hồ sơ cũ vẫn thử tạo link, trả 204 và giữ kho nếu PayOS gặp lỗi. Webhook/đối soát cập nhật giao dịch đặt cọc, xác nhận hold và phương án trong cùng transaction. Trang return chỉ đọc trạng thái công khai bằng token; redirect không xác nhận thanh toán.

# MF-02 UAV services and asset lifecycle

All routes below use the existing JWT/envelope. List responses use `data` + `pagination`; mutations return the updated detail under `data`. 400 validation, 403 scope/role denial, 404 absent resource, 409 stale revision/state/reservation, 422 ineligible farm/device/contract. Operator means assigned active Technician/FarmEngineer; generic ManageMissions and farm permissions remain unchanged.

| Method/route | Role and body |
|---|---|
| GET `/api/uav-services?page=1&pageSize=20` | Scoped Owner/operator or Admin list. |
| POST `/api/uav-services` | Owner: `farmId, zoneId?, type` SENSOR/VIDEO/BOTH, `desiredStartAt, desiredEndAt, notes?`. |
| GET `/api/uav-services/{id}` | Current scoped detail, quote history, video metadata, history, `allowedActions`, optional `dataTransfer`. |
| GET `/api/uav-services/operators` | Admin: active operator choices `{id,name}`. |
| POST `/{id}/quotes` | Admin: `expectedRevision, scope, flightMinutes, operatorId, lines:[{kind,description,amountVnd}], coveredContractId?, coverageReason?`. Line kinds SCOPE/FLIGHT/TRAVEL/EXTRA. Backend sums VND; replaces current quote by a new version, preserves old snapshot. |
| POST `/{id}/accept-quote` | Requester Owner: `expectedRevision, quoteVersion`. Must match current version. |
| POST `/{id}/payments/confirm` | Admin: `expectedRevision, quoteVersion, amountVnd, paidAt, reference?, evidence?`. Exact accepted nonzero total, reference or existing PNG/JPEG `{contentType,dataBase64}` evidence required. Receipt verification actor/time come from server. |
| POST `/{id}/schedule` | Admin: `expectedRevision, quoteVersion, uavId, gatewayId?, missionId?, startAt, endAt`. Accepted/paid or explicitly contract-included; same owner/farm/zone PENDING Mission mandatory for SENSOR/BOTH, forbidden for VIDEO. |
| POST `/{id}/flight` | Assigned operator, VIDEO only: `expectedRevision, status, note`. SCHEDULED → RUNNING/FAILED; RUNNING → COMPLETED/FAILED. Start window and resource eligibility are rechecked. No flight-control command. |
| POST `/{id}/videos` | Assigned operator after completion, multipart `expectedRevision` and `file` (H.264 MP4 ≤ configured max). Failure updates upload status; reload latest revision before retry. |
| POST `/{id}/videos/{videoId}/playback-token` | Scoped reader: `{url,expiresAt}` under data; five-minute relative API URL. |
| GET `/{id}/videos/{videoId}/content?token=...` | Scoped protected token; HTTP Range supported. Current actor permissions checked again; no public listing or static file URL. |
| POST `/{id}/acceptance` | Requester Owner: `expectedRevision, decision` ACCEPTED/REJECTED, `reason` required when rejected. Completed flight and available video (if requested) required. |

Relative routes above start at `/api/uav-services`. New request revision is 1. Every state mutation increments revision; upload begins and finishes in separate transactions. `allowedActions`: QUOTE, ACCEPT_QUOTE, PAYMENT, SCHEDULE, FLIGHT, UPLOAD, ACCEPTANCE. UI must still handle server rejection after concurrent changes.

Example paid VIDEO quote: `{"expectedRevision":1,"scope":"Video of north zone","flightMinutes":20,"operatorId":7,"lines":[{"kind":"FLIGHT","description":"Flight","amountVnd":300000},{"kind":"TRAVEL","description":"Travel","amountVnd":100000}]}`. Response currentQuote version 1 has `totalVnd:400000`, `acceptedAt:null`, `paid:false`, request revision 2. Owner accepts `{expectedRevision:2,quoteVersion:1}`; Admin then confirms `{expectedRevision:3,quoteVersion:1,amountVnd:400000,paidAt:"<past UTC ISO timestamp>",reference:"BANK-DEMO-001"}` before schedule revision 4. Included service follows the same scope/acceptance flow with zero lines, valid covering contract and reason, without `/payments/confirm`.

Asset create/update/read DTOs add optional `serialNumber`, `manufacturer`, `commissionedAt`, `warrantyUntil`, `warrantyNotes` to UAV, gateway and sensor node. Dates are UTC; old rows/payloads remain valid. Existing `isActive=false` retires assets. GET `/api/uavs/{id}/history`, `/api/gateways/{id}/history`, `/api/sensor-nodes/{id}/history` are Admin-only and preserve actor/time and assignment context.

Mission detail/results add `dataTransfer:{collectedRecords,syncedRecords,lastSyncedAt}`; collectedRecords is null before the first device report; collected samples include reported retries, synchronized values are unique per-channel readings. Mission summaries add `zoneId` and `createdByUserId` for valid service linking. These fields do not alter gateway ingestion or ACKs. See [MF-02 operations and demo](../business/MF02.md).
# B2.2.3.1 — Operational Sync và nghiệm thu

`POST /api/device/gateways/{gatewayId}/sync` giữ nguyên request `SyncRequest`; thiết bị xác thực bằng `X-Gateway-Code` và `X-Api-Key`, và gateway trong credential phải khớp route. Request không có field `purpose` hoặc `installationJobId`: record được chấp nhận qua Sync luôn do Backend ghi `Purpose=Operational`, `InstallationJobId=null`.

Trước khi xử lý record, Backend yêu cầu UAV Gateway đang active và có entitlement Farm còn hiệu lực, gồm nguồn MF01 `ElectronicRentalFarmSerial` và legacy assignment hợp lệ. Backend lấy target đã đăng ký qua `GatewaySensorRegistration` (UAV Gateway → Sensor Gateway → SensorNode); mỗi reading tiếp tục phải thuộc target Farm/Zone, và `RentalEntitlementService` phải cho phép chính `SensorChannel` tại thời điểm nhận. Với Mission, cả target của Mission và entitlement hiện hành vẫn được kiểm tra. Channel chưa có quyền bị từ chối riêng, các record hợp lệ khác trong batch vẫn được xử lý.

API trả HTTP 200 cùng `SyncResponse` khi batch được xử lý, kể cả khi có record bị từ chối; mỗi record có `ACCEPTED`, `DUPLICATE` hoặc `REJECTED` và error text. Credential sai là 401; UAV Gateway không active/không có entitlement hoặc identity không khớp là 403; batch key đã dùng với payload khác là 409; request vượt validation là 400/422 theo validation exception. Retry cùng batch key và payload hash trả response đã lưu. Reuse `sourceRecordKey` của record TEST/legacy không chuyển mục đích và bị từ chối. Với bản ghi vận hành online, quyền và nguồn gốc số đo được phân giải theo kênh và `collectedAt` của từng bản ghi trong batch. Với bản ghi ngoại tuyến, Backend dùng thời điểm và snapshot quyền của grant đã xác minh.

Kết quả unresolved hiện tiếp tục được lưu ở `archived_sensor_records`, không phải reading vận hành; Node phải nằm trong target registration hiện hành. Collection outcome cần `missionId` và Node phải là target đã đăng ký. Request contract và shape response không đổi.

API registration quản trị hiện có: `POST/GET/DELETE /api/gateways/{uavGatewayId}/sensor-gateways`; collection targets cho thiết bị: `GET /api/device/gateways/{gatewayId}/collection-targets`. Collection targets không cấp credential hay cấu hình provisioning cho firmware.

## B2.2.3.2 — Offline collection-time evidence

Device-authenticated routes use the existing `X-Gateway-Code` + `X-Api-Key` credential contract:

- `POST /api/device/gateways/{gatewayId}/time-anchor`, body `{bootSessionId}`: returns a short-lived signed server-time anchor bound to this gateway and boot session.
- `POST /api/device/gateways/{gatewayId}/offline-grants`, body `{missionId,timeAnchorToken}`: returns a signed grant, its ID, channel-level collection scopes, validity, and a derived `proofKey`. Grant issuance requires the current owner-approved Mission launch session, active UAV Gateway, active registrations, and current entitlements. Each channel scope is bounded by Mission schedule and rights; grant duration is at most 24 hours.
- `GET /api/device/gateways/{gatewayId}/offline-grants/{grantId}`: recovers the same grant and key after restart, for the authenticated gateway only.
- Existing `POST /api/device/gateways/{gatewayId}/sync` accepts optional per-record `offlineEvidence`: `bootSessionId`, `timeAnchorId`, `grantToken`, `elapsedMilliseconds`, `observedRoundTripMilliseconds`, `proof`. Records without this evidence retain the normal online Sync path.

Backend derives `CollectedAt` from signed anchor UTC plus elapsed monotonic milliseconds and checks the submitted `CollectedAt` within one microsecond. The per-record HMAC-SHA256 canonical input is the following field sequence, UTF-8/base64url without padding per field, joined with `|`: `MF02-OFFLINE-PROOF-V1`; grant GUID `N`; gateway ID; Mission ID; boot-session GUID `N`; elapsed ms; observed RTT ms; SensorNodeCode; ChannelCode; SourceRecordKey; invariant decimal `G29` value; and MeasuredAt UTC `yyyy-MM-dd'T'HH:mm:ss.ffffff'Z'`. The key is derived per grant from the Backend secret and random nonce. This is software proof, not hardware attestation.

`observedRoundTripMilliseconds` is supplied by the Gateway and signed with the record; Backend cannot independently measure the original network round trip after offline collection. Its uncertainty calculation is therefore a consistency bound, not a remotely attested clock-error guarantee. The Backend verifies collection-time evidence; it does not independently attest the sensor's `MeasuredAt` clock.

For delayed upload, Backend checks signature, grant and scope immutability, boot session, Mission plan/launch session, channel/Zone/Farm, measured-time proof, bounded RTT uncertainty, registration validity and each entitlement at derived collection time. Scope uncertainty must fit wholly inside validity. Registration or grant revocation rejects later collection while preserving evidence collected before revocation. Offline readings accepted directly into operations use `OFFLINE_GRANT_HMAC` and uncertainty metadata; ordinary online readings remain `CLIENT_REPORTED`. Exact same-batch retry returns its cached response; matching source record in another batch returns `DUPLICATE`.

**MF03-34 · Đối soát thời điểm thu.** Mẫu MF01 có khoảng thu cắt ngang mốc tháo trả `ACCEPTED` kèm `disposition: PENDING_TIME_REVIEW`. Bộ đếm `accepted` tính cả mẫu lưu chờ. Gửi lại cùng source key và nội dung trong batch mới trả `DUPLICATE` với disposition hiện hành, gồm `EXCLUDED_AFTER_REVIEW` khi đã loại. Khi đã duyệt, trường disposition được bỏ qua. Toàn khoảng từ lúc tháo trả `REJECTED` với `SERIAL_REMOVED_BEFORE_COLLECTION` nếu bằng chứng hợp lệ.

- `GET /api/sensor-readings/time-reviews?page=1&pageSize=20` liệt kê mẫu chờ theo thứ tự ID. `GET /api/sensor-readings/time-reviews/{readingId}` trả cả hồ sơ đã chốt, gồm ngữ cảnh gốc, giờ đo, hai cận, mốc tháo, bằng chứng, người, giờ duyệt và giờ thu đã xác minh.
- `PUT /api/sensor-readings/time-reviews/{readingId}/decision` dùng JWT Admin. Khi duyệt, gửi `approved: true`, `evidence` và `verifiedCollectedAt` (ISO 8601 có múi giờ, chính xác đến microsecond). Khi loại, gửi `approved: false` cùng lý do trong `evidence` và bỏ trống giờ xác minh. Bằng chứng sau khi trim dài 1–2.000 ký tự. Hai API đọc cũng yêu cầu Admin.
- `200` trả hồ sơ sau quyết định. `400` cho dữ liệu thiếu hoặc giờ ngoài biên, trước lúc đo hay từ mốc tháo. `403` cho sai vai trò, `404` cho mã mẫu không tồn tại. `409` cho quyền lịch sử không khớp hoặc quyết định đã chốt với nội dung khác. Gửi lại cùng nội dung trả `200` và giữ audit lần đầu.

Phase12 bổ sung metadata response grant: `revokedAt`, `scopeRevocations: [{registrationId,revokedAt}]` và `collectionAllowed`. GET recovery giữ nguyên token/key/scope để gửi dữ liệu lịch sử; `collectionAllowed=false` khi grant hết hạn/thu hồi, mission không còn cùng gateway/farm/revision/launch session, mission đã kết thúc hoặc UAV gateway không active. Đây không phải quyền cất cánh. Client phải kiểm tra cả cờ này và thời hạn/revocation từng channel; refresh thất bại do mất WAN không kéo dài hạn grant.

Channel scope có `sensorInstanceCode` tùy chọn lấy từ entitlement đã xác minh. Null không được serialize để giữ scope/hash của grant cũ. Pi v2 chỉ thu khi physical instance khớp scope; grant legacy không có serial tiếp tục dùng cho v1. Không thay route, headers xác thực, trạng thái mission hoặc schema PostgreSQL.

Retry batch legacy trước khi DTO có `OfflineEvidence` được so thêm SHA256 của đúng serialization cũ, chỉ khi không có evidence hoặc sensor instance mới. Không bỏ kiểm tra hash, không đổi hash đã lưu; đổi giá trị/identity/payload vẫn conflict. Cross-language C#/Python có 6 vector canonical proof độc lập. Pi lưu anchor/grant theo boot, đóng băng evidence trước ACK và giữ outbox sau reboot; không dùng monotonic boot cũ cho thu mới. Record không có thời gian hợp lệ vẫn đi unresolved, không tạo timestamp giả.

Clock/RTT, mất nguồn và readiness trên phần cứng chưa được kiểm chứng. The grant/key can support an authorized offline process, but cannot prove correct time if the Gateway software or device clock is compromised.
# B9.1.1 — Tư vấn vườn mới cho FarmOwner

Các route dưới đây yêu cầu JWT và tài khoản FarmOwner đang hoạt động. Form công khai vẫn gọi `POST /api/consultations`.

Danh sách quản trị `GET /api/consultations` trả thêm `ownerId` (null nếu chưa gắn chủ). Tham số `search` của Admin lọc theo mã, tên khách, vị trí hoặc nhu cầu trước khi phân trang.

- `GET /api/consultations/my/new-garden/contact` trả `data: { fullName, email, phone }`. Tên và email lấy từ tài khoản hiện tại. `phone` là số hợp lệ từ yêu cầu tư vấn mới nhất có cùng `OwnerId`, hoặc `null` nếu không có. Khi mở form, tự điền số này và cho phép sửa. Khi `null`, để trống và yêu cầu nhập. Tên và email chỉ hiển thị.
- `POST /api/consultations/my/new-garden` nhận `farmLocation`, `farmArea` (ha), `cropType`, `serviceNeed`, `content`, `preferredChannel` (`ONLINE` hoặc `ON_SITE`) và `phone` bắt buộc. Số điện thoại dùng cùng quy tắc với form công khai và chỉ lưu vào yêu cầu mới. Trả `201` với `data: { id, status: "NEW" }`. Tên, email và chủ hồ sơ lấy từ tài khoản. Không gửi `ownerId`, `farmId`, tên hoặc email. API không tạo Farm/Zone và chỉ dành cho yêu cầu vườn mới.
- `GET /api/consultations/my?page=1&pageSize=20` trả danh sách phân trang theo `OwnerId` của tài khoản hiện tại. `GET /api/consultations/my/{id}` trả cùng dạng dữ liệu cho một hồ sơ hoặc `404` nếu không thuộc tài khoản. Các trường gồm `id`, `farmLocation`, `farmArea`, `cropType`, `serviceNeed`, `content`, `preferredChannel`, `status` và `createdAt`.
- Màn Admin dùng `ownerId` trong chi tiết tư vấn để nhận biết khách hiện hữu. `farmId: null` là tình trạng hợp lệ lúc tiếp nhận. Form liên kết Farm về sau chỉ có thể liên kết với đúng chủ đã gắn.
- `GET /api/consultations/{id}/assignment-candidates` giữ cấu trúc cũ. Với hồ sơ đã có lịch đủ điều kiện giao lại, `blockedReasons` có thể chứa lý do trùng lịch hoặc vướng công tác. Dùng `canAssign` để bật/tắt chọn AE và hiển thị lý do. `POST /api/consultations/{id}/assign` vẫn kiểm tra lại tại lúc giao.

## B9.1.3 — Phân loại SKU, số lượng và GPS KTV

### Xác nhận vị trí tại hiện trường

- `GET /api/installation-jobs/{jobId}/field-work` trả thêm `devices[].driverCode` và `devices[].sensorBoardCode` (có thể null) từ loại thiết bị để tra `GET /api/installations/hardware-catalog`. Giao diện lọc theo Zone và chân khả dụng. Backend vẫn kiểm tra liên kết khi lưu bản nháp.
- `GET /api/installation-jobs/{jobId}/field-work/trips/{tripId}/arrival-images` trả mảng EvidenceImageData của chuyến thuộc nhiệm vụ cho KTV được giao hoặc Admin. Không cần báo cáo. Không có ảnh trả [], sai chuyến trả 404. Không lưu cache.
- `GET /api/installation-jobs/{jobId}/field-work/devices/{serialId}/sensor-gateway-options` cho KTV phụ trách chọn Sensor Gateway đang hoạt động và khả dụng cho serial đã xuất kho. Trả tên và mã IoT để gửi qua `hardwareCode` trong API lưu vị trí hiện có.

- MF01-UC-015 v2. `PUT /api/installation-jobs/{jobId}/field-work/reports/draft` giữ nguyên FieldReportInput, expectedRevision và HTTP 204. Chỉ gửi geometry đã xác nhận cùng các trường nháp đang giữ. Không gửi comparison. Sau khi lưu, đọc lại `GET /api/installation-jobs/{jobId}/field-work`. Báo cáo đã gửi dùng `GET /api/installation-jobs/{jobId}/field-work/reports/{reportId}`.
- Đọc `actualGeometry.farm.comparison` hoặc `actualGeometry.zones[].shape.comparison` theo zoneId. Farm OFFICIAL, phạm vi chưa lưu và hồ sơ cũ có thể thiếu kết quả. INSUFFICIENT_DATA có metrics null và points rỗng. COMPUTED có algorithmVersion, calculatedAt, geometryId (SHA-256 của cặp vòng chuẩn hóa theo thứ tự), surveyPointCount và actualPointCount (đỉnh polygon, bỏ đỉnh đóng vòng). Các trường areaM2 cũ giữ cách tính cũ. Dùng riêng metrics cho đối chiếu.
- points[] gồm sequence, latitude, longitude, segmentStart, segmentEnd (đánh số từ 1, cạnh cuối về 1), referenceLatitude, referenceLongitude và distanceMeters. GeoJSON theo [kinh độ, vĩ độ]. Dùng gốc tại tâm hộp bao AE, hệ số mét trên radian bằng N cos φ và M với bán kính cong WGS84 tại vĩ độ gốc. Hình chiếu giới hạn trong đoạn, hòa chọn cạnh đầu tiên. Mô hình phẳng cục bộ cho phạm vi nông trại.
- comparison.tolerance có giá trị WITHIN (Hausdorff ≤ 3 m và chênh diện tích ≤ 5%), LARGE (trên 5 m), REVIEW (còn lại) hoặc null (thiếu dữ liệu hoặc phiên bản cũ). POST reports trả 400 nếu REVIEW hoặc LARGE thiếu giải trình đã lưu của Farm hoặc Zone tương ứng. PUT reports/draft cho phép lưu trước khi giải trình trừ trường hợp thay đổi phạm vi thuê.
- metrics gồm surveyAreaM2, actualAreaM2, areaDifferenceM2, areaDifferencePercent (trị tuyệt đối so với AE), intersectionAreaM2, unionAreaM2, surveyOnlyAreaM2, actualOnlyAreaM2, iouPercent, pointMeanDistanceMeters, pointMaxDistanceMeters, actualToSurveyMeanMeters, surveyToActualMeanMeters, boundaryMeanDistanceMeters, hausdorffDistanceMeters và maxSampleGapMeters. Mỗi hướng tích phân hình thang theo chiều dài, chia đều từng cạnh với bước mục tiêu max(0,25 m, chu vi / 8192). Giữ cả hai đầu mút. Hausdorff rời rạc là cực đại chung. Sai số lấy mẫu cực đại trong mặt phẳng không quá nửa khoảng cách mẫu lớn nhất vì hàm khoảng cách tới đường biên có hệ số Lipschitz 1. Giới hạn này không bao gồm sai số phép chiếu hoặc GPS.

- `PUT /api/installation-jobs/{jobId}/field-work/reports/draft` nhận thêm `geometry.scopeDiscrepancies` tùy chọn. Mỗi mục có `zoneId` (null cho Toàn Farm), `discrepancy` và `changesAgreedScope`. Mỗi phạm vi chỉ xuất hiện một lần và phải thuộc nhiệm vụ. Ghi chú tối đa 4.000 ký tự và bắt buộc khi bật cờ ảnh hưởng phạm vi thuê. `GET .../field-work` trả danh sách trong `actualGeometry.scopeDiscrepancies`. Cờ tổng hợp `actualGeometry.changesAgreedScope` vẫn dùng để chặn duyệt hồ sơ nếu bất kỳ phạm vi nào bị ảnh hưởng.

- `GET /api/installation-jobs/{jobId}/field-work` không cấp điểm đề xuất AE. Trường cũ `surveyGeometry.proposedDevicePoints` có thể null. Checklist bỏ device-position và device-connection.
- `PUT /api/installation-jobs/{jobId}/field-work/devices/{serialId}` kiểm tra serial đã xuất, SKU, phạm vi và expectedRevision. Không dùng proposedPointKey.
- Thiết bị Zone và UAV phải gửi cặp tọa độ xác nhận trong ranh giới thực tế tương ứng. GPS gốc là cặp tùy chọn và có thể ở ngoài. Khi chỉnh GPS, `positionAdjustmentReason` là tùy chọn cho SENSOR và SENSOR_GATEWAY thuộc Zone, vẫn bắt buộc với UAV. UAV Gateway cấp Farm bỏ trống hoặc gửi null cho cả tọa độ xác nhận lẫn GPS gốc.
- `devices[]` trả riêng `equipmentScope`, tọa độ xác nhận, GPS gốc, lý do, `positionConfirmed`, `confirmedByUserId` và `confirmedAt`. `positionConfirmed` độc lập với `passed`. Sau thay spare, KTV xác nhận lại vị trí serial mới. `canConfigureFarm` chỉ bật cho KTV được phân công trong fixture cô lập.
- `POST /api/installation-jobs/{jobId}/field-work/devices/{serialId}/faults` nhận `expectedRevision`, `reason`, `images` tùy chọn và `replacementSerialId` tùy chọn. KTV được phân công có thể báo lỗi UAV/UAV Gateway cấp Farm trong nhiệm vụ hiện hành. Nếu chọn replacement, Backend yêu cầu serial dự phòng đã xuất cho cùng nhiệm vụ, chưa được dùng/báo lỗi và có cùng SKU; serial đó được chuyển vào dòng Farm của serial lỗi. Serial hỏng được giữ lịch sử và trạng thái damaged để bàn giao kho. Sau thay UAV Gateway cấp Farm, KTV cấu hình và ghép serial mới với UAV trước khi kiểm thử lại. Cấu hình Farm tổng quát ngoài luồng thay thế vẫn theo giới hạn fixture cô lập.

### Kết nối hiện trường

- `GET .../field-work` có thêm `devices[].latestReadings` cho bản đồ tổng quan, gồm số đo hợp lệ mới nhất theo kênh. `devices[].readings` tiếp tục phục vụ ngữ cảnh kiểm thử hiện có.

- `PUT /api/installation-jobs/{jobId}/field-work/reports/draft` nhận `wiring` với các mục `gatewaySerialId`, `sensorSerialId` và `pin`. Hai serial phải đã xác nhận vị trí trong cùng Zone. Backend kiểm tra driver, profile board và chân trùng. Báo cáo đã gửi lưu danh sách này trong snapshot để xem lại.

### B9.3.1 — Kiểm thử lắp đặt

Snapshot kênh có thể chứa `unit` từ metadata loại đo và `deviceName` tại thời điểm chuẩn bị lần thử. Bản ghi lịch sử đã lưu trước thay đổi có thể thiếu cả hai. Với `soil_moisture`, Backend để `unit` trống cho đến khi xác minh ý nghĩa giá trị firmware, kể cả khi danh mục có đơn vị phần trăm.

- `GET /api/installation-jobs/{jobId}/field-work/tests` trả các lần kiểm thử, mới nhất trước, cho KTV được giao hoặc Admin. `POST` cùng đường dẫn nhận `{executionId, expectedRevision}` từ KTV và chuẩn bị lần thử. `POST /tests/{attemptId}/retry` nhận `{requestId}`; client gửi lại cùng ID để tránh dùng thêm lượt. Trạng thái không phù hợp trả 409.
- `GET /api/device/installation-tests` liệt kê lần còn xử lý của UAV Gateway được giao, dùng credential thiết bị hiện có. `POST /api/device/installation-tests/{attemptId}/events` nhận `{executionId, action, requestId?, occurredAt?, records?, receiptKeys?}`. Các action gồm `flight-start`, `flight-end`, `sync-start`, `records`, `sync-complete`, `sync-failed`. `flight-end` cần ID yêu cầu tự động. Có thể gửi mốc bay UTC sau khi kết nối lại, theo thứ tự bắt đầu rồi kết thúc. Mốc phải nằm giữa thời điểm chuẩn bị và thời điểm Backend nhận.
- `records` gửi `{key, configurationId, configurationHash, serialId, channelCode, sampleKey, value, measuredAt}` và nhận `{attempt, receiptKeys}`. ID kênh và mục đích được xác định trong phạm vi InstallationTest từ snapshot. Cùng key và nội dung được nhận lại; key trùng khác nội dung bị từ chối. `sync-complete` phải gửi tập key khớp toàn bộ biên nhận đã lưu của lần bay. Backend đánh giá các mẫu số đo sau khi đối chiếu. Hai phép đo của DHT11 cần chung `sampleKey`. Dữ liệu kiểm thử được giữ riêng trong bản ghi lần thử.
- Yêu cầu chưa bắt đầu chưa có deadline. `sync-start` tính deadline tại Backend theo `InstallationTest:SyncTimeoutSeconds` mặc định 120. Mã lần thử hoặc gateway sai trả 403. Snapshot, yêu cầu, dữ liệu hoặc deadline mâu thuẫn trả 409. Đánh giá chưa nối vào báo cáo hoàn thành cho nhiệm vụ đã tham gia kiểm thử.
- `POST /api/installation-jobs/{jobId}/field-work/tests/{attemptId}/sensors/{serialId}/remediations` nhận `{expectedRevision, requestId, action, reason, repairNotes?, replacementSerialId?, images?, confirmedDamaged?}`. KTV được phân công chỉ xử lý cảm biến chưa đạt trong lần đã đồng bộ mới nhất. `repair` giữ serial, `replace` cần spare đã xuất cùng SKU của nhiệm vụ. `unresolved` giữ nguyên kho theo mặc định. Khi KTV trực tiếp xác nhận hư hỏng bằng `confirmedDamaged: true`, Backend chuyển sang luồng bàn giao và xin cấp bổ sung hiện có. Gửi lại cùng request ID và nội dung trả thao tác đã ghi, kể cả khi revision đã tăng.
- API danh sách lần thử cho người dùng trả thêm `remediations` dạng tóm tắt, `resultCurrent` và `fromCurrentTrip` cho lần mới nhất. Lịch sử giữ nguyên kết quả từng lần. Khi sang chuyến công tác mới, KTV chuẩn bị lần bay thử mới thay vì đồng bộ lại lần đã bỏ dở ở chuyến trước. Hệ thống cho phép báo cáo chưa hoàn thành theo quy trình hiện có khi kết quả mới nhất chưa đạt hoặc hết hiệu lực. Quy trình báo cáo hoàn thành, duyệt và nghiệm thu thuộc slice sau.
- Mỗi mục lịch sử có `retestStatus` và `retestNumber` nếu đã có lần kiểm thử phù hợp. Backend đối chiếu serial và kết quả từ snapshot của lần đồng bộ thành công mới hơn. `GET /api/installation-jobs/{jobId}/field-work/tests/{attemptId}/remediations/{requestId}` tải chi tiết và ảnh theo quyền truy cập nhiệm vụ.
- `GET /api/installation-jobs/{jobId}/field-work/connections` trả `revision` cùng snapshot tài sản và cấu hình để UI gửi chính revision đã mở khi lưu. Tài sản UAV Gateway có `canConnectSensors` khi đã gắn với UAV đang hoạt động và nằm trong phạm vi cấu hình trả về. Backend vẫn kiểm tra lại quyền, revision và thiết bị trong transaction ghi.

- GET `/api/installations/hardware-catalog` trả `drivers` với tín hiệu và phép đo, cùng `boards` với mã chân và tín hiệu. Admin gán `driverCode` cho SKU `SENSOR` và `sensorBoardCode` cho SKU `SENSOR_GATEWAY` qua API nhập kho hoặc cập nhật SKU. Workbook ba sheet dùng DriverCode và BoardProfile tại `San_Pham`. Để trống cột phép đo khi tạo SKU theo driver, hoặc điền đúng phép đo của driver. `GET /api/consultations/rental-catalog` và danh mục kho trả hai mã này.

### Inventory workbook

All three routes under `/api/admin/inventory/imports` require FarmAdministrator. `GET /template` downloads `NhapKho.xlsx`. `POST /excel/preview` and `POST /excel` accept multipart `file` only as a nonempty `.xlsx` up to 1,500,000 bytes, within the 2 MiB request limit. The current template uses `Danh_Muc`, `San_Pham` and `Nhap_Kho_Serial` with up to 500 data rows per sheet. Existing categories and active SKUs may be referenced by code. New SKU images use anchored PNG/JPEG in column D. Within a receipt, the import date must match on every row and cannot be in the future in Vietnam time. Prices, when supplied, are nonnegative whole VND with up to 18 digits.

An imported `UAV`, `UAV_GATEWAY` or `SENSOR_GATEWAY` can be published with validated technical specifications and an empty measurement list. Sensors and legacy SKUs still require measurements. Confirming publication still requires an active SKU, in-stock equipment, an image, a description and a valid rental price.

The template uses the installation hardware catalog for sensor DriverCode. Sensor gateways default to NODEMCU_V2_ESP12E on the server. The generated formula in `San_Pham` column G displays measurements for the selected driver. The parser accepts the original generated formula, a blank cell or matching text. Backend derives the stored measurements from its catalog. A workbook using the former one-sheet layout needs conversion to the new template.

Preview is read-only and returns HTTP 200 with `categories`, `products`, `serials`, `issues: [{sheet,row,column,message}]`, `totalDevices`, `validDevices` and `totalPurchaseValue` for readable workbooks. File-level validation can return 400 before preview. Confirmation validates again in a transaction and returns HTTP 200 with `{receipts: [{id,code,quantity}], alreadyImported}`. Validation issues return 400 with the first location and reason. A concurrent unique-key conflict may return 409. Replaying identical file bytes returns the saved receipts with `alreadyImported: true`. Manual `POST /imports` accepts one entry (SKU) with optional request-level `quantity` as described below; without quantity the legacy one-serial behavior remains.

### Inventory Phase 1 — manual quantity imports

`POST /api/admin/inventory/imports` requires the existing `ManageUsers` policy (FarmAdministrator). Route, HTTP 200 envelope and integer receipt ID response are unchanged. New automatic mode supplies request-level `quantity`, an integer from 1 to 500, and exactly one entry. `batchCode` is required, at most 120 input characters, cannot contain control characters, and is canonicalized by PostgreSQL `UPPER(BTRIM(...))`. SKU uses its existing canonicalization. `deviceCode` must be omitted, null or empty in this mode; a supplied nonempty serial is rejected rather than silently ignored.

Example for an **existing SKU** (fixture SKU below must already exist):

```json
{
  "quantity": 2,
  "newType": false,
  "entries": [{
    "sku": "TEST-SENSOR",
    "batchCode": "20261208-01",
    "purchasePrice": 28000,
    "supplier": "Test supplier",
    "importDate": "2026-12-08",
    "note": "Quantity import"
  }]
}
```

With a fresh pair, the committed devices are `TEST-SENSOR-20261208-01-0001` and `TEST-SENSOR-20261208-01-0002`. Reusing the pair continues its sequence; a different pair starts at 0001 unless matching legacy serials already occupy the namespace. Sequence 9999 continues to 10000, never wraps. Whole serial length cannot exceed 120. Ambiguous prefixes (`A-B` + `C` versus `A` + `B-C`) return 409. These are examples, not seeded production data.

The response retains `{ "success": true, "data": 123 }` inside the existing envelope, where `123` is an illustrative receipt ID. Read `GET /api/admin/inventory/imports/123` for actual `quantity`, `purchaseTotal` and `devices[].deviceCode`, batch, supplier, date, price and note. New SKU requests retain the existing title/image/measurement/hardware/firmware requirements; all devices inherit the SKU binding. `newType=true` with an existing SKU still returns 409. Nullable purchase price, whole VND limits (up to 18 digits), dates and other metadata limits are unchanged. Clients must preserve numeric precision when totals exceed JavaScript's safe integer range.

Validation returns 400; new quantity/batch/serial-input errors use the existing field-error array. Prefix ownership or sequence exhaustion returns 409. Anonymous/unauthorized roles receive 401/403. All SKU, receipt, device, movement and serial-counter writes commit or roll back together. Concurrent imports serialize using the shared import lock before firmware/SKU locks; global DeviceCode uniqueness remains enforced by the database.

#### Inventory receiving · Phase 1 (14/12/2026)

All routes below are relative to /api/admin/inventory and retain ManageUsers. The existing single-entry and Excel endpoints stay compatible. Deploy the database migration and API before the new client.

- POST imports accepts an optional nonempty UUID requestId in the JSON body. Reuse the same requestId and typed payload after a transport error. Scope is actor + requestId. A committed match returns the original integer receipt ID, a different payload returns 409. No key means legacy semantics. Replay checks occur before checking mutable SKU data. A failed transaction stores no key.
- One entry describes shared metadata. Auto uses quantity 1–500, mandatory batchCode and no explicit deviceCode. For previously labelled assets send serials (1–500 strings, no empty rows, control characters, outer whitespace or case-insensitive duplicates), omit deviceCode and supply a matching quantity or omit quantity. The legacy single deviceCode remains valid without quantity or serials. These are internal asset codes, not manufacturer IDs.
- New SKU only accepts optional categoryId from GET categories and deploymentRole (UAV, UAV_GATEWAY, SENSOR, SENSOR_GATEWAY, OTHER). Existing SKU metadata is inherited. Driver, board and firmware restrictions remain in force.
- GET batches?page=1&pageSize=10&productId=1&search=LOT groups by product and canonical batch_key. For details use GET products/{id}/devices?batchKey=LOT or unbatched=true. Original batch filter still uses original text. Per-batch onShelf counts physical Available rows, not unreserved stock. Product availableQuantity and heldQuantity remain authoritative. Product damaged retains its legacy combined count, including waitingRepair.
- GET imports/{id}, imports and products include purchaseTotalVnd strings. Devices expose purchasePriceVnd alongside existing numeric fields. Missing price remains null. Read committed values from GET, never infer allocated codes from the preview. GET history continues to expose source receipt, status changes and installation references.

Example of a scanned receipt for an existing SKU (generate a fresh requestId per new operation).

~~~json
{"requestId":"ecfca791-6bc3-4ca3-8325-b97396d25ce3","entries":[{"sku":"SENSOR-DHT11","batchCode":"LOT-A","purchasePrice":"35000"}],"quantity":2,"serials":["TAG-A","TAG-B"]}
~~~


**Transition compatibility**

When both quantity and serials are absent or null, use exactly one explicit deviceCode. Batch remains optional for legacy and list inputs. Legacy, list and Excel imports update matching counters without rewriting serials. Previews never allocate numbers. Device JSON retains the original batchCode.

Without requestId, a successful repeat of an automatic import creates a new receipt and new codes. Check receiving history after an unknown outcome when the original key is unavailable.

Excel `GET /imports/template` includes three visible sheets and a hidden `_Kho` snapshot. The computed name in `Nhap_Kho!H` is for display only. The API accepts localized roles and existing role codes. Quantity workbooks without the lookup sheet or name column remain supported.

`POST /imports/excel/preview` returns `warnings` and, when needed, `confirmationKey`. After explicit review, send the same file and that key as multipart fields to `POST /imports/excel`. A missing or stale acknowledgment of duplicate rows or matching previous receipt quantities returns 409. Replaying an identical file without a key returns existing receipts. Replaying an acknowledged request with the same key also returns its receipts. For an intentional new receipt, preview again and acknowledge the new warning.
- Submit/approve báo cáo khảo sát kiểm tra chân theo SKU hiện tại, từng Zone và các điểm đã gán cho gateway. Bản nháp chấp nhận dữ liệu còn thiếu khả năng kết nối.
- PUT `/field-work/connections/sensor-gateways/{serialId}` nhận mỗi cảm biến với `serialId`, `signalPin` và `channels`. `signalPin` bắt buộc cho SKU có driver, các kênh của một serial chia sẻ chân này. Khi driver hoặc board của SKU thay đổi, GET phía KTV trả `requiresReview` và bỏ ACK hiệu lực khỏi bản đọc. GET phía thiết bị chỉ trả phiên bản có hiệu lực. Phiên bản mới cần ACK mới từ từng gateway.

KTV dùng JWT và quyền theo công việc cho GET `/api/installation-jobs/{jobId}/field-work/connections` và PUT các mục con `/assign-uav`, `/sensor-gateways/{serialId}`. Cặp UAV và gateway quản lý qua `Gateway.UavId`. Cấu hình cụm tái sử dụng `gateway_sensor_registrations` và binding kênh. GET `/api/device/installation-configurations` và POST `/{id}/acknowledge` dùng device credential và chỉ phục vụ phiên bản hiện hành được gán. ACK ghi nhận việc nhận phiên bản. Hợp đồng payload và giới hạn phần cứng được mô tả trong `docs/devices/HANDOVER_MF02_BACKEND_DELTA.md`.

MF01 trả `canLinkFarm`, `farmLinked` trong GET field-work. PUT `connections/assign-uav` nhận `{"expectedRevision":49,"uavSerialId":6,"uavGatewaySerialId":7,"confirmFarm":true}` cho cặp di động. Không cần tọa độ. Cấu hình dùng lại FieldWiring. Xem `setupIssues` và GET `/api/installation-jobs/{jobId}/device-setup/{serialId}` để phân biệt xác thực, ACK và kiểm thử.

- `PUT /api/admin/inventory/products/{id}` nhận `deploymentRole` cùng dữ liệu hiện hành. Giá trị gồm `UAV`, `UAV_GATEWAY`, `SENSOR_GATEWAY`, `SENSOR`, `OTHER`, hoặc chuỗi rỗng để bỏ phân loại. Bỏ trường khỏi request để giữ giá trị cũ. Danh mục tư vấn `GET /api/consultations/rental-catalog` trả cùng trường. SKU legacy mặc định chưa phân loại.
- `PUT /api/consultations/{id}/online-report/draft` lưu SKU và số lượng theo Zone. Trường devicePoints cũ được bỏ khỏi nội dung mới. Giữ kiểm tra khả năng kết nối theo số lượng thiết bị.
- Bản nháp có thể lưu `content.farmDevices` với `devices: [{publicContentId, quantity}]`, `landingPoints: [{key, publicContentId, latitude, longitude}]` và `gatewayMounts: [{publicContentId, uavLandingPointKey}]`. Response có `farmDevices.pricing` khi thời hạn các Zone đã hợp lệ. Backend xác định loại thiết bị và giá từ danh mục. Khi gửi báo cáo, Backend kiểm tra giá hiện hành, tồn khả dụng, số điểm và liên kết theo SKU. Duyệt và đặt cọc phương án Farm chỉ mở bằng đăng ký dịch vụ trong fixture kiểm thử cô lập. Ứng dụng chạy thông thường trả 409 cho đến khi hoàn thiện luồng cấp phát và lắp đặt.
- Trong fixture kiểm thử, duyệt báo cáo lưu `equipmentScope: "FARM"` với `surveyZoneId: null` và giữ kho theo cả hai phạm vi. API phương án có `farmEquipment`; hợp đồng có `snapshot.farmEquipment`. Dùng các tuyến đặt cọc và `POST /api/installation-dossiers/{id}/confirm-paid` hiện có để đối soát, liên kết chủ Farm và chuẩn bị phát hành. FarmOwner xác nhận đúng phiên bản/hash ở `POST /api/electronic-rentals/{id}/confirm`; xác nhận chỉ đáp ứng điều kiện phân công, chưa kích hoạt thuê.
- `GET /api/consultations/{id}/online-report?focusReportId=...` trả nội dung phiên bản được yêu cầu và phiên bản mới nhất, nếu người gọi được phép đọc. Phiên bản yêu cầu kèm `history` chỉ chứa metadata phiên bản. Cách gọi cũ không đổi.
- `PUT /api/installation-jobs/{jobId}/field-work/devices/{serialId}` có thể nhận `rawGpsLatitude`, `rawGpsLongitude`, `positionAdjustmentReason`. Gửi cặp GPS gốc hoặc bỏ cả hai. GPS gốc ngoài Zone được giữ làm tham chiếu. Tọa độ xác nhận vẫn phải trong Zone. Với SENSOR và SENSOR_GATEWAY trong Zone, KTV có thể chỉnh điểm mà không gửi lý do. Form xác nhận vị trí gửi `functionalCheck: false`.
- Migration `20261204073244_B913EquipmentScope` thêm phạm vi `ZONE` hoặc `FARM` cho dòng phương án và cấu hình lắp đặt. Phản hồi đọc dòng phương án, yêu cầu chuẩn bị kho và yêu cầu hiện trường có `equipmentScope`. Khóa Zone của dòng Farm có thể là `null`. Phản hồi snapshot hợp đồng hỗ trợ `farmEquipment` riêng khi dữ liệu này đã được lưu. API duyệt và ghi cấu hình Farm vẫn đang chặn vì chưa hoàn thiện luồng xuất kho và liên kết serial.
- Trong fixture Farm cô lập, KTV gửi `POST /api/installation-jobs/{jobId}/stock-preparation/quantities` với `{expectedRevision, spares:[{typeId,quantity,reason}]}`. Thiết bị chính lấy từ `requirements` theo dòng phương án. Dòng Farm có `equipmentScope: "FARM"` và `zoneId: null`. Phản hồi báo cáo có `spareQuantities`, và màn chuẩn bị trả `serialEntryOpensAt` theo lịch công tác.
- Admin dùng `POST /api/admin/inventory/stock-requests/{id}/review` với `{expectedVersion,approve,reason}` cho cả hai bước. `QuantityPending` là duyệt số lượng, `Pending` là duyệt serial xuất kho. Bước đầu chỉ giữ thêm số lượng dự phòng. KTV gửi serial đúng SKU và số lượng đã duyệt qua `POST /api/installation-jobs/{jobId}/stock-preparation/submit`. Bước sau ghi chuyển động kho, đặt serial thành `Issued` và công việc thành `READY_TO_TRAVEL`. Giữ chốt Farm ngoài fixture kiểm thử.

## B9.3.1 Slice 4 — Installation report and acceptance

- GET `/api/installation-jobs/{jobId}/field-work` includes `reportReadiness` with confirmed device counts, completion eligibility and the work area to open for any blocker. Draft, submit and review endpoints retain their existing request and revision contracts.
- For a job using InstallationTest, a completed report requires confirmed Farm and Zone devices, the required site checklist and boundary, and a current full-Farm passing attempt with both levels of configuration acknowledgement. Report detail includes the versioned Farm, trip, device photos, test history and `testBasisAttemptId`. Approval rechecks the current basis.
- GET `/api/installation-acceptances/{jobId}` exposes the approved device and measurement evidence, including `farmDevices` and accepted sensor counts for tested jobs. The owner view excludes sync and remediation internals.

- POST `/api/installation-jobs/{jobId}/field-work/trip/finish-return` accepts `expectedRevision` and `stockReturns: [{ serialId, condition, reason? }]`. The scoped field-work view supplies the serials. Conditions are `good`, `damaged` and `missing`. Newly reported damage requires a reason. An omitted manifest from a legacy client records outstanding serials without releasing stock. Invalid manifests fail as a unit. A repeated or stale milestone returns 409.
- PUT `/api/admin/inventory/devices/{id}/status` accepts `inspectionPassed` in addition to the previous and requested states and the written result. A returned damaged serial or one waiting for repair requires a passing inspection before restoration. Inventory history exposes `installationJobId` when a movement has an installation stock report.

The field-work return preview includes `stockRetainedAtFarm` for issued serials with an active setup. The authenticated inventory movement history includes `farmName`, `zoneName` and `faultReason` when the related installation records have those values. Farm-level equipment has no Zone. Any damaged serial must have a passing inspection and a written result before becoming available.

For a follow-up trip on a job with an InstallationTest attempt, stock preparation returns `serialEntryOpensAt`. An early serial check returns `valid: false`, and an early stock submission returns 409. Scheduling the follow-up requires the previous trip to be closed and a day without another on-site installation for the technician.

## B9.4.1 — Electronic rental tenant review

Under `/api/electronic-rentals/{id}`, GET `/tenant` is available only to the scoped Admin or FarmOwner. POST `/tenant` submits contact name, 12-digit identity number, phone, email and address for the assigned FarmOwner. POST `/tenant/review` requires Admin, the current `revision`, `approve` and a mandatory reason on return. POST `/publish` requires approved details. Admin POST `/revoke` takes `version` and `reason`, closes the active unsigned PDF and returns tenant details for correction. GET `/document-history` is Admin-only. A revoked version cannot be signed or fetched by the owner. Contract lists omit the identity number.

For approved tenant details, GET `/tenant` masks the identity number except for the last four digits. The full value remains in the published PDF and follows its existing document access rules. Pending reviews and returned details retain the fields needed for review or correction.
The Admin terms endpoint reports `videoPolicyVersion`. Saving terms creates a new version with the first-week video policy. Older versions keep their original policy; saving terms does not replace an issued PDF. To apply a new version to an unsigned contract, revoke the issued version, complete tenant review again and publish a new PDF.

## IoT Phase 5 — Sensor Driver Catalog

Admin JWT/ManageDevices: GET `/api/admin/sensor-drivers`, GET `/{driverCode}`, POST `/manifests`, PATCH `/{driverCode}/status`, GET `/reports/latest`, GET `/audit/events` under that root. DeviceKey: PUT `/api/device/gateways/{gatewayId}/driver-catalog`. Device reports never publish trusted catalog entries. Static capability hashes and immutable numeric firmware versions prevent duplicate or stale replacement; driver lifecycle uses expectedRevision. Published releases are visible offline.

API startup automatically publishes the [pinned physical ESP8266 1.3.0 release](../devices/DRIVER_CATALOG.md#official-esp8266-release) after migration. GET `/api/admin/sensor-drivers/audit/events` returns `action=SYSTEM_PUBLISHED` with `actorUserId=null` for the system publication. Manual POST and PATCH authorization and device report semantics remain unchanged.

See [DRIVER_CATALOG](../devices/DRIVER_CATALOG.md) for complete request/response shapes, validation limits, authorization, trusted Admin publication, source registration, idempotency, demo and rollback constraints. No Pi synchronization/provisioning endpoint is implied. Existing node/channel/registration/collection APIs remain unchanged.
# Phase 7 — Driver firmware ở cấp SKU (05/12/2026)

Catalog động và profile lắp đặt cũ là hai hợp đồng riêng. `driverCode`/`sensorBoardCode` hiện hữu không đổi. Không suy diễn mã giữa hai catalog, không đổi dữ liệu SKU cũ. `firmwareDriverId` là ID bản định nghĩa đã phát hành tại `GET /api/admin/sensor-drivers`, xác định chính xác DriverCode + DriverVersion + BoardType + FirmwareVersion; không phải Serial, ChannelCode hoặc GPIO.

- `GET /api/admin/inventory/products` và `/publication-candidates`: thêm `firmwareDriverId: number | null`, `firmwareDriver: { id, driverCode, driverVersion, boardType, firmwareVersion, displayName, interfaceType, status } | null`.
- `POST /api/admin/inventory/imports`: mỗi entry có `firmwareDriverId` tùy chọn. SKU mới nhận ID dương, đã phát hành, ACTIVE và được phân loại SENSOR. Không kết hợp với profile Sensor Gateway. Các dòng cùng SKU phải dùng cùng ID; bỏ trống kế thừa lựa chọn chung. SKU đã có không được thay binding qua nhập serial. ID explicit khác SKU bị từ chối.
- `PUT /api/admin/inventory/products/{id}`: `firmwareDriverId` bỏ qua/null giữ binding, `0` xóa binding, ID dương thay binding. Binding mới yêu cầu ACTIVE; SKU phải có `deploymentRole: "SENSOR"`. Có thể giữ binding đã DEPRECATED để cập nhật thông tin khác. Chuyển vai trò khỏi SENSOR phải xóa binding trong cùng request.
- `GET /api/installations/hardware-catalog` trả `drivers[]` (code, label, signal, measurements) và `boards[].pins`. POST nhập kho và PUT chỉnh sửa SKU nhận `driverCode`. Mẫu `San_Pham` tạo cột F từ cùng danh sách, cột G suy ra phép đo và kết thúc phần nhập ở I. SKU cảm biến bắt buộc có DriverCode hợp lệ. Backend tự chọn NODEMCU_V2_ESP12E cho Sensor Gateway. Vẫn đọc mẫu cũ có `BoardProfile` tại J và tùy chọn `FirmwareDriverId` tại K, kiểm tra ID khi có giá trị. Bỏ trống giữ liên kết cũ. Không dùng API catalog firmware làm nguồn dropdown trong kho.
- Giữ policy Admin hiện hành, envelope và mã lỗi 400/401/403/409. Catalog và inventory dùng chung transaction advisory lock khi ghi để tuần tự hóa với deprecation. Receipt, serial và SKU vẫn được ghi nguyên tử; không phát sinh endpoint vận hành thiết bị ở Phase 7.

Ví dụ tạo SKU (ID 91 chỉ là dữ liệu minh họa, phải lấy từ API của môi trường):

```json
{"newType":true,"entries":[{"sku":"SENSOR-MODEL-A","deviceCode":"SERIAL-001","title":"Cảm biến mẫu","driverCode":"DHT11","firmwareDriverId":91,"image":{"contentType":"image/png","dataBase64":"<ảnh hợp lệ>"}}]}
```

Nhập tiếp serial giữ binding: `{"entries":[{"sku":"SENSOR-MODEL-A","deviceCode":"SERIAL-002"}]}`. Khi đổi binding qua PUT, gửi đủ `title`, `measurements` theo hợp đồng cũ cùng `deploymentRole: "SENSOR"` và `firmwareDriverId` mới. Response GET trả mã/phiên bản từ catalog, không sao chép metadata vào từng serial.

Binding firmware chỉ mô tả khả năng phần mềm. Không tự ánh xạ sang profile lắp đặt cũ, không cấu hình GPIO/kênh và không cấp quyền tự động vận hành. Các bước wiring, phân công, registration và xác nhận hiện hữu vẫn bắt buộc. Runtime provisioning thuộc phase sau.

## IoT Phase 9 — Dynamic sensor configuration

GET/PUT `/api/installation-jobs/{jobId}/field-work/sensor-configurations/{serialId}` dùng JWT, assignment KTV, expectedRevision và expectedConfigurationVersion. Snapshot immutable SAVED chưa áp dụng, không đổi legacy configuration hoặc quyền vận hành. Hợp đồng, ví dụ và lỗi: [Dynamic Sensor Configuration](../devices/DYNAMIC_SENSOR_CONFIGURATION.md).

## IoT Phase 10 — Secure device provisioning

DeviceKey GET `/api/device/gateways/{gatewayId}/sensor-configurations?afterId=0` và POST `.../{configurationId}/ack` cung cấp revision hiện hành và ghi nhận kết quả APPLIED/ERROR có audit/idempotency. Không thay thế endpoint legacy hoặc cấp quyền collection. Xem [Provisioning protocol](../devices/PROVISIONING_PROTOCOL.md) cho DTO, authorization, lỗi, hash, giới hạn firmware và rotation.

### Phase 11 — Dynamic measurement v2

Configuration PUT nhận tùy chọn `measurementSchemaVersion: 2` (thiếu giữ v1). Collection targets bổ sung `channels[{sensorChannelId,channelCode,sensorInstanceCode}]`; sync record bổ sung `sensorInstanceCode` tùy chọn, kiểm tra theo physical binding và entitlement thực tế. Không đổi route/authentication; không tạo channel/quyền từ APPLIED. Raw unresolved v2 tối đa16KiB, kiểm tra từng channel/serial; batch cũ giữ nguyên hash. Xem [Dynamic measurement protocol](../devices/DYNAMIC_MEASUREMENT_PROTOCOL.md) cho ví dụ, giới hạn, lịch sử và rollout.


## Phase13 — CSI device video (MF-02)

DeviceKey-only policy, resumable media sessions, chunk upload and completion live under `/api/device/missions/{missionId}/media`. Camera permission derives from a scheduled BOTH service/current Mission and rental scope; completion still requires Mission COMPLETED. Human manual upload and scoped playback are unchanged. Read [DEVICE_MEDIA](../devices/DEVICE_MEDIA.md) for DTOs, limits, migration, concurrency, retries and deployment checks.

## B9.4.2 — Rental payment lifecycle

Approval of the online rental report starts the initial deposit checkout. Acceptance of a signed rental starts the initial balance checkout or attempts activation for a zero balance. These actions commit the approval or acceptance before calling PayOS. An administrator uses the existing deposit resume/retry actions or POST /api/electronic-rentals/{id}/checkout to renew a verified inactive checkout. FarmOwner balance checkout requests receive 403. The balance payment response includes actualLinkExpiresAt only when checkout details exist.

GET /api/electronic-rentals/{id} includes farmEndsAt, paymentStage, canCancel and the scoped checkout capability. POST /api/electronic-rentals/{id}/cancel accepts contactOutcome (DECLINED or UNREACHABLE) and reason. The operation verifies inactive unpaid PayOS attempts before recording CANCELLED_AWAITING_RETRIEVAL. The Admin detail includes the retrieval snapshot and financial review indicator. Issued serials and signed documents remain in place.


For an approved deposit dossier, the deposit-payment details endpoint exposes `depositOverview.paymentStatus`. `NOT_CREATED` means checkout has not been reserved, `CREATING` is a reserved order awaiting a provider result, `LINK_UNCONFIRMED` requires reconciliation, and `LINK_CREATION_FAILED` records unavailable checkout configuration. The equivalent balance `paymentStage` reports `NOT_CREATED` after acceptance when the positive balance has no attempt, `CREATING`, `RECONCILIATION_REQUIRED`, or `LINK_CREATION_FAILED`. The existing Admin retry actions remain in use. A configuration failure has no order code, QR or link deadline.

Payment notices link to the Admin deposit detail or the scoped electronic rental detail. Reminder timing uses the current checkout's provider deadline minus 12 hours. Deadline processing reconciles with PayOS before reporting expiry. When verification is unavailable, the notice asks for reconciliation. A replacement link has its own reminder and expiry markers. Failed link creation has no active deadline. Expiring a deposit link leaves its stock hold in place.

Notification list and mark-read responses expose a separate navigationPath for supported rental payment routes. New web notifications persist the destination separately from display text. The API projects older stored messages into display text and a scoped destination without changing their history. Destination endpoints retain their existing access checks.

The notification panel calls `GET /api/notifications?feed=true`. The response data contains `items` (at most ten), `unreadCount` for the authenticated user's entire web inbox, and a nullable `nextCursor`. Pass the cursor's `beforeCreatedAt` and `beforeId` as query parameters for the next page. Order is newest creation time first, then highest ID. `unreadOnly=true` filters before pagination. `summary=true` returns only the unread count and an empty items array. Requests without `feed=true` retain the existing response and page parameters.
`PATCH /api/notifications/read` marks all web notifications of the authenticated user as read in one operation and returns the number updated.

For the full notification page, `term` searches subject, message and internal reference data across the inbox. Vietnamese accents and letter case are optional. `group` matches one workflow category and can be combined with `term` and `unreadOnly`. The categories are consultation, payment, contract, installation, device and crop. The unread count remains account-wide. `PATCH /api/notifications/{id}/unread` restores unread status for an owned web notification with the same ownership checks as the read action.

To run the notification browser fixture, set `B942_SCROLL_VERIFY=1` in the test process and run `scripts/Test-Postgres.ps1 -Configuration Release -PaidBrowserTests`. The runner uses a disposable database and PayOS mock.

## Electronic rental terms versioning

- `GET /api/electronic-rentals/terms/template` returns a starter template for Admin review without saving a version. The editor never requests the template, including for the first version. Cancellation requires a verified signed document and its own saved policy. Ambiguous deposit wording sets financialReviewRequired without triggering a refund.
- Admin requests to `POST /api/electronic-rentals/terms`, `POST /api/electronic-rentals/terms/initialize` and `PUT /api/admin/rental-deposit-policies/current` return `410 Gone`. Use the Word endpoints below. Company fields are required and limited to 300 characters each. The terms limit is 32,000 characters. Keep consecutive article numbering starting at 1. The simulated tax ID is restricted to demonstration mode.
- Admin rental views expose `termsReviewRequired` when the current terms prevent publication. `POST /api/electronic-rentals/{id}/publish` returns `409` when the current terms are incompatible with publication. New PDFs identify the saved terms version by ID and contain its full list of articles. An existing issued document remains downloadable and signable under its original terms. The confirmation receipt and any new annex retain the issued contract’s demonstration status. Each issued document keeps its original terms, file hash and consent.
- `GET /api/zone-expansions/{id}` exposes `termsReviewRequired` on affected quotes. For a new checkout, request a fresh final quote and confirm its version and hash. If an earlier estimate used retired terms, the replacement final quote requires an approved clean version. Existing PayOS orders use their original quote and amount. Pending or uncertain orders require reconciliation before replacement.

## Crop conversion and retired CropFlex sales

The consultation policy route `GET /api/consultations/{id}/crop-flex-policy` and the admin `GET /api/admin/crop-flex-policies`, `GET/PUT /api/admin/crop-flex-policies/current` routes were removed. Draft save and submit discard legacy CropFlex selections, including restored Zone drafts. Approving an earlier pending report with a paid package returns `409`; return it for revision. A new PayOS order with an obsolete package fee returns `409`. Existing issued orders remain reconcilable. Zone-expansion estimates and newly versioned final quotes price rent only; owners decline the obsolete preliminary quote or regenerate the obsolete final quote and confirm its new version and hash. Crop conversion and settlement continue with existing entitlements when applicable.

`GET /api/installations/hardware-catalog` and the three-sheet inventory workbook expose `SOIL_MOISTURE` for the analog `soil_moisture` driver. Manual imports, SKU updates and Excel preview/import accept the legacy spelling `SOIL_MOISTURE_ANALOG` and normalize the stored SKU code. Previously saved installation configuration payloads preserve their original version/hash and acknowledgement.

Crop conversion detail at `GET /api/crop-conversions/{id}` includes links to the shared installation job and acceptance, action capabilities, settlement history, deadline and exceptions. The settlement snapshot includes its accepted estimate, pricing, approved field report and acceptance when applicable, equipment and the actual actions reported.

| Route | Role and input | Effect |
| --- | --- | --- |
| `POST /api/crop-conversions/{id}/result` | Admin. `{version, sha256, note, expectedResultVersion?}` uses the **accepted estimate** version and hash. Reissue requires the latest result version. | Publishes settlement for an eligible no-work conversion or a completed and accepted work report. |
| `POST /api/crop-conversions/{id}/result/confirm` | FarmOwner with current Farm access. `{version, sha256, agreed}` uses the **settlement** version and hash. | Records consent and advances to `AwaitingPayment` for positive amounts or completes a zero-amount settlement. Identical consent may be retried. |
| `GET /api/crop-conversions/{id}/payments` | FarmOwner or Admin. | Lists scoped PayOS attempts. |
| `POST /api/crop-conversions/{id}/payments/checkout` | FarmOwner. | Reserves or reuses the checkout for the confirmed positive settlement. |
| `POST /api/crop-conversions/{id}/payments/{orderCode}/reconcile` | FarmOwner or Admin. | Checks the provider result for an order belonging to the conversion. |
| `GET /api/crop-conversions/{id}/settlements/{version}/pdf` | FarmOwner or Admin. | Downloads the completed settlement PDF. |
| `POST /api/crop-conversions/{id}/execution/resume` | Admin. `{estimateVersion, note}`. | Resumes an exception after reconciliation while the rental is still in effect and its approved term matches. |

An out-of-scope write returns `403`. Changed version/hash, expired result or inactive rental terms return `409`. The existing PayOS webhook routes `CROP_CONVERSION` by order code and verifies provider amount, link and payment time. Unsettled attempts remain visible for reconciliation.

Crop conversion reuses trip preview, assignment, stock preparation, field work and acceptance routes. The field report adds `cropActions` with `setupId`, `note` and new coordinates for relocation. The field view includes `cropRequirements` for the affected equipment.

After estimate acceptance or approved serial issue, commercial scope changes return `409`. The existing installation fault and retest flow accepts an eligible issued spare of the same SKU from the same job and records both serials. Remove, replace or relocation actions that would affect a Gateway serving another active Zone return `409`. The field-work flow still accepts an incomplete report so the technician can record the blocker for Admin.

## B9.7 · Electronic rental renewals

Base `/api/electronic-rentals/{rentalId}/renewals`. Admin and the current FarmOwner can read scoped Zones, eligibility, quote versions, deadline, payment state and history. The contract response includes `zonePeriods[].zoneId` for the operational Zone.

- `POST` takes `{ zoneId, months, days, reason? }`. Owner submits before expiry. Admin creates an assisted request after expiry with a required reason.
- `POST /{id}/review` takes Admin's `{ version, hash, approve, note? }`. A rejection requires a reason. `POST /{id}/confirm` takes the Owner's `{ version, hash, agreed }` for an approved pre-expiry request.
- `POST /{id}/checkout` reserves the dedicated PayOS order. Admin issues the assisted link with a 24-hour business deadline. The current Zone end caps an Owner checkout.
- `POST /{id}/reconcile` checks provider evidence. `POST /{id}/cancel` verifies existing payment before closing. Only Admin can cancel an assisted request.
- `POST /{id}/resolve` takes Admin's `{ complete, reason }` for a financial exception. A new period requires a verified payment for the exact amount and an eligible Zone.
- `GET /{id}/appendix` downloads the generated PDF after completion.

The PayOS webhook routes by the reserved `RENTAL_RENEWAL` order. Unconfirmed payments leave entitlement at its current end. Ineligible transitions return `409`.

## B9.8 · Electronic rental equipment retrieval

All paths below use the `/api/rental-retrievals` prefix. Admin can see all retrievals. Only the assigned technician can inspect or modify field work as a technician. FarmOwner and AE use the existing rental and device entitlement APIs.

- `GET /` returns the current Admin queue and role-scoped work list. `GET /rentals/{rental}` resolves Zone terms, blocking renewals, real serial scope, retained equipment, booked equipment and removals.
- `POST /rentals/{rental}/plan?work={id}` accepts `{ officeCode, appointmentAt, preparationMinutes, installationMinutes }`. It uses MF01 routing to return travel and on-site windows plus each technician's scheduling eligibility. Omit `work` for a new trip.
- `POST /rentals/{rental}` and `PUT /rentals/{rental}/{id}/schedule` accept `{ technicianId, zoneIds, includeShared, trip, revision }`. Admin may change a scheduled, unstarted trip while keeping the original serial scope.
- `GET /{id}` returns the trip, item outcomes, required flight Zones, linked Missions, audit revisions and available actions. `GET /{id}/items/{item}/image` returns the inventory image when present.
- `POST /{id}/actions/{action}` takes `{ revision, note?, images? }`. Technician actions include `depart`, `arrive` with photo, `start`, `abort` before physical work, `submit`, `start-return` and `finish-return`. Admin actions include `cancel`, `revise`, `approve` and `complete`.
- `PUT /{id}/items/{item}/outcome` takes `{ revision, outcome, note?, images? }`. Outcomes are `Removed`, `Damaged`, `Missing` and `Unable`. `POST /{id}/items/{item}/receive` confirms actual HQ receipt; `POST /{id}/items/{item}/inspect` takes `{ revision, condition, note? }` and posts one movement to the existing inventory history. Valid conditions are `Available` and `WaitingRepair`.
- `GET /{id}/flight-equipment/{zone}` returns eligible shared UAV/Gateway options and registered targets. `POST /{id}/flights` takes the standard Mission plan and returns the Mission ID. Multiple Missions can cover a Zone's registered targets. `GET/POST /{id}/flights/{mission}/launch` use the existing plan revision, boot session and safety confirmation. `POST /{id}/flights/{mission}/cancel` cancels an unstarted technical flight. Device commands and telemetry use the normal MF02 endpoints.
- `POST /{id}/flight-revisit` takes `{ revision, technicianId, trip }`. Admin may schedule another on-site flight check after requesting a report revision and a confirmed return to HQ. The response from `GET /{id}` includes previous visits.

The server rechecks scope, role, revision and renewal state before modifying a trip. Missing equipment cannot be received or inspected. Inspection retries with the same confirmed condition do not post a second movement.

## MF01 · Tiến độ nhiệm vụ và việc Admin cần xử lý

- GET `/api/installation-jobs/{id}` giữ revision và phạm vi truy cập hiện hành. `progress` là hình chiếu đọc dành cho Admin và KTV được phân công trên nhiệm vụ có hạn tiếp nhận. `stage` nhận INTAKE, PREPARATION, TRAVEL, FIELD hoặc HANDOVER. `responsible` và `instruction` hướng dẫn bước chính. `acceptance` là kết quả vòng gần nhất. `contractConfirmed`, `paymentVerified`, `activated` là bằng chứng theo nguồn. Null nghĩa là chưa có dữ liệu cho chỉ báo này. `outstandingReturns` đếm serial còn phải kiểm tra sau khi về. Không dùng chỉ báo này để quyết định quyền, thời hạn thuê hoặc thay thế đối soát.
- GET `/api/installation-jobs/pending-tasks?page=1&pageSize=5` yêu cầu ReviewInstallations và tài khoản Admin đang hoạt động. Phân trang theo quyết định. Mỗi dòng có `id` của yêu cầu, `jobId`, `farm`, `technician`, `action` và `reportId` nếu có. ASSIGN và REASSIGN mở yêu cầu, QUANTITY và ISSUE mở phiếu kho, REVIEW mở báo cáo, DISPUTE mở nghiệm thu, SCHEDULE và RETURN mở nhiệm vụ. Một công việc có thể cần nhiều quyết định.
- B03 dùng `POST /api/installation-jobs/{jobId}/stock-preparation/discrepancy` với `expectedRevision`, `reportId`, `items: [{serial, reason}]`. Danh sách có ít nhất một mã, mỗi mã duy nhất đang khóa trên phiếu. Lý do gồm tình trạng và mô tả, tối đa 800 ký tự mỗi mã. Vẫn nhận cặp `serial`, `reason` cũ nếu không có `items`. Thành công trả về phiếu `PickupBlocked` và `pickupIssue` gồm các dòng sự cố. Admin dùng review với `resolveDiscrepancy=true`, `approve=true` và phiên bản hiện tại. Thiếu mã thay trả 409 và giữ nguyên phiếu.
- B03 với `automaticAllocation=true` dùng `serialEntryOpensAt` làm giờ nhận dự kiến. KTV dựa vào `canReceiveEquipment` và `equipmentPickupBlockedReason`. Khi phiếu đã cấp và thiết bị đã được đối chiếu, gửi `POST /api/installation-jobs/{jobId}/stock-preparation/receive` với `expectedRevision`, `reportId` và `receivedInFull=true`. Giờ nhận sớm hoặc muộn không chặn xuất kho. `receivedAt` lưu giờ máy chủ lần nhận thành công đầu tiên, kể cả khi gửi lại. Lịch hoặc serial không còn khớp trả 409.
- Tiếp tục dùng stock-preparation cho khả năng nhận hàng và lý do chặn. field-work cung cấp trips, canWork, canReview, reportReadiness, verification và stockReturns. Chỉ ghép chỉ báo tiến độ và thực địa khi cùng revision. Khi xung đột, tải lại trạng thái trước khi thao tác. GET không thay đổi trạng thái hay trả credential.

## B9.9 · MF01 installation follow-up visits

- Under `/api/installation-jobs/{jobId}/field-work`, `GET /` includes `supplementScope` when the job has a scoped incomplete report. `GET /reports/{reportId}` includes the immutable `shortages` per approved line, Zone and SKU, alongside fault history and test evidence. Each entry has `required`, `passed` and `missing`. A partial test snapshot uses `isPartial` and cannot authorize a complete report.
- `GET /devices/{serialId}/image` returns the catalog image for a serial in the job's scope. `POST /trip/revise-schedule` takes `{ expectedRevision, reportId, accept: false, reason }`. Admin can return an approved incomplete report for the assigned technician to confirm a new time. The existing `POST /trip/schedule` requires the agreed time and a confirmed return to HQ for managed follow-up visits.
- `GET /api/installation-jobs/{jobId}/field-work/return-visit-suggestion` is a read-only preview for Admin or the assigned KTV. The `data` object contains `{ status, proposedReturnVisitAt, reason }`: `suggested` returns the approved appointment with no reason; `needsScheduling` returns a null appointment and the reason. It checks the latest real trip and its latest approved incomplete report, actual `ReturnedAt`, current stock, both route legs and technician calendar. It creates no trip, hold, reservation or notification. When an approved shortage snapshot has missing units, `POST /trip/schedule` locks the affected inventory types and rechecks stock in the scheduling transaction. A shortage or a technician calendar conflict returns HTTP 409 without creating a trip or notifying the technician.
- The existing installation stock preparation endpoints return trip-specific `requirements`, `requiresQuantityApproval`, `serialEntryOpensAt` and `serverTime`. KTV requests quantities, then submits actual serials after quantity approval and the HQ pickup time. Admin reviews each stage via `POST /api/admin/inventory/stock-requests/{id}/review`. Departure rechecks the approved serial counts for the outstanding equipment. The field work view labels each return candidate and signals whether a confirmed good return is allowed.
- `GET /api/crop-conversions?electronicRentalId={id}` filters the caller's authorized queue by original electronic rental. The authorized `GET /api/crop-conversions/{id}/settlements/{version}/pdf` serves the stored completion PDF. The existing B9.6 response exposes `finalQuote.pdfSha256` for the recorded confirmation, available at `GET /api/rental-supplements/{id}/documents/{version}`.

## B9.11 · Field calendar and supplement quote decline

- `GET /api/operations/available-technicians` accepts optional `fieldAppointment` within the requested work interval. Schedule conflicts use the Vietnam calendar day as well as the time interval. The response keeps `technicians` and adds `unavailableTechnicians` with the reason. Assignment, acceptance and departure can return `409` after a concurrent update.
- `GET /api/installation-requests/{id}/route-preview` returns `destination` for an approved installation request. Pass `officeCode` to also receive `route` with the outbound OSRM geometry, distance in meters and duration in seconds. It uses the destination from the same business record as trip planning. This review-authorized endpoint does not save an assignment or require appointment and duration fields.
- For regular installation requests, route and trip previews use the coordinates in the approved equipment survey report linked to the proposal. If the report lacks valid point coordinates, they use the center of that report's survey boundary.
- Overnight conflict notices use the existing web notification feed. Each notice links to its affected installation, retrieval, onsite visit or service job.
- `POST /api/rental-supplements/{id}/decline` accepts `{ revision, version, sha256, reason? }` for the FarmOwner. The API returns `204` when the decision is recorded. Read the detail for `Cancelled` or `Exception` and the recorded `declinedAt` / `declineReason`. A repeated decision on the same quote is idempotent. A superseded revision returns `409`.
- The existing `/payments/{order}/reconcile` can recheck a declined supplement. The checkout route is unavailable after decline. Payments with unresolved or verified paid evidence retain the stock hold for Admin review.


## Ground collection missions (Phase 2, 2026-12-09)

### Identity, planning and compatibility

`executionMode` is `UAV_FLIGHT` (default for omitted values and all migrated rows)
or `GROUND_COLLECTION`. Human create/update, mission list/detail and device
`missions/next` expose the same string. Existing UAV validation, launch consent,
flight reservations and device authentication remain in force. A ground mission
uses an active **UAV_GATEWAY** rental/registration as its Raspberry Pi identity;
this equipment classification grants no flight permission. Sensor Gateways remain
registered Zone equipment, not alternate authenticated mission executors.

Human authorization is unchanged: the assigned FarmOwner creates and operates
its own missions, Admin can monitor; Engineer/Technician membership does not grant
general mission access. Ground plans require a valid Farm, optional Zone, assigned
gateway and at least one active registered/entitled sensor. `uavId` is null,
`waypoints` is empty, and `targetAssignments` is omitted; use `sensorNodeIds`.

```json
{
  "name": "Thu thập mặt đất", "farmId": 8, "zoneId": 12,
  "executionMode": "GROUND_COLLECTION", "uavId": null, "gatewayId": 3,
  "sensorNodeIds": [40, 41], "waypoints": [],
  "scheduledStartAt": "2030-01-01T03:00:00Z",
  "scheduledEndAt": "2030-01-01T03:20:00Z"
}
```

POST `/api/missions` with both future schedule fields creates `SCHEDULED`; omit
both for `PENDING`, then use the existing schedule endpoint. Farm/Zone targets,
current rental coverage for the entire schedule, sensor registration and equipment
reservation conflicts are checked. Replanning/rescheduling increments revision
and clears the ground download acknowledgment.

### Device lifecycle

All routes below require `X-Api-Key` and `X-Gateway-Code`, with the authenticated
identity matching both path gateway ID and mission assignment. Human JWTs are not
accepted. Responses use the existing `{ "success": true, "data": ... }` envelope.

1. GET `/api/device/gateways/{gatewayId}/missions/next` returns a scheduled plan
   including execution mode, revision and sensor targets; ground plans contain no
   UAV/flight waypoints. Pi validates and persists the plan before acknowledgment.
2. POST `.../missions/{missionId}/downloaded` with `{ "planRevision": 2 }` binds
   acknowledgment to exactly that ground revision. Empty-body UAV calls retain
   their old semantics. A matching running-ground retry is idempotent.
3. POST `.../missions/{missionId}/ground/start` with `{ "planRevision": 2 }`
   checks downloaded revision, current entitlement and registration, active
   resources, reservations and server time in `[scheduledStartAt, scheduledEndAt)`.
   A transaction changes `SCHEDULED -> RUNNING` and writes `startedAt`. Retrying
   the same revision while running revalidates current collection eligibility
   and returns the original start time. No UAV ready/consume or human manual
   start can start ground missions.
4. GET `.../missions/{missionId}` returns current state for recovery. This read
   intentionally remains available after rental expiry/revocation so the gateway
   can reconcile history; it does **not** authorize new sensor collection.
5. POST `.../sync` carries the existing immutable batch plus ground `planRevision`.
   Record-level ACKs are still `ACCEPTED`, `DUPLICATE`, `REJECTED`; a rejected item
   remains rejected until its original immutable batch can be retried successfully.
6. POST `.../missions/{missionId}/complete` with `{ "planRevision": 2 }` derives
   `COMPLETED` only when all targets succeeded; any terminal FAILED/TIMEOUT/SKIPPED
   target derives `FAILED` and `GROUND_TARGETS_NOT_SUCCESSFUL`. The same terminal
   response is returned on retry even after the scheduled window/rental expires.

Example state response (`downloaded`, `ground/start`, GET state, `complete`):

```json
{"success":true,"data":{"id":7,"status":"RUNNING","startedAt":"2030-01-01T03:00:00Z","completedAt":null,"failureReason":null,"planRevision":2,"executionMode":"GROUND_COLLECTION"}}
```

Missing/stale ground revision is 409 on downloaded/start/sync/complete/fail/cancel;
wrong identity is 403; missing key is 401; absent mission is 404. Before/after the
start window and missing acknowledgment return 409. Eligibility errors retain
existing 403/422 meanings. Ground `/fail` and `/cancel` also require `planRevision`
alongside their existing reason fields so old local plans cannot stop new ones.

### Sync, outcomes and completion evidence

Operational readings retain original `sourceRecordKey`, `measuredAt`, value and
physical-instance identity. A stored sensor measurement may predate mission
start; its actual `collectedAt` must be within `[startedAt, scheduledEndAt)`.
Ground sync requires a started mission in RUNNING, FAILED or CANCELLED. Delayed
upload after cancellation/failure is accepted only for collection at/before
`completedAt` and under current registration/entitlement; revoked authority never
becomes an offline fallback. For COMPLETED, only exact completed-batch retries
are accepted. No ground offline grants or aircraft telemetry are accepted.

Each `collectionResults` entry retains sensorNodeId, attemptNo, status,
recordsReceived, startedAt/finishedAt and optional errorCode/errorMessage.
SUCCESS requires at least one accepted operational reading for that node and a
positive count. Zero-new-records uses SKIPPED, never SUCCESS. Timeout/offline
results remain TIMEOUT/FAILED; previously accepted attempts are immutable.
For ground targets the highest `attemptNo` determines the current target status;
a later FAILED attempt replaces an earlier SUCCESS status, while a delayed older
attempt cannot overwrite the latest result. UAV sticky-success behavior is unchanged.
A target never attempted before window expiry may report SKIPPED with
`startedAt:null`, `finishedAt` after the window, zero records and
`errorCode:"GROUND_WINDOW_EXPIRED"`; this records a non-attempt honestly.
Other attempts require a real start inside the window; finish may be later due
to timeout handling. All submitted timestamps remain bounded against server time.

For ground unresolved records add `collectedAt` to the wrapper:
`{sensorNodeCode, sourceRecordKey, payload, collectedAt}`; never rewrite the sensor
payload. Null optional ground fields are omitted from stored hashing to preserve
legacy UAV batch replay compatibility. Source keys cannot be reassigned from
another mission or from unscoped (`missionId:null`) records.

Completion requires every target to have an accepted, finished attempt, no known
partial/rejected batch and enough distinct accepted physical records (operational
readings union archived records) to cover reported counts. SUCCESS additionally
requires an operational reading; archived data alone does not imply valid sensor
measurements. Pi must withhold complete until its entire local mission outbox and
attempts are ACKed: the server cannot infer a batch never transmitted by a device.

For ground only, `dataTransfer.syncedRecords` counts distinct node/source record
pairs, including archived records, rather than individual channel rows.
`syncStatus` is PENDING while targets/counts are incomplete, REJECTED with known
partial batches, or ACKNOWLEDGED when known outcomes/counts are reconciled. It does
not assert knowledge of unknown local device queues. Existing UAV count semantics
are unchanged. `/api/missions/{id}/collection-attempts` and `/api/sensor-readings`
remain the authoritative result/history views with existing human authorization.

### Schema and verification boundary

EF migration `20261208171148_GroundCollectionMission` adds nonnullable
`execution_mode` default UAV_FLIGHT and nullable `downloaded_plan_revision`.
It also makes collection-attempt `started_at` nullable to preserve a ground SKIPPED
non-attempt; existing UAV timestamps are unchanged.
Downgrade refuses when any ground mission exists, preserving execution history.
No production database or physical Pi/UAV is changed by source implementation.
Isolated test evidence is recorded in `docs/development/RUN_BACKEND_LOCAL.md`.

### Supplement checkout collision handling (2026-12-10)

Service and rent supplement checkout preserve existing contracts and guards. Reservation retries only SQLSTATE 23505 on IX_payos_transactions_OrderCode (initial attempt plus at most three retries), inside the existing transaction and before PayOS. Other failures propagate; pending links and reconciliation behavior remain unchanged. No schema or API change. See the detailed flow and exceptions in docs/business/MF01_BUSINESS_WORKFLOWS.md, section Supplement checkout OrderCode collision recovery. Runtime verification is recorded in docs/development/CI.md.


## ESP8266 bootstrap schemaVersion 1

- `PUT /api/device/gateways/{gatewayId}/sensor-bootstrap/{sensorGatewayId}`: gateway API key + X-Gateway-Code theo device authentication hiện hành. Request tối đa 2048 byte; body phẳng gồm schemaVersion, deviceCode, nodeId, farmId, zoneId, gatewaySsid, gatewayPassword, gatewayBaseUrl, deviceSecret, provisioningSecret. Pi phải gửi credential trusted-node hiện hành qua HTTPS. Route gateway phải trùng principal, target phải xuất hiện trong collection-targets được cấp quyền. Thành công trả `{"success":true,"data":true}` (envelope ApiResponse).
- `GET /api/sensor-nodes/{nodeId}/bootstrap`: ManageDevices/Administrator + FarmAccess, kiểm lại installed/active/entitled registration. Thành công `{"success":true,"data":{...schemaVersion và chín trường trên...}}`. Không rotate credential; Cache-Control no-store, no-cache. 401/403 sai quyền; 409 thiếu kho/publish, stale >24h hoặc không giải mã được; 400 payload không hợp lệ; 413 quá giới hạn.
- Nguồn: node/farm/zone từ collection-targets, Device/Provisioning Secret từ trusted-node Pi, SSID/password do operator cung cấp từ AP thật, URL từ Pi sensor_ip (registration port 80). Không recover hash, không dùng gateway API key làm node secret.
- Deploy: `DeviceBootstrap__Directory` phải là đường dẫn tuyệt đối ngoài repo/webroot, chỉ service account truy cập. Payload `.protected` mã hóa bằng ASP.NET Data Protection, ghi file tạm rồi rename. Persist và bảo vệ key ring Data Protection hiện hành qua restart; nhiều instance phải dùng cùng key ring/application discriminator và volume bootstrap. Không dùng ephemeral keys trong production. Không backup plaintext, bật request/response body logging, hoặc cache endpoint này ở proxy. Không có EF migration.
- Publish chỉ được operator gọi tường minh. TTL không phát hiện rotation ngoài Pi ngay lập tức: publish lại sau thay credential và trước cấp phát, hoặc xóa file bootstrap cũ để thu hồi quyền export. Quyền collection bị thu hồi chặn GET ngay tại lần đọc tiếp theo. Xóa bản export không rotate credential của ESP.
- Demo/ngoại lệ và dữ liệu bất biến: xem mục One-click ESP8266 bootstrap trong [MF01](../business/MF01_BUSINESS_WORKFLOWS.md). Endpoint không cấp cấu hình chân cảm biến; signed runtime provisioning giữ nguyên.

### Installation-scoped ESP8266 bootstrap

- GET `/api/installation-jobs/{jobId}/field-work/sensor-gateways/{serialId}/bootstrap`: JWT OperationalUser cộng kiểm tra KTV đang được phân công trong repository. serialId là InstallationStockSerial.Id, không phải InventoryDevice/Gateway/Node ID. Response ApiResponse<DeviceBootstrap>, schemaVersion 1 và 9 trường giữ nguyên như trên; no-store. 403 sai quyền; 409 chưa đủ điều kiện, thiếu publish, sai metadata hoặc hết hạn.
- GET `/api/device/gateways/{gatewayId}/installation-jobs/{jobId}/bootstrap-targets`: X-Api-Key + X-Gateway-Code, route phải khớp principal. ApiResponse chứa mảng `{jobId,serialId,gatewayId,sensorGatewayId,sensorNodeId,sensorNodeCode,farmId,zoneId}` chỉ cho cấu hình lắp đặt. Mảng rỗng khi không có target đủ điều kiện. Đây không phải collection-targets và không cấp entitlement vận hành.
- PUT `/api/device/gateways/{gatewayId}/installation-jobs/{jobId}/sensor-bootstrap/{sensorGatewayId}`: cùng device authentication; body/schema và giới hạn 2048 byte giữ nguyên. Validate mapping tại thời điểm publish; ApiResponse<bool>. Lưu metadata job/serial đã tra cứu bên server trong kho mã hóa.
- Connections response thêm `bootstrap: [{serialId,boardType,canCopy,blockedReason}]`, không chứa secret. Catalog board thêm boardType; chỉ profile ESP8266 được cung cấp capability. Không suy ra từ SKU hoặc tên sản phẩm.
- Server kiểm job IN_PROGRESS, chuyến đang lắp, thiết bị cấp đúng job, vị trí và configuration snapshot hiện hành, registration/cặp Gateway; rental entitlement vẫn áp dụng cho Pi tái sử dụng. TTL 24 giờ; đọc lại kiểm assignment/mapping. Không thay đổi endpoint Administrator hoặc authorization collection.

### Setup Wizard orchestration
- GET `/api/installation-jobs/{jobId}/device-setup/{serialId}`: JWT assignment/Admin theo scope job; metadata DeviceSetupView (Farm/Zone/board/Pi/sensors/definition/snapshot/checks/bootstrapReady), tuyệt đối không secret. NoStore.
- POST cùng path + `/prepare`: assigned Technician; FieldClusterInput gồm expectedRevision, uavGatewaySerialId, sensors và setupSensors (DynamicSensorInput[]). Serial IDs được đối chiếu Backend; optional setup intent giữ tương thích route connections cũ. Không credential trong request.
- GET `/api/device/gateways/{gatewayId}/installation-setup-targets`: device API key + gateway code, gateway principal phải khớp. Chỉ trả InstallationBootstrapTarget của intent hiện hành; không operational entitlement.
- POST `/api/device/gateways/{gatewayId}/installation-jobs/{jobId}/sensor-bootstrap/{serialId}/reconcile`: device auth, serial là stock serial; đối chiếu intent/scope rồi SaveDynamicSensors theo capability thật; trả DynamicSensorRevision. 409 chờ capability/xung đột, 403 ngoài scope, 400 validation. Không tự ghi ACK.
- Các route publish/bootstrap/sensor-configurations/ack hiện có giữ nguyên. JSON bootstrap schema1 không đổi. Chi tiết [workflow](../DEVICE_SETUP_WORKFLOW.md).

### Master Phase 2 · Installation stock

- GET /api/installation-jobs/{jobId}/stock-preparation returns canUseConfirmedHold for the assigned technician on an eligible first request. POST quantities with the current expectedRevision, empty spares and useConfirmedHold true requests the pre-approved scope. Under transaction and locks the server rechecks the proposal, confirmed hold, availability and absence of prior requests. Success returns QuantityApproved, authorizedHoldId and the updated jobRevision. The job stays ACCEPTED. Invalid or changed scope, prior report or spares in this mode return 409. Omit useConfirmedHold for the original Admin review path. Re-read the view after an uncertain outcome.
- GET /api/installation-jobs/{jobId}/stock-preparation/serials excludes active installation and service material claims. Search still returns at most 50 codes. POST check-serial validates an exact scanned code without reserving it. Only successful submission claims serials.
- POST /api/admin/inventory/stock-requests/{id}/review accepts optional integer expectedJobRevision from the jobRevision of the review view alongside required expectedVersion, approve and reason. Updated UI sends both. An outdated job revision on a new decision returns 409. Reload the report and check the assignment before retrying. Repeating an already approved decision on the latest report keeps the existing no-op behavior. Legacy clients without the extra field retain report-version and locked current-state checks.
- The warehouse source selector reads the existing service-jobs, rental-supplements and rental-retrievals APIs under their own permissions. No combined write API. Bulk return edits the local manifest only. Existing revision, condition and evidence rules still apply to each serial at submission.


### B03.1 · Tiếp tục xử lý sau khi ghi nhận cọc PayOS

Webhook và POST `/api/payments/payos/{orderCode}/reconcile` lưu cọc trước khi tự tạo hồ sơ. Nếu hồ sơ đủ điều kiện, hệ thống tạo yêu cầu lắp đặt, liên kết hợp đồng và thông báo bên thuê. `submitted_by_user_id` và người duyệt để trống cho hệ thống. Admin vẫn có thể dùng GET `/api/installation-dossiers/{proposalId}/paid` và POST `/api/installation-dossiers/{proposalId}/confirm-paid` với `expectedRevision` khi cần phục hồi. Kết quả thanh toán thành công không bảo đảm hồ sơ đã được tạo. Dùng `installationRequestId` để nhận biết hồ sơ đã liên kết.

## MF01 · Xác nhận Pi trước khi ghép UAV

KTV được phân công gọi `PUT /api/installation-jobs/{jobId}/field-work/connections/assign-uav` trong giai đoạn lắp đặt. Ví dụ với mã dòng serial đã cấp của công việc

```json
{"expectedRevision":8,"confirmFarm":true,"confirmPiOnly":true,"uavGatewaySerialId":2}
```

Không gửi UAV, tọa độ hoặc ghi chú ở bước này. Khi đã ghép vật lý, tải lại revision và gửi `confirmFarm: true` cùng hai trường `uavSerialId` và `uavGatewaySerialId`, bỏ `confirmPiOnly`. Thành công trả 204. Sai phạm vi, sai revision, thiết bị lỗi hoặc đang được giữ sẽ bị từ chối. Cấu hình mặt đất có `commissioningScope = GROUND_COMMISSIONING`, `mountedUavId = null`. Cấu hình đã ghép giữ định dạng cũ. Chỉ ACK phiên bản và hash hiện hành.

## MF01 Installation Ground Test

**IMPLEMENTED trong `Development` và `Testing`**. Giới hạn cũ chỉ dành cho Testing đã được thay thế. Trong các môi trường khác, cả controller KTV và controller Pi trả 404 sau xác thực. Giữ nguyên JWT, DeviceKey và kiểm tra phạm vi trên từng yêu cầu. Không đổi môi trường triển khai để mở API. Đây là giao thức thử tại mặt đất trước nghiệm thu, độc lập với installation flight test, mission và `collection-targets`. Không gửi các bản ghi này qua `sync` vận hành.

### Kỹ thuật viên

Dùng JWT của KTV phụ trách và tiền tố `/api/installation-jobs/{jobId}/field-work/ground-tests`. Thành công HTTP 200 với `{"success":true,"data":...,"message":null}`. GUID dùng dạng D. Các mốc thời gian của phiên là ISO 8601 UTC do Backend cấp.

| Thao tác | Đầu vào | data |
|---|---|---|
| GET | Không có | Mảng Session mới nhất trước |
| GET /history | Không có | Mảng `{sessionId,createdAt,state,sealedAt}` mới nhất trước, chỉ cho KTV phụ trách. Trạng thái đã lưu dùng để chọn lượt. Mở `GET /{sessionId}` để đối chiếu hiệu lực, thời hạn và kết quả trước khi thao tác. |
| GET /readiness | Lặp query `sensorGatewaySerialIds=41` hoặc bỏ để xét mọi cụm hiện hành | `{canPrepare,canStart,blockers,scope}` |
| POST | `{"expectedRevision":7,"executionId":"8a2b5b17-9f36-434d-af60-d9bcd6cb7991","sensorGatewaySerialIds":[41]}` | Session |
| GET /{sessionId} | Không có | Session kèm evaluation theo từng cảm biến |
| POST /{sessionId}/cancel | expectedRevision của job và executionId của phiên | Session |
| POST /{sessionId}/retry | Như POST tạo, chọn cùng tập serial, executionId mới, phiên cũ đã đóng | Session mới với retryOf |

Chọn 1–20 ID serial kho khác nhau của ESP, không dùng ID node hay Gateway. Backend tự ánh xạ và chụp snapshot. Một Pi chỉ có một phiên mở. Lặp cùng executionId chỉ trả phiên cũ khi cùng job, KTV, revision, tập serial và retryOf. Thao tác này không tăng revision công việc. `SESSION_ACTIVE` yêu cầu xem phiên hiện tại.

Điều kiện cứng gồm lắp mới IN_PROGRESS, đúng chủ Farm đã kích hoạt hoặc hồ sơ lắp mới đủ điều kiện bên dưới, chuyến đang lắp, Pi đã cấp và xác nhận chưa ghép UAV, credential hợp lệ, không xung đột mission/đặt chỗ/kiểm thử bay, cụm GROUND_COMMISSIONING hiện hành, registration, Zone, node, phần cứng, firmware vật lý và kênh khớp. Khi thiếu, scope null và blockers có mã như `JOB_NOT_INSTALLING`, `TRIP_NOT_OPEN`, `GROUND_PI_REQUIRED`, `PI_CREDENTIAL_REQUIRED`, `GATEWAY_BUSY`, `FARM_SCOPE_CHANGED`, `ZONE_SCOPE_CHANGED`, `TARGET_OUTSIDE_SCOPE`, `CLUSTER_NOT_CURRENT`, `REGISTRATION_CHANGED`, `FIRMWARE_NOT_CURRENT`, `PHYSICAL_FIRMWARE_REQUIRED`, `FIRMWARE_MAPPING_CHANGED`, `SENSOR_MAPPING_CHANGED`, `CHANNEL_MAPPING_CHANGED`.

Có thể PREPARED khi còn chờ một trong các điều kiện sau. Phải giải quyết tất cả để start, gửi records và complete.

- `PI_HEARTBEAT_REQUIRED`, `CAPABILITY_STALE` yêu cầu heartbeat Pi và báo cáo ESP có tuổi dưới 2 phút, không ở tương lai.
- `PI_CLUSTER_ACK_REQUIRED` yêu cầu Pi ACK đúng cluster qua `POST /api/device/installation-configurations/{clusterConfigurationId}/acknowledge`.
- `FIRMWARE_APPLIED_REQUIRED` yêu cầu receipt mới nhất APPLIED khớp Pi, ESP, node, sensorVersion và payloadHash qua `POST /api/device/gateways/{gatewayId}/sensor-configurations/{sensorConfigurationId}/ack`. Pi phải kiểm tra phản hồi provisioning ký từ ESP trước khi chuyển tiếp. Backend tin cậy Pi đã xác thực ở ranh giới này. Không ghi SensorGatewayAcknowledgedAt thay ESP.

#### Kết quả cảm biến trên chi tiết phiên của KTV

Chỉ GET chi tiết của KTV trả thêm `data.evaluation`. Danh sách, API Pi và định dạng receipt giữ nguyên.

```text
Evaluation(finalized, passed, failed, sensors[])
SensorResult(zoneId, sensorGatewayId, sensorNodeId, registrationId, setupId,
             serialId, serial, driverCode, status, sampleKey, recordId,
             measuredAt, collectedAt, channels[])
ChannelResult(channelId, channelCode, measurementCode, qualityStatus, value)
```

- `finalized` cho biết đã chốt đánh giá trên tập receipt đầy đủ. Khi đó `passed` và `failed` đếm số cảm biến đạt và số còn lại. Trước khi chốt chỉ đếm trạng thái PASSED và FAILED tường minh. Mốc mẫu dùng giây Unix. Khi chưa có mẫu, khóa, ID và mốc mẫu là null. Kênh thiếu có qualityStatus và value null. SENSOR_ERROR có value null.
- `NO_DATA` khi chưa có mẫu của serial, `IN_PROGRESS` khi đã có mẫu nhưng chưa chốt. Sau chốt, lấy mẫu mới nhất theo measuredAt rồi sequence của cùng registration và serial. Thiếu kênh → `MISSING_CHANNELS`, đủ kênh nhưng có lỗi → `INVALID_DATA`, đủ kênh VALID có giá trị → `PASSED`. Không ghép kênh từ nhiều record. Phiên mất phạm vi → `CONFIGURATION_INVALIDATED`. Phiên lỗi, hủy hoặc hết hạn trước niêm phong → `FAILED`, xem state và reason của phiên.
- Chỉ khi mọi cảm biến đạt thì phiên VERIFIED. Thiếu mẫu, thiếu kênh hoặc lỗi trên bất kỳ serial nào sau niêm phong trả HTTP 200 với state FAILED, reason SENSOR_TEST_FAILED và receipt hợp lệ. Pi phải đối soát receipt ngay cả khi đánh giá thất bại. Sai tập khóa → 409 RECEIPT_MISMATCH, không chốt. Bằng chứng hoặc mốc chốt không nhất quán → 409 INVALID_GROUND_EVIDENCE hoặc INVALID_GROUND_EVALUATION. KTV xem lịch sử theo snapshot gốc. VERIFIED với current=false là kết quả lịch sử đã mất phạm vi.
- Tương thích phiên Testing cũ SYNCING có sealedAt. Khi đọc lại, Backend chỉ chốt nếu snapshot còn khớp và đầy đủ điều kiện start. Khi còn chờ ACK hoặc heartbeat, trường evaluation tạm vắng. Khi mất phạm vi phiên cũ chưa đánh giá chuyển INVALIDATED.

### Raspberry Pi

Dùng DeviceAuthentication với `X-Gateway-Code` và `X-Api-Key` qua HTTPS. Tiền tố `/api/device/gateways/{gatewayId}/installation-ground-tests`. Route phải khớp credential. `GET /next` trả data là Session mở hoặc null. `GET /{sessionId}` trả Session kể cả phiên đã đóng để đối soát. Cấu trúc data dưới đây liệt kê tên trường, dấu [] biểu thị mảng.

```text
Session(sessionId, executionId, jobId, state, reason, createdAt, expiresAt, startedAt,
        collectionEndedAt, sealedAt, closedAt, current, canCollect, blockers[], scope, receiptKeys[], retryOf)
Scope(farmId, gatewayId, tripId, targets[])
Target(zoneId, sensorGatewaySerialId, sensorGatewaySetupId, sensorGatewayId, sensorNodeId,
       deviceCode, registrationId, boardType, firmwareVersion, manifestHash,
       clusterConfigurationId, clusterVersion, clusterHash,
       sensorConfigurationId, sensorVersion, payloadHash, sensors[])
Sensor(setupId, serialId, serial, driverId, driverCode, driverVersion, samplingIntervalMs, channels[])
Channel(channelId, channelCode, measurementCode)
```

Mốc chưa phát sinh, reason và retryOf có thể null. Chỉ thu khi GET online mới nhất đúng danh tính và snapshot, RUNNING, canCollect=true và chưa hết hạn. `current` chỉ phản ánh hiệu lực phạm vi. Dừng khi mất xác thực, mất kết nối hoặc đổi phạm vi. Không dùng quyền setup để đọc mẫu.

Mọi POST dưới `/{sessionId}` dùng JSON với `executionId` của phiên và `requestId` GUID mới cho mỗi lệnh logic. Không gửi trường lạ, thời gian phiên, state hoặc kết luận đạt. Giới hạn thân yêu cầu 262144 byte.

| POST | Trường bổ sung | Hiệu ứng |
|---|---|---|
| /start | Không | PREPARED → RUNNING, cấp startedAt |
| /records | records và endCollection (mặc định false) | RUNNING, lô cuối **không rỗng** có endCollection=true chuyển nguyên tử sang SYNCING |
| /complete | receiptKeys là đủ tập khóa đã nhận, không trùng, không rỗng | SYNCING → VERIFIED hoặc FAILED. Ghi sealedAt, khóa bằng chứng và chốt kết quả trong cùng giao dịch |
| /failure | errorCode | Phiên mở chưa niêm phong → FAILED |

errorCode thuộc `CLOCK_UNSYNCED`, `NODE_OFFLINE`, `CONFIGURATION_CHANGED`, `QUEUE_BLOCKED_BY_OLDER_RECORDS`, `SENSOR_TIMEOUT`, `STORAGE_FAILURE`, `IDENTITY_MISMATCH`, `NO_DATA`. Nếu không có mẫu mới, báo lỗi. Không sửa thời gian hoặc ACK bỏ dữ liệu cũ để lấy mẫu mới.

Ví dụ cấu trúc POST /records (thay các ID, hash và giá trị minh họa bằng snapshot và mẫu thực tế).

```json
{
  "executionId":"8a2b5b17-9f36-434d-af60-d9bcd6cb7991",
  "requestId":"b2b88bbc-79dc-4388-a53c-479b558c77b5",
  "endCollection":true,
  "records":[{
    "registrationId":9,"sensorNodeId":8,"sensorGatewayId":7,"deviceCode":"NODE",
    "recordId":"NODE-1","sequence":1,"measuredAt":1800000000,"collectedAt":1800000001,
    "timeSynced":true,"schemaVersion":2,
    "clusterConfigurationId":10,"clusterConfigurationHash":"<clusterHash>",
    "configurationId":11,"configurationVersion":2,"configurationHash":"<payloadHash>",
    "measurements":[
      {"sensorInstanceCode":"S1","channelCode":"T","qualityStatus":"VALID","value":24},
      {"sensorInstanceCode":"S1","channelCode":"H","qualityStatus":"SENSOR_ERROR","value":null}
    ]
  }]
}
```

- Mỗi lô 1–10 bản ghi, mỗi bản ghi 1–32 điểm, không lặp channelCode. sensorInstanceCode là serial cảm biến. VALID dùng số thập phân có trị tuyệt đối không quá 10^12, SENSOR_ERROR bắt buộc null. Mẫu thiếu kênh được lưu để đánh giá khi chốt. Giữ nguyên nhóm kênh DHT11 trong cùng bản ghi.
- recordId phải bằng deviceCode, dấu gạch nối và sequence thập phân từ 1 tới 4294967295. measuredAt và collectedAt là giây Unix nguyên, startedAt ≤ measuredAt ≤ collectedAt ≤ thời điểm nhận. Không làm tròn startedAt xuống. Chỉ nhận timeSynced=true.
- POST trả data dạng `{session,requestId,payloadHash,receiptKeys}`. Một receipt cho **một record** theo `r{registrationId}:s{sequence}`, ví dụ `["r9:s1"]`. start và failure trả mảng rỗng, records trả khóa của lô, complete trả tập toàn phiên. session.receiptKeys luôn là tổng đã nhận. Kiểm tra requestId, sessionId, executionId và tập khóa chính xác trước khi xác nhận đồng bộ.
- payloadHash ngoài cùng là SHA-256 hex chữ thường trên UTF-8 canonical của `{"action":"records","input":GroundCommand}` với action là tên thao tác chữ thường. Dùng DTO Web camelCase đã parse, GUID chữ thường, bổ sung records, receiptKeys, errorCode thiếu thành null và endCollection thiếu thành false. DynamicSensorRules.Canonical sắp khóa đệ quy theo Ordinal, giữ thứ tự mảng, decimal G29 InvariantCulture, Utf8JsonWriter mặc định, không khoảng trắng. Hash nguồn tính riêng trên từng GroundSource. Khác với clusterHash và payloadHash của cấu hình ESP.
- Vector đối chiếu cho start. Chuỗi canonical `{"action":"start","input":{"endCollection":false,"errorCode":null,"executionId":"8a2b5b17-9f36-434d-af60-d9bcd6cb7991","receiptKeys":null,"records":null,"requestId":"dc86b6eb-f4ab-4d98-a38c-c00ddf80222f"}}` có SHA-256 `a92271de9a791fb7c5db204260dbd4722e8708d239cb2d4ad7311e1fdd72d27f`.
- Giữ nguyên payload và requestId trong outbox khi mất phản hồi. Lặp cùng sessionId + requestId + hash trả lại receipt đã lưu và **trạng thái hiện tại**, kể cả sau đóng. Lô lỗi rollback toàn bộ. Một nguồn đã lưu cùng phiên, cùng nội dung có thể được đối soát trong lô khác khi RUNNING. Không tái sử dụng khóa sau reset trong cùng registration. Không di chuyển mẫu qua phiên khác.
- Hạn thu tính từ createdAt, không gia hạn. `InstallationGroundTest:WindowMinutes` mặc định 15 phút trong Development và Testing. Pi dùng expiresAt do Backend trả về. Backend kiểm tra khi truy cập, không có bộ quét riêng. Hết hạn → EXPIRED, hủy → CANCELLED, mất phạm vi hoặc đổi snapshot → INVALIDATED. Phiên đóng không mở lại. Giữ outbox để đối soát, không nạp thêm mẫu muộn. Phiên niêm phong nhả khóa Pi, ra khỏi /next và giữ kết quả sau hạn thu. Hủy sau niêm phong trả 409 EVIDENCE_SEALED. Đối soát bằng GET /{sessionId} hoặc replay đúng requestId của complete. Thử lại bằng phiên mới.
- HTTP 400 cho sai mẫu/lệnh, 401/403 sai xác thực hoặc quyền, 404 không tìm thấy, 409 xung đột như `REQUEST_REUSED`, `EXECUTION_REUSED`, `SOURCE_REUSED`, `DUPLICATE_SAMPLE`, `CONFIGURATION_MISMATCH`, `INVALID_TRANSITION`, `SESSION_CLOSED`, `RECEIPT_MISMATCH`. Dùng GET chi tiết để đối soát. Không retry mù khi 4xx.

### MF01 2.1 — Provisioning trước kích hoạt

Chỉ trong Development và Testing, Backend cho phép ngoại lệ với Farm chưa kích hoạt thuộc hồ sơ MF01 lắp mới đã duyệt. Kiểm tra đúng chủ Farm có tài khoản và vai trò hiệu lực, tư vấn, đề xuất SUBMITTED, Zone có trong ánh xạ khảo sát, hồ sơ thuê điện tử chưa hủy, chưa nghiệm thu, chưa kích hoạt, Farm chưa từng có hợp đồng thuê. Không dùng ngoại lệ cho bổ sung, mở rộng, chuyển đổi cây trồng hay MF03. Job IN_PROGRESS, đúng KTV, chuyến mới nhất đang lắp, Pi chưa ghép UAV có credential, serial đã phát chưa thu hồi hoặc báo lỗi, đúng registration, cụm và thiết bị. Không kích hoạt Farm, Zone hoặc hợp đồng.

1. KTV phụ trách dùng bootstrap theo job. Pi xác thực bằng DeviceAuthentication ở `/api/device/gateways/{gatewayId}`. GET `/installation-setup-targets` và GET `/installation-jobs/{jobId}/bootstrap-targets` chỉ cấp phạm vi thiết lập. PUT `/installation-jobs/{jobId}/sensor-bootstrap/{sensorGatewayId}` giữ schema cũ. Không dùng endpoint quản trị để lấy quyền tạm.
2. Báo capability vật lý qua luồng hiện tại. POST `/installation-jobs/{jobId}/sensor-bootstrap/{serialId}/reconcile` sau khi có manifest phù hợp. GET `/sensor-configurations` và POST `/sensor-configurations/{configurationId}/ack` kiểm tra lại phạm vi. Không thay đổi version, hash, chữ ký hoặc nonce. Không tự nhận APPLIED.
3. Mất điều kiện thì offer không còn được cấp, ACK bị từ chối. Khi gặp 401/403, 404/409 hoặc không còn target, dừng cấp mới và đối soát phiên. Không chuyển bản ghi qua danh tính khác. Chỉ thu theo phiên RUNNING có canCollect. Với Pi chưa có quyền thuê, GET collection-targets và POST sync online bị từ chối HTTP 403. Không cấp phép mission thương mại hoặc bay. Farm đã kích hoạt giữ kiểm tra hiện hành.

### MF01 – Dữ liệu mô phỏng trên công việc Development

`POST /api/installation-jobs/{jobId}/field-work/tests/sample` nhận `{ "executionId": "b987af45-6301-4c9a-b04e-c75661983984", "expectedRevision": 15 }`. Client sinh UUID mới theo thao tác và dùng revision hiện tại. Trên Development, `InstallationSimulation__Enabled=true` mặc định cho mọi ID lắp mới MF01 thông thường. KTV được phân công cần đang lắp đặt và đủ thiết bị đã cấp. Đặt false để tắt. Khi chưa lưu đấu nối hoặc cấu hình nào, Development bật InstallationSimulation__Enabled cho phép dùng thiết bị đã cấp phát để lập báo cáo mẫu. Khi đã có đấu nối hoặc cấu hình, chỉ dùng mẫu theo cấu hình đã lắp. Cần hoàn thiện cấu hình nếu còn thiếu. Tắt Enabled để ngừng tạo và sử dụng mẫu. TestServer dùng cấu hình fixture riêng. GET field-work trả canCreateSample và sampleBasis, samplePreviewId, inventorySample. Quyền được kiểm tra lại khi ghi. Ngoài phạm vi trả 403, sai revision hoặc cấu hình không đủ trả 409.


Cả hai loại mẫu đều cần InstallationSimulation__AcceptanceEnabled=true để nghiệm thu và tạo liên kết PayOS. Mẫu từ kho còn bắt buộc InstallationSimulation__JobId và InstallationSimulation__PaymentJobId cùng khớp công việc. Mẫu theo cấu hình cũng phải khớp cả hai nếu đã khai báo một trong hai mã.

Trả InstallationTestView có state Simulated. Lượt lưu trong installation_test_attempts của database đang cấu hình. Lặp executionId trả lại kết quả cũ. Cùng chuyến và phạm vi còn hiệu lực dùng lại lượt mẫu. Khi mô phỏng từ kho, snapshot.sampleDevices chứa sê-ri và dòng cấp phát, configurations rỗng, gatewayId và configurationId bằng 0, setupId và channelId âm chỉ có nghĩa trong lượt mẫu. Đọc results theo target.zoneId và target.serial. receivedSensors đếm biên nhận thật nên bằng 0. Không có mốc bay. Trả 409 nếu thiếu thiết bị, có phiên mặt đất đang chạy hoặc đã kiểm thử bay thật trong chuyến. Không phát lệnh bay, sửa ACK, ghi SensorReadings hoặc thay đổi phiên IoT. Endpoint /tests/mock của PaidBrowser vẫn chỉ dành cho fixture độc lập.

Với lượt mẫu, snapshot.channels chứa gatewayName, deviceName và unit. Đối chiếu configurationId và serialId với snapshot.configurations để hiển thị đúng Zone, Gateway, serial và signalPin. Dùng results[].target.measurements[].channelId để tìm value và measuredAt trong observations. GET /api/installation-jobs/{jobId}/field-work/tests đọc lại cùng kết quả sau khi tải trang. Lượt cũ thiếu gatewayName có thể dùng nodeCode để nhận diện.

#### Nghiệm thu mẫu có thanh toán thật

GET /api/installation-acceptances/{jobId} trả sampleBasis và canAcceptSample. Chỉ hiển thị xác nhận mẫu khi canDecide và canAcceptSample đúng. POST /api/installation-acceptances/{jobId}/decision giữ roundId, reportRevision, agree, note và các trường phản ánh. Riêng agree=true cho báo cáo mẫu yêu cầu thêm acknowledgeSamplePayment=true. Thiếu xác nhận trả 400. Chỉ đúng chủ trại mới được quyết định. Ngoài phạm vi trả 403. Sai phiên bản hoặc chưa bật InstallationSimulation__AcceptanceEnabled=true trên Development trả 409. Không yêu cầu cờ này với báo cáo thật hoặc phản ánh.

GET /api/electronic-rentals/{id} trả sampleBasis để cảnh báo. Sau khi nghiệm thu thành công và còn tiền thuê phải trả, hệ thống tự tạo liên kết PayOS. Admin cấp lại qua POST /api/electronic-rentals/{id}/checkout khi canCheckout=true sau lỗi hoặc hết hạn. Trên Development, chi tiết cọc và gia hạn trả manualCheckoutOnly=true. Admin tạo đơn cọc bằng POST /api/consultations/{id}/proposals/{proposalId}/deposit-payment, gia hạn dùng nút tạo liên kết riêng. Không có endpoint giả thanh toán. Không thay đổi webhook, đối soát hay điều kiện kích hoạt. Link PayOS đã tạo có thể thu tiền thật dù sau đó tắt cờ. TestServer dùng TestFixture:SimulationJobId và TestFixture:SimulationPaymentJobId riêng với provider giả lập.

## Tái cấp phát bộ thu

- POST /api/rental-retrievals/{id}/items/{item}/approve-redeployment dành cho Admin. Body mẫu {"revision":3,"note":"Đã kiểm tra cặp thiết bị"}. Dùng revision của hồ sơ đang xem. Thành công trả 204, gửi lại cùng mục đã duyệt không ghi thêm lịch sử. Khi gặp 409, tải lại và kiểm tra ràng buộc trước khi duyệt. Chi tiết từng mục có canApproveRedeployment và redeploymentApprovedAt.
- GET /api/device/gateways/{gatewayId}/installation-setup-targets dùng khóa Pi hiện tại. Khi cấp lại với cùng Pi, previousEnrollment chứa sensorNodeCode, sensorNodeId, farmId và zoneId của lần lắp đã thu hồi. Chỉ Pi quản lý cũ trong phạm vi lắp đặt hợp lệ nhận thông tin này. Trường vắng hoặc null với thiết bị mới. Không dùng dữ liệu này làm quyền đọc cảm biến.
- Trạng thái thiết lập có kiểm tra redeployment khi dùng lại Pi và wirelessTransfer khi đổi Pi, với WAITING hoặc SUCCESS. Đổi Pi chặn đọc bootstrap cài đặt thủ công. Target của Pi mới có requiresWirelessTransfer=true, không trả định danh hoặc khóa cũ. ACK cấu hình mới không phải kết quả đo.

## Ghép nối Pi lần đầu

Các API quản trị yêu cầu ManageDevices, phản hồi không lưu cache. Dùng giao diện HTTPS hoặc localhost.

- GET /api/gateways/pairings trả danh sách phiên mở chưa hết hạn. Trạng thái PREPARED, PENDING, OFFLINE hoặc APPROVED, kèm số sê-ri, lần liên lạc và hạn.
- POST /api/gateways/{gatewayId}/pairings nhận gatewayCode, serialNumber. Phản hồi duy nhất chứa pairingId, ticket, expiresAt. Chỉ giao vé cho người chuẩn bị Pi. Không ghi log hoặc lưu vào bộ nhớ trình duyệt.
- POST /api/gateways/{gatewayId}/pairings/{id}/approve nhận gatewayCode, serialNumber, boardSerial. DELETE /api/gateways/{gatewayId}/pairings/{id} hủy phiên còn mở. Cả hai trả 204 khi thành công.
- POST /api/device/pi-pairings/{id}/poll chỉ qua HTTPS. Pi gửi boardSerial (16 ký tự hex thường), proof (64 ký tự hex thường ngẫu nhiên do Pi giữ), ticket khi nhận diện lần đầu bằng tệp. Pi được duyệt qua Auto Discovery gửi proof của chính khóa đã thông báo, không gửi ticket. Không dùng JWT người dùng. Phản hồi trong data gồm status, gatewayId, gatewayCode. PENDING chưa cấp khóa. DELIVER kèm apiKey chỉ trả về Pi sau khi duyệt. Gửi lại cùng proof để nhận lại cùng khóa nếu mất phản hồi. Pi lưu bền vững rồi gửi thêm receivedKey trong body để kích hoạt. PAIRED không gửi lại khóa. Nếu mất xác nhận cuối, gửi lại receivedKey của chính khóa đang hoạt động để kiểm tra.
- HTTP 403 khi quyền hoặc bằng chứng không hợp lệ, 409 khi có xung đột định danh hay khóa, 429 khi vượt giới hạn. Không ghi body hay thông tin xác thực vào proxy, telemetry hoặc log. Sau khi ghép nối tiếp tục dùng X-Gateway-Code và X-Api-Key cho các API thiết bị.

**TESTED** GatewayCredentialTests dùng PostgreSQL tạm kiểm tra phân quyền, hết hạn, hủy, thay đổi thủ công, giao lại sau mất ACK và heartbeat. gateway-types.spec.js kiểm tra đăng ký, tải tệp và hủy với Backend thử nghiệm. **UNVERIFIED** ghép nối xuyên suốt trên bo Pi thật.

### Auto Discovery trên image chung

Các đường dẫn thiết bị chỉ nhận HTTPS, giới hạn theo IP. Phản hồi nằm trong data. Không đưa khóa riêng, proof, pattern hay nội dung ghép nối vào log. Các thao tác quản trị vẫn yêu cầu ManageDevices và không lưu cache.

- POST \`/api/device/pi-discovery/challenge\` nhận publicKey dạng SPKI P-256 DER Base64. Trả challenge ngẫu nhiên 64 ký tự hex hoa, dùng một lần trong 45 giây. Fingerprint là SHA-256 của SPKI DER, hex hoa.
- POST \`/api/device/pi-discovery/announce\` nhận publicKey, challenge, boardSerial, model, proofHash, canBlink, shown và signature. Pi giữ proof ngẫu nhiên 32 byte dạng 64 ký tự hex thường. proofHash là SHA-256 của chuỗi ASCII đó, hex hoa. Chữ ký ECDSA P-256 SHA-256 dạng DER Base64 trên chuỗi ASCII gồm các dòng \`SmartFarm-Pi-v1\`, challenge, boardSerial, model, proofHash, canBlink (1 hoặc 0), shown (UUID chữ thường có gạch nối hoặc chuỗi rỗng). Nối bằng LF. Không thêm LF sau trường cuối. Trả WAITING, IDENTIFY kèm verificationId và pattern cho Pi, hoặc APPROVED kèm pairingId, gatewayId, gatewayCode để tiếp tục đường poll đã có. Sau khi nháy đủ, Pi ký lại với shown bằng verificationId.
- GET \`/api/gateways/discoveries\` trả các Pi đã ký trong 60 giây gần nhất, chưa gắn phiên ghép còn hiệu lực hoặc khóa đã cấp. Chỉ Admin yêu cầu nhận diện thấy verificationId, targetId, shown và verifyUntil của lượt đó. Không trả pattern hay proofHash.
- POST \`/api/gateways/{gatewayId}/discoveries/{fingerprint}/identify\` nhận gatewayCode và serialNumber kho, yêu cầu Pi nháy bốn nhóm trong 120 giây. POST cùng đường dẫn kết thúc bằng \`/confirm\` thay cho \`/identify\` nhận thêm boardSerial, verificationId, pattern (chuỗi bốn chữ số 1–4). Cả hai trả 204. Sai số lần nháy trả 409 và hủy mã. Sau khi duyệt, chỉ Pi chứng minh được proof mới nhận khóa. Khi ghép lần đầu và LED không khả dụng, dùng vé dự phòng.

Web dùng verifyUntil để đếm ngược ACT và expiresAt để nhận biết phiên ghép hết hạn. Sau 409 do sai mã, thao tác Nhận diện lại gọi identify cho đúng bo. Khi mất phản hồi, Thử lại chỉ tải lại danh sách discoveries, pairings và trạng thái credential của bộ thu đã chọn. HTTP 204 của confirm chưa phải xác nhận Pi đã lưu khóa. Không thay đổi DTO hoặc quyền truy cập.

**TESTED** GatewayCredentialTests dùng PostgreSQL tạm kiểm tra chữ ký, phát lại, quyền, mã sai, xác nhận và giao khóa. **UNVERIFIED** đèn ACT, mạng và ghép xuyên suốt trên Pi thật.

### Ghép lại Raspberry Pi

Cùng quyền ManageDevices và các đường dẫn Auto Discovery. Không thay đổi giao thức Pi.

1. GET `/api/gateways/discoveries` trả thêm `boundGatewayId` khi đã biết Gateway từng ghép với bo và `rePair` cho lượt nhận diện của Admin hiện tại. Sau khi cài lại, Pi dùng fingerprint mới. Fingerprint đã nhận khóa không được dùng lại.
2. POST `/api/gateways/{gatewayId}/discoveries/{fingerprint}/identify` gửi `gatewayCode`, `serialNumber`, `rePair: true`. POST cùng đường dẫn kết thúc bằng `/confirm` gửi lại ba trường này cùng `boardSerial`, `verificationId` và `pattern` do Admin quan sát. Trả 204. Bỏ qua trường rePair hoặc gửi false chỉ phù hợp với ghép lần đầu. Vé tệp không dùng để thay khóa.
3. GET `/api/gateways/pairings` trả thêm `rePair` cho phiên đang mở. Có thể DELETE phiên trước khi Pi xác nhận. Quyền sai trả 403. Trạng thái khóa, bo hoặc phiên không phù hợp trả 409. Nếu xác thực phiên thiết bị thất bại hoặc phiên đã hủy, Pi không nhận được khóa.
4. POST `/api/device/pi-pairings/{id}/poll` tiếp tục dùng proof và receivedKey qua HTTPS. DELIVER chỉ trả khóa dự kiến cho Pi. PAIRED xác nhận giao dịch đã hoàn tất. Không chuyển khóa cho trình duyệt. Các yêu cầu lặp với khóa đã lưu không tạo khóa thứ hai.

## MF01 – Ghép ESP8266 mới qua Pi

Hai endpoint POST dùng ApiResponse, NoStore, thân JSON tối đa 1024 byte. SessionId là mã ngẫu nhiên 32 ký tự hex. Phiên nằm trong bộ nhớ **một tiến trình** Backend và hết hạn sau bốn phút. Khởi động lại làm mất phiên. Mọi bước sau start trừ poll gửi sessionId. Khi đã chọn, Pi gửi chip trong mọi bước trừ poll. Không gửi khóa hoặc mật khẩu vào các endpoint này.

- `/api/installation-jobs/{jobId}/device-setup/{serialId}/wireless` dùng OperationalUser và kiểm tra KTV được phân công theo job, serial kho, Farm, Zone, registration và cấu hình. `{"action":"start"}` tạo hoặc nối lại phiên. Pi phải poll trong 45 giây qua. `status` đọc trạng thái. `select` gửi chip trong danh sách tìm thấy. `confirm` gửi chip và pattern bảy chữ số 1–5 vừa so sánh trên ESP. `cancel` được phép trước khi cấp quyền truyền.
- `/api/device/gateways/{gatewayId}/wireless-setup` dùng xác thực gateway chính xác. `poll` trả IDLE hoặc trạng thái kèm target theo InstallationBootstrapTarget. `found` nhận candidates gồm 1–16 Chip ID khác nhau, sáu ký tự hex viết hoa. `compare` gửi pattern. Sau xác nhận vật lý, `authorize` đối chiếu lại KTV, managed targets, serial, version, hash và trạng thái hiện hành trước khi cấp DELIVER một lần. `saved` chỉ gửi khi Pi đã kiểm chứng biên nhận. `fail` dùng mã lỗi giới hạn, không chứa payload.
- Trình tự SCANNING → FOUND → CONNECTING → COMPARE → BUTTON → DELIVER → SAVED. Có thể kết thúc bằng FAILED, CANCELLED hoặc hết hạn. Sai phạm vi bị từ chối. Phiên hết hạn, sai bước hoặc đã đổi cấu hình trả xung đột. UNKNOWN_SAVE yêu cầu đối soát. SAVED không cập nhật đăng ký, ACK cấu hình, dữ liệu đo, nghiệm thu hay quyền vận hành.

Khi requiresWirelessTransfer=true, authorize bắt buộc gửi thêm linkSalt và boardProof (64 ký tự hex thường mỗi trường). Backend xác minh mã phiên, chip, phiên trao đổi, định danh cũ và chứng minh từ board. Chỉ phản hồi DELIVER cho Pi xác thực mới có transferPermit gắn đủ định danh, Wi-Fi và khóa đích. Không trả giấy phép qua status hoặc poll. Mã lỗi TRANSFER yêu cầu đối soát. Hồ sơ mã hóa cũ chỉ phục vụ xác minh nội bộ cho lần thu hồi đã duyệt. Giữ hạn 24 giờ cho đọc bootstrap và cho cấu hình đích. Không ghi log các trường chứng minh hoặc giấy phép.

Endpoint bootstrap và quy trình tái cấp phát cũ vẫn hoạt động riêng. Khi mở rộng nhiều instance cần điều phối phiên chung cho cả web và Pi trước khi bật tính năng.

## Xem ESP8266 theo Raspberry Pi

- `GET /api/gateways/{uavGatewayId}/sensor-gateways/esp8266` yêu cầu `ManageDevices` như danh sách đăng ký hiện có. Phản hồi `no-store`. Mặc định chỉ trả các đăng ký chưa thu hồi của Pi được chọn. Thêm `?history=true` để chỉ lấy những lượt đã thu hồi, mới nhất trước.
- Mỗi dòng trong `data` có `id` đăng ký, `uavGatewayId`, `sensorGatewayId`, `sensorGatewayCode`, `sensorGatewayName`, `serialNumber`, `sensorNodeId`, `sensorNodeCode`, `farmName`, `zoneName`, `registeredAt`, `revokedAt`, `status`, `lastSeenAt`, `chipId`, `firmwareVersion`, `lastDataAt`, `lastGroundTestAt`, `sensors` (serial, driver, pin). Trường chưa ghi nhận có thể null. Không trả bí mật, IP hay cấu hình gốc.
- `POST /api/device/gateways/{gatewayId}/sensor-presence` dùng xác thực thiết bị của chính Pi. Body là mảng 1–20 quan sát khác nhau theo `sensorGatewayId`, tối đa 12 KiB. Mỗi phần tử gồm `sensorGatewayId`, `deviceCode` của nút, `farmId`, `zoneId`, `firmwareVersion`, `chipId` tùy chọn (6 ký tự hex in hoa), `seenAt` UTC trong khoảng từ 45 giây trước đến 5 giây sau giờ máy chủ.
- `data` trả số đăng ký thực sự cập nhật. Bỏ qua mẫu trùng, cũ, sai phạm vi, khác Chip ID đã biết hoặc đã thu hồi. Thiếu xác thực bị từ chối, sai Pi bị cấm, lô sai định dạng hoặc quá hạn bị từ chối. Endpoint không thay đổi heartbeat, ACK, quyền thu mẫu hay trạng thái nghiệm thu.

## MF01 — Xác nhận ESP8266 qua Raspberry Pi khi kiểm thử bay

GET device-setup bổ sung checks[].code = piManagedEsp (WAITING hoặc SUCCESS) cho ESP8266 do Pi quản lý. Nếu đã lưu đấu nối trong bản nháp nhưng thiếu SetupSensors, setupPending yêu cầu kiểm tra driver và lưu lại. piCredential vẫn báo riêng khóa Pi. installationTest chỉ báo SUCCESS cho kết quả Synchronized hiện hành, đủ số đo đạt. Không thay đổi trường ACK trực tiếp hoặc định dạng sự kiện.

### BE-01 — Rental version links

The nullable links on RentalDeposit and RentalTermsVersion are internal persistence fields.
GET /api/electronic-rentals/terms and the version detail keep their existing response shape.
This migration adds no Word import endpoint.

### BE-02 and BE-03 — Word template and import preview

Both operations require an active FarmAdministrator.

- `GET /api/electronic-rentals/terms/import/template` returns `Mau_hop_dong_SmartFarm.docx` as an attachment generated in memory from the latest terms and deposit policy.
- `POST /api/electronic-rentals/terms/import/preview` takes one multipart/form-data part named `file` with a .docx file of at most 2 MiB. No tenant or version input is needed.

The JSON success envelope contains these fields under `data`.

| Field | Meaning |
| --- | --- |
| `content` | `company`, `address`, `taxId`, `representative`, `contact`, `rateBps` (3000 means 30%), complete `terms` and detected `nonPaymentForfeiture` |
| `articleCount` | Number of validated articles |
| `changedFields` | Names of changed business fields in content, excluding the derived forfeiture flag |
| `hasChanges` | False for an empty change list, including legacy version label changes alone |
| `sourceSha256` | Lowercase hexadecimal SHA-256 of the exact uploaded bytes |
| `currentTermsVersionId`, `currentDepositPolicyVersionId` | Independent database versions read in one statement for comparison |

Invalid documents and lost forfeiture recognition return 400 with a message. Authentication and role failures return 401 and 403. A missing deposit policy returns 409. Transport limits can reject oversized requests with 413. Neither endpoint stores the document or publishes a version. Publication uses the separate confirmation request below.

### BE-04 — Publish the reviewed Word template

`POST /api/electronic-rentals/terms/import/publish` requires an active FarmAdministrator and multipart/form-data.

| Field | Value |
| --- | --- |
| `file` | One original .docx from preview, up to 2 MiB |
| `sourceSha256` | SHA-256 returned by preview |
| `expectedTermsVersionId` | Preview currentTermsVersionId |
| `expectedDepositPolicyVersionId` | Preview currentDepositPolicyVersionId |
| `changeReason` | Required only when the parsed rate changes, 1 to 500 characters after trimming |

The server parses the bytes again and compares the file digest and both database versions. The digest is a consistency check. The server retains no file or preview session and independently validates the business content. The 200 response has `data.published`, `data.termsVersionId` and `data.depositPolicyVersionId`. An unchanged template returns false and the current IDs. A changed template returns true and the committed IDs.

Invalid input returns 400. Missing authentication returns 401 and insufficient privileges return 403. A different digest, stale version or missing deposit policy returns 409. Resolve missing configuration or repeat preview before retrying. A database write failure rolls back both inserts. This endpoint needs the BE-01 schema. It does not issue customer documents or modify established deposits.

### BE-05 — Rental PDF source

For an Admin reviewing an unsigned rental without an active document, the list and detail return `pinnedTermsVersionId` from the verified deposit linkage. Load the supplier via `GET /api/electronic-rentals/terms/{version}`. Missing or inconsistent linkage disables publication and returns 409 on a publication attempt. Existing documents retain their original terms IDs.

### BE-06 — Template bootstrap and rate history

`GET /api/electronic-rentals/terms`, `/terms/history` and `/terms/{version}` return nullable `rateBps` from each version's own linked policy. Missing verification must be displayed as unknown. The current terms endpoint returns null until the first publication.

With an existing policy and no terms, the Word download uses the bundled agreement and labelled company fields to replace. Preview rejects unreplaced fields and returns `currentTermsVersionId = 0` only when no terms exist. Supply that value explicitly to publish. An intervening first publication makes it stale. No placeholder record is inserted.

## RS-01 · Lịch công tác MF01 trước khi xuất phát

Dùng token người dùng nghiệp vụ. Đường dẫn gốc `/api/mf01/schedules`. `kind` nhận `survey` (id tư vấn), `installation` (id công việc), `retrieval` (id hồ sơ thu hồi). ID không phải số revision, mã chuyến hoặc mã hợp đồng. AE/KTV chỉ xem lịch của mình theo vai trò. Admin xem tất cả và điều phối. FarmOwner không được thao tác.

| Phương thức và đường dẫn tương đối | Nội dung | Kết quả |
|---|---|---|
| GET / | Query tùy chọn kind, id, condition, needsAction, page từ 1, pageSize từ 1 đến 100, mặc định 25 | 200 với data gồm serverNow, total sau lọc, page, pageSize, counts theo tình trạng chính, needsActionCount, items. Đếm theo phạm vi quyền và kind/id trước khi lọc tình trạng, phân trang. |
| GET /{kind}/{id}/history | before là ID sự kiện loại trừ, bỏ trống để lấy mới nhất | 200, data là tối đa 50 sự kiện giảm theo id. Truy vấn tiếp bằng id cuối. Lịch sử nghiệp vụ cũ vẫn ở API chi tiết tương ứng. |
| POST /{kind}/{id}/request | Admin gửi expectedRevision, expectedEventId, note bắt buộc | 204. Yêu cầu liên hệ, giữ lịch cũ. |
| POST /{kind}/{id}/preview | AE/KTV gửi kết quả AGREED và giờ mới | 200. Trả kế hoạch dự kiến, không giữ chỗ hoặc tăng phiên bản trong DB. |
| POST /{kind}/{id}/confirm | AE/KTV gửi lại phiên bản đầu vào đã dùng khi xem trước và kết quả liên hệ | 200. AGREED trả kế hoạch đã lưu. DECLINED trả data null, báo Admin. |
| POST /retrieval/{id}/reassign | Admin gửi expectedRevision, technicianId, note | 204. Chuyển trực tiếp khi còn đủ thời gian. |

Ví dụ hai nội dung xác nhận độc lập

```json
{"expectedRevision":3,"expectedEventId":27,"outcome":"AGREED","appointmentAt":"2027-01-12T09:00:00+07:00","note":"Khách xác nhận qua điện thoại"}
```

```json
{"expectedRevision":3,"expectedEventId":27,"outcome":"DECLINED","note":"Khách chỉ có mặt vào giờ cũ"}
```

Lấy expectedRevision từ scheduleRevision, expectedEventId từ eventId của dòng hiện hành (0 nếu chưa có thao tác). Cảnh báo worker không đổi token thao tác. Chỉ dùng ngày giờ có múi giờ. Ghi chú tối đa 1000 ký tự. Không gửi appointmentAt khi từ chối. Không gửi giá, địa chỉ, serial hay trạng thái thanh toán. Kế hoạch trả revision, workStartAt, expectedDepartureAt, appointmentAt, expectedCompletionAt, expectedReturnAt.

Dòng lịch có kind, id, tripId, employeeId, pendingEmployeeId, responsibleId, scheduleRevision, eventId, scheduledAt, workStartAt, expectedDepartureAt, expectedReturnAt, source, scheduleCondition, scheduleWarnings, schedulePriority, requiresScheduleAction, nextActor, allowedActions, blockedReasons, canDepart, canReschedule, canReassign. EmployeeId bằng 0 nếu tư vấn đang thiếu người. Lịch sử lưu actorId, employeeId, previousEmployeeId, responsibleId khi chuyển trách nhiệm, action, previousAt, appointmentAt, at, note, source và revision.

1. Thứ tự tăng dần của schedulePriority là AFFECTED, OVERDUE, WAITING_RESCHEDULE, PENDING_REVIEW, AT_RISK, RESCHEDULED, rồi lịch thường (condition null). Cùng ưu tiên sắp theo scheduledAt, kind, id. Năm nhóm đầu cần xử lý. PENDING_REVIEW dành cho đề xuất thực sự chờ duyệt.
2. Giữ cảnh báo phụ CUSTOMER_DECLINED và ADMIN_REASSIGN kể cả khi lịch đã quá giờ. PREVIOUS_TRIP_OPEN báo chuyến đang đi chưa có bằng chứng ảnh hưởng ngày hẹn. AWAITING_ACCEPTANCE chỉ người đang chờ nhận. Hiển thị nextActor theo ADMIN, AE hoặc TECHNICIAN.
3. Chỉ hiện thao tác có trong allowedActions. DEPART, RESCHEDULE, REASSIGN dùng kèm cờ tương ứng. REQUEST_RESCHEDULE dành cho Admin. REVIEW và RESPOND đưa về luồng duyệt hoặc tiếp nhận hiện hữu. Đọc lại chi tiết trước khi xuất phát, nhất là điều kiện kho, hạn thuê, phạm vi thu hồi và khóa công tác. Lệnh ghi kiểm tra lại dưới khóa. Không tự mở nút theo đồng hồ trình duyệt.
4. Tải lại danh sách, lịch sử và chi tiết sau lệnh thành công, khi đổi người, nhận thông báo hoặc sang mốc thời gian. HTTP 400 khi sai dữ liệu, 401 khi thiếu xác thực, 403 khi mất quyền, 404 khi thiếu tài nguyên, 409 khi xung đột phiên bản, trùng lịch hoặc không đủ điều kiện, 422 cho quy tắc nghiệp vụ của luồng gốc. Với 409 tải lại rồi xem trước lại. Không tự gửi lại lệnh ghi sau lỗi mạng.

**Tái sử dụng phân công.** POST `/api/consultations/{id}/assign` giữ engineerId, expectedEngineerId, expectedAssignmentId khi thay lời mời, replacementReason và bổ sung expectedScheduleRevision, expectedEventId. POST `/api/installation-jobs/{id}/assignment` giữ technicianId, scheduledAt, note, expectedRevision, trip. Khi chuyển KTV giữ lịch khả thi. Sau giờ chuẩn bị chỉ truyền customerAgreedToNewTime=true kèm lịch mới nếu đã có xác nhận thực tế của khách. Không tự suy diễn từ việc từ chối. Cả hai luồng tiếp nhận vẫn dùng POST `assignment-response` dưới tài nguyên gốc. Xuất phát qua site-visit, field-work/trip/depart hoặc rental-retrievals/{id}/actions/depart hiện hành. Không tạo link PayOS khi chỉ đổi giờ.

## RS-01.2 · Hợp đồng API cho RS-02

Phần này thay thế các mô tả RS-01 khác với quy tắc dưới đây. Giữ nguyên endpoint và payload cũ khi không dùng trường mới.

1. GET `/api/mf01/schedules` trả bảng lịch trước khi đi. GET `/api/mf01/schedules/{kind}/{id}` trả một bản ghi cùng cấu trúc với từng phần tử của `items`. Lịch đã rời phạm vi trả 404, vai trò không hợp lệ trả 403. GET danh sách và chi tiết `/api/consultations`, `/api/installation-jobs`, `/api/rental-retrievals` (mảng trips) và GET `/api/consultations/{id}/site-visit` có thêm `schedule` tùy chọn. Trống khi không có kế hoạch MF01 chưa đi trong phạm vi người đọc. Sau lệnh ghi hãy đọc lại. Không thay đổi trạng thái nghiệp vụ chính.
2. Dùng `condition` cho tình trạng chính, `needsAction=true` cho việc người đăng nhập cần xử lý. `counts` và `needsActionCount` áp dụng quyền, kind, id trước các bộ lọc trên và phân trang. Cảnh báo phụ không cộng thêm lần nữa. Admin nhận việc bị ảnh hưởng, khách từ chối, cần thay người hoặc duyệt cũ. Nhân viên nhận lời mời và việc có thể xử lý của mình. Xem `requiresScheduleAction`, `allowedActions`, `blockedReasons`, `nextActor`, `canDepart`, `canReschedule`, `canReassign`. Hai hướng xử lý có thể cùng tồn tại trên hai tài khoản. Không suy quyền từ màu.
3. Dùng `scheduleCondition` và `scheduleWarnings`. Thứ tự ưu tiên giảm dần như bảng sau. PENDING_REVIEW cũ chỉ cho hồ sơ chờ duyệt thực sự, sau WAITING_RESCHEDULE và trước AT_RISK. Không có nhãn khi lịch bình thường.

| Mã | Nhãn | Chữ | Nền |
|---|---|---|---|
| AFFECTED | Lịch bị ảnh hưởng | #B42318 | #FDECE9 |
| OVERDUE | Quá giờ hẹn | #B45309 | #FFF3DB |
| WAITING_RESCHEDULE | Chờ hẹn lại | #B45309 | #FFF3DB |
| AT_RISK | Trễ giờ xuất phát | #B45309 | #FFF3DB |
| RESCHEDULED | Đã chốt lịch mới | #166534 | #E8F4ED |

4. Các mốc ISO 8601 gồm serverNow, workStartAt, expectedDepartureAt, scheduledAt, expectedReturnAt, acceptanceDeadlineAt nếu có và nextRefreshAt. Dùng mốc máy chủ để đếm. lateMinutes và overdueMinutes là số phút tròn đang trễ tương ứng, có thể bằng 0, không áp dụng thì null. Cập nhật ở mốc sớm nhất trong các bản ghi, sau lệnh ghi, khi nhận thông báo hoặc quay lại màn hình. Khi bảng trống vẫn tải lại định kỳ. Không hiển thị trị tuyệt đối của thời gian quá hạn như thời gian còn lại.
5. POST preview và confirm dùng cùng expectedRevision = scheduleRevision và expectedEventId = eventId tại lần đọc. Không lấy revision dự kiến trong preview làm đầu vào confirm. Worker ghi cảnh báo không đổi eventId nghiệp vụ. Với AGREED có thể thêm `remainingPreparationMinutes` nguyên từ 0 đến định mức khi giờ cũ và mới cùng ngày Việt Nam hiện tại. 0 là xác nhận đã xong, bỏ trống tính đủ. Đổi ngày phải bỏ trường này. DECLINED chỉ kèm lý do note. Ví dụ khi nhân viên đã chuẩn bị xong

```json
{"expectedRevision":3,"expectedEventId":27,"outcome":"AGREED","appointmentAt":"2027-01-08T11:00:00+07:00","remainingPreparationMinutes":0}
```

6. Khi AFFECTED và còn kịp, Admin dùng endpoint phân công RS-01. Có thể thêm `replacementPreparationMinutes` cho riêng người thay thế cùng giờ hẹn. Ghi căn cứ trong replacementReason của AE hoặc note của KTV. Giữ tổng ghi chú gồm tiền tố hệ thống trong 1000 ký tự. Nếu `requiresReplacementPlan=true` thì kế hoạch đủ định mức đã quá muộn. Khi đổi KTV lắp đặt giữ scheduledAt và có thể bỏ trip để dùng tuyến đã lưu. Khi đổi AE gửi expectedScheduleRevision và expectedEventId cùng định danh phân công cũ. Lắp đặt và thu hồi dùng expectedRevision. Quyền mở thao tác không bảo đảm mọi ứng viên đều hợp lệ. Máy chủ kiểm tra lại người, lịch, thời gian, phạm vi, kho và phiên bản khi ghi.
7. HTTP 409 yêu cầu tải lại lịch, hồ sơ và lịch sử cần thiết. Bỏ preview và không tự gửi lại. Nếu vẫn muốn đổi, kiểm tra lại lịch và xác nhận với dữ liệu mới. 403/404 cần đóng thao tác đã mất quyền hoặc không còn lịch trước khi đi. Lịch sử schedules cho nhân viên chỉ gồm sự kiện thuộc mình, ẩn định danh người khác và ghi chú của người khác.

### MF01-UC-032 · Tích hợp giao diện

FE dùng hợp đồng RS-01.2 ở trên. Lọc qua GET `/api/mf01/schedules` theo kind, condition, needsAction, page và pageSize. Lấy mốc làm mới theo chênh lệch nextRefreshAt và serverNow. Khi cửa sổ hoạt động lại hoặc số thông báo chưa đọc tăng, đọc lại trong phạm vi hiện hành. POST `/api/mf01/schedules/{kind}/{id}/request` chỉ khi có REQUEST_RESCHEDULE, gửi expectedRevision, expectedEventId và note. Thay đổi nội dung xem trước yêu cầu xem lại trước khi xác nhận. Không có thay đổi schema hoặc endpoint ở RS-02.
