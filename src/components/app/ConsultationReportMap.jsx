import { useEffect, useImperativeHandle, useRef, useState } from 'react'
import L from 'leaflet'
import '@geoman-io/leaflet-geoman-free'
import 'leaflet/dist/leaflet.css'
import '@geoman-io/leaflet-geoman-free/dist/leaflet-geoman.css'
import { addMapTiles } from './mapTiles'
import { CONSULTATION_MAX_ZOOM, SATELLITE_NATIVE_ZOOM } from './consultationSatelliteLayer'
import { calculatePolygonArea, normalizePolygonGeoJson, validateLatitude, validateLongitude } from '../../utils/geo'
import Icon from '../Icon'
import { api } from '../../services/api'
import { showToast } from '../../utils/toast'
import { measuredBoundary } from './FieldBoundaryEditor'
import CurrentLocationControl from './CurrentLocationControl'

const notFound = 'Không tìm thấy địa chỉ phù hợp. Vui lòng thử từ khóa khác.'
const noResponse = 'Dịch vụ tìm kiếm địa chỉ đang không phản hồi. Vui lòng thử lại.'
const connectionError = 'Không thể kết nối đến dịch vụ tìm kiếm. Vui lòng thử lại.'
const searchBusy = 'Dịch vụ tìm kiếm đang bận. Vui lòng thử lại sau.'
const missingPin = 'Không thể xác định vị trí từ liên kết này. Vui lòng sử dụng liên kết chia sẻ vị trí cụ thể.'
const invalidLink = 'Liên kết Google Maps không hợp lệ.'
const locationErrors = { 400: invalidLink, 422: missingPin, 504: noResponse, 502: connectionError }
const coordinatePair = /^([+-]?\d+(?:\.\d+)?)\s*,\s*([+-]?\d+(?:\.\d+)?)$/
const coordinatePrefix = /^[+-]?\d+(?:\.\d*)?\s*(?:,\s*[+-]?[\d.]*)?$/
const linkInput = /^(?:[a-z][a-z\d+.-]*:\/\/|(?:maps\.app\.goo\.gl|(?:www\.|maps\.)?google\.com(?:\.vn)?)\/)/i
const linkPrefix = /^(?:https?:|(?:www\.)?(?:maps\.app\.goo\.gl|(?:maps\.)?google\.com(?:\.vn)?))/i

const colors = ['#36c4eb', '#ffae58', '#c2a2ff', '#f278a8', '#b5d75b', '#ffda61', '#51d3bb', '#91acff']
export const zoneColor = key => colors[Array.from(String(key)).reduce((hash, char) => (hash * 31 + char.charCodeAt(0)) >>> 0, 0) % colors.length]

function MapTool({ icon, label, onClick, disabled, pressed }) {
  return <button type="button" className="online-map-tool" title={label} aria-label={label}
    onClick={onClick} disabled={disabled} aria-pressed={pressed}><Icon name={icon} size={18} /></button>
}

