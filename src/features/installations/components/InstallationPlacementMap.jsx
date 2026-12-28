import { farmColor, sensorColor, sensorType, zoneColor } from '../../../shared/utils/mapColors.js'
import { useCallback, useLayoutEffect, useMemo, useRef, useState } from 'react'
import { hasPosition, positionStatus } from '../utils/installationPlacement'
import { displayVietnameseTime as time } from '../../../shared/utils/display'
import { measurementLabels, pinLabel, useInstallationHardware } from '../api/installationHardware'
import FarmZoneMap from '../../farms/components/FarmZoneMap'
import InstallationSensorPanel from './InstallationSensorPanel'
import { overviewReadings, overviewWiring } from '../utils/installationReadings'

const measurementName = reading => measurementLabels[reading.measurementCode] ?? reading.name ?? reading.measurementCode
const readingValue = reading => reading.value == null ? 'Chưa có số đo'
  : new Intl.NumberFormat('vi-VN', { maximumFractionDigits: 3 }).format(reading.value) + (reading.unit ? ' ' + reading.unit : '') +
    (reading.simulated ? ' · Dữ liệu giả lập' : '')
const sensorReadings = device => device.overviewReadings ?? (device.latestReadings?.length ? device.latestReadings : device.readings ?? [])

export default function InstallationPlacementMap({ view, connections, selectedZone, onZoneSelect, onDeviceSelect, installedOnly = false, preview, previewDevice, onPick, outside, gps, locate, children }) {
  const previewColor = previewDevice ? sensorColor(previewDevice) : '#245b91'
  const overview = installedOnly && !children
  const [selection, setSelection] = useState(null)
  const activeSerial = selection?.id
  // Keep Leaflet's listener stable while the placement form edits its draft.
  const onSelectRef = useRef(onDeviceSelect)
  useLayoutEffect(() => {
    onSelectRef.current = id => {
      onDeviceSelect?.(id)
      if (!overview || !selectedZone) return
      const zoneId = view.devices.find(row => row.serialId === id)?.zoneId
      if (zoneId != null && String(zoneId) !== selectedZone) onZoneSelect?.(String(zoneId))
    }
  }, [onDeviceSelect, overview, selectedZone, view.devices, onZoneSelect])
  const selectPoint = useCallback(serialId => {
    setSelection({ id: serialId })
    onSelectRef.current?.(serialId)
  }, [])
  const [preferredLayer, setPreferredLayer] = useState('actual')
  const { surveyGeometry: survey, farmBoundary, zones } = view
  const devices = overview ? view.devices.map(device => ({ ...device, overviewReadings: overviewReadings(device, view) })) : view.devices
  const zoneNames = new Map(zones.map(zone => [zone.id, zone.name]))
  const scopeName = zoneId => zoneId == null ? 'Dùng chung cấp Farm' : zoneNames.get(zoneId)
  const inView = row => selectedZone === 'farm' ? row.zoneId == null : !selectedZone || String(row.zoneId) === selectedZone
  const describe = row => ({
    id: installedOnly ? row.serialId : undefined,
    sku: row.sku, typeId: row.typeId, deploymentRole: row.deploymentRole,
    model: row.model, driverCode: row.driverCode, role: row.role, sensorType: row.sensorType, sensorTypeId: row.sensorTypeId,
    latitude: row.latitude,
    longitude: row.longitude,
    name: row.name,
    actual: true,
    label: 'Thực tế · ' + row.name + (row.serial ? ' · ' + row.serial : ''),
    details: ['Vị trí KTV xác nhận', scopeName(row.zoneId), 'SKU ' + (row.sku ?? '—'),
      row.serial && 'Serial ' + row.serial, positionStatus(row)].filter(Boolean),
  })
  const selected = overview ? zones.find(zone => String(zone.id) === selectedZone) : undefined
  const showBoundary = zone => overview || !selectedZone || String(zone.id) === selectedZone
  const visibleZones = zones.filter(showBoundary)
  const hasMeasured = Boolean(farmBoundary || visibleZones.some(zone => zone.boundary))
  const referenceZones = (survey?.zones ?? []).filter(showBoundary)
  const hasSurvey = Boolean(survey?.boundary || referenceZones.some(zone => zone.boundary))
  const mode = !hasSurvey ? 'actual' : !hasMeasured ? 'survey' : installedOnly ? preferredLayer : 'both'
  const surveyed = new Map(referenceZones.map(zone => [zone.id, zone.boundary]))
  const paired = Boolean(farmBoundary && survey?.boundary || visibleZones.some(zone => zone.boundary && surveyed.get(zone.id)))
  const points = devices.filter(row => (overview || inView(row)) && hasPosition(row) &&
    (!installedOnly || row.zoneId != null && row.positionConfirmed))
  const mapKey = JSON.stringify({
    farm: { boundary: farmBoundary },
    zones: visibleZones,
    reference: survey ? { boundary: survey.boundary, zones: referenceZones } : undefined,
    placement: {
      highlightMeasured: installedOnly,
      overview,
      highlightedZoneId: selected?.id,
      referenceFocus: installedOnly && !overview && selectedZone ? referenceZones[0]?.boundary : undefined,
      focusBoundary: installedOnly && !overview && selectedZone ? visibleZones[0]?.boundary ?? referenceZones[0]?.boundary : undefined,
      points: points.map(describe),
    },
  })
  const map = useMemo(() => ({ ...JSON.parse(mapKey), nodes: [] }), [mapKey])
  const mapped = installedOnly ? points : []
  const installed = mapped.filter(inView)
  const activeDevice = installed.find(device => device.serialId === activeSerial)
  const bySerial = new Map(devices.map(device => [device.serialId, device]))
  const links = overview ? overviewWiring(view, connections) : view.draft?.wiring ?? view.wiring ?? []
  const catalog = useInstallationHardware(links.some(row => !!bySerial.get(row.gatewaySerialId)?.sensorBoardCode))
  const wiring = links.map(row => ({ ...row,
    pin: row.pin == null ? null : pinLabel(catalog.data?.boards, bySerial.get(row.gatewaySerialId)?.sensorBoardCode, row.pin) }))
  const wired = device => wiring.filter(row => row.sensorSerialId === device.serialId || row.gatewaySerialId === device.serialId)
    .map(row => row.sensorSerialId === device.serialId
      ? 'Gateway ' + (bySerial.get(row.gatewaySerialId)?.serial ?? row.gatewaySerialId) + (row.pin ? ' · ' + row.pin : '')
      : (bySerial.get(row.sensorSerialId)?.name ?? 'Cảm biến') + ' · ' +
        (bySerial.get(row.sensorSerialId)?.serial ?? row.sensorSerialId) + (row.pin ? ' → ' + row.pin : ''))
  const livePointDetails = installedOnly ? new Map(mapped.map(device => {
    const readings = sensorReadings(device)
    return [device.serialId, [
      ...readings.map(reading => measurementName(reading) + ': ' + readingValue(reading)),
      ...(device.deploymentRole === 'SENSOR' && !readings.length ? ['Chưa có dữ liệu cảm biến'] : []),
      ...wired(device),
    ]]
  })) : undefined
  const zonePanel = overview && <InstallationSensorPanel key={selectedZone} view={{ ...view, devices }}
    selectedZone={selectedZone} wiring={wiring} selection={selection} select={selectPoint} />
  const layout = overview ? 'installation-overview-layout sensor-overview-layout' : 'installation-overview-layout'
  if (!map.farm.boundary && !map.zones.some(zone => zone.boundary) && !map.placement.points.length &&
    !map.reference?.boundary && !map.reference?.zones.some(zone => zone.boundary))
    return <div className={overview ? layout : undefined}><p role="status">Phạm vi này chưa có dữ liệu để hiển thị trên bản đồ.</p>{zonePanel}</div>
  const legend = <ul className="installation-map-legend" aria-label="Chú giải bản đồ">
      {hasSurvey && mode !== 'actual' && <li>
        <span className="installation-map-swatch installation-map-swatch--survey" /> Ranh giới AE
      </li>}
      {installedOnly && mode === 'both' && paired && <li><span className="installation-difference-key" />Phần chênh lệch</li>}
      {preview && <li><span className="zone-preview-key" style={{ backgroundColor: previewColor }} />
        {previewDevice ? sensorType(previewDevice) + ' · Đang chọn' : 'Vị trí đang chọn'}</li>}
      {mode !== 'survey' && farmBoundary && <li><span className="installation-map-swatch installation-map-swatch--boundary" style={{ color: farmColor }} />Nông trại</li>}
      {mode !== 'survey' && visibleZones.filter(zone => zone.boundary).map(zone => <li key={zone.id} aria-current={zone === selected || undefined}>
        <span className="installation-map-swatch installation-map-swatch--boundary" style={{ color: zoneColor(zone) }} />{zone.name}
      </li>)}
      {!hasMeasured && <li>{view.boundaryProgress
        ? 'Bản đồ ranh giới thực tế sẽ hiển thị khi KTV gửi báo cáo.'
        : 'Chưa có ranh giới thực tế'}</li>}
      {[...new Map(mapped.map(device => [sensorType(device), sensorColor(device)]))].map(([type, color]) =>
        <li key={type}><span className="installation-map-swatch installation-map-swatch--actual" style={{ backgroundColor: color }} />{type}</li>)}
    </ul>
  if (!installedOnly) return <>{legend}<FarmZoneMap {...map} recenterToFarm acceptance /></>
  return <>
    {hasSurvey && <div className="installation-collection-method installation-layer-switch" role="group" aria-label="Lớp ranh giới">
      {[['both', 'Đối chiếu'], ['survey', 'AE khảo sát'], ['actual', 'KTV thực tế']].map(([id, label]) =>
        <button key={id} type="button" className="app-ui-button" aria-pressed={mode === id}
          disabled={id !== 'survey' && !hasMeasured} onClick={() => setPreferredLayer(id)}>{label}</button>)}
    </div>}
    <div className="installation-overview-bar">
      {legend}
      <span role="status">{selected && selected.name + ' · '}{installed.length ? installed.length + ' thiết bị đã xác nhận vị trí' : 'Chưa có thiết bị đã xác nhận vị trí'}</span>
    </div>
    <div className={layout} data-layer={mode} style={{ '--placement-color': previewColor }}>
      <FarmZoneMap {...map} recenterToFarm acceptance activePointId={activeDevice?.serialId} pointFocusRequest={overview ? selection : undefined} onPointSelect={selectPoint}
        selectedZoneId={selected?.id} showZonePicker={false} onSelect={onZoneSelect ? id => onZoneSelect(String(id)) : undefined}
        locationEditor={onPick || preview ? { preview, onPick, outside, gps, locate,
          hiddenPointId: preview ? previewDevice?.serialId : undefined } : undefined} livePointDetails={livePointDetails} />
      {children}
      {zonePanel}
      {children && activeDevice && <section className="installation-device-inspector" aria-label="Dữ liệu thiết bị đã lắp">
        <h3>Thiết bị đã lắp</h3>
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
      </section>}
    </div>
  </>
}
