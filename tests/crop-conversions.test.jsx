import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import { afterEach, expect, test, vi } from 'vitest'
import CropConversionsPage, { CropConversionZoneAction } from '../src/features/crop-management/pages/CropConversions'
import { api } from '../src/shared/api'

const access = vi.hoisted(() => ({ can: vi.fn(() => false) }))
vi.mock('../src/app/providers/AuthContext', () => ({ useAuth: () => access }))
vi.mock('../src/shared/components/ManagementDialog', () => ({
  default: ({ title, children }) => <section aria-label={title}>{children}</section>,
}))
afterEach(() => { cleanup(); vi.restoreAllMocks(); access.can.mockReset().mockReturnValue(false) })

const zone = {
  zoneId: 7, zone: 'Zone 7', farm: 'AgriSky', rentalId: 4, crop: 'Cà chua', endsAt: '2027-02-01T00:00:00Z',
  cropFlex: { package: 'STANDARD', limitVnd: 1350000, usedVnd: 0, heldVnd: 0, availableVnd: 1350000 },
  devices: [],
}

test('owner submits the existing Zone and is routed to the returned request ID', async () => {
  const request = vi.spyOn(api, 'request').mockImplementation(async (path, options) => {
    if (path.endsWith('/eligibility')) return zone
    if (options?.method === 'POST') return 17
    throw new Error('Unexpected route: ' + path)
  })
  render(<MemoryRouter initialEntries={['/app/farms']}><Routes>
    <Route path="/app/farms" element={<CropConversionZoneAction zoneId={7} />} />
    <Route path="/app/crop-conversions/17" element={<h1>Đã mở yêu cầu 17</h1>} />
  </Routes></MemoryRouter>)
  fireEvent.click(await screen.findByRole('button', { name: 'Chuyển đổi cây trồng' }))
  expect(screen.getByText('Standard')).toBeTruthy()
  fireEvent.change(screen.getByLabelText('Cây trồng muốn chuyển đổi'), { target: { value: 'Dưa leo' } })
  fireEvent.click(screen.getByRole('button', { name: 'Gửi yêu cầu' }))
  expect(await screen.findByText('Đã mở yêu cầu 17')).toBeTruthy()
  expect(request).toHaveBeenCalledWith('/api/crop-conversions/zones/7', expect.objectContaining({
    method: 'POST', body: { crop: 'Dưa leo', requestedDate: null, notes: '' },
  }))
})

test('list renders real IDs and Vietnamese status', async () => {
  vi.spyOn(api, 'request').mockResolvedValue([{ id: 17, farm: zone.farm, zone: zone.zone,
    requestedCrop: 'Dưa leo', status: 'Consulting' }])
  render(<MemoryRouter initialEntries={['/app/crop-conversions']}><Routes>
    <Route path="/app/crop-conversions" element={<CropConversionsPage />} />
  </Routes></MemoryRouter>)
  expect(await screen.findByRole('columnheader', { name: 'Mã yêu cầu' })).toBeTruthy()
  expect((await screen.findByRole('link', { name: '#17' })).getAttribute('href')).toBe('/app/crop-conversions/17')
  expect(screen.getByText('Đang tư vấn và khảo sát')).toBeTruthy()
})

const snapshot = {
  previousCrop: 'Cà chua', requestedCrop: 'Dưa leo', countBefore: 0, countAfter: 0, items: [],
  input: { completionDate: '2027-01-17', officeCode: null, configureZone: false, lines: [], notes: 'Đã lưu' },
  zoneEndsAt: zone.endsAt, availableBeforeVnd: 1350000,
  price: { oldRentalVnd: 0, newRentalVnd: 0, roadFeeVnd: 0, technicalFeeVnd: 0,
    cost: { rentalDifference: 0, supportAmount: 0, customerPayable: 0, remainingSupportLimit: 1350000 } },
}

