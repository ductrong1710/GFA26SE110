import assert from 'node:assert/strict'
import test from 'node:test'
import { getAdminDashboard, getFarmOwnerDashboard } from '../src/features/dashboard/api/dashboard.js'

test('owner trend retains the hour without samples between two measurements', () => {
  const hour = 3600000
  const endHour = Math.floor(Date.now() / hour) * hour
  const readings = [0, 24].map((value, index) => {
    const measuredAt = new Date(endHour - (3 - index * 2) * hour).toISOString()
    return { id: index + 1, sensorChannelId: 1, value, measuredAt, receivedAt: measuredAt, isValid: true }
  })
  const dashboard = getFarmOwnerDashboard(1, { farms: [{ id: 1 }], zones: [{ id: 1, farmId: 1 }] }, [],
    [{ id: 1, zoneId: 1, status: 'ONLINE', isActive: true }], { sensorTypes: [{ id: 1 }], readings,
      sensorChannels: [{ id: 1, sensorNodeId: 1, sensorTypeId: 1, isActive: true }] })
  assert.deepEqual(dashboard.environment[0].series.slice(-4).map(point => point.value), [0, null, 24, null])
})

test('admin counts stay partitioned by farm including empty farms and disabled nodes', () => {
  const { farms } = getAdminDashboard({
    farms: [{ id: 1 }, { id: 2 }, { id: 3 }],
    zones: [{ id: 3, farmId: 1 }, { id: 4, farmId: 2 }],
  }, {}, { gateways: [], uavs: [], sensorNodes: [
    { zoneId: 3, isActive: true, status: 'ONLINE' }, { zoneId: 4, isActive: false, status: 'ONLINE' },
    { zoneId: 5, isActive: true, status: 'ONLINE' },
  ] })
  assert.deepEqual(farms.map(f => [f.zoneCount, f.sensorCount, f.onlineCount]), [[1, 1, 1], [1, 1, 0], [0, 0, 0]])
})

test('owner snapshot keeps the first receipt and the first measurement at equal timestamps', () => {
  const now = new Date(Date.now() - 60000).toISOString()
  const future = new Date(Date.now() + 60000).toISOString()
  const dashboard = getFarmOwnerDashboard(1, { farms: [{ id: 1 }], zones: [{ id: 1, farmId: 1 }] }, [],
    [{ id: 1, zoneId: 1, status: 'ONLINE', isActive: true }], {
      sensorTypes: [{ id: 1 }], sensorChannels: [{ id: 1, sensorNodeId: 1, sensorTypeId: 1, isActive: true }],
      readings: [0, 14, 15, 16].map((value, id) => ({
        id, value, sensorChannelId: id === 3 ? 2 : 1, measuredAt: id === 2 ? future : now,
        isValid: true, receivedAt: id === 0 ? null : now,
      })),
      syncReceipts: [{ readingId: 0, receivedAt: now }, { readingId: 0, receivedAt: future }],
    })
  assert.equal(dashboard.latestSyncAt, now)
  assert.equal(dashboard.environment[0].value, 0)
})
