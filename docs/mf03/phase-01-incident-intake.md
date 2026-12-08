# Phase 1 · FarmOwner báo và theo dõi sự cố

[Kế hoạch tổng và thứ tự triển khai](../MF03_IMPLEMENTATION_PLAN.md)

**Đầu ra.** Chủ vườn có thể báo triệu chứng theo Farm/Zone ngay khi chưa biết serial, hoặc chọn đúng thiết bị thuê. Admin đọc được hồ sơ và ảnh đã gửi.

**Điều kiện bắt đầu.** Có tài khoản Owner còn quyền Farm, quyền báo sự cố hiện hành và kết quả baseline. Chuẩn bị hai Owner ở hai Farm, một thiết bị cấp Farm, một thiết bị cấp Zone và một Mission của Owner.

## Điểm vào trong mã nguồn

- FE `src/pages/app/DeviceIncidentsPage.jsx`, `src/pages/app/MissionDetailPage.jsx`, `src/pages/app/FarmsPage.jsx`, `src/pages/app/ElectronicRentals.jsx`, `src/services/api/resources.js`, `src/components/app/ConsultationDraftGuard.jsx`.
- BE `src/FarmMonitoring.Application/Features/Maintenance/Services/DeviceIncidentService.cs`, `src/FarmMonitoring.Infrastructure/Repositories/Maintenance/DeviceIncidentRepository.cs`, `ReportableRentalEquipment.cs` cùng thư mục, `src/FarmMonitoring.Infrastructure/Repositories/Notifications/WorkflowNotifications.cs`.
- API gốc nhận `rentalContractId + stockSerialId`, `rentalDeviceAssignmentId` hoặc `farmId`. `zoneId` hiện gắn với kiểm tra thiết bị điện tử. `reportedZoneId` bên dưới là trường mới, cho biết nơi người báo quan sát được triệu chứng.

## Task theo thứ tự thực hiện

<a id="mf03-02"></a>

### MF03-02 · Cho báo theo Farm khi chưa biết serial

| Loại | Ưu tiên | Trạng thái | Phụ thuộc | Ước lượng |
|---|---|---|---|---|
| FE | P0 | Done | 01 | 2–3 giờ |

**Vị trí và dữ liệu.** `DeviceIncidentsPage.jsx`, `listAll` từ `src/services/api/resources.js`; dùng POST `/api/device-incidents` hiện có.

**Các bước**

1. Thêm lựa chọn “Chưa xác định thiết bị”. Chỉ tải danh sách Farm thuộc quyền khi chọn cách này. Khi mở từ Mission, kiểm Farm của Mission.
2. Với báo theo Farm, gửi `farmId`, mô tả, ảnh và `missionId` nếu hợp lệ. Với thiết bị đã biết, giữ cặp ID hiện hành và danh mục hợp đồng đã phân trang.

**Nghiệm thu.** Không có hợp đồng vẫn báo theo Farm được. Thông báo có mã hồ sơ; Admin mở được sự cố `OPEN`.

**Kiểm thử hoặc bằng chứng.** Mở rộng `tests/device-incidents.test.jsx`; kiểm nhánh Farm rỗng, hợp đồng rỗng và chọn lại thiết bị. Review Edge ba kích thước.

**Kết quả 08/12/2026 · IMPLEMENTED / TESTED**

- **Vitest, API fixture.** 17 ca sự cố và 15 ca hồi quy Service Job, phương án và báo cáo đạt 32/32. Đã kiểm tải nhiều trang Farm khi cần, bỏ Farm ngừng hoạt động, liên kết Mission hợp lệ, Mission sai hoặc mất quyền, giữ ảnh và mô tả khi đổi nguồn. Payload của thiết bị giấy và điện tử giữ đúng định danh. Mission trong bước này được kiểm ở mức component.
- **Edge, API thật trên PostgreSQL tạm.** `e2e/farm-incident.spec.js` đạt 1/1 trên bản build. FarmOwner không có hợp đồng đã gửi ở 1440, 768 và 390 px. Mỗi lần POST trả 201, mã trả về khớp với hồ sơ `OPEN` Admin mở từ danh sách. Đã kiểm gửi có ảnh và không có ảnh, mô tả chỉ có khoảng trắng, Farm rỗng, mất quyền sau khi chọn Farm, khóa gửi, giữ mô tả và quay lại danh sách bằng Back. Lỗi danh mục 503 và thời gian chờ phản hồi được mô phỏng trên trình duyệt; nút “Thử lại” gọi lại API thật.
- **Review giao diện.** Đã chuyển mã hồ sơ về sát nút gửi, dùng kiểu nút chính SmartFarm và kiểm lại trên Edge. Bảy ảnh lượt cuối ở `.local/mf03-02-runner/evidence/`, gồm `owner-receipt-390.png`. Ảnh trước khi sửa ở `.local/mf03-02-runner/before-owner-390.png`.
- **Tái hiện.** Dùng harness Backend `scripts/Test-Postgres.ps1 -BrowserTests -BrowserSpec farm-incident.spec.js -Configuration Release` với `E2E_BUILD_PREVIEW=1`. Trên checkout lồng này, bản chạy trong `.local/mf03-02-runner/` chỉ chỉnh đường dẫn hai checkout. Kiểm marker ở API và qua Vite, cổng cluster trong `postmaster.pid` và mailbox riêng trước khi tạo dữ liệu. Harness kết thúc với mã 0 và dọn cluster. Log lượt cuối ở `.local/mf03-02-runner/final.out`.

