import { formatVnd, vietnamDateTimeInput } from '../../../shared/utils/display'
import { useRef, useState } from 'react'
import { QRCode } from 'antd'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { StatusBadge } from '../../../shared/ui'
import Icon from '../../../shared/components/Icon'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import { money, calendarDate } from '../../consultations/utils/visitSchedule.js'
import { payOsLabels } from '../../consultations/constants/visitStatus.js'
import { VisitFact } from '../../consultations/components/VisitFact.jsx'

export const payOsResults = {
  CREATING: 'Giao dịch đang được khởi tạo.',
  PENDING: 'Giao dịch hiện vẫn đang chờ thanh toán.',
  SUCCEEDED: 'PayOS đã xác nhận thanh toán thành công.',
  FAILED: 'Giao dịch thanh toán thất bại.',
  EXPIRED: 'Liên kết thanh toán đã hết hạn.',
  RECONCILIATION_REQUIRED: 'Giao dịch cần được kiểm tra thêm.',
}

export function PayOsDetailsDialog({ attempt, admin, receipt, onClose, historyOnly = false, inline = false }) {
  const closeRef = useRef(null)
  const [copyMessage, setCopyMessage] = useState('')
  const detail = useApiQuery('payos-detail:' + attempt.orderCode + ':' + attempt.status,
    signal => api.request(`/api/payments/payos/${attempt.orderCode}`, { signal }), Boolean(admin && !historyOnly))
  const transaction = detail.data
  const status = attempt.status
  const payment = status === 'SUCCEEDED' && receipt?.source === 'PAYOS' ? receipt : null
  const amount = transaction?.amountVnd ?? attempt.amountVnd
  const paidAt = transaction?.paidAt ?? payment?.paidAt ?? attempt.paidAt
  const reference = transaction?.providerReference || payment?.reference
  const linkId = transaction?.paymentLinkId || attempt.paymentLinkId
  const checkoutUrl = historyOnly || (inline && (status !== 'PENDING' || Date.parse(attempt.expiresAt) <= Date.now())) ? null : transaction?.checkoutUrl || attempt.checkoutUrl
  const qrCode = !historyOnly && status === 'PENDING' && (!inline || checkoutUrl) ? transaction?.qrCode ?? attempt.qrCode : null
  const succeeded = status === 'SUCCEEDED'
  const paymentUrl = /^https:\/\//i.test(checkoutUrl ?? '') ? checkoutUrl : null
  const copy = (value, label) => <button type="button" className="visit-payos-copy" aria-label={'Sao chép ' + label} title={'Sao chép ' + label}
    onClick={async () => {
      try { await navigator.clipboard.writeText(String(value)); setCopyMessage('Đã sao chép ' + label + '.') }
      catch { setCopyMessage('Không thể sao chép. Vui lòng thử lại.') }
    }}><Icon name="clipboard" size={15} /></button>
  const timestamp = value => {
    const local = vietnamDateTimeInput(value)
    if (!local) return '—'
    return <time dateTime={value}><strong>{new Date(value).toLocaleTimeString('vi-VN', {
      timeZone: 'Asia/Ho_Chi_Minh', hour: '2-digit', minute: '2-digit', second: '2-digit', hourCycle: 'h23',
    })}</strong><span>{calendarDate(local.slice(0, 10))}</span></time>
  }
  const inlineTimestamp = value => {
    const local = vietnamDateTimeInput(value)
    return local ? new Date(value).toLocaleTimeString('vi-VN', {
      timeZone: 'Asia/Ho_Chi_Minh', hour: '2-digit', minute: '2-digit', second: '2-digit', hourCycle: 'h23',
    }) + ' · ' + calendarDate(local.slice(0, 10)) : '—'
  }
  if (inline) return <div className="site-payment-details">
    <div className="site-payment-summary">
      <div className="site-payment-summary__main">
        <div><small>Số tiền thanh toán</small><strong>{money(amount)}</strong></div>
        <div className="site-payment-summary__status">
          {succeeded ? <strong><Icon name="check" size={16} /> Đã thanh toán</strong>
            : <StatusBadge status={status} label={payOsLabels[status] ?? 'Không xác định'} />}
          {paidAt && <small>{inlineTimestamp(paidAt)}</small>}
        </div>
      </div>
      {(transaction?.providerAmountVnd != null || transaction?.providerCode) && <dl className="site-payment-fields site-payment-summary__provider">
        {transaction.providerAmountVnd != null && <VisitFact label="Số tiền PayOS ghi nhận">{money(transaction.providerAmountVnd)}</VisitFact>}
        {transaction.providerCode && <VisitFact label="Mã kết quả PayOS">{transaction.providerCode}</VisitFact>}
      </dl>}
    </div>
    {detail.loading && <p role="status">Đang tải chi tiết giao dịch…</p>}
    {detail.error && <p role="alert">Không tải được thông tin bổ sung. <button type="button" className="app-ui-button" onClick={detail.reload}>Thử lại</button></p>}
    <section><h3>Thông tin giao dịch</h3><dl className="site-payment-fields">
      <VisitFact label="Mã đơn PayOS"><span className="visit-payos-copy-row">{attempt.orderCode}{copy(attempt.orderCode, 'mã đơn')}</span></VisitFact>
      {reference && <VisitFact label="Mã tham chiếu"><span className="visit-payos-copy-row">{reference}{copy(reference, 'mã tham chiếu')}</span></VisitFact>}
    </dl></section>
    <section><h3>Thời gian giao dịch</h3><dl className="site-payment-fields site-payment-fields--three">
      <VisitFact label="Thời điểm tạo">{inlineTimestamp(attempt.createdAt)}</VisitFact>
      <VisitFact label="Hạn thanh toán">{inlineTimestamp(attempt.expiresAt)}</VisitFact>
      <VisitFact label="Thời gian thanh toán">{inlineTimestamp(paidAt)}</VisitFact>
    </dl></section>
    {(linkId || paymentUrl || qrCode) && <section><h3>Thông tin thanh toán</h3><dl className="site-payment-links">
      {linkId && <VisitFact label="Mã liên kết thanh toán"><span className="visit-payos-copy-row site-payment-link">{linkId}{copy(linkId, 'mã liên kết')}</span></VisitFact>}
      {paymentUrl && <VisitFact label="Đường dẫn thanh toán"><span className="visit-payos-copy-row site-payment-link"><a href={paymentUrl} target="_blank" rel="noreferrer">{paymentUrl}</a>{copy(paymentUrl, 'đường dẫn thanh toán')}</span></VisitFact>}
      {qrCode && <VisitFact label="Mã QR thanh toán"><QRCode value={qrCode} size={160} /></VisitFact>}
    </dl></section>}
    <span className={copyMessage ? 'visit-payos-copy-message' : 'app-ui-sr-only'} role="status">{copyMessage}</span>
  </div>
  const receiptDetails = payment && <section className={succeeded ? 'visit-payos-receipt' : undefined}>
    <h3>Biên nhận thanh toán</h3>
    <div className="visit-payos-receipt__card">
      <dl className="visit-payos-dates">
        {payment.paidAmountVnd != null && <VisitFact label="Số tiền thực nhận"><strong>{money(payment.paidAmountVnd)}</strong></VisitFact>}
        {payment.verifiedAt && <VisitFact label="Thời gian xác nhận biên nhận">{timestamp(payment.verifiedAt)}</VisitFact>}
      </dl>
      {payment.verifiedAt && <p><Icon name="check" size={14} /> Đã xác nhận biên nhận thanh toán</p>}
    </div>
  </section>
  return <ManagementDialog title={<><Icon name="report" size={22} /><span>Chi tiết giao dịch PayOS</span></>} closeLabel="Đóng hộp thoại"
    className={`consultation-visit__report-dialog consultation-payment__dialog visit-payos-dialog${succeeded ? ' visit-payos-dialog--succeeded' : ''}`} onClose={onClose} initialFocusRef={closeRef}
    description="Thanh toán chi phí tư vấn tại vườn">
    <div className="consultation-visit__report-dialog-body visit-payos-body">
      <div className="visit-payos-amount"><div><span>Số tiền thanh toán</span><strong>{money(amount)}</strong></div>
        {succeeded ? <div className="visit-payos-paid"><strong><Icon name="check" size={15} /> Đã thanh toán</strong>
          {paidAt && timestamp(paidAt)}</div> : <StatusBadge status={status} label={payOsLabels[status] ?? 'Không xác định'} />}</div>
      {detail.loading && <p role="status">Đang tải chi tiết giao dịch...</p>}
      {detail.error && <p role="alert">Không tải được thông tin bổ sung. <button type="button" className="app-ui-button" onClick={detail.reload}>Thử lại</button></p>}
      <div className={'visit-payos-layout' + (!succeeded && (qrCode || paymentUrl) ? ' visit-payos-layout--payment' : '')}>
        <div className="visit-payos-data">
          <section><h3>Thông tin giao dịch</h3><dl className={succeeded ? 'visit-payos-dates' : undefined}>
            <VisitFact label="Mã đơn PayOS"><span className="visit-payos-copy-row"><strong>{attempt.orderCode}</strong>{copy(attempt.orderCode, 'mã đơn')}</span></VisitFact>
            {succeeded && reference && <VisitFact label="Mã tham chiếu"><span className="visit-payos-copy-row"><strong>{reference}</strong>{copy(reference, 'mã tham chiếu')}</span></VisitFact>}
          </dl><dl className="visit-payos-dates">
            {attempt.createdAt && <VisitFact label="Thời điểm tạo">{timestamp(attempt.createdAt)}</VisitFact>}
            {attempt.expiresAt && <VisitFact label="Hạn thanh toán">{timestamp(attempt.expiresAt)}</VisitFact>}
            {!succeeded && paidAt && <VisitFact label="Thời gian thanh toán">{timestamp(paidAt)}</VisitFact>}
            {!succeeded && reference && <VisitFact label="Mã tham chiếu">{reference}</VisitFact>}
            {transaction?.providerAmountVnd != null && <VisitFact label="Số tiền PayOS ghi nhận">{formatVnd(transaction.providerAmountVnd)}</VisitFact>}
          </dl></section>
          {receiptDetails}
          {(linkId || (!succeeded && paymentUrl)) && <section><h3>Thông tin thanh toán</h3><dl>
            {linkId && <VisitFact label="Mã liên kết thanh toán"><span className="visit-payos-copy-row"><span className="visit-payos-value" title={linkId}>{linkId}</span>{copy(linkId, 'mã liên kết')}</span></VisitFact>}
            {!succeeded && paymentUrl && <VisitFact label="Đường dẫn thanh toán"><span className="visit-payos-copy-row"><a className="visit-payos-value" href={paymentUrl} target="_blank" rel="noreferrer" title={paymentUrl}>{paymentUrl.replace(/^https:\/\//i, '')}</a>{copy(paymentUrl, 'đường dẫn thanh toán')}</span></VisitFact>}
          </dl></section>}
          {(status === 'RECONCILIATION_REQUIRED' || transaction?.providerCode) && <section><h3>Thông tin đối soát</h3><dl>
            {status === 'RECONCILIATION_REQUIRED' && <VisitFact label="Trạng thái đối soát">Cần đối soát</VisitFact>}
            {transaction?.providerCode && <VisitFact label="Mã kết quả PayOS">{transaction.providerCode}</VisitFact>}
          </dl></section>}
        </div>
        {!succeeded && (qrCode || paymentUrl) && <section className="visit-payos-qr">
          {qrCode && <><h3>Mã QR thanh toán</h3><QRCode value={qrCode} size={176} /><p>Quét mã bằng ứng dụng ngân hàng để thanh toán</p></>}
          {paymentUrl && <a className="app-ui-button app-ui-button--primary" href={paymentUrl} target="_blank" rel="noreferrer">Mở trang thanh toán <Icon name="arrow" size={14} /></a>}
        </section>}
      </div>
      <span className={copyMessage ? 'visit-payos-copy-message' : 'app-ui-sr-only'} role="status">{copyMessage}</span>
    </div>
    <footer><button ref={closeRef} type="button" className="app-ui-button" onClick={onClose}>Đóng</button></footer>
  </ManagementDialog>
}
