import { MemoryRouter } from 'react-router-dom'
import { cleanup, fireEvent, render as renderComponent, screen, within } from '@testing-library/react'
import { afterEach, expect, test, vi } from 'vitest'
import ServiceJobAssignmentForm from '../src/components/app/ServiceJobAssignmentForm'
import { api } from '../src/services/api'
import ServiceJobsPage from '../src/pages/app/ServiceJobsPage'
import { PERMISSIONS as P } from '../src/config/permissions'
vi.mock('../src/context/AuthContext', () => ({ useAuth: () => ({ user: { id: 3 }, can: permission => permission === P.SERVICE_JOBS_WORK }) }))
afterEach(() => { cleanup(); vi.restoreAllMocks() })

test('administrator explicitly reopens closed work with a new appointment and revision', async () => {
  vi.spyOn(api, 'get').mockResolvedValue({ items: [{ id: 3, fullName: 'Assigned technician' }], pagination: { totalPages: 1 } })
  const request = vi.spyOn(api, 'request').mockImplementation(async (path, options) => options?.method === 'POST' ? { id: 8, status: 'ASSIGNED' } : path.endsWith('available-technicians') ? { technicians: [{ id: 3, fullName: 'Assigned technician' }] } : { installations: [], services: [] })
  const saved = vi.fn()
  render(<ServiceJobAssignmentForm job={{ id: 8, type: 'REPAIR', status: 'CLOSED', technicianId: 3, revision: 12 }} onSaved={saved} />)
  fireEvent.change(screen.getByLabelText("Lịch hẹn"), { target: { value: '2027-01-01T10:00' } })
  await screen.findByRole('option', { name: 'Assigned technician' })
  fireEvent.change(screen.getByLabelText("Kỹ thuật viên"), { target: { value: '3' } })
  fireEvent.change(screen.getByLabelText("Ghi chú phân công"), { target: { value: 'Fault returned' } })
  fireEvent.click(screen.getByRole('button', { name: "Mở lại công việc dịch vụ" }))
  await vi.waitFor(() => expect(saved).toHaveBeenCalled())
  expect(request).toHaveBeenCalledWith('/api/service-jobs/8/assignment', { method: 'POST', body: {
    type: 'REPAIR', technicianId: 3, expectedRevision: 12, note: 'Fault returned', scheduledAt: '2027-01-01T03:00:00.000Z', scheduledEndAt: '2027-01-01T05:00:00.000Z', departureAt: null, returnAt: null, reopen: true,
  } })
})

test('administrator creates a typed service appointment linked to the incident', async () => {
  vi.spyOn(api, 'get').mockResolvedValue({ items: [{ id: 3, fullName: 'Assigned technician' }], pagination: { totalPages: 1 } })
  const request = vi.spyOn(api, 'request').mockImplementation(async (_, options) => options?.method === 'POST' ? { id: 8 } : { technicians: [{ id: 3, fullName: 'Assigned technician' }] })
  const saved = vi.fn()
  render(<ServiceJobAssignmentForm incidentId={5} onSaved={saved} />)
  fireEvent.change(screen.getByLabelText("Lịch hẹn"), { target: { value: '2027-01-01T10:00' } })
  await screen.findByRole('option', { name: 'Assigned technician' })
  fireEvent.change(screen.getByLabelText("Kỹ thuật viên"), { target: { value: '3' } })
  fireEvent.change(screen.getByLabelText("Ghi chú phân công"), { target: { value: 'Check motor' } })
  fireEvent.click(screen.getByRole('button', { name: "Tạo công việc dịch vụ" }))
  await vi.waitFor(() => expect(saved).toHaveBeenCalledWith({ id: 8 }))
  expect(request).toHaveBeenCalledWith('/api/device-incidents/5/jobs', { method: 'POST', toastMessage: "Đã tạo công việc dịch vụ.", body: { type: 'REPAIR', technicianId: 3, expectedRevision: 0, note: 'Check motor', scheduledAt: '2027-01-01T03:00:00.000Z', scheduledEndAt: '2027-01-01T05:00:00.000Z', departureAt: null, returnAt: null } })
})

