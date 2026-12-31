import { afterEach, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import ElectronicRentalDetailPage from '../src/features/rentals/pages/ElectronicRentals'
import { api } from '../src/shared/api'

const { can } = vi.hoisted(() => ({ can: vi.fn(() => false) }))
vi.mock('../src/app/providers/AuthContext', () => ({ useAuth: () => ({ can }) }))
afterEach(() => { cleanup(); can.mockReset(); vi.restoreAllMocks(); Reflect.deleteProperty(HTMLDialogElement.prototype, 'showModal'); Reflect.deleteProperty(HTMLDialogElement.prototype, 'close') })

const path = '/api/electronic-rentals/18'
const agreement = {
  id: 18, snapshot: { farmName: 'Vườn thử', customerName: 'Chủ vườn', address: 'Cần Thơ', zones: [], surveyZones: [] },
  rentalVnd: 165000, depositVnd: 49500, cropFlexVnd: 16500, balanceVnd: 115500,
  document: { version: 1, sha256: 'published-hash' },
  status: 'WAITING_SIGNATURE', canConfirm: true, canCheckout: false,
}

function renderAgreement(state, payments = []) {
  const request = vi.spyOn(api, 'request').mockImplementation(async url => url.endsWith('/payments') ? payments : state)
  render(<MemoryRouter initialEntries={['/app/rental-contracts/electronic/18']}>
    <Routes><Route path="/app/rental-contracts/electronic/:contractId" element={<ElectronicRentalDetailPage />} /></Routes>
  </MemoryRouter>)
  return request
}

it('requires consent and submits the published version and hash', async () => {
  HTMLDialogElement.prototype.showModal = function () { this.setAttribute('open', '') }
  HTMLDialogElement.prototype.close = function () { this.removeAttribute('open') }
  const request = renderAgreement(agreement)
  const button = await screen.findByRole('button', { name: 'Xác nhận ký hợp đồng' })
  expect(button.disabled).toBe(true)
  expect(screen.queryByRole('button', { name: 'Tạo liên kết thanh toán' })).toBeNull()
  fireEvent.click(screen.getByRole('checkbox', { name: /Tôi xác nhận đã đọc/ }))
  fireEvent.click(button)
  const dialog = screen.getByRole('dialog')
  fireEvent.click(within(dialog).getByRole('button', { name: 'Đồng ý và xác nhận' }))
  await waitFor(() => expect(request).toHaveBeenCalledWith(path + '/confirm', {
    method: 'POST', retry: false, toastMessage: 'Đã ký hợp đồng thành công.', body: { version: 1, sha256: 'published-hash', agreed: true },
  }))
})

it('does not offer manual checkout while automatic balance creation is pending', async () => {
  const request = renderAgreement({ ...agreement, admin: true, canConfirm: false, canCheckout: true,
    status: 'WAITING_BALANCE', paymentStage: 'NOT_CREATED', acceptanceId: 12, sampleBasis: true })
  await screen.findByText('Đang chuẩn bị tạo liên kết')
  expect(screen.queryByRole('button', { name: /Thanh toán tiền thuê qua PayOS|Cấp lại liên kết thanh toán/ })).toBeNull()
  expect(request.mock.calls.some(([url]) => url.endsWith('/checkout'))).toBe(false)
})

it('allows only an eligible administrator to retry a failed balance checkout', async () => {
  const request = renderAgreement({ ...agreement, admin: true, canConfirm: false, canCheckout: true,
    status: 'WAITING_BALANCE', paymentStage: 'LINK_CREATION_FAILED', acceptanceId: 12, jobId: 7 })
  const checkout = await screen.findByRole('button', { name: 'Cấp lại liên kết thanh toán' })
  expect(screen.getByRole('link', { name: 'Xem biên bản nghiệm thu' }).getAttribute('href')).toBe('/app/installation-jobs/7/acceptance?round=12')
  fireEvent.click(checkout)
  await waitFor(() => expect(request).toHaveBeenCalledWith(path + '/checkout', { method: 'POST', retry: false, body: undefined }))
})

it.each([
  { requestId: 71, canViewRequest: true },
  { requestId: 71, canViewRequest: false },
  { requestId: null, canViewRequest: true },
])('shows the linked installation request when accessible ($requestId, $canViewRequest)', async ({ requestId, canViewRequest }) => {
  can.mockImplementation(permission => permission === 'installations.view' && canViewRequest)
  renderAgreement({ ...agreement, requestId })
  await screen.findByRole('heading', { name: agreement.snapshot.farmName })
  const link = screen.queryByRole('link', { name: 'Chuyển đến yêu cầu lắp đặt' })
  expect(link?.getAttribute('href')).toBe(requestId && canViewRequest ? '/app/installation-requests/71' : undefined)
})

it('lets the owner open the live balance link without checkout or cancellation actions', async () => {
  const expiresAt = new Date(Date.now() + 60_000).toISOString()
  renderAgreement({ ...agreement, admin: false, canConfirm: false, canCheckout: true, canCancel: true,
    acceptanceId: 12, status: 'WAITING_BALANCE', paymentStage: 'PENDING' }, [
      { orderCode: 51, amountVnd: 115500, status: 'PENDING', actualLinkExpiresAt: expiresAt, checkoutUrl: 'https://checkout.invalid/51' },
    ])
  expect(await screen.findByRole('link', { name: 'Mở liên kết thanh toán' })).toBeTruthy()
  expect(screen.queryByRole('button', { name: 'Cấp lại liên kết thanh toán' })).toBeNull()
  expect(screen.queryByRole('button', { name: 'Hủy hợp đồng' })).toBeNull()
})

it('warns about real payment for a sample and keeps the owner link and role boundaries', async () => {
  renderAgreement({ ...agreement, admin: false, canConfirm: false, sampleBasis: true,
    acceptanceId: 12, status: 'WAITING_BALANCE', paymentStage: 'PENDING' }, [
    { orderCode: 53, amountVnd: 115500, status: 'PENDING', actualLinkExpiresAt: new Date(Date.now() + 60000).toISOString(),
      checkoutUrl: 'https://checkout.invalid/53' },
  ])
  expect(await screen.findByText(/PayOS thu tiền thật/)).toBeTruthy()
  expect((await screen.findByRole('link', { name: 'Mở liên kết thanh toán' })).getAttribute('href')).toBe('https://checkout.invalid/53')
  expect(screen.queryByRole('button', { name: 'Cấp lại liên kết thanh toán' })).toBeNull()
  expect(screen.queryByRole('button', { name: 'Thử kích hoạt lại' })).toBeNull()
})

it('requires a meaningful cancellation reason and posts the selected contact outcome', async () => {
  HTMLDialogElement.prototype.showModal = function () { this.setAttribute('open', '') }
  HTMLDialogElement.prototype.close = function () { this.removeAttribute('open') }
  const request = renderAgreement({ ...agreement, admin: true, canConfirm: false, canCancel: true,
    acceptanceId: 12, status: 'WAITING_BALANCE', paymentStage: 'EXPIRED' })
  fireEvent.click(await screen.findByRole('button', { name: 'Hủy hợp đồng' }))
  const dialog = within(screen.getByRole('dialog'))
  fireEvent.change(dialog.getByLabelText('Kết quả liên hệ'), { target: { value: 'UNREACHABLE' } })
  const reason = dialog.getByLabelText('Lý do hủy')
  const form = reason.form
  fireEvent.change(reason, { target: { value: '   ' } })
  fireEvent.submit(form)
  expect(dialog.getByRole('alert').textContent).toMatch(/lý do hủy/)
  expect(request.mock.calls.some(([url]) => url.endsWith('/cancel'))).toBe(false)
  fireEvent.change(reason, { target: { value: '  No response after repeated contact  ' } })
  fireEvent.submit(form)
  await waitFor(() => expect(request).toHaveBeenCalledWith(path + '/cancel', expect.objectContaining({
    body: { contactOutcome: 'UNREACHABLE', reason: 'No response after repeated contact' },
  })))
})

it.each([['INSTALLING', 'Đang triển khai', 'info'], ['ACTIVATION_REQUIRED', 'Cần xử lý kích hoạt', 'warning']])(
  'uses the longest zone term and a distinct tone for %s', async (status, label, tone) => {
    const zones = [1, 2].map(n => ({ surveyZoneId: n, name: 'Zone ' + n, rentalMonths: n, devices: [], rentalTotalVnd: 0 }))
    renderAgreement({ ...agreement, status, snapshot: { ...agreement.snapshot, zones: zones.reverse() } })
    expect((await screen.findByText('Thời hạn hợp đồng chính')).nextElementSibling.textContent).toBe('2 tháng')
    expect(screen.getAllByText(label).some(el => el.dataset.tone === tone)).toBe(true)
    expect(screen.getByRole('list', { name: 'Thời hạn thuê theo khu vực' }).children).toHaveLength(2)
  })
