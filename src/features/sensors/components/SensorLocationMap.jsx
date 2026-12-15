import { boundaryStyle, farmColor, sensorColor, zoneColor } from '../../../shared/utils/mapColors.js'
import { useEffect, useMemo, useRef } from 'react'
import L from 'leaflet'
import 'leaflet/dist/leaflet.css'
import '../../../shared/styles/boundary-map.css'
import { addMapTiles } from '../../../shared/utils/mapTiles'
import CurrentLocationControl from '../../../shared/components/CurrentLocationControl'

const point = (lat, lng) => lat !== '' && lat != null && lng !== '' && lng != null &&
  Number.isFinite(Number(lat)) && Number.isFinite(Number(lng)) &&
  Math.abs(Number(lat)) <= 90 && Math.abs(Number(lng)) <= 180
  ? [Number(lat), Number(lng)] : null

export default function SensorLocationMap({ latitude, longitude, farm, zone, device, onChange, onLocation, disabled, vietnamese = false, farmTakeoff = false }) {
  const container = useRef(null)
  const mapRef = useRef(null)
  const marker = useRef(null)
  const handler = useRef(null)
  const pinColor = sensorColor(device ?? {})
  const areaColor = zoneColor(zone)
  const boundaryKey = JSON.stringify([farm?.boundary, zone?.boundary])
  const boundaries = useMemo(() => JSON.parse(boundaryKey), [boundaryKey])
  useEffect(() => { handler.current = { onChange, disabled, vietnamese } })
  useEffect(() => {
    const map = L.map(container.current, { pmIgnore: true, zoomAnimation: false }).setView([10.7777, 106.8053], 16)
    mapRef.current = map
    addMapTiles(map, { vietnamese: handler.current.vietnamese })
    map.on('click', ({ latlng }) => {
      if (!handler.current.disabled) handler.current.onChange({
        latitude: Number(latlng.lat.toFixed(7)), longitude: Number(latlng.wrap().lng.toFixed(7)),
      })
    })
    const observer = new ResizeObserver(() => map.invalidateSize())
    observer.observe(container.current)
    return () => { observer.disconnect(); map.remove(); mapRef.current = null; marker.current = null }
  }, [])
  useEffect(() => {
    const map = mapRef.current
    const selected = point(latitude, longitude)
    if (selected) {
      if (marker.current) marker.current.setLatLng(selected).setStyle({ fillColor: pinColor })
      else marker.current = L.circleMarker(selected, { radius: 8, color: '#fff', weight: 2,
        fillColor: pinColor, fillOpacity: 1, pmIgnore: true, interactive: false }).addTo(map)
      map.setView(selected, Math.max(map.getZoom(), 17))
    } else {
      marker.current?.remove(); marker.current = null
      const center = point(farm?.latitude, farm?.longitude)
      if (center) map.setView(center, 16)
    }
  }, [pinColor, latitude, longitude, farm?.id, farm?.latitude, farm?.longitude])
  useEffect(() => {
    const map = mapRef.current
    const layers = []
    for (const [boundary, style] of [
      [boundaries[0], boundaryStyle(farmColor)],
      [boundaries[1], boundaryStyle(areaColor)],
    ]) {
      if (boundary) layers.push(L.geoJSON(boundary, {
        style, interactive: false, pmIgnore: true, snapIgnore: true,
      }).addTo(map))
    }
    if (layers.length) {
      const bounds = L.latLngBounds([])
      layers.forEach(layer => bounds.extend(layer.getBounds()))
      if (bounds.isValid()) map.fitBounds(bounds, { padding: [24, 24], maxZoom: 18 })
    }
    return () => { layers.forEach(layer => layer.remove()) }
  }, [farm?.id, zone?.id, boundaries, areaColor])
  return <section className="sensor-location-picker" aria-label={'Vị trí thiết bị'}>
    {!farmTakeoff && <h3>{'Vị trí thiết bị'}</h3>}
    <p>{'Chọn vị trí trên bản đồ, dùng GPS hoặc nhập tọa độ.'}</p>
    <CurrentLocationControl mapRef={mapRef} vietnamese={vietnamese}
      onLocation={vietnamese && !disabled ? onLocation ?? onChange : undefined} />
    <div className="boundary-map" ref={container} aria-label={'Bản đồ vị trí thiết bị'} />
    {!farmTakeoff && <p>{'Nét liền xanh là ranh giới trang trại. Nét đứt vàng là ranh giới khu vực.'}</p>}
    {!farm?.boundary && <p>{'Trang trại chưa có ranh giới được ghi nhận.'}</p>}
    {zone && !zone.boundary && <p>{'Khu vực chưa có ranh giới xác minh.'}</p>}
    <button type="button" className="app-ui-button" disabled={disabled} onClick={() => onChange({ latitude: '', longitude: '' })}>{'Xóa vị trí'}</button>
  </section>
}
