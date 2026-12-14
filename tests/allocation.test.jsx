import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import { cleanup, render, screen, fireEvent } from '@testing-library/react'
import { api } from '../src/shared/api'
import AllocationPanel from '../src/features/inventory/components/AllocationPanel'
import { WarehouseReturns } from '../src/features/installations/components/StockReturnDialog'

beforeEach(() => {
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} })
  vi.stubGlobal('matchMedia', () => ({ matches: false, addListener() {}, removeListener() {}, addEventListener() {}, removeEventListener() {} }))
})
afterEach(() => { cleanup(); vi.unstubAllGlobals(); vi.restoreAllMocks() })

const view = { jobId: 1, jobRevision: 3, farmName: 'Vườn cam', canRequestQuantities: true,
  requirements: [{ typeId: 8, lineId: 10, quantity: 2, zoneName: 'Khu A' }, { typeId: 8, lineId: 11, quantity: 1, zoneName: 'Khu B' }],
  types: [{ id: 8, name: 'Cảm biến', sku: 'DHT11', heldForJob: 3, available: 1, allocatable: 4, hasImage: false }] }

it('groups lines by SKU, rejects fractional or negative extras and sends no serial or reason', () => {
  const send = vi.spyOn(api, 'request').mockResolvedValue({})
  render(<AllocationPanel view={view} path="/stock" onSaved={vi.fn()} />)
  const input = screen.getByLabelText('Dự phòng DHT11')
  const submit = screen.getByText('Gửi yêu cầu cấp phát')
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
  render(<AllocationPanel view={{ ...view, canRequestQuantities: false, canReceiveEquipment: true,
    serialEntryOpensAt: '2026-12-14T08:00:00Z', report: { status: 'Allocated', id: 5,
      entries: [{ typeId: 8, proposalLineId: 10, serials: ['A', 'B'] }] } }} path="/stock" onSaved={vi.fn()} />)
  const receive = screen.getByText('Xác nhận đã nhận thiết bị')
  expect(receive.disabled).toBe(true)
  fireEvent.click(screen.getByRole('checkbox'))
  fireEvent.click(receive)
  expect(send).toHaveBeenCalledWith('/stock/receive', { method: 'POST', retry: false,
    body: { expectedRevision: 3, reportId: 5, receivedInFull: true } })
})

it('selects only good returns for batch confirmation', () => {
  const change = vi.fn()
  const warehousePending = ['good', 'damaged', 'missing', 'good'].map((condition, serialId) => ({ serialId, condition }))
  render(<WarehouseReturns view={{ stockSummary: {}, warehousePending, canReview: true }} change={change} />)
  fireEvent.click(screen.getByText(/Chọn tất cả thiết bị tốt/))
  fireEvent.click(screen.getByText(/Xác nhận đối soát/))
  expect(change).toHaveBeenCalledWith('/devices/receive-batch', { stockReturns: [warehousePending[0], warehousePending[3]] })
})
