import { afterEach, expect, it, vi } from 'vitest'
import { act, cleanup, fireEvent, render as renderComponent, screen, waitFor, within } from '@testing-library/react'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import InstallationJobsPage, { InstallationJobDetailPage, InstallationWorkspacePage } from '../src/features/installations/pages/InstallationJobsPage'
import InstallationQueue from '../src/features/installations/components/InstallationQueue'
import JobAssignmentForm from '../src/features/installations/components/JobAssignmentForm'
import InstallationGroundTests from '../src/features/installations/components/InstallationGroundTests'
import InstallationTests from '../src/features/installations/components/InstallationTests'
import InstallationFieldWork from '../src/features/installations/components/InstallationFieldWork'
import ZonePlacement from '../src/features/installations/components/ZonePlacement'
import AutomaticSetupStatus from '../src/features/installations/components/AutomaticSetupStatus'
import FarmDeviceLink from '../src/features/installations/components/FarmDeviceLink'
import InstallationPlacementMap from '../src/features/installations/components/InstallationPlacementMap'
import { FieldDialog } from '../src/features/installations/components/FieldDialog'
import { api } from '../src/shared/api'
import { timeoutMessage } from '../src/shared/utils/errorMessage.js'
import { PERMISSIONS as P } from '../src/app/config/permissions'

vi.mock('../src/app/providers/AuthContext', () => ({ useAuth: () => ({ user: { id: 9 }, can: permission => permission === P.INSTALLATIONS_WORK }) }))
afterEach(() => { cleanup(); vi.restoreAllMocks(); vi.unstubAllGlobals() })
function render(component) { return renderComponent(<MemoryRouter>{component}</MemoryRouter>) }

function farmLinkView() {
  const main = { equipmentScope: 'FARM', lineId: 1 }
  return { farmBoundary: { type: 'Polygon', coordinates: [[[106, 10], [107, 10], [107, 11], [106, 11], [106, 10]]] },
    devices: [{ ...main, serialId: 6, serial: 'UAV-1', deploymentRole: 'UAV' },
      { ...main, serialId: 7, serial: 'frty', deploymentRole: 'UAV_GATEWAY' },
      { ...main, serialId: 8, serial: 'spare', lineId: null, deploymentRole: 'UAV_GATEWAY' }] }
}

it('links only the issued pair without takeoff coordinates or IoT registration', () => {
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} })
  const change = vi.fn()
  render(<FarmDeviceLink view={farmLinkView()} change={change} />)
  expect(screen.getByText('frty')).toBeTruthy()
  expect(screen.queryByText('spare')).toBeNull()
  const button = screen.getByText('Xác nhận liên kết')
  expect(screen.queryByLabelText('Vĩ độ')).toBeNull()
  fireEvent.click(button)
  expect(change).toHaveBeenCalledWith('/connections/assign-uav',
    { uavSerialId: 6, uavGatewaySerialId: 7, confirmFarm: true }, 'PUT')
})

it('confirms just the issued receiver without an aircraft identity', () => {
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} })
  const change = vi.fn()
  const view = farmLinkView()
  view.devices = view.devices.filter(d => d.deploymentRole !== 'UAV')
  render(<FarmDeviceLink view={view} change={change} />)
  fireEvent.click(screen.getByText('Xác nhận Raspberry Pi'))
  expect(change).toHaveBeenCalledWith('/connections/assign-uav',
    { uavGatewaySerialId: 7, confirmFarm: true, confirmPiOnly: true }, 'PUT')
})

it('excludes faulty and out-of-scope receivers before selecting a unique replacement', () => {
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} })
  const view = farmLinkView()
  view.faults = [{ serialId: 7 }]
  view.devices.push({ ...view.devices[1], serialId: 9, serial: 'PI-2', sku: 'PI-SKU', name: 'Station' },
    { ...view.devices[1], serialId: 10, zoneId: 1 })
  const change = vi.fn()
  render(<FarmDeviceLink view={view} change={change} />)
  expect(screen.getByText('Station · SKU PI-SKU')).toBeTruthy()
  fireEvent.click(screen.getByText('Xác nhận liên kết'))
  expect(change).toHaveBeenCalledWith('/connections/assign-uav',
    { uavSerialId: 6, uavGatewaySerialId: 9, confirmFarm: true }, 'PUT')
})

it('requires a choice for multiple primary receivers and excludes spares', () => {
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} })
  const view = farmLinkView()
  view.devices.push({ ...view.devices[1], serialId: 9, serial: 'PI-2' })
  render(<FarmDeviceLink view={view} />)
  fireEvent.mouseDown(screen.getByRole('combobox', { name: 'UAV Gateway (Raspberry Pi)' }))
  expect(screen.getAllByText('PI-2').length).toBeGreaterThan(0)
  expect(screen.queryByText('spare')).toBeNull()
  expect(screen.getByText('Xác nhận liên kết').disabled).toBe(true)
})

it('distinguishes an older backend from a missing Raspberry Pi', () => {
  const request = vi.spyOn(api, 'request')
  const view = { wiring: [{ gatewaySerialId: 9 }], devices: [
    { lineId: 7, equipmentScope: 'FARM', positionConfirmed: false },
    { serialId: 9, deploymentRole: 'SENSOR_GATEWAY', positionConfirmed: true }] }
  render(<AutomaticSetupStatus view={view} jobId={2} />)
  expect(screen.getByText(/Cần cập nhật Backend/)).toBeTruthy()
  expect(request).not.toHaveBeenCalled()
})

it('waits for confirmation instead of requesting gateway setup for an unpaired farm', () => {
  const request = vi.spyOn(api, 'request')
  const view = { canLinkFarm: true, farmLinked: false, wiring: [{ gatewaySerialId: 9 }],
    devices: [{ serialId: 9, deploymentRole: 'SENSOR_GATEWAY', positionConfirmed: true }] }
  render(<AutomaticSetupStatus view={view} jobId={2} />)
  expect(screen.getByText(/Các đấu nối đã lưu sẽ được dùng lại/)).toBeTruthy()
  expect(request).not.toHaveBeenCalled()
})

it('checks ground connectivity for a confirmed receiver without offering flight', async () => {
  const view = { canLinkFarm: true, farmLinked: false, wiring: [{ gatewaySerialId: 9 }],
    devices: [{ ...farmLinkView().devices[1], positionConfirmed: true },
      { serialId: 9, deploymentRole: 'SENSOR_GATEWAY', positionConfirmed: true }] }
  vi.spyOn(api, 'request').mockResolvedValue({ configuration: { version: 1, configuration: { commissioningScope: 'GROUND_COMMISSIONING' } },
    checks: [{ code: 'pi', label: 'Pi', status: 'SUCCESS' }, { code: 'readings', message: 'Chưa có đối soát' }] })
  const onTests = vi.fn()
  render(<AutomaticSetupStatus view={view} jobId={2} onTests={onTests} />)
  expect(await screen.findByText(/Pi · Đã xác nhận/)).toBeTruthy()
  fireEvent.click(screen.getByRole('button', { name: 'Mở kiểm thử IoT mặt đất' }))
  expect(onTests).toHaveBeenCalledOnce()
  expect(screen.getByText(/Chưa có đối soát/)).toBeTruthy()
  expect(screen.queryByRole('button', { name: /Bay kiểm thử/ })).toBeNull()
  expect(screen.queryByText('Kiểm thử đạt')).toBeNull()
})

