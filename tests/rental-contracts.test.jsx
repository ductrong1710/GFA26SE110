import { afterEach, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render as renderComponent, screen } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import RentalContractsPage from '../src/features/rentals/pages/RentalContractsPage'
import { api } from '../src/shared/api'
import { PERMISSIONS as P } from '../src/app/config/permissions'

const auth = vi.hoisted(() => ({ admin: true }))
vi.mock('../src/app/providers/AuthContext', () => ({ useAuth: () => ({ can: permission => auth.admin && permission === P.RENTALS_MANAGE }) }))
afterEach(() => { cleanup(); vi.restoreAllMocks(); auth.admin = true })
function render(component) { return renderComponent(<MemoryRouter>{component}</MemoryRouter>) }
const row = { id: 6, installationJobId: 3, farmId: 8, ownerId: 9, revision: 2, status: 'ACTIVE', startAt: '2026-01-01T00:00:00Z', endAt: '2030-01-01T00:00:00Z',
  devices: [{ id: 1, sensorNodeId: 2, code: 'SN-42', name: 'North sensor', installationLocation: 'Canal edge', returnedAt: null }],
  history: [{ id: 1, action: 'ACTIVATED', userId: 1, note: 'Agreement confirmed', createdAt: '2026-01-01T00:00:00Z' }] }
function mockRental(detail = row) {
  return vi.spyOn(api, 'request').mockImplementation(async (path, options = {}) => {
    if (path === '/api/electronic-rentals') return []
    if (options.method === 'POST') return { ...detail, revision: detail.revision + 1, status: path.endsWith('/end') ? 'ENDED' : 'ACTIVE' }
    return path.endsWith('/6') ? detail : { items: [detail], pagination: { totalItems: 1 } }
  })
}
it('shows owner rental and device history without administrative actions', async () => {
  auth.admin = false; mockRental()
  render(<RentalContractsPage />)
  fireEvent.click(await screen.findByRole('button', { name: 'Mở hợp đồng #6' }))
  await screen.findByText('Canal edge')
  expect(screen.getByText('Agreement confirmed')).toBeTruthy()
  expect(screen.queryByLabelText('Thao tác với hợp đồng')).toBeNull()
})
it('activates a draft explicitly using its current revision', async () => {
  const request = mockRental({ ...row, status: 'DRAFT' })
  render(<RentalContractsPage />)
  fireEvent.click(await screen.findByRole('button', { name: 'Mở hợp đồng #6' }))
  expect((await screen.findByLabelText('Thao tác với hợp đồng')).value).toBe('activate')
  expect(screen.queryByLabelText('Ngày kết thúc thuê mới')).toBeNull()
  fireEvent.change(screen.getByLabelText('Ghi chú quyết định'), { target: { value: 'Agreed period has begun' } })
  fireEvent.click(screen.getByRole('button', { name: 'Lưu thao tác với hợp đồng' }))
  expect(await screen.findByText('Đã cập nhật hợp đồng thuê.')).toBeTruthy()
  expect(request).toHaveBeenCalledWith('/api/rental-contracts/6/activate', { method: 'POST', toastMessage: 'Đã kích hoạt hợp đồng thuê.', body: { expectedRevision: 2, note: 'Agreed period has begun' } })
  expect(screen.getByLabelText('Thao tác với hợp đồng').value).toBe('extend')
})
it('requires explicit physical return confirmation before ending the current revision', async () => {
  const request = mockRental()
  render(<RentalContractsPage />)
  fireEvent.click(await screen.findByRole('button', { name: 'Mở hợp đồng #6' }))
  fireEvent.change(await screen.findByLabelText('Thao tác với hợp đồng'), { target: { value: 'end' } })
  fireEvent.change(screen.getByLabelText('Ghi chú quyết định'), { target: { value: 'All equipment retrieved' } })
  fireEvent.click(screen.getByRole('button', { name: 'Lưu thao tác với hợp đồng' }))
  expect(request.mock.calls.filter(([, options]) => options?.method === 'POST')).toHaveLength(0)
  fireEvent.click(screen.getByLabelText('Đã nhận lại toàn bộ thiết bị đã gán'))
  fireEvent.click(screen.getByRole('button', { name: 'Lưu thao tác với hợp đồng' }))
  expect(await screen.findByText('Đã cập nhật hợp đồng thuê.')).toBeTruthy()
  expect(request).toHaveBeenCalledWith('/api/rental-contracts/6/end', { method: 'POST', body: { expectedRevision: 2, note: 'All equipment retrieved', devicesReturned: true } })
})
it('records the agreed start in Vietnam time with the current draft revision', async () => {
  const request = mockRental({ ...row, status: 'DRAFT' })
  render(<RentalContractsPage />)
  fireEvent.click(await screen.findByRole('button', { name: 'Mở hợp đồng #6' }))
  fireEvent.change(await screen.findByLabelText('Thao tác với hợp đồng'), { target: { value: 'confirm-start' } })
  fireEvent.change(screen.getByLabelText('Ngày bắt đầu thuê đã thống nhất'), { target: { value: '2027-02-01T00:00' } })
  fireEvent.change(screen.getByLabelText('Ghi chú quyết định'), { target: { value: 'Start agreed with owner' } })
  fireEvent.click(screen.getByRole('button', { name: 'Lưu thao tác với hợp đồng' }))
  expect(await screen.findByText('Đã cập nhật hợp đồng thuê.')).toBeTruthy()
  expect(request).toHaveBeenCalledWith('/api/rental-contracts/6/confirm-start', { method: 'POST',
    body: { expectedRevision: 2, startAt: '2027-01-31T17:00:00.000Z', note: 'Start agreed with owner' } })
})
it('preserves an extension agreement when a concurrent change rejects it', async () => {
  const request = mockRental()
  request.mockImplementation(async (path, options = {}) => {
    if (path === '/api/electronic-rentals') return []
    if (options.method === 'POST') throw new Error('Contract changed. Reload the latest revision.')
    return path.endsWith('/6') ? row : { items: [row], pagination: { totalItems: 1 } }
  })
  render(<RentalContractsPage />)
  fireEvent.click(await screen.findByRole('button', { name: 'Mở hợp đồng #6' }))
  fireEvent.change(await screen.findByLabelText('Ngày kết thúc thuê mới'), { target: { value: '2031-01-15T09:00' } })
  fireEvent.change(screen.getByLabelText('Ghi chú quyết định'), { target: { value: 'Extension confirmed outside system' } })
  fireEvent.click(screen.getByRole('button', { name: 'Lưu thao tác với hợp đồng' }))
  expect(await screen.findByRole('alert')).toHaveProperty('textContent', expect.stringContaining('Contract changed'))
  expect(screen.getByLabelText('Ghi chú quyết định').value).toBe('Extension confirmed outside system')
  expect(request).toHaveBeenCalledWith('/api/rental-contracts/6/extend', { method: 'POST', body: { expectedRevision: 2,
    note: 'Extension confirmed outside system', endAt: '2031-01-15T02:00:00.000Z' } })
})
