import SurveyVerificationsPage from '../src/features/installations/pages/SurveyVerificationsPage'
import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen, within } from '@testing-library/react'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import { ConsultationHistory } from '../src/features/consultations/components/ConsultationHistory'
import PaidInstallationDossier from '../src/features/installations/components/PaidInstallationDossier'
import InstallationJobsPage, { InstallationJobDetailPage } from '../src/features/installations/pages/InstallationJobsPage'
import JobAssignmentForm from '../src/features/installations/components/JobAssignmentForm'
import InstallationFieldWork from '../src/features/installations/components/InstallationFieldWork'
import { DeviceGroups } from '../src/features/installations/components/InstallationDeviceGroups'
import { DeviceIdentifier } from '../src/shared/components/DeviceIdentifier'
import { api } from '../src/shared/api'
import { PERMISSIONS as P } from '../src/app/config/permissions'

vi.mock('../src/features/consultations/components/SiteVisitRouteMap', () => ({
  default: ({ origin, destination }) => <div>{origin && 'Điểm A'}{destination && 'Điểm B'}</div>,
  routeDistance: meters => `${meters / 1000} km`,
  routeDuration: seconds => `${seconds / 60} phút`,
}))
vi.mock('../src/app/providers/AuthContext', () => ({ useAuth: () => ({ user: { id: 9 }, can: permission => permission === P.INSTALLATIONS_WORK }) }))
beforeEach(() => {
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} })
  HTMLDialogElement.prototype.showModal = function () { this.setAttribute('open', '') }
  HTMLDialogElement.prototype.close = function () { this.removeAttribute('open') }
})
afterEach(() => {
  cleanup()
  vi.restoreAllMocks()
  vi.unstubAllGlobals()
})

it('distinguishes automatic installation history from administrator recovery', () => {
  render(<ConsultationHistory row={{ history: [
    { id: 1, action: 'INSTALLATION_APPROVED', userId: null, createdAt: '2026-12-14T10:00:00Z' },
    { id: 2, action: 'CUSTOMER_BOUND', userId: 8, actorName: 'Admin 8', createdAt: '2026-12-14T10:01:00Z' },
  ] }} />)
  expect(screen.getByText('Thực hiện bởi: Hệ thống')).toBeTruthy()
  expect(screen.getByText('Thực hiện bởi: Admin 8')).toBeTruthy()
})

it.each([true, false])('only offers recovery for an unconfirmed paid snapshot (confirmed %s)', async initial => {
  let confirmed = initial
  const request = vi.spyOn(api, 'request').mockImplementation(async (_, options) => {
    if (options.method === 'POST') { confirmed = true; return { installationRequestId: 12 } }
    return {
      revision: 1, status: confirmed ? 'CONFIRMED' : 'WAITING_CONFIRMATION', installationRequestId: confirmed ? 12 : null,
      customerName: 'Chủ vườn', accountStatus: 'NEW', farms: [],
      survey: { farmName: 'Vườn mẫu', zones: [{ key: 'zone', name: 'Khu A', crop: 'Mít' }] },
      zones: [{ sourceZoneKey: 'zone', surveyZoneId: 4, name: 'Khu A', rentalMonths: 3, rentalTotalVnd: 165000,
        devices: [{ snapshot: { quantity: 1, sku: 'DHT11', productName: 'Cảm biến', monthlyRentVnd: 55000 } }] }],
      payment: { amountPaidVnd: 66000, orderCode: '1234' },
    }
  })
  render(<MemoryRouter><PaidInstallationDossier proposalId={7} onConfirmed={() => {}} /></MemoryRouter>)
  expect(await screen.findByText('66.000 VNĐ')).toBeTruthy()
  if (initial) {
    expect(screen.queryByRole('button', { name: 'Xác nhận hồ sơ lắp đặt' })).toBeNull()
    expect(screen.getByRole('link', { name: 'Mở yêu cầu lắp đặt' })).toBeTruthy()
    expect(request).toHaveBeenCalledTimes(1)
    return
  }
  fireEvent.click(screen.getByRole('button', { name: 'Xác nhận hồ sơ lắp đặt' }))
  const dialog = await screen.findByRole('dialog')
  expect(within(dialog).queryByRole('combobox')).toBeNull()
  fireEvent.click(within(dialog).getByRole('button', { name: 'Xác nhận hồ sơ', exact: true }))
  expect(await screen.findByRole('link', { name: 'Mở yêu cầu lắp đặt' })).toBeTruthy()
  expect(request).toHaveBeenCalledWith('/api/installation-dossiers/7/confirm-paid', {
    method: 'POST', retry: false, body: { expectedRevision: 1 },
  })
})

