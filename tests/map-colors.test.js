import { test } from 'node:test'
import assert from 'node:assert/strict'
import { boundaryStyle, farmColor, sensorColor, statusRing, zoneColor } from '../src/shared/utils/mapColors.js'

test('zone colors follow survey names through filtering, selection and new database IDs', () => {
  const color = zoneColor({ name: 'Zone B', key: 'draft' })
  assert.equal(color, zoneColor({ name: ' zone  B ', id: 97 }))
  assert.equal(boundaryStyle(color, true).color, boundaryStyle(color).color)
  const names = ['Zone A', 'Zone B', 'Zone D', ...Array.from({ length: 100 }, (_, i) => 'Zone ' + (i + 1))]
  assert.equal(new Set([farmColor, ...names.map(zoneColor)]).size, names.length + 1)
})

test('sensor color follows type while the ring encodes operational state', () => {
  const first = { name: 'Cảm biến DHT11', status: 'ONLINE', serial: 'S1' }
  const second = { sku: 'PILOT-DHT11-01', status: 'OFFLINE', serial: 'S2' }
  assert.equal(sensorColor(first), sensorColor(second))
  assert.notEqual(statusRing(first), statusRing(second))
  assert.notEqual(sensorColor(first), sensorColor({ name: 'Độ ẩm đất' }))
  assert.notEqual(sensorColor(first), sensorColor({ deploymentRole: 'SENSOR_GATEWAY' }))
  assert.equal(sensorColor({ typeId: 9, serial: '1' }), sensorColor({ typeId: 9, serial: '2' }))
  assert.notEqual(sensorColor({ typeId: 9 }), sensorColor({ typeId: 10 }))
})
