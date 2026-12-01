# MF03-025 — Technician nhận, từ chối và bắt đầu công việc

Ngày: **18/11/2026**. Phạm vi: Frontend Technician; dừng chờ review.

## Thay đổi

- ServiceAssignmentResponse dùng currentAssignment (fallback danh sách assignment hiện hành), kiểm tra đúng Technician, trạng thái ASSIGNED và quyết định PENDING. Tôn trọng assignmentActions backend trả về.
- Hiển thị loại việc, thiết bị, farm, mô tả/vị trí, ghi chú Admin và snapshot đi–đến–xong–về trước khi phản hồi.
- Nhận/từ chối gửi đúng assignment ID và expectedRevision; bắt buộc ghi chú không chỉ khoảng trắng. Chặn double click trong lúc request đang chạy và sau khi quyết định đã thành công.
- 409 giữ lý do, khóa thao tác và yêu cầu tải lại phân công. Không tự gửi lại quyết định cho assignment mới.
- 403/404 đóng chi tiết đã mất quyền và tải lại danh sách. Sau từ chối, giữ thông báo xác nhận, xóa jobId khỏi URL và không GET lại job vừa từ chối.
- Sau accept, tải lại job rồi mới cho start. Start yêu cầu current assignment ACCEPTED, đúng Technician, job ACCEPTED và action START nếu backend cung cấp danh sách action.
- Start gặp 409 khóa nút cho đến khi tải lại; nếu action START bị thu hồi sau reload thì nút biến mất.
- Không thay đổi quyền backend hoặc quy tắc blacklist theo job.

## File review

- `src/components/app/ServiceAssignmentResponse.jsx`
- `src/pages/app/ServiceJobsPage.jsx`
- `tests/service-assignment-response.test.jsx` — mới, 8 test.
- `tests/service-jobs.test.jsx` — bổ sung currentAssignment/assignmentActions vào fixture accepted.
- `package.json` — thêm test mới vào test:credentials.

## Kiểm chứng

- **18 test FE pass**, 3 file: service-assignment-response, service-jobs, technician-schedule.
- Kiểm tra accept/reject đúng URL và revision; note trắng không POST; double click; 409 giữ draft; Technician khác/assignment cũ/action không được phép; reject không GET lại chi tiết và xóa deep link; accept rồi start dùng revision mới; 403 thoát chi tiết; start 409 và action START bị thu hồi.
- `npm run build`: pass; vẫn có cảnh báo bundle lớn.
- `npm run lint`: exit 0; hai cảnh báo cũ ở DataTable.jsx và PaperEvidence.jsx.
- `git diff --check`: pass; Git nhắc LF/CRLF của test maintenance từ task trước.
- Logs: `.local/mf03-025-tests.log`, `.local/mf03-025-build.log`.

```powershell
npx vitest run tests/service-assignment-response.test.jsx tests/service-jobs.test.jsx tests/technician-schedule.test.jsx --environment jsdom --pool=vmThreads --maxWorkers=1
npm run build
npm run lint
```

## Giới hạn

- Component tests dùng API mock; chưa chạy browser E2E hoặc full suite.
- Backend vẫn quyết định quyền hiện hành, trạng thái và concurrency. Action hints không thay thế kiểm tra backend.
- Sau tải lại phân công, component gắn theo job revision nên ghi chú cũ không tự chuyển thành quyết định cho lượt mới.
- Không sửa BE, database hoặc migration.
- Tiếp theo khi được yêu cầu: **MF03-026 — Technician phương án, nhận vật tư và thực hiện**.
