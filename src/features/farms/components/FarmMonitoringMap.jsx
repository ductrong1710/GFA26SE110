import { useEffect, useRef } from 'react'
import L from 'leaflet'
import { addMapTiles } from '../../../shared/utils/mapTiles'
import 'leaflet/dist/leaflet.css'
import '../../../shared/styles/boundary-map.css'
import { validateLatitude, validateLongitude } from '../../../shared/utils/geo'

const COLORS = ['#16823b', '#1878bd', '#9652a4', '#a45a1e', '#b8435a']
const MAP_MAX_ZOOM = 21

export default function FarmMonitoringMap({ farm, zones = [], nodes = [], nodeDetails = {}, selectedZoneId, onSelect, onSelectNode,
  activeNodeId, focusZoneRequest = 0, recenterToFarm = true, noFallback = true }) {
  const container = useRef(null)
  const mapRef = useRef(null)
  const farmBounds = useRef(null)
  const boundsSource = useRef(null)
  const pendingInitialFit = useRef(false)
  const geometryLayer = useRef(null)
  const nodeLayer = useRef(null)
  const zoneLayers = useRef(new Map())
  const nodeLayers = useRef(new Map())
  const selectedRef = useRef(selectedZoneId)
  const callbacks = useRef({ onSelect, onSelectNode })
  const previousFocusRequest = useRef(focusZoneRequest)
  selectedRef.current = selectedZoneId
  callbacks.current = { onSelect, onSelectNode }

  useEffect(() => {
    if (!container.current) return undefined
    const hasCenter = validPosition(farm?.latitude, farm?.longitude)
    const center = hasCenter
      ? [Number(farm.latitude), Number(farm.longitude)] : [0, 0]
    const map = L.map(container.current, {
      zoomSnap: 0.25, minZoom: 2, maxZoom: MAP_MAX_ZOOM, zoomAnimation: false,
      wheelDebounceTime: 60,
    }).setView(center, hasCenter ? 15 : 2)
    mapRef.current = map
    addMapTiles(map)
    nodeLayer.current = L.layerGroup().addTo(map)
    geometryLayer.current = L.featureGroup().addTo(map)

    const recenter = L.control({ position: 'topleft' })
    recenter.onAdd = () => {
      const button = L.DomUtil.create('button', 'farm-map-recenter-control leaflet-bar')
      button.type = 'button'
      button.setAttribute('aria-label', 'Đưa bản đồ về ranh giới nông trại')
      button.title = 'Đưa bản đồ về ranh giới nông trại'
      button.innerHTML = '<svg viewBox="0 0 24 24" aria-hidden="true" focusable="false"><circle cx="12" cy="12" r="7.25"/><circle cx="12" cy="12" r="2.3"/><path d="M12 1.75v3.1M12 19.15v3.1M1.75 12h3.1m14.3 0h3.1"/></svg>'
      L.DomEvent.disableClickPropagation(button)
      L.DomEvent.on(button, 'click', event => {
        L.DomEvent.stop(event)
        if (farmBounds.current?.isValid()) fitBoundsToMap(map, farmBounds.current)
      })
      return button
    }
    if (recenterToFarm) recenter.addTo(map)
    const observer = new ResizeObserver(() => {
      map.invalidateSize({ pan: false })
      if (pendingInitialFit.current && farmBounds.current?.isValid()) {
        pendingInitialFit.current = !fitBoundsToMap(map, farmBounds.current)
      }
    })
    observer.observe(container.current)
    return () => {
      observer.disconnect()
      map.remove()
      mapRef.current = null
      geometryLayer.current = null
      nodeLayer.current = null
      farmBounds.current = null
      boundsSource.current = null
      pendingInitialFit.current = false
      zoneLayers.current.clear()
      nodeLayers.current.clear()
    }
  }, [farm?.id, farm?.latitude, farm?.longitude, recenterToFarm])

  useEffect(() => {
    const map = mapRef.current
    const layer = geometryLayer.current
    if (!map || !layer) return
    layer.clearLayers()
    zoneLayers.current.clear()
    const farmPolygon = validPolygon(farm?.boundary)
      ? L.geoJSON(farm.boundary, { style: { color: farm.boundaryReference ? '#e5eee8' : '#f7fff8', weight: 4, opacity: 0.98, fillOpacity: 0.015, dashArray: farm.boundaryReference ? '8 6' : undefined } }).addTo(layer)
      : null
    zones.forEach((zone, index) => {
      if (!validPolygon(zone.boundary)) return
      const polygon = L.geoJSON(zone.boundary, {
        style: zoneStyle(zone.id, index, selectedRef.current),
        onEachFeature: (_feature, item) => item.on('click', () => callbacks.current.onSelect?.(zone.id)),
      }).addTo(layer)
      polygon.bindTooltip(zone.name, { permanent: true, interactive: false, className: 'farm-zone-map-label', direction: 'center', opacity: 1 })
      zoneLayers.current.set(zone.id, { polygon, index })
    })
    const bounds = farmPolygon?.getBounds()
    farmBounds.current = bounds?.isValid() ? bounds : zoneBounds(zones)
    boundsSource.current = bounds?.isValid() ? 'farm' : farmBounds.current?.isValid() ? 'zones' : null
    const recenterButton = container.current?.querySelector('.farm-map-recenter-control')
    if (recenterButton && boundsSource.current === 'zones') {
      recenterButton.setAttribute('aria-label', 'Đưa bản đồ về ranh giới các Zone')
      recenterButton.title = 'Đưa bản đồ về ranh giới các Zone'
    } else if (recenterButton) {
      recenterButton.setAttribute('aria-label', 'Đưa bản đồ về ranh giới nông trại')
      recenterButton.title = 'Đưa bản đồ về ranh giới nông trại'
    }
    if (farmBounds.current?.isValid()) pendingInitialFit.current = !fitBoundsToMap(map, farmBounds.current)
    else if (!noFallback && validPosition(farm?.latitude, farm?.longitude)) map.setView([Number(farm.latitude), Number(farm.longitude)], 16, { animate: false })
  }, [farm?.id, farm?.boundary, zones, noFallback])

  useEffect(() => {
    const map = mapRef.current
    if (!map) return
    for (const [zoneId, { polygon, index }] of zoneLayers.current) {
      polygon.setStyle(zoneStyle(zoneId, index, selectedZoneId))
    }
  }, [selectedZoneId])

  useEffect(() => {
    if (focusZoneRequest === previousFocusRequest.current) return
    previousFocusRequest.current = focusZoneRequest
    const map = mapRef.current
    if (!map) return
    if (selectedZoneId == null) return
    const selected = zones.find(zone => zone.id === selectedZoneId)
    if (validPolygon(selected?.boundary)) {
      const bounds = L.geoJSON(selected.boundary).getBounds()
      if (bounds.isValid()) fitBoundsToMap(map, bounds, { animate: true, duration: 0.35 })
    }
  }, [focusZoneRequest, selectedZoneId, zones])

  useEffect(() => {
    const group = nodeLayer.current
    if (!group) return
    const currentIds = new Set(nodes.map(node => node.id))
    for (const [id, entry] of nodeLayers.current) {
      if (!currentIds.has(id)) { group.removeLayer(entry.marker); nodeLayers.current.delete(id) }
    }
    nodes.forEach(node => {
      if (!validPosition(node.latitude, node.longitude)) {
        const old = nodeLayers.current.get(node.id)
        if (old) { group.removeLayer(old.marker); nodeLayers.current.delete(node.id) }
        return
      }
      let entry = nodeLayers.current.get(node.id)
      if (!entry) {
        const marker = L.circleMarker([Number(node.latitude), Number(node.longitude)], markerStyle(node, node.zoneId === selectedZoneId, node.id === activeNodeId)).addTo(group)
        entry = { marker, node }
        nodeLayers.current.set(node.id, entry)
        marker.on('click', () => {
          callbacks.current.onSelect?.(node.zoneId)
          callbacks.current.onSelectNode?.(node.id)
          marker.openPopup()
        })
      }
      entry.node = node
      const details = nodeDetails[node.id] ?? []
      const content = createSensorCard(node, zones.find(zone => zone.id === node.zoneId)?.name, details)
      entry.marker.setStyle(markerStyle(node, node.zoneId === selectedZoneId, node.id === activeNodeId))
      entry.marker.setLatLng([Number(node.latitude), Number(node.longitude)])
      entry.marker.unbindTooltip()
      entry.marker.bindTooltip(content.cloneNode(true), { className: 'farm-sensor-tooltip', direction: 'top', opacity: 1, sticky: false })
      if (entry.marker.getPopup()) entry.marker.setPopupContent(content.cloneNode(true))
      else entry.marker.bindPopup(content.cloneNode(true), { className: 'farm-sensor-popup', maxWidth: 340, minWidth: 260, autoPan: true })
    })
  }, [nodes, nodeDetails, zones, selectedZoneId, activeNodeId])

  useEffect(() => {
    if (activeNodeId == null) return
    const entry = nodeLayers.current.get(activeNodeId)
    if (!entry || !mapRef.current) return
    const location = entry.marker.getLatLng()
    if (!mapRef.current.getBounds().pad(-0.08).contains(location)) mapRef.current.panTo(location, { animate: false })
    entry.marker.openPopup()
  }, [activeNodeId])

  const hasGeometry = validPolygon(farm?.boundary) || zones.some(zone => validPolygon(zone.boundary))
  return <div className="farm-monitoring-map__canvas">
    <div className="boundary-map farm-monitoring-map__leaflet" ref={container} aria-label="Bản đồ ranh giới Farm, Zone và vị trí thiết bị" />
    {!hasGeometry && <div className="farm-monitoring-map__empty" role="status"><strong>Chưa có ranh giới bản đồ</strong><span>Bản đồ sẽ hiển thị sau khi hình học thực tế được Admin duyệt.</span></div>}
    {!validPolygon(farm?.boundary) && zones.some(zone => validPolygon(zone.boundary)) && <p className="farm-monitoring-map__source">Chưa có ranh giới Farm hợp lệ; khung bản đồ đang căn theo ranh giới Zone.</p>}
    <div className="farm-monitoring-map__legend" aria-label="Chú giải bản đồ">
      <span><i className="farm-map-legend__farm" />Ranh giới Farm</span>
      <span><i className="farm-map-legend__selected" />Zone đang chọn</span>
      <span><i className="farm-map-legend__other" />Zone khác</span>
      <span><i className="farm-map-legend__sensor" />Thiết bị cảm biến</span>
    </div>
  </div>
}

