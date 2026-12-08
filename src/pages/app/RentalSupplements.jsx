import { useEffect, useState } from 'react'
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom'
import { QRCode } from 'antd'
import { api } from '../../services/api'
import { useApiQuery } from '../../services/api/useApiQuery'
import ApiState from '../../components/app/ApiState'
import CatalogProductImage from '../../components/app/CatalogProductImage'
import ManagementDialog from '../../components/app/ManagementDialog'
import RentalExceptionPanel from '../../components/app/RentalExceptionPanel'
import { DataTable, FilterBar, PageHeader, SectionCard, StatusBadge, TablePagination } from '../../components/app/ui'
import { displayVietnameseTime, formatVnd, parseVietnamDateTime } from '../../utils/display'
import { paymentStatusLabels } from './PaymentsPage'

const endpoint = '/api/rental-supplements'
const pagePath = '/app/rental-supplements'
const states = {
  Submitted: 'Chờ quản trị viên xử lý', Returned: 'Yêu cầu điều chỉnh', Quoted: 'Chờ xác nhận báo phí',
  WaitingServicePayment: 'Chờ thanh toán phí dịch vụ', ReadyForInstallation: 'Chờ phân công kỹ thuật viên',
  WaitingRentalConfirmation: 'Chờ xác nhận chi phí thuê chính thức', WaitingRentalPayment: 'Chờ thanh toán tiền thuê',
  Finalizing: 'Đang hoàn tất hồ sơ và kích hoạt', Activated: 'Đã kích hoạt', Rejected: 'Đã từ chối',
  Cancelled: 'Đã hủy', Exception: 'Cần xử lý ngoại lệ',
}
const jobStates = {
  PENDING_ACCEPTANCE: 'Chờ kỹ thuật viên tiếp nhận', ACCEPTED: 'Đang chuẩn bị thiết bị', STOCK_REVIEW: 'Chờ duyệt xuất kho',
  READY_TO_TRAVEL: 'Sẵn sàng di chuyển', TRAVELING: 'Đang di chuyển', AT_FARM: 'Đang lắp đặt',
  REPORT_SUBMITTED: 'Chờ quản trị viên duyệt báo cáo', AWAITING_CUSTOMER_ACCEPTANCE: 'Chờ khách hàng nghiệm thu',
  AWAITING_ACCEPTANCE_RESOLUTION: 'Chờ xử lý phản ánh', WAITING_SUPPLEMENT: 'Chờ thiết bị thay thế',
  REWORK: 'Cần chỉnh sửa báo cáo', DECLINED: 'Kỹ thuật viên đã từ chối', ACCEPTANCE_EXPIRED: 'Quá hạn tiếp nhận',
}
const date = value => value ? displayVietnameseTime(value) : '—'
const consent = 'Tôi đồng ý với thiết bị, số lượng, đơn giá thuê, phí dịch vụ và việc triển khai lắp đặt. Tiền thuê chính thức được tính sau nghiệm thu theo thời gian còn lại của khu vực.'
const finalConsent = 'Tôi đồng ý với thiết bị đã nghiệm thu, kỳ hạn và tiền thuê chính thức của phiên bản này.'
const requestStatus = row => row.status === 'ReadyForInstallation' && row.jobStatus ? jobStates[row.jobStatus] ?? states[row.status] : states[row.status]
const badge = row => <StatusBadge status={row.status} label={requestStatus(row)} />

export function RentalSupplementZoneAction({ zoneId }) {
  const navigate = useNavigate()
  const [open, setOpen] = useState(false)
  const eligible = useApiQuery('rental-supplement-zone:' + zoneId,
    signal => api.request(endpoint + '/zones/' + zoneId + '/eligibility', { signal, toast: false }), Boolean(zoneId))
  const zone = eligible.data
  if (!zone) return null
  return zone.openRequestId ? <Link className="app-ui-button" to={pagePath + '/' + zone.openRequestId}>Xem yêu cầu thuê thêm</Link>
    : <><button className="app-ui-button" type="button" onClick={() => setOpen(true)}>Thuê thêm thiết bị</button>
      {open && <RequestDialog zone={zone} close={() => setOpen(false)} saved={id => navigate(pagePath + '/' + id)} />}</>
}

