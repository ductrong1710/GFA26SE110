import { useCallback, useId, useMemo, useRef, useState } from 'react'
import InstallationBoundaryMap from './InstallationBoundaryMap'
import BoundaryEditorMap from './BoundaryEditorMap'
import FarmZoneMap from './FarmZoneMap'
import FieldBoundaryEditor, { boundaryVertices, fieldPolygon, movePoint, orderedPoints } from './FieldBoundaryEditor'
import { calculatePolygonArea, haversineDistanceMeters, isPolygonInsidePolygon, polygonInteriorsOverlap } from '../../utils/geo'
import { matchBoundaryPoints } from '../../utils/boundaryMatching'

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
const emptySlots = []
const emptyDiscrepancy = { discrepancy: '', changesAgreedScope: false }

function scopeDiscrepancies(geometry) {
  if (geometry?.scopeDiscrepancies) return geometry.scopeDiscrepancies
  return geometry?.discrepancy || geometry?.changesAgreedScope
    ? [{ zoneId: null, discrepancy: geometry.discrepancy, changesAgreedScope: geometry.changesAgreedScope }]
    : []
}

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

export default function InstallationBoundaryEditor({ view, onSave, pending, error, workspace: suppliedWorkspace,
  scope, onScopeChange, workspaceLayout = false, draftKey }) {
  const localWorkspace = useRef({})
  const workspace = suppliedWorkspace ?? localWorkspace
  const survey = view.surveyGeometry
  const [browserDraft] = useState(() => {
    if (!draftKey) return null
    try {
      const local = JSON.parse(localStorage.getItem(draftKey))
      return local?.revision === view.revision && local.geometry?.farmId === survey.farmId ? local : null
    } catch { return null }
  })
  const [geometry, setGeometry] = useState(() => {
    if (workspace.current.geometry) return workspace.current.geometry
    return browserDraft?.geometry ?? view.actualGeometry ?? { farmId: survey.farmId, farm: null, zones: [] }
  })
  const [localScope, setLocalScope] = useState(() => survey.farmReadOnly ? String(survey.zones[0]?.id) : 'farm')
  const selected = scope ?? localScope
  const setSelected = onScopeChange ?? setLocalScope
  const [editorValid, setEditorValid] = useState(true)
  const [gpsBusy, setGpsBusy] = useState(false)
  const pendingByScope = useRef(workspace.current.pendingByScope ?? browserDraft?.pendingByScope ?? {})
  const [pendingPoint, setPendingPointState] = useState(() => pendingByScope.current[selected] ?? null)
  function setPendingPoint(value) {
    if (value) pendingByScope.current[selected] = value
    else delete pendingByScope.current[selected]
    workspace.current.pendingByScope = pendingByScope.current
    setPendingPointState(value)
  }
  const [editorVersion, setEditorVersion] = useState(0)
  const [restart, setRestart] = useState(false)
  const [layers, setLayers] = useState('both')
  const [focus, setFocus] = useState(null)
  const [gps, setGps] = useState(null)
  const [adjustment, setAdjustment] = useState(null)
  const [markerRevision, setMarkerRevision] = useState(0)
  const [draftNotice, setDraftNotice] = useState('')
  const validationId = useId()
  const modes = useRef(workspace.current.modes ?? new Map())
  const hasGps = shape => shape.points?.some(point => point.source === 'GPS')
  const selectedZone = survey.zones.find(zone => String(zone.id) === selected)
  const reference = selectedZone ? selectedZone.boundary : survey.boundary
  const zoneId = selectedZone?.id ?? null
  const shape = (selectedZone ? geometry.zones.find(zone => String(zone.zoneId) === selected)?.shape : geometry.farm) ?? emptyShape
  const currentDiscrepancy = workspaceLayout
    ? scopeDiscrepancies(geometry).find(item => (item.zoneId == null ? 'farm' : String(item.zoneId)) === selected) ?? emptyDiscrepancy
    : geometry
  const aePoints = useMemo(() => boundaryVertices(reference), [reference])
  const points = shape.points ?? emptyShape.points
  const vacantSlots = workspaceLayout ? shape.vacantSlots ?? emptySlots : emptySlots
  const nextSlot = vacantSlots[0] ?? points.length
  const slotForIndex = useCallback(index => vacantSlots.reduce(
    (slot, vacant) => vacant <= slot ? slot + 1 : slot, index), [vacantSlots])
  const moveError = adjustment && points.some((point, index) => index !== adjustment.index &&
    point.latitude === adjustment.latitude && point.longitude === adjustment.longitude)
  const comparisonPoints = useMemo(() => {
    if (!workspaceLayout) return []
    const measured = points.map((point, index) => ({ point, slot: slotForIndex(index) }))
    if (pendingPoint) {
      const index = points.findIndex(point => point.id === pendingPoint.replacementPointId)
      if (index < 0) measured.push({ point: pendingPoint.point, slot: nextSlot })
      else measured[index] = { ...measured[index], point: pendingPoint.point }
    }
    return measured.sort((first, second) => first.slot - second.slot)
  }, [workspaceLayout, points, pendingPoint, nextSlot, slotForIndex])
  const comparisonRows = useMemo(() => {
    if (!workspaceLayout) return []
    const pairs = matchBoundaryPoints(comparisonPoints.map(({ point }) => point), aePoints)
    const surveyByMeasured = new Map(pairs.map(({ measuredIndex, surveyIndex }) => [measuredIndex, surveyIndex]))
    const matchedSurvey = new Set(surveyByMeasured.values())
    return [
      ...comparisonPoints.map(({ point, slot }, index) => {
        const surveyIndex = surveyByMeasured.get(index)
        return { slot, measured: point, surveyIndex, ae: aePoints[surveyIndex] }
      }),
      ...aePoints.flatMap((ae, surveyIndex) => matchedSurvey.has(surveyIndex) ? [] : [{ ae, surveyIndex }]),
    ]
  }, [workspaceLayout, comparisonPoints, aePoints])
  const focusPoint = useCallback((index, side = 'measured') => {
    const row = comparisonRows.find(item => (side === 'survey' ? item.surveyIndex : item.slot) === index)
    const pair = [row?.ae, row?.measured].filter(Boolean)
    if (pair.length) setFocus({ index, side, scope: selected, center: [
      pair.reduce((sum, point) => sum + point.latitude, 0) / pair.length,
      pair.reduce((sum, point) => sum + point.longitude, 0) / pair.length,
    ] })
  }, [comparisonRows, selected])
  const aeArea = reference ? calculatePolygonArea(reference) : selectedZone ? selectedZone.surveyAreaM2 : survey.areaM2
  const actualArea = shape.confirmedOnSite ? shape.areaM2 : null
  const deltaArea = aeArea != null && actualArea != null ? actualArea - aeArea : null
  function updateGeometry(updated) {
    workspace.current = { ...workspace.current, geometry: updated, modes: modes.current }
    setGeometry(updated)
    setDraftNotice('')
  }
  function putShape(next) {
    const updated = selectedZone ? { ...geometry, zones: [
      ...geometry.zones.filter(zone => String(zone.zoneId) !== selected), ...(next ? [{ zoneId, shape: next }] : []),
    ] } : { ...geometry, farm: next }
    updateGeometry(updated)
  }
  function methodChanged(method) {
    setEditorValid(true)
    setPendingPoint(null)
    setEditorVersion(value => value + 1)
    if (shape.method) modes.current.set(selected + ':' + shape.method, shape)
    putShape(modes.current.get(selected + ':' + method) ?? {
      ...emptyShape, method, boundary: method.startsWith('SURVEY') ? reference : null,
    })
  }
  function restartMeasurement() {
    for (const key of modes.current.keys()) if (key.startsWith(selected + ':')) modes.current.delete(key)
    setPendingPoint(null)
    setFocus(null)
    setAdjustment(null)
    setEditorValid(true)
    setEditorVersion(value => value + 1)
    setRestart(false)
    putShape({ ...emptyShape, method: 'GPS' })
  }
  function updateBoundary(boundary, points = [], method = shape.method, vacancies = vacantSlots) {
    const updatedShape = { ...shape, method, boundary, points, confirmedOnSite: false,
      areaM2: boundary ? calculatePolygonArea(boundary) : null, confirmedAt: null, confirmedBy: null }
    if (vacancies.length) updatedShape.vacantSlots = vacancies
    else delete updatedShape.vacantSlots
    putShape(updatedShape)
  }
  function deletePoint(index) {
    setFocus(null)
    const vacancies = [...vacantSlots, slotForIndex(index)].sort((a, b) => a - b)
    updatePoints(points.filter((_, position) => position !== index), vacancies)
  }
  function updatePoints(updated, vacancies = vacantSlots) {
    if (workspaceLayout && vacancies.length && updated.length > points.length) {
      updated = [...updated.slice(0, nextSlot), updated.at(-1), ...updated.slice(nextSlot, -1)]
      vacancies = vacancies.slice(1)
    }
    const ordered = orderedPoints(updated, selected)
    try {
      updateBoundary(!vacancies.length && ordered.length >= 3 ? fieldPolygon(ordered) : null, ordered,
        workspaceLayout ? (hasGps({ points: ordered }) || !ordered.length ? 'GPS' : 'MANUAL') : shape.method, vacancies)
      setEditorValid(true)
    } catch {
      updateBoundary(null, ordered, workspaceLayout && !hasGps({ points: ordered }) ? 'MANUAL' : shape.method, vacancies)
      setEditorValid(false)
    }
  }
  function confirmAdjustment() {
    if (!adjustment?.ended || moveError || pending || shape.confirmedOnSite) return
    const source = adjustment.staged ? pendingPoint?.point : points[adjustment.index]
    if (!source) return
    const point = {
      ...movePoint(source, adjustment.latitude, adjustment.longitude),
      id: points[adjustment.index]?.id ?? crypto.randomUUID(),
      originPointId: points[adjustment.index]?.originPointId,
      source: source.source === 'DRAWN' ? 'MANUAL' : source.source,
      status: 'CONFIRMED', confirmedAt: new Date().toISOString(),
    }
    updatePoints(adjustment.index === points.length ? [...points, point]
      : points.map((old, index) => index === adjustment.index ? point : old))
    setPendingPoint(null)
    setAdjustment(null)
  }
  const savedGeometry = view.actualGeometry ?? { farmId: survey.farmId, farm: null, zones: [] }
  const saveGeometry = workspaceLayout ? {
    ...savedGeometry,
    farm: selectedZone ? savedGeometry.farm : geometry.farm,
    zones: selectedZone ? [
      ...savedGeometry.zones.filter(zone => String(zone.zoneId) !== selected),
      ...geometry.zones.filter(zone => String(zone.zoneId) === selected),
    ] : savedGeometry.zones,
    scopeDiscrepancies: [
      ...scopeDiscrepancies(savedGeometry).filter(item => (item.zoneId == null ? 'farm' : String(item.zoneId)) !== selected),
      { ...currentDiscrepancy, zoneId },
    ],
  } : geometry
  const parent = survey.farmReadOnly ? survey.boundary : saveGeometry.farm?.boundary
  const zoneShapes = saveGeometry.zones.filter(zone => zone.shape.boundary)
  const outside = zoneShapes.find(zone => !parent || !isPolygonInsidePolygon(zone.shape.boundary, parent))
  const overlaps = zoneShapes.some((zone, index) => zoneShapes.slice(0, index)
    .some(other => polygonInteriorsOverlap(zone.shape.boundary, other.shape.boundary)))
  const hasVacancies = workspaceLayout && vacantSlots.length > 0
  const measuredBoundary = useMemo(() => {
    if (!workspaceLayout || hasVacancies || points.length < 3) return null
    try {
      return fieldPolygon(points)
    } catch {
      return null
    }
  }, [workspaceLayout, hasVacancies, points])
  const reorderedPoints = useMemo(() => {
    if (!workspaceLayout || hasVacancies || measuredBoundary || points.length !== 4) return null
    // With the first vertex fixed, these are the two other rings up to reversal.
    const [first, second, third, fourth] = points
    const candidates = [[first, third, second, fourth], [first, second, fourth, third]]
    return candidates.find(candidate => {
      try {
        fieldPolygon(candidate)
        return true
      } catch {
        return false
      }
    }) ?? null
  }, [workspaceLayout, hasVacancies, measuredBoundary, points])
  const finishBlockedReason = pending ? 'Đang lưu dữ liệu.'
    : gpsBusy ? 'Đang lấy tọa độ GPS.'
      : pendingPoint || adjustment ? 'Hãy xác nhận hoặc hủy tọa độ đang chờ.'
        : hasVacancies ? 'Hãy đo lại các điểm đã xóa.'
          : points.length < 3 ? 'Cần ít nhất 3 điểm để khép ranh giới.'
            : reorderedPoints ? 'Thứ tự nối hiện tại làm các cạnh cắt nhau. Có thể sắp lại thứ tự nối mà vẫn giữ các tọa độ đã đo.'
              : !measuredBoundary ? 'Các điểm hiện tại chưa tạo thành vùng hợp lệ. Hãy kiểm tra điểm trùng, điểm thẳng hàng hoặc cạnh cắt nhau. Dùng nút Lên/Xuống để sắp điểm theo thứ tự quanh ranh giới.'
              : ''
  const canFinish = !shape.confirmedOnSite && !finishBlockedReason
  const invalid = (workspaceLayout ? points.length >= 3 && !hasVacancies && !measuredBoundary : !editorValid)
    ? 'Sửa hoặc áp dụng tọa độ hợp lệ trước khi lưu.'
    : outside ? !parent ? 'Hãy lưu ranh giới Toàn Farm trước khi lưu ranh giới Zone.'
      : (survey.zones.find(zone => String(zone.id) === String(outside.zoneId))?.name ?? 'Khu vực') + ' phải nằm trong ranh giới trang trại.'
      : overlaps ? 'Các Zone không được chồng lấn.' : ''
  const canSave = !pending && !gpsBusy && !pendingPoint && !adjustment && !invalid && !hasVacancies &&
    ![saveGeometry.farm, ...saveGeometry.zones.map(zone => zone.shape)].some(item => item?.method === 'SURVEY_CONFIRMED' && !item.confirmedOnSite) &&
    (!currentDiscrepancy.changesAgreedScope || currentDiscrepancy.discrepancy?.trim())
  function saveLocalDraft() {
    try {
      localStorage.setItem(draftKey, JSON.stringify({ revision: view.revision, geometry, pendingByScope: pendingByScope.current }))
      setDraftNotice('Đã lưu nháp trên trình duyệt. Chưa lưu lên hệ thống hoặc xác nhận ranh giới.')
    } catch {
      setDraftNotice('Trình duyệt không lưu được bản nháp. Giữ trang mở để tiếp tục đo.')
    }
  }
  const activeFocus = focus?.scope === selected ? focus : null
  const visibleRows = comparisonRows.map(row => {
    const measured = adjustment && row.slot === adjustment.slot ? adjustment : row.measured
    return { ...row, measured, distance: row.ae && measured ? haversineDistanceMeters(row.ae, measured) : null }
  })
  const activePair = visibleRows.find(row => adjustment ? row.slot === adjustment.slot
    : activeFocus && (activeFocus.side === 'survey' ? row.surveyIndex : row.slot) === activeFocus.index)
  const distances = visibleRows.flatMap(({ distance }) => distance == null ? [] : [distance])
  const pairCount = distances.length + '/' + Math.max(aePoints.length, comparisonPoints.length)
  const formatDistance = distance => distance.toLocaleString('vi-VN', { maximumFractionDigits: 1 }) + ' m'
  const coords = point => point ? <>{point.latitude.toFixed(6)}<br />{point.longitude.toFixed(6)}</> : '—'
  const comparison = <>
    <h3>Đối chiếu tọa độ ranh giới</h3>
    <p>Đối chiếu tự động theo vị trí địa lý · {shape.confirmedOnSite ? 'Kết quả cuối cùng' : 'Kết quả tạm tính'}</p>
    {visibleRows.length ? <div className="boundary-point-list" style={{ overflowX: 'auto' }}>
      <table aria-label="Đối chiếu tọa độ ranh giới"><thead><tr>
        <th scope="col">Điểm KTV</th><th scope="col">Tọa độ KTV</th><th scope="col">Điểm AE tương ứng</th>
        <th scope="col">Tọa độ AE</th><th scope="col">Sai lệch</th>
      </tr></thead><tbody>
        {visibleRows.map(({ slot, measured, surveyIndex, ae, distance }) => <tr key={slot == null ? 'ae-' + surveyIndex : 'ktv-' + slot}>
          <td>{slot == null ? '—' : <button type="button" className="app-ui-button" aria-label={'Xem điểm KTV P' + (slot + 1)}
            onClick={() => focusPoint(slot)}>P{slot + 1}</button>}</td>
          <td>{coords(measured)}{measured?.status === 'PENDING_CONFIRMATION' && <small style={{ display: 'block' }}>Chờ xác nhận</small>}</td>
          <td>{surveyIndex == null ? '—' : <button type="button" className="app-ui-button" aria-label={'Xem điểm AE P' + (surveyIndex + 1)}
            onClick={() => focusPoint(surveyIndex, 'survey')}>P{surveyIndex + 1}</button>}</td>
          <td>{coords(ae)}</td><td>{distance == null ? '—' : formatDistance(distance)}</td>
        </tr>)}
      </tbody></table>
    </div> : <p>Chưa có tọa độ để đối chiếu.</p>}
    <dl className="site-work-progress__facts">
      <div><dt>Số cặp điểm</dt><dd>{pairCount}</dd></div>
      <div><dt>Sai lệch trung bình</dt><dd>{distances.length ? formatDistance(distances.reduce((sum, value) => sum + value, 0) / distances.length) : '—'}</dd></div>
      <div><dt>Sai lệch lớn nhất</dt><dd>{distances.length ? formatDistance(Math.max(...distances)) : '—'}</dd></div>
    </dl>
  </>
  function updateDiscrepancy(change) {
    if (!workspaceLayout) {
      updateGeometry({ ...geometry, ...change })
      return
    }
    updateGeometry({ ...geometry, scopeDiscrepancies: [
      ...scopeDiscrepancies(geometry).filter(item => (item.zoneId == null ? 'farm' : String(item.zoneId)) !== selected),
      { ...currentDiscrepancy, ...change, zoneId },
    ] })
  }
  const notes = <><label>Sai lệch so với khảo sát<textarea maxLength={4000} value={currentDiscrepancy.discrepancy ?? ''}
      onChange={event => updateDiscrepancy({ discrepancy: event.target.value })} /></label>
    <label className="management-check"><input type="checkbox" checked={Boolean(currentDiscrepancy.changesAgreedScope)}
      onChange={event => updateDiscrepancy({ changesAgreedScope: event.target.checked })} /> Sai lệch ảnh hưởng phạm vi thuê đã thỏa thuận</label>
    {currentDiscrepancy.changesAgreedScope && !currentDiscrepancy.discrepancy?.trim() &&
      <p role="status">Nhập mô tả sai lệch trước khi lưu lên hệ thống.</p>}</>
  const areaComparison = <section className="installation-workspace-panel"><h3>Đối chiếu diện tích</h3>
      <dl className="site-work-progress__facts">
        <div><dt>Diện tích khảo sát AE</dt><dd>{area(aeArea)}</dd></div>
        <div><dt>Diện tích thực đo KTV</dt><dd>{actualArea == null ? 'Chưa hoàn tất' : area(actualArea)}</dd></div>
        <div><dt>Chênh lệch diện tích</dt><dd>{deltaArea == null ? '—' : <>
          {deltaArea.toLocaleString('vi-VN', { maximumFractionDigits: 2 })} m²
          {aeArea > 0 && ' (' + (deltaArea / aeArea).toLocaleString('vi-VN', { style: 'percent', maximumFractionDigits: 2 }) + ')'}
        </>}</dd></div>
      </dl>
    </section>
  const editor = <form id={workspaceLayout ? validationId + '-form' : undefined} className="management-form" onSubmit={event => {
    event.preventDefault()
    if (canSave) onSave(survey.farmReadOnly ? { ...saveGeometry, farm: null } : saveGeometry)
  }}>
    {workspaceLayout && <>
      <div><strong>Tiến độ thu thập tọa độ</strong><p>{points.length}/{aePoints.length || '—'} điểm</p></div>
      <div><strong>Vị trí GPS hiện tại</strong>
        <p>{gps ? gps.latitude.toFixed(6) + ', ' + gps.longitude.toFixed(6) : 'Chưa lấy vị trí'}</p>
        {gps && <p>Độ chính xác GPS: ±{gps.accuracy?.toLocaleString('vi-VN', { maximumFractionDigits: 1 }) ?? '—'} m</p>}
        {gps?.accuracy >= 100 && <p role="alert">Độ chính xác GPS thấp. Hãy thử đo lại hoặc nhập tọa độ thủ công.</p>}
      </div>

    </>}
    {workspaceLayout && <div className="app-ui-actions">
      <button type="button" className="app-ui-button" disabled={pending || gpsBusy}
        onClick={() => shape.method ? setRestart(true) : restartMeasurement()}>Đo lại từ đầu</button>
      {restart && <><p role="alert">Thay thế các điểm thực tế của phạm vi này? Bản khảo sát AE vẫn được giữ để đối chiếu.</p>
        <button type="button" className="app-ui-button" onClick={() => setRestart(false)}>Hủy</button>
        <button type="button" className="app-ui-button app-ui-button--primary" onClick={restartMeasurement}>Bắt đầu từ điểm 1</button></>}
    </div>}
    {!workspaceLayout && <>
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
    </>}
    {adjustment?.ended && <div className="app-ui-actions">
      {moveError && <p role="alert">Tọa độ trùng với một điểm đã đo.</p>}
      <button type="button" className="app-ui-button" onClick={() => {
        setAdjustment(null); setMarkerRevision(value => value + 1)
      }}>Hủy điều chỉnh</button>
      <button type="button" className="app-ui-button app-ui-button--primary" disabled={pending || moveError || shape.confirmedOnSite}
        onClick={confirmAdjustment}>Xác nhận vị trí P{adjustment.slot + 1}</button>
    </div>}
    {workspaceLayout && shape.confirmedOnSite && <p role="status">Đã hoàn tất ranh giới. Nếu xóa một điểm, bạn cần đo lại điểm đó và hoàn tất lại ranh giới.</p>}
    {vacantSlots.length > 0 && <p role="status">Cần đo lại {vacantSlots.map(slot => 'P' + (slot + 1)).join(', ')}.</p>}
    {(shape.method === 'GPS' || workspaceLayout && (!shape.method || shape.method === 'MANUAL')) && <fieldset disabled={Boolean(adjustment || pending)}><FieldBoundaryEditor key={selected + ':' + editorVersion} name={selectedZone?.name ?? survey.farmName}
      points={shape.points ?? []} onChange={updatePoints} shared={[]} onBusyChange={setGpsBusy}
      onPosition={workspaceLayout ? setGps : undefined}
      showSourceNote={!workspaceLayout}
      activePointId={workspaceLayout && activeFocus?.side === 'measured' ? points.find((_, index) => slotForIndex(index) === activeFocus.index)?.id : undefined}
      onActivePointChange={workspaceLayout ? id => focusPoint(slotForIndex(points.findIndex(point => point.id === id))) : undefined}
      {...(workspaceLayout ? { slotForIndex, nextSlot, onDeletePoint: deletePoint, locked: shape.confirmedOnSite,
        hasVacancies: vacantSlots.length > 0 } : {})}
      pendingPoint={pendingPoint?.point} replacementPointId={pendingPoint?.replacementPointId} onPendingChange={setPendingPoint}
      finishDisabled={workspaceLayout && !canFinish}
      onFinish={() => {
        if (workspaceLayout && canFinish) {
          putShape({ ...shape, boundary: measuredBoundary, areaM2: calculatePolygonArea(measuredBoundary), confirmedOnSite: true })
        } else if (!workspaceLayout && shape.boundary && hasGps(shape)) {
          putShape({ ...shape, confirmedOnSite: true })
        }
      }}
      onCancel={() => setPendingPoint(null)} /></fieldset>}
    {workspaceLayout && !shape.confirmedOnSite && finishBlockedReason && <p role="status">{finishBlockedReason}</p>}
    {reorderedPoints && !shape.confirmedOnSite && !pending && !gpsBusy && !pendingPoint && !adjustment &&
      <button type="button" className="app-ui-button" onClick={() => {
        setFocus(null)
        updatePoints(reorderedPoints)
      }}>Sắp lại 4 điểm quanh ranh giới</button>}
    {!workspaceLayout && ['MANUAL', 'SURVEY_EDITED'].includes(shape.method) && <BoundaryEditorMap key={selected + ':' + editorVersion} vietnamese
      boundary={shape.boundary} parentBoundary={selectedZone ? parent : null} center={survey}
      isZone={Boolean(selectedZone)} onChange={updateBoundary} onValidityChange={setEditorValid} />}
    {!workspaceLayout && shape.method === 'GPS' && !hasGps(shape) && <p>Đo GPS ít nhất một điểm để xác nhận theo phương thức này.</p>}
    {!workspaceLayout && shape.boundary && (shape.method !== 'GPS' || hasGps(shape)) && <label className="management-check"><input type="checkbox" checked={shape.confirmedOnSite}
      aria-describedby={validationId} onChange={event => putShape({ ...shape, confirmedOnSite: event.target.checked })} />
      Tôi đã kiểm tra và xác nhận ranh giới này tại thực địa</label>}
    {selectedZone && shape.method && !(workspaceLayout && shape.confirmedOnSite) && <button type="button" className="app-ui-button" disabled={gpsBusy} onClick={() => {
      putShape(null); setEditorValid(true); setPendingPoint(null)
    }}>Bỏ hình học nháp của khu vực</button>}
    <p id={validationId} role={invalid ? 'alert' : undefined}>{invalid || 'Có thể lưu từng phần và tiếp tục thiết lập sau.'}</p>
    {!workspaceLayout && <>{notes}<InstallationBoundarySummary survey={survey} geometry={geometry} devices={view.devices} /></>}
    {error && <p role="alert">{error}</p>}
    {draftKey && !pending && !gpsBusy && !adjustment &&
      <button type="button" className="app-ui-button" onClick={saveLocalDraft}>Lưu nháp trên trình duyệt</button>}
    {draftNotice && <p role="status">{draftNotice}</p>}
    {!workspaceLayout && <button className="app-ui-button app-ui-button--primary" disabled={!canSave}>Lưu nháp ranh giới</button>}
  </form>
  if (!workspaceLayout) return editor
  return <div className="installation-workspace-columns">
    <div className="installation-boundary-review">
    <section className="installation-workspace-map">
      <h2>Bản đồ thực địa</h2>
      <label>Lớp ranh giới <select value={layers} onChange={event => setLayers(event.target.value)}>
        <option value="both">Đối chiếu AE và KTV</option><option value="reference">Ranh giới AE · nét đứt</option>
        <option value="actual">Ranh giới KTV · nét liền</option>
      </select></label>
      <p>GPS hiện tại · Xanh dương | Điểm AE · Xám | Điểm KTV · Xanh lá</p>
      <button type="button" className="app-ui-button" disabled={!gps}
        onClick={() => setFocus({ scope: selected, center: [gps.latitude, gps.longitude] })}>Định vị GPS đã lấy</button>
      <InstallationBoundaryMap reference={reference} actual={shape.boundary} completed={shape.confirmedOnSite} aePoints={aePoints}
        points={points} focus={activeFocus} activePair={activePair} {...{ pendingPoint, gps, layers, markerRevision, slotForIndex, nextSlot }}
        editable={!pending && !gpsBusy && !shape.confirmedOnSite} onFocus={focusPoint} onAdjust={setAdjustment} />
    </section>
    <section className="installation-workspace-panel">{comparison}</section>
    {areaComparison}
    <section className="installation-workspace-panel management-form installation-boundary-notes">
      {notes}
      <div className="app-ui-actions">
        {!shape.confirmedOnSite && <button type="submit" form={validationId + '-form'} className="app-ui-button" disabled={!canSave}>Lưu nháp ranh giới</button>}
        <button type="submit" form={validationId + '-form'} className="app-ui-button app-ui-button--primary"
          disabled={!canSave || !shape.confirmedOnSite}>Lưu ranh giới</button>
      </div>
    </section>
    </div>
    <section className="installation-workspace-panel"><h2>Điểm đo thực tế</h2>{editor}</section>
  </div>
}
