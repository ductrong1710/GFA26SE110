import { useState } from 'react'
import { createPortal } from 'react-dom'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import './InstallationDeviceSummary.css'
import { displayVietnameseTime as time } from '../../../shared/utils/display'
import SensorLocationMap from '../../sensors/components/SensorLocationMap'
import { DataTable, SectionCard, StatusBadge } from '../../../shared/ui'
import { isPointInsidePolygon } from '../../../shared/utils/geo'
import { hasPosition, positionStatus } from '../utils/installationPlacement'
import { button } from '../constants/fieldWork.js'

const isSensor = device => device.deploymentRole === 'SENSOR' || (!device.deploymentRole && device.measurements?.length > 0)
const received = device => device.positionConfirmed && (device.passed ||
  device.readings?.some(reading => reading.value != null && reading.measuredAt))

function DeviceStatus({ device, sample }) {
  if (!device.positionConfirmed) return null
  if (device.deploymentRole === 'SENSOR_GATEWAY') {
    if (device.passed) return <StatusBadge status="SUCCESS" label="Gateway đã kiểm tra đạt" />
    return <>
      <StatusBadge status="PENDING" label={sample ? 'Gateway đang chờ kết nối' : 'Gateway đang chờ kết nối hoặc xác nhận cấu hình'} />
      <small>{sample ? 'Dữ liệu giả lập chỉ áp dụng cho cảm biến.' : 'Xem trạng thái trong mục Thiết bị.'}</small>
    </>
  }
  if (!isSensor(device)) return null
  if (device.passed) return sample ? <StatusBadge status="INFO" label="Đã nhận dữ liệu giả lập" />
    : <StatusBadge status="SUCCESS" label="Đã kiểm tra đạt" />
  return received(device) ? <StatusBadge status="FAILED" label="Đã nhận dữ liệu · Chưa đạt kiểm thử" />
    : <StatusBadge status="PENDING" label="Cảm biến đang chờ dữ liệu" />
}

export function DeviceGroups({ zones, requirements, devices, farmBoundary, technicianLabel, onSetup, onFault, remoteSetupSerialIds, requiresActualBoundary,
  actualGeometry, boundaryProgress, sampleBasis, tests, basisTestId,
  selectedZone, showDeviceMaps = true, canPlaceLocally = false, showFarmAcrossZones = false, hideFarm = false, farmSetupSerials = [] }) {
  const farm = hideFarm ? [] : requirements.some(line => line.equipmentScope === 'FARM') ||
    devices.some(device => device.lineId != null && device.zoneId == null && device.equipmentScope === 'FARM')
    ? [{ id: null, name: 'Thiết bị dùng chung cấp Farm', boundary: farmBoundary }] : []
  const groups = selectedZone === 'farm' ? farm : selectedZone
    ? [...(showFarmAcrossZones ? farm : []), ...zones.filter(zone => String(zone.id) === selectedZone)] : [...farm, ...zones]
  const sample = sampleBasis || tests?.some(test => test.id === basisTestId && test.state === 'Simulated')
  return groups.map(zone => {
    const isFarm = zone.id == null
    const lines = requirements.filter(line => line.zoneId === zone.id)
    const rows = devices.filter(device => device.lineId != null && device.zoneId === zone.id)
    const expected = lines.reduce((total, line) => total + line.quantity, 0)
    const confirmed = rows.filter(row => row.positionConfirmed).length
    const sensors = rows.filter(isSensor)
    const sensorCount = lines.filter(line => sensors.some(sensor => sensor.lineId === line.lineId))
      .reduce((total, line) => total + line.quantity, 0)
    const shape = actualGeometry?.zones?.find(item => item.zoneId === zone.id)?.shape
    const confirmedBoundary = boundaryProgress?.confirmedZoneIds?.includes(zone.id) ??
      (shape ? shape.confirmedOnSite && shape.boundary : requiresActualBoundary && zone.boundary)
    return <SectionCard key={zone.id ?? 'farm'} title={zone.name}>
      <div className="installation-device-summary">
        {!isFarm && <div className="installation-zone-status">
          <span>Đã xác nhận vị trí {confirmed}/{expected}</span>
          {sensors.length > 0 && <span>Cảm biến nhận dữ liệu {sensors.filter(received).length}/{sensorCount || sensors.length}</span>}
          {sensors.length > 0 && sample && <span className="sample">Dữ liệu giả lập</span>}
          {confirmedBoundary ? <span className="confirmed">Ranh giới đã xác nhận</span>
            : (requiresActualBoundary || !zone.boundary || shape) && <span role="status">{requiresActualBoundary || shape
              ? 'Cần lưu và xác nhận ranh giới thực tế của khu vực.' : 'Chưa có ranh giới khu vực.'}</span>}
        </div>}
        {lines.length > 0 && <ul>{lines.map(line => <li key={line.lineId}>
          <strong>{line.quantity} ×</strong><span>{line.name}</span><code>{line.sku}</code>
        </li>)}</ul>}
      </div>
      <DataTable vietnamese rows={rows.map(row => ({ ...row, id: row.serialId }))} columns={[
        { key: 'name', header: 'Thiết bị' }, { key: 'sku', header: 'SKU' }, { key: 'serial', header: 'Số sê-ri' },
        ...(!isFarm ? [{ key: 'positionConfirmed', header: 'Vị trí lắp đặt và kiểm thử', render: (value, row) =>
          <div className="installation-device-states">
            <StatusBadge status={value ? 'SUCCESS' : 'PENDING'} label={positionStatus(row)} />
            {zone.boundary && hasPosition(row) && !isPointInsidePolygon(row, zone.boundary) &&
              <StatusBadge status="ERROR" label="Vị trí nằm ngoài ranh giới thực tế" />}
            <DeviceStatus device={row} sample={sample} />
          </div> }] : []),
        ...(isFarm ? [{ key: 'details', header: 'Chi tiết', render: (_, row) =>
          <FarmDeviceDetails key={row.serialId} device={row} {...{ farmBoundary, showDeviceMaps, technicianLabel }} /> }] : []),
        ...(onFault || (!isFarm && onSetup) || (isFarm && onSetup && rows.some(device => farmSetupSerials.includes(device.serial))) ? [{ key: 'actions', header: 'Thao tác', render: (_, row) => <div className="app-ui-actions">
          {!isFarm && onSetup && (canPlaceLocally || onFault || remoteSetupSerialIds?.includes(row.serialId)) &&
            <button className={button} type="button" disabled={!zone.boundary}
              onClick={() => onSetup(row)}>{row.positionConfirmed ? 'Cập nhật vị trí lắp đặt' : 'Xác nhận vị trí lắp đặt'}</button>}
          {isFarm && onSetup && farmSetupSerials.includes(row.serial) && <button className={button} type="button"
            onClick={() => onSetup(row)}>{row.positionConfirmed ? 'Cập nhật' :
              row.deploymentRole === 'UAV_GATEWAY' ? 'Xác nhận bộ thu UAV' : 'Xác nhận vị trí'}</button>}
          {onFault && <button className={button} type="button" onClick={() => onFault(row)}>Báo lỗi</button>}
        </div> }] : []),
      ]} />
    </SectionCard>
  })
}

