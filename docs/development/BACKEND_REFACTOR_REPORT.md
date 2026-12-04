# Backend folder refactor report

Baseline: `ecb68ca68edc9a3305f44a3c9bc24ab17ef3ef71` trên `BackEnd`. Working tree ban đầu sạch. Không commit, push, merge hoặc sửa nhánh khác trong lượt này.

## 1. Executive Summary

Đã di chuyển **584 file** theo feature trong 4 tầng hiện hữu. Bảo toàn **854 file gốc**, trong đó **804 file C#** có cùng nội dung byte-for-byte. Không đổi namespace, nghiệp vụ, hợp đồng HTTP/JSON, authorization, DI, database schema, seed hay migration. Chỉ tài liệu thay đổi nội dung và tham chiếu đường dẫn.

Build và kiểm tra hợp đồng đạt. **Chưa đạt tiêu chí toàn bộ suite xanh**: baseline integration 404/409 đạt; lượt Release sau refactor 373/409 đạt. Nhóm mới lỗi chạy lại riêng đạt 34/34, nhưng không thay thế kết quả full suite. Xem mục 14–16; chưa thể khẳng định mọi regression đã được loại trừ khi lỗi thứ tự/timing còn tồn tại.

Lượt refactor trước ở commit `6fec105` đã được revert bởi `07cd913`. Lượt này chạy trên `ecb68ca`, gồm các bổ sung nghiệp vụ mới; chỉ tái sử dụng mapping/điều hướng tài liệu đã đối chiếu, không khôi phục source cũ và không dùng kết quả 474 test của lượt trước làm bằng chứng.

## 2. Cấu trúc trước refactor

```text
root: API.md, ARCHITECTURE.md, DATABASE.md, BUSINESS_RULES.md, handover và tài liệu khác
Api/Controllers/*.cs
Application/Interfaces/*.cs
Application/Features/{Auth,Users,Alerts,Sync,Telemetry,TechnicalSupport,CropFlex,TechnicalFees,...}
Domain/Entities/*.cs
Infrastructure/Persistence/{Repositories,Configurations}/*.cs
Infrastructure/*.cs (adapters, composition, environment loading)
tests/{FarmMonitoring.UnitTests,FarmMonitoring.IntegrationTests}/*.cs
tests/FarmMonitoring.PaidBrowser/Program.cs
```

## 3. Vấn đề cấu trúc cũ

Thư mục controller/entity/repository/test lớn; tên nhóm khác nhau xuyên tầng; interface nghiệp vụ ở xa feature; adapter và tài liệu khó tìm. Các file mới về offline sync, inventory và điều chỉnh thuê cần được đưa vào cùng bản đồ feature với nghiệp vụ cũ.

## 4. Cấu trúc sau refactor

