import { hasAnyPermission, PERMISSIONS as P } from './permissions.js'
import { ROLES } from './roles.js'

export const navigation = [
  { path: '/app/dashboard', label: 'Tổng quan', icon: 'grid', group: 'Không gian làm việc', permissions: [P.DASHBOARD_VIEW] },
  { path: '/app/payments', label: 'Quản lý thanh toán', icon: 'report', group: 'Không gian làm việc', permissions: [P.USERS_MANAGE] },
  { path: '/app/uav-services', label: 'Dịch vụ UAV', icon: 'drone', group: 'Vận hành', permissions: [P.UAV_SERVICES_VIEW] },
  { path: '/app/consultations', label: 'Tư vấn', icon: 'users', group: 'Không gian làm việc', permissions: [P.CONSULTATIONS_VIEW] },
  { path: '/app/my-consultations', label: 'Yêu cầu tư vấn', icon: 'users', group: 'Không gian làm việc', permissions: [P.CONSULTATIONS_OWN] },
  { path: '/app/site-visit-calendar', label: 'Lịch công tác', icon: 'route', group: 'Không gian làm việc', permissions: [P.SITE_VISIT_CALENDAR] },
  { path: '/app/installation-requests', label: 'Yêu cầu lắp đặt', icon: 'mission', group: 'Vận hành', permissions: [P.INSTALLATIONS_VIEW] },
  { path: '/app/installation-jobs', label: 'Công việc lắp đặt', icon: 'mission', group: 'Vận hành', permissions: [P.INSTALLATION_JOBS_VIEW] },
  { path: '/app/rental-retrievals', label: 'Thu hồi thiết bị', icon: 'route', group: 'Vận hành', permissions: [P.RENTAL_RETRIEVALS] },
  { path: '/app/rental-contracts', label: 'Hợp đồng thuê', icon: 'report', group: 'Vận hành', permissions: [P.RENTALS_VIEW] },
  { path: '/app/rental-supplements', label: 'Thuê bổ sung thiết bị', icon: 'report', group: 'Vận hành', permissions: [P.RENTAL_SUPPLEMENTS] },
  { path: '/app/crop-conversions', label: 'Chuyển đổi cây trồng', icon: 'report', group: 'Vận hành', permissions: [P.RENTAL_SUPPLEMENTS] },
  { path: '/app/service-jobs', label: 'Bảo trì và sửa chữa', icon: 'devices', group: 'Vận hành', permissions: [P.SERVICE_JOBS_VIEW] },
  { path: '/app/maintenance-schedules', label: 'Lịch bảo trì', icon: 'devices', group: 'Vận hành', permissions: [P.MAINTENANCE_MANAGE] },
  { path: '/app/device-incidents', label: 'Sự cố thiết bị', icon: 'alert', group: 'Vận hành', permissions: [P.INCIDENTS_VIEW] },
  { path: '/app/crop-seasons', label: 'Mùa vụ', icon: 'report', group: 'Vận hành', permissions: [P.CROP_SEASONS_VIEW] },
  { path: '/app/crop-support', label: 'Hỗ trợ cây trồng', icon: 'report', group: 'Vận hành', permissions: [P.CROP_SUPPORT_VIEW] },
  { path: '/app/farms', label: 'Nông trại và khu vực', icon: 'map', group: 'Không gian làm việc', permissions: [P.FARMS_VIEW] },
  { path: '/app/sensors', label: 'Thiết bị cảm biến', icon: 'sensor', group: 'Không gian làm việc', permissions: [P.SENSORS_VIEW] },
  { path: '/app/sensor-data', label: 'Dữ liệu cảm biến', icon: 'database', group: 'Không gian làm việc', permissions: [P.SENSOR_DATA_VIEW] },
  { path: '/app/devices', label: 'Thiết bị bay và bộ thu dữ liệu', icon: 'drone', group: 'Vận hành', permissions: [P.DEVICES_VIEW] },
  { path: '/app/missions', label: 'Nhiệm vụ thu thập', icon: 'mission', group: 'Vận hành', permissions: [P.MISSIONS_VIEW] },
  { path: '/app/alerts', label: 'Cảnh báo', icon: 'alert', group: 'Vận hành', permissions: [P.ALERTS_VIEW, P.ALERTS_VIEW_RELATED] },
  { path: '/app/reports', label: 'Báo cáo', icon: 'report', group: 'Vận hành', permissions: [P.REPORTS_VIEW] },
  { path: '/app/service-pricing', label: 'Cấu hình giá dịch vụ', icon: 'report', group: 'Quản trị', permissions: [P.USERS_MANAGE] },
  { path: '/app/site-visit-offices', label: 'Quản lý trụ sở', icon: 'map', group: 'Quản trị', permissions: [P.USERS_MANAGE] },
  { path: '/app/users', label: 'Tài khoản và phân quyền', icon: 'users', group: 'Quản trị', permissions: [P.USERS_MANAGE] },
  { path: '/app/inventory', label: 'Quản lý kho', icon: 'inventory', group: 'Quản trị', permissions: [P.SETTINGS_MANAGE] },
  { path: '/app/settings', label: 'Nội dung công khai', icon: 'report', group: 'Quản trị', permissions: [P.SETTINGS_MANAGE] },
]

const installationSection = 'Quản lý lắp đặt'
const adminInstallationPages = [
  { path: '/app/installation-reports', label: 'Báo cáo lắp đặt', icon: 'report' },
  { path: '/app/installation-acceptances', label: 'Nghiệm thu', icon: 'report',
    aliases: ['/app/installation-jobs/:jobId/acceptance'] },
].map(page => ({ ...page, group: 'Vận hành', section: installationSection, permissions: [P.INSTALLATIONS_REVIEW] }))

export function getNavigationForRole(role, canAny = permissions => hasAnyPermission(role, permissions)) {
  const items = role === ROLES.ADMINISTRATOR ? navigation.flatMap(item => {
    if (item.path === '/app/installation-requests') return [{ ...item, section: installationSection }]
    if (item.path === '/app/installation-jobs') return [{ ...item, section: installationSection }, ...adminInstallationPages]
    return [item]
  }) : navigation
  return items.filter(({ permissions }) => canAny(permissions))
}

export function getCurrentNavigationItem(items, pathname) {
  const pathParts = pathname.split('/').filter(Boolean)
  const matches = items.flatMap(item => [item.path, ...(item.aliases ?? [])].flatMap(path => {
    const pattern = path.split('/').filter(Boolean)
    const isExact = pattern.length === pathParts.length && pattern.every((part, index) => part.startsWith(':') || part === pathParts[index])
    const isParent = pattern.length < pathParts.length && pattern.every((part, index) => !part.startsWith(':') && part === pathParts[index])
    return isExact || isParent ? [{ ...item, matchedSegments: pattern.length, exact: isExact }] : []
  }))
  return matches.sort((a, b) => Number(b.exact) - Number(a.exact) || b.matchedSegments - a.matchedSegments)[0]
}
