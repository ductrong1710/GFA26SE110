import { useState } from 'react'
import { Link, useOutletContext } from 'react-router-dom'
import { useAuth } from '../../context/AuthContext'
import { useManagement } from '../../context/ManagementContext'
import { PERMISSIONS } from '../../config/permissions'
import { useApiQuery } from '../../services/api/useApiQuery'
import { listAll } from '../../services/api/resources'
import { api } from '../../services/api'
import { alertView } from '../../services/api/adapters'
import ApiState from '../../components/app/ApiState'
import { localDate, displayTime } from '../../utils/display'

import { PageHeader, StatCard, FilterBar, DataTable, StatusBadge, AlertSeverityBadge } from '../../components/app/ui'
import ManagementDialog from '../../components/app/ManagementDialog'
import '../../styles/management.css'

const typeLabels = { SENSOR_THRESHOLD: "Ngưỡng cảm biến", SENSOR_DATA_TIMEOUT: "Cảm biến mất kết nối", SENSOR_LOW_BATTERY: "Pin yếu", MISSION_ERROR: "Nhiệm vụ thất bại", GATEWAY_ERROR: "Lỗi bộ thu", GATEWAY_OFFLINE: "Bộ thu mất kết nối", UAV_LOW_BATTERY: "Thiết bị bay pin yếu" }
const historyLabels = { CREATED: "Đã phát hiện cảnh báo", ACKNOWLEDGED: "Đã tiếp nhận", CLOSED: "Đã đóng", REOPENED: "Đã mở lại", NOTE_ADDED: "Ghi chú xử lý" }
const emptyFilters = { severity: '', type: '', status: '', farm: '', zone: '', date: '' }
const measurement = (value, unit) => value === undefined || value === null ? "Chưa cung cấp" : `${value}${unit ? ` ${unit}` : ''}`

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
    try { await changeManagement({ kind: 'alert', id: alert.id, action, note: action === 'NOTE' ? note : '' }); setError(''); setNotice(action === 'NOTE' ? "Đã thêm ghi chú xử lý." : "Đã cập nhật trạng thái cảnh báo."); if (action === 'NOTE') setNote(''); onChanged() }
    catch (err) { setError(err.message) }
    finally { setPending(false) }
  }
  return <ManagementDialog title="Chi tiết cảnh báo" onClose={onClose} drawer>
    <div className="management-drawer-body">
      <div className="management-badges"><AlertSeverityBadge severity={alert.severity} /><StatusBadge status={alert.status} label={alert.status === 'ACKNOWLEDGED' ? "Đã tiếp nhận" : alert.status === 'CLOSED' ? "Đã đóng" : "Đang mở"} /></div>
      <h3 className="alert-drawer-title">{alert.title}</h3><p className="management-note">{alert.message}</p>
      <dl className="management-detail-grid">
        <div><dt>Thiết bị bị ảnh hưởng</dt><dd>{alert.deviceName}</dd></div><div><dt>Nông trại / Khu vực</dt><dd>{alert.farm?.name ?? "Chưa cung cấp"} / {alert.zone?.name ?? "Chưa cung cấp"}</dd></div>
        <div><dt>Giá trị kích hoạt</dt><dd>{measurement(alert.triggeredValue, alert.unit)}</dd></div><div><dt>Ngưỡng đã cấu hình</dt><dd>{alert.timeoutMinutes ? `${alert.timeoutMinutes} phút chưa có dữ liệu` : measurement(alert.thresholdValue, alert.unit)}</dd></div>
        <div><dt>Thời điểm phát hiện</dt><dd><time dateTime={alert.openedAt}>{displayTime(alert.openedAt)} (UTC+7)</time></dd></div>
        <div><dt>Số đo liên quan</dt><dd>{alert.reading ? <>{measurement(alert.reading.value, alert.unit)}<br /><time dateTime={alert.reading.measuredAt}>{displayTime(alert.reading.measuredAt)}</time>{can(PERMISSIONS.SENSOR_DATA_VIEW) && <Link className="management-link" to="/app/sensor-data">Xem dữ liệu cảm biến</Link>}</> : "Chưa liên kết số đo"}</dd></div>
        <div><dt>Nhiệm vụ liên quan</dt><dd>{alert.mission ? can(PERMISSIONS.MISSIONS_VIEW) ? <Link className="management-link" to={`/app/missions/${alert.mission.id}`}>{alert.mission.code}</Link> : alert.mission.code : "Chưa liên kết nhiệm vụ"}</dd></div>
      </dl>
      {canManage && <section className="alert-handling" aria-label="Thao tác quản trị viên"><h3>Xử lý</h3>
        <div className="management-row-actions">{alert.status === 'OPEN' && <button className="app-ui-button" disabled={pending} onClick={() => act('ACKNOWLEDGED')}>Tiếp nhận</button>}{alert.status !== 'CLOSED' ? <button className="app-ui-button" disabled={pending} onClick={() => act('CLOSED')}>Đóng cảnh báo</button> : null}</div>
        <form onSubmit={(event) => { event.preventDefault(); act('NOTE') }} className="management-form"><label>Ghi chú xử lý<textarea rows={3} disabled={pending} required value={note} maxLength={1000} onChange={(event) => setNote(event.target.value)} placeholder="Ghi nội dung kiểm tra hoặc xử lý tiếp…" /></label><button className="app-ui-button app-ui-button--primary" type="submit" disabled={pending || !note.trim()}>Thêm ghi chú xử lý</button></form>
      </section>}
      {error && <p role="alert" className="management-error">{error}</p>}{notice && <p role="status" className="management-success">{notice}</p>}
      <section aria-label="Lịch sử cảnh báo"><h3>Lịch sử</h3><ol className="alert-history">{alert.history.map((event) => <li key={event.id}><strong>{historyLabels[event.action] ?? event.action}</strong><p>{management.users.find(({ id }) => id === event.userId)?.fullName ?? (event.userId ? `Người dùng #${event.userId}` : "Hệ thống")} · {displayTime(event.occurredAt)}</p>{event.note && <blockquote>{event.note}</blockquote>}</li>)}</ol></section>
    </div>
  </ManagementDialog>
}

