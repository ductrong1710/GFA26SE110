import test from 'node:test'
import assert from 'node:assert/strict'
import { installedSensors } from '../src/features/farms/utils/sensorPositions.js'

const nodes = [{ id: 1, zoneId: 5, latitude: 10, longitude: 106 }]
const installedSensor = { setupId: 25, latitude: 10.001, longitude: 106.002 }
const channel = { id: 11, sensorNodeId: 1, installedSensor }

test('one physical point per setup uses its own location and all its channels', () => {
  const points = installedSensors(nodes, [channel, { ...channel, id: 12 },
    { ...channel, id: 13, installedSensor: { ...installedSensor, setupId: 26 } }])
  assert.equal(points.length, 2)
  assert.equal(points[0].latitude, installedSensor.latitude)
  assert.equal(points[0].longitude, installedSensor.longitude)
  assert.equal(points[0].zoneId, 5)
  assert.deepEqual(points[0].channelIds, [11, 12])
  assert.deepEqual(points[1].channelIds, [13])
})

test('missing, out-of-scope or invalid positions never fall back to gateway coordinates', () => {
  assert.deepEqual(installedSensors(nodes, [
    { ...channel, installedSensor: null }, { ...channel, sensorNodeId: 2 },
    { ...channel, installedSensor: { ...installedSensor, latitude: null } },
    { ...channel, installedSensor: { ...installedSensor, longitude: 190 } },
  ]), [])
})