<a id="mf03-03"></a>

### MF03-03 · Bổ sung cột triệu chứng và khóa gửi

| Loại | Ưu tiên | Trạng thái | Phụ thuộc | Ước lượng |
|---|---|---|---|---|
| DB | P0 | Done | 01 | 2–3 giờ |

**Vị trí và dữ liệu.** BE `src/FarmMonitoring.Domain/Entities/Maintenance/DeviceIncident.cs`, `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Maintenance/DeviceIncidentConfiguration.cs`, migration EF mới và `AppDbContextModelSnapshot.cs`.

**Các bước**

1. Thêm nullable `ReportedZoneId`, `DetectedAt`, `SymptomCode`, `ReportedImpact`, `ClientRequestId` và dấu nhận diện nội dung.
2. FK Zone hạn chế xóa. Thêm unique index có điều kiện trên `(ReporterId, ClientRequestId)` cho hàng có khóa. Giữ nguyên check constraint nguồn thiết bị.

**Nghiệm thu.** Nâng cấp được khi có hồ sơ của cả ba nguồn. Các trường lịch sử chưa thu thập vẫn null.

**Kiểm thử hoặc bằng chứng.** Chạy migration trên DB tạm chứa hàng cũ. Đọc trước/sau; thử trùng khóa cùng người và khóa giống nhau của hai người.

**Kết quả 08/12/2026 · IMPLEMENTED / TESTED.** Migration Backend `20261208044809_Mf03IncidentIntakeMetadata` thêm sáu cột nullable. Khóa gửi là chuỗi tối đa 100 ký tự, cột `payload_hash` dành 64 ký tự cho SHA-256 dạng hex. Index mới chỉ xét hàng có khóa, giữ cả index `reporter_id` của hồ sơ cũ. EF Core 10.0.12 xác nhận model khớp snapshot.

| Kiểm thử trên PostgreSQL 18.6 tạm | Kết quả |
|---|---|
| Tạo trước migration một hồ sơ theo Farm, một theo assignment giấy và một theo thiết bị điện tử có Zone lắp đặt | Cả ba giữ nguyên ID, trạng thái, nguồn và các giá trị cũ sau nâng cấp. Sáu trường mới đều null. Có thể hạ schema khi chưa ghi metadata. |
| Ghi triệu chứng và khóa, thử xóa Zone quan sát, trộn hai nguồn hoặc hạ schema sau khi đã ghi | Đọc lại đúng sáu giá trị. PostgreSQL từ chối xóa Zone, trộn nguồn và hạ schema có nguy cơ mất dữ liệu. |
| Hai người cùng khóa, một người dùng lại khóa và nhiều báo cáo thiếu khóa | Hai người ghi thành công. Khóa trùng cùng người bị từ chối. Các hàng thiếu khóa vẫn ghi được. |
| Hồi quy API tạo/đọc sự cố hiện hành | Đạt với ảnh, thông báo Admin, phạm vi Mission và lịch sử thiết bị đã trả. |

**Bằng chứng Backend.** 2 ca `IncidentIntakeMigrationTests` và 1 ca `DeviceIncidentTests` đạt **3/3**. Chạy lại bằng `./scripts/Test-Postgres.ps1 -Configuration Release -TestProject FarmMonitoring.IntegrationTests -Filter 'FullyQualifiedName~IncidentIntakeMigrationTests|FullyQualifiedName~DeviceIncidentTests' -LogName mf03-03-integration.log`. Log nằm ở `.local/mf03-03-integration.log`. Hai worker tiếp tục ghi `42P01` trong lúc khởi tạo DB như baseline. Harness kết thúc mã 0 và đã dọn cluster. Việc nối metadata và xử lý retry qua HTTP thuộc MF03-04 và MF03-05.

