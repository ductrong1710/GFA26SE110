# MF03-014 — Yêu cầu, duyệt, nhận và trả vật tư

Ngày: **17/11/2026**. Trạng thái: **hoàn thành phạm vi backend supply; chờ review**.

## Thay đổi

- Tái sử dụng endpoints và workflow supply hiện có, không tách thêm controller/service trùng trách nhiệm.
- Bổ sung validators cho job revision, plan ID và note; chặn supply revision tràn số.
- Request chỉ theo plan APPROVED và có consent nếu phải trả phí. Backend lấy số lượng từ quote; FE không tự tăng số lượng cấp/nhận.
- Admin không duyệt yêu cầu của Technician đã bị thay. Yêu cầu cũ phải cancel, người mới tạo request mới.
- Receive yêu cầu đúng Technician hiện hành/requester và Admin đã duyệt; kiểm tra lại target thiết bị còn active/khả dụng.
- Return do Admin xác nhận, chỉ cho vật tư chưa dùng; không trả lượng đã sử dụng dưới tên unused.
- Response supply thêm version plan, target IDs và mã thiết bị; thứ tự dòng ổn định theo plan line number.
- Tái sử dụng shared reservation lock, history, notification, receipt và constraint số lượng hiện có.

## File review

Tính từ `B:/KY9/GFA26SE110-backend/`:

- `src/FarmMonitoring.Application/Features/TechnicalSupport/ServiceSupplyValidators.cs` (mới).
- `src/FarmMonitoring.Application/Features/TechnicalSupport/OperationsService.cs`.
- `src/FarmMonitoring.Infrastructure/Persistence/Repositories/ServiceSupplyWorkflow.cs`.
- `tests/FarmMonitoring.IntegrationTests/Mf03SupplyWorkflowTests.cs` (mới).
- `API.md`, `BUSINESS_RULES.md`.

Không thêm migration, quản lý tồn kho tổng quát hoặc thanh toán.

## Kiểm chứng

- Release build: **pass, 0 warning/error**.
- **10 integration PostgreSQL pass**: 3 supply workflow mới, 3 Owner quote regression, 4 route regression.
- **2 unit test pass** trong ServicePlanValidatorTests (regression, không gọi là unit coverage mới của supply).
- Hai request tạo cùng revision chỉ một winner; số lượng client tự gửi không ghi đè plan.
- Nhận trước duyệt bị chặn; Technician không tự duyệt; người khác không nhận; keyed receive retry không nhân history/số lượng.
- Khi đang giữ vật tư, reassign bị chặn; Technician không tự xác nhận trả; Admin return giữ số lượng đã nhận trong lịch sử.
- Hai request duyệt cùng serial đồng thời chỉ một winner; receive bị chặn khi serial inactive; Admin nhận lại thiết bị giải phóng reservation cho job còn lại.
- Supersede hủy request chưa nhận; request của Technician cũ không được duyệt sau reassign.
- `git diff --check`: pass.

```powershell
.\scripts\Test-Postgres.ps1 -PostgresBin 'C:\Program Files\PostgreSQL\18\bin' -Configuration Release -NoRestore -Filter 'FullyQualifiedName~Mf03SupplyWorkflowTests|FullyQualifiedName~Mf03OwnerQuoteTests|FullyQualifiedName~Mf03SupplyRouteTests|FullyQualifiedName~ServicePlanValidatorTests' -LogName mf03-014-supply.log
```

Log: `BE/.local/mf03-014-supply.log`. TRX integration: `bao09_BILLY_2026-11-17_19_22_22_net10.0.trx` trong `BE/tests/FarmMonitoring.IntegrationTests/TestResults/`.

## Giới hạn

- V1 duyệt/nhận toàn request; không giao một phần. Dòng 0 của replacement biểu diễn một serial, tách khỏi các dòng giá DEVICE/COMPONENT, không phải cấp thêm thiết bị thứ hai.
- Trường reviewer/note trên request phản ánh thao tác Admin gần nhất; history job giữ actor/note của các lần duyệt/trả trước.
- Test race ở bước này là giữa hai job service. Regression allocation MF-02 và race MF-02/MF-03 đầy đủ thuộc MF03-021; chưa tuyên bố đã chạy.
- Fixture bắt đầu ở IN_PROGRESS để cô lập supply. Chưa kiểm chứng toàn bộ thay thiết bị/report/acceptance.
- Chưa sửa FE, chưa chạy browser E2E hoặc thay database vận hành. PostgreSQL test riêng đã dừng.
- Dừng để review. Tiếp theo khi được yêu cầu: **MF03-015 — kiểm tra đầy đủ điều kiện thực hiện phương án**.
