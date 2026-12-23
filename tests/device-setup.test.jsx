import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { afterEach, beforeEach, expect, test, vi } from 'vitest'
import DeviceSetupWizard from '../src/features/installations/components/DeviceSetupWizard'
import { api } from '../src/shared/api'
const definition = { requiredPins: ['data'], pinConstraints: { data: [4, 5] }, measurements: [{ measurementCode: 'TEMPERATURE', defaultChannelCode: 'temperature' }], configurationSchema: { type: 'object', required: ['enabled', 'pin'], properties: { enabled: { type: 'boolean', default: true }, pin: { type: 'integer', enum: [4,5], default: 4 } } } }
const hardware = { boards: [{ code: 'BOARD', pins: [{ code: 'GPIO4', label: 'D2 · GPIO4', signal: 'DIGITAL' }, { code: 'GPIO5', label: 'D1 · GPIO5', signal: 'DIGITAL' }] }], drivers: [{ code: 'DHT11', signal: 'DIGITAL' }] }
const base = { jobId: 42, serialId: 11, revision: 3, farmName: 'Farm A', zoneName: 'Zone B', serial: 'SG-11', name: 'ESP A', boardCode: 'BOARD', canEdit: true, bootstrapReady: false,
  gateways: [{ serialId: 90, name: 'Pi A', serial: 'PI-90' }], sensors: [{ serialId: 21, name: 'DHT sensor', serial: 'DHT-21', driverCode: 'DHT11', definition }], checks: [{ code: 'configuration', label: 'ESP8266 áp dụng cấu hình', status: 'WAITING' }] }
beforeEach(() => { HTMLDialogElement.prototype.showModal = function () { this.open = true }; HTMLDialogElement.prototype.close = vi.fn() })
afterEach(() => { cleanup(); vi.restoreAllMocks() })

test('prepares exact job and serial with one Pi, recovered wiring and one GPIO source', async () => {
  let view = structuredClone(base); let body
  const get = vi.spyOn(api, 'get')
  vi.spyOn(api, 'request').mockImplementation(async (path, options) => {
    if (path.endsWith('hardware-catalog')) return hardware
    if (path.endsWith('/prepare')) {
      body = options.body
      view = { ...view, revision: 4, configuration: { configuration: { setupSensors: body.setupSensors, sensors: [], uavGatewaySerialId: 90 } } }
      return view.configuration
    }
    return view
  })
  render(<DeviceSetupWizard jobId={42} gateway={{ serialId: 11 }} wiring={[{ gatewaySerialId: 11, sensorSerialId: 21, pin: 'GPIO5' }]} onClose={() => {}} />)
  await screen.findByText('Farm A · Zone B · Công việc #42')
  await waitFor(() => expect(screen.getByLabelText('Kết nối DHT sensor').disabled).toBe(false))
  fireEvent.click(screen.getByLabelText('Kết nối DHT sensor'))
  expect(screen.getByLabelText('Chân GPIO · DHT sensor').value).toBe('GPIO5')
  fireEvent.click(screen.getByLabelText(/Tôi xác nhận đúng serial/))
  fireEvent.click(screen.getByRole('button', { name: 'Lưu và chuẩn bị cấu hình' }))
  await screen.findByText(/Đang chờ Raspberry Pi chuẩn bị và gửi/)
  expect(body.expectedRevision).toBe(3); expect(body.uavGatewaySerialId).toBe(90)
  expect(body.sensors).toEqual([{ serialId: 21, signalPin: 'GPIO5' }])
  expect(body.setupSensors[0].pins).toEqual({ data: '5' })
  expect(body.setupSensors[0].configuration.pin).toBe(5)
  expect(screen.getByRole('button', { name: 'Copy cấu hình ESP8266' }).disabled).toBe(true)
  expect(get).not.toHaveBeenCalled()
  expect(screen.queryByLabelText('Farm ID')).toBeNull()
})

test('resumes connection step and loads secrets only on demand for the exact device', async () => {
  const view = { ...base, bootstrapReady: true, configuration: { configuration: { setupSensors: [], sensors: [] } } }
  vi.spyOn(api, 'request').mockImplementation(async path => path.endsWith('hardware-catalog') ? hardware : view)
  const get = vi.spyOn(api, 'get').mockResolvedValue({ schemaVersion: 1, deviceCode: 'ESP-A', nodeId: 8, farmId: 2, zoneId: 3, deviceSecret: 'fixture-secret' })
  render(<DeviceSetupWizard jobId={42} gateway={{ serialId: 11 }} onClose={() => {}} />)
  const copy = await screen.findByRole('button', { name: 'Copy cấu hình ESP8266' })
  expect(get).not.toHaveBeenCalled()
  fireEvent.click(copy)
  await screen.findByText('ESP-A')
  expect(get).toHaveBeenCalledWith('/api/installation-jobs/42/field-work/sensor-gateways/11/bootstrap', {}, expect.any(AbortSignal))
  expect(screen.queryByText('fixture-secret')).toBeNull()
})

