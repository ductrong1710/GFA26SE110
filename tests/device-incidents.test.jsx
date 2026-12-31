import { afterEach, expect, it, vi } from 'vitest'
import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { createMemoryRouter, RouterProvider } from 'react-router-dom'
import DeviceIncidentsPage from '../src/features/incidents/pages/DeviceIncidentsPage'
import { api } from '../src/shared/api'
import { PERMISSIONS as P } from '../src/app/config/permissions'

const auth = vi.hoisted(() => ({ owner: true, manage: false, userId: 1 }))
vi.mock('../src/app/providers/AuthContext', () => ({ useAuth: () => ({ user: { id: auth.userId }, activeRole: auth.owner ? 'FARM_OWNER' : 'ADMINISTRATOR',
  can: permission => auth.owner && permission === P.INCIDENTS_CREATE || auth.manage && permission === P.SERVICE_JOBS_MANAGE }) }))
afterEach(() => { cleanup(); vi.restoreAllMocks(); auth.owner = true; auth.manage = false; auth.userId++; sessionStorage.clear() })
const incident = { id: 1, farmId: 8, rentalDeviceAssignmentId: 44, deviceCode: 'SN-42', description: 'No signal', reportedAt: '2026-10-29T00:00:00Z', status: 'OPEN', reporterId: 9, missionId: null, images: [{ contentType: 'image/png', dataBase64: 'aGVsbG8=' }] }
const reportable = '/api/device-incidents/reportable-contracts'
const legacyDevice = { id: 44, uavId: 2, serial: 'SN-42', name: 'UAV', installationLocation: 'Canal edge', farmId: 8, kind: 'LEGACY' }
const sent = 'Đã gửi báo cáo sự cố #1.'
function mockApi(fail = false) {
  if (!vi.isMockFunction(api.get)) vi.spyOn(api, 'get').mockResolvedValue({ items: [], pagination: { totalPages: 1 } })
  return vi.spyOn(api, 'request').mockImplementation(async (path, options = {}) => {
    if (options.method === 'POST') { if (fail) throw Object.assign(new Error('Device is no longer assigned.'), { status: 422 }); return incident }
    if (path === '/api/missions/12') return { id: 12, name: 'Failed flight', status: 'FAILED', farm: { id: 8 }, uav: { id: 2 } }
    if (path === reportable) return { items: [{ id: 6, farmId: 8, farmName: 'North', status: 'EXPIRED' }], pagination: { totalPages: 1 } }
    if (path === reportable + '/6/devices') return { farmId: 8, devices: [legacyDevice] }
    if (path === '/api/device-incidents/1') return incident
    return { items: [incident], pagination: { totalItems: 1 } }
  })
}
function mount(url = auth.owner ? '/app/device-incidents/new' : '/app/device-incidents') {
  const router = createMemoryRouter([
    { path: '/app/device-incidents', element: <DeviceIncidentsPage /> },
    { path: '/app/device-incidents/new', element: <DeviceIncidentsPage create /> },
    { path: '/app/device-incidents/:id', element: <DeviceIncidentsPage /> },
  ], { initialEntries: [url] })
  render(<RouterProvider router={router} />)
  return router
}
const activeFarm = { id: 8, name: 'North farm', isActive: true }
function farmCatalog(items) {
  return vi.spyOn(api, 'get').mockImplementation(async path => ({ items: path === '/api/farms' ? items : [], pagination: { totalPages: 1 } }))
}
async function chooseUnknown() {
  const select = screen.getByLabelText('Thiết bị gặp sự cố')
  await waitFor(() => expect(select.disabled).toBe(false))
  fireEvent.change(select, { target: { value: 'unknown' } })
}
function changeSource(value) {
  fireEvent.change(screen.getByLabelText('Cách báo sự cố'), { target: { value } })
}
it('loads active farms on demand and reports without a rental contract', async () => {
  farmCatalog([activeFarm, { id: 9, name: 'Inactive farm', isActive: false }])
  const request = mockApi()
  const normal = request.getMockImplementation()
  request.mockImplementation((path, options) => path === reportable ? Promise.resolve({ items: [], pagination: { totalPages: 0 } }) : normal(path, options))
  mount()
  expect(screen.queryByLabelText('Hợp đồng thuê')).toBeNull()
  await screen.findByRole('option', { name: activeFarm.name })
  expect(screen.queryByRole('option', { name: 'Inactive farm' })).toBeNull()
  fireEvent.change(screen.getByLabelText('Nông trại'), { target: { value: '8' } })
  await chooseUnknown()
  fireEvent.change(screen.getByLabelText('Mô tả sự cố'), { target: { value: '  Mất dữ liệu  ' } })
  fireEvent.click(screen.getByRole('button', { name: 'Gửi báo cáo sự cố' }))
  await screen.findByText(sent)
  expect(request).toHaveBeenCalledWith('/api/device-incidents', { method: 'POST', toast: false, body: { clientRequestId: expect.any(String), farmId: 8, description: 'Mất dữ liệu', images: [] } })
})
it('locks a linked report to the active farm returned for the mission', async () => {
  const request = mockApi()
  farmCatalog([activeFarm, { id: 10, name: 'Other farm', isActive: true }])
  mount('/app/device-incidents?missionId=12')
  changeSource('farm')
  await screen.findByRole('option', { name: activeFarm.name })
  expect(screen.getByLabelText('Nông trại').value).toBe('8')
  expect(screen.getByLabelText('Nông trại').disabled).toBe(true)
  expect(screen.queryByRole('option', { name: 'Other farm' })).toBeNull()
  fireEvent.change(screen.getByLabelText('Mô tả sự cố'), { target: { value: 'Mất dữ liệu' } })
  fireEvent.click(screen.getByRole('button', { name: 'Gửi báo cáo sự cố' }))
  await screen.findByText(sent)
  expect(request).toHaveBeenCalledWith('/api/device-incidents', { method: 'POST', toast: false, body: { clientRequestId: expect.any(String), farmId: 8, description: 'Mất dữ liệu', images: [], missionId: 12 } })
})
it('reports a farm from a later page without sending the previously selected assignment', async () => {
  const request = mockApi()
  const get = vi.spyOn(api, 'get').mockImplementation(async (path, { page }) => ({
    items: path === reportable ? [{ id: 6, farmId: 8 }] : path !== '/api/farms' ? [] : page === 1 ? [{ ...activeFarm, id: 1, isActive: false }] : [activeFarm], pagination: { totalPages: path === '/api/farms' ? 2 : 1 },
  }))
  mount()
  await screen.findByText(activeFarm.name)
  fireEvent.change(screen.getByLabelText('Nông trại'), { target: { value: '8' } })
  await screen.findByText(/SN-42/)
  fireEvent.change(screen.getByLabelText('Thiết bị gặp sự cố'), { target: { value: '6:44' } })
  fireEvent.change(screen.getByLabelText('Mô tả sự cố'), { target: { value: 'No signal' } })
  fireEvent.change(screen.getByLabelText('Chọn ảnh hoặc video'), { target: { files: [new File(['photo'], 'sensor.png', { type: 'image/png' })] } })
  await screen.findByAltText('Ảnh minh chứng 1')
  await chooseUnknown()
  fireEvent.click(screen.getByRole('button', { name: 'Gửi báo cáo sự cố' }))
  await screen.findByText(sent)
  expect(get.mock.calls.filter(([path]) => path === '/api/farms').map(([, query]) => query.page)).toEqual([1, 2])
  expect(request).toHaveBeenCalledWith('/api/device-incidents', { method: 'POST', toast: false,
    body: { clientRequestId: expect.any(String), farmId: 8, description: 'No signal', images: [{ contentType: 'image/png', dataBase64: btoa('photo') }] } })
})
it.each([
  ['', [], 'Bạn chưa có nông trại đang hoạt động để báo sự cố.'],
  ['12', [{ ...activeFarm, id: 9 }], 'Nông trại của nhiệm vụ không đủ điều kiện báo sự cố.'],
  ['bad', [activeFarm], 'Nhiệm vụ liên kết không hợp lệ.'],
  ['13', [activeFarm], 'Không tải được nhiệm vụ liên kết.'],
])('blocks an unavailable farm or mission (%s)', async (missionId, items, message) => {
  farmCatalog(items)
  const request = mockApi()
  const normal = request.getMockImplementation()
  request.mockImplementation((path, options) => path === '/api/missions/13' ? Promise.reject(new Error('Access denied')) : normal(path, options))
  mount('/app/device-incidents/new' + (missionId ? '?missionId=' + missionId : ''))
  if (missionId && missionId !== 'bad') changeSource('farm')
  await screen.findByText(message)
  expect(screen.queryByRole('button', { name: 'Gửi báo cáo sự cố' })?.disabled ?? true).toBe(true)
  expect(request.mock.calls.filter(([, options]) => options?.method === 'POST')).toHaveLength(0)
})
it('reports an unknown device with an optional video and empty description', async () => {
  const request = mockApi()
  farmCatalog([activeFarm])
  mount('/app/device-incidents/new?farmId=8')
  await screen.findByText(/Chưa có thiết bị đủ/)
  await chooseUnknown()
  fireEvent.change(screen.getByLabelText('Chọn ảnh hoặc video'), { target: { files: [new File(['video'], 'clip.mp4', { type: 'video/mp4' })] } })
  await screen.findByText('Xóa video')
  fireEvent.click(screen.getByRole('button', { name: 'Gửi báo cáo sự cố' }))
  await screen.findByText(sent)
  expect(request).toHaveBeenCalledWith('/api/device-incidents', expect.objectContaining({ body: expect.objectContaining({
    farmId: 8, description: '', images: [{ contentType: 'video/mp4', dataBase64: btoa('video') }],
  }) }))
})
it('shows a resolved incident without offering another service job', async () => {
  auth.owner = false; auth.manage = true
  const resolved = { ...incident, status: 'RESOLVED' }
  vi.spyOn(api, 'get').mockResolvedValue({ items: [], pagination: { totalPages: 1 } })
  vi.spyOn(api, 'request').mockImplementation(async path => path.endsWith('/1') ? resolved : { items: [resolved], pagination: { totalItems: 1 } })
  mount()
  fireEvent.click(await screen.findByRole('link', { name: 'Mở sự cố #1' }))
  await screen.findByAltText('Ảnh minh chứng 1')
  expect(screen.queryByRole('button', { name: 'Tạo công việc dịch vụ' })).toBeNull()
})

