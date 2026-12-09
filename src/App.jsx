import PasswordPage from './features/auth/pages/PasswordPage'
import PayOsReturnPage from './features/payments/pages/PayOsReturnPage'
import { Suspense } from 'react'
import { Navigate, Route, Routes } from 'react-router-dom'
import HomePage from './features/public/pages/HomePage'
import EquipmentPage from './features/public/pages/EquipmentPage'
import EquipmentDetailPage from './features/public/pages/EquipmentDetailPage'
import AccountPage from './features/auth/pages/AccountPage'
import ConsultationPage from './features/public/pages/ConsultationPage'
import ProtectedRoute from './app/routes/ProtectedRoute'
import RouteScroll from './app/routes/RouteScroll'
import PublicLayout from './app/layouts/PublicLayout'
import AppShell from './app/layouts/AppShell'
import { ManagementProvider } from './app/providers/ManagementProvider'
import { OperationsProvider } from './app/providers/OperationsProvider'
import NotFoundPage from './features/public/pages/NotFoundPage'
import { appRoutes } from './app/routes/appRoutes'
import { applicationPage, RentalContractSettings } from './app/routes/applicationPages'
import './App.css'

const rentalSettingsPermissions = appRoutes.find(({ path }) => path === 'system/company')?.permissions ?? []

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
            <ProtectedRoute permissions={permissions}><Suspense fallback={<p role="status">Đang tải dữ liệu...</p>}>{applicationPage(path)}</Suspense></ProtectedRoute>
          } />)}
          <Route path="*" element={<NotFoundPage application />} />
        </Route>
      </Route>
    </Routes>
  </>
}
