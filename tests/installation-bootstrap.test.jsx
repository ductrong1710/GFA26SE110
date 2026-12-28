import { act, cleanup, fireEvent, render, screen, within } from '@testing-library/react'
import { afterEach, beforeEach, expect, test, vi } from 'vitest'
import InstallationConnections from '../src/features/installations/components/InstallationConnections'
import AutomaticSetupStatus from '../src/features/installations/components/AutomaticSetupStatus'
import { api } from '../src/shared/api'
const assets = [
  { serialId: 11, kind: 'SENSOR_GATEWAY', serial: 'ESP-A', name: 'Board A', zoneId: 1, measurements: [] },
  { serialId: 22, kind: 'SENSOR_GATEWAY', serial: 'ESP-B', name: 'Board B', zoneId: 2, measurements: [] },
  { serialId: 33, kind: 'SENSOR_GATEWAY', serial: 'OTHER', name: 'Other board', zoneId: 2, measurements: [] },
  { serialId: 44, kind: 'UAV_GATEWAY', serial: 'PI', name: 'Pi', measurements: [] },
]
const view = { canEdit: true, revision: 1, assets, configurations: [], bootstrap: [
  { serialId: 11, boardType: 'ESP8266', canCopy: true },
  { serialId: 22, boardType: 'ESP8266', canCopy: false, blockedReason: 'Chưa liên kết Sensor Node' },
] }
beforeEach(() => {
  HTMLDialogElement.prototype.showModal = function () { this.open = true }
  HTMLDialogElement.prototype.close = vi.fn()
})
afterEach(() => { cleanup(); vi.restoreAllMocks() })
test('suspends hidden connection requests and refreshes the current revision on return', async () => {
  vi.useFakeTimers()
  try {
    const request = vi.spyOn(api, 'request').mockResolvedValue({ ...view, assets: [] })
    const panel = (activeTab, revision = 1) =>
      <InstallationConnections jobId={7} revision={revision} activeTab={activeTab} zones={[{ id: 1, name: 'Zone A' }]} />
    const { rerender } = render(panel(true))
    await act(() => vi.advanceTimersByTimeAsync(8000))
    expect(request).toHaveBeenCalledTimes(2)
    const signal = request.mock.calls[1][1].signal
    rerender(panel(false))
    expect(signal.aborted).toBe(true)
    rerender(panel(false, 2))
    await act(() => vi.advanceTimersByTimeAsync(24000))
    expect(request).toHaveBeenCalledTimes(2)
    rerender(panel(true, 2))
    await act(() => vi.advanceTimersByTimeAsync(0))
    expect(request).toHaveBeenCalledTimes(3)
    expect(request.mock.calls[2][0]).toBe('/api/installation-jobs/7/field-work/connections')
  } finally {
    vi.useRealTimers()
  }
})

test('opens the assigned ESP bootstrap from the map overview only after Pi publication', async () => {
  const device = { ...assets[0], deploymentRole: 'SENSOR_GATEWAY', positionConfirmed: true }
  const view = { devices: [device], wiring: [{ gatewaySerialId: 11, sensorSerialId: 55, pin: 'GPIO5' }] }
  const setup = { jobId: 7, serialId: 11, farmName: 'Farm', zoneName: 'Zone A', canEdit: true,
    configuration: { version: 3, configuration: { commissioningScope: 'GROUND_COMMISSIONING' } } }
  const status = vi.spyOn(api, 'request').mockResolvedValueOnce({ ...setup, bootstrapReady: false })
    .mockResolvedValueOnce({ ...setup, bootstrapReady: true })
    .mockResolvedValueOnce({ ...setup, canEdit: false, blockedReason: 'Chỉ KTV đang được phân công được thiết lập.' })
  const get = vi.spyOn(api, 'get').mockRejectedValue(new Error('Cấu hình đã hết hạn'))
  const overview = revision => <AutomaticSetupStatus jobId={7} selectedZone="1" view={{ ...view, revision }} />
  const { rerender } = render(overview(1))
  const action = { name: 'Copy cấu hình ESP8266' }
  expect((await screen.findByRole('button', action)).disabled).toBe(true)
  expect(screen.getByRole('heading', { name: 'Zone A' })).toBeTruthy()
  expect(screen.getByText(/chỉ xem dữ liệu giả lập/)).toBeTruthy()
  expect(status.mock.calls[0][0]).toBe('/api/installation-jobs/7/device-setup/11')
  rerender(overview(2))
  const copy = await screen.findByRole('button', action)
  expect(copy.disabled).toBe(false)
  expect(get).not.toHaveBeenCalled()
  fireEvent.click(copy)
  await screen.findByText('Cấu hình đã hết hạn')
  expect(get).toHaveBeenCalledWith('/api/installation-jobs/7/field-work/sensor-gateways/11/bootstrap', {}, expect.any(AbortSignal))
  expect(screen.queryByRole('button', { name: 'Sao chép JSON cấu hình' })).toBeNull()
  rerender(overview(3))
  await screen.findByText('Chỉ KTV đang được phân công được thiết lập.')
  expect(screen.queryByRole('button', action)).toBeNull()
  expect(screen.queryByRole('dialog')).toBeNull()
  expect(get).toHaveBeenCalledTimes(1)
})

