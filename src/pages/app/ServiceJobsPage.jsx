import { useState } from 'react'
import { useSearchParams } from 'react-router-dom'
import { api } from '../../services/api'
import { useApiQuery } from '../../services/api/useApiQuery'
import { useAuth } from '../../context/AuthContext'
import { PERMISSIONS as P } from '../../config/permissions'
import ApiState from '../../components/app/ApiState'
import EvidenceImages from '../../components/app/EvidenceImages'
import ServiceJobAssignmentForm from '../../components/app/ServiceJobAssignmentForm'
import ServiceReportForm from '../../components/app/ServiceReportForm'
import ServiceReports from '../../components/app/ServiceReports'
import ServicePlan from '../../components/app/ServicePlan'
import { operationHistoryLabels, serviceTypeLabels } from '../../config/operationLabels'
import { getStatusLabel } from '../../components/app/ui/uiState'
import { DataTable, PageHeader, SectionCard, StatusBadge, TablePagination } from '../../components/app/ui'
import { displayTime } from '../../utils/display'

export default function ServiceJobsPage() {
  const { can, user } = useAuth()
  const [page, setPage] = useState(1)
  const [params] = useSearchParams()
  const [selectedId, setSelectedId] = useState(() => {
    const id = Number(params.get('jobId'))
    return Number.isSafeInteger(id) && id > 0 ? id : null
  })
  const [pending, setPending] = useState(false)
  const [error, setError] = useState('')
  const query = useApiQuery(`service-jobs:${page}`, signal => api.request('/api/service-jobs', { query: { page }, signal }))
  const detail = useApiQuery(`service-job:${selectedId}`, signal => api.request(`/api/service-jobs/${selectedId}`, { signal }), Boolean(selectedId))
  const selected = detail.data
  const setSelected = detail.replaceData
  function open(id) {
    setError('')
    if (id === selectedId) detail.reload()
    else setSelectedId(id)
  }
  async function start() {
    if (pending) return
    setPending(true); setError('')
    try { setSelected(await api.request(`/api/service-jobs/${selected.id}/start`, { method: 'POST', body: { expectedRevision: selected.revision } })); query.reload() }
    catch (cause) { setError(cause.message) } finally { setPending(false) }
  }
  return <><PageHeader title="Công việc dịch vụ" description="Lịch sửa chữa và bảo trì đã được phân công." />
    <ApiState loading={query.loading} error={query.error} reload={query.reload} />
    <ApiState loading={detail.loading} error={detail.error} reload={detail.reload} />
    {pending && <p role="status">Đang tải công việc dịch vụ…</p>}{error && <p role="alert">{error}</p>}
    {selected && <SectionCard title={`Công việc dịch vụ #${selected.id}`} actions={<StatusBadge status={selected.status} />}>
      <p>{serviceTypeLabels[selected.type] ?? 'Không xác định'} · {selected.deviceCode} · Nông trại #{selected.farmId}</p><p>{selected.installationLocation}</p>
      {selected.installedDevice && <p>{selected.installedDevice.name} · {selected.installedDevice.sku} · {selected.installedDevice.serial} · {selected.installedDevice.farmName}
        {' · '}{selected.installedDevice.zoneName || 'Cấp nông trại'} · Hợp đồng #{selected.installedDevice.rentalContractId}</p>}
      <p>Thiết bị hiện tại: {selected.currentDeviceCode ?? selected.deviceCode}</p>
      {selected.replacements?.length > 0 && <section aria-label="Lịch sử thay thế thiết bị"><h3>Lịch sử thay thế</h3><ol>{selected.replacements.map(item => <li key={item.id}>
        <strong>{item.oldDeviceCode} → {item.newDeviceCode}</strong> · {displayTime(item.createdAt)} · Kỹ thuật viên #{item.technicianId}<p>{item.note}</p>
      </li>)}</ol></section>}
      <p>Kỹ thuật viên #{selected.technicianId} · {displayTime(selected.scheduledAt)}</p>
      <p style={{ whiteSpace: 'pre-wrap' }}>{selected.description}</p><EvidenceImages images={selected.images} />
      {can(P.SERVICE_JOBS_WORK) && selected.technicianId === user?.id && selected.status === 'ASSIGNED' && <button disabled={pending} onClick={start}>Bắt đầu công việc dịch vụ</button>}
      {can(P.SERVICE_JOBS_MANAGE) && ['ASSIGNED', 'IN_PROGRESS', 'REWORK', 'CLOSED'].includes(selected.status) && <ServiceJobAssignmentForm key={`${selected.id}:${selected.revision}`} job={selected} onSaved={row => { setSelected(row); query.reload() }} />}
      <h3>Lịch sử công việc</h3><ol>{selected.history.map(item => <li key={item.id}><strong>{operationHistoryLabels[item.action] ?? getStatusLabel(item.action)}</strong> · {displayTime(item.createdAt)} · Người dùng #{item.userId}
        <p>Kỹ thuật viên #{item.technicianId} · {displayTime(item.scheduledAt)}</p><p>{item.note}</p></li>)}</ol>
      <ServiceReports key={selected.id} job={selected} canConfirm={can(P.SERVICE_JOBS_CONFIRM)} canReview={can(P.SERVICE_JOBS_MANAGE)} onUpdated={row => { setSelected(row); query.reload() }} />
      {(can(P.SERVICE_JOBS_MANAGE) || (can(P.SERVICE_JOBS_WORK) && selected.technicianId === user?.id)) && <ServicePlan key={`plan:${selected.id}:${selected.revision}`} job={selected}
        canWork={can(P.SERVICE_JOBS_WORK) && selected.technicianId === user?.id} canReview={can(P.SERVICE_JOBS_MANAGE)}
        onUpdated={row => { setSelected(row); query.reload() }}>
        {ready => ready && can(P.SERVICE_JOBS_WORK) && selected.technicianId === user?.id && ['IN_PROGRESS', 'REWORK'].includes(selected.status) &&
          <ServiceReportForm job={selected} onSaved={() => { open(selected.id); query.reload() }} />}
      </ServicePlan>}
    </SectionCard>}
    <DataTable caption="Công việc dịch vụ" rows={query.data?.items ?? []} loading={query.loading} columns={[
      { key: 'id', header: 'Công việc' }, { key: 'deviceCode', header: 'Thiết bị' }, { key: 'type', header: 'Loại', render: type => serviceTypeLabels[type] ?? 'Không xác định' },
      { key: 'scheduledAt', header: 'Lịch hẹn', render: displayTime }, { key: 'status', header: 'Trạng thái', render: value => <StatusBadge status={value} /> },
      { key: 'action', header: 'Thao tác', render: (_, row) => <button disabled={pending} onClick={() => open(row.id)}>Mở công việc dịch vụ #{row.id}</button> },
    ]} footer={query.data?.pagination.totalItems > 0 && <TablePagination page={page} totalPages={query.data.pagination.totalPages} pageSize={query.data.pagination.pageSize}
      totalItems={query.data.pagination.totalItems} onPageChange={setPage} disabled={query.loading} label="Phân trang công việc dịch vụ" />} />
  </>
}
