import { afterEach, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render as renderComponent, screen } from '@testing-library/react'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import InstallationJobsPage, { InstallationJobDetailPage } from '../src/features/installations/pages/InstallationJobsPage'
import JobAssignmentForm from '../src/features/installations/components/JobAssignmentForm'
import InstallationFieldWork from '../src/features/installations/components/InstallationFieldWork'
import { api } from '../src/shared/api'
import { PERMISSIONS as P } from '../src/app/config/permissions'

vi.mock('../src/app/providers/AuthContext', () => ({ useAuth: () => ({ user: { id: 9 }, can: permission => permission === P.INSTALLATIONS_WORK }) }))
afterEach(() => { cleanup(); vi.restoreAllMocks() })
function render(component) { return renderComponent(<MemoryRouter>{component}</MemoryRouter>) }

it('prioritizes pending manual checks and returns to the first one from the checklist', async () => {
  const t = new Date().toISOString()
  const checks = [
    { id: 'boundary', kind: 'boundary', zoneId: 8, required: true, scope: 'Zone B', title: 'Ranh giới' },
    ...Array.from({ length: 6 }, (_, id) => ({ id, required: true, scope: 'Zone B', title: 'Mục ' + id })),
  ]
  vi.spyOn(api, 'request').mockResolvedValue({
    status: 'IN_PROGRESS', canWork: true, serverTime: t, requiresActualBoundary: true,
    trips: [{ id: 1, departedAt: t, arrivedAt: t, installationStartedAt: t, plan: { appointmentAt: t } }],
    zones: [], devices: [], faults: [], requirements: [], reports: [], surveyGeometry: { zones: [{ id: 8 }] },
    verification: { checks, results: [{ id: 0, outcome: 'VERIFIED', verifiedAt: t }] },
  })
  render(<InstallationFieldWork job={{ id: 42 }} showChecklist defaultWork="verification" />)
  const jump = await screen.findByRole('button', { name: /Xác minh thực địa.*Còn 5 mục/ })
  expect(screen.getByRole('button', { name: /Ranh giới thực địa/ })).toBeTruthy()
  expect(screen.getByText('Mục 5')).toBeTruthy()
  fireEvent.click(screen.getByRole('button', { name: 'Trang 2' }))
  expect(screen.getByText('Ranh giới')).toBeTruthy()
  fireEvent.click(jump)
  const first = screen.getByRole('button', { name: 'Xác minh · Zone B · Mục 1' })
  await vi.waitFor(() => expect(document.activeElement).toBe(first))
})

it('starts assigned work with the displayed revision', async () => {
  const row = { id: 3, installationRequestId: 8, technicianId: 9, revision: 2, status: 'ASSIGNED', farmName: 'Rice farm', lines: [], history: [] }
  const request = vi.spyOn(api, 'request').mockImplementation(async (path, options = {}) => options.method === 'POST'
    ? { ...row, revision: 3, status: 'IN_PROGRESS' } : path.endsWith('/3') ? row : { items: [row], pagination: { totalItems: 1 } })
  render(<Routes>
    <Route path="/" element={<InstallationJobsPage />} />
    <Route path="/app/installation-jobs/:jobId" element={<InstallationJobDetailPage />} />
  </Routes>)
  fireEvent.click(await screen.findByRole('link', { name: 'Xem chi tiết' }))
  fireEvent.click(await screen.findByRole('button', { name: 'Bắt đầu lắp đặt' }))
  expect(await screen.findByText('Đã bắt đầu lắp đặt.')).toBeTruthy()
  expect(request).toHaveBeenCalledWith('/api/installation-jobs/3/start', { method: 'POST', body: { expectedRevision: 2 } })
})

it('assigns an active technician and converts the agreed appointment to UTC', async () => {
  vi.spyOn(api, 'get').mockResolvedValue({ items: [{ id: 9, fullName: 'Kỹ thuật viên Linh' }], pagination: { totalItems: 1, totalPages: 1 } })
  const request = vi.spyOn(api, 'request').mockImplementation(async path => path.endsWith('/available-technicians')
    ? { technicians: [{ id: 9, fullName: 'Kỹ thuật viên Linh' }], unavailableTechnicians: [] } : { id: 3 })
  const saved = vi.fn()
  render(<JobAssignmentForm requestId={8} onSaved={saved} />)
  await screen.findByRole('option', { name: 'Kỹ thuật viên Linh' })
  fireEvent.change(screen.getByLabelText('Kỹ thuật viên'), { target: { value: '9' } })
  fireEvent.change(screen.getByLabelText('Lịch hẹn'), { target: { value: '2030-01-15T09:00' } })
  await screen.findByRole('option', { name: 'Kỹ thuật viên Linh' })
  fireEvent.change(screen.getByLabelText('Ghi chú phân công'), { target: { value: 'Customer agreed' } })
  fireEvent.click(screen.getByRole('button', { name: 'Phân công kỹ thuật viên' }))
  await vi.waitFor(() => expect(saved).toHaveBeenCalledWith({ id: 3 }))
  expect(request).toHaveBeenCalledWith('/api/installation-requests/8/jobs', { method: 'POST', toastMessage: 'Đã phân công kỹ thuật viên.', body: { expectedRevision: 0, technicianId: 9, scheduledAt: '2030-01-15T02:00:00.000Z', note: 'Customer agreed' } })
})
