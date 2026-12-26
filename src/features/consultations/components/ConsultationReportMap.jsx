import { useEffect, useImperativeHandle, useRef, useState } from 'react'
import L from 'leaflet'
import '@geoman-io/leaflet-geoman-free'
import 'leaflet/dist/leaflet.css'
import '@geoman-io/leaflet-geoman-free/dist/leaflet-geoman.css'
import { addMapTiles } from '../../../shared/utils/mapTiles'
import { CONSULTATION_MAX_ZOOM, SATELLITE_NATIVE_ZOOM } from '../utils/consultationSatelliteLayer'
import { calculatePolygonArea, normalizePolygonGeoJson, validateLatitude, validateLongitude } from '../../../shared/utils/geo'
import Icon from '../../../shared/components/Icon'
import { showToast } from '../../../shared/utils/toast'
import { farmColor, zoneColor } from '../utils/zoneColor.js'
import { useMapAddressSearch } from '../hooks/useMapAddressSearch'
import { useSurveyBoundaryLayers } from '../hooks/useSurveyBoundaryLayers'
import { useSurveyDeviceMarkers } from '../hooks/useSurveyDeviceMarkers'
import MapTool from './MapTool'
import MapAddressSearch from './MapAddressSearch'
import CurrentLocationControl from '../../../shared/components/CurrentLocationControl'

export { zoneColor } from '../utils/zoneColor.js'

