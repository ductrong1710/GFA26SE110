import { useRef, useState } from 'react'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import ApiState from '../../../shared/components/ApiState'
import WirelessPairing from './WirelessPairing'
import DeviceBootstrap from '../../sensors/components/DeviceBootstrap'
import { setupStatusTimeout } from '../constants/fieldWork.js'
import { findInstallationDriver, useInstallationHardware } from '../api/installationHardware'

const button = 'app-ui-button'
const defaults = schema => schema.default ?? (schema.type === 'object'
  ? Object.fromEntries(Object.entries(schema.properties ?? {}).filter(([key, value]) => value.default !== undefined || schema.required?.includes(key)).map(([key, value]) => [key, defaults(value)]))
  : schema.enum?.[0] ?? (schema.type === 'boolean' ? false : ''))
const normalized = pin => String(pin).replace(/^GPIO/, '')
const classicPin = pin => !pin ? '' : pin === 'A0' ? pin : `GPIO${normalized(pin)}`

export default function DeviceSetupWizard({ activeTab = true, jobId, gateway, wiring = [], onClose, onSaved }) {
  const path = `/api/installation-jobs/${jobId}/device-setup/${gateway.serialId}`
  const query = useApiQuery(path, signal => api.request(path, { signal, timeout: setupStatusTimeout }), true, 8000, { keepDataOnReload: true, paused: !activeTab })
  const guard = useRef({ dirty: false, pending: false })
  const close = () => {
    if (!guard.current.pending && (!guard.current.dirty || window.confirm('Bỏ thay đổi thiết lập chưa lưu?'))) onClose()
  }
  return <ManagementDialog title="Thiết lập thiết bị" className="installation-connection-dialog" onClose={close} closeLabel="Đóng">
    <div className="management-form" style={{ minHeight: 0, overflowY: 'auto' }}>
      <ApiState vietnamese {...query} />
      {query.data && !query.error && <Wizard key={path} view={query.data} path={path} wiring={wiring} guard={guard} setGuard={next => { guard.current = { ...guard.current, ...next } }}
        reload={query.reload} onSaved={onSaved} onClose={close} />}
    </div>
  </ManagementDialog>
}

