import test from 'node:test'
import assert from 'node:assert/strict'
import { installedSensors, mapNode, operationalView } from '../src/features/farms/utils/sensorPositions.js'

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

test('operational cards keep each sensor and its live channels separate from acceptance samples', () => {
  const gateways = [{ ...nodes[0], name: 'Sensor Gateway', isActive: true, status: 'OFFLINE' }]
  const channels = [channel, { ...channel, id: 12, installedSensor: { ...installedSensor, setupId: 26 } },
    { id: 13, sensorNodeId: 1 }]
  const catalog = { sensorNodes: gateways, sensorTypes: [], sensorChannels: channels }
  const view = operationalView({}, [], catalog, installedSensors(gateways, channels), new Map([[12, { value: 0 }]]))
  const [gateway, first, second, missing] = view.devices
  assert.equal(gateway.deploymentRole, 'SENSOR_GATEWAY')
  assert.equal(first.latestReadings[0].value, undefined)
  assert.equal(second.latestReadings[0].value, 0)
  assert.equal(second.latestReadings[0].id, 12)
  assert.equal(missing.positionConfirmed, false)
  assert.equal(missing.unlocatedChannels, true)
  assert.equal(view.wiring[1].sensorSerialId, second.serialId)
  assert.equal(view.wiring[1].gatewaySerialId, gateway.serialId)
})

test('a gateway uses its installed location even when the logical node sits on a probe', () => {
  const node = { ...nodes[0], latitude: installedSensor.latitude, longitude: installedSensor.longitude,
    installedGateway: { setupId: 32, serial: 'GW-1', latitude: 10.003, longitude: 106.004 } }
  const mapped = mapNode(node)
  const catalog = { sensorNodes: [mapped], sensorTypes: [], sensorChannels: [channel] }
  const sensors = installedSensors([mapped], [channel])
  const { devices } = operationalView({}, [], catalog, sensors, new Map())
  assert.deepEqual(devices.map(d => [d.latitude, d.longitude]), [[10.003, 106.004], [10.001, 106.002]])
  assert.equal(devices[0].serial, 'GW-1')
  assert.equal(node.latitude, installedSensor.latitude)
  assert.equal(mapNode(nodes[0]), nodes[0])
})
