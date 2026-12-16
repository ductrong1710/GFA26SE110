import { boundaryStyle, farmColor, zoneColor } from '../../../shared/utils/mapColors.js'
import { addFarmRecenter } from '../../../shared/utils/farmRecenter'
import '../../../shared/styles/boundary-map.css'
import { surveyOutline } from '../../../shared/utils/surveyOutline'
import { useEffect, useRef } from 'react'
import L from 'leaflet'
import 'leaflet/dist/leaflet.css'
import { addMapTiles } from '../../../shared/utils/mapTiles'

const coordinates = point => [point.latitude, point.longitude]

export default function InstallationBoundaryMap({ zone, farmReference, farmActual, reference, actual, completed, aePoints, points, pendingPoint, gps, layers, focus, onFocus,
  editable, activePair, onAdjust, markerRevision, slotForIndex, nextSlot }) {
  const container = useRef(null)
  const color = zone ? zoneColor(zone) : farmColor
  const mapRef = useRef(null)
  const surveyLayer = useRef(null)
  const actualLayer = useRef(null)
  const gpsLayer = useRef(null)
  const comparisonLayer = useRef(null)
  const fitted = useRef(false)

  useEffect(() => {
    const map = L.map(container.current).setView([10.7777, 106.8053], 13)
    mapRef.current = map
    addMapTiles(map, { vietnamese: true })
    surveyLayer.current = L.featureGroup().addTo(map)
    actualLayer.current = L.featureGroup().addTo(map)
    gpsLayer.current = L.featureGroup().addTo(map)
    comparisonLayer.current = L.featureGroup().addTo(map)
    const observer = new ResizeObserver(() => map.invalidateSize({ pan: false }))
    observer.observe(container.current)
    return () => { observer.disconnect(); map.remove(); fitted.current = false }
  }, [])

  useEffect(() => {
    const layer = surveyLayer.current.clearLayers()
    if (layers !== 'actual') {
      for (const boundary of [farmReference, reference].filter(Boolean)) {
        for (const style of surveyOutline) {
          L.geoJSON(boundary, { style: { ...style, fill: false }, interactive: false }).addTo(layer)
        }
      }
      aePoints.forEach((point, index) => L.circleMarker(coordinates(point), {
        color: '#142b23', weight: 2, radius: 6, fillColor: '#fff', fillOpacity: 1,
      })
        .addTo(layer).bindTooltip('AE P' + (index + 1)).on('click', () => onFocus(index, 'survey')))
    }
  }, [farmReference, reference, aePoints, layers, onFocus])

  useEffect(() => {
    const boundary = farmReference ?? farmActual ?? reference ?? actual
    if (!boundary) return
    const control = addFarmRecenter(mapRef.current, L.geoJSON(boundary).getBounds(), 18)
    return () => { control.remove() }
  }, [farmReference, farmActual, reference, actual])

  useEffect(() => {
    if (fitted.current) return
    const bounds = L.latLngBounds([])
    for (const boundary of [farmReference, farmActual, reference, actual].filter(Boolean)) {
      bounds.extend(L.geoJSON(boundary).getBounds())
    }
    if (!bounds.isValid()) return
    mapRef.current.fitBounds(bounds, { padding: [24, 24], maxZoom: 18, animate: false })
    fitted.current = true
  }, [farmReference, farmActual, reference, actual])

  useEffect(() => {
    const layer = actualLayer.current.clearLayers()
    if (layers === 'reference') return
    if (farmActual) L.geoJSON(farmActual, { style: { ...boundaryStyle(farmColor), fill: false }, interactive: false }).addTo(layer)
    if (completed && actual) L.geoJSON(actual, { style: boundaryStyle(color, true) }).addTo(layer)
    else if (points.length >= 2) L.polyline(points.map(coordinates), boundaryStyle(color)).addTo(layer)
    function addPoint(point, index, staged, slot = slotForIndex(index)) {
      const icon = L.divIcon({ className: 'installation-boundary-pin', iconSize: [20, 20], iconAnchor: [10, 10] })
      const marker = L.marker(coordinates(point), { icon, draggable: editable && (!pendingPoint || staged),
        autoPan: false, title: 'Điểm KTV P' + (slot + 1) }).addTo(layer)
      marker.bindTooltip('P' + (slot + 1) + (staged ? ' · Chờ xác nhận' : ''), { permanent: true })
      marker.getElement().style.backgroundColor = color
      marker.on('click', () => onFocus(slot))
      function reportPosition(ended) {
        const { lat, lng } = marker.getLatLng().wrap()
        onAdjust({ index, slot, staged, ended, latitude: Number(lat.toFixed(7)), longitude: Number(lng.toFixed(7)) })
      }
      marker.on('drag', () => reportPosition(false))
      marker.on('dragend', () => reportPosition(true))
    }
    points.forEach((point, index) => addPoint(point, index, false))
    if (pendingPoint) {
      const index = points.findIndex(point => point.id === pendingPoint.replacementPointId)
      if (index < 0) addPoint(pendingPoint.point, points.length, true, nextSlot)
      else addPoint(pendingPoint.point, index, true)
    }
  }, [color, farmActual, actual, completed, points, pendingPoint, layers, onFocus, editable, onAdjust, markerRevision, slotForIndex, nextSlot])

  useEffect(() => {
    const layer = gpsLayer.current.clearLayers()
    if (!gps) return
    const center = coordinates(gps)
    if (Number.isFinite(gps.accuracy))
      L.circle(center, { radius: gps.accuracy, color: '#2563eb', weight: 1, fillOpacity: .12, interactive: false }).addTo(layer)
    L.circleMarker(center, { radius: 7, color: '#fff', fillColor: '#2563eb', fillOpacity: 1 })
      .addTo(layer).bindTooltip('GPS hiện tại')
  }, [gps])

  const { ae, measured } = activePair ?? {}
  useEffect(() => {
    const layer = comparisonLayer.current.clearLayers()
    if (ae && measured && layers === 'both')
      L.polyline([coordinates(ae), coordinates(measured)], { color: '#c15a14', weight: 3 }).addTo(layer)
  }, [ae, measured, layers])

  useEffect(() => {
    if (focus?.center) mapRef.current.panTo(focus.center)
  }, [focus])

  return <div ref={container} className="boundary-map" aria-label="Bản đồ đối chiếu ranh giới AE và KTV" />
}
