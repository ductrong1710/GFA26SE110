# MF03-007 — Incident retry và liên kết job

Ngày: **17/11/2026**. Trạng thái: **hoàn thành phạm vi backend; chờ review**.

## Thay đổi

- Retry cùng `Idempotency-Key`, actor, endpoint và payload trả lại incident đã tạo, không nhân đôi incident, job hoặc notification. Chuẩn hóa chữ hoa/thường và dấu `/` cuối endpoint.
- Payload khác dùng lại key trả 409. Request lỗi không giữ key thành công; incident, receipt và notification rollback cùng transaction.
- Replay kiểm tra lại quyền hiện hành và quyền farm; không trả dữ liệu cho Owner đã bị thu hồi quyền. Response đọc tiến độ hiện tại, không phải bản sao bất biến của lần tạo.
- Giữ HTTP 201 và `Location` cho lần tạo/replay incident và job. CORS cho phép header `Idempotency-Key` từ origin đã cấu hình.
- Báo lỗi chưa rõ thiết bị vẫn được hỗ trợ. Admin phải xác định rental assignment hợp lệ trước khi tạo job; có thể tạo job `UNASSIGNED`.
- Chi tiết incident bổ sung `serviceJobStatus` cùng `serviceJobId`. Chặn farm không hoạt động, farm không khớp thiết bị, thiết bị đã trả và truy cập ngoài quyền.
- Header vẫn tùy chọn để tương thích client cũ; chỉ request có key mới có bảo đảm replay. UI Owner thuộc MF03-028.

## File review

Đường dẫn dưới đây tính từ `B:/KY9/GFA26SE110-backend/`:

- `src/FarmMonitoring.Api/Filters/Mf03IdempotencyFilter.cs`
- `src/FarmMonitoring.Api/Program.cs`
- `src/FarmMonitoring.Application/Features/TechnicalSupport/DeviceIncidentService.cs`
- `src/FarmMonitoring.Infrastructure/Persistence/Repositories/DeviceIncidentRepository.cs`
- `tests/FarmMonitoring.IntegrationTests/ApiFactory.cs`
- `tests/FarmMonitoring.IntegrationTests/Mf03IncidentRetryTests.cs`
- `API.md`, `BUSINESS_RULES.md`

Tái sử dụng `Mf03Commands`, receipt schema và transaction từ các bước trước; không thêm migration ở bước này.

## Kiểm chứng

- Release build: **pass, 0 warning/error**.
- **25 integration test pass** trên PostgreSQL riêng: 7 test HTTP incident mới, 13 audit/receipt, 4 route và 1 incident workflow regression.
- **4 unit test pass** trong filter incident.
- Test mới bao gồm retry đồng thời, payload conflict, mất quyền sau lần tạo, unknown-device → job chờ phân công, rollback khi notification lỗi, CORS preflight và header lặp.
- Đây là kết quả suite chọn lọc; không tuyên bố toàn hệ thống hết lỗi. Bốn trường hợp lỗi nghiệp vụ cũ trong baseline vẫn nằm ngoài bước này. Chưa chạy browser E2E hoặc triển khai vào database vận hành.

Log: `BE/.local/mf03-007-incidents.log`.
TRX integration: `bao09_BILLY_2026-11-17_13_57_35_net10.0.trx`; unit: `bao09_BILLY_2026-11-17_13_57_21_net10.0.trx`, trong thư mục `TestResults` tương ứng.

```powershell
.\scripts\Test-Postgres.ps1 -PostgresBin 'C:\Program Files\PostgreSQL\18\bin' -Configuration Release -NoRestore -Filter 'FullyQualifiedName~Mf03IncidentRetryTests|FullyQualifiedName~DeviceIncidentTests|FullyQualifiedName~Mf03AuditReceiptTests|FullyQualifiedName~Mf03SupplyRouteTests' -LogName mf03-007-incidents.log
```

**Dừng tại MF03-007 để review.** Bước kế tiếp khi được yêu cầu: MF03-008 — maintenance sinh job chờ Admin phân công.