it('does not infer a passing test from configuration ACKs', async () => {
  const view = { farmLinked: true, wiring: [{ gatewaySerialId: 9 }],
    devices: [{ serialId: 9, deploymentRole: 'SENSOR_GATEWAY', positionConfirmed: true }] }
  vi.spyOn(api, 'request').mockResolvedValue({ configuration: { version: 2, uavGatewayAcknowledgedAt: 'now', sensorGatewayAcknowledgedAt: 'now' },
    checks: [{ code: 'identity', status: 'SUCCESS' }, { code: 'configuration', status: 'SUCCESS' }] })
  render(<AutomaticSetupStatus view={view} jobId={2} />)
  expect(await screen.findByText(/Đã áp dụng cấu hình/)).toBeTruthy()
  expect(screen.queryByText('Kiểm thử đạt')).toBeNull()
})

it('shows automatic status only for the selected zone without asking for device credentials or pins', async () => {
  const retry = vi.fn()
  const onTests = vi.fn()
  const view = { devices: [1, 2].map(id => ({ zoneId: id, deploymentRole: 'SENSOR_GATEWAY', positionConfirmed: true,
    serialId: id, serial: 'GW-' + id })), wiring: [{ gatewaySerialId: 1 }, { gatewaySerialId: 2 }] }
  const request = vi.spyOn(api, 'request').mockResolvedValue({ checks: [], configuration: null })
  render(<AutomaticSetupStatus view={view} jobId={42} selectedZone="1" retry={retry} onTests={onTests} />)
  fireEvent.click(await screen.findByRole('button', { name: 'Thử lại' }))
  expect(request.mock.calls.map(([path]) => path)).toEqual(['/api/installation-jobs/42/device-setup/1'])
  expect(screen.queryByText('GW-2')).toBeNull()
  expect(screen.queryByRole('combobox')).toBeNull()
  expect(retry).toHaveBeenCalledOnce()
  fireEvent.click(screen.getByRole('button', { name: /Bay kiểm thử/ }))
  expect(onTests).toHaveBeenCalledOnce()
})

it('separates Pi receipt from ESP application and reports missing credentials', async () => {
  const view = { devices: [{ deploymentRole: 'SENSOR_GATEWAY', positionConfirmed: true, serialId: 7, serial: 'GW-7' }],
    wiring: [{ gatewaySerialId: 7 }] }
  vi.spyOn(api, 'request').mockResolvedValue({ configuration: { version: 2, uavGatewayAcknowledgedAt: '2026-12-15T00:00:00Z' },
    checks: [{ code: 'revision', status: 'SUCCESS' }, { code: 'credential', message: 'Thiếu credential ESP8266' }] })
  render(<AutomaticSetupStatus view={view} jobId={42} />)
  expect(await screen.findByText('Chờ ESP8266 áp dụng cấu hình.')).toBeTruthy()
  expect(screen.getByText('Thiếu credential ESP8266')).toBeTruthy()
})

it('keeps both zone layers visible while switching the overview device panel', () => {
  vi.stubGlobal('ResizeObserver', class { observe() {} disconnect() {} })
  const zones = [1, 2].map(id => ({ id, name: 'Zone ' + id, boundary: {
    type: 'Polygon', coordinates: [[[id, 10], [id + .5, 10], [id, 11], [id, 10]]],
  } }))
  const view = { zones, surveyGeometry: { zones }, devices: zones.map(({ id }) => ({
    serialId: id, serial: 'SN-' + id, zoneId: id, deploymentRole: 'SENSOR_GATEWAY', name: 'Gateway',
    positionConfirmed: true, latitude: 10.1, longitude: id + .1,
  })) }
  const overview = id => <InstallationPlacementMap view={view} selectedZone={id} installedOnly onZoneSelect={vi.fn()} />
  const { container, rerender } = renderComponent(overview('1'))
  for (const id of [1, 2]) {
    rerender(overview(String(id)))
    expect(container.querySelectorAll('.installation-measured-outline')).toHaveLength(2)
    expect(container.querySelectorAll('.installation-survey-outline')).toHaveLength(4)
    expect(container.querySelectorAll('[aria-label^="Thực tế · Gateway"]')).toHaveLength(2)
    expect(container.querySelectorAll('.installation-measured-outline.installation-zone-selected')).toHaveLength(1)
    expect(container.querySelector('[aria-current="true"]').textContent).toContain('Zone ' + id)
    expect(screen.getByRole('region', { name: 'Gateway SN-' + id })).toBeTruthy()
    expect(screen.queryByRole('region', { name: 'Gateway SN-' + (3 - id) })).toBeNull()
  }
})

it('groups zone devices by saved gateway wiring and keeps unassigned sensors visible', () => {
  vi.stubGlobal('ResizeObserver', class { observe() {} disconnect() {} })
  const view = {
    zones: [{ id: 1, name: 'Zone A' }, { id: 2, name: 'Zone B' }],
    devices: [1, 2, 3, 4, 5, 6].map(id => ({ serialId: id, serial: 'SN-' + id, zoneId: id === 6 ? 2 : 1,
      deploymentRole: id <= 2 ? 'SENSOR_GATEWAY' : 'SENSOR', name: 'Thiết bị ' + id })),
    draft: { wiring: [{ gatewaySerialId: 2, sensorSerialId: 3, pin: 'D2' },
      { gatewaySerialId: 1, sensorSerialId: 4, pin: 'A0' }] },
  }
  render(<InstallationPlacementMap view={view} selectedZone="1" installedOnly />)
  const first = screen.getByRole('region', { name: 'Gateway SN-1' })
  const second = screen.getByRole('region', { name: 'Gateway SN-2' })
  expect(first.textContent).toContain('SN-4')
  expect(first.textContent).toContain('Chân A0')
  expect(first.textContent).not.toContain('SN-3')
  expect(second.textContent).toContain('SN-3')
  expect(second.textContent).toContain('Chân D2')
  expect(screen.getByText('SN-5').closest('section').textContent).toContain('Chưa nối Gateway')
  expect(screen.queryByText('SN-6')).toBeNull()
})

