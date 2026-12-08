import { listAll } from './resources.js'
import { validateAnalyticsRange, parseAnalyticsTime, ANALYTICS_DEFAULT_RANGE } from './analytics.js'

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
  sensor: ['sensor-data', [['sensorChannelId', 'Mã kênh'], ['sensorNodeId', 'Mã cảm biến'], ['channelCode', 'Kênh đo'], ['unit', 'Đơn vị'], ['zoneId', 'Mã khu vực'], ['readingCount', 'Số đo'], ['minimum', 'Nhỏ nhất'], ['maximum', 'Lớn nhất'], ['average', 'Trung bình'], ['firstMeasuredAt', 'Số đo đầu tiên'], ['lastMeasuredAt', 'Số đo cuối cùng']]],
  mission: ['missions', [['id', 'Mã nhiệm vụ'], ['name', 'Tên'], ['status', 'Trạng thái'], ['totalTargets', 'Cảm biến mục tiêu'], ['successfulTargets', 'Thành công'], ['failedTargets', 'Không đạt'], ['skippedTargets', 'Đã bỏ qua'], ['createdAt', 'Đã tạo'], ['startedAt', 'Đã bắt đầu'], ['completedAt', 'Hoàn tất']]],
  alert: ['alerts', [['alertType', 'Loại'], ['severity', 'Mức độ'], ['status', 'Trạng thái'], ['count', 'Cảnh báo'], ['firstOpenedAt', 'Mở lần đầu'], ['lastOpenedAt', 'Mở gần nhất']]],
  device: ['devices', [['deviceType', 'Loại'], ['code', 'Mã'], ['name', 'Tên'], ['status', 'Trạng thái'], ['isActive', 'Đang hoạt động'], ['batteryPercent', 'Pin (%)'], ['lastSeenAt', 'Liên lạc gần nhất']]],
}
export function adaptReport(rows, filters, workspace, title) {
  const total = rows.reduce((sum, r) => sum + (filters.type === 'sensor' ? r.readingCount : filters.type === 'alert' ? r.count : 1), 0)
  return { type: filters.type, title, filters: { ...filters }, farm: workspace.farms.find(f => f.id === Number(filters.farmId))?.name, zone: workspace.zones.find(z => z.id === Number(filters.zoneId))?.name ?? 'Tất cả khu vực', highLevel: true, kpis: [['Bản ghi', total], ['Số dòng tổng hợp', rows.length]], tables: [{ title, columns: columns(definitions[filters.type][1]), rows: rows.map((r, index) => ({ ...r, id: r.id ?? index })) }], notes: [filters.type === 'device' ? 'Trạng thái thiết bị mới nhất. Báo cáo hỗ trợ lọc nông trại, không lọc ngày hoặc khu vực.' : filters.type === 'mission' ? 'Tổng hợp nhiệm vụ hỗ trợ lọc nông trại và ngày, không lọc khu vực.' : 'Tổng hợp hệ thống theo nông trại, khu vực và thời gian đã chọn, gồm tất cả trang dữ liệu.'] }
}
export async function loadReport(filters, workspace, title, role) {
  const definition = definitions[filters.type]
  if (!definition) throw new Error('Chọn loại báo cáo được hỗ trợ.')
  const rows = await listAll(`/api/reports/${definition[0]}`, reportRequest(filters))
  return { ...adaptReport(rows, filters, workspace, title), role, snapshotAt: new Date().toISOString() }
}
