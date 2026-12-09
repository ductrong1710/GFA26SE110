import { useState } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import PasswordField from '../components/PasswordField'
import RecoveryPage from './RecoveryPage'
import { PASSWORD_MAX_LENGTH, PASSWORD_MIN_LENGTH } from '../utils/passwordPolicy'
import { useAuth } from '../../../app/providers/AuthContext'
import { api } from '../../../shared/api'

function ChangePasswordPage() {
  const { logout } = useAuth()
  const navigate = useNavigate()
  const [pending, setPending] = useState(false)
  const [error, setError] = useState('')
  const [fieldErrors, setFieldErrors] = useState({})

  function clearErrors({ target: { name } }) {
    setError('')
    setFieldErrors(previous => {
      if (name === 'newPassword' && (previous.newPassword || previous.confirm)) {
        return { ...previous, newPassword: undefined, confirm: undefined }
      }
      return previous[name] ? { ...previous, [name]: undefined } : previous
    })
  }

  async function submit(event) {
    event.preventDefault()
    if (pending) return
    const data = new FormData(event.currentTarget)
    const currentPassword = data.get('currentPassword')
    const newPassword = data.get('newPassword')
    const confirm = data.get('confirm')
    setError('')
    const errors = {}
    if (!currentPassword) errors.currentPassword = 'Vui lòng nhập mật khẩu hiện tại.'
    else if (currentPassword.length > PASSWORD_MAX_LENGTH) errors.currentPassword = `Mật khẩu hiện tại không được vượt quá ${PASSWORD_MAX_LENGTH} ký tự.`
    if (!newPassword.trim() || newPassword.length < PASSWORD_MIN_LENGTH) {
      errors.newPassword = `Mật khẩu mới phải có ít nhất ${PASSWORD_MIN_LENGTH} ký tự.`
    } else if (newPassword.length > PASSWORD_MAX_LENGTH) {
      errors.newPassword = `Mật khẩu mới không được vượt quá ${PASSWORD_MAX_LENGTH} ký tự.`
    }
    if (!confirm) errors.confirm = 'Vui lòng nhập lại mật khẩu mới.'
    else if (newPassword !== confirm) errors.confirm = 'Hai mật khẩu mới chưa khớp.'
    setFieldErrors(errors)
    if (Object.keys(errors).length) return

    setPending(true)
    try {
      const body = { currentPassword, newPassword }
      await api.request('/api/auth/change-password', { method: 'POST', body, auth: true, toast: false })
      await logout()
      navigate('/dang-nhap', { replace: true, state: { passwordUpdated: true } })
    } catch (cause) { setError(cause.message) }
    finally { setPending(false) }
  }

  const fieldError = name => fieldErrors[name] && <span className="account-message account-message--error" id={`recovery-${name}-error`} role="alert">{fieldErrors[name]}</span>
  const fieldProps = name => ({ 'aria-invalid': fieldErrors[name] ? true : undefined, 'aria-describedby': fieldErrors[name] ? `recovery-${name}-error` : undefined })
  return <main className="account-screen"><section className="account-form-panel">
    <section className="account-form-content account-login-form">
      <h1>Đổi mật khẩu</h1>
      <form noValidate onChange={clearErrors} onSubmit={submit}>
        <label>Mật khẩu hiện tại<PasswordField name="currentPassword" autoComplete="current-password" required maxLength={PASSWORD_MAX_LENGTH} {...fieldProps('currentPassword')} />{fieldError('currentPassword')}</label>
        <label>Mật khẩu mới (ít nhất {PASSWORD_MIN_LENGTH} ký tự)<PasswordField name="newPassword" autoComplete="new-password" required minLength={PASSWORD_MIN_LENGTH} maxLength={PASSWORD_MAX_LENGTH} {...fieldProps('newPassword')} />{fieldError('newPassword')}</label>
        <label>Nhập lại mật khẩu mới<PasswordField name="confirm" autoComplete="new-password" required minLength={PASSWORD_MIN_LENGTH} maxLength={PASSWORD_MAX_LENGTH} {...fieldProps('confirm')} />{fieldError('confirm')}</label>
        {error && <p className="account-message account-message--error" role="alert">{error}</p>}
        <button className="account-submit" type="submit" disabled={pending}>{pending ? 'Đang xử lý…' : 'Đổi mật khẩu'}</button>
      </form>
      <Link className="account-forgot" to="/app/dashboard">Quay lại tổng quan</Link>
    </section>
  </section></main>
}

export default function PasswordPage({ mode }) {
  return mode === 'change' ? <ChangePasswordPage /> : <RecoveryPage mode={mode} />
}