export default function ConsultationReportMap({ farm, zones, selected, onSelect, onBoundary, onDeleteBoundary, readOnly = false, drawTarget, onDrawStart, onDrawCancel, onDrawZone, onModeChange, onZoneDetails, preview = false, draftHandle, resumeDraft, onResumeDraft, savingDraft, draftError, summary = false, fieldBoundary, fieldPosition,
  testGpsEnabled = false, testGpsAccuracy = 5, onTestPosition, onFarmPosition, onFieldPointDrag, onPendingPointDrag,
  allowGpsLocate = false, directBoundary, editingBoundary, onDrawFarm, installationSnapshot = false, farmReadOnly = false, referenceZones, devicePoints, onPlaceDevice, surveyModal = false }) {
  const container = useRef(null)
  const mapRef = useRef(null)
  const zooming = useRef(false)
  const focusRequested = useRef(false)
  const searchInput = useRef(null)
  const searchForm = useRef(null)
  const searchTimer = useRef(null)
  const layers = useRef(new Map())
  const snapshotFramed = useRef(false)
  const latest = useRef(null)
  const drawing = useRef(null)
  const workingLayerRef = useRef(null)
  const initialDraft = useRef(resumeDraft)
  const editingOriginal = useRef(null)
  const locationMarker = useRef(null)
  const confirmedMarkers = useRef(new Map())
  const pendingMarker = useRef(null)
  const confirmedPolyline = useRef(null)
  const pendingPolyline = useRef(null)
  const draggingMarker = useRef(false)
  const previewArea = useRef(null)
  const backgroundControl = useRef(null)
  const searchRequest = useRef(null)
  const [error, setError] = useState('')
  const [drawingActive, setDrawingActive] = useState(false)
  const [vertices, setVertices] = useState([])
  const [address, setAddress] = useState('')
  const [results, setResults] = useState([])
  const [searchError, setSearchError] = useState('')
  const [layersOpen, setLayersOpen] = useState(false)
  const [searching, setSearching] = useState(false)
  const [expanded, setExpanded] = useState(false)
  const [zoom, setZoom] = useState(15)
  const [background, setBackground] = useState('satellite')
  const [editing, setEditing] = useState(null)
  const [showGpsAccuracy, setShowGpsAccuracy] = useState(true)

  const activeBoundary = readOnly || drawingActive || editing ? null : fieldBoundary ?? directBoundary
  const collectingTarget = activeBoundary && fieldBoundary ? fieldBoundary.target : null
  const pointPreviewMode = collectingTarget ? 'collection' : editingBoundary ? 'edit' : null
  useEffect(() => { latest.current = { onSelect, onBoundary, onDrawCancel, onZoneDetails, farm, zones,
    onFieldPointDrag, onPendingPointDrag, activeBoundary, collectingTarget, pointPreviewMode } })
  useEffect(() => {
    const hasCenter = validateLatitude(farm.latitude) && validateLongitude(farm.longitude)
    const map = L.map(container.current, { zoomControl: false, bounceAtZoomLimits: false, maxZoom: CONSULTATION_MAX_ZOOM,
      trackResize: !installationSnapshot })
      .setView(hasCenter ? [Number(farm.latitude), Number(farm.longitude)] : [10.7777, 106.8053], hasCenter ? 16 : 15)
    mapRef.current = map
    if (installationSnapshot) {
      const attributionLink = map.attributionControl.getContainer().querySelector('a[title]')
      if (attributionLink) {
        attributionLink.title = 'Thư viện JavaScript cho bản đồ tương tác'
        map.attributionControl.setPrefix(attributionLink.outerHTML)
      }
    }
    setZoom(map.getZoom())
    map.on('zoomstart', () => { zooming.current = true })
    map.on('zoomend', () => {
      zooming.current = false
      setZoom(map.getZoom())
      if (focusRequested.current) {
        focusRequested.current = false
        if (surveyModal || latest.current.farm.boundary) fit()
      }
    })
    addMapTiles(map, { onBackgroundControl: change => { backgroundControl.current = change },
      onBackgroundChange: setBackground, vietnamese: true, consultation: true,
      unavailableMessage: installationSnapshot ? 'Không tải được lớp nền. Ranh giới đã ghi nhận vẫn hiển thị.' : undefined })
    map.pm.setGlobalOptions({ allowSelfIntersection: false, snappable: false, finishOnEnter: false })
    map.on('pm:drawstart', ({ workingLayer }) => {
      workingLayerRef.current = workingLayer
      setVertices([])
      workingLayer.on('pm:change', ({ latlngs }) => setVertices(latlngs.map(({ lng, lat }) => [lng, lat])))
    })
    map.on('pm:drawend', () => { workingLayerRef.current = null; setDrawingActive(false); setVertices([]) })
    map.on('pm:create', ({ layer }) => {
      map.removeLayer(layer)
      const target = drawing.current
      drawing.current = null
      if (!target) return
      const accepted = commit(target, layer)
      if (!accepted && target !== 'farm') latest.current.onDrawCancel?.()
      if (accepted && target === 'farm') showToast('success', 'Đã xác định ranh giới trang trại.')
    })
    let size = map.getSize()
    const observer = new ResizeObserver(() => {
      if (!installationSnapshot) {
        map.invalidateSize()
        return
      }
      const next = L.point(container.current.clientWidth, container.current.clientHeight)
      if (next.equals(size) || !next.x || !next.y) return
      size = next
      map.invalidateSize({ pan: false })
    })
    observer.observe(container.current)
    return () => {
      observer.disconnect()
      layers.current.clear()
      // A restored draft can already have GPS layers during the first mount.
      confirmedMarkers.current.clear()
      pendingMarker.current = null
      confirmedPolyline.current = null
      pendingPolyline.current = null
      draggingMarker.current = false
      snapshotFramed.current = false
      map.remove()
    }
  }, [])

  useEffect(() => {
    if (readOnly) return
    const handleOutside = event => {
      if (searchForm.current && !searchForm.current.contains(event.target)) closeSearch()
    }
    document.addEventListener('pointerdown', handleOutside)
    return () => {
      document.removeEventListener('pointerdown', handleOutside)
      cancelSearch()
    }
  }, [readOnly])

  useEffect(() => {
    if (!expanded) return
    const previousOverflow = document.body.style.overflow
    document.body.style.overflow = 'hidden'
    function close(event) { if (event.key === 'Escape' && !event.defaultPrevented && !document.querySelector('dialog[open]')) setExpanded(false) }
    window.addEventListener('keydown', close)
    return () => {
      document.body.style.overflow = previousOverflow
      window.removeEventListener('keydown', close)
    }
  }, [expanded])

  useEffect(() => { onModeChange?.(editing || (drawingActive ? drawing.current : null)) }, [editing, drawingActive, onModeChange])

  function commit(key, layer) {
    try {
      const boundary = normalizePolygonGeoJson(layer.toGeoJSON(false).geometry)
      latest.current.onBoundary(key, boundary)
      setError('')
      return true
    } catch (err) {
      const previous = key === 'farm' ? latest.current.farm.boundary : latest.current.zones.find(z => z.key === key)?.boundary
      if (previous && layers.current.get(key) === layer)
        layer.setLatLngs(previous.coordinates[0].map(([lng, lat]) => [lat, lng]))
      setError(err.message.startsWith('Ranh giới') ? 'Ranh giới không hợp lệ. Kiểm tra số đỉnh, điểm lặp và đường tự cắt.' : err.message)
      return false
    }
  }

  function fit(key) {
    const boundary = key && layers.current.get(key)
    const bounds = boundary ? boundary.getBounds() : L.latLngBounds()
    if (!boundary) {
      for (const layer of layers.current.values()) bounds.extend(layer.getBounds())
    }
    if (bounds.isValid()) mapRef.current.fitBounds(bounds, { padding: [24, 24], maxZoom: 18, animate: false })
  }

  function focusFarm() {
    // Leaflet can ignore fitBounds while a zoom transition is still running.
    if (zooming.current) focusRequested.current = true
    else fit()
  }

  useEffect(() => {
    const map = mapRef.current
    const boundaries = [{ key: 'farm', name: 'Trang trại', boundary: farm.boundary, fieldPoints: farm.fieldPoints, color: '#54d895' },
      ...zones.map(zone => ({ ...zone, color: zoneColor(zone.key) }))]
    if (referenceZones) boundaries.push(...referenceZones.map(zone => ({ ...zone, key: 'reference-' + zone.id, color: '#cbd5e1', reference: true })))
    const seen = new Set()
    for (const { key, name, crop, boundary, color, fieldPoints, reference } of boundaries) {
      if (!boundary) continue
      seen.add(key)
      const isCollecting = collectingTarget === key
      const style = { color: surveyModal && key !== 'farm' ? (key === selected ? '#176346' : '#64748b') : color, weight: key === selected ? 5 : 3, opacity: isCollecting ? 0 : key === 'farm' || selected === 'farm' || key === selected ? 1 : .6,
        fillOpacity: isCollecting ? 0 : key === selected ? .24 : key === 'farm' ? .08 : .09,
        dashArray: reference || summary && !measuredBoundary(fieldPoints) ? '7 5' : null }
      let layer = layers.current.get(key)
      if (!layer) {
        layer = L.geoJSON(boundary, { style, pmIgnore: Boolean(reference || farmReadOnly && key === 'farm') }).getLayers()[0].addTo(map)
        layers.current.set(key, layer)
        layer.getElement()?.setAttribute('data-report-boundary', key)
        layer.on('click', () => {
          if (reference || latest.current.collectingTarget === key || drawing.current || [...layers.current.values()].some(item => item.pm?.enabled()) || preview) return
          if (latest.current.onSelect?.(key) === false) return
          if (key === 'farm') return
          const zone = latest.current.zones.find(item => item.key === key)
          if (!zone) return
          const information = document.createElement('div')
          const title = document.createElement('strong')
          title.textContent = zone.name
          const detail = document.createElement('p')
          detail.textContent = [zone.crop || 'Chưa ghi cây trồng', (calculatePolygonArea(zone.boundary) / 10000).toLocaleString('vi-VN', { maximumFractionDigits: 4 }) + ' ha'].join(' · ')
          information.append(title, detail)
          if (latest.current.onZoneDetails) {
            const button = document.createElement('button')
            button.type = 'button'
            button.className = 'app-ui-button'
            button.textContent = 'Chỉnh sửa thông tin'
            button.addEventListener('click', () => { layer.closePopup(); latest.current.onZoneDetails(zone) })
            information.append(button)
          }
          layer.bindPopup(information, { autoPan: !installationSnapshot }).openPopup()
        })
      } else {
        if (JSON.stringify(layer.toGeoJSON(false).geometry) !== JSON.stringify(boundary))
          layer.setLatLngs(boundary.coordinates[0].map(([lng, lat]) => [lat, lng]))
        layer.setStyle(style)
      }
      const tooltip = document.createElement('span')
      tooltip.textContent = [name || 'Khu vực', crop].filter(Boolean).join(' · ')
      layer.unbindTooltip()
      if (!summary && !isCollecting) layer.bindTooltip(tooltip, {
        permanent: key !== 'farm', direction: 'center',
        className: key !== 'farm' && key !== selected ? 'online-zone-label-unselected' : '',
      })
    }
    for (const [key, layer] of layers.current) {
      if (!seen.has(key)) { map.removeLayer(layer); layers.current.delete(key) }
    }
    if (selected !== 'farm') layers.current.get(selected)?.bringToFront()
    layers.current.get('farm')?.bringToBack()
  }, [farm.boundary, farm.fieldPoints, zones, selected, summary, collectingTarget, farmReadOnly, referenceZones, surveyModal])

  function drawPointPreview(points, mode, showArea = false) {
    const positions = mode ? points.map(point => [point.latitude, point.longitude]) : []
    const line = mode === 'edit' && positions.length >= 3 ? [...positions, positions[0]] : positions
    confirmedPolyline.current?.setLatLngs(line.length >= 2 ? line : [])
    if (previewArea.current) {
      let label = ''
      if (showArea && positions.length >= 3) {
        try {
          const shape = normalizePolygonGeoJson({ type: 'Polygon', coordinates: [positions.map(([lat, lng]) => [lng, lat])] })
          const area = calculatePolygonArea(shape) / 10000
          const title = mode === 'collection' ? 'Diện tích tạm tính' : 'Diện tích xem trước'
          label = area > 0 ? title + ' · ' + area.toLocaleString('vi-VN', { maximumFractionDigits: 4 }) + ' ha' : ''
        } catch { /* An invalid ring can still be dragged into a valid shape. */ }
      }
      previewArea.current.hidden = !label
      previewArea.current.textContent = label
    }
  }

  useEffect(() => {
    if (!activeBoundary) {
      for (const marker of confirmedMarkers.current.values()) marker.remove()
      confirmedMarkers.current.clear()
      pendingMarker.current?.remove()
      pendingMarker.current = null
      confirmedPolyline.current?.remove()
      confirmedPolyline.current = null
      pendingPolyline.current?.remove()
      pendingPolyline.current = null
      draggingMarker.current = false
      drawPointPreview([], null)
      return
    }
    const map = mapRef.current
    const { target, points } = activeBoundary
    const wanted = new Set()

    if (!confirmedPolyline.current)
      confirmedPolyline.current = L.polyline([], { className: 'boundary-point-preview', color: '#36c4eb', weight: 3,
        interactive: false, pmIgnore: true }).addTo(map)

    points.forEach((point, index) => {
      const id = point.id
      const markerKey = target + ':' + id
      wanted.add(markerKey)
      let marker = confirmedMarkers.current.get(markerKey)
      if (!marker) {
        const icon = L.divIcon({
          className: 'field-confirmed-marker',
          html: `<span>P${index + 1}</span>`,
          iconSize: [28, 28],
          iconAnchor: [14, 14],
        })
        marker = L.marker([point.latitude, point.longitude], { draggable: true, icon, pmIgnore: true })
          .bindTooltip(`P${index + 1}`)
          .addTo(map)
        marker.on('dragstart', () => { draggingMarker.current = true })
        marker.on('drag', event => {
          const latlng = event.target.getLatLng()
          const current = latest.current.activeBoundary
          if (current?.target !== target) return
          drawPointPreview(current.points.map(item => item.id === id
            ? { ...item, latitude: latlng.lat, longitude: latlng.lng } : item), latest.current.pointPreviewMode ?? 'edit', true)
        })
        marker.on('dragend', event => {
          draggingMarker.current = false
          const latlng = event.target.getLatLng()
          latest.current.onFieldPointDrag?.(target, id, latlng.lat, latlng.lng)
          drawPointPreview(latest.current.activeBoundary?.points ?? [], latest.current.pointPreviewMode)
        })
        confirmedMarkers.current.set(markerKey, marker)
      } else {
        if (!draggingMarker.current)
          marker.setLatLng([point.latitude, point.longitude])
      }
      marker.setTooltipContent(`P${index + 1}`)
      const label = marker.getElement()?.firstElementChild
      if (label) label.textContent = `P${index + 1}`
    })

    for (const [id, marker] of confirmedMarkers.current) {
      if (!wanted.has(id)) {
        marker.remove()
        confirmedMarkers.current.delete(id)
      }
    }

    if (!draggingMarker.current) drawPointPreview(points, pointPreviewMode)

    const pending = activeBoundary.pendingPoint
    if (pending) {
      if (!pendingMarker.current) {
        const icon = L.divIcon({
          className: 'field-pending-marker',
          html: '<span>GPS</span>',
          iconSize: [38, 38],
          iconAnchor: [19, 19],
        })
        pendingMarker.current = L.marker([pending.latitude, pending.longitude], { draggable: true, icon, pmIgnore: true })
          .bindTooltip('Tọa độ chờ xác nhận')
          .addTo(map)
        pendingMarker.current.on('dragstart', () => { draggingMarker.current = true })
        pendingMarker.current.on('drag', event => {
          const latlng = event.target.getLatLng()
          if (!pendingPolyline.current)
            pendingPolyline.current = L.polyline([], { color: '#2563eb', weight: 2, dashArray: '6 5', interactive: false, pmIgnore: true }).addTo(map)
          const current = latest.current.activeBoundary
          const last = current?.replacementPointId
            ? current.points.find(point => point.id === current.replacementPointId)
            : current?.points.at(-1)
          pendingPolyline.current.setLatLngs(last
            ? [[last.latitude, last.longitude], [latlng.lat, latlng.lng]]
            : [[latlng.lat, latlng.lng]])
        })
        pendingMarker.current.on('dragend', event => {
          draggingMarker.current = false
          const latlng = event.target.getLatLng()
          latest.current.onPendingPointDrag?.(latlng.lat, latlng.lng)
        })
      } else if (!draggingMarker.current) {
        pendingMarker.current.setLatLng([pending.latitude, pending.longitude])
      }
    } else {
      pendingMarker.current?.remove()
      pendingMarker.current = null
      pendingPolyline.current?.remove()
      pendingPolyline.current = null
    }
  }, [activeBoundary, pointPreviewMode])

  useEffect(() => {
    if (!fieldPosition || draggingMarker.current) return
    const map = mapRef.current
    const center = [fieldPosition.latitude, fieldPosition.longitude]
    const layers = L.layerGroup([
      showGpsAccuracy ? L.circle(center, { radius: fieldPosition.accuracy, color: '#2563eb', fillOpacity: .12,
        interactive: false, pmIgnore: true, className: 'field-gps-accuracy' }) : null,
      L.circleMarker(center, { radius: 8, color: '#fff', weight: 2, fillColor: '#2563eb', fillOpacity: 1,
        pmIgnore: true, className: 'field-gps-position' }).bindTooltip(`Vị trí hiện tại · ±${Math.round(fieldPosition.accuracy)} m`),
    ].filter(Boolean)).addTo(map)
    map.stop().setView(center, Math.max(map.getZoom(), 16), { animate: false })
    return () => layers.remove()
  }, [fieldPosition, showGpsAccuracy])

  useEffect(() => {
    if (!testGpsEnabled || !onTestPosition) return
    const map = mapRef.current
    const choose = event => onTestPosition({
      latitude: event.latlng.lat,
      longitude: event.latlng.lng,
      accuracy: Number(testGpsAccuracy),
    })
    map.on('click', choose)
    return () => map.off('click', choose)
  }, [testGpsEnabled, testGpsAccuracy, onTestPosition])

  useEffect(() => {
    if (!onPlaceDevice || !mapRef.current) return
    const map = mapRef.current
    const place = ({ latlng }) => onPlaceDevice(latlng.lat, latlng.lng)
    map.on('click', place)
    return () => map.off('click', place)
  }, [onPlaceDevice])

  useEffect(() => {
    if (!mapRef.current || !devicePoints?.length) return
    const group = L.layerGroup().addTo(mapRef.current)
    const byKey = new Map(devicePoints.map(point => [point.key, point]))
    for (const point of devicePoints) {
      const location = [point.latitude, point.longitude]
      const gateway = byKey.get(point.sensorGatewayKey)
      if (gateway) L.polyline([location, [gateway.latitude, gateway.longitude]],
        { color: '#2563eb', weight: 2, interactive: false }).addTo(group)
      const label = document.createElement('span')
      label.textContent = point.label
      L.circleMarker(location, { radius: 6, color: '#176449', weight: 2, fillOpacity: 0.9, interactive: true })
        .bindTooltip(label).addTo(group)
    }
    return () => group.remove()
  }, [devicePoints])

  const hasFarmBoundary = Boolean(farm.boundary)
  useEffect(() => {
    if (!installationSnapshot && !summary && !fieldBoundary && !draggingMarker.current && !drawing.current && (layers.current.has(selected) || selected === 'farm')) fit(selected)
  }, [selected, hasFarmBoundary, summary, installationSnapshot])

  useEffect(() => { if (!installationSnapshot && summary && hasFarmBoundary) fit('farm') }, [summary, hasFarmBoundary, installationSnapshot])
  useEffect(() => {
    if (installationSnapshot && !snapshotFramed.current && layers.current.size > 0) {
      fit()
      snapshotFramed.current = true
    }
  }, [installationSnapshot, farm.boundary, zones])

  function start(key, edit = false) {
    const map = mapRef.current
    drawing.current = null
    map.pm.disableDraw()
    for (const layer of layers.current.values()) layer.pm?.disable()
    setEditing(edit ? key : null)
    setError('')
    if (edit) {
      const layer = layers.current.get(key)
      editingOriginal.current = layer?.toGeoJSON(false).geometry
      layer?.pm?.enable({ allowSelfIntersection: false, snappable: false })
    }
    else {
      drawing.current = key
      const color = key === 'farm' ? '#54d895' : '#36c4eb'
      map.pm.enableDraw('Polygon', { pathOptions: { color, fillOpacity: .22 }, templineStyle: { color }, hintlineStyle: { color, dashArray: '6 5' } })
      setDrawingActive(true)
    }
  }

  useImperativeHandle(draftHandle, () => ({
    snapshot() {
      const layer = editing ? layers.current.get(editing) : workingLayerRef.current
      const target = editing || drawing.current
      if (!layer || !target) return null
      const points = editing ? layer.getLatLngs()[0] : layer.getLatLngs()
      return { target, editing: Boolean(editing), points: points.map(({ lng, lat }) => [lng, lat]) }
    },
  }))

  useEffect(() => {
    const draft = initialDraft.current
    if (!draft || readOnly) return
    const frame = requestAnimationFrame(() => {
      initialDraft.current = null
      onResumeDraft?.(null)
      start(draft.target, draft.editing)
      if (draft.editing) {
        const layer = layers.current.get(draft.target)
        if (!layer) { setEditing(null); return }
        layer.pm.disable()
        layer.setLatLngs(draft.points.map(([lng, lat]) => [lat, lng]))
        layer.pm?.enable({ allowSelfIntersection: false, snappable: false })
      } else {
        // Replay the same click events Geoman uses to build its vertex and undo state.
        for (const [lng, lat] of draft.points) mapRef.current.fire('click', { latlng: L.latLng(lat, lng) })
      }
      if (draft.points.length) {
        const bounds = L.latLngBounds(draft.points.map(([lng, lat]) => [lat, lng]))
        if (!mapRef.current.getBounds().contains(bounds)) mapRef.current.fitBounds(bounds, { maxZoom: 18, padding: [24, 24] })
      }
    })
    return () => cancelAnimationFrame(frame)
  }, [])

  useEffect(() => {
    if (drawTarget) {
      container.current.scrollIntoView({ block: 'nearest' })
      start(drawTarget)
      onDrawStart()
    }
  }, [drawTarget])

  useEffect(() => {
    if (!editing || editing === selected) return
    layers.current.get(editing)?.pm?.disable()
    setEditing(null)
  }, [selected, editing])

  function locateFarmPosition() {
    if (!globalThis.isSecureContext) { setSearchError('Định vị yêu cầu HTTPS hoặc localhost.'); return }
    if (!navigator.geolocation) { setSearchError('Trình duyệt không hỗ trợ định vị.'); return }
    navigator.geolocation.getCurrentPosition(({ coords, timestamp }) => {
      if (![coords.longitude, coords.latitude, coords.accuracy, timestamp].every(Number.isFinite)) {
        setSearchError('Thiết bị trả về vị trí tham chiếu không hợp lệ.'); return
      }
      onFarmPosition?.({ longitude: coords.longitude, latitude: coords.latitude, accuracy: coords.accuracy,
        collectedAt: new Date(timestamp).toISOString(), source: 'GPS' })
      locate(coords.latitude, coords.longitude)
      setSearchError('')
    }, () => setSearchError('Không thể xác định vị trí trang trại. Hãy kiểm tra quyền vị trí rồi thử lại.'),
    { enableHighAccuracy: true, timeout: 15000, maximumAge: 0 })
  }

  function showLocation(lat, lng, extent) {
    const map = mapRef.current
    const [west, north, east, south] = extent ?? []
    if ([west, north, east, south].every(Number.isFinite) && validateLatitude(north) && validateLatitude(south) &&
      validateLongitude(west) && validateLongitude(east) && west < east && south < north) {
      map.fitBounds([[south, west], [north, east]], { padding: [24, 24], maxZoom: 18, animate: false })
    } else {
      map.setView([Number(lat), Number(lng)], 16)
    }
    locationMarker.current?.remove()
    locationMarker.current = L.circleMarker([Number(lat), Number(lng)], {
      radius: 8, color: '#fff', weight: 3, fillColor: '#176346', fillOpacity: 1, interactive: false, pmIgnore: true, className: 'online-map-location-marker',
    }).addTo(map)
  }

  function locate(lat, lng) {
    setError('')
    latest.current.onBoundary('center', { latitude: Number(lat), longitude: Number(lng) })
    showLocation(lat, lng)
  }

  async function search(query) {
    closeSearch()
    if (!query) { setSearchError('Vui lòng nhập địa chỉ cần tìm.'); return }
    const coordinates = query.match(coordinatePair)
    if (coordinates) {
      const [, lat, lng] = coordinates
      if (!validateLatitude(lat) || !validateLongitude(lng)) { setSearchError('Tọa độ không hợp lệ.'); return }
      locate(lat, lng)
      return
    }
    const sharedUrl = query.split(/\s+/).find(value => linkInput.test(value))
    const link = sharedUrl && (/^[a-z][a-z\d+.-]*:\/\//i.test(sharedUrl) ? sharedUrl : 'https://' + sharedUrl)
    if (!link && (query.length < 3 || query.length > 200)) {
      setSearchError('Vui lòng nhập từ 3 đến 200 ký tự để tìm địa chỉ.')
      return
    }
    setSearching(true)
    const controller = new AbortController()
    searchRequest.current = controller
    const timeout = window.setTimeout(() => controller.abort(), 8000)
    try {
      if (link) {
        const result = await api.request('/api/consultation-location/google-maps', {
          method: 'POST', body: { link },
          signal: controller.signal, toast: false,
        })
        if (searchRequest.current !== controller) return
        if (!validateLatitude(result?.latitude) || !validateLongitude(result?.longitude)) {
          setSearchError(missingPin)
          return
        }
        locate(result.latitude, result.longitude)
        showToast('success', 'Đã xác định vị trí từ liên kết Google Maps')
        return
      }
      const matches = await api.get('/api/consultation-location/search', { q: query }, controller.signal)
      if (searchRequest.current !== controller) return
      setResults(matches)
      if (!matches.length) setSearchError(notFound)
    } catch (error) {
      if (searchRequest.current === controller) {
        if (controller.signal.aborted || error.status === 504) setSearchError(noResponse)
        else if (link) setSearchError(locationErrors[error.status] || connectionError)
        else setSearchError(error.status === 429 ? searchBusy : connectionError)
      }
    }
    finally {
      window.clearTimeout(timeout)
      if (searchRequest.current === controller) { searchRequest.current = null; setSearching(false) }
    }
  }

  function cancelSearch() {
    window.clearTimeout(searchTimer.current)
    searchTimer.current = null
    const pending = searchRequest.current
    searchRequest.current = null
    pending?.abort()
  }

  function closeSearch() {
    cancelSearch()
    setSearching(false)
    setResults([])
    setSearchError('')
  }

  function changeAddress(value, suggest = true) {
    closeSearch()
    setAddress(value)
    const query = value.trim()
    if (suggest && query.length >= 3 && query.length <= 200 && !coordinatePrefix.test(query) &&
      !linkPrefix.test(query) && !query.split(/\s+/).some(part => linkInput.test(part))) {
      searchTimer.current = window.setTimeout(() => search(query), 500)
    }
  }

  async function pasteAddress() {
    try {
      changeAddress((await navigator.clipboard.readText()).trim().slice(0, 2048))
    } catch {
      setSearchError('Chọn ô tìm kiếm và nhấn Ctrl + V để dán.')
    }
    searchInput.current?.focus()
  }

  const chosenBoundary = selected === 'farm' ? farm.boundary : zones.find(z => z.key === selected)?.boundary
  let candidate = null
  if (drawingActive && vertices.length >= 3 && vertices.length < 500) {
    try { candidate = normalizePolygonGeoJson({ type: 'Polygon', coordinates: [vertices] }) } catch { /* Wait for a valid ring. */ }
  }
  return <section aria-label="Bản đồ trang trại" className={'online-report-map' + (expanded ? ' online-map-expanded' : '')}>
    {installationSnapshot && !surveyModal && <CurrentLocationControl mapRef={mapRef} vietnamese />}
    {surveyModal && <button type="button" className="app-ui-button survey-map-fit" onClick={focusFarm}>Toàn Farm</button>}
    <div className="online-map-canvas">
      <div className="online-report-leaflet" ref={container} inert={savingDraft || undefined} />
      {!readOnly && <form className="online-map-search" ref={searchForm} onSubmit={event => {
        event.preventDefault()
        search(address.trim())
      }} onKeyDown={event => {
        if (event.key !== 'Escape' || !(searching || searchError || results.length || searchTimer.current)) return
        event.preventDefault()
        closeSearch()
        searchInput.current?.focus()
      }}>
        <div className="online-map-search-input">
          <Icon name="search" size={17} />
          <input type="search" aria-label="Tìm địa chỉ" placeholder="Nhập địa chỉ hoặc dán liên kết Google Maps..." ref={searchInput}
            value={address} maxLength={2048} autoComplete="off"
            onChange={event => changeAddress(event.target.value, !event.nativeEvent.isComposing)}
            onCompositionEnd={event => changeAddress(event.currentTarget.value)} />
          <MapTool icon="clipboard" label="Dán từ clipboard" onClick={pasteAddress} />
          {address && <MapTool icon="close" label="Xóa nội dung tìm kiếm" onClick={() => changeAddress('')} />}
          <button type="submit" className="app-ui-button app-ui-button--primary online-search-submit">Tìm kiếm</button>
        </div>
        {(searching || searchError) && <div className="online-search-feedback" role="status">
          {searching ? <><span className="online-search-spinner" aria-hidden="true" />Đang tìm địa chỉ…</> : searchError}
        </div>}
        {results.length > 0 && <ul aria-label="Địa chỉ gợi ý">{results.map(result => <li key={`${result.latitude},${result.longitude}:${result.address}`}>
          <button type="button" onClick={() => {
            showLocation(result.latitude, result.longitude, result.extent)
            changeAddress(result.address, false)
            searchInput.current?.focus()
          }}><Icon name="mapPin" size={16} /><span><strong>{result.name}</strong>{result.address}</span></button>
        </li>)}
          <li className="online-map-search-attribution"><a href="https://www.openstreetmap.org/copyright">© Những người đóng góp cho OpenStreetMap</a></li>
        </ul>}
      </form>}
      {!preview && <div className="online-map-layers">
        <button type="button" className="app-ui-button" aria-expanded={layersOpen} onClick={() => setLayersOpen(!layersOpen)}>
          <Icon name="layers" size={16} /> {background === 'satellite' ? 'Vệ tinh' : 'Đường phố'}
        </button>
        {layersOpen && <div className="online-map-layer-menu">
          {[['satellite', 'Vệ tinh'], ['street', 'Đường phố']].map(([key, label]) => <button type="button" key={key}
            aria-pressed={background === key} onClick={() => { backgroundControl.current(key); setLayersOpen(false) }}>{label}</button>)}
        </div>}
      </div>}
      {!preview && <div className="online-map-tools" role="group" aria-label="Công cụ bản đồ">
        <MapTool icon="plus" label={zoom >= CONSULTATION_MAX_ZOOM ? 'Đã đạt mức phóng to tối đa.' : 'Phóng to'}
          disabled={zoom >= CONSULTATION_MAX_ZOOM} onClick={() => mapRef.current.zoomIn()} />
        <MapTool icon="minus" label="Thu nhỏ" onClick={() => mapRef.current.zoomOut()} />
        {!installationSnapshot && <MapTool icon="focus" label="Định vị trang trại"
          disabled={!hasFarmBoundary} onClick={focusFarm} />}
      {!readOnly && <>
        {!farmReadOnly && <MapTool
          icon="polygon"
          label={selected === 'farm' && farm.boundary ? 'Vẽ lại ranh giới trang trại' : 'Vẽ ranh giới trang trại'}
          disabled={Boolean(fieldBoundary || editing || drawingActive)}
          onClick={onDrawFarm ?? (() => { onSelect('farm'); start('farm') })} />}
        {farm.boundary && <MapTool icon="pencil" label="Vẽ ranh giới khu vực canh tác"
          disabled={Boolean(editing || fieldBoundary || drawingActive) || ((zones.length >= 100 || farmReadOnly && zones.length >= 1) && selected === 'farm')} onClick={onDrawZone} />}
        {chosenBoundary && onDeleteBoundary && !(farmReadOnly && selected === 'farm') && <MapTool icon="trash"
          label={selected === 'farm' ? 'Xóa ranh giới trang trại' : 'Xóa ranh giới khu vực'}
          disabled={drawingActive || Boolean(editing || fieldBoundary)} onClick={() => onDeleteBoundary(selected)} />}
      </>}
        {!readOnly && <MapTool
          icon="target"
          label={!farm.boundary
            ? 'Xác định vị trí hiện tại'
            : selected !== 'farm' && zones.find(zone => zone.key === selected)?.boundary
              ? 'Quay về khu vực đang chọn'
              : 'Quay về trang trại'}
          disabled={Boolean(drawingActive || editing)}
          onClick={() => {
            if (farm.boundary) {
              const chosenZone = selected !== 'farm' ? zones.find(zone => zone.key === selected)?.boundary : null
              fit(chosenZone ? selected : 'farm')
              return
            }
            if (allowGpsLocate) locateFarmPosition()
            else {
              setError('Chế độ trực tuyến không dùng GPS của AE để xác định trang trại.')
            }
          }} />}
        {!surveyModal && <MapTool icon={expanded ? 'close' : 'expand'} label={expanded ? 'Thu gọn bản đồ' : 'Mở rộng bản đồ'} pressed={expanded}
          onClick={() => setExpanded(!expanded)} />}
      </div>}
      {!preview && background === 'satellite' && zoom > SATELLITE_NATIVE_ZOOM &&
        <small className="online-map-zoom-note">Đã đạt độ chi tiết tối đa của ảnh vệ tinh.</small>}
    </div>
    {installationSnapshot && !surveyModal && <p>Ranh giới trang trại và các khu vực canh tác theo báo cáo khảo sát đã duyệt.</p>}
    {!readOnly && <output ref={previewArea} hidden />}
    {(editing || drawingActive || error || draftError) && <div className="online-map-footer">
      {editing && <div className="online-map-drawing">
        <strong>Đang chỉnh sửa ranh giới</strong>
        <div className="online-map-drawing-actions">
        <button type="button" className="app-ui-button" onClick={() => {
          const layer = layers.current.get(editing)
          layer.pm.disable()
          layer.setLatLngs(editingOriginal.current.coordinates[0].map(([lng, lat]) => [lat, lng]))
          setEditing(null); setError('')
        }}>Hủy chỉnh sửa</button>
        <button type="button" className="app-ui-button app-ui-button--primary" onClick={() => {
          const layer = layers.current.get(editing)
          if (!commit(editing, layer)) { layer.pm.disable(); layer.pm.enable({ allowSelfIntersection: false, snappable: false }); return }
          layer.pm.disable(); setEditing(null)
          showToast('success', editing === 'farm' ? 'Đã cập nhật ranh giới trang trại.' : 'Đã cập nhật ranh giới khu vực.')
        }}>Lưu ranh giới</button>
        </div>
        <small className="online-map-drawing-help">Kéo các đỉnh để chỉnh sửa ranh giới.</small>
      </div>}
      {drawingActive && <div className="online-map-drawing">
        <div className="online-map-drawing-status">
          <strong>{drawing.current === 'farm' ? 'Đang vẽ ranh giới trang trại' : 'Đang vẽ ranh giới khu vực'}</strong>
          <small>{vertices.length} điểm{candidate && ' · ' + (calculatePolygonArea(candidate) / 10000).toLocaleString('vi-VN', { maximumFractionDigits: 4 }) + ' ha'}</small>
        </div>
        <div className="online-map-drawing-actions">
        <button type="button" className="app-ui-button" disabled={!vertices.length}
            onClick={() => {
              const target = drawing.current
              // Geoman Free 2.20.4 exposes this via its own undo toolbar action.
              const tool = mapRef.current.pm.Draw.Polygon
              tool._removeLastVertex()
              if (!tool.enabled()) window.requestAnimationFrame(() => {
                if (container.current && drawing.current === target) start(target)
              })
            }} aria-label="Hoàn tác điểm cuối">Hoàn tác</button>
          <button type="button" className="app-ui-button" onClick={() => {
            drawing.current = null; mapRef.current.pm.disableDraw(); setDrawingActive(false); setError('')
            onDrawCancel?.()
          }}>Hủy vẽ</button>
          <button type="button" className="app-ui-button app-ui-button--primary" disabled={!candidate}
            onClick={() => mapRef.current.pm.finishDraw()}>Hoàn tất ranh giới</button>
        </div>
        <small className="online-map-drawing-help">{drawing.current === 'farm'
          ? 'Bấm lần lượt các góc bao quanh trang trại.'
          : 'Bấm các góc của khu vực canh tác bên trong ranh giới trang trại.'}</small>
      </div>}
      {error && <p role="alert" className="online-map-error">{error}</p>}
      {draftError && <p role="alert" className="online-map-error">{draftError}</p>}
    </div>}
    {readOnly && !preview && !surveyModal && <ul className="online-report-legend">{hasFarmBoundary && <li><span style={{ background: '#54d895' }} />Trang trại</li>}{zones.map(zone => <li key={zone.key}><span style={{ background: zoneColor(zone.key) }} />{zone.name || 'Khu vực'}</li>)}</ul>}
  </section>
}
