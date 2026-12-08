import { useEffect, useState } from 'react'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { QRCode } from 'antd'
import { api } from '../../services/api'
import { useApiQuery } from '../../services/api/useApiQuery'
import { useAuth } from '../../context/AuthContext'
import { PERMISSIONS } from '../../config/permissions'
import ApiState from '../../components/app/ApiState'
import ManagementDialog from '../../components/app/ManagementDialog'
import RentalExceptionPanel from '../../components/app/RentalExceptionPanel'
import { DataTable, PageHeader, SectionCard, StatusBadge } from '../../components/app/ui'
import { displayVietnameseTime, formatVnd } from '../../utils/display'
import { paymentStatusLabels } from './PaymentsPage'

const endpoint = '/api/zone-expansions'
export const zoneExpansionPath = id => '/app/zone-expansions/' + id
const statusLabels = {
  Survey: 'Đang tư vấn và khảo sát', EstimatedQuote: 'Chờ xác nhận báo giá dự kiến',
  QuoteClosed: 'Báo giá đã đóng', Installation: 'Đang triển khai lắp đặt',
  FinalQuote: 'Chờ xác nhận báo giá chính thức', AwaitingPayment: 'Chờ thanh toán',
  Paid: 'Đã thanh toán, chờ kích hoạt', Activated: 'Đã kích hoạt', Exception: 'Cần đối soát',
  ContractExpired: 'Hợp đồng chính đã hết hạn',
}
const date = value => value ? displayVietnameseTime(value) : '—'
const day = value => value?.split('-').reverse().join('/') || '—'
const term = (months, days) => [months ? months + ' tháng' : '', days ? days + ' ngày' : ''].filter(Boolean).join(' ')
const packageLabels = { NONE: 'Không mua', BASIC: 'Basic', STANDARD: 'Standard', PREMIUM: 'Premium' }

export function useConsultationExpansion(id) {
  const path = endpoint + '/consultations/' + id
  return useApiQuery(path, signal => api.request(path, { signal, toast: false }), Boolean(id))
}

export function ZoneExpansionLinks({ farmId, contractId }) {
  const list = useApiQuery(endpoint + ':' + (farmId ?? '') + ':' + (contractId ?? ''),
    signal => api.get(endpoint, farmId ? { farmId } : { contractId }, signal))
  if (!list.data?.length) return null
  return <SectionCard title="Thuê cho khu vực mới"><ul>{list.data.map(row => <li key={row.id}>
    <Link to={zoneExpansionPath(row.id)}>{row.zoneName} · Yêu cầu #{row.id}</Link>{' · '}{statusLabels[row.status]}
    {row.activatedAt && ' · Đã phát hành phụ lục'}
  </li>)}</ul></SectionCard>
}

export function ZoneExpansionFarmAction({ farmId }) {
  const path = endpoint + '/farms/' + farmId
  const result = useApiQuery(path, signal => api.request(path + '/eligibility', { signal, toast: false }), Boolean(farmId))
  const [open, setOpen] = useState(false)
  if (!result.data?.contracts.length) return null
  return <>
    <button className="app-ui-button" type="button" onClick={() => setOpen(true)}>Đăng ký thuê cho khu vực mới</button>
    {open && <RequestDialog path={path} context={result.data} close={() => setOpen(false)} />}
  </>
}

function RequestDialog({ path, context, close }) {
  const navigate = useNavigate()
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  async function save(event) {
    event.preventDefault()
    const input = Object.fromEntries(new FormData(event.currentTarget))
    const body = { ...input, contractId: Number(input.contractId), areaHa: Number(input.areaHa),
      months: Number(input.months), days: Number(input.days) }
    if (body.months + body.days === 0) { setError('Nhập thời hạn thuê lớn hơn 0.'); return }
    setBusy(true)
    setError('')
    try {
      const id = await api.request(path, { method: 'POST', body })
      navigate(zoneExpansionPath(id))
    } catch (err) { setError(err.message) } finally { setBusy(false) }
  }
  return <ManagementDialog title="Đăng ký thuê cho khu vực mới" onClose={close} closeDisabled={busy}>
    <form className="app-ui" onSubmit={save}>
      <p>{context.customer} · {context.email}</p>
      <p>{context.farm}{context.address ? ' · ' + context.address : ''}</p>
      <div className="farm-detail-grid">
        <label>Hợp đồng chính<select name="contractId" required defaultValue={context.contracts.length === 1 ? context.contracts[0].id : ''}>
          <option value="" disabled>Chọn hợp đồng chính</option>
          {context.contracts.map(contract => <option key={contract.id} value={contract.id}>HĐ-{contract.id} · Hết hạn {date(contract.endsAt)}</option>)}
        </select></label>
        <label>Số điện thoại<input name="phone" type="tel" required defaultValue={context.phone ?? ''} /></label>
        <label>Tên khu vực dự kiến<input name="zoneName" required maxLength={120} /></label>
        <label>Cây trồng<input name="crop" required maxLength={120} /></label>
        <label>Diện tích dự kiến (ha)<input name="areaHa" type="number" min="0.0001" step="any" required /></label>
        <label>Số tháng thuê<input name="months" type="number" min="0" step="1" required defaultValue="0" /></label>
        <label>Số ngày lẻ<input name="days" type="number" min="0" step="1" required defaultValue="0" /></label>
        <label>Nhu cầu giám sát<textarea name="monitoring" required /></label>
        <label>Ghi chú tư vấn<textarea name="notes" /></label>
      </div>
      {error && <p role="alert">{error}</p>}
      <button type="submit" className="app-ui-button app-ui-button--primary" disabled={busy}>Gửi yêu cầu tư vấn</button>
    </form>
  </ManagementDialog>
}

