import { useState } from 'react'
import { Link, useOutletContext, useSearchParams } from 'react-router-dom'
import { useAuth } from '../../../app/providers/AuthContext'
import { useManagement } from '../../../app/providers/ManagementContext'
import { PERMISSIONS } from '../../../app/config/permissions'
import { alertTypeLabels } from '../../../shared/constants/operationLabels'
import { getStatusLabel } from '../../../shared/ui/uiState'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { listAll } from '../../../shared/api/resources'
import { api } from '../../../shared/api'
import { alertView } from '../../../shared/api/adapters'
import ApiState from '../../../shared/components/ApiState'
import { localDate, displayTime } from '../../../shared/utils/display'

import { PageHeader, StatCard, FilterBar, DataTable, StatusBadge, AlertSeverityBadge } from '../../../shared/ui'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import '../../../shared/styles/management.css'


const historyLabels = { CREATED: 'Đã phát hiện cảnh báo', ACKNOWLEDGED: 'Đã ghi nhận', CLOSED: 'Đã đóng', REOPENED: 'Đã mở lại', NOTE_ADDED: 'Ghi chú xử lý' }
const emptyFilters = { severity: '', type: '', status: '', farm: '', zone: '', date: '' }
const measurement = (value, unit) => value === undefined || value === null ? 'Chưa cung cấp' : `${value}${unit ? ` ${unit}` : ''}`

function AlertDrawer({ alert, onClose, onChanged }) {
  const { can } = useAuth()
  const { management, changeManagement } = useManagement()
  const [note, setNote] = useState('')
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [pending, setPending] = useState(false)
  const canManage = can(PERMISSIONS.ALERTS_MANAGE)
  const act = async (action) => {
    if (pending) return
    setPending(true)
    try { await changeManagement({ kind: 'alert', id: alert.id, action, note: action === 'NOTE' ? note : '' }); setError(''); setNotice(action === 'NOTE' ? 'Đã thêm ghi chú xử lý.' : 'Đã cập nhật trạng thái cảnh báo.'); if (action === 'NOTE') setNote(''); onChanged() }
    catch (err) { setError(err.message) }
    finally { setPending(false) }
  }
  return <ManagementDialog title="Chi tiết cảnh báo" onClose={onClose} drawer>
    <div className="management-drawer-body">
      <div className="management-badges"><AlertSeverityBadge severity={alert.severity} /><StatusBadge status={alert.status} label={alert.status === 'ACKNOWLEDGED' ? 'Đã ghi nhận' : alert.status === 'CLOSED' ? 'Đã đóng' : 'Đang mở'} /></div>
      <h3 className="alert-drawer-title">{alert.title}</h3><p className="management-note">{alert.message}</p>
      <dl className="management-detail-grid">
        <div><dt>Thiết bị bị ảnh hưởng</dt><dd>{alert.deviceName}</dd></div><div><dt>Nông trại / Khu vực</dt><dd>{alert.farm?.name ?? 'Chưa cung cấp'} / {alert.zone?.name ?? 'Chưa cung cấp'}</dd></div>
        <div><dt>Giá trị kích hoạt</dt><dd>{measurement(alert.triggeredValue, alert.unit)}</dd></div><div><dt>Ngưỡng đã cấu hình</dt><dd>{alert.timeoutMinutes ? `${alert.timeoutMinutes} phút chưa nhận dữ liệu` : measurement(alert.thresholdValue, alert.unit)}</dd></div>
        <div><dt>Thời điểm phát hiện</dt><dd><time dateTime={alert.openedAt}>{displayTime(alert.openedAt)} (UTC+7)</time></dd></div>
        <div><dt>Kết quả đo liên quan</dt><dd>{alert.reading ? <>{measurement(alert.reading.value, alert.unit)}<br /><time dateTime={alert.reading.measuredAt}>{displayTime(alert.reading.measuredAt)}</time>{can(PERMISSIONS.SENSOR_DATA_VIEW) && <Link className="management-link" to="/app/sensor-data">Xem dữ liệu cảm biến</Link>}</> : 'Chưa liên kết kết quả đo'}</dd></div>
        <div><dt>Nhiệm vụ bay liên quan</dt><dd>{alert.mission ? can(PERMISSIONS.MISSIONS_VIEW) ? <Link className="management-link" to={`/app/missions/${alert.mission.id}`}>{alert.mission.code}</Link> : alert.mission.code : 'Chưa liên kết nhiệm vụ bay'}</dd></div>
      </dl>
      {canManage && <section className="alert-handling" aria-label="Thao tác của quản trị viên"><h3>Xử lý</h3>
        <div className="management-row-actions">{alert.status === 'OPEN' && <button className="app-ui-button" disabled={pending} onClick={() => act('ACKNOWLEDGED')}>Ghi nhận</button>}{alert.status !== 'CLOSED' ? <button className="app-ui-button" disabled={pending} onClick={() => act('CLOSED')}>Đóng cảnh báo</button> : null}</div>
        <form onSubmit={(event) => { event.preventDefault(); act('NOTE') }} className="management-form"><label>Ghi chú xử lý<textarea rows={3} disabled={pending} required value={note} maxLength={1000} onChange={(event) => setNote(event.target.value)} placeholder="Ghi kết quả kiểm tra hoặc việc cần theo dõi…" /></label><button className="app-ui-button app-ui-button--primary" type="submit" disabled={pending || !note.trim()}>Thêm ghi chú xử lý</button></form>
      </section>}
      {error && <p role="alert" className="management-error">{error}</p>}{notice && <p role="status" className="management-success">{notice}</p>}
      <section aria-label="Lịch sử cảnh báo"><h3>Lịch sử</h3><ol className="alert-history">{alert.history.map((event) => <li key={event.id}><strong>{historyLabels[event.action] ?? 'Cập nhật cảnh báo'}</strong><p>{management.users.find(({ id }) => id === event.userId)?.fullName ?? (event.userId ? `Người dùng #${event.userId}` : 'Hệ thống')} · {displayTime(event.occurredAt)}</p>{event.note && <blockquote>{event.note}</blockquote>}</li>)}</ol></section>
    </div>
  </ManagementDialog>
}

