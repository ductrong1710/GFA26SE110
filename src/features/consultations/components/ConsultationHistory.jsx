import Icon from '../../../shared/components/Icon'
import { vietnamDateTimeInput } from '../../../shared/utils/display'
import { channelLabels, unknownName } from '../constants/consultationStatus.js'

const actionLabels = {
  RENTAL_ADJUSTMENT_REQUESTED: 'Đã ghi nhận yêu cầu điều chỉnh phương án thuê',
  SUBMITTED: 'Đã gửi yêu cầu', CLAIMED: 'Đã nhận yêu cầu', FOLLOW_UP: 'Đã ghi nhận kết quả theo dõi',
  SURVEY_RECORDED: 'Đã ghi nhận khảo sát', CUSTOMER_BOUND: 'Đã liên kết nông trại của khách hàng',
  PROPOSAL_CREATED: 'Đã tạo phương án thiết bị', PLAN_CONFIRMED: 'Đã xác nhận phương án',
  DEPOSIT_CONFIRMED: 'Đã xác nhận tiền đặt cọc', INSTALLATION_SUBMITTED: 'Đã gửi hồ sơ lắp đặt',
  INSTALLATION_APPROVED: 'Đã duyệt hồ sơ lắp đặt', INSTALLATION_RETURNED: 'Đã trả hồ sơ để chỉnh sửa',
  ASSIGNED: 'Đã phân công kỹ sư', REASSIGNED: 'Đã phân công lại', RETURN_REQUESTED: 'Đã xin trả hồ sơ',
  RETURN_APPROVED: 'Đã duyệt trả hồ sơ', RETURN_REJECTED: 'Đã từ chối trả hồ sơ', CLOSED: 'Đã đóng hồ sơ',
  CANCEL_REQUESTED: 'Đã yêu cầu kết thúc tư vấn', CANCEL_APPROVED: 'Đã xác nhận kết thúc tư vấn', CANCEL_REJECTED: 'Đã từ chối kết thúc tư vấn',
  PROCESSING_CHANNEL_SELECTED: 'Đã chọn hình thức xử lý',
  SITE_VISIT_DEPARTED: 'Kỹ sư đã bắt đầu di chuyển',
  SITE_VISIT_ARRIVED: 'Kỹ sư đã đến trang trại',
  SITE_VISIT_SURVEY_STARTED: 'Kỹ sư đã bắt đầu khảo sát tại vườn',
  SURVEY_REPORT_SUBMITTED: 'Đã gửi báo cáo khảo sát',
  SURVEY_REPORT_APPROVED: 'Đã duyệt báo cáo khảo sát',
  SURVEY_REPORT_RETURNED: 'Đã yêu cầu chỉnh sửa báo cáo khảo sát',
  SITE_VISIT_COMPLETED: 'Đã xác nhận hoàn thành khảo sát tại vườn',
  CHANNEL_CHANGED: 'Đã thay đổi hình thức tư vấn',
  ASSIGNMENT_ACCEPTED: 'Kỹ sư đã tiếp nhận', ASSIGNMENT_REJECTED: 'Kỹ sư đã từ chối',
  ASSIGNMENT_REPLACED: 'Đã hủy lượt phân công để thay kỹ sư',
  ASSIGNMENT_EXPIRED: 'Lượt phân công đã tự động hết hạn',
}

const historyIcons = { SUBMITTED: 'send', ASSIGNED: 'userCheck', REASSIGNED: 'swap', CHANNEL_CHANGED: 'refresh' }

const historyChannels = { UNSPECIFIED: 'Chưa xác định', ONLINE: 'Tư vấn trực tuyến', ON_SITE: 'Tư vấn tại vườn' }

export function historyTime(value) {
  const local = vietnamDateTimeInput(value)
  return local ? `${local.slice(0, 10).split('-').reverse().join('/')} ${local.slice(11)}` : 'Không có dữ liệu'
}

function historyNotes(item) {
  switch (item.action) {
    case 'ASSIGNED':
      return <>Kỹ sư được phân công: {item.assignedEngineerName || unknownName}</>
    case 'REASSIGNED':
      return <>Từ: {item.previousEngineerName || unknownName}<br />Sang: {item.assignedEngineerName || unknownName}</>
    case 'ASSIGNMENT_EXPIRED':
      return <>Kỹ sư hết hạn: {item.actorName || unknownName}{item.notes ? <><br />{item.notes}</> : null}</>
    case 'PROCESSING_CHANNEL_SELECTED': return channelLabels[item.notes] ?? ''
    case 'CHANNEL_CHANGED': {
      const [before, after] = item.notes?.split(/\s*->\s*/) ?? []
      return `${historyChannels[before] ?? unknownName} → ${historyChannels[after] ?? unknownName}`
    }
    case 'CUSTOMER_BOUND':
      return item.notes?.startsWith('Chủ nông trại liên kết #') ? <>Chủ nông trại: {item.linkedOwnerName || unknownName}</> : item.notes
    default:
      return item.notes
  }
}

export function ConsultationHistory({ row, admin = false }) {
  const history = admin ? [...row.history].reverse() : row.history
  return <>
    {history.length ? <ol className="consultation-history__timeline">
      {history.map(item => {
        const system = item.action === 'ASSIGNMENT_EXPIRED' ||
          (item.userId == null && !item.actorName && ['CUSTOMER_BOUND', 'INSTALLATION_APPROVED'].includes(item.action))
        const actor = item.action === 'SUBMITTED' ? row.customerName : item.actorName
        const details = historyNotes(item)
        return <li key={item.id}>
          <span className="consultation-history__marker"><Icon name={historyIcons[item.action] ?? 'history'} size={16} /></span>
          <div className="consultation-history__event">
            <strong>{item.contactResult === 'SITE_VISIT_WITHDRAWN' ? 'Đã thu hồi đề xuất khảo sát' : actionLabels[item.action] ?? 'Cập nhật yêu cầu'}</strong>
            <p className="consultation-history__meta">
              <time dateTime={item.createdAt}>{historyTime(item.createdAt)}</time>
              <span>{item.action === 'SUBMITTED' ? 'Khách hàng' : 'Thực hiện bởi'}: {system ? 'Hệ thống' : actor || unknownName}</span>
            </p>
            {details && <p>{details}</p>}
            {item.contactResult && item.contactResult !== 'SITE_VISIT_WITHDRAWN' && <p>{item.contactResult}</p>}
            {item.nextAction && <p>{item.nextAction}</p>}
          </div>
        </li>
      })}
    </ol> : <p className="consultation-history__empty">Chưa có lịch sử xử lý.</p>}
  </>
}
