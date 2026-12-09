import { useRef, useState } from 'react'
import { useBeforeUnload, useBlocker, useLocation, useNavigate, useParams } from 'react-router-dom'
import ApiState from '../../../shared/components/ApiState'
import Breadcrumb from '../../../shared/components/Breadcrumb'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import OnlineConsultationReport from '../components/OnlineConsultationReport'
import { useConsultationReports } from '../hooks/useConsultationReports.js'
import { SectionCard } from '../../../shared/ui'
import { useAuth } from '../../../app/providers/AuthContext'
import { ROLES } from '../../../app/config/roles'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { CropConversionSurveyEditor } from '../../crop-management/components/CropConversionSurveyEditor.jsx'
import { useCropConversion } from '../../crop-management/hooks/useCropConversion.js'
import { detailPath, validId, consultationSurveyAccess } from '../utils/consultationSurvey.js'

export { consultationSurveyAccess } from '../utils/consultationSurvey.js'
export { ConsultationSurveyCard } from '../components/ConsultationSurveyCard.jsx'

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
