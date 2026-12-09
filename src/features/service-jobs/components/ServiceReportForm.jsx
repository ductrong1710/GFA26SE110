import { useState } from 'react'
import { api } from '../../../shared/api'
import { PaperGroup } from '../../../shared/components/PaperEvidence'
import ConsultationDraftGuard from '../../consultations/components/ConsultationDraftGuard'
import EvidenceImages from '../../../shared/components/EvidenceImages'

export default function ServiceReportForm({ job, onSaved, available = true, needsRefresh = false, onConflict }) {
  const [draft, setDraft] = useState({ cause: '', work: '', components: '', testResults: '', notes: '', connectivityPassed: '', operationPassed: '', images: [], signedHandover: [] })
  const [pending, setPending] = useState(false)
  const [readingImages, setReadingImages] = useState(false)
  const [error, setError] = useState('')
  const [receipt, setReceipt] = useState(null)
  const [conflictedDraft, setConflictedDraft] = useState(false)
  const field = name => ({ value: draft[name], onChange: event => setDraft(value => ({ ...value, [name]: event.target.value })) })
  async function submit(event) {
    event.preventDefault(); if (pending || readingImages || receipt || needsRefresh || !available) return
    setPending(true); setError('')
    try {
      const report = await api.request(`/api/service-jobs/${job.id}/reports`, { method: 'POST', toastMessage: 'Đã gửi báo cáo dịch vụ.', body: { ...draft, expectedRevision: job.revision,
        connectivityPassed: draft.connectivityPassed === 'true', operationPassed: draft.operationPassed === 'true' } })
      setReceipt(report.id); onSaved(report)
    } catch (err) {
      if (err.status === 409 && onConflict) {
        setConflictedDraft(true)
        onConflict(err)
      }
      else setError(err.message)
    } finally { setPending(false) }
  }
  if (!available && !conflictedDraft) return null
  return <section aria-label="Báo cáo dịch vụ của kỹ thuật viên">
    <ConsultationDraftGuard isDirty={() => !receipt && Object.values(draft).some(value => value.length > 0)}
      title="Báo cáo dịch vụ chưa gửi" busy={pending || readingImages} />
    {error && <p role="alert">{error}</p>}
    {!available && <p>Bản nháp được giữ để đối chiếu. Công việc hiện chưa cho phép gửi báo cáo.</p>}
    {receipt ? <p role="status">Báo cáo #{receipt} đã gửi. Đang chờ xác nhận nghiệm thu.</p>
      : <form className="management-form" onSubmit={submit}><fieldset disabled={pending || readingImages || needsRefresh || !available} className="management-form"><legend>Báo cáo dịch vụ</legend>
        {[['cause', 'Nguyên nhân'], ['work', 'Công việc đã thực hiện'], ['components', 'Linh kiện đã sử dụng'], ['testResults', 'Kết quả kiểm tra'], ['notes', 'Ghi chú']].map(([name, label]) =>
          <label key={name}>{label}<textarea required maxLength={name === 'testResults' ? 2000 : 4000} {...field(name)} /></label>)}
        <p>Nhập “Không có” nếu không sử dụng linh kiện.</p>
        {[['connectivityPassed', 'Kết nối'], ['operationPassed', 'Vận hành']].map(([name, label]) =>
          <label key={name}>{label}<select required {...field(name)}><option value="">Chọn kết quả</option><option value="true">Đạt</option><option value="false">Thất bại</option></select></label>)}
        <EvidenceImages images={draft.images} onChange={images => setDraft(value => ({ ...value, images }))} onBusyChange={setReadingImages} />
        {job.electronicAcceptance && [draft.connectivityPassed, draft.operationPassed].includes('false') && <p role="alert">Kiểm tra kết nối và vận hành phải đạt trước khi gửi báo cáo điện tử.</p>}
        {!job.electronicAcceptance && <PaperGroup label="Biên bản bàn giao dịch vụ đã ký" images={draft.signedHandover} onBusyChange={setReadingImages} onChange={signedHandover => setDraft(value => ({ ...value, signedHandover }))} />}
        <button type="submit" disabled={job.electronicAcceptance ? draft.connectivityPassed !== 'true' || draft.operationPassed !== 'true' : !draft.signedHandover.length}>Gửi báo cáo dịch vụ</button>
      </fieldset></form>}
  </section>
}
