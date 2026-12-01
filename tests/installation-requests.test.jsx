import { afterEach, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render as renderComponent, screen } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import InstallationRequestsPage from '../src/pages/app/InstallationRequestsPage'
import { api } from '../src/services/api'

vi.mock('../src/context/AuthContext', () => ({ useAuth: () => ({ can: () => true }) }))
afterEach(() => { cleanup(); vi.restoreAllMocks() })
function render(component) { return renderComponent(<MemoryRouter>{component}</MemoryRouter>) }

it('shows submitted evidence and returns a request with its correction reason', async () => {
  const row = { id: 8, consultationId: 42, proposalId: 7, farmId: 3, ownerId: 2, status: 'SUBMITTED', lines: [{ id: 1, deviceType: "Cảm biến", quantity: 3, installationLocation: 'North' }], rentalMonths: 6, depositConfirmationNote: 'Bank receipt checked' }
  const request = vi.spyOn(api, 'request').mockImplementation(async (path, options = {}) => options.method === 'POST'
    ? { ...row, status: 'RETURNED', reviewNote: options.body.note } : path.endsWith('/8') ? row : { items: [row], pagination: { totalItems: 1 } })
  render(<InstallationRequestsPage />)
  fireEvent.click(await screen.findByRole('button', { name: "Mở yêu cầu #8" }))
  await screen.findByText('Bank receipt checked')
  fireEvent.change(screen.getByLabelText("Ghi chú xét duyệt hoặc lý do chỉnh sửa"), { target: { value: 'Clarify location' } })
  fireEvent.click(screen.getByRole('button', { name: "Trả để chỉnh sửa" }))
  expect(await screen.findByText("Đã trả yêu cầu để chỉnh sửa.")).toBeTruthy()
  expect(request).toHaveBeenCalledWith('/api/installation-requests/8/return', { method: 'POST', body: { note: 'Clarify location' } })
})
it('reviews a pending proposal with its original deposit bill and returns it for correction', async () => {
  const row = { id: 7, consultationId: 42, revision: 2, customerName: 'Owner', farmName: 'Orchard' }
  const bill = { contentType: 'image/png', dataBase64: 'YWJj' }
  let pending = true
  const request = vi.spyOn(api, 'request').mockImplementation(async (path, options = {}) => {
    if (path.endsWith('/review') && options.method === 'POST') { pending = false; return { status: 'RETURNED' } }
    if (path === '/api/consultations/42/proposals/7') return { ...row, dossierCustomerName: 'Proposed owner', dossierCustomerEmail: 'waiting@example.com', lines: [], depositBills: [bill] }
    const items = path === '/api/installation-dossiers' && pending ? [row] : []
    return { items, pagination: { totalItems: items.length } }
  })
  render(<InstallationRequestsPage />)
  fireEvent.click(await screen.findByRole('button', { name: "Duyệt hồ sơ #7" }))
  expect((await screen.findByAltText("Ảnh bằng chứng 1")).src).toContain(bill.dataBase64)
  expect(screen.getByText(/Proposed owner · waiting@example.com/)).toBeTruthy()
  fireEvent.change(screen.getByLabelText("Ghi chú duyệt hồ sơ"), { target: { value: 'Receipt is illegible' } })
  fireEvent.click(screen.getByRole('button', { name: "Trả hồ sơ" }))
  expect(await screen.findByText("Đã trả hồ sơ để chỉnh sửa.")).toBeTruthy()
  expect(request).toHaveBeenCalledWith('/api/installation-dossiers/7/review', { method: 'POST',
    body: { approve: false, expectedRevision: 2, note: 'Receipt is illegible' } })
})
