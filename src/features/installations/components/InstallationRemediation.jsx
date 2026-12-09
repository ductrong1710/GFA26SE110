import { useRef, useState } from 'react'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { displayVietnameseTime } from '../../../shared/utils/display'
import ApiState from '../../../shared/components/ApiState'
import CatalogProductImage from '../../inventory/components/CatalogProductImage'
import EvidenceImages from '../../../shared/components/EvidenceImages'
import { DeviceIdentifier } from '../../../shared/components/DeviceIdentifier.jsx'
import { SensorResultMap } from './SensorResultMap.jsx'
import { displaySerial, shortIdentifier } from '../../../shared/utils/deviceIdentifier.js'
import { measurementGaps } from '../utils/measurementGaps.js'
import { SectionCard } from '../../../shared/ui'

const actions = { repair: 'Sửa chữa tại vườn', replace: 'Thay bằng thiết bị dự phòng', unresolved: 'Chưa khắc phục được' }
const reasons = { NoData: 'Không nhận dữ liệu', InvalidData: 'Dữ liệu không hợp lệ', MissingMeasurements: 'Thiếu dữ liệu đo cùng mẫu' }
const retestLabels = { Pending: 'Chờ kiểm thử lại', Unresolved: 'Chưa khắc phục được', Verified: 'Đã xác nhận đạt', Failed: 'Kiểm thử lại chưa đạt' }

export default function InstallationRemediation({ jobId, revision, canWork, visible, target, onSelect, devices, spares, onSaved, farmBoundary }) {
  const path = '/api/installation-jobs/' + jobId + '/field-work/tests'
  const [zoneId, setZoneId] = useState('')
  const query = useApiQuery(path + ':remediation', signal => api.request(path, { signal, toast: false }), visible)
  const attempts = Array.isArray(query.data) ? query.data : []
  const latest = attempts[0]
  const active = new Map(devices.filter(device => device.positionConfirmed).map(device => [device.serialId, device]))
  const candidates = latest?.state === 'Synchronized' && latest.fromCurrentTrip !== false ? latest.snapshot.configurations.flatMap(({ configuration }) =>
    configuration.sensors.filter(sensor => active.has(sensor.serialId) && latest.results?.some(result =>
      result.target.setupId === sensor.setupId && !['Passed', 'WaitingForData'].includes(result.status)) &&
      !latest.remediations?.some(item => item.serialId === sensor.serialId && (item.action !== 'unresolved' || item.confirmedDamaged))).map(sensor => ({
      sensor, attemptId: latest.id, number: latest.number, farmName: latest.snapshot.farmName,
      zone: latest.snapshot.zones.find(zone => zone.id === configuration.zoneId),
      name: latest.snapshot.channels?.find(channel => channel.serialId === sensor.serialId)?.deviceName ?? sensor.sku,
      gateway: configuration.sensorGatewaySerial,
      result: latest.results.find(result => result.target.setupId === sensor.setupId), device: active.get(sensor.serialId),
    }))) : []
  const history = attempts.flatMap(attempt => (attempt.remediations ?? []).map(item => {
    const configuration = attempt.snapshot.configurations.find(version => version.id === item.configurationId)?.configuration
    return { ...item, attemptId: attempt.id, number: attempt.number,
      name: attempt.snapshot.channels?.find(channel => channel.serialId === item.serialId)?.deviceName ?? 'Cảm biến',
      zone: attempt.snapshot.zones.find(zone => zone.id === configuration?.zoneId)?.name }
  }))
  const selected = target && candidates.find(item => item.attemptId === target.attemptId && item.sensor.serialId === target.sensor.serialId)
  const visibleCandidates = candidates.filter(item => !zoneId || String(item.zone?.id) === zoneId || item === selected)
  return <SectionCard title="Xử lý kết quả kiểm thử">
    <ApiState vietnamese {...query} />
    {query.data != null && !candidates.length && <p>{history.some(item => item.retestStatus === 'Pending')
      ? 'Có thiết bị đang chờ kết quả kiểm thử lại.'
      : latest?.state === 'Synchronized' ? 'Không có cảm biến mới cần xử lý. Xem lịch sử bên dưới nếu đã ghi nhận sự cố.'
        : 'Chưa có kết quả đồng bộ để xác định cảm biến cần xử lý.'}</p>}
    {canWork && candidates.length > 0 && <div className="management-form installation-remediation-form installation-remediation-picker">
      <label>Khu vực kiểm thử<select value={zoneId} onChange={event => { setZoneId(event.target.value); onSelect(null) }}>
        <option value="">Tất cả khu vực</option>
        {[...new Map(candidates.filter(item => item.zone).map(item => [item.zone.id, item.zone.name]))].map(([id, name]) =>
          <option key={id} value={id}>{name}</option>)}
      </select></label>
      <ul className="installation-remediation-devices" aria-label="Thiết bị cần xử lý">
        {visibleCandidates.map(item => <li key={item.sensor.serialId}>
          <button type="button" className="app-ui-button" aria-pressed={item === selected} onClick={() => onSelect(item)}>
            <CatalogProductImage product={{ ...item.device, id: item.sensor.serialId }}
              imagePath={path.replace(/\/tests$/, '/devices/') + item.sensor.serialId + '/image'} />
            <span>
              <strong>{item.name}</strong>
              <small>{item.zone?.name} · SKU {item.sensor.sku} · số sê-ri {item.sensor.serial}</small>
              <small>{reasons[item.result.status] ?? 'Không xác định'}
                {item.device.positionConfirmed && ' · ' + item.sensor.latitude + ', ' + item.sensor.longitude}</small>
            </span>
          </button>
        </li>)}
      </ul>
    </div>}
    {canWork && target && (selected || query.data == null) && <RemediationForm
      key={target.attemptId + ':' + target.sensor.serialId} target={selected ?? target} path={path} revision={revision} farmBoundary={farmBoundary}
      ready={Boolean(selected)} unresolvedRecorded={latest?.remediations?.some(item =>
        item.serialId === target.sensor.serialId && item.action === 'unresolved')}
      spares={[...spares, ...devices.filter(item => item.serialId !== target.sensor.serialId && item.isSupplementReplacement &&
        item.lineId != null && item.lineId === active.get(target.sensor.serialId)?.lineId)]
        .filter(item => item.sku && item.sku === target.sensor.sku)}
      onSaved={entry => { onSelect(null); onSaved(entry, selected?.zone?.id, selected?.gateway) }} />}
    {history.length > 0 && <section className="installation-remediation-history" aria-label="Lịch sử xử lý">
      <h3>Lịch sử xử lý</h3>
      <ul>{history.map(item => <li key={item.requestId}><RemediationHistory item={item} path={path} /></li>)}</ul>
    </section>}
  </SectionCard>
}

