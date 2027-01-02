import { supplementLabels, isSupplementPending } from '../utils/supplementStatus'
import DetailAction from '../../../shared/ui/DetailAction'
import PaymentStatus from '../../payments/components/PaymentStatus'
import { useState } from 'react'
import { Tabs } from 'antd'
import { Link, Navigate, useNavigate, useParams, useSearchParams } from 'react-router-dom'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { useAuth } from '../../../app/providers/AuthContext'
import { PERMISSIONS as P } from '../../../app/config/permissions'
import Breadcrumb from '../../../shared/components/Breadcrumb'
import Icon from '../../../shared/components/Icon'
import ApiState from '../../../shared/components/ApiState'
import InstallationDossiers from '../components/InstallationDossiers'
import EvidenceImages from '../../../shared/components/EvidenceImages'
import PaidInstallationDossier from '../components/PaidInstallationDossier'
import { ROLES } from '../../../app/config/roles'
import JobAssignmentForm, { InstallationTripTimes } from '../components/JobAssignmentForm'
import { DataTable, FilterBar, PageHeader, SectionCard, StatusBadge, TablePagination } from '../../../shared/ui'
import { displayVietnameseTime, formatVnd } from '../../../shared/utils/display'
import '../styles/installation-request-detail.css'

const listPath = '/app/installation-requests'
const apiPath = '/api/installation-requests'
const requestGroups = { PENDING: 'Chờ xử lý', ASSIGNED: 'Đã phân công', NEEDS_ACTION: 'Cần xử lý lại' }
const labels = {
  WAITING_CONFIRMATION: 'Chờ xác nhận hồ sơ lắp đặt',
  WAITING_CONTRACT_SIGNATURE: 'Chờ khách hàng xác nhận hợp đồng',
  READY_TO_ASSIGN: 'Chờ phân công', SUBMITTED: 'Chờ duyệt', RETURNED: 'Đã trả lại', ASSIGNED: 'Đã phân công',
  PENDING_ACCEPTANCE: 'Chờ tiếp nhận', ACCEPTED: 'Chờ chuẩn bị',
  DECLINED: 'Đã từ chối – Chờ phân công lại', ACCEPTANCE_EXPIRED: 'Quá hạn – Chờ phân công lại',
  IN_PROGRESS: 'Đang lắp đặt', REPORT_SUBMITTED: 'Đã nộp báo cáo', OWNER_CONFIRMED: 'Khách hàng đã xác nhận',
  APPROVED: 'Đã nghiệm thu', REWORK: 'Cần chỉnh sửa',
  STOCK_REVIEW: 'Chờ duyệt xuất kho', AWAITING_DEVICE_RECEIPT: 'Chờ nhận thiết bị', READY_TO_TRAVEL: 'Sẵn sàng di chuyển',
  TRAVELING: 'Đang di chuyển', AT_FARM: 'Đã đến trang trại', WAITING_SUPPLEMENT: 'Đang xử lý lắp đặt bổ sung',
  AWAITING_CUSTOMER_ACCEPTANCE: 'Chờ khách hàng nghiệm thu',
  AWAITING_ACCEPTANCE_RESOLUTION: 'Chờ xử lý phản ánh nghiệm thu',
  AWAITING_CONTRACT_CONFIRMATION: 'Chờ xác nhận hợp đồng',
  AWAITING_RENTAL_BALANCE: 'Đã nghiệm thu lắp đặt',
}
const actions = { ASSIGNED: 'Phân công', REASSIGNED: 'Phân công lại', ACCEPTED: 'Tiếp nhận', DECLINED: 'Từ chối',
  ACCEPTANCE_EXPIRED: 'Quá hạn tiếp nhận', STARTED: 'Bắt đầu lắp đặt', REPORT_SUBMITTED: 'Nộp báo cáo',
  OWNER_CONFIRMED: 'Khách hàng xác nhận', APPROVED: 'Duyệt nghiệm thu', RETURNED: 'Trả lại', DEVICES_ALLOCATED: 'Cấp phát thiết bị' }
