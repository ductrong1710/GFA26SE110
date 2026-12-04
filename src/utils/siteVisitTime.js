const pad = value => String(value).padStart(2, '0')

export function formatEstimatedDuration(seconds) {
  if (seconds == null || seconds === '') return '—'
  const value = Number(seconds)
  if (!Number.isFinite(value) || value < 0) return '—'

  const match = String(seconds).match(/^(\d+)(?:\.(\d+))?$/)
  const whole = match ? BigInt(match[1]) : BigInt(Math.floor(value))
  const fraction = (match?.[2] || '').replace(/0+$/, '')
  const hours = whole / 3600n
  const minutes = (whole % 3600n) / 60n
  const wholeSeconds = whole % 60n
  const parts = []
  if (hours > 0n) parts.push(`${hours} giờ`)
  if (minutes > 0n) parts.push(`${minutes} phút`)
  if (wholeSeconds > 0n || fraction || parts.length === 0) {
    const secondsText = fraction ? `${wholeSeconds},${fraction}` : String(wholeSeconds)
    parts.push(`${secondsText} giây`)
  }
  return parts.join(' ')
}

export function formatElapsed(milliseconds) {
  if (!Number.isFinite(milliseconds)) return '—'
  const totalSeconds = Math.floor(Math.max(0, milliseconds) / 1000)
  const hours = Math.floor(totalSeconds / 3600)
  const minutes = Math.floor(totalSeconds / 60) % 60
  const seconds = totalSeconds % 60
  return `${pad(hours)}:${pad(minutes)}:${pad(seconds)}`
}

export function formatDaysClock(totalSeconds) {
  const safe = Math.max(0, Math.floor(totalSeconds))
  const days = Math.floor(safe / 86400)
  const hours = Math.floor(safe / 3600) % 24
  const minutes = Math.floor(safe / 60) % 60
  const seconds = safe % 60
  const clock = `${pad(hours)}:${pad(minutes)}:${pad(seconds)}`
  return days ? `${days} ngày ${clock}` : clock
}

export function appointmentCountdown(appointmentMs, nowMs) {
  if (!Number.isFinite(appointmentMs) || !Number.isFinite(nowMs)) return { state: 'invalid', text: '—' }
  const difference = appointmentMs - nowMs
  if (Math.abs(difference) <= 500) return { state: 'due', text: 'Đã đến giờ hẹn', difference }
  if (difference > 0) return { state: 'remaining', text: formatDaysClock(Math.ceil(difference / 1000)), difference }
  return { state: 'overdue', text: formatDaysClock(Math.ceil(-difference / 1000)), difference }
}

export function arrivalTiming(arrivedMs, appointmentMs) {
  if (!Number.isFinite(arrivedMs) || !Number.isFinite(appointmentMs)) return '—'
  const difference = arrivedMs - appointmentMs
  if (difference === 0) return 'Đến đúng giờ'
  const totalSeconds = Math.floor(Math.abs(difference) / 1000)
  const hours = Math.floor(totalSeconds / 3600)
  const minutes = Math.floor(totalSeconds / 60) % 60
  const seconds = totalSeconds % 60
  const direction = difference < 0 ? 'sớm' : 'muộn'
  return `Đến ${direction} ${hours} giờ ${minutes} phút ${seconds} giây`
}

export function actualDuration(startMs, endMs) {
  if (!Number.isFinite(startMs) || !Number.isFinite(endMs) || endMs < startMs) return '—'
  return formatElapsed(endMs - startMs)
}

export function departureTone(appointmentMs, nowMs, driveSeconds, status) {
  if (!Number.isFinite(appointmentMs) || !Number.isFinite(nowMs)) return 'normal'
  const remaining = appointmentMs - nowMs
  if (remaining < 0) return 'late'
  if (status === 'WAITING_DEPARTURE' && Number.isFinite(Number(driveSeconds)) && remaining <= Number(driveSeconds) * 1000)
    return 'warning'
  return 'normal'
}
