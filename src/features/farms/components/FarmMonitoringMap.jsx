import { boundaryStyle, farmColor, sensorColor, sensorType, statusRing, zoneColor } from '../../../shared/utils/mapColors.js'
import { useEffect, useRef } from 'react'
import L from 'leaflet'
import { addMapTiles } from '../../../shared/utils/mapTiles'
import 'leaflet/dist/leaflet.css'
import '../../../shared/styles/boundary-map.css'
import { hasPosition } from '../utils/sensorPositions'

const MAP_MAX_ZOOM = 21

export default function FarmMonitoringMap({ farm, zones = [], nodes = [], nodeDetails = {}, selectedZoneId, onSelect, onSelectNode,
  activeNodeId, pointFocusRequest, focusZoneRequest = 0, recenterToFarm = true, noFallback = true }) {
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
  const { latitude, longitude, boundary, boundaryReference } = farm ?? {}
  useEffect(() => {
    selectedRef.current = selectedZoneId
    callbacks.current = { onSelect, onSelectNode }
  }, [selectedZoneId, onSelect, onSelectNode])

  useEffect(() => {
    if (!container.current) return undefined
    const hasCenter = hasPosition({ latitude, longitude })
    const center = hasCenter
      ? [Number(latitude), Number(longitude)] : [0, 0]
    const map = L.map(container.current, {
      zoomSnap: 0.25, minZoom: 2, maxZoom: MAP_MAX_ZOOM, zoomAnimation: false,
      wheelDebounceTime: 60,
    }).setView(center, hasCenter ? 15 : 2)
    mapRef.current = map
    addMapTiles(map)
    map.createPane('zoneLabels').style.zIndex = '510'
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
    const zoneIndex = zoneLayers.current
    const nodeIndex = nodeLayers.current
    return () => {
      observer.disconnect()
      map.remove()
      mapRef.current = null
      geometryLayer.current = null
      nodeLayer.current = null
      farmBounds.current = null
      boundsSource.current = null
      pendingInitialFit.current = false
      zoneIndex.clear()
      nodeIndex.clear()
    }
  }, [farm?.id, latitude, longitude, recenterToFarm])

  useEffect(() => {
    const map = mapRef.current
    const layer = geometryLayer.current
    if (!map || !layer) return
    layer.clearLayers()
    zoneLayers.current.clear()
    const farmPolygon = validPolygon(boundary)
      ? L.geoJSON(boundary, { style: { ...boundaryStyle(farmColor), opacity: 0.98, fillOpacity: 0.015, dashArray: boundaryReference ? '8 6' : undefined } }).addTo(layer)
      : null
    zones.forEach(zone => {
      if (!validPolygon(zone.boundary)) return
      const polygon = L.geoJSON(zone.boundary, {
        style: boundaryStyle(zoneColor(zone), zone.id === selectedRef.current),
        onEachFeature: (_feature, item) => item.on('click', () => callbacks.current.onSelect?.(zone.id)),
      }).addTo(layer)
      const label = document.createElement('span')
      label.textContent = zone.name
      polygon.bindTooltip(label, { pane: 'zoneLabels', permanent: true, interactive: false, className: 'farm-zone-map-label', direction: 'top', offset: [0, -26], opacity: 1 })
      zoneLayers.current.set(zone.id, { polygon, zone })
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
    else if (!noFallback && hasPosition({ latitude, longitude })) map.setView([Number(latitude), Number(longitude)], 16, { animate: false })
  }, [farm?.id, latitude, longitude, boundary, boundaryReference, zones, noFallback, recenterToFarm])

  useEffect(() => {
    const map = mapRef.current
    if (!map) return
    for (const [zoneId, { polygon, zone }] of zoneLayers.current) {
      polygon.setStyle(boundaryStyle(zoneColor(zone), zoneId === selectedZoneId))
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
    if (!farmBounds.current && nodes.some(hasPosition)) {
      const bounds = L.latLngBounds(nodes.filter(hasPosition).map(node => [Number(node.latitude), Number(node.longitude)]))
      farmBounds.current = bounds
      pendingInitialFit.current = !fitBoundsToMap(mapRef.current, bounds)
    }
    const currentIds = new Set(nodes.map(node => node.id))
    for (const [id, entry] of nodeLayers.current) {
      if (!currentIds.has(id)) { group.removeLayer(entry.marker); nodeLayers.current.delete(id) }
    }
    // Keep the geographic anchor fixed when multiple devices share one GPS fix.
    const positions = Map.groupBy(nodes.filter(hasPosition), node => Number(node.latitude) + ',' + Number(node.longitude))
    const offsets = new Map()
    for (const group of positions.values()) {
      group.forEach((point, index) => offsets.set(point.id, (index - (group.length - 1) / 2) * 40))
    }
    nodes.forEach(node => {
      if (!hasPosition(node)) {
        const old = nodeLayers.current.get(node.id)
        if (old) { group.removeLayer(old.marker); nodeLayers.current.delete(node.id) }
        return
      }
      let entry = nodeLayers.current.get(node.id)
      const offset = offsets.get(node.id)
      if (!entry) {
        const label = [node.name, node.deviceCode].filter(Boolean).join(' · ')
        const marker = L.marker([Number(node.latitude), Number(node.longitude)], {
          icon: pointIcon(node, offset), title: label, alt: label, riseOnHover: true,
        }).addTo(group)
        marker.getElement().setAttribute('aria-label', label)
        entry = { marker, node, offset }
        nodeLayers.current.set(node.id, entry)
        marker.on('click', () => {
          if (entry.node.zoneId !== selectedRef.current) callbacks.current.onSelect?.(entry.node.zoneId)
          callbacks.current.onSelectNode?.(node.id)
        })
      }
      if (entry.offset !== offset) {
        entry.marker.setIcon(pointIcon(node, offset))
        entry.offset = offset
      }
      entry.node = node
      const details = nodeDetails[node.id] ?? []
      const content = createSensorCard(node, zones.find(zone => zone.id === node.zoneId)?.name, details)
      const pin = entry.marker.getElement()
      entry.marker.setZIndexOffset(node.id === activeNodeId ? 1000 : 0)
      pin.classList.toggle('is-focused', node.id === activeNodeId)
      pin.style.setProperty('--pin-ring', statusRing(node))
      entry.marker.setLatLng([Number(node.latitude), Number(node.longitude)])
      if (entry.marker.getPopup()) entry.marker.setPopupContent(content.cloneNode(true))
      else entry.marker.bindPopup(content.cloneNode(true), { className: 'farm-sensor-popup', maxWidth: 300, minWidth: 180, autoPan: true })
    })
  }, [nodes, nodeDetails, zones, selectedZoneId, activeNodeId, farm?.id, latitude, longitude, recenterToFarm])

  useEffect(() => {
    if (activeNodeId == null) return
    const entry = nodeLayers.current.get(activeNodeId)
    if (!entry || !mapRef.current) return
    const location = entry.marker.getLatLng()
    if (!mapRef.current.getBounds().pad(-0.08).contains(location)) mapRef.current.panTo(location, { animate: false })
    entry.marker.openPopup()
  }, [activeNodeId, pointFocusRequest])

  const hasGeometry = validPolygon(boundary) || zones.some(zone => validPolygon(zone.boundary))
  return <div className="farm-monitoring-map__canvas">
    <div className="boundary-map farm-monitoring-map__leaflet" ref={container} aria-label="Bản đồ ranh giới Farm, Zone và vị trí thiết bị" />
    {!hasGeometry && !nodes.some(hasPosition) && <div className="farm-monitoring-map__empty" role="status"><strong>Chưa có ranh giới bản đồ</strong><span>Bản đồ sẽ hiển thị sau khi hình học thực tế được Admin duyệt.</span></div>}
    {!validPolygon(boundary) && zones.some(zone => validPolygon(zone.boundary)) && <p className="farm-monitoring-map__source">Chưa có ranh giới Farm hợp lệ; khung bản đồ đang căn theo ranh giới Zone.</p>}
    <div className="farm-monitoring-map__legend" aria-label="Chú giải bản đồ">
      <span><i style={{ borderColor: farmColor }} />Nông trại</span>
      {zones.filter(zone => zone.boundary).map(zone => <span key={zone.id}><i style={{ borderColor: zoneColor(zone) }} />{zone.name}</span>)}
      {[...new Map(nodes.map(node => [sensorType(node), sensorColor(node)]))].map(([type, color]) =>
        <span key={type}><i className="farm-map-legend__sensor" style={{ background: color }} />{type === 'Sensor Gateway' ? 'GW · Gateway' : 'CB · ' + type}</span>)}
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

function validPolygon(value) {
  return value?.type === 'Polygon' && Array.isArray(value.coordinates?.[0]) && value.coordinates[0].length >= 4 &&
    value.coordinates[0].every(point => Array.isArray(point) && point.length === 2 && point.every(Number.isFinite))
}

function zoneBounds(zones) {
  const group = L.featureGroup(zones.filter(zone => validPolygon(zone.boundary)).map(zone => L.geoJSON(zone.boundary)))
  const bounds = group.getBounds()
  return bounds.isValid() ? bounds : null
}


function pointIcon(node, offset) {
  const badge = document.createElement('span')
  badge.textContent = sensorType(node) === 'Sensor Gateway' ? 'GW' : 'CB'
  badge.style.backgroundColor = sensorColor(node)
  return L.divIcon({ className: 'farm-device-pin', html: badge, iconSize: [32, 32], iconAnchor: [16 - offset, 16], popupAnchor: [offset, -16] })
}

function createSensorCard(node, zoneName, readings) {
  const card = document.createElement('div')
  card.className = 'farm-map-sensor-card'
  const heading = document.createElement('div')
  heading.className = 'farm-map-sensor-card__heading'
  const name = document.createElement('strong')
  name.textContent = node.name || node.deviceCode || 'Thiết bị cảm biến'
  const status = document.createElement('span')
  const physical = node.deploymentRole === 'SENSOR'
  const online = Boolean(node.isActive && node.status === 'ONLINE')
  status.className = online ? 'is-online' : 'is-offline'
  status.textContent = !node.isActive ? 'Đã tắt' : online ? 'Trực tuyến' : node.status === 'OFFLINE' ? 'Mất kết nối' : 'Chưa xác định'
  heading.append(name)
  if (!physical) heading.append(status)
  const subtitle = document.createElement('small')
  subtitle.textContent = [zoneName, physical ? 'Gateway ' + node.gatewayCode : node.deviceCode, node.latitude + ', ' + node.longitude].filter(Boolean).join(' · ')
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
