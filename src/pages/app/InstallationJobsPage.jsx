import { useEffect, useState } from 'react'
import { Link, useParams, useSearchParams } from 'react-router-dom'
import { api } from '../../services/api'
import { useApiQuery } from '../../services/api/useApiQuery'
import { useAuth } from '../../context/AuthContext'
import { PERMISSIONS as P } from '../../config/permissions'
import { ROLES } from '../../config/roles'
import ApiState from '../../components/app/ApiState'
import JobAssignmentForm, { InstallationTripTimes } from '../../components/app/JobAssignmentForm'
import InstallationReports from '../../components/app/InstallationReports'
import InstallationReportForm from '../../components/app/InstallationReportForm'
import InstallationDeviceAllocation from '../../components/app/InstallationDeviceAllocation'
import InstallationSurveySnapshot from '../../components/app/InstallationSurveySnapshot'
import ManagementDialog from '../../components/app/ManagementDialog'
import Breadcrumb from '../../components/Breadcrumb'
import StockPreparation from '../../components/app/StockPreparation'
import InstallationFieldWork from '../../components/app/InstallationFieldWork'
import { DataTable, FilterBar, PageHeader, SectionCard, StatusBadge, TablePagination } from '../../components/app/ui'
import { displayVietnameseTime } from '../../utils/display'

const acceptanceLabels = { PENDING_ACCEPTANCE: 'Chờ kỹ thuật viên tiếp nhận', ACCEPTED: 'Đã tiếp nhận – Chờ chuẩn bị thiết bị',
  DECLINED: 'Đã từ chối – Chờ phân công lại', ACCEPTANCE_EXPIRED: 'Quá hạn – Chờ phân công lại' }
const assignmentActions = { ASSIGNED: 'Đã phân công', REASSIGNED: 'Đã phân công lại', ACCEPTED: 'Đã tiếp nhận',
  DECLINED: 'Đã từ chối', ACCEPTANCE_EXPIRED: 'Quá hạn tiếp nhận' }

const labels = { ...acceptanceLabels, STOCK_REVIEW: 'Chờ duyệt xuất kho', READY_TO_TRAVEL: 'Sẵn sàng di chuyển',
  TRAVELING: 'Đang di chuyển', AT_FARM: 'Đã đến trang trại', WAITING_SUPPLEMENT: 'Chờ bổ sung thiết bị',
  AWAITING_CUSTOMER_ACCEPTANCE: 'Chờ khách hàng nghiệm thu',
  AWAITING_ACCEPTANCE_RESOLUTION: 'Chờ xử lý phản ánh nghiệm thu',
  AWAITING_CONTRACT_CONFIRMATION: 'Chờ xác nhận hợp đồng',
  AWAITING_RENTAL_BALANCE: 'Đã nghiệm thu lắp đặt',
  ASSIGNED: 'Đã phân công', IN_PROGRESS: 'Đang lắp đặt', REPORT_SUBMITTED: 'Đã gửi báo cáo',
  OWNER_CONFIRMED: 'Khách hàng đã xác nhận', APPROVED: 'Đã nghiệm thu', REWORK: 'Cần chỉnh sửa' }
const jobGroups = { IN_FLIGHT: 'Đang thực hiện', NEEDS_ACTION: 'Cần xử lý', HANDED_OFF: 'Đã chuyển bước' }
const jobRoute = '/app/installation-jobs'

export default function InstallationJobsPage() {
  const { activeRole } = useAuth()
  const admin = activeRole === ROLES.ADMINISTRATOR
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
  return <>
    <PageHeader title="Công việc lắp đặt" />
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
        { key: 'scheduledAt', header: 'Lịch lắp đặt', render: displayVietnameseTime },
        { key: 'status', header: 'Trạng thái', render: value => <StatusBadge status={value} label={labels[value]} /> },
        { key: 'action', header: 'Thao tác', render: (_, row) => <Link className="app-ui-button"
          to={jobRoute + '/' + row.id + (params.size ? '?' + params : '')}>Xem chi tiết</Link> },
      ]} footer={pagination?.totalItems > 0 && <TablePagination page={page} totalPages={pagination.totalPages} pageSize={pagination.pageSize}
        totalItems={pagination.totalItems} onPageChange={next => setParams({ ...filters, page: next })} />} />
  </>
}

export function InstallationJobDetailPage() {
  const { jobId } = useParams()
  return <InstallationJobDetail key={jobId} jobId={jobId} />
}

