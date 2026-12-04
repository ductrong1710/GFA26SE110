import { useState } from 'react'
import { Link } from 'react-router-dom'
import { api } from '../../services/api'
import { useApiQuery } from '../../services/api/useApiQuery'
import { DataTable, SectionCard, TablePagination } from './ui'
import ApiState from './ApiState'
import { PaperGroup, readPaper } from './PaperEvidence'
import EvidenceImages from './EvidenceImages'
import { displayTime } from '../../utils/display'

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
        ...(action === 'approve' && { toastMessage: 'Installation approved successfully.' }),
        body: { expectedRevision: job.revision, reportId: report.id, note } })
      onUpdated(updated); setSelected(null); setNote(''); query.reload(); setNotice('Installation decision recorded.')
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
    {report && <section aria-label="Installation report details"><h3>Report revision {report.revision}</h3><p>{report.notes}</p>{report.issues && <p>Vấn đề: {report.issues}</p>}
      <ul>{report.devices.map((device, index) => <li key={index}>
        <strong>{device.sensorNodeId ? `Sensor #${device.sensorNodeId}` : device.uavId ? `UAV #${device.uavId}` : `Gateway #${device.gatewayId}`}</strong> · {device.installationLocation}
        <p>Accessories: {device.accessoriesChecked ? 'Checked' : 'Failed'} · Connectivity: {device.connectivityPassed ? 'Passed' : 'Failed'} · Operation: {device.operationPassed ? 'Passed' : 'Failed'}</p>
        <p>{device.testResults}</p></li>)}</ul>
      <EvidenceImages images={report.images} />
      {report.paperworkJson && Object.entries({ contract: 'Signed contract', handover: 'Signed installation handover', bills: 'Payment evidence' }).map(([key, label]) => <PaperGroup key={key} label={label} images={readPaper(report.paperworkJson)?.[key]} />)}
      {report.confirmedAt && <p>Đã xác nhận bàn giao {displayTime(report.confirmedAt)} · {report.confirmationNote}</p>}
      {report.reviewedAt && <p>{report.approved ? 'Đã duyệt' : 'Đã trả lại'} {displayTime(report.reviewedAt)} · {report.reviewNote}</p>}
      {(confirm || review) && <form className="management-form" onSubmit={decide}><fieldset disabled={pending}>
        <label>Decision note<textarea required maxLength={2000} value={note} onChange={event => setNote(event.target.value)} /></label>
        {confirm && <button type="submit" value="confirm-handover">Confirm handover</button>}
        {review && <><button type="submit" value="return">Request installation rework</button>
          {job.status === 'OWNER_CONFIRMED' && <button type="submit" value="approve">Approve installation</button>}</>}
      </fieldset></form>}
    </section>}
    <DataTable caption="Installation report revisions" loading={query.loading} rows={query.data?.items ?? []} columns={[
      { key: 'revision', header: 'Revision' }, { key: 'technicianId', header: 'Technician' }, { key: 'createdAt', header: 'Submitted', render: displayTime },
      { key: 'action', header: 'Action', render: (_, row) => reportLink ? <Link className="app-ui-button" to={reportLink(row.id)}>Xem phiên bản {row.revision}</Link>
        : <button disabled={pending} onClick={() => open(row.id)}>View report revision {row.revision}</button> },
    ]} footer={(query.data?.pagination?.totalItems ?? 0) > 0 && <TablePagination page={page} totalPages={query.data?.pagination?.totalPages} pageSize={query.data?.pagination?.pageSize} totalItems={query.data?.pagination?.totalItems} onPageChange={setPage} disabled={query.loading} label="Installation reports pagination" />} />
  </SectionCard>
}
