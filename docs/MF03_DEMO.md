# MF-03 — Demo và bàn giao

Cập nhật: 23/11/2026. FE: `B:\KY9\GFA26SE110`; BE: `B:\KY9\GFA26SE110-backend`.

## Chạy BE + FE để dùng thủ công trên máy của bạn

Mở **2 terminal PowerShell riêng** trong VS Code (Terminal → New Terminal). Terminal 1 chạy BE; terminal 2 chạy FE. Giữ cả hai terminal mở khi dùng web. Các lệnh dưới là hướng dẫn, không tự chạy server hoặc thay đổi database khi bạn đọc file này.

### Bước 1 — Kiểm tra công cụ và PostgreSQL

Chạy trong một terminal bất kỳ:

```powershell
dotnet --version
node --version
npm --version
Get-Service -Name '*postgres*'
```

BE cần .NET SDK 10; FE cần Node/npm tương thích dependencies trong package.json. PostgreSQL phải đang Running. Nếu dịch vụ PostgreSQL đang Stopped, mở ứng dụng Services của Windows và Start đúng dịch vụ PostgreSQL bạn đang dùng.

### Bước 2 — Terminal 1: vào thư mục BE

```powershell
cd B:\KY9\GFA26SE110-backend
dotnet restore
dotnet tool restore
dotnet dev-certs https --trust
```

Lệnh certificate có thể hiện hộp thoại Windows: chấp nhận để trình duyệt tin HTTPS localhost. Không cần chạy lại restore mỗi lần nếu dependencies không đổi.

BE đọc cấu hình từ appsettings, appsettings.Development.json, user-secrets và biến môi trường; biến môi trường có thể ghi đè giá trị trong file. Kết nối cần đúng database PostgreSQL bạn muốn dùng, cùng username/password thực tế. **Không chạy migration vào DB có dữ liệu cũ chỉ để thử đăng nhập**; xem mục database bên dưới nếu đây là lần cài mới hoặc cần nâng cấp.

Nếu database và cấu hình của dự án đã được chuẩn bị, chạy tiếp ngay trong Terminal 1:

```powershell
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:Cors__AllowedOrigins__0 = 'http://localhost:5173'
dotnet run --project .\src\FarmMonitoring.Api\FarmMonitoring.Api.csproj --launch-profile https
```

Chờ terminal in các địa chỉ đang lắng nghe, trong đó có:

```text
https://localhost:7043
http://localhost:5043
```

Mở **https://localhost:7043/swagger** để kiểm tra BE. Giữ Terminal 1 chạy, không bấm Ctrl+C lúc còn dùng web.

**Vì sao chọn 7043?** Profile `https` hiện khai báo 7043 cho HTTPS và 5043 cho HTTP. BE có `UseHttpsRedirection()`: gọi login bằng HTTP 5043 từ FE có thể bị redirect ở CORS preflight. FE của hướng dẫn này gọi thẳng **https://localhost:7043**.

### Bước 3 — Terminal 2: vào thư mục FE, tạo env và chạy

Mở terminal mới, không gõ vào terminal BE đang chạy:

```powershell
cd B:\KY9\GFA26SE110
npm ci
if (-not (Test-Path -LiteralPath .env.local)) {
    Copy-Item -LiteralPath .env.example -Destination .env.local
}
notepad .env.local
```

Trong Notepad, bảo đảm có dòng sau rồi lưu file:

```dotenv
VITE_API_BASE_URL=https://localhost:7043
```

Trở lại Terminal 2:

```powershell
npm run dev -- --host localhost --port 5173 --strictPort
```

Chờ Vite báo sẵn sàng. Mở:

- Trang web: **http://localhost:5173**
- Đăng nhập: **http://localhost:5173/dang-nhap**
- Service jobs: **http://localhost:5173/app/service-jobs**
- Báo lỗi thiết bị: **http://localhost:5173/app/device-incidents**
- Bảo trì định kỳ (Admin): **http://localhost:5173/app/maintenance-schedules**
- Lắp đặt: **http://localhost:5173/app/installation-jobs**

`.env.example` chỉ là file mẫu, Vite không tự nạp nó. Ở đây ta sao chép thành `.env.local`. Source FE hiện cũng có fallback HTTPS 7043, nhưng nên cấu hình rõ trong env. Sau khi sửa env, dừng FE bằng Ctrl+C rồi chạy lại lệnh npm. Nếu có biến `VITE_API_BASE_URL` trong terminal hoặc file env khác, kiểm tra chúng để tránh ghi đè giá trị mong muốn.

