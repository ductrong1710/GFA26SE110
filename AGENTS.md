# SmartFarm Frontend

- Dùng Codex cho Frontend. Tìm theo symbol trước khi đọc file lớn. Ưu tiên `rg` và kiểm thử có mục tiêu. Bỏ qua dependency, kết quả test và build artifacts khi rà soát mã.
- Giữ phong cách SmartFarm. Dùng lại DataTable, phân trang, breadcrumb, form và dialog. Màn con phải mở trực tiếp được từ URL, hiện đúng hồ sơ và có đường quay lại màn cha.
- Ưu tiên thao tác theo vai trò và trạng thái. Giữ bản nháp theo hồ sơ khi chuyển nhóm, cảnh báo khi rời trang có thay đổi chưa lưu và trì hoãn tải dữ liệu nặng cho đến khi cần.
- Sau mỗi business slice có thay đổi Frontend, thao tác thực tế trên trình duyệt ở desktop và mobile trước khi đề xuất commit hoặc push. Kiểm tra dữ liệu hợp lệ và nhập sai, trạng thái tải, rỗng, lỗi và vô hiệu hóa. Kiểm tra điều hướng, breadcrumb, ngữ cảnh Farm/Zone/InstallationJob, xem lịch sử và quay lại, bố cục responsive, khả năng đọc và thao tác. Đối chiếu hành vi Backend và kiểm tra trường nào có thể tự lấy dữ liệu. Chụp ảnh thực tế, sửa và kiểm tra lại các vấn đề trong phạm vi slice, rồi báo cáo kết quả. Slice chỉ thay đổi Backend được miễn review Frontend.
- Khi thay đổi hợp đồng API, đối chiếu tài liệu API, quy tắc nghiệp vụ và handover trong repository Backend. Phân biệt kiểm thử với API giả lập và kết quả chạy trên Backend thật.
- Sửa các lỗi UI/UX đã xác định trong phạm vi slice và kiểm chứng lại thao tác bị ảnh hưởng sau mỗi lần sửa. Chỉ chuyển lỗi sang slice sau khi có trở ngại cụ thể. Giữ nghiệp vụ hiện có và giới hạn chỉnh sửa ở các phần liên quan.
- Khi review nhiều vai trò, đối chiếu route, menu và component dùng chung, rồi thao tác trên Edge ở 1440, 768 và 390 px. Ghi rõ ca dùng Backend thật, ca dùng fixture và màn chưa kiểm tra. Chụp trước/sau cho lỗi quan trọng. Nhóm các sửa đổi ngoài slice để tránh đưa vào PR đang làm.
- Mỗi trang của Admin, AE, KTV và FarmOwner tập trung vào một mục tiêu chính. Tách các quy trình độc lập bằng trang, tab hoặc khu vực phù hợp. Ưu tiên thông tin cần thiết và thao tác tiếp theo. Cho phép mở chi tiết khi cần, giảm nội dung lặp, khung lồng nhau và cuộn không cần thiết. Tận dụng chiều ngang desktop và bảo đảm bố cục mobile. Giữ ngữ cảnh, điều hướng và dữ liệu chưa lưu. Dùng lại thông tin hệ thống đã biết. Review cấu trúc toàn trang và xác minh bằng thao tác thật trên trình duyệt. Lưu đầy đủ, hiển thị tối giản, phân chia hợp lý, thao tác đúng ngữ cảnh.
- Giữ credential, database dump, logs và kết quả chạy tạm ngoài Git. Chỉ cấu hình URL cho Frontend qua biến môi trường công khai của Vite.
- Khi tạo hoặc sửa file văn bản, kiểm tra `git check-attr text eol -- <path>` và dùng kiểu xuống dòng Git áp dụng cho đường dẫn đó. Trên Windows với `core.autocrlf=true`, dùng CRLF trong working tree nếu đường dẫn không yêu cầu LF. Trước khi bàn giao, kiểm tra file đã sửa bằng `git ls-files --eol`, file mới bằng `git ls-files --others --exclude-standard --eol` và chỉ chuẩn hóa các file trong phạm vi.

## Quy chuẩn ngôn ngữ

- Dùng tiếng Việt cho nhãn giao diện, nội dung trợ năng, thông báo lỗi, lịch sử do hệ thống tạo và email gửi người dùng. Bảo toàn tên riêng, dữ liệu người dùng nhập và các giá trị dùng để trao đổi với API.
- Dùng tiếng Anh cho định danh trong mã nguồn và nội dung Git commit.
- Trong mọi Unit Test, Integration Test và E2E Test, dùng tiếng Anh cho tên test, mô tả, chú thích kỹ thuật, thông báo assertion và log do test tạo ra.
- Giữ nguyên văn bản giao diện, thông báo nghiệp vụ và dữ liệu kiểm thử bằng tiếng Việt khi hành vi ứng dụng yêu cầu, kể cả giá trị kỳ vọng trong assertion.
- Viết báo cáo và giải thích gửi chủ dự án bằng tiếng Việt.

