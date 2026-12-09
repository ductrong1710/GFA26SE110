import { useState } from 'react'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { displayTime } from '../../../shared/utils/display'
import { alertTypeLabels, cultivationActivityLabels, cropConsultationLabels, displayAlertMessage } from '../../../shared/constants/operationLabels'
import { getStatusLabel } from '../../../shared/ui/uiState'
import ApiState from '../../../shared/components/ApiState'
import EvidenceImages from '../../../shared/components/EvidenceImages'
import { DataTable, TablePagination } from '../../../shared/ui'

export function CropHistoryEntry({ update }) {
  return <article>
    <p><strong>{cropConsultationLabels[update.action] ?? getStatusLabel(update.action)}</strong> · Người dùng #{update.userId} · {displayTime(update.createdAt)}</p>
    <p style={{ whiteSpace: 'pre-wrap' }}>{update.content}</p>
    {update.followUpType && <p>Phản hồi: {update.followUpType}</p>}
    {update.assignedEngineerId && <p>Đã phân công cho kỹ sư #{update.assignedEngineerId}</p>}
    {update.cultivationActivityId && <p>Đã liên kết hoạt động chăm sóc #{update.cultivationActivityId}</p>}
    {update.referralType === 'DEVICE_INCIDENT' && <p>Chuyển tiếp sự cố thiết bị (MF-03): {update.deviceIncidentId ? `sự cố #${update.deviceIncidentId}` : 'chờ chủ nông trại báo cáo sự cố'}</p>}
    {update.referralType === 'UAV_VIDEO' && <p>Đã yêu cầu quay video. Dịch vụ MF-02 đang chờ tích hợp và kỹ sư vẫn có thể tư vấn trực tiếp.</p>}
    {update.recommendSiteSurvey && <p>Đã đề xuất khảo sát tại vườn.</p>}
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
    {report.historyCount > 20 && <div><p>Hiển thị cập nhật mới nhất trước.</p><button disabled={page === 1 || history.loading} onClick={() => setPage(page - 1)}>Trang lịch sử trước</button>
      <span> Trang {page} </span><button disabled={history.loading || page >= (history.data?.pagination?.totalPages ?? 0)} onClick={() => setPage(page + 1)}>Trang lịch sử sau</button></div>}
  </section>
}

function EvidenceTable({ report, resource, title, columns, query, onActivity }) {
  const [page, setPage] = useState(1)
  const context = useApiQuery(`crop-evidence:${report.id}:${resource}:${JSON.stringify(query)}:${page}`, signal => api.request(`/api/crop-condition-reports/${report.id}/${resource}`, { query: { ...query, page }, signal }))
  return <section><h3>{title}</h3><ApiState loading={context.loading} error={context.error} reload={context.reload} />
    {!context.loading && !context.error && !context.data?.items?.length && <p>Chưa có dữ liệu trong phạm vi đã chọn.</p>}
    <DataTable caption={title} rows={context.data?.items ?? []} loading={context.loading} columns={onActivity ? [...columns,
      { key: 'imageCount', header: 'Minh chứng', render: (count, row) => count > 0 ? <button onClick={() => onActivity(row.id)}>Xem ảnh của hoạt động #{row.id}</button> : 'Chưa ghi nhận hình ảnh' },
    ] : columns} footer={(context.data?.pagination?.totalItems ?? 0) > 0 && <TablePagination page={page} totalPages={context.data?.pagination?.totalPages} pageSize={context.data?.pagination?.pageSize} totalItems={context.data?.pagination?.totalItems} onPageChange={setPage} disabled={context.loading} label={`Phân trang ${title}`} />} />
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
    if (Boolean(from) !== Boolean(to) || from && (new Date(to) < new Date(from) || new Date(to) - new Date(from) > 31 * 86400000)) { setError('Chọn ngày bắt đầu và kết thúc theo đúng thứ tự, cách nhau tối đa 31 ngày.'); return }
    setQuery({ ...(from ? { from: new Date(from).toISOString(), to: new Date(to).toISOString() } : {}), ...(channel ? { sensorChannelId: Number(channel) } : {}) }); setActivityId(null)
  }
  return <section><h3>Phạm vi minh chứng</h3>
    <p>Kênh đo hiện có tại nông trại #{report.farmId}{report.zoneId ? `, khu vực #${report.zoneId}` : ''}. {query.from ? `Khoảng thời gian: ${displayTime(query.from)} – ${displayTime(query.to)}.` : defaultRange ? `Khoảng quan sát: ${defaultRange} (từ 7 ngày trước đến 1 ngày sau).` : 'Báo cáo cũ chưa ghi thời điểm quan sát. Đang hiển thị toàn bộ lịch sử hiện có.'}</p>
    <p>Ngày trong nhật ký được đối chiếu theo giờ UTC. Kết quả đo sai được đánh dấu lỗi, dữ liệu thiếu được ghi là chưa xác định.</p>
    <form onSubmit={filter}><label>Minh chứng từ (giờ địa phương)<input type="datetime-local" value={from} onChange={e => setFrom(e.target.value)} /></label>
      <label>Minh chứng đến (giờ địa phương)<input type="datetime-local" value={to} onChange={e => setTo(e.target.value)} /></label>
      <label>Kênh đo đính kèm<select value={channel} onChange={e => setChannel(e.target.value)}><option value="">Tất cả kênh đo đính kèm</option>
        {(report.sensorChannelIds ?? []).map(id => <option key={id} value={id}>Kênh đo #{id}</option>)}</select></label>
      <button>Áp dụng khoảng thời gian</button><button type="button" onClick={() => { setFrom(''); setTo(''); setChannel(''); setQuery({}); setError('') }}>Đặt lại khoảng thời gian</button>
      {error && <p role="alert">{error}</p>}
    </form>
    <EvidenceTable key={`readings:${JSON.stringify(query)}`} report={report} resource="sensor-readings" title="Kết quả đo hỗ trợ đánh giá" query={query} columns={[
      { key: 'channelCode', header: 'Kênh đo' }, { key: 'value', header: 'Giá trị', render: (value, row) => value == null ? 'Chưa ghi nhận' : row.isValid ? value : `Kết quả đo không hợp lệ (${value})` },
      { key: 'unit', header: 'Đơn vị', render: value => value ?? 'Không xác định' }, { key: 'measuredAt', header: 'Thời điểm đo', render: displayTime },
      { key: 'isValid', header: 'Chất lượng dữ liệu', render: (value, row) => value ? 'Hợp lệ' : `Lỗi: ${row.qualityStatus ?? 'Chưa xác định'}` },
    ]} />
    <EvidenceTable key={`alerts:${JSON.stringify(query)}`} report={report} resource="alerts" title="Cảnh báo liên quan" query={query} columns={[
      { key: 'type', header: 'Loại', render: type => alertTypeLabels[type] ?? 'Cảnh báo' },
      { key: 'severity', header: 'Mức độ', render: getStatusLabel }, { key: 'status', header: 'Trạng thái', render: getStatusLabel },
      { key: 'message', header: 'Nội dung', render: displayAlertMessage },
      { key: 'triggeredValue', header: 'Giá trị', render: value => value ?? 'Không xác định' }, { key: 'openedAt', header: 'Thời điểm mở', render: displayTime },
    ]} />
    {report.cropSeasonId ? <EvidenceTable key={`care:${JSON.stringify(query)}`} report={report} resource="care-activities" title="Nhật ký chăm sóc của mùa vụ liên kết" query={query} onActivity={setActivityId} columns={[
      { key: 'date', header: 'Ngày' }, { key: 'type', header: 'Hoạt động', render: type => cultivationActivityLabels[type] ?? 'Không xác định' }, { key: 'description', header: 'Mô tả' }, { key: 'notes', header: 'Ghi chú' },
    ]} /> : <p>Chưa liên kết mùa vụ nên chưa có nhật ký chăm sóc.</p>}
    {activityId && <section><h4>Minh chứng của hoạt động #{activityId}</h4><ApiState loading={images.loading} error={images.error} reload={images.reload} />
      <EvidenceImages images={images.data ?? []} /><button onClick={() => setActivityId(null)}>Đóng ảnh hoạt động</button></section>}
  </section>
}

export function FollowUpActivityPicker({ seasonId, value, onChange }) {
  const [page, setPage] = useState(1)
  // The reporter uses their existing season access; later care can be outside the symptom window.
  const rows = useApiQuery(`follow-up-activities:${seasonId}:${page}`, signal => api.request(`/api/crop-seasons/${seasonId}/activities`, { query: { page }, signal }))
  return <div><ApiState loading={rows.loading} error={rows.error} reload={rows.reload} />
    <label>Hoạt động chăm sóc liên kết (tùy chọn)<select value={value} onChange={e => onChange(e.target.value)}><option value="">Chưa liên kết hoạt động</option>
      {value && !rows.data?.items?.some(row => String(row.id) === value) && <option value={value}>Hoạt động #{value}</option>}
      {(rows.data?.items ?? []).map(row => <option key={row.id} value={row.id}>#{row.id} · {row.date} · {row.description}</option>)}</select></label>
    <button type="button" disabled={page === 1} onClick={() => setPage(page - 1)}>Danh sách hoạt động trước</button>
    <button type="button" disabled={page >= (rows.data?.pagination?.totalPages ?? 0)} onClick={() => setPage(page + 1)}>Danh sách hoạt động tiếp theo</button>
  </div>
}
