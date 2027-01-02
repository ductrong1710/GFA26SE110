import { ROLES } from '../../app/config/roles'
import { displayVietnameseTime } from '../../shared/utils/display'
import { getStatusLabel } from '../../shared/ui/uiState'
import { isSupplementPending, supplementLabels } from '../installations/utils/supplementStatus'

export const groups = [
  { key: 'installation-jobs', label: 'Lắp đặt', icon: 'mission' },
  { key: 'service-jobs', label: 'Bảo trì và sửa chữa', icon: 'devices' },
  { key: 'rental-retrievals', label: 'Thu hồi thiết bị', icon: 'inventory' },
  { key: 'uav-services', label: 'Dịch vụ UAV', icon: 'drone' },
]

const retrievalLabels = {
  Scheduled: 'Đã phân công', OnSite: 'Đang thu hồi', Reported: 'Chờ duyệt báo cáo',
  RevisionRequested: 'Cần chỉnh báo cáo', Approved: 'Đã duyệt báo cáo', Completed: 'Đã hoàn tất',
  Incomplete: 'Còn số sê-ri cần xử lý', Cancelled: 'Đã hủy',
}
const finished = new Set(['APPROVED', 'CLOSED', 'DECLINED', 'ACCEPTANCE_EXPIRED', 'INVITATION_EXPIRED',
  'Completed', 'Cancelled', 'CANCELLED', 'FAILED'])
const inProgress = new Set(['IN_PROGRESS', 'TRAVELING', 'AT_FARM', 'RETURNING_TO_HQ', 'OnSite', 'RUNNING'])
const review = new Set(['REWORK', 'RevisionRequested', 'REPORT_DISPUTED'])
const day = new Intl.DateTimeFormat('en-CA', { timeZone: 'Asia/Ho_Chi_Minh' })

function assignedTo(row, key, user) {
  if (key === 'uav-services') return row.operatorId === user.id
  if (key !== 'rental-retrievals') return row.technicianId === user.id
  // Only administrators can receive other technicians' trips. Older summaries lack an employee ID.
  return row.schedule?.employeeId != null ? row.schedule.employeeId === user.id : !user.roles.includes(ROLES.ADMINISTRATOR)
}

export function technicianWork(group, rows, user, now) {
  const { key, label } = group
  const uav = key === 'uav-services'
  return rows.filter(row => assignedTo(row, key, user)).map(row => {
    const supplementPending = key === 'installation-jobs' && isSupplementPending(row)
    const supplementLabel = key === 'installation-jobs' ? supplementLabels[row.supplementStatus] : null
    const at = supplementPending ? null : uav ? row.desiredStartAt : row.appointmentAt ?? row.scheduledAt
    const scheduled = Date.parse(at)
    const deadline = Date.parse(row.acceptanceDeadlineAt)
    const status = row.status === 'PENDING_ACCEPTANCE' && deadline <= now ? 'ACCEPTANCE_EXPIRED' : row.status
    const closed = finished.has(status)
    const invitation = status === 'PENDING_ACCEPTANCE'
    const today = !closed && !uav && Number.isFinite(scheduled) && day.format(scheduled) === day.format(now)
    const warning = row.supplementStatus === 'needsScheduling' && supplementPending ||
      !supplementPending && ['AFFECTED', 'AT_RISK', 'OVERDUE'].includes(row.schedule?.scheduleCondition)
    const priority = invitation ? 0 : warning || review.has(status) ? 1 : inProgress.has(status) ? 2 : today ? 3 : 4
    const name = key === 'service-jobs' ? getStatusLabel(row.type) : label
    const farm = row.farmName || row.farm || (row.farmId && `Nông trại #${row.farmId}`)
    const context = [farm, row.zoneId && `Khu vực #${row.zoneId}`, row.deviceCode].filter(Boolean).join(' · ')
    return {
      title: `${name} #${row.id}`, context, at, uav, supplementPending, schedule: supplementPending ? null : row.schedule, status,
      statusLabel: supplementLabel ?? (supplementPending ? 'Đang xử lý lắp đặt bổ sung' : null) ?? retrievalLabels[status] ?? (status === 'RESULTS_READY' ? 'Đã có kết quả' : getStatusLabel(status)),
      due: invitation && Number.isFinite(deadline) ? displayVietnameseTime(row.acceptanceDeadlineAt) : null,
      to: `/app/${key}${uav ? '?requestId=' : '/'}${row.id}`,
      closed, invitation, today, priority,
      order: invitation && Number.isFinite(deadline) ? deadline : Number.isFinite(scheduled) ? scheduled : Infinity,
    }
  })
}
