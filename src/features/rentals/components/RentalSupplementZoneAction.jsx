import Icon from '../../../shared/components/Icon'
import './supplement-request.css'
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
  const invalid = Object.values(counts).some(value => Number(value) < 0) || selected.some(x => !Number.isInteger(x.quantity) || x.quantity > (products.find(p => p.id === x.productId)?.availableQuantity ?? 0))
  const monthly = selected.reduce((total, x) => total + x.quantity * (products.find(p => p.id === x.productId)?.estimatedMonthlyRentVnd ?? 0), 0)
  async function submit(event) {
    event.preventDefault()
    if (busy || invalid || !selected.length) return
    setBusy(true); setError('')
    try {
      const id = await api.request(endpoint + (prior ? '/' + prior.id : ''), { method: prior ? 'PUT' : 'POST',
        body: { zoneId: zone.zoneId, revision: prior?.revision ?? 0, lines: selected } })
      saved(id)
    } catch (e) { setError(e.message) } finally { setBusy(false) }
  }
  const quantity = selected.reduce((sum, line) => sum + line.quantity, 0)
  const days = Math.max(0, Math.ceil((Date.parse(zone.endsAt) - Date.now()) / 86400000))
  function changeCount(id, value) {
    setCounts(previous => ({ ...previous, [id]: value }))
  }
  return <ManagementDialog title="Thuê thêm thiết bị" className="supplement-request" closeLabel="Đóng"
    closeIcon={<Icon name="close" size={18} />} onClose={close} closeDisabled={busy}>
    <form onSubmit={submit}>
      <div className="supplement-body">
        <div className="supplement-context">
          <Icon name="map" size={22} />
          <div><strong>{zone.farm}</strong><span>{zone.zone}{zone.crop && ' · ' + zone.crop}</span></div>
          <div><strong>Còn khoảng {days} ngày</strong><span>Hết hạn {date(zone.endsAt)}</span></div>
        </div>
        <h3>Chọn thiết bị</h3>
        <ApiState vietnamese {...catalog} />
        {catalog.data && !products.length && <p role="status">Hiện chưa có thiết bị cho thuê.</p>}
        {products.length > 0 && <div className="supplement-list">
          <div className="supplement-line supplement-heading" aria-hidden="true">
            <span>Thiết bị</span><span>Đơn giá / tháng</span><span>Số lượng</span>
          </div>
          {products.map(p => {
            const count = Number(counts[p.id] || 0)
            return <div className="supplement-line" key={p.id}>
              <div className="supplement-product">
                <div className="supplement-photo">
                  {p.hasImage ? <CatalogProductImage product={p} imagePath={'/api/public-devices/' + p.id + '/image'} />
                    : <Icon name="sensor" size={22} />}
                </div>
                <div><strong>{p.title}</strong>
                  {p.measurementsJson && <small>{measurements(p.measurementsJson)}</small>}
                  <span>Còn {p.availableQuantity} thiết bị</span>
                </div>
              </div>
              <strong className="supplement-price">{formatVnd(p.estimatedMonthlyRentVnd)}<small> / tháng</small></strong>
              <div className="supplement-stepper">
                <button type="button" aria-label={'Giảm ' + p.title} disabled={busy || count <= 0}
                  onClick={() => changeCount(p.id, Math.max(0, count - 1))}><Icon name="minus" size={16} /></button>
                <input type="number" aria-label={'Số lượng ' + p.title} min="0" max={p.availableQuantity} step="1"
                  inputMode="numeric" disabled={busy} value={counts[p.id] ?? 0} onFocus={e => e.target.select()}
                  onChange={e => changeCount(p.id, e.target.value)} />
                <button type="button" aria-label={'Tăng ' + p.title} disabled={busy || count >= p.availableQuantity}
                  onClick={() => changeCount(p.id, Math.min(p.availableQuantity, count + 1))}><Icon name="plus" size={16} /></button>
              </div>
            </div>
          })}
        </div>}
        {error && <p role="alert" className="management-error">{error}</p>}
      </div>
      <footer>
        <div className="supplement-total" aria-live="polite">
          <span>{invalid ? 'Kiểm tra lại số lượng thiết bị' : <>Tạm tính mỗi tháng · {quantity} thiết bị</>}</span>
          <strong>{invalid ? '—' : formatVnd(monthly)}</strong>
        </div>
        <p>Quản trị viên sẽ kiểm tra và gửi báo phí trước khi lắp đặt.</p>
        <div className="supplement-actions">
          <button type="button" className="app-ui-button" disabled={busy} onClick={close}>Hủy</button>
          <button type="submit" className="app-ui-button app-ui-button--primary" disabled={busy || invalid || !selected.length}>
            <Icon name="send" size={16} />{busy ? 'Đang gửi…' : 'Gửi yêu cầu'}
          </button>
        </div>
      </footer>
    </form>
  </ManagementDialog>
}
