import test from 'node:test'
import assert from 'node:assert/strict'
import { ANALYTICS_DEFAULT_RANGE, compareZoneAnalytics, engineerOverview, selectAnalytics } from '../src/features/monitoring/api/analytics.js'

test('API zone comparison separates units and aligns missing hours without inventing zero readings', () => {
  const workspace = { zones: [{ id: 1, farmId: 1 }, { id: 2, farmId: 1 }, { id: 3, farmId: 2 }] }
  const operations = {
    sensorNodes: [{ id: 1, zoneId: 1 }, { id: 2, zoneId: 2 }, { id: 3, zoneId: 3 }],
    sensorTypes: [{ id: 1, name: 'Nhiệt độ', unit: 'C' }, { id: 2, name: 'Độ ẩm', unit: '%' }],
    sensorChannels: [
      { id: 1, sensorNodeId: 1, sensorTypeId: 1 },
      { id: 2, sensorNodeId: 2, sensorTypeId: 1 },
      { id: 3, sensorNodeId: 1, sensorTypeId: 2 },
      { id: 4, sensorNodeId: 3, sensorTypeId: 1 },
    ],
    readings: [[1, 0, 0], [2, 2, 24], [3, 1, 85], [4, 0, 99]].map(([sensorChannelId, hour, value], id) => ({
      id, sensorChannelId, value, isValid: true,
      measuredAt: `2026-11-01T0${hour}:00:00Z`, receivedAt: '2026-11-01T03:00:00Z',
    })),
  }
  const filters = { farmId: 1, typeId: 1, from: '2026-11-01T07:00', to: '2026-11-01T09:00' }
  const temperature = compareZoneAnalytics(operations, workspace, filters)
  assert.deepEqual(temperature.summaries.map(({ average, count }) => [average, count]), [[0, 1], [24, 1]])
  assert.deepEqual(temperature.series, [
    { at: Date.parse('2026-11-01T00:00:00Z'), zone1: 0, zone2: null },
    { at: Date.parse('2026-11-01T01:00:00Z'), zone1: null, zone2: null },
    { at: Date.parse('2026-11-01T02:00:00Z'), zone1: null, zone2: 24 },
  ])
  const humidity = compareZoneAnalytics(operations, workspace, { ...filters, typeId: 2 })
  assert.deepEqual(humidity.summaries.map(({ average, count }) => [average, count]), [[85, 1], [null, 0]])
})

test('engineer metrics keep farm, zone, type, threshold and channel weighting', () => {
  const workspace = { zones: [{ id: 1, farmId: 1 }, { id: 2, farmId: 1 }, { id: 3, farmId: 2 }] }
  const measuredAt = new Date(Date.now() - 120000).toISOString()
  const operations = {
    sensorTypes: [{ id: 1 }, { id: 2 }, { id: 3 }],
    sensorNodes: [1, 2, 3].map(id => ({ id, zoneId: id, isActive: true, status: 'ONLINE' })),
    sensorChannels: [1, 1, 1, 2, 3].map((sensorNodeId, i) => ({
      id: i + 1, sensorNodeId, sensorTypeId: i === 2 ? 2 : 1, isActive: true, warningMin: 0, warningMax: 50,
    })),
    readings: [[1, 0], [1, 2], [2, 9], [3, 24], [4, 80], [5, 99]].map(([sensorChannelId, value], id) =>
      ({ id, sensorChannelId, value, isValid: true, measuredAt, receivedAt: measuredAt })),
  }
  const { metrics } = engineerOverview(operations, workspace, [], 1, 1)
  for (const metric of metrics) {
    const reference = selectAnalytics(operations, workspace, {
      ...ANALYTICS_DEFAULT_RANGE, farmId: 1, zoneId: 1, typeId: metric.id,
    })
    for (const key of ['rows', 'latest', 'stats', 'threshold', 'channels', 'series']) {
      assert.deepEqual(metric[key], reference[key])
    }
  }
  assert.equal(metrics[0].series.find(bucket => bucket.channels > 0).value, 5)
  assert.deepEqual(metrics.map(metric => metric.contributing), [2, 1, 0])
})
