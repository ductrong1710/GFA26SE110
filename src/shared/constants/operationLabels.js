export const cultivationActivityLabels = Object.freeze({
  WATERING: 'Tưới nước',
  FERTILIZING: 'Bón phân',
  PESTICIDE: 'Phun thuốc bảo vệ thực vật',
  INSPECTION: 'Kiểm tra',
  OTHER: 'Khác',
})

export const cropConsultationLabels = Object.freeze({
  SUBMITTED: 'Đã gửi báo cáo', CLAIMED: 'Đã tiếp nhận', INFORMATION_REQUESTED: 'Đã yêu cầu bổ sung thông tin',
  OWNER_REPLIED: 'Chủ nông trại đã phản hồi', RECOMMENDED: 'Đã gửi đề xuất', RESOLVED: 'Đã xử lý',
  ASSIGNED: 'Đã phân công', FOLLOW_UP: 'Đã gửi phản hồi', REVIEW_REQUESTED: 'Đã yêu cầu xem xét',
  REOPENED: 'Đã mở lại', REFERRED: 'Đã chuyển tiếp',
})

export const alertTypeLabels = Object.freeze({
  SENSOR_THRESHOLD: 'Vượt ngưỡng cảm biến',
  SENSOR_DATA_TIMEOUT: 'Cảm biến mất kết nối',
  SENSOR_LOW_BATTERY: 'Pin cảm biến yếu',
  MISSION_ERROR: 'Nhiệm vụ bay thất bại',
  GATEWAY_ERROR: 'Lỗi bộ thu dữ liệu',
  GATEWAY_OFFLINE: 'Bộ thu mất kết nối',
  UAV_LOW_BATTERY: 'Pin thiết bị bay yếu',
})

const alertMessages = new Map([
  ['Sensor value is outside the configured threshold.', 'Kết quả đo nằm ngoài ngưỡng đã cấu hình.'],
  ['Sensor channel has not reported valid data within its configured timeout.', 'Kênh cảm biến chưa gửi kết quả hợp lệ trong thời gian chờ đã cấu hình.'],
  ['Sensor battery is below its configured threshold.', 'Mức pin cảm biến thấp hơn ngưỡng đã cấu hình.'],
  ['Gateway has not contacted the backend within the configured timeout.', 'Bộ thu chưa liên lạc với hệ thống trong thời gian chờ đã cấu hình.'],
  ['Gateway reported an error state.', 'Bộ thu đã báo lỗi.'],
  ['UAV battery is below the configured threshold.', 'Mức pin thiết bị bay thấp hơn ngưỡng đã cấu hình.'],
])

export function displayAlertMessage(message) {
  return alertMessages.get(message) ?? message?.replace(/^Mission failed: /, 'Nhiệm vụ bay thất bại: ')
}

export const serviceTypeLabels = Object.freeze({ REPAIR: 'Sửa chữa', MAINTENANCE: 'Bảo trì' })

export const operationHistoryLabels = Object.freeze({
  ACCEPTANCE_RECORDED: 'Đã ghi nhận nghiệm thu',
  CREATED: 'Đã tạo hồ sơ',
  CROP_CONVERSION_COMPLETED: 'Đã hoàn thành chuyển đổi cây trồng',
  CROP_CONVERSION_RESUMED: 'Đã tiếp tục chuyển đổi cây trồng',
  DEVICES_ALLOCATED: 'Đã phân bổ thiết bị',
  DEVICES_RECEIVED: 'Đã nhận thiết bị',
  DEVICE_REPLACED: 'Đã thay thế thiết bị',
  ELECTRONIC_RENTAL_RENEWED: 'Đã gia hạn hợp đồng điện tử',
  EXTENDED: 'Đã gia hạn',
  FLIGHT_RECORDED: 'Đã ghi nhận chuyến bay',
  OPENED: 'Đã mở cảnh báo',
  PAYMENT_CONFIRMED: 'Đã xác nhận thanh toán',
  PLAN_APPROVED: 'Đã duyệt phương án',
  PLAN_EXECUTED: 'Đã thực hiện phương án',
  PLAN_PROPOSED: 'Đã đề xuất phương án',
  PLAN_REJECTED: 'Đã từ chối phương án',
  QUOTE_ACCEPTED: 'Đã chấp nhận báo giá',
  REASSIGNED: 'Đã phân công lại',
  STARTED: 'Đã bắt đầu',
  STOCK_ISSUED: 'Đã xuất kho',
  STOCK_RETURNED: 'Đã trả lại đề nghị xuất kho',
  STOCK_SUBMITTED: 'Đã gửi đề nghị xuất kho',
  SUPPLEMENT_ACTIVATED: 'Đã kích hoạt thuê bổ sung',
  UPLOAD_STARTED: 'Đã bắt đầu tải lên',
  ZONE_EXPANSION_ACTIVATED: 'Đã kích hoạt thuê cho khu vực mới',
})

export const deviceTypeLabels = Object.freeze({
  SENSOR: 'Cảm biến',
  SENSOR_NODE: 'Nút cảm biến',
  GATEWAY: 'Bộ thu dữ liệu',
  UAV: 'Thiết bị bay',
})

export const missionEventLabels = Object.freeze({
  GROUND_FINISHED: 'Đã đối soát kết quả thu thập mặt đất',
  DOWNLOADED: 'Bộ thu đã tải nhiệm vụ',
  CREATED: 'Đã tạo nhiệm vụ',
  UPDATED: 'Đã cập nhật kế hoạch bay',
  STARTED: 'Đã bắt đầu nhiệm vụ',
  LAUNCH_APPROVED: 'Đã duyệt khởi hành',
  LAUNCH_CONSUMED: 'Bộ thu đã tiếp nhận yêu cầu khởi hành',
  MANUAL_COMPLETION: 'Hoàn thành theo xác nhận tại hiện trường',
  OPERATIONAL_NOTE: 'Ghi chú vận hành',
})

const missionMessages = new Map([
  ['Mission created.', 'Đã tạo nhiệm vụ bay.'],
  ['Mission plan updated.', 'Đã cập nhật kế hoạch bay.'],
  ['Mission scheduled.', 'Đã lên lịch nhiệm vụ bay.'],
  ['Aircraft readiness and clear flight area confirmed for the current gateway session.',
    'Đã xác nhận thiết bị bay sẵn sàng và khu vực bay thông thoáng cho phiên kết nối hiện tại.'],
  ['Gateway accepted the scheduled launch once; takeoff is not yet confirmed.',
    'Bộ thu đã tiếp nhận lệnh khởi hành theo lịch. Đang chờ xác nhận cất cánh.'],
])

export function displayMissionMessage(message, statusLabel) {
  const status = message?.match(/^Mission changed to ([A-Z_]+)\.$/)?.[1]
  if (status) return 'Trạng thái nhiệm vụ đã chuyển thành: ' + statusLabel(status) + '.'
  return missionMessages.get(message)
    ?? message?.replace(/^Technical flight for rental retrieval #(\d+)\.$/, 'Chuyến bay kỹ thuật cho chuyến thu hồi thiết bị #$1.')
}

export const waypointActionLabels = Object.freeze({
  TAKEOFF: 'Cất cánh',
  MOVE: 'Di chuyển',
  COLLECT: 'Thu thập',
  COLLECT_SENSOR: 'Thu thập dữ liệu cảm biến',
  WAIT: 'Chờ',
  HOLD: 'Giữ vị trí',
  RETURN_HOME: 'Quay về điểm xuất phát',
  LAND: 'Hạ cánh',
})
