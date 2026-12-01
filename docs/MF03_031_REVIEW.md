# MF03-031 — Browser E2E ba role và regression

Ngày kiểm chứng: 23/11/2026. Hoàn thành trong phạm vi MF-03/MF-02 E2E được mô tả dưới đây; dừng để review trước task 032.

## Thay đổi

- `e2e/mf03.spec.js`: browser dùng API thật, không mock route nghiệp vụ; đăng nhập riêng Admin, Owner, hai Technician và Owner ngoài farm.
- `src/pages/app/ServiceJobsPage.jsx`: sửa key trùng giữa assignment form, timeline và reports. Browser phát hiện cảnh báo này khi các component cùng là con trực tiếp của SectionCard.
- `scripts/Test-Browser.ps1`: đường dẫn hai repository hiện tại, random JWT tương thích Windows PowerShell, readiness không yêu cầu tương tác, cho phép database fixture tạm.
- BE `tools/Mf03BrowserRunner/`: tái sử dụng ApiFactory/Mf03Fixture để seed rental, hai farm, tài khoản, thiết bị và hồ sơ MF-02; chạy browser trên Kestrel thật và dọn database sau khi kết thúc.
- BE `tests/FarmMonitoring.IntegrationTests/ApiFactory.cs`: hỗ trợ content root tường minh khi fixture chạy từ console runner, mặc định integration test giữ nguyên.
- BE `scripts/Test-Postgres.ps1`: nối MF03 browser runner vào PostgreSQL cluster tạm.

## Kịch bản

1. Admin tạo policy maintenance bằng UI, chờ worker sinh UNASSIGNED, phân công; Technician nhận/thực hiện, Owner nghiệm thu, Admin đóng.
2. Owner báo lỗi; Technician A từ chối; Admin không thể chọn lại A cho cùng job, phân công B; sửa miễn phí; Owner yêu cầu bổ sung báo cáo rồi xác nhận; Admin đóng.
3. Admin chốt phí công; Owner duyệt đúng phiên bản; tab Owner cũ trả 409 và giữ ghi chú; Owner khác farm truy cập URL job trả 403; sửa và nghiệm thu.
4. Technician đề xuất thay thiết bị; yêu cầu vật tư, Admin duyệt, Technician nhận; upload bằng chứng; execute, report, Owner xác nhận và Admin đóng.
5. MF-02: Admin cấp thiết bị; Technician báo thiếu/hỏng, xin quay lại; Admin lấy gợi ý và duyệt; giữ job ID, tiếp tục lắp đặt, report, Owner bàn giao, Admin duyệt.

Các request nghiệp vụ phát sinh từ UI; test đọc response để xác nhận status và ID. Fixture chỉ tạo dữ liệu nền trước kịch bản. Kiểm tra pageerror và cảnh báo React key trùng. Browser hiện dùng Microsoft Edge headless, một worker.

## Chạy lại

Từ repository backend:

```powershell
./scripts/Test-Postgres.ps1 -PostgresBin 'C:/Program Files/PostgreSQL/18/bin' -NoRestore -BrowserTests -BrowserSpec mf03.spec.js
```

API test: 127.0.0.1:5189; FE test: 127.0.0.1:5179. PostgreSQL dùng cổng riêng ngẫu nhiên. Không dùng database vận hành. Không commit mật khẩu/JWT; fixture chỉ dùng tài khoản test tạm.

## Giới hạn

- Bộ E2E này tập trung MF-03 và dependency MF-02; chưa chạy toàn bộ browser spec của các module khác hoặc nhiều trình duyệt/mobile.
- Dữ liệu nền được seed, không coi đây là kiểm thử toàn bộ chuỗi bán hàng/tư vấn trước khi có rental.
- Kiểm tra rollout, backup/restore và demo trên database nâng cấp thuộc MF03-032. Không triển khai lên môi trường vận hành trong task này.

## Kết quả xác minh

- **5/5 browser E2E pass**, Microsoft Edge headless, thời gian bộ test 3,2 phút trong lượt cuối ngày 23/11/2026. Tất cả kịch bản đều dùng API/Kestrel/PostgreSQL thật.
- Bộ test không ghi nhận pageerror hoặc cảnh báo key trùng React. Request 403 và 409 trong kịch bản phân quyền/tab cũ là kết quả được kiểm tra có chủ đích.
- `npm test`: **355 test pass** (119 Node + 234 component + 2 user-management), đã chạy trong quá trình thực hiện task.
- Sau sửa key: **37 focused regression test pass**, 5 file service-jobs, service-owner-decisions, service-assignment-response, owner-service-progress, service-admin-acceptance.
- FE lint không lỗi; còn hai cảnh báo có trước tại DataTable và PaperEvidence. FE build pass, còn cảnh báo kích thước bundle lớn.
- Backend build trong lượt browser cuối: **0 warning, 0 error**. Không thay đổi schema hoặc source nghiệp vụ backend.
- `git diff --check` pass; nhắc LF/CRLF không phải lỗi whitespace.
- Log browser: `BE/.local/mf03-031-browser.log`. Log FE: `.local/mf03-031-fe-tests.log`, `.local/mf03-031-regression.log`, `.local/mf03-031-lint.log`, `.local/mf03-031-build.log`.
- Playwright `.last-run.json` ghi `passed`, không còn failedTests. Trace/screenshot chỉ giữ khi thất bại theo cấu hình; lượt cuối không tạo trace lỗi.
- Runner kết thúc exit code 0, API test và PostgreSQL tạm đã được dừng. Nhánh BrowserTests kết thúc sau browser; tham số Filter/LogName integration không chạy thêm integration suite trong nhánh này.

## Lỗi đã xử lý

- Helper cũ giả định chưa có bước Technician nhận việc, Owner consent và supply approval; bộ E2E MF-03 mới đi đúng các gate này.
- Selector dropdown được đổi sang role/name vì getByLabel có thể tính cả option text hoặc khớp nhiều phần tử.
- API yêu cầu ngày bảo trì tương lai: test đặt mốc tương lai và chờ worker thật, không nới validator.
- Cảnh báo React do assignment form, timeline, reports dùng cùng key job ID đã được sửa bằng key riêng theo component.

Bước tiếp theo khi được yêu cầu: **MF03-032 — tài liệu, rollout, demo và bàn giao**. Chưa tự triển khai hoặc áp migration lên database vận hành.