import { useState } from 'react'
import { getStatusLabel } from '../../../shared/ui/uiState'
import { useAuth } from '../../../app/providers/AuthContext'
import { PERMISSIONS as P } from '../../../app/config/permissions'
import { api } from '../../../shared/api'
import { listAll } from '../../../shared/api/resources'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { displayTime } from '../../../shared/utils/display'
import ApiState from '../../../shared/components/ApiState'
import EvidenceImages from '../../../shared/components/EvidenceImages'
import CropSupportEvidence, { CropHistory, FollowUpActivityPicker } from './CropSupportEvidence'
import { DataTable, SectionCard, StatusBadge, TablePagination } from '../../../shared/ui'

function SupportingSeasons({ reportId }) {
  const [page, setPage] = useState(1)
  const rows = useApiQuery(`crop-support-seasons:${reportId}:${page}`, signal => api.request(`/api/crop-condition-reports/${reportId}/crop-seasons`, { query: { page }, signal }))
  return <section><h3>Mùa vụ liên quan</h3><p>Các mùa vụ tại nông trại hoặc khu vực của người báo cáo. Nhật ký chăm sóc được lấy từ mùa vụ đã liên kết.</p>
    <ApiState loading={rows.loading} error={rows.error} reload={rows.reload} />
    <DataTable caption="Mùa vụ liên quan đến báo cáo này" rows={rows.data?.items ?? []} loading={rows.loading} columns={[
      { key: 'name', header: 'Mùa vụ' }, { key: 'crop', header: 'Cây trồng' }, { key: 'status', header: 'Trạng thái' },
    ]} footer={(rows.data?.pagination?.totalItems ?? 0) > 0 && <TablePagination page={page} totalPages={rows.data?.pagination?.totalPages} pageSize={rows.data?.pagination?.pageSize} totalItems={rows.data?.pagination?.totalItems} onPageChange={setPage} disabled={rows.loading} label="Phân trang mùa vụ liên quan" />} />
  </section>
}

