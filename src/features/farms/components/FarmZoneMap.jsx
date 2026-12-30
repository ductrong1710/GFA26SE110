import { sensorColor, statusRing, zoneColor } from '../../../shared/utils/mapColors.js'
import { useId } from 'react'
import GeographicFarmMap from './GeographicFarmMap'
import FarmMonitoringMap from './FarmMonitoringMap'

export default function FarmZoneMap({ farm, zones, selectedZoneId, onSelect, nodes, nodeDetails, acceptance = false, reference, placement, locationEditor, activePointId, pointFocusRequest, onPointSelect, livePointDetails, recenterToFarm = false, showZonePicker = true, lockToBounds = false, monitoring = false, onSelectNode, activeNodeId, focusZoneRequest }) {
  const patternId = useId()
  if (monitoring) return <FarmMonitoringMap {...{ farm, zones, selectedZoneId, onSelect, nodes, nodeDetails, onSelectNode, activeNodeId, pointFocusRequest, focusZoneRequest, recenterToFarm }} />
  if (acceptance || reference || farm?.boundary || zones.some(zone => zone.boundary)) return <GeographicFarmMap {...{ farm, zones, selectedZoneId, onSelect, nodes, nodeDetails, acceptance, reference, placement, locationEditor, activePointId, pointFocusRequest, onPointSelect, livePointDetails, recenterToFarm, showZonePicker, lockToBounds }} />
  const rows = Math.ceil(zones.length / 2)
  return <div className="farm-zone-map">
    <svg viewBox={`0 0 660 ${Math.max(250, rows * 160 + 40)}`} role="group" aria-label="Sơ đồ khu vực canh tác">
      <defs><pattern id={patternId} width="18" height="18" patternUnits="userSpaceOnUse" patternTransform="rotate(-15)"><path d="M0 0V18" stroke="#bdd2b4" strokeWidth="5" opacity=".5" /></pattern></defs>
      {zones.map((zone, index) => {
        const x = 25 + index % 2 * 320
        const y = 25 + Math.floor(index / 2) * 160
        const zoneNodes = nodes.filter(({ zoneId }) => zoneId === zone.id)
        return <g key={zone.id} role="button" tabIndex={0} aria-label={`Chọn ${zone.name}`} aria-pressed={zone.id === selectedZoneId} onClick={() => onSelect(zone.id)} onKeyDown={(event) => { if (['Enter', ' '].includes(event.key)) { event.preventDefault(); onSelect(zone.id) } }} className="farm-map-zone">
          <rect x={x} y={y} width="290" height="130" rx="12" fill={zoneColor(zone)} fillOpacity=".1" stroke={zoneColor(zone)} strokeWidth={zone.id === selectedZoneId ? 5 : 3} />
          <rect x={x} y={y} width="290" height="130" rx="12" fill={`url(#${patternId})`} />
          <text x={x + 18} y={y + 30} className="farm-map-name">{zone.name.length > 30 ? `${zone.name.slice(0, 29)}…` : zone.name}</text>
          <text x={x + 18} y={y + 54} className="farm-map-caption">{zone.areaHectares} ha · {zoneNodes.length} thiết bị</text>
          {zoneNodes.slice(0, 12).map((node, nodeIndex) => <circle key={node.id} cx={x + 25 + nodeIndex % 8 * 32} cy={y + 84 + Math.floor(nodeIndex / 8) * 22} r="6" fill={sensorColor(node)} stroke={statusRing(node)} strokeWidth="2"><title>{node.deviceCode}: {node.isActive ? node.status : 'DISABLED'}{(nodeDetails?.[node.id] ?? []).map(reading => ` · ${reading.type.name}: ${reading.value} ${reading.type.unit}`).join('')}</title></circle>)}
        </g>
      })}
      {!zones.length && <text x="330" y="125" textAnchor="middle" className="farm-map-caption">Nông trại này chưa có khu vực</text>}
    </svg>
    <p>Ranh giới minh họa · Xanh lá: trực tuyến · Đỏ: mất kết nối · Xám: đã tắt · Chọn khu vực để lọc dữ liệu</p>
  </div>
}

