import { number } from './surveyArea.js'

export const reportStatus = { Draft: 'Bản nháp', Pending: 'Chờ phê duyệt', Returned: 'Yêu cầu chỉnh sửa', Approved: 'Đã phê duyệt' }

export const reportError = error => ({
  0: 'Không thể kết nối đến hệ thống. Vui lòng kiểm tra kết nối và thử lại.',
  403: 'Bạn không có quyền thực hiện thao tác này.',
  404: 'Không tìm thấy báo cáo tư vấn.',
  409: error.message || 'Có xung đột khi xử lý báo cáo. Vui lòng tải lại và thử lại.',
}[error.status] ?? (error.status >= 500 ? 'Không thể xử lý báo cáo. Vui lòng thử lại.'
  : error.message && !['Dữ liệu chưa hợp lệ.', 'Yêu cầu không hợp lệ.', 'Validation failed.', 'Invalid request.'].includes(error.message)
    ? error.message : 'Dữ liệu báo cáo chưa hợp lệ. Vui lòng kiểm tra thông tin đã nhập.'))

export const steps = ['Thông tin trang trại', 'Bản đồ và khu vực canh tác', 'Tổng hợp và gửi báo cáo']

export const draftStep = content => Number.isInteger(content?.draftStep) && steps[content.draftStep] ? content.draftStep : 0

export const hasTimeZone = value => /(?:Z|[+-]\d{2}:\d{2})$/i.test(value ?? '')

export function containsDraftSnapshot(expected, actual) {
  if (expected == null) return actual == null
  if (Array.isArray(expected)) return Array.isArray(actual) && actual.length === expected.length &&
    expected.every((item, index) => containsDraftSnapshot(item, actual[index]))
  if (typeof expected === 'object') return actual != null && typeof actual === 'object' &&
    Object.entries(expected).every(([key, value]) => {
      // React marker keys are not part of FieldBoundaryPoint in the API.
      if (key === 'id' && 'longitude' in expected && 'latitude' in expected) return true
      if (['collectedAt', 'confirmedAt'].includes(key) && value) return Date.parse(value) === Date.parse(actual[key])
      return containsDraftSnapshot(value, actual[key])
    })
  return expected === actual
}

export const serializeZone = ({ expansionTerm: _preview, ...zone }) => ({ ...zone, declaredAreaHa: number(zone.declaredAreaHa), rentalMonths: number(zone.rentalMonths),
  cropFlex: null, cropFlexSnapshot: null,
  deviceRecommendations: (zone.deviceRecommendations ?? []).map(item => ({
    ...item, publicContentId: number(item.publicContentId), quantity: number(item.quantity) ?? 0,
  })) })

export const initial = row => ({ farmName: '', address: row.farmLocation ?? '', declaredArea: row.farmArea ?? '',
  areaUnit: 'ha', crop: row.cropType ?? '', description: '', monitoringNeeds: row.serviceNeed ?? '',
  notes: '', verification: 'CUSTOMER', boundary: null, latitude: null, longitude: null, zones: [], images: [],
  requestedInstallationAt: '' })