function Quote({ quote, final, allowDecision, busy, action, download }) {
  const [checked, setChecked] = useState(false)
  const [now, setNow] = useState(Date.now)
  useEffect(() => {
    if (!allowDecision) return
    const timer = setInterval(() => setNow(Date.now()), 1000)
    return () => clearInterval(timer)
  }, [allowDecision])
  const { term: period, cropFlex, devices, requestedMonths, requestedDays } = quote.snapshot
  const remaining = Math.max(0, Math.ceil((Date.parse(quote.expiresAt) - now) / 1000))
  const decision = accepted => action(final ? '/final-quote/decision' : '/estimate/decision', {
    version: quote.version, sha256: quote.sha256, accepted,
  })
  return <SectionCard title={(final ? 'Báo giá chính thức' : 'Báo giá dự kiến') + ' · Phiên bản ' + quote.version}>
    <p>Thời lượng mong muốn {term(requestedMonths, requestedDays)}. Kỳ thuê {day(period.start)} đến {day(period.end)} ({term(period.price.months, period.price.days)}).</p>
    {period.capped && <p role="status">Kỳ thuê được rút ngắn theo ngày hết hạn hợp đồng chính. Tiền thuê tính theo kỳ đã rút ngắn.</p>}
    <DataTable vietnamese rowKey={item => item.snapshot.publicContentId} rows={devices} columns={[
      { key: 'snapshot', header: 'Thiết bị', render: item => item.productName },
      { key: 'sku', header: 'SKU', render: (_, item) => item.snapshot.sku },
      { key: 'quantity', header: 'Số lượng', render: (_, item) => item.snapshot.quantity },
      { key: 'price', header: 'Đơn giá thuê/tháng', render: (_, item) => formatVnd(item.snapshot.monthlyRentVnd) },
    ]} />
    <p>Tiền thuê {formatVnd(period.price.amountVnd)} · CropFlex {packageLabels[cropFlex?.packageCode ?? 'NONE']} ({formatVnd(cropFlex?.enrollmentFeeVnd ?? 0)}) · Hạn mức hỗ trợ {formatVnd(cropFlex?.supportLimitVnd ?? 0)}</p>
    <p>Di chuyển, lắp đặt và cấu hình ban đầu {formatVnd(0)} · Tổng {formatVnd(quote.amountVnd)}</p>
    {!final && <p>Tiền thuê chính thức được tính lại sau nghiệm thu theo thời điểm kích hoạt. Phí khảo sát tại vườn, nếu có, được xử lý riêng.</p>}
    {quote.terms && <details><summary>Điều khoản áp dụng</summary><div style={{ whiteSpace: 'pre-wrap' }}>{quote.terms}</div></details>}
    {quote.acceptedAt ? <p>Đã xác nhận lúc {date(quote.acceptedAt)}</p> : <p>Hạn xác nhận {date(quote.expiresAt)}
      {allowDecision && remaining > 0 && ' · Còn ' + [Math.floor(remaining / 3600), Math.floor(remaining / 60) % 60, remaining % 60].map(value => String(value).padStart(2, '0')).join(':')}</p>}
    {allowDecision && remaining > 0 && <>
      <label><input type="checkbox" checked={checked} onChange={event => setChecked(event.target.checked)} /> Tôi xác nhận đồng ý với báo giá phiên bản này{final ? ' và điều khoản áp dụng.' : ' và đồng ý triển khai lắp đặt.'}</label>
      <div className="app-ui-actions">
        <button className="app-ui-button app-ui-button--primary" type="button" disabled={busy || !checked} onClick={() => decision(true)}>Xác nhận báo giá</button>
        {!final && <button className="app-ui-button" type="button" disabled={busy} onClick={() => decision(false)}>Từ chối báo giá</button>}
      </div>
    </>}
    {quote.publishedAt && <button className="app-ui-button" type="button" onClick={() => download(quote.version)}>Tải phụ lục PDF</button>}
  </SectionCard>
}