function InstallationJobDetail({ jobId }) {
  const [params] = useSearchParams()
  const { can, user } = useAuth()
  const [pending, setPending] = useState(false)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [declining, setDeclining] = useState(false)
  const [reason, setReason] = useState('')
  const [now, setNow] = useState(() => Date.now())
  const [showCalendar, setShowCalendar] = useState(false)
  const [calendarStart] = useState(() => new Date().toISOString())
  const query = useApiQuery('installation-job:' + jobId, signal => api.request('/api/installation-jobs/' + jobId, { signal }), true, 8000)
  const selected = query.data
  const setSelected = query.replaceData
  const calendar = useApiQuery(`installation-calendar:${calendarStart}`, signal => api.request('/api/operations/calendar', { signal,
    query: { from: calendarStart, to: new Date(Date.parse(calendarStart) + 7 * 86400000).toISOString() } }), showCalendar)
  const paidJob = Boolean(selected?.acceptanceDeadlineAt)
  const fieldSection = paidJob && (can(P.INSTALLATIONS_WORK) || can(P.INSTALLATIONS_REVIEW)) && selected?.trip &&
    ['devices', 'tests', 'issues', 'reports'].includes(params.get('work'))
  const waiting = selected?.status === 'PENDING_ACCEPTANCE'
  const timeLeft = Math.max(0, Math.ceil((Date.parse(selected?.acceptanceDeadlineAt) - now) / 1000))
  const allowResponse = waiting && selected.technicianId === user?.id && can(P.INSTALLATIONS_WORK) && timeLeft > 0
  useEffect(() => {
    if (!waiting) return
    const update = () => setNow(Date.now())
    update()
    const timer = setInterval(update, 1000)
    return () => clearInterval(timer)
  }, [waiting, selected?.acceptanceDeadlineAt])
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
      if (accept) setSelected(await api.request(`/api/installation-jobs/${selected.id}`))
      else setSelected({ ...selected, status: 'DECLINED' })
      setDeclining(false)
      calendar.reload()
      setNotice(accept ? 'Đã tiếp nhận nhiệm vụ. Chờ chuẩn bị thiết bị.' : 'Đã từ chối nhiệm vụ.')
    } catch (err) { setError(err.message) }
    finally { setPending(false) }
  }
  return <><Breadcrumb parents={[{ to: jobRoute + (params.size ? '?' + params : ''), label: 'Công việc lắp đặt' }]} current="Chi tiết" />
    <PageHeader className={fieldSection ? 'installation-job-heading' : undefined} title={'Nhiệm vụ lắp đặt #' + jobId} actions={selected && <>
      {fieldSection && params.get('work') !== 'tests' && <span>{selected.farmName}</span>}
      <StatusBadge status={selected.status} label={labels[selected.status]} />
    </>} />
    <ApiState vietnamese {...query} />{error && <p role="alert">{error}</p>}{notice && <p role="status">{notice}</p>}
    {!fieldSection && (can(P.INSTALLATIONS_WORK) || can(P.INSTALLATIONS_REVIEW)) && <details onToggle={event => setShowCalendar(event.currentTarget.open)}>
      <summary>Lịch công tác KTV · 7 ngày tới</summary>
      <ApiState vietnamese {...calendar} />
      {calendar.data && <DataTable caption="Lịch công tác KTV" rows={[...calendar.data.installations, ...calendar.data.services]
        .filter(row => !['DECLINED', 'ACCEPTANCE_EXPIRED'].includes(row.status))
        .map(row => ({ ...row, id: `${row.type}-${row.id}`, workStartAt: row.tripStartAt ?? row.scheduledAt,
          workEndAt: row.tripEndAt ?? row.endAt }))} columns={[
        { key: 'farmName', header: 'Trang trại' }, { key: 'technicianId', header: 'KTV' },
        { key: 'workStartAt', header: 'Bắt đầu công tác', render: displayVietnameseTime },
        { key: 'workEndAt', header: 'Kết thúc công tác', render: displayVietnameseTime },
      ]} />}
    </details>}
    {selected && !fieldSection && <SectionCard title="Thông tin lắp đặt">
      {selected.hasCustomerAcceptance && can(P.INSTALLATION_ACCEPTANCE_VIEW) &&
        <Link className="app-ui-button" to={jobRoute + '/' + selected.id + '/acceptance'}>Xem kết quả lắp đặt</Link>}
      {paidJob ? <p>Kỹ thuật viên {selected.technicianName ?? '#' + selected.technicianId} · Lịch lắp đặt {displayVietnameseTime(selected.scheduledAt)} đến {displayVietnameseTime(selected.scheduledEndAt)}</p>
        : <><h3>{selected.farmName}</h3><p>{selected.farmLocation}</p><p>Kỹ thuật viên {selected.technicianName ?? '#' + selected.technicianId} · Lịch lắp đặt {displayVietnameseTime(selected.scheduledAt)}</p></>}
      {selected.trip && <InstallationTripTimes trip={selected.trip} />}
      {selected.survey ? <>
        <p>Khách hàng {selected.survey.customerName} · {selected.survey.phone}</p>
        <h3>Dữ liệu khảo sát tham khảo</h3>
        <InstallationSurveySnapshot survey={selected.survey} zones={selected.survey.zones} useReportMap />
        <p>Ghi chú nhiệm vụ {selected.history.findLast(item => ['ASSIGNED', 'REASSIGNED'].includes(item.action))?.note}</p>
      </> : <ul>{selected.lines.map(line => <li key={line.id}>{line.quantity} × {line.deviceType} · {line.installationLocation}</li>)}</ul>}
      {waiting && <>
        <p>Hạn tiếp nhận {displayVietnameseTime(selected.acceptanceDeadlineAt)}</p>
        <p role="timer">{timeLeft > 0 ? [Math.floor(timeLeft / 3600), Math.floor(timeLeft / 60) % 60, timeLeft % 60]
          .map(unit => String(unit).padStart(2, '0')).join(':') : 'Đã hết hạn tiếp nhận'}</p>
        {allowResponse && <div className="app-ui-actions">
          <button type="button" className="app-ui-button app-ui-button--primary" disabled={pending} onClick={() => respond(true)}>Tiếp nhận nhiệm vụ</button>
          <button type="button" className="app-ui-button" disabled={pending} onClick={() => { setError(''); setReason(''); setDeclining(true) }}>Từ chối nhiệm vụ</button>
        </div>}
      </>}
      {declining && <ManagementDialog title="Từ chối nhiệm vụ" onClose={() => setDeclining(false)} closeDisabled={pending} closeLabel="Đóng">
        <form className="management-form" onSubmit={event => { event.preventDefault(); void respond(false) }}>
          <label>Lý do từ chối<textarea required maxLength={1000} value={reason} onChange={event => setReason(event.target.value)} /></label>
          {error && <p role="alert">{error}</p>}
          <button className="app-ui-button" disabled={pending || !allowResponse || !reason.trim()}>Xác nhận từ chối</button>
        </form>
      </ManagementDialog>}
      {can(P.INSTALLATIONS_WORK) && selected.technicianId === user?.id && selected.status === 'ASSIGNED' && <button disabled={pending} onClick={start}>Bắt đầu lắp đặt</button>}
      {can(P.INSTALLATIONS_REVIEW) && ((!paidJob && ['ASSIGNED', 'IN_PROGRESS', 'REWORK'].includes(selected.status)) || acceptanceLabels[selected.status]) &&
        <JobAssignmentForm key={`${selected.id}:${selected.revision}`} job={selected} requiresAcceptance={paidJob}
          onSaved={row => { setSelected(row); calendar.reload(); setNotice(paidJob ? 'Đã cập nhật phân công.' : 'Đã cập nhật phân công.'); setError('') }} />}
      <h3>Lịch sử nhiệm vụ</h3><ol>{selected.history.map(item => <li key={item.id}>
        <strong>{assignmentActions[item.action] ?? 'Cập nhật nhiệm vụ'}</strong> · {displayVietnameseTime(item.createdAt)}
        <p>KTV #{item.technicianId} · Lịch {displayVietnameseTime(item.scheduledAt)}</p><p>{item.note}</p></li>)}</ol>
      {!paidJob && <InstallationReports key={selected.id} job={selected} canConfirm={can(P.INSTALLATIONS_CONFIRM)} canReview={can(P.INSTALLATIONS_REVIEW)}
        reportLink={can(P.INSTALLATIONS_REVIEW) ? reportId => '/app/installation-reports/' + selected.id + '/' + reportId : undefined}
        onUpdated={row => { setSelected(row); query.reload() }} />}
      {!paidJob && can(P.INSTALLATIONS_REVIEW) && ['ASSIGNED', 'IN_PROGRESS', 'REWORK'].includes(selected.status) && <InstallationDeviceAllocation key={`devices:${selected.id}:${selected.revision}`} job={selected} onSaved={query.reload} />}
      {!paidJob && can(P.INSTALLATIONS_WORK) && selected.technicianId === user?.id && ['IN_PROGRESS', 'REWORK'].includes(selected.status) && <InstallationReportForm key={`report:${selected.id}:${selected.revision}`} job={selected} onSaved={query.reload} />}
      {can(P.RENTALS_MANAGE) && selected.status === 'APPROVED' && <p><Link to="/app/rental-contracts">Mở hợp đồng thuê</Link> để xác nhận ngày bắt đầu.</p>}
    </SectionCard>}
    {selected && can(P.INSTALLATIONS_WORK) && selected.technicianId === user?.id &&
      ['ACCEPTED', 'STOCK_REVIEW', 'READY_TO_TRAVEL'].includes(selected.status) &&
      <StockPreparation job={selected} onChanged={fresh => setSelected({ ...selected, status: fresh.jobStatus, revision: fresh.jobRevision })} />}
    {paidJob && selected.trip && (can(P.INSTALLATIONS_REVIEW) || can(P.INSTALLATIONS_WORK) && selected.technicianId === user?.id) &&
      !['DECLINED', 'ACCEPTANCE_EXPIRED', 'PENDING_ACCEPTANCE'].includes(selected.status) &&
      <InstallationFieldWork job={selected} onChanged={() => {
        api.request('/api/installation-jobs/' + jobId, { toast: false }).then(setSelected, () => {})
      }} />}
  </>
}
