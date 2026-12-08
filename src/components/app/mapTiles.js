import L from 'leaflet'
import { consultationSatelliteLayer, CONSULTATION_MAX_ZOOM } from './consultationSatelliteLayer'

export const TILE_URL = 'https://tile.openstreetmap.org/{z}/{x}/{y}.png'
export const SATELLITE_URL = 'https://services.arcgisonline.com/ArcGIS/rest/services/World_Imagery/MapServer/tile/{z}/{y}/{x}'

// A failed background must not disable locally rendered boundaries or editing.
export function addMapTiles(map, { onBackgroundControl, vietnamese = false, consultation = false, onBackgroundChange, initialBackground = 'satellite', unavailableMessage } = {}) {
  if (map.zoomControl) {
    for (const [selector, title] of [['.leaflet-control-zoom-in', 'Phóng to'], ['.leaflet-control-zoom-out', 'Thu nhỏ']]) {
      const button = map.zoomControl.getContainer()?.querySelector(selector)
      button?.setAttribute('title', title)
      button?.setAttribute('aria-label', title)
    }
  }
  const streets = L.tileLayer(TILE_URL, {
    attribution: '&copy; <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a> contributors',
    maxZoom: consultation ? CONSULTATION_MAX_ZOOM : 19,
    maxNativeZoom: 19,
  })
  const attribution = 'Source: <a href="https://services.arcgisonline.com/ArcGIS/rest/services/World_Imagery/MapServer">Esri</a>, Vantor, Earthstar Geographics, and the GIS User Community'
  const imagery = consultation ? consultationSatelliteLayer(SATELLITE_URL, attribution) : null
  const satellite = imagery?.layer ?? L.tileLayer(SATELLITE_URL, {
    attribution,
    maxZoom: 19,
  })
  let tiles = initialBackground === 'street' ? streets : satellite
  const notice = L.control({ position: 'bottomleft' })
  let paused = false
  const missing = new Set()
  notice.onAdd = () => {
    const box = L.DomUtil.create('div', 'map-tile-notice')
    box.setAttribute('role', 'status')
    const message = document.createElement('p')
    message.textContent = consultation && tiles === satellite ? 'Ảnh vệ tinh tại khu vực này hiện chưa khả dụng.'
      : unavailableMessage ?? (vietnamese ? 'Không tải được lớp nền. Bạn vẫn có thể kéo bản đồ và chỉnh sửa ranh giới.'
      : 'Không tải được nền bản đồ. Kiểm tra kết nối mạng. Tọa độ và ranh giới vẫn được giữ.')
    const retry = document.createElement('button')
    retry.type = 'button'
    retry.className = 'app-ui-button'
    retry.textContent = consultation ? 'Thử lại' : vietnamese ? 'Tải lại lớp nền' : 'Tải lại nền bản đồ'
    retry.addEventListener('click', () => {
      notice.remove()
      paused = false
      missing.clear()
      if (imagery && tiles === satellite) imagery.retry()
      else tiles.addTo(map)
    })
    box.append(message, retry)
    if (imagery && tiles === satellite) {
      const street = document.createElement('button')
      street.type = 'button'
      street.className = 'app-ui-button'
      street.textContent = 'Chuyển sang bản đồ đường phố'
      street.addEventListener('click', () => setBackground('street'))
      box.append(street)
    }
    L.DomEvent.disableClickPropagation(box)
    L.DomEvent.disableScrollPropagation(box)
    return box
  }
  for (const layer of [streets, satellite]) {
    layer.on('tileerror', ({ tile }) => {
      if (imagery && layer === satellite) {
        if (layer === tiles && map.hasLayer(layer)) {
          missing.add(tile)
          if (missing.size === 1) notice.addTo(map)
        }
        return
      }
      if (paused || layer !== tiles || !map.hasLayer(layer)) return
      paused = true
      map.removeLayer(layer)
      notice.addTo(map)
    })
  }
  if (imagery) satellite.on('tileunload', ({ tile }) => {
    if (missing.delete(tile) && !missing.size) notice.remove()
  })
  function setBackground(value) {
    const next = value === 'satellite' ? satellite : streets
    if (tiles === next && map.hasLayer(tiles)) return
    map.removeLayer(tiles)
    notice.remove()
    paused = false
    missing.clear()
    tiles = next
    tiles.addTo(map)
    onBackgroundChange?.(value)
  }
  const switcher = L.control({ position: 'topright' })
  switcher.onAdd = () => {
    const box = L.DomUtil.create('div', 'map-background-control')
    const select = document.createElement('select')
    select.setAttribute('aria-label', 'Nền bản đồ')
    const labels = vietnamese ? [['satellite', 'Ảnh vệ tinh'], ['street', 'Bản đồ đường phố']]
      : [['satellite', 'Vệ tinh'], ['street', 'Bản đồ đường phố']]
    for (const [value, label] of labels) {
      const option = document.createElement('option')
      option.value = value
      option.selected = value === initialBackground
      option.textContent = label
      select.append(option)
    }
    select.addEventListener('change', () => setBackground(select.value))
    box.append(select)
    L.DomEvent.disableClickPropagation(box)
    L.DomEvent.disableScrollPropagation(box)
    return box
  }
  if (onBackgroundControl) onBackgroundControl(setBackground)
  else switcher.addTo(map)
  tiles.addTo(map)
  return tiles
}
