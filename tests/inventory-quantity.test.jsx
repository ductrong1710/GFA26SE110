import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import { MemoryRouter } from 'react-router-dom'
import { AddDeviceDialog } from '../src/features/inventory/components/AddDeviceDialog'
import { ImportDialog } from '../src/features/inventory/components/InventoryImportDialog'
import InventoryWorkbookImport from '../src/features/inventory/components/InventoryWorkbookImport'
import DevicePublicationDialog from '../src/features/settings/components/DevicePublicationDialog'
import InventoryLedger from '../src/features/inventory/components/InventoryLedger'
import { api } from '../src/shared/api'

const product = { id: 11, title: 'Sensor', sku: 'DHT', hasImage: false, availableQuantity: 1 }
const receipt = { id: 7, quantity: 2, purchaseTotalVnd: '1999999999999999998',
  devices: [{ id: 10, deviceCode: 'DHT-LOT-0009' }, { id: 11, deviceCode: 'DHT-LOT-0010' }] }
const fill = (label, value) => fireEvent.change(screen.getByLabelText(label), { target: { value } })
const click = name => fireEvent.click(screen.getByRole('button', { name }))
const submit = () => click('Xác nhận nhập kho')

it('requires a fresh acknowledgment before confirming duplicate Excel rows', async () => {
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} })
  vi.stubGlobal('matchMedia', () => ({ matches: false, addListener() {}, removeListener() {}, addEventListener() {}, removeEventListener() {} }))
  const preview = { categories: [], products: [], serials: [], validDevices: 2, totalDevices: 2, totalPurchaseVnd: '2000',
    issues: [], warnings: ['Trùng phiếu NK1'], confirmationKey: 'reviewed' }
  const request = vi.spyOn(api, 'request').mockResolvedValueOnce(preview).mockResolvedValueOnce(preview).mockResolvedValueOnce({ receipts: [] })
  render(<InventoryWorkbookImport run={fn => fn()} onImported={vi.fn()} />)
  const select = () => fireEvent.change(screen.getByLabelText('Tệp Excel'), { target: { files: [new File([], 'test.xlsx')] } })
  select()
  click('Kiểm tra dữ liệu')
  await screen.findByText('Trùng phiếu NK1')
  const confirm = () => screen.getByRole('button', { name: 'Xác nhận nhập kho' })
  expect(confirm().disabled).toBe(true)
  fireEvent.click(screen.getByRole('checkbox'))
  expect(confirm().disabled).toBe(false)
  select()
  click('Kiểm tra dữ liệu')
  await screen.findByText('Trùng phiếu NK1')
  expect(confirm().disabled).toBe(true)
  fireEvent.click(screen.getByRole('checkbox'))
  submit()
  await screen.findByText('Đã nhập kho thành công.')
  expect(request.mock.calls.at(-1)[1].body.get('confirmationKey')).toBe('reviewed')
})
function open(locked = true) {
  const props = { onClose: vi.fn(), onSaved: vi.fn() }
  render(<MemoryRouter>{locked ? <AddDeviceDialog product={product} {...props} />
    : <ImportDialog products={[product]} productId={11} {...props} />}</MemoryRouter>)
}
beforeEach(() => {
  HTMLDialogElement.prototype.showModal = function () { this.open = true }
  HTMLDialogElement.prototype.close = vi.fn()
})
afterEach(() => { cleanup(); vi.restoreAllMocks(); vi.unstubAllGlobals() })

it.each([true, false])('uses one quantity receipt without SKU metadata, locked=%s', async locked => {
  const request = vi.spyOn(api, 'request').mockResolvedValueOnce(7).mockResolvedValueOnce(receipt)
  open(locked)
  fill('Số lượng', '2')
  fill('Mã lô', 'lot')
  fill(/Giá nhập/, '999999999999999999')
  expect(screen.getByText(/1.999.999.999.999.999.998/)).toBeTruthy()
  submit()
  await screen.findByText(/Đã nhập kho/)
  await waitFor(() => expect(screen.getAllByText('DHT-LOT-0010').length).toBeGreaterThan(0))
  expect(request.mock.calls[0][1].body).toEqual({ requestId: expect.any(String), newType: false, quantity: 2,
    entries: [{ sku: 'DHT', purchasePrice: '999999999999999999', batchCode: 'lot', supplier: null, note: null, importDate: null }] })
  expect(request.mock.calls[1][0]).toBe('/api/admin/inventory/imports/7')
})

