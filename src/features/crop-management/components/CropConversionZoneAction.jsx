import { useState } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { displayVietnameseTime, formatVnd } from '../../../shared/utils/display'
import { endpoint, packages, cropConversionPath } from '../constants/cropConversion.js'
import { DeviceList } from './ConversionPlan.jsx'

export function CropConversionZoneAction({ zoneId }) {
  const path = endpoint + '/zones/' + zoneId
  const result = useApiQuery(path, signal => api.request(path + '/eligibility', { signal, toast: false }), Boolean(zoneId))
  const [open, setOpen] = useState(false)
  const scope = result.data
  if (!scope) return null
  if (scope.openRequestId) return <Link className="app-ui-button" to={cropConversionPath(scope.openRequestId)}>Xem yêu cầu chuyển đổi</Link>
  if (scope.hasConflictingRequest) return <span>Khu vực đang có yêu cầu thay đổi thiết bị khác.</span>
  return <>
    <button className="app-ui-button" type="button" onClick={() => setOpen(true)}>Chuyển đổi cây trồng</button>
    {open && <RequestDialog path={path} scope={scope} close={() => setOpen(false)} />}
  </>
}

function RequestDialog({ path, scope, close }) {
  const navigate = useNavigate()
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const balance = scope.cropFlex
  async function submit(event) {
    event.preventDefault()
    if (busy) return
    const data = Object.fromEntries(new FormData(event.currentTarget))
    setBusy(true)
    setError('')
    try {
      const id = await api.request(path, { method: 'POST', retry: false, toast: false,
        body: { crop: data.crop, requestedDate: data.requestedDate || null, notes: data.notes } })
      navigate(cropConversionPath(id))
    } catch (e) { setError(e.message) } finally { setBusy(false) }
  }
  return <ManagementDialog title="Chuyển đổi cây trồng" closeLabel="Đóng" onClose={close} closeDisabled={busy}>
    <p>{scope.farm} · {scope.zone} · HĐ-{scope.rentalId}</p>
    <p>Cây trồng hiện tại {scope.crop || 'chưa ghi nhận'} · Hết hạn {displayVietnameseTime(scope.endsAt)}</p>
    <CropFlexLimit balance={balance} />
    <DeviceList devices={scope.devices} />
    <form className="management-form" onSubmit={submit}>
      <label>Cây trồng muốn chuyển đổi<input name="crop" required maxLength={150} /></label>
      <label>Ngày mong muốn chuyển đổi<input name="requestedDate" type="date" /></label>
      <label>Nhu cầu hoặc ghi chú<textarea name="notes" maxLength={2000} /></label>
      {error && <p role="alert">{error}</p>}
      <button className="app-ui-button app-ui-button--primary" type="submit" disabled={busy}>
        {busy ? 'Đang gửi…' : 'Gửi yêu cầu'}
      </button>
    </form>
  </ManagementDialog>
}

export function CropFlexLimit({ balance }) {
  if (!(balance?.limitVnd > 0)) return null
  return <dl className="farm-detail-grid">
    <div><dt>Gói CropFlex</dt><dd>{packages[balance.package] ?? 'Không mua'}</dd></div>
    <div><dt>Hạn mức ban đầu</dt><dd>{formatVnd(balance.limitVnd)}</dd></div>
    <div><dt>Đã sử dụng</dt><dd>{formatVnd(balance.usedVnd)}</dd></div>
    <div><dt>Đang giữ</dt><dd>{formatVnd(balance.heldVnd)}</dd></div>
    <div><dt>Còn khả dụng</dt><dd>{formatVnd(balance.availableVnd)}</dd></div>
  </dl>
}