it('loads assignment pages only after opening the unknown incident and sends the selected assignment ID', async () => {
  auth.owner = false; auth.manage = true
  const report = { ...incident, rentalDeviceAssignmentId: null, deviceCode: '' }
  vi.spyOn(Date, 'now').mockReturnValue(Date.parse('2026-12-08T00:00Z'))
  const request = vi.spyOn(api, 'request').mockImplementation(async (path, options) => path.endsWith('/available-technicians')
    ? { technicians: [{ id: 3, fullName: 'Kỹ thuật viên vườn' }] } : options?.method === 'POST' ? { id: 68 } : report)
  const get = vi.spyOn(api, 'get').mockImplementation(async (_, { page }) => ({
    items: [{ id: page + 40, code: 'GW-' + page, name: 'Cổng kết nối' }], pagination: { page, pageSize: 20, totalItems: 21, totalPages: 2 } }))
  mount('/app/device-incidents/1')
  const open = await screen.findByRole('button', { name: 'Giao việc cho kỹ thuật viên' })
  expect(get).not.toHaveBeenCalled()
  fireEvent.click(open)
  const select = screen.getByLabelText('Thiết bị gặp sự cố')
  const submit = screen.getByRole('button', { name: 'Tạo công việc dịch vụ' })
  await screen.findByRole('option', { name: 'GW-1 · Cổng kết nối' })
  expect(submit.disabled).toBe(true)
  expect(screen.queryByLabelText('Kỹ thuật viên')).toBeNull()
  expect(get.mock.calls.map(([path]) => path)).toEqual(['/api/device-incidents/1/eligible-assignments'])
  fireEvent.change(select, { target: { value: '41' } })
  fireEvent.change(screen.getByLabelText('Ghi chú phân công'), { target: { value: 'Kiểm tra tại vườn' } })
  fireEvent.click(screen.getByRole('button', { name: 'Trang tiếp theo' }))
  await screen.findByRole('option', { name: 'GW-2 · Cổng kết nối' })
  expect(select.value).toBe('')
  expect(submit.disabled).toBe(true)
  expect(get).toHaveBeenCalledWith('/api/device-incidents/1/eligible-assignments', { page: 2, pageSize: 20 }, expect.any(AbortSignal))
  fireEvent.change(select, { target: { value: '42' } })
  fireEvent.change(screen.getByLabelText(/Đến nông trại/), { target: { value: '2027-01-01T10:00' } })
  fireEvent.change(screen.getByLabelText(/Rời trụ sở/), { target: { value: '2027-01-01T09:00' } })
  fireEvent.change(screen.getByLabelText(/Về trụ sở/), { target: { value: '2027-01-01T12:00' } })
  await screen.findByRole('option', { name: 'Kỹ thuật viên vườn' })
  fireEvent.change(screen.getByLabelText('Kỹ thuật viên'), { target: { value: '3' } })
  fireEvent.click(submit)
  expect(await screen.findByRole('link', { name: 'Xem công việc dịch vụ #68' })).toBeTruthy()
  expect(request).toHaveBeenCalledWith('/api/device-incidents/1/jobs', expect.objectContaining({ body: expect.objectContaining({
    rentalDeviceAssignmentId: 42, note: 'Kiểm tra tại vườn', technicianId: 3,
  }) }))
})