function detail(overrides = {}) {
  return { request: { id: 17, consultationId: 123, farm: zone.farm, zone: zone.zone,
    previousCrop: snapshot.previousCrop, requestedCrop: snapshot.requestedCrop, status: 'Planning' },
  cropFlex: zone.cropFlex, devices: [], history: [], ...overrides }
}

const route = '/api/crop-conversions/17'
function renderDetail() {
  return render(<MemoryRouter initialEntries={['/app/crop-conversions/17']}><Routes>
    <Route path="/app/crop-conversions/:id" element={<CropConversionsPage />} />
  </Routes></MemoryRouter>)
}

test('engineer restores the draft, edits it with the current version and submits the saved revision', async () => {
  let plan = { version: 2, status: 'Draft', snapshot }
  const request = vi.spyOn(api, 'request').mockImplementation(async (path, options = {}) => {
    if (path === '/api/consultations/rental-catalog') return []
    if (path.endsWith('/site-visit')) return { offices: [] }
    if (path === route + '/plan') {
      plan = { ...plan, version: 3, snapshot: { ...snapshot, input: options.body.input } }
      return plan
    }
    if (path === route + '/plan/3/submit') { plan = { ...plan, status: 'Submitted' }; return null }
    if (path === route) return detail({ plan, canEditPlan: plan.status === 'Draft' })
    throw new Error('Unexpected route: ' + path)
  })
  renderDetail()
  const notes = await screen.findByLabelText('Ghi chú phương án')
  expect(notes.value).toBe('Đã lưu')
  fireEvent.change(notes, { target: { value: 'Cập nhật dự kiến' } })
  expect(screen.getByRole('button', { name: 'Gửi quản trị viên duyệt' }).disabled).toBe(true)
  fireEvent.click(screen.getByRole('button', { name: 'Lưu nháp' }))
  await screen.findByText('Phiên bản 3 · Bản nháp')
  expect(request).toHaveBeenCalledWith(route + '/plan', expect.objectContaining({
    method: 'PUT', body: { expectedVersion: 2, input: { ...snapshot.input, notes: 'Cập nhật dự kiến' } },
  }))
  fireEvent.click(screen.getByRole('button', { name: 'Gửi quản trị viên duyệt' }))
  await waitFor(() => expect(request).toHaveBeenCalledWith(route + '/plan/3/submit', expect.objectContaining({ method: 'POST' })))
  await screen.findByRole('heading', { name: 'Phương án chuyển đổi · Phiên bản 3' })
})

test('admin returns the submitted plan with its exact version and a reason', async () => {
  const request = vi.spyOn(api, 'request').mockImplementation(async (path, options = {}) => {
    if (path === route) return detail({ plan: { version: 4, status: 'Submitted', snapshot }, canReviewPlan: true })
    if (path === route + '/plan/review' && options.method === 'POST') return null
    throw new Error('Unexpected route: ' + path)
  })
  renderDetail()
  fireEvent.click(await screen.findByRole('button', { name: 'Trả lại AE' }))
  const dialog = screen.getByRole('region', { name: 'Trả lại phương án' })
  fireEvent.change(within(dialog).getByLabelText('Lý do'), { target: { value: 'Kiểm tra lại SKU' } })
  fireEvent.click(within(dialog).getByRole('button', { name: 'Trả lại AE' }))
  await waitFor(() => expect(request).toHaveBeenCalledWith(route + '/plan/review', expect.objectContaining({
    method: 'POST', body: { version: 4, approve: false, reason: 'Kiểm tra lại SKU' },
  })))
})

