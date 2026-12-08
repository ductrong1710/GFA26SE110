import { useCallback, useEffect, useRef, useState } from 'react'
import { Link, Navigate, useLocation, useNavigate, useParams, useSearchParams } from 'react-router-dom'
import { api } from '../../services/api'
import { useConsultationExpansion, zoneExpansionPath } from './ZoneExpansion'
import { cropConversionPath } from './CropConversions'
import { paymentStatusLabels } from './PaymentsPage'
import { useApiQuery } from '../../services/api/useApiQuery'
import ApiState from '../../components/app/ApiState'
import Icon from '../../components/Icon'
import Breadcrumb from '../../components/Breadcrumb'
import ConsultationAssignmentDialog from '../../components/app/ConsultationAssignmentDialog'
import ManagementDialog from '../../components/app/ManagementDialog'
import SurveyPanel from '../../components/app/SurveyPanel'
import SiteVisitPanel from '../../components/app/SiteVisitPanel'
import SiteVisitWorkProgressPanel from '../../components/app/SiteVisitWorkProgressPanel'
import { ConsultationSurveyCard, consultationSurveyAccess } from './ConsultationSurveyPage'
import ProposalPanel from '../../components/app/ProposalPanel'
import PaidInstallationDossier from '../../components/app/PaidInstallationDossier'
import ConsultationBinding from '../../components/app/ConsultationBinding'
import { useAuth } from '../../context/AuthContext'
import { PERMISSIONS as P } from '../../config/permissions'
import { DataTable, EmptyState, PageHeader, SectionCard, StatusBadge, TablePagination } from '../../components/app/ui'
import { displayVietnameseTime as displayTime, vietnamDateTimeInput, formatVnd } from '../../utils/display'
import { showToast } from '../../utils/toast'
import '../../styles/management.css'
import '../../styles/consultation-detail.css'

const channelLabels = { ONLINE: 'Trực tuyến', ON_SITE: 'Tại vườn' }
const assignmentRefreshInterval = 15000
const consultationFilters = {
  all: { label: 'Tất cả yêu cầu', icon: 'listFilter', query: { inbox: false } },
  inbox: { label: 'Chờ phân công', icon: 'clock3', query: { inbox: true } },
  pending: { label: 'Chờ tiếp nhận', icon: 'userCheck', query: { pendingAcceptance: true } },
  'online-review': { label: 'Báo cáo chờ duyệt', query: { pendingOnlineReview: true } },
}
const paymentFilters = { NONE: 'Chưa phát sinh', VISIT_WAITING: 'Chờ thanh toán phí tư vấn', VISIT_PAID: 'Đã thanh toán phí tư vấn',
  DEPOSIT_WAITING: 'Chờ đặt cọc', DEPOSIT_PAID: 'Đã đặt cọc', DEPOSIT_EXPIRED: 'Đặt cọc hết hạn', RECONCILIATION_REQUIRED: 'Cần đối soát' }

const statusLabels = { NEW: 'Mới', IN_PROGRESS: 'Đang xử lý', COMPLETED: 'Hoàn thành', CANCELLED: 'Đã hủy',
  PENDING_ACCEPTANCE: 'Chờ kỹ sư tiếp nhận', NEEDS_REASSIGNMENT: 'Cần phân công lại' }
const endedByCustomerLabel = 'Đã kết thúc – Khách hàng không còn nhu cầu'

const adjustmentLabels = {
  WAITING_RETURN: 'Chờ kỹ sư hoàn thành chuyến về',
  WAITING_ASSIGNMENT: 'Chờ phân công điều chỉnh',
  WAITING_ACCEPTANCE: 'Chờ kỹ sư tiếp nhận điều chỉnh',
  ADJUSTING: 'Kỹ sư đang điều chỉnh',
  WAITING_REVIEW: 'Chờ quản trị viên duyệt điều chỉnh',
}
const actionLabels = {
  RENTAL_ADJUSTMENT_REQUESTED: 'Đã ghi nhận yêu cầu điều chỉnh phương án thuê',
  SUBMITTED: 'Đã gửi yêu cầu', CLAIMED: 'Đã nhận yêu cầu', FOLLOW_UP: 'Đã ghi nhận kết quả theo dõi',
  SURVEY_RECORDED: 'Đã ghi nhận khảo sát', CUSTOMER_BOUND: 'Đã liên kết nông trại của khách hàng',
  PROPOSAL_CREATED: 'Đã tạo phương án thiết bị', PLAN_CONFIRMED: 'Đã xác nhận phương án',
  DEPOSIT_CONFIRMED: 'Đã xác nhận tiền đặt cọc', INSTALLATION_SUBMITTED: 'Đã gửi hồ sơ lắp đặt',
  INSTALLATION_APPROVED: 'Đã duyệt hồ sơ lắp đặt', INSTALLATION_RETURNED: 'Đã trả hồ sơ để chỉnh sửa',
  ASSIGNED: 'Đã phân công kỹ sư', REASSIGNED: 'Đã phân công lại', RETURN_REQUESTED: 'Đã xin trả hồ sơ',
  RETURN_APPROVED: 'Đã duyệt trả hồ sơ', RETURN_REJECTED: 'Đã từ chối trả hồ sơ', CLOSED: 'Đã đóng hồ sơ',
  CANCEL_REQUESTED: 'Đã yêu cầu kết thúc tư vấn', CANCEL_APPROVED: 'Đã xác nhận kết thúc tư vấn', CANCEL_REJECTED: 'Đã từ chối kết thúc tư vấn',
  PROCESSING_CHANNEL_SELECTED: 'Đã chọn hình thức xử lý',
  SITE_VISIT_DEPARTED: 'Kỹ sư đã bắt đầu di chuyển',
  SITE_VISIT_ARRIVED: 'Kỹ sư đã đến trang trại',
  SITE_VISIT_SURVEY_STARTED: 'Kỹ sư đã bắt đầu khảo sát tại vườn',
  SURVEY_REPORT_SUBMITTED: 'Đã gửi báo cáo khảo sát',
  SURVEY_REPORT_APPROVED: 'Đã duyệt báo cáo khảo sát',
  SURVEY_REPORT_RETURNED: 'Đã yêu cầu chỉnh sửa báo cáo khảo sát',
  SITE_VISIT_COMPLETED: 'Đã xác nhận hoàn thành khảo sát tại vườn',
  CHANNEL_CHANGED: 'Đã thay đổi hình thức tư vấn',
  ASSIGNMENT_ACCEPTED: 'Kỹ sư đã tiếp nhận', ASSIGNMENT_REJECTED: 'Kỹ sư đã từ chối',
  ASSIGNMENT_REPLACED: 'Đã hủy lượt phân công để thay kỹ sư',
  ASSIGNMENT_EXPIRED: 'Lượt phân công đã tự động hết hạn',
}

const historyIcons = { SUBMITTED: 'send', ASSIGNED: 'userCheck', REASSIGNED: 'swap', CHANNEL_CHANGED: 'refresh' }
const historyChannels = { UNSPECIFIED: 'Chưa xác định', ONLINE: 'Tư vấn trực tuyến', ON_SITE: 'Tư vấn tại vườn' }
const unknownName = 'Không xác định'

function historyTime(value) {
  const local = vietnamDateTimeInput(value)
  return local ? `${local.slice(0, 10).split('-').reverse().join('/')} ${local.slice(11)}` : 'Không có dữ liệu'
}

