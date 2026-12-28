import { afterEach, expect, test, vi } from 'vitest'
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import RentalDepositPolicy from '../src/features/rentals/components/RentalDepositPolicy'
import { api } from '../src/shared/api'

const { reload } = vi.hoisted(() => ({ reload: vi.fn() }))
vi.mock('../src/shared/hooks/useApiQuery', () => ({ useApiQuery: () => ({ data: [
  { id: 2, versionCode: 'DEPOSIT-2', rateBps: 3000, effectiveAt: '2026-11-30T00:00:00Z', updatedByName: 'Admin', changeReason: 'Test' },
  { id: 1, versionCode: 'DEPOSIT-1', rateBps: 2500, effectiveAt: '2026-11-29T00:00:00Z', updatedByName: null, changeReason: 'Seed' },
], loading: false, error: null, reload }) }))
vi.mock('../src/shared/api', () => ({ api: { request: vi.fn() } }))

afterEach(() => { cleanup(); vi.clearAllMocks() })

test('previews deposit from current rate, saves the policy and opens version details', async () => {
  HTMLDialogElement.prototype.showModal = function () { this.setAttribute('open', '') }
  HTMLDialogElement.prototype.close = function () { this.removeAttribute('open') }
  api.request.mockResolvedValue({ id: 3 })
  render(<RentalDepositPolicy />)
  fireEvent.click(screen.getByRole('button', { name: 'Chỉnh sửa tỷ lệ đặt cọc' }))
  expect(screen.getByText('49.500 đ')).toBeTruthy()
  fireEvent.change(screen.getByLabelText('Tỷ lệ đặt cọc (%)'), { target: { value: '40' } })
  expect(screen.getByText('66.000 đ')).toBeTruthy()
  expect(screen.getByText('99.000 đ')).toBeTruthy()
  expect(screen.queryByText(/CropFlex/)).toBeNull()
  fireEvent.change(screen.getByLabelText('Lý do thay đổi *'), { target: { value: 'Điều chỉnh' } })
  fireEvent.click(screen.getByRole('button', { name: 'Lưu cấu hình' }))
  await waitFor(() => expect(api.request).toHaveBeenCalledWith('/api/admin/rental-deposit-policies/current', expect.objectContaining({
    method: 'PUT', body: { expectedVersion: 2, rateBps: 4000, changeReason: 'Điều chỉnh' },
  })))
  fireEvent.click(screen.getAllByRole('button', { name: 'Chi tiết', exact: true })[0])
  expect(screen.getAllByText('DEPOSIT-2').length).toBeGreaterThan(1)
})