function fitBoundsToMap(map, bounds, animation = {}) {
  if (!bounds?.isValid()) return false
  const size = map.getSize()
  if (!size.x || !size.y) return false
  const padding = [Math.max(16, Math.round(size.x * 0.05)), Math.max(16, Math.round(size.y * 0.05))]
  map.fitBounds(bounds, { padding, maxZoom: MAP_MAX_ZOOM, animate: false, ...animation })
  return true
}

function validPosition(latitude, longitude) {
  return validateLatitude(latitude) && validateLongitude(longitude)
}

function validPolygon(value) {
  return value?.type === 'Polygon' && Array.isArray(value.coordinates?.[0]) && value.coordinates[0].length >= 4 &&
    value.coordinates[0].every(point => Array.isArray(point) && point.length === 2 && point.every(Number.isFinite))
}

function zoneBounds(zones) {
  const group = L.featureGroup(zones.filter(zone => validPolygon(zone.boundary)).map(zone => L.geoJSON(zone.boundary)))
  const bounds = group.getBounds()
  return bounds.isValid() ? bounds : null
}

function zoneStyle(zoneId, index, selectedZoneId) {
  const selected = zoneId === selectedZoneId
  const color = selected ? '#12a33a' : COLORS[index % COLORS.length]
  return { color, weight: selected ? 4 : 2.5, opacity: selected ? 1 : 0.85, fillColor: color, fillOpacity: selected ? 0.19 : 0.1 }
}

