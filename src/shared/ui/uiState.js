import { statusLabels } from '../utils/vietnamese.js'
const statusGroups = {
  success: ['ACTIVE', 'ONLINE', 'SUCCESS', 'COMPLETED', 'CLOSED', 'RESOLVED', 'COLLECTED', 'ACCEPTED'],
  info: ['READY', 'SCHEDULED', 'IN_PROGRESS', 'SYNCING', 'INFO', 'ACKNOWLEDGED', 'DUPLICATE', 'PROCESSING'],
  warning: ['PENDING', 'PENDING_ACCEPTANCE', 'AWAITING_CUSTOMER_ACCEPTANCE', 'PARTIAL', 'WARNING', 'LOW_BATTERY', 'MAINTENANCE', 'OPEN'],
  danger: ['FAILED', 'ERROR', 'CRITICAL', 'OFFLINE', 'TIMEOUT', 'REJECTED', 'NEEDS_REASSIGNMENT'],
  neutral: ['DRAFT', 'INACTIVE', 'CANCELLED', 'SKIPPED'],
}

export const STATUS_TONES = Object.freeze(Object.fromEntries(
  Object.entries(statusGroups).flatMap(([tone, statuses]) => statuses.map((status) => [status, tone])),
))

export const STATUS_LABELS = Object.freeze({
  ...statusLabels,
  ACCEPTANCE_EXPIRED: 'Hết hạn tiếp nhận',
  ACCEPTED: 'Đã tiếp nhận',
  ACKNOWLEDGED: 'Đã ghi nhận',
  ACTIVE: 'Đang hoạt động',
  ACTIVATED: 'Đã kích hoạt',
  APPROVED: 'Đã duyệt',
  APPLIED: 'Đã áp dụng',
  ASSIGNED: 'Đã phân công',
  AWAITING_INFORMATION: 'Chờ bổ sung thông tin',
  AVAILABLE: 'Có sẵn',
  CANCELLED: 'Đã hủy',
  CANCELED: 'Đã hủy',
  CLOSED: 'Đã đóng',
  COLLECTED: 'Đã thu thập',
  COMPLETED: 'Đã hoàn thành',
  CONFIRMED: 'Đã xác nhận',
  CRITICAL: 'Nghiêm trọng',
  DECLINED: 'Đã từ chối',
  DISABLED: 'Đã tắt',
  DRAFT: 'Bản nháp',
  DUPLICATE: 'Trùng lặp',
  ENABLED: 'Đã bật',
  ENDED: 'Đã kết thúc',
  ERROR: 'Lỗi',
  EXPIRED: 'Đã hết hạn',
  FAILED: 'Thất bại',
  INACTIVE: 'Ngừng hoạt động',
  INFO: 'Thông tin',
  IN_PROGRESS: 'Đang thực hiện',
  IN_REVIEW: 'Đang xem xét',
  LOW_BATTERY: 'Pin yếu',
  MAINTENANCE: 'Bảo trì',
  NEEDS_REASSIGNMENT: 'Cần phân công lại',
  NEW: 'Mới',
  NOT_REQUIRED: 'Không yêu cầu',
  OFFLINE: 'Mất kết nối',
  ONLINE: 'Trực tuyến',
  OPEN: 'Đang mở',
  OWNER_CONFIRMED: 'Chủ nông trại đã xác nhận',
  PAID: 'Đã thanh toán',
  PARTIAL: 'Hoàn thành một phần',
  PENDING: 'Đang chờ',
  PENDING_ACCEPTANCE: 'Chờ tiếp nhận',
  PENDING_ASSIGNMENT: 'Chờ phân công',
  PENDING_PAYMENT: 'Chờ thanh toán',
  PENDING_REVIEW: 'Chờ duyệt',
  PENDING_SCHEDULE: 'Chờ chốt lịch',
  PROCESSING: 'Đang xử lý',
  READ: 'Đã đọc',
  READY: 'Sẵn sàng',
  RESULTS_PENDING: 'Chờ kết quả',
  REJECTED: 'Đã từ chối',
  REOPENED: 'Mở lại',
  RESOLVED: 'Đã xử lý',
  REPORT_SUBMITTED: 'Đã gửi báo cáo',
  RETURNED: 'Đã trả lại',
  QUOTED: 'Đã báo giá',
  REWORK: 'Cần thực hiện lại',
  RUNNING: 'Đang thực hiện',
  SCHEDULED: 'Đã lên lịch',
  SENDING: 'Đang gửi',
  SENT: 'Đã gửi',
  SIGNED: 'Đã ký',
  SKIPPED: 'Đã bỏ qua',
  STALE: 'Dữ liệu đã cũ',
  SUBMITTED: 'Đã gửi',
  SUCCESS: 'Thành công',
  SUCCEEDED: 'Thành công',
  SYNCED: 'Đã đồng bộ',
  SYNCING: 'Đang đồng bộ',
  TIMEOUT: 'Hết thời gian chờ',
  UNAVAILABLE: 'Không có dữ liệu',
  UNKNOWN: 'Không xác định',
  UNREAD: 'Chưa đọc',
  UNSCHEDULED: 'Chưa lên lịch',
  UPLOADED: 'Đã tải lên',
  UPLOADING: 'Đang tải lên',
  WARNING: 'Cảnh báo',
})

export function getStatusMeta(status) {
  const key = typeof status === 'string' ? status.trim().toUpperCase().replace(/[\s-]+/g, '_') : ''
  const labelKey = typeof status === 'string' ? status.trim().replace(/([a-z])([A-Z])/g, '$1_$2').toUpperCase().replace(/[\s-]+/g, '_') : ''
  return {
    status: key || 'UNKNOWN',
    label: Object.hasOwn(STATUS_LABELS, labelKey) ? STATUS_LABELS[labelKey] : STATUS_LABELS.UNKNOWN,
    tone: Object.hasOwn(STATUS_TONES, key) ? STATUS_TONES[key] : 'neutral',
  }
}

export const getStatusLabel = status => getStatusMeta(status).label

export function getTone(tone) {
  return ['primary', 'success', 'info', 'warning', 'danger', 'neutral'].includes(tone) ? tone : 'neutral'
}

// Null, NaN, Infinity, and numeric strings are not measured values.
export function getProgress(value, max = 100) {
  if (!Number.isFinite(max) || max <= 0) return { value: null, max: 100, percent: null }
  if (!Number.isFinite(value)) return { value: null, max, percent: null }
  const bounded = Math.min(max, Math.max(0, value))
  return { value: bounded, max, percent: bounded / max * 100 }
}

export function getBatteryState(value) {
  const { value: level } = getProgress(value)
  if (level === null) return { level, tone: 'neutral', label: 'Không xác định' }
  if (level <= 10) return { level, tone: 'danger', label: 'Pin ở mức nguy cấp' }
  if (level <= 20) return { level, tone: 'warning', label: 'Pin yếu' }
  return { level, tone: 'success', label: 'Mức pin' }
}
