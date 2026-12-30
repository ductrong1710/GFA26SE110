# Chạy backend SmartFarm sau khi pull

## 1. Chuẩn bị

- Cài .NET 10 SDK kèm .NET/ASP.NET Core runtime 10.0.16 hoặc bản vá mới hơn trong dòng 10.0 và PostgreSQL 18. Các lệnh dưới đây dùng PowerShell 7.
- Clone repo hoặc cập nhật nhánh `BackEnd`, rồi mở terminal tại thư mục chứa `FarmMonitoring.slnx`.
- Tạo một database PostgreSQL dành riêng cho development, chẳng hạn `smartfarm_dev`, do tài khoản PostgreSQL của bạn sở hữu.

```powershell
git switch BackEnd
git pull --ff-only origin BackEnd
dotnet tool restore
dotnet restore FarmMonitoring.slnx
```

## 2. Cấu hình và cập nhật database

Tại thư mục chứa `FarmMonitoring.slnx`, sao chép mẫu nếu chưa có cấu hình cá nhân:

```powershell
if (-not (Test-Path .env)) { Copy-Item .env.example .env }
```

Điền `ConnectionStrings__DefaultConnection` bằng thông tin PostgreSQL của bạn. Sinh khóa JWT riêng và lưu vào `Jwt__SecretKey` theo lệnh trong [README](../../README.md#local-environment-configuration). API và EF tự đọc file này. Biến môi trường do hệ điều hành hoặc CI cấp có ưu tiên cao hơn.

```powershell
```

API không tự chạy migration khi startup. Với database đã có dữ liệu, trước khi chạy lệnh cập nhật bên dưới, xác minh migration hiện tại, backup và thử nâng cấp trên PostgreSQL tạm/bản sao. Chỉ cập nhật database thật sau khi chủ database xác nhận.

```powershell
dotnet ef database update --project src/FarmMonitoring.Infrastructure --startup-project src/FarmMonitoring.Api
```

Chạy lại `dotnet ef database update` sau khi pull bản có migration mới. Migration `RemoveLegacyVnpay` xóa dữ liệu thanh toán VNPAY cũ; các migration đã có thể thay đổi schema/dữ liệu theo phần `Up` của từng migration. Khi nâng cấp một database đã có dữ liệu, kiểm tra đúng môi trường đích và sao lưu trước.

## 3. Tạo Admin test và chạy API

Với database trống, cấu hình bootstrap trong môi trường Development trước khi chạy API. Seeder chỉ tạo Admin đầu tiên, không ghi đè tài khoản hoặc mật khẩu hiện có. Mật khẩu tối thiểu 6 ký tự và chỉ lưu cục bộ. Với Docker, sao chép .env.example sang .env nếu chưa có file, giữ SEED_ADMIN_EMAIL=admin@sep.local và điền SEED_ADMIN_PASSWORD trong .env. Compose truyền hai biến này vào API. Khi chạy API trực tiếp, đặt biến trong phiên terminal như dưới đây.

```powershell
$env:SEED_ADMIN_EMAIL = 'admin@sep.local'
$env:SEED_ADMIN_PASSWORD = '<mat-khau-cuc-bo-it-nhat-6-ky-tu>'
dotnet dev-certs https --trust
dotnet run --project src/FarmMonitoring.Api --launch-profile https
```

Mở `https://localhost:7043/swagger` để kiểm tra API. Sau lần seed thành công, có thể xóa hai biến seed khỏi phiên terminal. Giữ cấu hình cá nhân, mật khẩu, JWT và khóa PayOS ngoài Git.

## 4. Cấu hình PayOS khi cần thử thanh toán

Backend vẫn chạy khi chưa có khóa PayOS. Ba giá trị `ClientId`, `ApiKey` và `ChecksumKey` chỉ cần khi thử tạo link thanh toán. Lấy chúng từ kênh PayOS dành cho thử nghiệm. Nếu cần chia sẻ quyền truy cập với đồng đội, dùng kho mật khẩu hoặc kênh chia sẻ secret riêng.

Với API chạy trực tiếp, cấu hình ba khóa và URL HTTPS trong `.env`/user secrets. Với Docker Compose, credentials được đọc từ user secrets đã mount; ReturnUrl/CancelUrl được tạo từ `PUBLIC_BASE_URL`. Để đổi callback theo Quick Tunnel, cập nhật URL HTTPS này trong `.env`, kiểm tra giao dịch đang mở, rồi recreate riêng API. Không dùng URL HTTP localhost khi PayOS credentials đã được bật.

Nếu cần PayOS gửi webhook vào máy local, dùng địa chỉ HTTPS công khai trỏ đến môi trường thử nghiệm và đăng ký endpoint `/api/payments/payos/webhook` cho kênh PayOS đó. URL localhost chỉ dùng để trình duyệt quay về frontend. Xem [API.md](../api/API.md) để biết hợp đồng hiện tại. Các kiểm thử PayOS dùng client giả lập.

## 5. Kiểm thử trước khi push

Trên Windows, sau khi restore, dùng script sau để chạy các bài kiểm thử trên PostgreSQL tạm, riêng biệt với database development:

```powershell
./scripts/Test-Postgres.ps1 -PostgresBin 'C:/Program Files/PostgreSQL/18/bin' -Configuration Release -NoRestore
```

Điều chỉnh đường dẫn theo nơi cài PostgreSQL. Runner tạo cụm tạm và đánh dấu tiến trình kiểm thử. Unit Test dùng test double. Integration Test và fixture trình duyệt PayOS dùng `TestMailbox`, kèm các ca SMTP trên loopback. EF sử dụng `TEST_POSTGRES_CONNECTION` khi chạy ở chế độ kiểm thử và từ chối database nghiệp vụ. GitHub Actions dùng cụm PostgreSQL riêng trong [Backend CI](../../.github/workflows/backend-ci.yml).

Trong `ApiFactory`, hai worker `ConsultationAssignmentWorker` và `InstallationTestDeadlineWorker` chờ migration hoàn tất trước khi truy vấn. Với fixture lịch sử, chúng chỉ bắt đầu khi schema đã lên phiên bản hiện tại. Điều này giữ nguyên thứ tự chạy của bộ công bố driver và cho phép kiểm tra nâng cấp từ các phiên bản cũ. Backend chạy ngoài fixture vẫn yêu cầu áp dụng migration trước khi khởi động.

Để kiểm tra thanh toán đồng thời trên PostgreSQL tạm với PayOS giả lập, chạy từ thư mục Backend sau khi restore.

```powershell
./scripts/Test-Postgres.ps1 -PostgresBin 'C:/Program Files/PostgreSQL/18/bin' -Configuration Release -NoRestore -TestProject FarmMonitoring.IntegrationTests -Filter 'FullyQualifiedName~B11_owner_signs_before_installation|FullyQualifiedName~PayOsPaymentTests.|FullyQualifiedName~B942_balance_exposes'
```

Ca B11 thanh toán phần còn lại gửi đồng thời bốn yêu cầu dùng lại cùng một đơn và bốn webhook lặp. Kiểm tra mã đơn, số tiền, số lần tạo link, quyền truy cập của chủ trại khác và kết quả kích hoạt. Ca B942 kiểm tra khôi phục khi mất phản hồi tạo link. Thời gian chạy cả bài gồm khởi tạo database, migration và chuẩn bị dữ liệu nên cần đo riêng từng API khi đánh giá độ trễ.

Các ca kiểm tra upload video trên Windows cần `ffprobe`. Đặt `UavVideos__FfprobePath` cho tiến trình chạy test nếu binary chưa có trong `PATH`. Có thể dùng `-TestProject FarmMonitoring.IntegrationTests` cùng `-Filter` để chạy riêng ca tích hợp. Với Edge, chọn các file bằng `-BrowserSpec` và đặt `E2E_BUILD_PREVIEW=1` để phục vụ bản build Frontend riêng trên loopback.

### B13: đồng hồ và lịch quay lại trong fixture (UNVERIFIED)

Rà soát tĩnh Backend CI #99, commit `4f1b9b8`, ghi nhận từ kết quả đã cung cấp:
`B13_uses_active_farm_through_scoped_installation_and_payment(late: true)` nhận
409 thay vì 204 khi đặt lịch sau xử lý nghiệm thu `OnSite`. Cả hai giá trị `late`
đều chạy cùng đoạn này; nhánh thanh toán muộn chỉ bắt đầu trong
`VerifyZoneExpansionAsync`, sau khi luồng lắp đặt ban đầu hoàn tất.

Fixture cũ lấy lịch từ `DateTimeOffset.UtcNow`, rồi cố định đồng hồ ở giờ hẹn
chuyến bổ sung cộng một giây. Lịch xử lý OnSite lại lấy từ giờ hẹn ban đầu cộng
hai ngày, không đối chiếu ngày về HQ thực tế. Nếu giờ hẹn là 23:59:59.x giờ Việt
Nam, cộng một giây đẩy mốc về HQ sang ngày trùng với lịch OnSite. `TechnicianCalendar`
đúng khi chặn cả ngày có chuyến thực địa đã về, kể cả chuyến thuộc cùng job.
Đây là rủi ro fixture chứng minh được từ source; chưa có response body của lượt
CI lỗi để khẳng định đó chính là guard đã trả 409. Metadata GitHub xác nhận đúng
commit/job; raw log chưa truy cập được trong lượt rà soát này.

`RunFieldWorkflowAsync` nay chụp giờ hệ thống một lần vào `TestClock`, dùng đồng
hồ đó cho lịch và dữ liệu chuẩn bị của các chuyến ban đầu. Lịch bổ sung được
chọn 10:00 ngày Việt Nam kế tiếp, giữ cùng mốc trong báo cáo và yêu cầu đặt lịch.
Lịch OnSite lấy sau cả thời điểm giả lập hiện tại và mốc về HQ; lịch lắp Zone mở
rộng cũng tiến từ đồng hồ giả lập thay vì quay về giờ máy CI. Mốc 10:00 chừa đủ
thời gian cho route giả lập đi 20 phút, lắp 30 phút và về 25 phút trong cùng ngày.
Nhánh `late` vẫn tạo thanh toán lúc 23:58 và nhận callback sau bốn phút để kiểm
tra qua nửa đêm; không thay đổi các assertion thanh toán, phiên bản hoặc lịch sử.

Assertion đặt lịch vẫn yêu cầu đúng HTTP 204, bổ sung body, status, revision,
nhánh, giờ hiện tại, giờ hẹn và lịch sử chuyến khi thất bại. Assertion xử lý
`OnSite` cũng ghi body. Có kiểm tra trạng thái `WAITING_SUPPLEMENT` và lịch mới
nằm sau ngày về HQ. Không sửa guard `ScheduleAsync`, `PreviewTripAsync`,
`TechnicianCalendar`, `AcceptanceResolution`, migration B09 hoặc phạm vi Zone
của B911. API và quy trình nghiệp vụ không đổi, nên không sửa đặc tả nghiệp vụ.

Chỉ sửa local và rà soát tĩnh; không chạy test/build, không trigger CI, không
push. Kết quả cũ 409 unit và 513/514 integration không xác nhận bản sửa mới.
Cần lần thực thi được cho phép sau này để xác nhận cả hai nhánh B13 và các ca
B09/B11/B911 dùng chung helper; nếu vẫn 409, đọc body mới trước khi sửa tiếp.

### Cách ly SMTP và kiểm thử trình duyệt

- Với Playwright, chạy `./scripts/Test-Postgres.ps1 -Configuration Release -BrowserTests`. Có thể thêm `-BrowserSpec password.spec.js` để thử riêng khôi phục mật khẩu. Với thao tác thủ công, dùng `./scripts/Test-Postgres.ps1 -Configuration Release -ManualBrowser`, rồi mở `http://127.0.0.1:5179` sau khi runner báo sẵn sàng.
- Ca `password.spec.js` kiểm tra link thiết lập, mã khôi phục, gửi lại mã và các phần MIME. Đặt `E2E_EMAIL_PREVIEW_DIR` vào thư mục cục bộ khi cần xuất bốn ảnh email desktop và mobile. Đặt `E2E_ACCOUNT_EVIDENCE_DIR` khi cần chụp màn đăng nhập, khôi phục và thiết lập mật khẩu, hoặc màn quản lý người dùng từ `users.spec.js`. Ảnh email dùng dữ liệu kiểm thử và thay mã, token bằng giá trị minh họa. Ảnh biểu mẫu được chụp trước khi nhập mật khẩu hoặc mã.
- `SmtpTransportTests` kiểm tra envelope SMTP và tính duy nhất của `Message-ID` ngay cả khi hai database dùng lại cùng ID thông báo. Khi chẩn đoán Gmail, trạng thái `SENT` và thư trong mục Đã gửi chỉ xác nhận SMTP đã tiếp nhận. Đối chiếu `Message-ID` ở bên nhận và thư báo lỗi phân phối ở bên gửi để xác minh bước tiếp theo.
- Dùng `./scripts/Test-PaidBrowser.ps1` cho kịch bản MF01 có PayOS mock. Fixture phục vụ bản build Frontend riêng trên loopback và điều chỉnh đồng hồ để kiểm tra hạn thanh toán và giờ xuất phát. Các bước nghiệp vụ đi qua UI và API kiểm thử. Khi chạy ở chế độ kiểm thử, adapter thanh toán từ chối mọi kết nối PayOS thật và bỏ qua credential kế thừa.
- Một số ca Edge cần fixture riêng. Trước khi gọi `Test-PaidBrowser.ps1`, bật một biến cho ca cần chạy và xóa biến sau khi hoàn tất. `E2E_FREE_VISIT_FIXTURE` kiểm tra khảo sát trong vùng miễn phí bằng tuyến và đồng hồ giả lập. `E2E_SITE_VISIT_UI_FIXTURE` kiểm tra việc lưu thời gian chuẩn bị qua API cô lập. `E2E_MONITORING_FIXTURE` kiểm tra đồng bộ từ UAV Gateway với Sensor Gateway đã đăng ký. `B942_DEPOSIT_FIXTURE`, `B942_BALANCE_FIXTURE` và `B942_FARM_FIXTURE` lần lượt kiểm tra giữ kho khi link hết hạn, thanh toán sau nghiệm thu và hợp đồng Farm đã kích hoạt. Đặt biến tương ứng bằng `1`. Các fixture này dùng API loopback riêng ở cổng `5191` và tạo database mới cho từng lần chạy.
- Đặt `E2E_PUBLIC_CONSULTATION_FIXTURE=1` khi chạy `Test-Postgres.ps1 -PaidBrowserTests` để kiểm tra một yêu cầu từ danh mục công khai qua tiếp nhận tư vấn online, báo cáo, PayOS mock và xác nhận hồ sơ lắp đặt. Phần nghiệm thu và kích hoạt được kiểm tra riêng qua `B942_BALANCE_FIXTURE` và `B942_FARM_FIXTURE`. Chạy `B942_FARM_FIXTURE=1` cùng `E2E_PUBLIC_REPAIR_AUDIT=1` để đối chiếu chỉ đọc danh sách hợp đồng và thiết bị có thể chọn trên màn báo sự cố MF03 sau khi Farm được kích hoạt.
- Runner xác minh frontend và API thuộc lượt kiểm thử. API dùng `127.0.0.1:5189`. SMTP giả dùng `127.0.0.1:5190` và lưu từng thư, kể cả thư từ worker, vào mailbox tạm. Chỉ dùng địa chỉ hư cấu thuộc miền dành riêng, ưu tiên `example.test`. Khi cần đăng nhập thủ công hoặc kiểm nội dung thư, dùng file tài khoản thử và mailbox do runner báo. Giữ mã và mật khẩu ngoài ảnh, trace và báo cáo. Nhấn Enter để dừng dịch vụ và dọn dữ liệu tạm.
- Backend ở chế độ kiểm thử vô hiệu hóa SMTP theo mặc định và chỉ bật transport loopback qua `SMARTFARM_TEST_SMTP_PORT` do runner cấp sau khi mailbox sẵn sàng. Thiết lập SMTP từ `.env`, User Secrets, biến môi trường nghiệp vụ hoặc dòng lệnh không được dùng. Transport từ chối host bên ngoài, hostname phải phân giải, TLS, thông tin xác thực và địa chỉ nhận thật trước khi kết nối. Nếu guard từ chối, mailbox vắng mặt hoặc API không khớp lượt chạy, dừng và báo cáo.
- `localhost:8081`, Cloudflare Tunnel và Backend Docker đang phục vụ website là môi trường nghiệp vụ dùng Gmail. Để điều tra, chỉ đọc metadata Docker, log và database trong transaction chỉ đọc. Khi cần kiểm chứng nghiệp vụ ghi dữ liệu hoặc gửi thư, thực hiện trên harness. Chỉ kiểm thử Gmail thật khi người dùng cho phép rõ ràng và xác nhận người nhận.

## 6. Chạy stack Docker Desktop đã hợp nhất

Compose hiện có bốn service: `api`, `web`, `proxy` và `cloudflared`. PostgreSQL vẫn chạy trên Windows host; API trong container kết nối qua `host.docker.internal:5432`. Tạo `.env` từ `.env.example`, điền DB/JWT và `PUBLIC_BASE_URL`; Compose truyền bảy biến Email__* từ .env vào API. API đọc khóa PayOS từ Development User Secrets đã mount; URL return và cancel lấy từ PUBLIC_BASE_URL. Không đưa credentials vào Git.

Trước lần chạy đầu sau khi pull, kiểm tra migration của đúng database. API không tự migrate. Nếu có migration đang chờ, sao lưu database và thử trên bản sao PostgreSQL; chỉ cập nhật database thật sau khi người quản lý database xác nhận.

Từ thư mục chứa `compose.yaml`:

```powershell
docker compose config --quiet
docker compose up -d
docker compose ps
```

Mở `http://localhost:8081`. Sau khi có thay đổi source cần build image mới:

```powershell
docker compose build api web
docker compose up -d
```

Chỉ chạy bước `up -d` sau khi database đã ở migration tương thích với source mới; việc đổi image không tự cập nhật database. `uav_videos` và `data_protection_keys` là named volumes. Không dùng `docker compose down -v` để xử lý lỗi thông thường.

### Cloudflare Quick Tunnel và PayOS

Localhost và Quick Tunnel đi qua cùng Caddy, API, Web và database. Khởi động stack theo phần trên. Chỉ tạo lại Quick Tunnel khi cần URL mới. Kiểm tra các giao dịch đang chờ trước khi đổi URL checkout và webhook.

Mạng `ingress` nối Caddy tại `172.29.253.2`, cloudflared tại `172.29.253.3` và Backend tại `172.29.253.4`. Ba địa chỉ cố định bảo đảm Docker không cấp nhầm địa chỉ của Caddy khi khởi động Backend trước. Caddy chỉ nhận `CF-Connecting-IP` từ cloudflared, ghi đè `X-Forwarded-For` bằng địa chỉ khách đã xác định rồi loại bỏ `CF-Connecting-IP` trước khi chuyển tiếp. Backend chỉ tin một bước chuyển tiếp từ Caddy. Khi chạy trực tiếp, Backend dùng địa chỉ kết nối. Nếu subnet `172.29.253.0/29` trùng mạng hiện có, cập nhật đồng thời subnet và các địa chỉ tương ứng trong Compose, Caddyfile và cấu hình Backend.

1. Tạo lại riêng tunnel và xem log:

   ```powershell
   docker compose up -d --no-deps --force-recreate cloudflared
   docker compose logs --tail=100 cloudflared
   ```

   Lấy địa chỉ `https://<host>.trycloudflare.com` trong log. Kiểm tra log có `Registered tunnel connection` và mở URL trên trình duyệt. Container ở trạng thái Up chưa đủ để kết luận tunnel đã kết nối. Nếu log chỉ lặp `Unauthorized` và không còn đăng ký kết nối thành công, tạo lại riêng cloudflared để lấy Quick Tunnel mới. Hostname có thể đổi mỗi lần tạo lại tunnel.

2. Đặt `PUBLIC_BASE_URL=https://<host>.trycloudflare.com` trong `.env` Backend, dùng URL gốc và bỏ dấu gạch chéo cuối. Kiểm tra cấu hình và tạo lại riêng API:

   ```powershell
   docker compose config --quiet
   docker compose up -d --no-deps --force-recreate api
   ```

   Quy trình này cập nhật CORS, địa chỉ gốc của link thiết lập mật khẩu, link mở hồ sơ thanh toán trong email thông báo và PayOS return/cancel URL. Nếu thay cấu hình mạng hoặc Caddy, triển khai các service liên quan cùng nhau, rồi lấy hostname từ container cloudflared cuối cùng. Frontend gọi API cùng origin. Email khôi phục chứa mã để nhập trên website. Email đặt cọc dùng link checkout do PayOS cấp. Email thông báo số dư mở trang hợp đồng theo `PUBLIC_BASE_URL`.

3. Mở [trang quản trị PayOS](https://my.payos.vn), chọn đúng kênh thanh toán thử nghiệm và cập nhật webhook thành `https://<host>.trycloudflare.com/api/payments/payos/webhook`. Dùng thao tác kiểm tra và lưu của PayOS. Làm lại khi hostname Quick Tunnel thay đổi. Không đăng ký URL localhost hoặc URL return/cancel làm webhook.

4. Xác minh sau khi lưu. Mở cả `http://localhost:8081` và URL HTTPS. API bảo vệ như `/api/users` phải từ chối khi chưa đăng nhập. Với webhook, đối chiếu thời điểm PayOS kiểm tra với log API:

   ```powershell
   docker compose logs --since=5m api | Select-String 'PayOS webhook'
   ```

   Webhook chỉ chấp nhận POST. HTTP 405 khi mở bằng trình duyệt chỉ xác nhận route tồn tại. Payload chữ ký sai trả 400. Callback mẫu hợp lệ từ thao tác lưu của PayOS cần được Backend xác minh chữ ký và trả 200. Payload tự ký chỉ xác nhận khả năng nhận HTTPS và xử lý chữ ký tại Backend. Kiểm tra giao dịch thật là bước riêng.

Nếu Quick Tunnel không truy cập được, kiểm tra đăng ký kết nối và hostname trong log cloudflared. Nếu HTTPS trả 502, kiểm tra Caddy, API và Web trong Compose. Nếu webhook trả 400, xác nhận đúng hostname, đúng kênh PayOS và checksum key khớp kênh bằng cách đối chiếu trong nơi lưu bí mật. Giữ validation chữ ký và tránh in payload, token hoặc thông tin xác thực ra log.

### Theo dõi và cập nhật database

```powershell
docker compose logs --tail=100 api proxy web
docker compose logs --tail=100 cloudflared
```

Khi cần nâng migration cho database có dữ liệu: dừng trước bước apply, kiểm tra target, tạo full backup riêng (ví dụ `pg_dump -h localhost -p 5432 -U postgres -d UAV -Fc -f .\UAV-before-migration.dump`), thử migration trên bản sao, rồi yêu cầu chủ database xác nhận. Chỉ sau xác nhận mới chạy:

```powershell
dotnet ef database update --project src/FarmMonitoring.Infrastructure --startup-project src/FarmMonitoring.Api --configuration Release
```

Không chạy lệnh migration này khi `.env` hoặc biến môi trường có thể trỏ sang database thật mà chưa có backup và xác nhận.

## 7. Kiểm chứng Ground Collection cục bộ

Ground Collection dùng migration `20261208171148_GroundCollectionMission` và
contract trong `docs/api/API.md`. Migration mặc định các mission đã tồn tại thành
`UAV_FLIGHT`, lưu revision đã tải xuống và cho phép `started_at` của một kết quả
SKIPPED chưa từng đọc sensor là null. Không downgrade khi còn lịch sử ground.

Các lệnh đã dùng trong worktree backend (không dùng database production):

```powershell
dotnet test tests/FarmMonitoring.UnitTests/FarmMonitoring.UnitTests.csproj --filter 'FullyQualifiedName~GroundMissionRulesTests|FullyQualifiedName~MissionRulesTests|FullyQualifiedName~MissionTargetValidationTests|FullyQualifiedName~TelloMissionRulesTests|FullyQualifiedName~MissionLaunchRulesTests|FullyQualifiedName~LegacyOfflineHashTests' --nologo --verbosity quiet
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Test-Postgres.ps1 -PostgresBin 'D:/IDECode/PostgreSQL/18/bin' -TestProject FarmMonitoring.IntegrationTests -Filter 'FullyQualifiedName~DeviceMissionTests' -LogName ground-device-regression.log
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Test-Postgres.ps1 -PostgresBin 'D:/IDECode/PostgreSQL/18/bin' -TestProject FarmMonitoring.IntegrationTests -Filter 'FullyQualifiedName~DeviceMissionTests.Ground_' -LogName ground-final.log
```

`Test-Postgres.ps1` tạo cluster PostgreSQL mới trong `.local`, chọn cổng loopback
riêng, dùng database kiểm thử và TestMailbox; dừng cluster khi kết thúc. Không chạy
integration trực tiếp với connection string của stack đang vận hành.

Đã xác minh lại 48/48 unit test trong nhóm nêu trên sau các chỉnh sửa cuối,
không skip. Có 30/30 integration test DeviceMissionTests đạt ở lượt hồi quy trước
các chỉnh sửa cuối về nullable SKIPPED,
kết quả lần thử mới nhất và kiểm tra quyền thuê khi sync. Kết quả này không phải
kết quả của toàn bộ integration suite. Nhóm Ground cuối chạy riêng sau các chỉnh
sửa đó đạt **8/8**, không skip; log `.local/ground-final.log` ghi nhận Test Run
Successful, tổng thời gian 1,67 phút. Hai ca bổ sung xác minh SUCCESS rồi FAILED
cho mission FAILED, FAILED rồi SUCCESS cho mission COMPLETED khi có dữ liệu thật.

Build của lượt Ground cuối: 0 warning, 0 error. EF `has-pending-model-changes`
trên assembly vừa build xác nhận không có chênh lệch model/migration. Lệnh EF
dùng môi trường Testing và connection string thiết kế trỏ loopback không hoạt
động, không khởi động web host hoặc áp dụng migration vào database thật.

Các test kiểm tra gateway/revision/lịch, đọc dữ liệu có timestamp nguồn trước
mission, sync idempotent, kết quả SUCCESS/FAILED/TIMEOUT/SKIPPED, partial rejection,
thu hồi registration, hoàn thành và mất ACK. Route launch/consume, telemetry UAV
và hoàn thành thủ công bị từ chối cho ground. Test không điều khiển ESP8266, Pi
hoặc UAV thật; chưa xác minh độ ổn định mạng/phần cứng hay end-to-end trên thiết bị.
Không chạy GitHub Actions, không push, không thay đổi database production.


## Khắc phục NU1902/NU1903 khi restore hoặc dotnet run

Bản vá dependency ngày 2026-12-11 nâng Microsoft.Extensions.Identity.Core và Microsoft.Bcl.Cryptography lên 10.0.16; Options.ConfigurationExtensions lên cùng bản do dependency của Identity. Bcl.Cryptography được tham chiếu trực tiếp vì JWT hiện chọn bản transitive 10.0.2. Giữ NuGet audit và TreatWarningsAsErrors bật, không dùng NoWarn/NuGetAudit=false để chạy ứng dụng.

Sau khi cập nhật source, chạy `dotnet restore FarmMonitoring.slnx`, `dotnet build src/FarmMonitoring.Api` rồi dùng lại launch profile hiện có. Kiểm tra `dotnet --list-runtimes`: package update không nâng runtime máy. Cần cập nhật cả Microsoft.NETCore.App và Microsoft.AspNetCore.App lên 10.0.16 hoặc bản vá mới hơn của dòng 10.0; restart ứng dụng sau cập nhật. Với container/self-contained, rebuild và redeploy runtime tương ứng. Không cần đổi database hoặc API contract.

Nguồn bản vá: [Cryptography advisory](https://github.com/advisories/GHSA-jhxf-6qff-p2jg), [Identity advisory](https://github.com/advisories/GHSA-47j5-f64q-w7xc), [Identity normalization advisory](https://github.com/advisories/GHSA-fq9x-gv3c-8fxr). Đã đối chiếu API và MF01: thay đổi chỉ ở dependency, không đổi workflow nghiệp vụ.

### Chuẩn bị chuyển đổi Database cho mẫu Word

1. Trước khi bảo trì, xác nhận đúng máy chủ, Database và phiên bản đang chạy. Ghi lại image FE, BE và mã nguồn trước chuyển đổi. Đọc lại các bảng giữ kho, cọc, PayOS, hợp đồng và tài liệu theo tiêu chí của LinkRentalTermsAndDepositPolicies. Nếu có hồ sơ phát sinh hoặc bằng chứng thiếu, lập danh sách riêng để xác minh. Không tự điền phiên bản.
2. Sau khi được duyệt, tạm ngưng tiến trình ghi, đối chiếu lại hồ sơ trong thời gian bảo trì. Dùng PostgreSQL 18 với thông tin đăng nhập được bảo vệ và thư mục backup ngoài Git có giới hạn truy cập. Đặt PGHOST, PGPORT, PGUSER, PGDATABASE theo đích đã kiểm tra. Dùng tên tệp mới mỗi lượt. Tạo bản sao đầy đủ bằng `pg_dump -Fc --file=<backup>`, kiểm tra mã thoát, SHA-256 và `pg_restore --list <backup>`. Khôi phục vào Database cách ly trống trên máy chủ thử bằng `pg_restore --exit-on-error --single-transaction -d <database_thu> <backup>`. Lưu fingerprint các bảng tài chính, hợp đồng, PDF và xác nhận ở nơi bảo mật.
3. Kiểm tra migration đang ở 20261222153133_TrimUnusedEntityFields. Thử nâng bản sao đến 20261230190314_LinkRentalTermsAndDepositPolicies. So sánh toàn bộ cột ban đầu, số hàng, SHA-256 tài liệu, trạng thái kích hoạt, link cọc và policy. Kiểm tra không có cặp hiện hành lệch nhau. Chỉ sau khi đối chiếu đạt và có phê duyệt môi trường thực mới nâng đúng một migration trên đích và thay đồng bộ dịch vụ. Thử các API đọc trước khi mở lại ghi.
4. Nếu chưa cho phép ghi lại, khi phát hiện bất thường giữ hệ thống ở chế độ bảo trì, khôi phục image trước đó và dùng bản sao đã kiểm tra để khôi phục trên đích riêng, đối chiếu rồi chuyển kết nối. Chỉ hạ schema về TrimUnusedEntityFields khi đã xác nhận chưa có liên kết mới cần giữ. Nếu đã có phát sinh sau chuyển đổi, dừng ghi và sao lưu trạng thái mới. Không chạy Down hoặc ghi đè Database từ backup cũ khi chưa đối soát giao dịch, liên kết và tài liệu phát sinh.


Diễn tập trên bản sao Development cách ly bằng PostgreSQL 18. Hai khoản cọc liên kết lần lượt với điều khoản #1 và #3, cùng policy #1. Điều khoản #2 chưa xác minh policy. SHA-256 của dữ liệu gốc đã sắp thứ tự theo khóa ở sáu bảng rental_deposits, rental_terms_versions, rental_deposit_policy_versions, payos_transactions, electronic_rentals và rental_documents không đổi trước nâng, sau nâng và sau hạ schema. Đối chiếu bỏ qua đúng hai cột liên kết mới. Phải lặp lại với backup mới khi triển khai.
