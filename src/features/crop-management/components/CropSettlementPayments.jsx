import PaymentStatus from '../../payments/components/PaymentStatus'
import { useState } from 'react'
import ApiState from '../../../shared/components/ApiState'
import { SectionCard } from '../../../shared/ui'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { displayVietnameseTime, formatVnd } from '../../../shared/utils/display'
import { endpoint } from '../constants/cropConversion.js'

const paymentLabels = { CREATING: 'Đang tạo giao dịch', PENDING: 'Chờ thanh toán', SUCCEEDED: 'Đã thanh toán',
  FAILED: 'Giao dịch đã đóng', RECONCILIATION_REQUIRED: 'Cần đối soát' }

export function CropSettlementPayments({ detail, reload }) {
  const path = endpoint + '/' + detail.request.id
  const payments = useApiQuery(path + '/payments', signal => api.request(path + '/payments', { signal }), true, 5000)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const current = payments.data?.[0]
  const canCreate = detail.canPay && payments.data && (!current || current.status === 'FAILED')
  async function update(suffix) {
    setBusy(true); setError('')
    try {
      await api.request(path + '/payments/' + suffix, { method: 'POST', retry: false, toast: false })
    } catch (e) { setError(e.message) }
    finally { setBusy(false); payments.reload(); reload() }
  }
  async function download(version) {
    setError('')
    try {
      const pdf = await api.request(path + '/settlements/' + version + '/pdf', { responseType: 'blob' })
      const url = URL.createObjectURL(pdf)
      const link = document.createElement('a')
      link.href = url
      link.download = 'chuyen-cay-' + detail.request.id + '-v' + version + '.pdf'
      link.click()
      setTimeout(() => URL.revokeObjectURL(url), 1000)
    } catch (e) { setError(e.message) }
  }
  return <SectionCard title="Thanh toán và chứng từ">
    {error && <p role="alert">{error}</p>}
    <ApiState vietnamese {...payments} />
    {canCreate && <button type="button" className="app-ui-button app-ui-button--primary" disabled={busy}
      onClick={() => update('checkout')}>Tạo giao dịch PayOS</button>}
    {detail.canPay && current?.status === 'PENDING' && current.checkoutUrl &&
      <a className="app-ui-button app-ui-button--primary" href={current.checkoutUrl} target="_blank" rel="noreferrer">Thanh toán qua PayOS</a>}
    {current && ['CREATING', 'PENDING', 'RECONCILIATION_REQUIRED'].includes(current.status) &&
      <button type="button" className="app-ui-button" disabled={busy}
        onClick={() => update(current.orderCode + '/reconcile')}>Kiểm tra giao dịch</button>}
    {current && <dl className="farm-detail-grid">
      <div><dt>Mã giao dịch</dt><dd>{current.orderCode}</dd></div>
      <div><dt>Số tiền</dt><dd>{formatVnd(current.amountVnd)}</dd></div>
      <div><dt>Trạng thái thanh toán</dt><dd><PaymentStatus status={current.status} label={paymentLabels[current.status] ?? 'Không xác định'} /></dd></div>
    </dl>}
    {payments.data?.length > 1 && <details>
      <summary>Giao dịch trước</summary>
      <ul>{payments.data.slice(1).map(row => <li key={row.orderCode}>
        {row.orderCode} · {formatVnd(row.amountVnd)} · <PaymentStatus status={row.status} label={paymentLabels[row.status] ?? 'Không xác định'} />
      </li>)}</ul>
    </details>}
    {detail.result?.snapshot.customerPayableVnd === 0 && <p>Số tiền phải trả 0 VNĐ.</p>}
    {(detail.settlementHistory ?? []).map(row => <p key={row.version}>
      Phiên bản {row.version} · {displayVietnameseTime(row.publishedAt)} · {formatVnd(row.snapshot.customerPayableVnd)}
      {row.acceptedAt && ' · Đã xác nhận'}
      {row.pdfSha256 && <> · <button type="button" className="app-ui-button" onClick={() => download(row.version)}>Tải chứng từ PDF</button></>}
    </p>)}
  </SectionCard>
}
