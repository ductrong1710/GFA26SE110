import { useEffect, useRef, useState } from 'react'
import { calculatePolygonArea, geoJsonToManualPoints, manualPointsToGeoJson } from '../utils/geo'

export const fieldSource = { GPS: 'Thu thập bằng GPS', MANUAL: 'Nhập tọa độ thủ công', ADJUSTED: 'Tọa độ đã chỉnh sửa', SIMULATED: 'Dữ liệu kiểm thử mô phỏng', DRAWN: 'Vẽ trên bản đồ', UNVERIFIED: 'Chưa xác định nguồn' }
export const orderedPoints = (points, target) => points.map((point, index) => ({
  ...point, id: point.id ?? target + '-' + (index + 1), sequence: index + 1,
}))
export const movePoint = (point, latitude, longitude) => ({
  ...point, latitude, longitude, adjusted: true,
  originalLatitude: point.originalLatitude ?? point.latitude,
  originalLongitude: point.originalLongitude ?? point.longitude,
  gpsAccuracy: point.gpsAccuracy ?? point.accuracy,
})
export const measuredBoundary = points => Boolean(points?.length && points.every(point => point.source === 'GPS'))
const identity = index => index
export function boundaryVertices(boundary, fieldPoints) {
  if (!boundary) return []
  let vertices
  try { vertices = geoJsonToManualPoints(boundary) } catch { return [] }
  if (fieldPoints?.length !== vertices.length || !vertices.every((vertex, index) => {
    const point = fieldPoints[index]
    return point && point.status !== 'PENDING_CONFIRMATION' && point.latitude === vertex.latitude && point.longitude === vertex.longitude
  })) return vertices
  return vertices.map((vertex, index) => ({ ...fieldPoints[index], ...vertex }))
}

export function boundaryLabel(boundary, points, method) {
  if (!boundary) return 'Chưa xác định ranh giới'
  const sources = new Set(boundaryVertices(boundary, points).map(point => point.source).filter(Boolean))
  if (sources.size > 1) return 'Kết hợp nhiều phương thức'
  const [source] = sources
  return fieldSource[source ?? method] ?? 'Chưa xác định phương thức'
}

export function BoundaryPointList({ shape, label = 'Xem danh sách điểm' }) {
  const points = boundaryVertices(shape.boundary, shape.fieldPoints)
  if (!points.length) return null
  return <details className="boundary-point-list">
    <summary>{label} ({points.length} điểm)</summary>
    <div style={{ overflowX: 'auto' }}><table>
      <thead><tr><th>Điểm</th><th>Vĩ độ</th><th>Kinh độ</th><th>Phương thức tạo</th></tr></thead>
      <tbody>{points.map((point, index) => <tr key={point.id ?? index}>
        <th scope="row">P{index + 1}</th><td>{point.latitude}</td><td>{point.longitude}</td>
        <td>{point.originPointId && point.source === 'DRAWN' ? 'Kế thừa từ AE' : fieldSource[point.source ?? shape.boundaryMethod] ?? 'Chưa xác định'}
          {(point.gpsAccuracy ?? point.accuracy) != null && <> · ±{point.gpsAccuracy ?? point.accuracy} m</>}
          {point.adjusted && <> · Đã điều chỉnh{point.originalLatitude != null && point.originalLongitude != null &&
            <> (gốc {point.originalLatitude}, {point.originalLongitude})</>}</>}
        </td>
      </tr>)}</tbody>
    </table></div>
  </details>
}

export function fieldPolygon(points) {
  const polygon = manualPointsToGeoJson(points)
  const { longitude, latitude } = points[0]
  const doubleArea = points.reduce((sum, point, index) => {
    const next = points[(index + 1) % points.length]
    return sum + (point.longitude - longitude) * (next.latitude - latitude) -
      (point.latitude - latitude) * (next.longitude - longitude)
  }, 0)
  if (Math.abs(doubleArea) <= Number.EPSILON) throw new Error('Các đỉnh của ranh giới nằm trên cùng một đường thẳng.')
  return polygon
}

