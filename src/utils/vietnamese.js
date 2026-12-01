// Presentation labels only. Never use these values in API payloads or permission checks.
export const statusLabels = Object.freeze({
  UNKNOWN: 'Chưa xác định', ACTIVE: 'Đang hoạt động', INACTIVE: 'Ngừng hoạt động', ONLINE: 'Đang kết nối', OFFLINE: 'Mất kết nối',
  SUCCESS: 'Thành công', SUCCESSFUL: 'Thành công', FAILED: 'Thất bại', ERROR: 'Lỗi', COMPLETED: 'Hoàn tất', CLOSED: 'Đã đóng', RESOLVED: 'Đã xử lý',
  COLLECTED: 'Đã thu thập', ACCEPTED: 'Đã nhận việc', READY: 'Sẵn sàng', SCHEDULED: 'Đã xếp lịch', IN_PROGRESS: 'Đang thực hiện', RUNNING: 'Đang chạy',
  SYNCING: 'Đang đồng bộ', SYNCED: 'Đã đồng bộ', SYNCHRONIZED: 'Đã đồng bộ', INFO: 'Thông tin', ACKNOWLEDGED: 'Đã tiếp nhận', DUPLICATE: 'Trùng lặp',
  PROCESSING: 'Đang xử lý', PENDING: 'Đang chờ', PARTIAL: 'Một phần', WARNING: 'Cảnh báo', LOW_BATTERY: 'Pin yếu', MAINTENANCE: 'Bảo trì', OPEN: 'Đang mở',
  CRITICAL: 'Nghiêm trọng', TIMEOUT: 'Quá thời gian chờ', REJECTED: 'Đã từ chối', DRAFT: 'Bản nháp', CANCELLED: 'Đã hủy', SKIPPED: 'Đã bỏ qua',
  UNASSIGNED: 'Chờ phân công', ASSIGNED: 'Đã phân công', REWORK: 'Cần làm lại', REPORT_SUBMITTED: 'Đã gửi báo cáo', OWNER_CONFIRMED: 'Chủ nông trại đã xác nhận',
  PROPOSED: 'Đã đề xuất', AWAITING_OWNER: 'Chờ chủ nông trại duyệt', APPROVED: 'Đã duyệt', EXECUTED: 'Đã thực hiện', APPLIED: 'Đã nghiệm thu', SUPERSEDED: 'Đã có bản thay thế',
  REQUESTED: 'Đã yêu cầu', RECEIVED: 'Đã nhận', CONSUMED: 'Đã sử dụng', RETURNED: 'Đã trả lại', CONFIRMED: 'Đã xác nhận', ENDED: 'Đã kết thúc',
  READ: 'Đã đọc', UNREAD: 'Chưa đọc', SENT: 'Đã gửi', QUEUED: 'Đang xếp hàng', DISABLED: 'Đã tắt', ENABLED: 'Đang bật', REVOKED: 'Đã thu hồi',
  REPAIR: 'Sửa chữa', REPLACEMENT: 'Thay thiết bị', INSTALLATION: 'Lắp đặt', SERVICE: 'Dịch vụ', SENSOR: 'Cảm biến', SENSOR_NODE: 'Cảm biến',
  UAV: 'Thiết bị bay', GATEWAY: 'Bộ thu dữ liệu', DEVICE: 'Thiết bị', COMPONENT: 'Linh kiện', LABOR: 'Công sửa chữa', TRAVEL: 'Đi lại',
  TAKEOFF: 'Cất cánh', LAND: 'Hạ cánh', RETURN_HOME: 'Quay về', MOVE: 'Di chuyển', HOLD: 'Dừng chờ', COLLECT: 'Thu thập', COLLECT_SENSOR: 'Thu dữ liệu cảm biến',
  GPS: 'GPS', RELATIVE: 'Tọa độ tương đối', NEW: 'Mới', PENDING_REVIEW: 'Chờ duyệt', SUBMITTED: 'Đã gửi', IN_REVIEW: 'Đang xét duyệt',
  DOCUMENTATION: 'Bổ sung hồ sơ', ADDITIONAL_WORK: 'Công việc bổ sung', DECLINED: 'Đã từ chối', REASSIGNED: 'Đã phân công lại',
  WATERING: 'Tưới nước', FERTILIZING: 'Bón phân', PESTICIDE: 'Phun thuốc', INSPECTION: 'Kiểm tra', OTHER: 'Khác',
  CREATED: 'Đã tạo', STARTED: 'Đã bắt đầu', REOPENED: 'Đã mở lại', DEVICE_REPLACED: 'Đã thay thiết bị',
  PLAN_PROPOSED: 'Đã đề xuất phương án', PLAN_APPROVED: 'Đã duyệt phương án', PLAN_REJECTED: 'Đã từ chối phương án', PLAN_EXECUTED: 'Đã thực hiện phương án',
  OWNER_QUOTE_APPROVED: 'Chủ nông trại đã duyệt chi phí', OWNER_QUOTE_REJECTED: 'Chủ nông trại đã từ chối chi phí',
  SUPPLY_REQUESTED: 'Đã yêu cầu vật tư', SUPPLY_APPROVED: 'Đã duyệt cấp vật tư', SUPPLY_REJECTED: 'Đã từ chối cấp vật tư', SUPPLY_RECEIVED: 'Đã nhận vật tư', SUPPLY_RETURNED: 'Đã trả vật tư',
  RESCHEDULE_REQUESTED: 'Đã yêu cầu đổi lịch', RESCHEDULE_APPROVED: 'Đã duyệt đổi lịch', RESCHEDULE_REJECTED: 'Đã từ chối đổi lịch', MAINTENANCE_GENERATED: 'Đã tạo việc bảo trì định kỳ',
  ALERT_OPEN: 'Cảnh báo mới', ALERT_RESOLVED: 'Cảnh báo đã xử lý', ALERT_ACKNOWLEDGED: 'Cảnh báo đã tiếp nhận',
  MISSION_COMPLETED: 'Nhiệm vụ hoàn tất', MISSION_FAILED: 'Nhiệm vụ thất bại', MISSION_PARTIAL: 'Nhiệm vụ hoàn tất một phần',
  INSTALLATION_APPROVED: 'Lắp đặt đã duyệt', INSTALLATION_ASSIGNED: 'Lắp đặt đã phân công', MAINTENANCE_CLOSED: 'Bảo trì đã đóng', REPAIR_CLOSED: 'Sửa chữa đã đóng',
  SENSOR_THRESHOLD: 'Cảm biến vượt ngưỡng', SENSOR_DATA_TIMEOUT: 'Quá hạn nhận dữ liệu cảm biến', SENSOR_LOW_BATTERY: 'Cảm biến sắp hết pin',
  GATEWAY_ERROR: 'Bộ thu dữ liệu gặp lỗi', GATEWAY_OFFLINE: 'Bộ thu dữ liệu mất kết nối', UAV_LOW_BATTERY: 'Thiết bị bay sắp hết pin', MISSION_ERROR: 'Nhiệm vụ gặp lỗi',
  NOTE_ADDED: 'Đã thêm ghi chú', WEB: 'Trong ứng dụng', EMAIL: 'Email', EXPIRED: 'Đã hết hạn', LEGACY: 'Dữ liệu từ phiên bản trước',
  CLAIMED: 'Đã tiếp nhận', FOLLOW_UP: 'Theo dõi', SURVEY_RECORDED: 'Đã ghi khảo sát', CUSTOMER_BOUND: 'Đã liên kết khách hàng', PROPOSAL_CREATED: 'Đã tạo phương án',
  PLAN_CONFIRMED: 'Đã xác nhận phương án', DEPOSIT_CONFIRMED: 'Đã xác nhận đặt cọc', INSTALLATION_SUBMITTED: 'Đã gửi hồ sơ lắp đặt', INSTALLATION_RETURNED: 'Đã trả hồ sơ lắp đặt', CHANNEL_CHANGED: 'Đã đổi kênh tư vấn',
  RETURN_REQUESTED: 'Đã yêu cầu trả hồ sơ', RETURN_APPROVED: 'Đã duyệt trả hồ sơ', RETURN_REJECTED: 'Đã từ chối trả hồ sơ',
  AWAITING_INFORMATION: 'Chờ bổ sung thông tin', INFORMATION_REQUESTED: 'Đã yêu cầu bổ sung', OWNER_REPLIED: 'Chủ nông trại đã phản hồi', RECOMMENDED: 'Đã gửi khuyến nghị', REVIEW_REQUESTED: 'Đã yêu cầu xem xét', REFERRED: 'Đã chuyển hỗ trợ',
  WAITING_ADMIN: 'Chờ quản trị viên', DEVICES_ALLOCATED: 'Đã cấp thiết bị', WARRANTY: 'Bảo hành', RETURN: 'Trả thiết bị', CONTACT: 'Liên hệ',
  CHARGING: 'Đang sạc', INVALID: 'Không hợp lệ', SIMULATOR: 'Mô phỏng', TELLO: 'Tello', RASPBERRY_PI: 'Raspberry Pi',
  ESP32: 'ESP32', MOBILE_COMPUTER: 'Máy tính di động', OPERATIONAL_NOTE: 'Ghi chú vận hành', MANUAL_COMPLETION: 'Xác nhận hoàn tất thủ công', UPDATED: 'Đã cập nhật', SENSORNODE: 'Cảm biến',
})

