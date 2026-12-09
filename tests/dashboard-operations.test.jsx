import { afterEach, expect, test } from 'vitest'
import { cleanup, render, screen } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import DashboardOperations from '../src/features/dashboard/components/DashboardOperations'
import AdminHistory from '../src/shared/components/AdminHistory'

afterEach(cleanup)

test('admin history distinguishes days and outcomes and exposes recorded counts', () => {
  render(<AdminHistory history={[
    { date: '2026-11-01', category: 'MISSION_COMPLETED', count: 2 },
    { date: '2026-11-02', category: 'MISSION_FAILED', count: 1 },
  ]} />)
  expect(screen.getByRole('meter', { name: '2026-11-01 · Nhiệm vụ bay · Đã hoàn thành' }).getAttribute('value')).toBe('2')
  expect(screen.getByRole('meter', { name: '2026-11-02 · Nhiệm vụ bay · Thất bại' }).getAttribute('value')).toBe('1')
  expect(screen.getByText('Không ghi nhận cảnh báo trong khoảng thời gian này.')).toBeTruthy()
})

test('operational dashboard renders persisted counts and cultivation without inventing outcomes', () => {
  render(<MemoryRouter><DashboardOperations data={{ openInstallations: 2, openMaintenance: 0, openRepairs: 3,
    activeRentals: 1, expiringRentals: 1, expiredRentals: 0, warningDays: 7, activeSeasons: 1,
    recentCultivation: [{ id: 4, seasonName: 'Spring rice', date: '2026-11-01', type: 'WATERING', description: 'Watered north field' }] }} /></MemoryRouter>)
  expect(screen.getByText('2 công việc lắp đặt')).toBeTruthy()
  expect(screen.getByText('3 công việc sửa chữa')).toBeTruthy()
  expect(screen.getByText('1 hợp đồng sắp hết hạn trong 7 ngày')).toBeTruthy()
  expect(screen.getByText('Watered north field')).toBeTruthy()
  expect(screen.getByRole('link', { name: 'Xem và so sánh mùa vụ' }).getAttribute('href')).toBe('/app/crop-seasons')
})

test('missing summary is unavailable rather than zero', () => {
  render(<MemoryRouter><DashboardOperations /></MemoryRouter>)
  expect(screen.getByText('Chưa có tổng hợp vận hành.')).toBeTruthy()
  expect(screen.queryByText('0 hợp đồng đang hiệu lực')).toBeNull()
})