const assignable = ['ASSIGNED', 'PENDING_ACCEPTANCE', 'ACCEPTED', 'DECLINED', 'ACCEPTANCE_EXPIRED', 'IN_PROGRESS', 'REWORK']
const validId = value => /^[1-9]\d{0,9}$/.test(value ?? '') && Number(value) <= 2147483647
const date = value => value ? displayVietnameseTime(value) : '—'
const badge = (status, jobStatus, label) => {
  const code = jobStatus ?? (status === 'APPROVED' ? 'READY_TO_ASSIGN' : status)
  return <StatusBadge status={code} label={label ?? labels[code] ?? 'Không xác định'} />
}
const errorText = (error, fallback) => error && ({ message: error.status === 403 ? 'Bạn không có quyền truy cập yêu cầu này.'
  : error.status === 404 ? 'Không tìm thấy yêu cầu lắp đặt.' : fallback })

function withFilters(path, params) {
  const filters = new URLSearchParams(params)
  filters.delete('requestId')
  return filters.size ? path + '?' + filters.toString() : path
}

export default function InstallationRequestsPage() {
  const { can, activeRole } = useAuth()
  const admin = activeRole === ROLES.ADMINISTRATOR
  const [params, setParams] = useSearchParams()
  const oldId = params.get('requestId')
  const search = (params.get('search') ?? '').trim().slice(0, 255)
  const status = Object.hasOwn(labels, params.get('status')) ? params.get('status') : ''
  const group = admin && Object.hasOwn(requestGroups, params.get('group')) ? params.get('group') : ''
  const endpoint = admin && (!status || group) ? '/api/admin/installation-requests' : apiPath
  const candidate = Number(params.get('page'))
  const page = Number.isSafeInteger(candidate) && candidate > 0 && candidate <= 21474836 ? candidate : 1
  const filter = endpoint === apiPath ? status : group
  const query = useApiQuery(endpoint + JSON.stringify([page, search, filter]),
    signal => api.request(endpoint, { query: { page, search: search || undefined, status: filter || undefined }, signal }), !validId(oldId))
  const pagination = query.data?.pagination
  if (validId(oldId)) return <Navigate replace to={withFilters(listPath + '/' + oldId, params)} />
  function update(values) {
    const next = new URLSearchParams(params)
    for (const [key, value] of Object.entries(values)) {
      if (value) next.set(key, value)
      else next.delete(key)
    }
    setParams(next)
  }
  return <>
    <PageHeader title="Yêu cầu lắp đặt" actions={can(P.INSTALLATIONS_REVIEW) &&
      <Link className="app-ui-button" to={withFilters(listPath + '/dossiers', params)}>Hồ sơ chờ duyệt</Link>} />
    <FilterBar key={search} label="Tìm và lọc yêu cầu lắp đặt" onSubmit={event =>
      update({ search: new FormData(event.currentTarget).get('search').trim(), page: null })}
      actions={<button type="submit" className="app-ui-button app-ui-button--primary">Tìm kiếm</button>}>
      <label>Tìm kiếm<input type="search" name="search" defaultValue={search} maxLength={255} placeholder="Mã yêu cầu, khách hàng hoặc trang trại" /></label>
      <label>Trạng thái<select value={admin ? group : status} onChange={event => update({
        ...(admin ? { group: event.target.value, status: null } : { status: event.target.value }), search: new FormData(event.currentTarget.form).get('search').trim(), page: null,
      })}>
        <option value="">{admin ? 'Tất cả' : 'Tất cả trạng thái'}</option>
        {Object.entries(admin ? requestGroups : labels).filter(([code]) => admin || code !== 'WAITING_CONFIRMATION').map(([code, label]) => <option key={code} value={code}>{label}</option>)}
      </select></label>
    </FilterBar>
    <DataTable vietnamese caption="Yêu cầu lắp đặt" rows={(query.data?.items ?? []).map(row => ({ ...row, id: row.id ?? (row.requestId ? 'request-' + row.requestId : 'proposal-' + row.proposalId) }))} loading={query.loading}
      error={errorText(query.error, 'Không thể tải danh sách yêu cầu lắp đặt.')?.message}
      errorAction={<button type="button" className="app-ui-button" onClick={query.reload}>Thử lại</button>}
      columns={[
        { key: 'id', header: 'Mã hồ sơ', render: (value, row) => row.requestId || typeof value === 'number'
          ? '#' + (row.requestId ?? value) : 'Phương án #' + row.proposalId },
        { key: 'customerName', header: 'Khách hàng' }, { key: 'farmName', header: 'Trang trại', render: (name, row) => row.zoneExpansionId ? <>{name}<br /><small>Thuê cho khu vực mới</small></> : name },
        { key: 'requestedInstallationAt', header: 'Lịch lắp đặt đề nghị', render: date },
        { key: 'technicianName', header: 'Kỹ thuật viên', render: name => name ?? 'Chưa phân công' },
        { key: 'status', header: 'Trạng thái', render: (status, row) => badge(status, row.jobStatus, row.supplementStatus ? (admin ? supplementLabels[row.supplementStatus] : 'Đang sắp xếp lịch mới') : undefined) },
        { key: 'action', header: 'Thao tác', render: (_, row) => <DetailAction
          to={withFilters(listPath + (row.requestId || typeof row.id === 'number'
            ? '/' + (row.requestId ?? row.id) : '/proposals/' + row.proposalId), params)}
          aria-label={row.requestId || typeof row.id === 'number' ? 'Chi tiết yêu cầu #' + (row.requestId ?? row.id)
            : 'Chi tiết phương án #' + row.proposalId} /> },
      ]} footer={pagination?.totalItems > 0 && <TablePagination page={page} totalPages={pagination.totalPages}
        pageSize={pagination.pageSize} totalItems={pagination.totalItems} onPageChange={next => update({ page: next === 1 ? null : next })}
        disabled={query.loading} itemLabel="yêu cầu" />} />
  </>
}

