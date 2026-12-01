import { useRef, useState } from 'react'
import { displayStatus } from '../../utils/vietnamese.js'
import { api } from '../../services/api'
import { useApiQuery } from '../../services/api/useApiQuery'
import { DataTable, SectionCard, TablePagination } from './ui'
import ApiState from './ApiState'
import { PaperGroup } from './PaperEvidence'
import { readPaper } from '../../utils/paperEvidence'
import EvidenceImages from './EvidenceImages'
import { showToast } from '../../utils/toast'
import { displayTime } from '../../utils/display'

export default function ServiceReports({ job, canConfirm, canReview, onUpdated }) {
  const writing = useRef(false)
  const [page, setPage] = useState(1)
  const [selected, setSelected] = useState(null)
  const [note, setNote] = useState('')
  const [pending, setPending] = useState(false)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [blocked, setBlocked] = useState(false)
  const path = `/api/service-jobs/${job.id}`
  const query = useApiQuery(`service-reports:${job.id}:${job.revision}:${page}`, signal => api.request(`${path}/reports`, { query: { page }, signal }))
  async function open(id) {
    setPending(true); setError(''); setNotice(''); setNote(''); setSelected(null)
    try { setSelected(await api.request(`${path}/reports/${id}`)) }
    catch (err) { setError(err.message) } finally { setPending(false) }
  }
  async function decide(event) {
    event.preventDefault(); if (writing.current || pending || blocked) return
    const action = event.nativeEvent.submitter?.value
    const allowedAction = (action === 'confirm-operation' && confirm && matchingExecution)
      || (action === 'request-rework' && ownerRework)
      || (['approve', 'return'].includes(action) && review)
    if (!note.trim() || !allowedAction) return
    writing.current = true
    setPending(true); setError(''); setNotice('')
    try {
      const updated = await api.request(`${path}/${action}`, { method: 'POST', ...(action === 'approve' && { toastMessage: '' }), body: { expectedRevision: job.revision, reportId: selected.id, note: note.trim() } })
      if (action === 'approve') {
        showToast('success', "Đã ghi nhận quyết định dịch vụ.")
      }
      onUpdated(updated); setSelected(null); setNote(''); query.reload(); setNotice("Đã ghi nhận quyết định dịch vụ.")
    } catch (err) { setError(err.message); if ([403, 404, 409].includes(err.status)) setBlocked(true) } finally { writing.current = false; setPending(false) }
  }
  async function reloadLatest() {
    setPending(true)
    try { onUpdated(await api.request(path)); setSelected(null); setNote(''); query.reload(); setBlocked(false); setError('') }
    catch (err) { setError(err.message) } finally { setPending(false) }
  }
  const latest = !query.loading && !query.error && page === 1 && selected?.id === query.data?.items[0]?.id
  const confirm = latest && canConfirm && job.status === 'REPORT_SUBMITTED'
  const ownerRework = latest && canConfirm && ['REPORT_SUBMITTED', 'OWNER_CONFIRMED'].includes(job.status)
  const matchingExecution = !!selected?.planId && selected.planId === job.latestPlan?.id && job.latestPlan?.status === 'EXECUTED'
  const review = latest && canReview && ['REPORT_SUBMITTED', 'OWNER_CONFIRMED'].includes(job.status)
  return <SectionCard title="Báo cáo dịch vụ" description="Xem công việc, bằng chứng kiểm tra và các phiên bản báo cáo trước khi nghiệm thu.">
    <ApiState loading={query.loading} error={query.error} reload={query.reload} />
    {pending && <p role="status">Đang tải báo cáo dịch vụ…</p>}{error && <p role="alert">{error}</p>}{notice && <p role="status">{notice}</p>}
    {blocked && <button disabled={pending} onClick={reloadLatest}>Tải lại công việc và báo cáo mới nhất; bỏ bản nháp quyết định</button>}
    {selected && <section aria-label="Chi tiết báo cáo dịch vụ"><h3>Phiên bản báo cáo {selected.revision}</h3><p>Phương án đã thực hiện #{selected.planId ?? '—'} · Phương án mới nhất #{job.latestPlan?.id ?? '—'} ({displayStatus(job.latestPlan?.status)})</p>
      {[['cause', "Nguyên nhân"], ['work', "Công việc đã thực hiện"], ['components', "Linh kiện đã sử dụng"], ['testResults', "Kết quả kiểm tra"], ['notes', "Ghi chú"]].map(([name, label]) =>
        <div key={name}><strong>{label}</strong><p style={{ whiteSpace: 'pre-wrap' }}>{selected[name]}</p></div>)}
      <p>Kết nối: {selected.connectivityPassed ? "Đạt" : "Không đạt"} · Vận hành: {selected.operationPassed ? "Đạt" : "Không đạt"}</p>
      <EvidenceImages images={selected.images} />
      {selected.paperworkJson && <PaperGroup label="Biên bản bàn giao dịch vụ đã ký" images={readPaper(selected.paperworkJson)} />}
      {selected.replacement && <section aria-label="Lịch sử thay thiết bị"><h4>Lần thay thiết bị gần nhất tại thời điểm báo cáo</h4>
        <p>{selected.replacement.oldDeviceCode} → {selected.replacement.newDeviceCode}</p>
        <p>{displayTime(selected.replacement.createdAt)} · Kỹ thuật viên #{selected.replacement.technicianId}</p><p>{selected.replacement.note}</p>
      </section>}
      {selected.confirmedAt && <p>Đã xác nhận nghiệm thu {displayTime(selected.confirmedAt)}: {selected.confirmationNote}</p>}
      {selected.reviewedAt && <p>{selected.approved ? "Đã duyệt" : "Đã trả lại"} {displayTime(selected.reviewedAt)}: {selected.reviewNote}</p>}
      {(confirm || ownerRework || review) && <form className="management-form" onSubmit={decide}><fieldset disabled={pending || blocked}>
        <label>Ghi chú quyết định<textarea required maxLength={2000} value={note} onChange={event => setNote(event.target.value)} /></label>
        {canConfirm && <p>Xác nhận công việc sau khi xem báo cáo. Quản trị viên phải duyệt trước khi đóng. Nếu kết quả chưa đạt, hãy yêu cầu làm lại kèm lý do.</p>}
        {confirm && <><button type="submit" value="confirm-operation" disabled={!matchingExecution}>Xác nhận nghiệm thu</button>{!matchingExecution && <p>Tải lại công việc: cần phương án đã thực hiện mới nhất để xác nhận.</p>}</>}
        {ownerRework && <button type="submit" value="request-rework">Yêu cầu làm lại dịch vụ</button>}
        {review && <><button type="submit" value="return">Yêu cầu làm lại dịch vụ</button>
          {job.status === 'OWNER_CONFIRMED' && selected.confirmedAt && <><button type="submit" value="approve" disabled={!selected.connectivityPassed || !selected.operationPassed || !selected.planId || selected.planId !== job.latestPlan?.id || job.latestPlan?.status !== 'EXECUTED'}>Phê duyệt kết quả dịch vụ</button>
            {(!selected.planId || selected.planId !== job.latestPlan?.id || job.latestPlan?.status !== 'EXECUTED') && <p>Báo cáo phải gắn với phương án đã thực hiện mới nhất trước khi phê duyệt.</p>}
            {(!selected.connectivityPassed || !selected.operationPassed) && <p>Khắc phục các mục kiểm tra chưa đạt trước khi phê duyệt.</p>}</>}</>}
      </fieldset></form>}
    </section>}
    <DataTable caption="Các phiên bản báo cáo dịch vụ" loading={query.loading} rows={query.data?.items ?? []} columns={[
      { key: 'revision', header: "Phiên bản" }, { key: 'technicianId', header: "Kỹ thuật viên" }, { key: 'createdAt', header: "Đã gửi", render: displayTime },
      { key: 'action', header: "Thao tác", render: (_, row) => <button disabled={pending} onClick={() => open(row.id)}>Xem phiên bản báo cáo {row.revision}</button> },
    ]} footer={(query.data?.pagination?.totalItems ?? 0) > 0 && <TablePagination page={page} totalPages={query.data?.pagination?.totalPages} pageSize={query.data?.pagination?.pageSize} totalItems={query.data?.pagination?.totalItems} onPageChange={setPage} disabled={query.loading} label="Phân trang phiên bản báo cáo dịch vụ" />} />
  </SectionCard>
}
