export const channelLabels = { ONLINE: 'Trực tuyến', ON_SITE: 'Tại vườn' }

export const assignmentRefreshInterval = 15000

export const consultationFilters = {
  all: { label: 'Tất cả yêu cầu', query: { inbox: false } },
  inbox: { label: 'Chờ phân công', query: { inbox: true } },
  pending: { label: 'Chờ tiếp nhận', query: { pendingAcceptance: true } },
  'online-review': { label: 'Báo cáo chờ duyệt', query: { pendingOnlineReview: true } },
}

export const statusLabels = { NEW: 'Mới', IN_PROGRESS: 'Đang xử lý', COMPLETED: 'Hoàn thành', CANCELLED: 'Đã hủy',
  PENDING_ACCEPTANCE: 'Chờ tiếp nhận', NEEDS_REASSIGNMENT: 'Cần phân công lại' }

export const endedByCustomerLabel = 'Đã kết thúc – Khách hàng không còn nhu cầu'

export const adjustmentLabels = {
  WAITING_RETURN: 'Chờ kỹ sư hoàn thành chuyến về',
  WAITING_ASSIGNMENT: 'Chờ phân công điều chỉnh',
  WAITING_ACCEPTANCE: 'Chờ kỹ sư tiếp nhận điều chỉnh',
  ADJUSTING: 'Kỹ sư đang điều chỉnh',
  WAITING_REVIEW: 'Chờ quản trị viên duyệt điều chỉnh',
}

export const unknownName = 'Không xác định'

export const siteVisitWorkLabels = {
  WAITING_DEPARTURE: 'Chờ xuất phát',
  ARRIVED: 'Đã đến, chờ khảo sát',
  UNINITIALIZED: 'Chưa sẵn sàng',
  TRAVELING: 'Đang di chuyển',
  SURVEYING: 'Đang khảo sát',
  WAITING_RETURN: 'Chờ quay về công ty',
  RETURNING: 'Đang quay về công ty',
  COMPLETED: 'Đã hoàn thành công tác',
}
