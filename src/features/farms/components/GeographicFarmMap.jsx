import { boundaryStyle, farmColor, sensorColor, statusRing, zoneColor } from '../../../shared/utils/mapColors.js'
import { addFarmRecenter } from '../../../shared/utils/farmRecenter'
import { surveyOutline } from '../../../shared/utils/surveyOutline'
import { useEffect, useRef } from 'react'
import L from 'leaflet'
import { addMapTiles } from '../../../shared/utils/mapTiles'
import 'leaflet/dist/leaflet.css'
import '../../../shared/styles/boundary-map.css'
import CurrentLocationControl from '../../../shared/components/CurrentLocationControl'
import { validateLatitude, validateLongitude } from '../../../shared/utils/geo'

export default function GeographicFarmMap({ farm, zones = [], nodes = [], nodeDetails = {}, mission, selectedZoneId, onSelect, acceptance = false, reference, placement, locationEditor, activePointId, pointFocusRequest, onPointSelect, livePointDetails, recenterToFarm = false, showZonePicker = true, lockToBounds = false }) {
  const container = useRef(null)
  const mapRef = useRef(null)
  const mapBoundsRef = useRef(null)
  const pointLayers = useRef(new Map())
  const zoneLayers = useRef(new Map())
  const nodeLayers = useRef(new Map())
  const selectedZoneRef = useRef(selectedZoneId)
  const nodeDetailsRef = useRef(nodeDetails)
  const onSelectRef = useRef(onSelect)
  selectedZoneRef.current = selectedZoneId
  nodeDetailsRef.current = nodeDetails
  onSelectRef.current = onSelect
  useEffect(() => {
    const mapOptions = placement
      ? { zoomSnap: 0.25, zoomAnimation: false }
      : lockToBounds
        ? { dragging: false, keyboard: false, scrollWheelZoom: false, doubleClickZoom: false, boxZoom: false }
        : undefined
    const map = L.map(container.current, mapOptions).setView([10.7777, 106.8053], 15)
    mapRef.current = map
    addMapTiles(map, { vietnamese: acceptance, unavailableMessage: placement ? 'Không tải được lớp nền.' : undefined })
    const group = L.featureGroup().addTo(map)
    const surveyOutlines = []
    const measured = placement?.highlightMeasured ? { className: 'installation-measured-outline' } : {}
    const zoneClass = id => placement?.highlightedZoneId == null ? ''
      : String(id) === String(placement.highlightedZoneId) ? ' installation-zone-selected' : ' installation-zone-context'
    if (placement?.highlightMeasured && reference) {
      // Even-odd fill shades only the area belonging to one of the two polygons.
      const difference = (actual, survey) => {
        if (!actual || !survey) return
        const rings = [actual, survey].map(shape => L.GeoJSON.coordsToLatLngs(shape.coordinates, 1))
        L.polygon(rings, { className: 'installation-difference', fillRule: 'evenodd', stroke: false,
          fillColor: '#ff922b', fillOpacity: 0.48, interactive: false, smoothFactor: 0 }).addTo(group)
      }
      difference(farm?.boundary, reference.boundary)
      const byId = new Map(reference.zones.map(zone => [zone.id, zone.boundary]))
      zones.forEach(zone => difference(zone.boundary, byId.get(zone.id)))
    }
    if (reference) {
      const outlines = placement
        ? surveyOutline
        : [{ color: '#616e78', weight: 2, dashArray: '7 6' }]
      const boundaries = [{ boundary: reference.boundary }, ...reference.zones]
      boundaries.filter(zone => zone.boundary).forEach(zone => {
        for (const [index, style] of outlines.entries()) {
          const selectable = Boolean(placement?.overview && zone.id != null && index === 1 && onSelectRef.current)
          const referenceStyle = placement?.highlightMeasured
            ? { className: 'installation-survey-outline' + (selectable ? ' installation-survey-zone' + zoneClass(zone.id) : ''), weight: index ? 4 : 6,
                color: index ? '#fff9e9' : '#47515c', opacity: index ? 0.93 : 0.78, dashArray: '11 13' }
            : {}
          const layer = L.geoJSON(zone.boundary, { style: { ...style, ...referenceStyle, fill: selectable,
            fillOpacity: 0, fillColor: selectable ? zoneColor(zone) : undefined }, interactive: selectable }).addTo(group)
          if (selectable) layer.on('click', () => onSelectRef.current?.(zone.id))
          surveyOutlines.push(layer)
        }
      })
    }
    const label = text => { const element = document.createElement('span'); element.textContent = text; return element }
    const marker = (record, color, radius = 6, ring = '#fff') => {
      if (validateLatitude(record.latitude) && validateLongitude(record.longitude))
        return L.circleMarker([Number(record.latitude), Number(record.longitude)], { radius, fillColor: color, color: ring, weight: 2, fillOpacity: 0.9 }).addTo(group).bindTooltip(label(record.name || record.deviceCode || 'Vị trí'))
    }
    if (farm?.boundary) L.geoJSON(farm.boundary, { style: { ...boundaryStyle(farmColor), fillOpacity: 0.04, ...measured } }).addTo(group)
    else if (farm) marker(farm, farmColor)
    const renderZoneStyle = zone => ({
      ...boundaryStyle(zoneColor(zone), zone.id === selectedZoneRef.current),
      fillOpacity: zone.id === selectedZoneRef.current ? 0.3 : 0.1,
    })
    zones.forEach(zone => {
      const layer = zone.boundary ? L.geoJSON(zone.boundary, { style: {
        ...renderZoneStyle(zone), ...measured,
        ...(placement?.overview && { className: measured.className + zoneClass(zone.id) }),
      } }).addTo(group).bindTooltip(label(zone.name)) : marker(zone, zoneColor(zone))
      if (layer) zoneLayers.current.set(zone.id, { layer, zone })
      if (layer && onSelectRef.current) layer.on('click', () => onSelectRef.current?.(zone.id))
    })
    if (placement) surveyOutlines.forEach(layer => layer.bringToFront())
    nodes.filter(node => zones.some(zone => zone.id === node.zoneId)).forEach(node => {
      const layer = marker(node, sensorColor(node), 9, statusRing(node))
      if (layer) {
        nodeLayers.current.set(node.id, { layer, node })
        const content = createNodePopup(node, nodeDetailsRef.current, acceptance)
        layer.bindPopup(content)
        layer.unbindTooltip()
        layer.bindTooltip(createNodePopup(node, nodeDetailsRef.current, acceptance), { sticky: true, direction: 'top', opacity: 1 })
      }
    })
    for (const point of placement?.points ?? []) {
      const color = point.actual ? sensorColor(point) : '#245b91'
      const pin = L.circleMarker([point.latitude, point.longitude], {
        bubblingMouseEvents: false,
        radius: point.actual ? 8 : 11, color: point.actual ? '#fff' : color, fillColor: color, fillOpacity: point.actual ? 1 : 0,
        weight: point.actual ? 2 : 3, dashArray: point.actual ? undefined : '4 3',
      }).addTo(group)
      const popup = document.createElement('div')
      const title = document.createElement('strong')
      title.textContent = point.name
      popup.append(title)
      for (const detail of point.details) {
        popup.append(document.createElement('br'), label(detail))
      }
      pin.bindPopup(popup, { autoPan: point.popupAutoPan ?? true })
      if (point.id != null) {
        pointLayers.current.set(point.id, pin)
        if (onPointSelect) pin.on('click', () => onPointSelect(point.id))
      }
      const element = pin.getElement()
      element?.setAttribute('tabindex', '0')
      element?.setAttribute('role', 'button')
      element?.setAttribute('aria-label', point.label)
      element?.addEventListener('keydown', event => {
        if (event.key === 'Enter' || event.key === ' ') {
          event.preventDefault()
          if (point.id != null) onPointSelect?.(point.id)
          pin.openPopup()
        }
      })
    }
    const targets = mission?.targets?.map(target => nodes.find(node => node.id === target.sensorNodeId)) ?? []
    // Do not bridge missing locations with an invented route segment.
    if (targets.length > 1 && targets.every(node => node && validateLatitude(node.latitude) && validateLongitude(node.longitude))) {
      const route = targets.map(node => [Number(node.latitude), Number(node.longitude)])
      L.polyline(route, { color: '#739686', dashArray: '6 6', weight: 2 }).addTo(group)
      const completed = route.slice(0, mission?.progress?.collectedTargets ?? 0)
      if (completed.length > 1) L.polyline(completed, { color: '#176346', weight: 3 }).addTo(group)
    }
    const bounds = placement?.focusBoundary ? L.geoJSON(placement.focusBoundary).getBounds() : group.getBounds()
    if (placement?.referenceFocus) bounds.extend(L.geoJSON(placement.referenceFocus).getBounds())
    mapBoundsRef.current = bounds.isValid() ? bounds : null
    if (recenterToFarm) {
      const farmOutline = reference?.boundary ?? farm?.boundary
      addFarmRecenter(map, farmOutline ? L.geoJSON(farmOutline).getBounds() : bounds)
    }
    let fitted = false
    function fitVisibleMap() {
      const size = map.getSize()
      if (fitted || !size.x || !size.y || !bounds.isValid()) return
      const fitPadding = placement && size.x < 480
        ? { paddingTopLeft: [25, 25], paddingBottomRight: [25, 88] }
        : { padding: [25, 25] }
      map.fitBounds(bounds, { ...fitPadding, maxZoom: 21 })
      fitted = true
    }
    fitVisibleMap()
    const observer = new ResizeObserver(() => {
      map.invalidateSize()
      fitVisibleMap()
    })
    observer.observe(container.current)
    return () => { observer.disconnect(); map.remove(); mapRef.current = null; mapBoundsRef.current = null; pointLayers.current.clear(); zoneLayers.current.clear(); nodeLayers.current.clear() }
  }, [farm, zones, nodes, mission, acceptance, reference, placement, onPointSelect, recenterToFarm])
  const hiddenPointId = locationEditor?.hiddenPointId
  useEffect(() => {
    const pin = pointLayers.current.get(hiddenPointId)
    const element = pin?.getElement()
    if (!element) return
    pin.closePopup()
    pin.closeTooltip()
    element.style.display = 'none'
    return () => { element.style.removeProperty('display') }
  }, [hiddenPointId, placement, farm, zones, nodes, mission, acceptance, reference, onPointSelect, recenterToFarm])
  // Fit once per GPS fix. Moving the draft marker must not reset the viewport.
  const fix = locationEditor?.gps
  useEffect(() => {
    const map = mapRef.current
    if (map && fix && mapBoundsRef.current) showZoneAndPoint(map, mapBoundsRef.current, fix)
  }, [fix, placement])
  useEffect(() => {
    const map = mapRef.current
    if (!map || !locationEditor) return
    const { preview, onPick, outside } = locationEditor
    let gpsControl
    if (locationEditor.locate || locationEditor.gps) {
      gpsControl = L.control({ position: 'topleft' })
      gpsControl.onAdd = () => {
        const button = L.DomUtil.create('button', 'farm-map-recenter-control leaflet-bar')
        button.type = 'button'
        button.textContent = 'GPS'
        button.title = preview ? 'Hiện ghim và khu vực' : 'Lấy vị trí GPS trên bản đồ'
        button.setAttribute('aria-label', button.title)
        L.DomEvent.disableClickPropagation(button)
        button.onclick = () => {
          if (preview && mapBoundsRef.current) showZoneAndPoint(map, mapBoundsRef.current, preview)
          else locationEditor.locate?.()
        }
        return button
      }
      gpsControl.addTo(map)
    }
    const pick = ({ latlng }) => onPick?.({ latitude: latlng.lat, longitude: latlng.lng })
    if (onPick) map.on('click', pick)
    let handle
    if (preview) {
      handle = L.marker([preview.latitude, preview.longitude], {
        draggable: !!onPick, autoPan: true, title: 'Vị trí đang chọn',
        icon: L.divIcon({ className: 'placement-handle' + (outside ? ' is-outside' : ''), iconSize: [24, 24] }),
      }).addTo(map)
      handle.on('dragend', () => {
        const latlng = handle.getLatLng()
        pick({ latlng })
        if (outside && mapBoundsRef.current) showZoneAndPoint(map, mapBoundsRef.current, latlng)
      })
    }
    return () => {
      map.off('click', pick)
      gpsControl?.remove()
      handle?.remove()
    }
  }, [locationEditor, farm, zones, nodes, mission, acceptance, reference, placement, onPointSelect, recenterToFarm])
  useEffect(() => {
    for (const { layer, zone } of zoneLayers.current.values()) {
      if (layer.setStyle) layer.setStyle({
        ...boundaryStyle(zoneColor(zone), zone.id === selectedZoneId),
        fillOpacity: zone.id === selectedZoneId ? 0.3 : 0.1,
      })
    }
  }, [selectedZoneId, acceptance])
  useEffect(() => {
    for (const { layer, node } of nodeLayers.current.values()) {
      const content = createNodePopup(node, nodeDetails, acceptance)
      layer.setPopupContent(content)
      if (layer.getTooltip()) layer.setTooltipContent(createNodePopup(node, nodeDetails, acceptance))
    }
  }, [nodeDetails, acceptance])
  useEffect(() => {
    for (const point of placement?.points ?? []) {
      const live = livePointDetails?.get(point.id)
      const pin = pointLayers.current.get(point.id)
      if (!live || !pin) continue
      const content = document.createElement('div')
      const title = document.createElement('strong')
      title.textContent = point.name
      content.append(title)
      for (const line of [...point.details, ...live]) {
        const detail = document.createElement('div')
        detail.textContent = line
        content.append(detail)
      }
      pin.setPopupContent(content)
      const tooltip = content.cloneNode(true)
      if (pin.getTooltip()) pin.setTooltipContent(tooltip)
      else pin.bindTooltip(tooltip)
    }
  }, [livePointDetails, placement, onPointSelect])
  useEffect(() => {
    if (activePointId != null) pointLayers.current.get(activePointId)?.openPopup()
  }, [activePointId, pointFocusRequest, placement])
  return <div className={placement ? 'installation-placement-map' : undefined}>
    {!acceptance && !recenterToFarm && <CurrentLocationControl mapRef={mapRef} />}
    <div className="boundary-map" ref={container} aria-label={placement ? 'Bản đồ đối chiếu vị trí lắp đặt' : acceptance ? 'Bản đồ vị trí thiết bị đã lắp đặt' : 'Bản đồ địa lý của nông trại'} />
    {!placement && !recenterToFarm && <p>{acceptance ? 'Chọn một điểm để xem tên thiết bị và số sê-ri.' : 'Vị trí đã ghi nhận. Nông trại hoặc khu vực chưa có ranh giới sẽ hiển thị theo tọa độ tâm nếu có.'}</p>}
    {showZonePicker && onSelect && <><p className="boundary-actions__hint">Chọn Zone để lọc thông tin, thiết bị và số đo.</p><div className="boundary-actions" aria-label="Chọn Zone để xem chi tiết">{zones.map(zone =>
      <button type="button" className="app-ui-button" key={zone.id} aria-pressed={zone.id === selectedZoneId} title={`Xem thiết bị và dữ liệu cảm biến tại ${zone.name}`} onClick={() => onSelect(zone.id)}>{zone.name} · {nodes.filter(node => node.zoneId === zone.id).length} thiết bị</button>)}</div></>}
  </div>
}

