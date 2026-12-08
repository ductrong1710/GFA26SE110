const messages = {
  0: 'Không thể kết nối đến hệ thống. Vui lòng thử lại.',
  400: 'Vui lòng kiểm tra thông tin đã nhập.',
  401: 'Vui lòng đăng nhập để tiếp tục.',
  403: 'Bạn không có quyền truy cập.',
  404: 'Không tìm thấy mục được yêu cầu.',
  409: 'Dữ liệu đã thay đổi hoặc xung đột với hồ sơ hiện tại. Vui lòng kiểm tra lại.',
  413: 'Tệp hoặc dữ liệu gửi lên vượt quá giới hạn cho phép.',
  422: 'Vui lòng kiểm tra thông tin đã nhập.',
  429: 'Có quá nhiều yêu cầu. Vui lòng thử lại sau.',
}

const genericFailure = 'Không thể hoàn tất yêu cầu. Vui lòng thử lại.'
export const expiredSessionMessage = 'Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại.'
export const timeoutMessage = 'Hệ thống phản hồi quá chậm. Vui lòng thử lại.'

const knownMessages = new Map([
  ['internal server error', genericFailure],
  ['an unexpected error occurred', genericFailure],
  ['unauthorized', messages[401]],
  ['forbidden', messages[403]],
  ['access denied', messages[403]],
  ['administrator access required', messages[403]],
  ['not found', messages[404]],
  ['bad request', messages[400]],
  ['validation failed', messages[400]],
  ['invalid request', messages[400]],
  ['request failed', genericFailure],
  ['failed to fetch', messages[0]],
  ['network error', messages[0]],
  ['invalid email or password', 'Email hoặc mật khẩu không đúng.'],
  ['the code is already registered for this resource', 'Mã này đã được đăng ký.'],
  ['choose an active farm', 'Vui lòng chọn nông trại đang hoạt động.'],
  ['zone must belong to the requested farm', 'Khu vực phải thuộc nông trại đã chọn.'],
  ['mission not found', 'Không tìm thấy nhiệm vụ bay.'],
  ['video not found', 'Không tìm thấy video.'],
  ['video file is unavailable', 'Tệp video hiện không khả dụng.'],
  ['upload is incomplete', 'Chưa tải lên đầy đủ tệp.'],
  ['flight must be completed before results are delivered', 'Chuyến bay phải hoàn thành trước khi bàn giao kết quả.'],
  ['a failure reason is required', 'Vui lòng nhập lý do nhiệm vụ bay thất bại.'],
  ['mission farm must be active', 'Nông trại phải đang hoạt động để thực hiện nhiệm vụ bay.'],
  ['mission zone not found', 'Không tìm thấy khu vực của nhiệm vụ bay.'],
  ['name is required', 'Vui lòng nhập tên.'],
  ['email is required', 'Vui lòng nhập địa chỉ email.'],
  ['no response within the collection window', 'Không nhận được phản hồi trong thời gian thu thập.'],
  ['gateway cache could not accept the payload', 'Bộ nhớ tạm của bộ thu không nhận được dữ liệu.'],
  ['boundary must be a polygon with one exterior ring', 'Ranh giới phải là một đa giác có một đường bao ngoài.'],
  ['boundary coordinates must contain valid longitude and latitude', 'Các điểm ranh giới phải có kinh độ và vĩ độ hợp lệ.'],
  ['boundary needs at least three distinct vertices, without repeated corners', 'Ranh giới cần ít nhất ba đỉnh khác nhau và không được lặp đỉnh.'],
  ['boundary must have non-zero area and must not intersect itself', 'Ranh giới phải có diện tích lớn hơn 0 và không được tự cắt.'],
  ['boundary vertices are collinear', 'Các đỉnh ranh giới không được cùng nằm trên một đường thẳng.'],
  ['complete every point: latitude must be -90 to 90 and longitude -180 to 180', 'Nhập đủ tọa độ cho từng điểm. Vĩ độ từ −90 đến 90, kinh độ từ −180 đến 180.'],
])

const vietnamese = /[À-ÖØ-öø-ÿĐđẠ-ỹ]/u
const normalize = message => message.trim().replace(/[.!]+$/, '').toLowerCase()

function translateMessage(message) {
  if (typeof message !== 'string' || !message.trim()) return ''
  return knownMessages.get(normalize(message)) ?? (vietnamese.test(message) ? message.trim() : '')
}

function translateValidation({ field, message } = {}) {
  const translated = translateMessage(message)
  if (translated || typeof message !== 'string') return translated
  const passwordLength = /^Password must be at least (\d+) characters\.?$/i.exec(message.trim())
  if (passwordLength) return `Mật khẩu phải có ít nhất ${passwordLength[1]} ký tự.`
  const fieldName = typeof field === 'string' ? field.split('.').at(-1).toLowerCase() : undefined
  const label = ({ name: 'tên', fullname: 'họ và tên', email: 'email', phone: 'số điện thoại',
    phonenumber: 'số điện thoại', password: 'mật khẩu', address: 'địa chỉ', code: 'mã' })[fieldName]
  if (/\brequired\b|must not be empty|cannot be empty/i.test(message)) {
    return label ? `Vui lòng nhập ${label}.` : 'Vui lòng nhập đầy đủ các trường bắt buộc.'
  }
  if (/valid email|invalid email|not a valid e-mail/i.test(message)) return 'Vui lòng nhập địa chỉ email hợp lệ.'
  return ''
}

export function localizeApiErrors(errors) {
  if (!Array.isArray(errors)) return []
  return errors.filter(item => item && typeof item === 'object').map(item => ({
    ...item,
    message: translateValidation(item) || messages[400],
  }))
}

export function getApiErrorMessage(status, payload) {
  if (status >= 500) return genericFailure
  const details = [400, 422].includes(status) && Array.isArray(payload?.errors)
    ? payload.errors.filter(item => item && typeof item === 'object').map(translateValidation).filter(Boolean)
    : []
  const translated = translateMessage(typeof payload === 'string' ? payload : payload?.message ?? payload?.title)
  if (details.length) {
    if (translated && translated !== messages[status]) details.unshift(translated)
    return [...new Set(details)].join(' ')
  }
  return translated || messages[status] || genericFailure
}

export function getErrorMessage(error) {
  return translateMessage(typeof error === 'string' ? error : error?.message)
    || (error?.status === undefined ? genericFailure : messages[error.status] ?? genericFailure)
}
