import { useState } from 'react'
import ManagementDialog from '../../../shared/components/ManagementDialog'

export function RouteAdjustmentDialog({ systemRoute, initial, onClose, onApply }) {
  const [values, setValues] = useState({
    distanceKm: initial?.distanceKm ?? '',
    durationMinutes: initial?.durationSeconds == null ? '' : initial.durationSeconds / 60,
    source: initial?.source ?? '',
    reason: initial?.reason ?? '',
  })
  const input = key => ({ value: values[key], onChange: event => setValues({ ...values, [key]: event.target.value }) })
  return <ManagementDialog title="Điều chỉnh khoảng cách và thời gian" closeLabel="Đóng hộp thoại" onClose={onClose}>
    <form className="management-form" onSubmit={event => {
      event.preventDefault()
      if ((!values.distanceKm && !values.durationMinutes) || !values.reason.trim()) return
      onApply({
        distanceKm: values.distanceKm === '' ? null : Number(values.distanceKm),
        durationSeconds: values.durationMinutes === '' ? null : Math.round(Number(values.durationMinutes) * 60),
        source: values.source, reason: values.reason.trim(),
      })
    }}>
      {systemRoute && <p>OSRM · {systemRoute.distanceMeters / 1000} km · {Math.ceil(systemRoute.durationSeconds / 60)} phút</p>}
      <label>Khoảng cách tham khảo (km)<input type="number" min=".001" max="9999999.99" step=".001" required={!systemRoute} {...input('distanceKm')} /></label>
      <label>Thời gian tham khảo (phút)<input type="number" min="1" max="10080" step="1" required={!systemRoute} {...input('durationMinutes')} /></label>
      <label>Nguồn tham khảo<select required {...input('source')}><option value="">Chọn nguồn</option>
        <option value="GOOGLE_MAPS">Google Maps</option><option value="CUSTOMER">Khách hàng xác nhận</option><option value="OTHER">Nguồn khác</option>
      </select></label>
      <label>Lý do điều chỉnh<textarea required maxLength={1000} {...input('reason')} /></label>
      <footer><button type="button" className="app-ui-button" onClick={onClose}>Hủy</button>
        <button type="submit" className="app-ui-button app-ui-button--primary" disabled={(!values.distanceKm && !values.durationMinutes) || !values.reason.trim()}>Áp dụng</button></footer>
    </form>
  </ManagementDialog>
}
