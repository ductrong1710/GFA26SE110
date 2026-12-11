import ChannelHistory from '../components/ChannelHistory'
import UnresolvedReadings from '../../monitoring/components/UnresolvedReadings'
import SensorConfiguration from '../components/SensorConfiguration'
import DeviceBootstrap from '../components/DeviceBootstrap'
import ApiState from '../../../shared/components/ApiState'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { READING_REFRESH_MS } from '../../monitoring/hooks/useReadingQuery'
import { useState } from 'react'
import { Link, useParams, useOutletContext } from 'react-router-dom'
import Breadcrumb from '../../../shared/components/Breadcrumb'
import { useAuth } from '../../../app/providers/AuthContext'
import { useOperations } from '../../../app/providers/OperationsContext'
import { getOperationalSensorDetails } from '../../../shared/api/selectors'
import { displayTime } from '../../../shared/utils/display'
import { PERMISSIONS } from '../../../app/config/permissions'
import { PageHeader, SectionCard, StatusBadge, BatteryIndicator, DataTable, EmptyState } from '../../../shared/ui'
import EquipmentDialog from '../../public/components/EquipmentDialog'
import '../../../shared/styles/operations.css'

export default function SensorDetailPage() {
  const { id } = useParams()
  const { operations, changeOperations, loading, error, reload } = useOperations()
  const { farmWorkspace, currentFarm } = useOutletContext()
  const { can, user, activeRole } = useAuth()
  const [mode, setMode] = useState(null)
  const [notice, setNotice] = useState('')
  const validId = /^\d+$/.test(id)
  const latest = useApiQuery(`latest:${user?.id}:${activeRole}:${id}`, signal => api.get(`/api/sensor-nodes/${id}/latest`, {}, signal), validId && Boolean(user), READING_REFRESH_MS)
  const node = validId ? getOperationalSensorDetails(Number(id), { ...operations, latestReadings: latest.data ?? [] }, farmWorkspace) : null
  const manage = can(PERMISSIONS.SENSORS_MANAGE)
  if (loading || error || !node) return <div className="app-ui operations-page">
    <Breadcrumb parents={[{ to: '/app/sensors', label: 'Quản lý nút cảm biến' }]} current={`Chi tiết cảm biến #${id}`} />
    {loading || error ? <ApiState loading={loading} error={error} reload={reload} /> :
      <EmptyState title="Không tìm thấy cảm biến" description="Tài khoản của bạn không thể truy cập cảm biến này." />}
  </div>
  return <div className="app-ui operations-page">
    <ApiState {...latest} />
    <PageHeader title={node.name} description={`${node.farm?.name} · ${node.zone?.name}`} breadcrumbs={[{ to: '/app/sensors', label: 'Quản lý nút cảm biến' }]} actions={manage && <><button className="app-ui-button" onClick={() => setMode('edit')}>Chỉnh sửa cảm biến</button><button className="app-ui-button" onClick={() => setMode('assign')}>Gán vào khu vực</button><button className="app-ui-button" onClick={() => setMode('toggle')}>{node.isActive ? 'Tắt' : 'Bật'}</button></>} />
    {notice && <p className="management-success" role="status">{notice}</p>}
    <SectionCard title="Thông tin nhận dạng cảm biến" actions={<StatusBadge status={node.displayStatus} label={!node.isActive ? 'Đã tắt' : undefined} />}>
      {node.displayStatus === 'OFFLINE' && <p>{node.lastSeenAt
        ? `Thiết bị mất kết nối. Lần nhận dữ liệu gần nhất: ${displayTime(node.lastSeenAt)}.`
        : 'Thiết bị mất kết nối và chưa có thời điểm liên lạc.'}</p>}
      <dl className="operations-details">{[['Mã thiết bị', node.deviceCode], ['Khu vực', node.zone?.name], ['Giao thức', node.protocol ?? 'Chưa cung cấp'], ['Địa chỉ MAC', node.macAddress || 'Chưa ghi nhận'], ['Số sê-ri', node.serialNumber || 'Chưa ghi nhận'], ['Mẫu thiết bị', node.model || 'Chưa ghi nhận'], ['Liên lạc lần cuối', displayTime(node.lastSeenAt)], ['Thu thập lần cuối', displayTime(node.lastCollectedAt)]].map(([label, value]) => <div key={label}><dt>{label}</dt><dd>{value}</dd></div>)}<div><dt>Pin</dt><dd><BatteryIndicator value={node.batteryPercent} /></dd></div></dl>
    </SectionCard>
    <SectionCard title="Kênh cảm biến và kết quả đo mới nhất" description="Kết quả đo đã đồng bộ gần nhất của từng kênh.">
      <DataTable caption="Kênh cảm biến và kết quả đo mới nhất" rows={node.channels} columns={[
        { key: 'channelCode', header: 'Kênh đo' }, { key: 'type', header: 'Đơn vị', render: (type) => type.unit },
        { key: 'latestReading', header: 'Kết quả đo mới nhất', render: (reading) => reading?.value ?? 'Chưa có kết quả đo' },
        { key: 'collected', header: 'Thời điểm thu thập', render: (_, row) => displayTime(row.latestReading?.collectedAt) },
        { key: 'receipt', header: 'Vị trí lưu dữ liệu', render: (_, row) => row.latestReading ? <StatusBadge status={row.latestReading.receivedAt ? 'SUCCESS' : 'PENDING'} label={row.latestReading.receivedAt ? 'Đã đồng bộ' : 'Đang lưu tạm trên thiết bị'} /> : 'Chưa có kết quả đo' },
      ]} emptyState={<EmptyState title="Chưa đăng ký kênh đo" description="Cấu hình kênh và kết quả đo sẽ xuất hiện sau khi thiết lập thiết bị." />} />
    </SectionCard>
    <ChannelHistory channels={node.channels} />
    <UnresolvedReadings key={node.id} nodeId={node.id} />
    <SensorConfiguration node={node} types={operations.sensorTypes} reload={reload} />
    {manage && node.isActive && node.rental && <DeviceBootstrap key={`${user?.id}:${activeRole}:${node.id}`} nodeId={node.id} />}
    <SectionCard title="Lịch sử thu thập" description="Các lần thu thập được ghi theo từng nhiệm vụ bay.">
      <p>Mở nhiệm vụ bay để xem các lượt thu thập của cảm biến, lượt thử lại và lỗi. <Link to="/app/missions">Xem nhiệm vụ bay</Link></p>
    </SectionCard>
    {manage && mode && <EquipmentDialog key={`${node.id}-${mode}`} kind="sensor" record={node} mode={mode} workspace={farmWorkspace} operations={operations} currentFarm={currentFarm} onClose={() => setMode(null)} onSave={async (values) => { await changeOperations({ kind: 'sensor', id: node.id, action: mode === 'toggle' ? 'toggle' : 'save', values }, farmWorkspace); setNotice('Đã cập nhật cảm biến.'); setMode(null) }} />}
  </div>
}

