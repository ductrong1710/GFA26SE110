import MaintenanceSchedulesPage from './pages/app/MaintenanceSchedulesPage'
import PasswordPage from './pages/PasswordPage'
import PayOsReturnPage from './pages/PayOsReturnPage'
import CropSeasonsPage from './pages/app/CropSeasonsPage'
import CropSupportPage from './pages/app/CropSupportPage'
import ServiceJobsPage from './pages/app/ServiceJobsPage'
import { lazy, Suspense } from 'react'
import { Navigate, Route, Routes } from 'react-router-dom'
import HomePage from './pages/HomePage'
import EquipmentPage from './pages/EquipmentPage'
import EquipmentDetailPage from './pages/EquipmentDetailPage'
import AccountPage from './pages/AccountPage'
import ConsultationPage from './pages/ConsultationPage'
import PaymentsPage, { SiteVisitPaymentPage } from './pages/app/PaymentsPage'
import RentalDepositPaymentPage from './pages/app/RentalDepositPaymentPage'
import ConsultationsPage, { ConsultationDetailPage } from './pages/app/ConsultationsPage'
import { OwnerConsultationsPage, OwnerConsultationDetail, NewGardenConsultation } from './pages/app/OwnerConsultationsPage'
import ConsultationSurveyPage from './pages/app/ConsultationSurveyPage'
import InstallationRequestsPage, { InstallationRequestDetailPage, LegacyInstallationDossiersPage, PaidInstallationRequestPage } from './pages/app/InstallationRequestsPage'
import InstallationJobsPage, { InstallationJobDetailPage, InstallationWorkspacePage } from './pages/app/InstallationJobsPage'
import StockRequestsPage, { StockRequestDetailPage } from './pages/app/StockRequestsPage'
import DeviceIncidentsPage from './pages/app/DeviceIncidentsPage'
import ProtectedRoute from './components/app/ProtectedRoute'
import RouteScroll from './components/RouteScroll'
import PublicLayout from './layouts/PublicLayout'
import AppShell from './layouts/AppShell'
import DashboardPage from './pages/app/DashboardPage'
import FarmsPage from './pages/app/FarmsPage'
import FarmSurveyDetailPage from './pages/app/FarmSurveyDetailPage'
import CropConversionsPage from './pages/app/CropConversions'
import ServicePricingPage from './pages/app/ServicePricingPage'
import SiteVisitOfficesPage from './pages/app/SiteVisitOfficesPage'
import UsersPage from './pages/app/UsersPage'
import AlertsPage from './pages/app/AlertsPage'
import { ManagementProvider } from './context/ManagementProvider'
import { OperationsProvider } from './context/OperationsProvider'
import SensorsPage from './pages/app/SensorsPage'
import SensorDetailPage from './pages/app/SensorDetailPage'
import DevicesPage from './pages/app/DevicesPage'
import MissionsPage from './pages/app/MissionsPage'
import CreateMissionPage from './pages/app/CreateMissionPage'
import NotFoundPage from './pages/NotFoundPage'
import { appRoutes } from './config/appRoutes'
import './App.css'

const UavServicesPage = lazy(() => import('./pages/app/UavServicesPage'))
const MissionDetailPage = lazy(() => import('./pages/app/MissionDetailPage'))
const SerialTimeReviews = lazy(() => import('./pages/app/SerialTimeReviews'))
const SensorDataPage = lazy(() => import('./pages/app/SensorDataPage'))
const ReportsPage = lazy(() => import('./pages/app/ReportsPage'))
const SyncPage = lazy(() => import('./pages/app/SyncPage'))
const SettingsPage = lazy(() => import('./pages/app/SettingsPage'))
const InventoryPage = lazy(() => import('./pages/app/InventoryPage'))

const SiteVisitCalendarPage = lazy(() => import('./pages/app/SiteVisitCalendarPage'))
const InstallationAcceptancePage = lazy(() => import('./pages/app/InstallationAcceptancePage'))
const InstallationReportsAdminPage = lazy(() => import('./pages/app/InstallationAdminPages').then(module => ({ default: module.InstallationReportsAdminPage })))
const InstallationReportAdminDetailPage = lazy(() => import('./pages/app/InstallationAdminPages').then(module => ({ default: module.InstallationReportAdminDetailPage })))
const InstallationAcceptanceAdminListPage = lazy(() => import('./pages/app/InstallationAdminPages').then(module => ({ default: module.InstallationAcceptanceAdminListPage })))
const ZoneExpansionPage = lazy(() => import('./pages/app/ZoneExpansion'))
const RentalSupplementsPage = lazy(() => import('./pages/app/RentalSupplements'))
const RentalContractsPage = lazy(() => import('./pages/app/RentalContractsPage'))
const ElectronicRentalDetailPage = lazy(() => import('./pages/app/ElectronicRentals'))
const RentalContractSettings = lazy(() => import('./pages/app/RentalContractSettings'))
const RentalRetrievalsPage = lazy(() => import('./pages/app/RentalRetrievals'))
const rentalSettingsPermissions = appRoutes.find(({ path }) => path === 'system/company')?.permissions ?? []

const NotificationsPage = lazy(() => import('./pages/app/NotificationsPage'))

