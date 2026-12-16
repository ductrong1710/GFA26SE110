import { sensorColor } from '../../../shared/utils/mapColors.js'
import { useEffect } from 'react'
import L from 'leaflet'

export function useSurveyDeviceMarkers(mapRef, devicePoints, onPlaceDevice) {
  useEffect(() => {
    if (!onPlaceDevice || !mapRef.current) return
    const map = mapRef.current
    const place = ({ latlng }) => onPlaceDevice(latlng.lat, latlng.lng)
    map.on('click', place)
    return () => map.off('click', place)
  }, [onPlaceDevice])

  useEffect(() => {
    if (!mapRef.current || !devicePoints?.length) return
    const group = L.layerGroup().addTo(mapRef.current)
    const byKey = new Map(devicePoints.map(point => [point.key, point]))
    for (const point of devicePoints) {
      const location = [point.latitude, point.longitude]
      const gateway = byKey.get(point.sensorGatewayKey)
      if (gateway) L.polyline([location, [gateway.latitude, gateway.longitude]],
        { color: '#2563eb', weight: 2, interactive: false }).addTo(group)
      const label = document.createElement('span')
      label.textContent = point.label
      L.circleMarker(location, { radius: 6, color: '#fff', fillColor: sensorColor(point), weight: 2, fillOpacity: 0.9, interactive: true })
        .bindTooltip(label).addTo(group)
    }
    return () => group.remove()
  }, [devicePoints])
}
