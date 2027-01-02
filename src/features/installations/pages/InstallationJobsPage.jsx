import { supplementLabels, isSupplementPending } from '../utils/supplementStatus'
import DetailAction from '../../../shared/ui/DetailAction'
import Reschedule from '../../mf01/Reschedule'
import { ScheduleBadge, ScheduleQueue, Reassign, SchedulePanel } from '../../mf01/Schedule'
import { jobSearch } from '../utils/jobNavigation'
import { useEffect, useState } from 'react'
import JobChecklist from '../components/JobChecklist'
import InstallationQueue from '../components/InstallationQueue'
import { Card, Skeleton } from 'antd'
import { Link, useParams, useSearchParams } from 'react-router-dom'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { useAuth } from '../../../app/providers/AuthContext'
import { PERMISSIONS as P } from '../../../app/config/permissions'
import { ROLES } from '../../../app/config/roles'
import ApiState from '../../../shared/components/ApiState'
import Icon from '../../../shared/components/Icon'
import InstallationReports from '../components/InstallationReports'
import InstallationReportForm from '../components/InstallationReportForm'
import InstallationDeviceAllocation from '../components/InstallationDeviceAllocation'
import InstallationAssignmentOverview, { InstallationResponse } from '../components/InstallationAssignmentOverview'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import Breadcrumb from '../../../shared/components/Breadcrumb'
import StockPreparation from '../../inventory/components/StockPreparation'
import InstallationFieldWork from '../components/InstallationFieldWork'
import { DataTable, FilterBar, PageHeader, SectionCard, StatusBadge, TablePagination } from '../../../shared/ui'
import { displayVietnameseTime } from '../../../shared/utils/display'
import '../styles/installation-assignment-overview.css'

const acceptanceLabels = { PENDING_ACCEPTANCE: 'Chờ tiếp nhận', ACCEPTED: 'Chờ chuẩn bị',
  DECLINED: 'Đã từ chối – Chờ phân công lại', ACCEPTANCE_EXPIRED: 'Quá hạn – Chờ phân công lại' }
const assignmentActions = { ASSIGNED: 'Đã phân công', REASSIGNED: 'Đã phân công lại', ACCEPTED: 'Đã tiếp nhận',
  DECLINED: 'Đã từ chối', ACCEPTANCE_EXPIRED: 'Quá hạn tiếp nhận' }

const labels = { ...acceptanceLabels, STOCK_REVIEW: 'Chờ duyệt xuất kho', READY_TO_TRAVEL: 'Sẵn sàng di chuyển',
  TRAVELING: 'Đang di chuyển', AT_FARM: 'Đã đến trang trại', WAITING_SUPPLEMENT: 'Đang xử lý lắp đặt bổ sung',
  AWAITING_CUSTOMER_ACCEPTANCE: 'Chờ khách hàng nghiệm thu',
  AWAITING_ACCEPTANCE_RESOLUTION: 'Chờ xử lý phản ánh nghiệm thu',
  AWAITING_CONTRACT_CONFIRMATION: 'Chờ xác nhận hợp đồng',
  AWAITING_RENTAL_BALANCE: 'Đã nghiệm thu lắp đặt',
  ASSIGNED: 'Đã phân công', IN_PROGRESS: 'Đang lắp đặt', REPORT_SUBMITTED: 'Đã gửi báo cáo',
  OWNER_CONFIRMED: 'Khách hàng đã xác nhận', APPROVED: 'Đã nghiệm thu', REWORK: 'Cần chỉnh sửa' }
