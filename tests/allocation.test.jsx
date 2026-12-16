import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import { cleanup, render, screen, fireEvent } from '@testing-library/react'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import { StockRequestDetailPage } from '../src/features/inventory/pages/StockRequestsPage'
import { api } from '../src/shared/api'
import StockDiscrepancyPage from '../src/features/inventory/pages/StockDiscrepancyPage'
import StockPreparation from '../src/features/inventory/components/StockPreparation'
import AllocationPanel from '../src/features/inventory/components/AllocationPanel'
import { WarehouseReturns } from '../src/features/installations/components/StockReturnDialog'

beforeEach(() => {
  HTMLDialogElement.prototype.showModal = function () { this.setAttribute('open', '') }
  HTMLDialogElement.prototype.close = function () { this.removeAttribute('open') }
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} })
  vi.stubGlobal('matchMedia', () => ({ matches: false, addListener() {}, removeListener() {}, addEventListener() {}, removeEventListener() {} }))
})
afterEach(() => { cleanup(); vi.unstubAllGlobals(); vi.restoreAllMocks() })

const view = { jobId: 1, jobRevision: 3, farmName: 'Vườn cam', canRequestQuantities: true,
  requirements: [{ typeId: 8, lineId: 10, quantity: 2, zoneName: 'Khu A' }, { typeId: 8, lineId: 11, quantity: 1, zoneName: 'Khu B' }],
  types: [{ id: 8, name: 'Cảm biến', sku: 'DHT11', heldForJob: 3, available: 1, allocatable: 4, hasImage: false }] }

it('opens pickup by default and switches between quantities, review and serials', async () => {
  const report = { id: 4, status: 'Allocated', reviewedBy: 'Admin A',
    entries: [{ typeId: 8, proposalLineId: 10, serials: ['SER-01'] }] }
  vi.spyOn(api, 'request').mockResolvedValue({ ...view, automaticAllocation: true, report, canReceiveEquipment: true })
  render(<MemoryRouter><StockPreparation job={{ id: 1 }} paidJob /></MemoryRouter>)
  expect(await screen.findByText('SER-01')).toBeTruthy()
  expect(screen.queryByText('Tổng yêu cầu')).toBeNull()
  fireEvent.click(screen.getByRole('button', { name: /Gửi yêu cầu cấp phát/ }))
  expect(screen.getByText('Tổng yêu cầu')).toBeTruthy()
  expect(screen.queryByText('SER-01')).toBeNull()
  expect(screen.queryByRole('checkbox')).toBeNull()
  fireEvent.click(screen.getByRole('button', { name: /Admin duyệt cấp phát/ }))
  expect(screen.getByText('Admin A')).toBeTruthy()
  expect(screen.queryByText('Tổng yêu cầu')).toBeNull()
  fireEvent.click(screen.getByRole('button', { name: /Nhận và xác nhận/ }))
  expect(screen.queryByText('Admin A')).toBeNull()
  expect(screen.getByRole('checkbox')).toBeTruthy()
})

it('keeps draft spares while previewing locked preparation steps', async () => {
  vi.spyOn(api, 'request').mockResolvedValue({ ...view, automaticAllocation: true })
  render(<MemoryRouter><StockPreparation job={{ id: 1 }} paidJob /></MemoryRouter>)
  fireEvent.click(await screen.findByRole('button', { name: 'Tăng dự phòng DHT11' }))
  fireEvent.click(screen.getByRole('button', { name: /Nhận và xác nhận/ }))
  expect(screen.queryByRole('checkbox')).toBeNull()
  fireEvent.click(screen.getByRole('button', { name: /Gửi yêu cầu cấp phát/ }))
  expect(screen.getByLabelText('Dự phòng DHT11').value).toBe('1')
})

it('groups lines by SKU, rejects fractional or negative extras and sends no serial or reason', () => {
  const send = vi.spyOn(api, 'request').mockResolvedValue({})
  render(<AllocationPanel view={view} path="/stock" onSaved={vi.fn()} />)
  const input = screen.getByLabelText('Dự phòng DHT11')
  const submit = screen.getByRole('button', { name: 'Gửi yêu cầu cấp phát' })
  expect(submit.disabled).toBe(false)
  expect(send).not.toHaveBeenCalled()
  for (const value of ['-1', '1.5']) {
    fireEvent.change(input, { target: { value } })
    expect(submit.disabled).toBe(true)
  }
  fireEvent.change(input, { target: { value: '1' } })
  fireEvent.click(submit)
  expect(send).toHaveBeenCalledWith('/stock/quantities', { method: 'POST', retry: false,
    body: { expectedRevision: 3, spares: [{ typeId: 8, quantity: 1 }] } })
})

