import { useState } from 'react'
import { Alert, Button } from 'antd'
import { useNavigate } from 'react-router-dom'
import PasswordField from '../components/PasswordField'
import RecoveryPage, { RecoveryLayout } from './RecoveryPage'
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

  function field(name, label, placeholder) {
    const message = fieldErrors[name]
    const current = name === 'currentPassword'
    return <div className="change-password-field">
      <label htmlFor={name}>{label}</label>
      <PasswordField id={name} name={name} placeholder={placeholder} required
        autoComplete={current ? 'current-password' : 'new-password'}
        minLength={current ? undefined : PASSWORD_MIN_LENGTH} maxLength={PASSWORD_MAX_LENGTH}
        aria-invalid={message ? true : undefined} aria-describedby={message ? `${name}-error` : undefined} />
      {message && <span id={`${name}-error`} role="alert">{message}</span>}
    </div>
  }

  return <RecoveryLayout reset change title="Đổi mật khẩu"
    intro="Sau khi đổi mật khẩu, bạn cần đăng nhập lại.">
    <form className="change-password-form" noValidate onChange={clearErrors} onSubmit={submit}>
      {field('currentPassword', 'Mật khẩu hiện tại', 'Nhập mật khẩu hiện tại')}
      {field('newPassword', `Mật khẩu mới (ít nhất ${PASSWORD_MIN_LENGTH} ký tự)`, 'Nhập mật khẩu mới')}
      {field('confirm', 'Nhập lại mật khẩu mới', 'Xác nhận mật khẩu mới')}
      {error && <Alert type="error" title={error} showIcon />}
      <Button type="primary" htmlType="submit" block disabled={pending} loading={pending}>
        {pending ? 'Đang xử lý…' : 'Đổi mật khẩu'}
      </Button>
    </form>
  </RecoveryLayout>
}

export default function PasswordPage({ mode }) {
  return mode === 'change' ? <ChangePasswordPage /> : <RecoveryPage mode={mode} />
}