function JobStatus({ status, supplementStatus, owner = false }) {
  const tone = ['APPROVED', 'AWAITING_RENTAL_BALANCE', 'OWNER_CONFIRMED'].includes(status) ? 'success'
    : ['DECLINED', 'ACCEPTANCE_EXPIRED', 'REWORK', 'AWAITING_ACCEPTANCE_RESOLUTION'].includes(status) ? 'danger'
    : ['PENDING_ACCEPTANCE', 'ACCEPTED', 'STOCK_REVIEW', 'WAITING_SUPPLEMENT', 'REPORT_SUBMITTED',
      'AWAITING_CUSTOMER_ACCEPTANCE', 'AWAITING_CONTRACT_CONFIRMATION'].includes(status) ? 'warning'
    : 'info'
  return <StatusBadge status={status} label={owner && supplementStatus && supplementStatus !== 'confirmed' ? 'Đang sắp xếp lịch mới' : supplementLabels[supplementStatus] ?? labels[status]} tone={tone} />
}

const jobGroups = { IN_FLIGHT: 'Đang thực hiện', NEEDS_ACTION: 'Cần xử lý', HANDED_OFF: 'Đã chuyển bước' }
const jobRoute = '/app/installation-jobs'
const installationSteps = ['Tiếp nhận nhiệm vụ', 'Chuẩn bị và nhận thiết bị', 'Công tác tại nông trại', 'Lắp đặt, cấu hình và kiểm thử', 'Bàn giao, nghiệm thu và hoàn tất']
const shortSteps = ['Tiếp nhận', 'Chuẩn bị', 'Công tác', 'Lắp đặt', 'Bàn giao']
const workSections = ['progress', 'verification', 'devices', 'tests', 'issues', 'reports']

const stages = ['INTAKE', 'PREPARATION', 'TRAVEL', 'FIELD', 'HANDOVER']

function jobStep(job) {
  const stage = stages.indexOf(job?.progress?.stage)
  if (stage >= 0) return stage
  // Older APIs and a stock mutation awaiting its next job refresh.
  const status = job?.status
  if (['ACCEPTED', 'STOCK_REVIEW'].includes(status)) return 1
  if (['READY_TO_TRAVEL', 'TRAVELING', 'AT_FARM'].includes(status)) return 2
  if (['IN_PROGRESS', 'REWORK', 'WAITING_SUPPLEMENT'].includes(status)) return 3
  if (['REPORT_SUBMITTED', 'OWNER_CONFIRMED', 'APPROVED', 'AWAITING_CUSTOMER_ACCEPTANCE',
    'AWAITING_ACCEPTANCE_RESOLUTION', 'AWAITING_CONTRACT_CONFIRMATION', 'AWAITING_RENTAL_BALANCE'].includes(status)) return 4
  return 0
}

function InstallationProgress({ current, viewing, onSelect }) {
  return <section className="installation-progress" aria-label="Tiến trình lắp đặt">
    <header><h2>Tiến trình lắp đặt</h2><span>Đang xem bước {viewing + 1}/{installationSteps.length}</span></header>
    <ol>{installationSteps.map((label, index) => <li key={label} data-reached={index <= current} data-current={index === current}>
      <button type="button" aria-label={label} disabled={index > current} aria-current={index === viewing ? 'step' : undefined}
        onClick={() => onSelect(index)}>
        <span aria-hidden="true">{index < current ? '✓' : index + 1}</span><span className="step-label">{label}</span><span className="step-short">{shortSteps[index]}</span>
      </button>
    </li>)}</ol>
  </section>
}

