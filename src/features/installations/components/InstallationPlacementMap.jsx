import { farmColor, sensorColor, sensorType, zoneColor } from '../../../shared/utils/mapColors.js'
import { useCallback, useLayoutEffect, useMemo, useRef, useState } from 'react'
import { hasPosition, positionStatus } from '../utils/installationPlacement'
import { displayVietnameseTime as time } from '../../../shared/utils/display'
import { measurementLabels, pinLabel, useInstallationHardware } from '../api/installationHardware'
import FarmZoneMap from '../../farms/components/FarmZoneMap'
import PlacementDeviceSelect from './PlacementDeviceSelect'

const measurementName = reading => measurementLabels[reading.measurementCode] ?? reading.name ?? reading.measurementCode
const readingValue = reading => reading.value == null ? 'Chưa có số đo'
  : new Intl.NumberFormat('vi-VN', { maximumFractionDigits: 3 }).format(reading.value) + (reading.unit ? ' ' + reading.unit : '') +
    (reading.simulated ? ' · Dữ liệu giả lập' : '')
const sensorReadings = device => device.latestReadings?.length ? device.latestReadings : device.readings ?? []

function ZoneDevices({ zone, devices, wiring, activeSerial, onSelect }) {
  const gateways = devices.filter(row => row.deploymentRole === 'SENSOR_GATEWAY')
  const sensors = devices.filter(row => row.deploymentRole === 'SENSOR')
  const others = devices.filter(row => !['SENSOR_GATEWAY', 'SENSOR'].includes(row.deploymentRole))
  const links = new Map(wiring.map(link => [link.sensorSerialId, link]))
  const groups = new Map(gateways.map(row => [row.serialId, []]))
  const unassigned = []
  for (const sensor of sensors) {
    const group = groups.get(links.get(sensor.serialId)?.gatewaySerialId)
    if (group) group.push(sensor)
    else unassigned.push(sensor)
  }

  function entry(row, pin) {
    const located = row.positionConfirmed && hasPosition(row)
    const readings = sensorReadings(row)
    return <div key={row.serialId} className="zone-device" data-active={row.serialId === activeSerial}>
      <div className="zone-device-title">
        <span style={{ background: sensorColor(row) }} />
        {located ? <button type="button" title="Xem trên bản đồ" onClick={() => onSelect(row.serialId)}>{row.serial}</button>
          : <strong>{row.serial}</strong>}
        {pin && <b>Chân {pin}</b>}
      </div>
      <div>{row.name}</div>
      <small>{row.sku && 'SKU ' + row.sku + ' · '}{located
        ? <span title={row.latitude + ', ' + row.longitude}>{Number(row.latitude).toFixed(6)}, {Number(row.longitude).toFixed(6)}</span>
        : 'Chưa xác nhận vị trí'}</small>
      {row.confirmedAt && <small>Xác nhận lúc {time(row.confirmedAt)}</small>}
      {row.notes && <small>Ghi chú · {row.notes}</small>}
      {readings.map(reading => <div className="zone-reading" key={reading.channelCode ?? reading.measurementCode}>
        <span>{measurementName(reading)}</span><strong>{readingValue(reading)}</strong>
        {reading.measuredAt && <small>{time(reading.measuredAt)}</small>}
      </div>)}
      {row.deploymentRole === 'SENSOR' && !readings.length && <small>Chưa có số đo</small>}
    </div>
  }

  return <section className="installation-device-inspector zone-device-groups" aria-label={'Thiết bị tại ' + zone.name}>
    <h3>{zone.name} · {devices.length} thiết bị</h3>
    {!devices.length && <p>Khu vực này chưa có thiết bị.</p>}
    {gateways.map((gateway, index) => {
      const children = groups.get(gateway.serialId)
      return <section className="zone-gateway" key={gateway.serialId} aria-label={'Gateway ' + gateway.serial}>
        <header><strong>Gateway {index + 1}</strong><span>{children.length} cảm biến</span></header>
        {entry(gateway)}
        {children.length ? children.map(row => entry(row, links.get(row.serialId).pin)) : <p>Chưa có cảm biến kết nối.</p>}
      </section>
    })}
    {unassigned.length > 0 && <section className="zone-gateway">
      <header><strong>Chưa nối Gateway trong khu vực</strong><span>{unassigned.length}</span></header>
      {unassigned.map(row => entry(row))}
    </section>}
    {others.length > 0 && <section className="zone-gateway">
      <header><strong>Thiết bị khác</strong><span>{others.length}</span></header>
      {others.map(row => entry(row))}
    </section>}
  </section>
}

