import { featureCollection, intersect, polygon } from '@turf/turf'
import { isPolygonInsidePolygon } from '../../../shared/utils/geo'

export function validateReportBoundary(key, boundary, { expansion, form, newZone, zoneEditor }) {
  if (expansion && key === 'farm') throw new Error('Ranh giới trang trại chỉ đọc.')
  const farm = key === 'farm' ? boundary : form.boundary
  const creatingZone = newZone?.key === key
  const pausedZone = zoneEditor?.creating ? zoneEditor.value : null
  const entries = [...form.zones, ...[pausedZone, creatingZone ? newZone : null].filter(Boolean)]
  const target = entries.find(zone => zone.key === key)
  if (key !== 'farm' && !target) throw new Error('Không tìm thấy khu vực cần lưu ranh giới.')
  const zones = entries.map(zone => zone.key === key ? { ...zone, boundary } : zone)
  if (key !== 'farm' && boundary && !farm) throw new Error('Vẽ ranh giới trang trại trước khi vẽ khu vực.')
  const shapes = zones.filter(z => z.boundary)
  for (const zone of shapes) {
    if (farm && !isPolygonInsidePolygon(zone.boundary, farm))
      throw new Error(zone.name + ' phải nằm trong ranh giới trang trại.')
  }
  if (key !== 'farm' && boundary) {
    const zone = zones.find(z => z.key === key)
    const overlap = [...shapes, ...(expansion?.existingZones ?? []).filter(z => z.boundary)].find(z => z.key !== key && intersect(featureCollection([
      polygon(z.boundary.coordinates), polygon(boundary.coordinates),
    ])))
    if (overlap) throw new Error(zone.name + ' chồng lấn với ' + overlap.name + '.')
  }
}
