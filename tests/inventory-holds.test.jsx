import { afterEach, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen, within } from '@testing-library/react'
import { api } from '../src/shared/api'
import { MemoryRouter } from 'react-router-dom'
import InventoryManagement from '../src/features/inventory/components/InventoryManagement'

afterEach(cleanup)
afterEach(() => vi.restoreAllMocks())

it('keeps device actions accessible and restricts issued devices to history', async () => {
  HTMLDialogElement.prototype.showModal = function () { this.open = true }
  HTMLDialogElement.prototype.close = function () { this.open = false }
  const items = ['Available', 'Issued', 'Damaged'].map((status, id) => ({ id: id + 1, status, deviceCode: 'SN-' + id }))
  vi.spyOn(api, 'request').mockImplementation(async url => url.endsWith('/devices')
    ? { items, pagination: { totalItems: items.length, totalPages: 1 } } : [])
  const stock = { data: [{ id: 1, title: 'DHT11', sku: 'DHT11', total: 3, availableQuantity: 1, damaged: 1, retired: 0 }] }
  render(<MemoryRouter><InventoryManagement typeId={1} stock={stock} /></MemoryRouter>)
  const available = within(await screen.findByRole('row', { name: /SN-0/ }))
  const table = within(screen.getByRole('table'))
  expect(available.getByRole('button', { name: 'Đổi trạng thái' }).querySelector('svg')).toBeTruthy()
  expect(within(table.getByRole('row', { name: /SN-2/ })).getByRole('button', { name: 'Xử lý thiết bị lỗi' })).toBeTruthy()
  const issued = within(table.getByRole('row', { name: /SN-1/ }))
  expect(issued.queryByRole('button', { name: 'Đổi trạng thái' })).toBeNull()
  fireEvent.click(issued.getByRole('button', { name: 'Lịch sử' }))
  expect(await screen.findByRole('dialog', { name: 'Lịch sử thiết bị' })).toBeTruthy()
})

it('displays held and available quantities separately from physical stock', () => {
  const stock = { data: [{ id: 1, title: 'DHT11', sku: 'DHT11', total: 30, heldQuantity: 15,
    availableQuantity: 13, damaged: 2, retired: 0 }] }
  render(<MemoryRouter><InventoryManagement stock={stock} /></MemoryRouter>)
  const table = screen.getByRole('table')
  const columns = within(table).getAllByRole('columnheader').map(column => column.textContent)
  const cells = within(within(table).getByRole('row', { name: /DHT11/ })).getAllByRole('cell')
  expect(cells[columns.indexOf('Tổng số lượng')].textContent).toBe('30')
  expect(cells[columns.indexOf('Đang giữ')].textContent).toBe('15')
  expect(cells[columns.indexOf('Khả dụng')].textContent).toBe('13')
})
