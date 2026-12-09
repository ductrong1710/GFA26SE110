import { Navigate, Outlet, useLocation } from 'react-router-dom'
import { useAuth } from '../providers/AuthContext'
import AccessDeniedPage from '../../features/auth/pages/AccessDeniedPage'

export default function ProtectedRoute({ permissions = [], children }) {
  const { isAuthenticated, activeRole, canAny, restoring } = useAuth()
  const location = useLocation()

  if (restoring) return <p role="status">Đang khôi phục phiên đăng nhập…</p>

  if (!isAuthenticated) return <Navigate to="/dang-nhap" replace state={{ from: location }} />
  if (!activeRole || (permissions.length > 0 && !canAny(permissions))) return <AccessDeniedPage />

  return children ?? <Outlet />
}