<a id="mf03-04"></a>

### MF03-04 · Lưu và đọc triệu chứng đúng phạm vi

| Loại | Ưu tiên | Trạng thái | Phụ thuộc | Ước lượng |
|---|---|---|---|---|
| BE | P0 | Done | 03 | 2–4 giờ |

**Vị trí và dữ liệu.** Mở rộng DTO create/detail, validator và `DeviceIncidentRepository`; dùng thời gian server từ `TimeProvider`.

**Các bước**

1. Thêm trường tùy chọn `reportedZoneId`, `detectedAt`, `symptomCode`, `reportedImpact`. Hỗ trợ mất dữ liệu, dữ liệu bất thường, lỗi vận hành và khác.
2. Sau khi xác định Farm từ nguồn đủ quyền, kiểm Zone thuộc Farm đó; giữ kiểm tra Mission theo người lập, Farm và thiết bị nếu đã xác định.
3. Kiểm mô tả bắt buộc tối đa 4.000 ký tự, tác động tối đa 1.000 ký tự, thời điểm phát hiện có múi giờ và không ở tương lai. Ghi `reportedAt` từ server và trả metadata trong detail.

**Nghiệm thu.** Thiết bị dùng chung Farm có thể báo ảnh hưởng tại một Zone. Dữ liệu lắp và các quyền vận hành giữ nguyên.

**Kiểm thử hoặc bằng chứng.** Unit validator và PostgreSQL cho Zone khác Farm, thời gian tương lai, ảnh sai, Mission sai người, thiết bị offline còn quyền thuê và payload cũ.

**Kết quả ngày 08/12/2026.** POST và GET chi tiết trả `reportedZoneId`, `detectedAt` (UTC), `symptomCode` và `reportedImpact` cho cả ba nguồn. Form ở MF03-06 dùng bốn mã `DATA_LOSS`, `ABNORMAL_DATA`, `OPERATIONAL_ERROR`, `OTHER`. Ví dụ, UAV dùng chung có thể báo triệu chứng tại Zone B dù `installedDevice.zoneId` trống. Quyền đọc được kiểm lại khi mở hồ sơ.

| Kiểm chứng | Kết quả |
|---|---|
| BE · unit | 13/13 đạt, gồm payload cũ, giới hạn mô tả/tác động, mã triệu chứng và thời điểm bằng hoặc vượt giờ server. |
| BE · API thật trong test host, PostgreSQL tạm, TestMailbox | 4/4 đạt. Bao phủ cả ba nguồn, UAV offline, Zone ngoài Farm, Mission của chủ vườn khác, từ chối đọc sai quyền, ảnh sai và yêu cầu lỗi không ghi sự cố/thông báo. Log cục bộ `.local/mf03-04-integration.log`. Hai worker ghi `42P01` khi DB tạm đang khởi tạo, như baseline. |
| FE · Vitest với API fixture | 17/17 ca `tests/device-incidents.test.jsx` đạt trên form hiện có. Thay đổi FE của bước này chỉ gồm kế hoạch và hợp đồng để nối form tại MF03-06. |

<a id="mf03-05"></a>

### MF03-05 · Chống tạo trùng khi Owner gửi lại

| Loại | Ưu tiên | Trạng thái | Phụ thuộc | Ước lượng |
|---|---|---|---|---|
| BE | P0 | Done | 03, 04 | 2–4 giờ |

**Vị trí và dữ liệu.** Lệnh tạo và transaction của `DeviceIncidentRepository`, index MF03-03.

**Các bước**

1. Nhận `clientRequestId` tùy chọn. Chuẩn hóa các trường có ý nghĩa, gồm nguồn, Mission, triệu chứng và ảnh, rồi tính dấu nhận diện nội dung.
2. Kiểm quyền hiện hành trước khi trả hồ sơ cũ. Ghi incident và notification trong một transaction. Cùng khóa/khác nội dung trả `409`.

**Nghiệm thu.** Hai request trùng tạo một incident và một bộ notification; client cũ không truyền khóa tiếp tục hoạt động.

