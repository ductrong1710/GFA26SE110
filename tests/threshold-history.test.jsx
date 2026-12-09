import { afterEach, expect, test, vi } from 'vitest'
import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import SensorConfiguration from '../src/features/sensors/components/SensorConfiguration'
import { api } from '../src/shared/api'

vi.mock('../src/app/providers/AuthContext', () => ({ useAuth: () => ({ can: () => true }) }))
vi.mock('../src/shared/api', () => ({ api: { request: vi.fn(), get: vi.fn(), put: vi.fn() } }))
afterEach(() => { cleanup(); vi.resetAllMocks() })

test('saving a threshold preserves zero bounds and uses threshold-specific feedback', async () => {
  api.get.mockResolvedValue({ minValue: 0, maxValue: 35, isEnabled: true })
  api.request.mockResolvedValue({})
  const reload = vi.fn()
  render(<SensorConfiguration node={{ channels: [{ id: 17, channelCode: 'temperature', type: { name: 'Nhiệt độ' } }] }} types={[]} reload={reload} />)
  fireEvent.click(screen.getByRole('button', { name: 'Cấu hình ngưỡng' }))
  fireEvent.change(await screen.findByLabelText('Cao nhất'), { target: { value: '40' } })
  fireEvent.click(screen.getByRole('button', { name: 'Lưu cấu hình' }))
  await screen.findByText('Đã lưu cấu hình.')
  expect(api.request).toHaveBeenCalledWith('/api/sensor-channels/17/threshold', { method: 'PUT', toastMessage: 'Đã cập nhật ngưỡng cảnh báo.',
    body: { minValue: 0, maxValue: 40, dataTimeoutMinutes: null, lowBatteryPercent: null, isEnabled: true } })
  expect(reload).toHaveBeenCalledOnce()
})

test('administrator opens threshold history for the selected channel and can inspect earlier revisions', async () => {
  api.request.mockImplementation(async (_path, { query }) => ({ pagination: { totalPages: 2 }, items: [{
    id: query.page, changedAt: '2026-11-01T10:00:00Z', changedByUserId: query.page === 1 ? 42 : null,
    minValue: 0, maxValue: 35, isEnabled: false,
  }] }))
  render(<SensorConfiguration node={{ channels: [{ id: 17, channelCode: 'temperature', type: { name: 'Nhiệt độ' } }] }} types={[]} reload={() => {}} />)
  fireEvent.click(screen.getByRole('button', { name: /(?:Lịch sử ngưỡng)/i }))
  expect(await screen.findByText('Người dùng #42')).toBeTruthy()
  expect(screen.getByText('0')).toBeTruthy()
  fireEvent.click(screen.getByRole('button', { name: 'Thay đổi cũ hơn' }))
  expect(await screen.findByText('Cấu hình cũ')).toBeTruthy()
  expect(api.request).toHaveBeenCalledWith('/api/sensor-channels/17/threshold/history', expect.objectContaining({ query: { page: 2 } }))
})
