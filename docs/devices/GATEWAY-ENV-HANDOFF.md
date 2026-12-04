# Bàn giao cấu hình môi trường và phân loại gateway

## Kết quả kiểm thử ngày 29/11/2026

| Phạm vi | Lệnh hoặc cách chạy | Kết quả thực tế |
| --- | --- | --- |
| Backend restore/build | Test-Postgres.ps1 gọi dotnet restore và dotnet build --configuration Release | Thành công, 0 warning và 0 error |
| Backend unit | dotnet test --configuration Release --no-build | 216/216 đạt |
| Backend integration | PostgreSQL 18 cô lập, dữ liệu test mới | 257/258 đạt trong lượt đầy đủ. FarmMembershipMigrationTests timeout khi dọn database. Chạy riêng trên cluster mới đạt 1/1. |
| Cấu hình host Release | dotnet vstest, filter EnvironmentStartupTests | 2/2 đạt, bao gồm đọc file và biến môi trường production có ưu tiên cao hơn |
| Frontend dependencies/build | npm install, npm run build | Thành công. Vite cảnh báo chunk lớn hơn 500 kB |
| Frontend unit/UI | npm test | Node 121/121, Vitest 178/178 đạt |
| Frontend lint | npm run lint | 0 lỗi, 2 warning tại DataTable.jsx và PaperEvidence.jsx |
| Playwright toàn bộ | Test-Postgres.ps1 -BrowserTests, Chromium, API và DB test thật | 6/8 đạt. Gateway types, crop seasons, crop support, responsive, user management và password đạt. |
| Raspberry Pi protocol | python -m pytest -q tests/test_backend.py tests/test_sensors.py tests/test_storage.py | 63/63 đạt |

Log backend nằm tại .local/gateway-verified-tests.log, .local/gateway-migration-retry-tests.log và .local/gw-env-verified.log. Log frontend ở thư mục tạm hệ điều hành, tên sep-fe-refactor-tests.log, sep-fe-gw-build.log, sep-fe-gw-lint-final.log và sep-fe-gw-e2e-latest.log. Playwright lưu trace và ảnh trong FrontEnd/test-results.

Hai ca Playwright còn lỗi được giữ để theo dõi.

- monitoring.spec.js mong GET /api/zones/compare trả 422 khi loại cảm biến thiếu đơn vị. Backend hiện trả 200 và unit null. Đã đối chiếu code hiện có và assertion từ trước thay đổi gateway. Đây là chênh lệch hợp đồng so sánh dữ liệu cảm biến.
- public-consultation.spec.js đã đi qua chỉnh sửa/xuất bản danh mục công khai, sau đó dừng tại lead có trạng thái PENDING_ACCEPTANCE. Màn hình ConsultationsPage hiện chỉ cho kỹ sư xử lý khi trạng thái là IN_PROGRESS. Trace ghi nhận phản hồi API thực tế. Luồng tư vấn cần được thống nhất trạng thái.

Các kiểm thử mới bao phủ hai loại gateway, UAV tùy chọn, từ chối gán UAV cho gateway cố định, filter, bảo vệ đổi loại, migration dữ liệu cũ, heartbeat, sync đúng farm, bản ghi unresolved ngoài farm, retry batch, chặn API nhiệm vụ trực tiếp và thu hồi quyền tải nhiệm vụ sau khi trả thiết bị. Fixture hợp đồng thuê được sửa để tính tháng theo ngày địa phương Việt Nam, phù hợp logic xác nhận hợp đồng hiện hành.

## Cấu hình mẫu và điều kiện triển khai

Backend .env.example có các nhóm ASPNETCORE_ENVIRONMENT, ConnectionStrings__DefaultConnection, Jwt__SecretKey, Jwt__Issuer, Jwt__Audience, Jwt__AccessTokenExpirationMinutes, Jwt__RefreshTokenExpirationDays, Cors__AllowedOrigins__0/1, PayOS__ClientId/ApiKey/ChecksumKey/ReturnUrl/CancelUrl, Email__Enabled/Host/Port/FromAddress/EnableSsl/Username/Password, SEED_ADMIN_EMAIL/PASSWORD. Frontend dùng VITE_API_BASE_URL, VITE_API_TIMEOUT, VITE_APP_NAME. Tên đầy đủ và giá trị công khai mẫu có trong hai file .env.example.

