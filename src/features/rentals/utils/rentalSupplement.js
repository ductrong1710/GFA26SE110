import { displayVietnameseTime } from '../../../shared/utils/display'

export const endpoint = '/api/rental-supplements'

export const pagePath = '/app/rental-supplements'

export const states = {
  Submitted: 'Chờ quản trị viên xử lý', Returned: 'Yêu cầu điều chỉnh', Quoted: 'Chờ xác nhận báo phí',
  WaitingServicePayment: 'Chờ thanh toán phí dịch vụ', ReadyForInstallation: 'Chờ phân công kỹ thuật viên',
  WaitingRentalConfirmation: 'Chờ xác nhận chi phí thuê chính thức', WaitingRentalPayment: 'Chờ thanh toán tiền thuê',
  Finalizing: 'Đang hoàn tất hồ sơ và kích hoạt', Activated: 'Đã kích hoạt', Rejected: 'Đã từ chối',
  Cancelled: 'Đã hủy', Exception: 'Cần xử lý ngoại lệ',
}

const jobStates = {
  PENDING_ACCEPTANCE: 'Chờ tiếp nhận', ACCEPTED: 'Đang chuẩn bị thiết bị', STOCK_REVIEW: 'Chờ duyệt xuất kho',
  READY_TO_TRAVEL: 'Sẵn sàng di chuyển', TRAVELING: 'Đang di chuyển', AT_FARM: 'Đang lắp đặt',
  REPORT_SUBMITTED: 'Chờ quản trị viên duyệt báo cáo', AWAITING_CUSTOMER_ACCEPTANCE: 'Chờ khách hàng nghiệm thu',
  AWAITING_ACCEPTANCE_RESOLUTION: 'Chờ xử lý phản ánh', WAITING_SUPPLEMENT: 'Chờ thiết bị thay thế',
  REWORK: 'Cần chỉnh sửa báo cáo', DECLINED: 'Kỹ thuật viên đã từ chối', ACCEPTANCE_EXPIRED: 'Quá hạn tiếp nhận',
}

export const date = value => value ? displayVietnameseTime(value) : '—'

export const consent = 'Tôi đồng ý với thiết bị, số lượng, đơn giá thuê, phí dịch vụ và việc triển khai lắp đặt. Tiền thuê chính thức được tính sau nghiệm thu theo thời gian còn lại của khu vực.'

export const finalConsent = 'Tôi đồng ý với thiết bị đã nghiệm thu, kỳ hạn và tiền thuê chính thức của phiên bản này.'

export const requestStatus = row => row.status === 'ReadyForInstallation' && row.jobStatus ? jobStates[row.jobStatus] ?? states[row.status] : states[row.status]

export function measurements(raw) {
  try { return JSON.parse(raw).join(' · ') } catch { return '' }
}
