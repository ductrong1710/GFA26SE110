# MF03 · Kế hoạch triển khai bảo trì và sửa chữa thiết bị

**Bắt đầu từ luồng FarmOwner báo sự cố khi chưa biết serial.** MF03-02 nối form báo theo Farm với API hiện có. Các bước sau bổ sung thông tin triệu chứng, giao việc, sửa chữa, nghiệm thu, cấp vật tư và tích hợp lịch lắp bổ sung.

**Mốc source:** FE `3f29b01b`, BE `5473f66d`. Bản kế hoạch ngày 08/12/2026 dành cho một người thực hiện cả FE và BE. Mỗi phase là một slice có thể chạy và kiểm độc lập. Đường dẫn source trong các file chi tiết tính từ gốc repo FE hoặc BE được ghi tại đó. Tên endpoint/entity ghi “đề xuất” là giao diện dự kiến.

| Thứ tự | Mở kế hoạch chi tiết | Đầu ra kiểm chứng |
|---|---|---|
| 0 | [Source và test nền](mf03/phase-00-baseline.md) | Chốt commit, luật đang chạy và kết quả test gốc |
| 1 | [Owner báo và theo dõi sự cố](mf03/phase-01-incident-intake.md) | Có mã sự cố và thông báo Admin dù Owner chưa biết serial |
| 2 | [Admin xác định thiết bị và giao việc](mf03/phase-02-assignment.md) | Job đúng thiết bị, KTV rảnh, chống giao trùng |
| 3 | [Thực hiện, nghiệm thu và đóng job](mf03/phase-03-service-job.md) | Ca sửa có chứng từ, phiên bản report và quyết định cuối |
| 4 | [Phiếu vật tư theo Service Job](mf03/phase-04-materials.md) | Giữ lượng, duyệt serial, xuất đúng một lần qua kho chung |
| 5 | [Gợi ý lịch lắp bổ sung](mf03/phase-05-installation-return.md) | Có ngày có căn cứ hoặc lý do cần Admin sắp lịch |
| 6 | [E2E, nâng cấp và bàn giao](../mf03/phase-06-acceptance.md) | Bằng chứng theo actor, commit, môi trường và dữ liệu cũ |
| Sau MVP | [Quyết định 32–35](../mf03/pending-decisions.md) | Hoàn tất luồng web 32–35 trong phạm vi đã chốt. Chính sách xử lý mất, mượn, khác SKU và bồi thường còn mở. |

## A. Hiện trạng tại mốc lập kế hoạch

