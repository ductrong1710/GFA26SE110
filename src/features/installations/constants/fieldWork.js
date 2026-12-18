import { API_TIMEOUT } from '../../../app/config/api.js'

// Device status verifies the installation, current configuration and bootstrap scope on each read.
export const setupStatusTimeout = Math.max(API_TIMEOUT, 30_000)

// Saving wiring or confirming the Pi can provision several ESP boards in the same transaction.
export const setupWriteTimeout = Math.max(API_TIMEOUT, 60_000)

export const actions = {
  depart: 'Bắt đầu di chuyển', arrive: 'Xác nhận đến nơi', 'start-installation': 'Bắt đầu lắp đặt',
  'start-return': 'Bắt đầu quay về', 'finish-return': 'Xác nhận đã về trụ sở',
}

export const reportStatus = { PENDING: 'Chờ quản trị viên xử lý', APPROVED: 'Đã xác nhận', RETURNED: 'Cần chỉnh sửa' }

export const button = 'app-ui-button'

export const primary = button + ' app-ui-button--primary'

export const stockReturnLabels = { good: 'Mang về, còn tốt', damaged: 'Mang về, bị hỏng', missing: 'Chưa thu hồi' }
