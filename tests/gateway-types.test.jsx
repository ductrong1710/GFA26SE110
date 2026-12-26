import React from 'react'
import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { MemoryRouter, Outlet, Route, Routes } from 'react-router-dom'
import EquipmentDialog from '../src/features/public/components/EquipmentDialog'
import ApiOperationsProvider from '../src/app/providers/ApiOperationsProvider'
import { AuthContext } from '../src/app/providers/AuthContext'
import { readApiConfig } from '../src/app/config/api'
import GatewayDetailDialog from '../src/features/devices/components/GatewayDetailDialog'
import DevicesPage from '../src/features/devices/pages/DevicesPage'
import { equipmentRequest, gatewayView } from '../src/shared/api/adapters'
import { api } from '../src/shared/api'

const workspace = { farms: [{ id: 3, name: 'Orchard' }], zones: [] }
const operations = { uavs: [{ id: 5, code: 'UAV-5', name: 'Tello', isActive: true }], missions: [] }
const uav = { id: 10, code: 'GW-U', name: 'Mobile', gatewayType: 'UAV_GATEWAY', uavId: 5, firmwareVersion: '1.3', batteryPercent: 0,
  status: 'OFFLINE', isActive: true, serialNumber: 'SN-10', warrantyNotes: 'Parts', commissionedAt: '2026-10-11T16:37:28Z', rental: { farmId: 3 } }
const sensor = { ...uav, id: 11, code: 'GW-S', name: 'Station', gatewayType: 'SENSOR_GATEWAY', uavId: null, batteryPercent: null }
const edit = (name, value) => fireEvent.change(screen.getByLabelText(name), { target: { value } })
beforeEach(() => {
  HTMLDialogElement.prototype.showModal = function () { this.setAttribute('open', '') }
  HTMLDialogElement.prototype.close = function () { this.removeAttribute('open') }
})
afterEach(() => { cleanup(); vi.restoreAllMocks() })

function form(record, onSave) {
  return render(<EquipmentDialog kind="gateway" record={record && gatewayView(record)} workspace={workspace} currentFarm={workspace.farms[0]} operations={operations}
    onClose={() => {}} onSave={values => onSave(equipmentRequest('gateway', values))} />)
}

it('requires inventory selection, clears device details and UAV on type change and serializes an empty battery as null', async () => {
  const save = vi.fn()
  vi.spyOn(api, 'get').mockImplementation(async (path, { deploymentRole }) => {
    expect(path).toBe('/api/admin/inventory/registration-candidates')
    return { items: [{ inventoryDeviceId: deploymentRole === 'UAV_GATEWAY' ? 10 : 22, deviceCode: 'SN-' + deploymentRole,
      sku: 'SKU', title: 'Station', deploymentRole, importDate: '2026-01-12' }], pagination: { totalItems: 1, totalPages: 1 } }
  })
  form(null, save)
  expect(screen.getByLabelText('Loại bộ thu dữ liệu').validity.valueMissing).toBe(true)
  edit('Loại bộ thu dữ liệu', 'UAV_GATEWAY')
  await screen.findByLabelText('Mã giao tiếp IoT')
  edit('Mã giao tiếp IoT', 'GW-OLD')
  edit('Tên', 'Orchard gateway')
  edit('Thiết bị bay được gán', '5')
  edit('Loại bộ thu dữ liệu', 'SENSOR_GATEWAY')
  expect(screen.queryByLabelText('Thiết bị bay được gán')).toBeNull()
  edit('Loại bộ thu dữ liệu', 'UAV_GATEWAY')
  expect((await screen.findByLabelText('Thiết bị bay được gán')).value).toBe('')
  edit('Loại bộ thu dữ liệu', 'SENSOR_GATEWAY')
  expect((await screen.findByLabelText('Mã giao tiếp IoT')).value).toBe('')
  expect(screen.getByLabelText('Tên').value).toBe('Station')
  edit('Mã giao tiếp IoT', 'GW-NEW')
  edit('Tên', 'Orchard gateway')
  fireEvent.click(screen.getByRole('button', { name: 'Lưu' }))
  await waitFor(() => expect(save).toHaveBeenCalledWith(expect.objectContaining({ inventoryDeviceId: 22, serialNumber: 'SN-SENSOR_GATEWAY', code: 'GW-NEW', name: 'Orchard gateway', gatewayType: 'SENSOR_GATEWAY', uavId: null, batteryPercent: null })))
  expect(equipmentRequest('gateway', { gatewayType: 'SENSOR_GATEWAY', uavId: 5 }).uavId).toBeNull()
})

it.each([uav, sensor])('preserves assignment, battery, firmware and exact asset dates on edit of $code', async record => {
  const save = vi.fn().mockRejectedValueOnce(new Error('Rental conflict'))
  form(record, save)
  expect(screen.getByLabelText('Loại bộ thu dữ liệu').value).toBe(record.gatewayType)
  expect(screen.queryByLabelText('Thiết bị bay được gán')?.value ?? null).toBe(record.uavId ? String(record.uavId) : null)
  edit('Tên', 'New name')
  fireEvent.click(screen.getByRole('button', { name: 'Lưu' }))
  expect((await screen.findByRole('alert')).textContent).toBe('Rental conflict')
  expect(screen.getByLabelText('Tên').value).toBe('New name')
  expect(save).toHaveBeenCalledWith(expect.objectContaining({ name: 'New name', uavId: record.uavId, batteryPercent: record.batteryPercent,
    serialNumber: record.serialNumber, warrantyNotes: record.warrantyNotes, commissionedAt: record.commissionedAt, firmwareVersion: record.firmwareVersion }))
})

