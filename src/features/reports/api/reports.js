import { listAll } from '../../../shared/api/resources.js'
import { validateAnalyticsRange, parseAnalyticsTime, ANALYTICS_DEFAULT_RANGE } from '../../monitoring/api/analytics.js'

export const REPORT_DEFAULT_RANGE = ANALYTICS_DEFAULT_RANGE
const columns = keys => keys.map(([key, header]) => ({ key, header }))
export function reportRequest(filters) {
  const query = { farmId: Number(filters.farmId) }
  if (filters.type !== 'device') {
    const error = validateAnalyticsRange(filters)
    if (error) throw new Error(error)
    query.from = new Date(parseAnalyticsTime(filters.from)).toISOString()
    query.to = new Date(parseAnalyticsTime(filters.to)).toISOString()
    if (filters.zoneId && filters.type !== 'mission') query.zoneId = Number(filters.zoneId)
  }
  return query
}
const definitions = {
  sensor: ['sensor-data', [['sensorChannelId', 'Mã kênh đo'], ['sensorNodeId', 'Mã cảm biến'], ['channelCode', 'Kênh đo'], ['unit', 'Đơn vị'], ['zoneId', 'Mã khu vực'], ['readingCount', 'Kết quả đo'], ['minimum', 'Thấp nhất'], ['maximum', 'Cao nhất'], ['average', 'Trung bình'], ['firstMeasuredAt', 'Lần đo đầu tiên'], ['lastMeasuredAt', 'Lần đo cuối']]],
  mission: ['missions', [['id', 'Mã nhiệm vụ bay'], ['name', 'Tên'], ['status', 'Trạng thái'], ['totalTargets', 'Mục tiêu thu thập'], ['successfulTargets', 'Thành công'], ['failedTargets', 'Thất bại'], ['skippedTargets', 'Đã bỏ qua'], ['createdAt', 'Ngày tạo'], ['startedAt', 'Bắt đầu'], ['completedAt', 'Đã hoàn thành']]],
  alert: ['alerts', [['alertType', 'Loại'], ['severity', 'Mức độ'], ['status', 'Trạng thái'], ['count', 'Cảnh báo'], ['firstOpenedAt', 'Mở lần đầu'], ['lastOpenedAt', 'Mở lần gần nhất']]],
  device: ['devices', [['deviceType', 'Loại'], ['code', 'Mã'], ['name', 'Tên'], ['status', 'Trạng thái'], ['isActive', 'Đang hoạt động'], ['batteryPercent', 'Pin (%)'], ['lastSeenAt', 'Liên lạc lần cuối']]],
}
export function adaptReport(rows, filters, workspace, title) {
  const total = rows.reduce((sum, r) => sum + (filters.type === 'sensor' ? r.readingCount : filters.type === 'alert' ? r.count : 1), 0)
  return { type: filters.type, title, filters: { ...filters }, farm: workspace.farms.find(f => f.id === Number(filters.farmId))?.name, zone: workspace.zones.find(z => z.id === Number(filters.zoneId))?.name ?? 'Tất cả khu vực', highLevel: true, kpis: [['Bản ghi', total], ['Số dòng tổng hợp', rows.length]], tables: [{ title, columns: columns(definitions[filters.type][1]), rows: rows.map((r, index) => ({ ...r, id: r.id ?? index })) }], notes: [filters.type === 'device' ? 'Trạng thái thiết bị mới nhất trên hệ thống. Báo cáo hỗ trợ lọc theo nông trại.' : filters.type === 'mission' ? 'Báo cáo tổng hợp nhiệm vụ bay hỗ trợ lọc theo nông trại và ngày.' : 'Tổng hợp tất cả bản ghi của nông trại, khu vực và khoảng thời gian đã chọn.'] }
}
export async function loadReport(filters, workspace, title, role) {
  const definition = definitions[filters.type]
  if (!definition) throw new Error('Vui lòng chọn loại báo cáo được hỗ trợ.')
  const rows = await listAll(`/api/reports/${definition[0]}`, reportRequest(filters))
  return { ...adaptReport(rows, filters, workspace, title), role, snapshotAt: new Date().toISOString() }
}