it('requires explicit pickup confirmation on allocated codes', () => {
  const send = vi.spyOn(api, 'request').mockResolvedValue({})
  render(<MemoryRouter><AllocationPanel view={{ ...view, canRequestQuantities: false, canReceiveEquipment: true,
    automaticAllocation: true, serialEntryOpensAt: '2099-12-14T08:00:00Z', report: { status: 'Allocated', id: 5,
      entries: [{ typeId: 8, proposalLineId: 10, serials: ['A', 'B'] }] } }} path="/stock" onSaved={vi.fn()} /></MemoryRouter>)
  expect(screen.getByText(/Giờ nhận dự kiến/)).toBeTruthy()
  const receive = screen.getByText('Xác nhận đã nhận thiết bị')
  expect(receive.disabled).toBe(true)
  fireEvent.click(screen.getByRole('checkbox'))
  fireEvent.click(receive)
  expect(send).toHaveBeenCalledWith('/stock/receive', { method: 'POST', retry: false,
    body: { expectedRevision: 3, reportId: 5, receivedInFull: true } })
})

it('keeps quantities after failure, sums zones and prevents duplicate requests', async () => {
  let fail
  const send = vi.spyOn(api, 'request').mockImplementation(() => new Promise((_, reject) => { fail = reject }))
  render(<AllocationPanel view={view} path="/stock" onSaved={vi.fn()} />)
  const plus = screen.getByRole('button', { name: 'Tăng dự phòng DHT11' })
  fireEvent.click(plus)
  fireEvent.click(plus)
  expect(screen.getByText('Tổng yêu cầu').nextElementSibling.textContent).toBe('5')
  expect(screen.getByText(/Kho thiếu 1 thiết bị/)).toBeTruthy()
  fireEvent.click(screen.getByRole('button', { name: 'Giảm dự phòng DHT11' }))
  const submit = screen.getByRole('button', { name: 'Gửi yêu cầu cấp phát' })
  fireEvent.click(submit)
  fireEvent.click(submit)
  expect(send).toHaveBeenCalledTimes(1)
  fail(new Error('Mất kết nối'))
  expect(await screen.findByText('Mất kết nối')).toBeTruthy()
  expect(screen.getByLabelText('Dự phòng DHT11').value).toBe('1')
  fireEvent.change(screen.getByLabelText('Dự phòng DHT11'), { target: { value: '998' } })
  expect(submit.disabled).toBe(true)
})

it('restores rejected quantities and locks a submitted allocation', () => {
  const report = { id: 4, status: 'AllocationRejected', reviewReason: 'Điều chỉnh dự phòng',
    spareQuantities: [{ typeId: 8, quantity: 1 }], entries: [] }
  const page = render(<AllocationPanel view={{ ...view, report }} />)
  expect(screen.getByText(report.reviewReason)).toBeTruthy()
  expect(screen.getByLabelText('Dự phòng DHT11').value).toBe('1')
  page.rerender(<AllocationPanel view={{ ...view, report: { ...report, status: 'AllocationPending' } }} />)
  expect(screen.queryByLabelText('Dự phòng DHT11')).toBeNull()
  expect(screen.queryByText('Gửi yêu cầu cấp phát')).toBeNull()
})

