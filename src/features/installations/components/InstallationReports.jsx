import { useState } from 'react'
import { Link } from 'react-router-dom'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { DataTable, SectionCard, TablePagination } from '../../../shared/ui'
import ApiState from '../../../shared/components/ApiState'
import { PaperGroup, readPaper } from '../../../shared/components/PaperEvidence'
import EvidenceImages from '../../../shared/components/EvidenceImages'
import { displayTime } from '../../../shared/utils/display'

export default function InstallationReports({ job, canConfirm, canReview, onUpdated, reportId, reportLink }) {
  const [page, setPage] = useState(1)
  const [selected, setSelected] = useState(null)
  const [note, setNote] = useState('')
  const [pending, setPending] = useState(false)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const path = `/api/installation-jobs/${job.id}`
  const query = useApiQuery(`installation-reports:${job.id}:${job.revision}:${page}`, signal => api.request(`${path}/reports`, { query: { page }, signal }))
  async function open(id) {
    setPending(true); setError(''); setNotice(''); setNote('')
    try { setSelected(await api.request(`${path}/reports/${id}`)) }
    catch (err) { setError(err.message) } finally { setPending(false) }
  }
  async function decide(event) {
    event.preventDefault(); if (pending) return
    const action = event.nativeEvent.submitter?.value
    if (!action) return
    setPending(true); setError(''); setNotice('')
    try {
      const updated = await api.request(`${path}/${action}`, { method: 'POST',
        ...(action === 'approve' && { toastMessage: 'Đã duyệt kết quả lắp đặt.' }),
        body: { expectedRevision: job.revision, reportId: report.id, note } })
      onUpdated(updated); setSelected(null); setNote(''); query.reload(); setNotice('Đã lưu quyết định về lắp đặt.')
    } catch (err) { setError(err.message) } finally { setPending(false) }
  }
  const detail = useApiQuery(`installation-report:${job.id}:${reportId}:${job.revision}`,
    signal => api.request(`${path}/reports/${reportId}`, { signal }), Boolean(reportId))
  const report = reportId ? detail.data : selected
  const latest = page === 1 && report?.id === query.data?.items[0]?.id
  const confirm = latest && canConfirm && job.status === 'REPORT_SUBMITTED'
  const review = latest && canReview && ['REPORT_SUBMITTED', 'OWNER_CONFIRMED'].includes(job.status)
  return <SectionCard title="Báo cáo lắp đặt lịch sử">
    <ApiState vietnamese loading={query.loading || detail.loading} error={query.error || detail.error} />{error && <p role="alert">{error}</p>}{notice && <p role="status">{notice}</p>}
    {report && <section aria-label="Chi tiết báo cáo lắp đặt"><h3>Phiên bản báo cáo {report.revision}</h3><p>{report.notes}</p>{report.issues && <p>Vấn đề: {report.issues}</p>}
      <ul>{report.devices.map((device, index) => <li key={index}>
        <strong>{device.sensorNodeId ? `Cảm biến #${device.sensorNodeId}` : device.uavId ? `Thiết bị bay #${device.uavId}` : `Bộ thu dữ liệu #${device.gatewayId}`}</strong> · {device.installationLocation}
        <p>Phụ kiện: {device.accessoriesChecked ? 'Đã kiểm tra' : 'Thất bại'} · Kết nối: {device.connectivityPassed ? 'Đạt' : 'Thất bại'} · Vận hành: {device.operationPassed ? 'Đạt' : 'Thất bại'}</p>
        <p>{device.testResults}</p></li>)}</ul>
      <EvidenceImages images={report.images} />
      {report.paperworkJson && Object.entries({ contract: 'Hợp đồng đã ký', handover: 'Biên bản bàn giao lắp đặt đã ký', bills: 'Minh chứng thanh toán' }).map(([key, label]) => <PaperGroup key={key} label={label} images={readPaper(report.paperworkJson)?.[key]} />)}
      {report.confirmedAt && <p>Đã xác nhận bàn giao {displayTime(report.confirmedAt)} · {report.confirmationNote}</p>}
      {report.reviewedAt && <p>{report.approved ? 'Đã duyệt' : 'Đã trả lại'} {displayTime(report.reviewedAt)} · {report.reviewNote}</p>}
      {(confirm || review) && <form className="management-form" onSubmit={decide}><fieldset disabled={pending}>
        <label>Ghi chú quyết định<textarea required maxLength={2000} value={note} onChange={event => setNote(event.target.value)} /></label>
        {confirm && <button type="submit" value="confirm-handover">Xác nhận bàn giao</button>}
        {review && <><button type="submit" value="return">Yêu cầu thực hiện lại lắp đặt</button>
          {job.status === 'OWNER_CONFIRMED' && <button type="submit" value="approve">Duyệt kết quả lắp đặt</button>}</>}
      </fieldset></form>}
    </section>}
    <DataTable caption="Các phiên bản báo cáo lắp đặt" loading={query.loading} rows={query.data?.items ?? []} columns={[
      { key: 'revision', header: 'Phiên bản' }, { key: 'technicianId', header: 'Kỹ thuật viên' }, { key: 'createdAt', header: 'Đã gửi', render: displayTime },
      { key: 'action', header: 'Thao tác', render: (_, row) => reportLink ? <Link className="app-ui-button" to={reportLink(row.id)}>Xem phiên bản {row.revision}</Link>
        : <button disabled={pending} onClick={() => open(row.id)}>Xem phiên bản báo cáo {row.revision}</button> },
    ]} footer={(query.data?.pagination?.totalItems ?? 0) > 0 && <TablePagination page={page} totalPages={query.data?.pagination?.totalPages} pageSize={query.data?.pagination?.pageSize} totalItems={query.data?.pagination?.totalItems} onPageChange={setPage} disabled={query.loading} label="Phân trang báo cáo lắp đặt" />} />
  </SectionCard>
}