function Facts({ fields }) {
  return <dl className="installation-request-facts">{fields.map(([label, value, icon]) =>
    <div key={label}><dt>{label}</dt><dd>{icon && <span className="installation-request-fact-icon">
      <Icon name={icon} size={15} /></span>}{value ?? '—'}</dd></div>)}</dl>
}

function DetailCard({ title, icon, ...props }) {
  return <SectionCard {...props} title={<span className="installation-request-card-title">
    <span className="installation-request-card-icon"><Icon name={icon} size={19} /></span>{title}
  </span>} />
}

function EquipmentGroup({ name, months, lines }) {
  const [limit, setLimit] = useState(6)
  const count = lines.reduce((total, line) => total + line.quantity, 0)
  return <section className="installation-request-zone">
    <header><h3>{name}</h3><strong>{count} thiết bị</strong></header>
    {months != null && <p>Thời hạn thuê {months} tháng</p>}
    {!lines.length && <p>Chưa có thiết bị.</p>}
    <ul>{lines.slice(0, limit).map(line => <li key={line.id}>
      <span>{line.productName || line.deviceType}
        {line.installationLocation && line.installationLocation !== name && <small>{line.installationLocation}</small>}
      </span>
      <strong>× {line.quantity}</strong>
    </li>)}</ul>
    {lines.length > 6 && <button type="button" className="app-ui-button"
      onClick={() => setLimit(limit < lines.length ? limit + 6 : 6)}>
      {limit < lines.length ? 'Xem thêm ' + Math.min(6, lines.length - limit) + ' dòng' : 'Thu gọn'}
    </button>}
  </section>
}

function RequestEquipment({ request }) {
  const zones = request.zones ?? []
  const groups = new Map(zones.map(zone => [zone.id, []]))
  const shared = []
  const unassigned = []
  for (const line of request.lines ?? []) {
    const rows = line.surveyZoneId == null ? shared : groups.get(line.surveyZoneId) ?? unassigned
    rows.push(line)
  }
  return <DetailCard className="request-equipment" title="Khu vực và thiết bị cần lắp" icon="mapPin">
    <div className="request-equipment-groups">
      {zones.map(zone => <EquipmentGroup key={zone.id} name={zone.name} months={zone.rentalMonths} lines={groups.get(zone.id)} />)}
      {shared.length > 0 && <EquipmentGroup name={zones.length ? 'Dùng chung toàn nông trại' : 'Thiết bị tại nông trại'}
        months={request.rentalMonths} lines={shared} />}
      {unassigned.length > 0 && <EquipmentGroup name="Chưa xác định khu vực" lines={unassigned} />}
      {!zones.length && !request.lines?.length && <p>Chưa có thiết bị.</p>}
    </div>
  </DetailCard>
}

