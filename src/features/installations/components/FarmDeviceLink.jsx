import { useState } from 'react'
import PlacementDeviceSelect from './PlacementDeviceSelect'
import SensorLocationMap from '../../sensors/components/SensorLocationMap'
import { isPointInsidePolygon } from '../../../shared/utils/geo'

function initial(rows) {
  return String((rows.find(d => d.positionConfirmed) ?? (rows.length === 1 ? rows[0] : null))?.serialId ?? '')
}

export default function FarmDeviceLink({ view, pending, change, onFault }) {
  const devices = view.devices.filter(d => d.equipmentScope === 'FARM' && d.lineId != null)
  const aircraft = devices.filter(d => d.deploymentRole === 'UAV')
  const receivers = devices.filter(d => d.deploymentRole === 'UAV_GATEWAY')
  const [uavId, selectUav] = useState(() => initial(aircraft))
  const [piId, selectPi] = useState(() => initial(receivers))
  const uav = aircraft.find(d => String(d.serialId) === uavId)
  const pi = receivers.find(d => String(d.serialId) === piId)
  const linked = uav?.positionConfirmed && pi?.positionConfirmed
  const [editing, setEditing] = useState(false)
  const [point, setPoint] = useState(() => ({ latitude: uav?.latitude ?? '', longitude: uav?.longitude ?? '' }))
  const [notes, setNotes] = useState(uav?.notes ?? '')
  const boundary = view.actualGeometry?.farm?.confirmedOnSite ? view.actualGeometry.farm.boundary : view.farmBoundary
  const latitude = Number(point.latitude)
  const longitude = Number(point.longitude)
  const hasPoint = point.latitude !== '' && point.longitude !== '' && Number.isFinite(latitude) && Number.isFinite(longitude)
  const valid = hasPoint && boundary && isPointInsidePolygon({ latitude, longitude }, boundary)
  const pick = (title, rows, device, select) => <div className="farm-link-device">
    {rows.length > 1 && !device?.positionConfirmed ?
      <PlacementDeviceSelect required title={title} devices={rows} value={device?.serialId}
        onChange={select} disabled={pending} /> :
      <><span>{title}</span><strong>{device?.serial ?? 'Chưa được cấp phát'}</strong></>}
    {device && <small>{device.name}</small>}
    {device && onFault && <button type="button" className="app-ui-button" disabled={pending}
      aria-label={'Báo lỗi ' + device.serial} onClick={() => onFault(device)}>Báo lỗi</button>}
  </div>
  return <div className="farm-link">
    <div className="farm-link-pair">
      {pick('UAV', aircraft, uav, id => { selectUav(id); setPoint({ latitude: '', longitude: '' }); setNotes('') })}
      <span className="farm-link-join">Gắn bộ thu</span>
      {pick('UAV Gateway (Raspberry Pi)', receivers, pi, selectPi)}
    </div>
    {linked && !editing ? <div className="farm-link-actions">
      <strong>Đã liên kết · Điểm cất/hạ cánh {uav.latitude}, {uav.longitude}</strong>
      <button type="button" className="app-ui-button" disabled={pending} onClick={() => setEditing(true)}>Chỉnh sửa vị trí UAV</button>
    </div> : !aircraft.length || !receivers.length ? <p role="status">Cần cấp đủ UAV và bộ thu chính cho công việc này.</p> :
      !boundary ? <p role="status">Xác nhận ranh giới nông trại trước khi đặt điểm cất/hạ cánh.</p> :
      <div className="farm-link-editor">
        <SensorLocationMap vietnamese {...point} device={uav} farm={{ boundary }} disabled={pending}
          onChange={setPoint} farmTakeoff />
        <div className="farm-link-fields">
          <strong>Điểm cất/hạ cánh UAV</strong>
          <p>Bộ thu gắn trên UAV và dùng chung vị trí này.</p>
          {[['latitude', 'Vĩ độ'], ['longitude', 'Kinh độ']].map(([key, label]) =>
            <label key={key}>{label}<input type="number" step="any" disabled={pending} value={point[key]}
              onChange={event => setPoint({ ...point, [key]: event.target.value })} /></label>)}
          {hasPoint && !valid && <p role="alert">Điểm cất/hạ cánh phải nằm trong nông trại.</p>}
          <label>Ghi chú (không bắt buộc)<textarea maxLength={2000} disabled={pending} value={notes}
            onChange={event => setNotes(event.target.value)} /></label>
          <div className="farm-link-actions">
            <button type="button" className="app-ui-button app-ui-button--primary"
              disabled={pending || !uav || !pi || !valid} onClick={() => change('/connections/assign-uav',
                { uavSerialId: uav.serialId, uavGatewaySerialId: pi.serialId, latitude, longitude, notes }, 'PUT')}>
              {pending ? 'Đang lưu…' : linked ? 'Cập nhật vị trí' : 'Xác nhận liên kết'}
            </button>
            {linked && <button type="button" className="app-ui-button" disabled={pending} onClick={() => {
              setPoint({ latitude: uav.latitude, longitude: uav.longitude })
              setNotes(uav.notes ?? '')
              setEditing(false)
            }}>Hủy</button>}
          </div>
        </div>
      </div>}
  </div>
}
