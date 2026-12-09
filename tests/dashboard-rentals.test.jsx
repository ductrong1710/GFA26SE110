import { expect, test, vi } from 'vitest'
import { useDashboard } from '../src/features/dashboard/hooks/useDashboard'

vi.mock('../src/app/providers/AuthContext', () => ({ useAuth: () => ({ user: { id: 1 }, activeRole: 'FarmOwner' }) }))
vi.mock('../src/shared/hooks/useApiQuery', () => ({ useApiQuery: (_key, load) => load() }))
vi.mock('../src/shared/api/index', () => ({ api: { get: async () => ({}) } }))
vi.mock('../src/features/monitoring/hooks/useAnalytics', () => ({ loadAnalytics: async () => ({ sensorNodes: [] }) }))
vi.mock('../src/shared/api/resources', () => ({ listAll: async path =>
  ['/api/uavs', '/api/gateways'].includes(path)
    ? [{ id: 1, rental: { farmId: 10 } }, { id: 2, rental: { farmId: 20 } }, { id: 3 }]
    : [] }))

test('farm dashboard shows only equipment assigned to the selected farm', async () => {
  const { operations } = await useDashboard('10')
  expect(operations.uavs.map(x => x.id)).toEqual([1])
  expect(operations.gateways.map(x => x.id)).toEqual([1])
})

test('unfiltered administrator dashboard retains the complete equipment catalog', async () => {
  const { operations } = await useDashboard(null, true)
  expect(operations.uavs.map(x => x.id)).toEqual([1, 2, 3])
  expect(operations.gateways.map(x => x.id)).toEqual([1, 2, 3])
})