Tôi đã tạo JWT key ngẫu nhiên riêng trong .env local. Chuỗi kết nối PostgreSQL ứng dụng để trống vì chưa có credential hợp lệ trong workspace, user-secrets hoặc môi trường của máy. Các kiểm thử dùng database riêng do script tạo và dọn. Chưa áp dụng migration lên database ứng dụng. SQL trong DATABASE.md cho Admin liệt kê gateway chưa phân loại khi có kết nối đúng môi trường.

Migration mới là 20261128122510_NormalizeGatewayTypes, gồm mapping có căn cứ, index cho filter và ràng buộc gateway cố định có UAV null. Migration dựa trên schema MF-02 đang có trong workspace. Với dữ liệu cũ chỉ có nhãn phần cứng và chưa có bằng chứng nhiệm vụ/UAV, Admin cần xác nhận loại trước khi chọn cho nhiệm vụ mới.

Đã đọc hợp đồng RaspberryPi, ESP32 và ESP6288. Kết quả tương thích ở mức source và mô phỏng. Thiết bị thật, Docker runtime, GitHub Actions runner và thanh toán PayOS thực tế vẫn cần kiểm chứng trên môi trường tích hợp. Kiểm thử PayOS hiện xác minh cấu hình và chữ ký bằng SDK.

Bản bàn giao nằm trên hai nhánh BackEnd và FrontEnd, gồm phần MF-02 và cấu hình/phân loại gateway. File .env local được Git bỏ qua.

## Trước khi cập nhật

Trường `GatewayType` từng chứa nhãn phần cứng, ví dụ `ESP32` hoặc `RASPBERRY_PI`. Những nhãn này không cho biết thiết bị đặt trên UAV hay tại vườn. Backend đã xác thực từng gateway nhưng luồng đồng bộ không có nhiệm vụ chưa kiểm tra farm được giao. Việc chọn gateway cho nhiệm vụ cũng chưa tách hai vai trò.

Backend dùng nhiều nguồn cấu hình và chưa tự đọc `.env` từ gốc checkout. Lịch sử Git có thông tin PostgreSQL, khóa ký JWT và tài khoản Admin mẫu. Nếu môi trường đã dùng những giá trị đó, đổi mật khẩu PostgreSQL, xoay khóa ký JWT, đổi hoặc vô hiệu hóa tài khoản Admin mẫu và thu hồi phiên tương ứng. Migration được sửa để database mới không tạo tài khoản có mật khẩu công khai. Cần kiểm tra tài khoản đã tồn tại trên hệ thống cũ.

## Khởi chạy

1. Ở mỗi checkout, chỉ sao chép `.env.example` thành `.env` khi chưa có file local. Giữ cấu hình đã có. Hai file local được Git bỏ qua.
2. Tại BackEnd, đặt `ConnectionStrings__DefaultConnection` cho PostgreSQL và `Jwt__SecretKey` riêng đủ mạnh. Kiểm tra issuer, audience, thời hạn JWT và CORS. Điền các biến `PayOS__*`, `Email__*` và seed theo tính năng cần dùng. Xem [README backend](../../README.md) cho Visual Studio, Docker và thứ tự ưu tiên cấu hình.
3. Chạy `dotnet tool restore`, `dotnet restore`, `dotnet build` và `dotnet ef database update --project src/FarmMonitoring.Infrastructure --startup-project src/FarmMonitoring.Api` trên database đã chọn, rồi chạy `dotnet run --project src/FarmMonitoring.Api`. Tra cứu gateway cần phân loại bằng SQL ở mục `NormalizeGatewayTypes` trong [DATABASE.md](../architecture/DATABASE.md).
4. Tại FrontEnd, đặt `VITE_API_BASE_URL` đúng origin API, `VITE_API_TIMEOUT` tính bằng mili giây và `VITE_APP_NAME` nếu muốn đổi tên ứng dụng. Chạy `npm install` và `npm run dev`. Vite đóng gói các biến này vào ứng dụng của trình duyệt. Giữ toàn bộ khóa thanh toán, khóa ký, mật khẩu và API key của gateway ở phía server hoặc thiết bị.

## Kiểm tra theo vai trò

