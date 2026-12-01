import { displayStatus } from '../../utils/vietnamese.js'
import { useState } from 'react'
import { api } from '../../services/api'
import { useApiQuery } from '../../services/api/useApiQuery'
import ApiState from './ApiState'
import { readPaper } from '../../utils/paperEvidence'
export default function ServiceSupplyPanel({ job, plan, canWork, canReview, onUpdated, children }) {
  const path = `/api/service-jobs/${job.id}/supply-requests`
  const query = useApiQuery(`${path}:${job.revision}`, signal => api.request(path, { signal }))
  const [note, setNote] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [blocked, setBlocked] = useState(false)
  const open = ['IN_PROGRESS', 'REWORK'].includes(job.status)
  const disabled = busy || blocked || query.loading || !!query.error
  const needsMaterials = plan?.handlingType === 'REPLACEMENT' || !!(plan?.uavId || plan?.sensorNodeId || plan?.gatewayId) || (readPaper(plan?.priceLinesJson) ?? []).some(line => ['DEVICE', 'COMPONENT'].includes(line.kind ?? 'COMPONENT'))
  const consent = Number(plan?.totalVnd ?? 0) === 0 || !!(plan?.ownerApprovedAt && plan?.ownerApprovedById)
  const current = query.data?.find(x => x.planId === plan?.id && ['REQUESTED', 'APPROVED', 'RECEIVED', 'CONSUMED'].includes(x.status))
  async function act(endpoint, body) {
    if (disabled) return
    if (!note.trim()) { setError('Nhập ghi chú trước khi tiếp tục.'); return }
    setBusy(true); setError('')
    try { const rows = await api.request(endpoint, { method: 'POST', body: { expectedRevision: job.revision, note: note.trim(), ...body } }); query.replaceData(rows); setBlocked(true); onUpdated(await api.request(`/api/service-jobs/${job.id}`)) }
    catch (err) { setError(err.message); if (err.status === 409) setBlocked(true) } finally { setBusy(false) }
  }
  async function reloadLatest() {
    setBusy(true)
    try { onUpdated(await api.request(`/api/service-jobs/${job.id}`)); query.reload(); setBlocked(false); setError('') }
    catch (err) { setError(err.message) } finally { setBusy(false) }
  }
  return <section aria-label="Cấp và nhận vật tư"><h3>Cấp và nhận vật tư</h3><ApiState {...query} reload={query.reload} />
    {query.data?.map(row => <article key={row.id}><strong>Yêu cầu #{row.id} · {displayStatus(row.status)} · phương án #{row.planId}</strong><p>{row.note} {row.reviewNote}</p><p>Phiên bản {row.plan?.version ?? '—'} · Thiết bị: {row.plan?.deviceCode ?? "Chưa có số sê-ri"} · Kỹ thuật viên #{row.technicianId}</p>
      <ul>{row.lines.map(l => <li key={l.id}>{l.name}: đề nghị {l.requested}, duyệt {l.approved}, nhận {l.received}, dùng {l.used}</li>)}</ul>
      {canReview && open && plan?.status === 'APPROVED' && row.planId === plan.id && row.status === 'REQUESTED' && <><button disabled={disabled} onClick={() => act(`${path}/${row.id}/review`, { approve: true })}>Duyệt cấp vật tư</button><button disabled={disabled} onClick={() => act(`${path}/${row.id}/review`, { approve: false })}>Từ chối cấp</button></>}
      {canWork && open && consent && plan?.status === 'APPROVED' && row.planId === plan.id && row.technicianId === job.technicianId && row.status === 'APPROVED' && <button disabled={disabled} onClick={() => act(`${path}/${row.id}/receive`, { approve: true })}>Xác nhận đã nhận đủ</button>}
      {canReview && ['REQUESTED', 'APPROVED', 'RECEIVED'].includes(row.status) && row.lines.every(l => !l.used) && <button disabled={disabled} onClick={() => act(`${path}/${row.id}/return`, { approve: true })}>Xác nhận thu hồi / hủy cấp</button>}
    </article>)}
    {(canWork || canReview) && <label>Ghi chú vật tư<textarea maxLength={2000} value={note} onChange={e => setNote(e.target.value)} /></label>}
    {canWork && open && consent && plan?.status === 'APPROVED' && needsMaterials && !current && <button disabled={disabled} onClick={() => act(path, { planId: plan.id })}>Yêu cầu vật tư theo phương án</button>}
    {!query.loading && !query.error && query.data?.length === 0 && <p>Chưa có yêu cầu vật tư.</p>}
    <p>Duyệt phương án không thay thế duyệt cấp vật tư. Mỗi yêu cầu được cấp/nhận toàn bộ; chỉ thu hồi vật tư chưa dùng.</p>
    {error && <p role="alert">{error}</p>}
    {blocked && <button disabled={busy} onClick={reloadLatest}>Tải lại công việc và vật tư trước khi tiếp tục</button>}
    {children?.({ ...query, loading: query.loading || busy, blocked })}
  </section>
}
