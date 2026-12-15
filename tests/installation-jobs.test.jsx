import { afterEach, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render as renderComponent, screen, waitFor } from '@testing-library/react'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import InstallationJobsPage, { InstallationJobDetailPage, InstallationWorkspacePage } from '../src/features/installations/pages/InstallationJobsPage'
import JobAssignmentForm from '../src/features/installations/components/JobAssignmentForm'
import InstallationFieldWork from '../src/features/installations/components/InstallationFieldWork'
import ZonePlacement from '../src/features/installations/components/ZonePlacement'
import AutomaticSetupStatus from '../src/features/installations/components/AutomaticSetupStatus'
import FarmDeviceLink from '../src/features/installations/components/FarmDeviceLink'
import InstallationPlacementMap from '../src/features/installations/components/InstallationPlacementMap'
import { FieldDialog } from '../src/features/installations/components/FieldDialog'
import { api } from '../src/shared/api'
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
  render(<AutomaticSetupStatus view={view} jobId={2} />)
  expect(await screen.findByText(/Pi · Đã xác nhận/)).toBeTruthy()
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
  renderComponent(<MemoryRouter initialEntries={['/app/installation-jobs/42?work=devices']}>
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
  expect(screen.queryByText('Tổng quan vị trí lắp đặt')).toBeNull()
  fireEvent.click(screen.getByRole('link', { name: 'Về tổng quan vị trí lắp đặt' }))
  expect((await screen.findByRole('combobox', { name: 'Phạm vi hiển thị' })).value).toBe('2')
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
  render(<InstallationFieldWork job={{ id: 42 }} showChecklist defaultWork="verification" />)
  const jump = await screen.findByRole('button', { name: /Xác minh thực địa.*Còn 5 mục/ })
  expect(screen.getByRole('button', { name: /Ranh giới thực địa/ })).toBeTruthy()
  expect(screen.getByText('Mục 5')).toBeTruthy()
  fireEvent.click(screen.getByRole('button', { name: 'Trang 2' }))
  expect(await screen.findByText('Ranh giới')).toBeTruthy()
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
