import PaymentStatus from '../../payments/components/PaymentStatus'
import { useEffect, useRef, useState } from 'react'
import { useLocation } from 'react-router-dom'
import ApiState from '../../../shared/components/ApiState'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import { usePaymentRemaining } from '../../payments/components/RentalPaymentLink'
import { SectionCard } from '../../../shared/ui'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { displayVietnameseTime, formatVnd } from '../../../shared/utils/display'
import { zoneRenewalStatus } from '../utils/zoneRenewalStatus.js'

export { zoneRenewalStatus } from '../utils/zoneRenewalStatus.js'

const labels = {
  PendingAdminApproval: 'Chờ quản trị viên duyệt', PendingOwnerConfirmation: 'Chờ chủ thuê xác nhận',
  PendingPayment: 'Chờ thanh toán', PaymentReconciliation: 'Chờ đối soát PayOS',
  PaymentException: 'Cần xử lý thanh toán', Completed: 'Đã gia hạn', Rejected: 'Đã từ chối', Cancelled: 'Đã đóng',
}

const closed = ['Completed', 'Rejected', 'Cancelled']

const button = 'app-ui-button'

const primary = button + ' app-ui-button--primary'

const titles = {
  request: 'Yêu cầu gia hạn', assist: 'Hỗ trợ gia hạn sau hạn', approve: 'Duyệt báo giá gia hạn',
  reject: 'Từ chối báo giá', confirm: 'Xác nhận báo giá gia hạn', cancel: 'Hủy yêu cầu gia hạn', resolve: 'Xử lý thanh toán ngoại lệ',
}

