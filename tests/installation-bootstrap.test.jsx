import { cleanup, fireEvent, render, screen, within } from '@testing-library/react'
import { afterEach, beforeEach, expect, test, vi } from 'vitest'
import InstallationConnections from '../src/features/installations/components/InstallationConnections'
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
  expect(requests.mock.calls.every(([, options]) => !options?.method || options.method === 'GET')).toBe(true)
})
