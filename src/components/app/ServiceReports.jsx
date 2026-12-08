import { useState } from 'react'
import { api } from '../../services/api'
import { useApiQuery } from '../../services/api/useApiQuery'
import { DataTable, SectionCard, TablePagination } from './ui'
import ApiState from './ApiState'
import { PaperGroup, readPaper } from './PaperEvidence'
import EvidenceImages from './EvidenceImages'
import { showToast } from '../../utils/toast'
import { displayTime } from '../../utils/display'

export default function ServiceReports({ job, canConfirm, canReview, onUpdated }) {
  const [page, setPage] = useState(1)
  const [selected, setSelected] = useState(null)
  const [note, setNote] = useState('')
  const [pending, setPending] = useState(false)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const path = `/api/service-jobs/${job.id}`
  const query = useApiQuery(`service-reports:${job.id}:${job.revision}:${page}`, signal => api.request(`${path}/reports`, { query: { page }, signal }))
  async function open(id) {
    setPending(true); setError(''); setNotice(''); setNote(''); setSelected(null)
    try { setSelected(await api.request(`${path}/reports/${id}`)) }
    catch (err) { setError(err.message) } finally { setPending(false) }
  }
  async function decide(event) {
    event.preventDefault(); if (pending) return
    const action = event.nativeEvent.submitter?.value
    if (!action) return
    setPending(true); setError(''); setNotice('')
    try {
      const updated = await api.request(`${path}/${action}`, { method: 'POST', ...(action === 'approve' && { toastMessage: '' }), body: { expectedRevision: job.revision, reportId: selected.id, note } })
      if (action === 'approve') {
        const replaced = updated.replacements.length > job.replacements.length
        showToast('success', replaced ? 'Đã ghi nhận thay thế thiết bị.' : 'Đã ghi nhận quyết định dịch vụ.')
      }
      onUpdated(updated); setSelected(null); setNote(''); query.reload(); setNotice('Đã ghi nhận quyết định dịch vụ.')
    } catch (err) { setError(err.message) } finally { setPending(false) }
  }
  const latest = page === 1 && selected?.id === query.data?.items[0]?.id
  const confirm = latest && canConfirm && job.status === 'REPORT_SUBMITTED'
  const review = latest && canReview && ['REPORT_SUBMITTED', 'OWNER_CONFIRMED'].includes(job.status)
  return <SectionCard title="Báo cáo dịch vụ" description="Xem công việc, bằng chứng kiểm tra và các phiên bản báo cáo trước khi nghiệm thu.">
    <ApiState loading={query.loading} error={query.error} reload={query.reload} />
    {pending && <p role="status">Đang tải báo cáo dịch vụ…</p>}{error && <p role="alert">{error}</p>}{notice && <p role="status">{notice}</p>}
    {selected && <section aria-label="Chi tiết báo cáo dịch vụ"><h3>Phiên bản báo cáo {selected.revision}</h3>
      {[['cause', 'Nguyên nhân'], ['work', 'Công việc đã thực hiện'], ['components', 'Linh kiện đã sử dụng'], ['testResults', 'Kết quả kiểm tra'], ['notes', 'Ghi chú']].map(([name, label]) =>
        <div key={name}><strong>{label}</strong><p style={{ whiteSpace: 'pre-wrap' }}>{selected[name]}</p></div>)}
      <p>Kết nối: {selected.connectivityPassed ? 'Passed' : 'Không đạt'} · Vận hành: {selected.operationPassed ? 'Passed' : 'Không đạt'}</p>
      <EvidenceImages images={selected.images} />
      {selected.paperworkJson && <PaperGroup label="Biên bản bàn giao dịch vụ đã ký" images={readPaper(selected.paperworkJson)} />}
      {selected.replacement && <section aria-label="Lịch sử thay thiết bị"><h4>Lần thay thiết bị gần nhất tại thời điểm báo cáo</h4>
        <p>{selected.replacement.oldDeviceCode} → {selected.replacement.newDeviceCode}</p>
        <p>{displayTime(selected.replacement.createdAt)} · Kỹ thuật viên #{selected.replacement.technicianId}</p><p>{selected.replacement.note}</p>
      </section>}
      {selected.confirmedAt && <p>Đã xác nhận nghiệm thu {displayTime(selected.confirmedAt)}: {selected.confirmationNote}</p>}
      {selected.reviewedAt && <p>{selected.approved ? 'Đã duyệt' : 'Đã trả lại'} {displayTime(selected.reviewedAt)}: {selected.reviewNote}</p>}
      {(confirm || review) && <form className="management-form" onSubmit={decide}><fieldset disabled={pending}>
        <label>Ghi chú quyết định<textarea required maxLength={2000} value={note} onChange={event => setNote(event.target.value)} /></label>
        {confirm && <button type="submit" value="confirm-operation">Xác nhận nghiệm thu</button>}
        {review && <><button type="submit" value="return">Yêu cầu làm lại dịch vụ</button>
          {job.status === 'OWNER_CONFIRMED' && <><button type="submit" value="approve" disabled={!selected.connectivityPassed || !selected.operationPassed}>Phê duyệt kết quả dịch vụ</button>
            {(!selected.connectivityPassed || !selected.operationPassed) && <p>Khắc phục các mục kiểm tra chưa đạt trước khi phê duyệt.</p>}</>}</>}
      </fieldset></form>}
    </section>}
    <DataTable caption="Các phiên bản báo cáo dịch vụ" loading={query.loading} rows={query.data?.items ?? []} columns={[
      { key: 'revision', header: 'Phiên bản' }, { key: 'technicianId', header: 'Kỹ thuật viên' }, { key: 'createdAt', header: 'Đã gửi', render: displayTime },
      { key: 'action', header: 'Thao tác', render: (_, row) => <button disabled={pending} onClick={() => open(row.id)}>Xem phiên bản báo cáo {row.revision}</button> },
    ]} footer={(query.data?.pagination?.totalItems ?? 0) > 0 && <TablePagination page={page} totalPages={query.data?.pagination?.totalPages} pageSize={query.data?.pagination?.pageSize} totalItems={query.data?.pagination?.totalItems} onPageChange={setPage} disabled={query.loading} label="Phân trang phiên bản báo cáo dịch vụ" />} />
  </SectionCard>
}