export function displayStatus(value) {
  if (!value) return 'Chưa xác định'
  return statusLabels[String(value).trim().toUpperCase().replace(/[\s-]+/g, '_')] ?? 'Chưa xác định'
}

export function relativeMinutes(minutes) {
  if (minutes < 1) return 'Vừa xong'
  if (minutes < 60) return `${minutes} phút trước`
  return `${Math.floor(minutes / 60)} giờ trước`
}

const apiMessages = {
  'Invalid email or password.': 'Email hoặc mật khẩu không đúng.',
  'Validation failed.': 'Thông tin chưa hợp lệ. Vui lòng kiểm tra các trường đã nhập.',
  'Resource not found.': 'Không tìm thấy dữ liệu.',
  'The request could not be completed.': 'Không thể hoàn tất yêu cầu.',
  'An unexpected error occurred.': 'Hệ thống gặp lỗi. Vui lòng thử lại sau.',
  'Invalid request.': 'Yêu cầu chưa hợp lệ.',
  'Access denied.': 'Bạn không có quyền thực hiện thao tác này.',
  'Request rejected.': 'Yêu cầu bị từ chối.',
  'Farm not found.': 'Không tìm thấy nông trại.',
  'Name is required.': 'Vui lòng nhập tên.',
  'Email is required.': 'Vui lòng nhập email.',
  'A note up to 2000 characters is required.': 'Vui lòng nhập ghi chú, tối đa 2.000 ký tự.',
  'Start accepted work before continuing.': 'Hãy nhận và bắt đầu công việc trước khi tiếp tục.',
  'Return visit awaits administrator review.': 'Yêu cầu quay lại đang chờ quản trị viên xét duyệt.',
  'At most 100 quote lines.': 'Báo giá có tối đa 100 dòng.',
  'Invalid quote line.': 'Dòng báo giá chưa hợp lệ. Kiểm tra loại chi phí, số lượng và lý do.',
  'Admin must specify a price when no catalog price exists.': 'Quản trị viên cần nhập giá cho mục chưa có giá niêm yết.',
  'Explicit Admin prices are required for lines without catalog pricing.': 'Quản trị viên cần chốt giá cho các dòng chưa có giá niêm yết.',
  'Valid line name and nonnegative price with at most two decimals required.': 'Nhập tên khoản phí và giá không âm, tối đa hai chữ số thập phân.',
  'Quote exceeds supported amount.': 'Tổng báo giá vượt giới hạn hệ thống hỗ trợ.',
  'Choose a handling type and quote lines.': 'Chọn phương án xử lý và các dòng báo giá.',
  'Replacement requires exactly one device; repair/maintenance keeps the current device.': 'Thay thế cần chọn đúng một thiết bị mới. Sửa chữa và bảo trì giữ thiết bị hiện tại.',
  'There is no current unexecuted plan matching supersedesId.': 'Không tìm thấy phương án chưa thực hiện cần thay thế. Vui lòng tải lại.',
  'Specify the current plan to replace it.': 'Vui lòng chọn phương án hiện hành cần thay thế.',
  'Return received materials before revising the plan.': 'Cần trả vật tư đã nhận trước khi sửa phương án.',
  'Equipment is no longer assigned.': 'Thiết bị không còn thuộc hợp đồng đang sử dụng.',
  'Choose an available replacement device in the correct farm scope.': 'Chọn thiết bị thay thế còn khả dụng thuộc đúng nông trại.',
  'Review only the current proposed version.': 'Chỉ được xét duyệt phiên bản phương án hiện hành đang đề xuất.',
  'Only an Admin-reviewed charge awaiting your decision can be confirmed.': 'Chỉ được xác nhận báo giá đã được quản trị viên duyệt và đang chờ quyết định của bạn.',
  'The current technician must accept the assignment before executing work.': 'Kỹ thuật viên hiện được giao phải nhận việc trước khi thực hiện.',
  'Received materials must match the approved plan and be unused.': 'Vật tư đã nhận phải đúng phương án được duyệt và chưa được sử dụng.',
}

