import MaintenanceSchedulesPage from '../../features/maintenance/pages/MaintenanceSchedulesPage'
import CropSeasonsPage from '../../features/crop-management/pages/CropSeasonsPage'
import CropSupportPage from '../../features/crop-management/pages/CropSupportPage'
import ServiceJobsPage from '../../features/service-jobs/pages/ServiceJobsPage'
import { lazy } from 'react'
import PaymentsPage, { SiteVisitPaymentPage } from '../../features/payments/pages/PaymentsPage'
import RentalDepositPaymentPage from '../../features/payments/pages/RentalDepositPaymentPage'
import ConsultationsPage from '../../features/consultations/pages/ConsultationsPage'
import { ConsultationDetailPage } from '../../features/consultations/pages/ConsultationDetailPage.jsx'
import { OwnerConsultationsPage, OwnerConsultationDetail, NewGardenConsultation } from '../../features/consultations/pages/OwnerConsultationsPage'
import ConsultationSurveyPage from '../../features/consultations/pages/ConsultationSurveyPage'
import InstallationRequestsPage, { InstallationRequestDetailPage, LegacyInstallationDossiersPage, PaidInstallationRequestPage } from '../../features/installations/pages/InstallationRequestsPage'
import StockDiscrepancyPage from '../../features/inventory/pages/StockDiscrepancyPage'
import InstallationJobsPage, { InstallationJobDetailPage, InstallationWorkspacePage } from '../../features/installations/pages/InstallationJobsPage'
import StockRequestsPage, { StockRequestDetailPage } from '../../features/inventory/pages/StockRequestsPage'
import DeviceIncidentsPage from '../../features/incidents/pages/DeviceIncidentsPage'
import DashboardPage from '../../features/dashboard/pages/DashboardPage'
import FarmsPage from '../../features/farms/pages/FarmsPage'
import FarmSurveyDetailPage from '../../features/farms/pages/FarmSurveyDetailPage'
import CropConversionsPage from '../../features/crop-management/pages/CropConversions'
import ServicePricingPage from '../../features/service-jobs/pages/ServicePricingPage'
import SiteVisitOfficesPage from '../../features/consultations/pages/SiteVisitOfficesPage'
import UsersPage from '../../features/users/pages/UsersPage'
import AlertsPage from '../../features/alerts/pages/AlertsPage'
import SensorsPage from '../../features/sensors/pages/SensorsPage'
import SensorDetailPage from '../../features/sensors/pages/SensorDetailPage'
import DevicesPage from '../../features/devices/pages/DevicesPage'
import MissionsPage from '../../features/missions/pages/MissionsPage'
import CreateMissionPage from '../../features/missions/pages/CreateMissionPage'
import NotFoundPage from '../../features/public/pages/NotFoundPage'

const UavServicesPage = lazy(() => import('../../features/missions/pages/UavServicesPage'))
const MissionDetailPage = lazy(() => import('../../features/missions/pages/MissionDetailPage'))
const SerialTimeReviews = lazy(() => import('../../features/monitoring/pages/SerialTimeReviews'))
const SensorDataPage = lazy(() => import('../../features/monitoring/pages/SensorDataPage'))
const ReportsPage = lazy(() => import('../../features/reports/pages/ReportsPage'))
const SyncPage = lazy(() => import('../../features/monitoring/pages/SyncPage'))
const SettingsPage = lazy(() => import('../../features/settings/pages/SettingsPage'))
const InventoryPage = lazy(() => import('../../features/inventory/pages/InventoryPage'))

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
  'system/company': <RentalContractSettings />,
  'system/contract-terms': <RentalContractSettings />,
  'installation-reports': <InstallationReportsAdminPage />,
  'installation-reports/:jobId/:reportId': <InstallationReportAdminDetailPage />,
  'installation-jobs/:jobId/devices/placement': <InstallationWorkspacePage devicePlacement />,
  'installation-jobs/:jobId/devices/:serialId/placement': <InstallationWorkspacePage devicePlacement />,
  'installation-acceptances': <InstallationAcceptanceAdminListPage />,
  'installation-acceptances/:jobId': <InstallationAcceptancePage adminList />,
  'installation-requests/proposals/:proposalId': <PaidInstallationRequestPage />,
  'site-visit-calendar': <SiteVisitCalendarPage />,
  'crop-seasons': <CropSeasonsPage />,
  'crop-support': <CropSupportPage />,
  'maintenance-schedules': <MaintenanceSchedulesPage />,
  'service-jobs': <ServiceJobsPage />,
  'device-incidents': <DeviceIncidentsPage />,
  'rental-contracts': <RentalContractsPage />,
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