test('owner must agree before sending the current estimate version and hash', async () => {
  const estimate = { version: 2, status: 'Offered', sha256: 'fixture-hash',
    snapshot: { planVersion: 4, plan: snapshot, expiresAt: '2027-01-17T08:00:00Z', consent: 'Đồng ý với báo giá dự kiến' } }
  const request = vi.spyOn(api, 'request').mockImplementation(async (path, options = {}) => {
    if (path === route) return detail({ estimate, canConfirmEstimate: true })
    if (path === route + '/estimate/confirm' && options.method === 'POST') return null
    throw new Error('Unexpected route: ' + path)
  })
  renderDetail()
  const button = await screen.findByRole('button', { name: 'Xác nhận báo giá dự kiến' })
  expect(button.disabled).toBe(true)
  fireEvent.click(screen.getByRole('checkbox', { name: 'Đồng ý với báo giá dự kiến' }))
  fireEvent.click(button)
  await waitFor(() => expect(request).toHaveBeenCalledWith(route + '/estimate/confirm', expect.objectContaining({
    method: 'POST', body: { version: 2, sha256: 'fixture-hash', agreed: true },
  })))
})

test('owner can confirm a published result with its own hash after reviewing the zero amount', async () => {
  const result = { version: 2, sha256: 'result-hash', snapshot: {
    requestedCrop: 'Dưa leo', note: 'Giữ nguyên thiết bị', customerPayableVnd: 0, supportUsedVnd: 0,
  } }
  const request = vi.spyOn(api, 'request').mockImplementation(async path => {
    if (path === route) return detail({ result, canConfirmResult: true })
    if (path === route + '/result/confirm') return null
    throw new Error('Unexpected route: ' + path)
  })
  renderDetail()
  const button = await screen.findByRole('button', { name: 'Xác nhận kết quả' })
  expect(button.disabled).toBe(true)
  expect(screen.getByText('Giữ nguyên thiết bị')).toBeTruthy()
  expect(screen.queryByRole('button', { name: 'Ghi nhận kết quả chuyển đổi' })).toBeNull()
  fireEvent.click(screen.getByRole('checkbox', { name: 'Tôi đồng ý với kết quả chuyển đổi đã ghi nhận.' }))
  fireEvent.click(button)
  await waitFor(() => expect(request).toHaveBeenCalledWith(route + '/result/confirm', expect.objectContaining({
    method: 'POST', body: { version: 2, sha256: 'result-hash', agreed: true },
  })))
})

test('only shows crop checkout after approval and keeps uncertain attempts in reconciliation', async () => {
  access.can.mockImplementation(permission => permission === 'installations.confirm')
  let status = 'AwaitingOwnerResult'
  let current
  const result = { version: 4, sha256: 'settlement-hash', snapshot: {
    requestedCrop: 'Dưa leo', note: 'Đã nghiệm thu', customerPayableVnd: 45000, supportUsedVnd: 10000,
  } }
  const request = vi.spyOn(api, 'request').mockImplementation(async (path, options = {}) => {
    if (path === route) return detail({
      request: { ...detail().request, status }, result, canConfirmResult: status === 'AwaitingOwnerResult',
      canPay: status === 'AwaitingPayment',
    })
    if (path === route + '/payments') return current ? [current] : []
    if (path === route + '/result/confirm' && options.method === 'POST') { status = 'AwaitingPayment'; return null }
    if (path === route + '/payments/checkout') {
      current = { orderCode: '50001', amountVnd: 45000, status: 'RECONCILIATION_REQUIRED' }
      return current
    }
    if (path === route + '/payments/50001/reconcile') return null
    throw new Error('Unexpected route: ' + path)
  })
  renderDetail()
  const accept = await screen.findByRole('button', { name: 'Xác nhận kết quả' })
  expect(screen.queryByRole('button', { name: 'Tạo giao dịch PayOS' })).toBeNull()
  fireEvent.click(screen.getByRole('checkbox', { name: 'Tôi đồng ý với kết quả chuyển đổi đã ghi nhận.' }))
  fireEvent.click(accept)
  fireEvent.click(await screen.findByRole('button', { name: 'Tạo giao dịch PayOS' }))
  fireEvent.click(await screen.findByRole('button', { name: 'Kiểm tra giao dịch' }))
  await waitFor(() => expect(request).toHaveBeenCalledWith(route + '/payments/50001/reconcile', expect.objectContaining({ method: 'POST' })))
  expect(screen.queryByRole('link', { name: 'Thanh toán qua PayOS' })).toBeNull()
})

