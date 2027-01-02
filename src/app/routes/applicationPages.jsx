import { lazy } from 'react'

const MaintenanceSchedulesPage = lazy(() => import('../../features/maintenance/pages/MaintenanceSchedulesPage'))
const CropSeasonsPage = lazy(() => import('../../features/crop-management/pages/CropSeasonsPage'))
const CropSupportPage = lazy(() => import('../../features/crop-management/pages/CropSupportPage'))
const ServiceJobsPage = lazy(() => import('../../features/service-jobs/pages/ServiceJobsPage'))
const PaymentsPage = lazy(() => import('../../features/payments/pages/PaymentsPage'))
const SiteVisitPaymentPage = lazy(() => import('../../features/payments/pages/PaymentsPage').then(module => ({ default: module.SiteVisitPaymentPage })))
const RentalDepositPaymentPage = lazy(() => import('../../features/payments/pages/RentalDepositPaymentPage'))
const ConsultationsPage = lazy(() => import('../../features/consultations/pages/ConsultationsPage'))
const ConsultationDetailPage = lazy(() => import('../../features/consultations/pages/ConsultationDetailPage.jsx').then(module => ({ default: module.ConsultationDetailPage })))
const OwnerConsultationsPage = lazy(() => import('../../features/consultations/pages/OwnerConsultationsPage').then(module => ({ default: module.OwnerConsultationsPage })))
const OwnerConsultationDetail = lazy(() => import('../../features/consultations/pages/OwnerConsultationsPage').then(module => ({ default: module.OwnerConsultationDetail })))
const NewGardenConsultation = lazy(() => import('../../features/consultations/pages/OwnerConsultationsPage').then(module => ({ default: module.NewGardenConsultation })))
const ConsultationSurveyPage = lazy(() => import('../../features/consultations/pages/ConsultationSurveyPage'))
const InstallationRequestsPage = lazy(() => import('../../features/installations/pages/InstallationRequestsPage'))
const InstallationRequestDetailPage = lazy(() => import('../../features/installations/pages/InstallationRequestsPage').then(module => ({ default: module.InstallationRequestDetailPage })))
const LegacyInstallationDossiersPage = lazy(() => import('../../features/installations/pages/InstallationRequestsPage').then(module => ({ default: module.LegacyInstallationDossiersPage })))
const PaidInstallationRequestPage = lazy(() => import('../../features/installations/pages/InstallationRequestsPage').then(module => ({ default: module.PaidInstallationRequestPage })))
const StockDiscrepancyPage = lazy(() => import('../../features/inventory/pages/StockDiscrepancyPage'))
const SurveyVerificationsPage = lazy(() => import('../../features/installations/pages/SurveyVerificationsPage'))
const InstallationJobsPage = lazy(() => import('../../features/installations/pages/InstallationJobsPage'))
const InstallationJobDetailPage = lazy(() => import('../../features/installations/pages/InstallationJobsPage').then(module => ({ default: module.InstallationJobDetailPage })))
const InstallationWorkspacePage = lazy(() => import('../../features/installations/pages/InstallationJobsPage').then(module => ({ default: module.InstallationWorkspacePage })))
const StockRequestsPage = lazy(() => import('../../features/inventory/pages/StockRequestsPage'))
const StockRequestDetailPage = lazy(() => import('../../features/inventory/pages/StockRequestsPage').then(module => ({ default: module.StockRequestDetailPage })))
const DeviceIncidentsPage = lazy(() => import('../../features/incidents/pages/DeviceIncidentsPage'))
const DashboardPage = lazy(() => import('../../features/dashboard/pages/DashboardPage'))
const FarmsPage = lazy(() => import('../../features/farms/pages/FarmsPage'))
const FarmSurveyDetailPage = lazy(() => import('../../features/farms/pages/FarmSurveyDetailPage'))
const CropConversionsPage = lazy(() => import('../../features/crop-management/pages/CropConversions'))
const ServicePricingPage = lazy(() => import('../../features/service-jobs/pages/ServicePricingPage'))
const SiteVisitOfficesPage = lazy(() => import('../../features/consultations/pages/SiteVisitOfficesPage'))
const UsersPage = lazy(() => import('../../features/users/pages/UsersPage'))
const AlertsPage = lazy(() => import('../../features/alerts/pages/AlertsPage'))
const SensorsPage = lazy(() => import('../../features/sensors/pages/SensorsPage'))
const SensorDetailPage = lazy(() => import('../../features/sensors/pages/SensorDetailPage'))
const DevicesPage = lazy(() => import('../../features/devices/pages/DevicesPage'))
const MissionsPage = lazy(() => import('../../features/missions/pages/MissionsPage'))
const CreateMissionPage = lazy(() => import('../../features/missions/pages/CreateMissionPage'))
const NotFoundPage = lazy(() => import('../../features/public/pages/NotFoundPage'))
const UavServicesPage = lazy(() => import('../../features/missions/pages/UavServicesPage'))
const MissionDetailPage = lazy(() => import('../../features/missions/pages/MissionDetailPage'))
const SerialTimeReviews = lazy(() => import('../../features/monitoring/pages/SerialTimeReviews'))
const SensorDataPage = lazy(() => import('../../features/monitoring/pages/SensorDataPage'))
const OwnerRequestsPage = lazy(() => import('../../features/farms/pages/OwnerRequestsPage'))
const ReportsPage = lazy(() => import('../../features/reports/pages/ReportsPage'))
const SyncPage = lazy(() => import('../../features/monitoring/pages/SyncPage'))
const SettingsPage = lazy(() => import('../../features/settings/pages/SettingsPage'))
const InventoryPage = lazy(() => import('../../features/inventory/pages/InventoryPage'))

