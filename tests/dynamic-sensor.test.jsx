import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import DynamicSensorConfiguration from '../src/components/app/DynamicSensorConfiguration'
import { api } from '../src/services/api'

const definition = { requiredPins: ['data'], pinConstraints: { data: [4, 5] }, measurements: [{ measurementCode: 'TEMPERATURE', defaultChannelCode: 'temperature' }],
  configurationSchema: { type: 'object', properties: { pin: { type: 'integer', enum: [4, 5], default: 4 }, enabled: { type: 'boolean', default: true } }, required: ['pin', 'enabled'] } }
const sensor = { serialId: 9, serial: 'S-009', name: 'DHT', driverCode: 'DHT11', driverVersion: '1.0', available: true, definition }
const view = { canEdit: true, jobRevision: 3, sensorNodeCode: 'NODE', boardType: 'ESP8266', firmwareVersion: '1.0', history: [], sensors: [sensor] }
const props = { jobId: 7, gateway: { serialId: 8, serial: 'SG-008' }, farmName: 'Farm A', zoneName: 'Zone A', onClose: vi.fn() }
beforeEach(() => { HTMLDialogElement.prototype.showModal = function () { this.open = true }; HTMLDialogElement.prototype.close = vi.fn() })
afterEach(() => { cleanup(); vi.restoreAllMocks(); props.onClose.mockClear() })

it('saves exact revisions and retains draft on transient failure before retrying', async () => {
  let fail = true; let saved
  const request = vi.spyOn(api, 'request').mockImplementation(async (_path, options) => {
    if (options?.method === 'PUT') {
      if (fail) throw new Error('Mất kết nối')
      saved = { id: 1, version: 1, status: 'SAVED', savedAt: '2026-12-06T01:00:00Z', savedByUserId: 1, payloadHash: 'abc', configuration: { sensors: options.body.sensors } }
      return saved
    }
    return saved ? { ...view, jobRevision: 4, history: [saved] } : view
  })
  render(<DynamicSensorConfiguration {...props} />)
  fireEvent.click(await screen.findByLabelText('Chọn S-009'))
  fireEvent.change(screen.getByLabelText('GPIO / chân data'), { target: { value: '5' } })
  fireEvent.change(screen.getByLabelText('Chu kỳ lấy mẫu (ms)'), { target: { value: '7000' } })
  fireEvent.click(screen.getByRole('button', { name: 'Lưu cấu hình phần mềm thiết bị' }))
  await screen.findByText('Mất kết nối')
  expect(screen.getByLabelText('Chu kỳ lấy mẫu (ms)').value).toBe('7000')
  fail = false
  fireEvent.click(screen.getByRole('button', { name: 'Lưu cấu hình phần mềm thiết bị' }))
  await screen.findByText(/Đã lưu phiên bản 1/)
  const body = request.mock.calls.find(call => call[1]?.method === 'PUT')[1].body
  expect(body).toEqual({ expectedRevision: 3, expectedConfigurationVersion: 0, sensors: [{ serialId: 9, pins: { data: '5' }, channels: { TEMPERATURE: 'temperature' }, samplingIntervalMs: 7000, configuration: { pin: 5, enabled: true } }] })
  expect(screen.getByText('Phiên bản 1 · Đã lưu')).toBeTruthy()
})

it('blocks duplicate GPIO and channels and confirms leaving unsaved edits', async () => {
  const request = vi.spyOn(api, 'request').mockResolvedValue({ ...view, sensors: [sensor, { ...sensor, serialId: 10, serial: 'S-010' }] })
  vi.spyOn(window, 'confirm').mockReturnValue(false)
  render(<DynamicSensorConfiguration {...props} />)
  fireEvent.click(await screen.findByLabelText('Chọn S-009')); fireEvent.click(screen.getByLabelText('Chọn S-010'))
  fireEvent.click(screen.getByRole('button', { name: 'Lưu cấu hình phần mềm thiết bị' }))
  await screen.findByRole('alert')
  expect(request.mock.calls.filter(call => call[1]?.method === 'PUT')).toHaveLength(0)
  fireEvent.click(screen.getAllByRole('button', { name: 'Đóng' })[0])
  expect(window.confirm).toHaveBeenCalled(); expect(props.onClose).not.toHaveBeenCalled()
})

it('loads errors with retry and disables save for administrators or missing capability', async () => {
  vi.spyOn(api, 'request').mockRejectedValueOnce(new Error('Unavailable')).mockResolvedValue({ ...view, canEdit: false, blockedReason: 'Missing capability' })
  render(<DynamicSensorConfiguration {...props} />)
  await screen.findByRole('alert')
  fireEvent.click(screen.getByRole('button', { name: /Thử lại/ }))
  await screen.findByText('Missing capability')
  expect(screen.getByRole('button', { name: 'Lưu cấu hình phần mềm thiết bị' }).disabled).toBe(true)
})

it('keeps a conflicting draft and prevents overwriting a newer revision', async () => {
  vi.spyOn(api, 'request').mockImplementation(async (_path, options) => {
    if (options?.method === 'PUT') throw Object.assign(new Error('Revision changed'), { status: 409 })
    return view
  })
  render(<DynamicSensorConfiguration {...props} />)
  fireEvent.click(await screen.findByLabelText('Chọn S-009'))
  fireEvent.click(screen.getByRole('button', { name: 'Lưu cấu hình phần mềm thiết bị' }))
  await screen.findByText('Revision changed')
  await waitFor(() => expect(screen.getByRole('button', { name: 'Lưu cấu hình phần mềm thiết bị' }).disabled).toBe(true))
  expect(screen.getByLabelText('Kênh đo TEMPERATURE').value).toBe('temperature')
})
