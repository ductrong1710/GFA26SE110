import { useState } from 'react'
import { Link, useLocation, useNavigate } from 'react-router-dom'
import PasswordField from '../components/PasswordField'
import AccountLayout from '../components/AccountLayout'
import { useAuth } from '../../../app/providers/AuthContext'

export default function AccountPage() {
  const navigate = useNavigate()
  const location = useLocation()
  const { login } = useAuth()
  const [loginError, setLoginError] = useState('')
  const [pending, setPending] = useState(false)

  const handleLogin = async (event) => {
    event.preventDefault()
    setLoginError('')
    const data = new FormData(event.currentTarget)
    setPending(true)
    try {
      await login(data.get('email'), data.get('password'))
    } catch (error) {
      setLoginError(error.message)
      return
    } finally { setPending(false) }

    // DEMO ONLY: the account resolves activeRole; all roles share this dashboard URL.
    navigate('/app/dashboard', { replace: true })
  }

  return <AccountLayout>
        <section className="account-form-content account-login-form">
          <h1>Chào mừng trở lại</h1>
          <p className="account-intro">Đăng nhập để quản lý cảm biến, thiết bị thuê và dữ liệu nông trại.</p>
          {location.state?.passwordUpdated && <p role="status">Mật khẩu đã được cập nhật. Vui lòng đăng nhập lại.</p>}
          <form onSubmit={handleLogin}>
            <label>Email<input required name="email" type="email" autoComplete="email" placeholder="ban@email.com" /></label>
            <label>Mật khẩu<PasswordField required name="password" autoComplete="current-password" placeholder="Nhập mật khẩu" /></label>
            <Link className="account-forgot" to="/quen-mat-khau">Quên mật khẩu?</Link>
            {loginError && <p className="account-message account-message--error" role="alert">{loginError}</p>}
            <button className="account-submit" type="submit" disabled={pending}>{pending ? 'Đang đăng nhập…' : 'Đăng nhập'}</button>
          </form>
        </section>
  </AccountLayout>
}