### Bước 4 — Những lần sau: chỉ cần hai lệnh chạy server

Terminal 1:

```powershell
cd B:\KY9\GFA26SE110-backend
$env:Cors__AllowedOrigins__0 = 'http://localhost:5173'
dotnet run --project .\src\FarmMonitoring.Api\FarmMonitoring.Api.csproj --launch-profile https
```

Terminal 2:

```powershell
cd B:\KY9\GFA26SE110
npm run dev -- --host localhost --port 5173 --strictPort
```

PostgreSQL vẫn phải đang chạy. Dừng dự án bằng Ctrl+C trong từng terminal BE/FE; thao tác này không xóa database. Các biến môi trường chỉ đặt trong terminal không tự lưu cho lần mở terminal khác.

### Nếu là lần đầu cấu hình database local

Chỉ làm phần này nếu bạn chưa có kết nối local hợp lệ. Dùng **database mới, riêng cho demo**, ví dụ `mf03_local_demo`; không thay cấu hình đang dùng nếu chưa xác định được DB đích.

Trong Terminal 1, trước khi chạy BE:

```powershell
cd B:\KY9\GFA26SE110-backend
$env:ASPNETCORE_ENVIRONMENT = 'Development'
notepad .\src\FarmMonitoring.Api\appsettings.Development.json
```

Đối chiếu `ConnectionStrings:DefaultConnection` và cấu hình hiện có. Không đăng nội dung chứa password/JWT vào chat hoặc commit secret mới vào repository. Có thể cấu hình riêng bằng user-secrets, thay placeholder bằng thông tin PostgreSQL local thực tế:

```powershell
dotnet user-secrets set 'ConnectionStrings:DefaultConnection' 'Host=localhost;Port=5432;Database=mf03_local_demo;Username=<postgres-user>;Password=<local-password>' --project .\src\FarmMonitoring.Api
```

Nếu BE báo thiếu/không hợp lệ `Jwt:SecretKey`, tạo key local rồi lưu user-secrets (không in key ra màn hình):

```powershell
$mf03JwtBytes = New-Object byte[] 48
$mf03Rng = [Security.Cryptography.RandomNumberGenerator]::Create()
try { $mf03Rng.GetBytes($mf03JwtBytes) } finally { $mf03Rng.Dispose() }
dotnet user-secrets set 'Jwt:SecretKey' ([Convert]::ToBase64String($mf03JwtBytes)) --project .\src\FarmMonitoring.Api
Remove-Variable mf03JwtBytes, mf03Rng
```

User-secrets dùng chung cho project ID trên máy, không phải riêng terminal. Đổi key làm các token đã cấp bằng key cũ không còn hợp lệ. Chỉ tạo key khi cần cấu hình mới; không tạo lại mỗi lần chạy server.

**Chỉ với DB demo mới/trống đã xác nhận đúng tên**, áp schema:

```powershell
dotnet tool restore
dotnet ef database update --project .\src\FarmMonitoring.Infrastructure --startup-project .\src\FarmMonitoring.Api
```

Nếu user PostgreSQL không có quyền tạo DB, tạo database demo riêng trong pgAdmin trước. Với database có dữ liệu từ phiên bản cũ, dùng [MF03_ROLLOUT.md](MF03_ROLLOUT.md) để backup/preflight/rehearsal; không chạy lệnh trên một cách mù quáng. BE không tự migrate schema chỉ vì bạn chạy `dotnet run`.

Sau đó quay lại Bước 2 để chạy BE. Database mới không tự có đủ dữ liệu rental/Technician/Owner cho sáu kịch bản MF-03. Muốn demo tự động với đầy đủ dữ liệu, dùng bộ runner ở phần dưới; tài khoản fixture `owner@example.com` chỉ thuộc database test tạm, không mặc định tồn tại trong DB local của bạn.

### Nếu chạy không được

