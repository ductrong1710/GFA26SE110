import { afterEach, expect, it, vi } from 'vitest'
import { cleanup, render, screen } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import InstallationJobsPage from '../src/features/installations/pages/InstallationJobsPage'
import { ROLES } from '../src/app/config/roles'
import { api } from '../src/shared/api'

const auth = vi.hoisted(() => ({ activeRole: null }))
vi.mock('../src/app/providers/AuthContext', () => ({ useAuth: () => ({ ...auth, can: () => true }) }))
afterEach(() => { cleanup(); vi.restoreAllMocks() })

function setup(role) {
  auth.activeRole = role
  const job = { id: 17, customerName: 'Owner', farmName: 'Orchard', status: 'WAITING_SUPPLEMENT',
    supplementStatus: 'waitingStock', scheduledAt: '2090-01-12T03:00:00Z' }
  const request = vi.spyOn(api, 'request').mockImplementation(async path => path === '/api/installation-jobs'
    ? { items: [job], pagination: { totalItems: 1, totalPages: 1, pageSize: 20 } }
    : { items: [], needsActionCount: 0 })
  render(<MemoryRouter><InstallationJobsPage /></MemoryRouter>)
  return request
}

it('keeps the owner list free of internal schedule controls and old supplement dates', async () => {
  const request = setup(ROLES.FARM_OWNER)
  await screen.findByText('Orchard')
  expect(screen.getAllByText('Đang sắp xếp lịch mới')).toHaveLength(2)
  expect(screen.queryByRole('group', { name: 'Lọc lịch công tác' })).toBeNull()
  expect(screen.queryByRole('columnheader', { name: 'Tình trạng lịch' })).toBeNull()
  expect(screen.queryByRole('link', { name: 'Lịch công tác' })).toBeNull()
  expect(request.mock.calls.every(([path]) => path === '/api/installation-jobs')).toBe(true)
})

it('retains the technician calendar, internal schedule filters and stock status', async () => {
  setup(ROLES.TECHNICIAN)
  await screen.findByText('Orchard')
  expect(screen.getByText('Chờ bổ sung thiết bị')).toBeTruthy()
  expect(screen.getByText('Đang sắp xếp lịch mới')).toBeTruthy()
  expect(screen.getByRole('group', { name: 'Lọc lịch công tác' })).toBeTruthy()
  expect(screen.getByRole('link', { name: 'Lịch công tác' }).getAttribute('href')).toBe('/app/technician-calendar')
})
