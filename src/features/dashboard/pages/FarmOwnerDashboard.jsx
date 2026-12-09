import { useDashboard } from '../hooks/useDashboard'
import ApiState from '../../../shared/components/ApiState'
import DashboardOperations from '../components/DashboardOperations'
import { useMemo, useState } from 'react'
import ZoneComparison from '../../monitoring/components/ZoneComparison'
import { Link, useOutletContext } from 'react-router-dom'
import { useAuth } from '../../../app/providers/AuthContext'
import { useManagement } from '../../../app/providers/ManagementContext'
import { useOperations } from '../../../app/providers/OperationsContext'
import { getFarmOwnerDashboard, formatSnapshotAge } from '../api/dashboard'
import InstallationAcceptanceTile from '../../installations/components/InstallationAcceptanceTile'
const VIEW_OPENED_AT = new Date().toISOString()
import AppIcon from '../../../shared/components/AppIcon'
import FarmOverviewMap from '../../farms/components/FarmOverviewMap'
import { PageHeader, StatCard, MetricCard, SectionCard, StatusBadge, ProgressBar, BatteryIndicator, AlertSeverityBadge, EmptyState } from '../../../shared/ui'
import '../styles/farm-owner-dashboard.css'

function EnvironmentTrend({ metric }) {
  const values = metric.series.filter(({ value }) => value !== null)
  if (!values.length) return null
  const min = Math.min(...values.map(({ value }) => value))
  const max = Math.max(...values.map(({ value }) => value))
  const span = Math.max(max - min, 1)
  const points = metric.series.map(({ value }, index) => value === null ? null : {
    x: 8 + index / Math.max(metric.series.length - 1, 1) * 184, y: 45 - (value - min) / span * 32,
  })
  return <figure className="owner-trend">
    <svg viewBox="0 0 200 56" role="img" aria-label={`${metric.name} trong 12 giờ qua: từ ${min} đến ${max} ${metric.unit}. Trung bình gần nhất: ${metric.value} ${metric.unit}.`}>
      <path d="M8 46H192" stroke="#e5ebe7" strokeDasharray="3 4" />
      {points.map((point, i) => point && <g key={metric.series[i].at}>
        {points[i - 1] && <line x1={points[i - 1].x} y1={points[i - 1].y} x2={point.x} y2={point.y} stroke="currentColor" strokeWidth="2.5" />}
        <circle cx={point.x} cy={point.y} r="2" fill="currentColor" />
      </g>)}
    </svg>
    <figcaption><span>12 giờ trước</span><span>Hiện tại</span></figcaption>
  </figure>
}

