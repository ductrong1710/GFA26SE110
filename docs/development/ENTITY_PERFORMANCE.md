# Kiểm chứng tối ưu entity trên PostgreSQL 18

## Phạm vi và khả năng khôi phục

Đo trên nhánh BackEnd, gồm các thay đổi cục bộ có sẵn tại thời điểm bắt đầu. Chỉ dùng cụm PostgreSQL 18 riêng do scripts/Test-Postgres.ps1 khởi tạo. Không dùng dữ liệu khách hàng, SMTP thật hoặc giao dịch thanh toán thật. Các số đo bên dưới phản ánh truy vấn cục bộ. Độ trễ HTTP, tốc độ mạng, tải nhiều người dùng và mức tăng dung lượng theo thời gian cần đo riêng.

Trước khi triển khai, xem phần [nâng cấp và kiểm kê](../architecture/DATABASE.md#rà-soát-dữ-liệu-và-nâng-cấp-trimunusedentityfields). Dừng ứng dụng cũ, kiểm tra sao lưu cơ sở dữ liệu và rà soát các chương trình ngoài kho mã có dùng cột dự kiến bỏ. Bản sao mã nguồn không chứa dữ liệu PostgreSQL.

## Đọc chi tiết MF01

Chạy trong PowerShell ở thư mục BackEnd có sẵn .NET 10 và POSTGRES_BIN trỏ tới thư mục bin của PostgreSQL 18.

    $env:SMARTFARM_TRIP_BENCHMARK = "1"
    try {
        ./scripts/Test-Postgres.ps1 -TestProject FarmMonitoring.IntegrationTests -Filter "FullyQualifiedName~PaidInstallationWorkflowTests.Field_trip_overview" -LogName entity-paired.log
    } finally {
        Remove-Item Env:SMARTFARM_TRIP_BENCHMARK -ErrorAction SilentlyContinue
    }
    Get-ChildItem tests/FarmMonitoring.IntegrationTests/TestResults/*.trx |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1 |
        Select-String TRIP_METRIC

Bảng tạm trong một giao dịch có 8 chuyến của công việc cần đọc và 1 chuyến muộn hơn của công việc khác. Mỗi chuyến có chuỗi nháp dài 360.000 ký tự và ảnh mô phỏng dài 30.000 ký tự. Hai truy vấn dùng chung kết nối, luân phiên thứ tự. Bỏ 3 lượt làm nóng, đo 31 lượt mỗi truy vấn cho từng vai trò. Test so sánh thứ tự, kế hoạch, nháp cuối, cách tách ảnh và cột SQL được truy cập. Thời gian không phải điều kiện đậu test.

| Vai trò | Trung vị trước → sau (ms) | P95 trước → sau (ms) | Ký tự JSON trước → sau |
|---|---:|---:|---:|
| Chỉ xem | 5,544 → 0,952 | 11,761 → 1,159 | 3.120.256 → 64 |
| KTV | 5,371 → 1,680 | 14,112 → 2,041 | 3.120.256 → 360.084 |

Lần đo trước khi chỉnh mã ứng dụng, chạy riêng truy vấn cũ, cho trung vị 8,773 ms và 8,906 ms tương ứng. Sự khác biệt giữa các lượt cho thấy tải máy có ảnh hưởng. Bảng dùng kết quả đo luân phiên để giảm sai lệch này.

Số ký tự là tổng độ dài ba trường JSON được EF đọc, không bao gồm các cột khác, nén trong PostgreSQL hoặc byte truyền qua mạng. Bản nháp cũ và ảnh vẫn nằm trong cơ sở dữ liệu.

## Các quyết định còn lại

- Danh mục công khai dùng quan hệ kho hiện có để đọc ảnh và thông số qua một phép nối. Trên 10.000 SKU giả lập, trang 100 mục, truy vấn SQL mô phỏng hai trường có trung vị 5,595 → 0,277 ms và P95 6,979 → 0,377 ms qua 101 lượt sau làm nóng. Đối chiếu EXCEPT ALL hai chiều không có dòng khác. Cập nhật lặp cùng tên và JSONB từ ghi một dòng xuống không ghi dòng nào, đổi đại lượng vẫn ghi một dòng. Giữ SKU, tên, danh sách đại lượng, giá và revision riêng để bảo toàn hồ sơ đã công bố.
- Báo cáo phần mềm đọc phiên bản, hash và thông tin hiện diện. Khi nội dung không thay đổi, không tải hoặc ghi lại ManifestJson. Bản công bố chính thức, quan sát của thiết bị và nhật ký tiếp tục được giữ riêng. API vẫn kiểm tra đăng ký, quyền và cấm hạ phiên bản.
- Đối với PayOS, thử hai chỉ mục B-tree trên bảng tạm 100.000 dòng mô phỏng ProposalId có thể trống và năm trạng thái. EXPLAIN ANALYZE với BUFFERS chọn chỉ mục đơn khi lọc riêng ProposalId. Qua hai loạt 101 lượt sau làm nóng, trung vị khi chỉ dùng chỉ mục ghép thay đổi trái chiều (0,012 → 0,015 ms và 0,018 → 0,016 ms). Giữ cả hai chỉ mục. Không suy ra chi phí ghi hoặc tải thật từ các phép đo này.
- Review-Retention.sql đã chạy trên schema tạo từ SQL của EF và bảng tạm có dữ liệu biên. Báo cáo nhận diện 1 token độc lập hết hạn, 2 token thuộc chuỗi, 1 phiên video đã đóng còn 2 phần với tổng 6 byte. Bỏ qua phiên đang tải, chưa nghiệm thu và video hoàn tất. Mốc tương lai trả về cờ không hợp lệ và các bộ đếm bằng 0. Chưa áp dụng chính sách xóa tự động.
- Ca kiểm tra đăng manifest lịch sử dùng database riêng vì khởi động thêm host trên fixture dùng chung có thể công bố bản 1.3.0 trước khi test gửi bản 1.1.0. Quy tắc từ chối hạ phiên bản được giữ nguyên.

## Kết quả xác minh

- Build Debug trên .NET 10 hoàn tất, không lỗi hoặc cảnh báo biên dịch. EF xác nhận model khớp snapshot. Tạo schema bằng SQL của 156 migration trên PostgreSQL tạm thành công.
- 46/46 ca unit và 61/61 ca tích hợp trong nhóm đã chọn. Nhóm tích hợp gồm đăng nhập và xoay token, quyền của KTV, MF01, chuyển đổi schema, danh mục, nhập kho, báo cáo firmware và tải video. Kiểm thử migration có cả trường hợp dữ liệu cũ chặn nâng cấp, hạ cấp rồi nâng lại. Ca đo MF01 chạy lại riêng sau khi bổ sung chế độ đo luân phiên.
- Không chạy toàn bộ suite, không thử trên database nghiệp vụ, không đo tải production và không kết nối thiết bị thật.