function RemediationHistory({ item, path }) {
  const [expanded, setExpanded] = useState(false)
  const endpoint = path + '/' + item.attemptId + '/remediations/' + item.requestId
  const evidence = useApiQuery(endpoint, signal => api.request(endpoint, { signal, toast: false }), expanded)
  return <details onToggle={event => setExpanded(event.currentTarget.open)}>
    <summary><strong>{item.name}</strong> · {shortIdentifier(item.serial)} · {item.zone}
      <span className="installation-remediation-summary">{actions[item.action]} · {displayVietnameseTime(item.createdAt)}
        {item.retestStatus && ' · ' + retestLabels[item.retestStatus]}</span>
    </summary>
    <p>Lần kiểm thử {item.number}{item.retestNumber && ' · Kiểm thử lại lần ' + item.retestNumber}</p>
    {item.confirmedDamaged && <p>Đã xác nhận hư hỏng · Chờ xử lý theo quy trình kho</p>}
    <DeviceIdentifier label="Số sê-ri" value={item.serial} />
    {item.replacementSerial && <DeviceIdentifier label="Số sê-ri thay thế" value={item.replacementSerial} />}
    <p>{item.reason}</p>{item.repairNotes && <p>{item.repairNotes}</p>}
    <ApiState vietnamese {...evidence} />
    {!!evidence.data?.images?.length && <EvidenceImages vietnamese images={evidence.data.images} />}
  </details>
}