| Tình huống | Thao tác | Kết quả mong đợi |
| --- | --- | --- |
| Admin đăng ký gateway di động | Trong Devices chọn Create Gateway → UAV Gateway, nhập mã và tên. Có thể để trống UAV hoặc chọn UAV đang hoạt động. | Kho thiết bị hiển thị loại và liên kết UAV. |
| Admin đăng ký gateway cố định | Chọn Sensor Gateway trong cùng form. Khi chuyển từ UAV Gateway, giá trị UAV trong form được xóa. | Payload có `uavId: null`, danh sách hiển thị `Not applicable`. Gán farm qua quy trình thuê và lắp đặt. |
| Thiết bị cố định có credential | Gửi heartbeat, sau đó gửi batch có sensor của farm đã được giao, xen kẽ sensor ngoài farm. | Heartbeat cập nhật thời điểm hoạt động. Từng bản ghi ngoài phạm vi nhận `REJECTED`, kể cả bản ghi chưa có thời gian đáng tin cậy. |
| Người lập nhiệm vụ | Chọn UAV và farm ở wizard. Thử dùng ID gateway cố định qua API trực tiếp. | Wizard chỉ liệt kê UAV gateway đủ điều kiện. Backend kiểm tra độc lập khi tạo, xếp lịch, tải kế hoạch và thực hiện. |
| Admin rà soát gateway cũ | Xem nhãn gốc, lịch sử nhiệm vụ, hợp đồng và phân công. Giải quyết phân công xung đột trước khi đổi loại. | Giữ nguyên ID thiết bị, credential và dữ liệu lịch sử. |

Chi tiết payload, mã lỗi và quy tắc đồng bộ có trong [API.md](../api/API.md) và [BUSINESS_RULES.md](../business/BUSINESS_RULES.md). Giao thức đăng ký/ACK ESP8266, header xác thực, `batchKey` và các endpoint thiết bị tiếp tục dùng hợp đồng hiện có.

## Danh sách file

Đường dẫn tính từ gốc nhánh tương ứng. Danh sách ghi những file có chỉnh sửa cho yêu cầu cấu hình và phân loại gateway.

### BackEnd · Tạo mới

```text
.env
.env.example
docs/devices/GATEWAY-ENV-HANDOFF.md
src/FarmMonitoring.Domain/Constants/GatewayTypes.cs
src/FarmMonitoring.Infrastructure/Configuration/EnvironmentFile.cs
src/FarmMonitoring.Infrastructure/Persistence/Migrations/20261128122510_NormalizeGatewayTypes.Designer.cs
src/FarmMonitoring.Infrastructure/Persistence/Migrations/20261128122510_NormalizeGatewayTypes.cs
tests/FarmMonitoring.IntegrationTests/Common/EnvironmentStartupTests.cs
tests/FarmMonitoring.UnitTests/Common/EnvironmentFileTests.cs
```

### BackEnd · Chỉnh sửa