export default function FieldBoundaryEditor({ name, points, onChange, onFinish, onCancel, shared, onBusyChange, onPosition, acceptsPoint,
  onPendingChange, onClosureChange, pendingPoint = null, replacementPointId = null, onOutsideChange, outsideWarning = false,
  simulatedPosition = null, initialMethod, activePointId, onActivePointChange, finishDisabled = false, showSourceNote = true,
  separateMethods = false, gpsInfo, slotForIndex = identity, nextSlot = points.length, onDeletePoint, locked = false, hasVacancies = false }) {
  const [manual, setManual] = useState(() => separateMethods && !pendingPoint && points.at(-1)?.source === 'MANUAL')
  const [longitude, setLongitude] = useState('')
  const [latitude, setLatitude] = useState('')
  const [note, setNote] = useState('')
  const [manualConfirmed, setManualConfirmed] = useState(false)
  const replacementIndex = replacementPointId == null ? null : points.findIndex(point => point.id === replacementPointId)
  const pending = pendingPoint ? { point: pendingPoint, at: replacementIndex } : null
  const pendingNumber = (replacementIndex == null ? nextSlot : slotForIndex(replacementIndex)) + 1
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [index, setIndex] = useState(null)
  const request = useRef(0)
  const deadline = useRef(null)
  useEffect(() => () => { clearTimeout(deadline.current); request.current++; onBusyChange(false) }, [onBusyChange])
  let area
  if (!hasVacancies && points.length >= 3) {
    try { area = calculatePolygonArea(fieldPolygon(points)) / 10000 } catch { /* Show area only for a valid polygon. */ }
  }

  function put(point, at = index) {
    if (at === -1) { setError('Không tìm thấy điểm cần thay thế.'); return }
    if (at == null && points.length >= 499) { setError('Đã đạt giới hạn 499 điểm.'); return }
    if (points.some((existing, position) => position !== at &&
      existing.longitude === point.longitude && existing.latitude === point.latitude)) {
      setError('Điểm này đã có trong danh sách.'); return
    }
    const confirmed = {
      ...point,
      ...(points[at]?.originPointId ? { originPointId: points[at].originPointId } : {}),
      id: points[at]?.id ?? (globalThis.crypto?.randomUUID?.() ??
        `point-${Date.now()}-${points.length}-${at ?? 0}`),
      sequence: at == null ? points.length + 1 : at + 1,
      status: 'CONFIRMED',
      confirmedAt: new Date().toISOString(),
      originalLongitude: point.originalLongitude ?? (point.source === 'GPS' || point.source === 'SIMULATED' ? point.longitude : undefined),
      originalLatitude: point.originalLatitude ?? (point.source === 'GPS' || point.source === 'SIMULATED' ? point.latitude : undefined),
      gpsAccuracy: point.gpsAccuracy ?? (point.accuracy != null ? point.accuracy : undefined),
    }
    onChange(at == null ? [...points, confirmed] : points.map((item, position) => position === at ? confirmed : item))
    setIndex(null); setError(''); setNote(''); setLongitude(''); setLatitude(''); setManualConfirmed(false)
    onPendingChange?.(null)
    onClosureChange?.(null)
  }

  function stagePoint(point, at) {
    onPosition?.(point)
    onOutsideChange?.(acceptsPoint ? !acceptsPoint(point) : false)
    const pendingPoint = {
      ...point,
      status: 'PENDING_CONFIRMATION',
      originalLongitude: point.originalLongitude ?? (point.source === 'GPS' || point.source === 'SIMULATED' ? point.longitude : undefined),
      originalLatitude: point.originalLatitude ?? (point.source === 'GPS' || point.source === 'SIMULATED' ? point.latitude : undefined),
      gpsAccuracy: point.gpsAccuracy ?? point.accuracy,
    }
    onPendingChange?.({ point: pendingPoint, replacementPointId: points[at]?.id ?? null })
    onClosureChange?.(null)
  }

  function collect(at = index) {
    if (simulatedPosition) {
      setBusy(false); onBusyChange(false); setError(''); onPendingChange?.(null)
      const point = {
        longitude: simulatedPosition.longitude,
        latitude: simulatedPosition.latitude,
        accuracy: simulatedPosition.accuracy,
        collectedAt: new Date().toISOString(),
        source: 'SIMULATED',
      }
      stagePoint(point, at)
      return
    }
    if (!globalThis.isSecureContext) { setError('Định vị yêu cầu HTTPS hoặc localhost.'); return }
    if (!navigator.geolocation) { setError('Thiết bị hoặc trình duyệt không hỗ trợ định vị.'); return }
    const operation = ++request.current
    setBusy(true); onBusyChange(true); setError('')
    onPendingChange?.(null)
    onClosureChange?.(null)
    function finish() {
      if (request.current !== operation) return false
      request.current++
      clearTimeout(deadline.current)
      setBusy(false); onBusyChange(false)
      return true
    }
    function fail({ code }) {
      if (!finish()) return
      setError(({ 1: 'Quyền định vị bị từ chối. Hãy cấp quyền vị trí trong trình duyệt rồi thử lại.',
        2: 'Chưa xác định được vị trí. Hãy ra nơi thoáng và thử lại.',
        3: 'Hết thời gian chờ định vị. Hãy kiểm tra quyền vị trí rồi thử lại.' })[code] ?? 'Không thể lấy vị trí. Hãy thử lại.')
    }
    deadline.current = setTimeout(() => fail({ code: 3 }), 15000)
    try { navigator.geolocation.getCurrentPosition(({ coords, timestamp }) => {
      if (!finish()) return
      if (![coords.longitude, coords.latitude, coords.accuracy, timestamp].every(Number.isFinite) ||
          Math.abs(coords.longitude) > 180 || Math.abs(coords.latitude) > 90 || coords.accuracy < 0) {
        setError('Thiết bị trả về vị trí không hợp lệ. Hãy thử đo lại.'); return
      }
      const point = { longitude: coords.longitude, latitude: coords.latitude, accuracy: coords.accuracy,
        collectedAt: new Date(timestamp).toISOString(), source: 'GPS' }
      stagePoint(point, at)
    }, fail, { enableHighAccuracy: true, timeout: 15000, maximumAge: 0 }) } catch { fail({ code: 2 }) }
  }

  function enterPoint() {
    const lng = Number(longitude), lat = Number(latitude)
    if (!longitude.trim() || !latitude.trim() || !Number.isFinite(lng) || !Number.isFinite(lat) ||
      Math.abs(lng) > 180 || Math.abs(lat) > 90) {
      setError(separateMethods && Math.abs(lat) > 90
        ? 'Vĩ độ phải từ −90 đến 90. Kiểm tra xem bạn có nhập ngược vĩ độ và kinh độ không.'
        : 'Nhập kinh độ từ −180 đến 180 và vĩ độ từ −90 đến 90.')
      return
    }
    if (index == null && (!manualConfirmed || (showSourceNote && !note.trim()))) {
      setError(showSourceNote ? 'Xác nhận và ghi rõ nguồn tọa độ nhập thủ công.' : 'Xác nhận nguồn tọa độ nhập thủ công.')
      return
    }
    put({ ...(index == null ? { longitude: lng, latitude: lat, source: 'MANUAL', collectedAt: new Date().toISOString() }
      : points[index].originPointId ? { longitude: lng, latitude: lat, source: 'MANUAL', originPointId: points[index].originPointId }
        : movePoint(points[index], lat, lng)), note: note.trim() || null })
  }

  function move(at, direction) {
    const next = [...points]
    ;[next[at], next[at + direction]] = [next[at + direction], next[at]]
    onChange(next)
  }

  const longitudeField = <label>Kinh độ<input type="number" step="any" disabled={locked} value={longitude} onChange={event => setLongitude(event.target.value)} /></label>
  const latitudeField = <label>Vĩ độ<input type="number" step="any" disabled={locked} value={latitude} onChange={event => setLatitude(event.target.value)} /></label>
  const manualFields = <>
    <div className="field-boundary-inputs" onChange={separateMethods ? () => setError('') : undefined}>
      {separateMethods ? <>{latitudeField}{longitudeField}</> : <>{longitudeField}{latitudeField}</>}
      {showSourceNote && <label>Nguồn đo hoặc giải trình<input maxLength={500} value={note} onChange={event => setNote(event.target.value)} /></label>}
    </div>
    {separateMethods && error && <p role="alert">{error}</p>}
    {index == null && <label className="management-check"><input type="checkbox" disabled={locked} checked={manualConfirmed}
      onChange={event => setManualConfirmed(event.target.checked)} />Xác nhận nguồn tọa độ nhập thủ công</label>}
    <button type="button" className={separateMethods ? 'app-ui-button app-ui-button--primary' : 'app-ui-button'} disabled={locked || busy || Boolean(pending)} onClick={enterPoint}>{index != null ? 'Cập nhật tọa độ' : (separateMethods || hasVacancies) ? 'Thêm tọa độ P' + (nextSlot + 1) : 'Thêm tọa độ'}</button>
  </>

  return <section className="field-boundary-editor" aria-label="Thu thập tọa độ thực địa">
    <div className="app-ui-actions">
      <strong>{name}{!separateMethods && ' · ' + points.length + ' điểm'}</strong>
      {area != null && <span>Diện tích tạm tính · {area.toLocaleString('vi-VN', { maximumFractionDigits: 4 })} ha</span>}
      {!manual && <span role="status">{busy ? 'Đang lấy vị trí…' : pending ? 'Chờ xác nhận'
        : points.at(-1)?.accuracy != null ? `GPS điểm cuối: ±${Math.round(points.at(-1).accuracy)} m` : 'Sẵn sàng thu thập'}</span>}
    </div>
    {separateMethods && !locked && <>
      <strong>Phương thức thu thập tọa độ</strong>
      <div className="installation-collection-method" role="group" aria-label="Phương thức thu thập tọa độ">
        {['GPS thiết bị', 'Nhập thủ công'].map((label, i) =>
          <button key={label} type="button" className="app-ui-button" aria-pressed={manual === (i === 1)}
            disabled={busy || Boolean(pending) || index != null}
            onClick={() => { setManual(i === 1); setError('') }}>{label}</button>)}
      </div>
      {manual ? <div className="installation-manual-entry">
        <strong>{index == null ? 'Nhập tọa độ P' + (nextSlot + 1) : 'Chỉnh tọa độ P' + (slotForIndex(index) + 1)}</strong>
        {manualFields}
        {index != null && <button type="button" className="app-ui-button" onClick={() => {
          setIndex(null); setLongitude(''); setLatitude(''); setError(''); setManualConfirmed(false)
        }}>Hủy chỉnh sửa</button>}
      </div> : gpsInfo}
    </>}
    <div className="app-ui-actions">
      {!manual && <button type="button" className="app-ui-button app-ui-button--primary field-boundary-capture" disabled={locked || busy || Boolean(pending)}
        onClick={() => collect(null)}>Thu thập tọa độ điểm P{nextSlot + 1}</button>}
      <button type="button" className="app-ui-button" disabled={locked || busy || pending || !points.length} onClick={() => {
        if (hasVacancies) onDeletePoint(points.length - 1)
        else onChange(points.slice(0, -1))
        setIndex(null)
      }}>Hoàn tác điểm cuối</button>
      <button type="button" className="app-ui-button" disabled={locked || hasVacancies || finishDisabled || busy || points.length < 3 || Boolean(pending)}
        onClick={() => onFinish?.()}>Hoàn tất ranh giới</button>
      {!manual && (!separateMethods || pending) && <button type="button" className="app-ui-button" disabled={locked || busy} onClick={onCancel}>Hủy thu thập</button>}
    </div>
    {pending && <div className="field-boundary-pending-card" role="status">
      <strong>Tọa độ điểm P{pendingNumber} · Chờ xác nhận</strong>
      <p>Kinh độ {pending.point.longitude} · Vĩ độ {pending.point.latitude}</p>
      <p>Sai số GPS ±{Math.round(pending.point.accuracy)} m · Thời gian đo {new Date(pending.point.collectedAt).toLocaleString('vi-VN')}</p>
      {onActivePointChange && pending.point.accuracy >= 100 && <p role="alert">
        Độ chính xác GPS thấp. Bạn có thể đo lại hoặc bỏ điểm đang chờ để nhập tọa độ thủ công.
      </p>}
      {outsideWarning && <p role="alert">Tọa độ nằm ngoài ranh giới trang trại. Bạn có thể kéo điểm trên bản đồ để điều chỉnh vị trí.</p>}
      <div className="app-ui-actions">
        <button type="button" className="app-ui-button" onClick={() => collect(pending.at)}>Đo lại</button>
        <button type="button" className="app-ui-button" onClick={() => onPendingChange?.(null)}>
          {pending.at == null ? 'Bỏ điểm đang chờ' : 'Hủy đo lại'}
        </button>
        <button type="button" className="app-ui-button app-ui-button--primary"
          onClick={() => put(pending.point, pending.at)}>Xác nhận điểm P{pendingNumber}</button>
      </div>
    </div>}
    {(!separateMethods || points.length > 0) && <details open={index != null || initialMethod === 'MANUAL' || undefined}>
      <summary>{separateMethods ? 'Danh sách điểm (' + points.length + ')' : 'Nhập tọa độ thủ công và xem danh sách điểm'}</summary>
      {!separateMethods && manualFields}
      <ol>{points.map((point, position) => <li key={point.id}>
        <p>{onActivePointChange ? <button type="button" className="app-ui-button" aria-pressed={activePointId === point.id}
          onClick={() => onActivePointChange(point.id)}>P{slotForIndex(position) + 1}</button> : 'P' + (position + 1)} · {point.latitude}, {point.longitude} · {point.originPointId && point.source === 'DRAWN' ? 'Kế thừa từ AE' : fieldSource[point.source]}{point.accuracy != null ? ` · ±${Math.round(point.accuracy)} m` : ''}</p>
        {point.note && <small>{point.note}</small>}
        <div className="app-ui-actions">
          {!manual && <button type="button" className="app-ui-button" disabled={locked || busy || pending} onClick={() => collect(position)}>Đo lại</button>}
          <button type="button" className="app-ui-button" disabled={locked || busy || pending} onClick={() => {
            if (separateMethods) { setManual(true); setError('') }
            setIndex(position); setLongitude(String(point.longitude)); setLatitude(String(point.latitude)); setNote(point.note ?? '')
          }}>Chỉnh tọa độ</button>
          <button type="button" className="app-ui-button" disabled={locked || hasVacancies || busy || pending || position === 0 || index != null} onClick={() => move(position, -1)}>Lên</button>
          <button type="button" className="app-ui-button" disabled={locked || hasVacancies || busy || pending || position === points.length - 1 || index != null} onClick={() => move(position, 1)}>Xuống</button>
          <button type="button" className="app-ui-button" disabled={busy || pending} onClick={() => {
            if (onDeletePoint) onDeletePoint(position)
            else onChange(points.filter((_, i) => i !== position))
            setIndex(null); setLongitude(''); setLatitude(''); setNote(''); setManualConfirmed(false)
          }}>Xóa điểm</button>
        </div>
      </li>)}</ol>
      {shared.length > 0 && <details><summary>Tái sử dụng điểm ranh giới</summary><ul>{shared.map(({ label, point }, position) =>
        <li key={position}><button type="button" className="app-ui-button" disabled={busy || pending} onClick={() => put(point, null)}>
          {label} · {point.latitude}, {point.longitude}
        </button></li>)}</ul></details>}
    </details>}
    {error && !(separateMethods && manual && !locked) && <p role="alert">{error}</p>}
  </section>
}
