import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import { afterEach, beforeEach, expect, test, vi } from 'vitest'
import DeviceBootstrap from '../src/features/sensors/components/DeviceBootstrap'
import { api } from '../src/shared/api'
vi.mock('../src/shared/api', () => ({ api: { get: vi.fn() } }))
const config = { schemaVersion: 1, deviceCode: 'ESP-TEST', nodeId: 7, farmId: 2, zoneId: 3,
  gatewaySsid: 'Test AP', gatewayBaseUrl: 'http://192.168.7.1', gatewayPassword: 'test-wifi-pass',
  deviceSecret: 'test-device-secret', provisioningSecret: 'test-provisioning-secret-32-chars' }
beforeEach(() => {
  HTMLDialogElement.prototype.showModal = vi.fn(function () { this.setAttribute('open', '') })
  HTMLDialogElement.prototype.close = vi.fn(function () { this.removeAttribute('open') })
  vi.stubGlobal('navigator', { clipboard: { writeText: vi.fn().mockResolvedValue() } })
  api.get.mockResolvedValue(config)
})
afterEach(() => { cleanup(); vi.clearAllMocks(); vi.unstubAllGlobals() })
test('loads on demand, masks secrets and copies the full versioned payload', async () => {
  render(<DeviceBootstrap nodeId={7} />)
  expect(api.get).not.toHaveBeenCalled()
  fireEvent.click(screen.getByRole('button', { name: 'Copy cấu hình ESP8266' }))
  await screen.findByText('ESP-TEST')
  expect(screen.queryByText(config.deviceSecret)).toBeNull()
  fireEvent.click(screen.getByRole('button', { name: 'Sao chép JSON cấu hình' }))
  await screen.findByText(/Đã sao chép/)
  expect(navigator.clipboard.writeText).toHaveBeenCalledWith(JSON.stringify(config))
  fireEvent.click(screen.getByRole('button', { name: 'Đóng hộp thoại' }))
  expect(screen.queryByRole('dialog')).toBeNull()
})
test('shows missing backend configuration and never enables copying', async () => {
  api.get.mockRejectedValue(new Error('Pi chưa cung cấp cấu hình'))
  render(<DeviceBootstrap nodeId={7} />)
  fireEvent.click(screen.getByRole('button', { name: 'Copy cấu hình ESP8266' }))
  expect((await screen.findByRole('alert')).textContent).toContain('Pi chưa cung cấp')
  expect(screen.queryByRole('button', { name: 'Sao chép JSON cấu hình' })).toBeNull()
})
test('clipboard denial is visible and retry remains available', async () => {
  navigator.clipboard.writeText.mockRejectedValue(new Error('denied'))
  render(<DeviceBootstrap nodeId={7} />)
  fireEvent.click(screen.getByRole('button', { name: 'Copy cấu hình ESP8266' }))
  fireEvent.click(await screen.findByRole('button', { name: 'Sao chép JSON cấu hình' }))
  await screen.findByText(/Không thể sao chép/)
  expect(screen.getByRole('button', { name: 'Sao chép JSON cấu hình' }).disabled).toBe(false)
})
