import { afterEach, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import ZoneExpansionPage from '../src/features/rentals/pages/ZoneExpansion'
import { PERMISSIONS } from '../src/app/config/permissions'
import { api } from '../src/shared/api'
import { estimateExpansionTerm } from '../src/features/rentals/utils/zoneExpansionTerm'

const can = vi.hoisted(() => vi.fn(() => false))
vi.mock('../src/app/providers/AuthContext', () => ({ useAuth: () => ({ can }) }))
afterEach(() => { cleanup(); can.mockReset(); vi.restoreAllMocks() })

const endpoint = '/api/zone-expansions/5'
const quote = {
  version: 2, sha256: 'new-zone-hash', expiresAt: '2099-07-01T01:00:00Z', amountVnd: 15000,
  snapshot: {
    term: { start: '2027-06-01', end: '2027-06-10', capped: true, price: { months: 0, days: 9, amountVnd: 15000 } },
    devices: [{ snapshot: { publicContentId: 3, productName: 'Cảm biến', sku: 'DHT11', quantity: 1, monthlyRentVnd: 50000 } }],
    cropFlex: null, requestedMonths: 1, requestedDays: 5,
  },
}
const request = { id: 5, farmName: 'Nông trại A', zoneName: 'Zone mới', contractId: 2, months: 1, days: 5,
  status: 'EstimatedQuote', estimate: quote, isOwner: true }

function show(row, payments = [], state) {
  const http = vi.spyOn(api, 'request').mockImplementation(async (_path, options) => {
    if (options.method === 'POST') return null
    return _path.endsWith('/payments') ? payments : row
  })
  render(<MemoryRouter initialEntries={[{ pathname: '/app/zone-expansions/5', state }]}><Routes>
    <Route path="/app/zone-expansions/:id" element={<ZoneExpansionPage />} />
  </Routes></MemoryRouter>)
  return http
}

it('confirms the specific estimate without checkout and displays the capped term and device', async () => {
  const http = show(request)
  const confirm = await screen.findByRole('button', { name: 'Xác nhận báo giá' })
  expect(confirm.disabled).toBe(true)
  expect(screen.getByText('DHT11')).toBeTruthy()
  expect(screen.getByText(/Kỳ thuê được rút ngắn/)).toBeTruthy()
  expect(screen.queryByRole('button', { name: /Thanh toán tiền thuê/ })).toBeNull()
  fireEvent.click(screen.getByRole('checkbox'))
  fireEvent.click(confirm)
  await waitFor(() => expect(http).toHaveBeenCalledWith(endpoint + '/estimate/decision', {
    method: 'POST', body: { version: 2, sha256: quote.sha256, accepted: true },
  }))
})

it('allows declining an obsolete estimate with a retired package', async () => {
  const legacy = { ...quote, amountVnd: 16500, snapshot: { ...quote.snapshot,
    cropFlex: { packageCode: 'STANDARD', enrollmentFeeVnd: 1500, supportLimitVnd: 4500 } } }
  const http = show({ ...request, estimate: legacy })
  const decline = await screen.findByRole('button', { name: 'Từ chối báo giá' })
  expect(screen.queryByRole('button', { name: 'Xác nhận báo giá' })).toBeNull()
  fireEvent.click(decline)
  await waitFor(() => expect(http).toHaveBeenCalledWith(endpoint + '/estimate/decision', {
    method: 'POST', body: { version: 2, sha256: quote.sha256, accepted: false },
  }))
})

it('requires reconciliation before issuing another checkout', async () => {
  const http = show({ ...request, status: 'AwaitingPayment', final: { ...quote, acceptedAt: '2027-06-01T00:00:00Z' } }, [
    { orderCode: '123', status: 'RECONCILIATION_REQUIRED', amountVnd: 16500 },
  ])
  const verify = await screen.findByRole('button', { name: 'Kiểm tra trạng thái thanh toán' })
  expect(screen.queryByRole('button', { name: /Thanh toán tiền thuê/ })).toBeNull()
  fireEvent.click(verify)
  await waitFor(() => expect(http).toHaveBeenCalledWith(endpoint + '/payments/123/reconcile', {
    method: 'POST', body: undefined,
  }))
})

it('offers a new rental quote before accepting outdated terms', async () => {
  const http = show({ ...request, status: 'FinalQuote', final: { ...quote, termsReviewRequired: true } })
  const replace = await screen.findByRole('button', { name: 'Tính báo giá chính thức' })
  expect(screen.queryByRole('button', { name: 'Xác nhận báo giá' })).toBeNull()
  expect(screen.queryByRole('button', { name: 'Thanh toán tiền thuê' })).toBeNull()
  await waitFor(() => expect(replace.disabled).toBe(false))
  fireEvent.click(replace)
  await waitFor(() => expect(http).toHaveBeenCalledWith(endpoint + '/final-quote', { method: 'POST', body: undefined }))
})

it('exposes the existing PayOS order when an accepted quote uses outdated terms', async () => {
  const checkoutUrl = 'https://checkout.example.test/123'
  show({ ...request, status: 'AwaitingPayment', final: { ...quote, termsReviewRequired: true } }, [
    { orderCode: '123', status: 'PENDING', amountVnd: 16500, checkoutUrl, expiresAt: '2099-07-01T01:00:00Z' },
  ])
  const checkout = await screen.findByRole('link', { name: 'Mở trang thanh toán PayOS' })
  expect(checkout.getAttribute('href')).toBe(checkoutUrl)
  expect(screen.queryByRole('button', { name: 'Thanh toán tiền thuê' })).toBeNull()
  expect(screen.queryByRole('button', { name: 'Tính báo giá chính thức' })).toBeNull()
})

it('uses whole calendar months and leap days in the estimate preview', () => {
  expect(estimateExpansionTerm({ months: 1, days: 1, contractEndsAt: '2028-05-01T00:00:00Z' },
    new Date('2028-01-31T03:00:00Z'))).toEqual({ numerator: 32, denominator: 31 })
})

it('uses the actual farm and zone context when opening an expansion from a farm', async () => {
  can.mockImplementation(permission => permission === PERMISSIONS.FARMS_VIEW)
  show({ ...request, farmId: 8 }, [], { farmSearch: '?farmId=99&zoneId=3&page=2' })
  const link = await screen.findByRole('link', { name: 'Nông trại A' })
  expect(link.getAttribute('href')).toBe('/app/farms?farmId=8&page=2&zoneId=3')
  expect(screen.getByRole('link', { name: 'Nông trại và khu vực' }).getAttribute('href')).toBe('/app/farms?page=2')
})

it('falls back to the permitted contract for a direct expansion link', async () => {
  can.mockImplementation(permission => permission === PERMISSIONS.RENTALS_VIEW)
  show(request)
  const link = await screen.findByRole('link', { name: 'HĐ-2' })
  expect(link.getAttribute('href')).toBe('/app/rental-contracts/electronic/2')
  expect(screen.queryByRole('link', { name: 'Tư vấn' })).toBeNull()
})