const assignmentSteps = [
  ['Phân công', []],
  ['Tiếp nhận', ['ACCEPTED', 'STOCK_REVIEW', 'AWAITING_DEVICE_RECEIPT', 'READY_TO_TRAVEL']],
  ['Thực hiện', ['TRAVELING', 'AT_FARM', 'IN_PROGRESS', 'WAITING_SUPPLEMENT', 'REPORT_SUBMITTED', 'REWORK',
    'AWAITING_CUSTOMER_ACCEPTANCE', 'AWAITING_ACCEPTANCE_RESOLUTION']],
  ['Hoàn thành', ['APPROVED', 'OWNER_CONFIRMED', 'AWAITING_CONTRACT_CONFIRMATION', 'AWAITING_RENTAL_BALANCE']],
]

export function PaidInstallationRequestPage() {
  const { proposalId } = useParams()
  const [params] = useSearchParams()
  const navigate = useNavigate()
  const requestLink = id => withFilters(listPath + '/' + id, params)
  return <>
    <PageHeader title={'Xác nhận hồ sơ lắp đặt · Phương án #' + proposalId}
      breadcrumbs={[{ to: withFilters(listPath, params), label: 'Yêu cầu lắp đặt' }]} />
    {validId(proposalId) ? <PaidInstallationDossier proposalId={proposalId} requestLink={requestLink} onConfirmed={result => {
      if (result?.installationRequestId) navigate(requestLink(result.installationRequestId), { replace: true })
    }} /> : <p role="alert">Mã phương án không hợp lệ.</p>}
  </>
}

export function InstallationRequestDetailPage() {
  const { requestId } = useParams()
  return <InstallationRequestDetail key={requestId} requestId={requestId} />
}

