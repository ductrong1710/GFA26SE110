# MF03-024 — Frontend Admin nghiệm thu, lịch quay lại và audit

Ngày: **18/11/2026**. Phạm vi: FE Admin; dừng chờ review.

## Thay đổi

- Thêm JobReschedulePanel dùng chung cho service-jobs và installation-jobs trên trang hiện có, hiển thị lý do, ảnh, người yêu cầu, earliestAt, lịch cũ và lịch được duyệt.
- Admin chủ động tải gợi ý, chọn slot hoặc chỉnh giờ đi–đến–xong–về theo giờ Việt Nam. Chọn gợi ý không tự cập nhật lịch; chỉ nút duyệt mới POST quyết định.
- Duyệt gửi expectedRevision của job, request ID và toàn bộ lịch. Chặn giờ đến trước earliestAt hoặc khoảng thời gian không hợp lệ; từ chối chỉ cần lý do, không cần nhập lịch mới.
- Xử lý loading/error/retry/empty suggestions. 409 giữ lịch và lý do đang nhập, khóa quyết định cho đến khi tải lại job/request. POST thành công rồi GET refresh lỗi cũng không cho lặp quyết định cũ.
- ServiceTimeline gọi endpoint history phân trang, hiển thị action gốc từ backend, actor/time/note và snapshot lịch đầy đủ; thay danh sách history không phân trang trong ServiceJobsPage.
- ServiceReports hiển thị plan liên kết report và plan mới nhất. Chỉ hiện approve khi job OWNER_CONFIRMED và report có confirmedAt; nút còn bị khóa nếu checks thất bại, thiếu plan ID, không khớp latest plan hoặc plan chưa EXECUTED.
- 409 tại quyết định report giữ draft, khóa nút và cung cấp tải lại rõ ràng. Không có nút đóng tắt quy trình.
- Sửa thông báo approval: chỉ báo đã ghi nhận quyết định nghiệm thu, không báo rằng vừa thay thiết bị; replacement đã diễn ra ở execute theo MF03-016.

## File review

- `src/components/app/JobReschedulePanel.jsx` — mới.
- `src/components/app/ServiceTimeline.jsx` — mới.
- `src/components/app/ServiceReports.jsx`.
- `src/pages/app/ServiceJobsPage.jsx`.
- `src/pages/app/InstallationJobsPage.jsx`.
- `tests/service-admin-acceptance.test.jsx` — mới, 7 test (bao gồm hai loại job).
- `tests/service-reports.test.jsx` — fixture liên kết execution/Owner confirmation và kiểm tra 409.
- `package.json` — thêm test vào test:credentials.

## Kiểm chứng

- **19 test FE pass**, 4 file: service-admin-acceptance, service-reports, service-jobs, installation-jobs.
- Kiểm tra POST duyệt cho cả service/installation, chuyển giờ Việt Nam sang UTC, chọn gợi ý chưa POST, 409 khóa quyết định và giữ draft, reject không cần lịch, không có slot, earliestAt, role không có review controls, history trang 2.
- Kiểm tra Admin không approve khi thiếu xác nhận trên report hoặc liên kết execution sai; failed checks và report cũ vẫn bị chặn; toast nghiệm thu không giả lập replacement.
- `npm run build`: pass; còn cảnh báo bundle lớn hơn 500 kB.
- `npm run lint`: exit 0; hai cảnh báo có sẵn ở DataTable.jsx và PaperEvidence.jsx.
- `git diff --check`: pass; nhắc LF/CRLF ở test maintenance từ task trước, không có whitespace error.
- Logs: `.local/mf03-024-tests.log`, `.local/mf03-024-build.log`.

```powershell
npx vitest run tests/service-admin-acceptance.test.jsx tests/service-reports.test.jsx tests/service-jobs.test.jsx tests/installation-jobs.test.jsx --environment jsdom --pool=vmThreads --maxWorkers=1
npm run build
npm run lint
```

## Giới hạn

- Chưa chạy browser E2E/API thật hoặc full suite. Gate UI hỗ trợ thao tác; backend vẫn kiểm tra quyền hiện hành, vật tư chưa xử lý, pending visit, consent và concurrency.
- Request list của backend hiện không phân trang; chỉ ServiceTimeline dùng API history phân trang trong task này.
- Giao diện tạo yêu cầu quay lại của Technician thuộc MF03-027; task này chỉ thêm phần Admin xem/gợi ý/duyệt.
- Lịch sử MF-02 hiện có được giữ; không xây lại toàn bộ module installation.
- Không sửa BE, schema hoặc database vận hành.
- Tiếp theo khi được yêu cầu: **MF03-025 — Frontend Technician nhận/từ chối/bắt đầu công việc**.