function markerStyle(node, selected, active) {
  const color = !node.isActive ? '#68756f' : node.status === 'ONLINE' ? '#16823b' : '#bf3b32'
  return { radius: active ? 11 : selected ? 9 : 8, color: '#fff', weight: active ? 3 : 2, fillColor: color, fillOpacity: 1 }
}

function createSensorCard(node, zoneName, readings) {
  const card = document.createElement('div')
  card.className = 'farm-map-sensor-card'
  const heading = document.createElement('div')
  heading.className = 'farm-map-sensor-card__heading'
  const name = document.createElement('strong')
  name.textContent = node.name || node.deviceCode || 'Thiết bị cảm biến'
  const status = document.createElement('span')
  const online = Boolean(node.isActive && node.status === 'ONLINE')
  status.className = online ? 'is-online' : 'is-offline'
  status.textContent = !node.isActive ? 'Đã tắt' : online ? 'Trực tuyến' : node.status === 'OFFLINE' ? 'Mất kết nối' : 'Chưa xác định'
  heading.append(name, status)
  const subtitle = document.createElement('small')
  subtitle.textContent = [zoneName, node.deviceCode].filter(Boolean).join(' · ')
  card.append(heading, subtitle)
  const metrics = document.createElement('div')
  metrics.className = 'farm-map-sensor-card__metrics'
  readings.forEach(reading => {
    const item = document.createElement('div')
    item.className = 'farm-map-sensor-card__metric'
    const label = document.createElement('span')
    label.textContent = reading.type?.name || reading.channel?.name || 'Số đo'
    const value = document.createElement('strong')
    value.textContent = reading.value == null ? 'Chưa có số đo' : `${Number(reading.value).toLocaleString('vi-VN', { maximumFractionDigits: reading.type?.precision ?? 1 })}${reading.type?.unit ? ` ${reading.type.unit}` : ''}`
    item.append(label, value)
    metrics.append(item)
  })
  if (readings.length) card.append(metrics)
  else {
    const empty = document.createElement('p')
    empty.className = 'farm-map-sensor-card__empty'
    empty.textContent = 'Chưa có số đo trong 12 giờ gần đây.'
    card.append(empty)
  }
  const timestamp = readings.reduce((latest, reading) => !latest || reading.measuredAt > latest ? reading.measuredAt : latest, null)
  if (timestamp) {
    const updated = document.createElement('small')
    updated.className = 'farm-map-sensor-card__updated'
    updated.textContent = `Cập nhật: ${new Date(timestamp).toLocaleString('vi-VN')}`
    card.append(updated)
  }
  return card
}