const TechnicianCalendarPage = lazy(() => import('../../features/installations/pages/TechnicianCalendarPage'))
const SiteVisitCalendarPage = lazy(() => import('../../features/consultations/pages/SiteVisitCalendarPage'))
const InstallationAcceptancePage = lazy(() => import('../../features/installations/pages/InstallationAcceptancePage'))
const InstallationReportsAdminPage = lazy(() => import('../../features/installations/pages/InstallationAdminPages').then(module => ({ default: module.InstallationReportsAdminPage })))
const InstallationReportAdminDetailPage = lazy(() => import('../../features/installations/pages/InstallationAdminPages').then(module => ({ default: module.InstallationReportAdminDetailPage })))
const InstallationAcceptanceAdminListPage = lazy(() => import('../../features/installations/pages/InstallationAdminPages').then(module => ({ default: module.InstallationAcceptanceAdminListPage })))
const ZoneExpansionPage = lazy(() => import('../../features/rentals/pages/ZoneExpansion'))
const RentalSupplementsPage = lazy(() => import('../../features/rentals/pages/RentalSupplements'))
const RentalContractsPage = lazy(() => import('../../features/rentals/pages/RentalContractsPage'))
const ElectronicRentalDetailPage = lazy(() => import('../../features/rentals/pages/ElectronicRentals'))
export const RentalContractSettings = lazy(() => import('../../features/rentals/pages/RentalContractSettings'))
const RentalRetrievalsPage = lazy(() => import('../../features/rentals/pages/RentalRetrievals'))

const NotificationsPage = lazy(() => import('../../features/notifications/pages/NotificationsPage'))