function AlertsWorkspace() {

  const { can } = useAuth()

  const { farmWorkspace } = useOutletContext()
  const [today] = useState(() => localDate(new Date().toISOString()))
  const [filters, setFilters] = useState(emptyFilters)
  const [selectedId, setSelectedId] = useState(null)
  const query = useApiQuery(`alerts:${JSON.stringify(filters)}`, signal => listAll('/api/alerts', { severity: filters.severity || undefined, alertType: filters.type || undefined, status: filters.status || undefined, farmId: filters.farm || undefined, zoneId: filters.zone || undefined, from: filters.date ? `${filters.date}T00:00:00+07:00` : undefined, to: filters.date ? `${filters.date}T23:59:59+07:00` : undefined }, signal))
  const detailQuery = useApiQuery(`alert:${selectedId}`, signal => api.get(`/api/alerts/${selectedId}`, {}, signal), Boolean(selectedId))
  const decorate = raw => { const a = alertView(raw); return { ...a, deviceName: a.sensorNodeId ? `Cảm biến #${a.sensorNodeId}` : a.gatewayId ? `Bộ thu #${a.gatewayId}` : a.uavId ? `UAV #${a.uavId}` : "Chưa liên kết thiết bị", mission: a.missionId ? { id: a.missionId, code: `#${a.missionId}` } : null } }
  const records = (query.data ?? []).map(decorate)
  const rows = records
  const selected = detailQuery.data ? decorate(detailQuery.data) : null
  const summary = [["Đang mở", records.filter(({ status }) => status === 'OPEN').length], ["Nghiêm trọng", records.filter(({ severity, status }) => severity === 'CRITICAL' && status !== 'CLOSED').length], ["Đã tiếp nhận", records.filter(({ status }) => status === 'ACKNOWLEDGED').length], ["Đã đóng hôm nay", records.filter(({ status, closedAt }) => status === 'CLOSED' && localDate(closedAt) === today).length]]
  const select = (field, label, choices) => <label>{label}<select aria-label={label} value={filters[field]} onChange={(event) => setFilters({ ...filters, [field]: event.target.value, ...(field === 'farm' ? { zone: '' } : {}) })}><option value="">Tất cả {label.toLowerCase()}</option>{choices.map(([value, text]) => <option key={value} value={value}>{text}</option>)}</select></label>
  return <div className="app-ui management-page">
    <ApiState {...query} /><ApiState loading={detailQuery.loading && Boolean(selectedId)} error={detailQuery.error} reload={detailQuery.reload} />
    <PageHeader eyebrow="MONITORING" title="Cảnh báo" description="Xem sự cố, đánh giá ảnh hưởng và theo dõi xử lý." actions={!can(PERMISSIONS.ALERTS_MANAGE) && <StatusBadge status="INFO" label="Chỉ được xem" />} />
    <p className="management-note">Tổng hợp theo bộ lọc hiện tại. Cảnh báo nghiêm trọng không gồm mục đã đóng. Ngày giờ Việt Nam; hôm nay là {today}.</p>
    <section className="management-summary" aria-label="Tổng hợp cảnh báo">{summary.map(([label, value]) => <StatCard key={label} label={label} value={value} />)}</section>
    <FilterBar label="Bộ lọc cảnh báo" actions={<button className="app-ui-button" type="button" onClick={() => setFilters(emptyFilters)}>Đặt lại bộ lọc</button>}>
      {select('severity', "Mức độ", ['CRITICAL', 'ERROR', 'WARNING', 'INFO'].map((value) => [value, value]))}
      {select('type', "Loại", Object.entries(typeLabels))}{select('status', "Trạng thái", ['OPEN', 'ACKNOWLEDGED', 'CLOSED'].map((value) => [value, value]))}
      {select('farm', "Nông trại", farmWorkspace.farms.map(({ id, name }) => [id, name]))}
      {select('zone', "Khu vực", farmWorkspace.zones.filter(({ farmId }) => !filters.farm || farmId === Number(filters.farm)).map(({ id, name }) => [id, name]))}
      <label>Ngày<input type="date" value={filters.date} onChange={(event) => setFilters({ ...filters, date: event.target.value })} /></label>
    </FilterBar>
    <DataTable caption="Quản lý cảnh báo" rows={rows} onRowClick={(alert) => setSelectedId(alert.id)} columns={[
      { key: 'severity', header: "Mức độ", render: (severity) => <AlertSeverityBadge severity={severity} /> },
      { key: 'title', header: "Cảnh báo", render: (title, alert) => <button className="management-table-link" onClick={() => setSelectedId(alert.id)}>{title}</button> },
      { key: 'deviceName', header: "Thiết bị" },
      { key: 'farm', header: "Nông trại / Khu vực", render: (farm, alert) => <>{farm?.name ?? "Chưa cung cấp"}<small className="management-cell-subtitle">{alert.zone?.name ?? "Chưa cung cấp"}</small></> },
      { key: 'triggeredValue', header: "Giá trị kích hoạt", render: (value, alert) => measurement(value, alert.unit) },
      { key: 'status', header: "Trạng thái", render: (status) => <StatusBadge status={status} /> },
      { key: 'openedAt', header: "Thời điểm phát hiện", render: (at) => <time dateTime={at}>{displayTime(at)}</time> },
    ]} clientPageSize={10} footer={`${rows.length} cảnh báo khớp bộ lọc · Chọn cảnh báo để xem chi tiết`} />
    {selected && <AlertDrawer key={selected.id} alert={selected} onChanged={() => { query.reload(); detailQuery.reload() }} onClose={() => { setSelectedId(null); query.reload() }} />}
  </div>
}

export default function AlertsPage() { return <AlertsWorkspace /> }