export default function FarmOwnerDashboard() {
  const { currentFarm, farmWorkspace } = useOutletContext()
  const { user } = useAuth()
  const { management: demoManagement } = useManagement()
  const { operations: demoOperations } = useOperations()
  const query = useDashboard(currentFarm.id)
  const [comparisonType, setComparisonType] = useState('')
  const management = query.data?.management ?? demoManagement
  const operations = query.data?.operations ?? demoOperations
  const overview = useMemo(() => getFarmOwnerDashboard(currentFarm.id, farmWorkspace, management.alerts, operations.sensorNodes, operations), [currentFarm.id, farmWorkspace, management.alerts, operations])
  if (query.loading || query.error) return <ApiState {...query} />
  if (!overview) return <EmptyState title="Không thể xem nông trại" description="Hãy chọn nông trại khác ở phía trên." />
  const { farm, zones, nodes, currentMission: mission, environment, importantAlerts, activity } = overview
  const types = operations.sensorTypes ?? []
  const typeId = types.some(type => String(type.id) === comparisonType) ? comparisonType : operations.sensorChannels?.[0]?.sensorTypeId ?? types[0]?.id
  const firstName = user.fullName.trim().split(/\s+/)[0]
  const snapshotDate = new Intl.DateTimeFormat('vi-VN', { day: 'numeric', month: 'short', year: 'numeric', timeZone: 'Asia/Ho_Chi_Minh' }).format(new Date(VIEW_OPENED_AT))
  const snapshotTime = new Intl.DateTimeFormat('vi-VN', { hour: '2-digit', minute: '2-digit', timeZone: 'Asia/Ho_Chi_Minh' }).format(new Date(VIEW_OPENED_AT))

  return <div className="app-ui owner-dashboard">
    <PageHeader eyebrow="TỔNG QUAN NÔNG TRẠI CỦA BẠN" title={`Xin chào, ${firstName}`} description="Theo dõi tổng quan và tình hình vận hành nông trại."
      actions={<div className="owner-snapshot"><span>Dữ liệu tại thời điểm xem</span><time dateTime={VIEW_OPENED_AT}>{snapshotDate} · {snapshotTime}</time></div>} />
    <InstallationAcceptanceTile farmId={farm.id} />

    <div className="owner-farm-context"><span><AppIcon name="map" size={17} /><strong>{farm.name}</strong></span><span>{zones.length} zones <b>·</b> {farm.description || 'Chưa có mô tả'}</span></div>

    <section className="owner-kpis" aria-label="Chỉ số chính của nông trại">
      <StatCard label="Tình trạng nông trại" value={overview.health} icon={<AppIcon name="sun" />} className="owner-health" data-health={overview.health} description={overview.openAlertCount ? 'Xem các cảnh báo quan trọng bên dưới' : 'Không còn cảnh báo cần xử lý'} />
      <StatCard label="Cảm biến trực tuyến" value={`${overview.onlineSensors}/${nodes.length}`} icon={<AppIcon name="sensor" />} description={`${nodes.filter(({ status, isActive }) => status === 'OFFLINE' && isActive).length} mất kết nối · ${nodes.some(({ isActive }) => !isActive) ? `${nodes.filter(({ isActive }) => !isActive).length} đã tắt` : `${zones.length} khu vực`}`} />
      <StatCard label="Nhiệm vụ bay đang thực hiện" value={overview.activeMissionCount} icon={<AppIcon name="drone" />} description={mission ? 'Đang thu thập dữ liệu nông trại' : 'Chưa có lượt thu thập đang thực hiện'} />
      <StatCard label="Cảnh báo đang mở" value={overview.openAlertCount} icon={<AppIcon name="alert" />} description="Gồm cả cảnh báo đã ghi nhận" />
      <StatCard label="Lần đồng bộ gần nhất" value={formatSnapshotAge(overview.latestSyncAt)} icon={<AppIcon name="cloud" />} className="owner-sync" description="Dữ liệu cảm biến nhận gần nhất" />
    </section>

    <div className="owner-main-grid">
      <DashboardOperations data={query.data?.overview.operations} />
      <div className="owner-zone-comparison">
        {typeId ? <>
          <label>So sánh khu vực theo chỉ số đo <select value={typeId} onChange={event => setComparisonType(event.target.value)}>
            {types.map(type => <option key={type.id} value={type.id}>{type.name} ({type.unit})</option>)}
          </select></label>
          <p>12 giờ qua (giờ Việt Nam)</p>
          <ZoneComparison operations={operations} workspace={farmWorkspace} filters={{ ...operations.range, farmId: farm.id, typeId }} />
        </> : <SectionCard title="So sánh khu vực"><p>Chưa có loại chỉ số đo.</p></SectionCard>}
      </div>
      <SectionCard title="Bản đồ tổng quan nông trại" description="Vị trí các khu vực và thiết bị" className="owner-map-card"
        actions={<Link className="owner-text-link" to="/app/sensor-data/compare-zones">So sánh khu vực tại {farm.name}</Link>}>
        <FarmOverviewMap farm={farm} zones={zones} nodes={nodes} mission={mission} />
      </SectionCard>

      <SectionCard title="Nhiệm vụ bay hiện tại" description="Lượt thu thập đang thực hiện gần nhất" className="owner-mission-card">
        {mission ? <>
          <div className="owner-mission-heading"><span className="owner-mission-icon"><AppIcon name="drone" size={28} /></span><StatusBadge status={mission.status} /></div>
          <p className="owner-mission-code">{mission.code}</p>
          <h3>{mission.name}</h3>
          <p className="owner-mission-summary">Đang thu thập kết quả đo trên nông trại để theo dõi tình trạng cây trồng.</p>
          <div className="owner-mission-progress">{mission.progress.totalTargets ? <ProgressBar value={mission.progress.collectedTargets} max={mission.progress.totalTargets} label={`Đã thu thập ${mission.progress.collectedTargets}/${mission.progress.totalTargets} mục tiêu`} /> : <p>Bản tóm tắt chưa có tiến độ thu thập.</p>}
            <p>Dữ liệu bộ thu ghi nhận có thể đang chờ đồng bộ. Mở nhiệm vụ bay để xem kết quả đã đồng bộ.</p>
            <p>Chưa có dữ liệu hoàn thành điểm bay.</p></div>
          <div className="owner-mission-battery"><span>Pin thiết bị bay</span><BatteryIndicator value={mission.progress.batteryPercent} /></div>
          <Link className="app-ui-button owner-detail-link" to={`/app/missions/${mission.id}`}>Xem chi tiết <AppIcon name="chevron" size={15} /></Link>
        </> : <EmptyState title="Chưa có nhiệm vụ bay đang thực hiện" description="Lượt thu thập tiếp theo sẽ hiển thị tại đây khi bắt đầu." />}
      </SectionCard>

      <section className="owner-environment" aria-labelledby="owner-environment-title">
        <div className="owner-section-heading"><div><h2 id="owner-environment-title">Tổng hợp điều kiện môi trường</h2><p>Giá trị trung bình gần nhất từ các cảm biến trực tuyến</p></div><Link to="/app/sensor-data" className="owner-text-link">Xem dữ liệu cảm biến <AppIcon name="chevron" size={15} /></Link></div>
        <div className="owner-environment-grid">{environment.map((metric) => <MetricCard key={metric.id} label={metric.name} value={metric.value} unit={metric.value !== null ? metric.unit : undefined}
          className={`owner-environment-metric owner-metric-${metric.id}`} description={metric.sensorCount ? `${metric.sensorCount} cảm biến có dữ liệu` : 'Chưa có kết quả đo'}>
          <EnvironmentTrend metric={metric} />
          {metric.attentionCount > 0 && <span className="owner-metric-attention">{metric.attentionCount} cảm biến cần kiểm tra</span>}
        </MetricCard>)}</div>
      </section>

      <SectionCard title="Cảnh báo quan trọng" description="Các vấn đề cần xử lý" className="owner-alerts-card"
        actions={<Link to="/app/alerts" className="owner-text-link">Xem tất cả cảnh báo <AppIcon name="chevron" size={15} /></Link>}>
        {importantAlerts.length ? <ul className="owner-alert-list">{importantAlerts.slice(0, 4).map((alert) => <li key={alert.id} data-severity={alert.severity}>
          <span className="owner-alert-icon"><AppIcon name="alert" size={18} /></span>
          <div><div className="owner-alert-title"><h3>{alert.title}</h3><AlertSeverityBadge severity={alert.severity} /></div><p>{alert.message}</p><span className="owner-subtle-label">{alert.status === 'ACKNOWLEDGED' ? 'Đã ghi nhận · ' : ''}{formatSnapshotAge(alert.openedAt)}</span></div>
        </li>)}</ul> : <EmptyState title="Không có cảnh báo cần xử lý" description="Nông trại này chưa có cảnh báo hoặc sự cố nghiêm trọng." />}
      </SectionCard>

      <SectionCard title="Hoạt động gần đây" description="Các cập nhật mới nhất của nông trại" className="owner-activity-card">
        {activity.length ? <ol className="owner-activity-list">{activity.map((event) => <li key={event.id}>
          <span className="owner-activity-icon"><AppIcon name={event.icon === 'check' ? 'alert' : event.icon} size={16} /></span>
          <div><h3>{event.title}</h3><p>{event.description}</p><time dateTime={event.at}>{formatSnapshotAge(event.at)}</time></div>
        </li>)}</ol> : <EmptyState title="Chưa có hoạt động gần đây" description="Cập nhật về dữ liệu thu thập và cảnh báo sẽ hiển thị tại đây." />}
      </SectionCard>
    </div>
    <p className="owner-footnote">Dữ liệu hệ thống tính đến thời điểm xem. Tình trạng nông trại dựa trên các cảnh báo chưa xử lý.</p>
  </div>
}



