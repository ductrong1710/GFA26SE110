import { useState } from 'react'
import { api } from '../../services/api'
import { useApiQuery } from '../../services/api/useApiQuery'
import ApiState from './ApiState'
import { PaperGroup } from './PaperEvidence'
import EvidenceImages from './EvidenceImages'

export default function ServiceReportForm({ job, plan, onSaved, onReload }) {
  const [draft, setDraft] = useState({ cause: '', work: '', components: '', testResults: '', notes: '', connectivityPassed: '', operationPassed: '', images: [], signedHandover: [] })
  const [pending, setPending] = useState(false)
  const [reading, setReading] = useState({})
  const readingImages = Object.values(reading).some(Boolean)
  const [conflict, setConflict] = useState(false)
  const [workKind, setWorkKind] = useState('DOCUMENTATION')
  const visits = useApiQuery(`report-visits:${job.id}:${job.revision}`, signal => api.request(`/api/service-jobs/${job.id}/reschedule-requests`, { signal }))
  const previous = useApiQuery(`report-previous:${job.id}:${job.revision}`, signal => api.request(`/api/service-jobs/${job.id}/reports`, { query: { page: 1, pageSize: 1 }, signal }), job.status === 'REWORK')
  const previousId = previous.data?.items[0]?.id
  const returned = useApiQuery(`report-rework:${previousId}`, signal => api.request(`/api/service-jobs/${job.id}/reports/${previousId}`, { signal }), !!previousId)
  const blocked = conflict || plan?.status !== 'EXECUTED' || !plan?.id || !['IN_PROGRESS', 'REWORK'].includes(job.status) || visits.loading || !!visits.error || !visits.data || visits.data.some(row => row.status === 'PENDING') || (job.status === 'REWORK' && (previous.loading || !!previous.error || returned.loading || !!returned.error)) || (workKind === 'ADDITIONAL_WORK' && previous.data?.items[0]?.planId === plan?.id)
  const [error, setError] = useState('')
  const [receipt, setReceipt] = useState(null)
  const field = name => ({ value: draft[name], onChange: event => setDraft(value => ({ ...value, [name]: event.target.value })) })
  async function submit(event) {
    event.preventDefault(); if (pending || readingImages || receipt || blocked) return
    setPending(true); setError('')
    try {
      const report = await api.request(`/api/service-jobs/${job.id}/reports`, { method: 'POST', toastMessage: "Đã gửi báo cáo dịch vụ.", body: { ...draft, expectedRevision: job.revision, planId: plan.id, workKind,
        connectivityPassed: draft.connectivityPassed === 'true', operationPassed: draft.operationPassed === 'true' } })
      setReceipt(report.id); onSaved(report)
    } catch (err) { setError(err.message); if ([403, 404, 409].includes(err.status)) setConflict(true) } finally { setPending(false) }
  }
  return <section aria-label="Báo cáo dịch vụ của kỹ thuật viên">
    <ApiState loading={visits.loading || previous.loading || returned.loading} error={visits.error || previous.error || returned.error} reload={() => { visits.reload(); previous.reload(); returned.reload() }} />
    <p>Báo cáo cho phương án đã thực hiện #{plan?.id}, phiên bản {plan?.version}. Công việc hoặc chi phí phát sinh cần phương án mới được duyệt và thực hiện.</p>
    {returned.data?.reviewNote && <p>Yêu cầu làm lại: {returned.data.reviewNote}</p>}
    {visits.data?.some(row => row.status === 'PENDING') && <p role="status">Xử lý yêu cầu quay lại trước khi báo hoàn tất.</p>}
    {job.status === 'REWORK' && <label>Phạm vi làm lại<select disabled={pending || conflict || !!receipt} value={workKind} onChange={e => setWorkKind(e.target.value)}><option value="DOCUMENTATION">Bổ sung hoặc sửa hồ sơ báo cáo</option><option value="ADDITIONAL_WORK">Báo cáo công việc bổ sung đã thực hiện</option></select></label>}
    {workKind === 'ADDITIONAL_WORK' && previous.data?.items[0]?.planId === plan?.id && <p role="alert">Công việc bổ sung cần phương án mới đã thực hiện trước khi báo cáo.</p>}
    {conflict && onReload && <button disabled={pending} onClick={onReload}>Tải lại công việc và kết quả thực hiện; bỏ bản nháp báo cáo</button>}
    {error && <p role="alert">{error}</p>}
    {receipt ? <p role="status">Báo cáo #{receipt} đã gửi. Đang chờ xác nhận nghiệm thu.</p>
      : <form className="management-form" onSubmit={submit}><fieldset disabled={pending || readingImages || blocked} className="management-form"><legend>Báo cáo dịch vụ</legend>
        {[['cause', "Nguyên nhân"], ['work', "Công việc đã thực hiện"], ['components', "Linh kiện đã sử dụng"], ['testResults', "Kết quả kiểm tra"], ['notes', "Ghi chú"]].map(([name, label]) =>
          <label key={name}>{label}<textarea required maxLength={name === 'testResults' ? 2000 : 4000} {...field(name)} /></label>)}
        <p>Ghi “Không có” nếu không sử dụng linh kiện.</p>
        {[['connectivityPassed', "Kết nối"], ['operationPassed', "Vận hành"]].map(([name, label]) =>
          <label key={name}>{label}<select required {...field(name)}><option value="">Ghi kết quả</option><option value="true">Đạt</option><option value="false">Không đạt</option></select></label>)}
        <EvidenceImages images={draft.images} onChange={images => setDraft(value => ({ ...value, images }))} onBusyChange={value => setReading(previous => ({ ...previous, images: value }))} />
        <PaperGroup label="Biên bản bàn giao dịch vụ đã ký" images={draft.signedHandover} onBusyChange={value => setReading(previous => ({ ...previous, handover: value }))} onChange={signedHandover => setDraft(value => ({ ...value, signedHandover }))} />
        <button type="submit" disabled={!draft.signedHandover.length}>Gửi báo cáo dịch vụ</button>
      </fieldset></form>}
  </section>
}
