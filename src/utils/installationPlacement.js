export const hasPosition = record => record?.latitude != null && record?.longitude != null

export function positionStatus(device) {
  if (device?.positionConfirmed) return 'Đã xác nhận'
  if (device?.proposedPointKey) return 'Đã đối chiếu · Chờ xác nhận'
  return 'Chưa xác nhận'
}