it('replays an uncertain request verbatim and retries only GET after commit', async () => {
  const request = vi.spyOn(api, 'request').mockRejectedValueOnce(new Error('Timeout')).mockResolvedValueOnce(7)
    .mockRejectedValueOnce(new Error('Offline')).mockResolvedValueOnce(receipt)
  open()
  fill('Mã lô', 'lot')
  fill(/Giá nhập/, '12000')
  submit()
  await screen.findByText('Timeout')
  click('Thử lại cùng yêu cầu')
  await screen.findByText('Tải lại phiếu')
  click('Tải lại phiếu')
  await waitFor(() => expect(screen.getAllByText('DHT-LOT-0009').length).toBeGreaterThan(0))
  expect(request.mock.calls[0][1].body).toEqual(request.mock.calls[1][1].body)
  expect(request.mock.calls.slice(2).map(([path]) => path)).toEqual(Array(2).fill('/api/admin/inventory/imports/7'))
})

it('rejects invalid quantities, preserves the draft on conflicts and blocks parallel submits', async () => {
  const request = vi.spyOn(api, 'request').mockRejectedValueOnce(Object.assign(new Error('Đã tồn tại'), { status: 409 }))
    .mockImplementation(() => new Promise(() => {}))
  open()
  expect(screen.queryByLabelText('Cách cấp mã')).toBeNull()
  expect(screen.queryByLabelText('Mã số sê-ri')).toBeNull()
  fill('Mã lô', 'L1')
  fill(/Giá nhập/, '100')
  fill('Số lượng', '501')
  submit()
  expect(request).not.toHaveBeenCalled()
  fill('Số lượng', '2')
  submit()
  await screen.findByText('Đã tồn tại')
  expect(screen.getByLabelText('Số lượng').value).toBe('2')
  fill('Số lượng', '3')
  submit()
  fireEvent.submit(screen.getByLabelText('Số lượng').form)
  expect(request).toHaveBeenCalledTimes(2)
  expect(request.mock.calls[1][1].body.serials).toBeUndefined()
  expect(request.mock.calls[1][1].body.quantity).toBe(3)
  expect(request.mock.calls[1][1].body.requestId).not.toEqual(request.mock.calls[0][1].body.requestId)
})

it('keeps a legacy unbatched group scoped to its own SKU and receipt', async () => {
  const pagination = { totalItems: 1, totalPages: 1 }
  const request = vi.spyOn(api, 'request').mockResolvedValueOnce({ pagination, items: [
    { productId: 11, sku: 'DHT', batchKey: null, quantity: 1, receipts: 1 },
  ] }).mockResolvedValueOnce({ pagination, items: [
    { id: 42, deviceCode: 'LEGACY', stockImportId: 77, status: 'Available', supplier: 'Farm supplies' },
  ] })
  render(<MemoryRouter initialEntries={['/app/inventory?tab=batches&sku=11']}>
    <InventoryLedger tab="batches" stock={{ data: [product] }} />
  </MemoryRouter>)
  fireEvent.click(await screen.findByRole('button', { name: 'Chưa có mã lô' }))
  await screen.findByText('LEGACY')
  expect(request.mock.calls[0][1].query.productId).toBe('11')
  expect(request.mock.calls[1][0]).toBe('/api/admin/inventory/products/11/devices')
  expect(request.mock.calls[1][1].query).toMatchObject({ unbatched: true, batchKey: null })
  expect(screen.getByRole('link', { name: 'Phiếu #77' }).getAttribute('href')).toBe('/app/inventory?tab=history&receipt=77')
  expect(screen.getByText('Farm supplies')).toBeTruthy()
})

