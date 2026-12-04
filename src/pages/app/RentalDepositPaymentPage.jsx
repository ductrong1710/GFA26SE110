import { useEffect, useRef, useState } from 'react'
import { Link, useLocation, useParams } from 'react-router-dom'
import { QRCode } from 'antd'
import { api } from '../../services/api'
import { useApiQuery } from '../../services/api/useApiQuery'
import ApiState from '../../components/app/ApiState'
import ManagementDialog from '../../components/app/ManagementDialog'
import { PageHeader, SectionCard, StatusBadge } from '../../components/app/ui'
import { displayVietnameseTime, formatVnd } from '../../utils/display'
import '../../styles/consultation-detail.css'

const paymentLabels = {
  NOT_CREATED: 'Chưa tạo link', PENDING: 'Chờ thanh toán', CREATING: 'Đang tạo link',
  FAILED: 'Tạo link thất bại', LINK_UNCONFIRMED: 'Chưa xác nhận tạo link · Cần đối soát',
  RECONCILIATION_REQUIRED: 'Cần đối soát', SUCCEEDED: 'Đã thanh toán',
  EXPIRED: 'Đã hết hạn', CANCELLED: 'Đã hủy',
}
const holdLabels = { Temporary: 'Giữ tạm thời', Confirmed: 'Đã xác nhận giữ kho', Released: 'Đã giải phóng kho' }
const proposalLabels = {
  WAITING_DEPOSIT: 'Chờ đặt cọc', WAITING_CUSTOMER_RESPONSE: 'Chờ phản hồi khách hàng',
  DEPOSIT_CONFIRMED: 'Đã xác nhận đặt cọc', CANCELLED: 'Đã hủy phương án', SUPERSEDED: 'Đã được thay thế',
}
export const adjustmentLabels = {
  WAITING_RETURN: 'Chờ kỹ sư hoàn thành chuyến về',
  WAITING_ASSIGNMENT: 'Chờ phân công điều chỉnh',
  WAITING_ACCEPTANCE: 'Chờ kỹ sư tiếp nhận điều chỉnh',
  ADJUSTING: 'Kỹ sư đang điều chỉnh',
  WAITING_REVIEW: 'Chờ Admin duyệt điều chỉnh',
}
const emailLabels = {
  NOT_SENT: 'Chưa gửi', SENDING: 'Đang gửi', SENT: 'Máy chủ thư đã chấp nhận',
  FAILED: 'Gửi thất bại', UNKNOWN: 'Chưa xác định kết quả',
}
const date = value => value ? displayVietnameseTime(value) : '—'

function Facts({ fields }) {
  return <dl className="consultation-dashboard__facts">{fields.map(([label, value]) =>
    <div key={label}><dt>{label}</dt><dd>{value ?? '—'}</dd></div>)}</dl>
}

function countdown(seconds) {
  const days = Math.floor(seconds / 86400)
  const time = [Math.floor(seconds / 3600) % 24, Math.floor(seconds / 60) % 60, seconds % 60]
    .map(value => String(value).padStart(2, '0')).join(':')
  return days ? `${days} ngày ${time}` : time
}

export default function RentalDepositPaymentPage() {
  const { consultationId, proposalId } = useParams()
  return <RentalDepositPayment key={consultationId + ':' + proposalId} consultationId={consultationId} proposalId={proposalId} />
}