function Wizard({ view, path, wiring, guard, setGuard, reload, onSaved, onClose }) {
  const [step, setStep] = useState(view.configuration?.configuration.setupSensors ? 1 : 0)
  const [revision, setRevision] = useState(view.revision)
  const [pi, setPi] = useState(view.configuration?.configuration.uavGatewaySerialId ?? (view.gateways.length === 1 ? view.gateways[0].serialId : ''))
  const [draft, setDraft] = useState(() => Object.fromEntries((view.configuration?.configuration.setupSensors ?? []).map(sensor => [sensor.serialId, sensor])))
  const [confirmed, setConfirmed] = useState(false)
  const [error, setError] = useState('')
  const [pending, setPending] = useState(false)
  const hardware = useInstallationHardware(true)
  const board = hardware.data?.boards.find(item => item.code === view.boardCode)
  const dirty = guard.current.dirty
  const stale = dirty && revision !== view.revision
  const choices = sensor => {
    const driver = findInstallationDriver(hardware.data?.drivers ?? [], sensor.driverCode)
    const allowed = sensor.definition?.requiredPins.length === 1 ? sensor.definition.pinConstraints[sensor.definition.requiredPins[0]].map(normalized) : []
    return (board?.pins ?? []).filter(pin => pin.signal === driver?.signal && allowed.includes(normalized(pin.code)))
  }
  const toggle = (sensor, checked) => {
    if (!dirty) setRevision(view.revision)
    setGuard({ dirty: true })
    setDraft(current => {
      const next = { ...current }
      if (!checked) delete next[sensor.serialId]
      else {
        const saved = wiring.find(row => row.gatewaySerialId === view.serialId && row.sensorSerialId === sensor.serialId)?.pin
          ?? view.configuration?.configuration.sensors.find(row => row.serialId === sensor.serialId)?.signalPin
        const pin = choices(sensor).find(item => item.code === saved)?.code ?? (choices(sensor).length === 1 ? choices(sensor)[0].code : '')
        const definition = sensor.definition
        next[sensor.serialId] = { serialId: sensor.serialId, pins: { [definition.requiredPins[0]]: pin ? normalized(pin) : '' },
          channels: Object.fromEntries(definition.measurements.map(item => [item.measurementCode, `s${sensor.serialId}_${item.defaultChannelCode}`])),
          samplingIntervalMs: 60000, configuration: defaults(definition.configurationSchema) }
        if (pin && definition.configurationSchema.properties?.pin) next[sensor.serialId].configuration.pin = definition.configurationSchema.properties.pin.type === 'string' ? normalized(pin) : Number(normalized(pin))
      }
      return next
    })
  }
  const choose = (sensor, pin) => {
    if (!dirty) setRevision(view.revision)
    setGuard({ dirty: true })
    setDraft(current => {
      const row = current[sensor.serialId]
      const definition = sensor.definition
      return { ...current, [sensor.serialId]: { ...row, pins: { [definition.requiredPins[0]]: normalized(pin) }, configuration: {
        ...row.configuration, ...(definition.configurationSchema.properties?.pin ? { pin: definition.configurationSchema.properties.pin.type === 'string' ? normalized(pin) : Number(normalized(pin)) } : {}) } } }
    })
  }
  async function prepare(event) {
    event.preventDefault()
    if (pending || stale || !view.canEdit || !confirmed) return
    setGuard({ pending: true }); setPending(true); setError('')
    try {
      const setupSensors = Object.values(draft)
      await api.request(path + '/prepare', { method: 'POST', retry: false, toast: false, body: {
        expectedRevision: dirty ? revision : view.revision, uavGatewaySerialId: Number(pi), setupSensors,
        sensors: setupSensors.map(sensor => ({ serialId: sensor.serialId, signalPin: classicPin(Object.values(sensor.pins)[0]) })) } })
      setGuard({ dirty: false })
      setConfirmed(false)
      setStep(1); reload(); onSaved?.()
    } catch (failure) { setError(failure.message) }
    finally { setGuard({ pending: false }); setPending(false) }
  }
  const transfer = view.checks.find(check => ['redeployment', 'wirelessTransfer'].includes(check.code))
  const labels = { SUCCESS: 'Thành công', WAITING: 'Đang chờ', ERROR: 'Thất bại', ACTION_REQUIRED: 'Cần thao tác' }
  return <>
    <p>{view.farmName} · {view.zoneName} · Công việc #{view.jobId}</p>
    <strong>{view.name}</strong><p style={{ overflowWrap: 'anywhere' }}>{view.serial} · {view.boardCode}</p>
    <nav aria-label="Các bước thiết lập" style={{ display: 'flex', flexWrap: 'wrap', gap: 8 }}>
      {['1. Cấu hình', '2. Kết nối', '3. Kiểm tra'].map((label, index) => <button key={label} type="button" className={button}
        aria-current={step === index ? 'step' : undefined} disabled={pending || (index > 0 && !view.configuration)} onClick={() => setStep(index)}>{label}</button>)}
    </nav>
    {view.blockedReason && <p role="alert">{view.blockedReason}</p>}
    {step === 0 && <form onSubmit={prepare}>
      {view.gateways.length === 1 ? <p>Raspberry Pi: {view.gateways[0].name} · {view.gateways[0].serial}</p> : <label>Raspberry Pi<select required value={pi} onChange={e => { if (!dirty) setRevision(view.revision); setGuard({ dirty: true }); setPi(e.target.value) }}>
        <option value="">Chọn Pi đã được cấp</option>{view.gateways.map(item => <option key={item.serialId} value={item.serialId}>{item.name} · {item.serial}</option>)}</select></label>}
      <ApiState vietnamese {...hardware} />
      {view.sensors.map(sensor => <fieldset key={sensor.serialId}><legend>{sensor.name}</legend><p style={{ overflowWrap: 'anywhere' }}>{sensor.serial}</p>
        {sensor.blockedReason ? <p role="alert">{sensor.blockedReason}</p> : <>
          {!choices(sensor).length && <p>Cấu hình board/driver chưa có chân tương thích. Liên hệ quản trị viên.</p>}
          <label><input type="checkbox" checked={Boolean(draft[sensor.serialId])} disabled={!view.canEdit || pending || !choices(sensor).length}
            onChange={event => toggle(sensor, event.target.checked)} />Kết nối {sensor.name}</label>
          {draft[sensor.serialId] && <label>Chân GPIO · {sensor.name}<select required value={classicPin(Object.values(draft[sensor.serialId].pins)[0])} disabled={pending}
            onChange={event => choose(sensor, event.target.value)}><option value="">Chọn chân đã đấu nối</option>
            {choices(sensor).map(pin => <option key={pin.code} value={pin.code}>{pin.label}</option>)}</select></label>}
        </>}
      </fieldset>)}
      {!view.sensors.length && <p>Chưa có cảm biến đã xác nhận vị trí trong Zone.</p>}
      <label><input type="checkbox" checked={confirmed} onChange={e => setConfirmed(e.target.checked)} />Tôi xác nhận đúng serial và các chân đã đấu nối. Thiết bị mới sẽ nhận credential khi dán Quick Setup; thiết bị đã cấu hình cần secret hiện hành để lưu lại.</label>
      {stale && <p role="alert">Công việc đã thay đổi. Đóng và mở lại để đối chiếu cấu hình hiện hành.</p>}
      {error && <p role="alert">{error}</p>}
      <button className={button + ' app-ui-button--primary'} disabled={!view.canEdit || !confirmed || !pi || !Object.keys(draft).length || pending || stale || !board}>
        {pending ? 'Đang chuẩn bị…' : 'Lưu và chuẩn bị cấu hình'}</button>
    </form>}
    {step === 1 && <>
      {transfer ? <>
        <p role="status"><strong>{transfer.label}</strong> · {transfer.message}</p>
        <WirelessPairing view={view} path={path} />
      </> : <>
      <p role="status">{view.bootstrapReady ? 'Cấu hình đã sẵn sàng. Đang chờ ESP8266 kết nối.' : 'Đang chờ Raspberry Pi chuẩn bị và gửi cấu hình. Pi cần trực tuyến và đã bật thiết lập tự động.'}</p>
      <WirelessPairing view={view} path={path} />
      <DeviceBootstrap key={String(view.bootstrapReady && view.canEdit)} jobId={view.jobId} serialId={view.serialId} showMaintenance={false} embedded
        context={`${view.farmName} · ${view.zoneName} · ${view.serial}`} blockedReason={!view.canEdit ? view.blockedReason : !view.bootstrapReady ? 'Pi chưa cung cấp bootstrap hợp lệ hoặc bootstrap đã hết hạn.' : null} />
      <ol><li>Nếu dùng Quick Setup dự phòng, giữ FLASH 5 giây sau khi khởi động rồi kết nối Wi-Fi setup ESP8266.</li><li>Mở http://192.168.4.1 và Quick Setup.</li><li>Dán JSON, kiểm tra Preview rồi lưu.</li><li>Chuyển lại mạng truy cập SmartFarm để kiểm tra.</li></ol>
      </>}
      <button type="button" className={button} onClick={() => setStep(2)}>Kiểm tra thiết bị</button>
    </>}
    {step === 2 && <>
      <ul>{view.checks.map(check => <li key={check.code}><strong>{check.label}: {labels[check.status] ?? 'Chưa thực hiện'}</strong>
        {check.message && <p>{check.message}</p>}{check.updatedAt && <small>{new Date(check.updatedAt).toLocaleString('vi-VN')}</small>}</li>)}</ul>
      <p>Lưu thiết lập không thay thế kiểm thử và nghiệm thu. Chuyển sang tab Kiểm thử để xác minh kết quả đo.</p>
      <button type="button" className={button} disabled={view.checks.find(c => c.code === 'configuration')?.status !== 'SUCCESS'} onClick={onClose}>Hoàn tất thiết lập</button>
    </>}
  </>
}
