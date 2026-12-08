import { displayStatus } from '../../../utils/vietnamese.js'

const statusGroups = {
  success: ['ACTIVE', 'ONLINE', 'SUCCESS', 'COMPLETED', 'CLOSED', 'RESOLVED', 'COLLECTED', 'ACCEPTED'],
  info: ['READY', 'SCHEDULED', 'IN_PROGRESS', 'SYNCING', 'INFO', 'ACKNOWLEDGED', 'DUPLICATE', 'PROCESSING'],
  warning: ['PENDING', 'PENDING_ACCEPTANCE', 'PARTIAL', 'WARNING', 'LOW_BATTERY', 'MAINTENANCE', 'OPEN'],
  danger: ['FAILED', 'ERROR', 'CRITICAL', 'OFFLINE', 'TIMEOUT', 'REJECTED', 'NEEDS_REASSIGNMENT'],
  neutral: ['DRAFT', 'INACTIVE', 'CANCELLED', 'SKIPPED'],
}

export const STATUS_TONES = Object.freeze(Object.fromEntries(
  Object.entries(statusGroups).flatMap(([tone, statuses]) => statuses.map((status) => [status, tone])),
))

export function getStatusMeta(status) {
  const key = typeof status === 'string' ? status.trim().toUpperCase().replace(/[\s-]+/g, '_') : ''
  return {
    status: key || 'UNKNOWN',
    label: displayStatus(key),
    tone: Object.hasOwn(STATUS_TONES, key) ? STATUS_TONES[key] : 'neutral',
  }
}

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
  if (level === null) return { level, tone: 'neutral', label: 'Chưa xác định' }
  if (level <= 10) return { level, tone: 'danger', label: 'Pin gần cạn' }
  if (level <= 20) return { level, tone: 'warning', label: 'Pin yếu' }
  return { level, tone: 'success', label: 'Mức pin' }
}
