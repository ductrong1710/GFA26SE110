import { useState } from 'react'
import { SectionCard } from '../../../shared/ui'
import InstallationPlacementMap from './InstallationPlacementMap'
import '../styles/installation-field-workspace.css'

export default function SnapshotOverview({ view, children }) {
  const [scope, setScope] = useState('')
  const selectedZone = view.zones.some(zone => String(zone.id) === scope) ? scope : ''
  return <SectionCard className="installation-overview" title="Tổng quan vị trí lắp đặt"
    actions={<label className="installation-workspace-scope">Phạm vi hiển thị
      <select value={selectedZone} onChange={event => setScope(event.target.value)}>
        <option value="">Toàn nông trại</option>
        {view.zones.map(zone => <option key={zone.id} value={zone.id}>{zone.name}</option>)}
      </select>
    </label>}>
    {children}
    <InstallationPlacementMap view={view} selectedZone={selectedZone} installedOnly onZoneSelect={setScope} />
  </SectionCard>
}
