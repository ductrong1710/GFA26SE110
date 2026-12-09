import { MemoryRouter, Route, Routes } from 'react-router-dom'
import { act, cleanup, fireEvent, render as renderComponent, screen, within } from '@testing-library/react'
import { afterEach, expect, test, vi } from 'vitest'
import ServiceJobAssignmentForm from '../src/features/service-jobs/components/ServiceJobAssignmentForm'
import { api } from '../src/shared/api'
import ServiceJobsPage from '../src/features/service-jobs/pages/ServiceJobsPage'
import { PERMISSIONS as P } from '../src/app/config/permissions'
vi.mock('../src/app/providers/AuthContext', () => ({ useAuth: () => ({ user: { id: 3 }, can: permission => permission === P.SERVICE_JOBS_WORK }) }))
afterEach(() => { cleanup(); vi.restoreAllMocks() })

const availablePath = '/api/operations/available-technicians'
const available = { technicians: [{ id: 3, fullName: 'Kỹ thuật viên An' }], unavailableTechnicians: [] }
const change = (label, value) => fireEvent.change(screen.getByLabelText(label), { target: { value } })
function setSchedule(day) {
  change(/Rời trụ sở/, day + 'T09:00')
  change(/Đến nông trại/, day + 'T10:00')
  change(/Về trụ sở/, day + 'T12:00')
}
function scheduleApi(load = async () => available) {
  vi.spyOn(Date, 'now').mockReturnValue(Date.parse('2026-12-08T00:00:00Z'))
  return vi.spyOn(api, 'request').mockImplementation((path, options) => path === availablePath ? load(options) : Promise.resolve({ id: 8, status: 'PENDING_ACCEPTANCE' }))
}

test('administrator explicitly reopens closed work with a new appointment and revision', async () => {
  const request = scheduleApi()
  const saved = vi.fn()
  render(<ServiceJobAssignmentForm job={{ id: 8, type: 'REPAIR', status: 'CLOSED', technicianId: 3, revision: 12 }} onSaved={saved} />)
  setSchedule('2027-01-01')
  await screen.findByRole('option', { name: 'Kỹ thuật viên An' })
  expect(request).toHaveBeenCalledWith(availablePath, expect.objectContaining({ query: {
    from: '2027-01-01T02:00:00.000Z', fieldAppointment: '2027-01-01T03:00:00.000Z', installationTrip: true, to: '2027-01-01T05:00:00.000Z', excludeType: 'SERVICE', excludeId: 8,
  } }))
  fireEvent.change(screen.getByLabelText('Ghi chú phân công'), { target: { value: 'Fault returned' } })
  fireEvent.click(screen.getByRole('button', { name: 'Mở lại công việc dịch vụ' }))
  await vi.waitFor(() => expect(saved).toHaveBeenCalled())
  expect(request).toHaveBeenCalledWith('/api/service-jobs/8/assignment', { method: 'POST', body: {
    type: 'REPAIR', technicianId: 3, expectedRevision: 12, note: 'Fault returned', departureAt: '2027-01-01T02:00:00.000Z', scheduledAt: '2027-01-01T03:00:00.000Z', scheduledEndAt: '2027-01-01T05:00:00.000Z', reopen: true,
  } })
})

test('administrator creates a typed service appointment linked to the incident', async () => {
  const request = scheduleApi()
  const saved = vi.fn()
  render(<ServiceJobAssignmentForm incidentId={5} onSaved={saved} />)
  setSchedule('2027-01-01')
  change(/Về trụ sở/, '2027-01-02T10:00')
  await screen.findByRole('option', { name: 'Kỹ thuật viên An' })
  change('Kỹ thuật viên', '3')
  fireEvent.change(screen.getByLabelText('Ghi chú phân công'), { target: { value: 'Check motor' } })
  fireEvent.click(screen.getByRole('button', { name: 'Tạo công việc dịch vụ' }))
  await vi.waitFor(() => expect(saved).toHaveBeenCalledWith({ id: 8, status: 'PENDING_ACCEPTANCE' }))
  expect(request).toHaveBeenCalledWith('/api/device-incidents/5/jobs', { method: 'POST', toastMessage: 'Đã tạo công việc dịch vụ.', body: { type: 'REPAIR', technicianId: 3, expectedRevision: 0, note: 'Check motor', departureAt: '2027-01-01T02:00:00.000Z', scheduledAt: '2027-01-01T03:00:00.000Z', scheduledEndAt: '2027-01-02T03:00:00.000Z' } })
})

