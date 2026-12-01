# MF03-023 — Frontend Admin bảo hành, báo giá và cấp vật tư

Ngày: **18/11/2026**. Phạm vi: FE; dừng chờ review.

## Thay đổi

- Hiển thị snapshot hợp đồng thành các mục hợp đồng, farm/Owner, thời hạn và mã thiết bị; bỏ JSON thô trong luồng duyệt.
- Báo giá có phiên bản, tổng Owner phải trả từ backend, trạng thái chờ Owner và bằng chứng bảo hành đã lưu. Không dùng tổng tính ở FE để quyết định nghiệp vụ.
- Admin chỉnh loại DEVICE/COMPONENT/LABOR/TRAVEL, tên, số lượng nguyên, giá tối đa hai chữ số thập phân và căn cứ. Dòng bảo hành cần bằng chứng trước khi duyệt.
- Trả phương án chỉ cần lý do; không bị chặn bởi ô báo giá chưa hoàn chỉnh hoặc thiếu ảnh bảo hành.
- Duyệt vật tư hiển thị phiên bản plan, serial, Technician và số lượng yêu cầu/duyệt/nhận/dùng. Chỉ review request của plan hiện hành đã APPROVED và job đang làm; chỉ thu hồi dòng chưa dùng.
- Giải thích rõ duyệt phương án khác với duyệt cấp vật tư. 0 đồng chỉ cần Admin duyệt phương án; có phí phải chờ Owner đồng ý.
- Khi 409: giữ draft, khóa quyết định và cung cấp tải lại rõ ràng. Khi POST đã thành công nhưng GET refresh thất bại: cập nhật kết quả POST và chặn gửi lặp thao tác cũ.
- Đã xác minh import listAll hiện có và test thực sự tải replacement-options qua nhiều trang, chọn serial và gửi đúng ID.

## File review

- `src/components/app/ServiceQuoteReview.jsx`
- `src/components/app/ServiceSupplyPanel.jsx`
- `src/components/app/ServicePlan.jsx`
- `tests/service-admin-review.test.jsx` — mới, 8 test.
- `tests/service-plan.test.jsx` — cập nhật fixture/expectation đúng DTO hiện hành.
- `package.json` — thêm test Admin vào test:credentials.

## Kiểm chứng

- **18 test FE pass**, ba file service-plan, service-admin-review, service-jobs.
- Có test giá numeric và không gửi client total; trả phương án chưa đủ dòng; upload evidence bảo hành; conflict giữ draft; quyền Owner không có nút review; vật tư đã dùng không được thu hồi; POST return thành công rồi refresh lỗi không mở lại thao tác; replacement pagination.
- `npm run build`: pass, vẫn có cảnh báo bundle lớn.
- `npm run lint`: exit 0, còn hai cảnh báo có sẵn ở DataTable.jsx và PaperEvidence.jsx.
- `git diff --check`: pass; nhắc LF/CRLF từ file test maintenance của bước trước không phải whitespace error.
- Log: `.local/mf03-023-tests.log`, `.local/mf03-023-build.log`.

```powershell
npx vitest run tests/service-plan.test.jsx tests/service-admin-review.test.jsx tests/service-jobs.test.jsx --environment jsdom --pool=vmThreads --maxWorkers=1
npm run lint
npm run build
```

## Giới hạn

- Test component dùng API mock; chưa chạy browser E2E với backend thật hoặc full suite.
- Snapshot hợp đồng là dữ liệu tại thời điểm lập plan, không phải bộ máy tự động kết luận bảo hành. Admin vẫn xác minh bằng hồ sơ/bằng chứng.
- Sau conflict, tải lại job/plan có thể bỏ draft review theo nhãn nút; không tự gửi lại quyết định trên phiên bản mới.
- Không sửa BE, schema, database vận hành; không mở rộng kho hoặc thanh toán trực tuyến.
- Tiếp theo khi được yêu cầu: **MF03-024 — Frontend Admin nghiệm thu, lịch quay lại và audit**.
