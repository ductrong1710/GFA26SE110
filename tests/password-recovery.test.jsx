import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { afterEach, beforeEach, expect, test, vi } from 'vitest'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import PasswordPage from '../src/features/auth/pages/PasswordPage'
import { api } from '../src/shared/api'
import { AuthContext } from '../src/app/providers/AuthContext'

beforeEach(() => vi.stubGlobal('matchMedia', () => ({ matches: false, addListener() {}, removeListener() {} })))
afterEach(() => { cleanup(); vi.unstubAllGlobals(); vi.restoreAllMocks(); sessionStorage.clear() })
function open(path, logout = vi.fn()) {
  render(<AuthContext.Provider value={{ logout }}><MemoryRouter initialEntries={[path]}><Routes>
    <Route path="/quen-mat-khau" element={<PasswordPage key="forgot" mode="forgot" />} />
    <Route path="/dat-lai-mat-khau" element={<PasswordPage key="reset" mode="reset" />} />
    <Route path="/doi-mat-khau" element={<PasswordPage mode="change" />} />
    <Route path="/dang-nhap" element={<h1>Login</h1>} />
  </Routes></MemoryRouter></AuthContext.Provider>)
}
const fill = (name, value) => fireEvent.change(document.querySelector(`input[name="${name}"]`), { target: { value } })
test('public recovery submits email, accepts an emailed token and preserves password whitespace', async () => {
  const request = vi.spyOn(api, 'request').mockResolvedValue({})
  open('/quen-mat-khau')
  fill('email', 'owner@example.com')
  fireEvent.click(screen.getByRole('button', { name: 'Gửi mã khôi phục' }))
  await screen.findByLabelText('Mã khôi phục')
  expect(screen.getByText(/Yêu cầu đã được tiếp nhận/)).toBeTruthy()
  expect(screen.getByRole('button', { name: /Gửi lại mã \(60 giây\)/ }).disabled).toBe(true)
  expect(screen.queryByRole('link', { name: 'Yêu cầu mã mới' })).toBeNull()
  expect(request).toHaveBeenCalledTimes(1)
  expect(request).toHaveBeenCalledWith('/api/auth/forgot-password', { method: 'POST', auth: false, toast: false, body: { email: 'owner@example.com' } })
  const token = '001234'
  const password = ' new password 123 '
  fill('token', token); fill('newPassword', password); fill('confirm', password)
  fireEvent.click(screen.getByRole('button', { name: 'Đặt lại mật khẩu' }))
  await screen.findByRole('heading', { name: 'Login' })
  expect(request).toHaveBeenCalledWith('/api/auth/reset-password', { method: 'POST', auth: false, toast: false, body: { token, email: 'owner@example.com', newPassword: password } })
})
test('change requires matching confirmation and signs out only after success', async () => {
  const request = vi.spyOn(api, 'request').mockRejectedValueOnce(new Error('Current password is invalid')).mockResolvedValue({})
  const logout = vi.fn()
  open('/doi-mat-khau', logout)
  const currentPassword = screen.getByLabelText('Mật khẩu hiện tại')
  const newPassword = screen.getByLabelText(/Mật khẩu mới \(ít nhất/)
  const confirm = screen.getByLabelText('Nhập lại mật khẩu mới')
  const submit = screen.getByRole('button', { name: 'Đổi mật khẩu' })
  for (const field of [currentPassword, newPassword, confirm]) {
    fireEvent.focus(field)
    fireEvent.blur(field)
    expect(field.getAttribute('aria-invalid')).toBeNull()
  }
  fill('newPassword', 'a')
  fireEvent.blur(newPassword)
  expect(screen.queryAllByRole('alert')).toHaveLength(0)
  fireEvent.click(submit)
  expect(screen.getByText('Vui lòng nhập mật khẩu hiện tại.')).toBeTruthy()
  expect(screen.getByText('Mật khẩu mới phải có ít nhất 6 ký tự.')).toBeTruthy()
  expect(screen.getByText('Vui lòng nhập lại mật khẩu mới.')).toBeTruthy()
  fill('currentPassword', 'wrong'); fill('newPassword', 'new password 123'); fill('confirm', 'different password')
  expect(screen.queryAllByRole('alert')).toHaveLength(0)
  fireEvent.click(submit)
  expect(screen.getByText('Hai mật khẩu mới chưa khớp.')).toBeTruthy()
  expect(request).not.toHaveBeenCalled()
  fill('confirm', 'new password 123')
  fireEvent.click(submit)
  await screen.findByText('Current password is invalid')
  expect(logout).not.toHaveBeenCalled()
  fill('currentPassword', 'correct')
  expect(screen.queryByText('Current password is invalid')).toBeNull()
  fireEvent.click(submit)
  await screen.findByRole('heading', { name: 'Login' })
  expect(logout).toHaveBeenCalledTimes(1)
  expect(request).toHaveBeenLastCalledWith('/api/auth/change-password', { method: 'POST', auth: true, toast: false, body: { currentPassword: 'correct', newPassword: 'new password 123' } })
})

test('resend recovers the stored email, handles failure and starts a new cooldown', async () => {
  const email = 'recovery@example.test'
  const expiredRequest = { email, readyAt: Date.now() - 1 }
  sessionStorage.setItem('smartfarm-recovery-request', JSON.stringify(expiredRequest))
  let failRequest
  const firstAttempt = new Promise((_, reject) => { failRequest = reject })
  const request = vi.spyOn(api, 'request').mockReturnValueOnce(firstAttempt).mockResolvedValue({})
  open('/dat-lai-mat-khau')
  const fields = ['Mã khôi phục', 'Mật khẩu mới', 'Xác nhận mật khẩu'].map(label => screen.getByLabelText(label))
  for (const field of fields) {
    expect(field.getAttribute('aria-invalid')).toBeNull()
    fireEvent.focus(field)
    fireEvent.blur(field)
  }
  fireEvent.click(screen.getByRole('button', { name: 'Gửi lại mã' }))

  const pendingButton = screen.getByRole('button', { name: 'Gửi lại mã' })
  expect(pendingButton.disabled).toBe(true)
  expect(pendingButton.getAttribute('aria-busy')).toBe('true')
  fireEvent.click(pendingButton)
  expect(request).toHaveBeenCalledTimes(1)

  failRequest(new Error('Offline'))
  await screen.findByText('Chưa thể tiếp nhận yêu cầu. Vui lòng thử lại.')
  for (const field of fields) expect(field.getAttribute('aria-invalid')).toBeNull()
  const retryButton = screen.getByRole('button', { name: 'Gửi lại mã' })
  expect(retryButton.disabled).toBe(false)
  expect(retryButton.getAttribute('aria-busy')).toBe('false')
  expect(JSON.parse(sessionStorage.getItem('smartfarm-recovery-request'))).toEqual(expiredRequest)

  fireEvent.click(retryButton)
  const cooldown = await screen.findByRole('button', { name: /60 giây/ })
  expect(cooldown.disabled).toBe(true)
  for (const field of fields) expect(field.getAttribute('aria-invalid')).toBeNull()
  expect(request).toHaveBeenCalledTimes(2)
  expect(request).toHaveBeenLastCalledWith('/api/auth/forgot-password', { method: 'POST', auth: false, toast: false, body: { email } })
  cleanup()
  open('/dat-lai-mat-khau')
  expect(screen.getByRole('button', { name: /Gửi lại mã/ }).disabled).toBe(true)
})

test('reset validates edited fields, reveals all required errors on submit and clears corrected errors', async () => {
  const request = vi.spyOn(api, 'request').mockResolvedValue({})
  open('/dat-lai-mat-khau')
  const codeRequired = 'Vui lòng nhập mã khôi phục.'
  const passwordRequired = 'Vui lòng nhập mật khẩu mới.'
  const confirmationRequired = 'Vui lòng xác nhận mật khẩu.'
  const passwordTooShort = 'Mật khẩu mới phải có ít nhất 6 ký tự.'
  const mismatch = 'Hai mật khẩu mới chưa khớp.'

  fill('newPassword', 'a')
  await screen.findByText(passwordTooShort)
  for (const message of [codeRequired, confirmationRequired]) expect(screen.queryByText(message)).toBeNull()
  fill('newPassword', 'fixture password')
  await waitFor(() => expect(screen.queryByText(passwordTooShort)).toBeNull())
  fill('confirm', 'different password')
  await screen.findByText(mismatch)
  fill('newPassword', 'different password')
  await waitFor(() => expect(screen.queryByText(mismatch)).toBeNull())

  for (const name of ['newPassword', 'confirm']) fill(name, '')
  fireEvent.click(screen.getByRole('button', { name: 'Đặt lại mật khẩu' }))
  for (const message of ['Vui lòng nhập email.', codeRequired, passwordRequired, confirmationRequired]) {
    await screen.findByText(message)
  }
  expect(request).not.toHaveBeenCalled()
  fill('token', '012345')
  await waitFor(() => expect(screen.queryByText(codeRequired)).toBeNull())
  expect(screen.getByText(passwordRequired)).toBeTruthy()
})

test('direct reset access allows code entry and returns to email entry for resend', () => {
  open('/dat-lai-mat-khau')
  expect(screen.getByLabelText('Email')).toBeTruthy()
  expect(screen.getByLabelText('Mã khôi phục').getAttribute('inputmode')).toBe('numeric')
  expect(screen.getByRole('link', { name: 'Gửi lại mã' }).getAttribute('href')).toBe('/quen-mat-khau')
})

test('a pasted legacy recovery code still submits intact during its original lifetime', async () => {
  const request = vi.spyOn(api, 'request').mockResolvedValue({})
  open('/dat-lai-mat-khau')
  const token = 'ABCDEF12'.repeat(8)
  fill('email', 'owner@example.test')
  fireEvent.paste(screen.getByLabelText('Mã khôi phục'), { clipboardData: { getData: () => token } })
  fill('newPassword', 'fixture password'); fill('confirm', 'fixture password')
  fireEvent.click(screen.getByRole('button', { name: 'Đặt lại mật khẩu' }))
  await screen.findByRole('heading', { name: 'Login' })
  expect(request).toHaveBeenCalledWith('/api/auth/reset-password', { method: 'POST', auth: false, toast: false,
    body: { token, newPassword: 'fixture password' } })
})