test('rejects past appointments and reversed or overlong windows before looking up staff', () => {
  const request = scheduleApi()
  render(<ServiceJobAssignmentForm incidentId={5} />)
  setSchedule('2026-12-07')
  expect(screen.getByRole('alert').textContent).toMatch(/tương lai/)
  change(/Rời trụ sở/, '2027-01-01T09:00')
  change(/Đến nông trại/, '2027-01-01T10:00')
  change(/Về trụ sở/, '2027-01-01T09:59')
  expect(screen.getByRole('alert').textContent).toMatch(/thứ tự giờ/)
  change(/Về trụ sở/, '2027-01-02T10:01')
  expect(screen.getByRole('alert').textContent).toMatch(/24 giờ/)
  expect(screen.getByRole('button', { name: 'Tạo công việc dịch vụ' }).disabled).toBe(true)
  expect(request).not.toHaveBeenCalled()
})

test('ignores a superseded lookup and clears a selection that became unavailable', async () => {
  const stale = Promise.withResolvers()
  const request = scheduleApi(async ({ query }) => {
    if (query.from.includes('01-02')) return stale.promise
    if (query.from.includes('01-03')) return { technicians: [], unavailableTechnicians: [
      { id: 3, fullName: 'Kỹ thuật viên An', reason: 'Kỹ thuật viên còn chuyến chưa xác nhận về HQ.' },
    ] }
    return available
  })
  render(<ServiceJobAssignmentForm incidentId={5} />)
  setSchedule('2027-01-01')
  await screen.findByRole('option', { name: 'Kỹ thuật viên An' })
  change('Kỹ thuật viên', '3')
  setSchedule('2027-01-02')
  expect(screen.getByLabelText('Kỹ thuật viên').disabled).toBe(true)
  setSchedule('2027-01-03')
  await screen.findByText(/Không có kỹ thuật viên rảnh/)
  expect(request.mock.calls[1][1].signal.aborted).toBe(true)
  await act(async () => stale.resolve(available))
  expect(screen.queryByRole('option', { name: 'Kỹ thuật viên An' })).toBeNull()
  expect(screen.getByText(/chưa xác nhận về HQ/)).toBeTruthy()
  setSchedule('2027-01-04')
  await screen.findByRole('option', { name: 'Kỹ thuật viên An' })
  expect(screen.getByLabelText('Kỹ thuật viên').value).toBe('')
})

test('technician starts the assigned service job with the current revision', async () => {
  const job = { id: 8, technicianId: 3, revision: 1, type: 'REPAIR', status: 'ASSIGNED', history: [], images: [] }
  const request = vi.spyOn(api, 'request').mockImplementation(async (path, options = {}) => options.method === 'POST'
    ? { ...job, status: 'IN_PROGRESS', revision: 2 } : path.endsWith('/plans') ? [] : path.endsWith('/8') ? job : { items: [job], pagination: { totalItems: 1 } })
  renderJobs('/app/service-jobs?page=2')
  fireEvent.click(await screen.findByRole('link', { name: 'Mở công việc dịch vụ #8' }))
  fireEvent.click(await screen.findByRole('button', { name: 'Bắt đầu công việc dịch vụ' }))
  await vi.waitFor(() => expect(screen.queryByRole('button', { name: 'Bắt đầu công việc dịch vụ' })).toBeNull())
  expect(request).toHaveBeenCalledWith('/api/service-jobs/8/start', { method: 'POST', body: { expectedRevision: 1 } })
  expect(screen.getByRole('link', { name: 'Danh sách công việc dịch vụ' }).getAttribute('href')).toBe('/app/service-jobs?page=2')
})

