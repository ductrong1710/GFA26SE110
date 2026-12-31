import { sensorType } from '../../../shared/utils/mapColors.js'
import { validateLatitude, validateLongitude } from '../../../shared/utils/geo.js'

export function hasPosition(point) {
  return validateLatitude(point.latitude) && validateLongitude(point.longitude)
}

export function mapNode(node) {
  const gateway = node.installedGateway
  if (!gateway || !hasPosition(gateway)) return node
  return { ...node, deploymentRole: 'SENSOR_GATEWAY', serialNumber: gateway.serial || node.serialNumber,
    latitude: gateway.latitude, longitude: gateway.longitude }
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

export function operationalView(farm, zones, catalog, sensors, latest) {
  const types = new Map((catalog.sensorTypes ?? []).map(type => [type.id, type]))
  const channels = new Map((catalog.sensorChannels ?? []).map(channel => [channel.id, channel]))
  const devices = []
  const wiring = []
  const addSensor = (sensor, ids) => {
    const latestReadings = ids.map(id => {
      const channel = channels.get(id)
      const type = types.get(channel.sensorTypeId)
      const row = latest.get(id)
      return { id, channelCode: channel.channelCode, name: type?.name || channel.name,
        measurementCode: type?.code, unit: type?.unit, value: row?.value, measuredAt: row?.measuredAt }
    })
    devices.push({ ...sensor, serialId: sensor.id, deploymentRole: 'SENSOR',
      positionConfirmed: hasPosition(sensor), latestReadings, operational: true })
  }
  for (const node of catalog.sensorNodes) {
    const attached = sensors.filter(sensor => sensor.gatewayId === node.id)
    const linked = new Set(attached.flatMap(sensor => sensor.channelIds))
    const other = catalog.sensorChannels.filter(c => c.sensorNodeId === node.id && !linked.has(c.id))
    const gateway = attached.length || sensorType(node) === 'Sensor Gateway' || /^MF01-SG-/i.test(node.deviceCode)
    const device = { ...node, serial: node.serialNumber || node.deviceCode, serialId: node.id,
      connection: !node.isActive ? 'Đã tắt' : node.status === 'ONLINE' ? 'Trực tuyến' : node.status === 'OFFLINE' ? 'Mất kết nối' : 'Chưa xác định' }
    if (!gateway) {
      addSensor(device, other.map(c => c.id))
      continue
    }
    devices.push({ ...device, deploymentRole: 'SENSOR_GATEWAY', positionConfirmed: hasPosition(node) })
    for (const sensor of attached) {
      addSensor(sensor, sensor.channelIds)
      wiring.push({ gatewaySerialId: node.id, sensorSerialId: sensor.id })
    }
    if (other.length) {
      const id = 'unmapped-' + node.id
      addSensor({ id, unlocatedChannels: true, zoneId: node.zoneId, name: 'Kênh đo chưa có vị trí riêng' }, other.map(c => c.id))
      wiring.push({ gatewaySerialId: node.id, sensorSerialId: id })
    }
  }
  return { farmBoundary: farm.boundary, zones, devices, wiring }
}
