# MF03-016 — Ghi nhận thay thiết bị tại execute

Ngày bàn giao: **18/11/2026**. Trạng thái: **hoàn thành phạm vi backend replacement; chờ review**.

## Thay đổi

- Tái sử dụng transaction replacement tại execute: trả assignment cũ, giải phóng allocation cũ, tạo allocation/assignment mới, giữ lịch sử old/new và tiêu thụ vật tư.
- Chặn dữ liệu replacement thiếu plan đang thực hiện, sai handling type hoặc thiếu/nhiều target thay vì âm thầm bỏ qua.
- Chặn rental revision tràn số; sửa thông báo quyền Technician và hướng dẫn endpoint replacement trực tiếp đang bị vô hiệu hóa.
- Kiểm tra target khả dụng/scope ngay khi đề xuất. Đây không phải giữ chỗ; supply approval và execute vẫn kiểm tra lại dưới khóa.
- Giữ thiết bị cũ inactive/FAULTY_AWAITING_COLLECTION, không xóa hoặc tự đưa lại vào danh sách cấp phát.
- Final approval chỉ đánh dấu APPLIED, không thay thiết bị lần nữa.
- Cập nhật payload hai test replacement cũ với `handlingType=REPLACEMENT`; giữ kiểm tra loại thiết bị, sensor ngoài farm, target đang dùng và endpoint trực tiếp bị chặn.

## File review

Tính từ `B:/KY9/GFA26SE110-backend/`:

- `src/FarmMonitoring.Infrastructure/Persistence/Repositories/ServiceReplacementRepository.cs`.
- `src/FarmMonitoring.Infrastructure/Persistence/Repositories/ServicePlanWorkflow.cs`.
- `tests/FarmMonitoring.IntegrationTests/Mf03ReplacementExecutionTests.cs` (mới).
- `tests/FarmMonitoring.IntegrationTests/ServiceReplacementTests.cs`.
- `API.md`, `BUSINESS_RULES.md`.

Không thêm migration hoặc thay FE.

## Kiểm chứng

- Release build: **pass, 0 warning/error**.
- **8 integration PostgreSQL pass**: 3 replacement execution mới, 3 execution gate regression, 2 replacement type/scope regression.
- **1 unit regression test pass** trong ServiceReplacementTests.
- Execute keyed retry đồng thời chỉ thay một lần; currentDeviceCode đổi ngay trước khi báo cáo/nghiệm thu.
- Old assignment/allocation/history còn nguyên; vị trí lắp đặt được giữ; Admin approve report không tạo replacement thứ hai.
- Lỗi notification được tiêm sau các bước đổi thiết bị: rollback old/new assignment, allocation, device active flag, plan, supply và receipt; cùng key retry thành công sau khi bỏ lỗi.
- Mission RUNNING chặn thay thiết bị. Hai job cùng old assignment thực hiện đồng thời chỉ một winner.
- Lượt build đầu lỗi tên DbSet trong test; đã chuyển sang `Set<Mf03CommandReceipt>()`, lượt cuối pass.
- `git diff --check`: pass.

```powershell
.\scripts\Test-Postgres.ps1 -PostgresBin 'C:\Program Files\PostgreSQL\18\bin' -Configuration Release -NoRestore -Filter 'FullyQualifiedName~Mf03ReplacementExecutionTests|FullyQualifiedName~Mf03ExecutionGateTests|FullyQualifiedName~ServiceReplacementTests' -LogName mf03-016-replacement.log
```

Log: `BE/.local/mf03-016-replacement.log`. TRX integration: `bao09_BILLY_2026-11-17_19_29_43_net10.0.trx` trong `BE/tests/FarmMonitoring.IntegrationTests/TestResults/`. Tên artifact giữ nguyên theo lần chạy.

## Giới hạn

- Hai case replacement từng lỗi trong baseline nay pass. Case maintenance đã pass ở MF03-008. Case operational service-plan cũ chưa chạy lại; chưa tuyên bố full suite xanh.
- Test mới kiểm chứng execution UAV, mission RUNNING và closure không thay lần hai. Sensor/gateway được kiểm tra type/scope ở regression; không tuyên bố đã E2E mọi loại thiết bị hoặc toàn bộ recovery-flight scenarios.
- Race allocation MF-02/MF-03 đầy đủ thuộc MF03-021; không mở rộng ở bước này.
- Không chạy browser E2E, không áp dụng migration vào database vận hành. Cluster test riêng đã dừng.
- Dừng để review. Tiếp theo khi được yêu cầu: **MF03-017 — report gắn plan/execution và rework**.
