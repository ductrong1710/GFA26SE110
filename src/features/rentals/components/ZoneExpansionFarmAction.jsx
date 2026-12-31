import Icon from '../../../shared/components/Icon'
import './zone-request.css'
import { useState } from 'react'
import { useLocation, useNavigate } from 'react-router-dom'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import ApiState from '../../../shared/components/ApiState'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import { endpoint, zoneExpansionPath, date } from '../utils/zoneExpansion.js'

export function ZoneExpansionFarmAction({ farmId, showEligibility = false }) {
  const path = endpoint + '/farms/' + farmId
  const result = useApiQuery(path, signal => api.request(path + '/eligibility', { signal, toast: false }), Boolean(farmId))
  const [open, setOpen] = useState(false)
  if (!result.data?.contracts.length) return showEligibility
    ? (result.loading || result.error ? <ApiState {...result} /> : <p role="status">Nông trại này chưa có hợp đồng đủ điều kiện mở rộng.</p>)
    : null
  return <>
    <button className="app-ui-button" type="button" onClick={() => setOpen(true)}>Đăng ký thuê cho khu vực mới</button>
    {open && <RequestDialog path={path} context={result.data} close={() => setOpen(false)} />}
  </>
}

function RequestDialog({ path, context, close }) {
  const navigate = useNavigate()
  const { search } = useLocation()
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
      navigate(zoneExpansionPath(id), { state: { farmSearch: search } })
    } catch (err) { setError(err.message) } finally { setBusy(false) }
  }
  return <ManagementDialog title="Đăng ký thuê cho khu vực mới" className="zone-request" closeIcon={<Icon name="close" size={18} />} onClose={close} closeDisabled={busy}>
    <form onSubmit={save}>
      <div className="zone-request__body">
        <div className="zone-request__summary">
          <div><Icon name="map" size={20} /><div><strong>{context.farm}</strong><span>{context.address}</span></div></div>
          <div><Icon name="mail" size={20} /><div><strong>{context.customer}</strong><span>{context.email}</span></div></div>
        </div>
        <fieldset>
          <legend>Hợp đồng và liên hệ</legend>
          <div className="zone-request__grid">
            <label>Hợp đồng chính
              <select name="contractId" required defaultValue={context.contracts.length === 1 ? context.contracts[0].id : ''}>
                <option value="" disabled>Chọn hợp đồng chính</option>
                {context.contracts.map(contract => <option key={contract.id} value={contract.id}>HĐ-{contract.id} · Hết hạn {date(contract.endsAt)}</option>)}
              </select>
            </label>
            <label>Số điện thoại<input name="phone" type="tel" autoComplete="tel" required defaultValue={context.phone ?? ''} /></label>
          </div>
        </fieldset>
        <fieldset>
          <legend>Khu vực và thời hạn thuê</legend>
          <div className="zone-request__grid">
            <label>Tên khu vực dự kiến<input name="zoneName" required maxLength={120} placeholder="Ví dụ: Khu vực C" /></label>
            <label>Cây trồng<input name="crop" required maxLength={120} placeholder="Ví dụ: Cà phê" /></label>
            <label>Diện tích dự kiến (ha)<input name="areaHa" type="number" min="0.0001" step="any" required placeholder="Ví dụ: 0,5" /></label>
            <div className="zone-request__duration">
              <label>Số tháng thuê<input name="months" type="number" min="0" step="1" required defaultValue="0" /></label>
              <label>Số ngày lẻ<input name="days" type="number" min="0" step="1" required defaultValue="0" /></label>
            </div>
          </div>
        </fieldset>
        <div className="zone-request__grid">
          <label>Nhu cầu giám sát<textarea name="monitoring" required rows={3} placeholder="Ví dụ: Theo dõi nhiệt độ và độ ẩm đất" /></label>
          <label><span>Ghi chú tư vấn <small>(tùy chọn)</small></span><textarea name="notes" rows={3} placeholder="Thông tin thêm cho kỹ sư" /></label>
        </div>
        {error && <p role="alert" className="management-error">{error}</p>}
      </div>
      <footer>
        <button type="button" className="app-ui-button" disabled={busy} onClick={close}>Hủy</button>
        <button type="submit" className="app-ui-button app-ui-button--primary" disabled={busy}>
          <Icon name="send" size={16} />{busy ? 'Đang gửi…' : 'Gửi yêu cầu tư vấn'}
        </button>
      </footer>
    </form>
  </ManagementDialog>
}
