import { useEffect, useEffectEvent, useId, useRef, useState } from 'react'
import { createPortal } from 'react-dom'
import L from 'leaflet'
import 'leaflet/dist/leaflet.css'
import { api } from '../../../shared/api'
import { addMapTiles, mapZoomTitles } from '../../../shared/utils/mapTiles'
import { CONSULTATION_MAX_ZOOM } from '../utils/consultationSatelliteLayer'
import Icon from '../../../shared/components/Icon'
import '../styles/consultation-detail.css'

const geocoder = import.meta.env.VITE_CONSULTATION_GEOCODER_URL ??
  (import.meta.env.DEV ? 'https://photon.komoot.io/api/' : '')
const latLng = point => [point.latitude, point.longitude]
const validPoint = point => point && Number.isFinite(point.latitude) && Number.isFinite(point.longitude) &&
  Math.abs(point.latitude) <= 90 && Math.abs(point.longitude) <= 180 && (point.latitude !== 0 || point.longitude !== 0)
export const routeDistance = meters => meters == null ? '—' : (meters / 1000).toLocaleString('vi-VN', { maximumFractionDigits: 2 }) + ' km'
export function routeDuration(seconds) {
  if (seconds == null) return '—'
  const minutes = Math.ceil(seconds / 60)
  return minutes < 60 ? `${minutes} phút` : `${Math.floor(minutes / 60)} giờ${minutes % 60 ? ` ${minutes % 60} phút` : ''}`
}
const findLink = text => text.split(/\s+/).find(word => /^(?:https?:\/\/|maps\.app\.goo\.gl\/|(?:\w+\.)?google\.com(?:\.vn)?\/)/i.test(word))
const pin = label => L.divIcon({ className: 'visit-route-pin visit-route-pin--' + label.toLowerCase(), html: label,
  iconSize: [28, 28], iconAnchor: [14, 14] })

export function SiteVisitRouteComparison({ route, amount, money }) {
  const sources = { GOOGLE_MAPS: 'Google Maps', CUSTOMER: 'Khách hàng xác nhận', OTHER: 'Nguồn khác' }
  const system = route.systemRoute
  return <div className="visit-route-comparison">
    <table>
      <thead><tr><th>Thông tin</th><th>OSRM</th><th>Áp dụng</th></tr></thead>
      <tbody>
        <tr><th scope="row">Quãng đường</th><td>{routeDistance(system?.distanceMeters)}</td><td>{routeDistance(route.appliedDistanceMeters)}</td></tr>
        <tr><th scope="row">Thời gian</th><td>{routeDuration(system?.durationSeconds)}</td><td>{routeDuration(route.appliedDurationSeconds)}</td></tr>
        <tr><th scope="row">Phí</th><td>{money(route.systemAmountVnd)}</td><td>{money(amount)}</td></tr>
      </tbody>
    </table>
    <p>{sources[route.adjustment.source]} · {route.adjustment.reason}</p>
  </div>
}

