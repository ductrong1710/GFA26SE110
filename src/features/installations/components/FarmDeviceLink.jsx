import { useState } from 'react'
import PlacementDeviceSelect from './PlacementDeviceSelect'

function initial(rows) {
  return String((rows.find(d => d.positionConfirmed) ?? (rows.length === 1 ? rows[0] : null))?.serialId ?? '')
}

export default function FarmDeviceLink({ view, pending, change, onFault }) {
  const devices = view.devices.filter(d => d.equipmentScope === 'FARM' && d.zoneId == null &&
    d.lineId != null && !view.faults?.some(fault => fault.serialId === d.serialId))
  const aircraft = devices.filter(d => d.deploymentRole === 'UAV')
  const receivers = devices.filter(d => d.deploymentRole === 'UAV_GATEWAY')
  const [uavId, selectUav] = useState(() => initial(aircraft))
  const [piId, selectPi] = useState(() => initial(receivers))
  const uav = aircraft.find(d => String(d.serialId) === uavId)
  const pi = receivers.find(d => String(d.serialId) === piId)
  const linked = view.farmLinked && uav?.positionConfirmed && pi?.positionConfirmed
  const pick = (title, rows, device, select) => <div className="farm-link-device">
    {rows.length > 0 ?
      <PlacementDeviceSelect required title={title} devices={rows} value={device?.serialId}
        onChange={select} disabled={pending || device?.positionConfirmed} /> :
      <><span>{title}</span><strong>{device?.serial ?? 'Chưa được cấp phát'}</strong></>}
    {device && <small>{device.name}{device.sku && ' · SKU ' + device.sku}</small>}
    {device && onFault && <button type="button" className="app-ui-button" disabled={pending}
      aria-label={'Báo lỗi ' + device.serial} onClick={() => onFault(device)}>Báo lỗi</button>}
  </div>
  return <div className="farm-link">
    <div className="farm-link-pair">
      {pick('UAV', aircraft, uav, selectUav)}
      <span className="farm-link-join">Gắn bộ thu</span>
      {pick('UAV Gateway (Raspberry Pi)', receivers, pi, selectPi)}
    </div>
    <div className="farm-link-actions">
      {!linked && pi && !pi.positionConfirmed &&
        <button type="button" className="app-ui-button" disabled={pending}
          onClick={() => change('/connections/assign-uav',
            { uavGatewaySerialId: pi.serialId, confirmFarm: true, confirmPiOnly: true }, 'PUT')}>
          Xác nhận Raspberry Pi
        </button>}
      {!linked && <p role="status">{pi?.positionConfirmed
        ? 'Đã xác nhận Raspberry Pi. Có thể thiết lập cảm biến tại mặt đất.'
        : pi ? 'Có thể xác nhận riêng Raspberry Pi trước khi gắn UAV.' : 'Chọn Raspberry Pi đã cấp phát.'}
        {' '}Chỉ xác nhận liên kết sau khi đã gắn Pi lên UAV. Cần ghép UAV và xác nhận cấu hình mới trước khi bay.</p>}
      {linked ? <strong role="status">Đã liên kết UAV và Raspberry Pi</strong> :
        !aircraft.length || !receivers.length ? <p role="status">Cần cấp đủ UAV và bộ thu chính cho công việc này.</p> :
          <button type="button" className="app-ui-button app-ui-button--primary"
            disabled={pending || !uav || !pi} onClick={() => change('/connections/assign-uav',
              { uavSerialId: uav.serialId, uavGatewaySerialId: pi.serialId, confirmFarm: true }, 'PUT')}>
            {pending ? 'Đang lưu…' : 'Xác nhận liên kết'}
          </button>}
    </div>
  </div>
}
