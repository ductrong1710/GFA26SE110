const localTime = (at, length = 16) => new Date(at + 7 * 3600000).toISOString().slice(0, length)
export function recentAnalyticsRange(now = Date.now(), includeSeconds = false) {
  return { from: localTime(now - 12 * 3600000), to: localTime(now, includeSeconds ? 19 : 16) }
}
export const ANALYTICS_DEFAULT_RANGE = recentAnalyticsRange()

export const parseAnalyticsTime = (value) => /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}(:\d{2})?$/.test(value) ? Date.parse(`${value}+07:00`) : NaN
export function validateAnalyticsRange({ from, to }) {
  const start = parseAnalyticsTime(from), end = parseAnalyticsTime(to)
  if (!Number.isFinite(start) || !Number.isFinite(end)) return 'Chọn thời gian bắt đầu và kết thúc hợp lệ theo giờ Việt Nam.'
  if (start > end) return 'Thời gian bắt đầu phải trước hoặc bằng thời gian kết thúc.'
  if (end - start > 31 * 86400000) return 'Chọn khoảng thời gian tối đa 31 ngày.'
  return ''
}
export const formatMetric = (value, type) => value === null || value === undefined ? 'Không có dữ liệu' : Number(value).toLocaleString('vi-VN', { maximumFractionDigits: type?.precision ?? 1 })
const average = (values) => values.length ? values.reduce((sum, value) => sum + value, 0) / values.length : null

export function readingThreshold(value, channel) {
  if (channel.warningMin == null && channel.warningMax == null) return { status: 'INFO', label: 'Chưa cấu hình' }
  if (channel.warningMin != null && value < channel.warningMin) return { status: 'WARNING', label: 'Dưới ngưỡng' }
  if (channel.warningMax != null && value > channel.warningMax) return { status: 'WARNING', label: 'Vượt ngưỡng' }
  return { status: 'SUCCESS', label: 'Trong ngưỡng đã cấu hình' }
}

export function analyticsReadings(operations, workspace) {
  const zones = new Map(workspace.zones.map(zone => [zone.id, zone]))
  const types = new Map((operations.sensorTypes ?? []).map(type => [type.id, type]))
  const receipts = new Map((operations.syncReceipts ?? []).map((receipt) => [receipt.readingId, receipt.receivedAt]))
  const nodes = new Map(operations.sensorNodes.map((node) => [node.id, node]))
  const channels = new Map((operations.sensorChannels ?? []).map((channel) => [channel.id, channel]))
  return (operations.readings ?? []).filter(({ isValid, value }) => isValid && Number.isFinite(value)).map((reading) => {
    const channel = channels.get(reading.sensorChannelId), node = nodes.get(channel?.sensorNodeId)
    const zone = zones.get(node?.zoneId)
    return { ...reading, receivedAt: receipts.get(reading.id) ?? reading.receivedAt, channel, node, zone,
      stale: channel ? channel.dataTimeoutMinutes != null && Date.now() - Date.parse(reading.measuredAt) > channel.dataTimeoutMinutes * 60000 : true,
      type: types.get(channel?.sensorTypeId), farmId: zone?.farmId }
  }).filter(({ channel, node, zone, type }) => channel && node && zone && type)
}

function readingStats(rows = []) {
  let min = Infinity, max = -Infinity, sum = 0
  for (const { value } of rows) {
    min = Math.min(min, value)
    max = Math.max(max, value)
    sum += value
  }
  return { min: rows.length ? min : null, max: rows.length ? max : null, average: rows.length ? sum / rows.length : null, count: rows.length }
}

export function selectAnalytics(operations, workspace, filters) {
  const error = validateAnalyticsRange(filters)
  const zones = workspace.zones.filter(({ farmId }) => farmId === Number(filters.farmId))
  const zoneIds = new Set(zones.map(zone => zone.id))
  const nodes = operations.sensorNodes.filter((node) => zoneIds.has(node.zoneId) && (!filters.zoneId || node.zoneId === Number(filters.zoneId)))
  const start = parseAnalyticsTime(filters.from), end = parseAnalyticsTime(filters.to)
  const rows = error ? [] : analyticsReadings(operations, workspace).filter((reading) => reading.farmId === Number(filters.farmId)
    && (!filters.zoneId || reading.zone.id === Number(filters.zoneId)) && (!filters.sensorId || reading.node.id === Number(filters.sensorId))
    && (!filters.typeId || reading.type.id === Number(filters.typeId)) && (filters.includeBuffered || reading.receivedAt)
    && Date.parse(reading.measuredAt) >= start && Date.parse(reading.measuredAt) <= end).sort((a, b) => b.measuredAt.localeCompare(a.measuredAt) || b.id - a.id)
  return summarizeRows(operations, filters, rows, zones, nodes, error)
}