export default function SiteVisitRouteMap({ origin, destination, route, onConfirm, onAddressResolved, readOnly = false, loading = false, disabled = false, compact = false }) {
  const host = useRef(null)
  const map = useRef(null)
  const layers = useRef(null)
  const searchRequest = useRef(null)
  const addressRequest = useRef(null)
  const searchCache = useRef(new Map())
  const nextSearchAt = useRef(0)
  const lastFrame = useRef(null)
  const listId = useId()
  const [input, setInput] = useState('')
  const [results, setResults] = useState([])
  const [searching, setSearching] = useState(false)
  const [suggesting, setSuggesting] = useState(false)
  const [highlight, setHighlight] = useState(-1)
  const [error, setError] = useState('')
  const [expanded, setExpanded] = useState(false)
  const [expandControl, setExpandControl] = useState(null)
  const system = route?.systemRoute
  const aLat = origin?.latitude, aLng = origin?.longitude
  const bLat = destination?.latitude, bLng = destination?.longitude

  useEffect(() => {
    const instance = L.map(host.current, { zoomControl: false, zoomSnap: 0.25, maxZoom: CONSULTATION_MAX_ZOOM }).setView([10.78, 106.7], 7)
    map.current = instance
    lastFrame.current = null
    addMapTiles(instance, { initialBackground: 'street', vietnamese: true, consultation: true,
      unavailableMessage: 'Không tải được lớp nền. Điểm A, điểm B và tuyến đã tính vẫn hiển thị.' })
    L.control.zoom({ ...mapZoomTitles, position: 'bottomright' }).addTo(instance)
    if (compact) {
      const control = new L.Control({ position: 'bottomright' })
      control.onAdd = () => {
        const container = L.DomUtil.create('div', 'visit-route-map__expand-control')
        L.DomEvent.disableClickPropagation(container)
        setExpandControl(container)
        return container
      }
      control.addTo(instance)
    }
    layers.current = L.featureGroup().addTo(instance)
    const observer = typeof ResizeObserver === 'function' ? new ResizeObserver(() => instance.invalidateSize()) : null
    observer?.observe(host.current)
    return () => {
      searchRequest.current?.abort()
      addressRequest.current?.abort()
      addressRequest.current = null
      observer?.disconnect()
      instance.remove()
    }
  }, [compact])

  useEffect(() => {
    const group = layers.current
    group.clearLayers()
    const start = { latitude: aLat, longitude: aLng }
    if (validPoint(start)) L.marker(latLng(start), { icon: pin('A'), alt: 'A · Trụ sở' }).addTo(group)
    const point = bLat == null || bLng == null ? null : { latitude: bLat, longitude: bLng }
    if (point) {
      L.marker(latLng(point), { icon: pin('B'), alt: 'B · Vị trí khảo sát', interactive: false }).addTo(group)
    }
    const geometry = validPoint(start) ? system?.geometry : null
    if (geometry?.length >= 2) {
      const line = L.polyline(geometry.map(([lng, lat]) => [lat, lng]), { color: '#1964cf', weight: 5 })
      if (!compact) {
        line.bindTooltip(`${routeDistance(system.distanceMeters)} · ${routeDuration(system.durationSeconds)}`,
          { permanent: true, direction: 'center', className: 'visit-route-map__route-label' })
      }
      line.addTo(group)
      if (compact && Number.isFinite(system.distanceMeters) && system.distanceMeters > 0) {
        L.tooltip({ direction: 'center', opacity: 1, pane: 'shadowPane',
          className: 'visit-route-map__route-label visit-route-map__route-label--compact' })
          .setLatLng(line.getCenter())
          .setContent(routeDistance(system.distanceMeters))
          .addTo(group)
      }
    }
    const frameKey = JSON.stringify([aLat, aLng, bLat, bLng, geometry])
    if (lastFrame.current === frameKey) return
    const frame = requestAnimationFrame(() => {
      const instance = map.current
      instance.invalidateSize({ pan: false })
      const bounds = group.getBounds()
      if (bounds.isValid()) instance.fitBounds(bounds, {
        paddingTopLeft: [24, readOnly ? 32 : 74], paddingBottomRight: [24, 60], maxZoom: 16, animate: false,
      })
      else instance.setView([10.78, 106.7], 7, { animate: false })
      lastFrame.current = frameKey
    })
    return () => cancelAnimationFrame(frame)
  }, [aLat, aLng, bLat, bLng, system?.geometry, system?.distanceMeters, system?.durationSeconds, readOnly, disabled, compact])

  useEffect(() => {
    const frame = requestAnimationFrame(() => map.current?.invalidateSize())
    return () => cancelAnimationFrame(frame)
  }, [expanded])

  useEffect(() => {
    if (!expanded) return
    const close = event => { if (event.key === 'Escape') setExpanded(false) }
    window.addEventListener('keydown', close)
    return () => window.removeEventListener('keydown', close)
  }, [expanded])

  function changeInput(value) {
    searchRequest.current?.abort()
    searchRequest.current = null
    setSearching(false)
    setInput(value)
    setResults([])
    setHighlight(-1)
    setSuggesting(true)
    setError('')
  }

  function confirm(point, label, addressLabel = '') {
    searchRequest.current?.abort()
    searchRequest.current = null
    setSearching(false)
    setResults([])
    setSuggesting(false)
    setHighlight(-1)
    setError('')
    setInput(label ?? '')
    addressRequest.current?.abort()
    addressRequest.current = null
    onConfirm(point)
    resolveAddress(point, addressLabel)
  }

  async function resolveAddress(point, addressLabel) {
    const controller = new AbortController()
    addressRequest.current = controller
    let address = ''
    let approximateAddress = ''
    try {
      const result = await api.request('/api/consultation-location/reverse', {
        method: 'POST', body: point,
        signal: controller.signal, retry: false, toast: false,
      })
      address = result?.address?.trim() ?? ''
      approximateAddress = result?.approximateAddress?.trim() ?? ''
    } catch {
      // The confirmed pin remains usable when the address lookup fails.
    } finally {
      if (addressRequest.current === controller) {
        addressRequest.current = null
        onAddressResolved(point, address || approximateAddress || addressLabel, approximateAddress)
      }
    }
  }

  async function search() {
    const query = input.trim()
    if (!query || searchRequest.current || disabled) return
    const link = findLink(query)
    if (!link && query.length < 3) return
    const cacheKey = query.normalize('NFC').toLocaleLowerCase('vi')
    if (!link && searchCache.current.has(cacheKey)) {
      const matches = searchCache.current.get(cacheKey)
      setResults(matches)
      setHighlight(-1)
      setError(matches.length ? '' : 'Không tìm thấy địa chỉ phù hợp.')
      return
    }
    if (!link && Date.now() < nextSearchAt.current) {
      setError('Vui lòng chờ một chút trước khi tìm lại.')
      return
    }
    const controller = new AbortController()
    searchRequest.current = controller
    const timeout = setTimeout(() => controller.abort(), 8000)
    setSearching(true)
    setError('')
    setResults([])
    setHighlight(-1)
    try {
      if (link) {
        const point = await api.request('/api/consultation-location/google-maps', {
          method: 'POST', body: { link: /^https?:\/\//i.test(link) ? link : 'https://' + link },
          signal: controller.signal, retry: false, toast: false,
        })
        if (!validPoint(point)) throw new Error('Không tìm thấy tọa độ điểm ghim.')
        if (searchRequest.current === controller) confirm({ latitude: point.latitude, longitude: point.longitude }, query.slice(0, 500), query.slice(0, 500))
        return
      }
      if (!geocoder) throw new Error('Chưa cấu hình dịch vụ tìm địa chỉ.')
      const url = new URL(geocoder, window.location.origin)
      url.searchParams.set('q', query.normalize('NFC'))
      url.searchParams.set('limit', '5')
      url.searchParams.set('lat', '16')
      url.searchParams.set('lon', '108')
      nextSearchAt.current = Date.now() + 1200
      const response = await fetch(url, { signal: controller.signal, credentials: 'omit', referrerPolicy: 'no-referrer' })
      if (response.status === 429) nextSearchAt.current = Date.now() + 30000
      if (!response.ok) throw new Error('Dịch vụ tìm địa chỉ chưa phản hồi. Hãy thử lại.')
      const data = await response.json()
      const matches = (Array.isArray(data) ? data.map(item => ({
        name: item.name || item.display_name?.split(',')[0], label: item.display_name, latitude: Number(item.lat), longitude: Number(item.lon),
      })) : (data.features ?? []).map(({ properties: p, geometry }) => ({
        name: p.name,
        label: [...new Set([p.name, [p.housenumber, p.street].filter(Boolean).join(' '), p.district, p.city, p.county, p.state, p.postcode, p.country].filter(Boolean))].join(', '),
        latitude: geometry?.coordinates?.[1], longitude: geometry?.coordinates?.[0],
      }))).filter(item => item.label && validPoint(item)).slice(0, 5)
      if (searchRequest.current !== controller) return
      if (searchCache.current.size >= 30) searchCache.current.delete(searchCache.current.keys().next().value)
      searchCache.current.set(cacheKey, matches)
      setResults(matches)
      if (!matches.length) setError('Không tìm thấy địa chỉ phù hợp.')
    } catch (err) {
      if (searchRequest.current === controller) setError(controller.signal.aborted ? 'Tìm vị trí quá thời gian.' :
        ({ 400: 'Liên kết Google Maps không hợp lệ.', 422: 'Hãy dùng liên kết Google Maps có điểm ghim.' }[err.status] ?? err.message))
    } finally {
      clearTimeout(timeout)
      if (searchRequest.current === controller) {
        searchRequest.current = null
        setSearching(false)
      }
    }
  }

  const suggest = useEffectEvent(search)
  useEffect(() => {
    if (!suggesting || disabled || readOnly || !geocoder || input.trim().length < 3 || findLink(input)) return
    const timer = setTimeout(() => suggest(), Math.max(750, nextSearchAt.current - Date.now()))
    return () => clearTimeout(timer)
  }, [input, suggesting, disabled, readOnly])

  function selectResult(result) {
    confirm({ latitude: result.latitude, longitude: result.longitude }, result.label.slice(0, 500), result.label.slice(0, 500))
  }

  function handleSearchKey(event) {
    if (event.key === 'Escape' && (suggesting || results.length)) {
      event.preventDefault()
      event.stopPropagation()
      changeInput(input)
      setSuggesting(false)
    }
    if (results.length && ['ArrowDown', 'ArrowUp'].includes(event.key)) {
      event.preventDefault()
      setHighlight(index => event.key === 'ArrowDown' ? (index + 1) % results.length :
        (index < 1 ? results.length - 1 : index - 1))
    }
    if (event.key === 'Enter') {
      event.preventDefault()
      if (results.length) selectResult(results[Math.max(0, highlight)])
      else search()
    }
  }

  return <section className={`visit-route-map${expanded ? ' visit-route-map--expanded' : ''}`} aria-label="Bản đồ tuyến đường khảo sát">
    <div className="visit-route-map__canvas" ref={host} />
    {!readOnly && <div className="visit-route-map__search" onPointerDown={event => event.stopPropagation()}>
      <div className="visit-route-map__search-row">
        <input type="search" role="combobox" aria-autocomplete="list" aria-expanded={results.length > 0}
          aria-controls={listId} aria-activedescendant={highlight >= 0 && results.length ? `${listId}-${highlight}` : undefined}
          aria-label="Tìm địa chỉ hoặc liên kết Google Maps" placeholder="Tìm địa chỉ hoặc dán liên kết Google Maps"
          value={input} maxLength={2048} disabled={disabled} onChange={event => changeInput(event.target.value)}
          onKeyDown={handleSearchKey} />
        <button type="button" className="app-ui-button" disabled={disabled || searching || !input.trim()} onClick={search}>{searching ? 'Đang tìm…' : 'Tìm'}</button>
      </div>
      {error && <p role="alert">{error}</p>}
      {results.length > 0 && <ul id={listId} role="listbox" aria-label="Địa chỉ gợi ý">{results.map((result, index) =>
        <li key={index} role="presentation"><button type="button" role="option" id={`${listId}-${index}`} aria-selected={highlight === index}
          onClick={() => selectResult(result)}>{result.name && <strong>{result.name}</strong>}<span>{result.label}</span></button></li>
      )}</ul>}
    </div>}
    {compact ? expandControl && createPortal(<button type="button" className="app-ui-button" aria-expanded={expanded}
      onClick={() => setExpanded(value => !value)}><Icon name="expand" size={15} />{expanded ? 'Thu gọn' : 'Mở rộng'}</button>, expandControl) : <div className="visit-route-map__actions">
      <button type="button" className="app-ui-button" onClick={() => setExpanded(!expanded)}>{expanded ? 'Thu gọn' : 'Mở rộng'}</button>
    </div>}
    {(loading || (route && !system)) && <div className="visit-route-map__metrics" role="status">
      {loading ? 'Đang tính tuyến ô tô…' : !system ? 'Khoảng cách theo nguồn tham khảo' : null}
    </div>}
  </section>
}
