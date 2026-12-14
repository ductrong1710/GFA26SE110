import PaymentStatus from './PaymentStatus'
import { rentalPaymentLabels as paymentLabels } from './RentalPaymentLink'
import { SectionCard } from '../../../shared/ui'
import { formatVnd } from '../../../shared/utils/display'
import { emailLabels } from '../constants/depositPayment.js'
import { date } from '../utils/depositDate.js'
import { Facts } from './DepositFacts.jsx'

export function EmailHistory({ attempts }) {
  if (!attempts?.length) return null
  return <SectionCard title="Lịch sử gửi email">
    {attempts.map(item => <Facts key={item.id} fields={[
      ['Giao dịch', '#' + item.orderCode], ['Người nhận', item.recipient], ['Quản trị viên thực hiện', item.adminName],
      ['Yêu cầu lúc', date(item.requestedAt)], ['Máy chủ thư chấp nhận lúc', date(item.sentAt)],
      ['Trạng thái', emailLabels[item.status]], ...(item.error ? [['Thông báo', item.error]] : []),
    ]} />)}
  </SectionCard>
}

export function TransactionHistory({ item }) {
  return <Facts fields={[
    ['Giao dịch', '#' + item.orderCode], ['Trạng thái', <PaymentStatus status={item.status} label={paymentLabels[item.status] ?? 'Không xác định'} />],
    ['Số tiền', formatVnd(item.amountVnd)], ['Tạo lúc', date(item.createdAt)],
    ['Hết hạn', date(item.expiresAt)], ['Thanh toán', date(item.paidAt)],
    [item.status === 'CANCELLED' ? 'Hủy lúc' : 'Đối soát', date(item.verifiedAt)],
  ]} />
}