it.each([
  ['paper', { rentalDeviceAssignmentId: 44 }],
  ['electronic', { rentalDeviceAssignmentId: null, installedDevice: { stockSerialId: 72, serial: 'SER-72', name: 'Cảm biến' } }],
])('keeps the known %s device and omits the assignment override', async (_, source) => {
  auth.owner = false; auth.manage = true
  vi.spyOn(Date, 'now').mockReturnValue(Date.parse('2026-12-08T00:00Z'))
  const get = vi.spyOn(api, 'get')
  const request = vi.spyOn(api, 'request').mockImplementation(async (path, options) => path.endsWith('/available-technicians')
    ? { technicians: [{ id: 3, fullName: 'Kỹ thuật viên vườn' }] } : options?.method === 'POST' ? { id: 7 } : { ...incident, ...source })
  mount('/app/device-incidents/1')
  fireEvent.change(await screen.findByLabelText(/Đến nông trại/), { target: { value: '2027-01-01T10:00' } })
  fireEvent.change(screen.getByLabelText(/Rời trụ sở/), { target: { value: '2027-01-01T09:00' } })
  fireEvent.change(screen.getByLabelText(/Về trụ sở/), { target: { value: '2027-01-01T12:00' } })
  await screen.findByRole('option', { name: 'Kỹ thuật viên vườn' })
  expect(screen.queryByLabelText('Thiết bị gặp sự cố')).toBeNull()
  expect(get).not.toHaveBeenCalled()
  fireEvent.change(screen.getByLabelText('Kỹ thuật viên'), { target: { value: '3' } })
  fireEvent.change(screen.getByLabelText('Ghi chú phân công'), { target: { value: 'Kiểm tra kết nối' } })
  fireEvent.click(screen.getByRole('button', { name: 'Tạo công việc dịch vụ' }))
  await screen.findByRole('link', { name: 'Xem công việc dịch vụ #7' })
  const [, { body }] = request.mock.calls.find(([path]) => path.endsWith('/jobs'))
  expect(body).not.toHaveProperty('rentalDeviceAssignmentId')
})

