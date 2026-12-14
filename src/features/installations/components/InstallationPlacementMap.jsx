import { useMemo, useState } from 'react'
import { hasPosition, positionStatus } from '../utils/installationPlacement'
import { displayVietnameseTime as time } from '../../../shared/utils/display'
import { measurementLabels } from '../api/installationHardware'
import FarmZoneMap from '../../farms/components/FarmZoneMap'

const measurementName = reading => measurementLabels[reading.measurementCode] ?? reading.name ?? reading.measurementCode
const readingValue = reading => reading.value == null ? 'Chưa có số đo'
  : new Intl.NumberFormat('vi-VN', { maximumFractionDigits: 3 }).format(reading.value) + (reading.unit ? ' ' + reading.unit : '')
const sensorReadings = device => device.latestReadings?.length ? device.latestReadings : device.readings ?? []

export default function InstallationPlacementMap({ view, selectedZone, installedOnly = false }) {
  const [activeSerial, setActiveSerial] = useState(null)
  const { surveyGeometry: survey, farmBoundary, zones, devices } = view
  const zoneNames = new Map(zones.map(zone => [zone.id, zone.name]))
  const scopeName = zoneId => zoneId == null ? 'Dùng chung cấp Farm' : zoneNames.get(zoneId)
  const inView = row => selectedZone === 'farm' ? row.zoneId == null : !selectedZone || String(row.zoneId) === selectedZone
  const proposed = installedOnly ? [] : (survey?.proposedDevicePoints ?? []).filter(row => row.zoneId != null)
  const matched = new Map(devices.filter(row => row.proposedPointKey).map(row => [row.lineId + ':' + row.proposedPointKey, row]))
  const describe = ({ row, device, name, actual }) => ({
    id: installedOnly && actual ? device.serialId : undefined,
    latitude: row.latitude,
    longitude: row.longitude,
    name,
    actual,
    label: (actual ? 'Thực tế · ' : 'AE đề xuất · ') + name + (device?.serial ? ' · ' + device.serial : ''),
    details: [actual ? 'Vị trí KTV xác nhận' : 'Vị trí AE đề xuất', scopeName(row.zoneId), 'SKU ' + (row.sku ?? '—'),
      device?.serial ? 'Serial ' + device.serial : 'Chưa đối chiếu serial', positionStatus(device)].filter(Boolean),
  })
  const visibleZones = zones.filter(zone => selectedZone !== 'farm' && (!selectedZone || String(zone.id) === selectedZone))
  const referenceZones = (survey?.zones ?? []).filter(zone => selectedZone !== 'farm' && (!selectedZone || String(zone.id) === selectedZone))
  const mapKey = JSON.stringify({
    farm: { boundary: farmBoundary },
    zones: visibleZones,
    reference: survey ? { boundary: survey.boundary, zones: referenceZones } : undefined,
    placement: {
      focusBoundary: installedOnly && selectedZone ? visibleZones[0]?.boundary ?? referenceZones[0]?.boundary : undefined,
      points: [
        ...proposed.filter(row => inView(row) && hasPosition(row)).map(row => describe({
          row, name: row.name ?? row.sku, device: matched.get(row.proposalLineId + ':' + row.key),
        })),
        ...devices.filter(row => inView(row) && hasPosition(row) &&
          (!installedOnly || row.zoneId != null && row.positionConfirmed)).map(row => describe({
          row, name: row.name, device: row, actual: true,
        })),
      ],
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
  return <>
    <ul className="installation-map-legend" aria-label="Chú giải bản đồ">
      <li><span className="installation-map-swatch installation-map-swatch--survey" /> Ranh giới AE</li>
      <li><span className="installation-map-swatch installation-map-swatch--boundary" /> Ranh giới thực tế</li>
      {proposed.some(row => inView(row) && hasPosition(row)) &&
        <li><span className="installation-map-swatch installation-map-swatch--planned" /> Điểm AE đề xuất</li>}
      <li><span className="installation-map-swatch installation-map-swatch--actual" /> Điểm KTV xác nhận</li>
    </ul>
    {installedOnly ? <div className="installation-workspace-columns">
      <div className="installation-workspace-map">
        <FarmZoneMap {...map} recenterToFarm acceptance activePointId={activeDevice?.serialId} onPointSelect={setActiveSerial} livePointDetails={livePointDetails} />
      </div>
      <section className="installation-workspace-panel" aria-label="Dữ liệu thiết bị đã lắp">
        <h2>Dữ liệu thiết bị đã lắp</h2>
        {installed.length > 0 ? <label>Thiết bị<select value={activeDevice?.serialId ?? ''} onChange={event => setActiveSerial(Number(event.target.value))}>
          <option value="">Chọn thiết bị</option>
          {installed.map(device => <option key={device.serialId} value={device.serialId}>
            {scopeName(device.zoneId)} · {device.name} · {device.serial}
          </option>)}
        </select></label> : <p>Phạm vi này chưa có thiết bị đã xác nhận vị trí.</p>}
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
      </section>
    </div> : <FarmZoneMap {...map} recenterToFarm acceptance />}
  </>
}
