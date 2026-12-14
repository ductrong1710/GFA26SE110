import { farmColor, sensorColor, sensorType, zoneColor } from '../../../shared/utils/mapColors.js'
import { useMemo, useState } from 'react'
import { hasPosition, positionStatus } from '../utils/installationPlacement'
import { displayVietnameseTime as time } from '../../../shared/utils/display'
import { measurementLabels } from '../api/installationHardware'
import FarmZoneMap from '../../farms/components/FarmZoneMap'

const measurementName = reading => measurementLabels[reading.measurementCode] ?? reading.name ?? reading.measurementCode
const readingValue = reading => reading.value == null ? 'Chưa có số đo'
  : new Intl.NumberFormat('vi-VN', { maximumFractionDigits: 3 }).format(reading.value) + (reading.unit ? ' ' + reading.unit : '')
const sensorReadings = device => device.latestReadings?.length ? device.latestReadings : device.readings ?? []

export default function InstallationPlacementMap({ view, selectedZone, installedOnly = false, preview, children }) {
  const [activeSerial, setActiveSerial] = useState(null)
  const [showSurvey, setShowSurvey] = useState(true)
  const { surveyGeometry: survey, farmBoundary, zones, devices } = view
  const zoneNames = new Map(zones.map(zone => [zone.id, zone.name]))
  const scopeName = zoneId => zoneId == null ? 'Dùng chung cấp Farm' : zoneNames.get(zoneId)
  const inView = row => selectedZone === 'farm' ? row.zoneId == null : !selectedZone || String(row.zoneId) === selectedZone
  const describe = row => ({
    id: installedOnly ? row.serialId : undefined,
    sku: row.sku, typeId: row.typeId, deploymentRole: row.deploymentRole,
    latitude: row.latitude,
    longitude: row.longitude,
    name: row.name,
    actual: true,
    label: 'Thực tế · ' + row.name + (row.serial ? ' · ' + row.serial : ''),
    details: ['Vị trí KTV xác nhận', scopeName(row.zoneId), 'SKU ' + (row.sku ?? '—'),
      row.serial && 'Serial ' + row.serial, positionStatus(row)].filter(Boolean),
  })
  const visibleZones = zones.filter(zone => selectedZone !== 'farm' && (!selectedZone || String(zone.id) === selectedZone))
  const hasMeasured = Boolean(farmBoundary || visibleZones.some(zone => zone.boundary))
  const referenceZones = (survey?.zones ?? []).filter(zone => selectedZone !== 'farm' && (!selectedZone || String(zone.id) === selectedZone))
  const mapKey = JSON.stringify({
    farm: { boundary: farmBoundary },
    zones: visibleZones,
    reference: survey ? { boundary: survey.boundary, zones: referenceZones } : undefined,
    placement: {
      highlightMeasured: installedOnly,
      focusBoundary: installedOnly && selectedZone ? visibleZones[0]?.boundary ?? referenceZones[0]?.boundary : undefined,
      points: devices.filter(row => inView(row) && hasPosition(row) &&
        (!installedOnly || row.zoneId != null && row.positionConfirmed)).map(describe)
        .concat(preview ? [{ ...preview, name: 'Vị trí đang chọn', details: [], label: 'Vị trí đang chọn' }] : []),
    },
  })
  const map = useMemo(() => ({ ...JSON.parse(mapKey), nodes: [] }), [mapKey])
  const installed = installedOnly ? devices.filter(device =>
    device.zoneId != null && device.positionConfirmed && inView(device) && hasPosition(device)) : []
  const activeDevice = installed.find(device => device.serialId === activeSerial)
  const wiring = view.draft?.wiring ?? view.wiring ?? []
  const bySerial = new Map(devices.map(device => [device.serialId, device]))
  const wired = device => wiring.filter(row => row.sensorSerialId === device.serialId || row.gatewaySerialId === device.serialId)
    .map(row => row.sensorSerialId === device.serialId
      ? 'Gateway ' + (bySerial.get(row.gatewaySerialId)?.serial ?? row.gatewaySerialId) + ' · ' + row.pin
      : (bySerial.get(row.sensorSerialId)?.name ?? 'Cảm biến') + ' · ' +
        (bySerial.get(row.sensorSerialId)?.serial ?? row.sensorSerialId) + ' → ' + row.pin)
  const livePointDetails = installedOnly ? new Map(installed.map(device => {
    const readings = sensorReadings(device)
    return [device.serialId, [
      ...readings.map(reading => measurementName(reading) + ': ' + readingValue(reading)),
      ...(device.deploymentRole === 'SENSOR' && !readings.length ? ['Chưa có dữ liệu cảm biến'] : []),
      ...wired(device),
    ]]
  })) : undefined
  if (!map.farm.boundary && !map.zones.some(zone => zone.boundary) && !map.placement.points.length &&
    !map.reference?.boundary && !map.reference?.zones.some(zone => zone.boundary))
    return <p role="status">Phạm vi này chưa có dữ liệu để hiển thị trên bản đồ.</p>
  const legend = <ul className="installation-map-legend" aria-label="Chú giải bản đồ">
      {survey && <li><label className="installation-survey-toggle">
        {installedOnly && hasMeasured && <input type="checkbox" checked={showSurvey} onChange={event => setShowSurvey(event.target.checked)} />}
        <span className="installation-map-swatch installation-map-swatch--survey" /> Ranh giới AE
      </label></li>}
      {preview && <li><span className="zone-preview-key" /> Vị trí đang chọn</li>}
      {farmBoundary && <li><span className="installation-map-swatch installation-map-swatch--boundary" style={{ color: farmColor }} />Nông trại</li>}
      {visibleZones.filter(zone => zone.boundary).map(zone => <li key={zone.id}>
        <span className="installation-map-swatch installation-map-swatch--boundary" style={{ color: zoneColor(zone) }} />{zone.name}
      </li>)}
      {!hasMeasured && <li>Chưa có ranh giới thực tế</li>}
      {[...new Map(installed.map(device => [sensorType(device), sensorColor(device)]))].map(([type, color]) =>
        <li key={type}><span className="installation-map-swatch installation-map-swatch--actual" style={{ backgroundColor: color }} />{type}</li>)}
    </ul>
  if (!installedOnly) return <>{legend}<FarmZoneMap {...map} recenterToFarm acceptance /></>
  return <>
    <div className="installation-overview-bar">
      {legend}
      <span role="status">{installed.length ? installed.length + ' thiết bị đã xác nhận vị trí' : 'Chưa có thiết bị đã xác nhận vị trí'}</span>
    </div>
    <div className="installation-overview-layout" data-show-survey={!hasMeasured || showSurvey}
      data-dense={hasMeasured && Math.max(visibleZones.length, referenceZones.length) > 6}>
      <FarmZoneMap {...map} recenterToFarm acceptance activePointId={activeDevice?.serialId} onPointSelect={setActiveSerial} livePointDetails={livePointDetails} />
      {children}
      {installed.length > 0 && (!children || activeDevice) && <section className="installation-device-inspector" aria-label="Dữ liệu thiết bị đã lắp">
        <h3>Thiết bị đã lắp</h3>
        {!children && <label>Thiết bị<select value={activeDevice?.serialId ?? ''} onChange={event => setActiveSerial(Number(event.target.value))}>
          <option value="">Chọn thiết bị</option>
          {installed.map(device => <option key={device.serialId} value={device.serialId}>
            {scopeName(device.zoneId)} · {device.name} · {device.serial}
          </option>)}
        </select></label>}
        {!activeDevice && <p>Chọn thiết bị trong danh sách hoặc trên bản đồ để xem số đo và chân nối.</p>}
        {activeDevice && <>
          <h3>{activeDevice.name}</h3>
          <p>{scopeName(activeDevice.zoneId)} · Số sê-ri {activeDevice.serial}</p>
          {activeDevice.deploymentRole === 'SENSOR' && <><h4>Số đo mới nhất</h4>
            {sensorReadings(activeDevice).length ? <dl className="site-work-progress__facts">
              {sensorReadings(activeDevice).map(reading => <div key={reading.channelCode}><dt>{measurementName(reading)}</dt>
                <dd>{readingValue(reading)}{reading.measuredAt && <small style={{ display: 'block' }}>{time(reading.measuredAt)}</small>}</dd></div>)}
            </dl> : <p>Chưa có dữ liệu cảm biến.</p>}
          </>}
          <h4>Chân nối thực tế</h4>
          {wired(activeDevice).length ? <ul>{wired(activeDevice).map((line, index) => <li key={index}>{line}</li>)}</ul>
            : <p>Chưa lưu chân nối.</p>}
        </>}
      </section>}
    </div>
  </>
}
