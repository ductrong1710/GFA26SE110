import { displayVietnameseTime } from '../../../shared/utils/display'

export const endpoint = '/api/zone-expansions'

export const zoneExpansionPath = id => '/app/zone-expansions/' + id

export const statusLabels = {
  Survey: 'Đang tư vấn và khảo sát', EstimatedQuote: 'Chờ xác nhận báo giá dự kiến',
  QuoteClosed: 'Báo giá đã đóng', Installation: 'Đang triển khai lắp đặt',
  FinalQuote: 'Chờ xác nhận báo giá chính thức', AwaitingPayment: 'Chờ thanh toán',
  Paid: 'Đã thanh toán, chờ kích hoạt', Activated: 'Đã kích hoạt', Exception: 'Cần đối soát',
  ContractExpired: 'Hợp đồng chính đã hết hạn',
}

export const date = value => value ? displayVietnameseTime(value) : '—'

export const day = value => value?.split('-').reverse().join('/') || '—'

export const term = (months, days) => [months ? months + ' tháng' : '', days ? days + ' ngày' : ''].filter(Boolean).join(' ')

export const packageLabels = { NONE: 'Không mua', BASIC: 'Basic', STANDARD: 'Standard', PREMIUM: 'Premium' }
