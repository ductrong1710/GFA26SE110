import { displayStatus } from '../../utils/vietnamese.js'
import { useState } from 'react'
import { Link, useNavigate, useOutletContext, useParams } from 'react-router-dom'
import Breadcrumb from '../../components/Breadcrumb'
import { useOperations } from '../../context/OperationsContext'
import { useAuth } from '../../context/AuthContext'
import { PERMISSIONS } from '../../config/permissions'
import { getMissionMonitoring, allowedMissionStatuses, supportsTelemetry } from '../../services/api/monitoring'
import { displayTime } from '../../utils/display'
import ApiState from '../../components/app/ApiState'
import { isTello } from '../../services/api/telloPlanning'

import { PageHeader, SectionCard, StatusBadge, DataTable, EmptyState, ProgressBar, BatteryIndicator } from '../../components/app/ui'
import MissionMonitoringMap from '../../components/app/MissionMonitoringMap'
import MissionLaunchPanel from '../../components/app/MissionLaunchPanel'
import ManagementDialog from '../../components/app/ManagementDialog'
import EvidenceImages from '../../components/app/EvidenceImages'
import MissionNoteImages from '../../components/app/MissionNoteImages'
import '../../styles/missions.css'
import '../../styles/mission-monitoring.css'

function MissionReportDialog({ mission, statuses, onSave, onClose, mode }) {
  const [note, setNote] = useState('')
  const [status, setStatus] = useState(statuses[0] ?? '')
  const [error, setError] = useState('')
  const [pending, setPending] = useState(false)
  const [images, setImages] = useState([])
  const [readingImages, setReadingImages] = useState(false)
  const [manualCompletion, setManualCompletion] = useState(false)
  const submit = async (event) => { event.preventDefault(); if (pending || readingImages) return; setPending(true); try { await onSave({ note, manualCompletion: mode === 'status' && status === 'COMPLETED' && manualCompletion, images: mode === 'status' ? undefined : images, status: mode === 'status' ? status : undefined }); onClose() } catch (cause) { setError(cause.message) } finally { setPending(false) } }
  return <ManagementDialog title={mode === 'status' ? 'Báo trạng thái nhiệm vụ' : 'Thêm ghi chú vận hành'} onClose={onClose}><form className="monitor-report-form" onSubmit={submit}>
    <p>{mission.code} · Cập nhật nhiệm vụ theo quy trình và quyền của hệ thống.</p>
    {error && <p role="alert" className="mission-error">{error}</p>}
    {mode === 'status' && <><label>Trạng thái báo cáo<select aria-label="Trạng thái báo cáo" value={status} onChange={(event) => setStatus(event.target.value)} required>{statuses.map((value) => <option key={value} value={value}>{displayStatus(value)}</option>)}</select></label><p className="mission-muted">Hệ thống kiểm tra việc chuyển trạng thái và điều kiện hoàn tất.</p></>}
    {mode === 'status' && status === 'COMPLETED' && <label><input type="checkbox" checked={manualCompletion} onChange={event => setManualCompletion(event.target.checked)} />Xác nhận chuyến bay đã kết thúc nhưng chưa có kết quả thu thập</label>}
    {manualCompletion && status === 'COMPLETED' && <p>Mô tả quan sát thực tế bên dưới. Kết quả cảm biến chưa báo cáo vẫn chờ xử lý, không tính là thu thập thành công.</p>}
    <label>Ghi chú vận hành<textarea autoFocus required maxLength={2000} rows={5} value={note} onChange={(event) => setNote(event.target.value)} placeholder={mode === 'status' ? 'Mô tả kết quả quan sát và lý do cập nhật.' : 'Thêm quan sát thực địa hoặc chi tiết bàn giao.'} /></label>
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
  const transfer = operations.results?.dataTransfer ?? mission.dataTransfer
  const detail = rows.find(({ id }) => id === detailId)
  const manage = can(PERMISSIONS.MISSIONS_MANAGE)
  const statuses = allowedMissionStatuses(mission, operations)
  const save = async (change) => { await reportMission({ missionId: mission.id, ...change }, farmWorkspace); setNotice('Đã cập nhật nhiệm vụ.') }
  return <div className="app-ui missions-page mission-monitoring">
    <PageHeader eyebrow={mission.code} title={mission.name} description={`${farm?.name ?? 'Chưa chọn nông trại'} · Theo dõi nhiệm vụ`} breadcrumbs={[{ to: '/app/missions', label: 'Nhiệm vụ thu thập' }]} actions={<>{mission.status === 'PENDING' && can(PERMISSIONS.MISSIONS_CREATE) && <button className="app-ui-button app-ui-button--primary" disabled={resuming} onClick={async () => { setResuming(true); setActionError(''); try { await startMissionPlan(mission); navigate('/app/missions/create') } catch (e) { setActionError(e.message) } finally { setResuming(false) } }}>Tiếp tục bản nháp</button>}</>} />
    <div className="monitor-meta"><StatusBadge status={mission.status} /><div><span>Thời gian bắt đầu</span><strong>{mission.startedAt ? displayTime(mission.startedAt) : 'Chưa bắt đầu'}</strong></div><div><span>Thời gian đã qua</span><strong>{data.elapsed}</strong></div><div><span>Dữ liệu tại thời điểm xem · Giờ Việt Nam</span><strong>{displayTime(telemetry?.recordedAt ?? mission.updatedAt ?? mission.createdAt)}</strong></div></div>
    {actionError && <p role="alert">{actionError}</p>}{notice && <p role="status" className="mission-success">{notice}</p>}
    {mission.status === 'FAILED' && can(PERMISSIONS.INCIDENTS_CREATE) && <p><Link className="app-ui-button" to={`/app/device-incidents/new?missionId=${mission.id}`}>Báo sự cố thiết bị</Link></p>}
    {isTello(uav) && <MissionLaunchPanel key={`${mission.id}:${mission.planRevision}`} missionId={mission.id} planRevision={mission.planRevision} canManage={manage} />}
    {uav && !supportsTelemetry(uav) && <p className="monitor-telemetry-message" role="status">Chưa có dữ liệu vận hành trực tiếp. Có thể cập nhật trạng thái nhiệm vụ thủ công.</p>}
    <div className="monitor-main-grid"><SectionCard title="Bản đồ nhiệm vụ" description="Tuyến dự kiến và vị trí đã ghi nhận. Chưa có dữ liệu hoàn tất từng điểm hành trình." actions={<StatusBadge status={telemetry ? 'INFO' : 'INACTIVE'} label={telemetry ? 'Dữ liệu vận hành đã ghi' : 'Chưa có vị trí hiện tại'} />}>
      <MissionMonitoringMap data={data} />
      <div className="monitor-waypoint-summary"><strong>{currentWaypoint ? `Điểm hành trình hiện tại: ${currentWaypoint.sequenceNo} trên ${progress.totalWaypoints}` : 'Điểm hành trình hiện tại: chưa báo cáo'}</strong><span>Chưa có kết quả hoàn tất từng điểm hành trình.</span></div>
      <ol className="monitor-waypoints" aria-label="Trạng thái điểm hành trình">{waypoints.map((waypoint) => <li key={waypoint.id} data-state={waypoint.id === currentWaypoint?.id ? 'current' : waypoint.status}><span>{waypoint.sequenceNo}</span><small>{waypoint.id === currentWaypoint?.id ? 'Hiện tại' : waypoint.status.toLowerCase()}</small></li>)}</ol>
    </SectionCard><SectionCard title="Trạng thái nhiệm vụ" className="monitor-status-panel">
      <dl className="monitor-equipment"><div><dt>UAV</dt><dd>{uav?.code ?? 'Chưa phân công'}<small>{uav?.name}</small></dd></div><div><dt>Bộ thu dữ liệu</dt><dd>{gateway?.code ?? 'Chưa phân công'}<small>{gateway?.name}</small></dd></div><div><dt>{mission.completedAt ? 'Pin khi kết thúc nhiệm vụ' : 'Pin thiết bị bay'}</dt><dd><BatteryIndicator value={data.battery} /></dd></div></dl>
      <p className="mission-muted">{progress.totalWaypoints} điểm hành trình dự kiến · Chưa có tiến độ hoàn tất</p>
      <ProgressBar label={`Cảm biến mục tiêu ${progress.collectedTargets}/${progress.totalTargets}`} value={progress.collectedTargets} max={progress.totalTargets} />
      <ProgressBar label="Tỷ lệ thu thập thành công" value={data.successRate} tone="info" />
      <p className="mission-muted">Lượt thành công / lượt đã hoàn tất. Tính cả thử lại; không tính lượt đang chờ.</p>
      <p className="mission-muted">{telemetry ? `Dữ liệu bay ghi nhận lúc ${displayTime(telemetry.recordedAt)}. Dữ liệu đã ghi chưa xác nhận vị trí hiện tại của máy bay hoặc kết nối GPS.` : 'Chưa có dữ liệu bay được ghi nhận.'}</p>
      {mission.failureReason && <p className="mission-error">{mission.failureReason}</p>}
      {manage && <div className="monitor-operator-actions">{statuses.length > 0 && <button className="app-ui-button" onClick={() => setDialog('status')}>Cập nhật trạng thái nhiệm vụ</button>}<small>Chỉ ghi nhận quan sát, không gửi lệnh bay.</small></div>}
    </SectionCard></div>
    <SectionCard title="Tiến độ thu thập" description={`${rows.reduce((sum, row) => sum + row.records, 0)} bản ghi đã thu thập · Thu thập chưa đồng nghĩa đã đồng bộ lên hệ thống.`}>
      <DataTable caption="Tiến độ thu thập" rows={rows} columns={[
        { key: 'node', header: 'Cảm biến', render: (node) => <div><strong>{node?.deviceCode ?? 'Cảm biến chưa xác định'}</strong><small className="monitor-cell-subtitle">{node?.name}</small></div> },
        { key: 'point', header: 'Điểm thu thập', render: (point) => point?.name ?? 'Chưa cấu hình' },
        { key: 'attempts', header: 'Số lần thử', render: (attempts, row) => attempts.length ? <button className="monitor-link" aria-label={`Xem các lần thử của ${row.node?.deviceCode}`} onClick={() => setDetailId(row.id)}>{attempts.length} · Xem chi tiết</button> : '0' },
        { key: 'records', header: 'Bản ghi' }, { key: 'status', header: 'Trạng thái', render: (value) => <StatusBadge status={value} /> },
        { key: 'lastError', header: 'Lỗi gần nhất', render: (error, row) => error ? <div><span>{error.errorCode}</span>{row.errorRecovered && <small className="monitor-cell-subtitle">Đã khôi phục khi thử lại</small>}<button className="monitor-link monitor-cell-subtitle" onClick={() => setDetailId(row.id)}>Xem nguyên nhân lỗi</button></div> : row.status === 'FAILED' ? <button className="monitor-link" onClick={() => setDetailId(row.id)}>Xem nguyên nhân lỗi</button> : 'Chưa ghi nhận' },
      ]} emptyState={<EmptyState title="Chưa có cảm biến mục tiêu" description="Tiếp tục bản nháp để chọn cảm biến cho nhiệm vụ." />} />
    </SectionCard>
    <SectionCard title="Đồng bộ với máy chủ" description="Bộ thu ghi nhận số đo tại chỗ trước khi đồng bộ về máy chủ.">
      {transfer ? <dl><dt>Số bản ghi bộ thu báo đã thu thập (kể cả lần thử lại)</dt><dd>{transfer.collectedRecords ?? 'Chưa nhận được báo cáo thu thập'}</dd>
        <dt>Số đo riêng biệt đã đồng bộ về máy chủ</dt><dd>{transfer.syncedRecords}</dd>
        <dt>Máy chủ nhận gần nhất</dt><dd>{displayTime(transfer.lastSyncedAt)}</dd></dl> : <p>Chưa có số liệu truyền dữ liệu.</p>}
    </SectionCard>
    <SectionCard title="Số đo đã đồng bộ" description="Bảng hiển thị số đo cảm biến đã được lưu trên máy chủ.">
      <DataTable caption="Số đo cảm biến của nhiệm vụ" rows={operations.readings ?? []} columns={[
        { key: 'measuredAt', header: 'Thời điểm đo', render: displayTime },
        { key: 'sensorNodeId', header: 'Cảm biến', render: id => operations.sensorNodes.find(n => n.id === id)?.deviceCode ?? `#${id}` },
        { key: 'channelCode', header: 'Kênh đo' },
        { key: 'value', header: 'Giá trị', render: (value, row) => [value, row.unit].filter(v => v != null).join(' ') },
        { key: 'isValid', header: 'Chất lượng', render: (valid, row) => valid ? row.qualityStatus ?? 'Hợp lệ' : row.validationError ?? 'Không hợp lệ' },
      ]} emptyState={<EmptyState title="Chưa nhận số đo cảm biến của nhiệm vụ này" />} />
    </SectionCard>
    <SectionCard title="Dữ liệu vận hành đã ghi" description="Vị trí lịch sử do thiết bị báo cáo. Không suy diễn giá trị thiếu.">
      <DataTable caption="Lịch sử dữ liệu vận hành nhiệm vụ" rows={operations.telemetry ?? []} columns={[
        { key: 'recordedAt', header: 'Thời điểm ghi nhận', render: displayTime },
        { key: 'latitude', header: 'Vĩ độ', render: value => value ?? 'Chưa khả dụng' },
        { key: 'longitude', header: 'Kinh độ', render: value => value ?? 'Chưa khả dụng' },
        { key: 'altitudeM', header: 'Độ cao (m)', render: value => value ?? 'Chưa khả dụng' },
        { key: 'batteryPercent', header: 'Pin (%)', render: value => value ?? 'Chưa khả dụng' },
        { key: 'currentWaypointNo', header: 'Điểm thu thập', render: value => value ?? 'Chưa khả dụng' },
        { key: 'flightStatus', header: 'Trạng thái bay', render: value => value ?? 'Chưa khả dụng' },
      ]} />
    </SectionCard>
    <div className="monitor-bottom-grid"><SectionCard title="Lịch sử nhiệm vụ" description="Sự kiện theo thứ tự thời gian, dùng giờ Việt Nam.">
      {data.timeline.length ? <ol className="monitor-timeline" tabIndex={0} aria-label="Sự kiện nhiệm vụ">{data.timeline.map((event) => <li key={event.id}><span className="monitor-event-dot" data-status={event.status} /><div><strong>{event.title}</strong><p>{event.description}</p>{event.author && <small>Người báo cáo {event.author}</small>}<time dateTime={event.at}>{displayTime(event.at)}</time></div></li>)}</ol> : <EmptyState title="Nhiệm vụ chưa bắt đầu" description="Sự kiện thu thập và hành trình sẽ hiển thị khi được ghi nhận." />}
    </SectionCard><SectionCard title="Ghi chú vận hành" description="Ghi chú kế hoạch ban đầu và quan sát bổ sung của người vận hành." actions={manage && <button className="app-ui-button" onClick={() => setDialog('note')}>Thêm ghi chú vận hành</button>}>
      <p><strong>Khu vực nhiệm vụ</strong> · {mission.zone?.name ?? 'Toàn nông trại'}</p><p><strong>Mục đích nhiệm vụ</strong> · {mission.purpose || 'Chưa ghi nhận'}</p><p className="monitor-note-text">{mission.notes || 'Chưa có ghi chú kế hoạch.'}</p>{data.notes.map((note) => <article className="monitor-note" key={note.id}><p>{note.note}</p><small>{note.actorName} · {displayTime(note.at)}</small><MissionNoteImages missionId={mission.id} noteId={note.id} count={note.imageCount} /></article>)}{!data.notes.length && <p className="mission-muted">Chưa có ghi chú vận hành bổ sung.</p>}
    </SectionCard></div>
    {detail && <ManagementDialog title={`${detail.node?.deviceCode} · Các lần thu thập`} drawer onClose={() => setDetailId(null)}><p>{detail.point?.name ?? 'Chưa cấu hình điểm thu thập'}</p>{detail.lastError && <p className="mission-error">{detail.lastError.errorCode}: {detail.lastError.errorMessage}{detail.errorRecovered ? ' Đã khôi phục trong lần thử sau.' : ''}</p>}{detail.attempts.length ? detail.attempts.map((attempt) => <article className="monitor-attempt" key={attempt.id}><header><strong>Lần thử {attempt.attemptNo}</strong><StatusBadge status={attempt.displayStatus} /></header><dl><dt>Đã bắt đầu</dt><dd>{displayTime(attempt.startedAt)}</dd><dt>Đã kết thúc</dt><dd>{displayTime(attempt.finishedAt)}</dd><dt>Số bản ghi thu thập</dt><dd>{attempt.recordsReceived}</dd><dt>Bộ thu dữ liệu</dt><dd>{operations.gateways.find(({ id }) => id === attempt.gatewayId)?.code ?? 'Chưa xác định'}</dd></dl>{attempt.errorMessage && <p>{attempt.errorCode} · {attempt.errorMessage}</p>}</article>) : <EmptyState title="Chưa có chi tiết lần thử" description="Chưa ghi nguyên nhân lỗi cho cảm biến này." />}</ManagementDialog>}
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
      <EmptyState title="Không tìm thấy nhiệm vụ" description="Nhiệm vụ không khả dụng hoặc ngoài quyền truy cập." />}
  </div>
  return <MissionMonitor key={data.mission.id} data={data} />
}

