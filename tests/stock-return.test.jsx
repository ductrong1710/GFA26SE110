import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import { afterEach, expect, it, vi } from 'vitest'
import { StockReturnDialog } from '../src/features/installations/components/StockReturnDialog'

afterEach(() => { cleanup(); vi.restoreAllMocks() })

it('bulk checks only eligible unmarked returns, preserving damage, missing and retained stock', () => {
  HTMLDialogElement.prototype.showModal = function () { this.open = true }
  HTMLDialogElement.prototype.close = vi.fn()
  const save = vi.fn()
  const rows = ['good', 'good', 'good', 'damaged', 'missing'].map((condition, index) => ({
    serialId: index + 1, name: 'Sensor ' + index, serial: 'SN-' + index, condition,
  }))
  render(<StockReturnDialog job={{ id: 42 }} retained={1} rows={rows} save={save} close={vi.fn()} />)
  const confirm = screen.getByRole('button', { name: 'Xác nhận về và hoàn trả' })
  expect(confirm.disabled).toBe(true)
  const select = (index, value) => fireEvent.click(screen.getAllByRole('radiogroup')[index].querySelector('input[value="' + value + '"]'))
  select(2, 'damaged')
  select(3, 'damaged')
  fireEvent.click(screen.getByRole('button', { name: /Đánh dấu 2 thiết bị còn tốt/ }))
  expect(screen.getAllByRole('radiogroup').map(x => x.querySelector(':checked')?.value)).toEqual(['good', 'good', 'damaged', 'damaged', undefined])
  select(4, 'missing')
  expect(confirm.disabled).toBe(true)
  fireEvent.change(screen.getByLabelText('Nguyên nhân hỏng'), { target: { value: 'Hỏng đầu nối' } })
  expect(save).not.toHaveBeenCalled()
  fireEvent.click(confirm)
  expect(save).toHaveBeenCalledWith([
    { serialId: 1, condition: 'good' }, { serialId: 2, condition: 'good' },
    { serialId: 3, condition: 'damaged', reason: 'Hỏng đầu nối' },
    { serialId: 4, condition: 'damaged' }, { serialId: 5, condition: 'missing' },
  ])
})
