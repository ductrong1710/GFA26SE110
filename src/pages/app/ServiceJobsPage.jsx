import { displayStatus } from '../../utils/vietnamese.js'
import { useEffect, useState } from 'react'
import { Link, Navigate, useLocation, useParams, useSearchParams } from 'react-router-dom'
import { api } from '../../services/api'
import { useApiQuery } from '../../services/api/useApiQuery'
import { useAuth } from '../../context/AuthContext'
import { PERMISSIONS as P } from '../../config/permissions'
import ApiState from '../../components/app/ApiState'
import EvidenceImages from '../../components/app/EvidenceImages'
import ConsultationDraftGuard, { DraftGuardGroup } from '../../components/app/ConsultationDraftGuard'
import ServiceJobAssignmentForm from '../../components/app/ServiceJobAssignmentForm'
import ServiceReportForm from '../../components/app/ServiceReportForm'
import ServiceReports from '../../components/app/ServiceReports'
import ServicePlan from '../../components/app/ServicePlan'
import { operationHistoryLabels, serviceTypeLabels } from '../../config/operationLabels'
import ServiceVisits from '../../components/app/ServiceVisits'
import ServiceMaterialRequests from '../../components/app/ServiceMaterialRequests'
import { DataTable, PageHeader, SectionCard, StatusBadge, TablePagination } from '../../components/app/ui'
import { displayTime } from '../../utils/display'
import { positiveRouteNumber } from '../../utils/routeParams'

const listPath = '/app/service-jobs'

export default function ServiceJobsPage() {
  const { id } = useParams()
  const [params, setParams] = useSearchParams()
  const { state } = useLocation()
  const { user, activeRole } = useAuth()
  const page = positiveRouteNumber(params.get('page'), 1)
  const suffix = page > 1 ? '?page=' + page : ''
  const list = { to: listPath + suffix, label: 'Danh sách công việc dịch vụ' }
  const rawId = id ?? params.get('jobId')
  if (rawId === null) return <ServiceJobList page={page} suffix={suffix} onPageChange={next => setParams(next > 1 ? { page: next } : {})} />
  const jobId = positiveRouteNumber(rawId)
  if (!jobId) return <><PageHeader title="Công việc dịch vụ" breadcrumbs={[list]} /><p role="alert">Mã công việc dịch vụ không hợp lệ.</p></>
  if (!id) return <Navigate replace to={listPath + '/' + jobId + suffix} state={state} />
  return <ServiceJobDetail key={`${user?.id}:${activeRole}:${jobId}`} jobId={jobId} parent={state?.serviceJobParent ?? list} />
}

