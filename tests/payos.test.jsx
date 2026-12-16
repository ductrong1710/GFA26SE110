import { useState } from 'react'
import { afterEach, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import SiteVisitPanel from '../src/features/consultations/components/SiteVisitPanel'
import { api } from '../src/shared/api'

afterEach(() => { cleanup(); vi.useRealTimers(); vi.restoreAllMocks(); vi.unstubAllGlobals() })
const visit = { revision: 2, channel: 'ON_SITE', payOsEnabled: true,
  current: { revision: 2, channel: 'ON_SITE', reviewStatus: 'APPROVED', paymentStatus: 'UNPAID', amountVnd: 100000 } }
const checkout = { orderCode: 987654321, paymentLinkId: 'link-1', checkoutUrl: 'https://pay.payos.vn/web/abc', qrCode: '000201010212', status: 'PENDING', expiresAt: '2030-01-01T12:00:00Z' }
const expiredVisit = { ...visit, current: { ...visit.current, proposedAt: '2020-01-01T12:00:00Z' } }

it.each([
  ['08:30', /10:30:00.*26\/11\/2026/],
  ['10:30', /11:22:00.*26\/11\/2026/],
  ['11:30', null],
])('shows the capped same-day link preview at %s', (time, expected) => {
  vi.setSystemTime(new Date('2026-11-26T' + time + ':00+07:00'))
  const data = { ...visit, current: {
    ...visit.current, proposedAt: '2026-11-26T07:00:00Z', workStartAt: '2026-11-26T04:52:00Z',
    amountVnd: 398000, paymentDeadlineAt: '2026-11-26T04:22:00Z', paymentLinkValidityMinutes: 120,
  } }
  render(<SiteVisitPanel consultationId={8} visit={data} admin />)
  const button = screen.queryByRole('button', { name: 'Tạo liên kết thanh toán PayOS' })
  if (expected) {
    expect(button.disabled).toBe(false)
    expect(screen.getByText('Liên kết dự kiến hết hạn').nextElementSibling.textContent).toMatch(expected)
  } else {
    expect(button).toBeNull()
    expect(screen.getByRole('button', { name: 'Yêu cầu kỹ sư hẹn lại' })).toBeTruthy()
  }
})

it('offers rescheduling after the Vietnam payment date even before the visit', () => {
  const data = { ...visit, current: {
    ...visit.current, proposedAt: '2099-01-01T12:00:00Z', paymentDeadlineDate: '2020-01-01',
  } }
  render(<SiteVisitPanel consultationId={8} visit={data} admin onSaved={vi.fn()} />)
  expect(screen.queryByRole('button', { name: 'Tạo liên kết thanh toán PayOS' })).toBeNull()
  expect(screen.getByRole('button', { name: 'Yêu cầu kỹ sư hẹn lại' })).toBeTruthy()
  expect(screen.getByText(/Hạn thanh toán đến hết ngày 01\/01\/2020/)).toBeTruthy()
})

it('offers rescheduling instead of checkout when the appointment has passed', async () => {
  const request = vi.spyOn(api, 'request').mockResolvedValue(expiredVisit)
  render(<SiteVisitPanel consultationId={8} visit={expiredVisit} admin onSaved={vi.fn()} />)
  expect(screen.queryByRole('button', { name: 'Tạo liên kết thanh toán PayOS' })).toBeNull()
  expect(screen.getByText(/Giờ hẹn dự kiến đã qua/)).toBeTruthy()
  fireEvent.click(screen.getByRole('button', { name: 'Yêu cầu kỹ sư hẹn lại' }))
  await waitFor(() => expect(request).toHaveBeenCalledWith('/api/consultations/8/site-visit/review', {
    method: 'POST', body: { decision: 'REQUEST_RESCHEDULE', expectedRevision: 2 }, retry: false,
  }))
})

it('sends the new appointment and preparation without changing the route when the engineer reschedules', async () => {
  const data = { ...expiredVisit, current: { ...expiredVisit.current, reviewStatus: 'RESCHEDULE_REQUESTED', drivingDurationSeconds: 10800 } }
  const request = vi.spyOn(api, 'request').mockResolvedValue(data)
  render(<SiteVisitPanel consultationId={8} visit={data} editable onSaved={vi.fn()} />)
  fireEvent.change(screen.getByLabelText(/Ngày giờ tư vấn tại vườn dự kiến/), { target: { value: '2035-01-02T08:00' } })
  fireEvent.change(screen.getByLabelText('Thời gian chuẩn bị và dự phòng (giờ)'), { target: { value: '5.5' } })
  fireEvent.click(screen.getByRole('button', { name: 'Gửi giờ hẹn mới để duyệt' }))
  await waitFor(() => expect(request).toHaveBeenCalledWith('/api/consultations/8/site-visit/proposals', {
    method: 'POST', body: { proposedAt: '2035-01-02T01:00:00.000Z', preparationHours: 5.5, expectedRevision: 2 }, retry: false,
  }))
})

it('creates and copies a PayOS link without marking the payment confirmed', async () => {
  const request = vi.spyOn(api, 'request').mockImplementation(async path => path.endsWith('/checkout') ? checkout :
    { ...visit, current: { ...visit.current, payOs: checkout } })
  const writeText = vi.fn().mockResolvedValue()
  vi.stubGlobal('navigator', { clipboard: { writeText } })
  function AdminCheckout() {
    const [data, setData] = useState(visit)
    return <SiteVisitPanel consultationId={8} visit={data} admin onSaved={setData} />
  }
  render(<AdminCheckout />)
  fireEvent.click(screen.getByRole('button', { name: 'Tạo liên kết thanh toán PayOS' }))
  await screen.findByDisplayValue(checkout.checkoutUrl)
  expect(screen.getByText(/Chờ thanh toán/)).toBeTruthy()
  expect(screen.getByText('Số tiền: 100.000 đ')).toBeTruthy()
  expect(screen.getByText('Mã QR thanh toán PayOS')).toBeTruthy()
  expect(request).toHaveBeenCalledWith('/api/consultations/8/site-visit/payments/payos/checkout', expect.objectContaining({ method: 'POST', body: { expectedRevision: 2 }, retry: false }))
  expect(screen.getByText('Chưa thanh toán')).toBeTruthy()
  fireEvent.click(screen.getByRole('button', { name: 'Sao chép liên kết' }))
  await waitFor(() => expect(writeText).toHaveBeenCalledWith(checkout.checkoutUrl))
  expect(request).toHaveBeenNthCalledWith(2, '/api/consultations/8/site-visit')
})

it.each(['CREATING', 'PENDING', 'RECONCILIATION_REQUIRED'])('blocks manual confirmation during %s', async status => {
  const request = vi.spyOn(api, 'request').mockResolvedValue({ status })
  render(<SiteVisitPanel consultationId={8} visit={{ ...visit, current: { ...visit.current, payOs: { ...checkout, status } } }} admin onSaved={vi.fn()} />)
  expect(screen.getByRole('button', { name: 'Tạo liên kết thanh toán PayOS' }).disabled).toBe(true)
  expect(screen.getByLabelText('Số tiền thực nhận (VND)').closest('fieldset').disabled).toBe(true)
  fireEvent.click(screen.getByRole('button', { name: 'Kiểm tra thanh toán với PayOS' }))
  expect(request).toHaveBeenCalledWith('/api/payments/payos/987654321/reconcile', expect.objectContaining({ method: 'POST', retry: false }))
  await waitFor(() => expect(screen.queryByRole('button', { name: 'Đang kiểm tra...' })).toBeNull())
})

it('allows assigned staff to view and copy the PayOS checkout link', () => {
  render(<SiteVisitPanel consultationId={8} visit={{ ...visit, current: { ...visit.current, payOs: checkout } }} editable />)
  expect(screen.getByLabelText('Liên kết thanh toán PayOS').value).toBe(checkout.checkoutUrl)
  expect(screen.queryByRole('button', { name: 'Tạo liên kết thanh toán PayOS' })).toBeNull()
  expect(screen.queryByRole('button', { name: 'Kiểm tra thanh toán với PayOS' })).toBeNull()
})

it('retains manual receipt flow after a failed PayOS order', () => {
  render(<SiteVisitPanel consultationId={8} visit={{ ...visit, current: { ...visit.current, payOs: { ...checkout, status: 'FAILED' } } }} admin />)
  expect(screen.getByLabelText('Số tiền thực nhận (VND)').closest('fieldset').disabled).toBe(false)
})

it('does not expose checkout controls to non-admin staff', () => {
  render(<SiteVisitPanel consultationId={8} visit={visit} />)
  expect(screen.queryByRole('button', { name: 'Tạo liên kết thanh toán PayOS' })).toBeNull()
})

it.each(['FAILED', 'EXPIRED'])('makes checkout available after a resolved %s attempt', status => {
  render(<SiteVisitPanel consultationId={8} visit={{ ...visit, current: {
    ...visit.current, payOs: { status, orderCode: checkout.orderCode },
  } }} admin requiresPayOs />)
  expect(screen.getByRole('button', { name: 'Tạo liên kết thanh toán PayOS' }).disabled).toBe(false)
  expect(screen.getByRole('button', { name: 'Kiểm tra thanh toán với PayOS' }).disabled).toBe(false)
})

it.each([true, false])('refreshes the confirmed payment and only offers recovery when needed (scheduled %s)', async scheduled => {
  const pending = { ...visit, current: { ...visit.current, payOs: checkout } }
  const success = { ...visit, current: {
    ...visit.current, paymentStatus: 'CONFIRMED', scheduledAt: scheduled ? '2026-01-01T00:00:00Z' : null, payOs: { ...checkout, status: 'SUCCEEDED' },
  } }
  let resolveCheck
  const request = vi.spyOn(api, 'request')
    .mockImplementationOnce(() => new Promise(resolve => { resolveCheck = resolve }))
    .mockResolvedValueOnce(success)
  function AdminPayment() {
    const [data, setData] = useState(pending)
    return <SiteVisitPanel consultationId={8} visit={data} admin requiresPayOs onSaved={setData} />
  }
  render(<AdminPayment />)
  expect(screen.queryByRole('button', { name: 'Cập nhật trạng thái PayOS' })).toBeNull()
  const check = screen.getByRole('button', { name: 'Kiểm tra thanh toán với PayOS' })
  fireEvent.click(check)
  expect(screen.getByRole('button', { name: 'Đang kiểm tra...' }).disabled).toBe(true)
  fireEvent.click(check)
  expect(request).toHaveBeenCalledTimes(1)
  resolveCheck({ status: 'SUCCEEDED' })
  expect(await screen.findByText('PayOS đã xác nhận thanh toán thành công.')).toBeTruthy()
  expect(request).toHaveBeenNthCalledWith(2, '/api/consultations/8/site-visit')
  expect(Boolean(screen.queryByRole('button', { name: 'Chốt lịch và thông báo kỹ sư' }))).toBe(!scheduled)
  if (scheduled) expect(screen.getByText(/Hệ thống đã chốt lịch khảo sát/)).toBeTruthy()
  expect(screen.queryByRole('button', { name: 'Kiểm tra thanh toán với PayOS' })).toBeNull()
})

it('shows the selected order and only available details, then restores focus on Escape', async () => {
  HTMLDialogElement.prototype.showModal = function () { this.setAttribute('open', '') }
  HTMLDialogElement.prototype.close = function () { this.removeAttribute('open') }
  const request = vi.spyOn(api, 'request').mockResolvedValue({
    orderCode: checkout.orderCode, amountVnd: 100000, providerReference: 'ref-pay-123',
  })
  render(<SiteVisitPanel consultationId={8} visit={{ ...visit, current: { ...visit.current, payOs: checkout } }} admin requiresPayOs />)
  const trigger = screen.getByRole('button', { name: 'Chi tiết giao dịch' })
  trigger.focus()
  fireEvent.click(trigger)
  const dialog = screen.getByRole('dialog', { name: 'Chi tiết giao dịch PayOS' })
  expect(await screen.findByText('ref-pay-123')).toBeTruthy()
  expect(dialog.textContent).toContain(String(checkout.orderCode))
  expect(dialog.textContent).toContain('link-1')
  expect(dialog.textContent).not.toContain('Thời gian tạo')
  expect(dialog.textContent).not.toContain('Thời gian thanh toán')
  expect(request).toHaveBeenCalledWith('/api/payments/payos/987654321', { signal: expect.any(AbortSignal) })
  fireEvent(dialog, new Event('cancel', { cancelable: true }))
  expect(screen.queryByRole('dialog')).toBeNull()
  expect(document.activeElement).toBe(trigger)
})

it('shows the receipt and schedule action separately after payment', () => {
  render(<SiteVisitPanel consultationId={8} visit={{ ...visit, current: {
    ...visit.current, paymentStatus: 'CONFIRMED', proposedAt: '2030-01-02T00:00:00Z',
    payment: { source: 'PAYOS', paidAmountVnd: 100000, paidAt: '2030-01-01T10:00:00Z', reference: 'receipt-test' },
    payOs: { status: 'SUCCEEDED' },
  } }} admin />)
  expect(screen.getByText(/receipt-test/)).toBeTruthy()
  expect(screen.getAllByText('Chưa chốt').length).toBeGreaterThan(0)
  expect(screen.getByRole('button', { name: 'Chốt lịch và thông báo kỹ sư' })).toBeTruthy()
  expect(screen.queryByRole('button', { name: 'Tạo liên kết thanh toán PayOS' })).toBeNull()
})

it('hides scheduling after work starts even when there is a paid receipt', () => {
  vi.setSystemTime(new Date('2026-11-26T12:00:00+07:00'))
  render(<SiteVisitPanel consultationId={8} visit={{ ...visit, current: {
    ...visit.current, paymentStatus: 'CONFIRMED', proposedAt: '2026-11-26T07:00:00Z',
    workStartAt: '2026-11-26T04:52:00Z', paymentDeadlineAt: '2026-11-26T04:22:00Z',
    payment: { source: 'PAYOS', paidAmountVnd: 100000, paidAt: '2026-11-26T04:21:00Z', reference: 'receipt-test' },
  } }} admin />)
  expect(screen.queryByRole('button', { name: 'Chốt lịch và thông báo kỹ sư' })).toBeNull()
  expect(screen.getByText(/Đã ghi nhận thanh toán/)).toBeTruthy()
})

it('shows a free scheduled visit without checkout or schedule actions', () => {
  render(<SiteVisitPanel consultationId={8} visit={{ ...visit, current: {
    ...visit.current, amountVnd: 0, paymentStatus: 'NOT_REQUIRED',
    proposedAt: '2030-01-02T00:00:00Z', scheduledAt: '2030-01-01T10:00:00Z',
  } }} admin />)
  expect(screen.getAllByText('Không cần thanh toán').length).toBeGreaterThan(0)
  expect(screen.getAllByText('Đã chốt lịch').length).toBeGreaterThan(0)
  expect(screen.queryByRole('button', { name: 'Chốt lịch và thông báo kỹ sư' })).toBeNull()
  expect(screen.queryByRole('button', { name: 'Tạo liên kết thanh toán PayOS' })).toBeNull()
})

it('offers approval evidence in the report dialog and keeps the return reason visible', () => {
  const report = { ...visit.current, reviewStatus: 'PENDING', gardenAddress: 'Vườn thử nghiệm', changeReason: 'Cần khảo sát trực tiếp' }
  const { rerender } = render(<SiteVisitPanel consultationId={8} visit={{ ...visit, current: report }} admin />)
  expect(screen.queryByText(report.gardenAddress)).toBeNull()
  expect(screen.getByRole('button', { name: 'Xem chi tiết báo cáo' }).getAttribute('aria-haspopup')).toBe('dialog')
  expect(screen.getByText(report.changeReason)).toBeTruthy()
  expect(screen.getByRole('button', { name: 'Duyệt báo giá' })).toBeTruthy()
  expect(screen.getByRole('button', { name: 'Từ chối' }).getAttribute('aria-haspopup')).toBe('dialog')
  expect(screen.queryByRole('textbox', { name: 'Lý do từ chối' })).toBeNull()
  rerender(<SiteVisitPanel consultationId={8}
    visit={{ ...visit, current: { ...report, reviewStatus: 'RETURNED', reviewReason: 'Bổ sung bản đồ' } }} editable />)
  expect(screen.getByText('Bổ sung bản đồ').closest('details')).toBeNull()
  expect(screen.queryByRole('button', { name: 'Tạo liên kết thanh toán PayOS' })).toBeNull()
})
