import { displayStatus } from '../../../shared/utils/vietnamese.js'
import { useEffect, useState } from 'react'
import { Link, useLocation, useSearchParams } from 'react-router-dom'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { useAuth } from '../../../app/providers/AuthContext'
import { PERMISSIONS as P } from '../../../app/config/permissions'
import ApiState from '../../../shared/components/ApiState'
import EvidenceImages from '../../../shared/components/EvidenceImages'
import ConsultationDraftGuard, { DraftGuardGroup } from '../../consultations/components/ConsultationDraftGuard'
import ServiceJobAssignmentForm from './ServiceJobAssignmentForm'
import ServiceReportForm from './ServiceReportForm'
import ServiceReports from './ServiceReports'
import ServicePlan from './ServicePlan'
import { operationHistoryLabels, serviceTypeLabels } from '../../../shared/constants/operationLabels'
import ServiceVisits from './ServiceVisits'
import ServiceMaterialRequests from './ServiceMaterialRequests'
import { PageHeader, SectionCard, StatusBadge } from '../../../shared/ui'
import { displayTime } from '../../../shared/utils/display'
import { positiveRouteNumber } from '../../../shared/utils/routeParams'
import { listPath } from '../constants/serviceJobPath.js'

export function ServiceJobDetail({ jobId, parent }) {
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
