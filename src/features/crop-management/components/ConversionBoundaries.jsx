import { useMemo } from 'react'
import FarmZoneMap from '../../farms/components/FarmZoneMap'

export function Boundaries({ detail }) {
  const row = detail.request
  const farm = useMemo(() => ({ name: row.farm, boundary: detail.farmBoundary }), [row.farm, detail.farmBoundary])
  const zones = useMemo(() => [{ id: row.zoneId, name: row.zone, boundary: detail.zoneBoundary }],
    [row.zoneId, row.zone, detail.zoneBoundary])
  const nodes = useMemo(() => detail.devices.map(item => ({ ...item, zoneId: row.zoneId })), [detail.devices, row.zoneId])
  if (!detail.farmBoundary && !detail.zoneBoundary) return <p>Chưa ghi nhận ranh giới vận hành.</p>
  return <FarmZoneMap farm={farm} zones={zones} nodes={nodes} selectedZoneId={row.zoneId} acceptance />
}