function historyNotes(item) {
  switch (item.action) {
    case 'ASSIGNED':
      return <>Kỹ sư được phân công: {item.assignedEngineerName || unknownName}</>
    case 'REASSIGNED':
      return <>Từ: {item.previousEngineerName || unknownName}<br />Sang: {item.assignedEngineerName || unknownName}</>
    case 'PROCESSING_CHANNEL_SELECTED': return channelLabels[item.notes] ?? ''
    case 'CHANNEL_CHANGED': {
      const [before, after] = item.notes?.split(/\s*->\s*/) ?? []
      return `${historyChannels[before] ?? unknownName} → ${historyChannels[after] ?? unknownName}`
    }
    case 'CUSTOMER_BOUND':
      return item.notes?.startsWith('Chủ nông trại liên kết #') ? <>Chủ nông trại: {item.linkedOwnerName || unknownName}</> : item.notes
    default:
      return item.notes
  }
}

function useConsultationCount(filter, enabled) {
  const summary = useApiQuery(`consultations:summary:${filter}`, signal =>
    api.request('/api/consultations', {
      query: { ...consultationFilters[filter].query, page: 1, pageSize: 1 },
      signal,
    }), enabled, assignmentRefreshInterval)
  return summary.data?.pagination?.totalItems
}

export default function ConsultationsPage() {
  const { can } = useAuth()
  const admin = can(P.USERS_MANAGE)
  const [params, setParams] = useSearchParams()
  const { search: listSearch } = useLocation()
  const filter = Object.hasOwn(consultationFilters, params.get('queue')) ? params.get('queue') : 'all'
  const page = Math.max(1, Number.parseInt(params.get('page'), 10) || 1)
  const term = params.get('search') ?? ''
  const payment = params.get('payment') ?? ''
  const [search, setSearch] = useState(term)
  useEffect(() => setSearch(term), [term])
  function updateList(values) {
    setParams(previous => {
      const next = new URLSearchParams(previous)
      for (const [key, value] of Object.entries(values)) {
        if (value) next.set(key, value)
        else next.delete(key)
      }
      return next
    }, { replace: true })
  }
  const setPage = page => updateList({ page })
  const activeFilter = admin ? filter : 'all'
  function selectFilter(value) {
    updateList({ queue: value === 'all' ? '' : value, payment: '', page: 1 })
  }
  const counts = {
    inbox: useConsultationCount('inbox', admin),
    pending: useConsultationCount('pending', admin),
    'online-review': useConsultationCount('online-review', admin),
  }
  const query = useApiQuery(`consultations:${activeFilter}:${page}:${term}:${payment}`, signal =>
    api.request('/api/consultations', {
      query: { ...consultationFilters[activeFilter].query, page, ...(admin && term && { search: term }), ...(admin && payment && { payment }) },
      signal,
    }), true, assignmentRefreshInterval)
  const pagination = query.data?.pagination
  const footer = pagination?.totalItems > 0 && <TablePagination page={page} totalPages={pagination.totalPages}
    pageSize={pagination.pageSize} totalItems={pagination.totalItems} onPageChange={setPage}
    disabled={query.loading} label="Phân trang yêu cầu tư vấn" />
  if (!admin) {
    const jobs = query.data?.items ?? []
    return <div className="app-ui-stack">
      <PageHeader title="Công việc tư vấn được giao" description="Xem yêu cầu quản trị viên giao và phản hồi các công việc đang chờ bạn." />
      <DataTable vietnamese caption="Công việc tư vấn được giao" rows={jobs} loading={query.loading}
        error={query.error?.message} errorAction={<button type="button" className="app-ui-button" onClick={query.reload}>Thử lại</button>}
        emptyState={<EmptyState title="Chưa có công việc được giao" />} footer={footer} columns={[
          { key: 'id', header: 'Mã hồ sơ', render: value => `#${value}` },
          { key: 'customerName', header: 'Khách hàng' },
          { key: 'serviceNeed', header: 'Dịch vụ quan tâm', render: (value, job) => job.rentalAdjustmentStatus ? 'Điều chỉnh phương án thuê' : value },
          { key: 'createdAt', header: 'Ngày yêu cầu', render: displayTime },
          { key: 'status', header: 'Trạng thái', render: value =>
            <StatusBadge status={value} label={value === 'PENDING_ACCEPTANCE' ? 'Chờ bạn tiếp nhận' : statusLabels[value] ?? 'Không xác định'} /> },
          { key: 'action', header: 'Thao tác', align: 'end', render: (_, job) =>
            <Link className="app-ui-button consultation-detail-link" to={`/app/consultations/${job.id}`} state={{ consultationListSearch: listSearch }}>
              Xem chi tiết <Icon name="chevron" size={14} />
            </Link> },
        ]} />
    </div>
  }
  return <>
    <PageHeader title="Tư vấn" description="Tiếp nhận yêu cầu tư vấn và theo dõi các khách hàng được phân công." />
    <form className="consultation-filters consultation-search" role="search" onSubmit={e => { e.preventDefault(); updateList({ search: search.trim(), page: 1 }) }}>
      <label>Tìm yêu cầu<input value={search} onChange={e => setSearch(e.target.value)} maxLength={100} placeholder="Mã, tên khách, địa chỉ hoặc nhu cầu" /></label>
      <button type="submit" className="app-ui-button">Tìm</button>
      {term && <button type="button" className="app-ui-button" onClick={() => { setSearch(''); updateList({ search: '', page: 1 }) }}>Xóa tìm kiếm</button>}
      {activeFilter === 'all' && <label>Thanh toán<select value={payment} onChange={e => { updateList({ payment: e.target.value, page: 1 }) }}>
        <option value="">Tất cả</option>
        {Object.entries(paymentFilters).map(([value, label]) => <option key={value} value={value}>{label}</option>)}
      </select></label>}
    </form>
    <div className="consultation-filters" role="group" aria-label="Lọc yêu cầu tư vấn">
      {Object.entries(consultationFilters).map(([value, { label, icon }]) => (
        <button key={value} type="button" aria-pressed={activeFilter === value} onClick={() => selectFilter(value)}>
          {icon && <Icon name={icon} size={18} />}
          <span>{label}</span>
          {counts[value] > 0 && <span className="consultation-filters__count">{counts[value]}</span>}
        </button>
      ))}
    </div>
    <ApiState vietnamese {...query} />
    <DataTable vietnamese caption="Yêu cầu tư vấn" loading={query.loading} rows={query.data?.items ?? []} columns={[
      { key: 'id', header: 'Mã yêu cầu', render: value => `#${value}` },
      { key: 'customerName', header: 'Khách hàng', render: (value, row) =>
        <>{value}<small className="consultation-customer-type">{row.ownerId != null ? 'Khách hàng hiện hữu' : 'Khách hàng mới'}</small></> },
      { key: 'farmLocation', header: 'Địa chỉ' },
      { key: 'engineerName', header: 'Kỹ sư' },
      { key: 'status', header: 'Trạng thái', render: value => <StatusBadge status={value} label={statusLabels[value] ?? 'Không xác định'} /> },
      { key: 'payment', header: 'Thanh toán', render: (_, row) => {
        const visit = paymentStatusLabels[row.siteVisitPaymentStatus]
        const deposit = paymentStatusLabels[row.rentalPaymentStatus]
        return <>{visit && <div>Phí tư vấn: {visit}</div>}{deposit && <div>Đặt cọc: {deposit}</div>}
          {!visit && !deposit && 'Chưa phát sinh'}
          {row.rentalAdjustmentStatus && <div>Đang điều chỉnh phương án thuê · {adjustmentLabels[row.rentalAdjustmentStatus]}</div>}</>
      } },
      { key: 'action', header: 'Thao tác', render: (_, row) => (
        <Link className="app-ui-button consultation-detail-link" to={`/app/consultations/${row.id}`} state={{ consultationListSearch: listSearch }}>
          Xem chi tiết <Icon name="chevron" size={14} />
        </Link>
      ) },
    ]} footer={footer} />
  </>
}

export function ConsultationDetailPage() {
  const { id } = useParams()
  return <ConsultationDetail key={id} id={id} />
}