test('shows missing driver and does not claim an unapplied configuration is ready', async () => {
  const view = { ...base, sensors: [{ ...base.sensors[0], blockedReason: 'Sản phẩm chưa được cấu hình trình điều khiển. Vui lòng liên hệ quản trị viên.' }], configuration: { configuration: { setupSensors: [], sensors: [] } } }
  vi.spyOn(api, 'request').mockImplementation(async path => path.endsWith('hardware-catalog') ? hardware : view)
  render(<DeviceSetupWizard jobId={42} gateway={{ serialId: 11 }} onClose={() => {}} />)
  fireEvent.click(await screen.findByRole('button', { name: '1. Cấu hình' }))
  expect(screen.getByText(/Sản phẩm chưa được cấu hình/)).toBeTruthy()
  fireEvent.click(screen.getByRole('button', { name: '3. Kiểm tra' }))
  expect(screen.getByText('ESP8266 áp dụng cấu hình: Đang chờ')).toBeTruthy()
  expect(screen.getByRole('button', { name: 'Hoàn tất thiết lập' }).disabled).toBe(true)
})

test('authorization failure removes wizard data and never fetches credentials', async () => {
  const request = vi.spyOn(api, 'request').mockRejectedValue(new Error('Không còn được phân công'))
  const get = vi.spyOn(api, 'get')
  render(<DeviceSetupWizard jobId={42} gateway={{ serialId: 11 }} onClose={() => {}} />)
  await screen.findByText('Không còn được phân công')
  expect(screen.queryByRole('button', { name: 'Copy cấu hình ESP8266' })).toBeNull()
  expect(get).not.toHaveBeenCalled(); expect(request).toHaveBeenCalled()
})


test('keeps the connection step mounted while the saved snapshot is refreshing', async () => {
  let saved = false
  let refreshStarted = false
  vi.spyOn(api, 'request').mockImplementation(async (path) => {
    if (path.endsWith('hardware-catalog')) return hardware
    if (path.endsWith('/prepare')) { saved = true; return {} }
    if (saved) { refreshStarted = true; return new Promise(() => {}) }
    return structuredClone(base)
  })
  render(<DeviceSetupWizard jobId={42} gateway={{ serialId: 11 }} onClose={() => {}} />)
  await waitFor(() => expect(screen.getByLabelText('Kết nối DHT sensor').disabled).toBe(false))
  fireEvent.click(screen.getByLabelText('Kết nối DHT sensor'))
  fireEvent.change(screen.getByLabelText('Chân GPIO · DHT sensor'), { target: { value: 'GPIO4' } })
  fireEvent.click(screen.getByLabelText(/Tôi xác nhận đúng serial/))
  fireEvent.click(screen.getByRole('button', { name: 'Lưu và chuẩn bị cấu hình' }))
  await waitFor(() => expect(refreshStarted).toBe(true))
  expect(screen.getByRole('button', { name: '2. Kết nối' }).getAttribute('aria-current')).toBe('step')
  expect(screen.getByRole('button', { name: 'Copy cấu hình ESP8266' }).disabled).toBe(true)
  expect(screen.getByText('Farm A · Zone B · Công việc #42')).toBeTruthy()
})

test('a managed move keeps the technician on SmartFarm and waits for a real acknowledgement', async () => {
  const view = { ...base, bootstrapReady: true, configuration: { configuration: { setupSensors: [], sensors: [] } },
    checks: [...base.checks, { code: 'redeployment', status: 'WAITING', label: 'Tái cấp phát qua Raspberry Pi', message: 'Chờ xác thực.' }] }
  vi.spyOn(api, 'request').mockImplementation(async path => path.endsWith('hardware-catalog') ? hardware : view)
  const get = vi.spyOn(api, 'get')
  render(<DeviceSetupWizard jobId={42} gateway={{ serialId: 11 }} onClose={() => {}} />)
  await screen.findByText('Tái cấp phát qua Raspberry Pi')
  expect(screen.queryByText(/Quick Setup/)).toBeNull()
  expect(screen.queryByRole('button', { name: 'Copy cấu hình ESP8266' })).toBeNull()
  fireEvent.click(screen.getByRole('button', { name: 'Kiểm tra thiết bị' }))
  expect(screen.getByRole('button', { name: 'Hoàn tất thiết lập' }).disabled).toBe(true)
  expect(get).not.toHaveBeenCalled()
})

test('an approved transfer offers wireless pairing for this serial without manual bootstrap', async () => {
  const view = { ...base, configuration: { version: 5, configuration: { setupSensors: [{ serialId: 25 }], sensors: [] } },
    checks: [...base.checks, { code: 'wirelessTransfer', status: 'WAITING', label: 'Tái cấp phát sang Raspberry Pi khác', message: 'Giữ FLASH 3 giây.' }] }
  const request = vi.spyOn(api, 'request').mockImplementation(async path => path.endsWith('hardware-catalog') ? hardware :
    path.endsWith('/wireless') ? { status: 'FOUND', sessionId: 'abc', candidates: ['ABC123'] } : view)
  render(<DeviceSetupWizard jobId={42} gateway={{ serialId: 11 }} onClose={() => {}} />)
  fireEvent.click(await screen.findByRole('button', { name: 'Ghép ESP8266 với Pi mới' }))
  await screen.findByRole('button', { name: 'Chọn ESP8266 ABC123' })
  expect(request).toHaveBeenCalledWith('/api/installation-jobs/42/device-setup/11/wireless',
    expect.objectContaining({ method: 'POST', body: { action: 'start' } }))
  expect(screen.queryByText(/Quick Setup/)).toBeNull()
  expect(screen.queryByRole('button', { name: 'Copy cấu hình ESP8266' })).toBeNull()
  expect(request.mock.calls.some(([path]) => path.endsWith('/bootstrap'))).toBe(false)
})
