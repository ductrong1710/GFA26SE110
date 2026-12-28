import PaymentStatus from './PaymentStatus'
import { rentalPaymentLabels as paymentLabels } from './RentalPaymentLink'
import { SectionCard } from '../../../shared/ui'
import { formatVnd } from '../../../shared/utils/display'
import { emailLabels } from '../constants/depositPayment.js'
import { date } from '../utils/depositDate.js'
import './deposit-history.css'

export function EmailHistory({ attempts }) {
  if (!attempts?.length) return null
  return <SectionCard title="Lịch sử gửi email">
    {attempts.map(item => <div className="deposit-event deposit-mail" data-status={item.status} key={item.id}>
      <div><strong>{item.recipient}</strong><small>Giao dịch #{item.orderCode} · {date(item.sentAt ?? item.requestedAt)}</small></div>
      <div><span>{emailLabels[item.status]}</span>{item.error && <small>{item.error}</small>}</div>
    </div>)}
  </SectionCard>
}

export function TransactionHistory({ item }) {
  return <div className="deposit-event" data-status={item.status}>
    <div>{item.amountVnd != null && <strong>{formatVnd(item.amountVnd)}</strong>}<small>Giao dịch <span>#{item.orderCode}</span></small></div>
    <div>
      <PaymentStatus status={item.status} label={paymentLabels[item.status] ?? 'Không xác định'} />
      {item.paidAt ? <small>Thanh toán lúc {date(item.paidAt)}</small>
        : item.status === 'CANCELLED' && item.verifiedAt ? <small>Hủy lúc {date(item.verifiedAt)}</small>
        : item.expiresAt && ['PENDING', 'EXPIRED'].includes(item.status) ? <small>Hết hạn lúc {date(item.expiresAt)}</small>
        : item.createdAt && <small>Tạo lúc {date(item.createdAt)}</small>}
    </div>
  </div>
}
