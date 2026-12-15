import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import { ImportDialog } from '../src/features/inventory/components/InventoryImportDialog'
import { EditInventoryType } from '../src/features/inventory/components/EditInventoryType'
import { api } from '../src/shared/api'

const catalogPath = '/api/installations/hardware-catalog'
const driver = { code: 'CATALOG_ONLY', label: 'Cảm biến từ API', signal: 'DIGITAL', measurements: ['air_temperature', 'air_humidity'] }
const product = { id: 3, title: 'Sensor', sku: 'SENSOR-1', deploymentRole: 'SENSOR', measurementsJson: '[]' }
const change = (label, value) => fireEvent.change(screen.getByLabelText(label), { target: { value } })

beforeEach(() => {
  HTMLDialogElement.prototype.showModal = function () { this.open = true }
  HTMLDialogElement.prototype.close = vi.fn()
})
afterEach(() => { cleanup(); vi.restoreAllMocks() })

it.each(['import', 'edit'])('uses only hardware-catalog for %s and submits SKU measurements without a firmware ID', async mode => {
  const request = vi.spyOn(api, 'request').mockImplementation(async path => {
    if (path === catalogPath) return { drivers: [driver], boards: [] }
    if (path.endsWith('/imports')) return 7
    return []
  })
  const put = vi.spyOn(api, 'put').mockResolvedValue({})
  const props = { onClose: vi.fn(), onSaved: vi.fn() }
  render(<MemoryRouter>{mode === 'edit' ? <EditInventoryType product={product} {...props} />
    : <ImportDialog products={[]} {...props} />}</MemoryRouter>)
  if (mode === 'import') {
    fireEvent.click(screen.getByText('Nhập thủ công'))
    change(/Vai trò triển khai/, 'SENSOR')
    change('Tên thiết bị', 'Demo')
    change('Mã loại thiết bị (SKU)', 'TEST')
    change('Mã lô', 'LOT')
    change(/Giá nhập mỗi/, '15000')
  }
  await screen.findByRole('option', { name: driver.label })
  const select = screen.getByLabelText(/Loại cảm biến/)
  expect(Array.from(select.options, option => option.value)).toEqual(['', driver.code])
  fireEvent.change(select, { target: { value: driver.code } })
  expect(screen.getByText(/Nhiệt độ không khí · Độ ẩm không khí/)).toBeTruthy()
  fireEvent.submit(select.form)
  await waitFor(() => {
    const payload = mode === 'edit' ? put.mock.calls[0]?.[1] :
      request.mock.calls.find(([path]) => path.endsWith('/imports'))?.[1].body.entries[0]
    expect(payload).toMatchObject({ driverCode: driver.code, measurements: driver.measurements })
    expect(payload).not.toHaveProperty('firmwareDriverId')
  })
  expect(request.mock.calls.some(([path]) => path.includes('/admin/sensor-drivers'))).toBe(false)
})

it.each(['import', 'edit'])('shows sensor fields only for the sensor role in %s', async mode => {
  vi.spyOn(api, 'request').mockImplementation(async path => path === catalogPath ? { drivers: [driver] } : [])
  render(<MemoryRouter>{mode === 'edit' ? <EditInventoryType product={product} /> :
    <ImportDialog products={[]} />}</MemoryRouter>)
  if (mode === 'import') fireEvent.click(screen.getByText('Nhập thủ công'))
  const role = mode === 'edit' ? /Loại nghiệp vụ/ : /Vai trò triển khai/
  for (const value of ['', 'SENSOR_GATEWAY', 'UAV', 'UAV_GATEWAY']) {
    change(role, value)
    expect(screen.queryByLabelText(/Loại cảm biến|bo mạch|Chức năng đo/)).toBeNull()
  }
  change(role, 'SENSOR')
  await screen.findByRole('option', { name: driver.label })
  const field = screen.getByLabelText(/Loại cảm biến/)
  expect(field.required).toBe(true)
  expect(field.validity.valueMissing).toBe(true)
  change(/Loại cảm biến/, driver.code)
  expect(screen.getByText(/Nhiệt độ không khí · Độ ẩm không khí/)).toBeTruthy()
  change(role, 'UAV')
  expect(screen.queryByText(/Chức năng đo/)).toBeNull()
})

it('keeps manual sensor selection disabled when the catalog fails and can retry', async () => {
  let failed = true
  vi.spyOn(api, 'request').mockImplementation(async path => {
    if (path !== catalogPath) return []
    if (failed) throw new Error('offline')
    return { drivers: [driver] }
  })
  render(<MemoryRouter><EditInventoryType product={product} /></MemoryRouter>)
  await screen.findByText(/Chưa tải được catalog/)
  expect(screen.getByLabelText(/Loại cảm biến/).disabled).toBe(true)
  failed = false
  fireEvent.click(screen.getByText('Thử lại'))
  expect(await screen.findByRole('option', { name: driver.label })).toBeTruthy()
})
