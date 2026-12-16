// A zone's local key and database ID may change when a survey becomes a rental.
export const farmColor = '#bd701d'
const zones = ['#2264a8', '#984c91', '#14776f', '#b34350', '#5455a1', '#63822d', '#a84e25', '#237b98']

function normalized(value) {
  return String(value ?? '').trim().normalize('NFC').toLowerCase().replace(/\s+/g, ' ')
}

function derivedColor(key) {
  let hash = 2166136261
  for (const char of key) hash = Math.imul(hash ^ char.codePointAt(0), 16777619) >>> 0
  return `hsl(${(hash % 36000) / 100}, ${48 + hash % 19}%, ${37 + (hash >>> 8) % 10}%)`
}

export function zoneColor(zone) {
  const key = normalized(zone?.name || zone?.key || zone?.id || zone).split(' — ')[0]
  const suffix = key.match(/^(?:zone|khu vực|khu)[\s_-]*([a-z])$/)?.[1]
  const index = suffix && suffix.charCodeAt(0) - 97
  if (zones[index]) return zones[index]
  const number = key.match(/^(?:zone|khu vực|khu)[\s_-]*(\d+)$/)?.[1]
  if (number) return `hsl(${(Number(number) * 137.508 + 70) % 360}, 57%, 40%)`
  return derivedColor('zone:' + key)
}

export function sensorType(node) {
  const identity = normalized(node.model || node.driverCode || node.sku || node.sensorType?.code || node.sensorType?.name)
  const name = normalized(node.name)
  const description = identity + ' ' + name
  if (node.deploymentRole === 'SENSOR_GATEWAY' || node.role === 'SENSOR_GATEWAY' || /sensor[-_ ](?:gw|gateway)|gateway cảm biến/.test(description)) return 'Sensor Gateway'
  const model = description.match(/dht[ -]?(11|22)/)
  if (model) return 'DHT' + model[1]
  if (/soil[-_ ]moisture|độ ẩm đất/.test(description)) return 'Độ ẩm đất'
  return identity || (node.typeId != null ? 'Loại ' + node.typeId : '') ||
    (node.sensorTypeId != null ? 'Loại ' + node.sensorTypeId : '') ||
    (name && name !== normalized(node.deviceCode) ? name.replace(/\s+#?\d+$/, '') : 'Chưa rõ loại')
}

export function sensorColor(node) {
  const type = sensorType(node)
  switch (type) {
    case 'Sensor Gateway': return '#d89716'
    case 'DHT11': return '#bd3e63'
    case 'DHT22': return '#883d99'
    case 'Độ ẩm đất': return '#00776d'
    case 'Chưa rõ loại': return '#58697c'
    default: return derivedColor('sensor:' + type)
  }
}

export function statusRing(node) {
  return node.isActive === false ? '#68756f' : node.status === 'OFFLINE' ? '#b42318' :
    node.status === 'ONLINE' ? '#177047' : '#fff'
}

export function boundaryStyle(color, selected = false) {
  return { color, weight: selected ? 6 : 4, fillColor: color, fillOpacity: selected ? 0.17 : 0.07,
    className: 'farm-map-outline' }
}
