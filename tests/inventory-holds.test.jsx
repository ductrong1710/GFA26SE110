import { afterEach, expect, it } from 'vitest'
import { cleanup, render, screen, within } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import InventoryManagement from '../src/features/inventory/components/InventoryManagement'

afterEach(cleanup)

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