it('keeps the refusal reason required and submits the current assignment revision', async () => {
  const row = { id: 3, technicianId: 9, revision: 2, status: 'PENDING_ACCEPTANCE', lines: [], history: [],
    acceptanceDeadlineAt: new Date(Date.now() + 600000).toISOString() }
  const request = vi.spyOn(api, 'request').mockImplementation(async (_, options = {}) => {
    if (options.method === 'POST') { row.status = 'DECLINED'; return null }
    return { ...row }
  })
  render(<MemoryRouter initialEntries={['/app/installation-jobs/3']}><Routes>
    <Route path="/app/installation-jobs/:jobId" element={<InstallationJobDetailPage />} />
  </Routes></MemoryRouter>)
  fireEvent.click(await screen.findByRole('button', { name: 'Từ chối' }))
  expect(screen.getByText('Email').nextElementSibling.textContent).toBe('Chưa cung cấp')
  const confirm = screen.getByRole('button', { name: 'Xác nhận từ chối' })
  expect(confirm.disabled).toBe(true)
  fireEvent.change(screen.getByLabelText('Lý do từ chối'), { target: { value: 'Trùng lịch' } })
  fireEvent.click(confirm)
  expect(await screen.findByText('Đã từ chối nhiệm vụ.')).toBeTruthy()
  expect(request).toHaveBeenCalledWith('/api/installation-jobs/3/assignment-response', {
    method: 'POST', retry: false, body: { expectedRevision: 2, accept: false, reason: 'Trùng lịch' },
  })
})

