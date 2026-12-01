# MF03-026 — Technician phương án, nhận vật tư và thực hiện

Ngày: **18/11/2026**. Phạm vi: Frontend Technician; dừng chờ review.

## Thay đổi

- Technician chọn phương án sửa chữa/bảo trì; chọn thiết bị thay thế tạo handlingType REPLACEMENT. Giữ supersedesId khi đề xuất phiên bản thay thế bản chưa thực hiện.
- Thêm dòng thủ công DEVICE/COMPONENT/LABOR/TRAVEL và tên, số lượng, lý do để Admin định giá. Technician không có ô tự chốt giá hay miễn phí bảo hành; gửi warranty=false và không gửi unitPrice cho dòng thủ công.
- Không submit proposal khi catalog/replacement-options đang lỗi hoặc chưa tải xong; không âm thầm biến serial đã chọn nhưng không còn hợp lệ thành sửa chữa thông thường.
- ServiceSupplyPanel dùng nhu cầu vật tư từ plan; không hiện yêu cầu cấp cho phương án chỉ có công/đi lại và không thay thiết bị. Có phí cần consent trước thao tác Technician.
- Nhận toàn bộ vật tư chỉ hiện cho request APPROVED thuộc plan hiện hành, đúng Technician được giao. Giữ thông tin serial, version và số lượng từ API.
- Thêm ServiceExecutionForm. UI kiểm tra: job đã start, assignment ACCEPTED (hoặc LEGACY nhập từ hệ thống cũ), plan được Admin duyệt, Owner consent nếu có phí, không có return visit PENDING và vật tư đã nhận đủ.
- Kiểm tra receipt theo từng số dòng plan, đúng số lượng requested/approved/received, chưa used; replacement yêu cầu dòng serial số 0. Dùng chung dữ liệu supply đã tải, không tạo một bản supply query riêng.
- Signed service agreement bắt buộc; replacement cần ảnh serial thiết bị cũ và mới. Khóa execute trong khi đọc bất kỳ nhóm ảnh nào hoặc còn thiếu gate.
- Ghi nhận thành công cập nhật plans từ kết quả POST rồi GET lại job/currentDeviceCode. Conflict giữ ảnh nhưng khóa quyết định cho đến khi tải lại; không tự thực hiện lại trên phiên bản mới.

## File review

- `src/components/app/ServiceExecutionForm.jsx` — mới.
- `src/components/app/ServicePlan.jsx`.
- `src/components/app/ServiceSupplyPanel.jsx`.
- `tests/service-execution.test.jsx` — mới, 14 test gồm ma trận gate và luồng tích hợp component.
- `tests/service-plan.test.jsx` — fixture bổ sung assignment, Admin review và receipt đúng workflow.
- `package.json` — thêm test mới vào test:credentials.

## Kiểm chứng

- **32 test FE pass**, 4 file: service-execution, service-plan, service-admin-review, service-jobs.
- Kiểm tra chờ Admin/Owner, assignment chưa nhận, pending return visit, chưa có vật tư, sai Technician, nhận thiếu số lượng, receipt đầy đủ và ảnh serial.
- Kiểm tra zero-cost/no-material không yêu cầu cấp; receive gửi job revision và reload; proposal manual TRAVEL không chốt phí/bảo hành; execute tải currentDeviceCode mới; 409 giữ đủ ảnh và khóa execute.
- `npm run build`: pass; cảnh báo bundle lớn vẫn còn.
- `npm run lint`: exit 0, hai cảnh báo hiện có trong DataTable.jsx và PaperEvidence.jsx.
- `git diff --check`: pass; nhắc LF/CRLF ở test maintenance cũ.
- Logs: `.local/mf03-026-tests.log`, `.local/mf03-026-build.log`.

```powershell
npx vitest run tests/service-execution.test.jsx tests/service-plan.test.jsx tests/service-admin-review.test.jsx tests/service-jobs.test.jsx --environment jsdom --pool=vmThreads --maxWorkers=1
npm run build
npm run lint
```

## Giới hạn

- Component tests dùng API mock; chưa chạy browser E2E hoặc full suite.
- UI không chứng minh quyền Owner hiện hành, tồn tại vật tư vật lý hay khóa concurrency; backend tiếp tục kiểm tra các điều kiện đó tại execute.
- LEGACY là trạng thái import phục vụ tương thích dữ liệu cũ theo MF03-006; FE không tự tạo quyết định accepted cho lịch sử cũ.
- Không thêm kho tổng quát, thanh toán, migration hoặc sửa BE/database vận hành.
- Tiếp theo khi được yêu cầu: **MF03-027 — Technician Service Report, rework và yêu cầu quay lại**.
