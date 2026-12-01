import { displayStatus } from '../../utils/vietnamese.js'
import OwnerServiceProgress from '../../components/app/OwnerServiceProgress'
import JobReschedulePanel from '../../components/app/JobReschedulePanel'
import ServiceTimeline from '../../components/app/ServiceTimeline'
import { useState } from 'react'
import { useSearchParams } from 'react-router-dom'
import { api } from '../../services/api'
import { listAll } from '../../services/api/resources'
import ServiceAssignmentHistory from '../../components/app/ServiceAssignmentHistory'
import { useApiQuery } from '../../services/api/useApiQuery'
import { useAuth } from '../../context/AuthContext'
import { PERMISSIONS as P } from '../../config/permissions'
import ApiState from '../../components/app/ApiState'
import EvidenceImages from '../../components/app/EvidenceImages'
import ServiceJobAssignmentForm from '../../components/app/ServiceJobAssignmentForm'
import ServiceReportForm from '../../components/app/ServiceReportForm'
import ServiceReports from '../../components/app/ServiceReports'
import ServiceAssignmentResponse from '../../components/app/ServiceAssignmentResponse'
import ServicePlan from '../../components/app/ServicePlan'
import { DataTable, PageHeader, SectionCard, StatusBadge, TablePagination } from '../../components/app/ui'
import { displayTime } from '../../utils/display'