it('opens a separate placement page from the overview and returns to the selected zone', async () => {
  vi.stubGlobal('ResizeObserver', class { observe() {} disconnect() {} })
  const boundary = { type: 'Polygon', coordinates: [[[106, 10], [107, 10], [107, 11], [106, 11], [106, 10]]] }
  const t = new Date().toISOString()
  const job = { id: 42, technicianId: 9 }
  const zones = [{ id: 1, name: 'Zone A' }, { id: 2, name: 'Zone B' }]
  const view = {
    status: 'IN_PROGRESS', canWork: true, serverTime: t, requiresActualBoundary: true,
    trips: [{ id: 1, departedAt: t, arrivedAt: t, installationStartedAt: t, plan: { appointmentAt: t } }],
    zones, devices: [], faults: [], requirements: [], reports: [], farmBoundary: boundary, surveyGeometry: { zones, boundary },
  }
  vi.spyOn(api, 'request').mockImplementation(async path => path.endsWith('/42') ? job :
    path.endsWith('connections') ? { assets: [], configurations: [] } : view)
  renderComponent(<MemoryRouter initialEntries={['/app/installation-jobs/42?page=3&search=Farm&work=devices']}>
    <Routes>
      <Route path="/app/installation-jobs/:jobId" element={<InstallationFieldWork job={job} />} />
      <Route path="/app/installation-jobs/:jobId/devices/placement" element={<InstallationWorkspacePage devicePlacement />} />
    </Routes>
  </MemoryRouter>)
  const filter = await screen.findByRole('combobox', { name: 'Phạm vi hiển thị' })
  expect(screen.queryByText('Cấu hình và kiểm tra IoT')).toBeNull()
  expect(screen.getByRole('button', { name: /Bay kiểm thử thiết bị/ })).toBeTruthy()
  expect(api.request.mock.calls.some(([path]) => path.endsWith('/connections'))).toBe(false)
  await waitFor(() => expect(document.querySelector('.installation-measured-outline')).toBeTruthy())
  const outline = document.querySelector('.installation-measured-outline')
  expect(outline.closest('[data-layer="actual"]')).toBeTruthy()
  fireEvent.click(screen.getByRole('button', { name: 'Đối chiếu' }))
  expect(outline.closest('[data-layer="both"]')).toBeTruthy()
  expect(document.querySelector('.installation-difference').getAttribute('fill-rule')).toBe('evenodd')
  fireEvent.click(screen.getByRole('button', { name: 'AE khảo sát' }))
  expect(outline.closest('[data-layer="survey"]')).toBeTruthy()
  fireEvent.click(screen.getByRole('button', { name: 'KTV thực tế' }))
  expect(outline.isConnected).toBe(true)
  expect(screen.queryByRole('combobox', { name: 'Khu vực' })).toBeNull()
  fireEvent.change(filter, { target: { value: '2' } })
  fireEvent.click(screen.getByRole('link', { name: 'Xác nhận vị trí lắp đặt thiết bị' }))
  expect((await screen.findByRole('combobox', { name: 'Khu vực' })).value).toBe('2')
  expect(screen.getByRole('link', { name: 'Công việc lắp đặt' }).getAttribute('href')).toBe('/app/installation-jobs?page=3&search=Farm')
  expect(screen.getByRole('link', { name: 'Công việc #42' }).getAttribute('href')).toBe('/app/installation-jobs/42?page=3&search=Farm&work=devices&zone=2')
  expect(screen.queryByText('Tổng quan vị trí lắp đặt')).toBeNull()
  expect(screen.queryByRole('link', { name: 'Về tổng quan vị trí lắp đặt' })).toBeNull()
})

it('places a sensor within the measured zone and preserves other wiring when saving its pin', async () => {
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} })
  const boundary = { type: 'Polygon', coordinates: [[[106, 10], [107, 10], [107, 11], [106, 11], [106, 10]]] }
  const shape = { confirmedOnSite: true, boundary }
  const device = (serialId, deploymentRole, zoneId = 1) => ({
    serialId, lineId: serialId, serial: 'SN-' + serialId, name: 'Thiết bị', deploymentRole, zoneId,
  })
  const other = { sensorSerialId: 7, gatewaySerialId: 2, pin: 'D1' }
  const view = {
    revision: 10, draft: { wiring: [other], notes: 'Giữ lại' }, zones: [{ id: 1, name: 'Zone A' }],
    actualGeometry: { farm: shape, zones: [{ zoneId: 1, shape }] },
    devices: [{ ...device(7, 'SENSOR'), positionConfirmed: true, driverCode: 'DHT11', latitude: 10.2, longitude: 106.2 },
      { ...device(12, 'SENSOR'), driverCode: 'DHT11', positionConfirmed: true },
      { ...device(1, 'SENSOR'), typeId: 9, driverCode: 'DHT11' },
      { ...device(2, 'SENSOR_GATEWAY'), sensorBoardCode: 'BOARD', positionConfirmed: true,
        latitude: 10.12345678, longitude: 106.87654321, rawGpsLatitude: 11, rawGpsLongitude: 107 },
      device(3, 'UAV'), device(4, 'SENSOR_GATEWAY', 2), { ...device(5, 'SENSOR', null), typeId: 9, lineId: null },
      { ...device(6, 'SENSOR', 2), typeId: 9 }, { ...device(8, 'SENSOR', 2), typeId: 9, lineId: null },
      { ...device(9, 'SENSOR'), driverCode: 'SOIL_MOISTURE' }, { ...device(10, 'SENSOR_GATEWAY'), typeId: 10 },
      { ...device(11, null, null), typeId: 10, lineId: null }],
  }
  const request = vi.spyOn(api, 'request').mockImplementation(async path =>
    path.endsWith('catalog') ? { drivers: [{ code: 'DHT11', signal: 'DIGITAL' }, { code: 'SOIL_MOISTURE', signal: 'ANALOG' }],
      boards: [{ code: 'BOARD', pins: ['D1', 'D2', 'A0'].map(code => ({ code, label: code, signal: code === 'A0' ? 'ANALOG' : 'DIGITAL' })) }] } : { ...view, revision: 11 })
  const onFault = vi.fn()
  render(<ZonePlacement view={view} path="/field" workspaceLink="/workspace" setPending={vi.fn()} reload={vi.fn()} onFault={onFault} />)
  const gateway = screen.getByRole('combobox', { name: 'Sensor Gateway' })
  expect(screen.getByRole('button', { name: 'Lấy vị trí GPS' }).disabled).toBe(false)
  expect(screen.queryByLabelText('Đã kiểm tra hoạt động tại chỗ')).toBeNull()
  expect(screen.getByRole('button', { name: 'Báo lỗi' }).disabled).toBe(true)
  expect(screen.getByRole('button', { name: 'Xác nhận thiết bị' }).disabled).toBe(true)
  const values = select => [...select.options].map(row => row.value)
  const open = input => {
    fireEvent.mouseDown(input)
    return document.getElementById(input.getAttribute('aria-controls')).parentElement
  }
  const pick = (input, id) => {
    const popup = input.getAttribute('aria-expanded') === 'true'
      ? document.getElementById(input.getAttribute('aria-controls')).parentElement : open(input)
    fireEvent.click([...popup.querySelectorAll('.placement-serial')].find(el => el.textContent === 'SN-' + id))
  }
  const serials = input => [...open(input).querySelectorAll('.placement-serial')].map(el => el.textContent)
  expect(serials(gateway)).toEqual(['SN-2', 'SN-10', 'SN-11'])
  const change = (element, value) => fireEvent.change(element, { target: { value } })
  pick(gateway, '11')
  expect(screen.getByLabelText('Gateway cần thay').closest('.placement-picker').textContent).toContain('SN-10')
  pick(gateway, '2')
  const directions = screen.getByRole('link', { name: /Chỉ đường bằng Google Maps đến SN-2/ })
  expect(new URL(directions.href).searchParams.get('destination')).toBe('10.12345678,106.87654321')
  expect(directions.target).toBe('_blank')
  fireEvent.click(screen.getByRole('button', { name: 'Chỉnh sửa Gateway' }))
  expect(screen.queryByRole('table')).toBeNull()
  expect(screen.queryByRole('combobox', { name: 'Cảm biến' })).toBeNull()
  expect(screen.queryByRole('button', { name: /Thực tế .*SN-7/ })).toBeNull()
  screen.getByRole('button', { name: /Thực tế .*SN-2/ })
  fireEvent.click(screen.getByRole('button', { name: 'Hủy' }))
  screen.getByRole('table', { name: 'Cảm biến đã kết nối' })
  let select = screen.getByRole('combobox', { name: 'Cảm biến' })
  screen.getByText('Zone A · Đã lắp 1/4')
  expect(serials(select)).toEqual(['SN-1', 'SN-9', 'SN-12', 'SN-7'])
  expect(screen.getByText('✓ Đã lắp · D1').closest('.placement-choice').textContent).toContain('SN-7')
  expect(screen.getByText('Chờ nối chân').closest('.placement-choice').textContent).toContain('SN-12')
  pick(select, '1')
  fireEvent.click(screen.getByRole('button', { name: 'Báo lỗi SN-7' }))
  expect(onFault).toHaveBeenCalledWith(expect.objectContaining({ serialId: 7, zoneId: 1 }))
  const route = screen.getByRole('link', { name: /Chỉ đường bằng Google Maps đến SN-7/ })
  expect(new URL(route.href).searchParams.get('destination')).toBe('10.2,106.2')
  fireEvent.click(screen.getByRole('button', { name: 'Chỉnh sửa SN-7' }))
  screen.getByText(/Chỉnh sửa kết nối cảm biến/)
  const update = screen.getByRole('button', { name: 'Cập nhật' })
  await screen.findByRole('option', { name: 'D1' })
  expect(update.disabled).toBe(true)
  change(screen.getByLabelText('Chân kết nối'), 'D2')
  expect(update.disabled).toBe(false)
  change(screen.getByLabelText('Chân kết nối'), 'D1')
  expect(update.disabled).toBe(true)
  expect(screen.queryByRole('combobox', { name: 'Cảm biến' })).toBeNull()
  fireEvent.click(screen.getByRole('button', { name: 'Hủy chỉnh sửa SN-7' }))
  select = screen.getByRole('combobox', { name: 'Cảm biến' })
  pick(select, '9')
  await screen.findByRole('option', { name: 'A0' })
  expect(values(screen.getByLabelText('Chân kết nối'))).toEqual(['A0'])
  expect(screen.getByLabelText('Chân kết nối').value).toBe('A0')
  pick(select, '1')
  expect(values(screen.getByLabelText('Chân kết nối'))).toEqual(['', 'D2'])
  change(screen.getByRole('combobox', { name: 'Chân kết nối' }), 'D2')
  fireEvent.click(screen.getByRole('button', { name: 'Nhập thủ công' }))
  change(screen.getByLabelText('Vĩ độ'), '12')
  screen.getByText('Nhập đủ vĩ độ và kinh độ.')
  change(screen.getByLabelText('Kinh độ'), '106.3')
  screen.getByText(/Điểm đã chọn nằm ngoài Zone A/)
  const save = screen.getByRole('button', { name: 'Xác nhận thiết bị' })
  expect(save.disabled).toBe(true)
  change(screen.getByLabelText('Vĩ độ'), '10.1')
  const previewKey = screen.getByText('DHT11 · Đang chọn').querySelector('.zone-preview-key')
  const gatewayKey = screen.getByText('Sensor Gateway', { selector: 'li' }).querySelector('.installation-map-swatch--actual')
  expect(previewKey.style.backgroundColor).not.toBe(gatewayKey.style.backgroundColor)
  fireEvent.click(save)
  await screen.findByText(/D2 đã lưu/)
  expect(gateway.closest('.placement-picker').textContent).toContain('SN-2')
  expect(select.closest('.placement-picker').textContent).toContain('Chọn cảm biến')
  pick(select, '1')
  expect(screen.getByLabelText('Chân kết nối').value).toBe('D2')
  pick(select, '12')
  expect(screen.getByLabelText('Chân kết nối').disabled).toBe(true)
  screen.getByText(/Gateway này không còn chân tương thích/)
  expect(request.mock.calls.filter(([, options]) => options?.method === 'PUT').map(([, options]) => options.body))
    .toEqual([expect.objectContaining({ expectedRevision: 10, latitude: 10.1, longitude: 106.3, notes: '', rawGpsLatitude: undefined, functionalCheck: false }),
      expect.objectContaining({ expectedRevision: 11, notes: 'Giữ lại', wiring: [other, { sensorSerialId: 1, gatewaySerialId: 2, pin: 'D2' }] })])
})