function ServiceJobList({ page, suffix, onPageChange }) {
  const query = useApiQuery(`service-jobs:${page}`, signal => api.request('/api/service-jobs', { query: { page }, signal }))
  return <><PageHeader title="Bảo trì và sửa chữa" description="Lịch sửa chữa và bảo trì được phân công." />
    <DataTable caption="Bảo trì và sửa chữa" rows={query.data?.items ?? []} loading={query.loading}
      error={query.error?.message} errorAction={<button type="button" onClick={query.reload}>Thử lại</button>}
      emptyState={<p>{page > 1 ? <>Trang này chưa có công việc dịch vụ. <Link to={listPath}>Về trang đầu</Link></> : 'Chưa có công việc dịch vụ.'}</p>} columns={[
        { key: 'id', header: 'Công việc' }, { key: 'deviceCode', header: 'Thiết bị' }, { key: 'type', header: 'Loại', render: displayStatus },
        { key: 'scheduledAt', header: 'Lịch hẹn', render: displayTime }, { key: 'status', header: 'Trạng thái', render: value => <StatusBadge status={value} /> },
        { key: 'action', header: 'Thao tác', render: (_, row) => <Link to={listPath + '/' + row.id + suffix}>Mở công việc dịch vụ #{row.id}</Link> },
      ]} footer={query.data?.pagination.totalItems > 0 && <TablePagination {...query.data.pagination} page={page} onPageChange={onPageChange}
        disabled={query.loading} label="Phân trang công việc dịch vụ" />} />
  </>
}

function ServiceJobDetail({ jobId, parent }) {
  const { can, user } = useAuth()
  const [params] = useSearchParams()
  const { state } = useLocation()
  const [pending, setPending] = useState(false)
  const [error, setError] = useState('')
  const detail = useApiQuery(`service-job:${jobId}`, signal => api.request(`/api/service-jobs/${jobId}`, { signal }))
  const selected = detail.data
  const setSelected = detail.replaceData
  const canWork = selected && can(P.SERVICE_JOBS_WORK) && selected.technicianId === user?.id
  const canReview = can(P.SERVICE_JOBS_MANAGE)
  const canDecideAsOwner = can(P.SERVICE_JOBS_CONFIRM) && selected?.canDecideAsOwner !== false
  const [reason, setReason] = useState('')
  const deadline = selected?.status === 'PENDING_ACCEPTANCE' ? selected.responseDeadlineAt : null
  const reload = detail.reload
  useEffect(() => {
    if (!deadline) return
    const timer = setTimeout(reload, Math.max(0, Date.parse(deadline) - Date.now()) + 150)
    return () => clearTimeout(timer)
  }, [deadline, reload])
  async function act(action, fields = {}) {
    if (pending) return
    setPending(true); setError('')
    try {
      setSelected(await api.request(`/api/service-jobs/${jobId}/${action}`, { method: 'POST', body: { expectedRevision: selected.revision, ...fields } }))
      setReason('')
    } catch (cause) {
      setError(cause.message)
      if (cause.status === 403 || cause.status === 409) detail.reload()
    } finally { setPending(false) }
  }
  const jobParams = new URLSearchParams(params)
  jobParams.delete('visit')
  jobParams.delete('materials')
  jobParams.delete('materialPage')
  jobParams.delete('movement')
  const jobUrl = listPath + '/' + jobId + (jobParams.size ? '?' + jobParams : '')
  const materialsUrl = new URL(jobUrl, window.location.origin)
  materialsUrl.searchParams.set('materials', 'list')
  const visitUrl = new URL(jobUrl, window.location.origin)
  visitUrl.searchParams.set('visit', String(selected?.visitNumber ?? 1))
  if (params.has('visit')) return selected
    ? <ServiceVisits job={selected} number={positiveRouteNumber(params.get('visit'))} jobUrl={jobUrl} parent={parent}
        userId={user.id} admin={canReview} technician={canWork} onUpdated={setSelected} reloadJob={detail.reload} />
    : <><PageHeader title="Chuyến dịch vụ" breadcrumbs={[parent, { to: jobUrl, label: 'Công việc #' + jobId, state }]} /><ApiState {...detail} /></>
  if (params.has('materials')) return selected && (canWork || canReview)
    ? <ServiceMaterialRequests key={params.get('materials')} job={selected} parent={parent} jobUrl={jobUrl} userId={user.id} admin={canReview} />
    : <><PageHeader title="Vật tư dịch vụ" breadcrumbs={[parent, { to: jobUrl, label: `Công việc #${jobId}`, state }]} />
      <ApiState {...detail} />{selected && <p role="alert">Chỉ quản trị viên hoặc kỹ thuật viên phụ trách được xem phiếu vật tư.</p>}</>
  return <DraftGuardGroup><PageHeader title={`Công việc dịch vụ #${jobId}`} breadcrumbs={[parent]} />
    <ApiState loading={detail.loading} error={detail.error} reload={detail.reload} />
    {pending && <p role="status">Đang lưu…</p>}{error && <p role="alert">{error}</p>}
    {selected && <SectionCard title={`Công việc dịch vụ #${selected.id}`} actions={<StatusBadge status={selected.status} />}>
      <p>{serviceTypeLabels[selected.type] ?? 'Không xác định'} · {selected.deviceCode} · Nông trại #{selected.farmId}</p><p>{selected.installationLocation}</p>
      {selected.installedDevice && <p>{selected.installedDevice.name} · {selected.installedDevice.sku} · {selected.installedDevice.serial} · {selected.installedDevice.farmName}
        {' · '}{selected.installedDevice.zoneName || 'Cấp nông trại'} · Hợp đồng #{selected.installedDevice.rentalContractId}</p>}
      <p>{selected.currentDeviceCode === null ? 'Đã tháo thiết bị cũ, đang chờ lắp thiết bị thay thế.' : `Thiết bị hiện tại: ${selected.currentDeviceCode ?? selected.deviceCode}`}</p>
      {selected.replacements?.length > 0 && <section aria-label="Lịch sử thay thiết bị"><h3>Lịch sử thay thiết bị</h3><ol>{selected.replacements.map(item => <li key={item.id}>
        <strong>{item.oldDeviceCode} → {item.newDeviceCode}</strong> · {displayTime(item.createdAt)} · Kỹ thuật viên #{item.technicianId}<p>{item.note}</p>
      </li>)}</ol></section>}
      <p>Kỹ thuật viên #{selected.technicianId}{!selected.departureAt && <> · {displayTime(selected.scheduledAt)}{selected.scheduledEndAt && ' đến ' + displayTime(selected.scheduledEndAt)} (giờ Việt Nam)</>}</p>
      <p style={{ whiteSpace: 'pre-wrap' }}>{selected.description}</p><EvidenceImages images={selected.images} />
      {selected.departureAt && <p>Rời trụ sở {displayTime(selected.departureAt)} · Đến nông trại {displayTime(selected.scheduledAt)} · Về trụ sở {displayTime(selected.scheduledEndAt)}</p>}
      {deadline && <p>Hạn phản hồi: {displayTime(deadline)} (giờ Việt Nam)</p>}
      {canWork && deadline && <fieldset disabled={pending} className="management-form"><legend>Phản hồi lời mời</legend>
        <ConsultationDraftGuard isDirty={() => Boolean(reason.trim())} busy={pending} title="Lý do từ chối chưa gửi" />
        <button type="button" className="app-ui-button app-ui-button--primary" onClick={() => act('assignment-response', { accept: true })}>Nhận công việc</button>
        <label>Lý do từ chối<textarea maxLength={2000} value={reason} onChange={event => setReason(event.target.value)} /></label>
        <button type="button" className="app-ui-button" disabled={!reason.trim()} onClick={() => act('assignment-response', { accept: false, reason: reason.trim() })}>Từ chối công việc</button>
      </fieldset>}
      {canWork && ['ASSIGNED', 'ACCEPTED'].includes(selected.status) && <button className="app-ui-button app-ui-button--primary" disabled={pending} onClick={() => act('start')}>Bắt đầu công việc dịch vụ</button>}
      <Link className="app-ui-button" to={visitUrl.pathname + visitUrl.search} state={state}>Chuyến dịch vụ</Link>
      {(canWork || canReview) && <Link className="app-ui-button" to={materialsUrl.pathname + materialsUrl.search} state={state}>Phiếu vật tư</Link>}
      {can(P.SERVICE_JOBS_MANAGE) && ['PENDING_ACCEPTANCE', 'ACCEPTED', 'DECLINED', 'INVITATION_EXPIRED', 'ASSIGNED', 'IN_PROGRESS', 'REWORK', 'CLOSED'].includes(selected.status) && <ServiceJobAssignmentForm key={selected.revision} job={selected} onSaved={setSelected} />}
      <h3>Lịch sử công việc</h3><ol>{selected.history.map(item => <li key={item.id}><strong>{operationHistoryLabels[item.action] ?? displayStatus(item.action)}</strong> · {displayTime(item.createdAt)} · Người dùng #{item.userId}
        <p>Kỹ thuật viên #{item.technicianId} · {displayTime(item.scheduledAt)}</p><p>{item.note}</p></li>)}</ol>
      {selected.electronicAcceptance && canDecideAsOwner &&
        <ServicePlan job={selected} ownerView onUpdated={setSelected} />}
      <ServiceReports job={selected} canConfirm={canDecideAsOwner} canReview={can(P.SERVICE_JOBS_MANAGE)} onUpdated={setSelected} />
      {(can(P.SERVICE_JOBS_MANAGE) || canWork) && <ServicePlan job={selected}
        canWork={canWork} canReview={can(P.SERVICE_JOBS_MANAGE)} onUpdated={setSelected}>
        {(ready, needsRefresh, onConflict) => canWork &&
          <ServiceReportForm job={selected} available={ready && ['IN_PROGRESS', 'REWORK'].includes(selected.status)}
            needsRefresh={needsRefresh} onConflict={onConflict} onSaved={detail.reload} />}
      </ServicePlan>}
    </SectionCard>}
  </DraftGuardGroup>
}
