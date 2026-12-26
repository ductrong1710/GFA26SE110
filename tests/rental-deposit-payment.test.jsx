import { afterEach, beforeAll, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { MemoryRouter, Routes, Route } from 'react-router-dom'
import RentalDepositPaymentPage from '../src/features/payments/pages/RentalDepositPaymentPage'
import { api } from '../src/shared/api'

vi.mock('../src/app/providers/AuthContext', () => ({
  useAuth: () => ({ activeRole: 'FarmAdministrator', canAny: () => true }),
}))

beforeAll(() => {
  HTMLDialogElement.prototype.showModal = function () { this.setAttribute('open', '') }
  HTMLDialogElement.prototype.close = function () { this.removeAttribute('open') }
})
afterEach(() => { cleanup(); vi.restoreAllMocks() })

function fixture(paymentStatus, status = 'WAITING_DEPOSIT', post = async () => undefined, details = {}) {
  const path = '/api/consultations/42'
  const payment = path + '/proposals/7/deposit-payment'
  const waiting = status === 'WAITING_CUSTOMER_RESPONSE'
  const closed = status === 'CANCELLED'
  const holdStatus = waiting || closed || status === 'SUPERSEDED' ? 'Released' : status === 'DEPOSIT_CONFIRMED' ? 'Confirmed' : 'Temporary'
  const expiresAt = new Date(Date.now() + 3600000).toISOString()
  const request = vi.spyOn(api, 'request').mockImplementation(async (url, options) => {
    if (options?.method === 'POST') return post(url, options)
    if (url === path) return { id: 42, customerName: 'Khách thử', status: closed ? 'CANCELLED' : 'IN_PROGRESS', history: closed ?
      [{ action: 'RENTAL_CANCELLED', actorName: 'Admin thử', notes: 'Hủy phương án thuê #7: Khách dừng' }] : [] }
    if (url === path + '/proposals/7') return { id: 7, status, sourceReportId: 1, zones: [] }
    if (url === payment + '/details') return {
      depositOverview: { paymentStatus },
      currentHoldId: holdStatus === 'Released' ? null : 2,
      currentCheckout: paymentStatus === 'PENDING' ? { orderCode: 22, checkoutUrl: 'https://payos.invalid/current', expiresAt } : null,
      holds: [{ id: 2, status: holdStatus, lines: [] }, { id: 1, status: 'Released', lines: [] }],
      transactions: [{ orderCode: 22, holdId: 2, status: paymentStatus, expiresAt }, { orderCode: 11, holdId: 1, status: 'EXPIRED' }],
      ...details,
    }
    throw new Error('Unexpected request: ' + url)
  })
  render(<MemoryRouter initialEntries={['/app/payments/rental-deposits/42/7']}><Routes>
    <Route path="/app/payments/rental-deposits/:consultationId/:proposalId" element={<RentalDepositPaymentPage />} />
  </Routes></MemoryRouter>)
  return request
}

it('waits for a deliberate click before issuing the deposit order', async () => {
  const post = vi.fn(async () => ({ checkoutUrl: 'https://example.test/pay' }))
  fixture('NOT_CREATED', 'WAITING_DEPOSIT', post, { manualCheckoutOnly: true, transactions: [] })
  const button = await screen.findByRole('button', { name: 'Thanh toán đặt cọc qua PayOS' })
  expect(post).not.toHaveBeenCalled()
  fireEvent.click(button)
  await waitFor(() => expect(post).toHaveBeenCalledTimes(1))
  expect(post).toHaveBeenCalledWith('/api/consultations/42/proposals/7/deposit-payment', expect.objectContaining({ retry: false }))
})

it.each([
  ['SUCCEEDED', 'DEPOSIT_CONFIRMED', 'success'],
  ['PENDING', 'WAITING_DEPOSIT', 'warning'],
  ['EXPIRED', 'WAITING_CUSTOMER_RESPONSE', 'danger'],
  ['CANCELLED', 'CANCELLED', undefined],
])('uses the payment color for %s on the deposit detail', async (payment, plan, expected) => {
  fixture(payment, plan)
  const field = (await screen.findByText('Trạng thái thanh toán')).nextElementSibling
  expect(field.querySelector('.app-ui-status-badge').dataset.payment).toBe(expected)
})

it('retries the existing endpoint once after a known link failure without exposing any link', async () => {
  let resolve
  const request = fixture('FAILED', 'WAITING_DEPOSIT', () => new Promise(done => { resolve = done }))
  const retry = await screen.findByRole('button', { name: 'Thử tạo lại liên kết' })
  expect(screen.queryByRole('link', { name: 'Mở liên kết thanh toán' })).toBeNull()
  fireEvent.click(retry)
  fireEvent.click(retry)
  expect(request.mock.calls.filter(([, options]) => options?.method === 'POST')).toHaveLength(1)
  await waitFor(() => expect(retry.disabled).toBe(true))
  resolve({ checkoutUrl: 'https://payos.invalid/new' })
  expect(await screen.findByText('Đã có liên kết thanh toán.')).toBeTruthy()
})

it.each(['SUCCEEDED', 'RECONCILIATION_REQUIRED', 'ERROR'])('reconciles through the current order and handles %s', async status => {
  const request = fixture('RECONCILIATION_REQUIRED', 'WAITING_DEPOSIT', async () => {
    if (status === 'ERROR') throw new Error('PayOS chưa phản hồi')
    return { status }
  })
  fireEvent.click(await screen.findByRole('button', { name: 'Kiểm tra thanh toán với PayOS' }))
  expect(request).toHaveBeenCalledWith('/api/payments/payos/22/reconcile', expect.objectContaining({ method: 'POST', retry: false }))
  const text = status === 'ERROR' ? 'PayOS chưa phản hồi' : status === 'SUCCEEDED' ? 'Đã thanh toán' : 'Cần đối soát'
  expect(await screen.findByText(text, { selector: 'p' })).toBeTruthy()
  expect(screen.queryByRole('button', { name: 'Hủy phương án thuê' })).toBeNull()
  expect(screen.queryByRole('button', { name: 'Thử tạo lại liên kết' })).toBeNull()
})

it.each(['LINK', 'STOCK', 'ACCEPTED'])('resumes with %s and displays the verified result', async result => {
  const request = fixture('EXPIRED', 'WAITING_CUSTOMER_RESPONSE', async () => {
    if (result === 'STOCK') throw new Error('Kho không đủ DHT11 (SKU D1): cần 2, khả dụng 1, thiếu 1.')
    return result === 'LINK' ? { checkoutUrl: 'https://payos.invalid/new' } : { linkCreated: false }
  })
  fireEvent.click(await screen.findByRole('button', { name: 'Cấp lại liên kết đặt cọc' }))
  fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Xác nhận tiếp tục' }))
  expect(request).toHaveBeenCalledWith('/api/consultations/42/proposals/7/resume-rental', expect.objectContaining({ method: 'POST', retry: false }))
  const text = result === 'LINK' ? 'Đã có liên kết thanh toán.' : result === 'STOCK'
    ? 'Kho không đủ DHT11 (SKU D1): cần 2, khả dụng 1, thiếu 1.'
    : /Đã giữ lại thiết bị/
  expect(await screen.findByText(text)).toBeTruthy()
})

it.each([true, false])('validates cancellation and preserves a rejected request (error: %s)', async fails => {
  const request = fixture('PENDING', 'WAITING_DEPOSIT', async () => {
    if (fails) throw new Error('Giao dịch đã thanh toán')
  })
  fireEvent.click(await screen.findByRole('button', { name: 'Hủy phương án thuê' }))
  const dialog = within(screen.getByRole('dialog'))
  const reason = dialog.getByLabelText('Lý do hủy')
  const confirm = dialog.getByRole('button', { name: 'Xác nhận hủy' })
  expect(reason.maxLength).toBe(1000)
  expect(confirm.disabled).toBe(true)
  fireEvent.change(reason, { target: { value: 'Khách dừng' } })
  expect(confirm.disabled).toBe(true)
  fireEvent.click(dialog.getByRole('checkbox'))
  fireEvent.click(confirm)
  expect(request).toHaveBeenCalledWith('/api/consultations/42/proposals/7/cancel-rental', expect.objectContaining({
    body: { customerDeclined: true, reason: 'Khách dừng' }, retry: false,
  }))
  expect(await screen.findByText(fails ? 'Giao dịch đã thanh toán' : 'Đã hủy phương án thuê.')).toBeTruthy()
  if (fails) expect(reason.value).toBe('Khách dừng')
})

it.each([['SUCCEEDED', 'DEPOSIT_CONFIRMED'], ['CANCELLED', 'CANCELLED']])('keeps %s read only', async (payment, status) => {
  fixture(payment, status)
  await screen.findByRole('heading', { name: 'Giữ kho' })
  expect(screen.queryByRole('button', { name: 'Hủy phương án thuê' })).toBeNull()
  expect(screen.queryByRole('button', { name: 'Cấp lại liên kết đặt cọc' })).toBeNull()
  expect(screen.queryByRole('link', { name: 'Mở liên kết thanh toán' })).toBeNull()
  if (payment === 'CANCELLED') expect(screen.getByText('Admin thử')).toBeTruthy()
})
it('copies the current link with the browser clipboard', async () => {
  const original = Object.getOwnPropertyDescriptor(navigator, 'clipboard')
  const writeText = vi.fn(async () => {})
  Object.defineProperty(navigator, 'clipboard', { configurable: true, value: { writeText } })
  try {
    fixture('PENDING')
    fireEvent.click(await screen.findByRole('button', { name: 'Sao chép liên kết' }))
    expect(writeText).toHaveBeenCalledWith('https://payos.invalid/current')
    expect(await screen.findByText('Đã sao chép liên kết.')).toBeTruthy()
  } finally {
    if (original) Object.defineProperty(navigator, 'clipboard', original)
    else delete navigator.clipboard
  }
})

it('shows loading, isolates read errors and lets Admin retry the read', async () => {
  let reject
  const request = vi.spyOn(api, 'request').mockImplementationOnce(() => new Promise((_, fail) => { reject = fail }))
    .mockRejectedValue(new Error('Không tải được dữ liệu'))
  render(<MemoryRouter initialEntries={['/app/payments/rental-deposits/42/7']}><Routes>
    <Route path="/app/payments/rental-deposits/:consultationId/:proposalId" element={<RentalDepositPaymentPage />} />
  </Routes></MemoryRouter>)
  expect(screen.getByRole('status').textContent).toBe('Đang tải dữ liệu...')
  reject(new Error('Không tải được dữ liệu'))
  fireEvent.click(within(await screen.findByRole('alert')).getByRole('button', { name: 'Thử lại' }))
  await waitFor(() => expect(request).toHaveBeenCalledTimes(2))
  expect(request.mock.calls.every(([, options]) => !options.method)).toBe(true)
})
it('validates the adjustment request and retains entered content when PayOS is uncertain', async () => {
  let reject
  const request = fixture('PENDING', 'WAITING_DEPOSIT', () => new Promise((_, fail) => { reject = fail }),
    { canRequestAdjustment: true })
  fireEvent.click(await screen.findByRole('button', { name: 'Điều chỉnh phương án thuê' }))
  const dialog = within(screen.getByRole('dialog'))
  const confirm = dialog.getByRole('button', { name: 'Xác nhận điều chỉnh' })
  expect(confirm.disabled).toBe(true)
  const text = dialog.getByLabelText('Nội dung yêu cầu điều chỉnh')
  fireEvent.change(text, { target: { value: 'Đổi thời hạn thuê' } })
  expect(confirm.disabled).toBe(true)
  fireEvent.click(dialog.getByRole('checkbox'))
  fireEvent.click(confirm)
  fireEvent.click(confirm)
  expect(request.mock.calls.filter(([, options]) => options?.method === 'POST')).toHaveLength(1)
  expect(request).toHaveBeenCalledWith('/api/consultations/42/proposals/7/request-adjustment',
    expect.objectContaining({ method: 'POST', retry: false, body: { reason: 'Đổi thời hạn thuê', customerConfirmed: true } }))
  reject(new Error('Chưa thể xác minh với PayOS'))
  expect(await dialog.findByText('Chưa thể xác minh với PayOS')).toBeTruthy()
  expect(text.value).toBe('Đổi thời hạn thuê')
})

it('shows the adjustment request and keeps the superseded checkout read-only except reconciliation', async () => {
  fixture('CANCELLED', 'SUPERSEDED', async () => undefined, { adjustment: {
    sourceProposalId: 7, status: 'WAITING_RETURN', reason: 'Đổi thời hạn thuê', adminName: 'Admin thử',
  } })
  expect(await screen.findByText('Chờ kỹ sư hoàn thành chuyến về')).toBeTruthy()
  expect(screen.getByText('Đã được thay thế')).toBeTruthy()
  expect(screen.getByText('Liên kết thanh toán không còn hiệu lực')).toBeTruthy()
  expect(screen.getByText('Đã giải phóng kho', { exact: true })).toBeTruthy()
  expect(screen.queryByRole('button', { name: 'Điều chỉnh phương án thuê' })).toBeNull()
  expect(screen.queryByRole('button', { name: 'Thử tạo lại liên kết' })).toBeNull()
  expect(screen.queryByRole('button', { name: 'Hủy phương án thuê' })).toBeNull()
  expect(screen.getByRole('button', { name: 'Gửi email thanh toán' }).disabled).toBe(true)
  expect(screen.getByRole('button', { name: 'Kiểm tra thanh toán với PayOS' })).toBeTruthy()
})
it('keeps the old fee visible for reconciliation and blocks another checkout', async () => {
  const request = fixture('FAILED', 'WAITING_DEPOSIT', undefined, {
    depositOverview: { paymentStatus: 'FAILED', rentalVnd: 165000, cropFlexFeeVnd: 16500 },
    canRequestAdjustment: true,
  })
  expect(await screen.findByText(/Phương án cũ có phí CropFlex/)).toBeTruthy()
  expect(screen.getByText('Phí CropFlex', { exact: true })).toBeTruthy()
  expect(screen.getByRole('button', { name: 'Điều chỉnh phương án thuê' })).toBeTruthy()
  expect(screen.queryByRole('button', { name: 'Thử tạo lại liên kết' })).toBeNull()
  expect(request.mock.calls.every(([, options]) => options?.method !== 'POST')).toBe(true)
})