export default function InstallationJobsPage() {
  const { activeRole } = useAuth()
  const admin = activeRole === ROLES.ADMINISTRATOR
  const technician = activeRole === ROLES.TECHNICIAN
  const owner = activeRole === ROLES.FARM_OWNER
  const [params, setParams] = useSearchParams()
  const raw = Number(params.get('page'))
  const page = Number.isInteger(raw) && raw > 0 && raw <= 21474836 ? raw : 1
  const search = (params.get('search') ?? '').trim().slice(0, 255)
  const status = Object.hasOwn(labels, params.get('status')) ? params.get('status') : ''
  const group = admin && Object.hasOwn(jobGroups, params.get('group')) ? params.get('group') : ''
  const query = useApiQuery('installation-jobs:' + JSON.stringify([page, search, status, group]), signal =>
    api.request('/api/installation-jobs', { query: { page, search: search || undefined,
      status: group ? undefined : status || undefined, statusGroup: group || undefined }, signal }))
  const filters = { search, ...(group ? { group } : { status }) }
  const pagination = query.data?.pagination
  const jobs = <>
    <FilterBar key={search} label="Tìm nhiệm vụ lắp đặt" onSubmit={event =>
      setParams({ ...filters, search: new FormData(event.currentTarget).get('search').trim() })}
      actions={<button type="submit" className="app-ui-button">Tìm kiếm</button>}>
      <label>Tìm kiếm<input name="search" type="search" maxLength={255} defaultValue={search} placeholder="Mã nhiệm vụ, khách hàng hoặc trang trại" /></label>
      <label>Trạng thái<select value={admin ? group : status} onChange={event =>
        setParams({ search: new FormData(event.currentTarget.form).get('search').trim(), [admin ? 'group' : 'status']: event.target.value })}>
        <option value="">{admin ? 'Tất cả' : 'Tất cả trạng thái'}</option>
        {Object.entries(admin ? jobGroups : labels).map(([code, label]) => <option key={code} value={code}>{label}</option>)}
      </select></label>
    </FilterBar>
    <DataTable vietnamese caption="Công việc lắp đặt" loading={query.loading} error={query.error?.message}
      rows={query.data?.items ?? []} columns={[
        { key: 'id', header: 'Mã nhiệm vụ', render: value => '#' + value },
        { key: 'customerName', header: 'Khách hàng' }, { key: 'farmName', header: 'Trang trại', render: (value, row) => row.zoneExpansionId ? <>{value}<br /><small>Thuê cho khu vực mới</small></> : value },
        { key: 'scheduledAt', header: 'Lịch lắp đặt', render: (value, row) => isSupplementPending(row) ? 'Đang sắp xếp lịch mới' : displayVietnameseTime(value) },
        { key: 'status', header: 'Trạng thái', render: (value, row) => <JobStatus status={value} supplementStatus={row.supplementStatus} owner={owner} /> },
        ...(activeRole === ROLES.FARM_OWNER ? [] : [{ key: 'schedule', header: 'Tình trạng lịch', render: s => <ScheduleBadge schedule={s} /> }]),
        { key: 'action', header: 'Thao tác', render: (_, row) => <div className="mf-actions"><DetailAction
          to={jobRoute + '/' + row.id + (params.size ? '?' + params : '')} />{!owner && <Reassign schedule={row.schedule} reload={query.reload} />}</div> },
      ]} footer={pagination?.totalItems > 0 && <TablePagination page={page} totalPages={pagination.totalPages} pageSize={pagination.pageSize}
        totalItems={pagination.totalItems} onPageChange={next => setParams({ ...filters, page: next })} />} />
  </>
  return <>
    <PageHeader title="Công việc lắp đặt" />
    {technician && <div className="app-ui-actions"><Link className="app-ui-button" to="/app/technician-calendar">Lịch công tác</Link></div>}
    {admin && <InstallationQueue />}
    {activeRole === ROLES.FARM_OWNER ? jobs : <ScheduleQueue kind="installation" rows={query.data?.items} reload={query.reload}>
      {jobs}
    </ScheduleQueue>}
  </>
}

export function InstallationJobDetailPage() {
  const { jobId } = useParams()
  return <InstallationJobDetail key={jobId} jobId={jobId} />
}