## Cập nhật tài liệu khi thay đổi code

Trong mỗi nhiệm vụ thêm hoặc sửa mã ứng dụng, đối chiếu các mục liên quan trong `docs/` của Backend. Trước khi báo hoàn thành, cập nhật tài liệu hiện có cho từng luồng mới thiết kế hoặc thay đổi, kể cả luồng chỉ thay đổi ở Frontend. Ghi tác nhân, tiền điều kiện, các bước chính và ngoại lệ, tác động dữ liệu và bằng chứng kiểm thử. Nếu thay đổi chỉ mang tính nội bộ và không phát sinh luồng, ghi rõ đã đối chiếu mục nào và vì sao tài liệu luồng không cần sửa.

Nếu còn luồng phụ thuộc cần người hoặc nhóm khác thiết kế hay triển khai, ghi ngay trong đặc tả hoặc handover tương ứng. Nêu phạm vi đã chốt, phần còn mở, người hoặc vai trò phụ trách nếu đã biết, điểm tích hợp và bằng chứng nghiệm thu cần có. Dùng `DESIGNED` cho phần đã chốt thiết kế, `PENDING` cho phần còn chờ và `UNVERIFIED` cho phần chưa xác minh thực tế. Chỉ ghi `IMPLEMENTED` khi có code và `TESTED` khi có bằng chứng kiểm thử.

Khi thay đổi nghiệp vụ, audit quy trình và tài liệu đang dùng, thực hiện theo thiết kế đã xác nhận rồi kiểm thử. Cập nhật đặc tả MF01 tương ứng trong Backend tại `docs/business/MF01_BUSINESS_WORKFLOWS.md`, Business Rules và API documentation nếu liên quan. Cập nhật handover MF02 hiện có nếu thay đổi ảnh hưởng tích hợp. Đánh dấu quy tắc bị thay thế, ghi trạng thái triển khai và mức kiểm chứng trước khi commit hoặc push. Changelog và roadmap chỉ ghi tiến độ. Duy trì toàn bộ đặc tả MF01 trong đúng một file Markdown tại đường dẫn Backend nêu trên. Không tách chương thành file riêng hoặc tạo bản sao ở Frontend.

Mỗi bước ghi rõ đối tượng, tiền điều kiện, trường biểu mẫu và validation thực tế, luồng chính đánh số và từng luồng thay thế hoặc ngoại lệ. Mỗi ngoại lệ ghi rõ thông báo, người xử lý, tác động dữ liệu và bước tiếp nối. Ghi riêng giới hạn triển khai và nguồn truy vết.

### Cách ly email kiểm thử

- Áp dụng cách ly SMTP cho Unit Test, Integration Test, E2E và mọi thao tác kiểm thử trình duyệt do Codex thực hiện. Dùng API mock, TestMailbox hoặc SMTP giả trên loopback không TLS và không xác thực, kể cả khi email phát sinh từ worker. Dùng địa chỉ hư cấu thuộc miền dành riêng như `example.test`.
- Dùng [harness kiểm thử trình duyệt](README.md#browser-verification-with-a-disposable-database) khi cần API thật. Trước khi thử luồng ghi dữ liệu, xác minh trình duyệt trỏ đến API và database tạm của đúng lượt chạy. Nếu thiếu môi trường an toàn, dừng và báo cáo.
- Xem `localhost:8081`, Cloudflare Tunnel và Backend Docker đang phục vụ người dùng là môi trường nghiệp vụ. Chỉ chẩn đoán ở chế độ đọc, kể cả khi URL là localhost. Chỉ thử Gmail thật khi người dùng cho phép rõ ràng và xác nhận người nhận.

## Sử dụng Graphify và Ponytail

- Luôn dùng skill Graphify khi đọc và phân tích mã. Tra đồ thị của đúng nhánh để xác định nơi gọi và các thành phần phụ thuộc, rồi đối chiếu với mã nguồn hiện tại. Nếu đồ thị thiếu hoặc cũ, kiểm tra trực tiếp các phần liên quan và nêu giới hạn.
- Luôn dùng skill Ponytail khi chỉnh sửa, tối ưu hoặc dọn dẹp mã. Ưu tiên thay đổi nhỏ nhất đáp ứng đủ yêu cầu, tái sử dụng thành phần sẵn có và tránh thêm mã dư thừa.
- Giữ nguyên nghiệp vụ, logic và phân quyền trừ khi người dùng yêu cầu thay đổi cụ thể.
- Sau khi sửa, chạy kiểm thử đúng phạm vi ảnh hưởng, báo cáo kết quả thực tế và ghi rõ phần chưa xác minh.
