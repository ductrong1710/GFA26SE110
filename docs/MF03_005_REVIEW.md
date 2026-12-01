# MF03-005 — Phase 1: lịch lại, audit và idempotency

Ngày: **17/11/2026**. Trạng thái: **hoàn thành phạm vi schema/audit của task; chờ review**.

## Thay đổi

- Giữ XOR FK: một request chỉ trỏ tới service job hoặc installation job; một request PENDING trên mỗi job.
- Thêm `OriginalJobRevision` nullable cho lịch cũ; request mới ghi revision thật khi gửi yêu cầu. Không backfill giá trị giả cho lịch sử cũ.
- Constraint yêu cầu revision dương, lý do không trống, lịch cũ/mới đúng thứ tự; APPROVED/REJECTED có reviewer, thời điểm và ghi chú. Approved phải có ngày đến và hoàn thành, không sớm hơn `EarliestAt`.
- Ghi thông tin duyệt trước lần SaveChanges chuyển status để request không ở trạng thái APPROVED thiếu reviewer, kể cả trong transaction lồng nhau.
- Thêm departure/return vào service history; cập nhật history writer service và installation để giữ đủ lịch đi–đến–xong–về.
- Maintenance history có snapshot trước/sau. Sửa writer để lưu dữ liệu thực tế đã chuẩn hóa và revision mới; snapshot sau disable ghi `Enabled=false`.
- Receipt giữ unique actor/operation/key; bổ sung constraint key 8–100 ký tự, không control character, operation không trống, hash hex 64 ký tự, HTTP status thành công 2xx. Không lưu token hay payload ảnh trong receipt.

## File review

Tiền tố `BE/` là `B:/KY9/GFA26SE110-backend/`.

| Nhóm | File |
|---|---|
| Entity | `BE/src/FarmMonitoring.Domain/Entities/JobRescheduleRequest.cs`, `MaintenanceScheduleHistory.cs`, `ServiceJob.cs` |
| Mapping | `BE/src/FarmMonitoring.Infrastructure/Persistence/Configurations/JobRescheduleRequestConfiguration.cs`, `MaintenanceScheduleHistoryConfiguration.cs`, `Mf03CommandReceiptConfiguration.cs`, `ServiceJobConfiguration.cs` |
| Migration | `BE/src/FarmMonitoring.Infrastructure/Persistence/Migrations/20261117063642_Mf03AuditReceiptConstraints.cs`, `.Designer.cs`, `AppDbContextModelSnapshot.cs` |
| Writer lịch lại/policy | `BE/src/FarmMonitoring.Infrastructure/Persistence/Repositories/JobRescheduleWorkflow.cs`, `MaintenanceScheduleRepository.cs` |
| Writer history | Cùng thư mục repositories: `ServiceJobRepository.cs`, `ServiceReportRepository.cs`, `ServiceReplacementRepository.cs`, `OperationsRepository.cs`, `InstallationJobRepository.cs`, `InstallationReportRepository.cs`, `InstallationDeviceRepository.cs` |
| Test | `BE/tests/FarmMonitoring.IntegrationTests/Mf03AuditReceiptTests.cs` |
| Tài liệu | `BE/DATABASE.md`, `BE/BUSINESS_RULES.md` |

## Kiểm chứng

**BE Release build pass**, 0 warning/error. **21 integration pass / 0 fail qua hai lượt không trùng test; 4 unit pass / 0 fail**.

- Lượt chính: 19 integration + 4 unit.
- Lượt bổ sung: 2 integration (duyệt lịch lại installation và regression installation cũ).
- Trong đó 13 case mới kiểm tra schema, policy audit, receipt, rollback và duyệt lịch lại.
- Request không có job hoặc trỏ cả hai loại bị chặn. Hai pending request cùng job bị chặn ở cả MF-02/MF-03. Lịch đã duyệt giữ snapshot cũ, cho phép request mới.
- Hai command đồng thời trên hai scope/connection với cùng key chỉ tạo một side effect và một receipt; payload khác ném conflict. Replay gọi lại kiểm tra scope và truyền đúng lỗi từ chối.
- Exception sau khi đã SaveChanges side effect rollback cả dữ liệu và receipt.
- Policy update/disable lưu before/after đúng; lịch lại MF-02 chưa duyệt không thay lịch, duyệt xong lưu actor và lịch đi/về trong history.
- `git diff --check` pass. Không sửa FE trong task này.

```powershell
.\scripts\Test-Postgres.ps1 -PostgresBin 'C:\Program Files\PostgreSQL\18\bin' `
  -Configuration Release -NoRestore `
  -Filter 'FullyQualifiedName~Mf03AuditReceiptTests|FullyQualifiedName~MaintenanceScheduleApiTests|FullyQualifiedName~DeviceIncidentTests|FullyQualifiedName~Mf03SupplyRouteTests' `
  -LogName mf03-005-schema.log
```

Lệnh trên chạy lại hiện sẽ bao gồm cả case installation review đã bổ sung sau lượt chính. Lượt bổ sung đã chạy riêng với filter:

```text
FullyQualifiedName~Installation_review_saves_actor_and_old_schedule_with_approved_visit|FullyQualifiedName~Installation_uses_paper_contract_next_day_rental_and_admin_can_change_busy_technician
```

Log local: `BE/.local/mf03-005-schema.log`, `BE/.local/mf03-005-installation.log`.
TRX integration: `bao09_BILLY_2026-11-17_13_38_10_net10.0.trx` và `bao09_BILLY_2026-11-17_13_39_25_net10.0.trx` trong `BE/tests/FarmMonitoring.IntegrationTests/TestResults/`.

## Giới hạn và điểm dừng

- Chỉ áp migration vào PostgreSQL test riêng; database vận hành chưa thay đổi. Các cluster test đã tắt, file mật khẩu tạm đã xóa.
- Receipt được kiểm chứng ở tầng command/transaction; chưa coi mọi endpoint HTTP đã hoàn thiện idempotency, CORS hoặc replay scope. Các adapter HTTP và hành vi từng command cần tiếp tục ở 007–021/030.
- Audit snapshot mới không chứng minh mọi transition tương lai đã đầy đủ old/new state hoặc liên kết report/plan/request. Read model/history DTO, pagination và chi tiết từng action tiếp tục ở 011/012–021.
- Gợi ý slot chưa phải reservation; chưa kiểm chứng đủ race lịch MF-02/MF-03 hoặc browser E2E.
- Dữ liệu lịch sử thiếu snapshot vẫn null. Preflight, upgrade và downgrade bảo toàn audit thuộc **006**; chưa phê duyệt rollout.
- Bốn lỗi nghiệp vụ cũ vẫn được ghi nhận riêng theo yêu cầu của người phụ trách; không sửa ngoài phạm vi lượt này.
- **Dừng sau 005**. Task tiếp theo khi được yêu cầu: **MF03-006 — migration, compatibility và preflight dữ liệu cũ**.