export function InstallationWorkspacePage({ devicePlacement = false }) {
  const { jobId, serialId } = useParams()
  const [params] = useSearchParams()
  const zonePlacement = devicePlacement && !serialId
  const zone = params.get('zone')
  const overview = jobSearch(params, { work: 'devices', zone })
  const { can, user } = useAuth()
  const valid = /^[1-9]\d*$/.test(jobId ?? '') && Number(jobId) <= 2147483647
  const query = useApiQuery('installation-workspace:' + jobId,
    signal => api.request('/api/installation-jobs/' + jobId, { signal }), valid)
  const job = query.data
  const allowed = job?.id === Number(jobId) && job.technicianId === user?.id && can(P.INSTALLATIONS_WORK)
  const content = <>
    <ApiState vietnamese loading={query.loading} error={query.error ??
      (!valid ? { message: 'Mã công việc lắp đặt không hợp lệ.' } : null)} reload={valid ? query.reload : undefined} />
    {job && (allowed ? <InstallationFieldWork key={user.id + ':' + jobId + ':' + (serialId ?? '')} job={job} workspace={!devicePlacement}
      zonePlacement={zonePlacement} placementSerialId={devicePlacement ? serialId : undefined}
      placementDraftKey={devicePlacement && serialId ? JSON.stringify([user.id, jobId, serialId]) : undefined} />
      : <p role="alert">Không có quyền làm việc trên nhiệm vụ này.</p>)}
  </>
  return <div className="app-ui">
    <Breadcrumb parents={[
      { to: jobRoute + jobSearch(params), label: 'Công việc lắp đặt' },
      { to: jobRoute + '/' + jobId + overview, label: 'Công việc #' + jobId },
    ]} current={zonePlacement ? 'Xác nhận vị trí lắp đặt thiết bị' : devicePlacement ? 'Xác nhận vị trí lắp đặt' : 'Đo và xác minh ranh giới'} />
    {devicePlacement ? content : <SectionCard className="installation-workspace-card" aria-label="Thực địa">{content}</SectionCard>}
  </div>
}

