import DetailAction from '../../../shared/ui/DetailAction'
import { useState } from 'react'
import { Link, useNavigate, useOutletContext, useParams } from 'react-router-dom'
import Breadcrumb from '../../../shared/components/Breadcrumb'
import { useOperations } from '../../../app/providers/OperationsContext'
import { useAuth } from '../../../app/providers/AuthContext'
import { PERMISSIONS } from '../../../app/config/permissions'
import { getMissionMonitoring, allowedMissionStatuses, supportsTelemetry } from '../../monitoring/api/monitoring'
import { displayTime } from '../../../shared/utils/display'
import ApiState from '../../../shared/components/ApiState'
import { isGroundMission, MISSION_MODES } from '../api/planning'
import { isTello } from '../api/telloPlanning'

import { getStatusLabel } from '../../../shared/ui/uiState'
import { getErrorMessage } from '../../../shared/utils/errorMessage'
import { PageHeader, SectionCard, StatusBadge, DataTable, EmptyState, ProgressBar, BatteryIndicator } from '../../../shared/ui'
import MissionMonitoringMap from '../components/MissionMonitoringMap'
import MissionLaunchPanel from '../components/MissionLaunchPanel'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import EvidenceImages from '../../../shared/components/EvidenceImages'
import MissionNoteImages from '../components/MissionNoteImages'
import '../styles/missions.css'
import '../styles/mission-monitoring.css'

function MissionReportDialog({ mission, statuses, onSave, onClose, mode }) {
  const [note, setNote] = useState('')
  const [status, setStatus] = useState(statuses[0] ?? '')
  const [error, setError] = useState('')
  const [pending, setPending] = useState(false)
  const [images, setImages] = useState([])
  const [readingImages, setReadingImages] = useState(false)
  const [manualCompletion, setManualCompletion] = useState(false)
  const submit = async (event) => { event.preventDefault(); if (pending || readingImages) return; setPending(true); try { await onSave({ note, manualCompletion: mode === 'status' && status === 'COMPLETED' && manualCompletion, images: mode === 'status' ? undefined : images, status: mode === 'status' ? status : undefined }); onClose() } catch (cause) { setError(cause.message) } finally { setPending(false) } }
  return <ManagementDialog title={mode === 'status' ? 'Báo cáo trạng thái nhiệm vụ' : 'Thêm ghi chú vận hành'} onClose={onClose}><form className="monitor-report-form" onSubmit={submit}>
    <p>{mission.code} · Trạng thái được cập nhật theo quyền của bạn.</p>
    {error && <p role="alert" className="mission-error">{error}</p>}
    {mode === 'status' && <><label>Trạng thái báo cáo<select aria-label="Trạng thái báo cáo" value={status} onChange={(event) => setStatus(event.target.value)} required>{statuses.map((value) => <option key={value} value={value}>{getStatusLabel(value)}</option>)}</select></label><p className="mission-muted">Hệ thống kiểm tra điều kiện hoàn thành và trạng thái được phép chuyển.</p></>}
    {mode === 'status' && status === 'COMPLETED' && <label><input type="checkbox" checked={manualCompletion} onChange={event => setManualCompletion(event.target.checked)} />Xác nhận chuyến bay đã hoàn thành khi chưa có kết quả thu thập</label>}
    {manualCompletion && status === 'COMPLETED' && <p>Mô tả những gì bạn quan sát tại hiện trường. Cảm biến chưa có kết quả tiếp tục ở trạng thái chờ và chưa được tính vào số lượt thu thập thành công.</p>}
    <label>Ghi chú vận hành<textarea autoFocus required maxLength={2000} rows={5} value={note} onChange={(event) => setNote(event.target.value)} placeholder={mode === 'status' ? 'Mô tả kết quả quan sát và lý do cập nhật.' : 'Nhập ghi nhận tại hiện trường hoặc thông tin bàn giao.'} /></label>
    {mode !== 'status' && <fieldset disabled={pending}><EvidenceImages images={images} onChange={setImages} onBusyChange={setReadingImages} /></fieldset>}
    <div className="mission-actions"><button className="app-ui-button" type="button" onClick={onClose}>Hủy</button><button className="app-ui-button app-ui-button--primary" type="submit" disabled={pending || readingImages}>{mode === 'status' ? 'Lưu báo cáo trạng thái' : 'Lưu ghi chú'}</button></div>
  </form></ManagementDialog>
}

