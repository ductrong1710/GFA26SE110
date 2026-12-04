# Backend folder refactor report

Ngày: 2026-12-04. Nhánh: `BackEnd`. Baseline: `7774fd8a70e9ad047ea6a33c52db778d5580fe30`. Không commit/push/merge; không sửa nhánh khác.

## 1. Executive Summary

Đã tổ chức 424 file theo feature bên trong 4 tầng hiện hữu. Tất cả 600 file được Git theo dõi trước refactor được bảo toàn. Không thay namespace hoặc nội dung C#, không tạo project/dependency/migration mới trong sản phẩm. Các file tài liệu được cập nhật đường dẫn và điều hướng.

## 2. Cấu trúc trước refactor

```text
root: nhiều tài liệu API/kiến trúc/nghiệp vụ/thiết bị đặt cạnh solution
Api/Controllers/*.cs
Application/Interfaces/*.cs
Application/Features/{Auth,Users,Alerts,SensorData,Thresholds,Sync,Telemetry,TechnicalSupport,...}
Domain/Entities/*.cs
Infrastructure/Persistence/{Configurations,Repositories}/*.cs
Infrastructure/{DependencyInjection,EnvironmentFile,PayOsSdkClient,UavVideoStorage}.cs
tests/{FarmMonitoring.UnitTests,FarmMonitoring.IntegrationTests}/*.cs
```

## 3. Các vấn đề của cấu trúc cũ

Controller, entity, mapping, repository và test cùng nằm trong thư mục lớn; tên nhóm Auth/Users, Alerts/SensorData/Thresholds, TechnicalSupport chưa thống nhất xuyên tầng. Interface nghiệp vụ tách khỏi feature. Adapter/DI nằm ở gốc Infrastructure; tài liệu khó tìm từ README.

## 4. Cấu trúc sau refactor