it.each([null, 5])('submits the selected sensor fault without asking for the spare again (%s)', selectedSpareId => {
  HTMLDialogElement.prototype.showModal = function () { this.open = true }
  HTMLDialogElement.prototype.close = function () { this.open = false }
  const data = { serialId: 1, serial: 'SN-1', deploymentRole: 'SENSOR', name: 'DHT11', typeId: 9, zoneId: 1 }
  vi.stubGlobal('ResizeObserver', class { observe() {} disconnect() {} })
  const view = { zones: [{ id: 1, name: 'Zone A' }], devices: [data,
    { serialId: 8, serial: 'SN-8', typeId: 9, zoneId: 2 },
    ...(selectedSpareId ? [{ serialId: 5, serial: 'SN-5', typeId: 9 }] : [])] }
  const change = vi.fn()
  render(<FieldDialog dialog={{ type: 'fault', data }} view={view} change={change} close={vi.fn()} />)
  screen.getByText(/SN-1 · Zone A/)
  if (selectedSpareId) {
    fireEvent.mouseDown(screen.getByRole('combobox', { name: 'Cảm biến dự phòng' }))
    expect(screen.queryByText('SN-8')).toBeNull()
    fireEvent.click(screen.getByText('SN-5'))
    expect(document.querySelector('input[type=file]')).toBeTruthy()
  } else {
    expect(screen.queryByRole('combobox')).toBeNull()
    expect(document.querySelector('input[type=file]')).toBeNull()
  }
  fireEvent.change(screen.getByRole('textbox'), { target: { value: 'Không có tín hiệu' } })
  fireEvent.click(screen.getByRole('button', { name: selectedSpareId ? 'Báo lỗi và thay cảm biến' : 'Xác nhận' }))
  expect(change).toHaveBeenCalledWith('/devices/1/faults', { reason: 'Không có tín hiệu', images: [], replacementSerialId: selectedSpareId })
})

it('restores the sole main gateway and saved positions without overwriting GPS or guessing a digital pin', async () => {
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} })
  const shape = { confirmedOnSite: true, boundary: { type: 'Polygon', coordinates: [[[106, 10], [107, 10], [107, 11], [106, 11], [106, 10]]] } }
  const gateway = { zoneId: 1, lineId: 1, serialId: 11, serial: 'ESP-11', name: 'NodeMCU', sensorBoardCode: 'BOARD',
    deploymentRole: 'SENSOR_GATEWAY', positionConfirmed: true, latitude: 10.2, longitude: 106.3, notes: 'Gateway A' }
  const sensor = { ...gateway, deploymentRole: 'SENSOR', serialId: 15, serial: 'DHT-15', name: 'DHT11', driverCode: 'DHT11',
    latitude: 10.25, rawGpsLatitude: 10.24, rawGpsLongitude: 106.29, positionAdjustmentReason: 'Cạnh luống', notes: 'Vườn A' }
  const view = { revision: 8, zones: [{ id: 1, name: 'Zone A' }], actualGeometry: { farm: shape, zones: [{ zoneId: 1, shape }] },
    faults: [{ serialId: 12 }], devices: [gateway, sensor, { ...gateway, serialId: 12, serial: 'FAULTY' },
      { ...gateway, serialId: 13, serial: 'SPARE', lineId: null }, { ...gateway, serialId: 14, serial: 'OTHER', zoneId: 2 }] }
  const request = vi.spyOn(api, 'request').mockImplementation(async path => path.endsWith('catalog')
    ? { drivers: [{ code: 'DHT11', signal: 'DIGITAL' }],
      boards: [{ code: 'BOARD', pins: ['GPIO4', 'GPIO5'].map(code => ({ code, label: code, signal: 'DIGITAL' })) }] }
    : { ...view, revision: 9 })
  render(<ZonePlacement view={view} path="/field" setPending={vi.fn()} reload={vi.fn()} workspaceLink="/workspace" />)
  expect(screen.getByLabelText('Sensor Gateway').closest('.placement-picker').textContent).toContain('ESP-11')
  screen.getByText('Vị trí đã lưu · 10.2, 106.3')
  fireEvent.click(screen.getByRole('button', { name: 'Chỉnh sửa Gateway' }))
  expect(screen.getByLabelText('Vĩ độ').value).toBe('10.2')
  expect(screen.getByRole('textbox').value).toBe('Gateway A')
  expect(screen.getByRole('button', { name: 'Cập nhật' }).disabled).toBe(true)
  fireEvent.click(screen.getByRole('button', { name: 'Hủy' }))
  fireEvent.click(screen.getByRole('button', { name: /DHT-15.*Chọn chân nối/ }))
  await screen.findByRole('option', { name: 'GPIO4' })
  expect(screen.getByLabelText('Vĩ độ').value).toBe('10.25')
  expect(screen.getByLabelText('Chân kết nối').value).toBe('')
  const save = screen.getByRole('button', { name: 'Lưu kết nối' })
  expect(save.disabled).toBe(true)
  fireEvent.change(screen.getByLabelText('Chân kết nối'), { target: { value: 'GPIO5' } })
  fireEvent.change(screen.getByRole('textbox'), { target: { value: 'Ghi chú mới' } })
  vi.spyOn(window, 'confirm').mockReturnValue(false)
  fireEvent.click(screen.getByRole('button', { name: /Thực tế .*ESP-11/ }))
  expect(window.confirm).toHaveBeenCalledOnce()
  expect(screen.getByRole('textbox').value).toBe('Ghi chú mới')
  const writes = () => request.mock.calls.filter(([, options]) => options?.method === 'PUT')
  expect(writes()).toHaveLength(0)
  fireEvent.click(save)
  await waitFor(() => expect(writes()).toHaveLength(2))
  expect(writes()[0][1].body).toMatchObject({ expectedRevision: 8, latitude: 10.25, longitude: 106.3,
    rawGpsLatitude: 10.24, rawGpsLongitude: 106.29, positionAdjustmentReason: 'Cạnh luống' })
  expect(writes()[0][1].timeout).toBeUndefined()
  expect(writes()[1][0]).toMatch(/\/reports\/draft$/)
  expect(writes()[1][1].retry).toBe(false)
  expect(writes()[1][1].timeout).toBeGreaterThanOrEqual(60_000)
  expect(writes()[1][1].body).toMatchObject({ expectedRevision: 9, wiring: [{ sensorSerialId: 15, gatewaySerialId: 11, pin: 'GPIO5' }] })
})

