import ApiState from '../../../shared/components/ApiState'
import InstallationPlacementMap from '../../installations/components/InstallationPlacementMap'
import '../../installations/styles/installation-field-workspace.css'

export default function FarmLiveOverview({ view, query, selectedZone, onSelect }) {
  return <section className="installation-overview" aria-label="Theo dõi cảm biến">
    <div className="installation-overview-bar">
      <div><h3>Bản đồ và cảm biến</h3><p>Số đo vận hành trong 12 giờ gần nhất · Cập nhật mỗi 5 giây</p></div>
      <label className="installation-workspace-scope">Phạm vi hiển thị
        <select value={selectedZone} onChange={event => onSelect(event.target.value)}>
          <option value="">Toàn nông trại</option>
          {view.zones.map(zone => <option key={zone.id} value={zone.id}>{zone.name}</option>)}
        </select>
      </label>
      <button type="button" className="app-ui-button" disabled={query.loading} onClick={query.reload}>Làm mới</button>
    </div>
    <ApiState vietnamese {...query} />
    <InstallationPlacementMap installedOnly view={view} selectedZone={selectedZone} onZoneSelect={onSelect} />
  </section>
}
