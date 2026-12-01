# MF03-013 — Owner duyệt chi phí đúng phiên bản

Ngày: **17/11/2026**. Phạm vi: backend Owner consent; dừng trước MF03-014.

## Thay đổi

- Validator riêng yêu cầu revision hợp lệ và note quyết định không rỗng, tối đa 2000 ký tự.
- Owner chỉ quyết định plan AWAITING_OWNER có phí và có thông tin Admin đã duyệt. `planId` xác định đúng version; `expectedRevision` là revision job.
- Giữ gate current role, Owner trên hợp đồng và membership farm. Admin/Technician/Owner khác không quyết định thay.
- Chỉ thực hiện phương án có phí khi consent đúng plan và người đã đồng ý vẫn là Owner hiện hành, active, có quyền farm. Ảnh giấy ký không bỏ qua gate này.
- Plan 0 đồng cần Admin duyệt nhưng không tạo sự kiện Owner duyệt phí.
- Tái sử dụng receipt/transaction/decision/history. Retry cùng key không nhân đôi quyết định/thông báo; replay vẫn kiểm tra quyền hiện hành.
- Version mới không sao chép consent; quyết định gửi vào plan cũ không tác động bản mới.

## File review

Đường dẫn tính từ `B:/KY9/GFA26SE110-backend/`:

- `src/FarmMonitoring.Application/Features/TechnicalSupport/ServiceQuoteContracts.cs` (mới).
- `src/FarmMonitoring.Application/Features/TechnicalSupport/OperationsService.cs`.
- `src/FarmMonitoring.Infrastructure/Persistence/Repositories/ServicePlanWorkflow.cs`.
- `tests/FarmMonitoring.IntegrationTests/Mf03OwnerQuoteTests.cs` (mới).
- `API.md`, `BUSINESS_RULES.md`.

Không đổi schema, không thêm thanh toán trực tuyến. UI Owner thuộc MF03-029.

## Kiểm chứng

- Release build: **pass, 0 warning/error**.
- **5 integration PostgreSQL pass**: 3 Owner quote mới và 2 Admin plan review regression.
- **2 unit test pass** trong ServicePlanValidatorTests.
- `git diff --check`: pass.
- PostgreSQL test riêng đã dừng; không cập nhật database vận hành.
- TRX integration cuối: `bao09_BILLY_2026-11-17_19_18_44_net10.0.trx` trong `BE/tests/FarmMonitoring.IntegrationTests/TestResults/`.

```powershell
.\scripts\Test-Postgres.ps1 -PostgresBin 'C:\Program Files\PostgreSQL\18\bin' -Configuration Release -NoRestore -Filter 'FullyQualifiedName~Mf03OwnerQuoteTests|FullyQualifiedName~Mf03PlanReviewTests|FullyQualifiedName~ServicePlanValidatorTests' -LogName mf03-013-ownerquote.log
```

Log: `BE/.local/mf03-013-ownerquote.log`.

Test bao gồm có phí chưa consent bị chặn dù có giấy ký, Owner khác/role khác bị từ chối, blank note/max revision, keyed retry đồng thời, key khác payload, mất membership chặn replay và execution, Owner reject, phương án 0 đồng, approve/reject tranh nhau và version mới cần consent mới. Kiểm tra DB chỉ có một decision/history và đúng số notification.

Lượt đầu phát hiện lỗi dịch LINQ trong gate Owner hiện hành: gọi helper query với navigation expression không dịch được thành SQL. Đã chuyển sang dùng ID Owner trong snapshot để tạo subquery ngoài predicate; vẫn kiểm tra Owner trên contract khớp ID này.

## Giới hạn

- Fixture bắt đầu tại IN_PROGRESS để cô lập quote; không thay bằng chứng luồng nhận việc ở MF03-010.
- Execute test chỉ dùng LABOR để kiểm tra consent, không chứng minh luồng vật tư/thay thiết bị MF03-014–016 đã hoàn thành.
- Consent cũ không tự bị xóa khi membership thay đổi. Nếu membership cùng Owner được khôi phục, consent đó có thể dùng tiếp; đổi Owner hợp đồng không dùng được consent của người cũ.
- Chưa chạy browser E2E. Không tuyên bố toàn bộ suite hết lỗi.
- Dừng để review. Tiếp theo khi được yêu cầu: **MF03-014 — yêu cầu, duyệt và nhận vật tư**.