test('technician starts the assigned service job with the current revision', async () => {
  const job = { id: 8, technicianId: 3, revision: 1, type: 'REPAIR', status: 'ACCEPTED', currentAssignment: { id: 15, isCurrent: true, technicianId: 3, decision: 'ACCEPTED' }, assignmentActions: ['START'], history: [], images: [] }
  const request = vi.spyOn(api, 'request').mockImplementation(async (path, options = {}) => options.method === 'POST'
    ? { ...job, status: 'IN_PROGRESS', revision: 2 } : (path.endsWith('/plans') || path.endsWith('/reschedule-requests')) ? [] : path.endsWith('/8') ? job : { items: [job], pagination: { totalItems: 1 } })
  render(<ServiceJobsPage />)
  fireEvent.click(await screen.findByRole('button', { name: "Mở công việc dịch vụ #8" }))
  fireEvent.click(await screen.findByRole('button', { name: "Bắt đầu công việc dịch vụ" }))
  await vi.waitFor(() => expect(screen.queryByRole('button', { name: "Bắt đầu công việc dịch vụ" })).toBeNull())
  expect(request).toHaveBeenCalledWith('/api/service-jobs/8/start', { method: 'POST', body: { expectedRevision: 1 } })
})

test('service report submission refreshes the selected job and removes the submitted form', async () => {
  vi.spyOn(api, 'get').mockResolvedValue({ items: [], pagination: { totalPages: 1 } })
  let job = { id: 8, technicianId: 3, revision: 4, type: 'REPAIR', status: 'REWORK', history: [], images: [] }
  const request = vi.spyOn(api, 'request').mockImplementation(async (path, options = {}) => {
    if (options.method === 'POST') { job = { ...job, revision: 5, status: 'REPORT_SUBMITTED' }; return { id: 20, revision: 2 } }
    if (path === '/api/public-components' || path.endsWith('/supply-requests') || path.endsWith('/reschedule-requests')) return []
    if (path.endsWith('/plans')) return [{ id: 1, status: 'EXECUTED' }]
    if (path.endsWith('/8')) return job
    return { items: path.endsWith('/reports') ? [] : [job], pagination: { totalItems: 1 } }
  })
  render(<ServiceJobsPage />)
  fireEvent.click(await screen.findByRole('button', { name: "Mở công việc dịch vụ #8" }))
  await screen.findByRole('button', { name: "Gửi báo cáo dịch vụ" })
  for (const label of ["Nguyên nhân", "Công việc đã thực hiện", "Linh kiện đã sử dụng", "Kết quả kiểm tra", "Ghi chú"])
    fireEvent.change(screen.getByLabelText(label), { target: { value: 'Recorded work' } })
  for (const label of ["Kết nối", "Vận hành"]) fireEvent.change(screen.getByLabelText(label), { target: { value: 'true' } })
  const handover = within(screen.getByRole('group', { name: "Biên bản bàn giao dịch vụ đã ký" }))
  fireEvent.change(handover.getByLabelText("Thêm ảnh bằng chứng"), { target: { files: [new File(['signed'], 'signed.jpg', { type: 'image/jpeg' })] } })
  await handover.findByAltText("Ảnh bằng chứng 1")
  fireEvent.click(screen.getByRole('button', { name: "Gửi báo cáo dịch vụ" }))
  await vi.waitFor(() => expect(request).toHaveBeenCalledWith('/api/service-jobs/8/reports', expect.objectContaining({ method: 'POST' })))
  await vi.waitFor(() => expect(screen.queryByRole('button', { name: "Gửi báo cáo dịch vụ" })).toBeNull())
  expect(request).toHaveBeenCalledWith('/api/service-jobs/8/reports', expect.objectContaining({ body: expect.objectContaining({ expectedRevision: 4 }) }))
})

function render(component) { return renderComponent(<MemoryRouter>{component}</MemoryRouter>) }

test('opens the service job linked from maintenance history', async () => {
  const job = { id: 8, technicianId: 3, revision: 1, type: 'MAINTENANCE', status: 'ACCEPTED', currentAssignment: { id: 15, isCurrent: true, technicianId: 3, decision: 'ACCEPTED' }, assignmentActions: ['START'], history: [], images: [] }
  const request = vi.spyOn(api, 'request').mockImplementation(async path => (path.endsWith('/plans') || path.endsWith('/reschedule-requests')) ? [] : path === '/api/service-jobs/8' ? job : { items: [], pagination: { totalItems: 0 } })
  renderComponent(<MemoryRouter initialEntries={['/app/service-jobs?jobId=8']}><ServiceJobsPage /></MemoryRouter>)
  expect(await screen.findByRole('button', { name: "Bắt đầu công việc dịch vụ" })).toBeTruthy()
  expect(request).toHaveBeenCalledWith('/api/service-jobs/8', expect.objectContaining({ signal: expect.any(AbortSignal) }))
})
