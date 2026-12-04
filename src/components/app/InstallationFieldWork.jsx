import { useEffect, useMemo, useRef, useState } from 'react'
import { Link } from 'react-router-dom'
import { api } from '../../services/api'
import { useApiQuery } from '../../services/api/useApiQuery'
import { displayVietnameseTime as time, parseVietnamDateTime, vietnamDateTimeInput } from '../../utils/display'
import { actualDuration, appointmentCountdown, arrivalTiming, departureTone } from '../../utils/siteVisitTime'
import ApiState from './ApiState'
import EvidenceImages from './EvidenceImages'
import { VerificationEditor, VerificationTable } from './SurveyVerification'
import JobAssignmentForm, { InstallationTripTimes } from './JobAssignmentForm'
import ManagementDialog from './ManagementDialog'
import InstallationBoundaryEditor, { InstallationBoundarySummary } from './InstallationBoundaries'
import SensorLocationMap from './SensorLocationMap'
import SiteVisitRouteMap, { routeDistance } from './SiteVisitRouteMap'
import { DataTable, SectionCard, StatusBadge } from './ui'
import { isPointInsidePolygon } from '../../utils/geo'

const actions = {
  depart: 'Bắt đầu di chuyển', arrive: 'Xác nhận đến nơi', 'start-installation': 'Bắt đầu lắp đặt',
  'start-return': 'Bắt đầu quay về', 'finish-return': 'Xác nhận đã về trụ sở',
}
const reportStatus = { PENDING: 'Chờ Admin xử lý', APPROVED: 'Đã xác nhận', RETURNED: 'Cần chỉnh sửa' }
const button = 'app-ui-button'
const primary = button + ' app-ui-button--primary'