function MissionMonitor({ data }) {
  const { operations, startMissionPlan, reportMission } = useOperations()
  const { farmWorkspace } = useOutletContext()
  const { can } = useAuth()
  const navigate = useNavigate()
  const [detailId, setDetailId] = useState(null)
  const [dialog, setDialog] = useState(null)
  const [notice, setNotice] = useState('')
  const [actionError, setActionError] = useState('')
  const [resuming, setResuming] = useState(false)
  const { mission, farm, uav, gateway, progress, rows, waypoints, telemetry, currentWaypoint } = data
  const ground = isGroundMission(mission)
  const missionLabel = ground ? 'thu thập mặt đất' : 'bay'
  const transfer = operations.results?.dataTransfer ?? mission.dataTransfer
  const syncLabel = { PENDING: 'Đang chờ đồng bộ dữ liệu hoặc kết quả', REJECTED: 'Máy chủ từ chối một phần dữ liệu hoặc kết quả', ACKNOWLEDGED: 'Máy chủ đã xác nhận dữ liệu và kết quả' }[transfer?.syncStatus] ?? 'Chưa có trạng thái đồng bộ từ máy chủ'
  const detail = rows.find(({ id }) => id === detailId)
  const manage = can(PERMISSIONS.MISSIONS_MANAGE)
  const statuses = allowedMissionStatuses(mission, operations)
  const save = async (change) => { await reportMission({ missionId: mission.id, ...change }, farmWorkspace); setNotice('Đã cập nhật nhiệm vụ.') }
  return <div className="app-ui missions-page mission-monitoring">
    <PageHeader eyebrow={mission.code} title={mission.name} description={`${farm?.name ?? 'Chưa chọn nông trại'} · Theo dõi nhiệm vụ ${missionLabel}`} breadcrumbs={[{ to: '/app/missions', label: ground ? 'Nhiệm vụ thu thập' : 'Nhiệm vụ bay' }]} actions={<>{mission.status === 'PENDING' && can(PERMISSIONS.MISSIONS_CREATE) && <button className="app-ui-button app-ui-button--primary" disabled={resuming} onClick={async () => { setResuming(true); setActionError(''); try { await startMissionPlan(mission); navigate('/app/missions/create') } catch (e) { setActionError(e.message) } finally { setResuming(false) } }}>Tiếp tục bản nháp</button>}</>} />
    <div className="monitor-meta"><StatusBadge status={mission.status} /><div><span>Giờ bắt đầu</span><strong>{mission.startedAt ? displayTime(mission.startedAt) : 'Chưa bắt đầu'}</strong></div><div><span>Thời gian đã trôi qua</span><strong>{data.elapsed}</strong></div><div><span>Thời điểm ghi nhận · Giờ Việt Nam</span><strong>{displayTime(telemetry?.recordedAt ?? mission.updatedAt ?? mission.createdAt)}</strong></div></div>
    {actionError && <p role="alert">{actionError}</p>}{notice && <p role="status" className="mission-success">{notice}</p>}
    {mission.status === 'FAILED' && can(PERMISSIONS.INCIDENTS_CREATE) && <p><Link className="app-ui-button" to={`/app/device-incidents/new?missionId=${mission.id}`}>Báo sự cố thiết bị</Link></p>}
    {!ground && isTello(uav) && <MissionLaunchPanel key={`${mission.id}:${mission.planRevision}`} missionId={mission.id} planRevision={mission.planRevision} canManage={manage} />}
    {!ground && uav && !supportsTelemetry(uav) && <p className="monitor-telemetry-message" role="status">Chưa có dữ liệu bay trực tiếp. Có thể cập nhật trạng thái nhiệm vụ thủ công.</p>}
    <div className={ground ? '' : 'monitor-main-grid'}>{!ground && <SectionCard title="Bản đồ nhiệm vụ bay" description="Đường bay dự kiến và vị trí đã ghi nhận. Chưa có kết quả hoàn thành từng điểm bay." actions={<StatusBadge status={telemetry ? 'INFO' : 'INACTIVE'} label={telemetry ? 'Dữ liệu bay đã ghi nhận' : 'Chưa có vị trí hiện tại'} />}>
      <MissionMonitoringMap data={data} />
      <div className="monitor-waypoint-summary"><strong>{currentWaypoint ? `Điểm bay hiện tại: ${currentWaypoint.sequenceNo}/${progress.totalWaypoints}` : 'Chưa ghi nhận điểm bay hiện tại'}</strong><span>Chưa có kết quả hoàn thành từng điểm bay.</span></div>
      <ol className="monitor-waypoints" aria-label="Trạng thái điểm bay">{waypoints.map((waypoint) => <li key={waypoint.id} data-state={waypoint.id === currentWaypoint?.id ? 'current' : waypoint.status}><span>{waypoint.sequenceNo}</span><small>{waypoint.id === currentWaypoint?.id ? 'Hiện tại' : getStatusLabel(waypoint.status)}</small></li>)}</ol>
    </SectionCard>}<SectionCard title={`Trạng thái nhiệm vụ ${missionLabel}`} className="monitor-status-panel">
      <dl className="monitor-equipment"><div><dt>Loại nhiệm vụ</dt><dd>{MISSION_MODES[mission.executionMode ?? 'UAV_FLIGHT'] ?? 'Không xác định'}</dd></div>{!ground && <div><dt>UAV</dt><dd>{uav?.code ?? 'Chưa phân công'}<small>{uav?.name}</small></dd></div>}<div><dt>Bộ thu dữ liệu</dt><dd>{gateway?.code ?? 'Chưa phân công'}<small>{gateway?.name}</small></dd></div>{!ground && <div><dt>{mission.completedAt ? 'Mức pin cuối nhiệm vụ' : 'Pin thiết bị bay'}</dt><dd><BatteryIndicator value={data.battery} /></dd></div>}</dl>
      {!ground && <p className="mission-muted">{progress.totalWaypoints} điểm bay dự kiến · Chưa ghi nhận kết quả</p>}
      {ground && <dl><dt>Bắt đầu theo lịch</dt><dd>{displayTime(mission.scheduledStartAt)}</dd><dt>Kết thúc theo lịch</dt><dd>{displayTime(mission.scheduledEndAt)}</dd><dt>Đã kết thúc</dt><dd>{displayTime(mission.completedAt)}</dd>
        <dt>Mục tiêu thành công</dt><dd>{progress.collectedTargets}</dd><dt>Mục tiêu thất bại / hết thời gian</dt><dd>{mission.progress?.failedTargets ?? rows.filter(row => ['FAILED', 'TIMEOUT'].includes(row.status)).length}</dd>
        <dt>Mục tiêu bỏ qua</dt><dd>{mission.progress?.skippedTargets ?? rows.filter(row => row.status === 'SKIPPED').length}</dd></dl>}
      <ProgressBar label={`Cảm biến cần thu thập ${progress.collectedTargets}/${progress.totalTargets}`} value={progress.collectedTargets} max={progress.totalTargets} />
      <ProgressBar label="Tỷ lệ thu thập thành công" value={data.successRate} tone="info" />
      <p className="mission-muted">Số lượt thành công trên số lượt đã kết thúc, kể cả lượt thử lại. Lượt đang chờ chưa được tính.</p>
      {!ground && <p className="mission-muted">{telemetry ? `Dữ liệu bay ghi nhận lúc ${displayTime(telemetry.recordedAt)}. Cần kiểm tra vị trí hiện tại và kết nối GPS trực tiếp trên thiết bị.` : 'Chưa ghi nhận dữ liệu bay.'}</p>}
      {mission.failureReason && <p className="mission-error">{ground && mission.failureReason === 'GROUND_TARGETS_NOT_SUCCESSFUL' ? 'Có mục tiêu thất bại, hết thời gian hoặc không có bản ghi mới. Xem kết quả từng cảm biến.' : mission.failureReason}</p>}
      {manage && <div className="monitor-operator-actions">{statuses.length > 0 && <button className="app-ui-button" onClick={() => setDialog('status')}>Cập nhật trạng thái nhiệm vụ</button>}<small>{ground ? 'Pi và máy chủ xác nhận bắt đầu, kết quả và hoàn thành. Bạn có thể hủy nhiệm vụ còn mở.' : 'Thao tác này chỉ lưu ghi nhận tại hiện trường.'}</small></div>}
    </SectionCard></div>
    <SectionCard title="Tiến độ thu thập" description={`${rows.reduce((sum, row) => sum + row.records, 0)} bản ghi đã thu thập · Có thể đang chờ đồng bộ lên máy chủ.`}>
      <DataTable caption="Tiến độ thu thập" rows={rows} columns={[
        { key: 'node', header: 'Cảm biến', render: (node) => <div><strong>{node?.deviceCode ?? 'Cảm biến không xác định'}</strong><small className="monitor-cell-subtitle">{node?.name}</small></div> },
        ...(ground ? [{ key: 'sensorNodeId', header: 'Số liệu cảm biến', render: id => <Link to={`/app/sensors/${id}`}>Xem cảm biến #{id}</Link> }] : [{ key: 'point', header: 'Điểm thu thập', render: (point) => point?.name ?? 'Chưa cấu hình' }]),
        { key: 'attempts', header: 'Lượt thu thập', render: (attempts, row) => attempts.length ? <>{attempts.length} <DetailAction aria-label={`Chi tiết các lượt thu thập của ${row.node?.deviceCode}`} onClick={() => setDetailId(row.id)} /></> : '0' },
        { key: 'records', header: 'Bản ghi' }, { key: 'status', header: 'Trạng thái', render: (value) => <StatusBadge status={value} /> },
        { key: 'lastError', header: 'Lỗi gần nhất', render: (error, row) => error ? <div><span>{error.errorCode}</span>{row.errorRecovered && <small className="monitor-cell-subtitle">Đã thành công khi thử lại</small>}<button className="monitor-link monitor-cell-subtitle" onClick={() => setDetailId(row.id)}>Xem nguyên nhân lỗi</button></div> : row.status === 'FAILED' ? <button className="monitor-link" onClick={() => setDetailId(row.id)}>Xem nguyên nhân lỗi</button> : 'Chưa ghi nhận' },
      ]} emptyState={<EmptyState title="Chưa chọn cảm biến cần thu thập" description="Mở lại bản nháp để chọn cảm biến cho nhiệm vụ này." />} />
    </SectionCard>
    <SectionCard title="Đồng bộ lên máy chủ" description="Bộ thu lưu dữ liệu tại chỗ trước khi đồng bộ lên máy chủ.">
      {ground && <p role="status">{syncLabel}</p>}
      {transfer ? <dl><dt>Bản ghi do bộ thu báo cáo (gồm cả lần thử lại)</dt><dd>{transfer.collectedRecords ?? 'Chưa nhận được báo cáo thu thập'}</dd>
        <dt>{ground ? 'Bản ghi nguồn riêng biệt đã được máy chủ xác nhận' : 'Kết quả đo riêng biệt đã đồng bộ lên máy chủ'}</dt><dd>{transfer.syncedRecords}</dd>
        <dt>Lần máy chủ nhận dữ liệu gần nhất</dt><dd>{displayTime(transfer.lastSyncedAt)}</dd></dl> : <p>Chưa có số liệu truyền dữ liệu.</p>}
    </SectionCard>
    <SectionCard title="Kết quả đo đã đồng bộ" description="Hiển thị các kết quả đo đã lưu trên máy chủ.">
      <DataTable caption={`Kết quả đo của nhiệm vụ ${missionLabel}`} rows={operations.readings ?? []} columns={[
        { key: 'measuredAt', header: 'Thời điểm đo', render: displayTime },
        { key: 'sensorNodeId', header: 'Cảm biến', render: id => operations.sensorNodes.find(n => n.id === id)?.deviceCode ?? `#${id}` },
        { key: 'channelCode', header: 'Kênh đo' },
        { key: 'value', header: 'Giá trị', render: (value, row) => [value, row.unit].filter(v => v != null).join(' ') },
        { key: 'isValid', header: 'Chất lượng dữ liệu', render: (valid, row) => valid ? 'Hợp lệ' : row.validationError ? getErrorMessage(row.validationError) : 'Không hợp lệ' },
      ]} emptyState={<EmptyState title="Chưa nhận được kết quả đo cho nhiệm vụ này" />} />
    </SectionCard>
    {!ground && <SectionCard title="Dữ liệu bay đã ghi nhận" description="Các vị trí trước đây do thiết bị gửi về. Mục thiếu dữ liệu được để trống.">
      <DataTable caption="Lịch sử dữ liệu bay của nhiệm vụ" rows={operations.telemetry ?? []} columns={[
        { key: 'recordedAt', header: 'Thời điểm ghi nhận', render: displayTime },
        { key: 'latitude', header: 'Vĩ độ', render: value => value ?? 'Không có dữ liệu' },
        { key: 'longitude', header: 'Kinh độ', render: value => value ?? 'Không có dữ liệu' },
        { key: 'altitudeM', header: 'Độ cao (m)', render: value => value ?? 'Không có dữ liệu' },
        { key: 'batteryPercent', header: 'Pin (%)', render: value => value ?? 'Không có dữ liệu' },
        { key: 'currentWaypointNo', header: 'Điểm bay', render: value => value ?? 'Không có dữ liệu' },
        { key: 'flightStatus', header: 'Trạng thái chuyến bay', render: value => value ?? 'Không có dữ liệu' },
      ]} />
    </SectionCard>}
    <div className="monitor-bottom-grid"><SectionCard title={`Diễn biến nhiệm vụ ${missionLabel}`} description="Sự kiện được sắp theo thứ tự thời gian, hiển thị theo giờ Việt Nam.">
      {data.timeline.length ? <ol className="monitor-timeline" tabIndex={0} aria-label={`Sự kiện trong nhiệm vụ ${missionLabel}`}>{data.timeline.map((event) => <li key={event.id}><span className="monitor-event-dot" data-status={event.status} /><div><strong>{event.title}</strong><p>{event.description}</p>{event.author && <small>Người báo cáo {event.author}</small>}<time dateTime={event.at}>{displayTime(event.at)}</time></div></li>)}</ol> : <EmptyState title="Nhiệm vụ chưa bắt đầu" description={ground ? 'Sự kiện thu thập sẽ hiển thị khi máy chủ ghi nhận.' : 'Sự kiện thu thập và điểm bay sẽ hiển thị khi được ghi nhận.'} />}
    </SectionCard><SectionCard title="Ghi chú vận hành" description="Ghi chú khi lập kế hoạch và các quan sát bổ sung." actions={manage && <button className="app-ui-button" onClick={() => setDialog('note')}>Thêm ghi chú vận hành</button>}>
      <p><strong>Khu vực thực hiện nhiệm vụ</strong> · {mission.zone?.name ?? 'Toàn bộ nông trại'}</p><p><strong>Mục đích nhiệm vụ</strong> · {mission.purpose || 'Chưa ghi nhận'}</p><p className="monitor-note-text">{mission.notes || 'Chưa có ghi chú kế hoạch.'}</p>{data.notes.map((note) => <article className="monitor-note" key={note.id}><p>{note.note}</p><small>{note.actorName} · {displayTime(note.at)}</small><MissionNoteImages missionId={mission.id} noteId={note.id} count={note.imageCount} /></article>)}{!data.notes.length && <p className="mission-muted">Chưa có ghi chú vận hành bổ sung.</p>}
    </SectionCard></div>
    {detail && <ManagementDialog title={`${detail.node?.deviceCode} · Các lượt thu thập`} drawer onClose={() => setDetailId(null)}>{!ground && <p>{detail.point?.name ?? 'Chưa cấu hình điểm thu thập'}</p>}{detail.lastError && <p className="mission-error">{getErrorMessage(detail.lastError.errorMessage)}{detail.errorRecovered ? ' Đã thành công trong lần thử lại sau.' : ''}</p>}{detail.attempts.length ? detail.attempts.map((attempt) => <article className="monitor-attempt" key={attempt.id}><header><strong>Lượt thu thập {attempt.attemptNo}</strong><StatusBadge status={attempt.displayStatus} /></header><dl><dt>Bắt đầu</dt><dd>{displayTime(attempt.startedAt)}</dd><dt>Kết thúc</dt><dd>{displayTime(attempt.finishedAt)}</dd><dt>Số bản ghi thu thập được</dt><dd>{attempt.recordsReceived}</dd><dt>Bộ thu dữ liệu</dt><dd>{operations.gateways.find(({ id }) => id === attempt.gatewayId)?.code ?? 'Không xác định'}</dd></dl>{attempt.errorMessage && <p>{getErrorMessage(attempt.errorMessage)}</p>}</article>) : <EmptyState title="Chưa ghi nhận chi tiết lần thu thập" description="Chưa ghi nhận nguyên nhân lỗi cho mục tiêu này." />}</ManagementDialog>}
    {manage && dialog && <MissionReportDialog mission={mission} statuses={statuses} mode={dialog} onSave={save} onClose={() => setDialog(null)} />}
  </div>
}

export default function MissionDetailPage() {
  const { id } = useParams()
  const { operations, loading, error, reload } = useOperations()
  const { farmWorkspace } = useOutletContext()
  const data = getMissionMonitoring(Number(id), operations, farmWorkspace)
  if (loading || error || !data) return <div className="app-ui app-ui-page">
    <Breadcrumb parents={[{ to: '/app/missions', label: 'Nhiệm vụ thu thập' }]} current={`Chi tiết nhiệm vụ #${id}`} />
    {loading || error ? <ApiState loading={loading} error={error} reload={reload} /> :
      <EmptyState title="Không tìm thấy nhiệm vụ" description="Nhiệm vụ hiện không khả dụng hoặc nằm ngoài phạm vi bạn được truy cập." />}
  </div>
  return <MissionMonitor key={data.mission.id} data={data} />
}

