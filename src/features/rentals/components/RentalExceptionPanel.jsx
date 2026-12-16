import PaymentStatus from '../../payments/components/PaymentStatus'
import { useState } from 'react'
import { Link } from 'react-router-dom'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { displayVietnameseTime, formatVnd } from '../../../shared/utils/display'
import ApiState from '../../../shared/components/ApiState'
import { DataTable, SectionCard } from '../../../shared/ui'

const missing = 'Chưa có dữ liệu'
const date = value => value ? displayVietnameseTime(value) : missing
const amount = value => value == null ? missing : formatVnd(value)
const quoteNames = { Service: 'Phí dịch vụ', Rent: 'Tiền thuê', Estimate: 'Dự kiến', Final: 'Chính thức' }
const holdStates = { Temporary: 'Giữ tạm', Confirmed: 'Đã xác nhận giữ', Released: 'Đã giải phóng' }
const acceptanceStates = { Open: 'Chờ nghiệm thu', Accepted: 'Đã nghiệm thu', Disputed: 'Không đạt' }
const paymentStates = {
  CREATING: 'Đang tạo liên kết', PENDING: 'Chờ thanh toán', SUCCEEDED: 'Đã xác minh tiền',
  FAILED: 'Không thành công', EXPIRED: 'Đã hết hạn', RECONCILIATION_REQUIRED: 'Cần đối soát',
}

export default function RentalExceptionPanel({ path, status, revision, busy, onAction }) {
  const [open, setOpen] = useState(false)
  const url = path + '/exception-evidence'
  const evidence = useApiQuery(url + ':' + status + ':' + (revision ?? ''), signal => api.request(url, { signal }), open, 5000)
  const data = evidence.data
  return <SectionCard title="Đối soát hồ sơ">
    <details onToggle={event => setOpen(event.currentTarget.open)}>
      <summary>Kiểm tra tiền, giữ kho và số sê-ri</summary>
      {open && <ApiState vietnamese {...evidence} />}
      {open && data && <>
        {data.reason && <p role="status">{data.reason}</p>}
        <dl>
          <dt>Kỳ thuê làm căn cứ</dt><dd>{date(data.termStartsAt)} – {date(data.termEndsAt)}</dd>
          <dt>Khu vực và quyền bổ sung</dt><dd>{data.zoneId ? 'Khu vực #' + data.zoneId : 'Chưa có khu vực'} · {data.activatedAt ? 'Đã kích hoạt lúc ' + date(data.activatedAt) : 'Chưa kích hoạt'}</dd>
          <dt>Nghiệm thu</dt><dd>{data.acceptance ? (acceptanceStates[data.acceptance.outcome] ?? data.acceptance.outcome)
            + ' · Báo cáo v' + data.acceptance.reportRevision + ' · ' + date(data.acceptance.decidedAt) : missing}</dd>
        </dl>
        {data.installationJobId && <p><Link to={'/app/installation-jobs/' + data.installationJobId}>Mở nhiệm vụ KTV</Link>
          {' · '}<Link to={'/app/installation-jobs/' + data.installationJobId + '/acceptance'}>Mở nghiệm thu</Link></p>}
        <p>{data.retryCondition}</p>
        {data.canRetryActivation && <button className="app-ui-button" type="button" disabled={busy}
          onClick={() => onAction('/retry-activation')}>Thử lại kích hoạt</button>}
        <h3>Báo giá và giữ kho</h3>
        {data.quotes.length ? <ul>{data.quotes.map(quote => <li key={quote.kind + ':' + quote.version}>
          <strong>{quoteNames[quote.kind] ?? quote.kind} v{quote.version}</strong> · {amount(quote.amountVnd)} · Hết hạn {date(quote.expiresAt)}
          {quote.holdId && <> · Giữ kho #{quote.holdId}</>}
          <div>Đồng ý {date(quote.acceptedAt)}{quote.declinedAt && <> · Từ chối {date(quote.declinedAt)}{quote.declineReason && ' · ' + quote.declineReason}</>}</div>
          <div style={{ overflowWrap: 'anywhere' }}>SHA-256 {quote.sha256}</div>
        </li>)}</ul> : <p>Chưa có báo giá.</p>}
        {data.holds.length ? <ul>{data.holds.map(hold => <li key={hold.id}>
          <strong>Giữ kho #{hold.id}</strong> · {holdStates[hold.status] ?? 'Không xác định'} · Xác nhận {date(hold.confirmedAt)} · Giải phóng {date(hold.releasedAt)}
          {!!hold.lines.length && <div>{hold.lines.map(line => (line.sku ?? 'Chưa có SKU') + ' × ' + line.quantity).join(' · ')}</div>}
          {hold.releaseReason && <div>{hold.releaseReason}</div>}
        </li>)}</ul> : <p>Chưa có lượt giữ kho.</p>}
        <h3>Giao dịch PayOS</h3>
        {data.payments.length ? <ul>{data.payments.map(payment => <li key={payment.orderCode}>
          <strong>Giao dịch #{payment.orderCode}</strong> · <PaymentStatus status={payment.status} label={paymentStates[payment.status] ?? 'Không xác định'} /> · Báo giá v{payment.quoteVersion}
          <dl>
            <dt>Giá trị yêu cầu</dt><dd>{amount(payment.amountVnd)}</dd>
            <dt>Số tiền đã xác minh</dt><dd>{amount(payment.verifiedAmountVnd)}</dd>
            <dt>Giờ trả tiền PayOS ghi nhận</dt><dd>{date(payment.paidAt)}</dd>
            <dt>Giờ nhận webhook đầu tiên</dt><dd>{date(payment.webhookReceivedAt)}</dd>
            <dt>Máy chủ kiểm tra lần cuối</dt><dd>{date(payment.verifiedAt)}</dd>
            <dt>Mã tham chiếu PayOS</dt><dd style={{ overflowWrap: 'anywhere' }}>{payment.providerReference || payment.linkId || missing}</dd>
          </dl>
          {['CREATING', 'PENDING', 'RECONCILIATION_REQUIRED', 'EXPIRED'].includes(payment.status) &&
            <button type="button" className="app-ui-button" disabled={busy}
              onClick={() => onAction('/payments/' + payment.orderCode + '/reconcile')}>Đối soát giao dịch #{payment.orderCode}</button>}
        </li>)}</ul> : <p>Chưa có giao dịch PayOS.</p>}
        <h3>Số sê-ri và vị trí theo chứng từ</h3>
        {data.serials.length ? <DataTable vietnamese caption="Số sê-ri đã duyệt xuất" rows={data.serials} rowKey="stockSerialId"
          columns={[
            { key: 'serial', header: 'Số sê-ri / SKU', render: (_, row) => <>{row.serial}<br />{row.sku ?? missing}</> },
            { key: 'issuedAt', header: 'Duyệt xuất', render: date },
            { key: 'installedAt', header: 'Ghi nhận lắp tại nông trại', render: (_, row) => row.installedAt
              ? row.setupReleasedAt ? 'Đã kết thúc liên kết lắp' : date(row.installedAt) : missing },
            { key: 'tripReturnedAt', header: 'KTV về HQ', render: date },
            { key: 'hqReceivedAt', header: 'HQ đã nhận số sê-ri', render: date },
            { key: 'entitlementRecordedAt', header: 'Ghi nhận quyền thuê', render: date },
          ]} /> : <p>Chưa có số sê-ri được duyệt xuất.</p>}
      </>}
    </details>
  </SectionCard>
}
