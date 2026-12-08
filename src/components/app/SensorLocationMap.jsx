import { useEffect, useMemo, useRef } from 'react'
import L from 'leaflet'
import 'leaflet/dist/leaflet.css'
import '../../styles/boundary-map.css'
import { addMapTiles } from './mapTiles'
import CurrentLocationControl from './CurrentLocationControl'

const point = (lat, lng) => lat !== '' && lat != null && lng !== '' && lng != null &&
  Number.isFinite(Number(lat)) && Number.isFinite(Number(lng)) &&
  Math.abs(Number(lat)) <= 90 && Math.abs(Number(lng)) <= 180
  ? [Number(lat), Number(lng)] : null

export default function SensorLocationMap({ latitude, longitude, farm, zone, onChange, onLocation, disabled, vietnamese = false }) {
  const tr = (vi, en) => vietnamese ? vi : en
  const container = useRef(null)
  const mapRef = useRef(null)
  const marker = useRef(null)
  const handler = useRef(null)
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
      if (marker.current) marker.current.setLatLng(selected)
      else marker.current = L.circleMarker(selected, { radius: 8, color: '#fff', weight: 2,
        fillColor: '#dc2626', fillOpacity: 1, pmIgnore: true, interactive: false }).addTo(map)
      map.setView(selected, Math.max(map.getZoom(), 17))
    } else {
      marker.current?.remove(); marker.current = null
      const center = point(farm?.latitude, farm?.longitude)
      if (center) map.setView(center, 16)
    }
  }, [latitude, longitude, farm?.id, farm?.latitude, farm?.longitude])
  useEffect(() => {
    const map = mapRef.current
    const layers = []
    for (const [boundary, style] of [
      [boundaries[0], { color: '#22c55e', weight: 3, fillOpacity: 0.03 }],
      [boundaries[1], { color: '#f59e0b', weight: 3, dashArray: '7 5', fillOpacity: 0.08 }],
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
  }, [farm?.id, zone?.id, boundaries])
  return <section className="sensor-location-picker" aria-label={tr('Vị trí thiết bị', 'Vị trí cảm biến')}>
    <h3>{tr('Vị trí thiết bị', 'Vị trí cảm biến')}</h3>
    <p>{tr('Chọn vị trí trên bản đồ, dùng GPS hoặc nhập tọa độ.', 'Chọn vị trí cảm biến trên bản đồ hoặc nhập vĩ độ và kinh độ. Nút vị trí hiện tại đưa bản đồ về nơi bạn đang đứng. Chạm hoặc nhấp bản đồ để xác nhận vị trí cảm biến.')}</p>
    <CurrentLocationControl mapRef={mapRef} vietnamese={vietnamese}
      onLocation={vietnamese && !disabled ? onLocation ?? onChange : undefined} />
    <div className="boundary-map" ref={container} aria-label={tr('Bản đồ vị trí thiết bị', 'Bản đồ vị trí cảm biến')} />
    <p>{tr('Nét liền xanh là ranh giới trang trại. Nét đứt vàng là ranh giới khu vực.', 'Nét liền xanh lá: ranh giới nông trại · Nét đứt màu hổ phách: ranh giới khu vực đang chọn. Ranh giới chỉ để xem.')}</p>
    {!farm?.boundary && <p>{tr('Trang trại chưa có ranh giới được ghi nhận.', 'Nông trại đang chọn chưa có ranh giới.')}</p>}
    {zone && !zone.boundary && <p>{tr('Khu vực chưa có ranh giới xác minh.', 'Khu vực đang chọn chưa có ranh giới.')}</p>}
    <button type="button" className="app-ui-button" disabled={disabled} onClick={() => onChange({ latitude: '', longitude: '' })}>{tr('Xóa vị trí', 'Xóa vị trí')}</button>
  </section>
}