export default function ConsultationReportMap({ farm, zones, selected, onSelect, onBoundary, onDeleteBoundary, readOnly = false, drawTarget, onDrawStart, onDrawCancel, onDrawZone, onModeChange, onZoneDetails, preview = false, draftHandle, resumeDraft, onResumeDraft, savingDraft, draftError, summary = false, fieldBoundary, fieldPosition,
  testGpsEnabled = false, testGpsAccuracy = 5, onTestPosition, onFarmPosition, onFieldPointDrag, onPendingPointDrag,
  allowGpsLocate = false, directBoundary, editingBoundary, onDrawFarm, installationSnapshot = false, farmReadOnly = false, referenceZones, devicePoints, onPlaceDevice, surveyModal = false }) {
  const container = useRef(null)
  const mapRef = useRef(null)
  const zooming = useRef(false)
  const focusRequested = useRef(false)
  const layers = useRef(new Map())
  const snapshotFramed = useRef(false)
  const latest = useRef(null)
  const drawing = useRef(null)
  const workingLayerRef = useRef(null)
  const initialDraft = useRef(resumeDraft)
  const editingOriginal = useRef(null)
  const locationMarker = useRef(null)
  const gpsRequest = useRef(0)
  const [locating, setLocating] = useState(false)
  const [gpsNotice, setGpsNotice] = useState('')
  const confirmedMarkers = useRef(new Map())
  const pendingMarker = useRef(null)
  const confirmedPolyline = useRef(null)
  const pendingPolyline = useRef(null)
  const draggingMarker = useRef(false)
  const previewArea = useRef(null)
  const backgroundControl = useRef(null)
  const [error, setError] = useState('')
  const [drawingActive, setDrawingActive] = useState(false)
  const [vertices, setVertices] = useState([])
  const [layersOpen, setLayersOpen] = useState(false)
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
      gpsRequest.current += 1
      map.remove()
    }
  }, [])

  const addressSearch = useMapAddressSearch(readOnly, locate)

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

  useSurveyBoundaryLayers({ mapRef, layers, latest, drawing, farm, zones, selected, summary, collectingTarget,
    farmReadOnly, referenceZones, surveyModal, preview, installationSnapshot })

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
      confirmedPolyline.current = L.polyline([], { className: 'boundary-point-preview', weight: 4,
        interactive: false, pmIgnore: true }).addTo(map)
    confirmedPolyline.current.setStyle({ color: target === 'farm' ? farmColor : zoneColor(zones.find(zone => zone.key === target) ?? target) })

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
  }, [activeBoundary, pointPreviewMode, zones])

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

  useSurveyDeviceMarkers(mapRef, devicePoints, onPlaceDevice)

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
      const color = key === 'farm' ? farmColor : zoneColor(zones.find(zone => zone.key === key) ?? key)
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
    addressSearch.closeSearch()
    setGpsNotice('')
    if (!globalThis.isSecureContext) {
      setGpsNotice('Định vị yêu cầu HTTPS hoặc localhost. Trên điện thoại, hãy mở trang bằng HTTPS.')
      return
    }
    if (!navigator.geolocation) { setGpsNotice('Trình duyệt không hỗ trợ định vị.'); return }
    const id = ++gpsRequest.current
    setLocating(true)
    const fail = failure => {
      if (id !== gpsRequest.current) return
      setLocating(false)
      setGpsNotice(failure?.code === 1
        ? 'Quyền vị trí bị từ chối. Hãy cho phép trang web truy cập vị trí và bật định vị trên thiết bị.'
        : failure?.code === 3 ? 'Định vị quá thời gian. Kiểm tra tín hiệu GPS và thử lại.'
          : 'Không xác định được vị trí. Kiểm tra dịch vụ vị trí và kết nối mạng trên thiết bị.')
    }
    try {
      navigator.geolocation.getCurrentPosition(({ coords, timestamp }) => {
        if (id !== gpsRequest.current) return
        const { latitude, longitude, accuracy } = coords
        if (![latitude, longitude, accuracy, timestamp].every(Number.isFinite) || accuracy < 0 ||
            !validateLatitude(latitude) || !validateLongitude(longitude) || !Number.isFinite(new Date(timestamp).getTime())) {
          fail()
          return
        }
        // Only an on-site survey without an existing boundary may record the farm position.
        if (allowGpsLocate && !farmReadOnly && !latest.current.farm.boundary && !farm.boundary) {
          onFarmPosition?.({ longitude, latitude, accuracy, collectedAt: new Date(timestamp).toISOString(), source: 'GPS' })
          locate(latitude, longitude)
        } else {
          showLocation(latitude, longitude)
        }
        setGpsNotice('Vị trí của bạn: ' + latitude.toFixed(6) + ', ' + longitude.toFixed(6) +
          ' · Độ chính xác khoảng ' + Math.round(accuracy) + ' m.' +
          (allowGpsLocate ? '' : ' Chế độ trực tuyến không dùng GPS của AE để xác định trang trại.'))
      }, fail, { enableHighAccuracy: true, timeout: 30000, maximumAge: 0 })
    } catch { fail() }
  }

  function showLocation(lat, lng, extent) {
    gpsRequest.current += 1
    setLocating(false)
    setGpsNotice('')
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
      {!readOnly && <MapAddressSearch state={addressSearch} showLocation={showLocation} />}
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
        {!readOnly && <MapTool icon="target" label={locating ? 'Đang xác định vị trí…' : 'Xác định vị trí hiện tại'}
          disabled={Boolean(locating || drawingActive || editing)} onClick={locateFarmPosition} />}
        {!readOnly && farm.boundary && <MapTool icon="focus"
          label={selected !== 'farm' && chosenBoundary ? 'Quay về khu vực đang chọn' : 'Quay về trang trại'}
          disabled={Boolean(drawingActive || editing)}
          onClick={() => fit(chosenBoundary ? selected : 'farm')} />}
        {!surveyModal && <MapTool icon={expanded ? 'close' : 'expand'} label={expanded ? 'Thu gọn bản đồ' : 'Mở rộng bản đồ'} pressed={expanded}
          onClick={() => setExpanded(!expanded)} />}
      </div>}
      {!preview && background === 'satellite' && zoom > SATELLITE_NATIVE_ZOOM &&
        <small className="online-map-zoom-note">Đã đạt độ chi tiết tối đa của ảnh vệ tinh.</small>}
    </div>
    {installationSnapshot && !surveyModal && <p>Ranh giới trang trại và các khu vực canh tác theo báo cáo khảo sát đã duyệt.</p>}
    {!readOnly && (locating || gpsNotice) && <p role="status">{locating ? 'Đang xác định vị trí…' : gpsNotice}</p>}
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
    {readOnly && !preview && !surveyModal && <ul className="online-report-legend">{hasFarmBoundary && <li><span style={{ background: farmColor }} />Trang trại</li>}{zones.map(zone => <li key={zone.key}><span style={{ background: zoneColor(zone) }} />{zone.name || 'Khu vực'}</li>)}</ul>}
  </section>
}
