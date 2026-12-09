import { afterEach, expect, it, vi } from 'vitest'
import { useState } from 'react'
import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import FirmwareDriverField from '../src/features/inventory/components/FirmwareDriverField'
import { api } from '../src/shared/api'

afterEach(() => { cleanup(); vi.restoreAllMocks() })
const driver = { id: 91, driverCode: 'NEW_DRIVER', driverVersion: '2.0.0', boardType: 'TEST_BOARD', firmwareVersion: '3.0.0', displayName: 'New sensor', status: 'ACTIVE' }
const page = (items, totalPages = 1) => ({ items, pagination: { totalPages } })

it('loads all published pages and sends the exact definition ID without hardcoded choices', async () => {
  const get = vi.spyOn(api, 'get').mockResolvedValueOnce(page([], 2)).mockResolvedValueOnce(page([driver], 2))
  const change = vi.fn()
  render(<FirmwareDriverField value={0} onChange={change} />)
  await screen.findByRole('option', { name: /NEW_DRIVER/ })
  fireEvent.change(screen.getByLabelText('Trình điều khiển IoT tương thích'), { target: { value: '91' } })
  expect(change).toHaveBeenCalledWith(91)
  expect(get.mock.calls[1][1].page).toBe(2)
})

it('preserves an existing deprecated selection but disables choosing it for a new SKU', async () => {
  vi.spyOn(api, 'get').mockResolvedValue(page([{ ...driver, status: 'DEPRECATED' }]))
  render(<FirmwareDriverField value={91} current={{ ...driver, status: 'DEPRECATED' }} onChange={vi.fn()} />)
  expect((await screen.findByRole('option', { name: /NEW_DRIVER/ })).disabled).toBe(false)
  expect(screen.getByLabelText('Trình điều khiển IoT tương thích').value).toBe('91')
  cleanup()
  render(<FirmwareDriverField value={0} onChange={vi.fn()} />)
  expect((await screen.findByRole('option', { name: /NEW_DRIVER/ })).disabled).toBe(true)
})

it('shows loading, error and retry without changing the chosen binding', async () => {
  const change = vi.fn()
  vi.spyOn(api, 'get').mockRejectedValueOnce(new Error('Offline')).mockResolvedValueOnce(page([driver]))
  render(<FirmwareDriverField value={91} current={driver} onChange={change} />)
  expect(screen.getByLabelText('Trình điều khiển IoT tương thích').disabled).toBe(true)
  await screen.findByRole('alert')
  expect(screen.getByLabelText('Trình điều khiển IoT tương thích').value).toBe('91')
  fireEvent.click(screen.getByRole('button', { name: 'Tải lại catalog trình điều khiển' }))
  await screen.findByText(/ID 91/)
  expect(change).not.toHaveBeenCalled()
})

it('permits unconfigured stock and explains incompatible roles without remapping', async () => {
  vi.spyOn(api, 'get').mockResolvedValue(page([]))
  const change = vi.fn()
  render(<FirmwareDriverField value={91} current={driver} compatible={false} onChange={change} />)
  await screen.findByText(/Chưa có trình điều khiển được phát hành/)
  expect(screen.getByLabelText('Trình điều khiển IoT tương thích').disabled).toBe(true)
  expect(screen.getByText(/Chỉ chọn trình điều khiển phần mềm nhúng cho loại cảm biến/)).toBeTruthy()
  fireEvent.click(screen.getByRole('button', { name: 'Bỏ liên kết trình điều khiển phần mềm nhúng' }))
  expect(change).toHaveBeenCalledWith(0)
})

it('retains a newly selected driver when refreshing the catalog fails', async () => {
  vi.spyOn(api, 'get').mockResolvedValueOnce(page([driver])).mockRejectedValueOnce(new Error('Offline'))
  function Form() {
    const [value, setValue] = useState(0)
    return <FirmwareDriverField value={value} onChange={setValue} />
  }
  render(<Form />)
  await screen.findByRole('option', { name: /NEW_DRIVER/ })
  fireEvent.change(screen.getByLabelText('Trình điều khiển IoT tương thích'), { target: { value: '91' } })
  fireEvent.click(screen.getByRole('button', { name: 'Tải lại catalog trình điều khiển' }))
  await screen.findByRole('alert')
  expect(screen.getByLabelText('Trình điều khiển IoT tương thích').value).toBe('91')
  expect(screen.getByRole('option', { name: /NEW_DRIVER/ }).selected).toBe(true)
})
