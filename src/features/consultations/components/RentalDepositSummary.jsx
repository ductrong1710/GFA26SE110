import DetailAction from '../../../shared/ui/DetailAction'
import PaymentStatus from '../../payments/components/PaymentStatus'
import { SectionCard } from '../../../shared/ui'
import { formatVnd } from '../../../shared/utils/display'
import { ConsultationFactList } from './ConsultationOverview.jsx'

const rentalPaymentLabels = {
  PENDING: 'Chờ thanh toán',
  CREATING: 'Đang tạo liên kết',
  FAILED: 'Tạo liên kết thất bại',
  LINK_UNCONFIRMED: 'Chưa xác nhận tạo liên kết · Cần đối soát',
  RECONCILIATION_REQUIRED: 'Cần đối soát',
  SUCCEEDED: 'Đã thanh toán',
  EXPIRED: 'Liên kết đã hết hạn',
  CANCELLED: 'Liên kết đã hủy',
  NOT_CREATED: 'Đang chuẩn bị tạo liên kết thanh toán',
  LINK_CREATION_FAILED: 'Tạo liên kết thất bại',
}

const rentalHoldLabels = { Temporary: 'Đang giữ tạm thời', Confirmed: 'Đã xác nhận giữ kho', Released: 'Đã giải phóng kho' }

export function RentalDepositSummary({ proposal }) {
  const deposit = proposal.depositOverview
  const status = proposal.status === 'SUPERSEDED' ? 'Đã được thay thế' : proposal.status === 'CANCELLED' ? 'Đã hủy phương án'
    : proposal.status === 'WAITING_CUSTOMER_RESPONSE' ? 'Chờ phản hồi khách hàng'
      : proposal.status === 'DEPOSIT_CONFIRMED' ? 'Đã thanh toán'
        : rentalPaymentLabels[deposit?.paymentStatus ?? 'NOT_CREATED']
  const fields = [
    ['Tổng tiền thuê thiết bị', formatVnd(deposit?.rentalVnd ?? proposal.rentalTotalVnd)],
    ...((deposit?.cropFlexFeeVnd ?? proposal.cropFlexFeeVnd) > 0 ? [['Tổng phí CropFlex', formatVnd(deposit?.cropFlexFeeVnd ?? proposal.cropFlexFeeVnd)]] : []),
    ['Tỷ lệ đặt cọc đã chốt', deposit?.rateBps == null ? 'Chưa xác lập' : (deposit.rateBps / 100).toLocaleString('vi-VN') + '%'],
    ['Tiền đặt cọc thuê thiết bị', formatVnd(deposit?.depositVnd)],
    ['Thanh toán lần đầu', formatVnd(deposit?.initialPaymentVnd)],
    ['Tiền thuê còn lại', formatVnd(deposit?.remainingVnd)],
    ['Trạng thái thanh toán', ['SUPERSEDED', 'CANCELLED', 'WAITING_CUSTOMER_RESPONSE'].includes(proposal.status)
      ? status : <PaymentStatus status={proposal.status === 'DEPOSIT_CONFIRMED' ? 'SUCCEEDED' : deposit?.paymentStatus} label={status} />],
    ['Trạng thái giữ kho', rentalHoldLabels[deposit?.holdStatus] ?? 'Chưa có lượt giữ kho'],
  ]
  return <SectionCard title="Tóm tắt đặt cọc thuê thiết bị" className="consultation-deposit-summary"
    actions={<DetailAction aria-label="Chi tiết thanh toán" to={`/app/payments/rental-deposits/${proposal.consultationId}/${proposal.id}`} />}>
    <section className="consultation-deposit-summary__cost"><h3>Chi phí</h3><ConsultationFactList fields={fields.slice(0, 6)} /></section>
    <section><h3>Giao dịch</h3><ConsultationFactList fields={fields.slice(6, 7)} /></section>
    <section><h3>Triển khai</h3><ConsultationFactList fields={fields.slice(7)} /></section>
  </SectionCard>
}