function RequestDialog({ zone, prior, close, saved }) {
  const catalog = useApiQuery('rental-supplement-catalog', signal => api.request('/api/public-devices', { auth: false, signal, query: { pageSize: 100 } }))
  const [counts, setCounts] = useState(() => Object.fromEntries((prior?.lines ?? []).map(x => [x.productId, x.quantity])))
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const products = (catalog.data?.items ?? catalog.data ?? []).filter(x => x.allowRental && x.availableQuantity > 0)
  const selected = Object.entries(counts).filter(([, qty]) => Number(qty) > 0).map(([productId, quantity]) => ({ productId: Number(productId), quantity: Number(quantity) }))
  const invalid = selected.some(x => !Number.isInteger(x.quantity) || x.quantity > (products.find(p => p.id === x.productId)?.availableQuantity ?? 0))
  const monthly = selected.reduce((total, x) => total + x.quantity * (products.find(p => p.id === x.productId)?.estimatedMonthlyRentVnd ?? 0), 0)
  async function submit(event) {
    event.preventDefault()
    setBusy(true); setError('')
    try {
      const id = await api.request(endpoint + (prior ? '/' + prior.id : ''), { method: prior ? 'PUT' : 'POST',
        body: { zoneId: zone.zoneId, revision: prior?.revision ?? 0, lines: selected } })
      saved(id)
    } catch (e) { setError(e.message) } finally { setBusy(false) }
  }
  return <ManagementDialog title="Thuê thêm thiết bị" closeLabel="Đóng" onClose={close} closeDisabled={busy}>
    <p>{zone.farm} · {zone.zone}{zone.crop && ' · ' + zone.crop}</p>
    <p>Hết hạn {date(zone.endsAt)} · Còn khoảng {Math.max(0, Math.ceil((Date.parse(zone.endsAt) - Date.now()) / 86400000))} ngày</p>
    <ApiState vietnamese {...catalog} />
    <form className="management-form" onSubmit={submit}>
      {products.map(p => <label key={p.id}>
        <CatalogProductImage product={p} imagePath={'/api/public-devices/' + p.id + '/image'} />
        <span>{p.title} · {formatVnd(p.estimatedMonthlyRentVnd)}/tháng · Khả dụng {p.availableQuantity}</span>
        {p.measurementsJson && <small>{measurements(p.measurementsJson)}</small>}
        <input type="number" aria-label={'Số lượng ' + p.title} min="0" max={p.availableQuantity} step="1"
          value={counts[p.id] ?? ''} onChange={e => setCounts({ ...counts, [p.id]: e.target.value })} />
      </label>)}
      <p>Đơn giá theo số lượng đã chọn: {formatVnd(monthly)}/tháng. quản trị viên sẽ kiểm tra và gửi báo phí trước khi triển khai.</p>
      {error && <p role="alert">{error}</p>}
      <button type="submit" disabled={busy || invalid || !selected.length}>Gửi yêu cầu</button>
    </form>
  </ManagementDialog>
}

function measurements(raw) {
  try { return JSON.parse(raw).join(' · ') } catch { return '' }
}

export function RentalSupplementLinks({ contractId }) {
  const result = useApiQuery('contract-rental-supplements:' + contractId,
    signal => api.request(endpoint + '/contract/' + contractId, { signal }), Boolean(contractId))
  if (!result.data?.length) return null
  return <SectionCard title="Thiết bị thuê bổ sung">
    {result.data.map(row => <div key={row.id}>
      <p><Link to={pagePath + '/' + row.id}>Phiếu thuê bổ sung #{row.id}</Link> · {formatVnd(row.finalQuote.price.rent.amountVnd)}</p>
      <ul>{row.finalQuote.price.devices.map(device => <li key={device.serialId}>{device.name} · số sê-ri {device.serial}</li>)}</ul>
    </div>)}
  </SectionCard>
}

