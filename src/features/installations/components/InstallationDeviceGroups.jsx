import { displayVietnameseTime as time } from '../../../shared/utils/display'
import SensorLocationMap from '../../sensors/components/SensorLocationMap'
import { DataTable, SectionCard, StatusBadge } from '../../../shared/ui'
import { isPointInsidePolygon } from '../../../shared/utils/geo'
import { hasPosition, positionStatus } from '../utils/installationPlacement'
import { button } from '../constants/fieldWork.js'

const isSensor = device => device.deploymentRole === 'SENSOR' || (!device.deploymentRole && device.measurements?.length > 0)
const received = device => device.positionConfirmed && (device.passed ||
  device.readings?.some(reading => reading.value != null && reading.measuredAt))

function deviceStatus(device, sample) {
  if (!device.positionConfirmed) return null
  if (device.deploymentRole === 'SENSOR_GATEWAY') {
    if (device.passed) return 'Gateway đã kiểm tra đạt'
    return sample ? 'Gateway đang chờ kết nối · Dữ liệu giả lập chỉ áp dụng cho cảm biến.'
      : 'Gateway đang chờ kết nối hoặc xác nhận cấu hình. Xem trạng thái trong mục Thiết bị.'
  }
  if (!isSensor(device)) return null
  if (device.passed) return sample ? 'Đã nhận dữ liệu giả lập' : 'Đã kiểm tra đạt'
  return received(device) ? 'Đã nhận dữ liệu · Chưa đạt kiểm thử' : 'Cảm biến đang chờ dữ liệu'
}

export function DeviceGroups({ zones, requirements, devices, farmBoundary, onSetup, onFault, remoteSetupSerialIds, requiresActualBoundary,
  actualGeometry, sampleBasis, tests, basisTestId,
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
    const confirmedBoundary = shape ? shape.confirmedOnSite && shape.boundary : requiresActualBoundary && zone.boundary
    return <SectionCard key={zone.id ?? 'farm'} title={zone.name}>
      {!isFarm && <p>Đã xác nhận vị trí {confirmed}/{expected}
        {sensors.length > 0 && <> · Cảm biến nhận dữ liệu {sensors.filter(received).length}/{sensorCount || sensors.length}
          {sample && ' · Dữ liệu giả lập'}</>}</p>}
      <ul>{lines.map(line => <li key={line.lineId}>{line.quantity} × {line.name} · {line.sku}</li>)}</ul>
      {!isFarm && (confirmedBoundary ? <p>Ranh giới đã xác nhận</p>
        : (requiresActualBoundary || !zone.boundary || shape) && <p role="status">{requiresActualBoundary || shape
          ? 'Cần lưu và xác nhận ranh giới thực tế của khu vực.' : 'Chưa có ranh giới khu vực.'}</p>)}
      <DataTable vietnamese rows={rows.map(row => ({ ...row, id: row.serialId }))} columns={[
        { key: 'name', header: 'Thiết bị' }, { key: 'sku', header: 'SKU' }, { key: 'serial', header: 'Số sê-ri' },
        ...(!isFarm ? [{ key: 'positionConfirmed', header: 'Vị trí lắp đặt', render: (value, row) => <>
          <StatusBadge status={value ? 'APPROVED' : 'PENDING'} label={positionStatus(row)} />
          {zone.boundary && hasPosition(row) && !isPointInsidePolygon(row, zone.boundary) && <p>Vị trí nằm ngoài ranh giới thực tế</p>}
          {row.positionConfirmed && (isSensor(row) || row.deploymentRole === 'SENSOR_GATEWAY') && <p>{deviceStatus(row, sample)}</p>}
        </> }] : []),
        ...(isFarm ? [{ key: 'details', header: 'Chi tiết', render: (_, row) => <details><summary>Xem thông tin thiết bị</summary>
          {row.hardwareCode && <p>Mã IoT {row.hardwareCode}</p>}
          {showDeviceMaps && hasPosition(row) && <SensorLocationMap device={row} vietnamese disabled latitude={row.latitude} longitude={row.longitude}
            zone={isFarm ? undefined : zone} farm={{ boundary: farmBoundary }} />}
          <PlacementDetails device={row} />
          {row.readings.map(reading => <p key={reading.channelCode}>{reading.name} · {reading.channelCode} · {reading.value ?? 'Chờ dữ liệu'}
            {reading.value != null && ' ' + (reading.unit ?? '') + ' · ' + time(reading.measuredAt)}</p>)}
          {row.notes && <p>{row.notes}</p>}
        </details> }] : []),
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

function PlacementDetails({ device }) {
  const coordinates = point => point.latitude.toFixed(7) + ', ' + point.longitude.toFixed(7)
  return <>
    {device.rawGpsLatitude != null && <p>GPS gốc {coordinates({ latitude: device.rawGpsLatitude, longitude: device.rawGpsLongitude })}</p>}
    {device.positionAdjustmentReason && <p>Lý do điều chỉnh {device.positionAdjustmentReason}</p>}
    {device.confirmedAt && <p>Xác nhận {time(device.confirmedAt)}{device.confirmedByUserId != null && ' · KTV #' + device.confirmedByUserId}</p>}
  </>
}

export function SpareSummary({ devices }) {
  const spares = devices.filter(device => device.lineId == null)
  return spares.length ? <ul>{spares.map(device => <li key={device.serialId}>
    {device.name} · {device.sku} · {device.serial}
  </li>)}</ul> : <p>Không có thiết bị dự phòng còn dư.</p>
}
