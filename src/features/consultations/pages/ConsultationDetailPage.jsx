import Reschedule from '../../mf01/Reschedule'
import { SchedulePanel } from '../../mf01/Schedule'
import { allowed } from '../../mf01/scheduleApi'
import { useCallback, useRef, useState } from 'react'
import { Link, Navigate, useLocation, useNavigate, useParams } from 'react-router-dom'
import { api } from '../../../shared/api'
import { useConsultationExpansion } from '../../rentals/hooks/useConsultationExpansion.js'
import { zoneExpansionPath } from '../../rentals/utils/zoneExpansion.js'
import { cropConversionPath } from '../../crop-management/constants/cropConversion.js'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import ApiState from '../../../shared/components/ApiState'
import Icon from '../../../shared/components/Icon'
import Breadcrumb from '../../../shared/components/Breadcrumb'
import ConsultationAssignmentDialog from '../components/ConsultationAssignmentDialog'
import SiteVisitPanel from '../components/SiteVisitPanel'
import SiteVisitWorkProgressPanel from '../components/SiteVisitWorkProgressPanel'
import { ConsultationSurveyCard } from '../components/ConsultationSurveyCard.jsx'
import { consultationSurveyAccess } from '../utils/consultationSurvey.js'
import ProposalPanel from '../components/ProposalPanel'
import PaidInstallationDossier from '../../installations/components/PaidInstallationDossier'
import ConsultationBinding from '../components/ConsultationBinding'
import { useAuth } from '../../../app/providers/AuthContext'
import { PERMISSIONS as P } from '../../../app/config/permissions'
import { PageTitle, SectionCard, StatusBadge } from '../../../shared/ui'
import { displayVietnameseTime as displayTime, formatVnd } from '../../../shared/utils/display'
import { showToast } from '../../../shared/utils/toast'
import { channelLabels, assignmentRefreshInterval, statusLabels, endedByCustomerLabel, adjustmentLabels, unknownName } from '../constants/consultationStatus.js'
import { historyTime } from '../components/ConsultationHistory.jsx'
import { ConsultationChannelDialog } from '../components/ConsultationChannelDialog.jsx'
import { ConsultationTools, ConsultationProgress } from '../components/ConsultationProgress.jsx'
import { RentalDepositSummary } from '../components/RentalDepositSummary.jsx'
import { ConsultationOverview, ConsultationFacts, ConsultationFactList } from '../components/ConsultationOverview.jsx'
import { ConsultationArchive } from '../components/ConsultationArchive.jsx'
import { AssignmentResponse, AssignmentSummary, AssignmentRequestDialog, PendingAssignmentRequest } from '../components/ConsultationAssignment.jsx'

export function ConsultationDetailPage() {
  const { id } = useParams()
  return <ConsultationDetail key={id} id={id} />
}