| Hiện tượng | Kiểm tra/cách xử lý |
|---|---|
| `npm` hoặc `dotnet` không được nhận diện | Cài công cụ tương ứng, mở terminal mới rồi chạy lại lệnh kiểm tra phiên bản. |
| FE báo port 5173 đã được dùng | Dừng đúng terminal Vite cũ; không đổi port tùy ý vì CORS đang cho phép localhost:5173. |
| BE báo cổng 7043/5043 đã được dùng | Kiểm tra BE cũ còn chạy không; dừng đúng tiến trình/terminal của dự án rồi chạy lại. |
| Browser báo chứng chỉ không hợp lệ | Chạy `dotnet dev-certs https --trust`, mở Swagger HTTPS để kiểm tra. Không tắt HTTPS để né lỗi. |
| Login bị CORS redirect | Kiểm tra Network: Request URL phải là `https://localhost:7043/api/auth/login`; kiểm tra `.env.local`, restart FE và origin `http://localhost:5173`. |
| Không kết nối database hoặc thiếu bảng | Kiểm tra dịch vụ PostgreSQL, database/user/password và schema. Với DB cũ, xem runbook trước migration. |
| Login 401 / sai tài khoản | Kiểm tra tài khoản trong đúng database; fixture của test tự động không phải tài khoản mặc định của DB local. |
| Vào trang đúng URL nhưng 403 | Tài khoản cần role và liên kết farm/job hợp lệ. Đổi URL không cấp thêm quyền. |


## Bằng chứng hiện có

| Kiểm tra | Kết quả | Tài liệu |
|---|---|---|
| API + PostgreSQL, quyền, concurrency | 122 integration + 33 unit pass | MF03_030_REVIEW.md |
| Browser Edge, API thật, PostgreSQL riêng | 5 kịch bản pass; bao phủ bảo trì, sửa miễn phí/có phí, từ chối, thay thế và quay lại MF-02 | MF03_031_REVIEW.md |
| FE regression | 355 test pass; 37 focused regression pass sau sửa key React | MF03_031_REVIEW.md |
| Database sạch/nâng cấp | Rehearsal từ baseline và constraint rollback | MF03_006_REVIEW.md; kết quả chạy lại ở MF03_032_REVIEW.md |

Đây là bằng chứng theo nhóm kiểm tra, không phải chứng nhận toàn bộ module khác, trình duyệt/mobile hoặc môi trường production.

## Demo tự động, không dùng database vận hành

Mở PowerShell trong BE:

```powershell
cd B:\KY9\GFA26SE110-backend
.\scripts\Test-Postgres.ps1 -PostgresBin 'C:\Program Files\PostgreSQL\18\bin' -NoRestore -BrowserTests -BrowserSpec mf03.spec.js
```

Cần .NET 10, PostgreSQL 18 binaries, Node/npm, dependencies FE/BE đã restore và Microsoft Edge. Bỏ `-NoRestore` nếu cần restore .NET. Với FE chưa cài dependencies, chạy `npm ci` trong FE trước. Các cổng 5179 và 5189 phải trống; PostgreSQL lấy cổng riêng.

Runner tạo cluster/database tạm, migration mới nhất, tài khoản và dữ liệu rental/installation nền. API thật chạy ở `http://127.0.0.1:5189`, FE ở `http://127.0.0.1:5179`; Playwright dùng session browser riêng từng role. Dữ liệu nền được seed, mọi quyết định trong kịch bản đi qua UI/API. Runner dọn database và dừng API/PostgreSQL khi kết thúc; không dùng URL này như server demo giữ lâu.

Tài khoản trong fixture chỉ tồn tại trong database tạm: Admin `admin@example.com`, Owner A `owner@example.com`; Owner B và Technician A/B có email ngẫu nhiên do `Mf03Fixture` tạo. Runner truyền mapping vào `E2E_MF03_FIXTURE`, Playwright tự đăng nhập. Mật khẩu fixture nằm trong test, không phải tài khoản được bảo đảm tồn tại ở database đang vận hành. Không chép tài khoản hoặc secret test sang production.

## Kịch bản review thủ công

Dùng tài khoản được chuẩn bị riêng trên môi trường demo. Các role dùng route chung, backend kiểm tra scope theo user thật; đổi URL không đổi quyền.

| Role | Route |
|---|---|
| Admin | `/app/device-incidents`, `/app/service-jobs`, `/app/maintenance-schedules`, `/app/installation-jobs` |
| Technician | `/app/service-jobs`, `/app/installation-jobs` — chỉ job được giao |
| Farm Owner | `/app/device-incidents`, `/app/service-jobs`, `/app/installation-jobs` — chỉ farm/hợp đồng liên kết |

### 1. Bảo trì định kỳ

Admin tạo schedule cho rental device, đặt ngày tương lai và interval, có thể để trống Technician gợi ý. Đến hạn, worker tạo job UNASSIGNED; Admin mở occurrence, nhập lịch và chọn người rảnh. Technician nhận rồi bắt đầu, đề xuất phương án 0 đồng, Admin duyệt. Technician thực hiện, nộp report kèm test/bằng chứng; Owner xác nhận, Admin đóng.