Xem [cây thư mục README](../../README.md#structure) và [FEATURE_MAP](../architecture/FEATURE_MAP.md). Migration vẫn ở `src/FarmMonitoring.Infrastructure/Persistence/Migrations/`. Solution, project, CI, Docker và script giữ nguyên vị trí.

## 5. Feature và trách nhiệm

| Feature | Trách nhiệm |
|---|---|
| Identity | Đăng nhập, tài khoản, vai trò, mật khẩu, JWT/refresh token |
| Consultations | Tư vấn, khảo sát, đề xuất thiết bị, phí/lịch tại vườn |
| Installations | Duyệt yêu cầu, phân công, hồ sơ, thiết bị và nghiệm thu lắp đặt |
| Farms | Trang trại, vùng, ranh giới, thành viên và quyền theo farm |
| Equipment | UAV/gateway, tài sản, lịch sử, cấp/thu hồi credential |
| Sensors | Sensor node, loại cảm biến, kênh đo |
| Monitoring | Dữ liệu đo, ngưỡng, cảnh báo, bản ghi chưa giải quyết |
| Missions | Lập kế hoạch, launch approval, lifecycle và flight test |
| DeviceIntegration | Xác thực thiết bị, heartbeat, mission device API, sync, telemetry |
| UavServices | Yêu cầu UAV, báo giá, lịch, video và nghiệm thu |
| Rentals | Hợp đồng thuê và thiết bị được cấp theo hợp đồng |
| Maintenance | Sự cố, bảo trì, công việc kỹ thuật, thay thế và lịch vận hành |
| Payments | payOS checkout/webhook và snapshot giao dịch |
| CropManagement | Mùa vụ, hoạt động canh tác và hỗ trợ cây trồng |
| Reports | Báo cáo và tổng hợp dữ liệu |
| Notifications | Thông báo người dùng và hàng đợi gửi email |
| PublicInformation | Nội dung, giá và thông tin liên hệ công khai |

## 6. Bảng ánh xạ đường dẫn cũ → mới

Đường dẫn tương đối từ gốc BackEnd. Bảng này cố ý giữ đường dẫn cũ để tra lịch sử; không phải tham chiếu tới file hiện hữu.

| Cũ | Mới |
|---|---|
| `API.md` | `docs/api/API.md` |
| `ARCHITECTURE.md` | `docs/architecture/ARCHITECTURE.md` |
| `BE_FLOW_CHANGES_2026-11-03.txt` | `docs/archive/BE_FLOW_CHANGES_2026-11-03.txt` |
| `BUSINESS_RULES.md` | `docs/business/BUSINESS_RULES.md` |
| `CODEX_MASTER_PROMPT.md` | `docs/prompts/CODEX_MASTER_PROMPT.md` |
| `DATABASE.md` | `docs/architecture/DATABASE.md` |
| `FRONTEND_API_INTEGRATION.md` | `docs/api/FRONTEND_API_INTEGRATION.md` |
| `GATEWAY_CREDENTIAL_IMPLEMENTATION.md` | `docs/devices/GATEWAY_CREDENTIAL_IMPLEMENTATION.md` |
| `MF04.md` | `docs/business/MF04.md` |
| `docs/CI.md` | `docs/development/CI.md` |
| `docs/DEVICE_MISSION_IMPLEMENTATION.md` | `docs/devices/DEVICE_MISSION_IMPLEMENTATION.md` |
| `docs/FLIGHT_TEST_RUNBOOK.md` | `docs/devices/FLIGHT_TEST_RUNBOOK.md` |
| `docs/GATEWAY-ENV-HANDOFF.md` | `docs/devices/GATEWAY-ENV-HANDOFF.md` |
| `docs/MF02-FILES.md` | `docs/business/MF02-FILES.md` |
| `docs/MF02.md` | `docs/business/MF02.md` |
| `docs/RUN_BACKEND_LOCAL.md` | `docs/development/RUN_BACKEND_LOCAL.md` |
| `src/FarmMonitoring.Api/Controllers/AlertsController.cs` | `src/FarmMonitoring.Api/Controllers/Monitoring/AlertsController.cs` |
| `src/FarmMonitoring.Api/Controllers/AuthController.cs` | `src/FarmMonitoring.Api/Controllers/Identity/AuthController.cs` |
| `src/FarmMonitoring.Api/Controllers/ConsultationsController.cs` | `src/FarmMonitoring.Api/Controllers/Consultations/ConsultationsController.cs` |
| `src/FarmMonitoring.Api/Controllers/CropConditionReportsController.cs` | `src/FarmMonitoring.Api/Controllers/CropManagement/CropConditionReportsController.cs` |
| `src/FarmMonitoring.Api/Controllers/CropSeasonsController.cs` | `src/FarmMonitoring.Api/Controllers/CropManagement/CropSeasonsController.cs` |
| `src/FarmMonitoring.Api/Controllers/DeviceIncidentsController.cs` | `src/FarmMonitoring.Api/Controllers/Maintenance/DeviceIncidentsController.cs` |
| `src/FarmMonitoring.Api/Controllers/DeviceMissionsController.cs` | `src/FarmMonitoring.Api/Controllers/DeviceIntegration/DeviceMissionsController.cs` |
| `src/FarmMonitoring.Api/Controllers/FarmMembersController.cs` | `src/FarmMonitoring.Api/Controllers/Farms/FarmMembersController.cs` |
| `src/FarmMonitoring.Api/Controllers/FarmsController.cs` | `src/FarmMonitoring.Api/Controllers/Farms/FarmsController.cs` |
| `src/FarmMonitoring.Api/Controllers/FlightTestsController.cs` | `src/FarmMonitoring.Api/Controllers/Missions/FlightTestsController.cs` |
| `src/FarmMonitoring.Api/Controllers/GatewayCredentialsController.cs` | `src/FarmMonitoring.Api/Controllers/Equipment/GatewayCredentialsController.cs` |
| `src/FarmMonitoring.Api/Controllers/GatewayHeartbeatController.cs` | `src/FarmMonitoring.Api/Controllers/DeviceIntegration/GatewayHeartbeatController.cs` |
| `src/FarmMonitoring.Api/Controllers/GatewaysController.cs` | `src/FarmMonitoring.Api/Controllers/Equipment/GatewaysController.cs` |
| `src/FarmMonitoring.Api/Controllers/InstallationDevicesController.cs` | `src/FarmMonitoring.Api/Controllers/Installations/InstallationDevicesController.cs` |
| `src/FarmMonitoring.Api/Controllers/InstallationDossiersController.cs` | `src/FarmMonitoring.Api/Controllers/Installations/InstallationDossiersController.cs` |
| `src/FarmMonitoring.Api/Controllers/InstallationJobsController.cs` | `src/FarmMonitoring.Api/Controllers/Installations/InstallationJobsController.cs` |
| `src/FarmMonitoring.Api/Controllers/InstallationReportsController.cs` | `src/FarmMonitoring.Api/Controllers/Installations/InstallationReportsController.cs` |
| `src/FarmMonitoring.Api/Controllers/InstallationRequestsController.cs` | `src/FarmMonitoring.Api/Controllers/Installations/InstallationRequestsController.cs` |
| `src/FarmMonitoring.Api/Controllers/MaintenanceSchedulesController.cs` | `src/FarmMonitoring.Api/Controllers/Maintenance/MaintenanceSchedulesController.cs` |
| `src/FarmMonitoring.Api/Controllers/MissionsController.cs` | `src/FarmMonitoring.Api/Controllers/Missions/MissionsController.cs` |
| `src/FarmMonitoring.Api/Controllers/NotificationsController.cs` | `src/FarmMonitoring.Api/Controllers/Notifications/NotificationsController.cs` |
| `src/FarmMonitoring.Api/Controllers/OperationsController.cs` | `src/FarmMonitoring.Api/Controllers/Maintenance/OperationsController.cs` |
| `src/FarmMonitoring.Api/Controllers/PayOsController.cs` | `src/FarmMonitoring.Api/Controllers/Payments/PayOsController.cs` |
| `src/FarmMonitoring.Api/Controllers/ProposalsController.cs` | `src/FarmMonitoring.Api/Controllers/Consultations/ProposalsController.cs` |
| `src/FarmMonitoring.Api/Controllers/PublicContactAdminController.cs` | `src/FarmMonitoring.Api/Controllers/PublicInformation/PublicContactAdminController.cs` |
| `src/FarmMonitoring.Api/Controllers/PublicContentAdminController.cs` | `src/FarmMonitoring.Api/Controllers/PublicInformation/PublicContentAdminController.cs` |
| `src/FarmMonitoring.Api/Controllers/PublicContentController.cs` | `src/FarmMonitoring.Api/Controllers/PublicInformation/PublicContentController.cs` |
| `src/FarmMonitoring.Api/Controllers/RentalContractsController.cs` | `src/FarmMonitoring.Api/Controllers/Rentals/RentalContractsController.cs` |
| `src/FarmMonitoring.Api/Controllers/ReportsController.cs` | `src/FarmMonitoring.Api/Controllers/Reports/ReportsController.cs` |
| `src/FarmMonitoring.Api/Controllers/SensorChannelsController.cs` | `src/FarmMonitoring.Api/Controllers/Sensors/SensorChannelsController.cs` |
| `src/FarmMonitoring.Api/Controllers/SensorDataController.cs` | `src/FarmMonitoring.Api/Controllers/Monitoring/SensorDataController.cs` |
| `src/FarmMonitoring.Api/Controllers/SensorNodesController.cs` | `src/FarmMonitoring.Api/Controllers/Sensors/SensorNodesController.cs` |
| `src/FarmMonitoring.Api/Controllers/SensorTypesController.cs` | `src/FarmMonitoring.Api/Controllers/Sensors/SensorTypesController.cs` |
| `src/FarmMonitoring.Api/Controllers/ServiceJobsController.cs` | `src/FarmMonitoring.Api/Controllers/Maintenance/ServiceJobsController.cs` |
| `src/FarmMonitoring.Api/Controllers/ServiceReplacementsController.cs` | `src/FarmMonitoring.Api/Controllers/Maintenance/ServiceReplacementsController.cs` |
| `src/FarmMonitoring.Api/Controllers/ServiceReportsController.cs` | `src/FarmMonitoring.Api/Controllers/Maintenance/ServiceReportsController.cs` |
| `src/FarmMonitoring.Api/Controllers/SiteVisitsController.cs` | `src/FarmMonitoring.Api/Controllers/Consultations/SiteVisitsController.cs` |
| `src/FarmMonitoring.Api/Controllers/SyncController.cs` | `src/FarmMonitoring.Api/Controllers/DeviceIntegration/SyncController.cs` |
| `src/FarmMonitoring.Api/Controllers/TelemetryController.cs` | `src/FarmMonitoring.Api/Controllers/DeviceIntegration/TelemetryController.cs` |
| `src/FarmMonitoring.Api/Controllers/ThresholdsController.cs` | `src/FarmMonitoring.Api/Controllers/Monitoring/ThresholdsController.cs` |
| `src/FarmMonitoring.Api/Controllers/UavServicesController.cs` | `src/FarmMonitoring.Api/Controllers/UavServices/UavServicesController.cs` |
| `src/FarmMonitoring.Api/Controllers/UavsController.cs` | `src/FarmMonitoring.Api/Controllers/Equipment/UavsController.cs` |
| `src/FarmMonitoring.Api/Controllers/UsersController.cs` | `src/FarmMonitoring.Api/Controllers/Identity/UsersController.cs` |
| `src/FarmMonitoring.Api/Controllers/ZonesController.cs` | `src/FarmMonitoring.Api/Controllers/Farms/ZonesController.cs` |
| `src/FarmMonitoring.Application/Common/AccessDeniedException.cs` | `src/FarmMonitoring.Application/Common/Exceptions/AccessDeniedException.cs` |
| `src/FarmMonitoring.Application/Common/AuthException.cs` | `src/FarmMonitoring.Application/Common/Exceptions/AuthException.cs` |
| `src/FarmMonitoring.Application/Common/BusinessRuleException.cs` | `src/FarmMonitoring.Application/Common/Exceptions/BusinessRuleException.cs` |
| `src/FarmMonitoring.Application/Common/EvidenceImages.cs` | `src/FarmMonitoring.Application/Common/Utilities/EvidenceImages.cs` |
| `src/FarmMonitoring.Application/Common/Pagination.cs` | `src/FarmMonitoring.Application/Common/Pagination/Pagination.cs` |
| `src/FarmMonitoring.Application/Common/ResourceExceptions.cs` | `src/FarmMonitoring.Application/Common/Exceptions/ResourceExceptions.cs` |
| `src/FarmMonitoring.Application/Features/Alerts/AlertContracts.cs` | `src/FarmMonitoring.Application/Features/Monitoring/Contracts/AlertContracts.cs` |
| `src/FarmMonitoring.Application/Features/Alerts/AlertMonitoringService.cs` | `src/FarmMonitoring.Application/Features/Monitoring/Services/AlertMonitoringService.cs` |
| `src/FarmMonitoring.Application/Features/Alerts/AlertService.cs` | `src/FarmMonitoring.Application/Features/Monitoring/Services/AlertService.cs` |
| `src/FarmMonitoring.Application/Features/Alerts/EmailDeliveryService.cs` | `src/FarmMonitoring.Application/Features/Notifications/EmailDeliveryService.cs` |
| `src/FarmMonitoring.Application/Features/Auth/AuthContracts.cs` | `src/FarmMonitoring.Application/Features/Identity/Contracts/AuthContracts.cs` |
| `src/FarmMonitoring.Application/Features/Auth/AuthService.cs` | `src/FarmMonitoring.Application/Features/Identity/Services/AuthService.cs` |
| `src/FarmMonitoring.Application/Features/Auth/AuthValidators.cs` | `src/FarmMonitoring.Application/Features/Identity/Validators/AuthValidators.cs` |
| `src/FarmMonitoring.Application/Features/Auth/PasswordService.cs` | `src/FarmMonitoring.Application/Features/Identity/Services/PasswordService.cs` |
| `src/FarmMonitoring.Application/Features/Consultations/ConsultationContracts.cs` | `src/FarmMonitoring.Application/Features/Consultations/Contracts/ConsultationContracts.cs` |
| `src/FarmMonitoring.Application/Features/Consultations/ConsultationService.cs` | `src/FarmMonitoring.Application/Features/Consultations/Services/ConsultationService.cs` |
| `src/FarmMonitoring.Application/Features/Consultations/InstallationDossierService.cs` | `src/FarmMonitoring.Application/Features/Installations/Services/InstallationDossierService.cs` |
| `src/FarmMonitoring.Application/Features/Consultations/PayOsService.cs` | `src/FarmMonitoring.Application/Features/Payments/PayOsService.cs` |
| `src/FarmMonitoring.Application/Features/Consultations/ProposalContracts.cs` | `src/FarmMonitoring.Application/Features/Consultations/Contracts/ProposalContracts.cs` |
| `src/FarmMonitoring.Application/Features/Consultations/ProposalService.cs` | `src/FarmMonitoring.Application/Features/Consultations/Services/ProposalService.cs` |
| `src/FarmMonitoring.Application/Features/Consultations/SiteVisitContracts.cs` | `src/FarmMonitoring.Application/Features/Consultations/Contracts/SiteVisitContracts.cs` |
| `src/FarmMonitoring.Application/Features/Consultations/SiteVisitPricing.cs` | `src/FarmMonitoring.Application/Features/Consultations/Rules/SiteVisitPricing.cs` |
| `src/FarmMonitoring.Application/Features/Consultations/SiteVisitService.cs` | `src/FarmMonitoring.Application/Features/Consultations/Services/SiteVisitService.cs` |
| `src/FarmMonitoring.Application/Features/Consultations/SurveyContracts.cs` | `src/FarmMonitoring.Application/Features/Consultations/Contracts/SurveyContracts.cs` |
| `src/FarmMonitoring.Application/Features/CropSeasons/CropSeasonContracts.cs` | `src/FarmMonitoring.Application/Features/CropManagement/CropSeasonContracts.cs` |
| `src/FarmMonitoring.Application/Features/CropSeasons/CropSeasonService.cs` | `src/FarmMonitoring.Application/Features/CropManagement/CropSeasonService.cs` |
| `src/FarmMonitoring.Application/Features/CropSupport/CropSupportContracts.cs` | `src/FarmMonitoring.Application/Features/CropManagement/CropSupportContracts.cs` |
| `src/FarmMonitoring.Application/Features/CropSupport/CropSupportService.cs` | `src/FarmMonitoring.Application/Features/CropManagement/CropSupportService.cs` |
| `src/FarmMonitoring.Application/Features/Equipment/EquipmentContracts.cs` | `src/FarmMonitoring.Application/Features/Equipment/Contracts/EquipmentContracts.cs` |
| `src/FarmMonitoring.Application/Features/Equipment/EquipmentService.cs` | `src/FarmMonitoring.Application/Features/Equipment/Services/EquipmentService.cs` |
| `src/FarmMonitoring.Application/Features/Equipment/EquipmentValidators.cs` | `src/FarmMonitoring.Application/Features/Equipment/Validators/EquipmentValidators.cs` |
| `src/FarmMonitoring.Application/Features/Equipment/GatewayCredentialContracts.cs` | `src/FarmMonitoring.Application/Features/Equipment/Contracts/GatewayCredentialContracts.cs` |
| `src/FarmMonitoring.Application/Features/Equipment/GatewayCredentialService.cs` | `src/FarmMonitoring.Application/Features/Equipment/Services/GatewayCredentialService.cs` |
| `src/FarmMonitoring.Application/Features/Equipment/GatewayPresence.cs` | `src/FarmMonitoring.Application/Features/Equipment/Rules/GatewayPresence.cs` |
| `src/FarmMonitoring.Application/Features/Farms/BoundaryGeometry.cs` | `src/FarmMonitoring.Application/Features/Farms/Rules/BoundaryGeometry.cs` |
| `src/FarmMonitoring.Application/Features/Farms/FarmAccessService.cs` | `src/FarmMonitoring.Application/Features/Farms/Services/FarmAccessService.cs` |
| `src/FarmMonitoring.Application/Features/Farms/FarmContracts.cs` | `src/FarmMonitoring.Application/Features/Farms/Contracts/FarmContracts.cs` |
| `src/FarmMonitoring.Application/Features/Farms/FarmMembershipService.cs` | `src/FarmMonitoring.Application/Features/Farms/Services/FarmMembershipService.cs` |
| `src/FarmMonitoring.Application/Features/Farms/FarmService.cs` | `src/FarmMonitoring.Application/Features/Farms/Services/FarmService.cs` |
| `src/FarmMonitoring.Application/Features/Farms/FarmValidators.cs` | `src/FarmMonitoring.Application/Features/Farms/Validators/FarmValidators.cs` |
| `src/FarmMonitoring.Application/Features/FlightTests/FlightTestContracts.cs` | `src/FarmMonitoring.Application/Features/Missions/Contracts/FlightTestContracts.cs` |
| `src/FarmMonitoring.Application/Features/FlightTests/FlightTestService.cs` | `src/FarmMonitoring.Application/Features/Missions/Services/FlightTestService.cs` |
| `src/FarmMonitoring.Application/Features/Installations/InstallationDeviceService.cs` | `src/FarmMonitoring.Application/Features/Installations/Services/InstallationDeviceService.cs` |
| `src/FarmMonitoring.Application/Features/Installations/InstallationJobService.cs` | `src/FarmMonitoring.Application/Features/Installations/Services/InstallationJobService.cs` |
| `src/FarmMonitoring.Application/Features/Installations/InstallationReportService.cs` | `src/FarmMonitoring.Application/Features/Installations/Services/InstallationReportService.cs` |
| `src/FarmMonitoring.Application/Features/Installations/InstallationReviewService.cs` | `src/FarmMonitoring.Application/Features/Installations/Services/InstallationReviewService.cs` |
| `src/FarmMonitoring.Application/Features/Missions/DeviceMissionContracts.cs` | `src/FarmMonitoring.Application/Features/DeviceIntegration/Contracts/DeviceMissionContracts.cs` |
| `src/FarmMonitoring.Application/Features/Missions/DeviceMissionService.cs` | `src/FarmMonitoring.Application/Features/DeviceIntegration/Services/DeviceMissionService.cs` |
| `src/FarmMonitoring.Application/Features/Missions/MissionContracts.cs` | `src/FarmMonitoring.Application/Features/Missions/Contracts/MissionContracts.cs` |
| `src/FarmMonitoring.Application/Features/Missions/MissionLaunchRules.cs` | `src/FarmMonitoring.Application/Features/Missions/Rules/MissionLaunchRules.cs` |
| `src/FarmMonitoring.Application/Features/Missions/MissionLaunchService.cs` | `src/FarmMonitoring.Application/Features/Missions/Services/MissionLaunchService.cs` |
| `src/FarmMonitoring.Application/Features/Missions/MissionLifecycle.cs` | `src/FarmMonitoring.Application/Features/Missions/Rules/MissionLifecycle.cs` |
| `src/FarmMonitoring.Application/Features/Missions/MissionService.cs` | `src/FarmMonitoring.Application/Features/Missions/Services/MissionService.cs` |
| `src/FarmMonitoring.Application/Features/Missions/MissionValidators.cs` | `src/FarmMonitoring.Application/Features/Missions/Validators/MissionValidators.cs` |
| `src/FarmMonitoring.Application/Features/Missions/TelloMissionRules.cs` | `src/FarmMonitoring.Application/Features/Missions/Rules/TelloMissionRules.cs` |
| `src/FarmMonitoring.Application/Features/SensorData/SensorDataContracts.cs` | `src/FarmMonitoring.Application/Features/Monitoring/Contracts/SensorDataContracts.cs` |
| `src/FarmMonitoring.Application/Features/SensorData/SensorDataService.cs` | `src/FarmMonitoring.Application/Features/Monitoring/Services/SensorDataService.cs` |
| `src/FarmMonitoring.Application/Features/Sync/SyncContracts.cs` | `src/FarmMonitoring.Application/Features/DeviceIntegration/Contracts/SyncContracts.cs` |
| `src/FarmMonitoring.Application/Features/Sync/SyncService.cs` | `src/FarmMonitoring.Application/Features/DeviceIntegration/Services/SyncService.cs` |
| `src/FarmMonitoring.Application/Features/TechnicalSupport/DeviceIncidentService.cs` | `src/FarmMonitoring.Application/Features/Maintenance/Services/DeviceIncidentService.cs` |
| `src/FarmMonitoring.Application/Features/TechnicalSupport/MaintenanceScheduleContracts.cs` | `src/FarmMonitoring.Application/Features/Maintenance/Contracts/MaintenanceScheduleContracts.cs` |
| `src/FarmMonitoring.Application/Features/TechnicalSupport/MaintenanceScheduleService.cs` | `src/FarmMonitoring.Application/Features/Maintenance/Services/MaintenanceScheduleService.cs` |
| `src/FarmMonitoring.Application/Features/TechnicalSupport/OperationsService.cs` | `src/FarmMonitoring.Application/Features/Maintenance/Services/OperationsService.cs` |
| `src/FarmMonitoring.Application/Features/TechnicalSupport/ServiceJobService.cs` | `src/FarmMonitoring.Application/Features/Maintenance/Services/ServiceJobService.cs` |
| `src/FarmMonitoring.Application/Features/TechnicalSupport/ServicePlanContracts.cs` | `src/FarmMonitoring.Application/Features/Maintenance/Contracts/ServicePlanContracts.cs` |
| `src/FarmMonitoring.Application/Features/TechnicalSupport/ServiceReplacementService.cs` | `src/FarmMonitoring.Application/Features/Maintenance/Services/ServiceReplacementService.cs` |
| `src/FarmMonitoring.Application/Features/TechnicalSupport/ServiceReportService.cs` | `src/FarmMonitoring.Application/Features/Maintenance/Services/ServiceReportService.cs` |
| `src/FarmMonitoring.Application/Features/Telemetry/TelemetryContracts.cs` | `src/FarmMonitoring.Application/Features/DeviceIntegration/Contracts/TelemetryContracts.cs` |
| `src/FarmMonitoring.Application/Features/Telemetry/TelemetryService.cs` | `src/FarmMonitoring.Application/Features/DeviceIntegration/Services/TelemetryService.cs` |
| `src/FarmMonitoring.Application/Features/Thresholds/ThresholdContracts.cs` | `src/FarmMonitoring.Application/Features/Monitoring/Contracts/ThresholdContracts.cs` |
| `src/FarmMonitoring.Application/Features/Thresholds/ThresholdService.cs` | `src/FarmMonitoring.Application/Features/Monitoring/Services/ThresholdService.cs` |
| `src/FarmMonitoring.Application/Features/Users/UserContracts.cs` | `src/FarmMonitoring.Application/Features/Identity/Contracts/UserContracts.cs` |
| `src/FarmMonitoring.Application/Features/Users/UserService.cs` | `src/FarmMonitoring.Application/Features/Identity/Services/UserService.cs` |
| `src/FarmMonitoring.Application/Features/Users/UserValidators.cs` | `src/FarmMonitoring.Application/Features/Identity/Validators/UserValidators.cs` |
| `src/FarmMonitoring.Application/Interfaces/IAlertMonitoringRepository.cs` | `src/FarmMonitoring.Application/Features/Monitoring/Interfaces/IAlertMonitoringRepository.cs` |
| `src/FarmMonitoring.Application/Interfaces/IAlertRepository.cs` | `src/FarmMonitoring.Application/Features/Monitoring/Interfaces/IAlertRepository.cs` |
| `src/FarmMonitoring.Application/Interfaces/IAuthRepository.cs` | `src/FarmMonitoring.Application/Features/Identity/Interfaces/IAuthRepository.cs` |
| `src/FarmMonitoring.Application/Interfaces/IConsultationRepository.cs` | `src/FarmMonitoring.Application/Features/Consultations/Interfaces/IConsultationRepository.cs` |
| `src/FarmMonitoring.Application/Interfaces/ICropSupportRepository.cs` | `src/FarmMonitoring.Application/Features/CropManagement/ICropSupportRepository.cs` |
| `src/FarmMonitoring.Application/Interfaces/ICurrentUser.cs` | `src/FarmMonitoring.Application/Common/Interfaces/ICurrentUser.cs` |
| `src/FarmMonitoring.Application/Interfaces/IDeviceAuthenticator.cs` | `src/FarmMonitoring.Application/Features/DeviceIntegration/Interfaces/IDeviceAuthenticator.cs` |
| `src/FarmMonitoring.Application/Interfaces/IDeviceIncidentRepository.cs` | `src/FarmMonitoring.Application/Features/Maintenance/Interfaces/IDeviceIncidentRepository.cs` |
| `src/FarmMonitoring.Application/Interfaces/IEmailDeliveryRepository.cs` | `src/FarmMonitoring.Application/Features/Notifications/IEmailDeliveryRepository.cs` |
| `src/FarmMonitoring.Application/Interfaces/IEmailSender.cs` | `src/FarmMonitoring.Application/Common/Interfaces/IEmailSender.cs` |
| `src/FarmMonitoring.Application/Interfaces/IEquipmentRepository.cs` | `src/FarmMonitoring.Application/Features/Equipment/Interfaces/IEquipmentRepository.cs` |
| `src/FarmMonitoring.Application/Interfaces/IFarmAccessRepository.cs` | `src/FarmMonitoring.Application/Features/Farms/Interfaces/IFarmAccessRepository.cs` |
| `src/FarmMonitoring.Application/Interfaces/IFarmRepository.cs` | `src/FarmMonitoring.Application/Features/Farms/Interfaces/IFarmRepository.cs` |
| `src/FarmMonitoring.Application/Interfaces/IFlightTestRepository.cs` | `src/FarmMonitoring.Application/Features/Missions/Interfaces/IFlightTestRepository.cs` |
| `src/FarmMonitoring.Application/Interfaces/IGatewayCredentialRepository.cs` | `src/FarmMonitoring.Application/Features/Equipment/Interfaces/IGatewayCredentialRepository.cs` |
| `src/FarmMonitoring.Application/Interfaces/IInstallationDeviceRepository.cs` | `src/FarmMonitoring.Application/Features/Installations/Interfaces/IInstallationDeviceRepository.cs` |
| `src/FarmMonitoring.Application/Interfaces/IInstallationDossierRepository.cs` | `src/FarmMonitoring.Application/Features/Installations/Interfaces/IInstallationDossierRepository.cs` |
| `src/FarmMonitoring.Application/Interfaces/IInstallationJobRepository.cs` | `src/FarmMonitoring.Application/Features/Installations/Interfaces/IInstallationJobRepository.cs` |
| `src/FarmMonitoring.Application/Interfaces/IInstallationReportRepository.cs` | `src/FarmMonitoring.Application/Features/Installations/Interfaces/IInstallationReportRepository.cs` |
| `src/FarmMonitoring.Application/Interfaces/IInstallationRepository.cs` | `src/FarmMonitoring.Application/Features/Installations/Interfaces/IInstallationRepository.cs` |
| `src/FarmMonitoring.Application/Interfaces/IMaintenanceScheduleRepository.cs` | `src/FarmMonitoring.Application/Features/Maintenance/Interfaces/IMaintenanceScheduleRepository.cs` |
| `src/FarmMonitoring.Application/Interfaces/IMissionRepository.cs` | `src/FarmMonitoring.Application/Features/Missions/Interfaces/IMissionRepository.cs` |
| `src/FarmMonitoring.Application/Interfaces/IOperationsRepository.cs` | `src/FarmMonitoring.Application/Features/Maintenance/Interfaces/IOperationsRepository.cs` |
| `src/FarmMonitoring.Application/Interfaces/IPasswordRecoveryRepository.cs` | `src/FarmMonitoring.Application/Features/Identity/Interfaces/IPasswordRecoveryRepository.cs` |
| `src/FarmMonitoring.Application/Interfaces/IPasswordResetQueue.cs` | `src/FarmMonitoring.Application/Features/Identity/Interfaces/IPasswordResetQueue.cs` |
| `src/FarmMonitoring.Application/Interfaces/IPasswordService.cs` | `src/FarmMonitoring.Application/Features/Identity/Interfaces/IPasswordService.cs` |
| `src/FarmMonitoring.Application/Interfaces/IPayOsClient.cs` | `src/FarmMonitoring.Application/Features/Payments/IPayOsClient.cs` |
| `src/FarmMonitoring.Application/Interfaces/IPayOsRepository.cs` | `src/FarmMonitoring.Application/Features/Payments/IPayOsRepository.cs` |
| `src/FarmMonitoring.Application/Interfaces/IProposalRepository.cs` | `src/FarmMonitoring.Application/Features/Consultations/Interfaces/IProposalRepository.cs` |
| `src/FarmMonitoring.Application/Interfaces/IRentalRepository.cs` | `src/FarmMonitoring.Application/Features/Rentals/IRentalRepository.cs` |
| `src/FarmMonitoring.Application/Interfaces/IReportRepository.cs` | `src/FarmMonitoring.Application/Features/Reports/IReportRepository.cs` |
| `src/FarmMonitoring.Application/Interfaces/ISensorDataRepository.cs` | `src/FarmMonitoring.Application/Features/Monitoring/Interfaces/ISensorDataRepository.cs` |
| `src/FarmMonitoring.Application/Interfaces/ISensorRepository.cs` | `src/FarmMonitoring.Application/Features/Sensors/ISensorRepository.cs` |
| `src/FarmMonitoring.Application/Interfaces/IServiceJobRepository.cs` | `src/FarmMonitoring.Application/Features/Maintenance/Interfaces/IServiceJobRepository.cs` |
| `src/FarmMonitoring.Application/Interfaces/IServiceReplacementRepository.cs` | `src/FarmMonitoring.Application/Features/Maintenance/Interfaces/IServiceReplacementRepository.cs` |
| `src/FarmMonitoring.Application/Interfaces/IServiceReportRepository.cs` | `src/FarmMonitoring.Application/Features/Maintenance/Interfaces/IServiceReportRepository.cs` |
| `src/FarmMonitoring.Application/Interfaces/ISiteVisitRepository.cs` | `src/FarmMonitoring.Application/Features/Consultations/Interfaces/ISiteVisitRepository.cs` |
| `src/FarmMonitoring.Application/Interfaces/ISyncRepository.cs` | `src/FarmMonitoring.Application/Features/DeviceIntegration/Interfaces/ISyncRepository.cs` |
| `src/FarmMonitoring.Application/Interfaces/ITelemetryRepository.cs` | `src/FarmMonitoring.Application/Features/DeviceIntegration/Interfaces/ITelemetryRepository.cs` |
| `src/FarmMonitoring.Application/Interfaces/IThresholdRepository.cs` | `src/FarmMonitoring.Application/Features/Monitoring/Interfaces/IThresholdRepository.cs` |
| `src/FarmMonitoring.Application/Interfaces/ITokenService.cs` | `src/FarmMonitoring.Application/Features/Identity/Interfaces/ITokenService.cs` |
| `src/FarmMonitoring.Application/Interfaces/IUavServiceRepository.cs` | `src/FarmMonitoring.Application/Features/UavServices/IUavServiceRepository.cs` |
| `src/FarmMonitoring.Application/Interfaces/IUserRepository.cs` | `src/FarmMonitoring.Application/Features/Identity/Interfaces/IUserRepository.cs` |
| `src/FarmMonitoring.Domain/Entities/Alert.cs` | `src/FarmMonitoring.Domain/Entities/Monitoring/Alert.cs` |
| `src/FarmMonitoring.Domain/Entities/ArchivedSensorRecord.cs` | `src/FarmMonitoring.Domain/Entities/Monitoring/ArchivedSensorRecord.cs` |
| `src/FarmMonitoring.Domain/Entities/AssetHistory.cs` | `src/FarmMonitoring.Domain/Entities/Equipment/AssetHistory.cs` |
| `src/FarmMonitoring.Domain/Entities/CollectionAttempt.cs` | `src/FarmMonitoring.Domain/Entities/DeviceIntegration/CollectionAttempt.cs` |
| `src/FarmMonitoring.Domain/Entities/Consultation.cs` | `src/FarmMonitoring.Domain/Entities/Consultations/Consultation.cs` |
| `src/FarmMonitoring.Domain/Entities/CropConditionReport.cs` | `src/FarmMonitoring.Domain/Entities/CropManagement/CropConditionReport.cs` |
| `src/FarmMonitoring.Domain/Entities/CropSeason.cs` | `src/FarmMonitoring.Domain/Entities/CropManagement/CropSeason.cs` |
| `src/FarmMonitoring.Domain/Entities/DeviceIncident.cs` | `src/FarmMonitoring.Domain/Entities/Maintenance/DeviceIncident.cs` |
| `src/FarmMonitoring.Domain/Entities/DeviceProposal.cs` | `src/FarmMonitoring.Domain/Entities/Consultations/DeviceProposal.cs` |
| `src/FarmMonitoring.Domain/Entities/EvidenceImage.cs` | `src/FarmMonitoring.Domain/Common/EvidenceImage.cs` |
| `src/FarmMonitoring.Domain/Entities/Farm.cs` | `src/FarmMonitoring.Domain/Entities/Farms/Farm.cs` |
| `src/FarmMonitoring.Domain/Entities/FarmSurvey.cs` | `src/FarmMonitoring.Domain/Entities/Consultations/FarmSurvey.cs` |
| `src/FarmMonitoring.Domain/Entities/FlightTest.cs` | `src/FarmMonitoring.Domain/Entities/Missions/FlightTest.cs` |
| `src/FarmMonitoring.Domain/Entities/Gateway.cs` | `src/FarmMonitoring.Domain/Entities/Equipment/Gateway.cs` |
| `src/FarmMonitoring.Domain/Entities/GatewayCredential.cs` | `src/FarmMonitoring.Domain/Entities/Equipment/GatewayCredential.cs` |
| `src/FarmMonitoring.Domain/Entities/InstallationDeviceAllocation.cs` | `src/FarmMonitoring.Domain/Entities/Installations/InstallationDeviceAllocation.cs` |
| `src/FarmMonitoring.Domain/Entities/InstallationJob.cs` | `src/FarmMonitoring.Domain/Entities/Installations/InstallationJob.cs` |
| `src/FarmMonitoring.Domain/Entities/InstallationReport.cs` | `src/FarmMonitoring.Domain/Entities/Installations/InstallationReport.cs` |
| `src/FarmMonitoring.Domain/Entities/MaintenanceSchedule.cs` | `src/FarmMonitoring.Domain/Entities/Maintenance/MaintenanceSchedule.cs` |
| `src/FarmMonitoring.Domain/Entities/Mission.cs` | `src/FarmMonitoring.Domain/Entities/Missions/Mission.cs` |
| `src/FarmMonitoring.Domain/Entities/OperationalRules.cs` | `src/FarmMonitoring.Domain/Common/OperationalRules.cs` |
| `src/FarmMonitoring.Domain/Entities/PayOsTransaction.cs` | `src/FarmMonitoring.Domain/Entities/Payments/PayOsTransaction.cs` |
| `src/FarmMonitoring.Domain/Entities/PublicContent.cs` | `src/FarmMonitoring.Domain/Entities/PublicInformation/PublicContent.cs` |
| `src/FarmMonitoring.Domain/Entities/PublicPriceVersion.cs` | `src/FarmMonitoring.Domain/Entities/PublicInformation/PublicPriceVersion.cs` |
| `src/FarmMonitoring.Domain/Entities/RefreshToken.cs` | `src/FarmMonitoring.Domain/Entities/Identity/RefreshToken.cs` |
| `src/FarmMonitoring.Domain/Entities/RentalContract.cs` | `src/FarmMonitoring.Domain/Entities/Rentals/RentalContract.cs` |
| `src/FarmMonitoring.Domain/Entities/Role.cs` | `src/FarmMonitoring.Domain/Entities/Identity/Role.cs` |
| `src/FarmMonitoring.Domain/Entities/SensorChannel.cs` | `src/FarmMonitoring.Domain/Entities/Sensors/SensorChannel.cs` |
| `src/FarmMonitoring.Domain/Entities/SensorNode.cs` | `src/FarmMonitoring.Domain/Entities/Sensors/SensorNode.cs` |
| `src/FarmMonitoring.Domain/Entities/SensorReading.cs` | `src/FarmMonitoring.Domain/Entities/Monitoring/SensorReading.cs` |
| `src/FarmMonitoring.Domain/Entities/SensorThreshold.cs` | `src/FarmMonitoring.Domain/Entities/Monitoring/SensorThreshold.cs` |
| `src/FarmMonitoring.Domain/Entities/SensorType.cs` | `src/FarmMonitoring.Domain/Entities/Sensors/SensorType.cs` |
| `src/FarmMonitoring.Domain/Entities/ServiceDeviceReplacement.cs` | `src/FarmMonitoring.Domain/Entities/Maintenance/ServiceDeviceReplacement.cs` |
| `src/FarmMonitoring.Domain/Entities/ServiceJob.cs` | `src/FarmMonitoring.Domain/Entities/Maintenance/ServiceJob.cs` |
| `src/FarmMonitoring.Domain/Entities/ServicePlan.cs` | `src/FarmMonitoring.Domain/Entities/Maintenance/ServicePlan.cs` |
| `src/FarmMonitoring.Domain/Entities/ServiceReport.cs` | `src/FarmMonitoring.Domain/Entities/Maintenance/ServiceReport.cs` |
| `src/FarmMonitoring.Domain/Entities/SiteVisitOfficeLocation.cs` | `src/FarmMonitoring.Domain/Entities/Consultations/SiteVisitOfficeLocation.cs` |
| `src/FarmMonitoring.Domain/Entities/SiteVisitProposal.cs` | `src/FarmMonitoring.Domain/Entities/Consultations/SiteVisitProposal.cs` |
| `src/FarmMonitoring.Domain/Entities/SyncBatch.cs` | `src/FarmMonitoring.Domain/Entities/DeviceIntegration/SyncBatch.cs` |
| `src/FarmMonitoring.Domain/Entities/TelemetryRecord.cs` | `src/FarmMonitoring.Domain/Entities/DeviceIntegration/TelemetryRecord.cs` |
| `src/FarmMonitoring.Domain/Entities/ThresholdChange.cs` | `src/FarmMonitoring.Domain/Entities/Monitoring/ThresholdChange.cs` |
| `src/FarmMonitoring.Domain/Entities/Uav.cs` | `src/FarmMonitoring.Domain/Entities/Equipment/Uav.cs` |
| `src/FarmMonitoring.Domain/Entities/UavServiceRequest.cs` | `src/FarmMonitoring.Domain/Entities/UavServices/UavServiceRequest.cs` |
| `src/FarmMonitoring.Domain/Entities/User.cs` | `src/FarmMonitoring.Domain/Entities/Identity/User.cs` |
| `src/FarmMonitoring.Domain/Entities/UserFarm.cs` | `src/FarmMonitoring.Domain/Entities/Farms/UserFarm.cs` |
| `src/FarmMonitoring.Domain/Entities/UserRole.cs` | `src/FarmMonitoring.Domain/Entities/Identity/UserRole.cs` |
| `src/FarmMonitoring.Domain/Entities/Zone.cs` | `src/FarmMonitoring.Domain/Entities/Farms/Zone.cs` |
| `src/FarmMonitoring.Infrastructure/Authentication/JwtOptions.cs` | `src/FarmMonitoring.Infrastructure/Options/JwtOptions.cs` |
| `src/FarmMonitoring.Infrastructure/BackgroundJobs/SmtpEmailSender.cs` | `src/FarmMonitoring.Infrastructure/Integrations/Email/SmtpEmailSender.cs` |
| `src/FarmMonitoring.Infrastructure/DependencyInjection.cs` | `src/FarmMonitoring.Infrastructure/DependencyInjection/DependencyInjection.cs` |
| `src/FarmMonitoring.Infrastructure/EnvironmentFile.cs` | `src/FarmMonitoring.Infrastructure/Configuration/EnvironmentFile.cs` |
| `src/FarmMonitoring.Infrastructure/PayOsSdkClient.cs` | `src/FarmMonitoring.Infrastructure/Integrations/Payments/PayOs/PayOsSdkClient.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/AlertConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Monitoring/AlertConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/AlertHistoryConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Monitoring/AlertHistoryConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/ArchivedSensorRecordConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Monitoring/ArchivedSensorRecordConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/AssetHistoryConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Equipment/AssetHistoryConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/CollectionAttemptConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/DeviceIntegration/CollectionAttemptConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/ConsultationConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Consultations/ConsultationConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/CropConditionConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/CropManagement/CropConditionConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/CropSeasonConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/CropManagement/CropSeasonConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/DeviceIncidentConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Maintenance/DeviceIncidentConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/DeviceProposalConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Consultations/DeviceProposalConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/EvidenceImageConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Common/EvidenceImageConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/FarmConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Farms/FarmConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/FarmSurveyConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Consultations/FarmSurveyConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/FlightTestConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Missions/FlightTestConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/GatewayConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Equipment/GatewayConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/GatewayCredentialConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Equipment/GatewayCredentialConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/InstallationDeviceAllocationConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Installations/InstallationDeviceAllocationConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/InstallationJobConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Installations/InstallationJobConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/InstallationReportConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Installations/InstallationReportConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/MaintenanceScheduleConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Maintenance/MaintenanceScheduleConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/MissionConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Missions/MissionConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/MissionLogConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Missions/MissionLogConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/MissionTargetConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Missions/MissionTargetConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/MissionWaypointConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Missions/MissionWaypointConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/NotificationConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Notifications/NotificationConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/PayOsTransactionConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Payments/PayOsTransactionConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/PublicContentConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/PublicInformation/PublicContentConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/PublicPriceVersionConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/PublicInformation/PublicPriceVersionConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/RefreshTokenConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Identity/RefreshTokenConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/RentalConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Rentals/RentalConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/RoleConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Identity/RoleConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/SensorChannelConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Sensors/SensorChannelConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/SensorNodeConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Sensors/SensorNodeConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/SensorReadingConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Monitoring/SensorReadingConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/SensorThresholdConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Monitoring/SensorThresholdConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/SensorTypeConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Sensors/SensorTypeConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/ServiceDeviceReplacementConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Maintenance/ServiceDeviceReplacementConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/ServiceJobConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Maintenance/ServiceJobConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/ServicePlanConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Maintenance/ServicePlanConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/ServiceReportConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Maintenance/ServiceReportConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/SiteVisitConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Consultations/SiteVisitConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/SiteVisitOfficeLocationConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Consultations/SiteVisitOfficeLocationConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/SyncBatchConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/DeviceIntegration/SyncBatchConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/TelemetryRecordConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/DeviceIntegration/TelemetryRecordConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/ThresholdChangeConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Monitoring/ThresholdChangeConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/UavConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Equipment/UavConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/UavServiceConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/UavServices/UavServiceConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/UserConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Identity/UserConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/UserFarmConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Farms/UserFarmConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/UserRoleConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Identity/UserRoleConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/ZoneConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Farms/ZoneConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/DatabaseOptions.cs` | `src/FarmMonitoring.Infrastructure/Options/DatabaseOptions.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/DevelopmentAdminSeeder.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Seeders/DevelopmentAdminSeeder.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/FarmAccessQuery.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Farms/FarmAccessQuery.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/AlertMonitoringRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Monitoring/AlertMonitoringRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/AlertRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Monitoring/AlertRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/AssetHistoryQuery.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Equipment/AssetHistoryQuery.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/AuthRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Identity/AuthRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/ConsultationRepository.Acceptance.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Consultations/ConsultationRepository.Acceptance.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/ConsultationRepository.Assignment.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Consultations/ConsultationRepository.Assignment.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/ConsultationRepository.PayOs.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Consultations/ConsultationRepository.PayOs.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/ConsultationRepository.SiteVisit.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Consultations/ConsultationRepository.SiteVisit.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/ConsultationRepository.SiteVisitOffices.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Consultations/ConsultationRepository.SiteVisitOffices.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/ConsultationRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Consultations/ConsultationRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/CropSeasonRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/CropManagement/CropSeasonRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/CropSupportEvidence.cs` | `src/FarmMonitoring.Infrastructure/Repositories/CropManagement/CropSupportEvidence.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/CropSupportRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/CropManagement/CropSupportRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/DeviceIncidentRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Maintenance/DeviceIncidentRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/DossierCustomerProvisioner.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Installations/DossierCustomerProvisioner.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/EmailDeliveryRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Notifications/EmailDeliveryRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/EquipmentRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Equipment/EquipmentRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/FarmAccessRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Farms/FarmAccessRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/FarmRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Farms/FarmRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/FlightTestRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Missions/FlightTestRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/GatewayCredentialRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Equipment/GatewayCredentialRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/InstallationDeviceRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Installations/InstallationDeviceRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/InstallationDossierRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Installations/InstallationDossierRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/InstallationJobRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Installations/InstallationJobRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/InstallationReportRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Installations/InstallationReportRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/InstallationRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Installations/InstallationRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/MaintenanceDueRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Maintenance/MaintenanceDueRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/MaintenanceScheduleRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Maintenance/MaintenanceScheduleRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/MissionRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Missions/MissionRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/OperationsReadRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Maintenance/OperationsReadRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/OperationsRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Maintenance/OperationsRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/PasswordRecoveryRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Identity/PasswordRecoveryRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/ProposalRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Consultations/ProposalRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/PublicContentRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/PublicInformation/PublicContentRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/RentalRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Rentals/RentalRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/ReportRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Reports/ReportRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/SensorDataRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Monitoring/SensorDataRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/SensorRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Sensors/SensorRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/ServiceJobRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Maintenance/ServiceJobRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/ServiceReplacementRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Maintenance/ServiceReplacementRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/ServiceReportRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Maintenance/ServiceReportRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/SyncRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/DeviceIntegration/SyncRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/TechnicianCalendar.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Maintenance/TechnicianCalendar.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/TelemetryRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/DeviceIntegration/TelemetryRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/ThresholdRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Monitoring/ThresholdRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/UavServiceRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/UavServices/UavServiceRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/UserRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Identity/UserRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/WorkflowNotifications.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Notifications/WorkflowNotifications.cs` |
| `src/FarmMonitoring.Infrastructure/UavVideoStorage.cs` | `src/FarmMonitoring.Infrastructure/Integrations/Media/UavVideoStorage.cs` |
| `tests/FarmMonitoring.IntegrationTests/AccountLifecycleTests.cs` | `tests/FarmMonitoring.IntegrationTests/Identity/AccountLifecycleTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/AdminSeedTests.cs` | `tests/FarmMonitoring.IntegrationTests/Identity/AdminSeedTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/AlertTests.cs` | `tests/FarmMonitoring.IntegrationTests/Monitoring/AlertTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/ApiFactory.cs` | `tests/FarmMonitoring.IntegrationTests/Fixtures/ApiFactory.cs` |
| `tests/FarmMonitoring.IntegrationTests/AuthBoundaryTests.cs` | `tests/FarmMonitoring.IntegrationTests/Identity/AuthBoundaryTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/AuthContractTests.cs` | `tests/FarmMonitoring.IntegrationTests/Identity/AuthContractTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/AuthFlowTests.cs` | `tests/FarmMonitoring.IntegrationTests/Identity/AuthFlowTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/AuthSecurityTests.cs` | `tests/FarmMonitoring.IntegrationTests/Identity/AuthSecurityTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/BoundaryMigrationTests.cs` | `tests/FarmMonitoring.IntegrationTests/Farms/BoundaryMigrationTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/ConsultationTestAssignment.cs` | `tests/FarmMonitoring.IntegrationTests/Helpers/ConsultationTestAssignment.cs` |
| `tests/FarmMonitoring.IntegrationTests/ConsultationTests.cs` | `tests/FarmMonitoring.IntegrationTests/Consultations/ConsultationTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/CorsTests.cs` | `tests/FarmMonitoring.IntegrationTests/Common/CorsTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/CropSeasonApiTests.cs` | `tests/FarmMonitoring.IntegrationTests/CropManagement/CropSeasonApiTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/CropSeasonPersistenceTests.cs` | `tests/FarmMonitoring.IntegrationTests/CropManagement/CropSeasonPersistenceTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/CropSupportApiTests.cs` | `tests/FarmMonitoring.IntegrationTests/CropManagement/CropSupportApiTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/CropSupportPersistenceTests.cs` | `tests/FarmMonitoring.IntegrationTests/CropManagement/CropSupportPersistenceTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/DatabaseContractTests.cs` | `tests/FarmMonitoring.IntegrationTests/Common/DatabaseContractTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/DeviceIncidentTests.cs` | `tests/FarmMonitoring.IntegrationTests/Maintenance/DeviceIncidentTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/DeviceMissionTests.cs` | `tests/FarmMonitoring.IntegrationTests/DeviceIntegration/DeviceMissionTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/EmailTests.cs` | `tests/FarmMonitoring.IntegrationTests/Notifications/EmailTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/EnvironmentStartupTests.cs` | `tests/FarmMonitoring.IntegrationTests/Common/EnvironmentStartupTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/EquipmentTests.cs` | `tests/FarmMonitoring.IntegrationTests/Equipment/EquipmentTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/ExceptionResponseTests.cs` | `tests/FarmMonitoring.IntegrationTests/Common/ExceptionResponseTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/FarmAccessTests.cs` | `tests/FarmMonitoring.IntegrationTests/Farms/FarmAccessTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/FarmMembershipMigrationTests.cs` | `tests/FarmMonitoring.IntegrationTests/Farms/FarmMembershipMigrationTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/FarmScopeSecurityTests.cs` | `tests/FarmMonitoring.IntegrationTests/Farms/FarmScopeSecurityTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/FarmZoneTests.cs` | `tests/FarmMonitoring.IntegrationTests/Farms/FarmZoneTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/FlightTestTests.cs` | `tests/FarmMonitoring.IntegrationTests/Missions/FlightTestTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/GatewayCredentialTests.cs` | `tests/FarmMonitoring.IntegrationTests/Equipment/GatewayCredentialTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/HumanRoleTests.cs` | `tests/FarmMonitoring.IntegrationTests/Identity/HumanRoleTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/InstallationDossierTests.cs` | `tests/FarmMonitoring.IntegrationTests/Installations/InstallationDossierTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/MaintenanceDueTests.cs` | `tests/FarmMonitoring.IntegrationTests/Maintenance/MaintenanceDueTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/MaintenanceScheduleApiTests.cs` | `tests/FarmMonitoring.IntegrationTests/Maintenance/MaintenanceScheduleApiTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/MaintenanceSchedulePersistenceTests.cs` | `tests/FarmMonitoring.IntegrationTests/Maintenance/MaintenanceSchedulePersistenceTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/MissionTests.cs` | `tests/FarmMonitoring.IntegrationTests/Missions/MissionTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/OperationalWorkflowTests.cs` | `tests/FarmMonitoring.IntegrationTests/Maintenance/OperationalWorkflowTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/PasswordTests.cs` | `tests/FarmMonitoring.IntegrationTests/Identity/PasswordTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/PayOsPaymentTests.cs` | `tests/FarmMonitoring.IntegrationTests/Payments/PayOsPaymentTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/PublicContentApiTests.cs` | `tests/FarmMonitoring.IntegrationTests/PublicInformation/PublicContentApiTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/ReportTests.cs` | `tests/FarmMonitoring.IntegrationTests/Reports/ReportTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/RequestErrorStatusTests.cs` | `tests/FarmMonitoring.IntegrationTests/Common/RequestErrorStatusTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/RoleMigrationTests.cs` | `tests/FarmMonitoring.IntegrationTests/Identity/RoleMigrationTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/RoleProbeController.cs` | `tests/FarmMonitoring.IntegrationTests/Helpers/RoleProbeController.cs` |
| `tests/FarmMonitoring.IntegrationTests/RotationTransactionTests.cs` | `tests/FarmMonitoring.IntegrationTests/Identity/RotationTransactionTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/SampleAdminMigrationTests.cs` | `tests/FarmMonitoring.IntegrationTests/Identity/SampleAdminMigrationTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/SensorDataIntegrityTests.cs` | `tests/FarmMonitoring.IntegrationTests/Monitoring/SensorDataIntegrityTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/SensorManagementTests.cs` | `tests/FarmMonitoring.IntegrationTests/Sensors/SensorManagementTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/ServiceJobMigrationTests.cs` | `tests/FarmMonitoring.IntegrationTests/Maintenance/ServiceJobMigrationTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/ServiceReplacementTests.cs` | `tests/FarmMonitoring.IntegrationTests/Maintenance/ServiceReplacementTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/SiteVisitTests.cs` | `tests/FarmMonitoring.IntegrationTests/Consultations/SiteVisitTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/SmtpTransportTests.cs` | `tests/FarmMonitoring.IntegrationTests/Notifications/SmtpTransportTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/SyncTests.cs` | `tests/FarmMonitoring.IntegrationTests/DeviceIntegration/SyncTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/TelemetryTests.cs` | `tests/FarmMonitoring.IntegrationTests/DeviceIntegration/TelemetryTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/ThresholdTests.cs` | `tests/FarmMonitoring.IntegrationTests/Monitoring/ThresholdTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/TokenLockExpiryTests.cs` | `tests/FarmMonitoring.IntegrationTests/Identity/TokenLockExpiryTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/UavServiceTests.cs` | `tests/FarmMonitoring.IntegrationTests/UavServices/UavServiceTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/UavVideoTests.cs` | `tests/FarmMonitoring.IntegrationTests/UavServices/UavVideoTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/UserManagementTests.cs` | `tests/FarmMonitoring.IntegrationTests/Identity/UserManagementTests.cs` |
| `tests/FarmMonitoring.UnitTests/AppDbContextFactoryTests.cs` | `tests/FarmMonitoring.UnitTests/Common/AppDbContextFactoryTests.cs` |
| `tests/FarmMonitoring.UnitTests/AuthValidationTests.cs` | `tests/FarmMonitoring.UnitTests/Identity/AuthValidationTests.cs` |
| `tests/FarmMonitoring.UnitTests/BoundaryTests.cs` | `tests/FarmMonitoring.UnitTests/Farms/BoundaryTests.cs` |
| `tests/FarmMonitoring.UnitTests/ConsultationValidationTests.cs` | `tests/FarmMonitoring.UnitTests/Consultations/ConsultationValidationTests.cs` |
| `tests/FarmMonitoring.UnitTests/CropSeasonValidationTests.cs` | `tests/FarmMonitoring.UnitTests/CropManagement/CropSeasonValidationTests.cs` |
| `tests/FarmMonitoring.UnitTests/CropSupportValidationTests.cs` | `tests/FarmMonitoring.UnitTests/CropManagement/CropSupportValidationTests.cs` |
| `tests/FarmMonitoring.UnitTests/DeviceIncidentTests.cs` | `tests/FarmMonitoring.UnitTests/Maintenance/DeviceIncidentTests.cs` |
| `tests/FarmMonitoring.UnitTests/EnvironmentFileTests.cs` | `tests/FarmMonitoring.UnitTests/Common/EnvironmentFileTests.cs` |
| `tests/FarmMonitoring.UnitTests/EquipmentValidationTests.cs` | `tests/FarmMonitoring.UnitTests/Equipment/EquipmentValidationTests.cs` |
| `tests/FarmMonitoring.UnitTests/EvidenceImageTests.cs` | `tests/FarmMonitoring.UnitTests/Common/EvidenceImageTests.cs` |
| `tests/FarmMonitoring.UnitTests/FarmValidationTests.cs` | `tests/FarmMonitoring.UnitTests/Farms/FarmValidationTests.cs` |
| `tests/FarmMonitoring.UnitTests/FlightTestRecoveryTests.cs` | `tests/FarmMonitoring.UnitTests/Missions/FlightTestRecoveryTests.cs` |
| `tests/FarmMonitoring.UnitTests/GatewayPresenceTests.cs` | `tests/FarmMonitoring.UnitTests/Equipment/GatewayPresenceTests.cs` |
| `tests/FarmMonitoring.UnitTests/JwtLifetimeTests.cs` | `tests/FarmMonitoring.UnitTests/Identity/JwtLifetimeTests.cs` |
| `tests/FarmMonitoring.UnitTests/MaintenanceScheduleTests.cs` | `tests/FarmMonitoring.UnitTests/Maintenance/MaintenanceScheduleTests.cs` |
| `tests/FarmMonitoring.UnitTests/MaintenanceWorkerTests.cs` | `tests/FarmMonitoring.UnitTests/Maintenance/MaintenanceWorkerTests.cs` |
| `tests/FarmMonitoring.UnitTests/MissionLaunchRulesTests.cs` | `tests/FarmMonitoring.UnitTests/Missions/MissionLaunchRulesTests.cs` |
| `tests/FarmMonitoring.UnitTests/MissionRulesTests.cs` | `tests/FarmMonitoring.UnitTests/Missions/MissionRulesTests.cs` |
| `tests/FarmMonitoring.UnitTests/MissionTargetValidationTests.cs` | `tests/FarmMonitoring.UnitTests/Missions/MissionTargetValidationTests.cs` |
| `tests/FarmMonitoring.UnitTests/OperationalWorkflowTests.cs` | `tests/FarmMonitoring.UnitTests/Maintenance/OperationalWorkflowTests.cs` |
| `tests/FarmMonitoring.UnitTests/PasswordSecurityTests.cs` | `tests/FarmMonitoring.UnitTests/Identity/PasswordSecurityTests.cs` |
| `tests/FarmMonitoring.UnitTests/PayOsServiceTests.cs` | `tests/FarmMonitoring.UnitTests/Payments/PayOsServiceTests.cs` |
| `tests/FarmMonitoring.UnitTests/RentalTests.cs` | `tests/FarmMonitoring.UnitTests/Rentals/RentalTests.cs` |
| `tests/FarmMonitoring.UnitTests/SecurityConfigurationTests.cs` | `tests/FarmMonitoring.UnitTests/Common/SecurityConfigurationTests.cs` |
| `tests/FarmMonitoring.UnitTests/SensorValidationTests.cs` | `tests/FarmMonitoring.UnitTests/Sensors/SensorValidationTests.cs` |
| `tests/FarmMonitoring.UnitTests/ServiceJobTests.cs` | `tests/FarmMonitoring.UnitTests/Maintenance/ServiceJobTests.cs` |
| `tests/FarmMonitoring.UnitTests/ServiceReplacementTests.cs` | `tests/FarmMonitoring.UnitTests/Maintenance/ServiceReplacementTests.cs` |
| `tests/FarmMonitoring.UnitTests/ServiceReportTests.cs` | `tests/FarmMonitoring.UnitTests/Maintenance/ServiceReportTests.cs` |
| `tests/FarmMonitoring.UnitTests/SiteVisitPricingTests.cs` | `tests/FarmMonitoring.UnitTests/Consultations/SiteVisitPricingTests.cs` |
| `tests/FarmMonitoring.UnitTests/SyncRetryTests.cs` | `tests/FarmMonitoring.UnitTests/DeviceIntegration/SyncRetryTests.cs` |
| `tests/FarmMonitoring.UnitTests/TelloMissionRulesTests.cs` | `tests/FarmMonitoring.UnitTests/Missions/TelloMissionRulesTests.cs` |
| `tests/FarmMonitoring.UnitTests/ThresholdValidationTests.cs` | `tests/FarmMonitoring.UnitTests/Monitoring/ThresholdValidationTests.cs` |
| `tests/FarmMonitoring.UnitTests/UnresolvedRecordTests.cs` | `tests/FarmMonitoring.UnitTests/DeviceIntegration/UnresolvedRecordTests.cs` |
| `tests/FarmMonitoring.UnitTests/UserValidationTests.cs` | `tests/FarmMonitoring.UnitTests/Identity/UserValidationTests.cs` |

## 7. Tổng số file di chuyển

**424 file** qua `git mv`: phase 1: 16, phase 2: 44, phase 3: 117, phase 4: 47, phase 5: 108, phase 6: 92.

## 8. Tổng số file cập nhật

**14 tài liệu hiện hữu được cập nhật nội dung**, ngoài các lần đổi đường dẫn; **3 tài liệu mới** (kế hoạch, FEATURE_MAP, báo cáo). Các nhóm đếm có thể giao nhau: tài liệu vừa di chuyển vừa sửa được tính trong cả hai. Không file C# nào thay đổi nội dung; toàn bộ **555 file C#**, gồm **115 file migration/snapshot**, khớp SHA-256 baseline.

- `AGENTS.md`
- `docs/api/API.md`
- `docs/architecture/ARCHITECTURE.md`
- `docs/business/BUSINESS_RULES.md`
- `docs/prompts/CODEX_MASTER_PROMPT.md`
- `docs/api/FRONTEND_API_INTEGRATION.md`
- `docs/devices/GATEWAY_CREDENTIAL_IMPLEMENTATION.md`
- `docs/business/MF04.md`
- `README.md`
- `docs/devices/DEVICE_MISSION_IMPLEMENTATION.md`
- `docs/devices/GATEWAY-ENV-HANDOFF.md`
- `docs/business/MF02-FILES.md`
- `docs/business/MF02.md`
- `docs/development/RUN_BACKEND_LOCAL.md`

## 9. Namespace

Không đổi namespace. Việc giữ nguyên bảo toàn identity của controller/DTO/entity, metadata migration, reflection, DI và namespace test filters. Đây là lựa chọn tương thích được yêu cầu cho phép, không phải dùng global using để che lỗi. Namespace cũ có thể khác thư mục mới; FEATURE_MAP và symbol search là cách tra cứu.

## 10. Dependency Injection

Không đổi đăng ký hoặc lifetime. Chỉ chuyển DependencyInjection.cs vào thư mục DependencyInjection; Program và ApiServiceExtensions giữ nguyên. Các background worker, options binding/environment variable và thứ tự seed không đổi. Project references không đổi, không có dependency vòng mới.

## 11. API compatibility

Baseline probe dựng service provider với configuration thử nghiệm và AddApplicationPart của API, không khởi động worker và không kết nối database. Capture OpenAPI từ ISwaggerProvider, action descriptors gồm route/method/policy/anonymous flag, và DI descriptors. Baseline: **45 controller, 259 action, 222 OpenAPI paths**. So sánh sau refactor được ghi ở phần kiểm chứng cuối.

Đã đối chiếu đọc-only FrontEnd `src/services/api/apiClient.js` (JWT refresh/envelope), Pi `gateway/backend.py` (device headers/sync/telemetry) và `origin/ESP6288:docs/ESP32_CONTRACT.md`. Sensor đăng ký/ACK qua gateway, không trực tiếp gọi database. Các API device heartbeat, next/downloaded, launch ready/consume, start/complete/fail/cancel, sync và telemetry giữ nguyên do controller/service/contract/auth byte-for-byte không đổi.

## 12. Database và EF Core

Baseline có **70 entity types**, EF `has-pending-model-changes`: không có thay đổi. So sánh design-time model, GenerateCreateScript và hash tất cả migration/snapshot/seed; không tạo migration, không migrate database developer/production. Integration test chạy migration trên PostgreSQL 18 cô lập bằng script hiện hữu.

## 13. Build trước và sau

Trước: `dotnet restore FarmMonitoring.slnx` và Debug build đạt, 0 warning/error. Sau phase 1 có một lượt build đụng file DLL đang bị testhost giữ do chạy song song; chạy lại tuần tự sau khi test kết thúc đã đạt. Đây là xung đột tiến trình kiểm thử, không sửa code để khắc phục. Kết quả Debug/Release cuối cùng bên dưới.

## 14. Test trước và sau

Lượt baseline đầu: 216/216 unit, 257/258 integration; test MP4 cần ffprobe chưa có trong PATH. Dùng bản ffprobe đã có tại `.local/ffmpeg/ffmpeg-9.0.2-essentials_build/bin` trong PATH của phiên test (không đổi cấu hình ứng dụng), chạy lại toàn bộ: **216/216 unit + 258/258 integration, 0 skipped**. Log baseline: `.local/refactor-before-ready.log`.

Không thêm/bỏ/skip test, không sửa assertion. Test discovery được so sánh theo danh sách tên đầy đủ đã sắp xếp; fixture MP4 và CopyToOutputDirectory giữ nguyên.

## 15. Known Issues trước refactor

- ConsultationAssignmentWorker ghi log truy vấn bảng consultations chưa tồn tại khi các test migration dùng schema lịch sử; test vẫn đạt. Không đổi worker/fixture trong phạm vi sắp xếp file.
- TestServer cảnh báo không xác định HTTPS port và không áp dụng được RequestSizeLimit; đây là cảnh báo baseline, không thay HTTP status/limit để làm test xanh.
- Test video cần FFmpeg/ffprobe như CI; thiếu công cụ khiến baseline trả 422 thay vì 400 mong đợi cho MP4 hỏng. Lượt đầy đủ có ffprobe xác nhận không cần sửa nghiệp vụ.

## 16. Giới hạn và tham chiếu ngoài nhánh

- Không thực hiện thanh toán thật, SMTP ngoài hệ thống, browser end-to-end, flash firmware hoặc bay/hardware test. Nhiệm vụ này giữ hợp đồng backend, không xác nhận hoạt động phần cứng.
- FrontEnd/MF04.md:3 còn link GitHub tới `blob/BackEnd/MF04.md` và `blob/BackEnd/API.md`. Sau khi phát hành refactor cần đổi tương ứng sang `blob/BackEnd/docs/business/MF04.md` và `blob/BackEnd/docs/api/API.md`. Không sửa FrontEnd theo giới hạn người dùng. Client runtime không phụ thuộc các link tài liệu này.
- Không chạy GitHub Actions từ xa hoặc Docker daemon; đối chiếu nội dung workflow/Docker/project path và chạy lệnh build/test tương ứng tại máy này.

## 17. Quyết định khác cấu trúc đề xuất

- Giữ namespace trên tất cả tầng/test. Chỉ thay tổ chức vật lý, tránh đổi schema ID/EF metadata/reflection không cần thiết.
- Notification nằm chung Alert.cs tại Monitoring; không tách class/enum ra file mới. Notifications có API/email delivery/mapping riêng khi file đã tồn tại.
- Partial ConsultationRepository.PayOs vẫn ở Consultations cùng implementation; adapter payOS và service/interface payment ở Payments.
- OperationsRepository/OperationsReadRepository cùng nằm Maintenance; OperationalRules và EvidenceImage ở Domain/Common vì dùng chung nhiều nghiệp vụ.
- Feature nhỏ giữ file trực tiếp; không tạo đủ mọi thư mục con một cách hình thức. Không tạo Reports domain hay thư mục feature trống.
- Giữ nguyên `docs/superpowers`; notes luồng 2026-11-03 được đưa vào archive. Không tạo các tài liệu MF01/MF03 không tồn tại.
- Probe/snapshot/audit helper tạm ở `.local/refactor/` đã gitignore, không thêm project .NET vào solution/sản phẩm. Chỉ ba tài liệu mới: kế hoạch, FEATURE_MAP và báo cáo này.

## 18. Hướng dẫn developer

Đọc [README](../../README.md), [FEATURE_MAP](../architecture/FEATURE_MAP.md), sau đó lần theo controller → Application → interface → repository → entity/configuration → test. Đặt file vào feature sở hữu, giữ hợp đồng công khai và hướng phụ thuộc. Tài liệu API ở `docs/api`, nghiệp vụ ở `docs/business`, giao tiếp thiết bị ở `docs/devices`.

## Kiểm chứng cuối cùng

| Kiểm tra | Baseline | Sau refactor |
|---|---|---|
| Restore solution | PASS | PASS |
| Debug build | 0 warning, 0 error | 0 warning, 0 error |
| Release build | Không chạy riêng trước refactor | 0 warning, 0 error |
| Unit tests | 216 PASS | 216 PASS (Release) |
| PostgreSQL integration tests | 258 PASS sau khi bổ sung ffprobe vào PATH | 258 PASS (Release) |
| Tổng test / skipped | 474 / 0 | 474 / 0 |
| Danh sách test discovery | 474 tên đầy đủ | Khớp chính xác 474 tên |
| Controllers / actions / OpenAPI paths | 45 / 259 / 222 | 45 / 259 / 222; route, HTTP method, policy, anonymous metadata và OpenAPI JSON khớp |
| DI registrations/lifetimes | Snapshot baseline | Khớp |
| EF design-time model / create SQL | 70 entity types | Khớp byte-for-byte |
| EF pending model changes | Không có | Không có |
| Source/config/fixture hash | 600 file gốc | Không mất file; mọi file ngoài tài liệu giữ nguyên byte |
| Migration/snapshot | 115 file | Cùng đường dẫn, namespace và nội dung |
| Local Markdown target links | — | Không có đích file/thư mục bị hỏng |
| CI test-summary script | — | PASS (`scripts/Test-TestSummary.ps1`) |
| Git whitespace diff checks | Clean baseline | PASS cả staged và unstaged |

Các lệnh chạy từ gốc BackEnd:

```powershell
dotnet restore FarmMonitoring.slnx
dotnet build FarmMonitoring.slnx --no-restore
dotnet test FarmMonitoring.slnx --no-build --list-tests
dotnet build FarmMonitoring.slnx -c Release
dotnet tool restore
dotnet ef migrations has-pending-model-changes --project src/FarmMonitoring.Infrastructure --startup-project src/FarmMonitoring.Api --context AppDbContext --no-build
./scripts/Test-Postgres.ps1 -PostgresBin 'D:/IDECode/PostgreSQL/18/bin' -Configuration Release -NoRestore -LogName refactor-after.log
./scripts/Test-TestSummary.ps1
git diff --check
git diff --cached --check
```

Script PostgreSQL gọi `dotnet test --no-build --configuration Release --logger ...` trên solution hiện hữu, cấp connection ngẫu nhiên tới cluster cô lập và dừng cluster trong finally. Phiên test có ffprobe trên PATH. Phiên EF dùng `ConnectionStrings__DefaultConnection=Host=127.0.0.1;Port=1;Database=refactor_model_only` để chỉ kiểm tra metadata; không gọi database update.

Bằng chứng local (đã gitignore): `.local/refactor-before-ready.log`, `.local/refactor-after.log`, `.local/refactor/final-debug.log`, `.local/refactor/final-release.log`, `.local/refactor/{before,after}/`, `.local/refactor/compatibility.json`, `.local/refactor/verification.json` và TRX tại các project test. Các snapshot là kết quả probe tạm của riêng nhiệm vụ này, không thêm vào CI/solution. Không bao gồm credential thật.

Review độc lập đã kiểm tra mapping, partial classes, project includes, runtime/fixture paths và CI consumers. Reviewer phát hiện link tài liệu ngoài nhánh đã ghi ở mục 16; lượt review độc lập cuối không hoàn tất vì giới hạn tài nguyên công cụ. Lượt cuối được tự rà soát kết hợp hash source, snapshot runtime và toàn bộ test nêu trên.


### SHA-256 snapshot sau refactor

| Snapshot | SHA-256 |
|---|---|
| `openapi.json` | `1c82de7e324980536cbfa5ae91847627984c75c31a5597b261c1b644b08190ed` |
| `actions.json` | `ed7a0b08d5b955e988233e4159903511ece23c2648ac2e9a08d7d71edb6e6a11` |
| `model.txt` | `dfbfd566aea02298a2625b1af5f067626da23dec4320a8469c91e2d74a9eab01` |
| `schema.sql` | `e352da3f17bfd1a2874313a822ab7919082f014857e7444dec17f3fd0de2b27c` |
| `di.txt` | `643d8665cd60963f400e56b12216497dbb19197bc4d8436cccadcfee6fcbe635` |
