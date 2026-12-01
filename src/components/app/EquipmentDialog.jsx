import { displayStatus } from '../../utils/vietnamese.js'
import { useState } from 'react'
import ManagementDialog from './ManagementDialog'
import SensorLocationMap from './SensorLocationMap'
import { GATEWAY_TYPES, deviceAssignmentLocked } from '../../services/api/selectors'

export default function EquipmentDialog({ kind, record, mode = 'edit', workspace, operations, currentFarm, onSave, onClose }) {
  const [pending, setPending] = useState(false)
  const originalFarm = kind === 'sensor' ? workspace.zones.find(({ id }) => id === record?.zoneId)?.farmId : record?.farmId
  const farmId = originalFarm ?? currentFarm.id ?? workspace.farms[0]?.id ?? ''
  const [values, setValues] = useState(() => ({ farmId, zoneId: workspace.zones.find((zone) => zone.farmId === farmId)?.id ?? '',
    deviceCode: '', code: '', name: '', model: '', gatewayType: 'RASPBERRY_PI', softwareVersion: '', isActive: true, status: 'OFFLINE', latitude: '', longitude: '', localX: '', localY: '',
    ...record, ...(mode === 'toggle' ? { isActive: !record.isActive } : {}) }))
  const [error, setError] = useState('')
  const label = kind === 'sensor' ? "Cảm biến" : kind === 'uav' ? 'UAV' : "Bộ thu dữ liệu"
  const title = mode === 'assign' ? kind === 'sensor' ? "Gán vào khu vực" : "Gán / gỡ bộ thu dữ liệu"
    : mode === 'toggle' ? `${values.isActive ? "Bật" : "Tắt"} ${label}` : `${record ? "Chỉnh sửa" : "Đăng ký"} ${label}`
  const change = (key, value) => setValues({ ...values, [key]: value })
  const text = (key, name, props = {}) => <label>{name}<input value={values[key] ?? ''} onChange={(event) => change(key, event.target.value)} maxLength={120} {...props} /></label>
  const select = (key, name, options, props = {}) => <label>{name}<select aria-label={name} value={values[key] ?? ''} onChange={(event) => change(key, event.target.value)} {...props}>{options.map(([value, title]) => <option key={value} value={value}>{title}</option>)}</select></label>
  const zones = workspace.zones.filter((zone) => zone.farmId === Number(values.farmId))
  const assignmentLocked = kind === 'gateway' && record && deviceAssignmentLocked('gateway', record.id, operations.missions)
  const chooseFarm = <label>Nông trại<select aria-label="Nông trại" required disabled={pending} value={values.farmId} onChange={(event) => setValues({ ...values, farmId: event.target.value, zoneId: workspace.zones.find((zone) => zone.farmId === Number(event.target.value))?.id ?? '' })}>{workspace.farms.map((farm) => <option key={farm.id} value={farm.id}>{farm.name}</option>)}</select></label>
  return <ManagementDialog title={title} onClose={onClose}><form onSubmit={async (event) => { event.preventDefault(); setPending(true); try { await onSave(values) } catch (err) { setError(err.message) } finally { setPending(false) } }}>
    <div className="management-form">
      {mode === 'toggle' ? <p>{values.isActive ? "Bật" : "Tắt"} <strong>{record.deviceCode ?? record.code}</strong> cho lần thu thập sau? Dữ liệu đã đo và trạng thái liên lạc được giữ nguyên.</p>
        : mode === 'assign' && kind === 'gateway' ? <>
          <p>{record.code} · {workspace.farms.find(({ id }) => id === record.farmId)?.name}</p>
          {select('uavId', "Thiết bị bay được gán", [['', "Chưa phân công"], ...operations.uavs.filter((uav) => uav.farmId === record.farmId).map((uav) => [uav.id, `${uav.code} — ${uav.name}`])], { disabled: assignmentLocked })}
          {assignmentLocked && <p className="management-note">Bộ thu đang tham gia nhiệm vụ. Chỉ có thể đổi phân công khi nhiệm vụ kết thúc.</p>}
        </> : <>
          {mode !== 'assign' && <>{text(kind === 'sensor' ? 'deviceCode' : 'code', "Mã thiết bị", { required: true, disabled: Boolean(record), maxLength: 40 })}{text('name', "Tên", { required: true })}</>}
          {kind === 'sensor' && chooseFarm}
          {kind === 'sensor' ? <>
            {select('zoneId', "Khu vực", [['', "Chọn khu vực"], ...zones.map((zone) => [zone.id, zone.name])], { required: true })}
          </> : kind === 'uav' ? <>
            {text('model', "Mẫu thiết bị", { required: true })}
          </> : <>{select('gatewayType', "Loại thiết bị", GATEWAY_TYPES.map((item) => [item, displayStatus(item)]))}{text('softwareVersion', "Phiên bản phần mềm", { required: true, maxLength: 40 })}<p className="management-note">Đăng ký bộ thu trước, rồi gán vào thiết bị bay trong danh sách được phép.</p></>}
          {!record && <p className="management-note">Thiết bị mới chưa có dữ liệu đo. Đăng ký không tự tạo kết nối hoặc kênh cảm biến.</p>}
        </>}
      {kind === 'sensor' && mode === 'edit' && <SensorLocationMap latitude={values.latitude} longitude={values.longitude}
        farm={workspace.farms.find(farm => farm.id === Number(values.farmId))}
        zone={zones.find(zone => zone.id === Number(values.zoneId))} disabled={pending}
        onChange={coordinates => setValues(current => ({ ...current, ...coordinates }))} />}
      {mode !== 'toggle' && mode !== 'assign' && <>{text('status', "Trạng thái ghi nhận", { required: true, readOnly: kind === 'gateway' })}{kind === 'gateway' && <p className="management-note">Trạng thái bộ thu dựa trên lần liên lạc gần nhất với hệ thống.</p>}{kind === 'sensor' && <>{text('latitude', "Vĩ độ", { type: 'number', step: 'any' })}{text('longitude', "Kinh độ", { type: 'number', step: 'any' })}{text('localX', "Tọa độ X cục bộ", { type: 'number', step: 'any' })}{text('localY', "Tọa độ Y cục bộ", { type: 'number', step: 'any' })}</>}</>}
      {error && <p className="management-error" role="alert">{error}</p>}
    </div>
    <footer><button type="button" className="app-ui-button" onClick={onClose}>Hủy</button><button type="submit" className="app-ui-button app-ui-button--primary" disabled={pending || (mode === 'assign' && assignmentLocked)}>Lưu</button></footer>
  </form></ManagementDialog>
}