function summarizeRows(operations, filters, rows, zones, nodes, error) {
  const latest = [...new Map([...rows].reverse().map((row) => [row.sensorChannelId, row])).values()]
  const stats = readingStats(rows)
  const channels = [...new Map(rows.map(({ channel }) => [channel.id, channel])).values()]
  const bounds = [...new Set(channels.map(({ warningMin, warningMax }) => `${warningMin}:${warningMax}`))]
  const threshold = bounds.length === 1 && channels.length && channels[0].warningMin != null && channels[0].warningMax != null ? { min: channels[0].warningMin, max: channels[0].warningMax } : null
  return { error, rows, latest, stats, threshold, channels, zones, nodes, type: (operations.sensorTypes ?? []).find(({ id }) => id === Number(filters.typeId)) ?? { name: 'Chỉ số', unit: '', id: null }, series: hourlySeries(rows, filters) }
}

export function hourlySeries(rows, range) {
  if (validateAnalyticsRange(range)) return []
  const start = Math.floor(parseAnalyticsTime(range.from) / 3600000) * 3600000, end = parseAnalyticsTime(range.to)
  const buckets = new Map()
  for (const row of rows) {
    const hour = Math.floor(Date.parse(row.measuredAt) / 3600000) * 3600000
    if (!buckets.has(hour)) buckets.set(hour, new Map())
    const channels = buckets.get(hour)
    if (!channels.has(row.sensorChannelId)) channels.set(row.sensorChannelId, { sum: 0, count: 0 })
    const bucket = channels.get(row.sensorChannelId)
    bucket.sum += row.value
    bucket.count++
  }
  return Array.from({ length: Math.floor((end - start) / 3600000) + 1 }, (_, index) => {
    const at = start + index * 3600000, channels = buckets.get(at)
    return { at, value: channels ? average([...channels.values()].map(bucket => bucket.sum / bucket.count)) : null, channels: channels?.size ?? 0 }
  })
}

export function engineerOverview(operations, workspace, alerts, farmId, zoneId = '') {
  const filters = { ...ANALYTICS_DEFAULT_RANGE, farmId, zoneId }
  const base = selectAnalytics(operations, workspace, filters)
  // The farm selection already validated, scoped and sorted these rows.
  const byType = Map.groupBy(base.rows, row => row.type.id)
  const metrics = (operations.sensorTypes ?? []).map((type) => {
    const data = summarizeRows(operations, { ...filters, typeId: type.id }, byType.get(type.id) ?? [],
      base.zones, base.nodes, base.error)
    const fresh = data.latest.filter((row) => row.node.isActive && row.node.status === 'ONLINE' && row.channel.isActive && (row.channel.dataTimeoutMinutes == null || Date.now() - Date.parse(row.measuredAt) <= row.channel.dataTimeoutMinutes * 60000))
    return { ...type, ...data, currentAverage: average(fresh.map(({ value }) => value)), contributing: fresh.length }
  })
  const health = base.nodes.map((node) => {
    const latest = base.latest.filter((row) => row.node.id === node.id).sort((a, b) => b.measuredAt.localeCompare(a.measuredAt))[0]
    const stale = !latest || (latest.channel.dataTimeoutMinutes != null && Date.now() - Date.parse(latest.measuredAt) > latest.channel.dataTimeoutMinutes * 60000)
    return { ...node, lastReadingAt: latest?.measuredAt, reason: !node.isActive ? 'Đã tắt' : node.status !== 'ONLINE' ? 'Mất kết nối' : stale ? 'Chưa có kết quả đo đồng bộ gần đây' : null }
  }).filter(({ reason }) => reason)
  return { metrics, health, activeNodes: base.nodes.filter(({ isActive, status }) => isActive && status === 'ONLINE').length,
    environmentalAlerts: alerts.filter((alert) => alert.type === 'SENSOR_THRESHOLD' && alert.status !== 'CLOSED' && alert.farmId === Number(farmId) && base.nodes.some(({ id }) => id === alert.sensorNodeId)) }
}

export function compareSensorAnalytics(operations, workspace, filters) {
  const { nodes, rows } = selectAnalytics(operations, workspace, { ...filters, sensorId: '' })
  const byNode = Map.groupBy(rows, row => row.node.id)
  return nodes.map(node => ({ id: node.id, name: node.name, code: node.deviceCode, ...readingStats(byNode.get(node.id)) }))
}

export function compareZoneAnalytics(operations, workspace, filters) {
  const { zones, rows } = selectAnalytics(operations, workspace, { ...filters, zoneId: '', sensorId: '' })
  const byZone = Map.groupBy(rows, row => row.zone.id)
  const data = zones.map(zone => {
    const readings = byZone.get(zone.id) ?? []
    return { zone, stats: readingStats(readings), series: hourlySeries(readings, filters) }
  })
  return { zones, summaries: data.map((item) => ({ id: item.zone.id, name: item.zone.name, ...item.stats })),
    series: (data[0]?.series ?? []).map((bucket, index) => Object.fromEntries([['at', bucket.at], ...data.map((item) => [`zone${item.zone.id}`, item.series[index]?.value ?? null])])) }
}