**Kiểm thử hoặc bằng chứng.** Hai kết nối PostgreSQL gửi đồng thời; retry sau mất phản hồi; dùng lại khóa sau mất quyền; kiểm số hàng và thông báo.

**Hợp đồng cho MF03-06.** Form có thể gửi `clientRequestId` trong JSON (tối đa 100 ký tự). Khi mất phản hồi, gửi lại cùng khóa và nội dung. `201` trả hồ sơ vừa tạo. `200` trả đúng ID và thời điểm tiếp nhận của hồ sơ trước. Cùng khóa nhưng sửa nội dung hợp lệ trả `409`. Chủ vườn kiểm tra báo cáo đã gửi trước khi dùng khóa mới. API kiểm lại quyền trên cả ba nguồn. Tại thời điểm kết thúc MF03-05, form vẫn gửi payload cũ chưa có khóa.

**Kiểm chứng ngày 08/12/2026.** BE đạt 14/14 unit và 7/7 integration trên PostgreSQL tạm với TestMailbox. Hai kết nối đồng thời chỉ tạo một sự cố, một ảnh và một bộ thông báo Admin, cả khi nội dung tương đương và khi ảnh khác nhau. Kiểm thêm mất phản hồi, khóa riêng theo người, thay đổi Mission, mất quyền, thiết bị đã trả và payload cũ. Log BE tại `.local/mf03-05-unit.log` và `.local/mf03-05-integration.log`. Hai worker ghi `42P01` lúc khởi tạo DB như baseline. FE đạt 17/17 ca `tests/device-incidents.test.jsx` với API fixture.

<a id="mf03-06"></a>

### MF03-06 · Nối form triệu chứng và retry

| Loại | Ưu tiên | Trạng thái | Phụ thuộc | Ước lượng |
|---|---|---|---|---|
| FE | P0 | Done | 02, 04, 05 | 2–4 giờ |

**Vị trí và dữ liệu.** `DeviceIncidentsPage.jsx`, `src/utils/display.js`, EvidenceImages, API Farm/Zone và incident.

**Các bước**

1. Tải Zone khi có Farm. Thêm trường thời gian Việt Nam, loại hiện tượng và tác động. Dùng API đã xác minh lại khi đổi Farm hoặc thiết bị.
2. Giữ khóa cho retry cùng nội dung; tạo khóa mới khi sửa nội dung. Lỗi xác thực hoặc danh mục thay đổi thì giữ draft và tải lại phạm vi phù hợp.

**Nghiệm thu.** Payload đúng thời điểm UTC và đúng ID. Đang tải ảnh, mất quyền hoặc Mission không hợp lệ thì nút gửi phản ánh đúng trạng thái.

**Kiểm thử hoặc bằng chứng.** Vitest kiểm nội dung POST, `400/403/409`, timeout và tải ảnh; Edge kiểm nhập hợp lệ/sai và trạng thái rỗng.

**Kết quả ngày 08/12/2026.** Chủ vườn có thể nhập bốn trường triệu chứng trên cùng form cho cả ba nguồn báo. Khi mất phản hồi, gửi lại cùng nội dung và ảnh trong phiên form đang mở sẽ dùng lại khóa. Mở URL chi tiết và khôi phục bản nháp khi rời trang thuộc MF03-07.

| Kiểm chứng | Kết quả |
|---|---|
| Vitest với API fixture | 27/27 ca trong `tests/device-incidents.test.jsx` và `tests/evidence-images.test.jsx`. Bao phủ đổi ngày Việt Nam sang UTC, đổi nguồn và Zone, Mission, hai nguồn hợp đồng, lỗi phản hồi, trạng thái đọc ảnh và đổi khóa sau khi sửa nội dung hoặc ảnh. |
| Edge với API thật | 1/1 kịch bản `e2e/farm-incident.spec.js`, PostgreSQL tạm và SMTP loopback. Owner báo theo Farm, Admin mở đúng hồ sơ `OPEN` ở 1440/768/390 px. Đã kiểm Farm chưa có Zone, mô tả trống, thời điểm ở tương lai và mất quyền. Lỗi tải Farm `503` dùng phản hồi mô phỏng. Ở 390 px, sau khi API đã tạo hồ sơ, kịch bản cắt phản hồi về trình duyệt. Lần gửi lại nhận `200` cùng ID và danh sách vẫn có đúng ba hồ sơ. |
| Rà giao diện | Nhóm trường triệu chứng hiển thị hai cột ở 1440/768 px và một cột ở 390 px. Đã xem ảnh của cả hai vai trò ở cả ba kích thước và biên nhận trên mobile. Ảnh trước sửa ở `.local/mf03-06/before-desktop.png`, bảy ảnh sau sửa ở `.local/mf03-06/evidence/`, kết quả Edge ở `.local/mf03-06/edge.out` trong worktree FE. |

