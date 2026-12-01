import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import { afterEach, expect, test, vi } from 'vitest'
import { MemoryRouter } from 'react-router-dom'
import ServiceJobAssignmentForm from '../src/components/app/ServiceJobAssignmentForm'
import ServiceJobsPage from '../src/pages/app/ServiceJobsPage'
import { api } from '../src/services/api'
import { PERMISSIONS as P } from '../src/config/permissions'
const auth = vi.hoisted(() => ({ admin: true }))
vi.mock('../src/context/AuthContext', () => ({ useAuth: () => ({ user: { id: 1 }, can: p => auth.admin && p === P.SERVICE_JOBS_MANAGE }) }))
afterEach(() => { cleanup(); vi.restoreAllMocks(); auth.admin = true })
const job = { id: 8, type: 'MAINTENANCE', status: 'UNASSIGNED', revision: 2, history: [], assignments: [], images: [], rejectedTechnicianIds: [9] }
const available = { technicians: [{ id: 3, fullName: 'Free technician' }] }
function mockRequest(post = async () => job) {
  return vi.spyOn(api, 'request').mockImplementation(async (path, options = {}) => {
    if (options.method === 'POST') return post(path, options)
    if (path.endsWith('available-technicians')) return available
    if (path.endsWith('calendar')) return { installations: [{ id: 42, technicianId: 9, status: 'ASSIGNED', scheduledAt: '2027-01-01T03:00:00Z', endAt: '2027-01-01T05:00:00Z' }], services: [] }
    if (path.endsWith('/plans')) return []
    return { items: [], pagination: { totalItems: 0 } }
  })
}
async function choose() {
  fireEvent.change(screen.getByLabelText("Lịch hẹn"), { target: { value: '2027-01-01T10:00' } })
  await screen.findByRole('option', { name: 'Free technician' })
  fireEvent.change(screen.getByLabelText("Kỹ thuật viên"), { target: { value: '3' } })
  fireEvent.change(screen.getByLabelText("Ghi chú phân công"), { target: { value: 'Preserve draft' } })
}
test('travel changes invalidate selection and query arrival/end plus travel and blacklist context', async () => {
  const request = mockRequest()
  render(<ServiceJobAssignmentForm job={job} onSaved={vi.fn()} />)
  expect(request).not.toHaveBeenCalled()
  await choose()
  fireEvent.change(screen.getByLabelText("Ngày giờ đi"), { target: { value: '2026-12-31T10:00' } })
  expect(screen.getByLabelText("Kỹ thuật viên").value).toBe('')
  await vi.waitFor(() => expect(request).toHaveBeenCalledWith('/api/operations/available-technicians', expect.objectContaining({ query: { from: '2027-01-01T03:00:00.000Z', to: '2027-01-01T05:00:00.000Z', departureAt: '2026-12-31T03:00:00.000Z', returnAt: null, excludeType: 'SERVICE', excludeId: 8 } })))
  expect(screen.getByText(/Đã từ chối công việc này: Kỹ thuật viên #9/)).toBeTruthy()
  expect(await screen.findByText(/MF-02 công việc #42/)).toBeTruthy()
  fireEvent.change(screen.getByLabelText("Ngày giờ về"), { target: { value: '2027-01-01T09:00' } })
  expect(screen.getByRole('button', { name: "Lưu phân công" }).disabled).toBe(true)
  expect(screen.getByText(/(?:Thời gian phải theo thứ tự: đi ≤ đến < hoàn tất ≤ về, trong tối đa 366 ngày\.)/)).toBeTruthy()
})
test('409 keeps draft and requires explicit reload and new selection using latest revision', async () => {
  const saved = vi.fn(); let first = true
  const request = mockRequest(async () => { if (first) { first = false; throw Object.assign(new Error('Job changed'), { status: 409 }) } return { ...job, revision: 5 } })
  const reload = vi.fn(async () => view.rerender(<ServiceJobAssignmentForm job={{ ...job, revision: 4 }} onSaved={saved} onReload={reload} />))
  const view = render(<ServiceJobAssignmentForm job={job} onSaved={saved} onReload={reload} />)
  await choose(); fireEvent.click(screen.getByRole('button', { name: "Lưu phân công" }))
  await screen.findByText('Job changed')
  expect(screen.getByLabelText("Ghi chú phân công").value).toBe('Preserve draft')
  expect(screen.getByRole('button', { name: "Lưu phân công" }).disabled).toBe(true)
  fireEvent.click(screen.getByRole('button', { name: "Tải lại công việc và lịch trống mới nhất" }))
  await vi.waitFor(() => expect(reload).toHaveBeenCalledOnce())
  await vi.waitFor(() => expect(screen.queryByRole('button', { name: "Tải lại công việc và lịch trống mới nhất" })).toBeNull())
  await screen.findByRole('option', { name: 'Free technician' })
  expect(screen.getByLabelText("Kỹ thuật viên").value).toBe('')
  expect(saved).not.toHaveBeenCalled()
  fireEvent.change(screen.getByLabelText("Kỹ thuật viên"), { target: { value: '3' } })
  fireEvent.click(screen.getByRole('button', { name: "Lưu phân công" }))
  await vi.waitFor(() => expect(saved).toHaveBeenCalledOnce())
  expect(request).toHaveBeenCalledWith('/api/service-jobs/8/assignment', expect.objectContaining({ body: expect.objectContaining({ expectedRevision: 4, note: 'Preserve draft' }) }))
})
test('waiting queue scans all API pages and shows unassigned maintenance work', async () => {
  mockRequest()
  const get = vi.spyOn(api, 'get').mockImplementation(async (_, query) => ({ items: query.page === 1 ? [{ ...job, id: 1, status: 'CLOSED' }] : [job], pagination: { totalPages: 2 } }))
  render(<MemoryRouter><ServiceJobsPage /></MemoryRouter>)
  fireEvent.change(screen.getByLabelText("Chế độ xem công việc"), { target: { value: 'WAITING' } })
  expect(await screen.findByRole('button', { name: "Mở công việc dịch vụ #8" })).toBeTruthy()
  expect(screen.queryByRole('button', { name: "Mở công việc dịch vụ #1" })).toBeNull()
  expect(screen.getByText("Chưa xếp lịch")).toBeTruthy()
  expect(get).toHaveBeenCalledTimes(2)
})
test('empty availability does not permit assignment', async () => {
  vi.spyOn(api, 'request').mockResolvedValue({ technicians: [], installations: [], services: [] })
  render(<ServiceJobAssignmentForm job={job} onSaved={vi.fn()} />)
  fireEvent.change(screen.getByLabelText("Lịch hẹn"), { target: { value: '2027-01-01T10:00' } })
  expect(await screen.findByText(/(?:Không có kỹ thuật viên phù hợp còn trống lịch\. Hãy chọn thời gian khác\.)/)).toBeTruthy()
  expect(screen.getByRole('button', { name: "Lưu phân công" }).disabled).toBe(true)
})

test('non-admin does not load or expose the assignment queue', () => {
  auth.admin = false
  mockRequest()
  const get = vi.spyOn(api, 'get')
  render(<MemoryRouter><ServiceJobsPage /></MemoryRouter>)
  expect(screen.queryByLabelText("Chế độ xem công việc")).toBeNull()
  expect(get).not.toHaveBeenCalled()
})