function InstallationJobDetail({ jobId }) {
  const [params, setParams] = useSearchParams()
  const { can, user, activeRole } = useAuth()
  const owner = activeRole === ROLES.FARM_OWNER
  const [pending, setPending] = useState(false)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [declining, setDeclining] = useState(false)
  const [reason, setReason] = useState('')
  const [now, setNow] = useState(() => Date.now())
  const [viewedStep, setViewedStep] = useState(null)
  const validJobId = /^[1-9]\d*$/.test(jobId ?? '') && Number(jobId) <= 2147483647
  const query = useApiQuery('installation-job:' + jobId, signal => api.request('/api/installation-jobs/' + jobId, { signal }), validJobId, 8000, { keepDataOnReload: true })
  const selected = ![403, 404].includes(query.error?.status) && query.data?.id === Number(jobId) ? query.data : null
  const setSelected = query.replaceData
  const paidJob = Boolean(selected?.acceptanceDeadlineAt)
  const technicianCanWork = can(P.INSTALLATIONS_WORK) && selected?.technicianId === user?.id
  const canViewField = paidJob && selected?.trip && (can(P.INSTALLATIONS_REVIEW) || technicianCanWork)
  const currentStep = jobStep(selected)
  const requestedWork = params.get('work')
  const reviewingReturns = canViewField && can(P.INSTALLATIONS_REVIEW) && requestedWork === 'devices' &&
    selected.progress?.outstandingReturns > 0
  const hasWorkLink = canViewField && (currentStep >= 2 || reviewingReturns) && workSections.includes(requestedWork)
  const notificationStep = technicianCanWork && paidJob && requestedWork === 'intake' ? 0
    : technicianCanWork && paidJob && requestedWork === 'stock' && currentStep >= 1 ? 1 : null
  const viewingStep = notificationStep ?? (viewedStep?.phase === currentStep ? viewedStep.index : currentStep)
  const showOverview = !paidJob || viewingStep === 0
  const fieldSection = canViewField && (viewingStep >= 2 || reviewingReturns)
  const showResult = paidJob && viewingStep === 4 && selected.hasCustomerAcceptance && can(P.INSTALLATION_ACCEPTANCE_VIEW)
  const ownerResult = owner && showResult
  const showStock = !reviewingReturns && paidJob && technicianCanWork && currentStep >= 1 && viewingStep === 1
  const waiting = selected?.status === 'PENDING_ACCEPTANCE'
  const hasDeadline = Number.isFinite(Date.parse(selected?.acceptanceDeadlineAt))
  const timeLeft = hasDeadline ? Math.max(0, Math.ceil((Date.parse(selected.acceptanceDeadlineAt) - now) / 1000)) : 0
  const allowResponse = waiting && selected.technicianId === user?.id && can(P.INSTALLATIONS_WORK) && timeLeft > 0
  useEffect(() => {
    if (!waiting) return
    const update = () => setNow(Date.now())
    update()
    const timer = setInterval(update, 1000)
    return () => clearInterval(timer)
  }, [waiting, selected?.acceptanceDeadlineAt])
  function selectStep(index) {
    setViewedStep({ phase: currentStep, index })
    if (params.has('work')) {
      const next = new URLSearchParams(params)
      next.delete('work')
      setParams(next, { replace: true })
    }
  }
  async function start() {
    if (pending) return
    setPending(true); setError(''); setNotice('')
    try {
      setSelected(await api.request(`/api/installation-jobs/${selected.id}/start`, { method: 'POST', body: { expectedRevision: selected.revision } }))
      query.reload(); setNotice('Đã bắt đầu lắp đặt.')
    } catch (err) { setError(err.message) } finally { setPending(false) }
  }
  async function respond(accept) {
    if (pending || !allowResponse || (!accept && !reason.trim())) return
    setPending(true); setError(''); setNotice('')
    try {
      await api.request(`/api/installation-jobs/${selected.id}/assignment-response`, { method: 'POST', retry: false,
        body: { expectedRevision: selected.revision, accept, reason: accept ? null : reason.trim() } })
      setSelected(await api.request(`/api/installation-jobs/${selected.id}`))
      setDeclining(false)
      setNotice(accept ? 'Đã tiếp nhận nhiệm vụ. Chờ chuẩn bị thiết bị.' : 'Đã từ chối nhiệm vụ.')
    } catch (err) { setError(err.message) }
    finally { setPending(false) }
  }
  const farm = selected?.farmName?.trim() || selected?.survey?.farmName?.trim() || 'Chưa có thông tin trang trại'
  const technician = selected?.technicianName?.trim() || (selected?.technicianId ? '#' + selected.technicianId : 'Chưa có thông tin kỹ thuật viên')
  const overviewError = !validJobId ? { message: 'Mã công việc lắp đặt không hợp lệ.' }
    : query.error ?? (!query.loading && !selected ? { message: 'Không tìm thấy công việc lắp đặt.' } : null)
  return <><Breadcrumb parents={[{ to: jobRoute + jobSearch(params), label: 'Công việc lắp đặt' }]} current={`Công việc #${jobId}`} />
    <SectionCard className={owner ? 'installation-job-card owner-installation' : 'installation-job-card'} aria-label="Chi tiết công việc lắp đặt">
      {selected && <header className={fieldSection ? 'installation-overview-header installation-job-heading' : 'installation-overview-header'}>
        <div><p>Công việc lắp đặt #{selected.id}</p><h1>{farm}</h1></div>
        <div><p>Khách hàng</p><strong>{selected.survey?.customerName || 'Chưa cung cấp'}</strong></div>
        <div><p>Kỹ thuật viên</p><strong>{technician}</strong></div>
        <div><p>Lịch lắp đặt</p><strong>{isSupplementPending(selected) ? 'Đang sắp xếp lịch mới' : displayVietnameseTime(selected.scheduledAt)}</strong></div>
        <JobStatus status={selected.status} supplementStatus={selected.supplementStatus} owner={owner} />
      </header>}
      {!selected && <PageHeader title="Chi tiết công việc lắp đặt" />}
      {query.loading ? <div role="status" aria-label="Đang tải nhiệm vụ"><Skeleton active /></div>
        : <ApiState vietnamese error={overviewError} reload={validJobId ? query.reload : undefined} />}
      {error && <p role="alert">{error}</p>}{notice && <p role="status">{notice}</p>}
      {selected?.schedule && !owner && <SchedulePanel schedule={selected.schedule} reload={query.reload} employee={selected.technicianName}>
        {technicianCanWork && <Reschedule schedule={selected.schedule} reload={query.reload} />}
      </SchedulePanel>}
      {paidJob && <InstallationProgress current={currentStep} viewing={viewingStep} onSelect={selectStep} />}
      {paidJob && viewingStep !== currentStep && <div className="installation-back-to-step">
        <button type="button" className="app-ui-button" onClick={() => selectStep(currentStep)}>Về bước hiện tại</button>
      </div>}
      {paidJob && viewingStep === 2 && !fieldSection && !reviewingReturns && <JobChecklist title={installationSteps[2]} rows={[
        { name: 'Khởi hành', done: currentStep > 2 || ['TRAVELING', 'AT_FARM'].includes(selected.status), active: selected.status === 'READY_TO_TRAVEL' },
        { name: 'Xác nhận đến nông trại', done: currentStep > 2 || selected.status === 'AT_FARM', active: selected.status === 'TRAVELING' },
      ]} />}
      {paidJob && showOverview && <JobChecklist title={installationSteps[0]} rows={[
        { name: 'Tiếp nhận phân công', done: currentStep > 0, active: waiting && allowResponse,
          text: currentStep > 0 ? 'Đã tiếp nhận' : waiting && !timeLeft && hasDeadline ? 'Đã hết hạn' : labels[selected.status],
          reason: currentStep === 0 && (!waiting || (hasDeadline && !timeLeft)) && 'Chờ Admin phân công lại.' },
      ]} />}
      {selected && showOverview && <InstallationAssignmentOverview job={selected} farm={farm}
        response={waiting && <InstallationResponse deadline={hasDeadline ? selected.acceptanceDeadlineAt : null}
          seconds={timeLeft} allowed={allowResponse} pending={pending} onAccept={() => respond(true)}
          onDecline={() => { setError(''); setReason(''); setDeclining(true) }} />}>
        {selected.hasCustomerAcceptance && can(P.INSTALLATION_ACCEPTANCE_VIEW) &&
          <Link className="app-ui-button" to={jobRoute + '/' + selected.id + '/acceptance' + jobSearch(params)}>Xem kết quả lắp đặt</Link>}
        {declining && <ManagementDialog title="Từ chối nhiệm vụ" onClose={() => setDeclining(false)} closeDisabled={pending} closeLabel="Đóng">
          <form className="management-form" onSubmit={event => { event.preventDefault(); void respond(false) }}>
            <label>Lý do từ chối<textarea required maxLength={1000} value={reason} onChange={event => setReason(event.target.value)} /></label>
            {error && <p role="alert">{error}</p>}
            <button className="app-ui-button app-ui-button--primary" disabled={pending || !allowResponse || !reason.trim()}>Xác nhận từ chối</button>
          </form>
        </ManagementDialog>}
        {can(P.INSTALLATIONS_WORK) && selected.technicianId === user?.id && selected.status === 'ASSIGNED' && <button disabled={pending} onClick={start}>Bắt đầu lắp đặt</button>}
        {!waiting && selected.history?.length > 0 && <details className="installation-overview-section"><summary>Lịch sử nhiệm vụ</summary><ol>{selected.history.map(item => <li key={item.id}>
          <strong>{assignmentActions[item.action] ?? 'Cập nhật nhiệm vụ'}</strong> · {displayVietnameseTime(item.createdAt)}
          <p>KTV #{item.technicianId} · Lịch {displayVietnameseTime(item.scheduledAt)}</p><p>{item.note}</p></li>)}</ol></details>}
        {!paidJob && <InstallationReports key={selected.id} job={selected} canConfirm={can(P.INSTALLATIONS_CONFIRM)} canReview={can(P.INSTALLATIONS_REVIEW)}
          reportLink={can(P.INSTALLATIONS_REVIEW) ? reportId => '/app/installation-reports/' + selected.id + '/' + reportId : undefined}
          onUpdated={row => { setSelected(row); query.reload() }} />}
        {!paidJob && can(P.INSTALLATIONS_REVIEW) && ['ASSIGNED', 'IN_PROGRESS', 'REWORK'].includes(selected.status) && <InstallationDeviceAllocation key={`devices:${selected.id}:${selected.revision}`} job={selected} onSaved={query.reload} />}
        {!paidJob && can(P.INSTALLATIONS_WORK) && selected.technicianId === user?.id && ['IN_PROGRESS', 'REWORK'].includes(selected.status) && <InstallationReportForm key={`report:${selected.id}:${selected.revision}`} job={selected} onSaved={query.reload} />}
        {can(P.RENTALS_MANAGE) && selected.status === 'APPROVED' && <p><Link to="/app/rental-contracts">Mở hợp đồng thuê</Link> để xác nhận ngày bắt đầu.</p>}
      </InstallationAssignmentOverview>}
      {(showStock || (!paidJob && technicianCanWork && ['ACCEPTED', 'STOCK_REVIEW', 'READY_TO_TRAVEL'].includes(selected?.status))) &&
        <StockPreparation job={selected} paidJob={paidJob}
          onChanged={fresh => {
            setSelected({ ...selected, progress: undefined, status: fresh.jobStatus, revision: fresh.jobRevision })
            if (fresh.receivedAt && fresh.jobStatus === 'READY_TO_TRAVEL') {
              setNotice('Đã xuất kho. Xem thiết bị đã nhận ở bước Chuẩn bị và nhận thiết bị, sau đó kiểm tra lịch khởi hành.')
            }
          }} />}
      {paidJob && !showOverview && !showStock && !fieldSection && !ownerResult &&
        <Card size="small" title={installationSteps[viewingStep]}><p>{labels[selected.status] ?? 'Chưa có nội dung cho bước này.'}</p></Card>}
      {fieldSection && <InstallationFieldWork job={selected} showTravel={viewingStep === 2} showChecklist={viewingStep >= 3} progressOnly={viewingStep === 2 && !hasWorkLink} defaultWork={viewingStep === 2 ? 'progress'
        : viewingStep === 4 ? 'reports' : 'devices'} onChanged={() => {
          api.request('/api/installation-jobs/' + jobId, { toast: false }).then(setSelected, () => {})
        }} />}
      {ownerResult && <section className="owner-handover" aria-label="Kết quả lắp đặt">
        <span className="owner-handover-icon" aria-hidden="true"><Icon name="clipboardList" size={22} /></span>
        <div>
          <h2>{selected.status === 'AWAITING_CUSTOMER_ACCEPTANCE' ? 'Kiểm tra kết quả trước khi nghiệm thu' : 'Kết quả lắp đặt'}</h2>
          <p>{selected.status === 'AWAITING_CUSTOMER_ACCEPTANCE'
            ? 'Đối chiếu vị trí thiết bị, số đo và ảnh lắp đặt tại vườn trước khi xác nhận hoặc gửi phản hồi.'
            : 'Xem vị trí thiết bị, kết quả kiểm thử và ảnh lắp đặt tại vườn.'}</p>
        </div>
        <Link className="app-ui-button app-ui-button--primary" to={jobRoute + '/' + selected.id + '/acceptance'}>Xem kết quả lắp đặt</Link>
      </section>}
      {showResult && !owner &&
        <Link className="app-ui-button" to={jobRoute + '/' + selected.id + '/acceptance'}>Xem kết quả lắp đặt</Link>}
    </SectionCard>
  </>
}