export default function RentalSupplementsPage() {
  const { id } = useParams()
  return id ? <Detail key={id} id={id} /> : <List />
}

function List() {
  const [params, setParams] = useSearchParams()
  const search = params.get('search') ?? '', status = params.get('status') ?? '', page = Number(params.get('page')) || 1
  const result = useApiQuery(endpoint + params.toString(),
    signal => api.request(endpoint, { query: { search, status, page }, signal }))
  const pagination = result.data?.pagination
  function update(key, value) {
    const next = new URLSearchParams(params)
    if (key !== 'page') next.delete('page')
    if (value) next.set(key, value); else next.delete(key)
    setParams(next, { replace: true })
  }
  return <div className="app-ui">
    <PageHeader title="Thuê bổ sung thiết bị" />
    <FilterBar label="Lọc yêu cầu thuê bổ sung">
      <label>Tìm kiếm<input type="search" value={search} maxLength={255} onChange={e => update('search', e.target.value)} /></label>
      <label>Trạng thái<select value={status} onChange={e => update('status', e.target.value)}>
        <option value="">Tất cả</option>{Object.entries(states).map(([key, label]) => <option key={key} value={key}>{label}</option>)}
      </select></label>
    </FilterBar>
    <DataTable vietnamese caption="Yêu cầu thuê bổ sung" rowKey="id" rows={result.data?.items ?? []} loading={result.loading}
      error={result.error?.message} columns={[
        { key: 'id', header: 'Mã', render: id => '#' + id }, { key: 'customer', header: 'Khách hàng' },
        { key: 'zone', header: 'Trang trại và khu vực', render: zone => zone.farm + ' · ' + zone.zone },
        { key: 'status', header: 'Trạng thái', render: (_, row) => badge(row) },
        { key: 'action', header: 'Thao tác', render: (_, row) => <Link to={pagePath + '/' + row.id + (params.size ? '?' + params : '')}>Xem chi tiết</Link> },
      ]} footer={pagination && <TablePagination {...pagination} page={page} onPageChange={value => update('page', value)} itemLabel="yêu cầu" />} />
  </div>
}

function AdminActions({ row, run, busy }) {
  const offices = useApiQuery('rental-supplement-offices', signal => api.request('/api/site-visit-offices', { signal }))
  const [notes, setNotes] = useState('')
  function quote(event) {
    event.preventDefault()
    const values = new FormData(event.currentTarget)
    run('/quotes', { revision: row.revision, officeCode: values.get('office'),
      estimatedCompletion: parseVietnamDateTime(values.get('completion')).toISOString(),
      configurationRequired: values.has('configuration'),
      adjustedDistanceKm: values.get('km') ? Number(values.get('km')) : null, adjustmentReason: values.get('reason') || null })
  }
  return <SectionCard title="Lập báo phí dự kiến">
    <ApiState vietnamese {...offices} />
    <form className="management-form" onSubmit={quote}>
      <label>Cơ sở<select name="office" required defaultValue=""><option value="">Chọn cơ sở</option>
        {(offices.data ?? []).filter(x => x.coordinates).map(x => <option key={x.code} value={x.code}>{x.label}</option>)}
      </select></label>
      <label>Hoàn thành dự kiến (giờ Việt Nam)<input type="datetime-local" name="completion" required /></label>
      <label><input type="checkbox" name="configuration" /> Tính phí cấu hình và kiểm thử</label>
      <label>Khoảng cách một chiều điều chỉnh (km)<input name="km" type="number" min="0.001" step="0.001" /></label>
      <label>Lý do điều chỉnh khoảng cách<textarea name="reason" maxLength={1000} /></label>
      <button disabled={busy || offices.loading}>Gửi báo phí và giữ kho</button>
    </form>
    <div className="management-form">
      <label>Lý do trả lại hoặc từ chối<textarea value={notes} onChange={e => setNotes(e.target.value)} maxLength={1000} /></label>
      <button type="button" disabled={busy || !notes.trim()} onClick={() => run('/review', { revision: row.revision, reason: notes, reject: false })}>Yêu cầu điều chỉnh</button>
      <button type="button" disabled={busy || !notes.trim()} onClick={() => run('/review', { revision: row.revision, reason: notes, reject: true })}>Từ chối</button>
    </div>
  </SectionCard>
}

