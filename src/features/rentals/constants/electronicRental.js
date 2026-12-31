export const root = '/api/electronic-rentals'

export const path = '/app/rental-contracts/electronic'

export const actionButton = 'app-ui-button'

export const primaryButton = actionButton + ' app-ui-button--primary'

export const consent = 'Tôi xác nhận đã đọc, hiểu và đồng ý với toàn bộ nội dung và các điều khoản của hợp đồng thuê thiết bị.'

export const labels = {
  WAITING_TENANT: 'Cần bổ sung thông tin bên thuê', WAITING_TENANT_REVIEW: 'Chờ duyệt thông tin', TENANT_RETURNED: 'Cần chỉnh sửa thông tin',
  WAITING_DOCUMENT: 'Chờ phát hành hợp đồng', WAITING_SIGNATURE: 'Chờ xác nhận hợp đồng',
  WAITING_INSTALLATION: 'Chờ lắp đặt', INSTALLING: 'Đang triển khai', WAITING_ACCEPTANCE: 'Chờ nghiệm thu',
  ACCEPTANCE_DISPUTED: 'Chờ xử lý phản ánh nghiệm thu', WAITING_BALANCE: 'Chờ thanh toán tiền thuê còn lại',
  ACTIVATION_REQUIRED: 'Cần xử lý kích hoạt', ACTIVE: 'Đang hiệu lực', EXPIRED: 'Hết hạn',
  CANCELLED_AWAITING_RETRIEVAL: 'Đã hủy',
}

export const contractTones = {
  WAITING_TENANT: 'warning', WAITING_TENANT_REVIEW: 'warning', TENANT_RETURNED: 'danger',
  WAITING_DOCUMENT: 'warning', WAITING_SIGNATURE: 'warning', WAITING_INSTALLATION: 'warning',
  INSTALLING: 'info', WAITING_ACCEPTANCE: 'warning', ACCEPTANCE_DISPUTED: 'danger',
  WAITING_BALANCE: 'warning', ACTIVATION_REQUIRED: 'warning', ACTIVE: 'success',
  EXPIRED: 'danger', CANCELLED_AWAITING_RETRIEVAL: 'neutral',
}

export function contractTerm(zones) {
  const months = zones.map(zone => zone.rentalMonths)
  return months.length && months.every(value => Number.isInteger(value) && value > 0)
    ? Math.max(...months) + ' tháng' : '—'
}
