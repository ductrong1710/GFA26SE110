import { useEffect } from 'react'
import L from 'leaflet'
import { measuredBoundary } from '../../../shared/components/FieldBoundaryEditor'
import { calculatePolygonArea } from '../../../shared/utils/geo'
import { zoneColor } from '../utils/zoneColor.js'

export function useSurveyBoundaryLayers({ mapRef, layers, latest, drawing, farm, zones, selected, summary, collectingTarget,
  farmReadOnly, referenceZones, surveyModal, preview, installationSnapshot }) {
  useEffect(() => {
    const map = mapRef.current
    const boundaries = [{ key: 'farm', name: 'Trang trại', boundary: farm.boundary, fieldPoints: farm.fieldPoints, color: '#54d895' },
      ...zones.map(zone => ({ ...zone, color: zoneColor(zone.key) }))]
    if (referenceZones) boundaries.push(...referenceZones.map(zone => ({ ...zone, key: 'reference-' + zone.id, color: '#cbd5e1', reference: true })))
    const seen = new Set()
    for (const { key, name, crop, boundary, color, fieldPoints, reference } of boundaries) {
      if (!boundary) continue
      seen.add(key)
      const isCollecting = collectingTarget === key
      const style = { color: surveyModal && key !== 'farm' ? (key === selected ? '#176346' : '#64748b') : color, weight: key === selected ? 5 : 3, opacity: isCollecting ? 0 : key === 'farm' || selected === 'farm' || key === selected ? 1 : .6,
        fillOpacity: isCollecting ? 0 : key === selected ? .24 : key === 'farm' ? .08 : .09,
        dashArray: reference || summary && !measuredBoundary(fieldPoints) ? '7 5' : null }
      let layer = layers.current.get(key)
      if (!layer) {
        layer = L.geoJSON(boundary, { style, pmIgnore: Boolean(reference || farmReadOnly && key === 'farm') }).getLayers()[0].addTo(map)
        layers.current.set(key, layer)
        layer.getElement()?.setAttribute('data-report-boundary', key)
        layer.on('click', () => {
          if (reference || latest.current.collectingTarget === key || drawing.current || [...layers.current.values()].some(item => item.pm?.enabled()) || preview) return
          if (latest.current.onSelect?.(key) === false) return
          if (key === 'farm') return
          const zone = latest.current.zones.find(item => item.key === key)
          if (!zone) return
          const information = document.createElement('div')
          const title = document.createElement('strong')
          title.textContent = zone.name
          const detail = document.createElement('p')
          detail.textContent = [zone.crop || 'Chưa ghi cây trồng', (calculatePolygonArea(zone.boundary) / 10000).toLocaleString('vi-VN', { maximumFractionDigits: 4 }) + ' ha'].join(' · ')
          information.append(title, detail)
          if (latest.current.onZoneDetails) {
            const button = document.createElement('button')
            button.type = 'button'
            button.className = 'app-ui-button'
            button.textContent = 'Chỉnh sửa thông tin'
            button.addEventListener('click', () => { layer.closePopup(); latest.current.onZoneDetails(zone) })
            information.append(button)
          }
          layer.bindPopup(information, { autoPan: !installationSnapshot }).openPopup()
        })
      } else {
        if (JSON.stringify(layer.toGeoJSON(false).geometry) !== JSON.stringify(boundary))
          layer.setLatLngs(boundary.coordinates[0].map(([lng, lat]) => [lat, lng]))
        layer.setStyle(style)
      }
      const tooltip = document.createElement('span')
      tooltip.textContent = [name || 'Khu vực', crop].filter(Boolean).join(' · ')
      layer.unbindTooltip()
      if (!summary && !isCollecting) layer.bindTooltip(tooltip, {
        permanent: key !== 'farm', direction: 'center',
        className: key !== 'farm' && key !== selected ? 'online-zone-label-unselected' : '',
      })
    }
    for (const [key, layer] of layers.current) {
      if (!seen.has(key)) { map.removeLayer(layer); layers.current.delete(key) }
    }
    if (selected !== 'farm') layers.current.get(selected)?.bringToFront()
    layers.current.get('farm')?.bringToBack()
  }, [farm.boundary, farm.fieldPoints, zones, selected, summary, collectingTarget, farmReadOnly, referenceZones, surveyModal])
}