export function apiMessage(message, status = 0) {
  if (apiMessages[message]) return apiMessages[message]
  if (typeof message === 'string' && /[À-ỹ]/.test(message)) return message
  const passwordLength = /^Password must be at least (\d+) characters\.$/.exec(message ?? '')
  if (passwordLength) return `Mật khẩu phải có ít nhất ${passwordLength[1]} ký tự.`
  if (/revision|changed|stale/i.test(message ?? '')) return 'Dữ liệu đã thay đổi. Tải lại và kiểm tra trước khi gửi lại.'
  if (/overlap|calendar|schedule conflict/i.test(message ?? '')) return 'Lịch bị trùng. Vui lòng chọn thời gian hoặc người phụ trách khác.'
  if (/already.*email|email.*already/i.test(message ?? '')) return 'Địa chỉ email đã được sử dụng.'
  if (/password/i.test(message ?? '') && status === 400) return 'Mật khẩu chưa đáp ứng yêu cầu. Vui lòng kiểm tra lại.'
  return ({
    400: 'Thông tin chưa hợp lệ. Vui lòng kiểm tra các trường bắt buộc và định dạng.',
    401: 'Phiên đăng nhập không hợp lệ. Vui lòng đăng nhập lại.',
    403: 'Bạn không có quyền thực hiện thao tác này.',
    404: 'Không tìm thấy dữ liệu được yêu cầu.',
    409: 'Không thể cập nhật do dữ liệu hoặc trạng thái đã thay đổi. Tải lại để kiểm tra.',
    422: 'Chưa đủ điều kiện thực hiện. Kiểm tra trạng thái công việc, phê duyệt và thông tin liên quan.',
    429: 'Bạn thao tác quá nhanh. Vui lòng đợi một lát rồi thử lại.',
  })[status] ?? 'Không thể hoàn tất yêu cầu. Vui lòng thử lại.'
}
