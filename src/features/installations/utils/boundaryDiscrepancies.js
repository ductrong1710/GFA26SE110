export const methods = {
  OFFICIAL: 'Ranh giới chính thức của trang trại',
  SURVEY_CONFIRMED: 'Dùng ranh giới khảo sát đã kiểm tra',
  SURVEY_EDITED: 'Chỉnh sửa ranh giới khảo sát',
  GPS: 'Thiết lập bằng GPS',
  MANUAL: 'Vẽ hoặc nhập tọa độ thủ công',
}

export const area = value => value == null ? 'Chưa ghi nhận' : (value / 10000).toLocaleString('vi-VN', { maximumFractionDigits: 4 }) + ' ha'

export const emptyDiscrepancy = { discrepancy: '', changesAgreedScope: false }

export function scopeDiscrepancies(geometry) {
  if (geometry?.scopeDiscrepancies) return geometry.scopeDiscrepancies
  return geometry?.discrepancy || geometry?.changesAgreedScope
    ? [{ zoneId: null, discrepancy: geometry.discrepancy, changesAgreedScope: geometry.changesAgreedScope }]
    : []
}