it('shows only the selected gateway connections and allows direct editing after installation', async () => {
  vi.stubGlobal('ResizeObserver', class { observe() {} disconnect() {} })
  const shape = { confirmedOnSite: true, boundary: { type: 'Polygon', coordinates: [[[106, 10], [107, 10], [107, 11], [106, 10]]] } }
  const view = {
    zones: [{ id: 1, name: 'Zone A' }], actualGeometry: { farm: shape, zones: [{ zoneId: 1, shape }] },
    devices: [1, 2, 3, 4, 5, 6, 7].map(id => ({ serialId: id, serial: 'SN-' + id, zoneId: 1, lineId: id,
      deploymentRole: id < 3 ? 'SENSOR_GATEWAY' : 'SENSOR', positionConfirmed: true,
      latitude: 10.1, longitude: 106.5, name: 'Thiết bị ' + id })),
    wiring: [3, 4, 5, 6, 7].map(id => ({ gatewaySerialId: id === 5 ? 2 : 1, sensorSerialId: id, pin: 'D' + id })),
  }
  vi.spyOn(api, 'request').mockResolvedValue({ drivers: [], boards: [] })
  render(<ZonePlacement view={view} workspaceLink="/workspace" />)
  const gateway = screen.getByRole('combobox', { name: 'Sensor Gateway' })
  const chooseGateway = serial => {
    fireEvent.mouseDown(gateway)
    const popup = document.getElementById(gateway.getAttribute('aria-controls')).parentElement
    fireEvent.click([...popup.querySelectorAll('.placement-serial')].find(el => el.textContent === serial))
  }
  expect(gateway.closest('.placement-picker').textContent).toContain('Chọn Sensor Gateway')
  fireEvent.click(screen.getByRole('button', { name: /Thực tế .*SN-5/ }))
  expect(gateway.closest('.placement-picker').textContent).toContain('SN-2')
  screen.getByText('Chỉnh sửa kết nối cảm biến · SN-5')
  fireEvent.click(screen.getByRole('button', { name: 'Hủy chỉnh sửa SN-5' }))
  chooseGateway('SN-1')
  expect(screen.queryByRole('combobox', { name: 'Cảm biến' })).toBeNull()
  screen.getByRole('button', { name: 'Chỉnh sửa SN-3' })
  expect(screen.queryByRole('button', { name: 'Chỉnh sửa SN-5' })).toBeNull()
  fireEvent.click(screen.getByRole('button', { name: 'Chỉnh sửa SN-4' }))
  const oldPoint = screen.getByRole('button', { name: /Thực tế .*SN-4/ })
  expect(screen.queryByRole('button', { name: 'Chỉnh sửa SN-3' })).toBeNull()
  expect(screen.queryByRole('button', { name: /Thực tế .*SN-3/ })).toBeNull()
  screen.getByText(/Chỉnh sửa kết nối cảm biến/)
  fireEvent.click(screen.getByRole('button', { name: 'Nhập thủ công' }))
  fireEvent.change(screen.getByLabelText('Vĩ độ'), { target: { value: '10.2' } })
  fireEvent.change(screen.getByLabelText('Kinh độ'), { target: { value: '106.6' } })
  expect(oldPoint.style.display).toBe('none')
  fireEvent.click(screen.getByRole('button', { name: 'Hủy chỉnh sửa SN-4' }))
  screen.getByRole('button', { name: /Thực tế .*SN-3/ })
  screen.getByRole('button', { name: /Thực tế .*SN-4/ })
  fireEvent.click(screen.getByRole('button', { name: 'Trang tiếp theo' }))
  fireEvent.click(screen.getByRole('button', { name: 'Chỉnh sửa SN-7' }))
  fireEvent.click(screen.getByRole('button', { name: 'Hủy chỉnh sửa SN-7' }))
  screen.getByRole('button', { name: 'Báo lỗi SN-7' })
  chooseGateway('SN-2')
  screen.getByRole('button', { name: 'Chỉnh sửa SN-5' })
  expect(screen.queryByRole('button', { name: 'Chỉnh sửa SN-4' })).toBeNull()
})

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
  // Flush the mocked field-work response and the table's initial page reset before clicking.
  await act(async () => {
    render(<InstallationFieldWork job={{ id: 42 }} showChecklist defaultWork="verification" />)
  })
  const jump = screen.getByRole('button', { name: /Xác minh thực địa.*Còn 5 mục/ })
  expect(screen.getByRole('button', { name: /Ranh giới thực địa/ })).toBeTruthy()
  const pagination = () => within(screen.getByRole('navigation', { name: 'Phân trang Thông tin cần xác minh' }))
  const table = () => within(screen.getByRole('table', { name: 'Thông tin cần xác minh' }))
  expect(table().getByText('Mục 5')).toBeTruthy()
  expect(table().queryByText('Ranh giới')).toBeNull()
  fireEvent.click(pagination().getByRole('button', { name: 'Trang 2' }))
  expect(pagination().getByRole('button', { name: 'Trang 2', current: 'page' })).toBeTruthy()
  expect(table().getByText('Mục 0')).toBeTruthy()
  expect(table().getByText('Ranh giới')).toBeTruthy()
  fireEvent.click(jump)
  expect(pagination().getByRole('button', { name: 'Trang 1', current: 'page' })).toBeTruthy()
  const first = screen.getByRole('button', { name: 'Xác minh · Zone B · Mục 1' })
  await vi.waitFor(() => expect(document.activeElement).toBe(first))
})

