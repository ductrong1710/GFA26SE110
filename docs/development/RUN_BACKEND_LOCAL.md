# Chạy backend SmartFarm sau khi pull

## 1. Chuẩn bị

- Cài .NET 10 SDK và PostgreSQL 18. Các lệnh dưới đây dùng PowerShell 7.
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

Với database trống, đặt hai biến dưới đây trước lần chạy đầu tiên. Dùng địa chỉ và mật khẩu riêng cho môi trường test. Seeder chỉ tạo Admin đầu tiên, sau đó có thể đăng nhập để tạo tài khoản kỹ sư.

```powershell
$env:SEED_ADMIN_EMAIL = 'admin@example.test'
$env:SEED_ADMIN_PASSWORD = '<mat-khau-manh-danh-cho-test>'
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

Điều chỉnh đường dẫn theo nơi cài PostgreSQL. GitHub Actions chạy [Backend CI](../../.github/workflows/backend-ci.yml) khi push hoặc mở pull request vào `BackEnd`.

## 6. Chạy stack Docker Desktop đã hợp nhất

Compose hiện có bốn service: `api`, `web`, `proxy` và `cloudflared`. PostgreSQL vẫn chạy trên Windows host; API trong container kết nối qua `host.docker.internal:5432`. Tạo `.env` từ `.env.example`, điền DB/JWT và `PUBLIC_BASE_URL`; PayOS/SMTP credentials của Compose được đọc từ Development User Secrets đã mount. Không đưa credentials vào Git.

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

`cloudflared` chuyển tiếp đến `proxy`; không recreate tunnel chỉ để kiểm tra website local. Nếu cần tạo URL Quick Tunnel mới, trước tiên xác nhận không có giao dịch đang chờ, sau đó mới recreate riêng tunnel và đọc URL từ log:

```powershell
docker compose up -d --force-recreate --no-deps cloudflared
docker compose logs --tail=100 cloudflared
```

Gán URL HTTPS mới vào `PUBLIC_BASE_URL`, rồi build/recreate API để nhận CORS, ReturnUrl, CancelUrl và consultation URL mới. Webhook PayOS phải được cập nhật riêng trong tài khoản PayOS cho endpoint `/api/payments/payos/webhook`; không dùng HTTP localhost cho callback khi PayOS credentials đang bật. Không tạo giao dịch thật để smoke test.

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