export default function ZoneExpansionPage() {
  const { id } = useParams()
  const { can } = useAuth()
  const admin = can(PERMISSIONS.INSTALLATIONS_REVIEW)
  const path = endpoint + '/' + id
  const result = useApiQuery(path, signal => api.request(path, { signal }), true, 5000)
  const row = result.data
  const payments = useApiQuery(path + '/payments', signal => api.request(path + '/payments', { signal }),
    Boolean(row && (row.isOwner || admin) && row.final), 5000)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const current = payments.data?.[0]
  const problem = ['CREATING', 'PENDING', 'RECONCILIATION_REQUIRED', 'EXPIRED', 'SUCCEEDED'].includes(current?.status)
  const finalCurrent = row?.final && Date.parse(row.final.expiresAt) > Date.now()
  async function act(suffix, body) {
    setBusy(true)
    setError('')
    try { await api.request(path + suffix, { method: 'POST', body }); result.reload(); payments.reload() }
    catch (err) { setError(err.message) } finally { setBusy(false) }
  }
  async function download(version) {
    setError('')
    try {
      const blob = await api.request(path + '/appendices/' + version, { responseType: 'blob' })
      const url = URL.createObjectURL(blob)
      const link = document.createElement('a')
      link.href = url
      link.download = 'phu-luc-zone-' + id + '.pdf'
      link.click()
      setTimeout(() => URL.revokeObjectURL(url), 1000)
    } catch (err) { setError(err.message) }
  }
  return <main className="app-ui">
    <PageHeader title={'Thuê cho khu vực mới #' + id} />
    <ApiState vietnamese {...result} />
    {error && <p role="alert">{error}</p>}
    {row && <>
      <SectionCard title={row.farmName + ' · ' + row.zoneName} actions={<StatusBadge status={row.status} label={statusLabels[row.status]} />}>
        <p>{row.farmAddress} · {can(PERMISSIONS.RENTALS_VIEW)
          ? <Link to={'/app/rental-contracts/electronic/' + row.contractId}>Hợp đồng chính HĐ-{row.contractId}</Link>
          : 'Hợp đồng chính HĐ-' + row.contractId}</p>
        <p>{row.crop} · {row.areaHa?.toLocaleString('vi-VN')} ha · {term(row.months, row.days)}</p>
        {row.note && <p>{row.note}</p>}
        <ul>
          {can(PERMISSIONS.CONSULTATIONS_VIEW) && <li><Link to={'/app/consultations/' + row.consultationId}>Hồ sơ tư vấn</Link></li>}
          {admin && row.requestId && <li><Link to={'/app/installation-requests/' + row.requestId}>Yêu cầu lắp đặt</Link></li>}
          {row.jobId && can(PERMISSIONS.INSTALLATION_ACCEPTANCE_VIEW) && <li><Link to={'/app/installation-jobs/' + row.jobId + '/acceptance'}>Nghiệm thu lắp đặt</Link></li>}
        </ul>
      </SectionCard>
      {admin && ['Exception', 'Paid', 'ContractExpired'].includes(row.status) &&
        <RentalExceptionPanel path={path} status={row.status} busy={busy} onAction={act} />}
      {row.estimate && <Quote key={'e' + row.estimate.sha256} quote={row.estimate} allowDecision={row.isOwner && row.status === 'EstimatedQuote'} busy={busy} action={act} />}
      {admin && row.status === 'QuoteClosed' && <button className="app-ui-button" type="button" disabled={busy} onClick={() => act('/estimate')}>Kiểm tra tồn kho và lập lại báo giá</button>}
      {row.isOwner && ['FinalQuote', 'AwaitingPayment'].includes(row.status) && !finalCurrent && !problem &&
        <button className="app-ui-button" type="button" disabled={busy} onClick={() => act('/final-quote')}>Tính báo giá chính thức</button>}
      {row.final && <Quote key={'f' + row.final.sha256} quote={row.final} final allowDecision={row.isOwner && row.status === 'FinalQuote'} busy={busy} action={act} download={download} />}
      {row.isOwner && row.status === 'AwaitingPayment' && finalCurrent && !problem && !payments.loading && !payments.error &&
        <button className="app-ui-button app-ui-button--primary" type="button" disabled={busy} onClick={() => act('/checkout')}>Thanh toán tiền thuê và CropFlex</button>}
      <ApiState vietnamese {...payments} />
      {current && <SectionCard title="Thanh toán PayOS">
        <p>Giao dịch #{current.orderCode} · {formatVnd(current.amountVnd)} · {paymentStatusLabels[current.status] ?? 'Không xác định'}</p>
        {row.isOwner && current.status === 'PENDING' && Date.parse(current.expiresAt) > Date.now() && <>
          <p>Liên kết thanh toán hết hạn {date(current.expiresAt)}</p>
          {current.qrCode && <QRCode value={current.qrCode} />}
          {current.checkoutUrl && <a target="_blank" rel="noreferrer" href={current.checkoutUrl}>Mở trang thanh toán PayOS</a>}
        </>}
        {current.status !== 'SUCCEEDED' && <button className="app-ui-button" type="button" disabled={busy} onClick={() => act('/payments/' + current.orderCode + '/reconcile')}>Kiểm tra trạng thái thanh toán</button>}
      </SectionCard>}
    </>}
  </main>
}