export default function ServiceJobsPage() {
  const { can, user } = useAuth()
  const [page, setPage] = useState(1)
  const [queueOnly, setQueueOnly] = useState(false)
  const [params, setParams] = useSearchParams()
  const [selectedId, setSelectedId] = useState(() => {
    const id = Number(params.get('jobId'))
    return Number.isSafeInteger(id) && id > 0 ? id : null
  })
  const [pending, setPending] = useState(false)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [startBlocked, setStartBlocked] = useState(false)
  const waiting = queueOnly && can(P.SERVICE_JOBS_MANAGE)
  const query = useApiQuery(`service-jobs:${page}:${waiting}`, async signal => {
    if (!waiting) return api.request('/api/service-jobs', { query: { page }, signal })
    // Current API has no status filter: inspect all pages so pending work is never silently omitted.
    const rows = (await listAll('/api/service-jobs', {}, signal)).filter(row => row.status === 'UNASSIGNED')
    return { items: rows.slice((page - 1) * 20, page * 20), pagination: { totalItems: rows.length, totalPages: Math.max(1, Math.ceil(rows.length / 20)), pageSize: 20 } }
  })
  const detail = useApiQuery(`service-job:${selectedId}`, signal => api.request(`/api/service-jobs/${selectedId}`, { signal }), Boolean(selectedId))
  const selected = detail.data
  const setSelected = detail.replaceData
  function open(id) {
    setError(''); setNotice(''); setStartBlocked(false)
    if (id === selectedId) detail.reload()
    else setSelectedId(id)
  }
  function clearSelection() {
    setSelectedId(null); const next = new URLSearchParams(params); next.delete('jobId'); setParams(next, { replace: true })
  }
  function unavailable() {
    clearSelection(); query.reload(); setNotice("Bạn không còn quyền truy cập công việc này. Danh sách đã được cập nhật.")
  }
  const currentAttempt = selected?.currentAssignment ?? selected?.assignments?.find(a => a.isCurrent)
  const canStart = can(P.SERVICE_JOBS_WORK) && selected?.technicianId === user?.id && selected?.status === 'ACCEPTED' &&
    currentAttempt?.technicianId === user?.id && currentAttempt?.isCurrent && currentAttempt?.decision === 'ACCEPTED' &&
    (!Array.isArray(selected.assignmentActions) || selected.assignmentActions.includes('START'))
  async function start() {
    if (pending || startBlocked || !canStart) return
    setPending(true); setError('')
    try { setSelected(await api.request(`/api/service-jobs/${selected.id}/start`, { method: 'POST', body: { expectedRevision: selected.revision } })); query.reload() }
    catch (cause) { setError(cause.message); if (cause.status === 409) setStartBlocked(true); if ([403, 404].includes(cause.status)) unavailable() } finally { setPending(false) }
  }
  return <><PageHeader title="Bảo trì và sửa chữa" description="Lịch sửa chữa và bảo trì được phân công." />
    {can(P.SERVICE_JOBS_MANAGE) && <label>Chế độ xem công việc<select value={waiting ? 'WAITING' : 'ALL'} onChange={event => { setQueueOnly(event.target.value === 'WAITING'); setPage(1) }}><option value="ALL">Tất cả công việc dịch vụ</option><option value="WAITING">Chờ phân công</option></select></label>}
    <ApiState loading={query.loading} error={query.error} reload={query.reload} />
    <ApiState loading={detail.loading} error={detail.error} reload={detail.reload} />
    {pending && <p role="status">Đang tải công việc dịch vụ…</p>}{error && <p role="alert">{error}</p>}
    {notice && <p role="status">{notice}</p>}
    {startBlocked && selected && <button disabled={pending} onClick={() => open(selected.id)}>Tải lại công việc trước khi bắt đầu</button>}
    {selected && <SectionCard title={`Công việc dịch vụ #${selected.id}`} actions={<StatusBadge status={selected.status} />}>
      {can(P.SERVICE_JOBS_CONFIRM) && <OwnerServiceProgress job={selected} loading={detail.loading} onRefresh={() => detail.reload()} />}
      <p>{displayStatus(selected.type)} · {selected.deviceCode} · Nông trại #{selected.farmId}</p><p>{selected.installationLocation}</p>
      <p>Thiết bị hiện tại: {selected.currentDeviceCode ?? selected.deviceCode}</p>
      {selected.replacements?.length > 0 && <section aria-label="Lịch sử thay thiết bị"><h3>Lịch sử thay thiết bị</h3><ol>{selected.replacements.map(item => <li key={item.id}>
        <strong>{item.oldDeviceCode} → {item.newDeviceCode}</strong> · {displayTime(item.createdAt)} · Kỹ thuật viên #{item.technicianId}<p>{item.note}</p>
      </li>)}</ol></section>}
      <p>Kỹ thuật viên #{selected.technicianId} · {displayTime(selected.scheduledAt)}</p>
      <p style={{ whiteSpace: 'pre-wrap' }}>{selected.description}</p><EvidenceImages images={selected.images} />
      {canStart && <button disabled={pending || startBlocked} onClick={start}>Bắt đầu công việc dịch vụ</button>}
      {can(P.SERVICE_JOBS_MANAGE) && ['UNASSIGNED', 'ASSIGNED', 'ACCEPTED', 'IN_PROGRESS', 'REWORK', 'CLOSED'].includes(selected.status) && <ServiceJobAssignmentForm key={`assignment:${selected.id}`} job={selected} onReload={async () => { const row = await api.request(`/api/service-jobs/${selected.id}`); setSelected(row); query.reload() }} onSaved={row => { setSelected(row); query.reload() }} />}
      {can(P.SERVICE_JOBS_WORK) && selected.technicianId === user?.id && selected.status === 'ASSIGNED' && <ServiceAssignmentResponse key={`${selected.id}:${selected.revision}`} job={selected} technicianId={user?.id}
        onReload={() => open(selected.id)} onUnavailable={unavailable} onResponded={accepted => {
          if (accepted) { detail.reload(); setNotice("Đã nhận việc. Xem công việc cập nhật trước khi bắt đầu.") }
          else { clearSelection(); setNotice("Đã từ chối. Quản trị viên đã được thông báo; công việc này sẽ không được giao lại cho bạn.") }
          query.reload()
        }} />}
      <p>Ngày giờ đi: {displayTime(selected.departureAt)} · Hoàn tất: {displayTime(selected.scheduledEndAt)} · Về: {displayTime(selected.returnAt)}</p>
      <ServiceAssignmentHistory assignments={selected.assignments} />
      <ServiceTimeline key={`timeline:${selected.id}`} job={selected} />
      {(can(P.SERVICE_JOBS_MANAGE) || can(P.SERVICE_JOBS_CONFIRM) || (can(P.SERVICE_JOBS_WORK) && selected.technicianId === user?.id)) && <JobReschedulePanel key={`visits:${selected.id}`} resource="service-jobs" job={selected} canReview={can(P.SERVICE_JOBS_MANAGE)} canRequest={can(P.SERVICE_JOBS_WORK) && selected.technicianId === user?.id} onUpdated={row => { setSelected(row); query.reload() }} />}
      <ServiceReports key={`reports:${selected.id}`} job={selected} canConfirm={can(P.SERVICE_JOBS_CONFIRM)} canReview={can(P.SERVICE_JOBS_MANAGE)} onUpdated={row => { setSelected(row); query.reload() }} />
      {(can(P.SERVICE_JOBS_CONFIRM) || can(P.SERVICE_JOBS_MANAGE) || (can(P.SERVICE_JOBS_WORK) && selected.technicianId === user?.id)) && <ServicePlan key={`plan:${selected.id}:${selected.revision}`} job={selected}
        canWork={can(P.SERVICE_JOBS_WORK) && selected.technicianId === user?.id} canReview={can(P.SERVICE_JOBS_MANAGE)} canConfirm={can(P.SERVICE_JOBS_CONFIRM)}
        onUpdated={row => { setSelected(row); query.reload() }}>
        {(ready, plan) => ready && can(P.SERVICE_JOBS_WORK) && selected.technicianId === user?.id && ['IN_PROGRESS', 'REWORK'].includes(selected.status) &&
          <ServiceReportForm key={`report:${selected.id}:${selected.revision}:${plan.id}`} job={selected} plan={plan} onReload={() => open(selected.id)} onSaved={() => { open(selected.id); query.reload() }} />}
      </ServicePlan>}
    </SectionCard>}
    <DataTable caption="Bảo trì và sửa chữa" rows={query.data?.items ?? []} loading={query.loading} columns={[
      { key: 'id', header: "Công việc" }, { key: 'deviceCode', header: "Thiết bị" }, { key: 'type', header: "Loại" },
      { key: 'scheduledAt', header: "Lịch hẹn", render: value => value ? displayTime(value) : "Chưa xếp lịch" }, { key: 'status', header: "Trạng thái", render: value => <StatusBadge status={value} /> },
      { key: 'action', header: "Thao tác", render: (_, row) => <button disabled={pending} onClick={() => open(row.id)}>Mở công việc dịch vụ #{row.id}</button> },
    ]} footer={query.data?.pagination.totalItems > 0 && <TablePagination page={page} totalPages={query.data.pagination.totalPages} pageSize={query.data.pagination.pageSize}
      totalItems={query.data.pagination.totalItems} onPageChange={setPage} disabled={query.loading} label="Phân trang công việc dịch vụ" />} />
  </>
}