export default function InstallationFieldWork({ job, onChanged }) {
  const path = '/api/installation-jobs/' + job.id + '/field-work'
  const query = useApiQuery(path, signal => api.request(path, { signal }), true, 8000)
  const [dialog, setDialog] = useState(null)
  const [pending, setPending] = useState(false)
  const [error, setError] = useState('')
  const [reportId, setReportId] = useState(null)
  const boundaryWorkspace = useRef({})
  const report = useApiQuery(path + '/reports/' + reportId, signal => api.request(path + '/reports/' + reportId, { signal }), reportId != null)
  const view = query.data
  const trip = view?.trips.at(-1)

  function open(type, data) {
    setError('')
    setDialog({ type, data, revision: view.revision })
  }

  async function change(pathname, data = {}, method = 'POST') {
    if (pending) return
    setPending(true)
    setError('')
    try {
      await api.request(path + pathname, {
        method, retry: false, body: { ...data, expectedRevision: dialog?.revision ?? view.revision },
      })
      if (dialog?.type === 'boundary') boundaryWorkspace.current = { modes: boundaryWorkspace.current.modes }
      setDialog(null)
      query.reload()
      onChanged()
    } catch (err) { setError(err.message) }
    finally { setPending(false) }
  }

  if (!view) return <ApiState vietnamese {...query} />
  const reportable = trip.installationStartedAt && (!trip.installationCompletedAt || view.status === 'REWORK')
  const missingVerification = view.verification?.checks.some(item => item.required && !view.verification.results.some(result => result.id === item.id))
  const installing = reportable && !trip.installationCompletedAt
  const edit = view.canWork && installing
  const outsideDevices = view.devices.filter(device => device.latitude != null && device.longitude != null &&
    view.zones.some(zone => zone.id === device.zoneId && zone.boundary && !isPointInsidePolygon(device, zone.boundary)))
  const next = !trip.departedAt ? (view.status === 'READY_TO_TRAVEL' ? 'depart' : null)
    : !trip.arrivedAt ? 'arrive' : !trip.installationStartedAt ? 'start-installation'
      : !trip.installationCompletedAt ? null : !trip.returnStartedAt ? 'start-return'
        : !trip.returnedAt ? 'finish-return' : null
  const waiting = view.faults.filter(fault => !fault.replacementSerial && fault.requested && !fault.reserved)
  const latest = view.reports[0]
  const spares = view.devices.filter(device => device.lineId == null)

  return <>
    <ApiState vietnamese {...query} />
    <SectionCard title="Chuyến công tác" actions={view.canWork && next && (
      <button type="button" className={primary} onClick={() => open(next)}>{actions[next]}</button>
    )}>
      <TripProgress trip={trip} serverTime={view.serverTime} />
      {view.trips.length > 1 && <details><summary>Lịch sử chuyến công tác</summary>
        {view.trips.slice(0, -1).map(previous => <TripProgress key={previous.id} trip={previous} serverTime={view.serverTime} archived />)}
      </details>}
    </SectionCard>

    {view.requiresActualBoundary && view.canWork && reportable && <SectionCard title="Thiết lập ranh giới thực tế"
      actions={<button className={primary} type="button" onClick={() => open('boundary')}>Chỉnh sửa ranh giới thực tế</button>}>
      <InstallationBoundarySummary survey={view.surveyGeometry} geometry={view.actualGeometry} devices={view.devices} />
      {outsideDevices.length > 0 && <p role="alert">Cần kiểm tra lại vị trí các serial ngoài Zone: {outsideDevices.map(device => device.serial).join(', ')}.</p>}
    </SectionCard>}

    {view.verification && <SectionCard title="Xác minh thông tin khảo sát">
      <VerificationTable verification={view.verification} edit={view.canWork && reportable
        ? (row, result) => open('verification', { row, result }) : undefined} />
    </SectionCard>}

    {trip.arrivedAt && <SectionCard title="Thiết bị theo Zone" actions={view.canWork && reportable &&
      <button className={primary} type="button" disabled={view.canComplete && missingVerification} onClick={() => open('report')}>Lập báo cáo lắp đặt</button>}>
      {view.canWork && reportable && view.canComplete && missingVerification && <p role="status">Hoàn tất các mục xác minh bắt buộc trước khi gửi báo cáo hoàn chỉnh.</p>}
      <DeviceGroups {...view} onSetup={edit || view.remoteSetupSerialIds != null ? device => open('setup', device) : undefined}
        onFault={edit ? device => open('fault', device) : undefined} />
    </SectionCard>}

    <SectionCard title="Thiết bị dự phòng, thiết bị lỗi và cấp bổ sung">
      <h3>Thiết bị dự phòng còn lại</h3>
      {spares.length ? <DataTable vietnamese rows={spares.map(x => ({ ...x, id: x.serialId }))} columns={[
        { key: 'name', header: 'Thiết bị' }, { key: 'sku', header: 'SKU' }, { key: 'serial', header: 'Serial' },
        { key: 'receipt', header: 'Hoàn kho', render: (_, row) => view.canReview && view.trips.some(x => x.returnedAt) &&
          <button className={button} type="button" onClick={() => open('receive', row)}>Xác nhận đã nhận lại</button> },
      ]} /> : <p>Không còn thiết bị dự phòng đã xuất.</p>}
      <FaultList faults={view.faults} onReceive={view.canReview && view.trips.some(x => x.returnedAt) ? row => open('receive', row) : null} />
      {view.status === 'WAITING_SUPPLEMENT' && <p role="status">{waiting.length
        ? 'Còn ' + waiting.length + ' thiết bị chưa giữ được. Kho sẽ ưu tiên cấp theo thời điểm xác nhận.'
        : 'Đã giữ đủ thiết bị bổ sung hoặc chuyến sau chỉ cần hoàn tất kiểm tra.'}</p>}
      {view.canReview && view.status === 'WAITING_SUPPLEMENT' && trip.returnedAt && !waiting.length &&
        <details><summary>Lập lịch chuyến lắp đặt bổ sung</summary>
          <JobAssignmentForm key={view.revision} job={{ ...job, revision: view.revision }} requiresAcceptance vietnamese supplement
            requestedInstallationAt={latest?.proposedReturnVisitAt} onSaved={() => { query.reload(); onChanged() }} />
        </details>}
    </SectionCard>

    <SectionCard title="Báo cáo theo chuyến">
      {view.reports.length ? <DataTable vietnamese rows={view.reports} columns={[
        { key: 'revision', header: 'Phiên bản' },
        { key: 'tripId', header: 'Chuyến', render: id => view.trips.find(item => item.id === id)?.number },
        { key: 'complete', header: 'Kết quả', render: complete => complete ? 'Hoàn thành' : 'Chưa hoàn thành' },
        { key: 'createdAt', header: 'Thời điểm gửi', render: time },
        { key: 'status', header: 'Trạng thái', render: (status, row) => <>{reportStatus[status]}{row.reviewNote && <p>{row.reviewNote}</p>}</> },
        { key: 'details', header: 'Thao tác', render: (_, row) =>
          view.canReview ? <Link className={button} to={'/app/installation-reports/' + job.id + '/' + row.id}>Xem báo cáo</Link>
            : <button className={button} type="button" onClick={() => setReportId(row.id)}>Xem báo cáo</button> },
      ]} /> : <p>Chưa có báo cáo đã gửi.</p>}
    </SectionCard>

    {reportId != null && !dialog && <ManagementDialog title="Báo cáo lắp đặt" onClose={() => setReportId(null)} closeLabel="Đóng">
      <ApiState vietnamese {...report} />
      {report.data && <FieldReportContent data={report.data} serverTime={view.serverTime} />}
    </ManagementDialog>}

    {dialog?.type === 'boundary' && <ManagementDialog title="Thiết lập ranh giới thực tế" closeLabel="Đóng"
      onClose={() => setDialog(null)} closeDisabled={pending}>
      <InstallationBoundaryEditor workspace={boundaryWorkspace} {...{ view, pending, error }} onSave={geometry => change('/reports/draft', {
        complete: false, ...view.draft, geometry,
      }, 'PUT')} />
    </ManagementDialog>}
    {dialog?.type === 'verification' && <ManagementDialog title="Xác minh thông tin khảo sát" closeLabel="Đóng"
      onClose={() => setDialog(null)} closeDisabled={pending}>
      <VerificationEditor {...dialog.data} {...{ pending, error }} save={result => change('/reports/draft', {
        complete: false, ...view.draft, verification: [result],
      }, 'PUT')} />
    </ManagementDialog>}
    {dialog && !['boundary', 'verification'].includes(dialog.type) && <FieldDialog key={dialog.type + ':' + (dialog.data?.serialId ?? '')} {...{ dialog, view, pending, error, change }}
      close={() => setDialog(null)} />}
  </>
}