Bảng này ghi nhận mã nguồn trước MF03-02. Các thay đổi đến MF03-27 và mức kiểm chứng nằm ở [đối chiếu MF03-28](../mf03/phase-06-acceptance.md#mf03-28).

| Module | Source hiện có | Hành vi xác định từ mã | Phần cần bổ sung |
|---|---|---|---|
| Incident và quyền | `DeviceIncidentService`, `DeviceIncidentRepository`, `ReportableRentalEquipment`, `WorkflowNotifications`, FE `DeviceIncidentsPage.jsx` | Form gửi theo Farm, assignment legacy hoặc serial hợp đồng điện tử. Backend xác minh Mission nếu đính kèm và ghi sự cố cùng thông báo trong transaction. | Khai báo triệu chứng theo Zone, chống gửi lặp và URL chi tiết. Thiết bị offline còn quyền thuê vẫn được báo. |
| Bảo trì | `MaintenanceSchedulerWorker`, `MaintenanceDueRepository`, `MaintenanceScheduleRepository` | Worker tạo job cho assignment legacy đủ điều kiện. Lịch Zone điện tử gửi nhắc và ghi occurrence. | Hồi quy đúng hiệu ứng của từng loại, kể cả khi chạy lặp. |
| Phân công | `ServiceJobRepository`, `TechnicianCalendar`, `OperationsRepository`, FE `ServiceJobAssignmentForm.jsx` | BE kiểm revision, xung đột và công tác theo ngày Việt Nam; có truy vấn người rảnh. FE tải KTV từ danh mục lắp đặt. | Nối lịch rảnh và giúp Admin chọn assignment legacy hợp lệ. |
| Job, dashboard, quyền | `ProtectedRoute.jsx`, `appRoutes.js`, `ServiceJobsPage.jsx`, `DashboardPage.jsx` | Link cũ dùng `?jobId=`. KTV được giao bắt đầu từ `ASSIGNED` tại mốc lập kế hoạch. Lắp đặt có API phản hồi phân công riêng. | URL chi tiết, lối vào việc dịch vụ, draft, breadcrumb và kiểm quyền bằng URL trực tiếp. |
| Phương án, phí, báo cáo | `OperationsRepository`, `ServiceReportRepository`, `ServicePlan.jsx`, `ServiceReports.jsx` | Giá snapshot, bảo hành bằng 0, Admin duyệt phương án, giấy ký khi thực hiện và bàn giao, Owner xác nhận bản mới nhất, Admin đóng/trả. | Làm rõ chứng từ và phiên bản. Thẩm quyền mới về phí và nghiệm thu chờ task 33. |
| Vật tư và thay thế | `RentalStock`, `InstallationStockRepository`, `ServiceReplacementRepository` | Đã có tồn và sổ xuất dùng cho lắp đặt. Thay assignment legacy chốt ở lần Admin duyệt báo cáo. Sửa tại chỗ điện tử giữ serial. | Phiếu vật tư dịch vụ có nguồn job riêng; hai bước duyệt dùng kho chung. MF03-34 ghi tháo/lắp và chuyển quyền sau duyệt cuối. |
| Lịch quay lại | `InstallationFieldRepository.Supplements`, `InstallationFieldWork.jsx` | Có báo cáo thiếu, duyệt, thống nhất lại lịch và chốt chuyến. | Gợi ý ngày chỉ đọc trước khi chốt; trả lý do khi dữ liệu thiếu. |

## B. Ánh xạ Flow A–J

| Flow | Dữ liệu và màn hình | Task | Tiêu chí chính |
|---|---|---|---|
| A1 bảo trì / A2 sự cố | Schedule, occurrence, job / incident, ảnh, Farm, Zone, Mission | 01–08, 12, 29 | Hiệu ứng đúng nguồn, không nhân đôi |
| B Admin tiếp nhận | Incident, assignment, lịch KTV | 09–13, 32 | Đúng thiết bị và người, kiểm lại khi ghi |
| C KTV phản hồi | ServiceJob và history | 12, 13, 32 | Kiểm bắt đầu theo rule gốc; từ chối/nhả lịch chờ chốt |
| D phương án và phí | ServicePlan, dòng giá, giấy ký | 14, 15, 33 | Có duyệt đúng phiên bản và chứng từ |
| E vật tư | Phiếu dịch vụ, SKU, serial, StockMovement | 16–23 | Duyệt lượng trước, xuất sau |
| F thực hiện và thay | Plan, report, assignment cũ/mới | 14, 15, 23, 34 | Chỉ chốt thay legacy tại duyệt cuối |
| G lắp lại | InstallationReport, InstallationTrip | 24–27 | Gợi ý không tự ghi lịch |
| H nộp report | ServiceReport theo revision | 13–15, 30 | Nộp xong ở `REPORT_SUBMITTED` |
| I Owner nghiệm thu | Report mới nhất và chủ hợp đồng còn quyền | 14, 15, 30, 33 | Kiểm người, bản và phạm vi Farm |
| J Admin đóng/trả | Report, job, incident, history | 15, 28, 30, 31 | Duyệt ghi `CLOSED` và `RESOLVED` nguyên tử |

## C. Kiến trúc và quy tắc tương thích

- BE dùng Controller → Application service/validator → Repository → EF Core/PostgreSQL. FE dùng route có quyền, Axios, `useApiQuery` và bộ UI SmartFarm.
- Luồng chính của Service Job là `ASSIGNED → IN_PROGRESS → REPORT_SUBMITTED → OWNER_CONFIRMED → CLOSED`. Admin trả báo cáo về `REWORK` theo trạng thái nguồn cho phép. Đóng sự cố đi qua Service Job.
- Phiếu vật tư có vòng đời và version riêng. Job không cần vật tư tiếp tục thực hiện/đóng bình thường. Xuất vật tư không tự đổi thiết bị hợp đồng, mở quyền Mission hoặc thu tiền.
- Quyền xem sự cố, quyền KTV theo người được giao và quyền Owner quyết định theo hợp đồng là các kiểm tra độc lập phía server. Màn FE phải dùng cùng rule khi điều hướng và khi gửi lệnh.

## D. Dữ liệu và migration

| Nhóm | Bổ sung | Tính toàn vẹn | Task |
|---|---|---|---|
| DeviceIncident | Zone bị ảnh hưởng, thời điểm phát hiện, loại triệu chứng, mô tả tác động, khóa gửi, dấu nhận diện payload | Nullable với hàng cũ; FK Zone; giữ constraint nguồn thiết bị; unique có điều kiện theo người báo và khóa gửi | 03–05 |
| Phiếu vật tư | Header gắn Service Job, dòng SKU/lượng, quyết định theo version, serial và liên kết nguồn dịch vụ ở movement | FK restrict, lượng dương, khóa theo SKU, một lần cấp hiệu lực/serial, rollback toàn phiếu | 16–20 |
| Job/report/lịch/hợp đồng | Dùng trạng thái và revision hiện hành | Kiểm tương thích với job dở dang, lịch nhắc Zone và giấy tờ/assignment legacy | 12–15, 31 |

## E. Master task board

**36 task:** 10 FE, 8 BE, 2 DB, 9 Test, 7 Integration. `Partial` chỉ phần đã có hoặc kiểm một phần. `Done` tại MF03-00 chỉ audit source. Baseline MF03-01 đạt **24/24 FE fixture, 14/14 BE unit và 5/5 BE integration trên PostgreSQL tạm**. [Bằng chứng và lỗi worker ghi nhận khi khởi tạo DB](mf03/phase-00-baseline.md#mf03-01)

| ID | Phase | Loại | Công việc | Ưu tiên | Trạng thái | Phụ thuộc |
|---|---|---|---|---|---|---|
| [MF03-00](mf03/phase-00-baseline.md#mf03-00) | 0 | Integration | Chốt baseline và quy tắc nguồn | P0 | Done | — |
| [MF03-01](mf03/phase-00-baseline.md#mf03-01) | 0 | Test | Chạy test nền và phân loại lỗi | P0 | Done | 00 |
| [MF03-02](mf03/phase-01-incident-intake.md#mf03-02) | 1 | FE | Cho báo theo Farm khi chưa biết serial | P0 | Done | 01 |
| [MF03-03](mf03/phase-01-incident-intake.md#mf03-03) | 1 | DB | Bổ sung cột triệu chứng và khóa gửi | P0 | Done | 01 |
| [MF03-04](mf03/phase-01-incident-intake.md#mf03-04) | 1 | BE | Lưu và đọc triệu chứng đúng phạm vi | P0 | Done | 03 |
| [MF03-05](mf03/phase-01-incident-intake.md#mf03-05) | 1 | BE | Chống tạo trùng khi Owner gửi lại | P0 | Done | 03, 04 |
| [MF03-06](mf03/phase-01-incident-intake.md#mf03-06) | 1 | FE | Nối form triệu chứng và retry | P0 | Done | 02, 04, 05 |
| [MF03-07](mf03/phase-01-incident-intake.md#mf03-07) | 1 | FE | Mở hồ sơ từ URL và giữ draft đúng ngữ cảnh | P0 | Done | 06 |
| [MF03-08](mf03/phase-01-incident-intake.md#mf03-08) | 1 | Test | Nghiệm thu chủ vườn → quản trị viên | P0 | Done | 06, 07 |
| [MF03-09](mf03/phase-02-assignment.md#mf03-09) | 2 | BE | Trả các assignment legacy hợp lệ của Farm | P1 | Done | 04 |
| [MF03-10](mf03/phase-02-assignment.md#mf03-10) | 2 | FE | Admin chọn thiết bị đã xác định | P1 | Done | 09 |
| [MF03-11](mf03/phase-02-assignment.md#mf03-11) | 2 | FE | Lọc KTV rảnh bằng thời gian thực sự sẽ lưu | P0 | Done | 01 |
| [MF03-12](mf03/phase-02-assignment.md#mf03-12) | 2 | Test | Kiểm tranh lịch và hai nguồn bảo trì | P0 | Done | 10, 11 |
| [MF03-13](mf03/phase-03-service-job.md#mf03-13) | 3 | FE | Mở đúng Service Job từ URL và dashboard KTV | P0 | Done | 11 |
| [MF03-14](mf03/phase-03-service-job.md#mf03-14) | 3 | FE | Làm rõ giá, bằng chứng và bản report đang quyết định | P1 | Done | 13 |
| [MF03-15](mf03/phase-03-service-job.md#mf03-15) | 3 | Test | Khóa quy tắc hiện hành từ plan đến đóng job | P0 | Done | 13, 14 |
| [MF03-16](mf03/phase-04-materials.md#mf03-16) | 4 | DB | Lưu phiếu vật tư, quyết định và nguồn movement | P1 | Done | 01 |
| [MF03-17](mf03/phase-04-materials.md#mf03-17) | 4 | BE | Tạo, đọc và lưu lịch sử yêu cầu theo job | P1 | Done | 16 |
| [MF03-18](mf03/phase-04-materials.md#mf03-18) | 4 | BE | Duyệt hoặc trả lượng và giữ tồn dùng chung | P1 | Done | 17 |
| [MF03-19](mf03/phase-04-materials.md#mf03-19) | 4 | BE | Khai serial và duyệt xuất nguyên tử | P1 | Done | 18 |
| [MF03-20](mf03/phase-04-materials.md#mf03-20) | 4 | BE | Giải phóng lượng giữ và đối soát khi job thay đổi | P1 | Done | 18, 19 |
| [MF03-21](mf03/phase-04-materials.md#mf03-21) | 4 | FE | Form yêu cầu vật tư của KTV | P1 | Done | 17–19 |
| [MF03-22](mf03/phase-04-materials.md#mf03-22) | 4 | FE | Màn Admin duyệt lượng và duyệt xuất | P1 | Done | 18–20 |
| [MF03-23](mf03/phase-04-materials.md#mf03-23) | 4 | Test | Kiểm tranh chấp MF01/MF03 và retry sau ghi | P0 | Done | 19–22 |
| [MF03-24](mf03/phase-05-installation-return.md#mf03-24) | 5 | Integration | Chốt nguồn dữ liệu cho gợi ý lắp lại | P1 | Done | 01 |
| [MF03-25](mf03/phase-05-installation-return.md#mf03-25) | 5 | BE | Thêm truy vấn gợi ý chỉ đọc | P1 | Done | 24 |
| [MF03-26](mf03/phase-05-installation-return.md#mf03-26) | 5 | FE | Hiện gợi ý giờ quay lại cho KTV và Admin sau khi duyệt báo cáo | P1 | Done | 25 |
| [MF03-27](mf03/phase-05-installation-return.md#mf03-27) | 5 | Test | Kiểm từ đề xuất đến tạo chuyến có duyệt | P1 | Done | 26 |
| [MF03-28](../mf03/phase-06-acceptance.md#mf03-28) | 6 | Integration | Đồng bộ đặc tả và API với bằng chứng từng slice | P0 | Done | Từng slice; tổng duyệt sau 27 |
| [MF03-29](../mf03/phase-06-acceptance.md#mf03-29) | 6 | Test | E2E nguồn tiếp nhận, phân công và điều hướng | P0 | Done | 08, 12, 13 |
| [MF03-30](../mf03/phase-06-acceptance.md#mf03-30) | 6 | Test | E2E theo ba vai trò đến khi đóng | P0 | Done | 15, 23 |
| [MF03-31](../mf03/phase-06-acceptance.md#mf03-31) | 6 | Test | Diễn tập nâng cấp và bàn giao demo | P0 | Done | 27–30 |
| [MF03-32](../mf03/pending-decisions.md#mf03-32) | Sau MVP | Integration | Quy tắc lịch ba mốc và KTV nhận hoặc từ chối | P1 | Done | Chủ nghiệp vụ + Admin điều phối |
| [MF03-33](../mf03/pending-decisions.md#mf03-33) | Sau MVP | Integration | Quyền về phí, Owner phản ánh nghiệm thu và chứng từ điện tử | P1 | Done | Sửa tại chỗ, giữ serial |
| [MF03-34](../mf03/pending-decisions.md#mf03-34) | Sau MVP | Integration | Thay serial điện tử cùng SKU và truy vết dữ liệu | P1 | Done | MF01 + MF02 + KTV/QA |
| [MF03-35](../mf03/pending-decisions.md#mf03-35) | Sau MVP | Integration | Chuyến bổ sung, bảng kê về HQ và Admin thực nhận theo chứng từ | P2 | Done | [Kiểm chứng T08/T10](../mf03/phase-06-acceptance.md#mf03-35) |

## F. Ma trận tích hợp API

Đường dẫn dưới đây tính từ `/api`. `J` là `service-jobs/{jobId}`, `M` là `J/material-requests`, `F` là `installation-jobs/{jobId}/field-work`.

| Method và endpoint | Input → kết quả | Người dùng | Trạng thái |
|---|---|---|---|
| GET `farms`, `farms/{id}/zones`, `device-incidents/reportable-contracts`, `…/{id}/devices` | Scope người đăng nhập → Farm/Zone, hợp đồng, thiết bị | Owner | Hiện có |
| POST `device-incidents`; GET danh sách hoặc `/{id}` | Một trong ba nguồn + mô tả, ảnh/Mission → hồ sơ; thêm metadata và khóa gửi tùy chọn | Owner tạo, Owner/Admin đọc theo quyền | Mở rộng tương thích |
| GET `device-incidents/{id}/eligible-assignments` | ID sự cố và phân trang → lượt cấp thiết bị giấy đủ điều kiện | Admin | Đã triển khai MF03-09/10 |
| POST `device-incidents/{id}/jobs`, `J/assignment` | KTV, ba mốc đi/đến/về, loại, ghi chú và revision → lời mời giữ lịch | Admin | MF03-32 |
| GET `J/visits`, POST `J/visits/{n}/progress`, `…/return`, `…/items/{device}/receive` | Tiến độ và nhu cầu SKU, bảng kê về HQ, tình trạng thực nhận và chứng từ. `J/assignment` xếp lượt bổ sung. | Owner đọc, KTV kê khai, Admin nhận và điều phối | MF03-35 |
| POST `J/assignment-response`, `J/start` | Phản hồi theo revision, lý do khi từ chối. Bắt đầu là thao tác riêng sau khi nhận hoặc với việc cũ `ASSIGNED`. | KTV phụ trách | MF03-32 |
| GET `operations/available-technicians`, `operations/calendar` | Khoảng thời gian và job loại trừ → danh sách/lịch theo quyền endpoint | Admin; KTV với lịch mình | Hiện có |
| GET/POST `maintenance-schedules`; GET/PUT `maintenance-schedules/{id}`; POST `…/disable`; GET `…/occurrences` | Cấu hình và lịch sử → lịch/occurrence | Admin | Hiện có |
| GET/POST `operations/service-jobs/{id}/plans`; POST `operations/service-plans/{id}/review`, `…/execute` | Dòng giá/duyệt/chữ ký + revision → plan | KTV/Admin | Hiện có |
| GET/POST `J/reports`; GET `J/reports/{id}`; POST `J/confirm-operation`, `J/approve`, `J/return` | Report/ảnh hoặc quyết định trên report ID + revision → kết quả theo job | KTV/Owner/Admin | Hiện có |
| GET `J/replacement-options` | Job → ứng viên legacy hoặc serial cùng SKU đã xuất cho việc điện tử | KTV/Admin | MF03-34 |
| POST `operations/service-plans/{id}/execute` | `replacementStep` và revision → tháo, lắp, chuẩn bị lần kiểm hoặc xác minh bằng chứng | KTV phụ trách | MF03-34 |
| GET `sensor-readings/time-reviews`, GET `…/{readingId}`, POST `…/{readingId}/decision` | Mẫu chờ → duyệt giờ thu trên serial gốc hoặc loại với lý do | Admin | MF03-34 |
| POST `M`, GET `M` và `M/{id}` | Khóa gửi, lý do và các dòng `productId/quantity` → phiếu, danh sách phân trang và lịch sử | KTV được giao tạo, Admin hoặc KTV được giao đọc | Hiện có · MF03-17 |
| GET `M/products` | Danh mục SKU đang hoạt động để lập và sửa phiếu | KTV phụ trách công việc | Hiện có · MF03-21 |
| POST `M/{id}/quantity-review`, `M/{id}/versions` | Phiên bản đề nghị, quyết định hoặc nội dung sửa → giữ lượng, trả hoặc nộp lại cùng phiếu | Admin duyệt/trả, KTV được giao sửa | Hiện có · MF03-18 |
| POST `M/{id}/serials`, `…/issue-review` | Khai đủ serial → trả danh sách hoặc xuất toàn bộ | KTV khai, Admin quyết định | Đã triển khai MF03-19 |
| POST `M/{id}/cancel` | Revision của phiếu, lý do → giải phóng vật tư chưa xuất | Admin hoặc KTV đang phụ trách | Đã triển khai MF03-20 |
| GET `F/return-visit-suggestion` | Chỉ nhận `jobId` trên URL → `status`, `proposedReturnVisitAt`, `reason` | Admin hoặc KTV được giao | Đã triển khai MF03-25/26 |
| POST `F/trip/schedule`, `F/trip/revise-schedule` | Lịch hoặc quyết định trả và revision → kết quả lịch bổ sung | Admin trong luồng lắp | Hiện có |

## G. Thứ tự triển khai

1. Ghi baseline (00–01) rồi giao thay đổi FE nhỏ nhất dùng API hiện tại (02).
2. Hoàn thiện metadata và retry từ DB tới form (03–08). Tiếp theo nối Admin giao đúng người và KTV xử lý (09–15).
3. Chạy ca E2E MVP (29) trước khi thêm kho. Thực hiện 16–23 theo từng cặp API–UI, rồi chạy 30.
4. Chốt tích hợp Installation Job và chạy 24–27. Cập nhật 28 sau mỗi slice và diễn tập nâng cấp ở 31 sau khi các phần tích hợp đạt.

## H. Bằng chứng và kiểm thử

| Rủi ro | Ca cần chạy | Task |
|---|---|---|
| Sai hồ sơ hoặc quyền | Hai Farm/Owner, hai KTV, URL trực tiếp, serial hết quyền, Mission khác người, mất quyền trong lúc nhập | 08, 12, 29 |
| Tranh lịch hoặc gửi lặp | Hai Admin, cùng ngày Việt Nam, chuyến chưa về; hai kết nối cùng gửi một khóa | 05, 12 |
| Sai phí/trạng thái đóng | Giá snapshot, giấy ký thiếu, fail phép kiểm, report cũ, duyệt sớm, trả và nộp lại | 15, 30 |
| Trùng cấp và mất lịch sử | MF01/MF03 tranh SKU/serial cuối, retry movement, khôi phục giao dịch, thay legacy khi duyệt cuối | 15, 23, 30 |
| Gợi ý thành lịch khi chưa duyệt | Hết tồn, thiếu tuyến, lịch vừa đổi, ngày khác ngày đã chốt | 25–27 |
| Hỏng hồ sơ cũ | Dữ liệu ba loại nguồn sự cố, assignment cũ, job đang làm, movement cũ và client cũ | 03, 16, 31 |

Với mỗi slice FE, thao tác Edge ở **1440, 768 và 390 px**: thử dữ liệu đúng/sai, loading, empty, error, disabled, mở URL, Back, draft, breadcrumb và lịch sử. Chụp ảnh, sửa và kiểm lại lỗi trong slice. Kết quả ghi riêng fixture, API thật + PostgreSQL tạm và thiết bị thật. Ưu tiên ca có mã hồ sơ để tra được từ UI tới API/DB. [Harness kiểm thử trình duyệt](../../README.md#browser-verification-with-a-disposable-database)

SMTP kiểm thử dùng TestMailbox/mock hoặc loopback không TLS, không xác thực, kể cả worker; dùng địa chỉ `example.test`. Kiểm API URL và database tạm của đúng lượt trước khi ghi dữ liệu. Khi harness chưa đảm bảo cách ly, dừng ca ghi và báo blocker. Log, ảnh tạm, credential và dump để ngoài Git.

## I. Điều kiện hoàn thành

- **MVP:** Owner báo được sự cố chưa biết serial, nhận mã và Admin đọc được. Một ca khác có thiết bị hợp lệ đi từ giao việc đến KTV sửa, Owner xác nhận, Admin đóng. Có bằng chứng trình duyệt và PostgreSQL tạm.
- **Phạm vi tương thích:** MVP đạt, vật tư qua hai lượt duyệt, tranh chấp tồn đã kiểm, gợi ý lắp lại giữ thẩm quyền, dữ liệu/client cũ sử dụng được và tài liệu Backend có bằng chứng theo slice.
- **Đặc tả mở rộng.** Các luồng 32–35 đã có mã và bằng chứng theo từng phiếu. Phần thiết bị thực địa và chính sách vật tư ngoại lệ ghi riêng tại [bàn giao](../mf03/pending-decisions.md).

