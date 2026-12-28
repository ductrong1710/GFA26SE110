import SnapshotOverview from '../components/SnapshotOverview'
import { acceptanceView } from '../utils/installationReadings'
import { useMemo, useState } from 'react'
import { Link, useParams, useSearchParams } from 'react-router-dom'
import { ROLES } from '../../../app/config/roles'
import { useAuth } from '../../../app/providers/AuthContext'
import { PERMISSIONS as P } from '../../../app/config/permissions'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { displayVietnameseTime as time } from '../../../shared/utils/display'
import ApiState from '../../../shared/components/ApiState'
import ChannelHistory from '../../sensors/components/ChannelHistory'
import EvidenceImages from '../../../shared/components/EvidenceImages'
import FarmZoneMap from '../../farms/components/FarmZoneMap'
import { OpenGoogleMaps } from '../../../shared/components/GoogleMapLinkInput'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import { DataTable, PageHeader, SectionCard, StatusBadge } from '../../../shared/ui'
import { DeviceIdentifier } from '../../../shared/components/DeviceIdentifier.jsx'
import { measurementLabels } from '../api/installationHardware'
import '../components/InstallationDeviceSummary.css'
import './InstallationAcceptancePage.css'

const outcome = { Open: 'Chờ nghiệm thu', Disputed: 'Chưa đồng ý nghiệm thu', Accepted: 'Đã nghiệm thu' }
const resolution = { Remote: 'Kiểm tra và chỉnh sửa từ xa', OnSite: 'Xử lý tại trang trại' }
const button = 'app-ui-button'
const primary = button + ' app-ui-button--primary'
function AcceptanceRentalLink({ jobId, requestId }) {
  const contracts = useApiQuery('acceptance-rental:' + jobId,
    signal => api.request('/api/electronic-rentals', { signal }), Boolean(requestId))
  const rental = contracts.data?.find(row => row.requestId === requestId)
  return <Link to={rental ? '/app/rental-contracts/electronic/' + rental.id : '/app/rental-contracts'}>
    Xem hợp đồng và tình trạng thanh toán
  </Link>
}

const consent = 'Tôi xác nhận đã kiểm tra kết quả lắp đặt thiết bị tại trang trại và đồng ý nghiệm thu kết quả lắp đặt.'
export const acceptancePath = jobId => '/app/installation-jobs/' + jobId + '/acceptance'

