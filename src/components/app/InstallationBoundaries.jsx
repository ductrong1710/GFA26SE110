import { useId, useMemo, useRef, useState } from 'react'
import BoundaryEditorMap from './BoundaryEditorMap'
import FarmZoneMap from './FarmZoneMap'
import FieldBoundaryEditor, { boundaryVertices, fieldPolygon, orderedPoints } from './FieldBoundaryEditor'
import { calculatePolygonArea, isPolygonInsidePolygon, polygonInteriorsOverlap } from '../../utils/geo'

const methods = {
  OFFICIAL: 'Ranh giới chính thức của trang trại',
  SURVEY_CONFIRMED: 'Dùng ranh giới khảo sát đã kiểm tra',
  SURVEY_EDITED: 'Chỉnh sửa ranh giới khảo sát',
  GPS: 'Thiết lập bằng GPS',
  MANUAL: 'Vẽ hoặc nhập tọa độ thủ công',
}
const area = value => value == null ? 'Chưa ghi nhận' : (value / 10000).toLocaleString('vi-VN', { maximumFractionDigits: 4 }) + ' ha'
const noAction = () => {}
const emptyShape = { boundary: null, method: '', confirmedOnSite: false, points: [] }

export function InstallationBoundarySummary({ survey, geometry, devices = [], showMap = true }) {
  const [showReference, setShowReference] = useState(true)
  const [showActual, setShowActual] = useState(true)
  const actual = geometry?.zones ?? []
  const mapKey = JSON.stringify({
    farm: { boundary: showActual && !survey.farmReadOnly ? geometry?.farm?.boundary : null },
    zones: survey.zones.map(zone => ({ id: zone.id, name: zone.name, boundary: showActual ? actual.find(item => item.zoneId === zone.id)?.shape.boundary : null })),
    nodes: devices.filter(device => device.latitude != null && device.longitude != null).map(device => ({
      id: device.serialId, zoneId: device.zoneId, name: device.name, serial: device.serial, latitude: device.latitude, longitude: device.longitude,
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
    <ul>{rows.map(({ name, recorded, shape, reference, key }) => <li key={key}>
      <strong>{name}</strong> · Khảo sát {area(recorded)} · Thực tế {area(shape?.areaM2)}
      {recorded != null && shape?.areaM2 != null && <> · Chênh lệch {(shape.areaM2 - recorded).toLocaleString('vi-VN', { maximumFractionDigits: 2 })} m²
        {recorded > 0 && ' (' + ((shape.areaM2 - recorded) / recorded).toLocaleString('vi-VN', { style: 'percent', maximumFractionDigits: 2 }) + ')'}</>}
      {shape?.method && <p>{methods[shape.method]}{shape.confirmedAt && ' · ' + new Date(shape.confirmedAt).toLocaleString('vi-VN')}
        {shape.confirmedBy != null && ' · KTV #' + shape.confirmedBy}</p>}
      {shape?.boundary && <PointComparison reference={reference} shape={shape} />}
    </li>)}</ul>
    {geometry?.discrepancy && <p>Sai lệch thực tế: {geometry.discrepancy}</p>}
    {geometry?.changesAgreedScope && <p role="status">Sai lệch phạm vi thuê cần quản trị viên xử lý trước khi duyệt.</p>}
  </>
}

const surveyVertices = boundary => boundaryVertices(boundary).map((point, index) => ({
  ...point, id: 'AE-' + (index + 1), originPointId: 'AE-' + (index + 1), source: 'DRAWN', status: 'CONFIRMED',
}))

function PointComparison({ reference, shape }) {
  const original = surveyVertices(reference)
  const actual = boundaryVertices(shape.boundary, shape.points)
  const matches = new Map()
  const added = []
  for (const [index, point] of actual.entries()) {
    const same = original.find(old => old.latitude === point.latitude && old.longitude === point.longitude)
    const origin = point.originPointId ?? (point.id ? undefined : same?.id)
    if (origin && !matches.has(origin)) matches.set(origin, { point, index })
    else added.push({ point, index })
  }
  const coordinate = point => point ? point.latitude + ', ' + point.longitude : '—'
  function row(old, current) {
    const p = current?.point
    const state = old && p ? coordinate(old) === coordinate(p) ? 'Giữ nguyên' : 'Thay đổi' : old ? 'Đã xóa' : 'Thêm mới'
    const source = !p ? '—' : p.source === 'GPS' && !p.adjusted ? 'GPS do KTV đo'
      : p.source === 'MANUAL' || p.adjusted || state !== 'Giữ nguyên' ? 'KTV chỉnh sửa thủ công' : 'Kế thừa từ AE'
    return <tr key={old?.id ?? 'ktv-' + current.index}>
      <th scope="row">{old ? 'P' + old.id.slice(3) : 'KTV P' + (current.index + 1)}</th>
      <td>{coordinate(old)}</td><td>{coordinate(p)}</td><td>{source}</td><td>{state}</td>
    </tr>
  }
  return <details className="boundary-point-list">
    <summary>Đối chiếu tọa độ</summary><div style={{ overflowX: 'auto' }}>
      <table><thead><tr><th>Điểm</th><th>Khảo sát</th><th>Thực tế</th><th>Nguồn tọa độ</th><th>Trạng thái</th></tr></thead>
        <tbody>{original.map(point => row(point, matches.get(point.id)))}{added.map(point => row(null, point))}</tbody>
      </table>
    </div>
  </details>
}

export default function InstallationBoundaryEditor({ view, onSave, pending, error, workspace: suppliedWorkspace }) {
  const localWorkspace = useRef({})
  const workspace = suppliedWorkspace ?? localWorkspace
  const survey = view.surveyGeometry
  const [geometry, setGeometry] = useState(() => workspace.current.geometry ?? view.actualGeometry ?? { farmId: survey.farmId, farm: null, zones: [], discrepancy: '', changesAgreedScope: false })
  const [selected, setSelected] = useState(() => survey.farmReadOnly ? String(survey.zones[0]?.id) : 'farm')
  const [editorValid, setEditorValid] = useState(true)
  const [gpsBusy, setGpsBusy] = useState(false)
  const [pendingPoint, setPendingPoint] = useState(null)
  const [editorVersion, setEditorVersion] = useState(0)
  const validationId = useId()
  const modes = useRef(workspace.current.modes ?? new Map())
  const hasGps = shape => shape.points?.some(point => point.source === 'GPS')
  const selectedZone = survey.zones.find(zone => String(zone.id) === selected)
  const reference = selectedZone ? selectedZone.boundary : survey.boundary
  const shape = (selectedZone ? geometry.zones.find(zone => zone.zoneId === selectedZone.id)?.shape : geometry.farm) ?? emptyShape
  function updateGeometry(updated) {
    workspace.current = { geometry: updated, modes: modes.current }
    setGeometry(updated)
  }
  function putShape(next) {
    const updated = selectedZone ? { ...geometry, zones: [
      ...geometry.zones.filter(zone => zone.zoneId !== selectedZone.id), ...(next ? [{ zoneId: selectedZone.id, shape: next }] : []),
    ] } : { ...geometry, farm: next }
    updateGeometry(updated)
  }
  function methodChanged(method) {
    setEditorValid(true)
    setPendingPoint(null)
    setEditorVersion(value => value + 1)
    if (shape.method) modes.current.set(selected + ':' + shape.method, shape)
    const original = method === 'GPS' ? orderedPoints(surveyVertices(reference), selected) : []
    putShape(modes.current.get(selected + ':' + method) ?? {
      ...emptyShape, method, points: original, boundary: method.startsWith('SURVEY') || original.length ? reference : null,
    })
  }
  function updateBoundary(boundary, points = []) {
    putShape({ ...shape, boundary, points, confirmedOnSite: false, areaM2: boundary ? calculatePolygonArea(boundary) : null,
      confirmedAt: null, confirmedBy: null })
  }
  function updatePoints(points) {
    const ordered = orderedPoints(points, selected)
    try {
      updateBoundary(ordered.length >= 3 ? fieldPolygon(ordered) : null, ordered)
      setEditorValid(true)
    } catch {
      updateBoundary(null, ordered)
      setEditorValid(false)
    }
  }
  const parent = survey.farmReadOnly ? survey.boundary : geometry.farm?.boundary
  const zoneShapes = geometry.zones.filter(zone => zone.shape.boundary)
  const outside = zoneShapes.find(zone => !parent || !isPolygonInsidePolygon(zone.shape.boundary, parent))
  const overlaps = zoneShapes.some((zone, index) => zoneShapes.slice(0, index)
    .some(other => polygonInteriorsOverlap(zone.shape.boundary, other.shape.boundary)))
  const invalid = !editorValid ? 'Sửa hoặc áp dụng tọa độ hợp lệ trước khi lưu.'
    : outside ? (survey.zones.find(zone => zone.id === outside.zoneId)?.name ?? 'Khu vực') + ' phải nằm trong ranh giới trang trại.'
      : overlaps ? 'Các khu vực không được chồng lấn.' : ''
  const canSave = !pending && !gpsBusy && !pendingPoint && !invalid &&
    ![geometry.farm, ...geometry.zones.map(zone => zone.shape)].some(item => item?.method === 'SURVEY_CONFIRMED' && !item.confirmedOnSite) &&
    (!geometry.changesAgreedScope || geometry.discrepancy?.trim())
  return <form className="management-form" onSubmit={event => { event.preventDefault(); if (canSave) onSave(survey.farmReadOnly ? { ...geometry, farm: null } : geometry) }}>
    <label>Ranh giới cần thiết lập<select value={selected} disabled={gpsBusy || !editorValid} onChange={event => {
      setSelected(event.target.value); setEditorValid(true); setPendingPoint(null)
    }}>
      {!survey.farmReadOnly && <option value="farm">Trang trại · {survey.farmName}</option>}
      {survey.zones.map(zone => <option key={zone.id} value={zone.id} disabled={!survey.farmReadOnly && !geometry.farm?.confirmedOnSite}>{zone.name}</option>)}
    </select></label>
    <label>Phương thức thiết lập<select value={shape.method} disabled={gpsBusy}
      onChange={event => methodChanged(event.target.value)}>
      <option value="" disabled>Chọn phương thức</option>
      {Object.entries(methods).filter(([value]) => value !== 'OFFICIAL').map(([value, label]) => <option key={value} value={value}
        disabled={value.startsWith('SURVEY') && !reference}>{label}</option>)}
    </select></label>
    {shape.method === 'GPS' && <FieldBoundaryEditor key={selected + ':' + editorVersion} name={selectedZone?.name ?? survey.farmName}
      points={shape.points ?? []} onChange={updatePoints} shared={[]} onBusyChange={setGpsBusy}
      pendingPoint={pendingPoint?.point} replacementPointId={pendingPoint?.replacementPointId} onPendingChange={setPendingPoint}
      onFinish={() => { if (shape.boundary && hasGps(shape)) putShape({ ...shape, confirmedOnSite: true }) }}
      onCancel={() => setPendingPoint(null)} />}
    {['MANUAL', 'SURVEY_EDITED'].includes(shape.method) && <BoundaryEditorMap key={selected + ':' + editorVersion} vietnamese
      boundary={shape.boundary} parentBoundary={selectedZone ? parent : null} center={survey}
      isZone={Boolean(selectedZone)} onChange={updateBoundary} onValidityChange={setEditorValid} />}
    {shape.method === 'GPS' && !hasGps(shape) && <p>Đo GPS ít nhất một điểm để xác nhận theo phương thức này.</p>}
    {shape.boundary && (shape.method !== 'GPS' || hasGps(shape)) && <label className="management-check"><input type="checkbox" checked={shape.confirmedOnSite}
      aria-describedby={validationId} onChange={event => putShape({ ...shape, confirmedOnSite: event.target.checked })} />
      Tôi đã kiểm tra và xác nhận ranh giới này tại thực địa</label>}
    {selectedZone && shape.method && <button type="button" className="app-ui-button" disabled={gpsBusy} onClick={() => {
      putShape(null); setEditorValid(true); setPendingPoint(null)
    }}>Bỏ hình học nháp của khu vực</button>}
    <p id={validationId} role={invalid ? 'alert' : undefined}>{invalid || 'Có thể lưu từng phần và tiếp tục thiết lập sau.'}</p>
    <label>Sai lệch so với khảo sát<textarea maxLength={4000} value={geometry.discrepancy ?? ''}
      onChange={event => updateGeometry({ ...geometry, discrepancy: event.target.value })} /></label>
    <label className="management-check"><input type="checkbox" checked={geometry.changesAgreedScope}
      onChange={event => updateGeometry({ ...geometry, changesAgreedScope: event.target.checked })} /> Sai lệch ảnh hưởng phạm vi thuê đã thỏa thuận</label>
    <InstallationBoundarySummary survey={survey} geometry={geometry} devices={view.devices} />
    {error && <p role="alert">{error}</p>}
    <button className="app-ui-button app-ui-button--primary" disabled={!canSave}>Lưu nháp ranh giới</button>
  </form>
}