Kiểm tra: job không tự gán người; occurrence và lịch sử giữ nguyên; không tạo trùng khi worker chạy lại. Input datetime chỉ có độ chính xác phút, nên chọn mốc còn đủ xa trong tương lai.

### 2. Sửa miễn phí và từ chối phân công

Owner báo lỗi một thiết bị thuê. Admin phân công Technician A. A từ chối có lý do; job về hàng chờ, A không xuất hiện lại cho cùng job. Admin chọn B; B nhận/bắt đầu, đề xuất sửa. Admin kiểm tra hợp đồng và duyệt phí 0. Không yêu cầu Owner duyệt chi phí, nhưng vẫn cần Owner nghiệm thu sau report.

Kiểm tra: không Start trước Accept; lịch sử lưu cả lần từ chối và lần phân công mới.

### 3. Sửa có phí

Technician đề xuất; Admin chốt dòng công/đi lại/thiết bị/linh kiện và căn cứ bảo hành. Plan có phí chuyển AWAITING_OWNER. Owner xem đúng phiên bản và đồng ý hoặc từ chối. Chỉ sau đồng ý mới thực hiện; thay giá/khối lượng phải có phiên bản mới. Không có thanh toán online.

Mở hai tab Owner cùng phiên bản, duyệt ở tab thứ nhất rồi quyết định ở tab cũ: 409, giữ ghi chú và yêu cầu tải lại, không tự gửi quyết định trên phiên bản mới. Owner B không được mở job của Owner A.

### 4. Thay thiết bị và cấp vật tư

Chọn replacement có serial còn khả dụng. Sau duyệt phương án/consent, Technician yêu cầu vật tư; Admin duyệt; Technician nhận đủ. Upload giấy thỏa thuận và ảnh serial cũ/mới, ghi nhận execute.

Kiểm tra current device đổi ngay khi execute; old assignment/history được giữ; Admin approve report không thay lần thứ hai. Không cấp cùng serial cho MF-02 và MF-03. Thiết bị có mission đang chạy bị chặn theo gate hiện có.

### 5. Report, làm lại và nghiệm thu

Owner xem report mới nhất, ảnh và kết quả kiểm tra. Request rework phải có lý do. Bổ sung hồ sơ có thể dùng execution cũ; phát sinh công việc/chi phí mới cần plan mới. Report mới phải được Owner xác nhận lại. Admin chỉ đóng sau Owner confirm và các kiểm tra đạt yêu cầu.

Kiểm tra Owner không có nút đóng job; report cũ không nghiệm thu cho execution mới.

### 6. MF-02 thiếu/hỏng, quay lại

Admin cấp thiết bị cho installation job. Technician bắt đầu, báo thiếu/hỏng với bằng chứng và earliest return. Admin lấy slot gợi ý, chọn/điều chỉnh và duyệt. Gợi ý không giữ chỗ; lúc duyệt kiểm tra lại lịch.

Kiểm tra giữ job ID và allocation/history; không hoàn thành khi request pending. Technician bắt đầu lại lịch đã duyệt, nộp report, Owner bàn giao, Admin duyệt. Browser đã kiểm chứng cả chuỗi này.

## Kết quả lỗi mong đợi

- 400: dữ liệu không hợp lệ (thiếu ngày đến, thứ tự ngày sai, ghi chú trống).
- 401/403: chưa đăng nhập hoặc không còn role/farm/job scope.
- 404: tài nguyên không tồn tại.
- 409: revision cũ, trùng lịch, serial đang được giữ, gate chưa đủ hoặc key dùng với payload khác.
- Với lỗi nghiệp vụ, giữ draft để đọc/sửa; tải lại trước quyết định tiếp theo. Không sửa status trực tiếp trong DB để vượt gate.

## Giới hạn phải bàn giao

- Incident unknown-device: Owner gửi được, BE nhận `rentalDeviceAssignmentId` khi Admin tạo job; UI Admin hiện chưa có picker cho nhánh này. Chưa demo end-to-end nhánh unknown-device; cần task bổ sung trước khi công bố hỗ trợ đầy đủ.
- Availability đang kiểm tra lịch đã lưu, không có hệ thống ca làm/nghỉ phép hoặc tối ưu tuyến đường.
- Danh sách job chờ trên FE hiện đọc đủ các trang rồi lọc do API chưa có status filter; cần cân nhắc dữ liệu lớn.
- Chỉ quản lý vật tư theo job, không có tồn kho tổng quát hoặc thanh toán trực tuyến.
- Release thực tế phải theo `MF03_ROLLOUT.md`; chưa áp migration hoặc chạy UAT trên database vận hành.
