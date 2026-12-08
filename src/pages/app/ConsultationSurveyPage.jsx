import { useRef, useState } from 'react'
import { Link, Navigate, useBeforeUnload, useBlocker, useLocation, useNavigate, useParams } from 'react-router-dom'
import ApiState from '../../components/app/ApiState'
import Breadcrumb from '../../components/Breadcrumb'
import ManagementDialog from '../../components/app/ManagementDialog'
import OnlineConsultationReport, { draftStep, reportStatus, useConsultationReports } from '../../components/app/OnlineConsultationReport'
import { SectionCard, StatusBadge } from '../../components/app/ui'
import { useAuth } from '../../context/AuthContext'
import { ROLES } from '../../config/roles'
import { api } from '../../services/api'
import { useApiQuery } from '../../services/api/useApiQuery'
import { displayVietnameseTime as time } from '../../utils/display'
import { CropConversionSurveyEditor, useCropConversion } from './CropConversions'

const detailPath = id => '/app/consultations/' + id
const surveyPath = (id, reportId) => detailPath(id) + '/survey/' + reportId
const channelName = channel => channel === 'ON_SITE' ? 'Tư vấn tại vườn' : 'Tư vấn trực tuyến'
const statusName = { ...reportStatus, Draft: 'Đã lưu bản nháp', Pending: 'Chờ quản trị viên phê duyệt' }
const validId = value => /^[1-9]\d*$/.test(value ?? '') && Number(value) <= 2147483647

export function consultationSurveyAccess(row, visit) {
  const current = visit?.current
  const channel = visit && 'processingChannel' in visit ? visit.processingChannel : visit?.channel ?? row?.channel ?? row?.preferredChannel
  const onSite = channel === 'ON_SITE'
  const onSiteReady = Boolean(onSite && current?.reviewStatus === 'APPROVED' && current.scheduledAt &&
    (current.amountVnd === 0 || current.paymentStatus === 'CONFIRMED' || current.payment) &&
    !['CREATING', 'PENDING', 'RECONCILIATION_REQUIRED'].includes(current.payOs?.status) &&
    current.arrivedAt && current.surveyStartedAt && current.arrivalImages?.length && ['SURVEYING', 'WAITING_RETURN', 'RETURNING', 'COMPLETED'].includes(current?.workStatus) &&
    (!current.workIssue || current.surveyStartedAt))
  const onlineReady = Boolean(channel === 'ONLINE' && visit && !['PENDING', 'RETURNED'].includes(current?.reviewStatus))
  const dossier = row?.history?.findLast(item => ['INSTALLATION_SUBMITTED', 'INSTALLATION_APPROVED', 'INSTALLATION_RETURNED'].includes(item.action))
  return { channel, onSite, onSiteReady, onlineReady, ready: onSiteReady || onlineReady, dossier,
    locked: Boolean(dossier && dossier.action !== 'INSTALLATION_RETURNED') }
}