function FarmDeviceDetails({ device, farmBoundary, showDeviceMaps, technicianLabel }) {
  const [open, setOpen] = useState(false)
  return <>
    <button type="button" className={button} aria-haspopup="dialog" onClick={() => setOpen(true)}>Xem thông tin thiết bị</button>
    {open && createPortal(
      <ManagementDialog title="Thông tin thiết bị" description={device.name} className="farm-device-dialog" onClose={() => setOpen(false)}>
        <div className="management-drawer-body">
          <dl className="management-detail-grid">
            <div><dt>SKU</dt><dd>{device.sku}</dd></div>
            <div><dt>Số sê-ri</dt><dd>{device.serial}</dd></div>
            {device.hardwareCode && <div><dt>Mã IoT</dt><dd>{device.hardwareCode}</dd></div>}
            {hasPosition(device) && <div><dt>Tọa độ lắp đặt</dt><dd>{device.latitude}, {device.longitude}</dd></div>}
          </dl>
          {showDeviceMaps && hasPosition(device) && <SensorLocationMap device={device} vietnamese disabled
            latitude={device.latitude} longitude={device.longitude} farm={{ boundary: farmBoundary }} />}
          <PlacementDetails device={device} technicianLabel={technicianLabel} />
          {device.readings?.map(reading => <p key={reading.channelCode}>{reading.name} · {reading.channelCode} · {reading.value ?? 'Chờ dữ liệu'}
            {reading.value != null && ' ' + (reading.unit ?? '') + ' · ' + time(reading.measuredAt)}</p>)}
          {device.notes && <p><strong>Ghi chú</strong> {device.notes}</p>}
        </div>
      </ManagementDialog>, document.body)}
  </>
}

function PlacementDetails({ device, technicianLabel = id => 'KTV #' + id }) {
  const coordinates = point => point.latitude.toFixed(7) + ', ' + point.longitude.toFixed(7)
  return <>
    {device.rawGpsLatitude != null && <p>GPS gốc {coordinates({ latitude: device.rawGpsLatitude, longitude: device.rawGpsLongitude })}</p>}
    {device.positionAdjustmentReason && <p>Lý do điều chỉnh {device.positionAdjustmentReason}</p>}
    {device.confirmedAt && <p>Xác nhận {time(device.confirmedAt)}{device.confirmedByUserId != null && ' · ' + technicianLabel(device.confirmedByUserId)}</p>}
  </>
}

export function SpareSummary({ devices }) {
  const spares = devices.filter(device => device.lineId == null)
  return spares.length ? <ul>{spares.map(device => <li key={device.serialId}>
    {device.name} · {device.sku} · {device.serial}
  </li>)}</ul> : <p>Không có thiết bị dự phòng còn dư.</p>
}