export function FieldReportContent({ data, serverTime }) {
  return <>
    <p>{data.report.complete ? 'Lắp đặt hoàn thành' : 'Lắp đặt chưa hoàn thành'} · {reportStatus[data.report.status]}</p>
    <p>{data.report.notes}</p>
    {data.report.reason && <p>Nguyên nhân: {data.report.reason}</p>}
    {data.report.reviewNote && <p>Ghi chú xử lý: {data.report.reviewNote}</p>}
    {data.report.proposedReturnVisitAt && <p>Lịch quay lại dự kiến {time(data.report.proposedReturnVisitAt)}</p>}
    <TripProgress trip={data.trip} serverTime={serverTime} archived />
    {data.surveyGeometry && <InstallationBoundarySummary survey={data.surveyGeometry} geometry={data.actualGeometry} devices={data.devices} />}
    {data.verification && <><h3>Xác minh thông tin khảo sát</h3><VerificationTable verification={data.verification} /></>}
    <DeviceGroups {...data} />
    <h3>Dự phòng chưa sử dụng khi lập báo cáo</h3>
    <SpareSummary devices={data.devices} />
    <FaultList faults={data.faults} />
    <h3>Ảnh đến trang trại</h3><EvidenceImages vietnamese images={data.arrivalImages} />
    <h3>Ảnh lắp đặt</h3><EvidenceImages vietnamese images={data.images} />
  </>
}

