import { validateLatitude, validateLongitude } from '../../../shared/utils/geo.js'

export function hasPosition(point) {
  return validateLatitude(point.latitude) && validateLongitude(point.longitude)
}

export function installedSensors(nodes, channels = []) {
  const byNode = new Map(nodes.map(node => [node.id, node]))
  const sensors = new Map()
  for (const channel of channels) {
    const node = byNode.get(channel.sensorNodeId)
    const sensor = channel.installedSensor
    if (!node || !sensor?.setupId || !hasPosition(sensor)) continue
    const id = 'sensor-' + sensor.setupId
    if (!sensors.has(id)) sensors.set(id, {
      ...sensor, id, zoneId: node.zoneId, gatewayId: node.id, gatewayCode: node.deviceCode,
      deploymentRole: 'SENSOR', channelIds: [],
    })
    const point = sensors.get(id)
    if (point.gatewayId === node.id) point.channelIds.push(channel.id)
  }
  return [...sensors.values()]
}
