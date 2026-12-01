import { useState } from 'react'
import { api } from '../../services/api'
import { parseVietnamDateTime } from '../../utils/display'
import { PaperGroup } from './PaperEvidence'

export default function JobReturnVisitForm({ job, path, onCreated, onReload }) {
  const [reason, setReason] = useState('')
  const [earliest, setEarliest] = useState('')
  const [evidence, setEvidence] = useState([])
  const [reading, setReading] = useState(false)
  const [busy, setBusy] = useState(false)
  const [blocked, setBlocked] = useState(false)
  const [error, setError] = useState('')
  async function submit(e) {
    e.preventDefault(); if (busy || reading || blocked) return
    const at = parseVietnamDateTime(earliest)
    const limit = new Date(); limit.setUTCFullYear(limit.getUTCFullYear() + 1)
    if (!reason.trim() || !evidence.length || !Number.isFinite(at.getTime()) || at <= new Date() || at > limit) { setError("Mô tả thiết bị thiếu hoặc hỏng, đính kèm bằng chứng và chọn thời gian quay lại trong vòng một năm tới."); return }
    setBusy(true); setError('')
    try {
      const rows = await api.request(path, { method: 'POST', body: { expectedRevision: job.revision, reason: reason.trim(), earliestAt: at.toISOString(), evidence } })
      setBlocked(true); onCreated(rows)
      await onReload()
    } catch (cause) { setError(cause.message); if ([403, 404, 409].includes(cause.status)) setBlocked(true) } finally { setBusy(false) }
  }
  return <form aria-label="Yêu cầu quay lại" onSubmit={submit}><fieldset disabled={busy || reading || blocked}>
    <legend>Báo thiết bị thiếu hoặc hỏng</legend>
    <p>Ghi mã thiết bị, số sê-ri và bộ phận còn thiếu. Lịch chính thức chỉ đổi sau khi quản trị viên phê duyệt.</p>
    <label>Thiết bị thiếu hoặc hỏng và lý do<textarea required maxLength={2000} value={reason} onChange={e => setReason(e.target.value)} /></label>
    <label>Thời gian sớm nhất có thể quay lại (giờ Việt Nam)<input type="datetime-local" required value={earliest} onChange={e => setEarliest(e.target.value)} /></label>
    <PaperGroup label="Bằng chứng thiết bị thiếu hoặc hỏng" images={evidence} onChange={setEvidence} onBusyChange={setReading} />
    <button disabled={!evidence.length}>Gửi yêu cầu quay lại</button>
  </fieldset>{error && <p role="alert">{error}</p>}
    {blocked && <button type="button" disabled={busy} onClick={onReload}>Tải lại công việc và lịch quay lại; bỏ bản nháp yêu cầu</button>}
  </form>
}
