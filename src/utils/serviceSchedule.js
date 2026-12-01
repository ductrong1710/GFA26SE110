import { parseVietnamDateTime } from './display'

export function serviceSchedule(values) {
  const dates = {}
  for (const name of ['scheduledAt', 'scheduledEndAt', 'departureAt', 'returnAt']) {
    if (!values[name]) { dates[name] = null; continue }
    const parsed = parseVietnamDateTime(values[name])
    if (!Number.isFinite(parsed.getTime())) return { error: "Nhập ngày giờ hợp lệ." }
    dates[name] = parsed.toISOString()
  }
  if (!dates.scheduledAt) return { error: "Nhập giờ đến sửa để tìm kỹ thuật viên còn trống lịch." }
  const arrival = Date.parse(dates.scheduledAt)
  if (arrival <= Date.now()) return { error: "Ngày giờ đến phải nằm trong tương lai." }
  dates.scheduledEndAt ??= new Date(arrival + 7200000).toISOString()
  const end = Date.parse(dates.scheduledEndAt)
  const from = dates.departureAt ?? dates.scheduledAt
  const to = dates.returnAt ?? dates.scheduledEndAt
  if (Date.parse(from) > arrival || end <= arrival || Date.parse(to) < end || Date.parse(to) - Date.parse(from) > 366 * 86400000)
    return { error: "Thời gian phải theo thứ tự: đi ≤ đến < hoàn tất ≤ về, trong tối đa 366 ngày." }
  return { dates, from, to }
}
