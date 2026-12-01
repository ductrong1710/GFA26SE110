# MF03-030 — Integration, phân quyền và concurrency

Ngày kiểm chứng: 19/11/2026.

## Phạm vi và môi trường

- PostgreSQL 18 chạy trên cluster tạm, cổng localhost cấp riêng, mật khẩu ngẫu nhiên; ApiFactory tạo database farm_auth_tests_* rồi xóa khi kết thúc.
- scripts/Test-Postgres.ps1 build .NET 10 và chạy API qua WebApplicationFactory với PostgreSQL thật. Request đồng thời có scope/DbContext riêng; không dùng EF InMemory hoặc mock repository.
- Không áp dụng migration vào database vận hành. Script tự dừng PostgreSQL tạm và xóa file mật khẩu sau lượt chạy.

## Thay đổi trong task

- BE/tests/FarmMonitoring.IntegrationTests/Mf03ConcurrencyTests.cs (mới): tái sử dụng fixture của Mf03AcceptanceTests bằng partial class; đồng bộ lúc phát request để kiểm tra tranh chấp.
- BE/tests/FarmMonitoring.IntegrationTests/Mf03AcceptanceTests.cs: chuyển khai báo sang partial để chia nhóm test, không thay nghiệp vụ.
- BE/tests/FarmMonitoring.IntegrationTests/OperationalWorkflowTests.cs: cập nhật kịch bản cũ theo quyết định MF-03 đã duyệt: nhận việc, consent, cấp/nhận vật tư, thay vật lý lúc execute, báo cáo gắn execution, reopen nhận lại việc. Mission đang chạy chặn execute; Admin đóng không thay thêm lần nữa. Báo cáo kiểm tra tiếp theo không gắn nhầm replacement của execution cũ.
- BE/tests/FarmMonitoring.IntegrationTests/MaintenanceDueTests.cs: đọc đủ các trang occurrence khi kiểm tra lịch sử. Policy theo loại thiết bị có thể khớp nhiều fixture trong database dùng chung; không giả định bản ghi cần kiểm tra luôn nằm trong 100 dòng đầu.
- Không sửa production source, API contract hoặc migration trong task này.

## Ma trận bằng chứng

| Nhóm | Test hiện có/chạy lại | Bằng chứng kiểm tra |
|---|---|---|
| Incident | Mf03IncidentRetryTests, DeviceIncidentTests | Retry song song, key khác payload, scope bị thu hồi, rollback notification, unknown device, CORS header |
| Maintenance | MaintenanceDueTests, MaintenanceSchedule*Tests | Worker song song, UNASSIGNED, unique occurrence, thiết bị successor, lịch sử policy và phân trang |
| Giao việc/lịch | Mf03AvailabilityTests, Mf03AssignmentWorkflowTests, Mf03ReadModelTests | Trùng lịch MF-02/MF-03, biên thời gian, blacklist, accept/reject/reassign, role bị thu hồi |
| Phí | Mf03PlanReviewTests, Mf03OwnerQuoteTests | Snapshot giá, bảo hành, consent có phí/0 đồng, phiên bản mới, quyết định đồng thời |
| Vật tư/thay thế | Mf03SupplyWorkflowTests, Mf03ExecutionGateTests, Mf03ReplacementExecutionTests | Giữ serial duy nhất, gate cấp/nhận, execution một lần, rollback, mission đang chạy |
| Report/nghiệm thu | Mf03ReportVersionTests, Mf03AcceptanceTests | Rework, report đúng execution, Owner hiện hành, đóng một lần, history/notification |
| Lịch quay lại/MF-02 | Mf03RescheduleRequestTests, Mf03RescheduleReviewTests, Mf03InstallationAdapterTests | Slot bị chiếm, duyệt/reject, giữ job/allocation, cạnh tranh cấp serial giữa hai module |
| Schema/upgrade | Mf03*SchemaTests, Mf03MigrationTests, Mf03AuditReceiptTests | Constraint, khóa/receipt, migration sạch/nâng cấp, cutover không an toàn bị chặn |
| Regression | OperationalWorkflowTests, ServiceReplacementTests, Installation*, ServiceJob* | Luồng phí/thay thiết bị và follow-up, quyền thiết bị, lắp đặt và rental |

## Ca mới

1. Hai Idempotency-Key khác nhau cùng execute một revision: một thành công, một 409; chỉ một receipt và một history execution. Tương tự với submit report: chỉ một báo cáo, một receipt, revision tăng đúng một lần.
2. Owner đồng thời đồng ý và từ chối một báo giá với key khác nhau: một quyết định thắng; trạng thái khớp quyết định đó, một audit transition, một receipt.
3. Replay confirmation đã thành công sau khi bỏ membership Owner: trả 403; không lặp history/receipt.
4. Phản hồi 409 có envelope, traceId và không trả chi tiết Npgsql/SQL.

## Chạy lại

Từ repository BE:

```powershell
./scripts/Test-Postgres.ps1 -PostgresBin 'C:/Program Files/PostgreSQL/18/bin' -NoRestore -Filter 'FullyQualifiedName~Mf03|FullyQualifiedName~Maintenance|FullyQualifiedName~ServiceJob|FullyQualifiedName~ServiceReport|FullyQualifiedName~ServiceReplacement|FullyQualifiedName~DeviceIncident|FullyQualifiedName~OperationalWorkflow|FullyQualifiedName~Installation' -LogName mf03-030-final.log
```

## Giới hạn

- Đây là nhóm test được chọn cho MF-03 và dependency MF-02, không phải toàn bộ suite của dự án.
- HTTP test host không thay thế kiểm tra browser hoặc TLS trên máy triển khai. Browser E2E ba role vẫn thuộc MF03-031.
- Test race kiểm tra các tình huống được mô hình hóa, không phải chứng minh mọi lịch xen kẽ request hoặc kiểm thử tải dài hạn.
- Rollout/demo/database vận hành vẫn thuộc MF03-032.

## Ghi nhận lỗi được xử lý

- Baseline tổng hợp phát hiện test quy trình thay thiết bị cũ và test maintenance giả định chỉ có một trang. Đã cập nhật theo yêu cầu nghiệp vụ được duyệt, giữ các assertion về quyền, giá snapshot, mission, lịch sử và chống đóng trùng.
- Khi cập nhật fixture accepted assignment, bổ sung DecidedAt và Note theo constraint database; không nới constraint để test pass.
- Các log EF báo lỗi trong ca cố tình vi phạm constraint, migration preflight hoặc trigger rollback là bằng chứng negative test. Kết quả runner/TRX là căn cứ pass/fail, không suy luận từ riêng dòng log fail của EF.
## Kết quả cuối cùng

- **122/122 integration test pass** trên PostgreSQL thật, **33/33 unit test pass** trong cùng lượt chọn nhóm.
- Backend build: **0 warning, 0 error**.
- git diff --check: pass ở BE và FE; FE chỉ nhắc LF/CRLF ở các file test có trước.
- Log: BE/.local/mf03-030-final.log; runner: BE/.local/mf03-030-final-runner.log. TRX integration: BE/tests/FarmMonitoring.IntegrationTests/TestResults/bao09_BILLY_2026-11-19_01_13_08_net10.0.trx.
- Runner kết thúc exit code 0 và dừng cluster tạm thành công.
- MF03-030 hoàn thành trong phạm vi kiểm thử backend nêu trên. Dừng để review; bước tiếp theo khi được yêu cầu là MF03-031 — browser E2E ba role và regression FE/MF-02.