const applicationPages = {
  notifications: <NotificationsPage />,
  'uav-services': <UavServicesPage />,
  'my-consultations': <OwnerConsultationsPage />,
  'my-consultations/new': <NewGardenConsultation />,
  'device-incidents/new': <DeviceIncidentsPage create />,
  'device-incidents/:id': <DeviceIncidentsPage />,
  'sensor-data/time-reviews': <SerialTimeReviews />,
  'sensor-data/time-reviews/:readingId': <SerialTimeReviews />,
  'service-jobs/:id': <ServiceJobsPage />,
  'my-consultations/:id': <OwnerConsultationDetail />,
  'farms/:farmId/surveys/:consultationId': <FarmSurveyDetailPage />,
  'system/contract-terms': <RentalContractSettings />,
  'installation-reports': <InstallationReportsAdminPage />,
  'installation-reports/:jobId/:reportId': <InstallationReportAdminDetailPage />,
  'installation-jobs/:jobId/devices/placement': <InstallationWorkspacePage devicePlacement />,
  'installation-jobs/:jobId/devices/:serialId/placement': <InstallationWorkspacePage devicePlacement />,
  'installation-acceptances': <InstallationAcceptanceAdminListPage />,
  'installation-acceptances/:jobId': <InstallationAcceptancePage adminList />,
  'installation-requests/proposals/:proposalId': <PaidInstallationRequestPage />,
  'technician-calendar': <TechnicianCalendarPage />,
  'site-visit-calendar': <SiteVisitCalendarPage />,
  'crop-seasons': <CropSeasonsPage />,
  'crop-support': <CropSupportPage />,
  'maintenance-schedules': <MaintenanceSchedulesPage />,
  'service-jobs': <ServiceJobsPage />,
  'device-incidents': <DeviceIncidentsPage />,
  'rental-contracts': <RentalContractsPage />,
  'survey-verifications': <SurveyVerificationsPage />,
  'survey-verifications/:jobId': <SurveyVerificationsPage />,
  'installation-jobs': <InstallationJobsPage />,
  'installation-jobs/:jobId/stock-requests/:reportId/discrepancy': <StockDiscrepancyPage />,
  'installation-jobs/:jobId': <InstallationJobDetailPage />,
  'installation-jobs/:jobId/field-workspace': <InstallationWorkspacePage />,
  'inventory/stock-requests': <StockRequestsPage />,
  'inventory/stock-requests/:reportId': <StockRequestDetailPage />,
  'installation-requests': <InstallationRequestsPage />,
  'installation-requests/:requestId': <InstallationRequestDetailPage />,
  'installation-requests/dossiers': <LegacyInstallationDossiersPage />,
  consultations: <ConsultationsPage />,
  'consultations/:id': <ConsultationDetailPage />,
  payments: <PaymentsPage />,
  'payments/site-visits/:consultationId/:orderCode': <SiteVisitPaymentPage />,
  'payments/rental-deposits/:consultationId/:proposalId': <RentalDepositPaymentPage />,
  'consultations/:id/survey/edit': <ConsultationSurveyPage edit />,
  'consultations/:id/survey/:reportId': <ConsultationSurveyPage />,
  dashboard: <DashboardPage />,
  farms: <FarmsPage />,
  users: <UsersPage />,
  'service-pricing': <ServicePricingPage />,
  'site-visit-offices': <SiteVisitOfficesPage />,
  alerts: <AlertsPage />,
  inventory: <InventoryPage />,
  'inventory/:typeId': <InventoryPage />,
  settings: <SettingsPage />,
  sensors: <SensorsPage />,
  'sensors/:id': <SensorDetailPage />,
  devices: <DevicesPage />,
  missions: <MissionsPage />,
  'missions/create': <CreateMissionPage />,
  'missions/:id': <MissionDetailPage />,
  sync: <SyncPage />,
  'sensor-data': <SensorDataPage />,
  'sensor-data/compare-zones': <SensorDataPage compareOnly />,
  requests: <OwnerRequestsPage />,
  'requests/history/:historyType': <OwnerRequestsPage key='history' />,
  reports: <ReportsPage />,
}


export function applicationPage(path) {
  if (path === 'installation-jobs/:jobId/acceptance') return <InstallationAcceptancePage />
  if (path.startsWith('rental-supplements')) return <RentalSupplementsPage />
  if (path.startsWith('zone-expansions/')) return <ZoneExpansionPage />
  if (path.startsWith('crop-conversions')) return <CropConversionsPage />
  if (path.startsWith('rental-retrievals')) return <RentalRetrievalsPage />
  if (path.startsWith('rental-contracts/electronic/') || path.startsWith('payments/rental-balances/')) return <ElectronicRentalDetailPage />
  return applicationPages[path] ?? <NotFoundPage application />
}