export default function InstallationPlacementMap({ view, selectedZone, onZoneSelect, onDeviceSelect, installedOnly = false, preview, previewDevice, onPick, outside, gps, locate, children }) {
  const previewColor = previewDevice ? sensorColor(previewDevice) : '#245b91'
  const [activeSerial, setActiveSerial] = useState(null)
  // Keep Leaflet's listener stable while the placement form edits its draft.
  const onSelectRef = useRef(onDeviceSelect)
  useLayoutEffect(() => { onSelectRef.current = onDeviceSelect }, [onDeviceSelect])
  const selectPoint = useCallback(serialId => {
    setActiveSerial(serialId)
    onSelectRef.current?.(serialId)
  }, [])
  const [preferredLayer, setPreferredLayer] = useState('actual')
  const { surveyGeometry: survey, farmBoundary, zones, devices } = view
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
  const overview = installedOnly && !children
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
  const links = view.draft?.wiring ?? view.wiring ?? []
  const catalog = useInstallationHardware(links.some(row => !!bySerial.get(row.gatewaySerialId)?.sensorBoardCode))
  const wiring = links.map(row => ({ ...row,
    pin: pinLabel(catalog.data?.boards, bySerial.get(row.gatewaySerialId)?.sensorBoardCode, row.pin) }))
  const wired = device => wiring.filter(row => row.sensorSerialId === device.serialId || row.gatewaySerialId === device.serialId)
    .map(row => row.sensorSerialId === device.serialId
      ? 'Gateway ' + (bySerial.get(row.gatewaySerialId)?.serial ?? row.gatewaySerialId) + ' · ' + row.pin
      : (bySerial.get(row.sensorSerialId)?.name ?? 'Cảm biến') + ' · ' +
        (bySerial.get(row.sensorSerialId)?.serial ?? row.sensorSerialId) + ' → ' + row.pin)
  const livePointDetails = installedOnly ? new Map(mapped.map(device => {
    const readings = sensorReadings(device)
    return [device.serialId, [
      ...readings.map(reading => measurementName(reading) + ': ' + readingValue(reading)),
      ...(device.deploymentRole === 'SENSOR' && !readings.length ? ['Chưa có dữ liệu cảm biến'] : []),
      ...wired(device),
    ]]
  })) : undefined
  const zonePanel = selected
    ? <ZoneDevices key={selectedZone} zone={selected} devices={devices.filter(inView)}
        wiring={wiring} activeSerial={activeSerial} onSelect={setActiveSerial} /> : null
  if (!map.farm.boundary && !map.zones.some(zone => zone.boundary) && !map.placement.points.length &&
    !map.reference?.boundary && !map.reference?.zones.some(zone => zone.boundary))
    return <><p role="status">Phạm vi này chưa có dữ liệu để hiển thị trên bản đồ.</p>{zonePanel}</>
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
    <div className="installation-overview-layout" data-layer={mode} style={{ '--placement-color': previewColor }}>
      <FarmZoneMap {...map} recenterToFarm acceptance activePointId={activeDevice?.serialId} onPointSelect={selectPoint}
        selectedZoneId={selected?.id} showZonePicker={false} onSelect={onZoneSelect ? id => onZoneSelect(String(id)) : undefined}
        locationEditor={onPick || preview ? { preview, onPick, outside, gps, locate,
          hiddenPointId: preview ? previewDevice?.serialId : undefined } : undefined} livePointDetails={livePointDetails} />
      {children}
      {zonePanel}
      {!zonePanel && installed.length > 0 && (!children || activeDevice) && <section className="installation-device-inspector" aria-label="Dữ liệu thiết bị đã lắp">
        <h3>Thiết bị đã lắp</h3>
        {!children && <PlacementDeviceSelect title="Thiết bị" placeholder="Chọn thiết bị" devices={installed}
          scopeName={scopeName} value={activeDevice?.serialId} onChange={id => setActiveSerial(Number(id))} />}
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