function mountLinked() {
  const current = api.get.getMockImplementation()
  api.get.mockImplementation((path, ...args) => path === reportable
    ? Promise.resolve({ items: [{ id: 6, farmId: 8 }], pagination: { totalPages: 1 } })
    : current(path, ...args))
  mount('/app/device-incidents/new?contractId=6')
}
async function fill() {
  await screen.findByRole('option', { name: /Hợp đồng #6/ })
  expect(screen.queryByRole('option', { name: /Hợp đồng #7/ })).toBeNull()
  fireEvent.change(screen.getByLabelText('Hợp đồng thuê'), { target: { value: '6' } })
  await screen.findByRole('option', { name: /SN-42/ })
  expect(screen.queryByRole('option', { name: /RETURNED/ })).toBeNull()
  fireEvent.change(screen.getByLabelText('Thiết bị được giao'), { target: { value: '44' } })
  fireEvent.change(screen.getByLabelText('Mô tả sự cố'), { target: { value: 'No signal' } })
}

it('reuses the key after a timeout and sends UTC and the observed zone independently of the device', async () => {
  const request = mockApi()
  api.get.mockResolvedValue({ items: [{ id: 51, farmId: 8, name: 'South plot' }], pagination: { totalPages: 1 } })
  const normal = request.getMockImplementation()
  const submissions = []
  request.mockImplementation(async (path, options) => {
    if (options?.method !== 'POST') return normal(path, options)
    submissions.push(options.body)
    if (submissions.length === 1) throw new Error('timeout')
    return { ...incident, ...options.body }
  })
  mountLinked(); await fill()
  await screen.findByRole('option', { name: 'South plot' })
  fireEvent.change(screen.getByLabelText('Khu vực quan sát'), { target: { value: '51' } })
  fireEvent.change(screen.getByLabelText('Loại triệu chứng'), { target: { value: 'ABNORMAL_DATA' } })
  fireEvent.change(screen.getByLabelText('Tác động ghi nhận'), { target: { value: '  Tưới chậm  ' } })
  const time = screen.getByLabelText('Thời điểm phát hiện (giờ Việt Nam)')
  const submit = screen.getByRole('button', { name: 'Gửi báo cáo sự cố' })
  fireEvent.change(time, { target: { value: '2099-01-10T00:15' } })
  fireEvent.click(submit)
  await screen.findByText('Hãy nhập thời điểm phát hiện hợp lệ, không ở tương lai.')
  expect(submissions).toHaveLength(0)
  fireEvent.change(time, { target: { value: '2025-01-10T00:15' } })
  fireEvent.click(submit)
  await screen.findByText('Chưa xác nhận được kết quả gửi. Hãy thử lại với cùng nội dung.')
  fireEvent.click(submit)
  await screen.findByText(sent)
  expect(submissions).toHaveLength(2)
  expect(submissions[0]).toEqual({ rentalDeviceAssignmentId: 44, reportedZoneId: 51, description: 'No signal', detectedAt: '2025-01-09T17:15:00.000Z',
    symptomCode: 'ABNORMAL_DATA', reportedImpact: 'Tưới chậm', images: [], clientRequestId: expect.stringMatching(/^[0-9a-f]{32}$/) })
  expect(submissions[1]).toEqual(submissions[0])
  expect(screen.queryByLabelText('Tác động ghi nhận')).toBeNull()
})

it('preserves field errors and conflicts and issues a new key for edited content', async () => {
  const request = mockApi()
  const normal = request.getMockImplementation()
  const bodies = []
  request.mockImplementation(async (path, options) => {
    if (options?.method !== 'POST') return normal(path, options)
    bodies.push(options.body)
    if (bodies.length === 1) throw Object.assign(new Error(), { status: 400, errors: [{ message: 'Mã triệu chứng không hợp lệ.' }] })
    if (bodies.length === 2) throw Object.assign(new Error(), { status: 409 })
    return incident
  })
  mountLinked(); await fill()
  const submit = screen.getByRole('button', { name: 'Gửi báo cáo sự cố' })
  fireEvent.click(submit)
  await screen.findByText('Mã triệu chứng không hợp lệ.')
  fireEvent.change(screen.getByLabelText('Tác động ghi nhận'), { target: { value: ' Chậm tưới ' } })
  fireEvent.click(submit)
  await screen.findByText(/Khóa gửi đã được dùng/)
  expect(screen.getByLabelText('Tác động ghi nhận').value).toBe(' Chậm tưới ')
  fireEvent.change(screen.getByLabelText('Chọn ảnh hoặc video'), { target: { files: [new File(['photo'], 'evidence.png', { type: 'image/png' })] } })
  await screen.findByAltText('Ảnh minh chứng 1')
  fireEvent.click(submit)
  await screen.findByText(sent)
  expect(new Set(bodies.map(body => body.clientRequestId)).size).toBe(3)
})

it('clears the observed zone across farms and revalidates membership after a forbidden submission', async () => {
  const request = mockApi()
  const normal = request.getMockImplementation()
  let revoked = false
  const catalog = [activeFarm, { ...activeFarm, id: 9, name: 'West farm' }]
  api.get.mockImplementation(async path => ({
    items: path === '/api/farms' ? (revoked ? [activeFarm] : catalog)
      : path === '/api/farms/8/zones' ? [{ id: 51, name: 'South plot' }] : [],
    pagination: { totalPages: 1 },
  }))
  request.mockImplementation(async (path, options) => {
    if (options?.method !== 'POST') return normal(path, options)
    expect(options.body).not.toHaveProperty('reportedZoneId')
    revoked = true
    throw Object.assign(new Error(), { status: 403 })
  })
  mount()
  await screen.findByRole('option', { name: activeFarm.name })
  fireEvent.change(screen.getByLabelText('Nông trại'), { target: { value: '8' } })
  await screen.findByRole('option', { name: 'South plot' })
  fireEvent.change(screen.getByLabelText('Khu vực'), { target: { value: '51' } })
  fireEvent.change(screen.getByLabelText('Nông trại'), { target: { value: '9' } })
  await chooseUnknown()
  expect(screen.getByLabelText('Khu vực').value).toBe('')
  fireEvent.change(screen.getByLabelText('Mô tả sự cố'), { target: { value: 'Missing readings' } })
  fireEvent.click(screen.getByRole('button', { name: 'Gửi báo cáo sự cố' }))
  await screen.findByText('Bạn không có quyền báo sự cố tại nông trại này.')
  await waitFor(() => expect(screen.queryByRole('option', { name: 'West farm' })).toBeNull())
  expect(screen.getByRole('button', { name: 'Gửi báo cáo sự cố' }).disabled).toBe(true)
  expect(screen.getByLabelText('Mô tả sự cố').value).toBe('Missing readings')
})

it('requires the owner to review a selected zone that disappeared after the catalog refreshed', async () => {
  const request = mockApi()
  const normal = request.getMockImplementation()
  let removed = false
  const submissions = []
  api.get.mockImplementation(async () => ({ items: removed ? [] : [{ id: 51, name: 'South plot' }], pagination: { totalPages: 1 } }))
  request.mockImplementation(async (path, options) => {
    if (options?.method !== 'POST') return normal(path, options)
    submissions.push(options.body)
    if (submissions.length > 1) return incident
    removed = true
    throw Object.assign(new Error(), { status: 422 })
  })
  mountLinked(); await fill()
  const zone = screen.getByLabelText('Khu vực quan sát')
  await screen.findByRole('option', { name: 'South plot' })
  fireEvent.change(zone, { target: { value: '51' } })
  const submit = screen.getByRole('button', { name: 'Gửi báo cáo sự cố' })
  fireEvent.click(submit)
  await screen.findByRole('option', { name: 'Nông trại chưa có khu vực' })
  expect(submit.disabled).toBe(true)
  expect(zone.value).toBe('51')
  fireEvent.change(zone, { target: { value: '' } })
  fireEvent.click(submit)
  await screen.findByText(sent)
  expect(submissions[1]).not.toHaveProperty('reportedZoneId')
  expect(submissions[1].clientRequestId).not.toBe(submissions[0].clientRequestId)
})
it('submits the rental assignment identity, including expired rentals, and displays saved evidence', async () => {
  const request = mockApi(); mountLinked(); await fill()
  fireEvent.click(screen.getByRole('button', { name: 'Gửi báo cáo sự cố' }))
  await screen.findByText(sent)
  expect(request).toHaveBeenCalledWith('/api/device-incidents', { method: 'POST', toast: false, body: { clientRequestId: expect.any(String), rentalDeviceAssignmentId: 44, description: 'No signal', images: [] } })
  expect(screen.getByAltText('Ảnh minh chứng 1').src).toBe('data:image/png;base64,aGVsbG8=')
})
it('keeps the owner draft after rejection', async () => {
  mockApi(true); mountLinked(); await fill()
  fireEvent.click(screen.getByRole('button', { name: 'Gửi báo cáo sự cố' }))
  expect(await screen.findByRole('alert')).toHaveProperty('textContent', 'Không thể gửi báo cáo với thiết bị đã chọn. Vui lòng kiểm tra hợp đồng, thiết bị và nội dung báo cáo.')
  expect(screen.getByLabelText('Mô tả sự cố').value).toBe('No signal')
  await waitFor(() => expect(screen.getByLabelText('Thiết bị được giao').value).toBe('44'))
})
it('lets administrators read incident details without reporting or rental lookups', async () => {
  auth.owner = false; const request = mockApi(); mount()
  fireEvent.click(await screen.findByRole('link', { name: 'Mở sự cố #1' }))
  expect(await screen.findByAltText('Ảnh minh chứng 1')).toBeTruthy()
  expect(screen.queryByRole('button', { name: 'Gửi báo cáo sự cố' })).toBeNull()
  expect(request.mock.calls.some(([path]) => path.startsWith(reportable))).toBe(false)
})
it('includes a linked mission in the submitted incident', async () => {
  const request = mockApi(); mount('/app/device-incidents?missionId=12'); await fill()
  expect(await screen.findByText(/Failed flight/)).toBeTruthy()
  fireEvent.click(screen.getByRole('button', { name: 'Gửi báo cáo sự cố' }))
  await screen.findByText(sent)
  expect(request).toHaveBeenCalledWith('/api/device-incidents', { method: 'POST', toast: false, body: { clientRequestId: expect.any(String), rentalDeviceAssignmentId: 44, description: 'No signal', images: [], missionId: 12 } })
})
it('allows reporting a sensor targeted by the linked mission', async () => {
  const request = mockApi(); const normal = request.getMockImplementation()
  request.mockImplementation((path, options) => {
    if (path === '/api/missions/12') return Promise.resolve({ id: 12, name: 'Failed collection', farm: { id: 8 }, targets: [{ sensorNodeId: 5 }] })
    if (path === reportable + '/6/devices') return Promise.resolve({ farmId: 8, devices: [{ ...legacyDevice, uavId: null, sensorNodeId: 5, name: 'Cảm biến' }] })
    return normal(path, options)
  })
  mount('/app/device-incidents?missionId=12'); await fill()
  fireEvent.click(screen.getByRole('button', { name: 'Gửi báo cáo sự cố' }))
  await screen.findByText(sent)
})
it('blocks submission when the linked mission cannot be read', async () => {
  const request = mockApi(); const normal = request.getMockImplementation()
  request.mockImplementation((path, options) => path === '/api/missions/12' ? Promise.reject(new Error('Nhiệm vụ access denied')) : normal(path, options))
  mount('/app/device-incidents?missionId=12'); await fill()
  expect(await screen.findByText('Không tải được nhiệm vụ liên kết.')).toBeTruthy()
  expect(screen.getByRole('button', { name: 'Gửi báo cáo sự cố' }).disabled).toBe(true)
  expect(request.mock.calls.filter(([, options]) => options?.method === 'POST')).toHaveLength(0)
})
it('waits for images before submitting their encoded data', async () => {
  const request = mockApi(); mountLinked(); await fill()
  fireEvent.change(screen.getByLabelText('Chọn ảnh hoặc video'), { target: { files: [new File(['photo'], 'evidence.png', { type: 'image/png' })] } })
  expect(screen.getByRole('button', { name: 'Gửi báo cáo sự cố' }).disabled).toBe(true)
  await screen.findByAltText('Ảnh minh chứng 1')
  fireEvent.click(screen.getByRole('button', { name: 'Gửi báo cáo sự cố' }))
  await screen.findByText(sent)
  expect(request).toHaveBeenCalledWith('/api/device-incidents', { method: 'POST', toast: false, body: { clientRequestId: expect.any(String), rentalDeviceAssignmentId: 44, description: 'No signal', images: [{ contentType: 'image/png', dataBase64: btoa('photo') }] } })
})

it('submits the canonical stock serial and clears device selection when switching zones', async () => {
  const request = mockApi(); const normal = request.getMockImplementation()
  request.mockImplementation((path, options) => {
    if (path === reportable) return Promise.resolve({ items: [
      { id: 6, farmId: 8, farmName: 'North', status: 'ACTIVE' },
      { id: 9, farmId: 8, farmName: 'North', status: 'ACTIVE', electronicRentalId: 12 },
    ], pagination: { totalPages: 1 } })
    if (path === reportable + '/9/devices') return Promise.resolve({ farmId: 8, electronicRentalId: 12, devices: [
      { id: 44, name: 'Cảm biến đất', sku: 'M-1', serial: 'MF01-S44', farmId: 8, zoneId: 5, zoneName: 'Zone A', kind: 'SENSOR', status: 'OFFLINE' },
    ] })
    return normal(path, options)
  })
  api.get.mockImplementation(async path => path === reportable ? request(path) : ({
    items: path === '/api/farms' ? [activeFarm] : [{ id: 5, name: 'Zone A' }, { id: 7, name: 'Zone B' }], pagination: { totalPages: 1 },
  }))
  mount()
  await screen.findByText(activeFarm.name)
  fireEvent.change(screen.getByLabelText('Nông trại'), { target: { value: '8' } })
  await screen.findByText('Zone A')
  const area = screen.getByLabelText('Khu vực')
  fireEvent.change(area, { target: { value: '5' } })
  await screen.findByText(/MF01-S44/)
  const device = screen.getByLabelText('Thiết bị gặp sự cố')
  fireEvent.change(device, { target: { value: '9:44' } })
  fireEvent.change(area, { target: { value: '7' } })
  expect(device.value).toBe('')
  expect(screen.queryByText(/MF01-S44/)).toBeNull()
  fireEvent.change(area, { target: { value: '5' } })
  fireEvent.change(device, { target: { value: '9:44' } })
  fireEvent.click(screen.getByRole('button', { name: 'Gửi báo cáo sự cố' }))
  await screen.findByText(sent)
  expect(request).toHaveBeenCalledWith('/api/device-incidents', { method: 'POST', toast: false,
    body: { clientRequestId: expect.any(String), rentalContractId: 9, stockSerialId: 44, zoneId: 5, reportedZoneId: 5, description: '', images: [] } })
})

it('keeps separate drafts and photos when switching farms and users', async () => {
  mockApi()
  farmCatalog([activeFarm, { ...activeFarm, id: 9, name: 'West farm' }])
  const router = mount()
  await screen.findByRole('option', { name: activeFarm.name })
  const farm = screen.getByLabelText('Nông trại')
  const description = screen.getByLabelText('Mô tả sự cố')
  fireEvent.change(farm, { target: { value: '8' } })
  fireEvent.change(description, { target: { value: 'North draft' } })
  fireEvent.change(screen.getByLabelText('Chọn ảnh hoặc video'), { target: { files: [new File(['private'], 'farm.png', { type: 'image/png' })] } })
  await screen.findByAltText('Ảnh minh chứng 1')
  fireEvent.change(farm, { target: { value: '9' } })
  expect(description.value).toBe('')
  expect(screen.queryByAltText('Ảnh minh chứng 1')).toBeNull()
  fireEvent.change(description, { target: { value: 'West draft' } })
  fireEvent.change(farm, { target: { value: '8' } })
  expect(description.value).toBe('North draft')
  expect(screen.getByAltText('Ảnh minh chứng 1')).toBeTruthy()
  expect(Object.values(sessionStorage).join('')).not.toContain(btoa('private'))
  cleanup()
  router.dispose()
  auth.userId++
  mount()
  expect(screen.getByLabelText('Mô tả sự cố').value).toBe('')
  expect(screen.queryByAltText('Ảnh minh chứng 1')).toBeNull()
})

it('reads only the requested detail and clears it before resolving a different URL', async () => {
  const request = mockApi()
  const unavailable = Promise.withResolvers()
  request.mockImplementation(path => path.endsWith('/1') ? Promise.resolve(incident) : unavailable.promise)
  const router = mount('/app/device-incidents/1?page=2')
  await screen.findByAltText('Ảnh minh chứng 1')
  expect(screen.getByRole('link', { name: 'Sự cố thiết bị' }).getAttribute('href')).toBe('/app/device-incidents?page=2')
  await act(() => router.navigate('/app/device-incidents/42'))
  expect(screen.queryByAltText('Ảnh minh chứng 1')).toBeNull()
  expect(screen.getByText('Đang tải dữ liệu...')).toBeTruthy()
  await act(() => unavailable.reject(Object.assign(new Error(), { status: 404 })))
  await screen.findByText('Không tìm thấy hồ sơ sự cố.')
  await act(() => router.navigate('/app/device-incidents/invalid'))
  expect(screen.getByText('Mã hồ sơ sự cố không hợp lệ.')).toBeTruthy()
  expect(request.mock.calls.map(([path]) => path)).toEqual(['/api/device-incidents/1', '/api/device-incidents/42'])
})

it.each([
  ['contractId=6&assignmentId=44', { id: 6, farmId: 8 }, { rentalDeviceAssignmentId: 44 }, '/app/rental-contracts?contractId=6'],
  ['electronicRentalId=73', { id: 6, farmId: 8, electronicRentalId: 73 }, { rentalContractId: 6, stockSerialId: 44 }, '/app/rental-contracts/electronic/73'],
])('resolves a rental entry against the authorized catalog (%s)', async (search, row, source, parent) => {
  const request = mockApi()
  const normal = request.getMockImplementation()
  api.get.mockImplementation(async path => ({ items: path === reportable ? [row] : [], pagination: { totalPages: 1 } }))
  request.mockImplementation((path, options) => path.endsWith('/devices')
    ? Promise.resolve({ ...row, devices: [legacyDevice] }) : normal(path, options))
  mount('/app/device-incidents/new?' + search)
  await screen.findByRole('option', { name: /SN-42/ })
  const device = screen.getByLabelText('Thiết bị được giao')
  if (row.electronicRentalId) fireEvent.change(device, { target: { value: '44' } })
  else expect(device.disabled).toBe(true)
  expect(screen.getByRole('link', { name: /Hợp đồng/ }).getAttribute('href')).toBe(parent)
  fireEvent.change(screen.getByLabelText('Mô tả sự cố'), { target: { value: 'Check device' } })
  fireEvent.click(screen.getByRole('button', { name: 'Gửi báo cáo sự cố' }))
  await screen.findByText(sent)
  expect(request).toHaveBeenCalledWith('/api/device-incidents', expect.objectContaining({ method: 'POST', body: expect.objectContaining(source) }))
})

it('shows accepted equipment before activation with a single evidence picker and blocks sending', async () => {
  const request = mockApi()
  api.get.mockImplementation(async path => ({ items: path === '/api/farms'
    ? [{ id: 2, name: 'An Hoa', isActive: false, awaitingActivation: true, supportDevices: [
      { setupId: 1, zoneId: 21, name: 'Gateway A', serial: 'SN01' },
      { setupId: 2, zoneId: 22, name: 'Gateway B', serial: 'SN02' },
    ] }] : [{ id: 21, name: 'Zone A' }, { id: 22, name: 'Zone B' }], pagination: { totalPages: 1 } }))
  mount()
  await screen.findByText('An Hoa')
  fireEvent.change(screen.getByLabelText('Nông trại'), { target: { value: '2' } })
  await screen.findByText(/Gateway A/)
  fireEvent.change(screen.getByLabelText('Khu vực'), { target: { value: '21' } })
  expect(screen.queryByText(/Gateway B/)).toBeNull()
  fireEvent.change(screen.getByLabelText('Thiết bị gặp sự cố'), { target: { value: 'preview:1' } })
  expect(screen.getByRole('button', { name: 'Gửi báo cáo sự cố' }).disabled).toBe(true)
  expect(document.querySelectorAll('input[type=file]')).toHaveLength(1)
  expect(screen.getByLabelText('Chọn ảnh hoặc video').accept).toContain('video/mp4')
  await chooseUnknown()
  fireEvent.submit(screen.getByRole('form'))
  expect(request.mock.calls.some(([, options]) => options.method === 'POST')).toBe(false)
})
