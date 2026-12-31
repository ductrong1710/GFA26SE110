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