function useServerTime(serverTime, active) {
  const [now, setNow] = useState(() => Date.parse(serverTime))
  useEffect(() => {
    const origin = performance.now()
    const server = Date.parse(serverTime)
    const update = () => setNow(server + (active ? performance.now() - origin : 0))
    update()
    if (!active) return undefined
    const timer = window.setInterval(update, 1000)
    window.addEventListener('focus', update)
    document.addEventListener('visibilitychange', update)
    return () => {
      window.clearInterval(timer)
      window.removeEventListener('focus', update)
      document.removeEventListener('visibilitychange', update)
    }
  }, [serverTime, active])
  return now
}

function TripProgress({ trip, serverTime, archived = false }) {
  const plan = trip.plan
  const now = useServerTime(serverTime, !archived && !trip.returnedAt)
  const appointment = Date.parse(plan.appointmentAt)
  const countdown = appointmentCountdown(appointment, now)
  const tone = departureTone(appointment, now, plan.outboundSeconds, trip.departedAt ? 'TRAVELING' : 'WAITING_DEPARTURE')
  const routeKey = JSON.stringify([plan.outboundGeometry, plan.returnGeometry])
  const routes = useMemo(() => JSON.parse(routeKey), [routeKey])
  const timing = [
    ['Di chuyển chiều đi', trip.departedAt, trip.arrivedAt],
    ['Lắp đặt', trip.installationStartedAt, trip.installationCompletedAt],
    ['Quay về', trip.returnStartedAt, trip.returnedAt],
  ]
  return <div className="site-work-progress">
    <h3>Chuyến {trip.number} · Lịch hẹn {time(plan.appointmentAt)}</h3>
    {!archived && !trip.arrivedAt && <p role="status" className={tone === 'normal' ? undefined : 'site-work-progress__warning' + (tone === 'late' ? ' is-late' : '')}>
      {countdown.state === 'overdue' ? 'Quá giờ hẹn ' : tone === 'warning' ? 'Đến thời điểm cần xuất phát · Còn ' : 'Đến lịch hẹn '}
      {countdown.text}
    </p>}
    {!archived && trip.departedAt && !trip.returnedAt && now > Date.parse(plan.expectedReturnAt) &&
      <p role="status" className="site-work-progress__warning is-late">Đã quá thời gian về trụ sở dự kiến.</p>}
    <details><summary>Kế hoạch và tuyến đường</summary>
      <InstallationTripTimes trip={plan} />
      <p>Lắp đặt dự kiến {plan.installationMinutes} phút · Chiều đi {routeDistance(plan.outboundMeters)} · Chiều về {routeDistance(plan.returnMeters)}</p>
      {routes.map((geometry, i) => geometry?.length >= 2 && <details key={i}><summary>{i === 0 ? 'Tuyến đi' : 'Tuyến về'}</summary>
        <TripRoute geometry={geometry} meters={i === 0 ? plan.outboundMeters : plan.returnMeters}
          seconds={i === 0 ? plan.outboundSeconds : plan.returnSeconds} />
      </details>)}
      {!routes.some(geometry => geometry?.length >= 2) && <p>Kế hoạch đã lưu chưa có hình học tuyến đường.</p>}
    </details>
    {timing.filter(([, start]) => start).map(([label, start, end]) =>
      <p key={label}><strong>{label}</strong> · {time(start)}{end && ' → ' + time(end)} · {actualDuration(Date.parse(start), end ? Date.parse(end) : now)}</p>)}
    {trip.arrivedAt && <p>{arrivalTiming(Date.parse(trip.arrivedAt), appointment)}</p>}
    {trip.returnedAt && <p>{arrivalTiming(Date.parse(trip.returnedAt), Date.parse(plan.expectedReturnAt)).replace(/^Đến/, 'Về trụ sở')}</p>}
  </div>
}

