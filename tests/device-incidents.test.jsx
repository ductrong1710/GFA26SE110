import { afterEach, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import DeviceIncidentsPage from '../src/pages/app/DeviceIncidentsPage'
import { api } from '../src/services/api'
import { PERMISSIONS as P } from '../src/config/permissions'

const auth = vi.hoisted(() => ({ owner: true, manage: false }))
vi.mock('../src/context/AuthContext', () => ({ useAuth: () => ({ can: permission => auth.owner && permission === P.INCIDENTS_CREATE || auth.manage && permission === P.SERVICE_JOBS_MANAGE }) }))
afterEach(() => { cleanup(); vi.restoreAllMocks(); auth.owner = true; auth.manage = false })
const incident = { id: 1, farmId: 8, rentalDeviceAssignmentId: 44, deviceCode: 'SN-42', description: 'No signal', reportedAt: '2026-10-29T00:00:00Z', status: 'OPEN', reporterId: 9, missionId: null, images: [{ contentType: 'image/png', dataBase64: 'aGVsbG8=' }] }
const reportable = '/api/device-incidents/reportable-contracts'
const legacyDevice = { id: 44, uavId: 2, serial: 'SN-42', name: 'UAV', installationLocation: 'Canal edge', farmId: 8, kind: 'LEGACY' }
const sent = 'Đã gửi báo cáo sự cố #1.'
function mockApi(fail = false) {
  return vi.spyOn(api, 'request').mockImplementation(async (path, options = {}) => {
    if (options.method === 'POST') { if (fail) throw Object.assign(new Error('Device is no longer assigned.'), { status: 422 }); return incident }
    if (path === '/api/missions/12') return { id: 12, name: 'Failed flight', status: 'FAILED', farm: { id: 8 }, uav: { id: 2 } }
    if (path === reportable) return { items: [{ id: 6, farmId: 8, farmName: 'North', status: 'EXPIRED' }], pagination: { totalPages: 1 } }
    if (path === reportable + '/6/devices') return { farmId: 8, devices: [legacyDevice] }
    if (path === '/api/device-incidents/1') return incident
    return { items: [incident], pagination: { totalItems: 1 } }
  })
}
function mount(url = '/app/device-incidents') { render(<MemoryRouter initialEntries={[url]}><DeviceIncidentsPage /></MemoryRouter>) }
const activeFarm = { id: 8, name: 'North farm', isActive: true }
function farmCatalog(items) {
  return vi.spyOn(api, 'get').mockResolvedValue({ items, pagination: { totalPages: 1 } })
}
function changeSource(value) {
  fireEvent.change(screen.getByLabelText('Cách báo sự cố'), { target: { value } })
}
it('loads active farms on demand and reports without a rental contract', async () => {
  const get = farmCatalog([activeFarm, { id: 9, name: 'Inactive farm', isActive: false }])
  const request = mockApi()
  const normal = request.getMockImplementation()
  request.mockImplementation((path, options) => path === reportable ? Promise.resolve({ items: [], pagination: { totalPages: 0 } }) : normal(path, options))
  mount()
  await screen.findByText('Không có hợp đồng đủ điều kiện báo sự cố.')
  expect(get).not.toHaveBeenCalled()
  changeSource('farm')
  await screen.findByRole('option', { name: activeFarm.name })
  expect(screen.queryByRole('option', { name: 'Inactive farm' })).toBeNull()
  fireEvent.change(screen.getByLabelText('Nông trại'), { target: { value: '8' } })
  fireEvent.change(screen.getByLabelText('Incident description'), { target: { value: '  Mất dữ liệu  ' } })
  fireEvent.click(screen.getByRole('button', { name: 'Report incident' }))
  await screen.findByText(sent)
  expect(request).toHaveBeenCalledWith('/api/device-incidents', { method: 'POST', toast: false, body: { farmId: 8, description: 'Mất dữ liệu', images: [] } })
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
  fireEvent.change(screen.getByLabelText('Incident description'), { target: { value: 'Mất dữ liệu' } })
  fireEvent.click(screen.getByRole('button', { name: 'Report incident' }))
  await screen.findByText(sent)
  expect(request).toHaveBeenCalledWith('/api/device-incidents', { method: 'POST', toast: false, body: { farmId: 8, description: 'Mất dữ liệu', images: [], missionId: 12 } })
})
it('reports a farm from a later page without sending the previously selected assignment', async () => {
  const request = mockApi()
  const get = vi.spyOn(api, 'get').mockImplementation(async (_, { page }) => ({
    items: page === 1 ? [{ ...activeFarm, id: 1, isActive: false }] : [activeFarm], pagination: { totalPages: 2 },
  }))
  mount()
  await fill()
  fireEvent.change(screen.getByLabelText('Add evidence images'), { target: { files: [new File(['photo'], 'sensor.png', { type: 'image/png' })] } })
  await screen.findByAltText('Evidence image 1')
  changeSource('farm')
  await screen.findByRole('option', { name: activeFarm.name })
  fireEvent.change(screen.getByLabelText('Nông trại'), { target: { value: '8' } })
  fireEvent.click(screen.getByRole('button', { name: 'Report incident' }))
  await screen.findByText(sent)
  expect(get.mock.calls.map(([, query]) => query.page)).toEqual([1, 2])
  expect(request).toHaveBeenCalledWith('/api/device-incidents', { method: 'POST', toast: false,
    body: { farmId: 8, description: 'No signal', images: [{ contentType: 'image/png', dataBase64: btoa('photo') }] } })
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
  mount('/app/device-incidents' + (missionId ? '?missionId=' + missionId : ''))
  changeSource('farm')
  await screen.findByText(message)
  expect(screen.getByRole('button', { name: 'Report incident' }).disabled).toBe(true)
  expect(request.mock.calls.filter(([, options]) => options?.method === 'POST')).toHaveLength(0)
})
it('clears source identities and preserves the description when switching back to equipment', async () => {
  const request = mockApi()
  farmCatalog([activeFarm])
  mount()
  await fill()
  changeSource('farm')
  await screen.findByRole('option', { name: activeFarm.name })
  fireEvent.change(screen.getByLabelText('Nông trại'), { target: { value: '8' } })
  changeSource('device')
  expect(screen.getByLabelText('Rental contract').value).toBe('')
  expect(screen.getByLabelText('Incident description').value).toBe('No signal')
  expect(screen.getByRole('button', { name: 'Report incident' }).disabled).toBe(true)
  await fill()
  fireEvent.click(screen.getByRole('button', { name: 'Report incident' }))
  await screen.findByText(sent)
  expect(request).toHaveBeenCalledWith('/api/device-incidents', { method: 'POST', toast: false, body: { rentalDeviceAssignmentId: 44, description: 'No signal', images: [] } })
})
it('shows a resolved incident without offering another service job', async () => {
  auth.owner = false; auth.manage = true
  const resolved = { ...incident, status: 'RESOLVED' }
  vi.spyOn(api, 'get').mockResolvedValue({ items: [], pagination: { totalPages: 1 } })
  vi.spyOn(api, 'request').mockImplementation(async path => path.endsWith('/1') ? resolved : { items: [resolved], pagination: { totalItems: 1 } })
  mount()
  fireEvent.click(await screen.findByRole('button', { name: 'Open incident #1' }))
  await screen.findByAltText('Evidence image 1')
  expect(screen.queryByRole('button', { name: 'Create service job' })).toBeNull()
})
async function fill() {
  await screen.findByRole('option', { name: /Contract #6/ })
  expect(screen.queryByRole('option', { name: /Contract #7/ })).toBeNull()
  fireEvent.change(screen.getByLabelText('Rental contract'), { target: { value: '6' } })
  await screen.findByRole('option', { name: /SN-42/ })
  expect(screen.queryByRole('option', { name: /RETURNED/ })).toBeNull()
  fireEvent.change(screen.getByLabelText('Assigned device'), { target: { value: '44' } })
  fireEvent.change(screen.getByLabelText('Incident description'), { target: { value: 'No signal' } })
}
it('submits the rental assignment identity, including expired rentals, and displays saved evidence', async () => {
  const request = mockApi(); mount(); await fill()
  fireEvent.click(screen.getByRole('button', { name: 'Report incident' }))
  await screen.findByText(sent)
  expect(request).toHaveBeenCalledWith('/api/device-incidents', { method: 'POST', toast: false, body: { rentalDeviceAssignmentId: 44, description: 'No signal', images: [] } })
  expect(screen.getByAltText('Evidence image 1').src).toBe('data:image/png;base64,aGVsbG8=')
})
it('keeps the owner draft after rejection', async () => {
  mockApi(true); mount(); await fill()
  fireEvent.click(screen.getByRole('button', { name: 'Report incident' }))
  expect(await screen.findByRole('alert')).toHaveProperty('textContent', 'Không thể gửi báo cáo với thiết bị đã chọn. Vui lòng kiểm tra hợp đồng, thiết bị và nội dung báo cáo.')
  expect(screen.getByLabelText('Incident description').value).toBe('No signal')
  expect(screen.getByLabelText('Assigned device').value).toBe('44')
})
it('lets administrators read incident details without reporting or rental lookups', async () => {
  auth.owner = false; const request = mockApi(); mount()
  fireEvent.click(await screen.findByRole('button', { name: 'Open incident #1' }))
  expect(await screen.findByAltText('Evidence image 1')).toBeTruthy()
  expect(screen.queryByRole('button', { name: 'Report incident' })).toBeNull()
  expect(request.mock.calls.some(([path]) => path.startsWith(reportable))).toBe(false)
})
it('includes a linked mission in the submitted incident', async () => {
  const request = mockApi(); mount('/app/device-incidents?missionId=12'); await fill()
  expect(await screen.findByText(/Failed flight/)).toBeTruthy()
  fireEvent.click(screen.getByRole('button', { name: 'Report incident' }))
  await screen.findByText(sent)
  expect(request).toHaveBeenCalledWith('/api/device-incidents', { method: 'POST', toast: false, body: { rentalDeviceAssignmentId: 44, description: 'No signal', images: [], missionId: 12 } })
})
it('allows reporting a sensor targeted by the linked mission', async () => {
  const request = mockApi(); const normal = request.getMockImplementation()
  request.mockImplementation((path, options) => {
    if (path === '/api/missions/12') return Promise.resolve({ id: 12, name: 'Failed collection', farm: { id: 8 }, targets: [{ sensorNodeId: 5 }] })
    if (path === reportable + '/6/devices') return Promise.resolve({ farmId: 8, devices: [{ ...legacyDevice, uavId: null, sensorNodeId: 5, name: 'Sensor' }] })
    return normal(path, options)
  })
  mount('/app/device-incidents?missionId=12'); await fill()
  fireEvent.click(screen.getByRole('button', { name: 'Report incident' }))
  await screen.findByText(sent)
})
it('blocks submission when the linked mission cannot be read', async () => {
  const request = mockApi(); const normal = request.getMockImplementation()
  request.mockImplementation((path, options) => path === '/api/missions/12' ? Promise.reject(new Error('Mission access denied')) : normal(path, options))
  mount('/app/device-incidents?missionId=12'); await fill()
  expect(await screen.findByText('Không tải được nhiệm vụ liên kết.')).toBeTruthy()
  expect(screen.getByRole('button', { name: 'Report incident' }).disabled).toBe(true)
  expect(request.mock.calls.filter(([, options]) => options?.method === 'POST')).toHaveLength(0)
})
it('waits for images before submitting their encoded data', async () => {
  const request = mockApi(); mount(); await fill()
  fireEvent.change(screen.getByLabelText('Add evidence images'), { target: { files: [new File(['photo'], 'evidence.png', { type: 'image/png' })] } })
  expect(screen.getByRole('button', { name: 'Report incident' }).disabled).toBe(true)
  await screen.findByAltText('Evidence image 1')
  fireEvent.click(screen.getByRole('button', { name: 'Report incident' }))
  await screen.findByText(sent)
  expect(request).toHaveBeenCalledWith('/api/device-incidents', { method: 'POST', toast: false, body: { rentalDeviceAssignmentId: 44, description: 'No signal', images: [{ contentType: 'image/png', dataBase64: btoa('photo') }] } })
})

it('submits the canonical stock serial and clears device selection when switching contracts', async () => {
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
  mount(); await fill()
  fireEvent.change(screen.getByLabelText('Rental contract'), { target: { value: '9' } })
  await screen.findByRole('option', { name: /Cảm biến đất · MF01-S44 · M-1 · Khu vực Zone A/ })
  expect(screen.getByLabelText('Assigned device').value).toBe('')
  fireEvent.change(screen.getByLabelText('Assigned device'), { target: { value: '44' } })
  fireEvent.click(screen.getByRole('button', { name: 'Report incident' }))
  await screen.findByText(sent)
  expect(request).toHaveBeenCalledWith('/api/device-incidents', { method: 'POST', toast: false,
    body: { rentalContractId: 9, stockSerialId: 44, description: 'No signal', images: [] } })
})