const applicationPages = { notifications: <NotificationsPage />, 'uav-services': <UavServicesPage />, 'my-consultations': <OwnerConsultationsPage />, 'my-consultations/new': <NewGardenConsultation />,
  'device-incidents/new': <DeviceIncidentsPage create />, 'device-incidents/:id': <DeviceIncidentsPage />,
  'sensor-data/time-reviews': <SerialTimeReviews />, 'sensor-data/time-reviews/:readingId': <SerialTimeReviews />,
  'service-jobs/:id': <ServiceJobsPage />,
  'my-consultations/:id': <OwnerConsultationDetail />,
  'farms/:farmId/surveys/:consultationId': <FarmSurveyDetailPage />,
  'system/company': <RentalContractSettings />, 'system/contract-terms': <RentalContractSettings />,
  'installation-reports': <InstallationReportsAdminPage />, 'installation-reports/:jobId/:reportId': <InstallationReportAdminDetailPage />,
  'installation-jobs/:jobId/devices/:serialId/placement': <InstallationWorkspacePage devicePlacement />,
  'installation-acceptances': <InstallationAcceptanceAdminListPage />, 'installation-acceptances/:jobId': <InstallationAcceptancePage adminList />,
  'installation-requests/proposals/:proposalId': <PaidInstallationRequestPage />, 'site-visit-calendar': <SiteVisitCalendarPage />, 'crop-seasons': <CropSeasonsPage />, 'crop-support': <CropSupportPage />, 'maintenance-schedules': <MaintenanceSchedulesPage />, 'service-jobs': <ServiceJobsPage />, 'device-incidents': <DeviceIncidentsPage />, 'rental-contracts': <RentalContractsPage />, 'installation-jobs': <InstallationJobsPage />, 'installation-jobs/:jobId': <InstallationJobDetailPage />, 'installation-jobs/:jobId/field-workspace': <InstallationWorkspacePage />, 'inventory/stock-requests': <StockRequestsPage />, 'inventory/stock-requests/:reportId': <StockRequestDetailPage />, 'installation-requests': <InstallationRequestsPage />, 'installation-requests/:requestId': <InstallationRequestDetailPage />, 'installation-requests/dossiers': <LegacyInstallationDossiersPage />, consultations: <ConsultationsPage />, 'consultations/:id': <ConsultationDetailPage />, payments: <PaymentsPage />, 'payments/site-visits/:consultationId/:orderCode': <SiteVisitPaymentPage />, 'payments/rental-deposits/:consultationId/:proposalId': <RentalDepositPaymentPage />, 'consultations/:id/survey/edit': <ConsultationSurveyPage edit />, 'consultations/:id/survey/:reportId': <ConsultationSurveyPage />, dashboard: <DashboardPage />, farms: <FarmsPage />, users: <UsersPage />, 'service-pricing': <ServicePricingPage />, 'site-visit-offices': <SiteVisitOfficesPage />, alerts: <AlertsPage />, inventory: <InventoryPage />, 'inventory/:typeId': <InventoryPage />, settings: <SettingsPage />, sensors: <SensorsPage />, 'sensors/:id': <SensorDetailPage />, devices: <DevicesPage />, missions: <MissionsPage />, 'missions/create': <CreateMissionPage />, 'missions/:id': <MissionDetailPage />, sync: <SyncPage />, 'sensor-data': <SensorDataPage />, 'sensor-data/compare-zones': <SensorDataPage compareOnly />, reports: <ReportsPage /> }

export default function App() {
  return <>
    <RouteScroll />
    <Routes>
      <Route element={<PublicLayout />}>
        <Route path="/" element={<HomePage />} />
        <Route path="/thiet-bi" element={<EquipmentPage />} />
        <Route path="/thiet-bi/:id" element={<EquipmentDetailPage />} />
        <Route path="/tu-van" element={<ConsultationPage />} />
        <Route path="*" element={<NotFoundPage />} />
      </Route>
      <Route path="/quen-mat-khau" element={<PasswordPage key="forgot" mode="forgot" />} />
      <Route path="/payments/payos/return" element={<PayOsReturnPage />} />
      <Route path="/payments/payos/cancel" element={<PayOsReturnPage cancelled />} />
      <Route path="/dat-lai-mat-khau" element={<PasswordPage key="reset" mode="reset" />} />
      <Route path="/doi-mat-khau" element={<ProtectedRoute><PasswordPage key="change" mode="change" /></ProtectedRoute>} />
      <Route path="/dang-nhap" element={<AccountPage key="login" />} />
      <Route path="/dang-ky" element={<Navigate to="/dang-nhap" replace />} />
      <Route path="/app" element={<ProtectedRoute />}>
        <Route element={<OperationsProvider><ManagementProvider><AppShell /></ManagementProvider></OperationsProvider>}>
          <Route index element={<Navigate to="dashboard" replace />} />
          <Route path="system/*" element={<ProtectedRoute permissions={rentalSettingsPermissions}>
            <Suspense fallback={<p role="status">Đang tải dữ liệu...</p>}><RentalContractSettings /></Suspense>
          </ProtectedRoute>} />
          {appRoutes.filter(({ path }) => !path.startsWith('system/')).map(({ path, permissions }) => <Route key={path} path={path} element={
            <ProtectedRoute permissions={permissions}><Suspense fallback={<p role="status">Đang tải dữ liệu...</p>}>{path === 'installation-jobs/:jobId/acceptance'
              ? <InstallationAcceptancePage /> : path.startsWith('rental-supplements')
                ? <RentalSupplementsPage /> : path.startsWith('zone-expansions/')
                  ? <ZoneExpansionPage /> : path.startsWith('crop-conversions')
                  ? <CropConversionsPage /> : path.startsWith('rental-retrievals')
                  ? <RentalRetrievalsPage /> : path.startsWith('rental-contracts/electronic/') || path.startsWith('payments/rental-balances/')
                ? <ElectronicRentalDetailPage /> : applicationPages[path] ?? <NotFoundPage application />}</Suspense></ProtectedRoute>
          } />)}
          <Route path="*" element={<NotFoundPage application />} />
        </Route>
      </Route>
    </Routes>
  </>
}
