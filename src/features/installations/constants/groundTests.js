export const sessionLabels = {
  PREPARED: 'Chờ Raspberry Pi bắt đầu', RUNNING: 'Đang thu mẫu', SYNCING: 'Đang đối soát',
  VERIFIED: 'Đạt kiểm thử mặt đất', FAILED: 'Kiểm thử không đạt', EXPIRED: 'Đã hết hạn',
  CANCELLED: 'Đã hủy', INVALIDATED: 'Phiên mất hiệu lực',
}

export const sensorLabels = {
  NO_DATA: 'Chưa có mẫu', IN_PROGRESS: 'Đang kiểm thử', MISSING_CHANNELS: 'Thiếu kênh đo',
  INVALID_DATA: 'Dữ liệu không hợp lệ', PASSED: 'Đạt', FAILED: 'Không đạt',
  CONFIGURATION_INVALIDATED: 'Cấu hình mất hiệu lực',
}

const reasons = {
  JOB_NOT_INSTALLING: 'Chỉ kiểm thử trong giai đoạn lắp mới.',
  TRIP_NOT_OPEN: 'Kiểm tra chuyến lắp đặt và kỹ thuật viên phụ trách.',
  GROUND_PI_REQUIRED: 'Xác nhận Raspberry Pi chưa ghép UAV trong mục Thiết bị.',
  PI_CREDENTIAL_REQUIRED: 'Kiểm tra đăng ký và thông tin xác thực của Raspberry Pi.',
  GATEWAY_BUSY: 'Raspberry Pi đang có nhiệm vụ hoặc lịch kiểm thử khác.',
  SESSION_ACTIVE: 'Raspberry Pi đang có phiên mở. Tải lại để kiểm tra.',
  CLUSTER_REQUIRED: 'Thiết lập cụm cảm biến ở mục Thiết bị trước khi kiểm thử.',
  TARGET_OUTSIDE_SCOPE: 'Kiểm tra liên kết và cấu hình của các bộ thu đã chọn.',
  CLUSTER_NOT_CURRENT: 'Cấu hình cụm đã thay đổi. Kiểm tra lại đấu nối và lưu cấu hình.',
  FARM_SCOPE_CHANGED: 'Nông trại đã thay đổi phạm vi lắp đặt.',
  ZONE_SCOPE_CHANGED: 'Kiểm tra khu vực của bộ thu và nút cảm biến.',
  REGISTRATION_CHANGED: 'Đăng ký thiết bị không còn hiệu lực.',
  PHYSICAL_FIRMWARE_REQUIRED: 'Cần phần mềm nhúng chạy trên thiết bị thật.',
  FIRMWARE_NOT_CURRENT: 'Kiểm tra lại phiên bản phần mềm nhúng.',
  FIRMWARE_MAPPING_CHANGED: 'Đối chiếu lại phần mềm nhúng và cấu hình thiết bị.',
  SENSOR_MAPPING_CHANGED: 'Kiểm tra lại số sê-ri và loại cảm biến.',
  CHANNEL_MAPPING_CHANGED: 'Kiểm tra các kênh đo bắt buộc của cảm biến.',
  PI_HEARTBEAT_REQUIRED: 'Chưa nhận tín hiệu gần đây từ Raspberry Pi.',
  CAPABILITY_STALE: 'Chờ ESP8266 cập nhật thông tin phần cứng.',
  PI_CLUSTER_ACK_REQUIRED: 'Chờ Raspberry Pi xác nhận cấu hình cụm.',
  FIRMWARE_APPLIED_REQUIRED: 'Chờ ESP8266 xác nhận đã áp dụng cấu hình.',
  SNAPSHOT_CHANGED: 'Thiết bị hoặc cấu hình đã thay đổi. Kiểm tra lại trước khi thử lại.',
  ASSIGNMENT_OR_SCOPE_CHANGED: 'Phân công hoặc phạm vi lắp đặt đã thay đổi.',
  CLOCK_UNSYNCED: 'Đồng bộ lại đồng hồ trên thiết bị.',
  NODE_OFFLINE: 'Kiểm tra kết nối giữa ESP8266 và Raspberry Pi.',
  CONFIGURATION_CHANGED: 'Kiểm tra lại phiên bản cấu hình thiết bị.',
  QUEUE_BLOCKED_BY_OLDER_RECORDS: 'Còn bản ghi cũ chờ đối soát. Không xóa hàng đợi.',
  SENSOR_TIMEOUT: 'Quá thời gian chờ cảm biến. Kiểm tra dây nối và nguồn.',
  STORAGE_FAILURE: 'Kiểm tra bộ nhớ của thiết bị.',
  IDENTITY_MISMATCH: 'Đối chiếu lại danh tính thiết bị đã đăng ký.',
  NO_DATA: 'Không thu được mẫu mới trong phiên.',
  SENSOR_TEST_FAILED: 'Kiểm tra các cảm biến chưa đạt bên dưới trước khi thử lại.',
  SESSION_EXPIRED: 'Đã hết thời gian thu mẫu. Hãy tạo phiên mới.',
  TECHNICIAN_CANCELLED: 'Kỹ thuật viên đã hủy phiên.',
  RETRY_SCOPE_CHANGED: 'Phạm vi đã thay đổi. Tải lại để chọn các bộ thu hiện hành.',
  SESSION_CLOSED: 'Phiên đã đóng. Tải lại kết quả mới nhất.',
  EVIDENCE_SEALED: 'Phiên đã chốt dữ liệu nên không thể hủy.',
}

export const groundReason = code => reasons[code] ?? 'Kiểm tra lại thiết bị và phạm vi lắp đặt.'
export const groundError = error => error.status === 404 ? 'Máy chủ chưa mở kiểm thử mặt đất hoặc không tìm thấy phiên.'
  : error.status === 403 ? 'Bạn không còn quyền kiểm thử công việc này.'
  : reasons[error.cause] ?? reasons[error.message] ?? error.message
export const isOpen = session => !session?.sealedAt && ['PREPARED', 'RUNNING', 'SYNCING'].includes(session?.state)

export const selectedIds = scope => scope.targets.map(target => target.sensorGatewaySerialId).sort((a, b) => a - b)