function InstallationRequestDetail({ requestId }) {
  const [params, setParams] = useSearchParams()
  const { can, activeRole } = useAuth()
  const owner = activeRole === ROLES.FARM_OWNER
  const [note, setNote] = useState('')
  const [pending, setPending] = useState(false)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const query = useApiQuery(apiPath + '/' + requestId, signal => api.request(apiPath + '/' + requestId, { signal }), validId(requestId))
  const request = query.data
  const assignment = request?.assignment
  const jobQuery = useApiQuery('installation-assignment:' + assignment?.id,
    signal => api.request('/api/installation-jobs/' + assignment.id, { signal }), Boolean(assignment), 5000)
  const job = jobQuery.data
  const title = validId(requestId) ? 'Chi tiết yêu cầu #' + requestId : 'Chi tiết yêu cầu'
  const reviewer = can(P.INSTALLATIONS_REVIEW)
  const contractGate = useApiQuery('installation-contract:' + requestId,
    signal => api.request('/api/electronic-rentals/assignment/' + requestId, { signal }),
    reviewer && Boolean(request?.requiresAcceptance) && !request.cropConversionEstimateId && !assignment, 5000)
  const listFilters = new URLSearchParams(params)
  listFilters.delete('section')
  const backPath = withFilters(listPath, listFilters)
  const section = params.get('section')
  const activeTab = ['assignment', 'records', 'history'].includes(section) ? section
    : request?.status === 'SUBMITTED' || request?.status === 'RETURNED' ? 'records' : 'assignment'
  const jobStatus = job?.status ?? assignment?.status
  const needsContract = request?.requiresAcceptance && !request.cropConversionEstimateId && !assignment && !contractGate.data?.canAssign
  const contractPending = reviewer && needsContract
  const status = jobStatus ?? (needsContract && !request.zoneExpansionId ? 'WAITING_CONTRACT_SIGNATURE' : null)
  const canAssign = reviewer && request?.status === 'APPROVED' && (assignment ? job && assignable.includes(job.status)
    : request.cropConversionEstimateId || !request.requiresAcceptance || contractGate.data?.canAssign)
  const technicianName = (job?.technicianName ?? assignment?.technicianName)?.trim()
  const history = owner ? job?.history?.filter(row =>
    ['ASSIGNED', 'REASSIGNED', 'ACCEPTED', 'STARTED', 'OWNER_CONFIRMED', 'APPROVED'].includes(row.action)) : job?.history
  const showResult = owner && job?.hasCustomerAcceptance && can(P.INSTALLATION_ACCEPTANCE_VIEW)
  const currentStep = Math.max(0, assignmentSteps.findIndex(([, statuses]) => statuses.includes(jobStatus)))

  async function review(event) {
    event.preventDefault()
    const action = event.nativeEvent.submitter?.value
    if (!action || pending) return
    setPending(true); setError(''); setNotice('')
    try {
      query.replaceData(await api.request(apiPath + '/' + request.id + '/' + action, { method: 'POST', body: { note } }))
      setNote('')
      setNotice(action === 'approve' ? 'Đã duyệt yêu cầu, có thể lập lịch lắp đặt.' : 'Đã trả yêu cầu để chỉnh sửa.')
    } catch { setError('Không thể cập nhật yêu cầu. Hãy tải lại và kiểm tra trạng thái.') }
    finally { setPending(false) }
  }

  function assignmentSaved(row) {
    query.replaceData({ ...request, assignment: { id: row.id, technicianName: row.technicianName, status: row.status } })
    if (assignment?.id === row.id) jobQuery.replaceData(row)
    setNotice(request.requiresAcceptance ? 'Đã phân công. Chờ kỹ thuật viên tiếp nhận.' : 'Đã lưu phân công kỹ thuật viên.')
  }

  return <div className="app-ui installation-request-detail">
    {owner ? <Link className="installation-request-back" to={backPath}>Yêu cầu lắp đặt</Link> : <>
      <Breadcrumb parents={[{ to: backPath, label: 'Yêu cầu lắp đặt' }]} current={title} />
      <PageHeader className="installation-request-heading" title={title} />
    </>}
    {!validId(requestId) && <p role="alert">Mã yêu cầu lắp đặt không hợp lệ.</p>}
    <ApiState vietnamese {...query} error={errorText(query.error, 'Không thể tải chi tiết yêu cầu lắp đặt.')} />
    {notice && <p role="status">{notice}</p>}
    {request && <div className="installation-request-sheet">
      <section className="installation-request-progress" aria-label="Trạng thái công việc">
        <ol className="installation-request-steps">
          {assignmentSteps.map(([label], index) => <li key={label} aria-current={currentStep === index ? 'step' : undefined}
            data-complete={index < currentStep}><span className="installation-request-step-dot" aria-hidden="true" /><span>{label}</span></li>)}
        </ol>
      </section>
      <DetailCard className="installation-request-summary" title="Thông tin yêu cầu" icon="report"
        actions={((canAssign && activeTab !== 'assignment') || (assignment?.id && can(P.INSTALLATION_JOBS_VIEW))) && <>
          {canAssign && activeTab !== 'assignment' && <a className="app-ui-button app-ui-button--primary" href="#installation-assignment"
            onClick={event => {
              event.preventDefault()
              setParams(previous => {
                const next = new URLSearchParams(previous)
                next.set('section', 'assignment')
                return next
              })
            }}>Phân công KTV</a>}
          {assignment?.id && can(P.INSTALLATION_JOBS_VIEW) && <Link className={owner ? 'app-ui-button app-ui-button--primary' : 'app-ui-button'}
            to={'/app/installation-jobs/' + assignment.id + (showResult ? '/acceptance' : '')}>
            {showResult ? 'Xem kết quả lắp đặt' : owner ? 'Theo dõi lắp đặt' : 'Xem công việc'}
          </Link>}
        </>}>
        <Facts fields={[
          [owner ? 'Loại yêu cầu' : 'Loại công việc', request.zoneExpansionId ? 'Lắp đặt khu vực mới' : request.rentalSupplementId
            ? 'Lắp đặt thiết bị bổ sung' : request.cropConversionId ? 'Lắp đặt khi chuyển đổi cây trồng' : 'Lắp đặt thiết bị', 'settings'],
          ['Trang trại', request.farmName ?? ('#' + request.farmId), 'home'],
          [owner ? 'Kỹ thuật viên' : 'Phân công', technicianName || 'Chưa phân công kỹ thuật viên', 'userCheck'],
          ['Trạng thái', badge(request.status, status, owner && isSupplementPending(job) ? 'Đang sắp xếp lịch mới' : supplementLabels[job?.supplementStatus])],
        ]} />
      </DetailCard>
      <Tabs className="installation-request-tabs" activeKey={activeTab} animated={false} destroyOnHidden={false}
        onChange={key => setParams(previous => {
          const next = new URLSearchParams(previous)
          next.set('section', key)
          return next
        })} items={[
        { key: 'assignment', label: owner ? 'Lịch lắp đặt' : 'Lịch và phân công', children: owner ?
          <DetailCard title="Lịch hẹn tại nông trại" icon="clipboardList">
            <ApiState vietnamese {...jobQuery} error={errorText(jobQuery.error, 'Không thể tải lịch lắp đặt.')} />
            {job?.visits?.length > 0 && <ol>{job.visits.map(visit => <li key={visit.number}>
              <strong>Lắp đặt lần {visit.number}</strong> · {date(visit.appointmentAt)} · {visit.completed ? 'Đã thực hiện' : 'Đã xác nhận lịch'}
            </li>)}</ol>}
            {job?.supplementPending && <p role="status">Đang sắp xếp lịch lắp đặt tiếp theo.</p>}
            <Facts fields={[
              ['Lịch hẹn', job?.supplementPending ? 'Đang sắp xếp lịch mới' : job?.scheduledAt ? date(job.scheduledAt) : 'Chưa xác nhận lịch'],
              ['Kỹ thuật viên', technicianName || 'Chưa phân công'],
              ['Nông trại', request.farmName],
            ]} />
          </DetailCard> : <div className="installation-request-workspace">
        <DetailCard id="installation-assignment" tabIndex={-1} className="installation-request-assignment" title="Nội dung phân công" icon="clipboardList">
          <ApiState vietnamese {...jobQuery} error={errorText(jobQuery.error, 'Không thể tải thông tin phân công.')} />
          {contractPending && <p>{contractGate.error?.message ?? (contractGate.loading ? 'Đang kiểm tra điều kiện triển khai…' : request.zoneExpansionId ? 'Cần xác nhận báo giá dự kiến và giữ kho hợp lệ.' : 'Khách hàng cần xác nhận hợp đồng trước khi phân công.')}
            {contractGate.data?.contractId && <> <Link to={'/app/rental-contracts/electronic/' + contractGate.data.contractId}>Xem hợp đồng</Link></>}</p>}
          {job && <details className="installation-request-saved-trip">
            <summary>{isSupplementPending(job) ? 'Lịch chuyến trước' : 'Lịch công tác đã lưu'}</summary>
            <Facts fields={[['Giờ hẹn đã lưu', date(job.scheduledAt)], ['Hạn tiếp nhận', date(job.acceptanceDeadlineAt)]]} />
            {job.trip && <InstallationTripTimes trip={job.trip} />}
          </details>}
          {canAssign && <JobAssignmentForm key={job ? job.id + ':' + job.revision : request.id} requestId={request.id} job={job}
            vietnamese compact farmAddress={request.farmLocation} requiresAcceptance={request.requiresAcceptance}
            requestedInstallationAt={request.requestedInstallationAt} onSaved={assignmentSaved} />}
          {!job?.trip && !canAssign && !contractPending && !jobQuery.loading && !jobQuery.error && <p>
            {job ? labels[jobStatus] ?? 'Đã ghi nhận phân công.' : reviewer && request.status !== 'APPROVED'
              ? 'Yêu cầu cần được duyệt trước khi phân công.' : 'Chưa có nội dung phân công.'}
          </p>}
        </DetailCard>
      </div> },
      { key: 'history', label: 'Lịch sử', children: <DetailCard title={owner ? 'Lịch sử yêu cầu' : 'Lịch sử phân công'} icon="history">
        {history?.length ? <DataTable vietnamese caption={owner ? 'Lịch sử yêu cầu' : 'Lịch sử phân công'} rows={history} columns={[
          { key: 'action', header: 'Thao tác', render: value => actions[value] ?? 'Cập nhật nhiệm vụ' },
          { key: 'createdAt', header: 'Thời điểm', render: date },
          { key: 'technicianId', header: 'Kỹ thuật viên', render: (value, row) =>
            row.technicianName?.trim() || (value != null && value === job.technicianId && technicianName) || (value && !owner ? '#' + value : '—') },
          { key: 'scheduledAt', header: 'Lịch lắp đặt', render: date }, ...owner ? [] : [{ key: 'note', header: 'Ghi chú' }],
        ]} /> : !jobQuery.loading && !jobQuery.error && <div className="installation-request-empty"><Icon name="clipboardList" size={26} />Chưa có lịch sử phân công.</div>}
      </DetailCard> },
      { key: 'records', label: 'Hồ sơ và thiết bị', children: <div className="installation-request-tab-content">
      <div className="installation-request-records">
        <DetailCard title="Khách hàng và hồ sơ" icon="phone"><Facts fields={[
          ['Họ và tên', request.customerName ?? ('#' + request.ownerId)], ['Số điện thoại', request.phone], ['Email', request.email],
          request.zoneExpansionId
            ? ['Thuê cho khu vực mới', <Link key="zone-expansion" to={'/app/zone-expansions/' + request.zoneExpansionId}>#{request.zoneExpansionId}</Link>]
            : request.rentalSupplementId
            ? ['Yêu cầu thuê bổ sung', <Link key="supplement" to={'/app/rental-supplements/' + request.rentalSupplementId}>#{request.rentalSupplementId}</Link>]
            : request.cropConversionId ? ['Chuyển đổi cây trồng', <Link key="crop-conversion" to={'/app/crop-conversions/' + request.cropConversionId}>#{request.cropConversionId}</Link>]
            : ['Hồ sơ tư vấn', request.consultationId && (can(P.CONSULTATIONS_VIEW)
              ? <Link key="consultation" to={'/app/consultations/' + request.consultationId}>Tư vấn #{request.consultationId}</Link> : '#' + request.consultationId)],
        ]} /></DetailCard>
        <DetailCard title="Xác nhận thanh toán" icon="check">
          {request.cropConversionId ? <p>Quyết toán trên hồ sơ chuyển cây sau khi nghiệm thu.</p>
            : request.zoneExpansionId ? <p>Thanh toán tiền thuê sau khi khách hàng nghiệm thu và xác nhận báo giá chính thức.</p> : request.payment ? <Facts fields={[
            ['Trạng thái', <PaymentStatus status="SUCCEEDED" label="Đã thanh toán qua PayOS" />], ['Số tiền đã thanh toán', formatVnd(request.payment.amountPaidVnd)],
            ['Mã giao dịch', request.payment.orderCode], ['Thời điểm thanh toán', date(request.payment.paidAt)],
          ]} /> : <>
            <Facts fields={[['Xác nhận phương án', request.planConfirmationNote], ['Xác nhận đặt cọc', request.depositConfirmationNote],
              ['Thời điểm xác nhận', date(request.depositConfirmedAt)]]} />
              <EvidenceImages vietnamese images={request.depositBills} />
          </>}
        </DetailCard>
        <RequestEquipment request={request} />
      </div>
      {(!owner || request.status === 'RETURNED') && (request.reviewedAt || request.status !== 'APPROVED') && <DetailCard title={owner ? 'Yêu cầu cần cập nhật' : 'Duyệt yêu cầu'} icon="clipboard">
        {request.reviewedAt && <p>Đã xử lý lúc {date(request.reviewedAt)}{request.reviewNote && ' · ' + request.reviewNote}</p>}
        {request.status === 'RETURNED' && <p>Kỹ sư phụ trách cập nhật phương án và gửi lại sau khi khách hàng xác nhận.</p>}
        {reviewer && request.status === 'SUBMITTED' && <form className="management-form" onSubmit={review}>
          <fieldset disabled={pending}><label>Ghi chú duyệt hoặc lý do trả lại
            <textarea required maxLength={2000} value={note} onChange={event => setNote(event.target.value)} />
          </label>
          <button className="app-ui-button" type="submit" value="approve">Duyệt để lập lịch</button>
          <button className="app-ui-button" type="submit" value="return">Trả lại để chỉnh sửa</button></fieldset>
        </form>}
        {error && <p role="alert">{error}</p>}
      </DetailCard>}
      </div> },
      ]} />
    </div>}
  </div>
}

export function LegacyInstallationDossiersPage() {
  const [params] = useSearchParams()
  const navigate = useNavigate()
  return <>
    <Breadcrumb parents={[{ to: withFilters(listPath, params), label: 'Yêu cầu lắp đặt' }]} current="Hồ sơ chờ duyệt" />
    <PageHeader title="Hồ sơ chờ duyệt" />
    <InstallationDossiers onApproved={id => navigate(withFilters(listPath + '/' + id, params))} />
  </>
}
