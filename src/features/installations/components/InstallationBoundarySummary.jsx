import { useMemo, useState } from 'react'
import FarmZoneMap from '../../farms/components/FarmZoneMap'
import { calculatePolygonArea } from '../../../shared/utils/geo'
import { methods, area } from '../utils/boundaryDiscrepancies.js'
import { PointComparison } from './BoundaryPointComparison.jsx'
import './BoundaryMeasurements.css'

function difference(recorded, measured) {
  if (recorded == null || measured == null) return '—'
  const delta = measured - recorded
  return delta.toLocaleString('vi-VN', { maximumFractionDigits: 2 }) + ' m²' +
    (recorded > 0 ? ' (' + (delta / recorded).toLocaleString('vi-VN', { style: 'percent', maximumFractionDigits: 2 }) + ')' : '')
}

function BoundaryMeasurements({ rows, farmReadOnly, technicianLabel }) {
  const [selected, setSelected] = useState('farm')
  const { key, recorded, reference, shape } = rows.find(row => row.key === selected) ?? rows[0]
  const official = key === 'farm' && farmReadOnly
  return <div className="boundary-measurements">
    <div className="bm-switch" role="group" aria-label="Khu vực đối chiếu">
      {rows.map(row => <button key={row.key} type="button" aria-pressed={key === row.key}
        onClick={() => setSelected(row.key)}>{row.key === 'farm' ? 'Nông trại' : row.name}</button>)}
    </div>
    <dl className="bm-values">
      <div><dt>{official ? 'Diện tích chính thức' : 'Diện tích khảo sát'}</dt><dd>{area(recorded)}</dd></div>
      {!official && <>
        <div><dt>Diện tích thực tế</dt><dd>{area(shape?.areaM2)}</dd></div>
        <div><dt>Chênh lệch</dt><dd>{difference(recorded, shape?.areaM2)}</dd></div>
      </>}
    </dl>
    {shape?.method && <p className="bm-meta">{methods[shape.method]}{shape.confirmedAt && ' · ' + new Date(shape.confirmedAt).toLocaleString('vi-VN')}
      {shape.confirmedBy != null && ' · ' + technicianLabel(shape.confirmedBy)}</p>}
    {shape?.boundary ? <PointComparison key={key} reference={reference} shape={shape} expanded />
      : <p>{official ? methods.OFFICIAL : 'Chưa có tọa độ thực tế để đối chiếu.'}</p>}
  </div>
}

export function InstallationBoundarySummary({ survey, geometry, devices = [], showMap = true, technicianLabel = id => 'KTV #' + id }) {
  const [showReference, setShowReference] = useState(true)
  const [showActual, setShowActual] = useState(true)
  const actual = geometry?.zones ?? []
  const mapKey = JSON.stringify({
    farm: { boundary: showActual && !survey.farmReadOnly ? geometry?.farm?.boundary : null },
    zones: survey.zones.map(zone => ({ id: zone.id, name: zone.name, boundary: showActual ? actual.find(item => item.zoneId === zone.id)?.shape.boundary : null })),
    nodes: devices.filter(device => device.latitude != null && device.longitude != null).map(device => ({
      id: device.serialId, zoneId: device.zoneId, name: device.name, sku: device.sku, typeId: device.typeId, deploymentRole: device.deploymentRole, serial: device.serial, latitude: device.latitude, longitude: device.longitude,
    })),
    reference: showReference ? { boundary: survey.boundary, zones: survey.zones.map(zone => ({ boundary: zone.boundary })) } : undefined,
  })
  const map = useMemo(() => JSON.parse(mapKey), [mapKey])
  const rows = [
    { name: survey.farmName, recorded: survey.boundary ? calculatePolygonArea(survey.boundary) : survey.areaM2, shape: survey.farmReadOnly ? null : geometry?.farm, reference: survey.boundary, key: 'farm' },
    ...survey.zones.map(zone => ({ name: zone.name, recorded: zone.boundary ? calculatePolygonArea(zone.boundary) : zone.surveyAreaM2,
      shape: actual.find(item => item.zoneId === zone.id)?.shape, reference: zone.boundary, key: zone.id })),
  ]
  return <>
    <p>{survey.farmName}{survey.address && ' · ' + survey.address}</p>
    {showMap && <><label className="management-check"><input type="checkbox" checked={showReference}
      onChange={event => setShowReference(event.target.checked)} /> Ranh giới kỹ sư hoặc nông trại chính thức (nét đứt)</label>
    <label className="management-check"><input type="checkbox" checked={showActual}
      onChange={event => setShowActual(event.target.checked)} /> Ranh giới thực tế KTV (nét liền)</label>
    {(map.farm.boundary || map.zones.some(zone => zone.boundary) || map.nodes.length ||
      map.reference && (map.reference.boundary || map.reference.zones.some(zone => zone.boundary))) && <FarmZoneMap {...map} acceptance />}</>}
    {!showMap ? <BoundaryMeasurements rows={rows} farmReadOnly={survey.farmReadOnly} technicianLabel={technicianLabel} /> :
    <ul>{rows.map(({ name, recorded, shape, reference, key }) => <li key={key}>
      <strong>{name}</strong> · Khảo sát {area(recorded)} · Thực tế {area(shape?.areaM2)}
      {recorded != null && shape?.areaM2 != null && <> · Chênh lệch {difference(recorded, shape.areaM2)}</>}
      {shape?.method && <p>{methods[shape.method]}{shape.confirmedAt && ' · ' + new Date(shape.confirmedAt).toLocaleString('vi-VN')}
        {shape.confirmedBy != null && ' · ' + technicianLabel(shape.confirmedBy)}</p>}
      {shape?.boundary && <PointComparison reference={reference} shape={shape} />}
    </li>)}</ul>}
    {geometry?.discrepancy && <p>Sai lệch thực tế: {geometry.discrepancy}</p>}
    {geometry?.changesAgreedScope && <p role="status">Sai lệch phạm vi thuê cần quản trị viên xử lý trước khi duyệt.</p>}
  </>
}