export default function InstallationAcceptancePage({ adminList = false }) {
  const { jobId } = useParams()
  const [params, setParams] = useSearchParams()
  const roundId = params.get('round')
  const { can, activeRole } = useAuth()
  const admin = adminList || activeRole === ROLES.ADMINISTRATOR
  const path = '/api/installation-acceptances/' + jobId
  const query = useApiQuery(path + ':' + roundId, signal => api.get(path, roundId ? { roundId } : {}, signal))
  const [dialog, setDialog] = useState(null)
  const [notice, setNotice] = useState('')
  const view = query.data
  const round = view?.round
  const isHistory = round && round.id !== view.history[0]?.id

  const listParams = new URLSearchParams(params)
  listParams.delete('round')
  const listTarget = '/app/installation-acceptances' + (listParams.size ? '?' + listParams : '')

  function reloadLatest() {
    setParams(listParams, { replace: true })
    query.reload()
  }

  return <>
    <PageHeader title={'Nghiệm thu nhiệm vụ #' + jobId} breadcrumbs={admin ? [{ to: listTarget, label: 'Nghiệm thu' }] : [
      { to: '/app/installation-jobs', label: 'Công việc lắp đặt' },
      { to: '/app/installation-jobs/' + jobId, label: 'Nhiệm vụ #' + jobId },
    ]} />
    <ApiState vietnamese {...query} />
    {notice && <p role="status">{notice}</p>}
    {view && <div className="app-ui app-ui-section-card acceptance-content">
      <SectionCard title="Kết quả lắp đặt" actions={<StatusBadge status={round.outcome} label={outcome[round.outcome]} />}>
        <p><strong>{view.farmName}</strong> · {view.zones.length} khu vực</p>
        <dl className="acceptance-totals">
          <div><dt>Lắp đặt</dt><dd><strong>{view.devices.length}/{view.requirements.reduce((sum, row) => sum + row.quantity, 0)} thiết bị đã lắp</strong></dd></div>
          <div><dt>Kiểm tra thiết bị</dt><dd>{view.devices.filter(device => device.passed).length}/{view.devices.length} đạt</dd></div>
          {view.testTotal != null && <div><dt>Kiểm thử toàn nông trại{view.sampleBasis && ' · Dữ liệu mẫu'}</dt><dd>{view.testPassed}/{view.testTotal} cảm biến đạt</dd></div>}
        </dl>
        <dl className="acceptance-meta">
          <div><dt>Hồ sơ lắp đặt</dt><dd>#{view.requestId} · Báo cáo phiên bản {round.reportRevision}</dd></div>
          <div><dt>Khách hàng</dt><dd>{view.customerName}</dd></div>
          <div><dt>Địa chỉ trang trại</dt><dd>{/^https:\/\/(?:maps\.app\.goo\.gl\/|(?:www\.)?google\.com\/maps\/|maps\.google\.com\/)/i.test(view.address)
            ? <OpenGoogleMaps href={view.address} /> : view.address || 'Chưa ghi nhận địa chỉ'}</dd></div>
          <div><dt>Ngày hoàn thành</dt><dd>{time(view.completedAt)}</dd></div>
          <div><dt>Ngày duyệt kỹ thuật</dt><dd>{time(view.reviewedAt)}</dd></div>
        </dl>
        {view.sampleBasis && <p className="acceptance-warning" role="status"><strong>Báo cáo sử dụng dữ liệu mẫu.</strong>{' '}
          {view.canDecide && !view.canAcceptSample ? 'Chưa bật nghiệm thu mẫu cho công việc này.' :
            'PayOS có thể thu tiền thật. Thanh toán không kích hoạt quyền vận hành khi chưa có kết quả kiểm thử thật.'}</p>}
        {view.canDecide && <div className="app-ui-actions">
          <button type="button" className={primary} disabled={view.sampleBasis && !view.canAcceptSample} onClick={() => setDialog('confirm')}>Xác nhận nghiệm thu</button>
          <button type="button" className={button} onClick={() => setDialog('dispute')}>Chưa đồng ý nghiệm thu</button>
        </div>}
        {view.canResolve && <button type="button" className={primary} onClick={() => setDialog('resolve')}>Xử lý phản ánh</button>}
        {isHistory && <button type="button" className={button} onClick={reloadLatest}>Xem lượt mới nhất</button>}
        {!view.sampleBasis && !view.cropConversionId && (view.canDecide || view.jobStatus === 'AWAITING_CONTRACT_CONFIRMATION') && !isHistory &&
          <p>Sau khi nghiệm thu, hoàn tất xác nhận hợp đồng và thanh toán phần còn lại nếu có để kích hoạt quyền thuê.</p>}
        {view.jobStatus === 'AWAITING_RENTAL_BALANCE' && !isHistory && <p role="status">Đã nghiệm thu. {view.cropConversionId
          ? <Link to={'/app/crop-conversions/' + view.cropConversionId}>Xem quyết toán chuyển cây</Link> : view.zoneExpansionId
          ? <Link to={'/app/zone-expansions/' + view.zoneExpansionId}>Xem báo giá chính thức thuê cho khu vực mới</Link>
          : view.rentalSupplementId
          ? <Link to={'/app/rental-supplements/' + view.rentalSupplementId}>Xem yêu cầu thuê bổ sung và thanh toán</Link>
          : <AcceptanceRentalLink jobId={view.jobId} requestId={view.requestId} />}.</p>}
      </SectionCard>
      {view.cropActions?.length > 0 && <SectionCard title="Kết quả trên thiết bị hiện hữu">
        <ul>{view.cropActions.map(action => <li key={action.setupId}>Thiết bị #{action.setupId} · {action.note}
          {action.latitude != null && ' · ' + action.latitude + ', ' + action.longitude}</li>)}</ul>
      </SectionCard>}
      {view.devices.some(device => device.zoneId == null) && <SectionCard title="Thiết bị dùng chung cấp nông trại">
        <ul className="acceptance-shared">{view.devices.filter(device => device.zoneId == null).map(device => <li key={device.serialId}>
          <strong>{device.name}</strong>
          <DeviceIdentifier inline ambiguous label="Số sê-ri" value={device.serial} />
          <AcceptancePosition device={device} />
        </li>)}</ul>
      </SectionCard>}
      {round.outcome !== 'Open' && <SectionCard title={outcome[round.outcome]}>
        <p>{time(round.decidedAt)}</p>
        {round.confirmationText && <p>{round.confirmationText}</p>}
        {round.note && <p>{round.note}</p>}
        {round.otherIssue && <p>Vấn đề khác liên quan đến lắp đặt</p>}
        {round.serialIds.length > 0 && <ul>{view.devices.filter(device => round.serialIds.includes(device.serialId)).map(device =>
          <li key={device.serialId}>{view.zones.find(zone => zone.id === device.zoneId)?.name} · {device.name} · {device.serial}</li>)}</ul>}
        <EvidenceImages vietnamese images={view.complaintImages} />
        {round.resolution && <p>{resolution[round.resolution]} · {time(round.resolvedAt)}</p>}
        {round.resolutionNote && <p>Nội dung kiểm tra: {round.resolutionNote}</p>}
        {round.resolution === 'OnSite' && !isHistory && <Link className={button} to={'/app/installation-jobs/' + jobId}>Xem nhiệm vụ và lịch xử lý</Link>}
        {round.resolution === 'Remote' && round.resolutionNote && !isHistory && <Link className={button} to={'/app/installation-jobs/' + jobId}>Mở nhiệm vụ để xử lý</Link>}
      </SectionCard>}
      <div id="acceptance-map" tabIndex={-1}>{admin && can(P.INSTALLATIONS_REVIEW)
        ? roundId && String(round.id) !== roundId ? <p role="status">Chưa có dữ liệu của lượt này.</p>
          : <AcceptanceOverview key={round.id} view={view} jobId={jobId} />
        : <SectionCard title={view.hasActualGeometry ? 'Ranh giới thực tế và vị trí thiết bị' : 'Bản đồ vị trí thiết bị'}>
        {view.hasActualGeometry && <p>Diện tích trang trại thực tế {areaInHectares(view.farmAreaM2)}</p>}
        <AcceptanceMap view={view} />
      </SectionCard>}</div>
      {view.zones.map(zone => {
        const devices = view.devices.filter(device => device.zoneId === zone.id)
        const required = view.requirements.filter(row => row.zoneId === zone.id).reduce((sum, row) => sum + row.quantity, 0)
        return <SectionCard title={zone.name} key={zone.id}>
          <p>{zone.crop || 'Chưa ghi nhận cây trồng'} · {view.hasActualGeometry ? 'Diện tích thực tế ' + areaInHectares(zone.actualAreaM2) :
            zone.declaredAreaHa == null ? 'Chưa ghi nhận diện tích' : zone.declaredAreaHa + ' ha'}
            {' · Đã lắp '}{devices.length}/{required} thiết bị</p>
          <ul className="acceptance-devices">
            {devices.map(device => <li key={device.serialId}>
              <div>
                <strong>{device.name}</strong>
                <DeviceIdentifier inline ambiguous label="Số sê-ri" value={device.serial} />
                <AcceptancePosition device={device} />
              </div>
              <span className={device.passed ? 'acceptance-pass' : 'acceptance-fail'}>{device.passed ? 'Đạt' : 'Chưa đạt'}</span>
              <DeviceReadings device={device} sample={view.sampleBasis} history={can(P.SENSORS_VIEW)} />
            </li>)}
          </ul>
          {!devices.length && <p>Chưa có thiết bị trong khu vực này.</p>}
        </SectionCard>
      })}
      <SectionCard title="Ảnh minh chứng lắp đặt"><EvidenceImages vietnamese images={view.installationImages} /></SectionCard>
      {admin && <SectionCard title="Lịch sử nghiệm thu"><DataTable vietnamese rows={view.history} columns={[
        { key: 'reportRevision', header: 'Phiên bản báo cáo', render: (value, row) => {
          const next = new URLSearchParams(listParams)
          next.set('round', row.id)
          return <Link className="acceptance-revision" to={'?' + next}>Phiên bản {value}</Link>
        } },
        { key: 'outcome', header: 'Kết quả', render: value => outcome[value] },
        { key: 'decidedAt', header: 'Thời điểm', render: time },
      ]} /></SectionCard>}
    </div>}
    {dialog && view && <AcceptanceDialog key={dialog} {...{ dialog, view, path }} close={() => setDialog(null)}
      finish={message => { setDialog(null); setNotice(message); reloadLatest() }} />}
  </>
}