<a id="mf03-07"></a>

### MF03-07 · Mở hồ sơ từ URL và giữ draft đúng ngữ cảnh

| Loại | Ưu tiên | Trạng thái | Phụ thuộc | Ước lượng |
|---|---|---|---|---|
| FE | P0 | Done | 06 | 2–4 giờ |

**Vị trí và dữ liệu.** `src/App.jsx`, `src/config/appRoutes.js`, trang incident, các điểm vào Farm/Zone/thiết bị/Mission và `ConsultationDraftGuard.jsx`.

**Các bước**

1. Thêm `/app/device-incidents/new` và `/app/device-incidents/:id`, giữ link Mission cũ. Lấy ID từ URL, gọi API kiểm quyền trước khi hiển thị.
2. Gắn breadcrumb và đường quay lại màn cha. Khóa draft bằng người dùng và hồ sơ/ngữ cảnh; cảnh báo khi rời trang có sửa. Giữ ảnh trong bộ nhớ riêng của form.

**Nghiệm thu.** Dán URL, refresh, Back hoặc đổi Farm vẫn hiện đúng hồ sơ; người dùng tiếp theo không thấy draft hay ảnh của người trước.

**Kiểm thử hoặc bằng chứng.** Test điều hướng trực tiếp, ID không tồn tại, đổi vai trò, rời trang có draft và gửi xong. Kiểm bằng Edge ở 1440/768/390 px.

**Kết quả ngày 08/12/2026.** Danh sách, form mới và chi tiết có URL riêng. Biên nhận mở đúng hồ sơ sau khi kiểm quyền đọc. Breadcrumb giữ trang danh sách hoặc ngữ cảnh nguồn. Bản nháp trong thẻ được tách theo người dùng, vai trò và nguồn. Quay lại trong ứng dụng lấy lại cả ảnh. Sau khi tải lại, chủ vườn chọn lại ảnh hoặc xác nhận dùng các ảnh hiện có. Gửi thành công xóa bản nháp đang báo.

| Kiểm chứng | Kết quả |
|---|---|
| Vitest với API fixture | 40/40 ca ở `device-incidents`, `evidence-images`, `rental-contracts` và `electronic-rentals`. Kiểm link Mission cũ, hai nguồn hợp đồng, vùng dữ liệu riêng khi đổi Farm/người, URL không hợp lệ, chi tiết đang tải, số trang khi quay lại và ca hồi quy gửi báo cáo. |
| Quyền và dữ liệu Farm | 14/14 ca Node trong `tests/permissions.test.js` và `tests/farm-workspace.test.js`. Route tạo dành cho Owner, route đọc áp dụng quyền xem sự cố. |
| Edge với API thật | `e2e/farm-incident.spec.js` đạt 1/1 với PostgreSQL tạm và SMTP loopback. Kiểm Owner/Admin trên 1440/768/390 px, Back và reload với bản nháp có ảnh, biên nhận sau retry, chi tiết sau reload, quay về đúng Zone, mất quyền đọc và ID không tồn tại. Đăng xuất rồi đăng nhập bằng Owner thứ hai trên cùng thẻ cho form trống. Phản hồi `503` khi tải Farm và việc cắt phản hồi POST đầu tiên do kịch bản mô phỏng. |
| Rà giao diện | Đã sửa khoảng cách trong hộp cảnh báo. Ảnh trước sửa ở `.local/mf03-07/guard-before.png`. Ảnh hai vai trò, biên nhận mobile và hộp cảnh báo sau sửa nằm trong `.local/mf03-07/evidence/` của FE. |

Các ca Edge ở bước này tập trung vào báo theo Farm và điểm vào Zone. Nghiệm thu đủ các nguồn với dữ liệu thật thuộc MF03-08.

<a id="mf03-08"></a>

### MF03-08 · Nghiệm thu Owner → Admin

| Loại | Ưu tiên | Trạng thái | Phụ thuộc | Ước lượng |
|---|---|---|---|---|
| Test | P0 | Done | 06, 07 | 2–4 giờ |

**Vị trí và dữ liệu.** FE `tests/device-incidents.test.jsx`, BE `tests/FarmMonitoring.IntegrationTests/Maintenance/DeviceIncidentTests.cs`; thêm ca browser trong `e2e/`.

