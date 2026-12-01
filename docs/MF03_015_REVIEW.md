# MF03-015 — Điều kiện thực hiện phương án

Ngày: **17/11/2026**. Trạng thái: **hoàn thành phạm vi backend execution gates; chờ review**.

## Thay đổi

- Execute yêu cầu Technician hiện hành đã chấp nhận assignment, job IN_PROGRESS/REWORK và không có yêu cầu lịch quay lại pending.
- Giữ ngoại lệ migration: assignment hiện hành `LEGACY` có `IsLegacyImport` được tiếp tục công việc cũ đang làm, theo MF03-006. Không áp dụng cho invitation mới.
- Plan phải là version mới nhất, APPROVED, có reviewer/time của Admin, chưa từng ghi executed timestamp. Có phí phải có consent đúng Owner hiện hành.
- Vật tư cần đúng Technician nhận, thông tin Admin duyệt/thời điểm nhận, đủ từng dòng/số lượng theo plan và chưa sử dụng. Replacement gồm thêm dòng serial số 0.
- Chặn revision tràn số. Consume và execution vẫn trong cùng transaction/lock; không mở endpoint thay thiết bị trực tiếp.
- Fixture consent regression được bổ sung assignment ACCEPTED thật trong DB thay vì chỉ gán nhãn job IN_PROGRESS.

## File review

Tính từ `B:/KY9/GFA26SE110-backend/`:

- `src/FarmMonitoring.Application/Features/TechnicalSupport/ServiceExecutionValidator.cs` (mới).
- `src/FarmMonitoring.Application/Features/TechnicalSupport/OperationsService.cs`.
- `src/FarmMonitoring.Infrastructure/Persistence/Repositories/ServicePlanWorkflow.cs`.
- `tests/FarmMonitoring.IntegrationTests/Mf03ExecutionGateTests.cs` (mới).
- `tests/FarmMonitoring.IntegrationTests/Mf03OwnerQuoteTests.cs` (fixture prerequisite).
- `API.md`, `BUSINESS_RULES.md`.

Không thêm migration hoặc thay FE.

## Kiểm chứng

- Release build: **pass, 0 warning/error**.
- **7 integration PostgreSQL pass**: 3 execution gate mới, 3 Owner quote regression, 1 incident workflow regression.
- **6 unit regression test pass**: DeviceIncidentTests và ServicePlanValidatorTests.
- Kiểm tra sai Technician, chưa accept, thiếu thông tin Admin review, pending reschedule, plan cũ, chưa nhận vật tư, số lượng nhận sai, revision sai.
- Keyed execute đồng thời chỉ tiêu thụ một lần, chỉ một history PLAN_EXECUTED; unkeyed execute lại bị chặn.
- Execute cạnh tranh với sửa plan hoặc reassign: đúng một thao tác thành công; không ghi đè execution bằng revision cũ.
- Consent có phí, từ chối phí, miễn phí và incident/rework regression vẫn pass.
- `git diff --check`: pass.

```powershell
.\scripts\Test-Postgres.ps1 -PostgresBin 'C:\Program Files\PostgreSQL\18\bin' -Configuration Release -NoRestore -Filter 'FullyQualifiedName~Mf03ExecutionGateTests|FullyQualifiedName~Mf03OwnerQuoteTests|FullyQualifiedName~DeviceIncidentTests|FullyQualifiedName~ServicePlanValidatorTests' -LogName mf03-015-execution.log
```

Log: `BE/.local/mf03-015-execution.log`. TRX integration: `bao09_BILLY_2026-11-17_19_25_35_net10.0.trx` trong `BE/tests/FarmMonitoring.IntegrationTests/TestResults/`.

## Giới hạn

- Các gate lỗi được tạo bằng fixture có chủ đích để xác nhận backend từ chối trạng thái không nhất quán; không phải thao tác UI được hỗ trợ.
- Chưa chứng minh luồng thay thiết bị vật lý/rollback allocation đã đầy đủ; đó là MF03-016.
- Chưa chạy browser E2E hoặc thay database vận hành. Cluster test riêng đã dừng.
- Dừng để review. Tiếp theo khi được yêu cầu: **MF03-016 — ghi nhận thay thiết bị ngay lúc thực hiện**.
