# MF03-029 — Owner duyệt phí, nghiệm thu và yêu cầu làm lại

Ngày: 19/11/2026. Hoàn thành trong phạm vi frontend task 029; dừng để review trước task 030.

## Thay đổi

- ServiceQuoteDecision hiển thị phiên bản và khoản Owner phải trả từ backend; tách rõ đồng ý chi phí và nghiệm thu, không thêm thanh toán trực tuyến. Ghi chú bắt buộc và được trim; không tự chọn từ chối nếu submit không có nút quyết định.
- Chỉ phiên bản mới nhất đang AWAITING_OWNER, có phí, tải thành công và đúng quyền mới có form quyết định. Phương án 0 đồng không cần Owner consent; bản APPROVED/REJECTED/SUPERSEDED không có thao tác duyệt lại.
- Gửi quyết định theo plan ID và expectedRevision của job. Đổi phiên bản hoặc chủ động tải lại bỏ draft cũ. Lỗi 403/404/409 khóa thao tác, giữ ghi chú cho đến khi tải lại; không tự gửi quyết định trên phiên bản mới.
- ServiceReports chỉ cho xác nhận report mới nhất gắn đúng latest executed plan. Owner có thể yêu cầu làm lại ở REPORT_SUBMITTED hoặc OWNER_CONFIRMED trước khi Admin đóng job, phù hợp backend hiện có.
- Nội dung nghiệm thu nhắc Admin là người phê duyệt cuối cùng. Không thêm quyền đóng job cho Owner. Các quyết định dùng report ID, job revision và ghi chú.
- Thêm khóa đồng bộ bằng ref cho thao tác ghi plan/report để tránh gửi lặp trong lúc request đang chạy. Tái sử dụng Idempotency-Key và scope backend hiện có.

## File sửa/tạo

- src/components/app/ServiceQuoteDecision.jsx
- src/components/app/ServicePlan.jsx
- src/components/app/ServiceReports.jsx
- tests/service-owner-decisions.test.jsx (mới)
- tests/service-reports.test.jsx: fixture Owner confirmation tham chiếu latest executed plan như API thật yêu cầu.
- package.json: bổ sung test mới vào lệnh test hiện có.
- docs/MF03_IMPLEMENTATION_PLAN.md

## Backend đã đối chiếu, không chỉnh sửa

- ServiceQuoteContracts/ServicePlanContracts: OwnerPlanDecision dùng expectedRevision, approve, note.
- ServicePlanWorkflow.OwnerDecisionAsync: Owner hiện hành, revision, Admin review, trạng thái AWAITING_OWNER và total > 0; trả danh sách plan sau quyết định.
- ServiceReportRepository: report mới nhất, quyền Owner, latest executed plan cho confirmation; Owner được request-rework trước khi đóng, kể cả sau xác nhận. Các gate vật tư/lịch quay lại và consent vẫn do backend kiểm tra trong transaction.

## Kiểm chứng

- **55 test pass, 7 file**, gồm service-owner-decisions, service-reports, service-plan, service-admin-acceptance, service-rework-return, service-execution, owner-service-progress.
- Ca mới: duyệt/từ chối phí, bản cũ, 0 đồng, stale quote, mất quyền, đổi version xóa draft, double submit, confirm đúng execution, rework trước/sau Owner confirm, report không đúng execution và mất quyền khi quyết định.
- npm run lint: không lỗi, hai cảnh báo có trước ở DataTable và PaperEvidence.
- npm run build: pass, vẫn có cảnh báo bundle lớn.
- git diff --check: pass; nhắc chuẩn hóa LF/CRLF ở các file test có trước.

```powershell
npx vitest run tests/service-owner-decisions.test.jsx tests/service-reports.test.jsx tests/service-plan.test.jsx tests/service-admin-acceptance.test.jsx tests/service-rework-return.test.jsx tests/service-execution.test.jsx tests/owner-service-progress.test.jsx --environment jsdom --pool=vmThreads --maxWorkers=1
npm run lint
npm run build
```

## Giới hạn và bước tiếp theo

- Test component dùng API mock, chưa chạy browser E2E hoặc full suite trong task này. Không khẳng định toàn hệ thống hết lỗi thực tế.
- Không sửa BE, database, migration hoặc routing. Quyền Owner hiện có được tái sử dụng; mọi API vẫn phải kiểm tra quyền và trạng thái tại backend.
- Pending vật tư/lịch quay lại và consent ở bước nghiệm thu có thể trả conflict từ backend; UI giữ ghi chú và yêu cầu tải lại, không tự retry quyết định.
- Tiếp theo khi được yêu cầu: **MF03-030 — Integration, authorization và concurrency trên PostgreSQL**.