const areaInHectares = squareMeters => squareMeters == null ? 'Chưa ghi nhận' :
  (squareMeters / 10000).toLocaleString('vi-VN', { maximumFractionDigits: 4 }) + ' ha'

function AcceptancePosition({ device }) {
  return Number.isFinite(device.latitude) && Number.isFinite(device.longitude)
    ? <a href="#acceptance-map">Xem trên bản đồ</a> : null
}

function AcceptanceOverview({ view, jobId }) {
  const { round } = view
  const path = '/api/installation-jobs/' + jobId + '/field-work/reports/' + round.reportId
  const query = useApiQuery(path, signal => api.request(path, { signal, toast: false }), !!round.reportId)
  const snapshot = acceptanceView(view, query.data)
  return <SnapshotOverview view={snapshot}>
    {view.hasActualGeometry && <p>Diện tích trang trại thực tế {areaInHectares(view.farmAreaM2)}</p>}
    {!snapshot.wiring && <p role="status">{query.loading ? 'Đang tải cấu hình của lượt nghiệm thu…'
      : 'Chưa có cấu hình đấu nối đầy đủ. Chỉ hiển thị dữ liệu đã lưu cho lượt này.'}</p>}
  </SnapshotOverview>
}

function AcceptanceMap({ view }) {
  const key = JSON.stringify([view.farmBoundary, view.zones.map(({ id, name, boundary }) => ({ id, name, boundary })),
    view.devices.map(({ serialId, zoneId, name, sku, typeId, deploymentRole, serial, latitude, longitude }) => ({ id: serialId, zoneId, name, sku, typeId, deploymentRole, serial, latitude, longitude }))])
  const [boundary, zones, nodes] = useMemo(() => JSON.parse(key), [key])
  const farm = useMemo(() => ({ boundary }), [boundary])
  if (!boundary && !zones.some(zone => zone.boundary) && !nodes.some(node => node.latitude != null && node.longitude != null))
    return <p>Chưa có ranh giới hoặc tọa độ đã ghi nhận.</p>
  return <FarmZoneMap acceptance recenterToFarm {...{ farm, zones, nodes }} />
}

