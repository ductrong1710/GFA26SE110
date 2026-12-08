import { Link } from 'react-router-dom'
import { useAuth } from '../../context/AuthContext'

export default function AccessDeniedPage() {
  const { activeRole, activeRoleLabel } = useAuth()

  return <section className="app-placeholder app-access-denied" aria-labelledby="access-denied-heading">
    <h1 id="access-denied-heading">Không có quyền truy cập</h1>
    <p>Vai trò hiện tại ({activeRoleLabel}) không được truy cập trang này.</p>
    <p>{activeRole ? <Link className="app-access-denied-link" to="/app/dashboard">Về tổng quan →</Link> : <Link className="app-access-denied-link" to="/dang-nhap">Về đăng nhập →</Link>}</p>
  </section>
}

