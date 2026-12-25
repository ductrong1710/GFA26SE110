import { useEffect, useRef, useState } from 'react'
import { Alert, Button, Card, ConfigProvider, Divider, Flex, Form, Input, Typography } from 'antd'
import { Link, useLocation, useNavigate } from 'react-router-dom'
import Icon from '../../../shared/components/Icon'
import { AccountBrand } from '../components/AuthHomeLink'
import { api } from '../../../shared/api'
import { PASSWORD_MAX_LENGTH, PASSWORD_MIN_LENGTH } from '../utils/passwordPolicy'
import '../styles/password-recovery.css'

const STORAGE_KEY = 'smartfarm-recovery-request'
const COOLDOWN_MS = 60_000
const ACCEPTED = 'Yêu cầu đã được tiếp nhận. Nếu tài khoản đủ điều kiện, hệ thống sẽ gửi mã khôi phục.'
const LEGACY_TOKEN = /^[a-f0-9]{64}$/i
const RECOVERY_CODE = /^[0-9]{6}$/
const theme = {
  token: { colorPrimary: '#176849', colorLink: '#176849', colorText: '#172d23', colorTextSecondary: '#5c7166', fontFamily: 'inherit', borderRadius: 10, controlHeight: 46 },
  components: { Card: { bodyPadding: 32 }, Form: { itemMarginBottom: 17 }, Button: { fontWeight: 600 } },
}

function readRequest() {
  try {
    const value = JSON.parse(sessionStorage.getItem(STORAGE_KEY))
    return typeof value?.email === 'string' && Number.isFinite(value?.readyAt) ? value : null
  } catch {
    return null
  }
}

export function RecoveryLayout({ title, intro, reset, children, change = false }) {
  return <ConfigProvider theme={theme}>
    <main className="recovery-screen auth-entry">
      <header className="recovery-header">
        <AccountBrand showHomeLink={!change} />
      </header>
      <Card className="recovery-card" variant="borderless">
        <Flex vertical align="center" className="recovery-heading">
          <span className="recovery-icon" aria-hidden="true"><Icon name={reset ? 'lock' : 'mail'} size={28} /></span>
          <Typography.Title level={1}>{title}</Typography.Title>
          <Typography.Paragraph type="secondary">{intro}</Typography.Paragraph>
        </Flex>
        {children}
        <Divider />
        <div className="recovery-footer">{change ? <Link to="/app/dashboard">Quay lại tổng quan</Link> : <Link to="/dang-nhap">Quay lại đăng nhập</Link>}</div>
      </Card>
    </main>
  </ConfigProvider>
}