**Các bước**

1. Chạy ca theo Farm, Zone, serial legacy, serial điện tử và Mission. Dùng hai Owner để kiểm mất quyền và truy cập chéo.
2. Từ form thật trên DB tạm, gửi và lấy ID, mở lại bằng Owner và Admin, đối chiếu ảnh, phạm vi, số thông báo. Dùng fixture cho lỗi mạng khó tái hiện.

**Nghiệm thu.** Có ít nhất một ca trình duyệt với Backend thật và bằng chứng cho từng loại lỗi; phân biệt dữ liệu fixture và dữ liệu trong DB tạm.

**Kiểm thử hoặc bằng chứng.** Ảnh ba kích thước, assertion API/DB và kết quả test. Cập nhật API, đặc tả MF03, MF01 UC-028 nếu ảnh hưởng và handover liên quan.

**Kết quả nghiệm thu ngày 08/12/2026.** Edge gửi sáu báo cáo từ form thật. Chủ vườn tải lại hồ sơ vừa gửi. Quản trị viên mở từ danh sách theo mã trả về, tải lại và đọc trạng thái `OPEN`. Hai lượt dùng API và PostgreSQL tạm độc lập nên mã hồ sơ bắt đầu lại ở mỗi lượt.

| Kịch bản Edge | 1440 px · hồ sơ #1 | 768 px · hồ sơ #2 | 390 px · hồ sơ #3 |
|---|---|---|---|
| `farm-incident.spec.js` · SMTP loopback | Chủ vườn chưa có hợp đồng, chọn nông trại và khu vực, gửi ảnh | Mở form từ khu vực có sẵn, gửi với đúng khu vực | Báo theo nông trại, để trống khu vực. API đã ghi trước khi phản hồi bị ngắt. Gửi lại nhận `200` cùng mã |
| `incident-sources.spec.js` · hộp thư giả | Mở từ thiết bị trên hợp đồng giấy, kiểm đúng mã bàn giao | Mở từ hợp đồng điện tử, chọn đúng số sê-ri của thiết bị đã lắp | Mở từ nhiệm vụ thất bại, form lấy nông trại của nhiệm vụ, chi tiết giữ liên kết tới nhiệm vụ |

Hợp đồng, thiết bị và nhiệm vụ của lượt thứ hai được chuẩn bị sẵn trong DB tạm. Cả ba form gửi ảnh qua API thật. Hai vai trò đọc lại cùng nội dung ảnh và khu vực. Chủ vườn dùng đường dẫn điều hướng về đúng hồ sơ nguồn. Mỗi DB có ba sự cố và sáu thông báo. Lượt thứ hai kiểm riêng từng mã có một thông báo web và một email cho quản trị viên.

- **Trên Edge.** Kiểm mô tả trống, giờ phát hiện ở tương lai, trạng thái tải/rỗng, nút gửi bị khóa, bản nháp có ảnh, mất quyền đọc và gửi, chủ vườn khác mở cùng mã, hồ sơ không tồn tại. Lỗi tải danh mục `503` và việc cắt phản hồi gửi lần đầu được mô phỏng.
- **Kiểm thử tự động.** 4/4 ca Edge, 25/25 ca component dùng API giả và 6/6 ca tích hợp `DeviceIncidentTests` với PostgreSQL tạm. Nhóm tích hợp kiểm cả chủ vườn khác cùng nông trại, nhiệm vụ của người khác, khu vực ngoài phạm vi, thiết bị đã trả và hai lượt gửi đồng thời.
- **Chạy lại từ worktree Backend.** Dùng `scripts/Test-Postgres.ps1 -BrowserTests -BrowserSpec farm-incident.spec.js -FrontendPath <đường-dẫn-tuyệt-đối-tới-FE>`. Với ba ca hợp đồng và nhiệm vụ, đặt `E2E_INCIDENT_FIXTURE=1` trong phiên chạy và dùng `-PaidBrowserTests -FrontendPath <đường-dẫn-tuyệt-đối-tới-FE>`. Bộ chạy thứ hai in tên DB để tra ảnh trong `.local/paid-browser-<tên-DB>` ở FE.

## Bàn giao

Bàn giao ID sự cố, ảnh và kết quả API trên dữ liệu cô lập. Sự cố chưa biết serial vẫn mở để Admin xác định thiết bị hợp lệ ở Phase 2.