it('filters the real provider request and loads gateway details without offering sensor UAV assignment', async () => {
  const get = vi.spyOn(api, 'get').mockImplementation(async (path, params) => {
    if (path === '/api/gateways/11') return sensor
    const items = path === '/api/gateways' ? [uav, sensor].filter(g => !params.gatewayType || g.gatewayType === params.gatewayType) : path === '/api/uavs' ? operations.uavs : []
    return { items, pagination: { totalPages: 1 } }
  })
  render(<AuthContext.Provider value={{ user: { id: 1 }, activeRole: 'ADMIN', can: () => true }}><MemoryRouter initialEntries={['/app/devices']}>
    <ApiOperationsProvider><Routes><Route element={<Outlet context={{ farmWorkspace: workspace, currentFarm: workspace.farms[0] }} />}>
      <Route path="/app/devices" element={<DevicesPage />} />
    </Route></Routes></ApiOperationsProvider>
  </MemoryRouter></AuthContext.Provider>)
  fireEvent.click(screen.getByRole('tab', { name: 'Bộ thu dữ liệu' }))
  await screen.findByText('GW-U')
  edit('Loại bộ thu dữ liệu', 'SENSOR_GATEWAY')
  const row = (await screen.findByText('GW-S')).closest('tr')
  expect(screen.queryByText('GW-U')).toBeNull()
  expect(within(row).getByText('Không áp dụng')).toBeTruthy()
  expect(within(row).queryByRole('button', { name: /Gán/ })).toBeNull()
  expect(get).toHaveBeenCalledWith('/api/gateways', expect.objectContaining({ gatewayType: 'SENSOR_GATEWAY' }), expect.anything())
  fireEvent.click(within(row).getByRole('button', { name: 'Chi tiết' }))
  const dialog = await screen.findByRole('dialog', { name: /GW-S/ })
  expect(within(dialog).getByText('Bộ thu dữ liệu cảm biến')).toBeTruthy()
  expect(within(dialog).getByText('Orchard')).toBeTruthy()
  expect(within(dialog).queryByText('ESP8266 đã ghép')).toBeNull()
})

it('normalizes trailing slashes, preserves deployment paths and accepts same-origin deployments', () => {
  expect(readApiConfig({ VITE_API_BASE_URL: 'https://api.example/farm///', VITE_API_TIMEOUT: '30000' })).toEqual({ baseUrl: 'https://api.example/farm', timeout: 30000 })
  expect(readApiConfig({}, 'https://farm.example')).toEqual({ baseUrl: 'https://farm.example', timeout: 10000 })
  expect(() => readApiConfig({ VITE_API_TIMEOUT: 'NaN' }, 'https://farm.example')).toThrow(/VITE_API_TIMEOUT/)
})

it('shows only this Pi’s ESP links on demand, separating unknown presence from revocation history', async () => {
  const link = { id: 1, uavGatewayId: 10, sensorGatewayCode: 'ESP-A', sensorNodeCode: 'SG-A', serialNumber: 'SERIAL-A',
    farmName: 'Orchard', zoneName: 'Zone A', status: 'ONLINE', firmwareVersion: '1.4', chipId: '00AB12',
    sensors: [{ serial: 'DHT11-23', driver: 'DHT11', pin: 'GPIO5' }] }
  const get = vi.spyOn(api, 'get').mockImplementation(async (path, params) => {
    if (path === '/api/gateways/10') return uav
    if (path === '/api/gateways/12') return { ...uav, id: 12, code: 'PI-12' }
    if (path === '/api/gateways/12/sensor-gateways/esp8266') return []
    expect(path).toBe('/api/gateways/10/sensor-gateways/esp8266')
    return params.history ? [{ ...link, status: 'REVOKED', sensorGatewayCode: 'ESP-OLD', revokedAt: '2026-10-11T16:37:28Z' }]
      : [link, { ...link, id: 2, sensorGatewayCode: 'ESP-B', status: 'UNKNOWN', chipId: null, sensors: [] },
        { ...link, id: 3, uavGatewayId: 12, sensorGatewayCode: 'OTHER' }]
  })
  const detail = (id, manage) => <GatewayDetailDialog id={id} canManage={manage} farms={workspace.farms} uavs={operations.uavs} onClose={() => {}} />
  const { rerender } = render(detail(10, false))
  await screen.findByText('Mobile')
  expect(screen.queryByText('ESP8266 đã ghép')).toBeNull()
  rerender(detail(10, true))
  expect(get).toHaveBeenCalledTimes(1)
  fireEvent.click(screen.getByText('ESP8266 đã ghép'))
  await screen.findByText('ESP8266 đã ghép (2)')
  expect(screen.getByText('00AB12')).toBeTruthy()
  expect(screen.getByText('Trực tuyến')).toBeTruthy()
  expect(screen.getAllByText('Chưa có báo cáo').length).toBeGreaterThan(0)
  expect(screen.getByText('DHT11 · GPIO5')).toBeTruthy()
  expect(screen.queryByText('OTHER')).toBeNull()
  fireEvent.click(screen.getByText('Lịch sử thu hồi'))
  await screen.findByText('ESP-OLD')
  expect(screen.queryByText('ESP-A')).toBeNull()
  expect(screen.getByText('Đã thu hồi')).toBeTruthy()
  rerender(detail(12, true))
  expect(screen.queryByText('ESP-OLD')).toBeNull()
  await screen.findByText('Chưa có lượt thu hồi ESP8266.')
})