export default function RecoveryPage({ mode }) {
  const reset = mode === 'reset'
  const navigate = useNavigate()
  const location = useLocation()
  const [form] = Form.useForm()
  const [setupToken] = useState(() => reset ? new URLSearchParams(location.hash.slice(1)).get('setup') : null)
  const setup = setupToken !== null
  const setupValid = setup && LEGACY_TOKEN.test(setupToken)
  const [request, setRequest] = useState(() => readRequest() ?? location.state?.recoveryRequest ?? null)
  const [clock, setClock] = useState(Date.now)
  const [pending, setPending] = useState('')
  const [notice, setNotice] = useState('')
  const [error, setError] = useState('')
  const inFlight = useRef(false)
  const wait = Math.max(0, Math.ceil(((request?.readyAt ?? 0) - clock) / 1000))
  const resendLabel = wait > 0 ? `Gửi lại mã (${wait} giây)` : 'Gửi lại mã'
  useEffect(() => {
    if (setup && location.hash) {
      navigate({ pathname: location.pathname, search: location.search, hash: '' }, { replace: true, state: location.state })
    }
  }, [setup, location.hash, location.pathname, location.search, location.state, navigate])
  useEffect(() => {
    if (!request?.readyAt) return
    const timer = setInterval(() => {
      const now = Date.now()
      setClock(now)
      if (now >= request.readyAt) clearInterval(timer)
    }, 250)
    return () => clearInterval(timer)
  }, [request])

  async function send(email, resend = false) {
    if (inFlight.current || (request?.readyAt ?? 0) > Date.now()) return
    inFlight.current = true
    setPending('send')
    setError('')
    setNotice('')
    try {
      await api.request('/api/auth/forgot-password', { method: 'POST', body: { email }, auth: false, toast: false })
      const now = Date.now()
      const next = { email, readyAt: now + COOLDOWN_MS }
      try { sessionStorage.setItem(STORAGE_KEY, JSON.stringify(next)) } catch { /* Keep the current session in memory. */ }
      setClock(now)
      setRequest(next)
      if (resend) setNotice(ACCEPTED)
      else navigate('/dat-lai-mat-khau', { state: { recoveryRequest: next } })
    } catch (cause) {
      setError(cause?.status === 429 ? 'Có quá nhiều yêu cầu. Vui lòng thử lại sau.' : 'Chưa thể tiếp nhận yêu cầu. Vui lòng thử lại.')
    } finally {
      inFlight.current = false
      setPending('')
    }
  }

  function pasteRecoveryCode(event) {
    const pasted = event.clipboardData.getData('text').trim()
    if (RECOVERY_CODE.test(pasted) || LEGACY_TOKEN.test(pasted)) {
      event.preventDefault()
      form.setFieldValue('token', pasted)
    }
  }

  async function submitReset({ email, token, newPassword }) {
    if (inFlight.current) return
    inFlight.current = true
    setPending('reset')
    setError('')
    try {
      const body = { token: setup ? setupToken : token, newPassword }
      if (!setup && RECOVERY_CODE.test(token)) body.email = request?.email ?? email?.trim()
      await api.request('/api/auth/reset-password', { method: 'POST', body, auth: false, toast: false })
      try { sessionStorage.removeItem(STORAGE_KEY) } catch { /* Storage may be unavailable. */ }
      navigate('/dang-nhap', { replace: true, state: { passwordUpdated: true } })
    } catch (cause) {
      if (cause?.status === 400 && setup) setError('Liên kết không hợp lệ, đã hết hạn hoặc đã được sử dụng.')
      else if (cause?.status === 400) form.setFields([{ name: 'token', errors: ['Mã khôi phục không hợp lệ, đã hết hạn hoặc đã được sử dụng.'] }])
      else setError(cause?.status === 429 ? 'Có quá nhiều yêu cầu. Vui lòng thử lại sau.' : 'Chưa thể đặt lại mật khẩu. Vui lòng thử lại.')
    } finally {
      inFlight.current = false
      setPending('')
    }
  }

  return <RecoveryLayout reset={reset} title={setup ? 'Thiết lập mật khẩu' : reset ? 'Đặt lại mật khẩu' : 'Quên mật khẩu'}
    intro={setup ? 'Chọn mật khẩu để bắt đầu sử dụng tài khoản SmartFarm.' : reset ? 'Nhập mã khôi phục trong email và chọn mật khẩu mới. Mã có hiệu lực trong 15 phút.' : 'Nhập email của tài khoản để nhận mã khôi phục mật khẩu.'}>
    {!setup && (notice || (reset && wait > 0 && !error)) && <Alert className="recovery-feedback" type="info" title={notice || ACCEPTED} showIcon />}
    {(error || (setup && !setupValid)) && <Alert className="recovery-feedback" type="error" title={error || 'Liên kết thiết lập mật khẩu không hợp lệ.'} showIcon />}
    {reset ? <>
      <Form form={form} layout="vertical" onFinish={submitReset} disabled={Boolean(pending)} requiredMark validateTrigger="onChange">
        {!setup && !request?.email && <Form.Item name="email" label="Email" normalize={value => value.trim()} rules={[{ required: true, message: 'Vui lòng nhập email.' }, { type: 'email', message: 'Vui lòng nhập email hợp lệ.' }]}>
          <Input name="email" placeholder="ban@email.com" inputMode="email" autoComplete="email" maxLength={255} />
        </Form.Item>}
        {!setup && <Form.Item name="token" label="Mã khôi phục"
          normalize={value => value.replace(/[^0-9]/g, '').slice(0, 6)}
          rules={[{ required: true, message: 'Vui lòng nhập mã khôi phục.' }, { pattern: /^(?:[0-9]{6}|[a-f0-9]{64})$/i, message: 'Mã khôi phục phải gồm đúng 6 chữ số.' }]}>
          <Input name="token" placeholder="Nhập mã trong email" inputMode="numeric" autoComplete="one-time-code"
            autoCapitalize="none" spellCheck={false} maxLength={6} onPaste={pasteRecoveryCode} />
        </Form.Item>}
        <Form.Item name="newPassword" label="Mật khẩu mới" rules={[{ required: true, whitespace: true, message: 'Vui lòng nhập mật khẩu mới.' }, { min: PASSWORD_MIN_LENGTH, max: PASSWORD_MAX_LENGTH, message: 'Mật khẩu mới phải có ít nhất 6 ký tự.' }]}>
          <Input.Password name="newPassword" placeholder="Nhập ít nhất 6 ký tự" autoComplete="new-password" maxLength={PASSWORD_MAX_LENGTH} />
        </Form.Item>
        <Form.Item name="confirm" label="Xác nhận mật khẩu" dependencies={['newPassword']} rules={[{ required: true, message: 'Vui lòng xác nhận mật khẩu.' }, ({ getFieldValue }) => ({
          validator(_, value) { return !value || getFieldValue('newPassword') === value ? Promise.resolve() : Promise.reject(new Error('Hai mật khẩu mới chưa khớp.')) },
        })]}>
          <Input.Password name="confirm" placeholder="Nhập lại mật khẩu mới" autoComplete="new-password" maxLength={PASSWORD_MAX_LENGTH} />
        </Form.Item>
        <Button type="primary" block htmlType="submit" disabled={setup && !setupValid} loading={pending === 'reset'}>{setup ? 'Thiết lập mật khẩu' : 'Đặt lại mật khẩu'}</Button>
      </Form>
      {setup ? <p className="recovery-resend"><Link to="/quen-mat-khau">Quên mật khẩu</Link></p> : <p className="recovery-resend">Chưa nhận được mã?{' '}
        {request ? <Button type="link" htmlType="button" aria-label={resendLabel} aria-busy={pending === 'send'} loading={pending === 'send'} disabled={wait > 0 || Boolean(pending)} onClick={() => send(request.email, true)}>
          {resendLabel}
        </Button> : <Link to="/quen-mat-khau">Gửi lại mã</Link>}
      </p>}
    </> : <>
      <Form layout="vertical" initialValues={{ email: request?.email }} onFinish={({ email }) => send(email.trim())} disabled={Boolean(pending)} requiredMark validateTrigger="onBlur">
        <Form.Item name="email" label="Email" normalize={value => value.trim()} rules={[{ required: true, message: 'Vui lòng nhập email.' }, { type: 'email', message: 'Vui lòng nhập email hợp lệ.' }]}>
          <Input name="email" placeholder="ban@email.com" inputMode="email" autoComplete="email" maxLength={255} />
        </Form.Item>
        <Button type="primary" block htmlType="submit" disabled={wait > 0} loading={pending === 'send'}>Gửi mã khôi phục</Button>
      </Form>
      {wait > 0 && <p className="recovery-resend" role="status">Có thể yêu cầu mã mới sau {wait} giây.</p>}
      <p className="recovery-resend"><Link to="/dat-lai-mat-khau">Tôi đã có mã khôi phục</Link></p>
    </>}
  </RecoveryLayout>
}
