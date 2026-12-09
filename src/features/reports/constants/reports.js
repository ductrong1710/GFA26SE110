import { ROLES } from '../../../app/config/roles.js'
import { hasPermission, PERMISSIONS } from '../../../app/config/permissions.js'

export const REPORT_TYPES = [
  { id: 'sensor', name: 'Báo cáo dữ liệu cảm biến' }, { id: 'mission', name: 'Báo cáo nhiệm vụ bay' },
  { id: 'device', name: 'Báo cáo thiết bị' }, { id: 'alert', name: 'Báo cáo cảnh báo' },
]
const roleReports = {
  [ROLES.FARM_OWNER]: ['sensor', 'mission', 'device', 'alert'],
  [ROLES.ADMINISTRATOR]: ['sensor', 'mission', 'device', 'alert'],
}
export const getReportTypes = (role) => hasPermission(role, PERMISSIONS.REPORTS_VIEW) ? REPORT_TYPES.filter(({ id }) => roleReports[role]?.includes(id)) : []
export const canExportReport = (role, type) => hasPermission(role, PERMISSIONS.REPORTS_GENERATE) && getReportTypes(role).some(({ id }) => id === type)