test('reloads only the status after a timeout and keeps credentials inaccessible until Pi publication', async () => {
  const device = { ...assets[0], deploymentRole: 'SENSOR_GATEWAY', positionConfirmed: true }
  const status = vi.spyOn(api, 'request').mockRejectedValueOnce(Object.assign(new Error('Hệ thống phản hồi quá chậm. Vui lòng thử lại.'), { status: 0 }))
    .mockResolvedValueOnce({ jobId: 7, serialId: 11, canEdit: true, bootstrapReady: false,
      checks: [{ code: 'piCredential', message: 'Cần cấp khóa cho Raspberry Pi.' }] })
  const read = vi.spyOn(api, 'get')
  render(<AutomaticSetupStatus jobId={7} selectedZone="1" view={{ revision: 1, devices: [device],
    wiring: [{ gatewaySerialId: 11, sensorSerialId: 55, pin: 'GPIO5' }] }} />)
  await screen.findByText(/Hệ thống phản hồi quá chậm/)
  expect(screen.queryByRole('button', { name: 'Sao chép JSON cấu hình' })).toBeNull()
  fireEvent.click(screen.getByRole('button', { name: 'Tải lại trạng thái' }))
  await screen.findByText('Cần cấp khóa cho Raspberry Pi.')
  expect((await screen.findByRole('button', { name: 'Copy cấu hình ESP8266' })).disabled).toBe(true)
  expect(status).toHaveBeenCalledTimes(2)
  for (const [url, options] of status.mock.calls) {
    expect(url).toBe('/api/installation-jobs/7/device-setup/11')
    expect(options.method ?? 'GET').toBe('GET')
    expect(options.timeout).toBeGreaterThan(10_000)
  }
  expect(read).not.toHaveBeenCalled()
})

test('distinguishes saved placement wiring from pending IoT setup', async () => {
  const sensor = { serialId: 55, kind: 'SENSOR', zoneId: 1, serial: 'SN-55', name: 'DHT11' }
  vi.spyOn(api, 'request').mockImplementation(async path => path.endsWith('/connections')
    ? { ...view, assets: [...assets, sensor] } : { history: [] })
  render(<InstallationConnections jobId={7} revision={1} zones={[{ id: 1, name: 'Zone A' }]}
    wiring={[{ sensorSerialId: 55, gatewaySerialId: 11, pin: 'GPIO5' }]} />)
  expect(await screen.findByText(/SN-55 · Đã lưu chân nối/)).toBeTruthy()
  expect(screen.getByText('Cảm biến chưa có trong cấu hình cụm IoT')).toBeTruthy()
  expect(screen.queryByText('Cảm biến chưa kết nối')).toBeNull()
})

test('scopes each ESP action by backend capability and leaves other boards without the action', async () => {
  const requests = vi.spyOn(api, 'request').mockImplementation(async path => path.endsWith('/connections') ? view : path.includes('/device-setup/') ? { jobId: 7, serialId: 11, revision: 1, farmName: 'Farm', zoneName: 'Zone A', serial: 'ESP-A', name: 'Board A', canEdit: true, bootstrapReady: true, gateways: [], sensors: [], checks: [], configuration: { configuration: { setupSensors: [], sensors: [] } } } : { history: [], sensors: [], boards: [], drivers: [] })
  const get = vi.spyOn(api, 'get').mockRejectedValue(new Error('Pi chưa publish bootstrap'))
  render(<InstallationConnections jobId={7} revision={1} zones={[{ id: 1, name: 'Zone A' }, { id: 2, name: 'Zone B' }]} />)
  await screen.findByText('Board A · Số sê-ri ESP-A')
  const first = screen.getByRole('region', { name: 'Board A · Số sê-ri ESP-A' })
  const second = screen.getByRole('region', { name: 'Board B · Số sê-ri ESP-B' })
  expect(within(first).getByRole('button', { name: 'Thiết lập thiết bị' }).disabled).toBe(false)
  expect(within(second).getByRole('button', { name: 'Thiết lập thiết bị' }).disabled).toBe(false)
  expect(within(screen.getByRole('region', { name: 'Other board · Số sê-ri OTHER' })).queryByRole('button', { name: 'Thiết lập thiết bị' })).toBeNull()
  expect(screen.getAllByRole('button', { name: 'Thiết lập thiết bị' })).toHaveLength(2)
  expect(get).not.toHaveBeenCalled()
  fireEvent.click(within(first).getByRole('button', { name: 'Thiết lập thiết bị' }))
  fireEvent.click(await screen.findByRole('button', { name: 'Copy cấu hình ESP8266' }))
  await screen.findByText('Pi chưa publish bootstrap')
  expect(get).toHaveBeenCalledWith('/api/installation-jobs/7/field-work/sensor-gateways/11/bootstrap', {}, expect.any(AbortSignal))
  expect(screen.getByText(/Farm · Zone A · ESP-A/)).toBeTruthy()
  expect(screen.queryByRole('button', { name: 'Sao chép JSON cấu hình' })).toBeNull()
  expect(requests.mock.calls.find(([url]) => url.endsWith('/device-setup/11'))[1].timeout).toBeGreaterThan(10_000)
  expect(requests.mock.calls.every(([, options]) => !options?.method || options.method === 'GET')).toBe(true)
})