function showZoneAndPoint(map, bounds, point) {
  const visible = L.latLngBounds(bounds.getSouthWest(), bounds.getNorthEast())
  visible.extend([point.latitude ?? point.lat, point.longitude ?? point.lng])
  map.fitBounds(visible, { paddingTopLeft: [60, 62], paddingBottomRight: [44, 48], maxZoom: 21, animate: false })
}

function createNodePopup(node, nodeDetails, acceptance) {
  const popup = document.createElement('div')
  const title = document.createElement('strong')
  title.textContent = `${node.name || node.deviceCode} · ${node.isActive ? node.status : 'Đã tắt'}`
  popup.append(title)
  if (acceptance) {
    const serial = document.createElement('div')
    serial.textContent = `Số sê-ri ${node.serial}`
    popup.append(serial)
  }
  for (const reading of nodeDetails[node.id] ?? []) {
    const line = document.createElement('div')
    line.textContent = `${reading.type.name}: ${reading.value} ${reading.type.unit} · ${new Date(reading.measuredAt).toLocaleString('vi-VN')}`
    popup.append(line)
  }
  if (!acceptance && !(nodeDetails[node.id]?.length)) {
    const line = document.createElement('div')
    line.textContent = 'Chưa có số đo trong 12 giờ gần đây.'
    popup.append(line)
  }
  return popup
}