function ReadingGroup({ title, readings }) {
  return <div>
    <strong>{title}</strong>
    <dl className="acceptance-values">
      {readings.map(row => <div key={row.id ?? (row.channelCode || row.measurementCode)} data-code={row.measurementCode}>
        <dt>{measurementLabels[row.measurementCode] ?? row.name ?? row.measurementCode}</dt>
        <dd>{row.value == null ? 'Chưa có số đo' : row.value.toLocaleString('vi-VN', { maximumFractionDigits: 10 }) + ' ' + (row.unit ?? '')}</dd>
        {row.measuredAt && <small>{time(row.measuredAt)}</small>}
      </div>)}
    </dl>
  </div>
}

function DeviceReadings({ device, history, sample }) {
  const [showHistory, setShowHistory] = useState(false)
  const { checkedReadings = [], latest = [], measurements = [] } = device
  if (!measurements.length && !checkedReadings.length && !latest.length)
    return <p className="acceptance-muted">Thiết bị không đo trực tiếp.</p>
  return <div className="acceptance-readings">
    {checkedReadings.length ? <ReadingGroup title={sample ? 'Số đo mẫu khi kiểm thử' : 'Số đo khi kiểm thử'} readings={checkedReadings} />
      : <p>{measurements.map(code => measurementLabels[code] ?? code).join(', ')} · Chưa có số đo trong báo cáo.</p>}
    {latest.length > 0 && <ReadingGroup title="Dữ liệu giám sát mới nhất" readings={latest} />}
    {history && latest.length > 0 && <button type="button" className={button} aria-expanded={showHistory}
      onClick={() => setShowHistory(value => !value)}>Lịch sử dữ liệu thiết bị</button>}
    {showHistory && <ChannelHistory vietnamese channels={latest.map(row => ({ ...row, channelCode: row.code }))} />}
  </div>
}

