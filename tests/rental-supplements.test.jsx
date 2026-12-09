import { afterEach, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import RentalSupplementsPage from '../src/features/rentals/pages/RentalSupplements'
import { api } from '../src/shared/api'

vi.mock('../src/app/providers/AuthContext', () => ({ useAuth: () => ({ can: () => false }) }))
afterEach(() => {
  cleanup()
  vi.restoreAllMocks()
  Reflect.deleteProperty(HTMLDialogElement.prototype, 'showModal')
  Reflect.deleteProperty(HTMLDialogElement.prototype, 'close')
})

const endpoint = '/api/rental-supplements/5'
const request = { id: 5, revision: 3, status: 'WaitingRentalConfirmation',
  zone: { farm: 'Farm A', zone: 'Zone 1', contractId: 2, endsAt: '2031-06-01T00:00:00Z' },
  lines: [], customer: 'Chủ vườn', quotes: [], finalQuote: {
    version: 2, sha256: 'final-hash', expiresAt: '2031-01-03T00:00:00Z', hasDocument: false,
    price: { startDate: '2031-01-02', zoneEndsAt: '2031-06-01T00:00:00Z', rent: { months: 4, days: 30, amountVnd: 210968 },
      serviceVnd: 60000, devices: [] },
  } }

function show(row) {
  const http = vi.spyOn(api, 'request').mockImplementation(async path => path.endsWith('/payments') ? [] : row)
  render(<MemoryRouter initialEntries={['/app/rental-supplements/5']}><Routes>
    <Route path="/app/rental-supplements/:id" element={<RentalSupplementsPage />} />
  </Routes></MemoryRouter>)
  return http
}

it('confirms the official rent revision before offering checkout or a PDF', async () => {
  const http = show(request)
  const confirm = await screen.findByRole('button', { name: 'Xác nhận chi phí thuê' })
  expect(confirm.disabled).toBe(true)
  expect(screen.queryByRole('button', { name: 'Thanh toán tiền thuê' })).toBeNull()
  expect(screen.queryByRole('button', { name: 'Tải phiếu xác nhận thuê bổ sung' })).toBeNull()
  fireEvent.click(screen.getByRole('checkbox'))
  fireEvent.click(confirm)
  await waitFor(() => expect(http).toHaveBeenCalledWith(endpoint + '/confirm-final', {
    method: 'POST', body: { version: 2, sha256: 'final-hash', accepted: true },
  }))
})

it('offers the official PDF only once the backend returns it', async () => {
  show({ ...request, status: 'Activated', finalQuote: { ...request.finalQuote, hasDocument: true } })
  expect(await screen.findByRole('button', { name: 'Tải phiếu xác nhận thuê bổ sung' })).toBeTruthy()
  expect(screen.queryByRole('button', { name: 'Thanh toán tiền thuê' })).toBeNull()
})

it('declines the current estimate with its revision and removes payment access after the saved decision', async () => {
  HTMLDialogElement.prototype.showModal = function () { this.setAttribute('open', '') }
  HTMLDialogElement.prototype.close = function () { this.removeAttribute('open') }
  const quote = { version: 2, sha256: 'estimate-hash', expiresAt: '2090-06-01T00:00:00Z',
    price: { office: 'Trụ sở A', chargedMeters: 2100, estimatedCompletion: '2090-05-30T00:00:00Z',
      lines: [], travelVnd: 20000, installationVnd: 20000, configurationVnd: 20000,
      serviceVnd: 60000, estimatedRent: { amountVnd: 210968 } } }
  let row = { ...request, status: 'WaitingServicePayment', quotes: [quote], finalQuote: null }
  const http = show(row)
  const checkout = { status: 'PENDING', orderCode: 120, amountVnd: 60000,
    expiresAt: quote.expiresAt, checkoutUrl: 'https://payos.invalid/order' }
  http.mockImplementation(async path => {
    if (path.endsWith('/payments')) return [checkout]
    if (path.endsWith('/decline')) {
      row = { ...row, status: 'Exception', revision: 4,
        quotes: [{ ...quote, declinedAt: '2090-05-27T00:00:00Z', declineReason: 'Đổi kế hoạch' }] }
    }
    return row
  })
  expect(await screen.findByRole('link', { name: 'Mở trang thanh toán' })).toBeTruthy()
  fireEvent.click(screen.getByRole('button', { name: 'Từ chối báo giá' }))
  const dialog = await screen.findByRole('dialog')
  fireEvent.change(within(dialog).getByLabelText('Lý do từ chối (không bắt buộc)'), { target: { value: 'Đổi kế hoạch' } })
  fireEvent.click(within(dialog).getByRole('button', { name: 'Xác nhận từ chối' }))
  await waitFor(() => expect(http).toHaveBeenCalledWith(endpoint + '/decline', {
    method: 'POST', body: { revision: 3, version: 2, sha256: 'estimate-hash', reason: 'Đổi kế hoạch' },
  }))
  expect(await screen.findByText(/Đã từ chối.*Đổi kế hoạch/)).toBeTruthy()
  expect(await screen.findByRole('button', { name: 'Kiểm tra thanh toán với PayOS' })).toBeTruthy()
  expect(screen.queryByRole('link', { name: 'Mở trang thanh toán' })).toBeNull()
  expect(screen.queryByRole('button', { name: 'Từ chối báo giá' })).toBeNull()
})
