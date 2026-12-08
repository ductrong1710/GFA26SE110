import { useMemo } from 'react'
import { hasPosition, positionStatus } from '../../utils/installationPlacement'
import FarmZoneMap from './FarmZoneMap'

export default function InstallationPlacementMap({ view, selectedZone }) {
  const { surveyGeometry: survey, farmBoundary, zones, devices } = view
  const zoneNames = new Map(zones.map(zone => [zone.id, zone.name]))
  const scopeName = zoneId => zoneId == null ? 'Dùng chung cấp nông trại' : zoneNames.get(zoneId)
  const inView = row => !selectedZone || String(row.zoneId) === selectedZone
  const proposed = survey?.proposedDevicePoints ?? []
  const matched = new Map(devices.filter(row => row.proposedPointKey).map(row => [row.lineId + ':' + row.proposedPointKey, row]))
  const describe = ({ row, device, name, actual, mountDevices = [] }) => ({
    latitude: row.latitude,
    longitude: row.longitude,
    name,
    actual,
    label: (actual ? 'Thực tế · ' : 'AE đề xuất · ') + name + (device?.serial ? ' · ' + device.serial : ''),
    details: [actual ? 'Vị trí KTV xác nhận' : 'Vị trí AE đề xuất', scopeName(row.zoneId), 'SKU ' + (row.sku ?? '—'),
      device?.serial ? 'Serial ' + device.serial : 'Chưa đối chiếu số sê-ri', positionStatus(device),
      ...mountDevices.map(item => item.name + ' · SKU ' + item.sku + ' · ' + (item.serial ?? 'Chưa đối chiếu số sê-ri') + ' · ' + positionStatus(item))].filter(Boolean),
  })
  const mountsByLanding = new Map()
  for (const item of proposed) {
    if (item.uavLandingPointKey == null) continue
    const mounts = mountsByLanding.get(item.uavLandingPointKey) ?? []
    mounts.push({ name: item.name, sku: item.sku, ...matched.get(item.proposalLineId + ':' + item.key) })
    mountsByLanding.set(item.uavLandingPointKey, mounts)
  }
  const visibleZones = zones.filter(inView)
  const referenceZones = (survey?.zones ?? []).filter(inView)
  const mapKey = JSON.stringify({
    farm: { boundary: farmBoundary },
    zones: visibleZones,
    reference: survey ? { boundary: survey.boundary, zones: referenceZones } : undefined,
    placement: {
      focusBoundary: selectedZone ? visibleZones[0]?.boundary ?? referenceZones[0]?.boundary : undefined,
      points: [
        ...proposed.filter(row => inView(row) && hasPosition(row)).map(row => describe({
          row, name: row.name ?? row.sku, device: matched.get(row.proposalLineId + ':' + row.key), mountDevices: mountsByLanding.get(row.key),
        })),
        ...devices.filter(row => inView(row) && hasPosition(row)).map(row => describe({
          row, name: row.name, device: row, actual: true, mountDevices: mountsByLanding.get(row.proposedPointKey),
        })),
      ],
    },
  })
  const map = useMemo(() => ({ ...JSON.parse(mapKey), nodes: [] }), [mapKey])
  if (!map.farm.boundary && !map.zones.some(zone => zone.boundary) && !map.placement.points.length &&
    !map.reference?.boundary && !map.reference?.zones.some(zone => zone.boundary))
    return <p role="status">Phạm vi này chưa có dữ liệu để hiển thị trên bản đồ.</p>
  return <>
    <ul className="installation-map-legend" aria-label="Chú giải bản đồ">
      <li><span className="installation-map-swatch installation-map-swatch--survey" /> Ranh giới AE</li>
      <li><span className="installation-map-swatch installation-map-swatch--boundary" /> Ranh giới thực tế</li>
      <li><span className="installation-map-swatch installation-map-swatch--planned" /> Điểm AE đề xuất</li>
      <li><span className="installation-map-swatch installation-map-swatch--actual" /> Điểm KTV xác nhận</li>
    </ul>
    <FarmZoneMap {...map} acceptance />
  </>
}