function TripRoute({ geometry, meters, seconds }) {
  const start = geometry[0]
  const end = geometry.at(-1)
  return <SiteVisitRouteMap readOnly origin={{ latitude: start[1], longitude: start[0] }}
    destination={{ latitude: end[1], longitude: end[0] }} route={{ systemRoute: { geometry, distanceMeters: meters, durationSeconds: seconds } }} />
}

function DeviceGroups({ zones, requirements, devices, farmBoundary, onSetup, onFault, remoteSetupSerialIds, requiresActualBoundary }) {
  return zones.map(zone => {
    const lines = requirements.filter(line => line.zoneId === zone.id)
    const rows = devices.filter(device => device.zoneId === zone.id)
    const expected = lines.reduce((total, line) => total + line.quantity, 0)
    const passed = rows.filter(row => row.passed).length
    return <SectionCard key={zone.id} title={zone.name}>
      <p>{zone.crop || 'Chưa ghi nhận cây trồng'} · Đã lắp và kiểm tra đạt {passed}/{expected}</p>
      <ul>{lines.map(line => <li key={line.lineId}>{line.quantity} × {line.name} · {line.sku}</li>)}</ul>
      {!zone.boundary && <p role="status">{requiresActualBoundary ? 'Cần lưu và xác nhận ranh giới thực tế của Zone.' : 'Chưa có ranh giới Zone.'}</p>}
      <DataTable vietnamese rows={rows.map(row => ({ ...row, id: row.serialId }))} columns={[
        { key: 'name', header: 'Thiết bị' }, { key: 'sku', header: 'SKU' }, { key: 'serial', header: 'Serial' },
        { key: 'hardwareCode', header: 'Mã IoT', render: value => value ?? 'Chưa cấu hình' },
        { key: 'passed', header: 'Kiểm tra', render: (value, row) => row.latitude != null && row.longitude != null &&
          zone.boundary && !isPointInsidePolygon(row, zone.boundary) ? <strong>Vị trí nằm ngoài Zone</strong> : <StatusBadge status={value ? 'APPROVED' : 'PENDING'}
          label={value ? 'Đã kiểm tra đạt' : row.hardwareCode ? 'Chờ dữ liệu hoặc chưa kiểm tra đạt' : 'Chưa lắp đặt'} /> },
        { key: 'details', header: 'Chi tiết', render: (_, row) => <details><summary>Xem vị trí và dữ liệu</summary>
          {row.latitude != null && <SensorLocationMap vietnamese disabled latitude={row.latitude} longitude={row.longitude}
            zone={zone} farm={{ boundary: farmBoundary }} />}
          {row.readings.map(reading => <p key={reading.channelCode}>{reading.name} · {reading.channelCode} · {reading.value ?? 'Chờ dữ liệu'}
            {reading.value != null && ' ' + (reading.unit ?? '') + ' · ' + time(reading.measuredAt)}</p>)}
          {row.notes && <p>{row.notes}</p>}
        </details> },
        ...(onSetup ? [{ key: 'actions', header: 'Thao tác', render: (_, row) => <div className="app-ui-actions">
          {(onFault || remoteSetupSerialIds?.includes(row.serialId)) &&
            <button className={button} type="button" disabled={!zone.boundary} onClick={() => onSetup(row)}>Cấu hình</button>}
          {onFault && <button className={button} type="button" onClick={() => onFault(row)}>Báo lỗi</button>}
        </div> }] : []),
      ]} />
    </SectionCard>
  })
}

