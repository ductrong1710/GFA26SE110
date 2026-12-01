# MF03-027 — Technician Service Report, rework và yêu cầu quay lại

Ngày: **18/11/2026**. Phạm vi: FE Technician; dừng chờ review.

## Thay đổi

- ServiceReportForm nhận plan đang EXECUTED từ ServicePlan, gửi planId và workKind với job expectedRevision; không nộp báo cáo cho plan chưa thực hiện.
- Rework tải report mới nhất và lý do trả về. Phân biệt DOCUMENTATION (bổ sung hồ sơ) và ADDITIONAL_WORK (công việc bổ sung); trường hợp công việc mới bị khóa nếu vẫn dùng plan của report cũ.
- Báo cáo mới là phiên bản độc lập do backend tạo; không sao chép xác nhận Owner cũ. Form hiển thị plan/version đang báo cáo.
- 409/403/404 giữ nội dung/ảnh và khóa report; có nút tải lại job/execution, ghi rõ bỏ bản nháp. Theo dõi upload riêng từng nhóm ảnh để không mở submit khi nhóm khác vẫn đang đọc.
- JobReturnVisitForm dùng chung MF-02/MF-03: mô tả thiếu/hỏng kèm code/serial, bằng chứng ảnh bắt buộc, earliestAt trong năm tới, nhập giờ Việt Nam và gửi UTC.
- Tạo request không đổi lịch chính thức. Khi pending, panel hiển thị đang chờ Admin và ẩn form tạo thêm. Sau duyệt dùng lại phần hiển thị lịch cũ/lịch được duyệt từ MF03-024.
- Cho Technician đúng job truy cập panel trên hai trang hiện có; vẫn không có nút Admin approve/reject đối với Technician.
- Service và Installation report kiểm tra request pending trước khi cho nộp hoàn thành; khi lỗi tải danh sách cũng khóa submit.
- POST request thành công nhưng GET job thất bại vẫn giữ kết quả pending, không cho gửi lại và cung cấp nút tải lại job ở panel.
- Không cho tạo yêu cầu quay lại từ service job có latestPlan EXECUTED; hướng dẫn hoàn tất báo cáo trước, phù hợp gate backend hiện hành.

## File review

- `src/components/app/JobReturnVisitForm.jsx` — mới.
- `src/components/app/JobReschedulePanel.jsx`.
- `src/components/app/ServiceReportForm.jsx`.
- `src/components/app/InstallationReportForm.jsx`.
- `src/components/app/ServicePlan.jsx` — truyền executed plan vào callback report.
- `src/pages/app/ServiceJobsPage.jsx`, `src/pages/app/InstallationJobsPage.jsx`.
- `tests/service-rework-return.test.jsx` — mới, 7 test.
- Fixtures liên quan trong service-reports, service-jobs, installation-jobs, installation-report-form, service-assignment-response.
- `package.json` — thêm test mới vào test:credentials.

## Kiểm chứng

- **35 test FE pass**, 7 file; gồm test mới và regression nhận việc, report, Admin duyệt lịch.
- Kiểm tra hai resource tạo request đúng payload/UTC/revision/evidence; không tự đổi lịch; pending không tạo thêm; Technician không có review controls.
- Conflict giữ mô tả/ảnh và khóa gửi lại. POST thành công + refresh thất bại không tạo request thứ hai.
- Rework hiển thị lý do; công việc bổ sung cần plan mới. Report gửi planId/workKind; pending visit khóa completion ở cả hai module.
- `npm run build`: pass, cảnh báo bundle lớn vẫn còn.
- `npm run lint`: exit 0; hai cảnh báo cũ ở DataTable.jsx và PaperEvidence.jsx.
- `git diff --check`: pass; nhắc LF/CRLF ở test maintenance từ bước trước.
- Logs: `.local/mf03-027-tests.log`, `.local/mf03-027-build.log`.

```powershell
npx vitest run tests/service-rework-return.test.jsx tests/service-reports.test.jsx tests/service-jobs.test.jsx tests/installation-jobs.test.jsx tests/installation-report-form.test.jsx tests/service-assignment-response.test.jsx tests/service-admin-acceptance.test.jsx --environment jsdom --pool=vmThreads --maxWorkers=1
npm run build
npm run lint
```

## Giới hạn

- Component tests dùng API mock; chưa chạy browser E2E hoặc full suite.
- workKind do Technician khai báo; hệ thống không tự suy luận đã phát sinh công việc vật lý. Backend kiểm tra lại plan/version và quyền/trạng thái khi ghi.
- Thiết bị thiếu/hỏng mô tả trong reason và ảnh, theo contract API hiện có; chưa bổ sung danh mục thiết bị riêng cho reschedule request.
- Pending-visit checks ở UI không thay thế transaction/concurrency gate backend.
- Không sửa BE, schema hoặc database vận hành.
- Tiếp theo khi được yêu cầu: **MF03-028 — Farm Owner báo lỗi và theo dõi tiến độ**.
