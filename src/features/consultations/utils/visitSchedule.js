import { vietnamDateTimeInput } from '../../../shared/utils/display'

export const money = value => value == null ? '—' : new Intl.NumberFormat('vi-VN').format(value) + ' đ'

export const date = value => new Date(value).toLocaleString('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh' })

export const calendarDate = value => value.split('-').reverse().join('/')

export const minute = 60_000

export const day = 86_400_000

export function nextAppointmentMinute(now) {
  const nextMinute = Math.floor(now / minute) * minute + minute
  return vietnamDateTimeInput(new Date(nextMinute).toISOString())
}

export function schedulePreview(proposedAt, hours, drivingSeconds, now) {
  const preparationSeconds = Number(hours) * 3600
  const totalSeconds = preparationSeconds + Number(drivingSeconds)
  if (!(preparationSeconds > 0) || !(drivingSeconds > 0) || !Number.isFinite(totalSeconds))
    return { error: 'Nhập thời gian chuẩn bị lớn hơn 0 và cần có kết quả lái xe từ OSRM.' }
  const appointment = Date.parse(proposedAt + '+07:00')
  if (!Number.isFinite(appointment) || totalSeconds >= (appointment - now) / 1000)
    return { totalSeconds, error: 'Không còn đủ thời gian chuẩn bị và di chuyển. Hãy chọn giờ hẹn muộn hơn.' }
  return { totalSeconds, deadline: appointment - totalSeconds * 1000 }
}

export function surveyPlan(proposedAt, surveyMinutes, returnSeconds) {
  const appointment = Date.parse(proposedAt + '+07:00')
  const surveyEnd = appointment + surveyMinutes * 60000
  const returnAt = surveyEnd + returnSeconds * 1000
  return {
    surveyEnd: surveyMinutes > 0 && Number.isFinite(surveyEnd) ? date(surveyEnd) : null,
    returnAt: surveyMinutes > 0 && returnSeconds > 0 && Number.isFinite(returnAt) ? date(returnAt) : null,
  }
}

export function readVisitDuration(value) {
  const compact = /^(\d{2,})([0-5]\d)$/.exec(value)
  const parts = compact ?? /^(\d+)[:.]([0-5]\d)$/.exec(value)
  if (!parts || !Number.isSafeInteger(Number(parts[1]) * 60 + Number(parts[2]))) return null
  return { hours: Number(parts[1]), minutes: Number(parts[2]) }
}

export function displayVisitDuration(totalMinutes, separator = ':') {
  return `${String(Math.floor(totalMinutes / 60)).padStart(2, '0')}${separator}${String(totalMinutes % 60).padStart(2, '0')}`
}