it.each([0, 2])('checks availability before admin review with %i spares', async quantity => {
  const report = { id: 4, version: 2, status: 'AllocationPending',
    spareQuantities: [{ typeId: 8, quantity }], entries: [] }
  const send = vi.spyOn(api, 'request').mockImplementation(async path => path.includes('/installation-jobs/')
    ? { scheduledAt: '2030-02-10T08:00:00Z' }
    : { ...view, automaticAllocation: true, report, technicianName: 'Kỹ thuật viên thử', history: [report] })
  render(<MemoryRouter initialEntries={['/stock/4']}><Routes>
    <Route path="/stock/:reportId" element={<StockRequestDetailPage />} />
  </Routes></MemoryRouter>)
  const approve = await screen.findByRole('button', { name: 'Duyệt cấp phát' })
  expect(approve.disabled).toBe(quantity === 2)
  expect(await screen.findByText(/10\/02\/2030/)).toBeTruthy()
  expect(screen.getByRole('button', { name: 'Từ chối yêu cầu' }).disabled).toBe(false)
  if (!quantity) {
    fireEvent.click(approve)
    fireEvent.click(await screen.findByRole('button', { name: 'Xác nhận duyệt' }))
    expect(send).toHaveBeenCalledWith('/api/admin/inventory/stock-requests/4/review', {
      method: 'POST', retry: false, body: { expectedVersion: 2, expectedJobRevision: 3, approve: true,
        cancelAllocation: false, resolveDiscrepancy: false, reason: null },
    })
  }
})

it('shows the pickup gate, internal codes and discrepancy action without picking new serials', async () => {
  const send = vi.spyOn(api, 'request').mockResolvedValue({})
  render(<MemoryRouter><AllocationPanel view={{ ...view, canRequestQuantities: false, canReceiveEquipment: false,
    equipmentPickupBlockedReason: 'Cần xác nhận về trụ sở sau chuyến trước.', serialEntryOpensAt: '2030-01-01T01:00:00Z',
    report: { status: 'Allocated', id: 4, entries: [{ typeId: 8, proposalLineId: 10, serials: ['A', 'B'] },
      { typeId: 8, proposalLineId: null, serials: ['C'] }] } }} path="/stock" onSaved={vi.fn()} /></MemoryRouter>)
  expect(screen.getByText('Cần xác nhận về trụ sở sau chuyến trước.')).toBeTruthy()
  expect(screen.getByText('C')).toBeTruthy()
  expect(screen.getByRole('checkbox').disabled).toBe(true)
  expect(screen.getByText('Xác nhận đã nhận thiết bị').disabled).toBe(true)
  expect(screen.getByRole('link', { name: 'Báo thiếu hoặc hỏng tại kho' }).getAttribute('href')).toBe('/app/installation-jobs/1/stock-requests/4/discrepancy')
  expect(send).not.toHaveBeenCalled()
})

it('reports multiple serials in one request and retains the draft on failure', async () => {
  const send = vi.spyOn(api, 'request').mockResolvedValueOnce({ ...view, report: { status: 'Allocated', id: 4,
    entries: [{ typeId: 8, proposalLineId: 10, serials: ['A', 'B', 'C'] }] } }).mockRejectedValue(new Error('Lỗi gửi'))
  render(<MemoryRouter initialEntries={['/1/4']}><Routes>
    <Route path="/:jobId/:reportId" element={<StockDiscrepancyPage />} />
  </Routes></MemoryRouter>)
  fireEvent.click(await screen.findByRole('checkbox', { name: 'A' }))
  fireEvent.click(screen.getByText('Thiếu'))
  fireEvent.change(screen.getByLabelText('Tình trạng A'), { target: { value: 'Không có trong hộp' } })
  fireEvent.click(screen.getByRole('checkbox', { name: 'B' }))
  const button = screen.getByRole('button', { name: 'Gửi báo cáo sự cố' })
  expect(button.disabled).toBe(true)
  fireEvent.click(screen.getAllByText('Hỏng')[1])
  fireEvent.change(screen.getByLabelText('Tình trạng B'), { target: { value: 'Vỡ vỏ' } })
  fireEvent.click(button)
  await screen.findByText('Lỗi gửi')
  expect(screen.getByLabelText('Tình trạng B').value).toBe('Vỡ vỏ')
  expect(send).toHaveBeenLastCalledWith('/api/installation-jobs/1/stock-preparation/discrepancy',
    { method: 'POST', retry: false, body: { expectedRevision: 3, reportId: 4,
      items: [{ serial: 'A', reason: 'Thiếu · Không có trong hộp' }, { serial: 'B', reason: 'Hỏng · Vỡ vỏ' }] } })
})

