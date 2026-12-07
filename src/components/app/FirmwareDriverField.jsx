import { useId, useState } from 'react'
import { listAll } from '../../services/api/resources'
import { useApiQuery } from '../../services/api/useApiQuery'

export default function FirmwareDriverField({ value, onChange, current, compatible = true, disabled = false }) {
  const id = useId()
  const [choice, setChoice] = useState(current)
  const catalog = useApiQuery('inventory-firmware-drivers', signal => listAll('/api/admin/sensor-drivers', {}, signal))
  const options = catalog.data ?? []
  const selected = options.find(row => row.id === value) ?? (choice?.id === value ? choice : current?.id === value ? current : null)
  const rows = selected && !options.some(row => row.id === value) ? [selected, ...options] : options
  return <div className="management-form">
    <label htmlFor={id}>Driver IoT tương thích</label>
    <select id={id} name="firmwareDriverId" value={value || ''} aria-describedby={id + '-help'}
      disabled={disabled || catalog.loading || !!catalog.error || !compatible}
      onChange={event => {
        const next = Number(event.target.value)
        setChoice(rows.find(row => row.id === next))
        onChange(next)
      }}>
      <option value="">Chưa có driver tương thích</option>
      {rows.map(row => <option key={row.id} value={row.id} disabled={row.status !== 'ACTIVE' && row.id !== current?.id}>
        {row.driverCode} — {row.displayName} · {row.boardType} · FW {row.firmwareVersion} / driver {row.driverVersion}
        {row.status === 'DEPRECATED' ? ' · Ngừng chọn mới' : ''}
      </option>)}
    </select>
    <small id={id + '-help'}>Áp dụng cho toàn bộ serial cùng SKU. Chọn đúng board và phiên bản firmware đã kiểm chứng; lựa chọn này chưa cấu hình GPIO hoặc tự kích hoạt thiết bị.</small>
    {catalog.loading && <p role="status">Đang tải catalog driver…</p>}
    {catalog.error && <p role="alert">Không tải được catalog driver. Lựa chọn hiện tại được giữ nguyên.</p>}
    {!catalog.loading && !catalog.error && !options.length && <p>Chưa có driver được phát hành. Có thể nhập kho ở trạng thái chưa cấu hình.</p>}
    {!compatible && <p>Chỉ chọn driver firmware cho loại cảm biến. Bỏ liên kết trước khi đổi sang loại khác.</p>}
    {selected && <p>ID {selected.id} · {selected.status === 'DEPRECATED' ? 'Driver đã ngừng chọn mới; liên kết lịch sử được giữ.' : 'Driver đã phát hành.'}</p>}
    <div className="app-ui-actions">
      <button type="button" className="app-ui-button" disabled={disabled || catalog.loading} onClick={catalog.reload}>Tải lại catalog driver</button>
      {!!value && <button type="button" className="app-ui-button" disabled={disabled} onClick={() => onChange(0)}>Bỏ liên kết driver firmware</button>}
    </div>
  </div>
}