test('admin opens the shared assignment screen only when the conversion can be scheduled', async () => {
  const estimate = { version: 2, status: 'Accepted', sha256: 'estimate-hash', installationRequestId: 42,
    snapshot: { planVersion: 4, plan: snapshot, expiresAt: '2027-01-17T08:00:00Z' } }
  vi.spyOn(api, 'request').mockResolvedValue(detail({ estimate, canSchedule: true }))
  renderDetail()
  expect((await screen.findByRole('link', { name: 'Lập lịch và phân công KTV' })).getAttribute('href'))
    .toBe('/app/installation-requests/42')
  expect(screen.queryByRole('link', { name: 'Mở trang nghiệm thu' })).toBeNull()
})

test('owner sends reason category, explanation and exact version when declining', async () => {
  const estimate = { version: 2, status: 'Offered', sha256: 'decline-hash',
    snapshot: { planVersion: 4, plan: snapshot, expiresAt: '2027-01-17T08:00:00Z', consent: 'Đồng ý dự kiến' } }
  const request = vi.spyOn(api, 'request').mockImplementation(async path => {
    if (path === route) return detail({ estimate, canConfirmEstimate: true })
    if (path === route + '/estimate/decline') return null
    throw new Error('Unexpected route: ' + path)
  })
  renderDetail()
  fireEvent.click(await screen.findByRole('button', { name: 'Từ chối báo giá' }))
  const modal = within(screen.getByRole('region', { name: 'Từ chối báo giá' }))
  const submit = modal.getByRole('button', { name: 'Từ chối báo giá' })
  expect(submit.disabled).toBe(true)
  fireEvent.change(modal.getByLabelText('Nhóm lý do'), { target: { value: 'EQUIPMENT' } })
  expect(submit.disabled).toBe(true)
  fireEvent.change(modal.getByLabelText('Giải thích chi tiết'), { target: { value: 'Cần đổi cảm biến' } })
  fireEvent.click(submit)
  await waitFor(() => expect(request).toHaveBeenCalledWith(route + '/estimate/decline', expect.objectContaining({
    method: 'POST', body: { version: 2, sha256: 'decline-hash', category: 'EQUIPMENT', reason: 'Cần đổi cảm biến' },
  })))
})

test('admin calculates a reissue before submitting and can open all three response actions', async () => {
  const estimate = { version: 2, status: 'Declined', sha256: 'old-hash',
    snapshot: { planVersion: 4, plan: snapshot, expiresAt: '2027-01-17T08:00:00Z' } }
  const request = vi.spyOn(api, 'request').mockImplementation(async path => {
    if (path === route) return detail({ estimate, plan: { version: 4, status: 'Approved', snapshot },
      canResolveDecline: true, canReviewPlan: true, canCancel: true })
    if (path === route + '/estimate/reissue-preview') return snapshot.price
    if (path === route + '/plan/review') return null
    throw new Error('Unexpected route: ' + path)
  })
  renderDetail()
  expect(await screen.findByRole('button', { name: 'Đóng hồ sơ' })).toBeTruthy()
  expect(screen.getByRole('button', { name: 'Yêu cầu tư vấn lại' })).toBeTruthy()
  fireEvent.click(screen.getByRole('button', { name: 'Báo giá lại' }))
  const modal = within(screen.getByRole('region', { name: 'Phát hành báo giá mới' }))
  const publish = modal.getByRole('button', { name: 'Phát hành báo giá mới' })
  expect(publish.disabled).toBe(true)
  fireEvent.click(modal.getByRole('button', { name: 'Tính lại chi phí' }))
  await waitFor(() => expect(publish.disabled).toBe(false))
  fireEvent.click(publish)
  await waitFor(() => expect(request).toHaveBeenCalledWith(route + '/plan/review', expect.objectContaining({
    body: { version: 4, approve: true, estimateVersion: 2, completionDate: '2027-01-17', expectedPrice: snapshot.price },
  })))
})
