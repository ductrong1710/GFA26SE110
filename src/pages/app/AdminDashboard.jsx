import { useDashboard } from '../../services/api/useDashboard'
import ApiState from '../../components/app/ApiState'
import DashboardOperations from '../../components/app/DashboardOperations'
import AdminHistory from '../../components/app/AdminHistory'
import { Link, useOutletContext } from 'react-router-dom'
import { getAdminDashboard } from '../../services/api/dashboard'
import { useManagement } from '../../context/ManagementContext'
import { useOperations } from '../../context/OperationsContext'
import { formatSnapshotAge } from '../../services/api/dashboard'
import { PageHeader, StatCard, SectionCard, StatusBadge, AlertSeverityBadge, DataTable, EmptyState, ProgressBar } from '../../components/app/ui'
import AppIcon from '../../components/app/AppIcon'
import '../../styles/admin-workspace.css'

export default function AdminDashboard() {
  const { farmWorkspace } = useOutletContext()
  const { management: demoManagement } = useManagement()
  const { operations: demoOperations } = useOperations()
  const query = useDashboard(null, true)
  const management = query.data?.management ?? demoManagement
  const operations = query.data?.operations ?? demoOperations
  const data = getAdminDashboard(farmWorkspace, management, operations)
  const server = query.data?.overview
  if (server) { data.totalSensors = server.sensorNodes.total; data.activeMissions = server.missions.running; data.openAlerts = server.alerts.open + server.alerts.acknowledged }
  const kpis = [['Tổng tài khoản', data.totalUsers, 'users'], ['Tổng cảm biến', data.totalSensors, 'sensor'], ['Thiết bị mất kết nối', data.offlineDevices, 'drone'], ['Cảnh báo chưa đóng', data.openAlerts, 'alert'], ['Nhiệm vụ đang chạy', data.activeMissions, 'mission'], ['Bộ thu dữ liệu', query.data?.overview.gateways.total ?? data.pendingSync, 'cloud']]
  if (query.loading || query.error) return <ApiState {...query} />
  return <div className="app-ui admin-dashboard">
    <PageHeader eyebrow="QUẢN TRỊ" title="Tổng quan hệ thống" description="Quyền tài khoản, phạm vi nông trại và tình trạng vận hành toàn hệ thống."
      actions={<Link className="app-ui-button" to="/app/users">Xem tài khoản và phân quyền</Link>} />
    <p className="admin-scope-note">Các nông trại được phép xem · Dữ liệu mới nhất · Cảnh báo chưa đóng gồm cảnh báo đã tiếp nhận; chờ đồng bộ gồm lô đang xử lý.</p>
    <section className="admin-kpis" aria-label="Chỉ số quản trị">{kpis.map(([label, value, icon]) => <StatCard key={label} label={label} value={value} icon={<AppIcon name={icon} />} />)}</section>
    <div className="admin-grid">
      <DashboardOperations data={server?.operations} admin />
      <AdminHistory history={server?.history} />
      <SectionCard title="Trạng thái hệ thống" description="Phạm vi theo dõi và công việc còn chờ">
        <dl className="admin-status-list">
          <div><dt>Môi trường ứng dụng</dt><dd><StatusBadge status="INFO" label="Dữ liệu hệ thống" /></dd></div>
          <div><dt>Kết nối hệ thống</dt><dd>Đã kết nối</dd></div>
          <div><dt>Kết nối thiết bị</dt><dd><StatusBadge status={data.offlineDevices ? 'WARNING' : 'ONLINE'} label={data.offlineDevices ? `${data.offlineDevices} thiết bị mất kết nối` : 'Tất cả thiết bị đang kết nối'} /></dd></div>
          <div><dt>Hàng chờ đồng bộ</dt><dd>Thiết bị quản lý đồng bộ; không có hàng chờ trên trình duyệt</dd></div>
        </dl>
      </SectionCard>
      <SectionCard title="Tổng quan nông trại / khu vực" description={`${farmWorkspace.farms.length} nông trại · ${farmWorkspace.zones.length} khu vực`} actions={<Link className="admin-link" to="/app/farms">Xem nông trại →</Link>}>
        <ul className="admin-farm-list">{data.farms.map((farm) => <li key={farm.id}><div><strong>{farm.name}</strong><p>{farm.zoneCount} khu vực · {farm.sensorCount} cảm biến</p></div><StatusBadge status={farm.onlineCount === farm.sensorCount ? 'ONLINE' : 'WARNING'} label={farm.sensorCount ? `${farm.onlineCount}/${farm.sensorCount} đang kết nối` : 'Chưa có cảm biến'} /></li>)}</ul>
      </SectionCard>
      <SectionCard title="Cảnh báo nghiêm trọng gần đây" description="Sự cố chưa xử lý cần chú ý" actions={<Link className="admin-link" to="/app/alerts">Xem cảnh báo →</Link>}>
        {data.criticalAlerts.length ? <ul className="admin-alert-list">{data.criticalAlerts.map((alert) => <li key={alert.id}><AlertSeverityBadge severity={alert.severity} /><h3>{alert.title}</h3><p>{alert.message}</p><small>{formatSnapshotAge(alert.openedAt)} · {alert.status === 'ACKNOWLEDGED' ? 'Đã tiếp nhận' : 'Đang mở'}</small></li>)}</ul> : <EmptyState title="Không có cảnh báo nghiêm trọng" />}
      </SectionCard>
      <SectionCard title="Tổng hợp tình trạng thiết bị" description="Cảm biến đang bật và vấn đề kết nối / pin" actions={<Link className="admin-link" to="/app/devices">Xem trạng thái thiết bị →</Link>}>
        <div className="admin-device-groups">{data.deviceGroups.map((group) => <div key={group.name}><ProgressBar value={group.total - group.offline} max={group.total} label={`${group.name} · ${group.total - group.offline}/${group.total} đang kết nối`} tone={group.offline ? 'warning' : 'success'} /><p>{group.offline} mất kết nối · {group.lowBattery} pin yếu</p></div>)}</div>
      </SectionCard>
      <SectionCard title="Tổng quan nhiệm vụ" description="Trạng thái các lượt thu thập theo lịch và gần đây" className="admin-wide" actions={<Link className="admin-link" to="/app/missions">Xem nhiệm vụ →</Link>}>
        <DataTable caption="Tổng quan nhiệm vụ" rows={data.missions} columns={[
          { key: 'code', header: 'Nhiệm vụ', render: (code, row) => <Link className="admin-link" to={`/app/missions/${row.id}`}>{code}</Link> },
          { key: 'name', header: 'Tên' },
          { key: 'farmId', header: 'Nông trại', render: (id) => farmWorkspace.farms.find((farm) => farm.id === id)?.name ?? 'Nông trại chưa xác định' },
          { key: 'status', header: 'Trạng thái', render: (status) => <StatusBadge status={status} /> },
        ]} />
      </SectionCard>
      <SectionCard title="Hoạt động tài khoản gần đây" description="Thao tác quản trị và xử lý cảnh báo đã ghi nhận" className="admin-wide">
        <ul className="admin-user-activity">{data.activity.map((event) => <li key={event.id}><span className="admin-activity-avatar" aria-hidden="true">{event.userName.split(' ').map((word) => word[0]).slice(0, 2).join('')}</span><div><strong>{event.userName}</strong><p>{event.title} · {event.description}</p></div><time dateTime={event.at ?? undefined}>{event.at ? formatSnapshotAge(event.at) : 'Chưa ghi thời gian'}</time></li>)}</ul>
      </SectionCard>
    </div>
  </div>
}