it('hides an empty installation queue and displays new tasks on refresh', async () => {
  vi.useFakeTimers()
  try {
    vi.spyOn(api, 'request').mockResolvedValueOnce({ items: [], pagination: { totalItems: 0 } })
      .mockResolvedValueOnce({ items: [{ id: 1, action: 'ASSIGN', farm: 'Farm A' }], pagination: { totalItems: 1 } })
    await act(async () => { render(<InstallationQueue />) })
    expect(screen.queryByRole('table')).toBeNull()
    await act(async () => { await vi.advanceTimersByTimeAsync(30000) })
    expect(screen.getByRole('heading', { name: 'Việc cần xử lý (1)' })).toBeTruthy()
    expect(screen.getByText(/Farm A/)).toBeTruthy()
  } finally {
    vi.useRealTimers()
  }
})

it('starts assigned work with the displayed revision', async () => {
  const row = { id: 3, installationRequestId: 8, technicianId: 9, revision: 2, status: 'ASSIGNED', farmName: 'Rice farm', lines: [], history: [] }
  const request = vi.spyOn(api, 'request').mockImplementation(async (path, options = {}) => options.method === 'POST'
    ? { ...row, revision: 3, status: 'IN_PROGRESS' } : path.endsWith('/3') ? row : { items: [row], pagination: { totalItems: 1 } })
  render(<Routes>
    <Route path="/" element={<InstallationJobsPage />} />
    <Route path="/app/installation-jobs/:jobId" element={<InstallationJobDetailPage />} />
  </Routes>)
  fireEvent.click(await screen.findByRole('link', { name: 'Chi tiết' }))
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

it('saves a scoped sample only after confirmation and refreshes the report without starting a flight', async () => {
  const path = '/api/installation-jobs/42/field-work/tests'
  const saved = vi.fn()
  const report = vi.fn()
  const sample = { id: 5, number: 1, state: 'Simulated', resultCurrent: true, preparedAt: '2026-12-16T08:00:00Z',
    snapshot: { farmName: 'Nông trại', zones: [{ id: 1, name: 'Vườn 1' }], configurations: [
      { id: 10, configuration: { zoneId: 1, nodeCode: 'GW-1', sensorGatewaySerial: 'ESP-1', sensors: [
        { setupId: 7, serial: 'SOIL-7', driverCode: 'SOIL_MOISTURE', signalPin: 'A0',
          channels: [{ channelCode: 'soil', measurementCode: 'soil_moisture' }] },
      ] } },
    ] },
    results: [{ target: { setupId: 7, measurements: [{ measurementCode: 'soil_moisture', channelId: 9 }] },
      observations: [{ channelId: 9, value: 50, measuredAt: '2026-12-16T08:00:00Z' }], status: 'Passed' }] }
  let created = false
  const request = vi.spyOn(api, 'request').mockImplementation(async (url, options) => {
    if (options.method === 'POST') {
      expect(url).toBe(path + '/sample')
      expect(options.body).toEqual({ expectedRevision: 9, executionId: expect.stringMatching(/^[a-f0-9-]{36}$/) })
      created = true
      return sample
    }
    expect(url).toBe(path)
    return created ? [sample] : []
  })
  const panel = enabled => <InstallationTests jobId={42} revision={9} requiresMount canWork
    canCreateSample={enabled} onSampleSaved={saved} onReport={report} />
  const { rerender } = renderComponent(panel(false))
  await screen.findByText('Chưa có lần kiểm thử.')
  expect(screen.queryByRole('button', { name: 'Tạo dữ liệu mẫu' })).toBeNull()
  rerender(panel(true))
  const open = await screen.findByRole('button', { name: 'Tạo dữ liệu mẫu' })
  fireEvent.click(open)
  const confirm = screen.getByRole('dialog', { name: 'Tạo dữ liệu mẫu' })
  expect(confirm.textContent).toContain('Công việc #42')
  expect(confirm.textContent).toContain('thanh toán bằng tiền thật')
  fireEvent.click(screen.getByRole('button', { name: 'Hủy' }))
  expect(screen.queryByRole('dialog', { name: 'Tạo dữ liệu mẫu' })).toBeNull()
  expect(created).toBe(false)
  fireEvent.click(open)
  fireEvent.click(screen.getByRole('button', { name: 'Tạo và lưu vào công việc' }))
  await screen.findByText(/Dữ liệu mẫu · Không phải kết quả kiểm thử thật/)
  expect(screen.getByRole('progressbar', { name: 'Tỷ lệ cảm biến nhận dữ liệu mẫu' })).toBeTruthy()
  expect(screen.getByText('Đã nhận dữ liệu mẫu')).toBeTruthy()
  expect(screen.getByText('50 %')).toBeTruthy()
  expect(screen.getByText(/Độ ẩm đất/)).toBeTruthy()
  expect(screen.getByText(/Chân kết nối · A0/)).toBeTruthy()
  expect(screen.getByText(/SOIL-7/)).toBeTruthy()
  expect(screen.getByText('GW-1')).toBeTruthy()
  expect(request.mock.calls.filter(([, options]) => options.method === 'POST')).toHaveLength(1)
  expect(saved).toHaveBeenCalledTimes(1)
  expect(screen.queryByText('Kiểm thử đạt')).toBeNull()
  fireEvent.click(screen.getByRole('button', { name: 'Chuyển sang báo cáo' }))
  expect(report).toHaveBeenCalledTimes(1)
  rerender(<InstallationTests jobId={42} revision={9} canWork canCreateSample field={{ samplePreviewId: 5,
    devices: [{ setupId: 7, latestReadings: [{ channelCode: 'soil', measurementCode: 'soil_moisture',
      value: 0, unit: '%', measuredAt: sample.preparedAt }] }] }} />)
  expect(screen.getByText('0 %')).toBeTruthy()
  expect(screen.getByText(/Dữ liệu thật ·/)).toBeTruthy()
  rerender(<InstallationTests jobId={42} revision={10} canWork canCreateSample field={{ samplePreviewId: null }} />)
  expect(screen.queryByText('50 %')).toBeNull()
  expect(screen.getByText(/Vui lòng tạo lại dữ liệu mẫu/)).toBeTruthy()
  expect(screen.getByRole('button', { name: 'Tạo dữ liệu mẫu' })).toBeTruthy()
})

const groundPath = '/api/installation-jobs/42/field-work/ground-tests'
const groundView = { revision: 9, zones: [{ id: 6, name: 'Khu Tây' }], devices: [
  { zoneId: 6, serialId: 7, serial: 'ESP-7', lineId: 10, positionConfirmed: true, deploymentRole: 'SENSOR_GATEWAY' },
  { zoneId: 6, serialId: 8, serial: 'ESP-8', lineId: null, positionConfirmed: true, deploymentRole: 'SENSOR_GATEWAY' },
] }
const groundScope = { gatewayId: 2, targets: [{ sensorGatewaySerialId: 7, zoneId: 6, deviceCode: 'NODE', registrationId: 3,
  clusterVersion: 1, firmwareVersion: '1.1', sensorVersion: 2 }] }
const prepared = { sessionId: 'session', executionId: 'execution', state: 'PREPARED', current: true, scope: groundScope,
  createdAt: '2026-12-16T08:00:00Z', expiresAt: '2026-12-16T08:15:00Z', blockers: ['PI_HEARTBEAT_REQUIRED'], receiptKeys: [] }
const failed = { ...prepared, sessionId: 'old', executionId: 'old-run', state: 'FAILED', current: false, blockers: [],
  reason: 'SENSOR_TEST_FAILED', sealedAt: '2026-12-16T08:05:00Z', receiptKeys: ['r3:s4'], evaluation: {
    finalized: true, passed: 0, failed: 1, sensors: [{ serialId: 12, serial: 'DHT-12', registrationId: 3, driverCode: 'DHT11',
      status: 'MISSING_CHANNELS', measuredAt: 1797408001, sampleKey: 'r3:s4', channels: [
        { channelId: 1, channelCode: 'T', measurementCode: 'AIR_TEMPERATURE', qualityStatus: 'VALID', value: 22 },
        { channelId: 2, channelCode: 'H', measurementCode: 'HUMIDITY', qualityStatus: null, value: null },
      ] }] } }
it.each([[true, true], [true, false], [false, false]])('respects pending field checks (sample %s, inventory %s)', async (sampleBasis, inventorySample) => {
  const t = new Date().toISOString()
  vi.spyOn(api, 'request').mockResolvedValue({
    status: 'IN_PROGRESS', canWork: true, canComplete: true, sampleBasis, inventorySample, serverTime: t,
    trips: [{ id: 1, departedAt: t, arrivedAt: t, installationStartedAt: t, plan: { appointmentAt: t } }],
    zones: [], devices: [], faults: [], requirements: [], reports: [],
    verification: { checks: [{ id: 1, kind: 'boundary', required: true }], results: [] },
  })
  render(<InstallationFieldWork job={{ id: 42 }} defaultWork="reports" />)
  const create = await screen.findByRole('button', { name: 'Lập báo cáo hoàn thành' })
  expect(create.disabled).toBe(!inventorySample)
  if (sampleBasis) expect(screen.getByText(/Báo cáo dùng kết quả mô phỏng/)).toBeTruthy()
})

it('uses issued sensors for sample totals and opens reports without a physical configuration', async () => {
  const report = vi.fn()
  vi.spyOn(api, 'request').mockResolvedValue([{ id: 6, number: 1, state: 'Simulated', resultCurrent: true,
    preparedAt: '2026-12-16T08:00:00Z', snapshot: { farmName: 'Farm', configurations: [],
      zones: [{ id: 7, name: 'Zone A' }], sampleDevices: [{ serialId: 12 }],
      channels: [{ id: -1, measurement: 'air_temperature', unit: '°C' }] },
    results: [{ target: { setupId: -12, serial: 'DHT11-12', zoneId: 7 }, status: 'Passed',
      observations: [{ channelId: -1, value: 26.5 }] }] }])
  renderComponent(<InstallationTests jobId={2} revision={9} requiresMount canWork canCreateSample onReport={report} />)
  await screen.findByText('1/1')
  expect(screen.getByText(/Zone A · 1 cảm biến mô phỏng/)).toBeTruthy()
  expect(screen.getByText(/26.5 °C/)).toBeTruthy()
  expect(screen.queryByRole('button', { name: 'Tạo dữ liệu mẫu' })).toBeNull()
  fireEvent.click(screen.getByRole('button', { name: 'Chuyển sang báo cáo' }))
  expect(report).toHaveBeenCalledTimes(1)
})

const groundReady = { canPrepare: true, canStart: true, blockers: [], scope: groundScope }

it('stops polling empty flight history until the Pi is mounted, and recovers from a timeout', async () => {
  vi.useFakeTimers()
  try {
    const request = vi.spyOn(api, 'request').mockRejectedValueOnce(new Error(timeoutMessage)).mockResolvedValue([])
    const panel = mountRequired => <InstallationTests jobId={42} revision={9} requiresMount={mountRequired} canWork />
    const { rerender } = renderComponent(panel(true))
    await act(async () => {})
    expect(screen.getByText(timeoutMessage)).toBeTruthy()
    await act(async () => { await vi.advanceTimersByTimeAsync(12000) })
    expect(request).toHaveBeenCalledTimes(2)
    expect(screen.getByText('Chưa có lần kiểm thử.')).toBeTruthy()
    expect(screen.queryByText('Chuẩn bị lần kiểm thử toàn nông trại')).toBeNull()
    rerender(panel(false))
    await act(async () => { await vi.advanceTimersByTimeAsync(3000) })
    expect(request).toHaveBeenCalledTimes(4)
    expect(screen.getByText('Chuẩn bị lần kiểm thử toàn nông trại')).toBeTruthy()
  } finally { vi.useRealTimers() }
})

it('distinguishes a history timeout from a detail timeout and reloads just the index', async () => {
  const request = vi.spyOn(api, 'request').mockRejectedValueOnce(Object.assign(new Error(timeoutMessage), { status: 0 }))
    .mockResolvedValueOnce([])
  render(<InstallationGroundTests path={groundPath} view={groundView} canPrepare={false} />)
  expect(await screen.findByText('Không xác định được phiên kiểm thử hiện tại.')).toBeTruthy()
  fireEvent.click(screen.getByRole('button', { name: 'Tải lại' }))
  expect(await screen.findByText('Chưa có phiên kiểm thử mặt đất.')).toBeTruthy()
  expect(request.mock.calls.map(([path]) => path)).toEqual([groundPath + '/history', groundPath + '/history'])
})

it('shows only the latest closed attempt and does not offer history navigation', async () => {
  const rows = [{ sessionId: 'old', state: 'FAILED', sealedAt: failed.sealedAt, createdAt: failed.createdAt },
    { sessionId: 'prior', state: 'VERIFIED', sealedAt: failed.sealedAt, createdAt: failed.createdAt }]
  const request = vi.spyOn(api, 'request').mockImplementation(async path => {
    if (path === groundPath + '/history') return rows
    if (path === groundPath + '/old') return failed
    throw Object.assign(new Error(), { status: 403 })
  })
  render(<InstallationGroundTests path={groundPath} view={groundView} canPrepare />)
  expect(await screen.findByText('Thiếu kênh đo')).toBeTruthy()
  expect(request.mock.calls.map(([path]) => path)).toEqual([groundPath + '/history', groundPath + '/old'])
  expect(screen.queryByRole('combobox')).toBeNull()
  expect(screen.queryByText('Lịch sử kiểm thử mặt đất')).toBeNull()
  expect(screen.getByText('Chuẩn bị lượt tiếp theo')).toBeTruthy()
})

it('prioritizes an open attempt and never falls back to old evidence on access denial', async () => {
  const request = vi.spyOn(api, 'request').mockImplementation(async path => {
    if (path === groundPath + '/history') return [failed, prepared]
    if (path === groundPath + '/old') return failed
    throw Object.assign(new Error(), { status: 403 })
  })
  render(<InstallationGroundTests path={groundPath} view={groundView} canPrepare />)
  expect(await screen.findByText(/không còn quyền kiểm thử/)).toBeTruthy()
  expect(screen.queryByText('Thiếu kênh đo')).toBeNull()
  expect(screen.queryByText('Chuẩn bị lượt tiếp theo')).toBeNull()
  expect(request.mock.calls.map(([path]) => path)).toEqual([groundPath + '/history', groundPath + '/session'])
})

it('shows partial data, retries the same set with a new execution and displays only the open attempt', async () => {
  let sessions = [failed]
  const writes = []
  vi.spyOn(api, 'request').mockImplementation(async (path, options) => {
    if (options.method === 'POST') {
      writes.push([path, options.body])
      sessions = [prepared, failed]
      return prepared
    }
    if (path === groundPath + '/history') return sessions
    if (path.endsWith('/readiness?sensorGatewaySerialIds=7')) return groundReady
    return sessions.find(s => path === groundPath + '/' + s.sessionId)
  })
  render(<InstallationGroundTests path={groundPath} view={groundView} canPrepare />)
  expect(await screen.findByText('Thiếu kênh đo')).toBeTruthy()
  expect(screen.getByText('22')).toBeTruthy()
  expect(screen.getByText('Chưa có mẫu')).toBeTruthy()
  expect(screen.queryByText(/ESP-8/)).toBeNull()
  fireEvent.click(screen.getByText('Chuẩn bị lượt tiếp theo'))
  const retry = screen.getByRole('button', { name: 'Kiểm thử lại' })
  await waitFor(() => expect(retry.disabled).toBe(false))
  fireEvent.click(retry)
  expect(await screen.findByText('Chờ Raspberry Pi bắt đầu')).toBeTruthy()
  expect(screen.getByText(/Chưa nhận tín hiệu gần đây/)).toBeTruthy()
  expect(writes).toEqual([[groundPath + '/old/retry', { expectedRevision: 9, executionId: expect.stringMatching(/^[a-f0-9-]{36}$/), sensorGatewaySerialIds: [7] }]])
  expect(screen.queryByRole('combobox')).toBeNull()
  expect(screen.queryByText('Thiếu kênh đo')).toBeNull()
  expect(screen.queryByText('Kiểm thử lại')).toBeNull()
  expect(screen.getByText('Hủy phiên')).toBeTruthy()
})

it('requires confirmation and sends only the current execution and revision on cancellation', async () => {
  let session = prepared
  const writes = []
  vi.spyOn(api, 'request').mockImplementation(async (path, options) => {
    if (options.method === 'POST') {
      writes.push([path, options.body])
      session = { ...session, state: 'CANCELLED', current: false, reason: 'TECHNICIAN_CANCELLED' }
    }
    return path === groundPath + '/history' ? [session] : path.includes('/readiness') ? groundReady : session
  })
  render(<InstallationGroundTests path={groundPath} view={groundView} canPrepare />)
  fireEvent.click(await screen.findByText('Hủy phiên'))
  fireEvent.click(screen.getByText('Giữ phiên'))
  expect(writes).toHaveLength(0)
  fireEvent.click(screen.getByText('Hủy phiên'))
  fireEvent.click(screen.getByText('Xác nhận hủy'))
  expect(await screen.findByText('Đã hủy')).toBeTruthy()
  expect(writes).toEqual([[groundPath + '/session/cancel', { expectedRevision: 9, executionId: 'execution' }]])
})

it('reconciles a lost prepare response and reuses the execution id if no session appeared', async () => {
  const writes = []
  vi.spyOn(api, 'request').mockImplementation(async (path, options) => {
    if (options.method === 'POST') {
      writes.push(options.body)
      throw new Error('Mất kết nối')
    }
    if (path === groundPath + '/history') return []
    return path.endsWith('=7') ? groundReady : { canPrepare: false, blockers: ['TARGET_OUTSIDE_SCOPE'] }
  })
  const view = { ...groundView, devices: [...groundView.devices, { ...groundView.devices[0], serial: 'ESP-9', serialId: 9 }] }
  render(<InstallationGroundTests path={groundPath} view={view} canPrepare />)
  fireEvent.click(await screen.findByRole('checkbox', { name: /ESP-9/ }))
  for (let i = 0; i < 2; i++) {
    await waitFor(() => expect(screen.getByText('Bắt đầu kiểm thử mặt đất').disabled).toBe(false))
    fireEvent.click(screen.getByText('Bắt đầu kiểm thử mặt đất'))
    expect(await screen.findByRole('alert')).toBeTruthy()
  }
  expect(writes).toHaveLength(2)
  expect(writes[0].sensorGatewaySerialIds).toEqual([7])
  expect(writes[1]).toEqual(writes[0])
})

it('does not offer a new session after mounting and handles a disabled preview without a write', async () => {
  const request = vi.spyOn(api, 'request').mockRejectedValueOnce(Object.assign(new Error(), { status: 404 }))
    .mockImplementation(async path => path === groundPath + '/history' ? [failed] : failed)
  render(<InstallationGroundTests path={groundPath} view={groundView} canPrepare={false} />)
  expect(await screen.findByText(/Máy chủ chưa mở/)).toBeTruthy()
  fireEvent.click(screen.getByText('Tải lại'))
  expect(await screen.findByText('Thiếu kênh đo')).toBeTruthy()
  expect(screen.queryByText('Kiểm thử lại')).toBeNull()
  expect(request.mock.calls.every(([path, options]) => !path.includes('/readiness') && !options.method)).toBe(true)
})

it('keeps review-only installation access out of technician ground testing', async () => {
  const started = '2026-12-16T08:00:00Z'
  const view = { ...groundView, canWork: false, canReview: true, canLinkFarm: true,
    status: 'IN_PROGRESS', reports: [], faults: [], requirements: [], serverTime: started,
    trips: [{ id: 6, departedAt: started, arrivedAt: started, installationStartedAt: started,
      plan: { appointmentAt: started } }] }
  const request = vi.spyOn(api, 'request').mockResolvedValue(view)
  render(<InstallationFieldWork job={{ id: 42 }} defaultWork="tests" />)
  expect(await screen.findByText('Kết quả kiểm thử của báo cáo')).toBeTruthy()
  expect(screen.queryByText('Kiểm thử IoT mặt đất')).toBeNull()
  expect(request.mock.calls.every(([path]) => !path.includes('ground-tests'))).toBe(true)
})

it('blocks a mismatched readiness scope and handles revoked access on refresh', async () => {
  const request = vi.spyOn(api, 'request').mockResolvedValueOnce([])
    .mockResolvedValueOnce({ ...groundReady, scope: { ...groundScope, targets: [
      { ...groundScope.targets[0], sensorGatewaySerialId: 3 },
    ] } })
    .mockRejectedValue(Object.assign(new Error(), { status: 403 }))
  render(<InstallationGroundTests path={groundPath} view={groundView} canPrepare />)
  expect(await screen.findByText(/Danh sách thiết bị đã thay đổi/)).toBeTruthy()
  expect(screen.getByText('Bắt đầu kiểm thử mặt đất').disabled).toBe(true)
  const box = screen.getByRole('checkbox')
  fireEvent.click(box)
  fireEvent.click(box)
  expect(await screen.findByText(/không còn quyền kiểm thử/)).toBeTruthy()
  expect(screen.getByText('Bắt đầu kiểm thử mặt đất').disabled).toBe(true)
  expect(request.mock.calls.every(([, options]) => !options.method)).toBe(true)
})

it('labels the last ground status during a timeout and hides it after access is revoked', async () => {
  const request = vi.spyOn(api, 'request').mockResolvedValueOnce([prepared])
    .mockRejectedValueOnce(Object.assign(new Error('Hệ thống phản hồi quá chậm.'), { status: 0 }))
    .mockRejectedValueOnce(Object.assign(new Error(), { status: 403 }))
  render(<InstallationGroundTests path={groundPath} view={groundView} canPrepare />)
  expect(await screen.findByText(/Trạng thái gần nhất.*Chờ Raspberry Pi bắt đầu/)).toBeTruthy()
  expect(screen.getByText('Không tải được chi tiết lượt kiểm thử.')).toBeTruthy()
  expect(screen.queryByText('Hủy phiên')).toBeNull()
  fireEvent.click(screen.getByRole('button', { name: 'Tải lại' }))
  expect(await screen.findByText(/không còn quyền kiểm thử/)).toBeTruthy()
  expect(screen.queryByText(/Trạng thái gần nhất/)).toBeNull()
  expect(request.mock.calls.every(([, options]) => !options.method)).toBe(true)
})