function AlertsWorkspace() {

  const { can } = useAuth()

  const { farmWorkspace } = useOutletContext()
  const [today] = useState(() => localDate(new Date().toISOString()))
  const [filters, setFilters] = useState(emptyFilters)
  const [params, setParams] = useSearchParams()
  const selectedId = /^[1-9]\d*$/.test(params.get('alertId')) ? Number(params.get('alertId')) : null
  function setSelectedId(id) {
    const next = new URLSearchParams(params)
    if (id) next.set('alertId', id)
    else next.delete('alertId')
    setParams(next, { replace: true })
  }
  const query = useApiQuery(`alerts:${JSON.stringify(filters)}`, signal => listAll('/api/alerts', { severity: filters.severity || undefined, alertType: filters.type || undefined, status: filters.status || undefined, farmId: filters.farm || undefined, zoneId: filters.zone || undefined, from: filters.date ? `${filters.date}T00:00:00+07:00` : undefined, to: filters.date ? `${filters.date}T23:59:59+07:00` : undefined }, signal))
  const detailQuery = useApiQuery(`alert:${selectedId}`, signal => api.get(`/api/alerts/${selectedId}`, {}, signal), Boolean(selectedId))
  const decorate = raw => { const a = alertView(raw); return { ...a, deviceName: a.sensorNodeId ? `Cảm biến #${a.sensorNodeId}` : a.gatewayId ? `Bộ thu dữ liệu #${a.gatewayId}` : a.uavId ? `Thiết bị bay #${a.uavId}` : 'Chưa liên kết thiết bị', mission: a.missionId ? { id: a.missionId, code: `#${a.missionId}` } : null } }
  const records = (query.data ?? []).map(decorate)
  const rows = records
  const selected = selectedId && detailQuery.data?.id === selectedId ? decorate(detailQuery.data) : null
  const summary = [['Đang mở', records.filter(({ status }) => status === 'OPEN').length], ['Nghiêm trọng', records.filter(({ severity, status }) => severity === 'CRITICAL' && status !== 'CLOSED').length], ['Đã ghi nhận', records.filter(({ status }) => status === 'ACKNOWLEDGED').length], ['Đã đóng hôm nay', records.filter(({ status, closedAt }) => status === 'CLOSED' && localDate(closedAt) === today).length]]
  const select = (field, label, choices) => <label>{label}<select aria-label={label} value={filters[field]} onChange={(event) => setFilters({ ...filters, [field]: event.target.value, ...(field === 'farm' ? { zone: '' } : {}) })}><option value="">Tất cả {label.toLowerCase()}</option>{choices.map(([value, text]) => <option key={value} value={value}>{text}</option>)}</select></label>
  return <div className="app-ui management-page">
    <ApiState {...query} /><ApiState loading={detailQuery.loading && Boolean(selectedId)} error={detailQuery.error} reload={detailQuery.reload} />
    <PageHeader eyebrow="GIÁM SÁT" title="Cảnh báo" description="Xem sự cố, phạm vi ảnh hưởng và tiến độ xử lý." actions={!can(PERMISSIONS.ALERTS_MANAGE) && <StatusBadge status="INFO" label="Chỉ có quyền xem" />} />
    <p className="management-note">Tổng hợp theo bộ lọc hiện tại. Số cảnh báo nghiêm trọng chỉ tính cảnh báo chưa đóng. Theo giờ Việt Nam, hôm nay là {today}.</p>
    <section className="management-summary" aria-label="Tổng hợp cảnh báo">{summary.map(([label, value]) => <StatCard key={label} label={label} value={value} />)}</section>
    <FilterBar label="Bộ lọc cảnh báo" actions={<button className="app-ui-button" type="button" onClick={() => setFilters(emptyFilters)}>Đặt lại bộ lọc</button>}>
      {select('severity', 'Mức độ', ['CRITICAL', 'ERROR', 'WARNING', 'INFO'].map(value => [value, getStatusLabel(value)]))}
      {select('type', 'Loại', Object.entries(alertTypeLabels))}{select('status', 'Trạng thái', ['OPEN', 'ACKNOWLEDGED', 'CLOSED'].map(value => [value, getStatusLabel(value)]))}
      {select('nông trại', 'Nông trại', farmWorkspace.farms.map(({ id, name }) => [id, name]))}
      {select('khu vực', 'Khu vực', farmWorkspace.zones.filter(({ farmId }) => !filters.farm || farmId === Number(filters.farm)).map(({ id, name }) => [id, name]))}
      <label>Ngày<input type="date" value={filters.date} onChange={(event) => setFilters({ ...filters, date: event.target.value })} /></label>
    </FilterBar>
    <DataTable caption="Quản lý cảnh báo" rows={rows} onRowClick={(alert) => setSelectedId(alert.id)} columns={[
      { key: 'severity', header: 'Mức độ', render: (severity) => <AlertSeverityBadge severity={severity} /> },
      { key: 'title', header: 'Cảnh báo', render: (title, alert) => <button className="management-table-link" onClick={() => setSelectedId(alert.id)}>{title}</button> },
      { key: 'deviceName', header: 'Thiết bị' },
      { key: 'farm', header: 'Nông trại / Khu vực', render: (farm, alert) => <>{farm?.name ?? 'Chưa cung cấp'}<small className="management-cell-subtitle">{alert.zone?.name ?? 'Chưa cung cấp'}</small></> },
      { key: 'triggeredValue', header: 'Giá trị kích hoạt', render: (value, alert) => measurement(value, alert.unit) },
      { key: 'status', header: 'Trạng thái', render: (status) => <StatusBadge status={status} /> },
      { key: 'openedAt', header: 'Thời điểm phát hiện', render: (at) => <time dateTime={at}>{displayTime(at)}</time> },
    ]} clientPageSize={10} footer={`Có ${rows.length} cảnh báo phù hợp · Chọn một cảnh báo để xem chi tiết`} />
    {selected && <AlertDrawer key={selected.id} alert={selected} onChanged={() => { query.reload(); detailQuery.reload() }} onClose={() => { setSelectedId(null); query.reload() }} />}
  </div>
}

export default function AlertsPage() { return <AlertsWorkspace /> }


