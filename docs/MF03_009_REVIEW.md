# MF03-009 — Availability theo lịch công tác và blacklist

Ngày: **17/11/2026**. Trạng thái: **hoàn thành phạm vi backend availability; chờ review**.

## Thay đổi

- API `GET /api/operations/available-technicians` nhận thêm `departureAt`, `returnAt`; giữ `from` là đến sửa, `to` là xong việc. Khoảng chiếm lịch gồm cả đi/về nếu có.
- Kiểm tra thứ tự ngày giờ, biên timestamp an toàn khi cộng đệm; hỗ trợ nhiều ngày, giữ giới hạn truy vấn 366 ngày cho khoảng chiếm lịch.
- `excludeType` và `excludeId` phải đi cùng nhau, ID dương và job tồn tại. SERVICE context loại người từng REJECTED cùng job ngay trong truy vấn ứng viên.
- Tái sử dụng `TechnicianCalendar` và writer hiện có: kiểm tra cả MF-02/MF-03, đệm 30 phút; khoảng cách đúng 30 phút hợp lệ. Không tạo thuật toán lịch thứ hai.
- Danh sách chỉ gồm Technician hiện hành, active. Generic availability không có context job không chứng minh người đó đủ điều kiện nhận job cụ thể.
- Giữ kiểm tra lại tại thời điểm phân công; danh sách rảnh không giữ chỗ. Sửa thông báo validator còn ghi giới hạn 24 giờ dù logic đã cho nhiều ngày.

## File review

Tính từ `B:/KY9/GFA26SE110-backend/`:

- `src/FarmMonitoring.Api/Controllers/OperationsController.cs`
- `src/FarmMonitoring.Application/Features/TechnicalSupport/OperationsService.cs`
- `src/FarmMonitoring.Application/Features/TechnicalSupport/ServiceSchedulingContracts.cs` (mới)
- `src/FarmMonitoring.Application/Features/TechnicalSupport/ServiceJobService.cs`
- `src/FarmMonitoring.Infrastructure/Persistence/Repositories/OperationsRepository.cs`
- `tests/FarmMonitoring.IntegrationTests/Mf03AvailabilityTests.cs` (mới)
- `tests/FarmMonitoring.UnitTests/ServiceSchedulingTests.cs` (mới)
- `API.md`, `BUSINESS_RULES.md`

Không thêm migration hoặc thay đổi FE. `TechnicianCalendar` và assignment writers được kiểm thử qua API, không viết lại.

## Kiểm chứng

- Release solution build: **pass, 0 warning/error**.
- **3 integration PostgreSQL pass**: lịch bao nhau/đi nhiều ngày, biên trước/đúng/sau 30 phút ở cả hai phía cho MF-02 và MF-03; job terminal; tự loại reservation; blacklist đúng job; role/inactive; context và travel sai; slot bị chiếm sau khi đọc; phân công nhiều ngày thành công.
- **7 unit test pass**: 5 validator service job và 2 interval/UTC/biên timestamp. Không cộng trùng 5 test chạy trong cả hai lượt.
- `git diff --check`: pass.
- Log integration: `BE/.local/mf03-009-availability.log`.
- TRX integration: `bao09_BILLY_2026-11-17_14_11_21_net10.0.trx` trong `BE/tests/FarmMonitoring.IntegrationTests/TestResults/`.

```powershell
.\scripts\Test-Postgres.ps1 -PostgresBin 'C:\Program Files\PostgreSQL\18\bin' -Configuration Release -NoRestore -Filter 'FullyQualifiedName~Mf03AvailabilityTests|FullyQualifiedName~ServiceJobTests|FullyQualifiedName~ServiceSchedulingTests' -LogName mf03-009-availability.log
```

## Giới hạn và bước tiếp theo

- PostgreSQL test riêng đã dừng sau khi chạy; không cập nhật database vận hành. Chưa chạy browser E2E.
- Kiểm thử slot bị chiếm là stale-read integration; race hai Admin phân công đồng thời và toàn bộ accept/reject/reopen thuộc MF03-010/030, chưa tuyên bố hoàn thành.
- UI chọn lịch thuộc MF03-022; không đổi route hoặc giao diện trong bước này.
- Dừng để review. Bước kế tiếp: **MF03-010 — assign, accept, reject và start**.