it('keeps allocated items read-only after pickup', async () => {
  const assigned = { ...view, canRequestQuantities: false, automaticAllocation: true,
    receivedAt: '2030-01-01T02:00:00Z', jobStatus: 'READY_TO_TRAVEL',
    report: { status: 'Approved', id: 4, entries: [{ typeId: 8, proposalLineId: 10, serials: ['A', 'B'] }] } }
  render(<AllocationPanel view={assigned} path="/stock" onSaved={vi.fn()} />)
  expect(screen.getByText(/Đã xuất kho/)).toBeTruthy()
  expect(screen.getByText('B')).toBeTruthy()
  expect(screen.queryByRole('checkbox')).toBeNull()
  expect(screen.queryByRole('button', { name: 'Gửi yêu cầu cấp phát' })).toBeNull()
})

it('paginates main and spare serials in one table and searches across pages', () => {
  const entries = [{ typeId: 8, proposalLineId: 10, serials: Array.from({ length: 10 }, (_, i) => 'MAIN-' + i) },
    { typeId: 8, proposalLineId: null, serials: ['SPARE-1'] }]
  render(<AllocationPanel view={{ ...view, canRequestQuantities: false, report: { status: 'Approved', id: 4, entries } }} />)
  expect(screen.queryByText('SPARE-1')).toBeNull()
  fireEvent.click(screen.getByRole('button', { name: 'Trang tiếp theo' }))
  expect(screen.getByText('SPARE-1')).toBeTruthy()
  expect(screen.queryByRole('group', { name: 'Lọc theo phân loại' })).toBeNull()
  fireEvent.click(screen.getByRole('button', { name: 'Trang trước' }))
  expect(screen.queryByText('SPARE-1')).toBeNull()
  expect(screen.getByText('MAIN-0')).toBeTruthy()
  fireEvent.change(screen.getByRole('searchbox'), { target: { value: 'spare-1' } })
  expect(screen.getByText('SPARE-1')).toBeTruthy()
  expect(screen.queryByText('MAIN-0')).toBeNull()
})

it('combines equipment type with serial search and clears the type filter', async () => {
  const entries = [{ typeId: 8, proposalLineId: 10, serials: ['TEMP-1'] },
    { typeId: 8, proposalLineId: null, serials: ['TEMP-2'] }, { typeId: 9, proposalLineId: 12, serials: ['PI-1'] },
    { typeId: 10, proposalLineId: 13, serials: ['SOIL-1'] }]
  const data = { ...view, canRequestQuantities: false, report: { status: 'Approved', id: 4, entries },
    requirements: [...view.requirements, { typeId: 9, lineId: 12, quantity: 1 }, { typeId: 10, lineId: 13, quantity: 1 }],
    types: [...view.types, { id: 9, name: 'UAV Gateway', sku: 'PI' },
      { id: 10, name: 'Độ ẩm đất', sku: 'SOIL' }] }
  render(<AllocationPanel view={data} path="/stock" onSaved={vi.fn()} />)
  const filter = screen.getByRole('button', { name: 'Lọc theo loại thiết bị' })
  fireEvent.click(filter)
  fireEvent.click(await screen.findByRole('menuitem', { name: 'Cảm biến' }))
  expect(screen.getByText('SOIL-1')).toBeTruthy()
  expect(screen.queryByText('PI-1')).toBeNull()
  expect(screen.getByText('TEMP-2')).toBeTruthy()
  fireEvent.change(screen.getByRole('searchbox'), { target: { value: 'PI-1' } })
  expect(screen.getByText('Không tìm thấy thiết bị phù hợp.')).toBeTruthy()
  fireEvent.click(filter)
  fireEvent.click(await screen.findByText('Tất cả'))
  expect(screen.getByText('PI-1')).toBeTruthy()
})

it('selects only good returns for batch confirmation', () => {
  const change = vi.fn()
  const warehousePending = ['good', 'damaged', 'missing', 'good'].map((condition, serialId) => ({ serialId, condition }))
  render(<WarehouseReturns view={{ stockSummary: {}, warehousePending, canReview: true }} change={change} />)
  fireEvent.click(screen.getByText(/Chọn tất cả thiết bị tốt/))
  fireEvent.click(screen.getByText(/Xác nhận đối soát/))
  expect(change).toHaveBeenCalledWith('/devices/receive-batch', { stockReturns: [warehousePending[0], warehousePending[3]] })
})
