import { REPORT_TYPES } from '../constants/reports.js'
import { hasBackendPermission } from '../../../app/config/backendPermissions.js'
import { PERMISSIONS } from '../../../app/config/permissions.js'

// Quote all fields and neutralize spreadsheet formula prefixes in user-entered text.
export function csvCell(value) {
  if (value === null || value === undefined) return '""'
  const text = String(value)
  const safe = typeof value === 'string' && /^[\s\uFEFF]*[=+@-]/.test(text) ? `'${text}` : text
  return `"${safe.replaceAll('"', '""')}"`
}
export function reportCsv(report, role) {
  if (report.role !== role || !hasBackendPermission(role, PERMISSIONS.REPORTS_GENERATE) || !REPORT_TYPES.some(type => type.id === report.type)) throw new Error('Vai trò hiện tại chưa được cấp quyền xuất báo cáo này.')
  const rows = [['Báo cáo', report.title], ['Nông trại', report.farm], ['Khu vực', report.zone], ['Từ (giờ Việt Nam UTC+7)', report.filters.from], ['Đến (giờ Việt Nam UTC+7)', report.filters.to], ['Thời điểm lấy dữ liệu (UTC)', report.snapshotAt], [], ['Tổng hợp', 'Giá trị'], ...report.kpis]
  for (const item of [...report.tables, ...(report.detail ? [report.detail] : [])]) {
    rows.push([], [item.title], item.columns.map(({ header }) => header), ...item.rows.map((row) => item.columns.map(({ key }) => row[key])))
  }
  rows.push([], ['Giải thích báo cáo'], ...report.notes.map((note) => [note]))
  return '\uFEFF' + rows.map((row) => row.map(csvCell).join(',')).join('\r\n')
}