it('accepts a pending assignment using its revision and does not offer to start installation', async () => {
  const row = { id: 3, survey: { email: 'contact@example.test', zones: [] },
    progress: { stage: 'INTAKE', responsible: 'KTV', instruction: 'Phản hồi phân công trước hạn.' }, technicianId: 9, revision: 2, status: 'PENDING_ACCEPTANCE', lines: [], history: [],
    acceptanceDeadlineAt: new Date(Date.now() + 600000).toISOString() }
  const request = vi.spyOn(api, 'request').mockImplementation(async (path, options = {}) => {
    if (options.method === 'POST') { row.status = 'ACCEPTED'; row.progress.stage = 'PREPARATION'; return null }
    if (path.endsWith('/stock-preparation')) return { jobId: row.id, jobRevision: row.revision, jobStatus: row.status, requirements: [], types: [], history: [] }
    return path.endsWith('/3') ? { ...row } : { items: [{ ...row }], pagination: { totalItems: 1 } }
  })
  render(<MemoryRouter><Routes>
    <Route path="/" element={<InstallationJobsPage />} />
    <Route path="/app/installation-jobs/:jobId" element={<InstallationJobDetailPage />} />
  </Routes></MemoryRouter>)
  fireEvent.click(await screen.findByRole('link', { name: 'Chi tiết' }))
  const response = within(await screen.findByRole('region', { name: 'Phản hồi công việc' }))
  const progress = screen.getByRole('region', { name: 'Tiến trình lắp đặt' })
  const contact = screen.getByRole('region', { name: 'Thông tin khách hàng' })
  const card = screen.getByRole('region', { name: 'Chi tiết công việc lắp đặt' })
  expect(card.contains(progress) && card.contains(contact)).toBe(true)
  expect(screen.queryByText(/Phản hồi phân công trước hạn/)).toBeNull()
  const jobTitle = within(card).getByText('Công việc lắp đặt #3')
  expect(jobTitle.compareDocumentPosition(progress) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy()
  expect(progress.compareDocumentPosition(contact) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy()
  expect(response.getByRole('timer').textContent).toMatch(/^00:\d{2}:\d{2}$/)
  expect(response.getByText('Hạn tiếp nhận')).toBeTruthy()
  expect(screen.getByRole('link', { name: 'contact@example.test' }).getAttribute('href')).toBe('mailto:contact@example.test')
  expect(response.getByRole('button', { name: 'Từ chối' })).toBeTruthy()
  fireEvent.click(response.getByRole('button', { name: 'Chấp nhận' }))
  expect(await screen.findByText('Đã tiếp nhận nhiệm vụ. Chờ chuẩn bị thiết bị.')).toBeTruthy()
  expect(await screen.findByRole('heading', { name: 'Nhận thiết bị' })).toBeTruthy()
  expect(screen.queryByRole('button', { name: 'Bắt đầu lắp đặt' })).toBeNull()
  expect(request).toHaveBeenCalledWith('/api/installation-jobs/3/assignment-response', {
    method: 'POST', retry: false, body: { expectedRevision: 2, accept: true, reason: null },
  })
})

it.each([['stock', 1], ['intake', 0]])('opens the %s notification step on an advanced job', async (work, index) => {
  const job = { id: 3, technicianId: 9, revision: 4, status: 'READY_TO_TRAVEL', lines: [], history: [],
    acceptanceDeadlineAt: '2090-01-12T02:25:00Z' }
  const stock = { jobId: 3, jobRevision: 4, jobStatus: job.status, requirements: [], types: [], history: [],
    report: { version: 2, status: 'Approved', entries: [] } }
  vi.spyOn(api, 'request').mockImplementation(async path => path.endsWith('/stock-preparation') ? stock : job)
  render(<MemoryRouter initialEntries={['/app/installation-jobs/3?work=' + work]}><Routes>
    <Route path="/app/installation-jobs/:jobId" element={<InstallationJobDetailPage />} />
  </Routes></MemoryRouter>)
  const steps = within(await screen.findByRole('region', { name: 'Tiến trình lắp đặt' })).getAllByRole('button')
  expect(steps[index].getAttribute('aria-current')).toBe('step')
  if (work === 'stock') expect(await screen.findByText('Đã xuất kho')).toBeTruthy()
  fireEvent.click(screen.getByRole('button', { name: 'Về bước hiện tại' }))
  expect(steps[2].getAttribute('aria-current')).toBe('step')
})

it('shortens long spare serials but copies the full code and reveals it on clipboard failure', async () => {
  const serial = 'PILOT-SENSOR-GW-01-123-0002'
  const writeText = vi.fn().mockResolvedValueOnce(undefined).mockRejectedValueOnce(new Error('Denied'))
  vi.stubGlobal('navigator', { clipboard: { writeText } })
  render(<DeviceIdentifier inline label="Số sê-ri" value={serial} />)
  expect(screen.getByText('PILOT-SE…123-0002').title).toBe(serial)
  const copy = screen.getByRole('button', { name: 'Sao chép Số sê-ri ' + serial })
  fireEvent.click(copy)
  await screen.findByText('Đã sao chép.')
  expect(writeText).toHaveBeenCalledWith(serial)
  fireEvent.click(copy)
  await screen.findByText(/sao chép mã thủ công/)
  expect(screen.getByText(serial)).toBeTruthy()
})

it('opens only the selected Farm device in a dialog and restores focus when closed', () => {
  const devices = ['UAV', 'Gateway'].map((name, index) => ({
    name, equipmentScope: 'FARM', zoneId: null, lineId: index + 1, serialId: index + 1,
    sku: 'SKU-' + index, serial: 'SN-' + index, hardwareCode: 'IoT-' + index, quantity: 1,
  }))
  render(<DeviceGroups zones={[]} devices={devices} requirements={devices} />)
  const buttons = screen.getAllByRole('button', { name: 'Xem thông tin thiết bị' })
  for (const [index, button] of buttons.entries()) {
    button.focus()
    fireEvent.click(button)
    const dialog = within(screen.getByRole('dialog', { name: 'Thông tin thiết bị' }))
    expect(dialog.getByText(devices[index].serial)).toBeTruthy()
    expect(dialog.getByText(devices[index].hardwareCode)).toBeTruthy()
    expect(dialog.queryByText(devices[1 - index].serial)).toBeNull()
    fireEvent.click(dialog.getByRole('button', { name: 'Đóng hộp thoại' }))
    expect(screen.queryByRole('dialog')).toBeNull()
    expect(document.activeElement).toBe(button)
  }
})

it('separates sensor readings from gateway checks and uses only confirmed actual zone shapes', () => {
  const rows = ['SENSOR_GATEWAY', 'SENSOR'].map((deploymentRole, i) => ({
    deploymentRole, lineId: i + 1, serialId: i + 10, zoneId: 3, name: deploymentRole, sku: 'TEST-' + i,
    serial: 'SN' + i, positionConfirmed: true, passed: i === 1, readings: [], quantity: 1,
  }))
  const panel = confirmedOnSite => <DeviceGroups zones={[{ id: 3, name: 'Zone A' }]} devices={rows} requirements={rows}
    requiresActualBoundary sampleBasis actualGeometry={{ zones: [{ zoneId: 3, shape: { confirmedOnSite, boundary: {} } }] }} />
  const root = render(panel(true))
  expect(screen.getByText(/Cảm biến nhận dữ liệu 1\/1/)).toBeTruthy()
  expect(screen.getAllByText('Đã xác nhận').every(label => label.dataset.tone === 'success')).toBe(true)
  expect(screen.getByText(/Gateway đang chờ kết nối/).dataset.tone).toBe('warning')
  expect(screen.getByText('Đã nhận dữ liệu giả lập').dataset.tone).toBe('info')
  expect(screen.getByText('Ranh giới đã xác nhận')).toBeTruthy()
  root.rerender(panel(false))
  expect(screen.getByText(/Cần lưu và xác nhận ranh giới/)).toBeTruthy()
  root.rerender(<DeviceGroups zones={[{ id: 3, name: 'Zone A' }]} requirements={rows}
    devices={[{ ...rows[0], positionConfirmed: false }, { ...rows[1], passed: false, readings: [{ value: 0, measuredAt: '2026-01-01' }] }]} />)
  expect(screen.getByText('Chưa xác nhận').dataset.tone).toBe('warning')
  expect(screen.getByText(/Chưa đạt kiểm thử/).dataset.tone).toBe('danger')
  root.rerender(<DeviceGroups zones={[{ id: 3, name: 'Zone A' }]} devices={rows} requirements={rows}
    requiresActualBoundary boundaryProgress={{ complete: true, confirmedZoneIds: [3] }} />)
  expect(screen.getByText('Ranh giới đã xác nhận')).toBeTruthy()
})

it('shows approved stock and readiness without a technician receipt action', async () => {
  const job = { id: 3, technicianId: 9, revision: 4, status: 'READY_TO_TRAVEL', lines: [], history: [],
    acceptanceDeadlineAt: '2090-01-12T02:25:00Z' }
  const view = { jobId: 3, jobRevision: 4, jobStatus: job.status, requirements: [], types: [], history: [],
    report: { version: 2, status: 'Approved', entries: [] } }
  const request = vi.spyOn(api, 'request').mockImplementation(async path => path.endsWith('/stock-preparation') ? view : job)
  render(<MemoryRouter initialEntries={['/app/installation-jobs/3']}><Routes>
    <Route path="/app/installation-jobs/:jobId" element={<InstallationJobDetailPage />} />
  </Routes></MemoryRouter>)
  expect((await screen.findAllByText('Sẵn sàng di chuyển'))[0]).toBeTruthy()
  const steps = within(screen.getByRole('region', { name: 'Tiến trình lắp đặt' })).getAllByRole('button')
  expect(steps).toHaveLength(5)
  expect(steps[2].getAttribute('aria-current')).toBe('step')
  expect(steps[3].disabled).toBe(true)
  fireEvent.click(screen.getByRole('button', { name: 'Chuẩn bị và nhận thiết bị' }))
  expect(await screen.findByText('Đã xuất kho')).toBeTruthy()
  fireEvent.click(screen.getByRole('button', { name: 'Về bước hiện tại' }))
  expect(steps[2].getAttribute('aria-current')).toBe('step')
  expect(screen.queryByRole('button', { name: 'Xác nhận đã nhận đủ thiết bị' })).toBeNull()
  expect(request.mock.calls.every(([, options]) => !options?.method || options.method === 'GET')).toBe(true)
})

it('reads B09 progress from the server and submits the current revision to depart', async () => {
  const plan = { appointmentAt: '2090-01-12T04:00:00Z', expectedReturnAt: '2090-01-12T06:00:00Z' }
  const trip = { id: 0, number: 1, plan }
  const request = vi.spyOn(api, 'request').mockImplementation(async (_, options) => {
    if (options.method === 'POST') { trip.departedAt = '2090-01-12T03:00:00Z'; return null }
    return { revision: 14, canWork: true, status: 'READY_TO_TRAVEL', trips: [{ ...trip }],
      serverTime: '2090-01-12T03:05:00Z', faults: [], reports: [], devices: [], zones: [], requirements: [] }
  })
  const address = 'https://maps.app.goo.gl/testFarm?entry=ttu'
  render(<MemoryRouter><InstallationFieldWork job={{ id: 3, survey: { address } }} onChanged={() => {}} /></MemoryRouter>)
  const maps = await screen.findByRole('link', { name: /Mở Google Maps/ })
  expect(maps.getAttribute('href')).toBe(address)
  expect(maps.getAttribute('target')).toBe('_blank')
  fireEvent.click(await screen.findByRole('button', { name: 'Bắt đầu di chuyển' }))
  fireEvent.click(within(await screen.findByRole('dialog')).getByRole('button', { name: 'Xác nhận' }))
  expect(await screen.findByRole('button', { name: 'Xác nhận đến nơi' })).toBeTruthy()
  expect(screen.getAllByText(/00:05:00/)[0]).toBeTruthy()
  expect(request).toHaveBeenCalledWith('/api/installation-jobs/3/field-work/trip/depart',
    expect.objectContaining({ method: 'POST', body: expect.objectContaining({ expectedRevision: 14 }) }))
})

it('uses the OSRM plan window for availability and sends only the trip inputs on assignment', async () => {
  const plan = { officeName: 'Trụ sở A', outboundSeconds: 1200, returnSeconds: 1500,
    earliestDepartureAt: '2090-01-12T02:25:00Z', latestDepartureAt: '2090-01-12T02:40:00Z',
    expectedCompletionAt: '2090-01-12T04:00:00Z', expectedReturnAt: '2090-01-12T04:25:00Z' }
  const request = vi.spyOn(api, 'request').mockImplementation(async path => {
    if (path.endsWith('/site-visit-offices')) return [{ code: 'SITE_OFFICE_7', label: 'Trụ sở A', coordinates: { latitude: 10, longitude: 105 } }]
    if (path.endsWith('/trip-preview')) return plan
    if (path.endsWith('/available-technicians')) return { technicians: [{ id: 9, fullName: 'KTV A' }] }
    return { id: 10 }
  })
  const saved = vi.fn()
  render(<MemoryRouter><JobAssignmentForm requestId={12} requiresAcceptance requestedInstallationAt="2090-01-12T03:00:00Z"
    onSaved={saved} /></MemoryRouter>)
  await screen.findByRole('option', { name: 'Trụ sở A' })
  fireEvent.change(screen.getByLabelText('Trụ sở'), { target: { value: 'SITE_OFFICE_7' } })
  expect(screen.getByLabelText('Giờ hẹn lắp đặt').value).toBe('2090-01-12T10:00')
  fireEvent.change(screen.getByLabelText('Thời gian chuẩn bị'), { target: { value: '0030' } })
  const duration = screen.getByLabelText('Thời gian lắp đặt dự kiến')
  fireEvent.change(duration, { target: { value: '0130' } })
  expect(duration.value).toBe('01:30')
  fireEvent.click(screen.getByRole('button', { name: 'Tính lịch công tác' }))
  await screen.findByRole('option', { name: 'KTV A' })
  expect(request).toHaveBeenCalledWith('/api/operations/available-technicians', expect.objectContaining({
    query: { from: plan.earliestDepartureAt, to: plan.expectedReturnAt, installationTrip: true,
      fieldAppointment: '2090-01-12T03:00:00.000Z' },
  }))
  fireEvent.change(screen.getByLabelText('Kỹ thuật viên'), { target: { value: '9' } })
  fireEvent.change(screen.getByLabelText('Ghi chú nhiệm vụ'), { target: { value: 'Đã thống nhất với khách' } })
  fireEvent.click(screen.getByRole('button', { name: 'Phân công KTV' }))
  await vi.waitFor(() => expect(saved).toHaveBeenCalledWith({ id: 10 }))
  expect(request).toHaveBeenCalledWith('/api/installation-requests/12/jobs', expect.objectContaining({
    method: 'POST', body: { expectedRevision: 0, technicianId: 9, scheduledAt: '2090-01-12T03:00:00.000Z',
      note: 'Đã thống nhất với khách', trip: { officeCode: 'SITE_OFFICE_7', appointmentAt: '2090-01-12T03:00:00.000Z',
        preparationMinutes: 30, installationMinutes: 90 } },
  }))
})

it('keeps the expired report appointment visible until the administrator enters a future time', async () => {
  vi.spyOn(api, 'request').mockResolvedValue([{ code: 'OFFICE_1', label: 'Trụ sở A', coordinates: { latitude: 10, longitude: 105 } }])
  render(<JobAssignmentForm requestId={12} requiresAcceptance requestedInstallationAt="2020-01-12T03:00:00Z" />)
  const appointment = screen.getByLabelText('Giờ hẹn lắp đặt')
  const preview = screen.getByRole('button', { name: 'Tính lịch công tác' })
  expect(appointment.value).toBe('2020-01-12T10:00')
  expect(screen.getByText(/Giờ hẹn đã qua/)).toBeTruthy()
  await screen.findByRole('option', { name: 'Trụ sở A' })
  fireEvent.change(screen.getByLabelText('Trụ sở'), { target: { value: 'OFFICE_1' } })
  fireEvent.change(screen.getByLabelText('Thời gian chuẩn bị'), { target: { value: '0000' } })
  fireEvent.change(screen.getByLabelText('Thời gian lắp đặt dự kiến'), { target: { value: '0100' } })
  expect(preview.disabled).toBe(true)
  fireEvent.change(appointment, { target: { value: '2090-01-12T11:00' } })
  expect(screen.queryByText(/Giờ hẹn đã qua/)).toBeNull()
  expect(preview.disabled).toBe(false)
})

it('loads the farm marker and recalculates the route on office changes without scheduling inputs', async () => {
  const destination = { latitude: 11, longitude: 106 }
  const request = vi.spyOn(api, 'request').mockImplementation(async (path, options) => {
    if (path === '/api/site-visit-offices') return ['A1', 'A2'].map(code => ({
      code, label: code, coordinates: { latitude: 10, longitude: 105 },
    }))
    if (path.endsWith('/route-preview')) return { destination, route: options.query?.officeCode
      ? { distanceMeters: options.query.officeCode === 'A1' ? 12000 : 20000, durationSeconds: 1200 } : null }
    if (path.endsWith('/trip-preview')) return { officeName: 'A2', appointmentAt: options.body.appointmentAt }
    if (path.endsWith('/available-technicians')) return { technicians: [{ id: 2, fullName: 'KTV sẵn sàng' }] }
    return null
  })
  render(<JobAssignmentForm compact requestId={12} requiresAcceptance />)
  expect(await screen.findByText('Điểm B')).toBeTruthy()
  const office = screen.getByLabelText('Trụ sở')
  await screen.findByRole('option', { name: 'A1' })
  fireEvent.change(office, { target: { value: 'A1' } })
  expect(await screen.findByText(/12 km/)).toBeTruthy()
  fireEvent.change(office, { target: { value: 'A2' } })
  expect(await screen.findByText(/20 km/)).toBeTruthy()
  expect(request.mock.calls.some(([url]) => url.endsWith('/trip-preview'))).toBe(false)
  expect(screen.queryByRole('button', { name: 'Tính lịch công tác' })).toBeNull()
  fireEvent.change(screen.getByLabelText('Giờ hẹn lắp đặt'), { target: { value: '2090-01-12T11:00' } })
  fireEvent.change(screen.getByLabelText('Thời gian chuẩn bị'), { target: { value: '0030' } })
  fireEvent.change(screen.getByLabelText('Thời gian lắp đặt dự kiến'), { target: { value: '0130' } })
  expect(await screen.findByRole('option', { name: 'KTV sẵn sàng' })).toBeTruthy()
  expect(request).toHaveBeenCalledWith('/api/installation-requests/12/trip-preview', expect.objectContaining({
    body: { officeCode: 'A2', appointmentAt: '2090-01-12T04:00:00.000Z', preparationMinutes: 30, installationMinutes: 90 },
  }))
})

it.each([true, false])('shows admin boundary progress and keeps the receipt column visible before and after return (%s)', async returned => {
  const serial = 'PILOT-SENSOR-GW-01-123-0002'
  vi.spyOn(api, 'request').mockResolvedValue({
    revision: 7, canReview: true, status: 'IN_PROGRESS', trips: [{ id: 1, number: 1, plan: {},
      installationStartedAt: '2090-01-11T03:00:00Z', returnedAt: returned ? '2090-01-11T04:00:00Z' : null }],
    serverTime: '2090-01-11T04:10:00Z', faults: [], reports: [], zones: [], requirements: [],
    devices: [{ name: 'Gateway', sku: 'GW', serialId: 1, serial, lineId: null }],
    requiresActualBoundary: true, boundaryProgress: { complete: true, confirmedZoneIds: [] },
    reportReadiness: { workArea: 'devices', installed: 0, reason: 'Xác nhận đủ thiết bị và ranh giới thực tế trong tab Thiết bị.' },
  })
  render(<MemoryRouter><InstallationFieldWork job={{ id: 48, revision: 7 }} defaultWork="devices" showChecklist /></MemoryRouter>)
  await screen.findByText('Đã có ranh giới xác nhận')
  expect(screen.getByText(/Chờ KTV gửi báo cáo để đối chiếu/)).toBeTruthy()
  expect(screen.getByText('PILOT-SE…123-0002').title).toBe(serial)
  expect(screen.getByRole('cell', { name: 'Gateway SKU · GW' })).toBeTruthy()
  expect(screen.getByRole('columnheader', { name: 'Hoàn kho' })).toBeTruthy()
  expect(Boolean(screen.queryByText('Chờ KTV về trụ sở'))).toBe(!returned)
  expect(Boolean(screen.queryByRole('button', { name: 'Xác nhận đã nhận lại' }))).toBe(returned)
})

it('keeps the return trip actionable while the customer is reviewing, without suggesting activation', async () => {
  const job = { id: 48, revision: 7, progress: { stage: 'HANDOVER', acceptance: 'Open',
    contractConfirmed: true, paymentVerified: false, activated: false, outstandingReturns: 0 } }
  const trip = { id: 1, number: 1, plan: {}, departedAt: '2090-01-11T01:00:00Z', arrivedAt: '2090-01-11T02:00:00Z',
    installationStartedAt: '2090-01-11T03:00:00Z', installationCompletedAt: '2090-01-11T04:00:00Z' }
  const request = vi.spyOn(api, 'request').mockResolvedValue({
    revision: 7, canWork: true, status: 'AWAITING_CUSTOMER_ACCEPTANCE', trips: [trip],
    serverTime: '2090-01-11T04:10:00Z', faults: [], devices: [], zones: [], requirements: [],
    reports: [{ id: 5, tripId: 1, revision: 2, complete: true, status: 'APPROVED', createdAt: trip.installationCompletedAt }],
  })
  render(<MemoryRouter><InstallationFieldWork job={job} defaultWork="reports" showChecklist /></MemoryRouter>)
  const summary = within(await screen.findByRole('region', { name: 'Đối chiếu bàn giao' }))
  expect(summary.getByText('Chờ phản hồi')).toBeTruthy()
  expect(summary.queryByText('Đã ghi nhận kích hoạt')).toBeNull()
  fireEvent.click(summary.getByRole('button', { name: 'Bắt đầu quay về' }))
  expect(await screen.findByRole('dialog')).toBeTruthy()
  expect(request.mock.calls.every(([, options]) => !options?.method || options.method === 'GET')).toBe(true)
})

it('shows the submitted survey comparison without editing or loading the field workspace', async () => {
  const job = { id: 2, technicianId: 12, status: 'APPROVED', lines: [], history: [],
    acceptanceDeadlineAt: '2026-12-01T02:00Z', surveyVerification: { reportId: 5,
      checks: [{ id: 'a', scope: 'Zone A', title: 'Địa hình', surveyValue: 'Đất dốc' }],
      results: [{ id: 'a', actual: 'Bằng phẳng', outcome: 'DIFFERENT', impact: 'NONE' }] } }
  const request = vi.spyOn(api, 'request').mockResolvedValue(job)
  render(<MemoryRouter initialEntries={['/app/survey-verifications/2']}><Routes>
    <Route path="/app/survey-verifications/:jobId" element={<SurveyVerificationsPage />} />
  </Routes></MemoryRouter>)
  const table = within(await screen.findByRole('table', { name: 'Thông tin cần xác minh' }))
  expect(table.getByText('Đất dốc')).toBeTruthy()
  expect(table.getByText('Bằng phẳng')).toBeTruthy()
  expect(table.queryByRole('button')).toBeNull()
  expect(request.mock.calls[0][0]).toBe('/api/installation-jobs/survey-verifications/2')
  expect(request.mock.calls.some(([path]) => path.includes('/field'))).toBe(false)
})

it('opens a pending verification without inventing a submission date and retains the list filters', async () => {
  const row = { id: 1, consultationId: 2, customerName: 'Ngọc', farmName: 'Vườn điều', submittedAt: null }
  const path = '/app/survey-verifications'
  const request = vi.spyOn(api, 'request').mockResolvedValueOnce({ items: [row] })
    .mockResolvedValueOnce({ farmName: row.farmName, surveyVerification: null })
  render(<MemoryRouter initialEntries={[path + '?page=2&search=abc']}><Routes>
    <Route path={path} element={<SurveyVerificationsPage />} />
    <Route path={path + '/:jobId'} element={<SurveyVerificationsPage />} />
  </Routes></MemoryRouter>)
  await screen.findByText('Chưa gửi')
  fireEvent.click(screen.getByRole('link', { name: 'Chi tiết' }))
  await screen.findByText(/Kỹ thuật viên chưa gửi báo cáo/)
  expect(screen.getByText('Chi tiết xác minh hồ sơ #2')).toBeTruthy()
  expect(screen.getByRole('link', { name: 'Kết quả xác minh' }).getAttribute('href')).toBe(path + '?page=2&search=abc')
  expect(request.mock.calls[1][0]).toBe('/api/installation-jobs/survey-verifications/1')
})
