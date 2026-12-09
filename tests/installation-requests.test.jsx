import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render as renderComponent, screen } from '@testing-library/react'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import InstallationRequestsPage, { InstallationRequestDetailPage, LegacyInstallationDossiersPage } from '../src/features/installations/pages/InstallationRequestsPage'
import { api } from '../src/shared/api'

vi.mock('../src/app/providers/AuthContext', () => ({ useAuth: () => ({ can: () => true }) }))
beforeEach(() => vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} }))
afterEach(() => { cleanup(); vi.restoreAllMocks(); vi.unstubAllGlobals() })
function render(path = '/app/installation-requests') {
  return renderComponent(<MemoryRouter initialEntries={[path]}><Routes>
    <Route path="/app/installation-requests" element={<InstallationRequestsPage />} />
    <Route path="/app/installation-requests/:requestId" element={<InstallationRequestDetailPage />} />
    <Route path="/app/installation-requests/dossiers" element={<LegacyInstallationDossiersPage />} />
  </Routes></MemoryRouter>)
}

it('shows submitted evidence and returns a request with its correction reason', async () => {
  const row = { id: 8, consultationId: 42, proposalId: 7, farmId: 3, ownerId: 2, status: 'SUBMITTED', lines: [{ id: 1, deviceType: 'Sensor', quantity: 3, installationLocation: 'North' }], rentalMonths: 6, depositConfirmationNote: 'Bank receipt checked' }
  const request = vi.spyOn(api, 'request').mockImplementation(async (path, options = {}) => options.method === 'POST'
    ? { ...row, status: 'RETURNED', reviewNote: options.body.note } : path.endsWith('/8') ? row : { items: [row], pagination: { totalItems: 1 } })
  const list = '/app/installation-requests?search=Bank&status=SUBMITTED&page=2'
  render(list)
  expect(screen.queryByText('Bank receipt checked')).toBeNull()
  fireEvent.click(await screen.findByRole('link', { name: 'Xem chi tiết yêu cầu #8' }))
  await screen.findByText('Bank receipt checked')
  expect(screen.getByRole('link', { name: 'Yêu cầu lắp đặt' }).getAttribute('href')).toBe(list)
  expect(screen.queryByRole('link', { name: 'Quay lại' })).toBeNull()
  fireEvent.change(screen.getByLabelText('Ghi chú duyệt hoặc lý do trả lại'), { target: { value: 'Clarify location' } })
  fireEvent.click(screen.getByRole('button', { name: 'Trả lại để chỉnh sửa' }))
  expect(await screen.findByText('Đã trả yêu cầu để chỉnh sửa.')).toBeTruthy()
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
  render('/app/installation-requests/dossiers')
  fireEvent.click(await screen.findByRole('button', { name: 'Duyệt hồ sơ #7' }))
  expect((await screen.findByAltText('Ảnh minh chứng 1')).src).toContain(bill.dataBase64)
  expect(screen.getByText(/Proposed owner · waiting@example.com/)).toBeTruthy()
  fireEvent.change(screen.getByLabelText('Ghi chú duyệt hồ sơ'), { target: { value: 'Receipt is illegible' } })
  fireEvent.click(screen.getByRole('button', { name: 'Trả lại hồ sơ' }))
  expect(await screen.findByText('Đã trả hồ sơ để chỉnh sửa.')).toBeTruthy()
  expect(request).toHaveBeenCalledWith('/api/installation-dossiers/7/review', { method: 'POST',
    body: { approve: false, expectedRevision: 2, note: 'Receipt is illegible' } })
})

it('redirects an old requestId query to the detail and keeps list filters', async () => {
  vi.spyOn(api, 'request').mockResolvedValue({ id: 8, lines: [], status: 'SUBMITTED' })
  render('/app/installation-requests?requestId=8&status=SUBMITTED&page=2')
  expect(await screen.findByRole('heading', { name: 'Chi tiết yêu cầu #8' })).toBeTruthy()
  expect(screen.getByRole('link', { name: 'Yêu cầu lắp đặt' }).getAttribute('href')).toBe('/app/installation-requests?status=SUBMITTED&page=2')
})

it('shows the assigned technician, recorded schedule and current work stage on the request', async () => {
  const job = { id: 7, status: 'TRAVELING', technicianName: 'Nguyễn Minh An', scheduledAt: '2090-01-12T03:00:00Z',
    trip: { preparationMinutes: 30, installationMinutes: 90 }, history: [] }
  const request = { id: 8, farmName: 'Trang trại A', status: 'APPROVED', requiresAcceptance: true,
    assignment: { id: job.id, technicianName: job.technicianName } }
  vi.spyOn(api, 'request').mockImplementation(async path => path === '/api/installation-jobs/7' ? job : request)
  render('/app/installation-requests/8')
  expect((await screen.findByRole('link', { name: 'Xem công việc' })).getAttribute('href')).toBe('/app/installation-jobs/7')
  expect(await screen.findByText('Giờ hẹn đã lưu')).toBeTruthy()
  expect(screen.getByText('Nguyễn Minh An')).toBeTruthy()
  expect(screen.getByText('Thực hiện').closest('li').getAttribute('aria-current')).toBe('step')
  expect(screen.queryByRole('button', { name: 'Phân công KTV' })).toBeNull()
  fireEvent.click(screen.getByRole('tab', { name: 'Lịch sử' }))
  expect(await screen.findByText('Chưa có lịch sử phân công.')).toBeTruthy()
  expect(screen.queryByRole('region', { name: 'Người thực hiện' })).toBeNull()
  expect(screen.getByRole('link', { name: 'Yêu cầu lắp đặt' }).getAttribute('href')).toBe('/app/installation-requests')
})
