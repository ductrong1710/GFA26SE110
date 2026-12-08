import { useEffect, useRef, useState } from 'react'
import L from 'leaflet'

export default function CurrentLocationControl({ mapRef, onLocation }) {
  const [pending, setPending] = useState(false)
  const [location, setLocation] = useState(null)
  const [error, setError] = useState('')
  const request = useRef(0)
  const overlay = useRef(null)
  useEffect(() => () => {
    request.current += 1
    overlay.current?.remove()
    overlay.current = null
  }, [])
  const locate = () => {
    setError('')
    if (window.isSecureContext === false) {
      setError('Trình duyệt cần kết nối HTTPS hoặc localhost để lấy vị trí. Bạn vẫn có thể nhập tọa độ.')
      return
    }
    if (!navigator.geolocation) {
      setError('Trình duyệt này chưa hỗ trợ lấy vị trí. Bạn có thể nhập tọa độ.')
      return
    }
    const map = mapRef.current
    if (!map) return
    const id = ++request.current
    setPending(true)
    let attempt = 0
    const locateAttempt = isRetry => {
      const sequence = ++attempt
      const current = () => request.current === id && attempt === sequence
      const fail = failure => {
        if (!current()) return
        if (!isRetry && (failure.code === 2 || failure.code === 3)) {
          locateAttempt(true)
          return
        }
        attempt += 1
        setPending(false)
        setError(failure.code === 1
          ? 'Quyền vị trí đã bị từ chối. Hãy cấp quyền trong cài đặt trình duyệt hoặc nhập tọa độ.'
          : failure.code === 3 ? 'Không xác định được vị trí sau hai lần thử. Kiểm tra kết nối Internet và cài đặt vị trí, rồi thử lại hoặc nhập tọa độ.'
            : 'Chưa lấy được vị trí hiện tại. Kiểm tra kết nối Internet và cài đặt vị trí, rồi thử lại hoặc nhập tọa độ.')
      }
      try {
        navigator.geolocation.getCurrentPosition(({ coords }) => {
          if (!current()) return
          if (mapRef.current !== map) { attempt += 1; setPending(false); return }
          const { latitude, longitude, accuracy } = coords
          if (!Number.isFinite(latitude) || !Number.isFinite(longitude) || Math.abs(latitude) > 90 ||
              Math.abs(longitude) > 180 || !Number.isFinite(accuracy) || accuracy < 0) {
            fail({ code: 2 }); return
          }
          attempt += 1
          overlay.current?.remove()
          const options = { pmIgnore: true, snapIgnore: true, interactive: false }
          overlay.current = L.layerGroup([
            L.circle([latitude, longitude], { ...options, radius: accuracy, color: '#2563eb', weight: 1, fillOpacity: 0.08 }),
            L.circleMarker([latitude, longitude], { ...options, radius: 7, color: '#fff', weight: 2, fillColor: '#2563eb', fillOpacity: 1 }),
          ]).addTo(map)
          map.setView([latitude, longitude], 17)
          setLocation({ latitude, longitude, accuracy })
          onLocation?.({ latitude, longitude, accuracy })
          setPending(false)
        }, fail, { enableHighAccuracy: true, timeout: 30000, maximumAge: 0 })
      } catch {
        fail({ code: 2 })
      }
    }
    locateAttempt(false)
  }
  return <div className="current-location-control">
    <button type="button" className="app-ui-button" onClick={locate} disabled={pending}>
      {pending ? 'Đang xác định vị trí…' : 'Vị trí hiện tại'}
    </button>
    {location && <p role="status" aria-label={'Tọa độ hiện tại'}>
      {'Vị trí của bạn:'} {location.latitude.toFixed(7)}, {location.longitude.toFixed(7)} · {'Độ chính xác khoảng'} {Math.round(location.accuracy)} m.
    </p>}
    {error && <p role="alert" className="farm-form-error">{error}</p>}
  </div>
}