function RemediationForm({ target, path, revision, ready, unresolvedRecorded, spares, onSaved, farmBoundary }) {
  const [action, setAction] = useState('repair')
  const [reason, setReason] = useState('')
  const [repairNotes, setRepairNotes] = useState('')
  const [replacement, setReplacement] = useState('')
  const [confirmedDamaged, setConfirmedDamaged] = useState(false)
  const [images, setImages] = useState([])
  const [readingImages, setReadingImages] = useState(false)
  const [pending, setPending] = useState(false)
  const [error, setError] = useState('')
  const [mapOpen, setMapOpen] = useState(false)
  const request = useRef(null)
  const submitting = useRef(false)
  const blocked = !ready || pending || readingImages || !reason.trim() ||
    (action === 'repair' && !repairNotes.trim()) || (action === 'replace' && !replacement) ||
    (action === 'unresolved' && unresolvedRecorded && !confirmedDamaged)
  async function save(event) {
    event.preventDefault()
    if (blocked || submitting.current) return
    submitting.current = true
    setPending(true)
    setError('')
    const payload = { action, reason, repairNotes: action === 'repair' ? repairNotes : null,
      replacementSerialId: action === 'replace' ? Number(replacement) : null, images,
      confirmedDamaged: action === 'unresolved' && confirmedDamaged }
    const key = JSON.stringify(payload)
    if (request.current?.key !== key) request.current = { key, id: crypto.randomUUID() }
    try {
      const entry = await api.request(path + '/' + target.attemptId + '/sensors/' + target.sensor.serialId + '/remediations',
        { method: 'POST', retry: false, toast: false, body: { ...payload, expectedRevision: revision, requestId: request.current.id } })
      onSaved(entry)
    } catch (failure) {
      setError(failure.message)
    } finally {
      submitting.current = false
      setPending(false)
    }
  }
  const testReason = reasons[target.result?.status]
  const gaps = measurementGaps(target.result)
  const positioned = Number.isFinite(target.sensor.latitude) && Number.isFinite(target.sensor.longitude)
  return <><form className="management-form installation-remediation-form" onSubmit={save}>
    <div>
      {target.device?.hasImage && <CatalogProductImage product={{ ...target.device, id: target.sensor.serialId }}
        imagePath={path.replace(/\/tests$/, '/devices/') + target.sensor.serialId + '/image'} />}
      <strong>{target.name}</strong>
      {target.sensor.sku && <p>SKU {target.sensor.sku}</p>}
      <p>Lần {target.number} · {target.farmName} · {target.zone?.name}</p>
      <div className="installation-remediation-identifiers">
        <DeviceIdentifier label="Số sê-ri" value={target.sensor.serial} />
        <DeviceIdentifier label="Bộ thu dữ liệu cảm biến" value={target.gateway} />
      </div>
      {testReason && <p><strong>Kết quả kiểm thử</strong> · {testReason}</p>}
      {gaps.length > 0 && <p>Chưa có số đo hợp lệ · {gaps.join(', ')}</p>}
      {positioned && <button type="button" className="app-ui-button" onClick={() => setMapOpen(true)}>Xem vị trí</button>}
    </div>
    <label>Phương án xử lý<select value={action} onChange={event => setAction(event.target.value)}>
      <option value="repair">{actions.repair}</option>
      <option value="replace" disabled={!spares.length}>{actions.replace}</option>
      <option value="unresolved">{actions.unresolved}</option>
    </select></label>
    {!spares.length && <p>Không còn thiết bị dự phòng cùng SKU. Có thể ghi nhận chưa khắc phục được và lập báo cáo chưa hoàn thành.</p>}
    <div className="installation-remediation-notes">
      <label>Mô tả lỗi thực tế<textarea required maxLength={2000} value={reason} onChange={event => setReason(event.target.value)} /></label>
      {action === 'repair' && <label>Nội dung đã sửa chữa<textarea required maxLength={2000} value={repairNotes}
        onChange={event => setRepairNotes(event.target.value)} /></label>}
    </div>
    {action === 'replace' && <><label>Số sê-ri dự phòng cùng SKU<select required value={replacement}
      onChange={event => setReplacement(event.target.value)}>
      <option value="">Chọn thiết bị dự phòng</option>
      {spares.map(item => <option key={item.serialId} value={item.serialId}>{item.name} · {
        displaySerial(item.serial, spares.map(other => other.serial))}</option>)}
    </select></label>
      <DeviceIdentifier label="Số sê-ri dự phòng đã chọn" value={spares.find(item => String(item.serialId) === replacement)?.serial} /></>}
    {action === 'replace' && <p>Xác nhận lại vị trí và kết nối cho số sê-ri mới trước khi kiểm thử lại.</p>}
    {action === 'unresolved' && <label className="installation-remediation-check">
      <input type="checkbox" checked={confirmedDamaged} onChange={event => setConfirmedDamaged(event.target.checked)} />
      Tôi đã kiểm tra và xác nhận thiết bị hư hỏng, cần xử lý theo quy trình kho
    </label>}
    <details>
      <summary>Ảnh minh chứng (không bắt buộc)</summary>
      <EvidenceImages vietnamese images={images} onChange={setImages} onBusyChange={setReadingImages} />
    </details>
    {error && <p role="alert">{error}</p>}
    <button type="submit" className="app-ui-button app-ui-button--primary" disabled={blocked}>Lưu xử lý</button>
  </form>{mapOpen && <SensorResultMap location={{ ...target, reason: testReason, farmBoundary }}
    closeLabel="Quay lại xử lý" onClose={() => setMapOpen(false)} />}</>
}