it.each([['', null], ['0', '0']])('keeps an absent price distinct from zero for a quantity receipt (%s)', async (input, price) => {
  const request = vi.spyOn(api, 'request').mockResolvedValueOnce(7).mockResolvedValueOnce({
    id: 7, quantity: 1, purchaseTotalVnd: price, devices: [{ id: 1, deviceCode: 'P-1' }],
  })
  open()
  fill('Mã lô', 'P')
  fill(/Giá nhập/, input)
  if (!input) {
    submit()
    expect(request).not.toHaveBeenCalled()
    return
  }
  submit()
  await screen.findByText(/1 thiết bị · 0 ₫/)
  expect(request.mock.calls[0][1].body).toMatchObject({ quantity: 1, entries: [{ purchasePrice: price }] })
})

it('distinguishes returns, repairs and receiving and links to the originating installation', async () => {
  vi.spyOn(api, 'request').mockResolvedValue({ pagination: { totalItems: 3, totalPages: 1 }, items:
    [null, 'Issued', 'WaitingRepair'].map((previousStatus, id) => ({
      id, previousStatus, status: 'Available', stockImportId: 8, installationJobId: id === 1 ? 42 : null,
      deviceCode: 'TAG-' + id, createdAt: '2026-12-14T10:00:00Z',
    })) })
  render(<MemoryRouter><InventoryLedger tab="movements" stock={{}} /></MemoryRouter>)
  await screen.findByText('Nhập kho')
  expect(screen.getByText('Trả kho')).toBeTruthy()
  expect(screen.getByText('Khôi phục sau kiểm tra')).toBeTruthy()
  expect(screen.getByRole('link', { name: '#42' }).getAttribute('href')).toBe('/app/installation-jobs/42')
})

const rental = { ...product, publicContentId: 5, revision: 3, publicDescription: 'Đo độ ẩm', estimatedMonthlyRentVnd: 12000,
  technicalSpecifications: '0–100%', measurementsJson: '["soil_moisture"]', hasImage: true, published: false }

it('publishes the hidden SKU in one request and retains the edited form on conflict', async () => {
  const request = vi.spyOn(api, 'request').mockImplementation(path => path.endsWith('/image')
    ? Promise.resolve(null) : Promise.reject(new Error('Lỗi lưu sản phẩm')))
  const onSaved = vi.fn()
  const onClose = vi.fn()
  render(<DevicePublicationDialog mode="publish" product={rental} onClose={onClose} onSaved={onSaved} />)
  expect(screen.getByDisplayValue('12.000')).toBeTruthy()
  expect(screen.getByDisplayValue('Đo độ ẩm')).toBeTruthy()
  fireEvent.click(screen.getByRole('checkbox'))
  fill('Mô tả giới thiệu sản phẩm', 'Đo độ ẩm đất')
  click('Lưu và công khai')
  expect((await screen.findByRole('alert')).textContent).toContain('Lỗi lưu sản phẩm')
  expect(screen.getByDisplayValue('Đo độ ẩm đất')).toBeTruthy()
  expect(request.mock.calls.filter(([, options]) => options.method)).toEqual([
    ['/api/admin/public-devices/5', expect.objectContaining({ method: 'PUT', body: expect.objectContaining({
      publishOnSave: true, confirmSpecifications: true, expectedRevision: 3, estimatedMonthlyRentVnd: 12000, body: 'Đo độ ẩm đất',
    }) })],
  ])
  expect(onSaved).not.toHaveBeenCalled()
  click('Hủy')
  expect(onClose).toHaveBeenCalledOnce()
})

it('can cancel hiding without sending a request', () => {
  const request = vi.spyOn(api, 'request')
  const onClose = vi.fn()
  render(<DevicePublicationDialog mode="hide" product={{ ...rental, hasImage: false, published: true }} onClose={onClose} />)
  click('Hủy')
  expect(request).not.toHaveBeenCalled()
  expect(onClose).toHaveBeenCalledOnce()
})
