export const endpoint = '/api/crop-conversions'

export const statuses = { Consulting: 'Đang tư vấn và khảo sát', Planning: 'Chờ phương án thiết bị',
  PlanReview: 'Chờ duyệt phương án', EstimateOffered: 'Chờ xác nhận báo giá dự kiến', EstimateExpired: 'Báo giá đã hết hạn',
  EstimateDeclined: 'Khách từ chối – Chờ xử lý', Reconsulting: 'Đang tư vấn lại',
  ReadyForFieldWork: 'Chờ xử lý công tác', ReadyWithoutFieldWork: 'Chờ quản trị viên ghi nhận kết quả',
  AwaitingOwnerResult: 'Chờ chủ vườn xác nhận kết quả',
  AwaitingSettlement: 'Chờ quản trị viên chốt quyết toán', AwaitingPayment: 'Chờ thanh toán chuyển cây',
  Completed: 'Đã hoàn tất', Cancelled: 'Đã hủy', Exception: 'Cần xử lý ngoại lệ' }

export const planStatuses = { Draft: 'Bản nháp', Submitted: 'Chờ duyệt', Returned: 'Cần chỉnh sửa', Approved: 'Đã duyệt' }

export const estimateStatuses = { Offered: 'Chờ xác nhận', Accepted: 'Đã xác nhận', Expired: 'Đã hết hạn', Cancelled: 'Đã hủy', Declined: 'Đã từ chối' }

export const declineCategories = { NO_DEMAND: 'Không còn nhu cầu chuyển đổi cây trồng', COST: 'Chi phí chuyển đổi chưa hợp lý',
  EQUIPMENT: 'Phương án thiết bị chưa phù hợp', OTHER: 'Lý do khác' }

export const responseActions = { Closed: 'Đã đóng hồ sơ', Reissued: 'Đã phát hành báo giá mới', Reconsult: 'Đã yêu cầu tư vấn lại' }

export const packages = { BASIC: 'Basic', STANDARD: 'Standard', PREMIUM: 'Premium' }

export const actions = ['Giữ nguyên', 'Điều chỉnh vị trí', 'Thu hồi', 'Thay thế', 'Bổ sung']

export const date = value => value?.split('-').reverse().join('/') || 'Chưa đề nghị'

export const cropConversionPath = id => '/app/crop-conversions' + (id ? '/' + id : '')
