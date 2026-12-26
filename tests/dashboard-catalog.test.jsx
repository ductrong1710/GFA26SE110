import { expect, test, vi } from 'vitest'
import { loadAnalytics } from '../src/features/monitoring/hooks/useAnalytics'
import { useDashboard } from '../src/features/dashboard/hooks/useDashboard'
import { api } from '../src/shared/api'

vi.mock('../src/app/providers/AuthContext', () => ({ useAuth: () => ({ user: { id: 5 }, activeRole: 'FarmOwner' }) }))
vi.mock('../src/shared/hooks/useApiQuery', () => ({ useApiQuery: (_key, load) => load() }))
vi.mock('../src/shared/api/index', () => ({ api: { get: vi.fn() } }))

test('dashboard avoids unused thresholds while monitoring still loads every threshold', async () => {
  const channels = [{ id: 1 }, { id: 2 }]
  api.get.mockImplementation(async path => {
    if (path.endsWith('/threshold')) return { isEnabled: true, minValue: 0, maxValue: 42, dataTimeoutMinutes: 15 }
    const items = path === '/api/sensor-nodes' ? [{ id: 4 }] : path.endsWith('/channels') ? channels : []
    return { items, pagination: { totalPages: 1 } }
  })
  const thresholds = () => api.get.mock.calls.filter(([url]) => url.endsWith('/threshold'))
  const { operations } = await useDashboard(1)
  expect(operations.sensorChannels).toEqual(channels)
  expect(thresholds()).toHaveLength(0)
  const data = await loadAnalytics(1, operations.range)
  expect(thresholds()).toHaveLength(2)
  expect(data.sensorChannels[0]).toMatchObject({ warningMin: 0, warningMax: 42, dataTimeoutMinutes: 15 })
})