Xem [README](../../README.md#structure) và [FEATURE_MAP](../architecture/FEATURE_MAP.md). Root Markdown chỉ còn README và AGENTS; giữ nguyên Caddyfile, compose.yaml, Dockerfile, project/solution và cấu hình build/deploy hiện hữu. Migration không đổi đường dẫn. docs/superpowers không di chuyển.

## 5. Feature và trách nhiệm

| Feature | Trách nhiệm |
|---|---|
| Identity | Authentication, users, roles, permissions, mật khẩu và token |
| Consultations | Tư vấn, khảo sát, đề xuất, báo cáo online, phí/lịch và định tuyến tại vườn |
| Installations | Yêu cầu, kho lắp đặt, triển khai thực địa, hồ sơ và nghiệm thu |
| Farms | Trang trại, zone, ranh giới và phân quyền thành viên |
| Equipment | UAV, gateway, inventory, credential và lịch sử tài sản |
| Sensors | Sensor node, sensor type và channel |
| Monitoring | Dữ liệu đo, archive, ngưỡng và cảnh báo |
| Missions | Kế hoạch, waypoint, launch approval, lifecycle và flight test |
| DeviceIntegration | Gateway registration, collection targets, offline grants, sync, heartbeat và telemetry |
| UavServices | Dịch vụ UAV, báo giá, lịch, video và nghiệm thu |
| Rentals | Hợp đồng điện tử, cọc, quyền thuê, bổ sung, mở rộng zone và chuyển đổi cây trong hợp đồng |
| Maintenance | Bảo trì, sự cố, sửa chữa, thay thế, vận hành và biểu phí kỹ thuật |
| Payments | payOS checkout/webhook và giao dịch |
| CropManagement | Mùa vụ, hỗ trợ cây trồng và chính sách CropFlex |
| Reports | Thống kê và báo cáo |
| Notifications | Thông báo và email delivery |
| PublicInformation | Nội dung, liên hệ và giá công khai |

## 6. Bảng ánh xạ đường dẫn cũ → mới

Đường dẫn tương đối từ root BackEnd. Cột cũ là chỉ mục lịch sử, không phải link tới file hiện hành.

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
| `HANDOVER_MF02_BACKEND_DELTA.md` | `docs/devices/HANDOVER_MF02_BACKEND_DELTA.md` |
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
| `src/FarmMonitoring.Api/Controllers/ConsultationLocationController.cs` | `src/FarmMonitoring.Api/Controllers/Consultations/ConsultationLocationController.cs` |
| `src/FarmMonitoring.Api/Controllers/ConsultationsController.cs` | `src/FarmMonitoring.Api/Controllers/Consultations/ConsultationsController.cs` |
| `src/FarmMonitoring.Api/Controllers/CropConditionReportsController.cs` | `src/FarmMonitoring.Api/Controllers/CropManagement/CropConditionReportsController.cs` |
| `src/FarmMonitoring.Api/Controllers/CropConversionsController.cs` | `src/FarmMonitoring.Api/Controllers/Rentals/CropConversionsController.cs` |
| `src/FarmMonitoring.Api/Controllers/CropFlexPoliciesController.cs` | `src/FarmMonitoring.Api/Controllers/CropManagement/CropFlexPoliciesController.cs` |
| `src/FarmMonitoring.Api/Controllers/CropSeasonsController.cs` | `src/FarmMonitoring.Api/Controllers/CropManagement/CropSeasonsController.cs` |
| `src/FarmMonitoring.Api/Controllers/DeviceIncidentsController.cs` | `src/FarmMonitoring.Api/Controllers/Maintenance/DeviceIncidentsController.cs` |
| `src/FarmMonitoring.Api/Controllers/DeviceMissionsController.cs` | `src/FarmMonitoring.Api/Controllers/DeviceIntegration/DeviceMissionsController.cs` |
| `src/FarmMonitoring.Api/Controllers/ElectronicRentalsController.cs` | `src/FarmMonitoring.Api/Controllers/Rentals/ElectronicRentalsController.cs` |
| `src/FarmMonitoring.Api/Controllers/FarmMembersController.cs` | `src/FarmMonitoring.Api/Controllers/Farms/FarmMembersController.cs` |
| `src/FarmMonitoring.Api/Controllers/FarmsController.cs` | `src/FarmMonitoring.Api/Controllers/Farms/FarmsController.cs` |
| `src/FarmMonitoring.Api/Controllers/FlightTestsController.cs` | `src/FarmMonitoring.Api/Controllers/Missions/FlightTestsController.cs` |
| `src/FarmMonitoring.Api/Controllers/GatewayCredentialsController.cs` | `src/FarmMonitoring.Api/Controllers/Equipment/GatewayCredentialsController.cs` |
| `src/FarmMonitoring.Api/Controllers/GatewayHeartbeatController.cs` | `src/FarmMonitoring.Api/Controllers/DeviceIntegration/GatewayHeartbeatController.cs` |
| `src/FarmMonitoring.Api/Controllers/GatewayOfflineSyncController.cs` | `src/FarmMonitoring.Api/Controllers/DeviceIntegration/GatewayOfflineSyncController.cs` |
| `src/FarmMonitoring.Api/Controllers/GatewaySensorRegistrationsController.cs` | `src/FarmMonitoring.Api/Controllers/DeviceIntegration/GatewaySensorRegistrationsController.cs` |
| `src/FarmMonitoring.Api/Controllers/GatewaysController.cs` | `src/FarmMonitoring.Api/Controllers/Equipment/GatewaysController.cs` |
| `src/FarmMonitoring.Api/Controllers/InstallationAcceptanceController.cs` | `src/FarmMonitoring.Api/Controllers/Installations/InstallationAcceptanceController.cs` |
| `src/FarmMonitoring.Api/Controllers/InstallationAdminListsController.cs` | `src/FarmMonitoring.Api/Controllers/Installations/InstallationAdminListsController.cs` |
| `src/FarmMonitoring.Api/Controllers/InstallationDevicesController.cs` | `src/FarmMonitoring.Api/Controllers/Installations/InstallationDevicesController.cs` |
| `src/FarmMonitoring.Api/Controllers/InstallationDossiersController.cs` | `src/FarmMonitoring.Api/Controllers/Installations/InstallationDossiersController.cs` |
| `src/FarmMonitoring.Api/Controllers/InstallationFieldController.cs` | `src/FarmMonitoring.Api/Controllers/Installations/InstallationFieldController.cs` |
| `src/FarmMonitoring.Api/Controllers/InstallationJobsController.cs` | `src/FarmMonitoring.Api/Controllers/Installations/InstallationJobsController.cs` |
| `src/FarmMonitoring.Api/Controllers/InstallationReportsController.cs` | `src/FarmMonitoring.Api/Controllers/Installations/InstallationReportsController.cs` |
| `src/FarmMonitoring.Api/Controllers/InstallationRequestsController.cs` | `src/FarmMonitoring.Api/Controllers/Installations/InstallationRequestsController.cs` |
| `src/FarmMonitoring.Api/Controllers/InstallationStockController.cs` | `src/FarmMonitoring.Api/Controllers/Installations/InstallationStockController.cs` |
| `src/FarmMonitoring.Api/Controllers/InventoryController.cs` | `src/FarmMonitoring.Api/Controllers/Equipment/InventoryController.cs` |
| `src/FarmMonitoring.Api/Controllers/MaintenanceSchedulesController.cs` | `src/FarmMonitoring.Api/Controllers/Maintenance/MaintenanceSchedulesController.cs` |
| `src/FarmMonitoring.Api/Controllers/MissionsController.cs` | `src/FarmMonitoring.Api/Controllers/Missions/MissionsController.cs` |
| `src/FarmMonitoring.Api/Controllers/NotificationsController.cs` | `src/FarmMonitoring.Api/Controllers/Notifications/NotificationsController.cs` |
| `src/FarmMonitoring.Api/Controllers/OnlineConsultationReportsController.cs` | `src/FarmMonitoring.Api/Controllers/Consultations/OnlineConsultationReportsController.cs` |
| `src/FarmMonitoring.Api/Controllers/OperationsController.cs` | `src/FarmMonitoring.Api/Controllers/Maintenance/OperationsController.cs` |
| `src/FarmMonitoring.Api/Controllers/PayOsController.cs` | `src/FarmMonitoring.Api/Controllers/Payments/PayOsController.cs` |
| `src/FarmMonitoring.Api/Controllers/ProposalsController.cs` | `src/FarmMonitoring.Api/Controllers/Consultations/ProposalsController.cs` |
| `src/FarmMonitoring.Api/Controllers/PublicContactAdminController.cs` | `src/FarmMonitoring.Api/Controllers/PublicInformation/PublicContactAdminController.cs` |
| `src/FarmMonitoring.Api/Controllers/PublicContentAdminController.cs` | `src/FarmMonitoring.Api/Controllers/PublicInformation/PublicContentAdminController.cs` |
| `src/FarmMonitoring.Api/Controllers/PublicContentController.cs` | `src/FarmMonitoring.Api/Controllers/PublicInformation/PublicContentController.cs` |
| `src/FarmMonitoring.Api/Controllers/RentalContractsController.cs` | `src/FarmMonitoring.Api/Controllers/Rentals/RentalContractsController.cs` |
| `src/FarmMonitoring.Api/Controllers/RentalDepositPoliciesController.cs` | `src/FarmMonitoring.Api/Controllers/Rentals/RentalDepositPoliciesController.cs` |
| `src/FarmMonitoring.Api/Controllers/RentalSupplementsController.cs` | `src/FarmMonitoring.Api/Controllers/Rentals/RentalSupplementsController.cs` |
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
| `src/FarmMonitoring.Api/Controllers/TechnicalFeePoliciesController.cs` | `src/FarmMonitoring.Api/Controllers/Maintenance/TechnicalFeePoliciesController.cs` |
| `src/FarmMonitoring.Api/Controllers/TelemetryController.cs` | `src/FarmMonitoring.Api/Controllers/DeviceIntegration/TelemetryController.cs` |
| `src/FarmMonitoring.Api/Controllers/ThresholdsController.cs` | `src/FarmMonitoring.Api/Controllers/Monitoring/ThresholdsController.cs` |
| `src/FarmMonitoring.Api/Controllers/TravelFeePoliciesController.cs` | `src/FarmMonitoring.Api/Controllers/Consultations/TravelFeePoliciesController.cs` |
| `src/FarmMonitoring.Api/Controllers/UavServicesController.cs` | `src/FarmMonitoring.Api/Controllers/UavServices/UavServicesController.cs` |
| `src/FarmMonitoring.Api/Controllers/UavsController.cs` | `src/FarmMonitoring.Api/Controllers/Equipment/UavsController.cs` |
| `src/FarmMonitoring.Api/Controllers/UsersController.cs` | `src/FarmMonitoring.Api/Controllers/Identity/UsersController.cs` |
| `src/FarmMonitoring.Api/Controllers/ZoneExpansionsController.cs` | `src/FarmMonitoring.Api/Controllers/Rentals/ZoneExpansionsController.cs` |
| `src/FarmMonitoring.Api/Controllers/ZonesController.cs` | `src/FarmMonitoring.Api/Controllers/Farms/ZonesController.cs` |
| `src/FarmMonitoring.Application/Common/AccessDeniedException.cs` | `src/FarmMonitoring.Application/Common/Exceptions/AccessDeniedException.cs` |
| `src/FarmMonitoring.Application/Common/AuthException.cs` | `src/FarmMonitoring.Application/Common/Exceptions/AuthException.cs` |
| `src/FarmMonitoring.Application/Common/BusinessRuleException.cs` | `src/FarmMonitoring.Application/Common/Exceptions/BusinessRuleException.cs` |
| `src/FarmMonitoring.Application/Common/EvidenceImages.cs` | `src/FarmMonitoring.Application/Common/Utilities/EvidenceImages.cs` |
| `src/FarmMonitoring.Application/Common/Pagination.cs` | `src/FarmMonitoring.Application/Common/Pagination/Pagination.cs` |
| `src/FarmMonitoring.Application/Common/ResourceExceptions.cs` | `src/FarmMonitoring.Application/Common/Exceptions/ResourceExceptions.cs` |
| `src/FarmMonitoring.Application/Common/SiteVisitMapLinkException.cs` | `src/FarmMonitoring.Application/Common/Exceptions/SiteVisitMapLinkException.cs` |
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
| `src/FarmMonitoring.Application/Features/Consultations/OnlineReportContracts.cs` | `src/FarmMonitoring.Application/Features/Consultations/Contracts/OnlineReportContracts.cs` |
| `src/FarmMonitoring.Application/Features/Consultations/OnlineReportService.cs` | `src/FarmMonitoring.Application/Features/Consultations/Services/OnlineReportService.cs` |
| `src/FarmMonitoring.Application/Features/Consultations/OnlineReportSubmissionValidation.cs` | `src/FarmMonitoring.Application/Features/Consultations/Validators/OnlineReportSubmissionValidation.cs` |
| `src/FarmMonitoring.Application/Features/Consultations/PayOsService.cs` | `src/FarmMonitoring.Application/Features/Payments/PayOsService.cs` |
| `src/FarmMonitoring.Application/Features/Consultations/ProposalContracts.cs` | `src/FarmMonitoring.Application/Features/Consultations/Contracts/ProposalContracts.cs` |
| `src/FarmMonitoring.Application/Features/Consultations/ProposalService.cs` | `src/FarmMonitoring.Application/Features/Consultations/Services/ProposalService.cs` |
| `src/FarmMonitoring.Application/Features/Consultations/ProposedDevicePlacement.cs` | `src/FarmMonitoring.Application/Features/Consultations/Rules/ProposedDevicePlacement.cs` |
| `src/FarmMonitoring.Application/Features/Consultations/RentalDepositPolicy.cs` | `src/FarmMonitoring.Application/Features/Rentals/Rules/RentalDepositPolicy.cs` |
| `src/FarmMonitoring.Application/Features/Consultations/SiteVisitContracts.cs` | `src/FarmMonitoring.Application/Features/Consultations/Contracts/SiteVisitContracts.cs` |
| `src/FarmMonitoring.Application/Features/Consultations/SiteVisitPricing.cs` | `src/FarmMonitoring.Application/Features/Consultations/Rules/SiteVisitPricing.cs` |
| `src/FarmMonitoring.Application/Features/Consultations/SiteVisitRoutePolicy.cs` | `src/FarmMonitoring.Application/Features/Consultations/Rules/SiteVisitRoutePolicy.cs` |
| `src/FarmMonitoring.Application/Features/Consultations/SiteVisitService.cs` | `src/FarmMonitoring.Application/Features/Consultations/Services/SiteVisitService.cs` |
| `src/FarmMonitoring.Application/Features/Consultations/SurveyContracts.cs` | `src/FarmMonitoring.Application/Features/Consultations/Contracts/SurveyContracts.cs` |
| `src/FarmMonitoring.Application/Features/Consultations/TravelFeePolicies.cs` | `src/FarmMonitoring.Application/Features/Consultations/Rules/TravelFeePolicies.cs` |
| `src/FarmMonitoring.Application/Features/CropFlex/CropFlexCalculator.cs` | `src/FarmMonitoring.Application/Features/CropManagement/Rules/CropFlexCalculator.cs` |
| `src/FarmMonitoring.Application/Features/CropFlex/CropFlexPolicies.cs` | `src/FarmMonitoring.Application/Features/CropManagement/Rules/CropFlexPolicies.cs` |
| `src/FarmMonitoring.Application/Features/CropSeasons/CropSeasonContracts.cs` | `src/FarmMonitoring.Application/Features/CropManagement/Contracts/CropSeasonContracts.cs` |
| `src/FarmMonitoring.Application/Features/CropSeasons/CropSeasonService.cs` | `src/FarmMonitoring.Application/Features/CropManagement/Services/CropSeasonService.cs` |
| `src/FarmMonitoring.Application/Features/CropSupport/CropSupportContracts.cs` | `src/FarmMonitoring.Application/Features/CropManagement/Contracts/CropSupportContracts.cs` |
| `src/FarmMonitoring.Application/Features/CropSupport/CropSupportService.cs` | `src/FarmMonitoring.Application/Features/CropManagement/Services/CropSupportService.cs` |
| `src/FarmMonitoring.Application/Features/Equipment/EquipmentContracts.cs` | `src/FarmMonitoring.Application/Features/Equipment/Contracts/EquipmentContracts.cs` |
| `src/FarmMonitoring.Application/Features/Equipment/EquipmentService.cs` | `src/FarmMonitoring.Application/Features/Equipment/Services/EquipmentService.cs` |
| `src/FarmMonitoring.Application/Features/Equipment/EquipmentValidators.cs` | `src/FarmMonitoring.Application/Features/Equipment/Validators/EquipmentValidators.cs` |
| `src/FarmMonitoring.Application/Features/Equipment/GatewayCredentialContracts.cs` | `src/FarmMonitoring.Application/Features/Equipment/Contracts/GatewayCredentialContracts.cs` |
| `src/FarmMonitoring.Application/Features/Equipment/GatewayCredentialService.cs` | `src/FarmMonitoring.Application/Features/Equipment/Services/GatewayCredentialService.cs` |
| `src/FarmMonitoring.Application/Features/Equipment/GatewayPresence.cs` | `src/FarmMonitoring.Application/Features/Equipment/Rules/GatewayPresence.cs` |
| `src/FarmMonitoring.Application/Features/Equipment/GatewaySensorRegistrations.cs` | `src/FarmMonitoring.Application/Features/DeviceIntegration/Services/GatewaySensorRegistrations.cs` |
| `src/FarmMonitoring.Application/Features/Farms/BoundaryGeometry.cs` | `src/FarmMonitoring.Application/Features/Farms/Rules/BoundaryGeometry.cs` |
| `src/FarmMonitoring.Application/Features/Farms/FarmAccessService.cs` | `src/FarmMonitoring.Application/Features/Farms/Services/FarmAccessService.cs` |
| `src/FarmMonitoring.Application/Features/Farms/FarmContracts.cs` | `src/FarmMonitoring.Application/Features/Farms/Contracts/FarmContracts.cs` |
| `src/FarmMonitoring.Application/Features/Farms/FarmMembershipService.cs` | `src/FarmMonitoring.Application/Features/Farms/Services/FarmMembershipService.cs` |
| `src/FarmMonitoring.Application/Features/Farms/FarmService.cs` | `src/FarmMonitoring.Application/Features/Farms/Services/FarmService.cs` |
| `src/FarmMonitoring.Application/Features/Farms/FarmValidators.cs` | `src/FarmMonitoring.Application/Features/Farms/Validators/FarmValidators.cs` |
| `src/FarmMonitoring.Application/Features/FlightTests/FlightTestContracts.cs` | `src/FarmMonitoring.Application/Features/Missions/Contracts/FlightTestContracts.cs` |
| `src/FarmMonitoring.Application/Features/FlightTests/FlightTestService.cs` | `src/FarmMonitoring.Application/Features/Missions/Services/FlightTestService.cs` |
| `src/FarmMonitoring.Application/Features/Installations/InstallationAcceptanceContracts.cs` | `src/FarmMonitoring.Application/Features/Installations/Contracts/InstallationAcceptanceContracts.cs` |
| `src/FarmMonitoring.Application/Features/Installations/InstallationAdminLists.cs` | `src/FarmMonitoring.Application/Features/Installations/Services/InstallationAdminLists.cs` |
| `src/FarmMonitoring.Application/Features/Installations/InstallationDeviceService.cs` | `src/FarmMonitoring.Application/Features/Installations/Services/InstallationDeviceService.cs` |
| `src/FarmMonitoring.Application/Features/Installations/InstallationFieldContracts.cs` | `src/FarmMonitoring.Application/Features/Installations/Contracts/InstallationFieldContracts.cs` |
| `src/FarmMonitoring.Application/Features/Installations/InstallationGeometry.cs` | `src/FarmMonitoring.Application/Features/Installations/Rules/InstallationGeometry.cs` |
| `src/FarmMonitoring.Application/Features/Installations/InstallationJobService.cs` | `src/FarmMonitoring.Application/Features/Installations/Services/InstallationJobService.cs` |
| `src/FarmMonitoring.Application/Features/Installations/InstallationReportService.cs` | `src/FarmMonitoring.Application/Features/Installations/Services/InstallationReportService.cs` |
| `src/FarmMonitoring.Application/Features/Installations/InstallationReviewService.cs` | `src/FarmMonitoring.Application/Features/Installations/Services/InstallationReviewService.cs` |
| `src/FarmMonitoring.Application/Features/Installations/InstallationStockContracts.cs` | `src/FarmMonitoring.Application/Features/Installations/Contracts/InstallationStockContracts.cs` |
| `src/FarmMonitoring.Application/Features/Installations/SurveyVerification.cs` | `src/FarmMonitoring.Application/Features/Installations/Rules/SurveyVerification.cs` |
| `src/FarmMonitoring.Application/Features/Missions/DeviceMissionContracts.cs` | `src/FarmMonitoring.Application/Features/DeviceIntegration/Contracts/DeviceMissionContracts.cs` |
| `src/FarmMonitoring.Application/Features/Missions/DeviceMissionService.cs` | `src/FarmMonitoring.Application/Features/DeviceIntegration/Services/DeviceMissionService.cs` |
| `src/FarmMonitoring.Application/Features/Missions/MissionContracts.cs` | `src/FarmMonitoring.Application/Features/Missions/Contracts/MissionContracts.cs` |
| `src/FarmMonitoring.Application/Features/Missions/MissionLaunchRules.cs` | `src/FarmMonitoring.Application/Features/Missions/Rules/MissionLaunchRules.cs` |
| `src/FarmMonitoring.Application/Features/Missions/MissionLaunchService.cs` | `src/FarmMonitoring.Application/Features/Missions/Services/MissionLaunchService.cs` |
| `src/FarmMonitoring.Application/Features/Missions/MissionLifecycle.cs` | `src/FarmMonitoring.Application/Features/Missions/Rules/MissionLifecycle.cs` |
| `src/FarmMonitoring.Application/Features/Missions/MissionService.cs` | `src/FarmMonitoring.Application/Features/Missions/Services/MissionService.cs` |
| `src/FarmMonitoring.Application/Features/Missions/MissionValidators.cs` | `src/FarmMonitoring.Application/Features/Missions/Validators/MissionValidators.cs` |
| `src/FarmMonitoring.Application/Features/Missions/TelloMissionRules.cs` | `src/FarmMonitoring.Application/Features/Missions/Rules/TelloMissionRules.cs` |
| `src/FarmMonitoring.Application/Features/Rentals/CropConversionContracts.cs` | `src/FarmMonitoring.Application/Features/Rentals/Contracts/CropConversionContracts.cs` |
| `src/FarmMonitoring.Application/Features/Rentals/CropConversionPricing.cs` | `src/FarmMonitoring.Application/Features/Rentals/Rules/CropConversionPricing.cs` |
| `src/FarmMonitoring.Application/Features/Rentals/RentalEntitlements.cs` | `src/FarmMonitoring.Application/Features/Rentals/Rules/RentalEntitlements.cs` |
| `src/FarmMonitoring.Application/Features/Rentals/RentalService.cs` | `src/FarmMonitoring.Application/Features/Rentals/Services/RentalService.cs` |
| `src/FarmMonitoring.Application/Features/Rentals/SupplementRent.cs` | `src/FarmMonitoring.Application/Features/Rentals/Rules/SupplementRent.cs` |
| `src/FarmMonitoring.Application/Features/Rentals/ZoneExpansionContracts.cs` | `src/FarmMonitoring.Application/Features/Rentals/Contracts/ZoneExpansionContracts.cs` |
| `src/FarmMonitoring.Application/Features/Rentals/ZoneExpansionTerm.cs` | `src/FarmMonitoring.Application/Features/Rentals/Rules/ZoneExpansionTerm.cs` |
| `src/FarmMonitoring.Application/Features/SensorData/SensorDataContracts.cs` | `src/FarmMonitoring.Application/Features/Monitoring/Contracts/SensorDataContracts.cs` |
| `src/FarmMonitoring.Application/Features/SensorData/SensorDataService.cs` | `src/FarmMonitoring.Application/Features/Monitoring/Services/SensorDataService.cs` |
| `src/FarmMonitoring.Application/Features/Sync/OfflineCollectionContracts.cs` | `src/FarmMonitoring.Application/Features/DeviceIntegration/Contracts/OfflineCollectionContracts.cs` |
| `src/FarmMonitoring.Application/Features/Sync/OfflineCollectionService.cs` | `src/FarmMonitoring.Application/Features/DeviceIntegration/Services/OfflineCollectionService.cs` |
| `src/FarmMonitoring.Application/Features/Sync/SyncContracts.cs` | `src/FarmMonitoring.Application/Features/DeviceIntegration/Contracts/SyncContracts.cs` |
| `src/FarmMonitoring.Application/Features/Sync/SyncService.cs` | `src/FarmMonitoring.Application/Features/DeviceIntegration/Services/SyncService.cs` |
| `src/FarmMonitoring.Application/Features/TechnicalFees/TechnicalFeePolicies.cs` | `src/FarmMonitoring.Application/Features/Maintenance/Rules/TechnicalFeePolicies.cs` |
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
| `src/FarmMonitoring.Application/Interfaces/IConsultationAddressSearch.cs` | `src/FarmMonitoring.Application/Features/Consultations/Interfaces/IConsultationAddressSearch.cs` |
| `src/FarmMonitoring.Application/Interfaces/IConsultationRepository.cs` | `src/FarmMonitoring.Application/Features/Consultations/Interfaces/IConsultationRepository.cs` |
| `src/FarmMonitoring.Application/Interfaces/ICropSupportRepository.cs` | `src/FarmMonitoring.Application/Features/CropManagement/Interfaces/ICropSupportRepository.cs` |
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
| `src/FarmMonitoring.Application/Interfaces/IInventoryRepository.cs` | `src/FarmMonitoring.Application/Features/Equipment/Interfaces/IInventoryRepository.cs` |
| `src/FarmMonitoring.Application/Interfaces/IMaintenanceScheduleRepository.cs` | `src/FarmMonitoring.Application/Features/Maintenance/Interfaces/IMaintenanceScheduleRepository.cs` |
| `src/FarmMonitoring.Application/Interfaces/IMissionRepository.cs` | `src/FarmMonitoring.Application/Features/Missions/Interfaces/IMissionRepository.cs` |
| `src/FarmMonitoring.Application/Interfaces/IOperationsRepository.cs` | `src/FarmMonitoring.Application/Features/Maintenance/Interfaces/IOperationsRepository.cs` |
| `src/FarmMonitoring.Application/Interfaces/IPasswordRecoveryRepository.cs` | `src/FarmMonitoring.Application/Features/Identity/Interfaces/IPasswordRecoveryRepository.cs` |
| `src/FarmMonitoring.Application/Interfaces/IPasswordResetQueue.cs` | `src/FarmMonitoring.Application/Features/Identity/Interfaces/IPasswordResetQueue.cs` |
| `src/FarmMonitoring.Application/Interfaces/IPasswordService.cs` | `src/FarmMonitoring.Application/Features/Identity/Interfaces/IPasswordService.cs` |
| `src/FarmMonitoring.Application/Interfaces/IPayOsClient.cs` | `src/FarmMonitoring.Application/Features/Payments/IPayOsClient.cs` |
| `src/FarmMonitoring.Application/Interfaces/IPayOsRepository.cs` | `src/FarmMonitoring.Application/Features/Payments/IPayOsRepository.cs` |
| `src/FarmMonitoring.Application/Interfaces/IProposalRepository.cs` | `src/FarmMonitoring.Application/Features/Consultations/Interfaces/IProposalRepository.cs` |
| `src/FarmMonitoring.Application/Interfaces/IRentalPaymentEmailService.cs` | `src/FarmMonitoring.Application/Features/Rentals/Interfaces/IRentalPaymentEmailService.cs` |
| `src/FarmMonitoring.Application/Interfaces/IRentalRepository.cs` | `src/FarmMonitoring.Application/Features/Rentals/Interfaces/IRentalRepository.cs` |
| `src/FarmMonitoring.Application/Interfaces/IReportRepository.cs` | `src/FarmMonitoring.Application/Features/Reports/IReportRepository.cs` |
| `src/FarmMonitoring.Application/Interfaces/IReverseGeocoder.cs` | `src/FarmMonitoring.Application/Features/Consultations/Interfaces/IReverseGeocoder.cs` |
| `src/FarmMonitoring.Application/Interfaces/ISensorDataRepository.cs` | `src/FarmMonitoring.Application/Features/Monitoring/Interfaces/ISensorDataRepository.cs` |
| `src/FarmMonitoring.Application/Interfaces/ISensorRepository.cs` | `src/FarmMonitoring.Application/Features/Sensors/ISensorRepository.cs` |
| `src/FarmMonitoring.Application/Interfaces/IServiceJobRepository.cs` | `src/FarmMonitoring.Application/Features/Maintenance/Interfaces/IServiceJobRepository.cs` |
| `src/FarmMonitoring.Application/Interfaces/IServiceReplacementRepository.cs` | `src/FarmMonitoring.Application/Features/Maintenance/Interfaces/IServiceReplacementRepository.cs` |
| `src/FarmMonitoring.Application/Interfaces/IServiceReportRepository.cs` | `src/FarmMonitoring.Application/Features/Maintenance/Interfaces/IServiceReportRepository.cs` |
| `src/FarmMonitoring.Application/Interfaces/ISiteVisitMapResolver.cs` | `src/FarmMonitoring.Application/Features/Consultations/Interfaces/ISiteVisitMapResolver.cs` |
| `src/FarmMonitoring.Application/Interfaces/ISiteVisitRepository.cs` | `src/FarmMonitoring.Application/Features/Consultations/Interfaces/ISiteVisitRepository.cs` |
| `src/FarmMonitoring.Application/Interfaces/ISiteVisitRoutingClient.cs` | `src/FarmMonitoring.Application/Features/Consultations/Interfaces/ISiteVisitRoutingClient.cs` |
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
| `src/FarmMonitoring.Domain/Entities/CropConversion.cs` | `src/FarmMonitoring.Domain/Entities/Rentals/CropConversion.cs` |
| `src/FarmMonitoring.Domain/Entities/CropFlexPolicyVersion.cs` | `src/FarmMonitoring.Domain/Entities/CropManagement/CropFlexPolicyVersion.cs` |
| `src/FarmMonitoring.Domain/Entities/CropSeason.cs` | `src/FarmMonitoring.Domain/Entities/CropManagement/CropSeason.cs` |
| `src/FarmMonitoring.Domain/Entities/DeviceIncident.cs` | `src/FarmMonitoring.Domain/Entities/Maintenance/DeviceIncident.cs` |
| `src/FarmMonitoring.Domain/Entities/DeviceProposal.cs` | `src/FarmMonitoring.Domain/Entities/Consultations/DeviceProposal.cs` |
| `src/FarmMonitoring.Domain/Entities/ElectronicRental.cs` | `src/FarmMonitoring.Domain/Entities/Rentals/ElectronicRental.cs` |
| `src/FarmMonitoring.Domain/Entities/EvidenceImage.cs` | `src/FarmMonitoring.Domain/Common/EvidenceImage.cs` |
| `src/FarmMonitoring.Domain/Entities/Farm.cs` | `src/FarmMonitoring.Domain/Entities/Farms/Farm.cs` |
| `src/FarmMonitoring.Domain/Entities/FarmSurvey.cs` | `src/FarmMonitoring.Domain/Entities/Consultations/FarmSurvey.cs` |
| `src/FarmMonitoring.Domain/Entities/FlightTest.cs` | `src/FarmMonitoring.Domain/Entities/Missions/FlightTest.cs` |
| `src/FarmMonitoring.Domain/Entities/Gateway.cs` | `src/FarmMonitoring.Domain/Entities/Equipment/Gateway.cs` |
| `src/FarmMonitoring.Domain/Entities/GatewayCredential.cs` | `src/FarmMonitoring.Domain/Entities/Equipment/GatewayCredential.cs` |
| `src/FarmMonitoring.Domain/Entities/GatewaySensorRegistration.cs` | `src/FarmMonitoring.Domain/Entities/DeviceIntegration/GatewaySensorRegistration.cs` |
| `src/FarmMonitoring.Domain/Entities/InstallationAcceptance.cs` | `src/FarmMonitoring.Domain/Entities/Installations/InstallationAcceptance.cs` |
| `src/FarmMonitoring.Domain/Entities/InstallationDeviceAllocation.cs` | `src/FarmMonitoring.Domain/Entities/Installations/InstallationDeviceAllocation.cs` |
| `src/FarmMonitoring.Domain/Entities/InstallationFieldWork.cs` | `src/FarmMonitoring.Domain/Entities/Installations/InstallationFieldWork.cs` |
| `src/FarmMonitoring.Domain/Entities/InstallationJob.cs` | `src/FarmMonitoring.Domain/Entities/Installations/InstallationJob.cs` |
| `src/FarmMonitoring.Domain/Entities/InstallationReport.cs` | `src/FarmMonitoring.Domain/Entities/Installations/InstallationReport.cs` |
| `src/FarmMonitoring.Domain/Entities/InstallationStockReport.cs` | `src/FarmMonitoring.Domain/Entities/Installations/InstallationStockReport.cs` |
| `src/FarmMonitoring.Domain/Entities/InventoryDevice.cs` | `src/FarmMonitoring.Domain/Entities/Equipment/InventoryDevice.cs` |
| `src/FarmMonitoring.Domain/Entities/MaintenanceSchedule.cs` | `src/FarmMonitoring.Domain/Entities/Maintenance/MaintenanceSchedule.cs` |
| `src/FarmMonitoring.Domain/Entities/Mission.cs` | `src/FarmMonitoring.Domain/Entities/Missions/Mission.cs` |
| `src/FarmMonitoring.Domain/Entities/OfflineCollectionGrant.cs` | `src/FarmMonitoring.Domain/Entities/DeviceIntegration/OfflineCollectionGrant.cs` |
| `src/FarmMonitoring.Domain/Entities/OnlineConsultationReport.cs` | `src/FarmMonitoring.Domain/Entities/Consultations/OnlineConsultationReport.cs` |
| `src/FarmMonitoring.Domain/Entities/OperationalRules.cs` | `src/FarmMonitoring.Domain/Common/OperationalRules.cs` |
| `src/FarmMonitoring.Domain/Entities/PayOsTransaction.cs` | `src/FarmMonitoring.Domain/Entities/Payments/PayOsTransaction.cs` |
| `src/FarmMonitoring.Domain/Entities/PublicContent.cs` | `src/FarmMonitoring.Domain/Entities/PublicInformation/PublicContent.cs` |
| `src/FarmMonitoring.Domain/Entities/PublicPriceVersion.cs` | `src/FarmMonitoring.Domain/Entities/PublicInformation/PublicPriceVersion.cs` |
| `src/FarmMonitoring.Domain/Entities/RefreshToken.cs` | `src/FarmMonitoring.Domain/Entities/Identity/RefreshToken.cs` |
| `src/FarmMonitoring.Domain/Entities/RentalAdjustment.cs` | `src/FarmMonitoring.Domain/Entities/Rentals/RentalAdjustment.cs` |
| `src/FarmMonitoring.Domain/Entities/RentalContract.cs` | `src/FarmMonitoring.Domain/Entities/Rentals/RentalContract.cs` |
| `src/FarmMonitoring.Domain/Entities/RentalDeposit.cs` | `src/FarmMonitoring.Domain/Entities/Rentals/RentalDeposit.cs` |
| `src/FarmMonitoring.Domain/Entities/RentalPaymentEmail.cs` | `src/FarmMonitoring.Domain/Entities/Rentals/RentalPaymentEmail.cs` |
| `src/FarmMonitoring.Domain/Entities/RentalStockHold.cs` | `src/FarmMonitoring.Domain/Entities/Rentals/RentalStockHold.cs` |
| `src/FarmMonitoring.Domain/Entities/RentalSupplement.cs` | `src/FarmMonitoring.Domain/Entities/Rentals/RentalSupplement.cs` |
| `src/FarmMonitoring.Domain/Entities/RentalZoneExpansion.cs` | `src/FarmMonitoring.Domain/Entities/Rentals/RentalZoneExpansion.cs` |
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
| `src/FarmMonitoring.Domain/Entities/TechnicalFeePolicyVersion.cs` | `src/FarmMonitoring.Domain/Entities/Maintenance/TechnicalFeePolicyVersion.cs` |
| `src/FarmMonitoring.Domain/Entities/TelemetryRecord.cs` | `src/FarmMonitoring.Domain/Entities/DeviceIntegration/TelemetryRecord.cs` |
| `src/FarmMonitoring.Domain/Entities/ThresholdChange.cs` | `src/FarmMonitoring.Domain/Entities/Monitoring/ThresholdChange.cs` |
| `src/FarmMonitoring.Domain/Entities/TravelFeePolicyVersion.cs` | `src/FarmMonitoring.Domain/Entities/Consultations/TravelFeePolicyVersion.cs` |
| `src/FarmMonitoring.Domain/Entities/Uav.cs` | `src/FarmMonitoring.Domain/Entities/Equipment/Uav.cs` |
| `src/FarmMonitoring.Domain/Entities/UavServiceRequest.cs` | `src/FarmMonitoring.Domain/Entities/UavServices/UavServiceRequest.cs` |
| `src/FarmMonitoring.Domain/Entities/User.cs` | `src/FarmMonitoring.Domain/Entities/Identity/User.cs` |
| `src/FarmMonitoring.Domain/Entities/UserFarm.cs` | `src/FarmMonitoring.Domain/Entities/Farms/UserFarm.cs` |
| `src/FarmMonitoring.Domain/Entities/UserRole.cs` | `src/FarmMonitoring.Domain/Entities/Identity/UserRole.cs` |
| `src/FarmMonitoring.Domain/Entities/Zone.cs` | `src/FarmMonitoring.Domain/Entities/Farms/Zone.cs` |
| `src/FarmMonitoring.Infrastructure/Authentication/JwtOptions.cs` | `src/FarmMonitoring.Infrastructure/Options/JwtOptions.cs` |
| `src/FarmMonitoring.Infrastructure/BackgroundJobs/RentalPaymentEmailService.cs` | `src/FarmMonitoring.Infrastructure/Integrations/Email/RentalPaymentEmailService.cs` |
| `src/FarmMonitoring.Infrastructure/BackgroundJobs/SmtpEmailSender.cs` | `src/FarmMonitoring.Infrastructure/Integrations/Email/SmtpEmailSender.cs` |
| `src/FarmMonitoring.Infrastructure/DependencyInjection.cs` | `src/FarmMonitoring.Infrastructure/DependencyInjection/DependencyInjection.cs` |
| `src/FarmMonitoring.Infrastructure/ElectronicRentalPdf.cs` | `src/FarmMonitoring.Infrastructure/Integrations/Documents/ElectronicRentalPdf.cs` |
| `src/FarmMonitoring.Infrastructure/EnvironmentFile.cs` | `src/FarmMonitoring.Infrastructure/Configuration/EnvironmentFile.cs` |
| `src/FarmMonitoring.Infrastructure/GoogleMapsLinkResolver.cs` | `src/FarmMonitoring.Infrastructure/Integrations/Maps/GoogleMapsLinkResolver.cs` |
| `src/FarmMonitoring.Infrastructure/NominatimReverseGeocoder.cs` | `src/FarmMonitoring.Infrastructure/Integrations/Maps/NominatimReverseGeocoder.cs` |
| `src/FarmMonitoring.Infrastructure/OsrmRoutingClient.cs` | `src/FarmMonitoring.Infrastructure/Integrations/Maps/OsrmRoutingClient.cs` |
| `src/FarmMonitoring.Infrastructure/PayOsSdkClient.cs` | `src/FarmMonitoring.Infrastructure/Integrations/Payments/PayOs/PayOsSdkClient.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/AlertConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Monitoring/AlertConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/AlertHistoryConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Monitoring/AlertHistoryConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/ArchivedSensorRecordConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Monitoring/ArchivedSensorRecordConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/AssetHistoryConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Equipment/AssetHistoryConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/CollectionAttemptConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/DeviceIntegration/CollectionAttemptConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/ConsultationConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Consultations/ConsultationConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/CropConditionConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/CropManagement/CropConditionConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/CropConversionConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Rentals/CropConversionConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/CropFlexPolicyConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/CropManagement/CropFlexPolicyConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/CropSeasonConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/CropManagement/CropSeasonConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/DeviceIncidentConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Maintenance/DeviceIncidentConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/DeviceProposalConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Consultations/DeviceProposalConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/ElectronicRentalConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Rentals/ElectronicRentalConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/EvidenceImageConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Common/EvidenceImageConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/FarmConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Farms/FarmConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/FarmSurveyConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Consultations/FarmSurveyConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/FlightTestConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Missions/FlightTestConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/GatewayConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Equipment/GatewayConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/GatewayCredentialConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Equipment/GatewayCredentialConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/GatewaySensorRegistrationConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/DeviceIntegration/GatewaySensorRegistrationConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/InstallationAcceptanceConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Installations/InstallationAcceptanceConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/InstallationDeviceAllocationConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Installations/InstallationDeviceAllocationConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/InstallationFieldConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Installations/InstallationFieldConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/InstallationJobConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Installations/InstallationJobConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/InstallationReportConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Installations/InstallationReportConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/InstallationStockReportConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Installations/InstallationStockReportConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/InventoryConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Equipment/InventoryConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/MaintenanceScheduleConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Maintenance/MaintenanceScheduleConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/MissionConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Missions/MissionConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/MissionLogConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Missions/MissionLogConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/MissionTargetConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Missions/MissionTargetConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/MissionWaypointConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Missions/MissionWaypointConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/NotificationConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Notifications/NotificationConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/OfflineCollectionGrantConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/DeviceIntegration/OfflineCollectionGrantConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/OnlineConsultationReportConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Consultations/OnlineConsultationReportConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/PayOsTransactionConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Payments/PayOsTransactionConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/PublicContentConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/PublicInformation/PublicContentConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/PublicPriceVersionConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/PublicInformation/PublicPriceVersionConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/RefreshTokenConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Identity/RefreshTokenConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/RentalAdjustmentConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Rentals/RentalAdjustmentConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/RentalConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Rentals/RentalConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/RentalDepositConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Rentals/RentalDepositConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/RentalPaymentEmailConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Rentals/RentalPaymentEmailConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/RentalStockHoldConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Rentals/RentalStockHoldConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/RentalSupplementConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Rentals/RentalSupplementConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/RentalZoneExpansionConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Rentals/RentalZoneExpansionConfiguration.cs` |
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
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/TechnicalFeePolicyConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Maintenance/TechnicalFeePolicyConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/TelemetryRecordConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/DeviceIntegration/TelemetryRecordConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/ThresholdChangeConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Monitoring/ThresholdChangeConfiguration.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Configurations/TravelFeePolicyConfiguration.cs` | `src/FarmMonitoring.Infrastructure/Persistence/Configurations/Consultations/TravelFeePolicyConfiguration.cs` |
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
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/ConsultationRepository.Adjustment.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Consultations/ConsultationRepository.Adjustment.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/ConsultationRepository.Assignment.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Consultations/ConsultationRepository.Assignment.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/ConsultationRepository.OnlineReport.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Consultations/ConsultationRepository.OnlineReport.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/ConsultationRepository.PayOs.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Consultations/ConsultationRepository.PayOs.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/ConsultationRepository.RentalDepositExpiry.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Consultations/ConsultationRepository.RentalDepositExpiry.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/ConsultationRepository.RentalLifecycle.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Consultations/ConsultationRepository.RentalLifecycle.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/ConsultationRepository.SiteVisit.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Consultations/ConsultationRepository.SiteVisit.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/ConsultationRepository.SiteVisitOffices.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Consultations/ConsultationRepository.SiteVisitOffices.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/ConsultationRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Consultations/ConsultationRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/CropConversionRepository.CropFlex.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Rentals/CropConversionRepository.CropFlex.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/CropConversionRepository.Estimates.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Rentals/CropConversionRepository.Estimates.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/CropConversionRepository.Responses.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Rentals/CropConversionRepository.Responses.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/CropConversionRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Rentals/CropConversionRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/CropFlexPolicyRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/CropManagement/CropFlexPolicyRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/CropSeasonRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/CropManagement/CropSeasonRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/CropSupportEvidence.cs` | `src/FarmMonitoring.Infrastructure/Repositories/CropManagement/CropSupportEvidence.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/CropSupportRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/CropManagement/CropSupportRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/DeviceIncidentRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Maintenance/DeviceIncidentRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/DossierCustomerProvisioner.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Installations/DossierCustomerProvisioner.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/ElectronicRentalFlow.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Rentals/ElectronicRentalFlow.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/ElectronicRentalRepository.Activation.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Rentals/ElectronicRentalRepository.Activation.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/ElectronicRentalRepository.Payments.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Rentals/ElectronicRentalRepository.Payments.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/ElectronicRentalRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Rentals/ElectronicRentalRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/EmailDeliveryRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Notifications/EmailDeliveryRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/EquipmentRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Equipment/EquipmentRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/FarmAccessRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Farms/FarmAccessRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/FarmRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Farms/FarmRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/FlightTestRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Missions/FlightTestRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/GatewayCredentialRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Equipment/GatewayCredentialRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/GatewaySensorRegistrationRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/DeviceIntegration/GatewaySensorRegistrationRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/InstallationDeviceRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Installations/InstallationDeviceRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/InstallationDossierRepository.Paid.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Installations/InstallationDossierRepository.Paid.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/InstallationDossierRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Installations/InstallationDossierRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/InstallationFieldRepository.Acceptance.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Installations/InstallationFieldRepository.Acceptance.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/InstallationFieldRepository.Devices.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Installations/InstallationFieldRepository.Devices.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/InstallationFieldRepository.Reports.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Installations/InstallationFieldRepository.Reports.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/InstallationFieldRepository.Supplements.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Installations/InstallationFieldRepository.Supplements.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/InstallationFieldRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Installations/InstallationFieldRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/InstallationJobRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Installations/InstallationJobRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/InstallationReportRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Installations/InstallationReportRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/InstallationRepository.Admin.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Installations/InstallationRepository.Admin.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/InstallationRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Installations/InstallationRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/InstallationStockRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Installations/InstallationStockRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/InventoryRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Equipment/InventoryRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/MaintenanceDueRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Maintenance/MaintenanceDueRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/MaintenanceScheduleRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Maintenance/MaintenanceScheduleRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/MissionRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Missions/MissionRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/OfflineCollectionRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/DeviceIntegration/OfflineCollectionRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/OperationsReadRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Maintenance/OperationsReadRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/OperationsRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Maintenance/OperationsRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/PasswordRecoveryRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Identity/PasswordRecoveryRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/ProposalRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Consultations/ProposalRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/PublicContentRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/PublicInformation/PublicContentRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/RentalDepositPolicyRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Rentals/RentalDepositPolicyRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/RentalEntitlementRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Rentals/RentalEntitlementRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/RentalRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Rentals/RentalRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/RentalStock.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Rentals/RentalStock.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/RentalSupplementInstallation.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Rentals/RentalSupplementInstallation.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/RentalSupplementRepository.Finalization.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Rentals/RentalSupplementRepository.Finalization.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/RentalSupplementRepository.Payments.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Rentals/RentalSupplementRepository.Payments.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/RentalSupplementRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Rentals/RentalSupplementRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/ReportRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Reports/ReportRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/SensorDataRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Monitoring/SensorDataRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/SensorRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Sensors/SensorRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/ServiceJobRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Maintenance/ServiceJobRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/ServiceReplacementRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Maintenance/ServiceReplacementRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/ServiceReportRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Maintenance/ServiceReportRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/SyncRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/DeviceIntegration/SyncRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/TechnicalFeePolicyRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Maintenance/TechnicalFeePolicyRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/TechnicianCalendar.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Maintenance/TechnicianCalendar.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/TelemetryRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/DeviceIntegration/TelemetryRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/ThresholdRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Monitoring/ThresholdRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/TravelFeePolicyRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Consultations/TravelFeePolicyRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/UavServiceRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/UavServices/UavServiceRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/UserRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Identity/UserRepository.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/WorkflowNotifications.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Notifications/WorkflowNotifications.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/ZoneExpansionRepository.Activation.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Rentals/ZoneExpansionRepository.Activation.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/ZoneExpansionRepository.Estimates.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Rentals/ZoneExpansionRepository.Estimates.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/ZoneExpansionRepository.Payments.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Rentals/ZoneExpansionRepository.Payments.cs` |
| `src/FarmMonitoring.Infrastructure/Persistence/Repositories/ZoneExpansionRepository.cs` | `src/FarmMonitoring.Infrastructure/Repositories/Rentals/ZoneExpansionRepository.cs` |
| `src/FarmMonitoring.Infrastructure/PhotonConsultationAddressSearch.cs` | `src/FarmMonitoring.Infrastructure/Integrations/Maps/PhotonConsultationAddressSearch.cs` |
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
| `tests/FarmMonitoring.IntegrationTests/ConsultationAddressSearchTests.cs` | `tests/FarmMonitoring.IntegrationTests/Consultations/ConsultationAddressSearchTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/ConsultationTestAssignment.cs` | `tests/FarmMonitoring.IntegrationTests/Helpers/ConsultationTestAssignment.cs` |
| `tests/FarmMonitoring.IntegrationTests/ConsultationTests.cs` | `tests/FarmMonitoring.IntegrationTests/Consultations/ConsultationTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/CorsTests.cs` | `tests/FarmMonitoring.IntegrationTests/Common/CorsTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/CropConversionMigrationTests.cs` | `tests/FarmMonitoring.IntegrationTests/Rentals/CropConversionMigrationTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/CropFlexPolicyTests.cs` | `tests/FarmMonitoring.IntegrationTests/CropManagement/CropFlexPolicyTests.cs` |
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
| `tests/FarmMonitoring.IntegrationTests/HistoricalSensorDataTests.cs` | `tests/FarmMonitoring.IntegrationTests/Monitoring/HistoricalSensorDataTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/HumanRoleTests.cs` | `tests/FarmMonitoring.IntegrationTests/Identity/HumanRoleTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/InstallationDossierTests.cs` | `tests/FarmMonitoring.IntegrationTests/Installations/InstallationDossierTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/InventoryApiTests.cs` | `tests/FarmMonitoring.IntegrationTests/Equipment/InventoryApiTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/MaintenanceDueTests.cs` | `tests/FarmMonitoring.IntegrationTests/Maintenance/MaintenanceDueTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/MaintenanceScheduleApiTests.cs` | `tests/FarmMonitoring.IntegrationTests/Maintenance/MaintenanceScheduleApiTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/MaintenanceSchedulePersistenceTests.cs` | `tests/FarmMonitoring.IntegrationTests/Maintenance/MaintenanceSchedulePersistenceTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/MigrationCheckpoint.cs` | `tests/FarmMonitoring.IntegrationTests/Helpers/MigrationCheckpoint.cs` |
| `tests/FarmMonitoring.IntegrationTests/MissionTests.cs` | `tests/FarmMonitoring.IntegrationTests/Missions/MissionTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/OfflineSyncTests.cs` | `tests/FarmMonitoring.IntegrationTests/DeviceIntegration/OfflineSyncTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/OnlineConsultationReportTests.cs` | `tests/FarmMonitoring.IntegrationTests/Consultations/OnlineConsultationReportTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/OperationalWorkflowTests.cs` | `tests/FarmMonitoring.IntegrationTests/Maintenance/OperationalWorkflowTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/PaidInstallationWorkflowTests.cs` | `tests/FarmMonitoring.IntegrationTests/Installations/PaidInstallationWorkflowTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/PasswordTests.cs` | `tests/FarmMonitoring.IntegrationTests/Identity/PasswordTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/PayOsPaymentTests.cs` | `tests/FarmMonitoring.IntegrationTests/Payments/PayOsPaymentTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/PayOsRentalDepositTests.cs` | `tests/FarmMonitoring.IntegrationTests/Payments/PayOsRentalDepositTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/PublicContentApiTests.cs` | `tests/FarmMonitoring.IntegrationTests/PublicInformation/PublicContentApiTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/RentalDepositPolicyTests.cs` | `tests/FarmMonitoring.IntegrationTests/Rentals/RentalDepositPolicyTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/RentalEntitlementTests.cs` | `tests/FarmMonitoring.IntegrationTests/Rentals/RentalEntitlementTests.cs` |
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
| `tests/FarmMonitoring.IntegrationTests/TechnicalFeePolicyTests.cs` | `tests/FarmMonitoring.IntegrationTests/Maintenance/TechnicalFeePolicyTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/TelemetryTests.cs` | `tests/FarmMonitoring.IntegrationTests/DeviceIntegration/TelemetryTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/ThresholdTests.cs` | `tests/FarmMonitoring.IntegrationTests/Monitoring/ThresholdTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/TokenLockExpiryTests.cs` | `tests/FarmMonitoring.IntegrationTests/Identity/TokenLockExpiryTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/UavServiceTests.cs` | `tests/FarmMonitoring.IntegrationTests/UavServices/UavServiceTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/UavVideoTests.cs` | `tests/FarmMonitoring.IntegrationTests/UavServices/UavVideoTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/UserManagementTests.cs` | `tests/FarmMonitoring.IntegrationTests/Identity/UserManagementTests.cs` |
| `tests/FarmMonitoring.IntegrationTests/ZoneExpansionTests.cs` | `tests/FarmMonitoring.IntegrationTests/Rentals/ZoneExpansionTests.cs` |
| `tests/FarmMonitoring.UnitTests/AppDbContextFactoryTests.cs` | `tests/FarmMonitoring.UnitTests/Common/AppDbContextFactoryTests.cs` |
| `tests/FarmMonitoring.UnitTests/AuthValidationTests.cs` | `tests/FarmMonitoring.UnitTests/Identity/AuthValidationTests.cs` |
| `tests/FarmMonitoring.UnitTests/B913ProposalPlacementTests.cs` | `tests/FarmMonitoring.UnitTests/Consultations/B913ProposalPlacementTests.cs` |
| `tests/FarmMonitoring.UnitTests/BoundaryTests.cs` | `tests/FarmMonitoring.UnitTests/Farms/BoundaryTests.cs` |
| `tests/FarmMonitoring.UnitTests/ConsultationValidationTests.cs` | `tests/FarmMonitoring.UnitTests/Consultations/ConsultationValidationTests.cs` |
| `tests/FarmMonitoring.UnitTests/CropConversionPricingTests.cs` | `tests/FarmMonitoring.UnitTests/Rentals/CropConversionPricingTests.cs` |
| `tests/FarmMonitoring.UnitTests/CropFlexTests.cs` | `tests/FarmMonitoring.UnitTests/CropManagement/CropFlexTests.cs` |
| `tests/FarmMonitoring.UnitTests/CropSeasonValidationTests.cs` | `tests/FarmMonitoring.UnitTests/CropManagement/CropSeasonValidationTests.cs` |
| `tests/FarmMonitoring.UnitTests/CropSupportValidationTests.cs` | `tests/FarmMonitoring.UnitTests/CropManagement/CropSupportValidationTests.cs` |
| `tests/FarmMonitoring.UnitTests/DeviceIncidentTests.cs` | `tests/FarmMonitoring.UnitTests/Maintenance/DeviceIncidentTests.cs` |
| `tests/FarmMonitoring.UnitTests/EnvironmentFileTests.cs` | `tests/FarmMonitoring.UnitTests/Common/EnvironmentFileTests.cs` |
| `tests/FarmMonitoring.UnitTests/EquipmentValidationTests.cs` | `tests/FarmMonitoring.UnitTests/Equipment/EquipmentValidationTests.cs` |
| `tests/FarmMonitoring.UnitTests/EvidenceImageTests.cs` | `tests/FarmMonitoring.UnitTests/Common/EvidenceImageTests.cs` |
| `tests/FarmMonitoring.UnitTests/FarmValidationTests.cs` | `tests/FarmMonitoring.UnitTests/Farms/FarmValidationTests.cs` |
| `tests/FarmMonitoring.UnitTests/FlightTestRecoveryTests.cs` | `tests/FarmMonitoring.UnitTests/Missions/FlightTestRecoveryTests.cs` |
| `tests/FarmMonitoring.UnitTests/GatewayPresenceTests.cs` | `tests/FarmMonitoring.UnitTests/Equipment/GatewayPresenceTests.cs` |
| `tests/FarmMonitoring.UnitTests/GatewayValidatorTests.cs` | `tests/FarmMonitoring.UnitTests/Equipment/GatewayValidatorTests.cs` |
| `tests/FarmMonitoring.UnitTests/InstallationGeometryTests.cs` | `tests/FarmMonitoring.UnitTests/Installations/InstallationGeometryTests.cs` |
| `tests/FarmMonitoring.UnitTests/JwtLifetimeTests.cs` | `tests/FarmMonitoring.UnitTests/Identity/JwtLifetimeTests.cs` |
| `tests/FarmMonitoring.UnitTests/MaintenanceScheduleTests.cs` | `tests/FarmMonitoring.UnitTests/Maintenance/MaintenanceScheduleTests.cs` |
| `tests/FarmMonitoring.UnitTests/MaintenanceWorkerTests.cs` | `tests/FarmMonitoring.UnitTests/Maintenance/MaintenanceWorkerTests.cs` |
| `tests/FarmMonitoring.UnitTests/MissionLaunchRulesTests.cs` | `tests/FarmMonitoring.UnitTests/Missions/MissionLaunchRulesTests.cs` |
| `tests/FarmMonitoring.UnitTests/MissionRulesTests.cs` | `tests/FarmMonitoring.UnitTests/Missions/MissionRulesTests.cs` |
| `tests/FarmMonitoring.UnitTests/MissionTargetValidationTests.cs` | `tests/FarmMonitoring.UnitTests/Missions/MissionTargetValidationTests.cs` |
| `tests/FarmMonitoring.UnitTests/NominatimReverseGeocoderTests.cs` | `tests/FarmMonitoring.UnitTests/Consultations/NominatimReverseGeocoderTests.cs` |
| `tests/FarmMonitoring.UnitTests/OnlineReportValidationTests.cs` | `tests/FarmMonitoring.UnitTests/Consultations/OnlineReportValidationTests.cs` |
| `tests/FarmMonitoring.UnitTests/OperationalWorkflowTests.cs` | `tests/FarmMonitoring.UnitTests/Maintenance/OperationalWorkflowTests.cs` |
| `tests/FarmMonitoring.UnitTests/OsrmRoutingClientTests.cs` | `tests/FarmMonitoring.UnitTests/Consultations/OsrmRoutingClientTests.cs` |
| `tests/FarmMonitoring.UnitTests/PasswordSecurityTests.cs` | `tests/FarmMonitoring.UnitTests/Identity/PasswordSecurityTests.cs` |
| `tests/FarmMonitoring.UnitTests/PayOsServiceTests.cs` | `tests/FarmMonitoring.UnitTests/Payments/PayOsServiceTests.cs` |
| `tests/FarmMonitoring.UnitTests/PhotonConsultationAddressSearchTests.cs` | `tests/FarmMonitoring.UnitTests/Consultations/PhotonConsultationAddressSearchTests.cs` |
| `tests/FarmMonitoring.UnitTests/PublicCatalogValidationTests.cs` | `tests/FarmMonitoring.UnitTests/PublicInformation/PublicCatalogValidationTests.cs` |
| `tests/FarmMonitoring.UnitTests/RentalDepositTests.cs` | `tests/FarmMonitoring.UnitTests/Rentals/RentalDepositTests.cs` |
| `tests/FarmMonitoring.UnitTests/RentalEntitlementTests.cs` | `tests/FarmMonitoring.UnitTests/Rentals/RentalEntitlementTests.cs` |
| `tests/FarmMonitoring.UnitTests/RentalTests.cs` | `tests/FarmMonitoring.UnitTests/Rentals/RentalTests.cs` |
| `tests/FarmMonitoring.UnitTests/SecurityConfigurationTests.cs` | `tests/FarmMonitoring.UnitTests/Common/SecurityConfigurationTests.cs` |
| `tests/FarmMonitoring.UnitTests/SensorValidationTests.cs` | `tests/FarmMonitoring.UnitTests/Sensors/SensorValidationTests.cs` |
| `tests/FarmMonitoring.UnitTests/ServiceJobTests.cs` | `tests/FarmMonitoring.UnitTests/Maintenance/ServiceJobTests.cs` |
| `tests/FarmMonitoring.UnitTests/ServiceReplacementTests.cs` | `tests/FarmMonitoring.UnitTests/Maintenance/ServiceReplacementTests.cs` |
| `tests/FarmMonitoring.UnitTests/ServiceReportTests.cs` | `tests/FarmMonitoring.UnitTests/Maintenance/ServiceReportTests.cs` |
| `tests/FarmMonitoring.UnitTests/SiteVisitPricingTests.cs` | `tests/FarmMonitoring.UnitTests/Consultations/SiteVisitPricingTests.cs` |
| `tests/FarmMonitoring.UnitTests/SiteVisitRoutePolicyTests.cs` | `tests/FarmMonitoring.UnitTests/Consultations/SiteVisitRoutePolicyTests.cs` |
| `tests/FarmMonitoring.UnitTests/SupplementRentTests.cs` | `tests/FarmMonitoring.UnitTests/Rentals/SupplementRentTests.cs` |
| `tests/FarmMonitoring.UnitTests/SurveyVerificationTests.cs` | `tests/FarmMonitoring.UnitTests/Installations/SurveyVerificationTests.cs` |
| `tests/FarmMonitoring.UnitTests/SyncRetryTests.cs` | `tests/FarmMonitoring.UnitTests/DeviceIntegration/SyncRetryTests.cs` |
| `tests/FarmMonitoring.UnitTests/TechnicalFeeTests.cs` | `tests/FarmMonitoring.UnitTests/Maintenance/TechnicalFeeTests.cs` |
| `tests/FarmMonitoring.UnitTests/TelloMissionRulesTests.cs` | `tests/FarmMonitoring.UnitTests/Missions/TelloMissionRulesTests.cs` |
| `tests/FarmMonitoring.UnitTests/ThresholdValidationTests.cs` | `tests/FarmMonitoring.UnitTests/Monitoring/ThresholdValidationTests.cs` |
| `tests/FarmMonitoring.UnitTests/UnresolvedRecordTests.cs` | `tests/FarmMonitoring.UnitTests/DeviceIntegration/UnresolvedRecordTests.cs` |
| `tests/FarmMonitoring.UnitTests/UserValidationTests.cs` | `tests/FarmMonitoring.UnitTests/Identity/UserValidationTests.cs` |

## 7. Số file di chuyển

**584** qua `git mv`: phase 1: 17, phase 2: 61, phase 3: 150, phase 4: 65, phase 5: 169, phase 6: 122.

## 8. Số file cập nhật

**16 tài liệu hiện hữu** có nội dung/tham chiếu cập nhật; **3 tài liệu mới**: kế hoạch, FEATURE_MAP và báo cáo này. Số di chuyển và số cập nhật có giao nhau. Không đổi nội dung file C#, project, dependency, fixture hoặc cấu hình runtime.

- `AGENTS.md`
- `docs/api/API.md`
- `docs/architecture/ARCHITECTURE.md`
- `docs/business/BUSINESS_RULES.md`
- `docs/prompts/CODEX_MASTER_PROMPT.md`
- `docs/api/FRONTEND_API_INTEGRATION.md`
- `docs/devices/GATEWAY_CREDENTIAL_IMPLEMENTATION.md`
- `docs/devices/HANDOVER_MF02_BACKEND_DELTA.md`
- `docs/business/MF04.md`
- `README.md`
- `docs/devices/DEVICE_MISSION_IMPLEMENTATION.md`
- `docs/devices/GATEWAY-ENV-HANDOFF.md`
- `docs/business/MF02-FILES.md`
- `docs/business/MF02.md`
- `docs/development/RUN_BACKEND_LOCAL.md`
- `docs/superpowers/plans/2026-10-28-updated-srs-implementation.md`

## 9. Namespace

Giữ tất cả namespace và using. Điều này bảo toàn entity identity/migration metadata, DTO schema IDs, reflection, controller discovery, test filters và public interface contract. Không dùng global using. Cấu trúc vật lý là tiêu chí phân nhóm; dùng FEATURE_MAP và symbol search khi namespace lịch sử khác đường dẫn.

## 10. Dependency Injection

Snapshot DI descriptors (service type, implementation type/factory, lifetime) khớp trước/sau. Không thay registration hoặc lifetime, background processing, environment/Options binding và thứ tự seed. Project references giữ nguyên, Domain không tham chiếu tầng trên và Application chỉ tham chiếu Domain. Không thêm project vào solution.

## 11. API compatibility

Probe tạm dựng service provider với cấu hình synthetic, không start app/hosted workers hoặc mở database. ISwaggerProvider và action descriptors xác nhận **64 controller, 411 action, 363 OpenAPI paths**. OpenAPI JSON và route/HTTP method/policy/anonymous metadata khớp trước/sau. Controller file có thể chứa nhiều controller; giữ nguyên các file compound.

FrontEnd apiClient (JWT refresh/Authorization/envelope), Pi backend.py (device headers, sync batchKey, telemetry) và origin/ESP6288 docs/ESP32_CONTRACT.md được đọc để đối chiếu. Các endpoint heartbeat/next/downloaded/ready/consume/start/complete/fail/cancel/sync/telemetry, X-Gateway-Code và X-Api-Key không thay đổi. Không cần thay client runtime do việc di chuyển file này.

## 12. Database và EF Core

**110 entity types**; design-time model và GenerateCreateScript khớp byte-for-byte. EF has-pending-model-changes không có thay đổi cả trước/sau. **201 file migration/snapshot** giữ đường dẫn, namespace và nội dung. Không tạo migration; không áp dụng migration lên database developer/production. Integration tests dùng PostgreSQL 18 cô lập và chạy chuỗi migration thực.

## 13. Build trước và sau

Restore và Debug build baseline đạt 0 warning/error. Các build sau từng phase đạt. Final Debug và Release build đạt 0 warning/error. Không upgrade package/framework; .NET SDK/project/dependency hiện có được sử dụng. PaidBrowser là executable fixture ngoài solution, giữ nguyên project/source; kiểm tra build riêng được ghi ở bảng kết quả.

## 14. Test trước và sau

Baseline: unit **337 PASS**, PostgreSQL integration **404 PASS / 5 FAIL**. Sau refactor Release: unit **337 PASS**, integration **373 PASS / 36 FAIL**, 0 skipped. Suite đầy đủ không PASS. Test discovery khớp chính xác **746 tên test**. Không sửa assertion hoặc bỏ/skip test. Không thay filter của lượt full suite; lượt rerun riêng dùng filter được ghi bên dưới. MP4 fixture/copy path giữ nguyên.

Lỗi mới trong lượt full suite (ngoài lỗi baseline):

- `FarmMonitoring.IntegrationTests.AlertTests.Monitoring_detects_timeout_and_low_battery_once_and_ignores_inactive_sensors`
- `FarmMonitoring.IntegrationTests.DeviceMissionTests.Non_uav_gateway_cannot_create_schedule_download_or_execute_a_flight(role: "SENSOR_GATEWAY")`
- `FarmMonitoring.IntegrationTests.DeviceMissionTests.Non_uav_gateway_cannot_create_schedule_download_or_execute_a_flight(role: "UNCLASSIFIED")`
- `FarmMonitoring.IntegrationTests.DeviceMissionTests.Pull_uses_one_snapshot_when_web_replaces_the_plan_between_selects(keepScheduled: True)`
- `FarmMonitoring.IntegrationTests.DeviceMissionTests.Remote_launch_requires_confirmation_current_boot_due_time_and_is_consumed_once`
- `FarmMonitoring.IntegrationTests.DeviceMissionTests.Tello_schedule_and_start_validate_profile_and_download_retry_survives_start`
- `FarmMonitoring.IntegrationTests.FarmMembershipMigrationTests.Upgrade_adds_identity_foreign_keys_unique_indexes_and_no_automatic_assignments`
- `FarmMonitoring.IntegrationTests.FarmScopeSecurityTests.Concurrent_membership_assignment_creates_one_row_and_preserves_global_roles`
- `FarmMonitoring.IntegrationTests.FarmScopeSecurityTests.Devices_work_without_human_memberships_and_jwt_cannot_replace_headers`
- `FarmMonitoring.IntegrationTests.FarmScopeSecurityTests.Historical_mission_targets_do_not_leak_live_metadata_after_sensor_moves_farms`
- `FarmMonitoring.IntegrationTests.FarmScopeSecurityTests.Membership_management_checks_roles_eligibility_duplicates_missing_and_immediate_removal`
- `FarmMonitoring.IntegrationTests.OnlineConsultationReportTests.OnSiteReportReachesAdminBeforeEngineerReturns(distanceKm: 1, paid: False, returnFirst: True)`
- `FarmMonitoring.IntegrationTests.SiteVisitTests.Admin_office_catalog_supports_multiple_offices_and_snapshots_the_selected_location`
- `FarmMonitoring.IntegrationTests.SiteVisitTests.Approval_of_zero_fee_visit_confirms_schedule_without_payment`
- `FarmMonitoring.IntegrationTests.SiteVisitTests.Approved_but_unpaid_quote_can_be_replaced_only_as_new_unapproved_revision`
- `FarmMonitoring.IntegrationTests.SiteVisitTests.B912_late_departure_is_allowed_and_legacy_survey_requires_arrival_and_start`
- `FarmMonitoring.IntegrationTests.SiteVisitTests.B912_switches_only_after_payos_confirms_link_closed_and_unpaid(providerState: "Paid", afterCancel: "Paid", allowed: False)`
- `FarmMonitoring.IntegrationTests.SiteVisitTests.B912_switches_only_after_payos_confirms_link_closed_and_unpaid(providerState: "Pending", afterCancel: "Cancelled", allowed: True)`
- `FarmMonitoring.IntegrationTests.SiteVisitTests.B912_switches_only_after_payos_confirms_link_closed_and_unpaid(providerState: "Pending", afterCancel: "Paid", allowed: False)`
- `FarmMonitoring.IntegrationTests.SiteVisitTests.B912_switches_only_after_payos_confirms_link_closed_and_unpaid(providerState: "Unknown", afterCancel: "Unknown", allowed: False)`
- `FarmMonitoring.IntegrationTests.SiteVisitTests.B912_withdraws_visit_and_preserves_revision(phase: "APPROVED_FREE")`
- `FarmMonitoring.IntegrationTests.SiteVisitTests.B912_withdraws_visit_and_preserves_revision(phase: "APPROVED_FREE_DEPARTED")`
- `FarmMonitoring.IntegrationTests.SiteVisitTests.B912_withdraws_visit_and_preserves_revision(phase: "APPROVED_UNPAID")`
- `FarmMonitoring.IntegrationTests.SiteVisitTests.B912_withdraws_visit_and_preserves_revision(phase: "PENDING")`
- `FarmMonitoring.IntegrationTests.SiteVisitTests.B912_withdraws_visit_and_preserves_revision(phase: "RETURNED")`
- `FarmMonitoring.IntegrationTests.SiteVisitTests.Calculated_quote_return_then_channel_change_preserves_old_quote`
- `FarmMonitoring.IntegrationTests.SiteVisitTests.Calendar_blocks_same_engineer_across_Vietnam_midnight_but_not_other_engineers`
- `FarmMonitoring.IntegrationTests.SiteVisitTests.Concurrent_confirm_and_schedule_record_one_payment_and_restrict_bill_access`
- `FarmMonitoring.IntegrationTests.SiteVisitTests.Paid_scheduled_visit_can_depart_before_appointment_and_repeated_request_is_idempotent`
- `FarmMonitoring.IntegrationTests.SiteVisitTests.Travel_fee_versions_reject_stale_quotes_and_keep_submitted_prices`
- `FarmMonitoring.IntegrationTests.SiteVisitTests.Visit_without_confirmed_schedule_cannot_depart`

Phân loại 31 lỗi mới quan sát: 11 Npgsql read timeout trong cleanup database; 19 SiteVisit (18 validation, 1 office count 27 thay vì 3); 1 Alert thiếu UAV alert tại thời điểm assertion. Không có source-relative path trong các test/fixture liên quan; MVC content root vẫn đúng.

Đã xác định phụ thuộc dữ liệu dùng chung: PaidInstallationWorkflowTests.SeedOfficeAsync thêm SiteVisitOfficeLocation không dọn trong collection PostgreSQL Auth; SiteVisitService dùng toàn bộ danh sách DB thay configured offices khi DB không rỗng. OFFICE_1 trong SiteVisitTests vì thế không hợp lệ. Test catalog thêm 3 thấy 27, rồi finally xóa tất cả offices; không có lỗi SiteVisit sau bước dọn đó. Log baseline chạy SiteVisit trước PaidInstallation, Release sau refactor chạy ngược lại. Code không đổi, nhưng chưa chứng minh chính việc di chuyển file, cấu hình Debug/Release hay runner gây đổi thứ tự. Không sửa isolation/assertion ngoài phạm vi.

AlertTests đợi sensor alert rồi delay 1200ms trước kiểm tra gateway/UAV; worker xử lý lần lượt sensors, gateways, UAVs. Thiếu UAV alert phù hợp với worker chưa hoàn tất trên DB dùng chung nhưng chưa chứng minh nguyên nhân. Timeout cleanup cũng chưa xác định nguyên nhân ban đầu.

Chạy lại riêng các FQN này trên PostgreSQL mới: **34 PASS**, không FAIL. Đây là kết quả rerun riêng, không thay thế kết quả FAIL của full suite; nguyên nhân timeout ban đầu chưa được chứng minh. Không đổi test/timeout/config ứng dụng để chạy lại.

Đối chiếu bổ sung: export nguyên commit baseline bằng git archive vào .local/refactor/baseline-release (không switch branch), build Release 0 warning/error, chạy PaidInstallationWorkflowTests + SiteVisitTests + AlertTests trên PostgreSQL mới: **73/77 PASS, 4 FAIL**. Bốn lỗi là các ca PaidInstallation conflict đã có trước refactor. SiteVisit chạy trước PaidInstallation và đạt; Alert đạt. Lượt này là subset source gốc, không phải full baseline Release và không chứng minh mọi thứ tự chạy đều ổn định.

## 15. Known Issues trước refactor

Các test sau đã lỗi trước khi di chuyển source và tiếp tục lỗi sau refactor:

- `FarmMonitoring.IntegrationTests.OnlineConsultationReportTests.Schema74UpgradePreservesApprovedSnapshotAndAdminInitializesHoldOnce`
- `FarmMonitoring.IntegrationTests.PaidInstallationWorkflowTests.B133_saves_verification_and_only_publishes_the_approved_snapshot`
- `FarmMonitoring.IntegrationTests.PaidInstallationWorkflowTests.B13_uses_active_farm_through_scoped_installation_and_payment(late: False)`
- `FarmMonitoring.IntegrationTests.PaidInstallationWorkflowTests.B13_uses_active_farm_through_scoped_installation_and_payment(late: True)`
- `FarmMonitoring.IntegrationTests.PaidInstallationWorkflowTests.B2_2_2_zone_expansion_reuses_active_farm_gateway_for_new_zone_registration`

Schema74Upgrade dùng model hiện hành để query DeviceProposal ở migration cũ trước khi cột approved_rental_farm_json được thêm bởi B913EquipmentScope. Các ca zone expansion thất bại ở VerifyZoneExpansionAsync khi lưu online-report/draft với version 0 sau request trước đó; API trả conflict hồ sơ. Đây là lỗi baseline, không sửa trong nhiệm vụ sắp xếp thư mục. Không xác nhận toàn bộ nghiệp vụ đạt nghiệm thu.

- Log fixture migration lịch sử có thể ghi worker truy vấn bảng consultations chưa tồn tại. Không dùng cảnh báo này để suy ra toàn bộ suite đạt; không đổi worker hay fixture để che log.
- TestServer cảnh báo HTTPS port và RequestSizeLimit; giữ nguyên hành vi baseline.
- ffprobe không còn trên PATH sau khi workspace được dọn. Đã lấy lại bản binary có sẵn trên máy vào .local/ffmpeg/bin và chỉ thêm PATH cho phiên kiểm thử, không sửa config ứng dụng/test assertions hoặc tải dependency mới.
- Handover hiện hành nêu các giới hạn triển khai/kiểm chứng IoT và luồng thuê. Giữ nguyên các nội dung đó, chỉ đổi đường dẫn; refactor này không giải quyết các khoảng trống nghiệp vụ.

## 16. Giới hạn và tham chiếu ngoài nhánh

- Không chạy browser E2E, thanh toán thật, SMTP/Google Maps/OSRM/Photon/Nominatim thật, Docker runtime, GitHub Actions từ xa hoặc phần cứng Pi/ESP/Tello. Test service adapters dùng mock theo suite hiện có; không khẳng định tích hợp vật lý/live đã đạt.
- FrontEnd/MF04.md có link GitHub tới blob/BackEnd/MF04.md và blob/BackEnd/API.md. Khi phát hành cần đổi sang blob/BackEnd/docs/business/MF04.md và blob/BackEnd/docs/api/API.md. Không sửa FrontEnd theo giới hạn nhiệm vụ; các đường dẫn docs ngoài repository cần được consumer cập nhật.
- Các tài liệu history giữ các kết quả/giới hạn đã ghi theo thời điểm của chúng. Không biến các tuyên bố lịch sử thành kết quả kiểm thử mới.

## 17. Ngoại lệ và lý do

- Compound Notification trong Alert.cs giữ ở Monitoring; Notifications chứa API/email delivery/mapping riêng. Không tạo Domain/Notifications rỗng.
- Các partial ConsultationRepository, kể cả PayOs và rental lifecycle, ở Consultations; Operations partials ở Maintenance. Adapter payOS ở Integrations/Payments/PayOs.
- CropConversion thuộc Rentals do thay đổi hợp đồng/quyền thuê; CropFlex policy thuộc CropManagement. TechnicalFee policy ở Maintenance; được các feature khác tái sử dụng.
- GatewaySensorRegistrations giữ cả API quản trị và DeviceCollectionTargetsController cùng file trong DeviceIntegration; không tách class để khớp cây.
- Maps và Documents là thư mục integration bổ sung theo adapter thực tế. EnvironmentFile ở Configuration; options độc lập ở Options; seeder ở Persistence/Seeders.
- Feature nhỏ giữ file trực tiếp; feature lớn chia Services/Contracts/Interfaces/Rules/Validators. EvidenceImage và OperationalRules ở Domain/Common.
- PaidBrowser giữ entry point ở gốc project. Chỉ unit/integration tests được chia feature; shared helper/fixture giữ namespace để test filters không đổi.
- Chỉ chuyển notes lịch sử BE_FLOW_CHANGES vào archive, không xóa tài liệu. Không tạo MF01/MF03 hoặc thư mục trống. docs/superpowers giữ nguyên vị trí.
- Probe/hash/mapping helpers ở .local/refactor đã gitignore, không là .NET project sản phẩm và không được thêm solution. Không chạy lại source từ commit refactor cũ.

## 18. Hướng dẫn developer

Dùng [FEATURE_MAP](../architecture/FEATURE_MAP.md) để tìm controller → service/interface → repository → entity/configuration → test. Tài liệu API ở docs/api, nghiệp vụ ở docs/business, device handover ở docs/devices. File mới chọn feature sở hữu và kiểm tra hợp đồng/EF nếu chạm namespace/mapping. Không thêm tầng phụ thuộc hoặc abstraction chỉ để phân thư mục.

## Bằng chứng kiểm chứng

| Check | Kết quả |
|---|---|
| Restore + Debug + Release build | PASS, 0 warning/error |
| PaidBrowser Debug baseline / Release sau refactor | Build PASS, 0 warning/error; chưa chạy browser E2E |
| Unit + PostgreSQL integration trước/sau | 337 + 404 PASS, 5 FAIL → 337 + 373 PASS, 36 FAIL; 0 skipped |
| Rerun các FQN mới lỗi trên PostgreSQL mới | 34 PASS, 0 FAIL; full suite ban đầu vẫn ghi FAIL |
| Source gốc Release, subset installation/site-visit/alerts | 73/77 PASS, 4 lỗi conflict baseline; không phải full suite |
| Exact test discovery | 746 → 746, không mất test |
| Controller/auth/OpenAPI + DI | Khớp baseline |
| EF model/create SQL + migration metadata | Khớp baseline; pending changes = none |
| Source/config/fixture hash | Không thay đổi |
| Local Markdown file/directory targets | Không có link hỏng |
| Git diff --check (staged + unstaged) | PASS |

Lệnh từ root solution:

```powershell
dotnet restore FarmMonitoring.slnx
dotnet build FarmMonitoring.slnx --no-restore
dotnet test FarmMonitoring.slnx --no-build --list-tests
dotnet build FarmMonitoring.slnx -c Release
./scripts/Test-Postgres.ps1 -PostgresBin 'D:/IDECode/PostgreSQL/18/bin' -NoRestore -LogName refactor-before.log
./scripts/Test-Postgres.ps1 -PostgresBin 'D:/IDECode/PostgreSQL/18/bin' -Configuration Release -NoRestore -LogName refactor-after.log
dotnet tool restore
dotnet ef migrations has-pending-model-changes --project src/FarmMonitoring.Infrastructure --startup-project src/FarmMonitoring.Api --context AppDbContext --no-build
git diff --check
git diff --cached --check
```

Script hiện có tạo connection/cluster loopback ngẫu nhiên rồi gọi dotnet test --no-build cho solution, dừng và dọn cluster trong finally. ffprobe ở PATH của phiên test. EF metadata-only check dùng ConnectionStrings__DefaultConnection=Host=127.0.0.1;Port=1;Database=refactor_model_only, không database update.

Log local đã gitignore: .local/refactor-before.log, .local/refactor-after.log, .local/refactor-retry.log, .local/refactor-original-release.log, .local/refactor/before và after (build, discovery, EF, snapshots), .local/refactor/verification.json và compatibility.json; TRX dưới TestResults của test project. Những file tạm không chứa credential ứng dụng thật.

Rerun giữ nguyên Release binaries và các test/fixture; chọn 23 FQN của 31 ca mới lỗi (theory chạy cả biến thể nên tổng 34). Filter chính xác lưu .local/refactor/retry-filter.txt. Dùng cùng scripts/Test-Postgres.ps1 với -Configuration Release -NoRestore -Filter $retryFilter -LogName refactor-retry.log.

| Snapshot sau | SHA-256 |
|---|---|
| openapi.json | `ecae8569c6a53dba998bf8b7f7c0343577a7a877928b70d1cb77e89283d5e892` |
| actions.json | `1f8e28618f99fe3c81d887271b9a1e2ec052e3e9dd9649b0ed19fa2869b8f4a2` |
| di.txt | `4fe36be7578e8c1828ddc89d2459981653fd6f599b8d34633fd762c9e94033da` |
| model.txt | `e6ee1a68e72319166bb7276a0b83471336818380993ac121102e84829a489578` |
| schema.sql | `1f0bffbdb9134f892a63523e5c9f1cfa66a5f454e8f50d45cb264471d00436d2` |
