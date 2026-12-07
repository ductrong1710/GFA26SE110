import { afterEach, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import RentalSupplementsPage from '../src/pages/app/RentalSupplements'
import { api } from '../src/services/api'

vi.mock('../src/context/AuthContext', () => ({ useAuth: () => ({ can: () => false }) }))
afterEach(() => { cleanup(); vi.restoreAllMocks() })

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
