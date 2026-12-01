# MF03-012 — Phương án có phiên bản và kết luận Admin

Ngày: **17/11/2026**. Phạm vi: backend proposal/review; dừng trước MF03-013.

## Thay đổi

- Chẩn đoán/phương án tái sử dụng `note` bắt buộc và `handlingType`; response bổ sung alias `diagnosis`. Không tạo cột trùng nghĩa hoặc mất nội dung cũ.
- Bổ sung validators cho revision, note và ID tham chiếu. Sai `supersedesId` khi không có plan hiện hành trả 409, không bỏ qua rồi tạo version không liên kết.
- Bản đã duyệt không được sửa giá tại chỗ. Thay đổi đi qua proposal version mới chỉ rõ bản thay thế; giữ giá, quyết định và bằng chứng bản cũ, không sao chép consent.
- Admin không gửi lines thì duyệt đúng snapshot catalog đã chụp, kể cả catalog đổi giá/revision hoặc bị unpublish. Không truy vấn lại catalog rồi làm sai căn cứ giá.
- Dòng manual chưa có giá cần Admin nhập giá rõ ràng, kể cả giá 0. Catalog thiếu giá không được tự coi là miễn phí.
- Technician không quyết định bảo hành; Admin cần note, lý do từng dòng và evidence hợp lệ. Giá do BE tính, giới hạn miền giá/số thập phân.
- Snapshot thêm `grossVnd`, `warrantyCoveredVnd`, giữ `totalVnd` phải trả. Không thêm kho tổng quát hoặc thanh toán.

## File review

Tính từ `B:/KY9/GFA26SE110-backend/`:

- `src/FarmMonitoring.Application/Features/TechnicalSupport/ServicePlanContracts.cs`
- `src/FarmMonitoring.Application/Features/TechnicalSupport/ServicePlanValidators.cs` (mới)
- `src/FarmMonitoring.Application/Features/TechnicalSupport/OperationsService.cs`
- `src/FarmMonitoring.Infrastructure/Persistence/Repositories/ServicePlanWorkflow.cs`
- `tests/FarmMonitoring.IntegrationTests/Mf03PlanReviewTests.cs` (mới)
- `tests/FarmMonitoring.UnitTests/ServicePlanValidatorTests.cs` (mới)
- `API.md`, `BUSINESS_RULES.md`

Tái sử dụng version/decision/JSON snapshot schema đã có; không cần migration.

## Kiểm chứng

- Release build: **pass, 0 warning/error**.
- **4 integration PostgreSQL pass**: 2 plan/review mới và 2 read-model regression.
- **7 unit test pass**: 2 validator/snapshot mới và 5 service-job validator.
- Kiểm tra giá Technician gửi không được tin cậy; catalog đổi giá/unpublish vẫn giữ snapshot; không sửa lại bản đã duyệt; supersede giữ lịch sử; manual cần giá Admin; warranty cần evidence; hai Admin review đồng thời chỉ một winner.
- Unit test bổ sung ban đầu lỗi C# target-typed `new` khi gọi validator overload; đã sửa kiểu tường minh và lượt cuối pass.
- `git diff --check`: pass.
- PostgreSQL test riêng đã dừng; không thay đổi database vận hành.
- TRX integration cuối: `bao09_BILLY_2026-11-17_19_14_15_net10.0.trx` trong `BE/tests/FarmMonitoring.IntegrationTests/TestResults/`.

```powershell
.\scripts\Test-Postgres.ps1 -PostgresBin 'C:\Program Files\PostgreSQL\18\bin' -Configuration Release -NoRestore -Filter 'FullyQualifiedName~Mf03PlanReviewTests|FullyQualifiedName~Mf03ReadModelTests|FullyQualifiedName~ServicePlanValidatorTests|FullyQualifiedName~ServiceJobTests' -LogName mf03-012-plans.log
```

Log: `BE/.local/mf03-012-plans.log`.

## Giới hạn

- Test dùng fixture job IN_PROGRESS để cô lập plan/review; nhận việc/start đã kiểm tra ở MF03-010.
- Đây chưa phải bằng chứng toàn bộ Owner consent, cấp vật tư hoặc execution. Các bước đó thuộc MF03-013–016.
- Chẩn đoán là nội dung note bắt buộc, chưa tách riêng biểu mẫu chẩn đoán và hướng xử lý trên FE.
- Chưa chạy browser E2E; không áp dụng migration vào database vận hành.
- Dừng để review. Tiếp theo khi được yêu cầu: **MF03-013 — Owner duyệt chi phí đúng phiên bản**.