function ConsultationDetail({ id }) {
  const { hash, search, state, key: locationKey } = useLocation()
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
    api.request(`/api/consultations/${id}`, { signal }), true, assignmentRefreshInterval, { keepDataOnReload: true })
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
  const visitSection = admin ? 'visit' : 'survey'
  const adjustment = row?.rentalAdjustment
  const hasProposal = row?.history.some(item => item.action === 'PROPOSAL_CREATED')
  const showProposalTab = !admin || Boolean(hasProposal || adjustment)
  const sections = [
    ['overview', admin ? 'Tổng quan hồ sơ' : 'Thông tin yêu cầu'],
    ...(work ? [...(admin ? [['visit', 'Lịch khảo sát']] : []),
      ['survey', admin ? 'Khảo sát' : 'Khảo sát và báo cáo'],
      ...(showProposalTab ? [['proposal', admin ? 'Phương án tư vấn' : 'Đề xuất thiết bị']] : [])] : []),
    ...(!pendingResponse ? [['history', 'Lịch sử xử lý']] : []),
  ]
  const landing = hash === '#approved-rental-proposal' ? 'proposal'
    : hash.startsWith('#report-verify-') ? 'survey'
    : 'overview'
  const requestedSection = new URLSearchParams(search).get('section')
  const wanted = pendingResponse || requestedSection === 'assignment' ? 'overview'
    : !admin && requestedSection === 'visit' ? 'survey' : requestedSection ?? landing
  const activeSection = sections.some(([id]) => id === wanted) ? wanted
    : wanted === 'proposal' && work ? 'survey' : 'overview'
  const reportLinkKey = activeSection === visitSection && new URLSearchParams(search).get('openReport') === '1' ? locationKey : null
  const opened = id => sections.some(([key]) => key === id) && (activeSection === id || visited.includes(id))
  const needsVisit = (!admin && inProgress && activeSection === 'overview') || ['visit', 'survey', 'proposal', 'history'].some(opened)
  function selectSection(id) {
    setVisited(previous => previous.includes(activeSection) ? previous : [...previous, activeSection])
    const params = new URLSearchParams(search)
    params.set('section', id)
    navigate({ search: params.toString(), hash }, { replace: true, state })
  }
  const expansion = useConsultationExpansion(row?.zoneExpansionId ? id : null).data
  const isExpansion = Boolean(row?.zoneExpansionId)
  const visit = useApiQuery('site-visit:' + id, signal => api.request('/api/consultations/' + id + '/site-visit', { signal }), needsVisit && Boolean(inProgress || (row?.status !== 'PENDING_ACCEPTANCE' && showVisitHistory)), activeSection === visitSection ? 5000 : 0)
  const currentVisit = visit.data?.current
  const onSiteFee = currentVisit?.channel === 'ON_SITE' && currentVisit.reviewStatus !== 'WITHDRAWN' ? currentVisit.amountVnd : null
  const withdrawalNote = row?.history?.findLast(item => item.contactResult === 'SITE_VISIT_WITHDRAWN' &&
    item.notes?.startsWith('Phiên bản ' + currentVisit?.revision + ' ('))?.notes
  const { channel: actualChannel, onSite, onSiteReady: onSiteArrived, onlineReady: onlineReport,
    ready: canSurvey, dossier, locked } = consultationSurveyAccess(row, visit.data)
  const onSiteComplete = Boolean(onSite && !currentVisit?.workIssue && (currentVisit?.workStatus === 'COMPLETED' || visit.data?.completedAt))
  const assignedEngineer = !admin && manages && row?.engineerId === user?.id
  const taskCompleted = row?.engineerTaskCompleted === true
  const editable = assignedEngineer && inProgress && !taskCompleted && !adjustment
  const canRequestReturn = editable && row.canRequestReturn === true
  const canRequestCancellation = editable && row.canRequestCancellation === true
  const canChooseChannel = Boolean(editable && !locked && visit.data && !visit.error &&
    (visit.data.canChangeProcessingChannel ?? (!currentVisit && !visit.data.revision)))
  const showChannelChange = admin ? editable : canChooseChannel
  const showVisitPanel = visit.data && (onSite || currentVisit && !onlineReport && currentVisit.reviewStatus !== 'WITHDRAWN')
  const awaitingMyResponse = !admin && manages && row?.engineerId === user?.id && row?.status === 'PENDING_ACCEPTANCE'
  const acceptedAssignment = !admin && inProgress && row.history.findLast(item =>
    item.action === 'ASSIGNMENT_ACCEPTED' && item.userId === row.engineerId)
  const hasSurvey = row?.history.some(item => ['SURVEY_RECORDED', 'PROPOSAL_CREATED', 'SURVEY_REPORT_SUBMITTED', 'SURVEY_REPORT_APPROVED'].includes(item.action))
  const hasSurveyReport = row?.history.some(item => ['SURVEY_REPORT_SUBMITTED', 'SURVEY_REPORT_APPROVED', 'SURVEY_REPORT_RETURNED'].includes(item.action))
  const loadAdminProposal = admin && (opened('proposal') || activeSection === 'overview')
  const proposalsPath = '/api/consultations/' + id + '/proposals'
  const proposals = useApiQuery('admin-rental-proposals:' + id,
    signal => api.request(proposalsPath, { query: { page: 1, pageSize: 1 }, signal }), Boolean(hasProposal && loadAdminProposal), loadAdminProposal ? 5000 : 0)
  const latestProposalId = proposals.data?.items[0]?.id
  const proposal = useApiQuery('admin-rental-proposal:' + id + ':' + latestProposalId,
    signal => api.request(proposalsPath + '/' + latestProposalId, { signal }), Boolean(latestProposalId && loadAdminProposal), loadAdminProposal ? 5000 : 0)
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
  const canAssign = admin && (!row?.schedule || (row.schedule.canReassign && allowed(row.schedule, 'REASSIGN'))) && (adjustment
    ? adjustment.status === 'WAITING_ASSIGNMENT'
    : !pendingRequest && !query.loading && !query.error && row?.canAssignNormally === true && !taskCompleted &&
      (row.status !== 'PENDING_ACCEPTANCE' || row.canReplacePendingAssignment === true))
  const pendingAssignmentId = row?.status === 'PENDING_ACCEPTANCE' ? row.assignment?.id : null
  const openAssignment = () => setAssigningEngineer({ engineerId: row.engineerId, pendingAssignmentId, schedule: row.schedule })
  const needsNewTime = row?.schedule?.blockedReasons?.includes('NEW_TIME_REQUIRED_FOR_REASSIGNMENT')
  const showCompletedBadge = !admin && taskCompleted && !adjustment && row?.status !== 'CANCELLED'
  const tools = [
    ...(canRequestReturn ? [{ value: 'return', label: 'Yêu cầu trả hồ sơ' }] : []),
    ...(canRequestCancellation ? [{ value: 'end', label: 'Yêu cầu kết thúc tư vấn' }] : []),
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
  const assignmentContent = <>
    {admin && <AssignmentSummary row={row} canAssign={canAssign} onOpen={openAssignment} />}
    {inProgress && pendingRequest && (admin || editable) && <PendingAssignmentRequest key={pendingRequest.id} id={id}
      request={pendingRequest} admin={admin} canApprove={row.canApproveAssignmentRequest === true}
      onConfirmEnd={() => setReviewingEnd(pendingRequest.id)} onSaved={assignmentRequestSaved} />}
    {inProgress && <>
      {admin && tools.length > 0 && <ConsultationTools tools={tools} activeTool={activeTool} onSelect={setTool} />}
      {['end', 'return'].includes(activeTool) && <AssignmentRequestDialog key={activeTool} id={id} end={activeTool === 'end'}
        onSaved={assignmentRequestSaved} onClose={() => setTool('')} fallbackFocusRef={headingRef} />}
      {admin && reviewingEnd != null && pendingRequest?.id === reviewingEnd && row.canApproveAssignmentRequest === true &&
        <AssignmentRequestDialog key={reviewingEnd} id={id} end requestId={reviewingEnd}
          onSaved={assignmentRequestSaved} onClose={() => setReviewingEnd(null)} fallbackFocusRef={headingRef} />}
      {activeTool === 'farm' && <ConsultationBinding consultation={row} onSaved={reload} />}
    </>}
  </>
  const hasDossier = row?.history.some(item => item.action === 'DEPOSIT_CONFIRMED') || Boolean(dossier)
  const assigning = ['NEW', 'PENDING_ACCEPTANCE', 'NEEDS_REASSIGNMENT'].includes(row?.status)
  const rentalPaid = ['DEPOSIT_CONFIRMED', 'SUBMITTED'].includes(approvedRental?.status) ||
    approvedRental?.depositOverview?.paymentStatus === 'SUCCEEDED'
  const currentPhase = assigning ? 0 : admin
    ? hasDossier || rentalPaid ? 5 : depositStep ? 4 : hasSurvey ? 3 : canSurvey ? 2 : 1
    : hasDossier ? 4 : hasSurvey ? 3 : canSurvey ? 2 : 1
  const progress = <ConsultationProgress admin={admin} phase={currentPhase}
    depositComplete={approvedRental ? rentalPaid : hasDossier}
    approved={dossier?.action === 'INSTALLATION_APPROVED'} closed={['COMPLETED', 'CANCELLED'].includes(row?.status)} />
  const surveyReport = row && <>
    {!awaitingMyResponse && !adjustment && (canSurvey || hasSurveyReport || row.onlineReportStatus) &&
      <ConsultationSurveyCard row={row} channel={actualChannel} ready={canSurvey} admin={admin} onReviewed={reload}
        editable={!admin && editable && canSurvey && !locked} />}
    {!canSurvey && !hasSurveyReport && !row.onlineReportStatus && (admin || !onSite) && <p>
      {onSite ? 'Báo cáo thực địa mở sau khi AE xác nhận đến vườn bằng ảnh và bắt đầu khảo sát.' : 'Báo cáo mở khi hồ sơ đủ điều kiện tư vấn trực tuyến.'}
    </p>}
  </>
  return <div className="app-ui consultation-dashboard" data-admin-detail={admin || undefined} data-engineer-detail={!admin || undefined} data-ui>
    <Breadcrumb parents={[{ to: '/app/consultations' + (state?.consultationListSearch?.startsWith('?') ? state.consultationListSearch : ''), label: admin ? 'Tư vấn' : 'Công việc được giao' }]}
      current={`${admin ? 'Chi tiết tư vấn' : 'Công việc tư vấn'} #${id}`} />
    <ApiState vietnamese {...query} />
    {admin && row && /^\d+$/.test(siteVisitOrder ?? '') &&
      <Navigate replace to={'/app/payments/site-visits/' + id + '/' + siteVisitOrder} state={state} />}
    {row && <>
      <div className="consultation-record-card">
      <header className="consultation-record-header">
        <span className="consultation-record-header__icon" aria-hidden="true"><Icon name="clipboard" size={20} /></span>
        <div className="consultation-record-header__title">
          <span>{admin ? 'MÃ TƯ VẤN' : 'Mã hồ sơ'} #{id}</span>
          <PageTitle ref={headingRef} tabIndex={-1}>{admin ? 'Hồ sơ tư vấn' : 'Công việc tư vấn'}</PageTitle>
        </div>
        {canAssign && !row.schedule && <button type="button" className="app-ui-button app-ui-button--primary consultation-record-header__action"
          onClick={openAssignment}>
          <Icon name="userCog" size={16} /> {row.engineerId || row.status === 'NEEDS_REASSIGNMENT' ? 'Phân công lại AE' : 'Phân công AE'}
        </button>}
        {!admin && tools.length > 0 && <div className="consultation-record-header__tools" inert={activeSection !== 'overview'}>
          <ConsultationTools tools={tools} activeTool={activeTool} onSelect={setTool} />
        </div>}
        <div className="consultation-record-header__meta">
          <div><span>Khách hàng</span><strong>{row.customerName || 'Chưa cung cấp'}</strong></div>
          <div><span>{admin ? 'Ngày tiếp nhận' : 'Ngày tiếp nhận hồ sơ'}</span><strong>{row.createdAt ? displayTime(row.createdAt) : 'Chưa cung cấp'}</strong></div>
          <div><span>Trạng thái</span><StatusBadge status={showCompletedBadge ? 'COMPLETED' : row.status}
            label={endedByCustomer ? endedByCustomerLabel : showCompletedBadge ? 'Đã hoàn thành' : statusLabels[row.status] ?? unknownName} /></div>
        </div>
      </header>
      {row.schedule && <SchedulePanel schedule={row.schedule} reload={reload} employee={row.engineerName}>
        {admin && (canAssign || needsNewTime) && <button type="button" className="app-ui-button"
          disabled={!canAssign} title={needsNewTime ? 'Cần thống nhất giờ mới trước khi đổi người.' : undefined}
          onClick={openAssignment}>Phân công lại</button>}
        {!admin && <Reschedule schedule={row.schedule} reload={reload} />}
      </SchedulePanel>}
      <div className="consultation-filters consultation-sections" role="group" aria-label="Nội dung hồ sơ">
        {sections.map(([key, label]) => <button key={key} type="button" aria-pressed={activeSection === key}
          onClick={() => selectSection(key)}>{label}</button>)}
      </div>
      {!admin && taskLabel && <p className="consultation-record-task-status" role="status">{taskLabel}</p>}
      {opened('overview') && <section className="consultation-section" hidden={activeSection !== 'overview'}>
      {admin && activeSection === 'overview' && approvedRental?.status === 'DEPOSIT_CONFIRMED' &&
        <PaidInstallationDossier key={approvedRental.id} proposalId={approvedRental.id} onConfirmed={reload} accountActionOnly />}
      {progress}
      <ConsultationOverview row={row} admin={admin} />
      {awaitingMyResponse && row.assignment && <AssignmentResponse key={row.assignment.id} id={id} assignment={row.assignment}
        onAccepted={() => { selectSection('survey'); query.reload() }} onExpired={refreshExpired} />}
      {!admin && assignmentContent}
      {acceptedAssignment && <ConsultationFacts title="Thông tin tiếp nhận" fields={[
        ['Kỹ sư tiếp nhận', row.engineerName || acceptedAssignment.actorName],
        ['Thời điểm tiếp nhận', <time dateTime={acceptedAssignment.createdAt}>{historyTime(acceptedAssignment.createdAt)}</time>],
      ]} />}
      {expansion && <p><Link to={zoneExpansionPath(expansion.id)} state={{ fromConsultation: true }}>Thuê cho khu vực mới</Link> · {expansion.farmName} · HĐ-{expansion.contractId}</p>}
      {row.cropConversionId && <p><Link to={cropConversionPath(row.cropConversionId)}>Tư vấn chuyển đổi cây trồng #{row.cropConversionId}</Link></p>}
      {admin && <div className="consultation-assignment-area">{assignmentContent}</div>}
      </section>}
      {opened(visitSection) && <section className="consultation-section" hidden={activeSection !== visitSection}>
      {inProgress && visit.data && <SectionCard title={<><Icon name="swap" size={17} /> {admin ? 'Hình thức xử lý tư vấn' : 'Hình thức tư vấn'}</>}
        className="consultation-channel-card" actions={showChannelChange && <button type="button"
          className={admin ? 'app-ui-button' : 'app-ui-button app-ui-button--primary'}
          aria-haspopup="dialog" disabled={!canChooseChannel} onClick={() => setChannelDialog({ channel: actualChannel, revision: visit.data.revision, processingVersion: visit.data.processingVersion ?? 0, reviewStatus: currentVisit?.reviewStatus })}>{admin && <Icon name="swap" size={16} />}Đổi hình thức</button>}>
        {admin ? <>
          {actualChannel === row.preferredChannel && <p>Đang dùng lựa chọn ban đầu của khách.</p>}
          <div className="consultation-channel-card__value">
            <strong>{actualChannel ? 'Tư vấn ' + channelLabels[actualChannel].toLowerCase() : 'Chưa xác nhận'}</strong>
            {actualChannel && <span>{actualChannel === 'ONLINE' ? 'Miễn phí (0 đ)' : 'Tính phí theo khoảng cách di chuyển'}</span>}
          </div>
          {currentVisit?.reviewStatus === 'PENDING' && <p>Đang chờ quản trị viên duyệt {currentVisit.channel === 'ONLINE' ? 'đề nghị chuyển sang trực tuyến' : 'báo cáo tại vườn'}.</p>}
        </> : <ConsultationFactList fields={[
          ['Hình thức khách hàng yêu cầu ban đầu', channelLabels[row.preferredChannel]],
          ['Hình thức tư vấn hiện tại', channelLabels[actualChannel] ?? 'Chưa xác nhận'],
          ...(actualChannel === 'ONLINE' ? [['Chi phí', 'Miễn phí (0 đ)']]
            : actualChannel === 'ON_SITE' ? [['Chi phí', onSiteFee == null ? 'Tính phí theo khoảng cách di chuyển' : formatVnd(onSiteFee)]] : []),
        ]} />}
      </SectionCard>}
      {channelDialog && showChannelChange && <ConsultationChannelDialog channel={channelDialog.channel} reviewStatus={channelDialog.reviewStatus} consultationId={id}
        canChange={canChooseChannel && channelDialog.processingVersion === (visit.data?.processingVersion ?? 0) &&
          channelDialog.revision === visit.data?.revision}
        onConfirm={chooseChannel} onClose={() => setChannelDialog(null)} />}
      <ApiState vietnamese {...visit} />
      {!inProgress && visit.data?.current && <SiteVisitPanel consultationId={id} visit={visit.data} reportLinkKey={reportLinkKey} readOnly />}
      {inProgress && currentVisit?.reviewStatus === "WITHDRAWN" && !onSite && <SiteVisitPanel consultationId={id} visit={visit.data} readOnly managedChannel withdrawalNote={withdrawalNote} />}
      {inProgress && showVisitPanel && (onSiteComplete ? <details>
              <summary>Báo cáo chi phí và lịch khảo sát · Đã hoàn thành</summary>
              <SiteVisitPanel consultationId={id} visit={visit.data} reportLinkKey={reportLinkKey} readOnly managedChannel />
            </details> : <SiteVisitPanel consultationId={id} visit={visit.data}
              reportLinkKey={reportLinkKey}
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
      {onSite && !onSiteArrived && <p>{admin ? 'Báo cáo khảo sát và đề xuất kỹ thuật sẽ được mở sau khi AE bắt đầu khảo sát.'
        : 'Báo cáo khảo sát và đề xuất kỹ thuật mở sau khi AE xác nhận đến vườn bằng ảnh và bắt đầu khảo sát.'}</p>}
      {!inProgress && !showVisitPanel && <p>Xem lịch đã lưu trong lịch sử hồ sơ.</p>}
      {!admin && surveyReport}
      </section>}
      {admin && opened('survey') && <section className="consultation-section" hidden={activeSection !== 'survey'}>{surveyReport}</section>}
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
      {admin && activeSection === 'proposal' && approvedRental && ['DEPOSIT_CONFIRMED', 'SUBMITTED'].includes(approvedRental.status) &&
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
        showProposal={hasProposal && !approvedRental && (!inProgress || !canSurvey || activeTool === 'survey')} admin={admin} />}
      </section>}
      </div>
    </>}
    {admin && assigningEngineer && <ConsultationAssignmentDialog id={id} schedule={assigningEngineer.schedule} engineerId={assigningEngineer.engineerId} pendingAssignmentId={assigningEngineer.pendingAssignmentId}
      preferredEngineerLabel={row?.cropConversionId ? 'AE đã phụ trách hồ sơ chuyển đổi' : undefined}
      canAssign={canAssign && row?.schedule?.eventId === assigningEngineer.schedule?.eventId &&
          row?.schedule?.scheduleRevision === assigningEngineer.schedule?.scheduleRevision && row?.engineerId === assigningEngineer.engineerId &&
        pendingAssignmentId === assigningEngineer.pendingAssignmentId}
      onClose={() => setAssigningEngineer(null)} onSaved={() => { setAssigningEngineer(null); reload() }}
      refreshDetail={refreshDetail} fallbackFocusRef={headingRef} />}
  </div>
}
