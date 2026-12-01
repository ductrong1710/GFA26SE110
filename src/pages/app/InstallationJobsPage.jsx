import { displayStatus } from '../../utils/vietnamese.js'
import JobReschedulePanel from '../../components/app/JobReschedulePanel'
import { useState } from 'react'
import { Link } from 'react-router-dom'
import { api } from '../../services/api'
import { useApiQuery } from '../../services/api/useApiQuery'
import { useAuth } from '../../context/AuthContext'
import { PERMISSIONS as P } from '../../config/permissions'
import ApiState from '../../components/app/ApiState'
import JobAssignmentForm from '../../components/app/JobAssignmentForm'
import InstallationReports from '../../components/app/InstallationReports'
import InstallationReportForm from '../../components/app/InstallationReportForm'
import InstallationDeviceAllocation from '../../components/app/InstallationDeviceAllocation'
import { DataTable, PageHeader, SectionCard, StatusBadge, TablePagination } from '../../components/app/ui'
import { displayTime } from '../../utils/display'

export default function InstallationJobsPage() {
  const { can, user } = useAuth()
  const [page, setPage] = useState(1)
  const [selected, setSelected] = useState(null)
  const [pending, setPending] = useState(false)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const query = useApiQuery(`installation-jobs:${page}`, signal => api.request('/api/installation-jobs', { query: { page }, signal }))
  async function open(id) {
    setPending(true); setError(''); setNotice(''); setSelected(null)
    try { setSelected(await api.request(`/api/installation-jobs/${id}`)) }
    catch (err) { setError(err.message) } finally { setPending(false) }
  }
  async function start() {
    if (pending) return
    setPending(true); setError(''); setNotice('')
    try {
      setSelected(await api.request(`/api/installation-jobs/${selected.id}/start`, { method: 'POST', body: { expectedRevision: selected.revision } }))
      query.reload(); setNotice("Đã bắt đầu lắp đặt.")
    } catch (err) { setError(err.message) } finally { setPending(false) }
  }
  return <><PageHeader title="Công việc lắp đặt" description="Lịch hẹn, công việc được giao và lịch sử lắp đặt." />
    <ApiState loading={query.loading} error={query.error} />{error && <p role="alert">{error}</p>}{notice && <p role="status">{notice}</p>}
    {selected && <SectionCard title={`Công việc lắp đặt #${selected.id}`} actions={<StatusBadge status={selected.status} />}>
      <h3>{selected.farmName}</h3><p>{selected.farmLocation}</p><p>Kỹ thuật viên #{selected.technicianId} · Lịch hẹn: {displayTime(selected.scheduledAt)}</p>
      <ul>{selected.lines.map(line => <li key={line.id}>{line.quantity} × {line.deviceType} · {line.installationLocation}</li>)}</ul>
      {can(P.INSTALLATIONS_WORK) && selected.technicianId === user?.id && selected.status === 'ASSIGNED' && <button disabled={pending} onClick={start}>Bắt đầu lắp đặt</button>}
      {can(P.INSTALLATIONS_REVIEW) && ['ASSIGNED', 'IN_PROGRESS', 'REWORK'].includes(selected.status) && <JobAssignmentForm key={`${selected.id}:${selected.revision}`} job={selected}
        onSaved={row => { setSelected(row); query.reload(); setNotice("Đã cập nhật phân công."); setError('') }} />}
      <h3>Lịch sử công việc</h3><ol>{selected.history.map(item => <li key={item.id}><strong>{displayStatus(item.action)}</strong> · {displayTime(item.createdAt)} · Người dùng #{item.userId}
        <p>Kỹ thuật viên #{item.technicianId} · Lịch hẹn: {displayTime(item.scheduledAt)}</p><p>{item.note}</p></li>)}</ol>
      {(can(P.INSTALLATIONS_REVIEW) || (can(P.INSTALLATIONS_WORK) && selected.technicianId === user?.id)) && <JobReschedulePanel key={`visits:${selected.id}`} resource="installation-jobs" job={selected} canReview={can(P.INSTALLATIONS_REVIEW)} canRequest={can(P.INSTALLATIONS_WORK) && selected.technicianId === user?.id} onUpdated={row => { setSelected(row); query.reload() }} />}
      <InstallationReports key={selected.id} job={selected} canConfirm={can(P.INSTALLATIONS_CONFIRM)} canReview={can(P.INSTALLATIONS_REVIEW)} onUpdated={row => { setSelected(row); query.reload() }} />
      {can(P.INSTALLATIONS_REVIEW) && ['ASSIGNED', 'IN_PROGRESS', 'REWORK'].includes(selected.status) && <InstallationDeviceAllocation key={`devices:${selected.id}:${selected.revision}`} job={selected} onSaved={() => open(selected.id)} />}
      {can(P.INSTALLATIONS_WORK) && selected.technicianId === user?.id && ['IN_PROGRESS', 'REWORK'].includes(selected.status) && <InstallationReportForm key={`report:${selected.id}:${selected.revision}`} job={selected} onSaved={() => open(selected.id)} />}
      {can(P.RENTALS_MANAGE) && selected.status === 'APPROVED' && <p>Phê duyệt sẽ tạo hợp đồng thuê nháp từ biên bản bàn giao đã ký. <Link to="/app/rental-contracts">Mở hợp đồng thuê</Link> để xác nhận ngày bắt đầu đã thống nhất.</p>}
    </SectionCard>}
    <DataTable caption="Công việc lắp đặt" loading={query.loading} rows={query.data?.items ?? []} columns={[
      { key: 'id', header: "Công việc" }, { key: 'farmId', header: "Nông trại" }, { key: 'technicianId', header: "Kỹ thuật viên" },
      { key: 'scheduledAt', header: "Lịch hẹn", render: displayTime }, { key: 'status', header: "Trạng thái", render: value => <StatusBadge status={value} /> },
      { key: 'action', header: "Thao tác", render: (_, row) => <button disabled={pending} onClick={() => open(row.id)}>Mở công việc #{row.id}</button> },
    ]} footer={query.data?.pagination.totalItems > 0 && <TablePagination page={page} totalPages={query.data.pagination.totalPages} pageSize={query.data.pagination.pageSize}
      totalItems={query.data.pagination.totalItems} onPageChange={setPage} disabled={query.loading} label="Phân trang công việc lắp đặt" />} />
  </>
}