function RenewalRequest({ request, admin, action, open, file, reload, busy }) {
  const { id, status, quote, deadlineAt } = request
  const remaining = usePaymentRemaining(status === 'PendingPayment' ? deadlineAt : null, reload)
  const duration = [request.months && request.months + ' tháng', request.days && request.days + ' ngày'].filter(Boolean).join(' ')
  const time = remaining > 0 ? [Math.floor(remaining / 3600), Math.floor(remaining / 60) % 60, remaining % 60]
    .map(value => String(value).padStart(2, '0')).join(':') : null
  return <details className="rental-equipment-group" open={!closed.includes(status)}>
    <summary>#{id} · {duration} · {status === 'PendingPayment' ? <PaymentStatus status="PENDING" label={labels[status]} /> : labels[status] ?? 'Không xác định'}</summary>
    <dl className="rental-finance">
      <div><dt>Kỳ cũ kết thúc</dt><dd>{displayVietnameseTime(quote.oldEndsAt)}</dd></div>
      <div><dt>{request.effectiveFrom ? 'Kỳ gia hạn' : 'Kỳ gia hạn dự kiến'}</dt>
        <dd>{displayVietnameseTime(request.effectiveFrom ?? quote.estimatedStartAt)} – {displayVietnameseTime(request.effectiveUntil ?? quote.estimatedEndAt)}</dd></div>
      <div><dt>Thiết bị trong khu vực</dt><dd>{formatVnd(quote.zoneVnd)}</dd></div>
      {quote.farmVnd > 0 && <div><dt>Tài sản dùng chung cấp nông trại</dt><dd>{formatVnd(quote.farmVnd)}</dd></div>}
      <div><dt>Tổng báo giá v{request.version}</dt><dd>{formatVnd(request.amountVnd)}</dd></div>
      {!closed.includes(status) && deadlineAt && <div><dt>Hạn xử lý</dt><dd>{displayVietnameseTime(deadlineAt)}{time && ' · ' + time}</dd></div>}
    </dl>
    {request.issue && <p role="status">{request.issue}</p>}
    {request.reviewNote && <p>{request.reviewNote}</p>}
    {admin && request.assistedReason && <p>Lý do hỗ trợ · {request.assistedReason}</p>}
    {admin && request.resolutionNote && <p>Kết quả xử lý · {request.resolutionNote}</p>}
    {request.orderCode && <p>Đơn PayOS #{request.orderCode}</p>}
    <div className="rental-document-actions">
      {admin && status === 'PendingAdminApproval' && <>
        <button className={primary} type="button" disabled={busy} onClick={() => open('approve', request)}>Duyệt báo giá</button>
        <button className={button} type="button" disabled={busy} onClick={() => open('reject', request)}>Từ chối</button>
      </>}
      {!admin && status === 'PendingOwnerConfirmation' &&
        <button className={primary} type="button" disabled={busy} onClick={() => open('confirm', request)}>Xác nhận báo giá</button>}
      {time && request.checkoutUrl && <a className={primary} href={request.checkoutUrl} target="_blank" rel="noreferrer">Mở liên kết PayOS</a>}
      {time && !request.checkoutUrl && !request.orderCode && (admin || !request.assisted) &&
        <button className={primary} type="button" disabled={busy} onClick={() => action(id, 'checkout')}>Tạo liên kết thanh toán</button>}
      {request.orderCode && (!closed.includes(status) || admin && status === 'Cancelled') &&
        <button className={button} type="button" disabled={busy} onClick={() => action(id, 'reconcile')}>Đối soát PayOS</button>}
      {!closed.includes(status) && status !== 'PaymentException' && (admin || !request.assisted) &&
        <button className={button} type="button" disabled={busy} onClick={() => open('cancel', request)}>Hủy yêu cầu</button>}
      {admin && request.canResolve && <button className={button} type="button" disabled={busy} onClick={() => open('resolve', request)}>Xử lý ngoại lệ</button>}
      {request.hasAppendix && <>
        <button className={button} type="button" onClick={() => file('/renewals/' + id + '/appendix')}>Xem phụ lục</button>
        <button className={button} type="button" onClick={() => file('/renewals/' + id + '/appendix', 'Gia-han-' + id + '.pdf')}>Tải phụ lục</button>
      </>}
    </div>
  </details>
}

export default function RentalRenewals({ endpoint, file, reloadContract }) {
  const base = endpoint + '/renewals'
  const namedZone = Number(new URLSearchParams(useLocation().search).get('renewZone'))
  const anchor = useRef(null)
  const query = useApiQuery(base, signal => api.request(base, { signal }), true, 5000)
  const [zoneId, setZoneId] = useState(null)
  const [dialog, setDialog] = useState(null)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const zone = query.data?.zones.find(item => item.zoneId === (zoneId ?? namedZone)) ?? query.data?.zones[0]
  const admin = Boolean(query.data?.admin)
  useEffect(() => {
    if (namedZone) anchor.current?.scrollIntoView?.({ block: 'start' })
  }, [namedZone])

  async function action(id, operation, body) {
    setBusy(true); setError('')
    try {
      if (operation === 'create') {
        const created = await api.request(base, { method: 'POST', body })
        setDialog(null)
        if (admin && !query.data.manualCheckoutOnly) await api.request(base + '/' + created + '/checkout', { method: 'POST' })
      } else {
        await api.request(base + '/' + id + '/' + operation, { method: 'POST', body })
        setDialog(null)
        if (operation === 'confirm' && !query.data.manualCheckoutOnly) await api.request(base + '/' + id + '/checkout', { method: 'POST' })
      }
    } catch (err) { setError(err.message) }
    finally { setBusy(false); query.reload(); reloadContract() }
  }

  function submit(event) {
    event.preventDefault()
    const form = new FormData(event.currentTarget)
    const { kind, request } = dialog
    if (kind === 'request' || kind === 'assist') {
      const amount = Number(form.get('duration'))
      const months = form.get('unit') === 'months'
      void action(null, 'create', { zoneId: zone.zoneId, months: months ? amount : 0, days: months ? 0 : amount, reason: form.get('reason') })
      return
    }
    const version = { version: request.version, hash: request.hash }
    if (kind === 'approve' || kind === 'reject')
      void action(request.id, 'review', { ...version, approve: kind === 'approve', note: form.get('reason') })
    else if (kind === 'confirm') void action(request.id, 'confirm', { ...version, agreed: true })
    else if (kind === 'resolve') void action(request.id, 'resolve', { complete: form.get('decision') === 'complete', reason: form.get('reason') })
    else void action(request.id, 'cancel')
  }

  const open = (kind, request) => { setError(''); setDialog({ kind, request }) }
  return <div ref={anchor} id="rental-renewals">
    <SectionCard title="Gia hạn thuê theo khu vực">
      <ApiState vietnamese {...query} />
      {error && !dialog && <p role="alert">{error}</p>}
      {zone && <>
        <div className="management-form"><label>Khu vực thuê <select value={zone.zoneId} onChange={e => setZoneId(Number(e.target.value))}>
          {query.data.zones.map(item => <option key={item.zoneId} value={item.zoneId}>{item.name} · {zoneRenewalStatus(item.endsAt)}</option>)}
        </select></label></div>
        <p>Hết hạn <time dateTime={zone.endsAt}>{displayVietnameseTime(zone.endsAt)}</time></p>
        {admin && zone.retrievalBlocked && <p role="status">Đang giữ công tác thu hồi để xử lý giao dịch gia hạn.</p>}
        {zone.canRequest && <button className={primary} type="button" disabled={busy} onClick={() => open('request')}>Gia hạn ngay</button>}
        {zone.canAssist && <button className={primary} type="button" disabled={busy} onClick={() => open('assist')}>Hỗ trợ gia hạn sau hạn</button>}
        {query.data.requests.filter(item => item.zoneId === zone.zoneId).map(request =>
          <RenewalRequest key={request.id} {...{ request, admin, action, open, file, busy }} reload={query.reload} />)}
      </>}
      {dialog && <ManagementDialog title={titles[dialog.kind]} onClose={() => setDialog(null)} closeLabel="Đóng" closeDisabled={busy}>
        <form className="management-form" onSubmit={submit}>
          {(dialog.kind === 'request' || dialog.kind === 'assist') && <>
            <p>{zone.name} · hết hạn {displayVietnameseTime(zone.endsAt)}</p>
            <label>Thời lượng gia hạn<input name="duration" type="number" min="1" max="366" step="1" required /></label>
            <label>Đơn vị<select name="unit"><option value="months">Tháng</option><option value="days">Ngày</option></select></label>
          </>}
          {['assist', 'reject', 'resolve'].includes(dialog.kind) &&
            <label>Lý do<textarea name="reason" maxLength="2000" required /></label>}
          {dialog.kind === 'resolve' && <label>Quyết định<select name="decision">
            <option value="close">Đóng ngoại lệ</option>
            {dialog.request.paymentStatus === 'SUCCEEDED' && <option value="complete">Xác nhận kỳ thuê mới</option>}
          </select></label>}
          {(dialog.kind === 'confirm' || dialog.kind === 'approve') &&
            <p>Báo giá v{dialog.request.version} · {formatVnd(dialog.request.amountVnd)}</p>}
          {dialog.kind === 'cancel' && <p>Máy chủ sẽ đối soát với PayOS trước khi đóng yêu cầu có giao dịch.</p>}
          {error && <p role="alert">{error}</p>}
          <button type="submit" disabled={busy}>{busy ? 'Đang xử lý…' :
            dialog.kind === 'assist' ? 'Tạo yêu cầu và liên kết 24 giờ' : dialog.kind === 'request' ? 'Gửi yêu cầu' : 'Xác nhận'}</button>
        </form>
      </ManagementDialog>}
    </SectionCard>
  </div>
}
