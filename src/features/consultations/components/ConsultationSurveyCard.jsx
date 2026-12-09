import { Link, Navigate, useLocation } from 'react-router-dom'
import ApiState from '../../../shared/components/ApiState'
import OnlineConsultationReport from './OnlineConsultationReport'
import { draftStep } from '../utils/reportDraft.js'
import { useConsultationReports } from '../hooks/useConsultationReports.js'
import { SectionCard, StatusBadge } from '../../../shared/ui'
import { useAuth } from '../../../app/providers/AuthContext'
import { displayVietnameseTime as time } from '../../../shared/utils/display'
import { surveyPath, channelName, statusName, validId } from '../utils/consultationSurvey.js'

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