export function ConsultationSurveyCard({ row, channel, ready, editable, admin, onReviewed }) {
  const { user } = useAuth()
  const { hash, search, state: routeState } = useLocation()
  const params = new URLSearchParams(search)
  const focusId = params.get('reportId')
  const query = useConsultationReports(row.id, true, admin && validId(focusId) ? focusId : null)
  const reports = query.data ?? []
  const report = reports[0]
  const revision = params.get('reportRevision')
  const linkedReport = revision && reports.find(item => String(item.revision) === revision && item.status !== 'Draft')
  const target = hash.startsWith('#report-verify-') && reports.find(item =>
    item.content.zones.some(zone => '#report-verify-' + zone.key === hash))
  if (admin) {
    const visible = reports.filter(item => item.status !== 'Draft')
    const selected = visible.find(item => item.id === Number(focusId)) || linkedReport || target || visible[0]
    if (!query.loading && !query.error && selected) return <OnlineConsultationReport
      key={selected.id} row={row} reportId={selected.id} reportQuery={query}
      mode="view" inlineReport admin canReview={selected.engineerId !== user?.id}
      title={channelName(selected.content.surveyChannel ?? channel) === 'Tư vấn tại vườn'
        ? 'Báo cáo kết quả khảo sát tại vườn' : 'Báo cáo tư vấn trực tuyến'}
      surveyChannel={selected.content.surveyChannel ?? channel} onReviewed={onReviewed} />
  }
  if (!admin && linkedReport) return <Navigate replace to={surveyPath(row.id, linkedReport.id)} state={routeState} />
  if (!admin && target) return <Navigate replace to={surveyPath(row.id, target.id) + hash} />
  if (!query.loading && !query.error && !report && (!ready || admin)) return null

  const canEdit = editable && (!report || ['Draft', 'Returned'].includes(report.status))
  const updated = report?.reviewedAt ?? report?.submittedAt ?? report?.content.draftSavedAt
  const previous = reports.slice(1).find(item => item.status !== 'Draft')
  return <SectionCard title={row.cropConversionId ? 'Khảo sát chuyển đổi cây trồng' : channel === 'ONLINE' ? 'Báo cáo tư vấn trực tuyến' : 'Báo cáo kết quả khảo sát tại vườn'} actions={!query.loading && !query.error && <>
    {canEdit && <Link className="app-ui-button app-ui-button--primary" to={surveyPath(row.id, 'edit')} state={routeState}>
      {report?.status === 'Draft' ? 'Tiếp tục lập báo cáo' : report?.status === 'Returned' ? 'Chỉnh sửa báo cáo' : 'Tạo báo cáo khảo sát'}
    </Link>}
    {!admin && report && report.status !== 'Draft' && <Link className="app-ui-button" to={surveyPath(row.id, report.id)} state={routeState}>
      Xem báo cáo
    </Link>}
    {report?.status === 'Draft' && previous && <Link className="app-ui-button" to={surveyPath(row.id, previous.id)} state={routeState}>Xem phiên bản trước</Link>}
  </>}>
    <ApiState vietnamese {...query} />
    {!query.loading && !query.error && <>
      <div className="consultation-survey-meta">
        {(report?.content.surveyChannel ?? channel) && <span>{channelName(report?.content.surveyChannel ?? channel)}</span>}
        {report ? <StatusBadge status={report.status} label={statusName[report.status]} /> : <span>Chưa lập báo cáo</span>}
        {report && <span>Báo cáo #{report.id} · Phiên bản {report.revision}</span>}
        {report?.status === 'Draft' && !row.cropConversionId && <span>Bước {draftStep(report.content) + 1}/3</span>}
        {admin && report && <span>AE lập báo cáo · {report.engineerName}</span>}
        {report?.submittedAt && admin && <span>Gửi lúc {time(report.submittedAt)}</span>}
        {updated && !admin && <span>Cập nhật {time(updated)}</span>}
      </div>
      {report?.status === 'Returned' && <p>Lý do trả lại · {report.reviewNote}</p>}
    </>}
  </SectionCard>
}

export default function ConsultationSurveyPage({ edit = false }) {
  const { id, reportId } = useParams()
  return <SurveyPage key={id + (edit ? '/edit' : '/view/' + reportId)} {...{ id, reportId, edit }} />
}

function SurveyPage({ id, reportId, edit }) {
  const { activeRole, user } = useAuth()
  const { state: routeState } = useLocation()
  const admin = activeRole === ROLES.ADMINISTRATOR
  const engineer = activeRole === ROLES.AGRICULTURAL_ENGINEER
  const valid = validId(id) && (edit || validId(reportId))
  const allowed = edit ? engineer : admin || engineer
  const detail = useApiQuery('survey-consultation:' + id,
    signal => api.request('/api/consultations/' + id, { signal }), valid && allowed)
  const row = detail.data
  const conversion = useCropConversion(row?.cropConversionId)
  const inScope = Boolean(row && (admin || row.engineerId === user?.id))
  const reports = useConsultationReports(id, inScope, !edit && admin ? reportId : null)
  const record = edit ? reports.data?.[0] : reports.data?.find(item => item.id === Number(reportId))
  const visit = useApiQuery('survey-site-visit:' + id,
    signal => api.request('/api/consultations/' + id + '/site-visit', { signal }), inScope && (edit || record?.content.surveyChannel === 'ON_SITE' || Boolean(row?.rentalAdjustment)))
  const { channel, ready, locked } = consultationSurveyAccess(row, visit.data)
  const editor = useRef(null)
  const allowExit = useRef(false)
  const navigate = useNavigate()
  const blocker = useBlocker(({ currentLocation, nextLocation }) => edit && !allowExit.current &&
    currentLocation.pathname !== nextLocation.pathname && Boolean(editor.current?.dirty))
  useBeforeUnload(event => {
    if (!edit || allowExit.current || !editor.current?.dirty) return
    event.preventDefault()
    event.returnValue = ''
  })

  const adjustment = row?.rentalAdjustment && row.rentalAdjustment.draftReportId === record?.id
    ? row.rentalAdjustment : null
  const editable = edit && inScope && row.status === 'IN_PROGRESS' &&
    (adjustment || row.engineerTaskCompleted !== true && ready && !locked) &&
    (!record || ['Draft', 'Returned'].includes(record.status))
  const current = visit.data?.current
  const arrivalImages = [...(current?.arrivalImages ?? []),
    ...(visit.data?.history ?? []).flatMap(previous => previous.arrivalImages ?? [])]
  function finish() {
    allowExit.current = true
    navigate(detailPath(id) + '?section=survey', { replace: true, state: routeState })
  }

  const title = row?.cropConversionId ? 'Khảo sát chuyển đổi cây trồng'
    : adjustment ? (edit ? 'Điều chỉnh phương án thuê' : 'Báo cáo điều chỉnh phương án thuê') : edit ? 'Khảo sát và đề xuất thiết bị' : 'Báo cáo khảo sát và đề xuất thiết bị'
  const loadError = detail.error ?? reports.error ?? visit.error ?? conversion.error
  const state = !valid ? 'Không tìm thấy báo cáo hoặc yêu cầu tư vấn.'
    : !allowed || (row && !inScope) || loadError?.status === 403 ? 'Bạn không có quyền truy cập trang khảo sát này.'
    : loadError?.status === 401 ? 'Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại.'
    : loadError?.status === 404 ? 'Không tìm thấy báo cáo hoặc yêu cầu tư vấn.'
    : !edit && reports.data && !record ? 'Không tìm thấy báo cáo trong yêu cầu tư vấn này.'
    : edit && reports.data && !visit.loading && !visit.error && !editable ? 'Trạng thái hồ sơ hoặc báo cáo hiện tại không cho phép chỉnh sửa.'
    : null
  const loading = detail.loading || reports.loading || visit.loading || Boolean(row?.cropConversionId && conversion.loading)

  return <div className="app-ui consultation-survey-page" data-ui>
    {allowed && <Breadcrumb parents={[
      { to: '/app/consultations', label: 'Tư vấn' },
      ...(inScope ? [{ to: detailPath(row.id) + '?section=survey', state: routeState, label: `Chi tiết tư vấn #${row.id}`, accessibleLabel: `Chi tiết tư vấn #${row.id} · Quay lại chi tiết yêu cầu` }] : []),
    ]} current={title} />}
    {inScope && <div className="consultation-dashboard__meta"><strong>Yêu cầu #{id} · {row.customerName}</strong><span>{row.farmLocation}</span></div>}
    {state || loadError || loading ? <SectionCard title={title}>
      {state ? <p role="alert">{state}</p> : <ApiState vietnamese loading={loading}
        error={loadError && { message: 'Không thể tải dữ liệu khảo sát. Vui lòng thử lại.' }}
        reload={loadError === detail.error ? detail.reload : loadError === reports.error ? reports.reload : loadError === visit.error ? visit.reload : conversion.reload} />}
    </SectionCard> : edit && conversion.data ? <CropConversionSurveyEditor detail={conversion.data} row={row}
      draft={record} editorHandle={editor} processingVersion={visit.data?.processingVersion} channel={channel}
      canSubmit={!current?.workIssue} onSubmitted={finish} /> : <OnlineConsultationReport key={edit ? channel : record?.id}
      mode={edit ? 'edit' : 'view'} title={title} row={row} reportId={record?.id} reportQuery={reports}
      editorHandle={editor} editable={editable} admin={admin} canReview={admin && record?.engineerId !== user?.id}
      processingVersion={visit.data?.processingVersion} adjustment={adjustment}
      surveyChannel={adjustment ? record.content.surveyChannel : edit ? channel : record?.content.surveyChannel} arrivalImages={arrivalImages}
      canSubmit={Boolean(adjustment) || !current?.workIssue} submitBlockedReason={current?.workIssue ? 'Khảo sát đang gián đoạn. Lý do: ' + current.workIssue : undefined}
      onSubmitted={finish} onReviewed={finish} />}
    {blocker.state === 'blocked' && <SurveyExitDialog blocker={blocker} editor={editor} />}
  </div>
}

function SurveyExitDialog({ blocker, editor }) {
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState(false)
  async function saveAndLeave() {
    setBusy(true)
    if (await editor.current?.saveDraft()) {
      blocker.proceed()
      return
    }
    setError(true)
    setBusy(false)
  }
  return <ManagementDialog title="Bạn có thay đổi chưa được lưu"
    description="Bạn có muốn lưu bản nháp trước khi rời khỏi trang khảo sát không?"
    closeLabel="Đóng hộp thoại" closeDisabled={busy} onClose={() => { if (!busy) blocker.reset() }}>
    {error && <p role="alert">Không thể lưu bản nháp. Dữ liệu đang nhập vẫn được giữ.</p>}
    <footer className="online-report-controls">
      <button className="app-ui-button" type="button" disabled={busy} onClick={blocker.reset}>Tiếp tục chỉnh sửa</button>
      <button className="app-ui-button" type="button" disabled={busy} onClick={blocker.proceed}>Rời đi không lưu</button>
      <button className="app-ui-button app-ui-button--primary" type="button" disabled={busy} onClick={saveAndLeave}>{busy ? 'Đang lưu…' : 'Lưu nháp và thoát'}</button>
    </footer>
  </ManagementDialog>
}
