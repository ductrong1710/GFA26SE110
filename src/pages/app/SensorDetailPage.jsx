import ChannelHistory from '../../components/app/ChannelHistory'
import UnresolvedReadings from '../../components/app/UnresolvedReadings'
import SensorConfiguration from '../../components/app/SensorConfiguration'
import ApiState from '../../components/app/ApiState'
import { api } from '../../services/api'
import { useApiQuery } from '../../services/api/useApiQuery'
import { READING_REFRESH_MS } from '../../services/api/useReadingQuery'
import { useState } from 'react'
import { Link, useParams, useOutletContext } from 'react-router-dom'
import Breadcrumb from '../../components/Breadcrumb'
import { useAuth } from '../../context/AuthContext'
import { useOperations } from '../../context/OperationsContext'
import { getOperationalSensorDetails } from '../../services/api/selectors'
import { displayTime } from '../../utils/display'
import { PERMISSIONS } from '../../config/permissions'
import { PageHeader, SectionCard, StatusBadge, BatteryIndicator, DataTable, EmptyState } from '../../components/app/ui'
import EquipmentDialog from '../../components/app/EquipmentDialog'
import '../../styles/operations.css'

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
    <Breadcrumb parents={[{ to: '/app/sensors', label: 'Thiết bị cảm biến' }]} current={`Chi tiết cảm biến #${id}`} />
    {loading || error ? <ApiState loading={loading} error={error} reload={reload} /> :
      <EmptyState title="Không tìm thấy cảm biến" description="Tài khoản của bạn không được truy cập cảm biến này." />}
  </div>
  return <div className="app-ui operations-page">
    <ApiState {...latest} />
    <PageHeader title={node.name} description={`${node.farm?.name} · ${node.zone?.name}`} breadcrumbs={[{ to: '/app/sensors', label: 'Thiết bị cảm biến' }]} actions={manage && <><button className="app-ui-button" onClick={() => setMode('edit')}>Chỉnh sửa cảm biến</button><button className="app-ui-button" onClick={() => setMode('assign')}>Gán vào khu vực</button><button className="app-ui-button" onClick={() => setMode('toggle')}>{node.isActive ? 'Tắt' : 'Bật'}</button></>} />
    {notice && <p className="management-success" role="status">{notice}</p>}
    <SectionCard title="Thông tin định danh cảm biến" actions={<StatusBadge status={node.displayStatus} label={!node.isActive ? 'Đã tắt' : undefined} />}>
      {node.displayStatus === 'OFFLINE' && <p>{node.lastSeenAt
        ? `Thiết bị mất kết nối. Nhận dữ liệu gần nhất lúc ${displayTime(node.lastSeenAt)}.`
        : 'Thiết bị mất kết nối. Chưa ghi nhận thời gian liên lạc.'}</p>}
      <dl className="operations-details">{[['Mã thiết bị', node.deviceCode], ['Khu vực', node.zone?.name], ['Giao thức', node.protocol ?? 'Chưa cung cấp'], ['Địa chỉ MAC', node.macAddress || 'Chưa ghi nhận'], ['Số sê-ri', node.serialNumber || 'Chưa ghi nhận'], ['Mẫu thiết bị', node.model || 'Chưa ghi nhận'], ['Liên lạc gần nhất', displayTime(node.lastSeenAt)], ['Thu thập gần nhất', displayTime(node.lastCollectedAt)]].map(([label, value]) => <div key={label}><dt>{label}</dt><dd>{value}</dd></div>)}<div><dt>Pin</dt><dd><BatteryIndicator value={node.batteryPercent} /></dd></div></dl>
    </SectionCard>
    <SectionCard title="Kênh cảm biến và số đo mới nhất" description="Giá trị thu thập gần nhất mỗi kênh từ số đo đã đồng bộ.">
      <DataTable caption="Kênh cảm biến và số đo mới nhất" rows={node.channels} columns={[
        { key: 'channelCode', header: 'Kênh đo' }, { key: 'type', header: 'Đơn vị', render: (type) => type.unit },
        { key: 'latestReading', header: 'Số đo mới nhất', render: (reading) => reading?.value ?? 'Chưa có số đo' },
        { key: 'collected', header: 'Thời điểm thu thập', render: (_, row) => displayTime(row.latestReading?.collectedAt) },
        { key: 'receipt', header: 'Nơi lưu dữ liệu', render: (_, row) => row.latestReading ? <StatusBadge status={row.latestReading.receivedAt ? 'SUCCESS' : 'PENDING'} label={row.latestReading.receivedAt ? 'Đã đồng bộ' : 'Đang lưu tại thiết bị'} /> : 'Chưa có số đo' },
      ]} emptyState={<EmptyState title="Chưa đăng ký kênh đo" description="Cấu hình kênh và số đo sẽ hiển thị sau khi thiết lập thiết bị." />} />
    </SectionCard>
    <ChannelHistory channels={node.channels} />
    <UnresolvedReadings key={node.id} nodeId={node.id} />
    <SensorConfiguration node={node} types={operations.sensorTypes} reload={reload} />
    <SectionCard title="Lịch sử thu thập" description="Các lần thu thập được ghi theo nhiệm vụ.">
      <p>Mở nhiệm vụ để xem lần thu thập, thử lại và lỗi của cảm biến. <Link to="/app/missions">Xem nhiệm vụ</Link></p>
    </SectionCard>
    {manage && mode && <EquipmentDialog key={`${node.id}-${mode}`} kind="sensor" record={node} mode={mode} workspace={farmWorkspace} operations={operations} currentFarm={currentFarm} onClose={() => setMode(null)} onSave={async (values) => { await changeOperations({ kind: 'sensor', id: node.id, action: mode === 'toggle' ? 'toggle' : 'save', values }, farmWorkspace); setNotice('Đã cập nhật cảm biến.'); setMode(null) }} />}
  </div>
}