function FaultList({ faults, onReceive }) {
  if (!faults.length) return <p>Chưa có thiết bị báo lỗi.</p>
  return <ul>{faults.map(fault => <li key={fault.serialId}>
    <strong>{fault.serial} · {fault.sku}</strong> · {fault.reason} · {time(fault.createdAt)}
    {fault.replacementSerial ? <p>Serial thay thế {fault.replacementSerial}</p>
      : <p>{fault.reserved ? 'Đã giữ một thiết bị bổ sung' : fault.requested ? 'Đang chờ giữ thiết bị bổ sung' : 'Cần cấp bổ sung'}</p>}
    {!!fault.images?.length && <EvidenceImages vietnamese images={fault.images} />}
    {onReceive && fault.needsReceipt && <button className={button} type="button" onClick={() => onReceive(fault)}>Xác nhận đã nhận thiết bị lỗi</button>}
  </li>)}</ul>
}

function SpareSummary({ devices }) {
  const spares = devices.filter(device => device.lineId == null)
  return spares.length ? <ul>{spares.map(device => <li key={device.serialId}>
    {device.name} · {device.sku} · {device.serial}
  </li>)}</ul> : <p>Không có thiết bị dự phòng còn dư.</p>
}

function FieldDialog({ dialog, view, change, close, pending, error }) {
  const { type, data } = dialog
  const draft = type === 'report' ? view.draft : null
  const [images, setImages] = useState(draft?.images ?? [])
  const [readingImages, setReadingImages] = useState(false)
  const [reason, setReason] = useState(draft?.reason ?? '')
  const [notes, setNotes] = useState(draft?.notes ?? data?.notes ?? '')
  const [date, setDate] = useState(vietnamDateTimeInput(draft?.proposedReturnVisitAt))
  const [preview, setPreview] = useState(false)
  const [replacement, setReplacement] = useState('')
  const [point, setPoint] = useState({ latitude: data?.latitude ?? '', longitude: data?.longitude ?? '' })
  const [proposedPointKey, setProposedPointKey] = useState(data?.proposedPointKey ?? '')
  const plannedPoints = (view.surveyGeometry?.proposedDevicePoints ?? []).filter(item => item.proposalLineId === data?.lineId &&
    item.zoneId === data?.zoneId && !view.devices.some(device => device.serialId !== data?.serialId && device.proposedPointKey === item.key))
  const planned = plannedPoints.find(item => item.key === proposedPointKey)
  const [rawGps, setRawGps] = useState(data?.rawGpsLatitude == null ? null :
    { latitude: data.rawGpsLatitude, longitude: data.rawGpsLongitude })
  const [positionReason, setPositionReason] = useState(data?.positionAdjustmentReason ?? '')
  const [gpsError, setGpsError] = useState('')
  const [hardware, setHardware] = useState(data?.hardwareCode ?? '')
  const [functional, setFunctional] = useState(false)
  const [kind, setKind] = useState(data?.measurements?.length ? 'sensor' : '')
  const [channels, setChannels] = useState(() => Object.fromEntries((data?.readings ?? []).map(x => [x.measurementCode, x.channelCode])))
  const zone = view.zones.find(item => item.id === data?.zoneId)
  const hasPoint = point.latitude !== '' && point.longitude !== '' && Number.isFinite(Number(point.latitude)) && Number.isFinite(Number(point.longitude))
  const outside = hasPoint && zone?.boundary && !isPointInsidePolygon({ latitude: Number(point.latitude), longitude: Number(point.longitude) }, zone.boundary)
  const rawOutside = rawGps && zone?.boundary && !isPointInsidePolygon(rawGps, zone.boundary)
  const differs = reference => reference && (
    Number(reference.latitude).toFixed(7) !== Number(point.latitude).toFixed(7) ||
    Number(reference.longitude).toFixed(7) !== Number(point.longitude).toFixed(7))
  const positionAdjusted = hasPoint && (differs(rawGps) || differs(planned))
  function captureGps() {
    setGpsError('')
    if (!navigator.geolocation) { setGpsError('Trình duyệt không cung cấp vị trí GPS.'); return }
    navigator.geolocation.getCurrentPosition(({ coords }) => {
      const raw = { latitude: coords.latitude, longitude: coords.longitude }
      setRawGps(raw)
      if (zone?.boundary && isPointInsidePolygon(raw, zone.boundary)) setPoint(raw)
    }, () => setGpsError('Không thể lấy GPS. Hãy kiểm tra quyền vị trí rồi thử lại.'), { enableHighAccuracy: true, timeout: 10000 })
  }
  const readySetup = kind && hardware.trim() && hasPoint && zone?.boundary && !outside && (!positionAdjusted || positionReason.trim()) &&
    (data?.measurements ?? []).every(code => channels[code]?.trim())
  const title = actions[type] ?? ({
    setup: 'Cấu hình thiết bị', report: 'Báo cáo lắp đặt', fault: 'Báo lỗi và thay thế thiết bị',
    receive: 'Xác nhận nhận lại thiết bị',
  })[type]
  const reportBody = () => ({ complete: view.canComplete, notes, reason, images,
    proposedReturnVisitAt: date && Number.isFinite(+parseVietnamDateTime(date)) ? parseVietnamDateTime(date).toISOString() : null })
  const submit = event => {
    event.preventDefault()
    if (type === 'setup') return change('/devices/' + data.serialId, {
      kind, hardwareCode: hardware, latitude: Number(point.latitude), longitude: Number(point.longitude), notes, functionalCheck: functional,
      channels: data.measurements.map(code => ({ measurementCode: code, channelCode: channels[code] })),
      rawGpsLatitude: rawGps?.latitude, rawGpsLongitude: rawGps?.longitude, positionAdjustmentReason: positionReason, proposedPointKey: proposedPointKey || undefined,
    }, 'PUT')
    if (type === 'fault') return change('/devices/' + data.serialId + '/faults', { reason, images, replacementSerialId: replacement ? Number(replacement) : null })
    if (type === 'receive') return change('/devices/' + data.serialId + '/receive')
    if (type === 'report') return change('/reports', reportBody())
    return change('/trip/' + type, { images: type === 'arrive' ? images : undefined })
  }
  return <ManagementDialog title={title} onClose={close} closeLabel="Đóng" closeDisabled={pending}>
    <form className="management-form" onSubmit={submit}>
      {data?.serial && <p>{data.name} · {data.sku} · Serial {data.serial}{zone && ' · ' + zone.name}</p>}
      {type === 'setup' && <>
        {!data.measurements.length && <label>Loại phần cứng<select required value={kind} onChange={e => setKind(e.target.value)}>
          <option value="">Chọn loại phần cứng đã đăng ký</option><option value="gateway">Gateway</option><option value="uav">UAV</option>
        </select></label>}
        <label>Mã nhận diện IoT<input required maxLength={100} value={hardware} onChange={e => setHardware(e.target.value)} /></label>
        {data.measurements.map(code => <label key={code}>Mã kênh · {code}<input required maxLength={100} value={channels[code] ?? ''}
          onChange={e => setChannels(old => ({ ...old, [code]: e.target.value }))} /></label>)}
        {plannedPoints.length > 0 && <label>Điểm AE đề xuất<select value={proposedPointKey}
          onChange={event => setProposedPointKey(event.target.value)} disabled={Boolean(data?.proposedPointKey)}>
          <option value="">Chọn điểm đối chiếu</option>
          {plannedPoints.map((item, index) => <option key={item.key} value={item.key}>
            {item.sku} · Điểm {index + 1} · {item.latitude.toFixed(6)}, {item.longitude.toFixed(6)}
          </option>)}
        </select></label>}
        {planned && <button type="button" className={button} onClick={() =>
          setPoint({ latitude: planned.latitude, longitude: planned.longitude })}>Dùng tọa độ đề xuất</button>}
        <div className="app-ui-grid">
          <label>Vĩ độ<input required type="number" step="any" min="-90" max="90" value={point.latitude}
            onChange={e => setPoint(old => ({ ...old, latitude: e.target.value }))} /></label>
          <label>Kinh độ<input required type="number" step="any" min="-180" max="180" value={point.longitude}
            onChange={e => setPoint(old => ({ ...old, longitude: e.target.value }))} /></label>
        </div>
        <SensorLocationMap vietnamese {...point} zone={zone} farm={{ boundary: view.farmBoundary }} onChange={setPoint} disabled={pending} />
        <button type="button" className={button} onClick={captureGps} disabled={pending}>Lấy GPS gốc</button>
        {gpsError && <p role="alert">{gpsError}</p>}
        {rawGps && <p>GPS gốc: {rawGps.latitude.toFixed(6)}, {rawGps.longitude.toFixed(6)}</p>}
        {rawOutside && <p role="status">GPS gốc nằm ngoài Zone. Kiểm tra và chọn vị trí lắp xác nhận trong Zone trên bản đồ.</p>}
        {positionAdjusted && <label>Lý do điều chỉnh vị trí<textarea required maxLength={1000} value={positionReason}
          onChange={event => setPositionReason(event.target.value)} /></label>}
        {outside && <p role="alert">Vị trí xác nhận nằm ngoài Zone.</p>}
        <label><input type="checkbox" checked={functional} onChange={e => setFunctional(e.target.checked)} /> Đã kiểm tra hoạt động tại chỗ</label>
      </>}
      {type === 'fault' && <label>Dự phòng cùng SKU<select value={replacement} onChange={e => setReplacement(e.target.value)}>
        <option value="">Cần cấp bổ sung</option>
        {view.devices.filter(row => row.lineId == null && row.typeId === data.typeId).map(row =>
          <option key={row.serialId} value={row.serialId}>{row.serial}</option>)}
      </select></label>}
      {type === 'report' && <>
        <p>{view.canComplete ? 'Kết quả: Lắp đặt hoàn thành' : 'Kết quả: Lắp đặt chưa hoàn thành'}</p>
        {!view.canComplete && <label>Lịch quay lại dự kiến<input type="datetime-local" required value={date} onChange={e => setDate(e.target.value)} /></label>}
        <button className={button} type="button" onClick={() => setPreview(value => !value)}>{preview ? 'Ẩn bản xem trước' : 'Xem trước báo cáo'}</button>
        {preview && <>{view.surveyGeometry && <InstallationBoundarySummary survey={view.surveyGeometry}
          geometry={view.actualGeometry} devices={view.devices} />}<DeviceGroups {...view} /><FaultList faults={view.faults} /><SpareSummary devices={view.devices} /></>}
      </>}
      {(type === 'setup' || type === 'report') && <label>Ghi chú<textarea maxLength={type === 'setup' ? 2000 : 4000} value={notes} onChange={e => setNotes(e.target.value)} /></label>}
      {(type === 'fault' || type === 'report' && !view.canComplete) && <label>
        {type === 'fault' ? 'Mô tả lỗi và kết quả kiểm tra' : 'Lý do'}
        <textarea maxLength={type === 'report' ? 4000 : 2000} required
          value={reason} onChange={e => setReason(e.target.value)} />
      </label>}
      {['arrive', 'fault', 'report'].includes(type) && <EvidenceImages vietnamese images={images} onChange={setImages} onBusyChange={setReadingImages} />}
      {error && <p role="alert">{error}</p>}
      <div className="app-ui-actions">
        {type === 'report' && <button className={button} type="button" disabled={pending || readingImages}
          onClick={() => change('/reports/draft', reportBody(), 'PUT')}>Lưu nháp</button>}
        <button className={primary} disabled={pending || readingImages || type === 'setup' && !readySetup ||
          ['arrive', 'report'].includes(type) && !images.length}>{type === 'report' ? 'Gửi báo cáo' : 'Xác nhận'}</button>
      </div>
    </form>
  </ManagementDialog>
}
