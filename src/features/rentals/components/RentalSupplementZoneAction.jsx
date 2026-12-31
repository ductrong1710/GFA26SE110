import { useState } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import ApiState from '../../../shared/components/ApiState'
import CatalogProductImage from '../../inventory/components/CatalogProductImage'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import { formatVnd } from '../../../shared/utils/display'
import { endpoint, pagePath, date, measurements } from '../utils/rentalSupplement.js'

export function RentalSupplementZoneAction({ zoneId, showEligibility = false }) {
  const navigate = useNavigate()
  const [open, setOpen] = useState(false)
  const eligible = useApiQuery('rental-supplement-zone:' + zoneId,
    signal => api.request(endpoint + '/zones/' + zoneId + '/eligibility', { signal, toast: false }), Boolean(zoneId))
  const zone = eligible.data
  if (!zone) return showEligibility
    ? (eligible.loading || eligible.error ? <ApiState {...eligible} /> : <p role="status">Khu vực này chưa đủ điều kiện thuê thêm thiết bị.</p>)
    : null
  return zone.openRequestId ? <Link className="app-ui-button" to={pagePath + '/' + zone.openRequestId}>Xem yêu cầu thuê thêm</Link>
    : <><button className="app-ui-button" type="button" onClick={() => setOpen(true)}>Thuê thêm thiết bị</button>
      {open && <RequestDialog zone={zone} close={() => setOpen(false)} saved={id => navigate(pagePath + '/' + id)} />}</>
}

export function RequestDialog({ zone, prior, close, saved }) {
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
      <p>Đơn giá theo số lượng đã chọn: {formatVnd(monthly)}/tháng. Quản trị viên sẽ kiểm tra và gửi báo phí trước khi triển khai.</p>
      {error && <p role="alert">{error}</p>}
      <button type="submit" disabled={busy || invalid || !selected.length}>Gửi yêu cầu</button>
    </form>
  </ManagementDialog>
}
