import { afterEach, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import ElectronicRentalDetailPage from '../src/pages/app/ElectronicRentals'
import { api } from '../src/services/api'

vi.mock('../src/context/AuthContext', () => ({ useAuth: () => ({ can: () => false }) }))
afterEach(() => { cleanup(); vi.restoreAllMocks(); Reflect.deleteProperty(HTMLDialogElement.prototype, 'showModal'); Reflect.deleteProperty(HTMLDialogElement.prototype, 'close') })

const path = '/api/electronic-rentals/18'
const agreement = {
  id: 18, snapshot: { farmName: 'Vườn thử', customerName: 'Chủ vườn', address: 'Cần Thơ', zones: [], surveyZones: [] },
  rentalVnd: 165000, depositVnd: 49500, cropFlexVnd: 16500, balanceVnd: 115500,
  document: { version: 1, sha256: 'published-hash' },
  status: 'WAITING_SIGNATURE', canConfirm: true, canCheckout: false,
}

function renderAgreement(state) {
  const request = vi.spyOn(api, 'request').mockImplementation(async url => url.endsWith('/payments') ? [] : state)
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
  expect(screen.queryByRole('button', { name: 'Tạo link thanh toán' })).toBeNull()
  fireEvent.click(screen.getByRole('checkbox', { name: /Tôi xác nhận đã đọc/ }))
  fireEvent.click(button)
  const dialog = screen.getByRole('dialog')
  fireEvent.click(within(dialog).getByRole('button', { name: 'Đồng ý và xác nhận' }))
  await waitFor(() => expect(request).toHaveBeenCalledWith(path + '/confirm', {
    method: 'POST', toastMessage: 'Đã ký hợp đồng thành công.', body: { version: 1, sha256: 'published-hash', agreed: true },
  }))
})

it('offers checkout when the backend allows payment after acceptance', async () => {
  const request = renderAgreement({ ...agreement, canConfirm: false, canCheckout: true,
    status: 'WAITING_BALANCE', acceptanceId: 12, jobId: 7 })
  const checkout = await screen.findByRole('button', { name: 'Tạo link thanh toán' })
  expect(screen.getByRole('link', { name: 'Xem biên bản nghiệm thu' }).getAttribute('href')).toBe('/app/installation-jobs/7/acceptance?round=12')
  fireEvent.click(checkout)
  await waitFor(() => expect(request).toHaveBeenCalledWith(path + '/checkout', { method: 'POST', body: undefined }))
})
