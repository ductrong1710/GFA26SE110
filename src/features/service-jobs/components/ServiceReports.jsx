import { useMemo, useState } from 'react'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { DataTable, SectionCard, TablePagination } from '../../../shared/ui'
import ConsultationDraftGuard from '../../consultations/components/ConsultationDraftGuard'
import ApiState from '../../../shared/components/ApiState'
import { PaperGroup, readPaper } from '../../../shared/components/PaperEvidence'
import EvidenceImages from '../../../shared/components/EvidenceImages'
import { showToast } from '../../../shared/utils/toast'
import { displayTime } from '../../../shared/utils/display'

export default function ServiceReports({ job, canConfirm, canReview, onUpdated }) {
  const [page, setPage] = useState(1)
  const [selected, setSelected] = useState(null)
  const [draftNotes, setDraftNotes] = useState({})
  const [viewRevision, setViewRevision] = useState(null)
  const [needsRefresh, setNeedsRefresh] = useState(false)
  const [pending, setPending] = useState(false)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const path = `/api/service-jobs/${job.id}`
  const query = useApiQuery(`service-reports:${job.id}:${job.revision}:${page}`, signal => api.request(`${path}/reports`, { query: { page }, signal }))
  const latest = selected && page === 1 && selected.id === query.data?.items[0]?.id
  const current = latest && viewRevision === job.revision
  const confirm = current && canConfirm && job.status === 'REPORT_SUBMITTED'
  const awaitingDecision = ['REPORT_SUBMITTED', 'OWNER_CONFIRMED'].includes(job.status)
  const resolve = current && canReview && job.electronicAcceptance && job.status === 'REPORT_DISPUTED'
  const review = current && canReview && awaitingDecision
  const note = draftNotes[selected?.id] ?? ''
  const handover = useMemo(() => readPaper(selected?.paperworkJson) ?? [], [selected?.paperworkJson])
  const serialReplacement = useMemo(() => readPaper(selected?.serialReplacementJson), [selected?.serialReplacementJson])
  const blockers = []
  if (review) {
    if (job.status !== 'OWNER_CONFIRMED') blockers.push('Chờ chủ nông trại xác nhận phiên bản này.')
    if (!job.electronicAcceptance && !handover.length) blockers.push('Thiếu biên bản bàn giao đã ký.')
    if (!selected.connectivityPassed) blockers.push('Kiểm tra kết nối chưa đạt.')
    if (!selected.operationPassed) blockers.push('Kiểm tra vận hành chưa đạt.')
  }
  async function refresh() {
    setPending(true)
    try {
      onUpdated(await api.request(path))
      setPage(1); setSelected(null); query.reload()
      setNeedsRefresh(false); setError('')
      setNotice('Mở phiên bản mới nhất để đọc lại trước khi quyết định.')
    } catch (err) { setError(err.message) } finally { setPending(false) }
  }
  async function open(id) {
    setPending(true); setError(''); setNotice(''); setSelected(null)
    setViewRevision(job.revision)
    try { setSelected(await api.request(`${path}/reports/${id}`)) }
    catch (err) { setError(err.message) } finally { setPending(false) }
  }
  async function decide(event) {
    event.preventDefault(); if (pending || needsRefresh) return
    const action = event.nativeEvent.submitter?.value
    const allowed = { 'confirm-operation': confirm, 'dispute-operation': confirm && job.electronicAcceptance, 'resolve-dispute': resolve, return: review, approve: review && !blockers.length }
    if (!allowed[action]) return
    setPending(true); setError(''); setNotice('')
    try {
      const updated = await api.request(`${path}/${action}`, { method: 'POST', ...(action === 'approve' && { toastMessage: '' }), body: { expectedRevision: job.revision, reportId: selected.id, note } })
      if (action === 'approve') {
        const replaced = updated.replacements.length > job.replacements.length
        showToast('success', replaced ? 'Đã ghi nhận thay thế thiết bị.' : 'Đã ghi nhận quyết định xử lý.')
      }
      onUpdated(updated); setSelected(null); setDraftNotes(previous => ({ ...previous, [selected.id]: '' })); query.reload(); setNotice('Đã ghi nhận quyết định dịch vụ.')
    } catch (err) {
      setError(err.message)
      if (err.status === 409) setNeedsRefresh(true)
    } finally { setPending(false) }
  }
  return <SectionCard title="Báo cáo dịch vụ" description="Xem công việc, bằng chứng kiểm tra và các phiên bản báo cáo trước khi nghiệm thu.">
    <ApiState loading={query.loading} error={query.error} reload={query.reload} />
    {pending && <p role="status">Đang tải báo cáo dịch vụ…</p>}{error && <p role="alert">{error}</p>}{notice && <p role="status">{notice}</p>}
    {needsRefresh && <button type="button" className="app-ui-button" disabled={pending} onClick={refresh}>Đọc lại công việc và danh sách báo cáo</button>}
    <ConsultationDraftGuard isDirty={() => Object.values(draftNotes).some(value => value.trim())}
      busy={pending} title="Ghi chú quyết định chưa gửi" />
    {selected && <section aria-label="Chi tiết báo cáo dịch vụ"><h3>Phiên bản báo cáo {selected.revision}</h3>
      <p>{needsRefresh || viewRevision !== job.revision ? 'Cần đọc lại phiên bản hiện hành' :
        latest ? 'Bản mới nhất' : 'Bản lịch sử'}{current && !needsRefresh && awaitingDecision && (job.status === 'REPORT_SUBMITTED' ? ' · Chờ chủ nông trại xác nhận' : ' · Chờ quản trị viên quyết định')}</p>
      {[['cause', 'Nguyên nhân'], ['work', 'Công việc đã thực hiện'], ['components', 'Linh kiện đã sử dụng'], ['testResults', 'Kết quả kiểm tra'], ['notes', 'Ghi chú']].map(([name, label]) =>
        <div key={name}><strong>{label}</strong><p style={{ whiteSpace: 'pre-wrap' }}>{selected[name]}</p></div>)}
      <p>Kết nối: {selected.connectivityPassed ? 'Đạt' : 'Không đạt'} · Vận hành: {selected.operationPassed ? 'Đạt' : 'Không đạt'}</p>
      <EvidenceImages images={selected.images} />
      {handover.length > 0 && <PaperGroup label="Biên bản bàn giao dịch vụ đã ký" images={handover} />}
      {selected.replacement && <section aria-label="Lịch sử thay thiết bị"><h4>Lần thay thiết bị gần nhất tại thời điểm báo cáo</h4>
        <p>{selected.replacement.oldDeviceCode} → {selected.replacement.newDeviceCode}</p>
        <p>{displayTime(selected.replacement.createdAt)} · Kỹ thuật viên #{selected.replacement.technicianId}</p><p>{selected.replacement.note}</p>
      </section>}
      {serialReplacement && <section aria-label="Thay sê-ri điện tử"><h4>Thay sê-ri điện tử</h4>
        <p>{serialReplacement.oldCode} → {serialReplacement.spareCode}</p>
        <p>Tháo lúc {displayTime(serialReplacement.removedAt)} · Lắp lúc {displayTime(serialReplacement.installedAt)}</p>
        <p>KTV #{serialReplacement.verifiedById} đã kiểm lúc {displayTime(serialReplacement.checkedAt)} · {serialReplacement.fieldVerification}</p>
        <p>{selected.approved === true ? 'Đã duyệt mở quyền vận hành.' : 'Thiết bị mới chờ duyệt cuối để vận hành.'}</p>
      </section>}
      {selected.disputedAt && <p>Chủ hợp đồng phản ánh · {displayTime(selected.disputedAt)} · Người dùng #{selected.disputedByUserId} · {selected.disputeNote}</p>}
      <p>{selected.confirmedAt ? `Đã xác nhận nghiệm thu ${displayTime(selected.confirmedAt)} · ${selected.confirmationNote ?? ''}` : 'Chủ nông trại chưa xác nhận phiên bản này.'}</p>
      <p>{selected.approved == null ? 'Quản trị viên chưa ra quyết định.' : <>{selected.approved ? 'Đã duyệt' : 'Đã trả lại'} {displayTime(selected.reviewedAt)} · {selected.reviewNote}</>}</p>
      {!(confirm || review || resolve) && note && <p>Ghi chú nháp của phiên bản này: {note}</p>}
      {(confirm || review || resolve) && <form className="management-form" onSubmit={decide}><fieldset disabled={pending || needsRefresh}>
        <label>Ghi chú quyết định<textarea required maxLength={2000} value={note} onChange={event => setDraftNotes({ ...draftNotes, [selected.id]: event.target.value })} /></label>
        {confirm && <button className="app-ui-button app-ui-button--primary" type="submit" value="confirm-operation">Xác nhận nghiệm thu</button>}
        {confirm && job.electronicAcceptance && <button className="app-ui-button" type="submit" value="dispute-operation" disabled={!note.trim()}>Phản ánh kết quả</button>}
        {resolve && <button className="app-ui-button" type="submit" value="resolve-dispute" disabled={!note.trim()}>Giao xử lý phản ánh</button>}
        {review && <><button className="app-ui-button" type="submit" value="return">Yêu cầu làm lại dịch vụ</button>
          <button className="app-ui-button app-ui-button--primary" type="submit" value="approve" disabled={blockers.length > 0}>Phê duyệt kết quả dịch vụ</button>
          {blockers.length > 0 && <ul aria-label="Điều kiện còn thiếu để duyệt">{blockers.map(reason => <li key={reason}>{reason}</li>)}</ul>}</>}
      </fieldset></form>}
    </section>}
    <DataTable caption="Các phiên bản báo cáo dịch vụ" loading={query.loading} rows={query.data?.items ?? []} columns={[
      { key: 'revision', header: 'Phiên bản' }, { key: 'technicianId', header: 'Kỹ thuật viên' }, { key: 'createdAt', header: 'Đã gửi', render: displayTime },
      { key: 'action', header: 'Thao tác', render: (_, row) => <button disabled={pending || needsRefresh} onClick={() => open(row.id)}>Xem phiên bản báo cáo {row.revision}</button> },
    ]} footer={(query.data?.pagination?.totalItems ?? 0) > 0 && <TablePagination page={page} totalPages={query.data?.pagination?.totalPages} pageSize={query.data?.pagination?.pageSize} totalItems={query.data?.pagination?.totalItems} onPageChange={next => { setSelected(null); setPage(next) }} disabled={query.loading || pending || needsRefresh} label="Phân trang phiên bản báo cáo dịch vụ" />} />
  </SectionCard>
}