function PaymentClock({ expiresAt }) {
  const [now, setNow] = useState(Date.now)
  useEffect(() => {
    const timer = setInterval(() => setNow(Date.now()), 1000)
    return () => clearInterval(timer)
  }, [])
  const seconds = Math.max(0, Math.ceil((Date.parse(expiresAt) - now) / 1000))
  return <p>{seconds ? 'Còn ' + [Math.floor(seconds / 3600), Math.floor(seconds / 60) % 60, seconds % 60].map(x => String(x).padStart(2, '0')).join(':')
    : 'Đã đến hạn. Hãy kiểm tra trạng thái thanh toán.'}</p>
}

function Detail({ id }) {
  const path = endpoint + '/' + id
  const [params] = useSearchParams()
  const result = useApiQuery(path, signal => api.request(path, { signal }), true, 5000)
  const payments = useApiQuery(path + '/payments', signal => api.request(path + '/payments', { signal }), Boolean(result.data), 5000)
  const [edit, setEdit] = useState(false)
  const [agreed, setAgreed] = useState('')
  const [decline, setDecline] = useState(null)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  async function run(action, body) {
    setBusy(true); setError('')
    try {
      await api.request(path + action, { method: 'POST', body })
      result.reload(); payments.reload()
      return true
    } catch (e) { setError(e.message) } finally { setBusy(false) }
  }
  async function download(version) {
    try {
      const blob = await api.request(path + '/documents/' + version, { responseType: 'blob' })
      const url = URL.createObjectURL(blob)
      const link = document.createElement('a'); link.href = url; link.download = 'thue-bo-sung-' + id + '.pdf'; link.click()
      setTimeout(() => URL.revokeObjectURL(url), 1000)
    } catch (e) { setError(e.message) }
  }
  const row = result.data
  const quote = row?.quotes[0], final = row?.finalQuote
  const current = payments.data?.[0]
  const quoteCurrent = final && Date.parse(final.expiresAt) > Date.now()
  const blocked = ['CREATING', 'PENDING', 'RECONCILIATION_REQUIRED'].includes(current?.status)
  const canDecline = row && !row.admin && ['Quoted', 'WaitingServicePayment'].includes(row.status)
    && quote && !quote.declinedAt && Date.parse(quote.expiresAt) > Date.now()
  return <div className="app-ui">
    <PageHeader title={'Yêu cầu thuê bổ sung #' + id} breadcrumbs={[{ to: pagePath + (params.size ? '?' + params : ''), label: 'Thuê bổ sung thiết bị' }]} />
    <ApiState vietnamese {...result} />
    {error && <p role="alert">{error}</p>}
    {row && <>
      <SectionCard title={row.zone.farm + ' · ' + row.zone.zone} actions={badge(row)}>
        <p>{row.customer} · <Link to={'/app/rental-contracts/electronic/' + row.zone.contractId}>HĐ-{row.zone.contractId}</Link> · khu vực hết hạn {date(row.zone.endsAt)}</p>
        {row.reviewReason && <p>{row.reviewReason}</p>}
        <DataTable vietnamese rows={row.lines} rowKey="productId" columns={[
          { key: 'title', header: 'Thiết bị' }, { key: 'sku', header: 'SKU' }, { key: 'quantity', header: 'Số lượng' },
          { key: 'monthlyRentVnd', header: 'Đơn giá tháng hiện hành', render: formatVnd }, { key: 'available', header: 'Tồn khả dụng' },
        ]} />
        {row.admin && row.installationRequestId && <Link to={'/app/installation-requests/' + row.installationRequestId}>Mở yêu cầu lắp đặt</Link>}
        {row.jobId && <> · <Link to={'/app/installation-jobs/' + row.jobId}>Xem nhiệm vụ KTV</Link></>}
        {row.jobId && <p><Link to={'/app/installation-jobs/' + row.jobId + '/acceptance'}>Mở trang nghiệm thu</Link></p>}
        {!row.admin && row.status === 'Returned' && <button type="button" onClick={() => setEdit(true)}>Điều chỉnh yêu cầu</button>}
      </SectionCard>
      {edit && <RequestDialog zone={row.zone} prior={row} close={() => setEdit(false)} saved={() => { setEdit(false); result.reload() }} />}
      {row.admin && row.status === 'Submitted' && <AdminActions row={row} run={run} busy={busy} />}
      {row.admin && ['Exception', 'Finalizing', 'Cancelled'].includes(row.status) &&
        <RentalExceptionPanel path={path} status={row.status} revision={row.revision} busy={busy} onAction={run} />}
      {quote && <SectionCard title={'Báo phí dự kiến · phiên bản ' + quote.version}>
        <p>Cơ sở {quote.price.office} · {(quote.price.chargedMeters / 1000).toLocaleString('vi-VN')} km một chiều</p>
        <p>Dự kiến hoàn thành {date(quote.price.estimatedCompletion)} · Báo phí hết hạn {date(quote.expiresAt)}</p>
        <ul>{quote.price.lines.map(line => <li key={line.productId}>{line.title} × {line.quantity} · {formatVnd(line.monthlyRentVnd)}/tháng</li>)}</ul>
        <p>Di chuyển {formatVnd(quote.price.travelVnd)} · Lắp đặt {formatVnd(quote.price.installationVnd)} · Cấu hình {formatVnd(quote.price.configurationVnd)}</p>
        <p>Đợt 1 {formatVnd(quote.price.serviceVnd)} · Tiền thuê tham khảo {formatVnd(quote.price.estimatedRent.amountVnd)} · Tổng dự kiến {formatVnd(quote.price.serviceVnd + quote.price.estimatedRent.amountVnd)}</p>
        {quote.acceptedAt && <p>Đã xác nhận {date(quote.acceptedAt)}</p>}
        {quote.declinedAt && <p>Đã từ chối {date(quote.declinedAt)}{quote.declineReason && ' · ' + quote.declineReason}</p>}
        {canDecline && row.status === 'Quoted' && <>
          <label><input type="checkbox" checked={agreed === quote.sha256} onChange={e => setAgreed(e.target.checked ? quote.sha256 : '')} /> {consent}</label>
          <button type="button" disabled={busy || agreed !== quote.sha256} onClick={() => run('/confirm', { version: quote.version, sha256: quote.sha256, accepted: true })}>Đồng ý báo phí</button>
        </>}
        {canDecline && <button type="button" className="app-ui-button" disabled={busy}
          onClick={() => setDecline({ revision: row.revision, version: quote.version, sha256: quote.sha256, reason: '' })}>Từ chối báo giá</button>}
        {!row.admin && row.status === 'WaitingServicePayment' && !blocked && <button type="button" disabled={busy} onClick={() => run('/checkout')}>Thanh toán phí dịch vụ</button>}
        {row.quotes.length > 1 && <details><summary>Lịch sử báo phí</summary><ul>{row.quotes.map(x => <li key={x.version}>Phiên bản {x.version} · Phí dịch vụ {formatVnd(x.price.serviceVnd)} · {x.acceptedAt ? date(x.acceptedAt) : 'Chưa xác nhận'}</li>)}</ul></details>}
      </SectionCard>}
      {!row.admin && ['WaitingRentalConfirmation', 'WaitingRentalPayment'].includes(row.status) && !quoteCurrent && !blocked &&
        <button type="button" disabled={busy} onClick={() => run('/final-quote')}>Tính chi phí thuê chính thức</button>}
      {final && <SectionCard title={'Chi phí thuê chính thức · phiên bản ' + final.version}>
        <p>Ngày tính {final.price.startDate.split('-').reverse().join('/')} · Hết hạn khu vực {date(final.price.zoneEndsAt)}</p>
        <p>{final.price.rent.months} tháng và {final.price.rent.days} ngày · Tiền thuê {formatVnd(final.price.rent.amountVnd)} · Phí dịch vụ đã xử lý {formatVnd(final.price.serviceVnd)}</p>
        <ul>{final.price.devices.map(d => <li key={d.serialId}>{d.name} · số sê-ri {d.serial}</li>)}</ul>
        {!row.admin && row.status === 'WaitingRentalConfirmation' && quoteCurrent && <>
          <label><input type="checkbox" checked={agreed === final.sha256} onChange={e => setAgreed(e.target.checked ? final.sha256 : '')} /> {finalConsent}</label>
          <button type="button" disabled={busy || agreed !== final.sha256} onClick={() => run('/confirm-final', { version: final.version, sha256: final.sha256, accepted: true })}>Xác nhận chi phí thuê</button>
        </>}
        {!row.admin && row.status === 'WaitingRentalPayment' && quoteCurrent && !blocked &&
          <button type="button" disabled={busy} onClick={() => run('/rent-checkout')}>Thanh toán tiền thuê</button>}
        {final.hasDocument && <>
          <button type="button" onClick={() => download(final.version)}>Tải phiếu xác nhận thuê bổ sung</button>
          {final.pdfSha256 && <details><summary>Thông tin chứng từ</summary>
            <p>Phiên bản {final.version} · Xác nhận {date(final.acceptedAt)}</p>
            <p style={{ overflowWrap: 'anywhere' }}>SHA-256 PDF {final.pdfSha256}</p>
          </details>}
        </>}
      </SectionCard>}
      {current && <SectionCard title="Thanh toán PayOS">
        <p>Giao dịch #{current.orderCode} · {formatVnd(current.amountVnd)} · {paymentStatusLabels[current.status]}</p>
        {current.status === 'PENDING' && !quote?.declinedAt && <>
          <PaymentClock expiresAt={current.expiresAt} />
          {current.qrCode && <QRCode value={current.qrCode} size={176} />}
          {current.checkoutUrl && <p><a href={current.checkoutUrl} target="_blank" rel="noreferrer">Mở trang thanh toán</a></p>}
        </>}
        {blocked && <button type="button" disabled={busy} onClick={() => run('/payments/' + current.orderCode + '/reconcile')}>Kiểm tra thanh toán với PayOS</button>}
        <details><summary>Lịch sử thanh toán</summary><ul>{payments.data.map(x => <li key={x.orderCode}>#{x.orderCode} · {formatVnd(x.amountVnd)} · {paymentStatusLabels[x.status]}</li>)}</ul></details>
      </SectionCard>}
      {!row.admin && row.status === 'Finalizing' && <button type="button" disabled={busy} onClick={() => run('/retry-activation')}>Thử hoàn tất và kích hoạt lại</button>}
      {decline && <ManagementDialog title="Từ chối báo giá thuê bổ sung" onClose={() => setDecline(null)} closeDisabled={busy}>
        <form className="management-form" onSubmit={async event => {
          event.preventDefault()
          if (!busy && await run('/decline', decline)) setDecline(null)
        }}>
          <p>Hệ thống sẽ đối soát khoản thanh toán hiện có trước khi đóng hồ sơ.</p>
          <label>Lý do từ chối (không bắt buộc)<textarea maxLength={1000} value={decline.reason}
            onChange={event => setDecline({ ...decline, reason: event.target.value })} /></label>
          {error && <p role="alert">{error}</p>}
          <button type="submit" className="app-ui-button app-ui-button--primary" disabled={busy}>Xác nhận từ chối</button>
        </form>
      </ManagementDialog>}
    </>}
  </div>
}