export default function CropSupportDetail({ report, onSaved, onReload, onBusyChange, busy = false }) {
  const { user, can } = useAuth()
  const [content, setContent] = useState('')
  const [images, setImages] = useState([])
  const [survey, setSurvey] = useState(false)
  const [pending, setPending] = useState(false)
  const [reading, setReading] = useState(false)
  const [error, setError] = useState('')
  const [draftRevision, setDraftRevision] = useState(null)
  const [engineerId, setEngineerId] = useState('')
  const [followType, setFollowType] = useState('ACKNOWLEDGED')
  const [activityId, setActivityId] = useState('')
  const [referralType, setReferralType] = useState('DEVICE_INCIDENT')
  const [incidentId, setIncidentId] = useState('')
  const engineer = can(P.CROP_SUPPORT_PROCESS) && report.engineerId === user.id
  const owner = can(P.CROP_SUPPORT_CREATE) && report.reporterId === user.id
  const allowed = action => report.allowedActions ? report.allowedActions.includes(action) : ({
    claim: can(P.CROP_SUPPORT_PROCESS) && !report.engineerId && report.status === 'NEW',
    assign: can(P.CROP_SUPPORT_ASSIGN) && !report.engineerId && report.status === 'NEW',
    reply: owner && report.status === 'AWAITING_INFORMATION',
    recommend: engineer && report.status === 'IN_REVIEW',
    'request-information': engineer && report.status === 'IN_REVIEW',
    resolve: engineer && report.status === 'IN_REVIEW',
    reopen: engineer && report.status === 'RESOLVED',
  }[action] ?? false)
  const evidence = report.canReadEvidence ?? (engineer || owner || can(P.CROP_SUPPORT_ASSIGN))
  const users = useApiQuery(`crop-engineers:${report.id}`, signal => listAll('/api/users', {}, signal), allowed('assign') && can(P.CROP_SUPPORT_ASSIGN))
  const incidents = useApiQuery(`crop-incidents:${report.id}:${report.revision}`, signal => listAll('/api/device-incidents', {}, signal), allowed('link-incident') && owner)
  const stale = draftRevision !== null && draftRevision !== report.revision
  const noteActions = ['reply', 'recommend', 'request-information', 'resolve', 'reopen', 'follow-ups', 'refer', 'link-incident'].some(allowed)
  function markDraft() { setDraftRevision(previous => previous ?? report.revision) }
  async function submit(action) {
    if (pending || reading || busy || stale) return
    setError('')
    if (!['claim', 'assign'].includes(action) && !content.trim()) { setError('Nhập ghi chú tư vấn.'); return }
    if (action === 'assign' && !engineerId) { setError('Chọn kỹ sư đang hoạt động.'); return }
    if (action === 'link-incident' && !incidentId) { setError('Chọn sự cố từ mục hỗ trợ thiết bị.'); return }
    setPending(true); onBusyChange?.(true)
    try {
      const expectedRevision = draftRevision ?? report.revision
      const options = { method: 'POST' }
      if (action === 'assign') options.body = { expectedRevision, engineerId: Number(engineerId) }
      else if (action === 'follow-ups') options.body = { expectedRevision, type: report.status === 'RESOLVED' ? 'NOT_IMPROVED' : followType, content: content.trim(), images, cultivationActivityId: activityId ? Number(activityId) : null }
      else if (action === 'refer' || action === 'link-incident') options.body = { expectedRevision, type: action === 'link-incident' ? 'DEVICE_INCIDENT' : referralType, content: content.trim(), deviceIncidentId: action === 'link-incident' ? Number(incidentId) : null, images }
      else if (action !== 'claim') options.body = { expectedRevision, content: content.trim(), recommendSiteSurvey: action === 'recommend' && survey, images }
      const endpoint = action === 'refer' || action === 'link-incident' ? 'referrals' : action
      const updated = await api.request(`/api/crop-condition-reports/${report.id}/${endpoint}`, options)
      setContent(''); setImages([]); setSurvey(false); setActivityId(''); setDraftRevision(null); onSaved(updated)
    } catch (cause) { setError(cause.message) }
    finally { setPending(false); onBusyChange?.(false) }
  }
  return <SectionCard title={`Báo cáo cây trồng #${report.id}`} actions={<StatusBadge status={report.status} />}>
    <dl><dt>Nông trại / Khu vực</dt><dd>#{report.farmId} / {report.zoneId ? `#${report.zoneId}` : 'Toàn bộ nông trại'}</dd>
      <dt>Cây trồng tại thời điểm báo cáo</dt><dd>{report.crop}</dd><dt>Thời điểm quan sát</dt><dd>{report.observedAt ? displayTime(report.observedAt) : 'Chưa ghi nhận'}</dd>
      <dt>Thời điểm báo cáo</dt><dd>{displayTime(report.reportedAt)}</dd><dt>Mùa vụ liên kết</dt><dd>{report.linkedSeason ? `${report.linkedSeason.name} (#${report.linkedSeason.id}, ${getStatusLabel(report.linkedSeason.status)})` : report.cropSeasonId ? `#${report.cropSeasonId} · Chi tiết nằm ngoài phạm vi truy cập` : 'Chưa liên kết mùa vụ'}</dd>
      <dt>Người báo cáo</dt><dd>Người dùng #{report.reporterId}</dd><dt>Kỹ sư nông nghiệp</dt><dd>{report.engineerId ? `Người dùng #${report.engineerId}` : 'Chờ phân công'}</dd></dl>
    <p style={{ whiteSpace: 'pre-wrap' }}>{report.description}</p>
    {evidence ? <><EvidenceImages images={report.images} /><CropHistory report={report} /></> : <p>Tiếp nhận báo cáo để xem minh chứng.</p>}
    {report.status === 'RESOLVED' && <p>Hồ sơ hỗ trợ đã đóng. Khi cây trồng chưa cải thiện, bạn có thể gửi phản hồi để kỹ sư được phân công xem xét mở lại. Trạng thái mùa vụ được quản lý riêng.</p>}
    {error && <p role="alert">{error}</p>}
    <button disabled={pending || reading || busy} onClick={onReload}>Tải lại báo cáo</button>
    {stale && <p role="alert">Báo cáo đã thay đổi kể từ phiên bản {draftRevision} to {report.revision}. Bản nháp vẫn được lưu. Hãy đối chiếu lịch sử trước khi gửi lại.
      <button onClick={() => setDraftRevision(report.revision)}>Dùng phiên bản mới nhất cho bản nháp</button></p>}
    {allowed('claim') && <button disabled={pending || reading || busy} onClick={() => submit('claim')}>Tiếp nhận báo cáo cây trồng</button>}
    {allowed('assign') && can(P.CROP_SUPPORT_ASSIGN) && <fieldset disabled={pending || busy || stale}><legend>Phân công xử lý báo cáo cây trồng</legend>
      <ApiState loading={users.loading} error={users.error} reload={users.reload} />
      <label>Kỹ sư phụ trách<select value={engineerId} onChange={e => { setEngineerId(e.target.value); markDraft() }}><option value="">Chọn kỹ sư đang hoạt động</option>
        {(users.data ?? []).filter(row => row.isActive && row.roles?.includes('FarmEngineer')).map(row => <option key={row.id} value={row.id}>{row.fullName} (#{row.id})</option>)}</select></label>
      <button onClick={() => submit('assign')}>Phân công kỹ sư</button>
    </fieldset>}
    {noteActions && <fieldset disabled={pending || reading || busy} className="management-form"><legend>Cập nhật tư vấn</legend>
      <label>Ghi chú tư vấn<textarea required maxLength={4000} value={content} onChange={e => { setContent(e.target.value); markDraft() }} /></label>
      <EvidenceImages images={images} onChange={value => { setImages(value); markDraft() }} onBusyChange={value => { setReading(value); onBusyChange?.(value) }} />
      {allowed('recommend') && <label><input type="checkbox" checked={survey} onChange={e => { setSurvey(e.target.checked); markDraft() }} />Đề xuất khảo sát tại vườn</label>}
      {allowed('request-information') && <button disabled={stale} onClick={() => submit('request-information')}>Yêu cầu bổ sung thông tin</button>}
      {allowed('recommend') && <button disabled={stale} onClick={() => submit('recommend')}>Lưu đề xuất</button>}
      {allowed('resolve') && <button disabled={stale} onClick={() => submit('resolve')}>Hoàn tất xử lý báo cáo</button>}
      {allowed('reply') && <button disabled={stale} onClick={() => submit('reply')}>Gửi thông tin bổ sung</button>}
      {allowed('reopen') && <button disabled={stale} onClick={() => submit('reopen')}>Mở lại báo cáo và ghi lý do</button>}
      {allowed('follow-ups') && <>
        {report.status !== 'RESOLVED' && <label>Loại phản hồi<select value={followType} onChange={e => { setFollowType(e.target.value); markDraft() }}>
          {Object.entries({ ACKNOWLEDGED: 'Đã đọc tư vấn', AGREED: 'Đồng ý với tư vấn', QUESTION: 'Đặt câu hỏi', ACTION_TAKEN: 'Đã thực hiện chăm sóc', IMPROVED: 'Đã cải thiện', NOT_IMPROVED: 'Chưa cải thiện' }).map(([value, label]) => <option key={value} value={value}>{label}</option>)}
        </select></label>}
        {report.cropSeasonId && <FollowUpActivityPicker seasonId={report.cropSeasonId} value={activityId} onChange={value => { setActivityId(value); markDraft() }} />}
        <p>Có thể liên kết hoạt động chăm sóc đã ghi, kể cả khi mùa vụ đã hoàn thành.</p>
        <button disabled={stale} onClick={() => submit('follow-ups')}>{report.status === 'RESOLVED' ? 'Báo chưa cải thiện và yêu cầu xem xét' : 'Gửi phản hồi'}</button>
      </>}
      {allowed('refer') && <><label>Nơi tiếp nhận yêu cầu chuyển tiếp<select value={referralType} onChange={e => { setReferralType(e.target.value); markDraft() }}>
        <option value="DEVICE_INCIDENT">Xử lý sự cố thiết bị (MF-03)</option><option value="UAV_VIDEO">Dịch vụ quay video (MF-02, chờ tích hợp)</option></select></label>
        <p>Dịch vụ quay video đang chờ tích hợp. Kỹ sư vẫn có thể tư vấn trực tiếp.</p>
        <button disabled={stale} onClick={() => submit('refer')}>Lưu yêu cầu chuyển tiếp</button></>}
      {allowed('link-incident') && owner && <><a href="/app/device-incidents" target="_blank" rel="noreferrer">Mở báo cáo sự cố thiết bị (MF-03)</a>
        <ApiState loading={incidents.loading} error={incidents.error} reload={incidents.reload} />
        <button type="button" onClick={incidents.reload}>Tải lại danh sách sự cố</button>
        <label>Sự cố thiết bị đã báo cáo<select value={incidentId} onChange={e => { setIncidentId(e.target.value); markDraft() }}><option value="">Chọn sự cố</option>
          {(incidents.data ?? []).filter(row => row.farmId === report.farmId).map(row => <option key={row.id} value={row.id}>#{row.id} {row.deviceCode || 'Chưa xác định thiết bị'} — {row.description}</option>)}</select></label>
        <button disabled={stale} onClick={() => submit('link-incident')}>Liên kết sự cố thiết bị</button></>}
    </fieldset>}
    {pending && <p role="status">Đang lưu tư vấn…</p>}
    {evidence && <CropSupportEvidence key={`evidence:${report.id}`} report={report} />}
    {engineer && <SupportingSeasons key={`seasons:${report.id}`} reportId={report.id} />}
  </SectionCard>
}
