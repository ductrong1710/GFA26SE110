import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import InstallationAcceptancePage from '../src/features/installations/pages/InstallationAcceptancePage'
import { api } from '../src/shared/api'
import { ApiError } from '../src/shared/api/apiClient'

vi.mock('../src/app/providers/AuthContext', () => ({
  useAuth: () => ({ can: () => true, canAny: () => true, activeRole: 'FARM_OWNER' }),
}))

beforeEach(() => {
  HTMLDialogElement.prototype.showModal = function () { this.setAttribute('open', '') }
  HTMLDialogElement.prototype.close = function () { this.removeAttribute('open') }
})
afterEach(() => { cleanup(); vi.restoreAllMocks() })

function view(revision, outcome = 'Open') {
  const round = { id: revision, reportRevision: revision, outcome, serialIds: [] }
  return { requestId: 3, farmName: 'Vườn mẫu', customerName: 'Chủ vườn', address: 'Địa chỉ mẫu',
    jobStatus: outcome === 'Accepted' ? 'AWAITING_RENTAL_BALANCE' : 'AWAITING_CUSTOMER_ACCEPTANCE',
    canDecide: outcome === 'Open', round, history: [round], zones: [], devices: [], requirements: [],
    installationImages: [], complaintImages: [] }
}

function showPage() {
  render(<MemoryRouter initialEntries={['/app/installation-jobs/7/acceptance']}><Routes>
    <Route path="/app/installation-jobs/:jobId/acceptance" element={<InstallationAcceptancePage />} />
  </Routes></MemoryRouter>)
}

async function confirm() {
  fireEvent.click(await screen.findByRole('button', { name: 'Xác nhận nghiệm thu' }))
  const dialog = within(await screen.findByRole('dialog'))
  const submit = dialog.getByRole('button', { name: 'Xác nhận nghiệm thu' })
  expect(submit.disabled).toBe(true)
  fireEvent.click(dialog.getByRole('checkbox', { name: /đồng ý nghiệm thu/ }))
  fireEvent.click(submit)
}

it('requires consent and submits the report version before showing the result', async () => {
  let state = view(5)
  vi.spyOn(api, 'get').mockImplementation(async () => state)
  const action = vi.spyOn(api, 'request').mockImplementation(async url => {
    if (url === '/api/electronic-rentals') return [{ id: 42, requestId: 3 }]
    state = view(5, 'Accepted')
  })
  showPage()
  await confirm()
  const contract = await screen.findByRole('link', { name: 'Xem hợp đồng và tình trạng thanh toán' })
  await waitFor(() => expect(contract.getAttribute('href')).toBe('/app/rental-contracts/electronic/42'))
  expect(screen.queryByRole('button', { name: 'Xác nhận nghiệm thu' })).toBeNull()
  expect(action).toHaveBeenCalledWith('/api/installation-acceptances/7/decision',
    expect.objectContaining({ method: 'POST', body: expect.objectContaining({ roundId: 5, reportRevision: 5, agree: true }) }))
})

it('reloads the latest report after an acceptance conflict', async () => {
  let state = view(5)
  vi.spyOn(api, 'get').mockImplementation(async () => state)
  vi.spyOn(api, 'request').mockImplementation(async () => {
    state = view(6)
    throw new ApiError('Báo cáo đã thay đổi.', 409)
  })
  showPage()
  await confirm()
  expect(await screen.findByText(/Đã tải lại phiên bản mới nhất/)).toBeTruthy()
  expect(await screen.findByText(/Báo cáo phiên bản 6/)).toBeTruthy()
})
