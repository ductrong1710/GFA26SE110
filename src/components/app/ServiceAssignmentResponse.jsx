import { displayStatus } from '../../utils/vietnamese.js'
import { useRef, useState } from 'react'
import { api } from '../../services/api'
import { displayTime } from '../../utils/display'

export default function ServiceAssignmentResponse({ job, technicianId, onResponded, onReload, onUnavailable }) {
  const [note, setNote] = useState('')
  const [busy, setBusy] = useState(false)
  const [blocked, setBlocked] = useState(false)
  const [error, setError] = useState('')
  const sending = useRef(false)
  const attempt = job.currentAssignment ?? job.assignments?.find(x => x.isCurrent)
  const eligible = job.status === 'ASSIGNED' && job.technicianId === technicianId && attempt?.isCurrent && attempt.technicianId === technicianId && attempt.decision === 'PENDING'
  async function respond(action) {
    if (sending.current || blocked || !eligible || !['accept', 'reject'].includes(action)) return
    if (Array.isArray(job.assignmentActions) && !job.assignmentActions.includes(action.toUpperCase())) return
    if (!note.trim()) { setError('Nhập lý do hoặc ghi chú trước khi phản hồi.'); return }
    sending.current = true; setBusy(true); setError('')
    try {
      await api.request(`/api/service-jobs/${job.id}/assignments/${attempt.id}/${action}`, { method: 'POST', body: { expectedRevision: job.revision, note: note.trim() } })
      setBlocked(true)
      onResponded(action === 'accept')
    } catch (err) {
      setError(err.message)
      if ([403, 404].includes(err.status)) { setBlocked(true); onUnavailable?.() }
      else if (err.status === 409) setBlocked(true)
    } finally { sending.current = false; setBusy(false) }
  }
  if (!eligible) return <p>Không có lượt phân công hiện hành để phản hồi. Tải lại công việc nếu thông tin vừa thay đổi.</p>
  const allowed = action => !Array.isArray(job.assignmentActions) || job.assignmentActions.includes(action)
  return <section aria-label="Phản hồi phân công">
    <h3>Phản hồi phân công #{attempt.sequence}</h3>
    <p>{displayStatus(job.type)} · Thiết bị {job.deviceCode} · Nông trại #{job.farmId}</p>
    <p>{job.description}</p><p>{job.installationLocation}</p>
    <p>Đi: {displayTime(attempt.departureAt)} · Đến sửa: {displayTime(attempt.scheduledAt)} · Xong: {displayTime(attempt.scheduledEndAt)} · Về: {displayTime(attempt.returnAt)}</p>
    <p>Ghi chú phân công: {attempt.note}</p>
    <fieldset disabled={busy || blocked}><legend>Phản hồi phân công</legend>
      <label>Lý do / ghi chú<textarea required maxLength={2000} value={note} onChange={e => setNote(e.target.value)} /></label>
      <button type="button" disabled={!allowed('ACCEPT')} onClick={() => respond('accept')}>Nhận việc</button>
      <button type="button" disabled={!allowed('REJECT')} onClick={() => respond('reject')}>Từ chối việc</button>
      <p>Từ chối sẽ loại bạn khỏi các lần phân công tiếp theo của cùng công việc. Nhận việc chưa phải bắt đầu thực hiện.</p>
    </fieldset>
    {busy && <p role="status">Đang gửi phản hồi…</p>}
    {error && <p role="alert">{error}</p>}
    {blocked && error && onReload && <button type="button" disabled={busy} onClick={onReload}>Tải lại phân công trước khi phản hồi</button>}
  </section>
}