test('a report conflict preserves signed evidence until the technician reads the job and submits again', async () => {
  let job = { id: 8, technicianId: 3, revision: 4, type: 'REPAIR', status: 'REWORK', history: [], images: [] }
  const request = vi.spyOn(api, 'request').mockImplementation(async (path, options = {}) => {
    if (options.method === 'POST') {
      if (options.body.expectedRevision === 4) {
        job = { ...job, revision: 5 }
        throw Object.assign(new Error('Công việc đã thay đổi.'), { status: 409 })
      }
      job = { ...job, revision: 6, status: 'REPORT_SUBMITTED' }
      return { id: 20, revision: 2 }
    }
    if (path.endsWith('/plans')) return [{ id: 1, status: 'EXECUTED' }]
    if (path.endsWith('/8')) return job
    return { items: path.endsWith('/reports') ? [] : [job], pagination: { totalItems: 1 } }
  })
  renderJobs('/app/service-jobs/8')
  await screen.findByRole('button', { name: 'Gửi báo cáo dịch vụ' })
  for (const label of ['Nguyên nhân', 'Công việc đã thực hiện', 'Linh kiện đã sử dụng', 'Kết quả kiểm tra', 'Ghi chú'])
    fireEvent.change(screen.getByLabelText(label), { target: { value: 'Recorded work' } })
  for (const label of ['Kết nối', 'Vận hành']) fireEvent.change(screen.getByLabelText(label), { target: { value: 'true' } })
  const handover = within(screen.getByRole('group', { name: 'Biên bản bàn giao dịch vụ đã ký' }))
  fireEvent.change(handover.getByLabelText('Thêm ảnh minh chứng'), { target: { files: [new File(['signed'], 'signed.jpg', { type: 'image/jpeg' })] } })
  await handover.findByAltText('Ảnh minh chứng 1')
  fireEvent.click(screen.getByRole('button', { name: 'Gửi báo cáo dịch vụ' }))
  const refresh = await screen.findByRole('button', { name: 'Đọc lại công việc và phương án hiện tại' })
  expect(screen.getByRole('button', { name: 'Gửi báo cáo dịch vụ' }).matches(':disabled')).toBe(true)
  fireEvent.click(refresh)
  await vi.waitFor(() => expect(screen.getByRole('button', { name: 'Gửi báo cáo dịch vụ' }).matches(':disabled')).toBe(false))
  expect(screen.getByLabelText('Nguyên nhân').value).toBe('Recorded work')
  expect(screen.getByAltText('Ảnh minh chứng 1')).toBeTruthy()
  expect(request.mock.calls.filter(([, options]) => options?.method === 'POST')).toHaveLength(1)
  fireEvent.click(screen.getByRole('button', { name: 'Gửi báo cáo dịch vụ' }))
  await vi.waitFor(() => expect(screen.queryByRole('button', { name: 'Gửi báo cáo dịch vụ' })).toBeNull())
  expect(request).toHaveBeenCalledWith('/api/service-jobs/8/reports', expect.objectContaining({ body: expect.objectContaining({
    expectedRevision: 5, signedHandover: [{ contentType: 'image/jpeg', dataBase64: btoa('signed') }] }) }))
})

function render(component) { return renderComponent(<MemoryRouter>{component}</MemoryRouter>) }

function renderJobs(url) {
  return renderComponent(<MemoryRouter initialEntries={[url]}><Routes>
    <Route path="/app/service-jobs" element={<ServiceJobsPage />} />
    <Route path="/app/service-jobs/:id" element={<ServiceJobsPage />} />
  </Routes></MemoryRouter>)
}

test('opens the service job linked from maintenance history', async () => {
  const job = { id: 8, technicianId: 3, revision: 1, type: 'MAINTENANCE', status: 'ASSIGNED', history: [], images: [] }
  const request = vi.spyOn(api, 'request').mockImplementation(async path => path.endsWith('/plans') ? [] : path === '/api/service-jobs/8' ? job : { items: [], pagination: { totalItems: 0 } })
  renderJobs('/app/service-jobs?jobId=8')
  expect(await screen.findByRole('button', { name: 'Bắt đầu công việc dịch vụ' })).toBeTruthy()
  expect(request).toHaveBeenCalledWith('/api/service-jobs/8', expect.objectContaining({ signal: expect.any(AbortSignal) }))
  expect(request).not.toHaveBeenCalledWith('/api/service-jobs', expect.anything())
})
