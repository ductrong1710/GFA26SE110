export const supplementLabels = {
  pendingReview: 'Lịch dự kiến chờ duyệt báo cáo',
  waitingReturn: 'Chờ xác nhận về trụ sở',
  waitingStock: 'Chờ bổ sung thiết bị',
  needsScheduling: 'Chờ hẹn lại',
  confirmed: 'Đã chốt lịch mới',
}

export function isSupplementPending(job) {
  return job?.supplementPending || ['pendingReview', 'waitingReturn', 'waitingStock', 'needsScheduling'].includes(job?.supplementStatus) || job?.status === 'WAITING_SUPPLEMENT'
}
