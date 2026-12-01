import { useDashboard } from '../../services/api/useDashboard'
import ApiState from '../../components/app/ApiState'
import { useState } from 'react'
import { Link, useOutletContext } from 'react-router-dom'
import { useOperations } from '../../context/OperationsContext'
import { useManagement } from '../../context/ManagementContext'
import { engineerOverview, ANALYTICS_DEFAULT_RANGE, formatMetric } from '../../services/api/analytics'
import { displayTime } from '../../utils/display'
import { PageHeader, StatCard, ChartCard, SectionCard, FilterBar, DataTable, EmptyState, AlertSeverityBadge, StatusBadge } from '../../components/app/ui'
import EnvironmentalChart from '../../components/app/EnvironmentalChart'
import ZoneComparison from '../../components/app/ZoneComparison'
import '../../styles/analytics.css'

function EngineerFarmDashboard({ currentFarm, selectFarm, farmWorkspace }) {
  const { operations: demoOperations } = useOperations()
  const { management: demoManagement } = useManagement()
  const [zoneId, setZoneId] = useState('')
  const [compareType, setCompareType] = useState('1')
  const query = useDashboard(currentFarm.id)
  const operations = query.data?.operations ?? demoOperations
  const management = query.data?.management ?? demoManagement
  const analyticsTypes = operations.sensorTypes ?? []
  const data = engineerOverview(operations, farmWorkspace, management.alerts, currentFarm.id, zoneId)
  return <div className="app-ui analytics-page"><ApiState {...query} /><PageHeader eyebrow="PHÂN TÍCH NÔNG NGHIỆP" title="Tổng quan môi trường" description={`${currentFarm.name} · Xu hướng môi trường, tình trạng khu vực và dữ liệu hiện có.`} actions={<Link className="app-ui-button" to="/app/sensor-data">Xem dữ liệu cảm biến</Link>} />
    <FilterBar label="Chọn nông trại và khu vực"><label>Nông trại<select aria-label="Nông trại" value={currentFarm.id} onChange={(event) => selectFarm(Number(event.target.value))}>{farmWorkspace.farms.map((farm) => <option key={farm.id} value={farm.id}>{farm.name}</option>)}</select></label><label>Khu vực<select aria-label="Khu vực" value={zoneId} onChange={(event) => setZoneId(event.target.value)}><option value="">Tất cả khu vực</option>{farmWorkspace.zones.filter(({ farmId }) => farmId === currentFarm.id).map((zone) => <option key={zone.id} value={zone.id}>{zone.name}</option>)}</select></label></FilterBar>
    <p className="analytics-note">Phân tích chỉ đọc · Chỉ số trung bình dùng số đo đồng bộ mới nhất từ kênh đang bật, kết nối và chưa quá hạn.</p>
    <section className="analytics-kpis" aria-label="Chỉ số môi trường">{data.metrics.slice(0, 3).map((metric) => <StatCard key={metric.id} label={`Trung bình ${metric.name}`} value={formatMetric(metric.currentAverage, metric)} unit={metric.currentAverage === null ? '' : metric.unit} description={`${metric.contributing} kênh có dữ liệu`} />)}<StatCard label="Cảm biến đang hoạt động" value={data.activeNodes} description="Đang bật và kết nối" /><StatCard label="Cảnh báo môi trường" value={data.environmentalAlerts.length} description="Cảnh báo ngưỡng đang mở hoặc đã tiếp nhận" /></section>
    <div className="analytics-trends">{data.metrics.map((metric) => <ChartCard key={metric.id} title={`${metric.name} (${metric.unit})`} caption={metric.threshold ? `Trung bình kênh theo giờ · Vùng tô màu: ${metric.threshold.min}–${metric.threshold.max} ${metric.unit}` : "Chưa có khoảng ngưỡng chung cho lựa chọn này."}><EnvironmentalChart series={metric.series} type={metric} threshold={metric.threshold} /></ChartCard>)}</div>
    <label className="analytics-type-picker">Chỉ số so sánh<select aria-label="Chỉ số so sánh" value={analyticsTypes.some(t => t.id === Number(compareType)) ? compareType : analyticsTypes[0]?.id ?? ''} onChange={(event) => setCompareType(event.target.value)}>{analyticsTypes.map((type) => <option key={type.id} value={type.id}>{type.name}</option>)}</select></label>
    <ZoneComparison operations={operations} workspace={farmWorkspace} filters={{ ...ANALYTICS_DEFAULT_RANGE, farmId: currentFarm.id, typeId: analyticsTypes.some(t => t.id === Number(compareType)) ? compareType : analyticsTypes[0]?.id ?? '' }} />
    <SectionCard title="Tình trạng cảm biến" description="Thiếu số đo có thể làm giảm độ tin cậy so sánh; không tự điền giá trị thiếu."><DataTable caption="Tình trạng cảm biến ảnh hưởng đến phân tích" rows={data.health} columns={[{ key: 'deviceCode', header: "Cảm biến" }, { key: 'zoneId', header: "Khu vực", render: (id) => farmWorkspace.zones.find((zone) => zone.id === id)?.name }, { key: 'reason', header: "Giới hạn phân tích" }, { key: 'lastReadingAt', header: "Số đo đồng bộ mới nhất", render: displayTime }]} emptyState={<EmptyState title="Tất cả cảm biến đã chọn có dữ liệu gần đây" />} /></SectionCard>
    <SectionCard title="Cảnh báo môi trường" description="Cảnh báo ngưỡng chỉ xem của nông trại và khu vực đã chọn.">{data.environmentalAlerts.length ? <ul className="analytics-alerts">{data.environmentalAlerts.map((alert) => <li key={alert.id}><AlertSeverityBadge severity={alert.severity} /><div><strong>{alert.title}</strong><p>{alert.message}</p><small>{displayTime(alert.openedAt)} · Giá trị kích hoạt {alert.triggeredValue}</small></div><StatusBadge status={alert.status} /></li>)}</ul> : <EmptyState title="Không có cảnh báo môi trường" description="Không có cảnh báo ngưỡng đang mở phù hợp." />}</SectionCard>
  </div>
}

export default function EngineerDashboard() {
  const context = useOutletContext()
  return <EngineerFarmDashboard key={context.currentFarm.id} {...context} />
}


