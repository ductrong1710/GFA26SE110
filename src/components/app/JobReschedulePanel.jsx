import { displayStatus } from '../../utils/vietnamese.js'
import JobReturnVisitForm from './JobReturnVisitForm'
import { useState } from 'react'
import { api } from '../../services/api'
import { useApiQuery } from '../../services/api/useApiQuery'
import { displayTime, vietnamDateTimeInput } from '../../utils/display'
import { serviceSchedule } from '../../utils/serviceSchedule'
import { readPaper } from '../../utils/paperEvidence'
import EvidenceImages from './EvidenceImages'
import ApiState from './ApiState'

function Schedule({ at, end, departure, returning }) {
  return <p>Ngày giờ đi: {displayTime(departure)} · Đến: {displayTime(at)} · Hoàn tất: {displayTime(end)} · Về: {displayTime(returning)}</p>
}
function Review({ row, job, path, onUpdated, reload }) {
  const [values, setValues] = useState({ scheduledAt: '', scheduledEndAt: '', departureAt: '', returnAt: '' })
  const [note, setNote] = useState('')
  const [showSlots, setShowSlots] = useState(false)
  const [busy, setBusy] = useState(false)
  const [blocked, setBlocked] = useState(false)
  const [error, setError] = useState('')
  const slots = useApiQuery(`${path}:${row.id}:suggestions:${job.revision}`, signal => api.request(`${path}/${row.id}/suggestions`, { signal }), showSlots)
  const interval = serviceSchedule(values)
  const tooEarly = interval.dates && Date.parse(interval.dates.scheduledAt) < Date.parse(row.earliestAt)
  async function decide(approve) {
    if (busy || blocked) return
    if (!note.trim()) { setError("Nhập lý do xét duyệt."); return }
    if (approve && (interval.error || tooEarly)) { setError(interval.error ?? "Thời điểm đến phải bằng hoặc sau thời điểm sớm nhất có thể quay lại."); return }
    setBusy(true); setError('')
    try {
      await api.request(`${path}/${row.id}/review`, { method: 'POST', body: { expectedRevision: job.revision, approve, note: note.trim(), ...(approve && interval.dates) } })
      setBlocked(true)
      onUpdated(await api.request(path.replace('/reschedule-requests', ''))); reload()
    } catch (cause) { setError(cause.message); if (cause.status === 409) setBlocked(true) } finally { setBusy(false) }
  }
  async function refresh() {
    setBusy(true)
    try { onUpdated(await api.request(path.replace('/reschedule-requests', ''))); reload(); slots.reload(); setBlocked(false); setError('') }
    catch (cause) { setError(cause.message) } finally { setBusy(false) }
  }
  return <section aria-label={`Duyệt lịch quay lại ${row.id}`}>
    <p>Lịch gợi ý chưa được giữ chỗ. Hệ thống kiểm tra lại khi duyệt. Thời gian theo giờ Việt Nam (UTC+7).</p>
    <button disabled={busy || blocked} onClick={() => { setShowSlots(true); slots.reload() }}>Gợi ý lịch quay lại</button>
    <ApiState loading={slots.loading} error={slots.error} reload={slots.reload} />
    {slots.data && <><p>{slots.data.message}</p>{slots.data.slots.map((slot, index) => <button key={slot.scheduledAt} disabled={busy || blocked} onClick={() => setValues(Object.fromEntries(Object.keys(values).map(k => [k, vietnamDateTimeInput(slot[k])])))}>Chọn lịch gợi ý {index + 1}: {displayTime(slot.scheduledAt)}</button>)}</>}
    <fieldset disabled={busy || blocked}><legend>Lịch mới đề xuất</legend>
      {Object.entries({ departureAt: "Ngày giờ đi mới", scheduledAt: "Ngày giờ đến mới", scheduledEndAt: "Ngày giờ hoàn tất mới", returnAt: "Ngày giờ về mới" }).map(([name, label]) => <label key={name}>{label}<input type="datetime-local" value={values[name]} onChange={e => setValues({ ...values, [name]: e.target.value })} /></label>)}
      <label>Lý do duyệt lịch quay lại<textarea maxLength={2000} value={note} onChange={e => setNote(e.target.value)} /></label>
      <button disabled={!!interval.error || tooEarly || !note.trim()} onClick={() => decide(true)}>Duyệt lịch quay lại</button>
      <button onClick={() => decide(false)}>Từ chối lịch quay lại</button>
    </fieldset>
    {values.scheduledAt && interval.error && <p role="status">{interval.error}</p>}
    {tooEarly && <p role="alert">Thời điểm đến phải bằng hoặc sau thời điểm sớm nhất có thể quay lại.</p>}
    {error && <p role="alert">{error}</p>}
    {blocked && <><p>Chưa thể quyết định. Tải lại trước khi xét duyệt; bản nháp được giữ khi yêu cầu còn chờ xử lý.</p><button disabled={busy} onClick={refresh}>Tải lại lịch quay lại và công việc</button></>}
  </section>
}
export default function JobReschedulePanel({ resource, job, canReview, canRequest = false, onUpdated }) {
  const path = `/api/${resource}/${job.id}/reschedule-requests`
  const query = useApiQuery(`${path}:${job.revision}`, signal => api.request(path, { signal }))
  const [refreshError, setRefreshError] = useState('')
  const pending = query.data?.some(row => row.status === 'PENDING')
  async function refreshJob() {
    try { onUpdated(await api.request(`/api/${resource}/${job.id}`)); query.reload(); setRefreshError('') }
    catch (cause) { setRefreshError(cause.message); throw cause }
  }
  const open = ['ASSIGNED', 'ACCEPTED', 'IN_PROGRESS', 'REWORK'].includes(job.status)
  return <section aria-label="Lịch quay lại"><h3>Lịch quay lại</h3><ApiState loading={query.loading} error={query.error} reload={query.reload} />
    {refreshError && <><p role="alert">{refreshError}</p><button onClick={() => refreshJob().catch(() => {})}>Tải lại công việc sau yêu cầu quay lại</button></>}
    {pending && <p role="status">Lịch quay lại đang chờ quản trị viên duyệt. Chưa thể báo hoàn tất trước khi được xử lý.</p>}
    {canRequest && open && !pending && !query.loading && !query.error && query.data && job.latestPlan?.status !== 'EXECUTED' && <JobReturnVisitForm key={`${job.id}:${job.revision}`} job={job} path={path} onCreated={query.replaceData} onReload={refreshJob} />}
    {canRequest && job.latestPlan?.status === 'EXECUTED' && <p>Gửi báo cáo công việc đã thực hiện trước khi yêu cầu lượt quay lại khác.</p>}
    {query.data?.length === 0 && <p>Chưa có yêu cầu quay lại.</p>}
    {query.data?.map(row => <article key={row.id}><h4>Yêu cầu #{row.id} · {displayStatus(row.status)}</h4><p>{row.reason}</p>
      <p>Kỹ thuật viên #{row.technicianId} · Đã yêu cầu {displayTime(row.createdAt)} · Có thể quay lại sớm nhất: {displayTime(row.earliestAt)}</p>
      <EvidenceImages images={readPaper(row.evidenceJson) ?? []} />
      <h5>Lịch ban đầu</h5><Schedule at={row.oldScheduledAt} end={row.oldScheduledEndAt} departure={row.oldDepartureAt} returning={row.oldReturnAt} />
      {row.status === 'APPROVED' && <><h5>Lịch đã duyệt</h5><Schedule at={row.scheduledAt} end={row.scheduledEndAt} departure={row.departureAt} returning={row.returnAt} /></>}
      {row.reviewedAt && <p>Người duyệt #{row.reviewedById} lúc {displayTime(row.reviewedAt)}: {row.reviewNote}</p>}
      {canReview && row.status === 'PENDING' && <Review row={row} job={job} path={path} onUpdated={onUpdated} reload={query.reload} />}
    </article>)}
  </section>
}