function ConsultationDetail({ id }) {
  const { hash, search, state } = useLocation()
  const navigate = useNavigate()
  const siteVisitOrder = new URLSearchParams(search).get("siteVisitOrder")
  const [tool, setTool] = useState('')
  const [channelDialog, setChannelDialog] = useState(null)
  const [reviewingEnd, setReviewingEnd] = useState(null)
  const [assigningEngineer, setAssigningEngineer] = useState(null)
  const [visited, setVisited] = useState([])
  const headingRef = useRef(null)
  const { can, user } = useAuth()
  const admin = can(P.USERS_MANAGE)
  const manages = can(P.CONSULTATIONS_MANAGE)
  const query = useApiQuery(`consultation:${id}`, signal =>
    api.request(`/api/consultations/${id}`, { signal }), true, assignmentRefreshInterval)
  const { replaceData, reload: reloadDetail } = query
  const refreshDetail = useCallback(async () => {
    replaceData(await api.request('/api/consultations/' + id))
  }, [id, replaceData])
  const refreshExpired = useCallback(async () => {
    try { await refreshDetail() }
    catch (err) { if (err.status === 403 || err.status === 404) reloadDetail() }
  }, [refreshDetail, reloadDetail])
  const row = [403, 404].includes(query.error?.status) ? null : query.data
  const lastRequest = row?.history.findLast(item => ['RETURN_REQUESTED', 'RETURN_APPROVED', 'RETURN_REJECTED',
    'CANCEL_REQUESTED', 'CANCEL_APPROVED', 'CANCEL_REJECTED'].includes(item.action))
  const pendingRequest = ['RETURN_REQUESTED', 'CANCEL_REQUESTED'].includes(lastRequest?.action) &&
    lastRequest.userId === row.engineerId ? lastRequest : null
  const endedByCustomer = row?.status === 'CANCELLED' && lastRequest?.action === 'CANCEL_APPROVED'
  const inProgress = row?.status === 'IN_PROGRESS'
  const showVisitHistory = ['COMPLETED', 'CANCELLED'].includes(row?.status) ||
    row?.history.some(item => item.status === 'IN_PROGRESS')
  const pendingResponse = !admin && row?.status === 'PENDING_ACCEPTANCE'
  const work = !pendingResponse && (inProgress || showVisitHistory)
  const sections = [
    ['overview', admin ? 'Tổng quan' : 'Thông tin yêu cầu'],
    ...(admin || pendingResponse || inProgress && !row?.engineerTaskCompleted ? [['assignment', admin ? 'Phân công AE' : 'Tiếp nhận và xử lý']] : []),
    ...(work ? [['visit', admin ? 'Lịch khảo sát' : 'Liên hệ và lịch khảo sát'],
      ['survey', admin ? 'Khảo sát' : 'Khảo sát và báo cáo'],
      ['proposal', admin ? 'Phương án tư vấn' : 'Đề xuất thiết bị']] : []),
    ...(!pendingResponse ? [['history', 'Lịch sử xử lý']] : []),
  ]
  const landing = hash === '#approved-rental-proposal' ? 'proposal'
    : hash.startsWith('#report-verify-') ? 'survey'
    : new URLSearchParams(search).get('step') === 'assignment' || pendingResponse ||
      admin && ['NEW', 'NEEDS_REASSIGNMENT', 'PENDING_ACCEPTANCE'].includes(row?.status) ? 'assignment'
    : !admin && inProgress ? 'visit' : 'overview'
  const wanted = new URLSearchParams(search).get('section') ?? landing
  const activeSection = sections.some(([id]) => id === wanted) ? wanted : 'overview'
  const opened = id => sections.some(([key]) => key === id) && (activeSection === id || visited.includes(id))
  const needsVisit = ['visit', 'survey', 'proposal', 'history'].some(opened)
  function selectSection(id) {
    setVisited(previous => previous.includes(activeSection) ? previous : [...previous, activeSection])
    const params = new URLSearchParams(search)
    params.set('section', id)
    navigate({ search: params.toString(), hash }, { replace: true, state })
  }
  const expansion = useConsultationExpansion(row?.zoneExpansionId ? id : null).data
  const isExpansion = Boolean(row?.zoneExpansionId)
  const visit = useApiQuery('site-visit:' + id, signal => api.request('/api/consultations/' + id + '/site-visit', { signal }), needsVisit && Boolean(inProgress || (row?.status !== 'PENDING_ACCEPTANCE' && showVisitHistory)), activeSection === 'visit' ? 5000 : 0)
  const currentVisit = visit.data?.current
  const withdrawalNote = row?.history?.findLast(item => item.contactResult === 'SITE_VISIT_WITHDRAWN' &&
    item.notes?.startsWith('Phiên bản ' + currentVisit?.revision + ' ('))?.notes
  const { channel: actualChannel, onSite, onSiteReady: onSiteArrived, onlineReady: onlineReport,
    ready: canSurvey, dossier, locked } = consultationSurveyAccess(row, visit.data)
  const onSiteComplete = Boolean(onSite && !currentVisit?.workIssue && (currentVisit?.workStatus === 'COMPLETED' || visit.data?.completedAt))
  const assignedEngineer = !admin && manages && row?.engineerId === user?.id
  const taskCompleted = row?.engineerTaskCompleted === true
  const adjustment = row?.rentalAdjustment
  const editable = assignedEngineer && inProgress && !taskCompleted && !adjustment
  const canRequestReturn = editable && row.canRequestReturn === true
  const canRequestCancellation = editable && row.canRequestCancellation === true
  const canChooseChannel = Boolean(editable && !locked && visit.data && !visit.error &&
    (visit.data.canChangeProcessingChannel ?? (!currentVisit && !visit.data.revision)))
  const showVisitPanel = visit.data && (onSite || currentVisit && !onlineReport && currentVisit.reviewStatus !== 'WITHDRAWN')
  const awaitingMyResponse = !admin && manages && row?.engineerId === user?.id && row?.status === 'PENDING_ACCEPTANCE'
  const hasSurvey = row?.history.some(item => ['SURVEY_RECORDED', 'PROPOSAL_CREATED', 'SURVEY_REPORT_SUBMITTED', 'SURVEY_REPORT_APPROVED'].includes(item.action))
  const hasSurveyReport = row?.history.some(item => ['SURVEY_REPORT_SUBMITTED', 'SURVEY_REPORT_APPROVED', 'SURVEY_REPORT_RETURNED'].includes(item.action))
  const hasProposal = row?.history.some(item => item.action === 'PROPOSAL_CREATED')
  const proposalsPath = '/api/consultations/' + id + '/proposals'
  const proposals = useApiQuery('admin-rental-proposals:' + id,
    signal => api.request(proposalsPath, { query: { page: 1, pageSize: 1 }, signal }), Boolean(admin && hasProposal && opened('proposal')), activeSection === 'proposal' ? 5000 : 0)
  const latestProposalId = proposals.data?.items[0]?.id
  const proposal = useApiQuery('admin-rental-proposal:' + id + ':' + latestProposalId,
    signal => api.request(proposalsPath + '/' + latestProposalId, { signal }), Boolean(admin && latestProposalId && opened('proposal')), activeSection === 'proposal' ? 5000 : 0)
  const approvedRental = !isExpansion && proposal.data?.sourceReportId && proposal.data?.zones ? proposal.data : null
  const depositStep = approvedRental && ['WAITING_DEPOSIT', 'WAITING_CUSTOMER_RESPONSE', 'CANCELLED'].includes(approvedRental.status)
  const canBindFarm = admin && inProgress && !row.farmId && row.history.some(item =>
    ['PLAN_CONFIRMED', 'DEPOSIT_CONFIRMED', 'INSTALLATION_SUBMITTED', 'INSTALLATION_APPROVED'].includes(item.action))
  const reportAction = row?.history.findLast(item =>
    ['SURVEY_REPORT_SUBMITTED', 'SURVEY_REPORT_APPROVED', 'SURVEY_REPORT_RETURNED'].includes(item.action))?.action
  const returning = ['WAITING_RETURN', 'RETURNING'].includes(currentVisit?.workStatus)
  const taskLabel = taskCompleted ? 'Đã hoàn thành nhiệm vụ'
    : reportAction === 'SURVEY_REPORT_RETURNED' ? 'Cần chỉnh sửa báo cáo khảo sát'
    : returning && reportAction === 'SURVEY_REPORT_APPROVED' ? 'Báo cáo đã duyệt · Chưa hoàn thành chuyến về'
    : reportAction === 'SURVEY_REPORT_SUBMITTED' ? 'Đang chờ duyệt báo cáo khảo sát' : null
  const canAssign = admin && (adjustment
    ? adjustment.status === 'WAITING_ASSIGNMENT'
    : !pendingRequest && !query.loading && !query.error && row?.canAssignNormally === true && !taskCompleted &&
      (row.status !== 'PENDING_ACCEPTANCE' || row.canReplacePendingAssignment === true))
  const pendingAssignmentId = row?.status === 'PENDING_ACCEPTANCE' ? row.assignment?.id : null
  const showCompletedBadge = !admin && taskCompleted && !adjustment && row?.status !== 'CANCELLED'
  const tools = [
    ...(canRequestCancellation ? [{ value: 'end', label: 'Yêu cầu kết thúc tư vấn' }] : []),
    ...(canRequestReturn ? [{ value: 'return', label: 'Yêu cầu trả hồ sơ' }] : []),
    ...(canBindFarm ? [{ value: 'farm', label: 'Liên kết nông trại' }] : []),
  ]
  const activeTool = tools.some(option => option.value === tool) ? tool : ''
  function visitSaved(fresh) {
    visit.replaceData(fresh)
    void refreshExpired()
  }
  async function chooseChannel(choice, reason) {
    const fresh = await api.request('/api/consultations/' + id + '/channel', {
      method: 'PUT', retry: false, toast: false,
      body: { channel: choice, expectedRevision: channelDialog.revision, expectedProcessingVersion: channelDialog.processingVersion, ...(reason ? { reason } : {}) },
    }).catch(error => {
      if (error.status === 409) {
        void refreshExpired()
        void api.request('/api/consultations/' + id + '/site-visit').then(visit.replaceData).catch(() => {})
      }
      throw error
    })
    visitSaved(fresh)
    setTool('')
    setChannelDialog(null)
    showToast('success', choice === 'ON_SITE' ? 'Đã chuyển sang tư vấn tại vườn.' : 'Đã chuyển sang tư vấn trực tuyến.')
  }
  function reload() {
    setTool('')
    query.reload()
    visit.reload()
    if (admin && hasProposal) proposals.reload()
    if (admin && latestProposalId) proposal.reload()
  }
  function assignmentRequestSaved(fresh) {
    replaceData(fresh)
    setTool('')
    setReviewingEnd(null)
  }
  const hasDossier = row?.history.some(item => item.action === 'DEPOSIT_CONFIRMED') || Boolean(dossier)
  const assigning = ['NEW', 'PENDING_ACCEPTANCE', 'NEEDS_REASSIGNMENT'].includes(row?.status)
  const rentalPaid = approvedRental?.status === 'DEPOSIT_CONFIRMED' ||
    approvedRental?.depositOverview?.paymentStatus === 'SUCCEEDED'
  const currentPhase = assigning ? 0 : admin
    ? hasDossier || rentalPaid ? 5 : depositStep ? 4 : hasSurvey ? 3 : canSurvey ? 2 : 1
    : hasDossier ? 4 : hasSurvey ? 3 : canSurvey ? 2 : 1
  const progress = <ConsultationProgress admin={admin} phase={currentPhase}
    depositComplete={approvedRental ? rentalPaid : hasDossier}
    approved={dossier?.action === 'INSTALLATION_APPROVED'} closed={['COMPLETED', 'CANCELLED'].includes(row?.status)} />
  return <div className="app-ui consultation-dashboard" data-admin-detail={admin || undefined} data-ui>
    <Breadcrumb parents={[{ to: '/app/consultations' + (state?.consultationListSearch?.startsWith('?') ? state.consultationListSearch : ''), label: admin ? 'Tư vấn' : 'Công việc được giao' }]}
      current={`${admin ? 'Chi tiết tư vấn' : 'Công việc tư vấn'} #${id}`} />
    <h1 className="consultation-record-title" ref={headingRef} tabIndex={-1}>{admin ? 'Chi tiết tư vấn' : 'Công việc tư vấn'} #{id}</h1>
    <ApiState vietnamese {...query} />
    {admin && row && /^\d+$/.test(siteVisitOrder ?? '') &&
      <Navigate replace to={'/app/payments/site-visits/' + id + '/' + siteVisitOrder} state={state} />}
    {row && <>
      <div className="consultation-dashboard__meta">
        {row.customerName && <strong>{row.customerName}</strong>}
        {row.farmLocation && <span>{row.farmLocation}</span>}
        <StatusBadge status={showCompletedBadge ? 'COMPLETED' : row.status}
          label={endedByCustomer ? endedByCustomerLabel : showCompletedBadge ? 'Đã hoàn thành' : statusLabels[row.status] ?? unknownName} />
        <span>Ngày tạo <time dateTime={row.createdAt}>{row.createdAt ? displayTime(row.createdAt) : 'Chưa cung cấp'}</time></span>
      </div>
      {taskLabel && <p role="status">{taskLabel}</p>}
      <div className="consultation-filters consultation-sections" role="group" aria-label="Nội dung hồ sơ">
        {sections.map(([key, label]) => <button key={key} type="button" aria-pressed={activeSection === key}
          onClick={() => selectSection(key)}>{label}</button>)}
      </div>
      {opened('overview') && <section className="consultation-section" hidden={activeSection !== 'overview'}>
      {progress}
      <ConsultationOverview row={row} />
      {expansion && <p><Link to={zoneExpansionPath(expansion.id)}>Thuê cho khu vực mới</Link> · {expansion.farmName} · HĐ-{expansion.contractId}</p>}
      {row.cropConversionId && <p><Link to={cropConversionPath(row.cropConversionId)}>Tư vấn chuyển đổi cây trồng #{row.cropConversionId}</Link></p>}
      </section>}
      {opened('assignment') && <section className="consultation-section" hidden={activeSection !== 'assignment'}>
      {admin && <AssignmentSummary row={row} canAssign={canAssign} onOpen={() => setAssigningEngineer({ engineerId: row.engineerId, pendingAssignmentId })} />}
      {awaitingMyResponse && row.assignment && <SectionCard title="Phản hồi công việc">
        <AssignmentResponse key={row.assignment.id} id={id} assignment={row.assignment} onAccepted={() => { selectSection('visit'); query.reload() }} onExpired={refreshExpired} />
      </SectionCard>}

      {inProgress && <>
        {pendingRequest && (admin || editable) && <PendingAssignmentRequest key={pendingRequest.id} id={id}
          request={pendingRequest} admin={admin} canApprove={row.canApproveAssignmentRequest === true}
          onConfirmEnd={() => setReviewingEnd(pendingRequest.id)} onSaved={assignmentRequestSaved} />}
      </>}
      {inProgress && <>
        {tools.length > 0 && <ConsultationTools tools={tools} activeTool={activeTool} onSelect={setTool} />}
        {['end', 'return'].includes(activeTool) && <AssignmentRequestDialog key={activeTool} id={id} end={activeTool === 'end'}
          onSaved={assignmentRequestSaved} onClose={() => setTool('')} fallbackFocusRef={headingRef} />}
        {admin && reviewingEnd != null && pendingRequest?.id === reviewingEnd && row.canApproveAssignmentRequest === true &&
          <AssignmentRequestDialog key={reviewingEnd} id={id} end requestId={reviewingEnd}
            onSaved={assignmentRequestSaved} onClose={() => setReviewingEnd(null)} fallbackFocusRef={headingRef} />}
        {activeTool === 'farm' && <ConsultationBinding consultation={row} onSaved={reload} />}
      </>}
      </section>}
      {opened('visit') && <section className="consultation-section" hidden={activeSection !== 'visit'}>
      {inProgress && visit.data && <SectionCard title={<><Icon name="swap" size={17} /> Hình thức xử lý tư vấn</>}
        className="consultation-channel-card" actions={editable && <button type="button" className="app-ui-button"
          aria-haspopup="dialog" disabled={!canChooseChannel} onClick={() => setChannelDialog({ channel: actualChannel, revision: visit.data.revision, processingVersion: visit.data.processingVersion ?? 0, reviewStatus: currentVisit?.reviewStatus })}><Icon name="swap" size={16} /> Đổi hình thức</button>}>
        {actualChannel === row.preferredChannel && <p>Đang dùng lựa chọn ban đầu của khách.</p>}
        <div className="consultation-channel-card__value">
          <strong>{actualChannel ? 'Tư vấn ' + channelLabels[actualChannel].toLowerCase() : 'Chưa xác nhận'}</strong>
          {actualChannel && <span>{actualChannel === 'ONLINE' ? 'Miễn phí (0 đ)' : 'Tính phí theo khoảng cách di chuyển'}</span>}
        </div>
        {currentVisit?.reviewStatus === 'PENDING' && <p>Đang chờ quản trị viên duyệt {currentVisit.channel === 'ONLINE' ? 'đề nghị chuyển sang trực tuyến' : 'báo cáo tại vườn'}.</p>}
      </SectionCard>}
      {channelDialog && <ConsultationChannelDialog channel={channelDialog.channel} reviewStatus={channelDialog.reviewStatus} consultationId={id}
        canChange={canChooseChannel && channelDialog.processingVersion === (visit.data?.processingVersion ?? 0) &&
          channelDialog.revision === visit.data?.revision}
        onConfirm={chooseChannel} onClose={() => setChannelDialog(null)} />}
      <ApiState vietnamese {...visit} />
      {!inProgress && visit.data?.current && <SiteVisitPanel consultationId={id} visit={visit.data} readOnly />}
      {inProgress && currentVisit?.reviewStatus === "WITHDRAWN" && !onSite && <SiteVisitPanel consultationId={id} visit={visit.data} readOnly managedChannel withdrawalNote={withdrawalNote} />}
      {inProgress && showVisitPanel && (onSiteComplete ? <details>
              <summary>Báo cáo chi phí và lịch khảo sát · Đã hoàn thành</summary>
              <SiteVisitPanel consultationId={id} visit={visit.data} readOnly managedChannel />
            </details> : <SiteVisitPanel consultationId={id} visit={visit.data}
              preferredChannel={row.preferredChannel} farmLocation={row.farmLocation} requiresPayOs={Boolean(row.preferredChannel)}
              onSaved={visitSaved} editable={editable && !locked} admin={admin} managedChannel
              initialChannel={onSite ? 'ON_SITE' : undefined} />)}
            {inProgress && onSite && (admin && currentVisit?.workStatus === 'COMPLETED' && !currentVisit.workIssue && (currentPhase >= 4 || hasProposal)
              ? <details className="consultation-archive">
                <summary>Tiến độ công tác tại vườn · Đã hoàn thành công tác</summary>
                <SiteVisitWorkProgressPanel consultationId={id} visit={visit.data} admin={admin} onSaved={visitSaved}
                  engineerTaskCompleted={row.engineerTaskCompleted === true} />
              </details>
              : <SiteVisitWorkProgressPanel consultationId={id} visit={visit.data} editable={editable && (!locked || returning)}
                admin={admin} onSaved={visitSaved} engineerTaskCompleted={row.engineerTaskCompleted === true} />)}
            {onSite && !onSiteArrived && <p>Báo cáo khảo sát và đề xuất kỹ thuật sẽ được mở sau khi AE bắt đầu khảo sát.</p>}
      {!inProgress && !showVisitPanel && <p>Xem lịch đã lưu trong lịch sử hồ sơ.</p>}
      </section>}
      {opened('survey') && <section className="consultation-section" hidden={activeSection !== 'survey'}>
      {!awaitingMyResponse && !adjustment && (canSurvey || hasSurveyReport || row.onlineReportStatus) &&
        <ConsultationSurveyCard row={row} channel={actualChannel} ready={canSurvey} admin={admin}
          editable={!admin && editable && canSurvey && !locked} />}
      {!canSurvey && !hasSurveyReport && !row.onlineReportStatus && <p>
        {onSite ? 'Báo cáo thực địa mở sau khi AE xác nhận đến vườn bằng ảnh và bắt đầu khảo sát.' : 'Báo cáo mở khi hồ sơ đủ điều kiện tư vấn trực tuyến.'}
      </p>}
      </section>}
      {opened('proposal') && <section className="consultation-section" hidden={activeSection !== 'proposal'}>
      {admin && hasProposal && <><ApiState vietnamese {...proposals} />{latestProposalId && <ApiState vietnamese {...proposal} />}</>}
      {adjustment && <ConsultationFacts title="Điều chỉnh phương án thuê" fields={[
        ['Trạng thái', adjustmentLabels[adjustment.status]],
        ['Phương án nguồn', '#' + adjustment.sourceProposalId],
        ['Báo cáo nguồn', <Link to={`/app/consultations/${id}/survey/${adjustment.sourceReportId}`}>Báo cáo #{adjustment.sourceReportId}</Link>],
        ['Kỹ sư khảo sát ban đầu', adjustment.originalEngineerName],
        ['Kỹ sư được phân công', ['WAITING_ACCEPTANCE', 'ADJUSTING'].includes(adjustment.status) ? row.engineerName : null],
        ['Nội dung yêu cầu', adjustment.reason],
      ]} actions={adjustment.status === 'WAITING_REVIEW'
        ? <Link className="app-ui-button" to={`/app/consultations/${id}/survey/${adjustment.draftReportId}`}>Xem báo cáo điều chỉnh</Link>
        : assignedEngineer && inProgress && adjustment.status === 'ADJUSTING' &&
          <Link className="app-ui-button" to={`/app/consultations/${id}/survey/edit`}>Mở bản nháp điều chỉnh</Link>} />}
      {approvedRental && <RentalDepositSummary proposal={approvedRental} />}
      {admin && approvedRental && ['DEPOSIT_CONFIRMED', 'SUBMITTED'].includes(approvedRental.status) &&
        <PaidInstallationDossier key={approvedRental.id} proposalId={approvedRental.id} onConfirmed={reload} />}
            {inProgress && !isExpansion && !approvedRental && canSurvey && (hasProposal || row.history.some(item => item.action === 'SURVEY_RECORDED')) && activeTool !== 'survey' && <ProposalPanel consultationId={id} linked={Boolean(row.ownerId && row.farmId)}
              key={dossier?.id} customerName={row.customerName} customerEmail={row.email ?? ''} onSubmitted={reload}
              editable={editable && !locked} canConfirmDeposit={(editable && !locked) || admin} focusLatest />}
      {approvedRental && <details className="consultation-archive" id="approved-rental-proposal" open={hash === '#approved-rental-proposal' || undefined}>
        <summary>Xem phương án thuê đã duyệt</summary>
        <ProposalPanel consultationId={id} focusLatest />
      </details>}
      {!hasProposal && !adjustment && !hasSurvey && <p>Chưa có phương án tư vấn.</p>}
      </section>}
      {opened('history') && <section className="consultation-section" hidden={activeSection !== 'history'}>
      {!awaitingMyResponse && <ConsultationArchive row={row} visit={visit.data} showVisit={!inProgress || (canSurvey && !showVisitPanel)}
        hasSurvey={hasSurvey} showProposal={hasProposal && !approvedRental && (!inProgress || !canSurvey || activeTool === 'survey')} admin={admin} />}
      </section>}
    </>}
    {admin && assigningEngineer && <ConsultationAssignmentDialog id={id} engineerId={assigningEngineer.engineerId} pendingAssignmentId={assigningEngineer.pendingAssignmentId}
      preferredEngineerLabel={row?.cropConversionId ? 'AE đã phụ trách hồ sơ chuyển đổi' : undefined}
      canAssign={canAssign && row?.engineerId === assigningEngineer.engineerId &&
        pendingAssignmentId === assigningEngineer.pendingAssignmentId}
      onClose={() => setAssigningEngineer(null)} onSaved={() => { setAssigningEngineer(null); reload() }}
      refreshDetail={refreshDetail} fallbackFocusRef={headingRef} />}
  </div>
}

function ConsultationChannelDialog({ channel, reviewStatus, consultationId, canChange, onConfirm, onClose }) {
  const [reason, setReason] = useState('')
  const [choice, setChoice] = useState(channel ?? '')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const inFlight = useRef(false)
  const withdrawing = choice === 'ONLINE' && channel === 'ON_SITE' && reviewStatus && reviewStatus !== 'WITHDRAWN'
  const reasonRequired = withdrawing && reviewStatus === 'PENDING'
  const valid = canChange && choice && choice !== channel && (!reasonRequired || reason.trim())
  async function submit(event) {
    event.preventDefault()
    if (!valid || inFlight.current) return
    inFlight.current = true
    setBusy(true)
    setError('')
    try { await onConfirm(choice, withdrawing ? reason.trim() : undefined) }
    catch (err) { setError(err.message) }
    finally { inFlight.current = false; setBusy(false) }
  }
  return <ManagementDialog title="Đổi hình thức tư vấn" closeLabel="Đóng hộp thoại" closeDisabled={busy}
    onClose={() => { if (!busy) onClose() }}>
    <form onSubmit={submit} className="consultation-channel-dialog">
      <p>Yêu cầu #{consultationId}</p>
      <fieldset disabled={busy}>
        <legend className="app-ui-sr-only">Hình thức tư vấn</legend>
        <label className="consultation-channel-option">
          <input type="radio" name="consultation-channel" checked={choice === 'ONLINE'}
            onChange={() => setChoice('ONLINE')} aria-labelledby="consultation-option-online" />
          <span><strong id="consultation-option-online">Tư vấn trực tuyến</strong><span>Miễn phí (0 đ).</span>
            <small>Lập báo cáo khảo sát và đề xuất kỹ thuật dựa trên thông tin khách hàng cung cấp.</small></span>
        </label>
        <label className="consultation-channel-option">
          <input type="radio" name="consultation-channel" checked={choice === 'ON_SITE'}
            onChange={() => setChoice('ON_SITE')} aria-labelledby="consultation-option-on-site" />
          <span><strong id="consultation-option-on-site">Tư vấn tại vườn</strong><span>Tính phí theo khoảng cách di chuyển.</span>
            <small>Lập báo cáo chi phí và lịch khảo sát trước khi thực hiện khảo sát thực tế tại vườn.</small></span>
        </label>
      </fieldset>
      {withdrawing && <label>Lý do thu hồi {reasonRequired && '(bắt buộc)'}
        <textarea value={reason} onChange={event => setReason(event.target.value)} maxLength={1000} required={reasonRequired} disabled={busy} />
      </label>}
      {withdrawing && reviewStatus === 'APPROVED' && <p>Hệ thống sẽ xác minh và đóng liên kết thanh toán còn mở trước khi đổi hình thức.</p>}
      {!canChange && <p role="status">Hồ sơ đã thay đổi. Hãy đóng hộp thoại và kiểm tra trạng thái mới nhất.</p>}
      {error && <p role="alert">{error}</p>}
      <footer>
        <button type="button" className="app-ui-button" disabled={busy} onClick={onClose}>Hủy</button>
        <button type="submit" className="app-ui-button app-ui-button--primary" disabled={!valid || busy}>
          {busy ? 'Đang xác nhận…' : 'Xác nhận thay đổi'}
        </button>
      </footer>
    </form>
  </ManagementDialog>
}

function ConsultationTools({ tools, activeTool, onSelect }) {
  const details = useRef(null)
  const trigger = useRef(null)
  function select(value) {
    details.current.open = false
    trigger.current.focus()
    onSelect(value)
  }
  return <details className="consultation-more" ref={details} onBlur={event => {
    if (event.relatedTarget && !event.currentTarget.contains(event.relatedTarget)) event.currentTarget.open = false
  }} onKeyDown={event => {
    if (event.key === 'Escape' && details.current.open) {
      event.preventDefault()
      details.current.open = false
      trigger.current.focus()
    }
  }}>
    <summary className="app-ui-button" ref={trigger}><Icon name="more" size={16} /> Thao tác khác</summary>
    <ul>{tools.map(option => <li key={option.value}>
      <button type="button" onClick={() => select(activeTool === option.value ? '' : option.value)}
        aria-pressed={activeTool === option.value}>{option.label}</button>
    </li>)}</ul>
  </details>
}

const consultationPhases = ['Phân công', 'Tư vấn', 'Khảo sát', 'Phương án', 'Hồ sơ lắp đặt']

function ConsultationProgress({ admin, phase, approved, closed, depositComplete }) {
  const phases = admin ? [...consultationPhases.slice(0, 4), 'Đặt cọc', consultationPhases[4]] : consultationPhases
  return <ol className={`consultation-dashboard__progress${admin ? ' consultation-dashboard__progress--admin' : ''}`} aria-label="Tiến độ tư vấn">
    {phases.map((label, index) => {
      const complete = admin && index === 4 ? depositComplete : index < phase || (index === phase && approved)
      const current = index === phase && !complete && !closed
      return <li key={label} data-state={complete ? 'complete' : current ? 'current' : 'upcoming'}
        aria-current={current ? 'step' : undefined}>
        <span className="consultation-dashboard__step" aria-hidden="true">{complete ? '✓' : index + 1}</span>
        {label}
        {complete && <span className="sr-only"> (đã qua)</span>}
      </li>
    })}
  </ol>
}

const rentalPaymentLabels = {
  PENDING: 'Chờ thanh toán',
  CREATING: 'Đang tạo liên kết',
  FAILED: 'Tạo liên kết thất bại',
  LINK_UNCONFIRMED: 'Chưa xác nhận tạo liên kết · Cần đối soát',
  RECONCILIATION_REQUIRED: 'Cần đối soát',
  SUCCEEDED: 'Đã thanh toán',
  EXPIRED: 'Liên kết đã hết hạn',
  CANCELLED: 'Liên kết đã hủy',
  NOT_CREATED: 'Đang chuẩn bị tạo liên kết thanh toán',
  LINK_CREATION_FAILED: 'Tạo liên kết thất bại',
}
const rentalHoldLabels = { Temporary: 'Đang giữ tạm thời', Confirmed: 'Đã xác nhận giữ kho', Released: 'Đã giải phóng kho' }

function RentalDepositSummary({ proposal }) {
  const deposit = proposal.depositOverview
  const status = proposal.status === 'SUPERSEDED' ? 'Đã được thay thế' : proposal.status === 'CANCELLED' ? 'Đã hủy phương án'
    : proposal.status === 'WAITING_CUSTOMER_RESPONSE' ? 'Chờ phản hồi khách hàng'
      : proposal.status === 'DEPOSIT_CONFIRMED' ? 'Đã thanh toán'
        : rentalPaymentLabels[deposit?.paymentStatus ?? 'NOT_CREATED']
  const fields = [
    ['Tổng tiền thuê thiết bị', formatVnd(deposit?.rentalVnd ?? proposal.rentalTotalVnd)],
    ['Tổng phí CropFlex', formatVnd(deposit?.cropFlexFeeVnd ?? proposal.cropFlexFeeVnd)],
    ['Tỷ lệ đặt cọc đã chốt', deposit?.rateBps == null ? 'Chưa xác lập' : (deposit.rateBps / 100).toLocaleString('vi-VN') + '%'],
    ['Tiền đặt cọc thuê thiết bị', formatVnd(deposit?.depositVnd)],
    ['Thanh toán lần đầu', formatVnd(deposit?.initialPaymentVnd)],
    ['Tiền thuê còn lại', formatVnd(deposit?.remainingVnd)],
    ['Trạng thái thanh toán', status],
    ['Trạng thái giữ kho', rentalHoldLabels[deposit?.holdStatus] ?? 'Chưa có lượt giữ kho'],
  ]
  return <SectionCard title="Tóm tắt đặt cọc thuê thiết bị" className="consultation-deposit-summary"
    actions={<Link className="app-ui-button" to={`/app/payments/rental-deposits/${proposal.consultationId}/${proposal.id}`}>Xem chi tiết thanh toán</Link>}>
    <section className="consultation-deposit-summary__cost"><h3>Chi phí</h3><ConsultationFactList fields={fields.slice(0, 6)} /></section>
    <section><h3>Giao dịch</h3><ConsultationFactList fields={fields.slice(6, 7)} /></section>
    <section><h3>Triển khai</h3><ConsultationFactList fields={fields.slice(7)} /></section>
  </SectionCard>
}

function ConsultationOverview({ row }) {
  const contact = [
    ['Họ tên', row.customerName],
    ['Số điện thoại', row.phone && <a key="phone" href={'tel:' + row.phone}>{row.phone}</a>],
    ['Email', row.email && <a key="email" href={'mailto:' + row.email}>{row.email}</a>],
    ['Địa điểm nông trại', row.farmLocation],
  ]
  const request = [
    ['Dịch vụ quan tâm', row.serviceNeed],
    ['Diện tích (ha)', row.farmArea],
    ['Cây trồng', row.cropType],
    ['Hình thức khách mong muốn', channelLabels[row.preferredChannel]],
  ]
  return <>
    <div className="consultation-dashboard__overview">
      <ConsultationFacts title="Khách hàng và liên hệ" fields={contact} />
      <ConsultationFacts title="Nhu cầu tư vấn" fields={request} />
    </div>
    <SectionCard title="Nội dung khách hàng gửi">
      <p className="consultation-dashboard__message">{row.content || 'Chưa cung cấp'}</p>
    </SectionCard>
  </>
}

function ConsultationFacts({ title, fields, actions }) {
  return <SectionCard title={title} actions={actions}><ConsultationFactList fields={fields} /></SectionCard>
}

function ConsultationFactList({ fields }) {
  return <dl className="consultation-dashboard__facts">
      {fields.map(([label, value]) => <div key={label}>
        <dt>{label}</dt>
        <dd>{value === '' || value == null ? <span>Chưa cung cấp</span> : value}</dd>
      </div>)}
    </dl>
}

function ConsultationArchive({ row, visit, showVisit, hasSurvey, showProposal, admin }) {
  const [open, setOpen] = useState(false)
  return <details className="consultation-archive consultation-dashboard__archive" onToggle={event => setOpen(event.currentTarget.open)}>
    <summary><span className="consultation-dashboard__archive-label"><Icon name="history" size={17} /><span>Lịch sử xử lý</span><span className="consultation-dashboard__history-count" aria-label={row.history.length + ' bản ghi'}>{row.history.length}</span></span><Icon name="down" size={17} /></summary>
    {open && <div className="consultation-dashboard__archive-body" role="region" aria-label="Bản ghi xử lý">
      {admin && row.assignment && row.status !== 'PENDING_ACCEPTANCE' && <AssignmentTiming assignment={row.assignment} />}
      {admin && row.rentalAdjustment && <p>Đang điều chỉnh phương án thuê · {adjustmentLabels[row.rentalAdjustment.status]}</p>}
      <ConsultationHistory row={row} />
      {showVisit && visit?.current && <SiteVisitPanel consultationId={row.id} visit={visit} readOnly />}
      {hasSurvey && <SurveyPanel consultationId={row.id} />}
      {showProposal && <ProposalPanel consultationId={row.id} />}
      {admin && row.farmId && <ConsultationBinding consultation={row} />}
    </div>}
  </details>
}

function AssignmentResponse({ id, assignment, onAccepted, onExpired }) {
  const navigate = useNavigate()
  const [now, setNow] = useState(Date.now)
  const deadline = Date.parse(assignment.responseDeadline)
  const overdue = deadline <= now
  useEffect(() => {
    if (!Number.isFinite(deadline)) return
    const timer = setTimeout(() => {
      setNow(Date.now())
      onExpired()
    }, Math.max(0, deadline - Date.now()))
    return () => clearTimeout(timer)
  }, [deadline, onExpired])
  const [rejecting, setRejecting] = useState(false)
  const [reason, setReason] = useState('')
  const [pending, setPending] = useState(false)
  const [error, setError] = useState('')

  async function respond(accept) {
    if (pending || overdue || deadline <= Date.now()) return
    setPending(true)
    setError('')
    try {
      await api.request(`/api/consultations/${id}/assignment-response`, {
        method: 'POST', body: { assignmentId: assignment.id, accept, reason: accept ? null : reason.trim() }, retry: false,
      })
      if (accept) onAccepted()
      else navigate('/app/consultations')
    } catch (err) {
      setError(err.message)
    } finally { setPending(false) }
  }

  return <div className="consultation-history__candidates">
    <AssignmentTiming assignment={{ ...assignment, status: 'PENDING_ACCEPTANCE' }} compact />
    {overdue && <p role="status">Đã hết thời hạn tiếp nhận.</p>}
    <div className="management-row-actions">
      <button type="button" className="app-ui-button app-ui-button--primary" disabled={pending || overdue} onClick={() => respond(true)}>Chấp nhận</button>
      <button type="button" className="app-ui-button" disabled={pending || overdue} onClick={() => { setError(''); setRejecting(true) }}>Từ chối</button>
    </div>
    {!rejecting && error && <p role="alert">{error}</p>}
    {rejecting && !overdue && <ManagementDialog title="Từ chối phân công" onClose={() => { if (!pending) { setRejecting(false); setError('') } }}>
      <form className="management-form" onSubmit={event => { event.preventDefault(); respond(false) }}>
        <label>Lý do từ chối<textarea required maxLength={1000} value={reason} disabled={pending}
          onChange={event => setReason(event.target.value)} /></label>
        {error && <p role="alert">{error}</p>}
        <button type="submit" className="app-ui-button app-ui-button--primary" disabled={pending || !reason.trim()}>Xác nhận từ chối</button>
      </form>
    </ManagementDialog>}
  </div>
}

function AssignmentTiming({ assignment, compact = false, showAssignedAt = !compact }) {
  const pending = assignment.status === 'PENDING_ACCEPTANCE'
  const [now, setNow] = useState(() => Date.now())
  useEffect(() => {
    if (!pending) return
    const timer = setInterval(() => setNow(Date.now()), 1000)
    return () => clearInterval(timer)
  }, [pending])
  const seconds = Math.max(0, Math.ceil((Date.parse(assignment.responseDeadline) - now) / 1000))
  const remaining = [Math.floor(seconds / 3600), Math.floor(seconds / 60) % 60, seconds % 60]
    .map(value => String(value).padStart(2, '0')).join(':')
  return <div className="consultation-history__timing">
    {!compact && <p>Kỹ sư được phân công: <strong>{assignment.engineerName || unknownName}</strong></p>}
    <p>{showAssignedAt && <>Phân công lúc <time dateTime={assignment.assignedAt}>{historyTime(assignment.assignedAt)}</time> · </>}
      Hạn tiếp nhận <time dateTime={assignment.responseDeadline}>{historyTime(assignment.responseDeadline)}</time></p>
    {pending && <p>Thời gian còn lại: <strong>{remaining}</strong></p>}
    {assignment.status === 'EXPIRED' && <p className="management-error">Kỹ sư chưa tiếp nhận công việc trong 5 giờ. Lượt phân công đã tự động hết hạn.</p>}
  </div>
}

function AssignmentSummary({ row, canAssign, onOpen }) {
  const assignment = row.assignment
  const status = {
    PENDING_ACCEPTANCE: 'Chờ kỹ sư tiếp nhận', ACCEPTED: 'Đã tiếp nhận',
    REJECTED: 'Đã từ chối', EXPIRED: 'Đã hết hạn',
  }[assignment?.status]
  return <SectionCard title={<span className="consultation-visit__title"><Icon name="userCog" size={17} />Kỹ sư phụ trách</span>} className="consultation-assignment-summary"
    actions={canAssign && <button type="button" className="app-ui-button app-ui-button--primary" onClick={onOpen}>
      {row.rentalAdjustment ? 'Phân công kỹ sư' : row.engineerId || row.status === 'NEEDS_REASSIGNMENT' ? 'Phân công lại' : 'Phân công'}
    </button>}>
    <div className="consultation-assignment-summary__person">
      <strong>{row.engineerId ? row.engineerName || assignment?.engineerName || unknownName : 'Chưa phân công'}</strong>
      {status && <StatusBadge status={assignment.status} label={status} />}
      {row.engineerId && row.status === 'PENDING_ACCEPTANCE' && assignment?.responseDeadline && <span className="consultation-assignment-summary__deadline">Hạn tiếp nhận <time dateTime={assignment.responseDeadline}>
        {historyTime(assignment.responseDeadline)}</time></span>}
    </div>
  </SectionCard>
}

function ConsultationHistory({ row }) {
  const history = row.history
  return <>
    {history.length ? <ol className="consultation-history__timeline">
      {history.map(item => {
        const actor = item.action === 'SUBMITTED' ? row.customerName : item.actorName
        const details = historyNotes(item)
        return <li key={item.id}>
          <span className="consultation-history__marker"><Icon name={historyIcons[item.action] ?? 'history'} size={16} /></span>
          <div className="consultation-history__event">
            <strong>{item.contactResult === 'SITE_VISIT_WITHDRAWN' ? 'Đã thu hồi đề xuất khảo sát' : actionLabels[item.action] ?? 'Cập nhật yêu cầu'}</strong>
            <p className="consultation-history__meta">
              <time dateTime={item.createdAt}>{historyTime(item.createdAt)}</time>
              <span>{item.action === 'SUBMITTED' ? 'Khách hàng' : 'Thực hiện bởi'}: {item.action === 'ASSIGNMENT_EXPIRED' ? 'Hệ thống' : actor || unknownName}</span>
            </p>
            {details && <p>{details}</p>}
            {item.contactResult && item.contactResult !== 'SITE_VISIT_WITHDRAWN' && <p>{item.contactResult}</p>}
            {item.nextAction && <p>{item.nextAction}</p>}
          </div>
        </li>
      })}
    </ol> : <p className="consultation-history__empty">Chưa có lịch sử xử lý.</p>}
  </>
}

function AssignmentRequestDialog({ id, end, requestId, onSaved, onClose, fallbackFocusRef }) {
  const [reason, setReason] = useState('')
  const [pending, setPending] = useState(false)
  const [error, setError] = useState('')
  const busy = useRef(false)
  const reasonField = useRef(null)
  const review = requestId != null
  const title = review ? 'Xác nhận kết thúc tư vấn' : end ? 'Yêu cầu kết thúc tư vấn' : 'Yêu cầu trả hồ sơ'

  async function save(event) {
    event.preventDefault()
    if (busy.current || (!review && !reason.trim())) return
    busy.current = true
    setPending(true)
    setError('')
    try {
      const path = review ? 'return-requests/review' : 'return-requests'
      const body = review ? { requestId, approve: true } : { reason: reason.trim(), cancelConsultation: end }
      const fresh = await api.request(`/api/consultations/${id}/${path}`, { method: 'POST', body, retry: false })
      onSaved(fresh)
    } catch (err) {
      setError(err.message)
    } finally {
      busy.current = false
      setPending(false)
    }
  }

  const description = review ? 'Xác nhận kết thúc hồ sơ tư vấn vì khách hàng không còn nhu cầu thuê thiết bị.'
    : end ? 'Khách hàng không còn nhu cầu thuê thiết bị. Vui lòng cung cấp lý do để quản trị viên xem xét kết thúc hồ sơ.' : undefined
  return <ManagementDialog title={title} description={description} closeLabel="Đóng hộp thoại" closeDisabled={pending}
    onClose={() => { if (!busy.current) onClose() }} initialFocusRef={reasonField} fallbackFocusRef={fallbackFocusRef}>
    <form className="management-form" onSubmit={save}>
      {!review && <label>{end ? 'Lý do kết thúc tư vấn' : 'Lý do xin trả hồ sơ'}
        <textarea required maxLength={1000} value={reason} ref={reasonField} disabled={pending}
          placeholder={end ? 'Nhập lý do khách hàng không tiếp tục thuê thiết bị...' : undefined}
          onChange={event => setReason(event.target.value)} />
      </label>}
      {error && <p role="alert">{error}</p>}
      <footer className="management-row-actions">
        <button type="button" className="app-ui-button" disabled={pending} onClick={onClose}>Hủy</button>
        <button type="submit" className="app-ui-button app-ui-button--primary" disabled={pending || (!review && !reason.trim())}>
          {review ? 'Xác nhận kết thúc tư vấn' : 'Gửi yêu cầu'}
        </button>
      </footer>
    </form>
  </ManagementDialog>
}

function PendingAssignmentRequest({ id, request, admin, canApprove, onConfirmEnd, onSaved }) {
  const [pending, setPending] = useState(false)
  const [error, setError] = useState('')
  const end = request.action === 'CANCEL_REQUESTED'
  const status = end ? (admin ? 'Chờ xác nhận kết thúc' : 'Chờ quản trị viên xác nhận kết thúc') : 'Chờ quản trị viên duyệt trả hồ sơ'

  async function review(approve) {
    setPending(true)
    setError('')
    try {
      const fresh = await api.request(`/api/consultations/${id}/return-requests/review`, {
        method: 'POST', body: { requestId: request.id, approve }, retry: false,
      })
      onSaved(fresh)
    } catch (err) {
      setError(err.message)
    } finally {
      setPending(false)
    }
  }

  return <ConsultationFacts title={status} fields={[
    ...(admin ? [['Kỹ sư nông nghiệp gửi yêu cầu', request.actorName || unknownName]] : []),
    ['Thời điểm gửi', <time dateTime={request.createdAt}>{historyTime(request.createdAt)}</time>],
    [end ? 'Lý do kết thúc tư vấn' : 'Lý do xin trả hồ sơ', request.notes],
  ]} actions={admin && <>
    {canApprove && <button type="button" className="app-ui-button app-ui-button--primary" disabled={pending}
      onClick={end ? onConfirmEnd : () => review(true)}>{end ? 'Xác nhận kết thúc tư vấn' : 'Duyệt trả hồ sơ'}</button>}
    <button type="button" className="app-ui-button" disabled={pending}
      onClick={() => review(false)}>{end ? 'Từ chối kết thúc tư vấn' : 'Từ chối trả hồ sơ'}</button>
    {error && <p role="alert">{error}</p>}
  </>} />
}