function RentalDepositPayment({ consultationId, proposalId }) {
  const base = '/api/consultations/' + consultationId
  const proposalPath = base + '/proposals/' + proposalId
  const paymentPath = proposalPath + '/deposit-payment'
  const location = useLocation()
  const orderCode = new URLSearchParams(location.search).get('orderCode')
  const paymentList = location.state?.paymentList ?? '/app/payments'
  const back = '/app/consultations/' + consultationId
  const details = useApiQuery(paymentPath, signal => api.request(paymentPath + '/details', { signal }), true, 5000)
  const proposal = useApiQuery(proposalPath, signal => api.request(proposalPath, { signal }), Boolean(details.data), 5000)
  const consultation = useApiQuery(base, signal => api.request(base, { signal }), Boolean(details.data), 5000)
  const [now, setNow] = useState(Date.now)
  const [dialog, setDialog] = useState(null)
  const [emailDraft, setEmailDraft] = useState(null)
  const [confirmUncertain, setConfirmUncertain] = useState(false)
  const [reason, setReason] = useState('')
  const [declined, setDeclined] = useState(false)
  const [adjustmentReason, setAdjustmentReason] = useState('')
  const [customerConfirmed, setCustomerConfirmed] = useState(false)
  const [busy, setBusy] = useState(false)
  const inFlight = useRef(false)
  const [error, setError] = useState('')
  const [message, setMessage] = useState('')
  const { data } = details
  const plan = proposal.data
  const customer = consultation.data
  const stock = data?.holds.find(hold => hold.id === data.currentHoldId) ?? data?.holds[0]
  const transaction = data?.transactions.find(item => item.holdId === data.currentHoldId && data.currentHoldId != null)
  const selected = orderCode && data?.transactions.find(item => String(item.orderCode) === orderCode)
  const historical = selected && selected.orderCode !== transaction?.orderCode
  const invalidSelection = Boolean(orderCode && data && !selected)
  const payment = data?.depositOverview
  const paymentStatus = payment?.paymentStatus ?? 'NOT_CREATED'
  const checkout = data?.currentCheckout
  const deadline = transaction?.expiresAt ? Date.parse(transaction.expiresAt) : null
  const remaining = deadline == null ? null : Math.max(0, Math.ceil((deadline - now) / 1000))
  const unresolved = data?.transactions.find(item => item.status === 'RECONCILIATION_REQUIRED' ||
    item.status === 'PENDING' && Date.parse(item.expiresAt) <= now)
  const paid = plan?.status === 'DEPOSIT_CONFIRMED' || data?.transactions.some(item => item.status === 'SUCCEEDED' || item.paidAt)
  const cancelled = plan?.status === 'CANCELLED' || customer?.status === 'CANCELLED'
  const superseded = plan?.status === 'SUPERSEDED'
  const adjustment = data?.adjustment?.sourceProposalId === Number(proposalId) ? data.adjustment : null
  const waiting = plan?.status === 'WAITING_CUSTOMER_RESPONSE'
  const actionable = !data?.blockedByPriorPayment && !historical && !invalidSelection && !paid && !cancelled && customer?.status === 'IN_PROGRESS' &&
    (waiting || plan?.status === 'WAITING_DEPOSIT') && !details.error && !proposal.error && !consultation.error
  const creating = data?.transactions.some(item => item.status === 'CREATING')
  const currentLink = actionable && checkout && checkout.orderCode === transaction?.orderCode &&
    remaining > 0 && !creating && !unresolved ? checkout : null
  const email = data?.email
  const canEmail = Boolean(currentLink && email?.canSend)
  const emailDisabledReason = email?.disabledReason === 'Cấu hình email chưa sẵn sàng.'
    ? 'Chưa thiết lập chức năng gửi email'
    : email?.disabledReason ?? 'Chưa có link thanh toán đủ điều kiện gửi.'
  const emailAction = email?.status === 'SENT' ? 'Gửi lại email'
    : ['FAILED', 'UNKNOWN'].includes(email?.status) ? 'Thử gửi lại' : 'Gửi email thanh toán'
  const emailReady = canEmail && emailDraft?.orderCode === currentLink.orderCode &&
    emailDraft.expectedLastAttemptId === (email.latest?.id ?? null) &&
    (email.status !== 'UNKNOWN' || confirmUncertain)
  const safe = actionable && !creating && !unresolved
  const legacy = safe && !orderCode && plan?.status === 'WAITING_DEPOSIT' && plan.sourceReportId &&
    plan.zones?.length > 0 && !data.adjustment && data.holds.length === 0 && data.transactions.length === 0
  const eligibility = useApiQuery(proposalPath + ':initialize', async signal => {
    const [latest, reports] = await Promise.all([
      api.request(base + '/proposals', { signal, query: { page: 1, pageSize: 1 } }),
      api.request(base + '/online-report', { signal }),
    ])
    return latest.items[0]?.id === plan.id && reports.some(row =>
      row.id === plan.sourceReportId && row.status.toUpperCase() === 'APPROVED')
  }, Boolean(legacy))
  const canInitialize = legacy && eligibility.data === true && !eligibility.error
  const policyPath = '/api/admin/rental-deposit-policies/current'
  const policy = useApiQuery(policyPath, signal => api.request(policyPath, { signal }), dialog === 'initialize' && Boolean(canInitialize))
  const rate = policy.data?.rateBps
  const estimate = Number.isInteger(rate) && rate > 0 && rate <= 10000 && Number.isSafeInteger(plan?.rentalTotalVnd)
    ? Number((BigInt(plan.rentalTotalVnd) * BigInt(rate) + 5000n) / 10000n) : null
  const retry = safe && !waiting && stock?.status === 'Temporary' && ['FAILED', 'NOT_CREATED'].includes(paymentStatus)
  const canResume = safe && waiting && stock?.status === 'Released'
  const canCancel = safe && (waiting || currentLink || ['FAILED', 'NOT_CREATED', 'CANCELLED', 'EXPIRED'].includes(paymentStatus))
  const canAdjust = actionable && !creating && data?.canRequestAdjustment
  const reconcileOrder = (actionable || superseded || data?.blockedByPriorPayment) && !creating
    ? (superseded && historical ? selected.orderCode : unresolved?.orderCode ?? transaction?.orderCode ??
      (superseded ? data?.transactions[0]?.orderCode : null)) : null
  const cancellation = customer?.history?.findLast(item => item.action === 'RENTAL_CANCELLED')
  const refreshedExpiry = useRef(null)
  const reloadDetails = details.reload
  const runningCountdown = Boolean(transaction?.status === 'PENDING' && deadline)
  useEffect(() => {
    if (!runningCountdown) return
    const timer = window.setInterval(() => setNow(Date.now()), 1000)
    return () => window.clearInterval(timer)
  }, [runningCountdown])
  useEffect(() => {
    if (!runningCountdown || remaining !== 0 || refreshedExpiry.current === transaction.orderCode) return
    refreshedExpiry.current = transaction.orderCode
    reloadDetails()
  }, [runningCountdown, remaining, transaction?.orderCode, reloadDetails])

  function closeDialog() {
    if (inFlight.current) return
    setDialog(null)
    setError('')
  }
  async function act(action) {
    if (inFlight.current) return
    inFlight.current = true
    setBusy(true)
    setError('')
    setMessage('')
    const url = action === 'initialize' ? proposalPath + '/stock-hold' : action === 'reconcile' ? '/api/payments/payos/' + reconcileOrder + '/reconcile'
      : action === 'adjustment' ? proposalPath + '/request-adjustment' : action === 'email' ? paymentPath + '/email' : action === 'retry' ? paymentPath : proposalPath + '/' + action + '-rental'
    try {
      const result = await api.request(url, { method: 'POST', retry: false, toast: false,
        ...(action === 'cancel' ? { body: { reason: reason.trim(), customerDeclined: declined } } : {}),
        ...(action === 'email' ? { body: { ...emailDraft, confirmUncertain } } : {}),
        ...(action === 'adjustment' ? { body: { reason: adjustmentReason.trim(), customerConfirmed } } : {}) })
      setDialog(null)
      if (action === 'initialize') {
        setMessage('Đã tiếp nhận yêu cầu. Kiểm tra kết quả giữ kho và thanh toán bên dưới.')
      } else if (action === 'adjustment') {
        setAdjustmentReason('')
        setCustomerConfirmed(false)
        setMessage('Đã ghi nhận yêu cầu điều chỉnh phương án thuê.')
      } else if (action === 'email') {
        if (result?.status === 'SENT') setMessage('Đã gửi email.')
        else if (result?.status === 'SENDING') setMessage('Yêu cầu gửi đang được xử lý.')
        else setError(result?.error ?? 'Chưa xác định kết quả gửi email. Hãy kiểm tra trạng thái trước khi thử lại.')
      } else if (action === 'cancel') {
        setReason('')
        setDeclined(false)
        setMessage('Đã hủy phương án thuê.')
      } else if (action === 'reconcile') {
        setMessage(paymentLabels[result?.status] ?? 'Đã yêu cầu kiểm tra. Xem trạng thái mới bên dưới.')
      } else if (result?.linkCreated === false) {
        setMessage('Đã giữ lại thiết bị. Link thanh toán chưa được tạo hoặc chưa xác nhận. Kiểm tra trạng thái trước khi thử lại.')
      } else if (result?.checkoutUrl) {
        setMessage('Đã có link thanh toán.')
      } else {
        setMessage('Chưa xác nhận được link thanh toán. Kiểm tra trạng thái mới trước khi thử lại.')
      }
    } catch (err) {
      if (action === 'initialize') setDialog(null)
      setError(action === 'initialize' && !err.status ? 'Chưa xác định kết quả khởi tạo. Kiểm tra trạng thái vừa tải lại trước khi tiếp tục.'
        : err.message || 'Thao tác thất bại. Kiểm tra trạng thái trước khi thử lại.')
    } finally {
      reloadDetails()
      proposal.reload()
      consultation.reload()
      inFlight.current = false
      setBusy(false)
    }
  }

  const deviceNames = new Map(plan?.zones?.flatMap(zone => zone.devices?.map(device =>
    [device.snapshot.inventoryDeviceTypeId, device.snapshot.productName]) ?? []) ?? [])
  const holdLines = hold => hold.lines.map(line => <li key={line.inventoryDeviceTypeId}>
    {deviceNames.get(line.inventoryDeviceTypeId) ?? 'Thiết bị #' + line.inventoryDeviceTypeId} · SKU {line.sku ?? '—'} · {line.quantity} thiết bị
  </li>)
  const status = cancelled ? 'Đã hủy phương án' : paid ? 'Đã thanh toán'
    : unresolved ? paymentLabels[unresolved.status === 'PENDING' ? 'RECONCILIATION_REQUIRED' : paymentStatus === 'LINK_UNCONFIRMED' ? paymentStatus : unresolved.status]
      : superseded ? 'Link thanh toán không còn hiệu lực' : waiting ? 'Chờ phản hồi khách hàng' : paymentLabels[paymentStatus] ?? paymentStatus

  return <div className="app-ui consultation-dashboard rental-deposit-payment">
    <PageHeader title={plan?.id ? `Chi tiết thanh toán đặt cọc #${plan.id}` : 'Chi tiết thanh toán đặt cọc'}
      breadcrumbs={[{ to: paymentList, label: 'Quản lý thanh toán', accessibleLabel: 'Quản lý thanh toán · Quay lại quản lý thanh toán' }]}
      actions={<Link className="app-ui-button" to={back}>Xem hồ sơ tư vấn</Link>} />
    <ApiState vietnamese {...details} />
    <ApiState vietnamese {...proposal} />
    <ApiState vietnamese {...consultation} />
    {message && <p role="status">{message}</p>}
    {error && !dialog && <p className="management-error" role="alert">{error}</p>}
    {invalidSelection && <p role="alert">Không tìm thấy giao dịch trong phương án thuê này.</p>}
    {historical && <SectionCard title={`Giao dịch lịch sử #${selected.orderCode}`}>
      <TransactionHistory item={selected} />
      <EmailHistory attempts={email?.history?.filter(item => item.orderCode === selected.orderCode)} />
      {superseded && reconcileOrder && <button type="button" className="app-ui-button" disabled={busy}
        onClick={() => act("reconcile")}>Kiểm tra thanh toán với PayOS</button>}
      <Link to={location.pathname} state={location.state}>Xem thanh toán hiện tại</Link>
    </SectionCard>}
    {data && plan && customer && !historical && !invalidSelection && <>
      {adjustment && <SectionCard title="Đang điều chỉnh phương án thuê"><Facts fields={[
        ['Trạng thái xử lý', adjustmentLabels[adjustment.status] ?? adjustment.status],
        ['Nội dung yêu cầu', adjustment.reason], ['Người ghi nhận', adjustment.adminName],
        ['Thời điểm ghi nhận', date(adjustment.requestedAt)],
      ]} /></SectionCard>}
      <div className="consultation-dashboard__overview">
        <SectionCard title="Thông tin hồ sơ"><Facts fields={[
          ['Mã hồ sơ', '#' + consultationId], ['Mã phương án', '#' + proposalId],
          ['Khách hàng', customer.customerName], ['Số điện thoại', customer.phone], ['Email', customer.email],
          ['Trạng thái phương án', proposalLabels[plan.status] ?? plan.status],
          ['Trạng thái thanh toán', <StatusBadge status={cancelled ? 'CANCELLED' : paid ? 'SUCCEEDED' : paymentStatus} label={status} />],
        ]} /></SectionCard>
        <SectionCard title="Chi phí đặt cọc" footer={<div className="app-ui-actions">
          <Link to={back + '/survey/' + plan.sourceReportId}>Xem báo cáo đã duyệt</Link>
          <Link to={back + '#approved-rental-proposal'}>Xem phương án đã duyệt</Link>
        </div>}>
          <Facts fields={[
            ['Tổng tiền thuê thiết bị', formatVnd(payment?.rentalVnd ?? plan.rentalTotalVnd)],
            ['Tổng phí CropFlex', formatVnd(payment?.cropFlexFeeVnd ?? plan.cropFlexFeeVnd)],
            ['Tỷ lệ đặt cọc', payment?.rateBps == null ? 'Chưa xác lập' : (payment.rateBps / 100).toLocaleString('vi-VN') + '%'],
            ['Tiền đặt cọc', formatVnd(payment?.depositVnd)],
            ['Thanh toán lần đầu', <strong>{formatVnd(payment?.initialPaymentVnd)}</strong>],
            ['Tiền thuê còn lại', formatVnd(payment?.remainingVnd)],
          ]} />
        </SectionCard>
      </div>
      <SectionCard title="Thông tin thanh toán">
        {legacy && <ApiState vietnamese {...eligibility} />}
        {canInitialize && <><h3>Phương án chưa được khởi tạo thanh toán.</h3>
          <p>Hệ thống sẽ kiểm tra tồn kho, xác lập tiền đặt cọc và tạo link thanh toán theo phương án đã duyệt.</p>
          <button className="app-ui-button app-ui-button--primary" disabled={busy} onClick={() => {
            setError(''); policy.reload(); setDialog('initialize')
          }}>Khởi tạo thanh toán</button></>}
        {data.blockedByPriorPayment && <p role="alert">Cần đối soát khoản thanh toán của phương án đã thay thế trước khi dùng link đặt cọc.</p>}
        {transaction && <Facts fields={[
          ['Mã giao dịch', transaction.orderCode], ['Thời điểm tạo giao dịch', date(transaction.createdAt)],
          ['Hạn thanh toán', date(transaction.expiresAt)],
          ...(paid ? [['Số tiền đã thanh toán', formatVnd(transaction.amountVnd)], ['Thời điểm thanh toán', date(transaction.paidAt)]] : []),
        ]} />}
        {runningCountdown && !paid && !cancelled && <p>
          {remaining > 0 ? 'Còn lại ' + countdown(remaining) : 'Đã đến hạn. Đang chờ xác minh trạng thái thanh toán.'}
          {remaining > 0 && remaining <= 43200 && <strong> · Link còn tối đa 12 giờ</strong>}
        </p>}
        {waiting && stock?.status === 'Released' && <p>Link cũ đã hết hiệu lực. Kho đã được giải phóng.</p>}
        {unresolved && !paid && !cancelled && <p>Cần kiểm tra với PayOS trước khi thực hiện thao tác khác.</p>}
        {currentLink && <div className="consultation-payment__checkout">
          <div className="consultation-payment__link">
            <label>Link thanh toán<input readOnly value={currentLink.checkoutUrl} onFocus={event => event.currentTarget.select()} /></label>
            <div className="app-ui-actions">
              <button type="button" className="app-ui-button" disabled={busy} onClick={async () => {
                if (Date.parse(currentLink.expiresAt) <= Date.now()) return
                try { await navigator.clipboard.writeText(currentLink.checkoutUrl); setMessage('Đã sao chép link.') }
                catch { setMessage('Hãy sao chép link từ ô phía trên.') }
              }}>Sao chép link</button>
              {!busy && <a className="app-ui-button" href={currentLink.checkoutUrl} target="_blank" rel="noreferrer"
                onClick={event => { if (Date.parse(currentLink.expiresAt) <= Date.now()) event.preventDefault() }}>Mở link thanh toán</a>}
            </div>
          </div>
          {currentLink.qrCode && <figure><QRCode value={currentLink.qrCode} size={176} /><figcaption>Mã QR PayOS</figcaption></figure>}
        </div>}
        <div className="app-ui-actions">
          {reconcileOrder && <button type="button" className="app-ui-button" disabled={busy} onClick={() => act('reconcile')}>Kiểm tra thanh toán với PayOS</button>}
          {retry && <button type="button" className="app-ui-button" disabled={busy} onClick={() => act('retry')}>{paymentStatus === 'NOT_CREATED' ? 'Tạo link thanh toán' : 'Thử tạo lại link'}</button>}
          {canResume && <button type="button" className="app-ui-button" disabled={busy} onClick={() => setDialog('resume')}>Tiếp tục thuê</button>}


        </div>
      </SectionCard>
      <SectionCard title="Email thanh toán" actions={<button type="button" className="app-ui-button"
        disabled={busy || !canEmail} aria-describedby="rental-email-status" onClick={() => {
          setEmailDraft({ orderCode: currentLink.orderCode, requestId: crypto.randomUUID(),
            expectedLastAttemptId: email.latest?.id ?? null })
          setConfirmUncertain(false)
          setError('')
          setDialog('email')
        }}>{email?.status === 'SENDING' || (busy && dialog === 'email') ? 'Đang gửi…' : emailAction}</button>}>
        <Facts fields={[
          ['Email khách hàng', email?.recipient ?? customer.email], ['Trạng thái gửi', emailLabels[email?.status ?? 'NOT_SENT']],
          ['Số lần gửi email thành công', email?.successCount ?? 0],
          ['Thời điểm gửi email thành công gần nhất', date(email?.history?.find(item => item.orderCode === transaction?.orderCode && item.status === 'SENT')?.sentAt)],
          ['Thời điểm gửi email gần nhất', date(email?.latest?.requestedAt)],
          ['Người gửi', email?.latest?.adminName],
        ]} />
        <p id="rental-email-status">{!canEmail ? emailDisabledReason : email?.latest?.error}</p>
      </SectionCard>
      <SectionCard title="Giữ kho">
        {stock ? <><Facts fields={[
          ['Trạng thái giữ kho', holdLabels[stock.status]], ['Thời điểm giữ', date(stock.createdAt)],
          ['Thời điểm giải phóng', date(stock.releasedAt)],
        ]} /><ul>{holdLines(stock)}</ul></> : <p>Chưa có lượt giữ kho.</p>}
        {cancellation && <Facts fields={[
          ['Lý do hủy', cancellation.notes?.replace(/^Hủy phương án thuê #\d+: /, '')],
          ['Người hủy', cancellation.actorName ?? cancellation.userId], ['Thời điểm hủy', date(cancellation.createdAt)],
        ]} />}
      </SectionCard>
      <details className="consultation-archive">
        <summary>Lịch sử thanh toán và giữ kho</summary>
        {data.holds.map(hold => <SectionCard key={hold.id} title={`Lượt giữ #${hold.id} · ${holdLabels[hold.status]}`}>
          <Facts fields={[
            ['Tạo lúc', date(hold.createdAt)], ['Hết hạn', date(hold.expiresAt)], ['Xác nhận', date(hold.confirmedAt)],
            ['Giải phóng', date(hold.releasedAt)], ['Lý do giải phóng', hold.releaseReason],
          ]} />
          <ul>{holdLines(hold)}</ul>
          {data.transactions.filter(item => item.holdId === hold.id).map(item => <TransactionHistory key={item.orderCode} item={item} />)}
        </SectionCard>)}
        {data.transactions.filter(item => !data.holds.some(hold => hold.id === item.holdId))
          .map(item => <TransactionHistory key={item.orderCode} item={item} />)}
        <EmailHistory attempts={email?.history} />
        {!data.holds.length && !data.transactions.length && <p>Chưa có lịch sử thanh toán hoặc giữ kho.</p>}
      </details>
      {canAdjust && <div className="app-ui-actions"><button type="button" className="app-ui-button" disabled={busy}
        onClick={() => { setError(''); setDialog('adjustment') }}>Điều chỉnh phương án thuê</button></div>}
      {canCancel && <div className="app-ui-actions"><button type="button" className="app-ui-button app-ui-button--danger" disabled={busy}
        onClick={() => setDialog('cancel')}>Hủy phương án thuê</button></div>}
    </>}
    {dialog === 'email' && <ManagementDialog title="Xác nhận gửi email thanh toán" onClose={closeDialog}
      closeDisabled={busy} closeLabel="Đóng">
      <form className="management-form" onSubmit={event => {
        event.preventDefault()
        if (emailReady) void act('email')
      }}>
        <Facts fields={[
          ['Khách hàng', customer?.customerName], ['Mã hồ sơ', '#' + consultationId],
          ['Email người nhận', email?.recipient], ['Tổng số tiền cần thanh toán', formatVnd(payment?.initialPaymentVnd)],
          ['Thời hạn còn lại', remaining == null ? '—' : countdown(remaining)],
        ]} />
        <p>Hệ thống sẽ gửi link thanh toán hiện tại đến email khách hàng. Việc gửi email không làm thay đổi thời hạn thanh toán.</p>
        {email?.status === 'UNKNOWN' && <label><input type="checkbox" checked={confirmUncertain} disabled={busy}
          onChange={event => setConfirmUncertain(event.target.checked)} />
          Tôi hiểu lần gửi trước chưa rõ kết quả và email có thể bị gửi trùng.</label>}
        {error && <p className="management-error" role="alert">{error}</p>}
        <footer><button type="button" className="app-ui-button" disabled={busy} onClick={closeDialog}>Quay lại</button>
          <button type="submit" className="app-ui-button app-ui-button--primary" disabled={busy || !emailReady}>
            {busy ? 'Đang gửi…' : 'Xác nhận gửi'}
          </button></footer>
      </form>
    </ManagementDialog>}
    {dialog === 'adjustment' && <ManagementDialog title="Điều chỉnh phương án thuê" onClose={closeDialog}
      closeDisabled={busy} closeLabel="Đóng">
      <form className="management-form" onSubmit={event => {
        event.preventDefault()
        if (canAdjust && customerConfirmed && adjustmentReason.trim()) void act('adjustment')
      }}>
        <Facts fields={[
          ['Hồ sơ', '#' + consultationId], ['Khách hàng', customer?.customerName], ['Phiên bản phương án', plan?.revision],
        ]} />
        <p>Hệ thống sẽ đối soát, vô hiệu hóa link cũ và giải phóng kho sau khi xác minh chưa thanh toán.</p>
        <label>Nội dung yêu cầu điều chỉnh<textarea required maxLength={1000} value={adjustmentReason} disabled={busy}
          onChange={event => setAdjustmentReason(event.target.value)} /></label>
        <label><input type="checkbox" required checked={customerConfirmed} disabled={busy}
          onChange={event => setCustomerConfirmed(event.target.checked)} />
          Tôi đã liên hệ và xác nhận khách hàng có nhu cầu điều chỉnh phương án thuê.</label>
        {error && <p className="management-error" role="alert">{error}</p>}
        <footer><button type="button" className="app-ui-button" disabled={busy} onClick={closeDialog}>Quay lại</button>
          <button type="submit" className="app-ui-button app-ui-button--primary"
            disabled={busy || !canAdjust || !customerConfirmed || !adjustmentReason.trim() || adjustmentReason.length > 1000}>
            {busy ? 'Đang xử lý…' : 'Xác nhận điều chỉnh'}
          </button></footer>
      </form>
    </ManagementDialog>}
    {dialog === 'initialize' && <ManagementDialog title="Xác nhận khởi tạo thanh toán" onClose={closeDialog} closeDisabled={busy}>
      <div className="management-form"><ApiState vietnamese {...policy} />
        {estimate != null && <Facts fields={[
          ['Mã phương án', '#' + proposalId], ['Tổng tiền thuê thiết bị', formatVnd(plan.rentalTotalVnd)],
          ['Tổng phí CropFlex', formatVnd(plan.cropFlexFeeVnd)], ['Tỷ lệ đặt cọc dự kiến', (rate / 100).toLocaleString('vi-VN') + '%'],
          ['Tiền đặt cọc dự kiến', formatVnd(estimate)], ['Tổng thanh toán lần đầu dự kiến', formatVnd(estimate + plan.cropFlexFeeVnd)],
          ['Tiền thuê còn lại dự kiến', formatVnd(plan.rentalTotalVnd - estimate)],
        ]} />}
        <p>Sau khi xác nhận, hệ thống sẽ kiểm tra và giữ thiết bị trong kho, xác lập tiền đặt cọc và thực hiện tạo link PayOS. Thời hạn thanh toán là 48 giờ kể từ thời điểm khởi tạo yêu cầu tạo link.</p>
        <p>Số tiền trên là dự kiến theo chính sách đặt cọc hiện hành. Số tiền chính thức được hệ thống xác lập khi khởi tạo thanh toán.</p>
        <footer><button className="app-ui-button" disabled={busy} onClick={closeDialog}>Hủy</button>
          <button className="app-ui-button app-ui-button--primary" disabled={busy || !canInitialize || estimate == null || Boolean(policy.error)}
            onClick={() => act('initialize')}>{busy ? 'Đang xử lý…' : 'Xác nhận khởi tạo'}</button></footer>
      </div></ManagementDialog>}
    {(dialog === 'resume' || dialog === 'cancel') && <ManagementDialog title={dialog === 'resume' ? 'Tiếp tục thuê' : 'Hủy phương án thuê'} onClose={closeDialog}
      closeDisabled={busy} closeLabel="Đóng">
      <form className="management-form" onSubmit={event => {
        event.preventDefault()
        if (dialog === 'resume' ? canResume : canCancel && declined && reason.trim()) void act(dialog)
      }}>
        {dialog === 'resume' ? <p>Khách hàng xác nhận vẫn có nhu cầu thuê theo phương án đã duyệt. Hệ thống sẽ kiểm tra tồn kho, giữ lại thiết bị và tạo link thanh toán mới nếu đủ điều kiện.</p> : <>
          <p>Hồ sơ #{consultationId} · Phương án #{proposalId}</p>
          {stock?.status === 'Temporary' && <><p>Thiết bị dự kiến giải phóng</p><ul>{holdLines(stock)}</ul></>}
          <label>Lý do hủy<textarea required maxLength={1000} value={reason} disabled={busy} onChange={event => setReason(event.target.value)} /></label>
          <label><input type="checkbox" required checked={declined} disabled={busy} onChange={event => setDeclined(event.target.checked)} />
            Tôi đã liên hệ và xác nhận khách hàng không còn nhu cầu thuê.</label>
        </>}
        {error && <p className="management-error" role="alert">{error}</p>}
        <footer>
          <button type="button" className="app-ui-button" disabled={busy} onClick={closeDialog}>Quay lại</button>
          <button type="submit" className={dialog === 'cancel' ? 'app-ui-button app-ui-button--danger' : 'app-ui-button app-ui-button--primary'}
            disabled={busy || (dialog === 'resume' ? !canResume : !canCancel || !declined || !reason.trim() || reason.length > 1000)}>
            {dialog === 'resume' ? 'Xác nhận tiếp tục' : 'Xác nhận hủy'}
          </button>
        </footer>
      </form>
    </ManagementDialog>}
  </div>
}

function EmailHistory({ attempts }) {
  if (!attempts?.length) return null
  return <SectionCard title="Lịch sử gửi email">
    {attempts.map(item => <Facts key={item.id} fields={[
      ['Giao dịch', '#' + item.orderCode], ['Người nhận', item.recipient], ['Admin thực hiện', item.adminName],
      ['Yêu cầu lúc', date(item.requestedAt)], ['Máy chủ thư chấp nhận lúc', date(item.sentAt)],
      ['Trạng thái', emailLabels[item.status]], ...(item.error ? [['Thông báo', item.error]] : []),
    ]} />)}
  </SectionCard>
}

function TransactionHistory({ item }) {
  return <Facts fields={[
    ['Giao dịch', '#' + item.orderCode], ['Trạng thái', paymentLabels[item.status] ?? item.status],
    ['Số tiền', formatVnd(item.amountVnd)], ['Tạo lúc', date(item.createdAt)],
    ['Hết hạn', date(item.expiresAt)], ['Thanh toán', date(item.paidAt)],
    [item.status === 'CANCELLED' ? 'Hủy lúc' : 'Đối soát', date(item.verifiedAt)],
  ]} />
}
