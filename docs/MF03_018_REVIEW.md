# MF03-018 — Owner nghiệm thu, Admin đóng/reopen

Ngày: **18/11/2026**. Phạm vi: backend acceptance/closure/reopen; chờ review.

## Thay đổi

- Confirm/approve kiểm tra report mới nhất gắn latest EXECUTED plan có executedAt; không chỉ tin status job.
- Chặn nghiệm thu nếu còn pending return visit hoặc vật tư REQUESTED/APPROVED/RECEIVED chưa xử lý. Có phí cần consent của Owner liên kết.
- Admin chỉ đóng khi report đã được Owner hiện hành, active, còn quyền farm xác nhận; giữ kiểm tra signed handover và kết quả đạt.
- Owner request-rework gửi thêm thông báo Admin; giữ quyết định và history, không làm mất confirmation cũ trong audit nhưng report mới phải xác nhận lại.
- Revision guard chặn tràn số. Tái sử dụng transaction/revision/receipt để close và resolve incident một lần.
- Reopen dùng endpoint assignment hiện có: giữ blacklist/history/report cũ, yêu cầu nhận việc lại. Report đã duyệt trước đó không đóng được job vừa reopen.

## File review

Tính từ `B:/KY9/GFA26SE110-backend/`:

- `src/FarmMonitoring.Infrastructure/Persistence/Repositories/ServiceReportRepository.cs`.
- `tests/FarmMonitoring.IntegrationTests/Mf03AcceptanceTests.cs` (mới).
- `API.md`, `BUSINESS_RULES.md`.

Không đổi schema hoặc FE. Reopen/blacklist tái sử dụng code đã kiểm tra ở MF03-010.

## Kiểm chứng

- Release build: **pass, 0 warning/error**.
- **14 integration PostgreSQL pass**: 4 acceptance mới, 3 report/rework, 3 replacement, 3 assignment, 1 incident regression.
- **6 unit regression test pass**: DeviceIncidentTests và ServiceReportTests.
- Kiểm tra Admin không đóng trước Owner; Owner/Technician/Owner khác không vượt quyền; mất membership chặn final approve.
- Keyed close đồng thời không nhân history/notification; confirm/rework và approve/return đồng thời chỉ một winner.
- Owner yêu cầu làm lại → report mới → xác nhận mới → Admin đóng; report cũ không được dùng thay.
- Pending supply, pending visit và report thiếu liên kết execution đều chặn confirm; giải quyết các blocker thì confirm được.
- Reopen giữ report đã duyệt nhưng bắt accept lại; regression incident resolve/reopen, blacklist và replacement không chạy lần hai vẫn pass.
- `git diff --check`: pass. PostgreSQL test riêng đã dừng.
- TRX integration cuối: `bao09_BILLY_2026-11-18_01_37_23_net10.0.trx` trong `BE/tests/FarmMonitoring.IntegrationTests/TestResults/`.

```powershell
.\scripts\Test-Postgres.ps1 -PostgresBin 'C:\Program Files\PostgreSQL\18\bin' -Configuration Release -NoRestore -Filter 'FullyQualifiedName~Mf03AcceptanceTests|FullyQualifiedName~Mf03ReportVersionTests|FullyQualifiedName~Mf03ReplacementExecutionTests|FullyQualifiedName~Mf03AssignmentWorkflowTests|FullyQualifiedName~DeviceIncidentTests|FullyQualifiedName~ServiceReportTests' -LogName mf03-018-acceptance.log
```

Log: `BE/.local/mf03-018-acceptance.log`.

## Giới hạn

- Các fixture trạng thái không nhất quán dùng để kiểm tra gate; không phải thao tác UI hợp lệ.
- Test scope là backend API/PostgreSQL, chưa chạy browser E2E. Không tuyên bố full suite xanh.
- Khi cùng Owner được khôi phục membership, confirmation cũ vẫn là audit hợp lệ nếu report/plan không đổi; đổi Owner hợp đồng không kế thừa confirmation của người cũ.
- Không thay database vận hành hoặc thêm migration.
- Dừng để review. Tiếp theo khi được yêu cầu: **MF03-019 — yêu cầu quay lại do thiếu/hỏng thiết bị (dependency MF-02)**.
