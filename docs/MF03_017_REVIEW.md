# MF03-017 — Báo cáo gắn execution và rework

Ngày: **18/11/2026**. Phạm vi: backend report/version/rework; chờ review.

## Thay đổi

- Submit chỉ chọn plan version mới nhất tuyệt đối, yêu cầu EXECUTED và executedAt. Không bỏ qua bản mới bị reject rồi dùng execution cũ.
- Request thêm `planId` tùy chọn để kiểm tra đúng bản FE đã xem; response list/detail trả planId. Giữ null cho report legacy chưa có liên kết.
- Thêm `workKind`: DOCUMENTATION (mặc định tương thích client cũ) hoặc ADDITIONAL_WORK. Làm thêm không được dùng execution của report trước; phải qua plan mới đã duyệt/thực hiện.
- Sửa hồ sơ dùng cùng execution nhưng tạo report revision mới, không mang confirmation/review cũ sang và không execute lần hai.
- Replacement của report gắn đúng plan, không lấy replacement cuối của toàn job. Final approve không ghi đè liên kết này.
- Chặn report revision overflow; history ghi plan ID/version và loại công việc khai báo.
- Giữ validation evidence, test result, signed handover, quyền, revision và reschedule gate hiện có.

## File review

Tính từ `B:/KY9/GFA26SE110-backend/`:

- `src/FarmMonitoring.Application/Features/TechnicalSupport/ServiceReportService.cs`.
- `src/FarmMonitoring.Infrastructure/Persistence/Repositories/ServiceReportRepository.cs`.
- `tests/FarmMonitoring.IntegrationTests/Mf03ReportVersionTests.cs` (mới).
- `tests/FarmMonitoring.IntegrationTests/DeviceIncidentTests.cs`: bổ sung ExecutedAt cho fixture đã thực hiện.
- `API.md`, `BUSINESS_RULES.md`.

Tái sử dụng PlanId/revision schema hiện có; không thêm migration hoặc thay FE.

## Kiểm chứng

- Release build: **pass, 0 warning/error**.
- **7 integration PostgreSQL pass**: 3 report/rework mới, 3 replacement regression, 1 incident workflow regression.
- **6 unit regression test pass**: DeviceIncidentTests và ServiceReportTests.
- Kiểm tra thiếu signed handover/test result, plan chưa execute, plan ID sai; keyed submit đồng thời chỉ tạo một report.
- Sửa hồ sơ tạo report mới cùng plan, không execute lại, không kế thừa confirmation; report cũ giữ nguyên.
- Additional work đòi plan mới đã execute; plan cũ/new rejected không được dùng lại để nộp report. Failed checks được lưu nhưng không đóng job.
- Regression replacement/closure và incident/rework/reopen vẫn pass.
- Lượt đầu test incident cũ thiếu ExecutedAt trong fixture EXECUTED; đã bổ sung dữ liệu fixture, không bỏ gate.
- `git diff --check`: pass. Cluster test riêng đã dừng.
- TRX integration cuối: `bao09_BILLY_2026-11-18_01_33_48_net10.0.trx` trong `BE/tests/FarmMonitoring.IntegrationTests/TestResults/`.

```powershell
.\scripts\Test-Postgres.ps1 -PostgresBin 'C:\Program Files\PostgreSQL\18\bin' -Configuration Release -NoRestore -Filter 'FullyQualifiedName~Mf03ReportVersionTests|FullyQualifiedName~Mf03ReplacementExecutionTests|FullyQualifiedName~DeviceIncidentTests|FullyQualifiedName~ServiceReportTests' -LogName mf03-017-reports.log
```

Log: `BE/.local/mf03-017-reports.log`.

## Giới hạn

- WorkKind là khai báo của người gửi, không tự suy luận từ nội dung mô tả thay đổi. UI chọn loại rework thuộc MF03-027; client cũ mặc định DOCUMENTATION.
- Client cũ không gửi planId vẫn được hỗ trợ nhưng backend chỉ gắn latest executed plan. FE mới cần gửi planId để bắt form cũ rõ ràng.
- Bản mới bị reject phải được giải quyết qua workflow phương án, không tự quay lại execution cũ.
- Test closure chỉ là regression kiểm tra failed checks và không thay lại thiết bị; kiểm tra toàn bộ Owner/Admin acceptance thuộc MF03-018.
- Không chạy browser E2E hoặc cập nhật database vận hành.
- Dừng để review. Tiếp theo khi được yêu cầu: **MF03-018 — Owner nghiệm thu, Admin đóng/reopen**.
