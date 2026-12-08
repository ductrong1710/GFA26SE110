import { useEffect, useRef } from 'react'
import L from 'leaflet'
import { addMapTiles } from './mapTiles'
import 'leaflet/dist/leaflet.css'
import '../../styles/boundary-map.css'
import CurrentLocationControl from './CurrentLocationControl'
import { validateLatitude, validateLongitude } from '../../utils/geo'

export default function GeographicFarmMap({ farm, zones = [], nodes = [], nodeDetails = {}, mission, selectedZoneId, onSelect, acceptance = false, reference, placement, activePointId, onPointSelect, livePointDetails, recenterToFarm = false }) {
  const container = useRef(null)
  const mapRef = useRef(null)
  const mapBoundsRef = useRef(null)
  const pointLayers = useRef(new Map())
  useEffect(() => {
    const map = L.map(container.current, placement ? { zoomSnap: 0.25, zoomAnimation: false } : undefined).setView([10.7777, 106.8053], 15)
    mapRef.current = map
    addMapTiles(map, { vietnamese: acceptance, unavailableMessage: placement ? 'Không tải được lớp nền.' : undefined })
    const group = L.featureGroup().addTo(map)
    const surveyOutlines = []
    const zoneColors = ['#176346', '#246cb1', '#8744a5', '#9d591a', '#a43456']
    if (reference) {
      const outline = { color: '#616e78', dashArray: '7 6', fillOpacity: 0, weight: 2 }
      const boundaries = [reference.boundary, ...reference.zones.map(zone => zone.boundary)]
      boundaries.filter(Boolean).forEach(boundary =>
        surveyOutlines.push(L.geoJSON(boundary, { style: outline, interactive: false }).addTo(group)))
    }
    const label = text => { const element = document.createElement('span'); element.textContent = text; return element }
    const marker = (record, color) => {
      if (validateLatitude(record.latitude) && validateLongitude(record.longitude))
        return L.circleMarker([Number(record.latitude), Number(record.longitude)], { radius: 6, color, fillOpacity: 0.8 }).addTo(group).bindTooltip(label(record.name || record.deviceCode || 'Location'))
    }
    if (farm?.boundary) L.geoJSON(farm.boundary, { style: { color: '#50645c', fillOpacity: 0.04 } }).addTo(group)
    else if (farm) marker(farm, '#50645c')
    zones.forEach((zone, index) => {
      const layer = zone.boundary ? L.geoJSON(zone.boundary, { style: {
        color: acceptance ? zoneColors[index % zoneColors.length] : '#176346', weight: zone.id === selectedZoneId ? 4 : 2,
        fillOpacity: zone.id === selectedZoneId ? 0.3 : 0.1,
      } }).addTo(group).bindTooltip(label(zone.name)) : marker(zone, '#176346')
      if (layer && onSelect) layer.on('click', () => onSelect(zone.id))
    })
    if (placement) surveyOutlines.forEach(layer => layer.bringToFront())
    nodes.filter(node => zones.some(zone => zone.id === node.zoneId)).forEach(node => {
      const layer = marker(node, acceptance ? '#176346' : !node.isActive ? '#718078' : node.status === 'ONLINE' ? '#176346' : '#b42318')
      if (layer) {
        const popup = document.createElement('div')
        const title = document.createElement('strong')
        title.textContent = `${node.name || node.deviceCode} · ${node.isActive ? node.status : 'Đã tắt'}`
        popup.append(title)
        if (acceptance) popup.append(document.createElement('br'), label('Số sê-ri ' + node.serial))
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
        layer.bindPopup(popup)
      }
    })
    for (const point of placement?.points ?? []) {
      const color = point.actual ? '#176346' : '#245b91'
      const pin = L.circleMarker([point.latitude, point.longitude], {
        radius: point.actual ? 6 : 11, color, fillColor: color, fillOpacity: point.actual ? 1 : 0,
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
    mapBoundsRef.current = bounds.isValid() ? bounds : null
    let fitted = false
    function fitVisibleMap() {
      const size = map.getSize()
      if (fitted || !size.x || !size.y || !bounds.isValid()) return
      const fitPadding = placement && size.x < 480
        ? { paddingTopLeft: [25, 25], paddingBottomRight: [25, 88] }
        : { padding: [25, 25] }
      map.fitBounds(bounds, { ...fitPadding, maxZoom: 18 })
      fitted = true
    }
    fitVisibleMap()
    const observer = new ResizeObserver(() => {
      map.invalidateSize()
      fitVisibleMap()
    })
    observer.observe(container.current)
    return () => { observer.disconnect(); map.remove(); mapRef.current = null; mapBoundsRef.current = null; pointLayers.current.clear() }
  }, [farm, zones, nodes, nodeDetails, mission, selectedZoneId, onSelect, acceptance, reference, placement, onPointSelect])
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
  }, [activePointId, placement])
  return <div className={placement ? 'installation-placement-map' : undefined}>
    {!acceptance && (recenterToFarm ? <div className="farm-map-home-control"><button type="button" className="app-ui-button" onClick={() => {
      const map = mapRef.current, bounds = mapBoundsRef.current
      if (map && bounds?.isValid()) map.fitBounds(bounds, { padding: [28, 28], maxZoom: 18 })
    }}>Về nông trại</button></div> : <CurrentLocationControl mapRef={mapRef} />)}
    <div className="boundary-map" ref={container} aria-label={placement ? 'Bản đồ đối chiếu vị trí lắp đặt' : acceptance ? 'Bản đồ vị trí thiết bị đã lắp đặt' : 'Bản đồ địa lý của nông trại'} />
    {!placement && <p>{acceptance ? 'Chọn một điểm để xem tên thiết bị và số sê-ri.' : 'Vị trí đã ghi nhận. Nông trại hoặc khu vực chưa có ranh giới sẽ hiển thị theo tọa độ tâm nếu có.'}</p>}
    {onSelect && <><p className="boundary-actions__hint">Chọn Zone trên bản đồ hoặc nút bên dưới để xem thiết bị và dữ liệu của Zone đó.</p><div className="boundary-actions" aria-label="Chọn Zone để xem chi tiết">{zones.map(zone =>
      <button type="button" className="app-ui-button" key={zone.id} aria-pressed={zone.id === selectedZoneId} title={`Chọn ${zone.name} để xem thiết bị và dữ liệu cảm biến`} onClick={() => onSelect(zone.id)}>{zone.name}</button>)}</div></>}
  </div>
}