function AcceptanceDialog({ dialog, view, path, close, finish }) {
  const [agree, setAgree] = useState(false)
  const [other, setOther] = useState(false)
  const [serialIds, setSerialIds] = useState([])
  const [note, setNote] = useState('')
  const [images, setImages] = useState([])
  const [reading, setReading] = useState(false)
  const [mode, setMode] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const confirming = dialog === 'confirm'
  const resolving = dialog === 'resolve'
  const valid = confirming ? agree && (!view.sampleBasis || view.canAcceptSample) : resolving ? mode && note.trim() : (other || serialIds.length) && note.trim()
  const title = confirming ? 'Xác nhận nghiệm thu lắp đặt' : resolving ? 'Xử lý phản ánh nghiệm thu' : 'Chưa đồng ý nghiệm thu'

  async function submit(event) {
    event.preventDefault()
    if (!valid || busy || reading) return
    setBusy(true)
    setError('')
    try {
      const round = view.round
      const body = resolving
        ? { roundId: round.id, expectedRevision: view.jobRevision, mode, note }
        : { roundId: round.id, reportRevision: round.reportRevision, agree: confirming, note, serialIds, otherIssue: other, images,
          ...(confirming && view.sampleBasis && { acknowledgeSamplePayment: true }) }
      await api.request(path + (resolving ? '/resolution' : '/decision'), { method: 'POST', retry: false, toast: false, body })
      finish(confirming ? 'Đã xác nhận nghiệm thu.' : resolving ? 'Đã gửi yêu cầu xử lý cho kỹ thuật viên.' : 'Đã gửi phản ánh nghiệm thu.')
    } catch (err) {
      if (err.status === 409) finish('Lượt nghiệm thu hoặc báo cáo đã thay đổi. Đã tải lại phiên bản mới nhất.')
      else setError(err.message)
    } finally { setBusy(false) }
  }

  return <ManagementDialog title={title} closeLabel="Đóng" onClose={busy ? () => {} : close} closeDisabled={busy}>
    <form className="management-form" onSubmit={submit}>
      {confirming && view.sampleBasis && <>
        <p><strong>Thanh toán bằng tiền thật.</strong> Sau khi nghiệm thu, hệ thống tự tạo liên kết PayOS nếu còn tiền thuê phải trả. Bạn tự thực hiện thanh toán. Nếu tạo liên kết thất bại, quản trị viên có thể thử lại.</p>
        <label><input type="checkbox" required checked={agree} onChange={e => setAgree(e.target.checked)} /> Tôi đồng ý nghiệm thu báo cáo dùng dữ liệu mẫu trên Development. Tôi hiểu PayOS có thể thu tiền thật và kết quả mẫu không cấp quyền vận hành.</label>
      </>}
      {confirming && !view.sampleBasis && <>
        <p>Tôi xác nhận đã kiểm tra kết quả lắp đặt thiết bị tại trang trại.</p>
        <label><input type="checkbox" required checked={agree} onChange={e => setAgree(e.target.checked)} /> {consent}</label>
      </>}
      {resolving && <label>Hướng xử lý<select required value={mode} onChange={e => setMode(e.target.value)}>
        <option value="">Chọn hướng xử lý</option>
        {Object.entries(resolution).map(([value, label]) => <option key={value} value={value}>{label}</option>)}
      </select></label>}
      {dialog === 'dispute' && <>
        {view.zones.map(zone => <fieldset key={zone.id}><legend>{zone.name}</legend>
          {view.devices.filter(device => device.zoneId === zone.id).map(device => <label key={device.serialId}>
            <input type="checkbox" checked={serialIds.includes(device.serialId)} onChange={e => {
              const checked = e.target.checked
              setSerialIds(ids => checked ? [...ids, device.serialId] : ids.filter(id => id !== device.serialId))
            }} /> {device.name} · {device.serial}
          </label>)}
        </fieldset>)}
        {view.devices.some(device => device.zoneId == null) && <fieldset><legend>Thiết bị dùng chung cấp nông trại</legend>
          {view.devices.filter(device => device.zoneId == null).map(device => <label key={device.serialId}>
            <input type="checkbox" checked={serialIds.includes(device.serialId)} onChange={event =>
              setSerialIds(ids => event.target.checked ? [...ids, device.serialId] : ids.filter(id => id !== device.serialId))} />
            {device.name} · {device.serial}
          </label>)}
        </fieldset>}
        <label><input type="checkbox" checked={other} onChange={e => setOther(e.target.checked)} /> Vấn đề khác liên quan đến lắp đặt</label>
        <EvidenceImages vietnamese images={images} onChange={setImages} onBusyChange={setReading} />
      </>}
      <label>{confirming ? 'Ghi chú (không bắt buộc)' : resolving ? 'Nội dung cần kiểm tra' : 'Lý do chưa đồng ý nghiệm thu'}
        <textarea required={!confirming} maxLength={2000} value={note} onChange={e => setNote(e.target.value)} />
      </label>
      {error && <p role="alert">{error}</p>}
      <div className="app-ui-actions">
        <button className={button} type="button" disabled={busy} onClick={close}>Hủy</button>
        <button className={primary} disabled={!valid || reading || busy}>{confirming ? 'Xác nhận nghiệm thu' : resolving ? 'Gửi yêu cầu xử lý' : 'Gửi phản ánh'}</button>
      </div>
    </form>
  </ManagementDialog>
}
