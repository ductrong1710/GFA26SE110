import { getReportTypes } from '../../../src/features/reports/constants/reports.js'
import { ROLES } from '../../../src/app/config/roles.js'
import { selectAnalytics, analyticsTypes, compareZoneAnalytics, validateAnalyticsRange, parseAnalyticsTime } from './sensorAnalytics.js'
import { collectionAttempts } from './collectionAttempts.js'
import { MOCK_NOW } from './scenario.js'

export const REPORT_DEFAULT_RANGE = { from: '2026-10-05T00:00', to: '2026-10-06T08:18' }
const groupCounts = (records, field) => [...new Set(records.map((record) => record[field]))].sort().map((value) => ({ id: value, name: value, count: records.filter((record) => record[field] === value).length }))
const table = (title, columns, rows) => ({ title, columns: columns.map(([key, header]) => ({ key, header })), rows })
const metricColumns = [['name', 'Loại cảm biến'], ['unit', 'Đơn vị'], ['count', 'Số lượng số đo'], ['min', 'Nhỏ nhất'], ['max', 'Lớn nhất'], ['average', 'Trung bình']]
const rounded = (value, precision = 1) => value === null ? null : Number(value.toFixed(precision))

export function buildReport(role, filters, operations, workspace, management) {
  const type = getReportTypes(role).find(({ id }) => id === filters.type)
  if (!type) throw new Error('Vai trò hiện tại không được xem loại báo cáo này.')
  const error = validateAnalyticsRange(filters)
  if (error) throw new Error(error)
  const farm = workspace.farms.find(({ id }) => id === Number(filters.farmId))
  if (!farm) throw new Error('Chọn nông trại đã có.')
  const zone = filters.zoneId ? workspace.zones.find(({ id, farmId }) => id === Number(filters.zoneId) && farmId === farm.id) : null
  if (filters.zoneId && !zone) throw new Error('Chọn khu vực trong nông trại đã chọn.')
  const inRange = (timestamp) => timestamp && Date.parse(timestamp) >= parseAnalyticsTime(filters.from) && Date.parse(timestamp) <= parseAnalyticsTime(filters.to)
  const farmZones = workspace.zones.filter(({ farmId }) => farmId === farm.id)
  const nodes = operations.sensorNodes.filter((node) => farmZones.some(({ id }) => id === node.zoneId) && (!zone || node.zoneId === zone.id))
  const nodeIds = new Set(nodes.map(({ id }) => id))
  const touchesZone = (mission) => !zone || operations.missionTargets.some((target) => target.missionId === mission.id && nodeIds.has(target.sensorNodeId)) || mission.plan?.sensorIds.some((id) => nodeIds.has(id))
  const missionsInFarm = operations.missions.filter((mission) => mission.farmId === farm.id && touchesZone(mission))
  const highLevel = role === ROLES.FARM_OWNER
  const report = { role, type: filters.type, title: type.name, filters: { ...filters }, farm: farm.name, zone: zone?.name ?? 'Tất cả khu vực', snapshotAt: MOCK_NOW, highLevel, kpis: [], tables: [], detail: null, notes: [] }
  if (filters.type === 'sensor') {
    const metric = analyticsTypes.find(({ id }) => id === Number(filters.metricId))
    if (!metric) throw new Error('Chọn chỉ số biểu đồ.')
    const sets = analyticsTypes.map((type) => ({ type, data: selectAnalytics(operations, workspace, { ...filters, typeId: type.id, includeBuffered: false }) }))
    const rows = sets.flatMap(({ data }) => data.rows)
    const stats = sets.map(({ type, data }) => ({ id: type.id, name: type.name, unit: type.unit, count: data.stats.count, min: rounded(data.stats.min, type.precision), max: rounded(data.stats.max, type.precision), average: rounded(data.stats.average, type.precision) }))
    const selected = sets.find(({ type }) => type.id === metric.id).data
    const comparison = compareZoneAnalytics(operations, workspace, { ...filters, typeId: metric.id, includeBuffered: false })
    // Report comparisons honor the selected zone; use All zones for cross-zone reports.
    const comparisonZones = comparison.zones.filter((item) => !zone || item.id === zone.id)
    report.kpis = [['Số lượng số đo', rows.length], ['Cảm biến có dữ liệu', new Set(rows.map(({ node }) => node.id)).size], ['Loại cảm biến', stats.filter(({ count }) => count > 0).length]]
    report.tables.push(table('Thống kê cảm biến', metricColumns, stats))
    report.chart = { type: metric, series: selected.series, threshold: selected.threshold, comparison: { ...comparison, zones: comparisonZones, summaries: comparison.summaries.filter(({ id }) => !zone || id === zone.id) } }
    report.tables.push(table(`So sánh khu vực · ${metric.name} (${metric.unit})`, [['name', 'Khu vực'], ['count', 'Số đo'], ['min', 'Nhỏ nhất'], ['max', 'Lớn nhất'], ['average', 'Trung bình']], report.chart.comparison.summaries.map((row) => ({ ...row, min: rounded(row.min, metric.precision), max: rounded(row.max, metric.precision), average: rounded(row.average, metric.precision) }))))
    if (!highLevel) report.detail = table('Chi tiết số đo cảm biến', [['sensor', 'Cảm biến'], ['zone', 'Khu vực'], ['type', 'Loại cảm biến'], ['value', 'Giá trị'], ['unit', 'Đơn vị'], ['measuredAt', 'Thời điểm đo (UTC)']], rows.map((row) => ({ id: row.id, sensor: row.node.deviceCode, zone: row.zone.name, type: row.type.name, value: row.value, unit: row.type.unit, measuredAt: row.measuredAt })))
    report.notes.push('Khoảng ngày áp dụng cho thời điểm đo. Chỉ tính số đo hợp lệ đã đồng bộ theo dữ liệu ghi nhận.', 'Thống kê tách riêng loại và đơn vị cảm biến. Biểu đồ dùng trung bình giờ; bảng tổng hợp số đo riêng. Không suy diễn dữ liệu thiếu.')
  }
  if (filters.type === 'mission') {
    const missions = missionsInFarm.filter((mission) => inRange(mission.startedAt ?? mission.scheduledStartAt))
    const targets = operations.missionTargets.filter((target) => missions.some(({ id }) => id === target.missionId) && (!zone || nodeIds.has(target.sensorNodeId)))
    const attempts = collectionAttempts.filter((attempt) => targets.some(({ id }) => id === attempt.missionTargetId) && attempt.finishedAt && inRange(attempt.finishedAt))
    const rate = attempts.length ? Math.round(attempts.filter(({ status }) => status === 'SUCCESS').length / attempts.length * 100) : null
    report.kpis = [['Số nhiệm vụ', missions.length], ['Hoàn tất', missions.filter(({ status }) => status === 'COMPLETED').length], ['Một phần', missions.filter(({ status }) => status === 'PARTIAL').length], ['Không đạt', missions.filter(({ status }) => status === 'FAILED').length], ['Tỷ lệ thu thập thành công', rate === null ? 'Chưa khả dụng' : `${rate}%`]]
    report.tables.push(table('Tổng hợp trạng thái nhiệm vụ', [['name', 'Trạng thái'], ['count', 'Nhiệm vụ thu thập']], groupCounts(missions, 'status')))
    if (!highLevel) report.detail = table('Chi tiết nhiệm vụ', [['code', 'Mã nhiệm vụ'], ['name', 'Tên'], ['status', 'Trạng thái'], ['startedAt', 'Bắt đầu / Dự kiến (UTC)'], ['uav', 'UAV'], ['gateway', 'Bộ thu dữ liệu'], ['targets', 'Cảm biến trong phạm vi'], ['collected', 'Đã thu thập']], missions.map((mission) => ({ id: mission.id, code: mission.code, name: mission.name, status: mission.status, startedAt: mission.startedAt ?? mission.scheduledStartAt, uav: operations.uavs.find(({ id }) => id === mission.uavId)?.code ?? 'Chưa phân công', gateway: operations.gateways.find(({ id }) => id === mission.gatewayId)?.code ?? 'Chưa phân công', targets: targets.filter(({ missionId }) => missionId === mission.id).length, collected: targets.filter((target) => target.missionId === mission.id && target.status === 'COLLECTED').length })))
    report.notes.push('Lọc nhiệm vụ theo thời gian bắt đầu thực tế, hoặc lịch dự kiến nếu chưa bắt đầu. Không tính bản nháp chưa có lịch. Trạng thái là trạng thái mới nhất.', 'Khu vực lọc nhiệm vụ có cảm biến tại đó. Tỷ lệ thành công tính trên các lượt đã hoàn tất trong phạm vi, gồm cả thử lại.')
  }
  if (filters.type === 'device') {
    const sensors = nodes.map((node) => ({ ...node, code: node.deviceCode, kind: 'Cảm biến', status: node.isActive ? node.status : 'INACTIVE' }))
    const devices = [['UAV', operations.uavs, 'uavId'], ['Bộ thu dữ liệu', operations.gateways, 'gatewayId']].flatMap(([kind, items, key]) => items.filter((item) => item.farmId === farm.id && (!zone || missionsInFarm.some((mission) => mission[key] === item.id))).map((item) => ({ ...item, kind })))
    const all = [...sensors, ...devices], selected = all.filter(({ lastSeenAt }) => inRange(lastSeenAt))
    report.kpis = [['Thiết bị', selected.length], ['Mất kết nối', selected.filter(({ status }) => status === 'OFFLINE').length], ['Bảo trì', selected.filter(({ status }) => status === 'MAINTENANCE').length], ['Không tính: chưa từng liên lạc', all.filter(({ lastSeenAt }) => !lastSeenAt).length]]
    for (const kind of ['Cảm biến', 'UAV', 'Bộ thu dữ liệu']) report.tables.push(table(`${kind} trạng thái`, [['name', 'Trạng thái'], ['count', 'Thiết bị']], groupCounts(selected.filter((item) => item.kind === kind), 'status')))
    if (!highLevel) report.detail = table('Chi tiết thiết bị', [['code', 'Mã'], ['name', 'Tên'], ['kind', 'Loại thiết bị'], ['status', 'Trạng thái'], ['batteryPercent', 'Pin (%)'], ['lastSeenAt', 'Lần liên lạc gần nhất (UTC)']], selected.map((device) => ({ ...device, id: `${device.kind}-${device.id}` })))
    report.notes.push('Chỉ hiển thị trạng thái thiết bị mới nhất. Khoảng ngày lọc lần liên lạc cuối, không phải ngày lắp đặt. Thiết bị chưa liên lạc được đếm riêng.', 'Cảm biến thuộc trực tiếp khu vực. Thiết bị bay và bộ thu được liên kết khu vực qua nhiệm vụ; báo cáo toàn nông trại gồm tất cả thiết bị.')
  }
  if (filters.type === 'alert') {
    const environmental = role === ROLES.AGRICULTURAL_ENGINEER
    const alerts = management.alerts.filter((alert) => alert.farmId === farm.id && inRange(alert.openedAt)
      && (!environmental || ['SENSOR_THRESHOLD', 'SENSOR_DATA_TIMEOUT'].includes(alert.type))
      && (!zone || (alert.sensorNodeId ? nodeIds.has(alert.sensorNodeId) : alert.missionId && missionsInFarm.some(({ id }) => id === alert.missionId))))
    report.kpis = [['Cảnh báo', alerts.length], ['Đang mở', alerts.filter(({ status }) => status === 'OPEN').length], ['Đã tiếp nhận', alerts.filter(({ status }) => status === 'ACKNOWLEDGED').length], ['Đã đóng', alerts.filter(({ status }) => status === 'CLOSED').length]]
    for (const [field, title] of [['severity', 'Cảnh báo theo mức độ'], ['type', 'Cảnh báo theo loại'], ['status', 'Vòng đời cảnh báo']]) report.tables.push(table(title, [['name', field === 'type' ? 'Loại' : field === 'severity' ? 'Mức độ' : 'Trạng thái'], ['count', 'Cảnh báo']], groupCounts(alerts, field)))
    if (!highLevel) report.detail = table('Chi tiết cảnh báo', [['title', 'Cảnh báo'], ['severity', 'Mức độ'], ['type', 'Loại'], ['status', 'Trạng thái'], ['openedAt', 'Thời điểm phát hiện (UTC)']], alerts.map((alert) => ({ ...alert })))
    report.notes.push('Khoảng ngày lọc thời điểm phát hiện. Trạng thái hiển thị là hiện tại, không phải trạng thái tại cuối khoảng thời gian.', environmental ? 'Kỹ sư chỉ xem cảnh báo ngưỡng môi trường và quá hạn dữ liệu cảm biến.' : 'Khu vực gồm cảnh báo từ cảm biến hoặc nhiệm vụ liên quan. Cảnh báo chung chỉ hiện khi chọn tất cả khu vực.')
  }
  return structuredClone(report)
}