```text
.dockerignore
.github/workflows/backend-ci.yml
.gitignore
API.md
BUSINESS_RULES.md
DATABASE.md
README.md
docs/development/RUN_BACKEND_LOCAL.md
src/FarmMonitoring.Api/Controllers/Equipment/GatewaysController.cs
src/FarmMonitoring.Api/Extensions/ApiServiceExtensions.cs
src/FarmMonitoring.Api/Program.cs
src/FarmMonitoring.Api/Properties/launchSettings.json
src/FarmMonitoring.Api/appsettings.Development.json
src/FarmMonitoring.Api/appsettings.json
src/FarmMonitoring.Application/Features/Equipment/Contracts/EquipmentContracts.cs
src/FarmMonitoring.Application/Features/Equipment/Services/EquipmentService.cs
src/FarmMonitoring.Application/Features/Equipment/Validators/EquipmentValidators.cs
src/FarmMonitoring.Application/Features/Missions/Services/FlightTestService.cs
src/FarmMonitoring.Application/Features/DeviceIntegration/Services/DeviceMissionService.cs
src/FarmMonitoring.Application/Features/Missions/Services/MissionLaunchService.cs
src/FarmMonitoring.Application/Features/Missions/Rules/MissionLifecycle.cs
src/FarmMonitoring.Application/Features/DeviceIntegration/Services/SyncService.cs
src/FarmMonitoring.Application/Features/DeviceIntegration/Services/TelemetryService.cs
src/FarmMonitoring.Application/Features/Equipment/Interfaces/IEquipmentRepository.cs
src/FarmMonitoring.Application/Features/DeviceIntegration/Interfaces/ISyncRepository.cs
src/FarmMonitoring.Infrastructure/Options/JwtOptions.cs
src/FarmMonitoring.Infrastructure/DependencyInjection/DependencyInjection.cs
src/FarmMonitoring.Infrastructure/Integrations/Payments/PayOs/PayOsSdkClient.cs
src/FarmMonitoring.Infrastructure/Persistence/AppDbContextFactory.cs
src/FarmMonitoring.Infrastructure/Persistence/Configurations/Equipment/GatewayConfiguration.cs
src/FarmMonitoring.Infrastructure/Persistence/Migrations/20261013014617_SeedSampleAdministrator.cs
src/FarmMonitoring.Infrastructure/Persistence/Migrations/AppDbContextModelSnapshot.cs
src/FarmMonitoring.Infrastructure/Repositories/Equipment/EquipmentRepository.cs
src/FarmMonitoring.Infrastructure/Repositories/Missions/FlightTestRepository.cs
src/FarmMonitoring.Infrastructure/Repositories/Missions/MissionRepository.cs
src/FarmMonitoring.Infrastructure/Repositories/DeviceIntegration/SyncRepository.cs
tests/FarmMonitoring.IntegrationTests/Monitoring/AlertTests.cs
tests/FarmMonitoring.IntegrationTests/Fixtures/ApiFactory.cs
tests/FarmMonitoring.IntegrationTests/Consultations/ConsultationTests.cs
tests/FarmMonitoring.IntegrationTests/DeviceIntegration/DeviceMissionTests.cs
tests/FarmMonitoring.IntegrationTests/Equipment/EquipmentTests.cs
tests/FarmMonitoring.IntegrationTests/Farms/FarmScopeSecurityTests.cs
tests/FarmMonitoring.IntegrationTests/Missions/FlightTestTests.cs
tests/FarmMonitoring.IntegrationTests/Equipment/GatewayCredentialTests.cs
tests/FarmMonitoring.IntegrationTests/Identity/HumanRoleTests.cs
tests/FarmMonitoring.IntegrationTests/Missions/MissionTests.cs
tests/FarmMonitoring.IntegrationTests/Maintenance/OperationalWorkflowTests.cs
tests/FarmMonitoring.IntegrationTests/Identity/SampleAdminMigrationTests.cs
tests/FarmMonitoring.IntegrationTests/DeviceIntegration/SyncTests.cs
tests/FarmMonitoring.IntegrationTests/DeviceIntegration/TelemetryTests.cs
tests/FarmMonitoring.IntegrationTests/UavServices/UavServiceTests.cs
tests/FarmMonitoring.UnitTests/Common/AppDbContextFactoryTests.cs
tests/FarmMonitoring.UnitTests/Equipment/EquipmentValidationTests.cs
tests/FarmMonitoring.UnitTests/Payments/PayOsServiceTests.cs
tests/FarmMonitoring.UnitTests/DeviceIntegration/SyncRetryTests.cs
tests/FarmMonitoring.UnitTests/DeviceIntegration/UnresolvedRecordTests.cs
```

### FrontEnd · Tạo mới

```text
.env
e2e/gateway-types.spec.js
e2e/monitoring-rental.js
src/components/app/GatewayDetailDialog.jsx
tests/gateway-types.test.jsx
```

### FrontEnd · Chỉnh sửa

```text
.env.example
.github/workflows/mf04-browser.yml
.gitignore
README.md
e2e/crop-seasons.spec.js
e2e/crop-support.spec.js
e2e/install-and-activate.js
e2e/monitoring.spec.js
e2e/password.spec.js
e2e/public-consultation.spec.js
e2e/responsive.spec.js
e2e/submit-installation.js
e2e/users.spec.js
package.json
scripts/Test-Browser.ps1
src/components/PublicDeviceCard.jsx
src/components/app/EquipmentDialog.jsx
src/config/api.js
src/context/ApiOperationsProvider.jsx
src/main.jsx
src/pages/app/CreateMissionPage.jsx
src/pages/app/DevicesPage.jsx
src/services/api/adapters.js
src/services/api/planning.js
src/services/api/selectors.js
tests/api-adapters.test.js
tests/gateway-credentials.test.jsx
tests/tello-planning.test.js
```
