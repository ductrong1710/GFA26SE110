# SmartFarm Frontend

- Dùng Codex cho Frontend. Tìm theo symbol trước khi đọc file lớn. Ưu tiên `rg` và kiểm thử có mục tiêu. Bỏ qua dependency, kết quả test và build artifacts khi rà soát mã.
- Giữ phong cách SmartFarm. Dùng lại DataTable, phân trang, breadcrumb, form và dialog. Màn con phải mở trực tiếp được từ URL, hiện đúng hồ sơ và có đường quay lại màn cha.
- Ưu tiên thao tác theo vai trò và trạng thái. Giữ bản nháp theo hồ sơ khi chuyển nhóm, cảnh báo khi rời trang có thay đổi chưa lưu và trì hoãn tải dữ liệu nặng cho đến khi cần.
- Với mỗi thay đổi UI, kiểm tra bằng trình duyệt ở desktop và mobile. Kiểm tra trạng thái loading, empty, error và thao tác bị từ chối. Giữ phần đang phù hợp và chỉ cải thiện trong phạm vi được giao. Báo cáo vấn đề UX, thay đổi và kết quả kiểm tra.
- Khi thay đổi hợp đồng API, đối chiếu tài liệu API, quy tắc nghiệp vụ và handover trong repository Backend. Phân biệt kiểm thử với API giả lập và kết quả chạy trên Backend thật.
- Giữ credential, database dump, logs và kết quả chạy tạm ngoài Git. Chỉ cấu hình URL cho Frontend qua biến môi trường công khai của Vite.
