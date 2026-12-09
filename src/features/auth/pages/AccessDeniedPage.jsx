import { Link } from 'react-router-dom'
import { useAuth } from '../../../app/providers/AuthContext'
import { PageTitle } from '../../../shared/ui'

export default function AccessDeniedPage() {
  const { activeRole, activeRoleLabel } = useAuth()

  return <section className="app-placeholder app-access-denied" aria-labelledby="access-denied-heading">
    <PageTitle id="access-denied-heading">Bạn không có quyền truy cập</PageTitle>
    <p>Vai trò hiện tại ({activeRoleLabel}) chưa được cấp quyền xem trang này.</p>
    <p>{activeRole ? <Link className="app-access-denied-link" to="/app/dashboard">Về trang tổng quan →</Link> : <Link className="app-access-denied-link" to="/dang-nhap">Về trang đăng nhập →</Link>}</p>
  </section>
}

