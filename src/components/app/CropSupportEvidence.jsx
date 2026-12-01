import { displayStatus } from '../../utils/vietnamese.js'
import { useState } from 'react'
import { api } from '../../services/api'
import { useApiQuery } from '../../services/api/useApiQuery'
import { displayTime } from '../../utils/display'
import ApiState from './ApiState'
import EvidenceImages from './EvidenceImages'
import { DataTable, TablePagination } from './ui'

export function CropHistoryEntry({ update }) {
  return <article>
    <p><strong>{displayStatus(update.action)}</strong> · Người dùng #{update.userId} · {displayTime(update.createdAt)}</p>
    <p style={{ whiteSpace: 'pre-wrap' }}>{update.content}</p>
    {update.followUpType && <p>Phản hồi: {update.followUpType}</p>}
    {update.assignedEngineerId && <p>Đã phân công cho kỹ sư #{update.assignedEngineerId}</p>}
    {update.cultivationActivityId && <p>Hoạt động chăm sóc liên kết #{update.cultivationActivityId}</p>}
    {update.referralType === 'DEVICE_INCIDENT' && <p>Chuyển hỗ trợ thiết bị MF-03: {update.deviceIncidentId ? `sự cố #${update.deviceIncidentId}` : "chờ chủ nông trại gửi sự cố"}</p>}
    {update.referralType === 'UAV_VIDEO' && <p>Đã yêu cầu video — đang chờ tích hợp MF-02. Vẫn có thể tư vấn bằng nội dung ghi nhận.</p>}
    {update.recommendSiteSurvey && <p>Đã đề nghị khảo sát tại nông trại.</p>}
    <EvidenceImages images={update.images} />
  </article>
}

export function CropHistory({ report }) {
  const [page, setPage] = useState(1)
  const history = useApiQuery(`crop-history:${report.id}:${report.revision}:${page}`, signal => api.request(`/api/crop-condition-reports/${report.id}/history`, { query: { page }, signal }), report.historyCount > 20)
  const rows = report.historyCount > 20 ? history.data?.items ?? [] : report.updates ?? []
  return <section><h3>Lịch sử tư vấn</h3>
    <ApiState loading={history.loading} error={history.error} reload={history.reload} />
    {rows.map(update => <CropHistoryEntry key={update.id} update={update} />)}
    {report.historyCount > 20 && <div><p>Hiển thị cập nhật mới nhất trước.</p><button disabled={page === 1 || history.loading} onClick={() => setPage(page - 1)}>Lịch sử trang trước</button>
      <span> Trang {page} </span><button disabled={history.loading || page >= (history.data?.pagination?.totalPages ?? 0)} onClick={() => setPage(page + 1)}>Lịch sử trang sau</button></div>}
  </section>
}

function EvidenceTable({ report, resource, title, columns, query, onActivity }) {
  const [page, setPage] = useState(1)
  const context = useApiQuery(`crop-evidence:${report.id}:${resource}:${JSON.stringify(query)}:${page}`, signal => api.request(`/api/crop-condition-reports/${report.id}/${resource}`, { query: { ...query, page }, signal }))
  return <section><h3>{title}</h3><ApiState loading={context.loading} error={context.error} reload={context.reload} />
    {!context.loading && !context.error && !context.data?.items?.length && <p>Chưa có dữ liệu trong phạm vi này.</p>}
    <DataTable caption={title} rows={context.data?.items ?? []} loading={context.loading} columns={onActivity ? [...columns,
      { key: 'imageCount', header: "Bằng chứng", render: (count, row) => count > 0 ? <button onClick={() => onActivity(row.id)}>Xem ảnh hoạt động #{row.id}</button> : "Chưa có ảnh" },
    ] : columns} footer={(context.data?.pagination?.totalItems ?? 0) > 0 && <TablePagination page={page} totalPages={context.data?.pagination?.totalPages} pageSize={context.data?.pagination?.pageSize} totalItems={context.data?.pagination?.totalItems} onPageChange={setPage} disabled={context.loading} label={`${title} phân trang`} />} />
  </section>
}

export default function CropSupportEvidence({ report }) {
  const [from, setFrom] = useState('')
  const [to, setTo] = useState('')
  const [channel, setChannel] = useState('')
  const [query, setQuery] = useState({})
  const [error, setError] = useState('')
  const [activityId, setActivityId] = useState(null)
  const images = useApiQuery(`crop-activity-images:${report.id}:${activityId}`, signal => api.request(`/api/crop-condition-reports/${report.id}/care-activities/${activityId}/images`, { signal }), activityId !== null)
  const defaultRange = report.observedAt ? `${displayTime(new Date(new Date(report.observedAt).getTime() - 7 * 86400000).toISOString())} – ${displayTime(new Date(new Date(report.observedAt).getTime() + 86400000).toISOString())}` : null
  function filter(event) {
    event.preventDefault(); setError('')
    if (Boolean(from) !== Boolean(to) || from && (new Date(to) < new Date(from) || new Date(to) - new Date(from) > 31 * 86400000)) { setError("Chọn đủ ngày bắt đầu và kết thúc, đúng thứ tự, cách nhau tối đa 31 ngày."); return }
    setQuery({ ...(from ? { from: new Date(from).toISOString(), to: new Date(to).toISOString() } : {}), ...(channel ? { sensorChannelId: Number(channel) } : {}) }); setActivityId(null)
  }
  return <section><h3>Phạm vi bằng chứng</h3>
    <p>Kênh đo hiện tại trong nông trại #{report.farmId}{report.zoneId ? `, khu vực #${report.zoneId}` : ''}. {query.from ? `Khoảng thời gian: ${displayTime(query.from)} – ${displayTime(query.to)}.` : defaultRange ? `Khoảng thời gian quan sát: ${defaultRange} (từ 7 ngày trước đến 1 ngày sau).` : "Chưa ghi thời điểm phát hiện: hiển thị toàn bộ lịch sử có sẵn của báo cáo cũ."}</p>
    <p>Ngày trong nhật ký được so sánh theo UTC. Số đo không hợp lệ được đánh dấu lỗi; dữ liệu thiếu không được suy diễn.</p>
    <form onSubmit={filter}><label>Bằng chứng từ (giờ địa phương)<input type="datetime-local" value={from} onChange={e => setFrom(e.target.value)} /></label>
      <label>Bằng chứng đến (giờ địa phương)<input type="datetime-local" value={to} onChange={e => setTo(e.target.value)} /></label>
      <label>Kênh đo đính kèm<select value={channel} onChange={e => setChannel(e.target.value)}><option value="">Tất cả kênh đo đính kèm</option>
        {(report.sensorChannelIds ?? []).map(id => <option key={id} value={id}>Kênh đo #{id}</option>)}</select></label>
      <button>Áp dụng khoảng thời gian</button><button type="button" onClick={() => { setFrom(''); setTo(''); setChannel(''); setQuery({}); setError('') }}>Đặt lại khoảng thời gian</button>
      {error && <p role="alert">{error}</p>}
    </form>
    <EvidenceTable key={`readings:${JSON.stringify(query)}`} report={report} resource="sensor-readings" title="Số đo cảm biến liên quan" query={query} columns={[
      { key: 'channelCode', header: "Kênh đo" }, { key: 'value', header: "Giá trị", render: (value, row) => value == null ? "Chưa ghi nhận" : row.isValid ? value : `Số đo không hợp lệ (${value})` },
      { key: 'unit', header: "Đơn vị", render: value => value ?? "Chưa xác định" }, { key: 'measuredAt', header: "Đã đo", render: displayTime },
      { key: 'isValid', header: "Chất lượng", render: (value, row) => value ? "Hợp lệ" : `Lỗi: ${row.qualityStatus ?? "Chưa chỉ định"}` },
    ]} />
    <EvidenceTable key={`alerts:${JSON.stringify(query)}`} report={report} resource="alerts" title="Cảnh báo liên quan" query={query} columns={[
      { key: 'type', header: "Loại" }, { key: 'severity', header: "Mức độ" }, { key: 'status', header: "Trạng thái" }, { key: 'message', header: "Nội dung" },
      { key: 'triggeredValue', header: "Giá trị", render: value => value ?? "Chưa xác định" }, { key: 'openedAt', header: "Đã mở", render: displayTime },
    ]} />
    {report.cropSeasonId ? <EvidenceTable key={`care:${JSON.stringify(query)}`} report={report} resource="care-activities" title="Nhật ký chăm sóc mùa vụ liên kết" query={query} onActivity={setActivityId} columns={[
      { key: 'date', header: "Ngày" }, { key: 'type', header: "Hoạt động" }, { key: 'description', header: "Mô tả" }, { key: 'notes', header: "Ghi chú" },
    ]} /> : <p>Chưa liên kết mùa vụ nên chưa có nhật ký chăm sóc.</p>}
    {activityId && <section><h4>Bằng chứng hoạt động #{activityId}</h4><ApiState loading={images.loading} error={images.error} reload={images.reload} />
      <EvidenceImages images={images.data ?? []} /><button onClick={() => setActivityId(null)}>Đóng ảnh hoạt động</button></section>}
  </section>
}

export function FollowUpActivityPicker({ seasonId, value, onChange }) {
  const [page, setPage] = useState(1)
  // The reporter uses their existing season access; later care can be outside the symptom window.
  const rows = useApiQuery(`follow-up-activities:${seasonId}:${page}`, signal => api.request(`/api/crop-seasons/${seasonId}/activities`, { query: { page }, signal }))
  return <div><ApiState loading={rows.loading} error={rows.error} reload={rows.reload} />
    <label>Hoạt động chăm sóc liên kết (không bắt buộc)<select value={value} onChange={e => onChange(e.target.value)}><option value="">Không liên kết hoạt động</option>
      {value && !rows.data?.items?.some(row => String(row.id) === value) && <option value={value}>Hoạt động #{value}</option>}
      {(rows.data?.items ?? []).map(row => <option key={row.id} value={row.id}>#{row.id} · {row.date} · {row.description}</option>)}</select></label>
    <button type="button" disabled={page === 1} onClick={() => setPage(page - 1)}>Hoạt động trang trước</button>
    <button type="button" disabled={page >= (rows.data?.pagination?.totalPages ?? 0)} onClick={() => setPage(page + 1)}>Hoạt động trang sau</button>
  </div>
}
