import { useRef, useState } from 'react'
import { getStatusLabel } from '../../../shared/ui/uiState'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import ApiState from '../../../shared/components/ApiState'
import ConsultationDraftGuard from '../../consultations/components/ConsultationDraftGuard'

const button = 'app-ui-button'
const defaults = schema => schema.default ?? (schema.type === 'object'
  ? Object.fromEntries(Object.entries(schema.properties ?? {}).filter(([key, value]) => value.default !== undefined || schema.required?.includes(key)).map(([key, value]) => [key, defaults(value)]))
  : schema.enum?.[0] ?? (schema.type === 'boolean' ? false : schema.type === 'array' ? [] : ''))
const linkedPin = definition => definition.requiredPins.length === 1 && definition.configurationSchema.properties?.pin
const pinValue = (definition, value) => definition.configurationSchema.properties.pin.type === 'string' ? value : Number(value.replace(/^GPIO/, ''))

function SchemaField({ name, schema, value, change, required = false }) {
  if (schema.type === 'object') return <fieldset><legend>{name}</legend>
    {Object.entries(schema.properties ?? {}).map(([key, child]) => <SchemaField key={key} name={key} schema={child}
      value={value?.[key]} required={schema.required?.includes(key)} change={next => change({ ...value, [key]: next })} />)}
  </fieldset>
  if (schema.type === 'boolean') return <label className="management-check"><input type="checkbox" checked={value === true}
    onChange={event => change(event.target.checked)} />{name}</label>
  if (schema.enum) return <label>{name}<select required={required} value={value ?? ''}
    onChange={event => change(schema.enum.find(item => String(item) === event.target.value))}>
    <option value="">Chọn giá trị</option>{schema.enum.map(item => <option key={String(item)} value={String(item)}>{String(item)}</option>)}
  </select></label>
  if (schema.type === 'array') return <label>{name} (JSON)<textarea required={required} value={typeof value === 'string' ? value : JSON.stringify(value ?? [])}
    onChange={event => { try { change(JSON.parse(event.target.value)) } catch { change(event.target.value) } }} /></label>
  const numeric = schema.type === 'number' || schema.type === 'integer'
  return <label>{name}<input type={numeric ? 'number' : 'text'} value={value ?? ''} required={required}
    min={schema.minimum} max={schema.maximum} step={schema.type === 'integer' ? 1 : 'any'} minLength={schema.minLength} maxLength={schema.maxLength}
    onChange={event => change(numeric && event.target.value !== '' ? Number(event.target.value) : event.target.value)} /></label>
}

export default function DynamicSensorConfiguration({ jobId, gateway, farmName, zoneName, onClose, onSaved }) {
  const path = `/api/installation-jobs/${jobId}/field-work/sensor-configurations/${gateway.serialId}`
  const query = useApiQuery(path, signal => api.request(path, { signal }))
  const guard = useRef({ dirty: false, pending: false })
  const close = () => {
    if (!guard.current.pending && (!guard.current.dirty || window.confirm('Bỏ thay đổi cấu hình chưa lưu?'))) onClose()
  }
  return <ManagementDialog title="Cấu hình phần mềm nhúng cảm biến" className="installation-connection-dialog" onClose={close} closeLabel="Đóng">
    <div className="management-form" style={{ minHeight: 0, overflowY: 'auto' }}>
    <p>{farmName} · {zoneName} · Công việc #{jobId}</p>
    <p>Bộ thu dữ liệu cảm biến {gateway.serial}</p>
    <ApiState vietnamese {...query} />
    {query.data && <Editor view={query.data} path={path} guard={guard} setGuard={next => { guard.current = { ...guard.current, ...next } }}
      close={close} replaceData={query.replaceData} onSaved={onSaved} />}
    </div>
  </ManagementDialog>
}

function Editor({ view, path, guard, setGuard, close, replaceData, onSaved }) {
  const [base, setBase] = useState(view)
  const [draft, setDraft] = useState(() => Object.fromEntries((view.history[0]?.configuration.sensors ?? []).map(sensor => [sensor.serialId, sensor])))
  const [pending, setPending] = useState(false)
  const [error, setError] = useState('')
  const [message, setMessage] = useState('')
  const [conflict, setConflict] = useState(false)
  const stale = base.jobRevision !== view.jobRevision || base.history[0]?.version !== view.history[0]?.version
  const edit = (id, field, value) => {
    setGuard({ dirty: true }); setMessage('')
    setDraft(current => ({ ...current, [id]: { ...current[id], [field]: value } }))
  }
  function toggle(sensor, selected) {
    setGuard({ dirty: true }); setMessage('')
    setDraft(current => {
      const next = { ...current }
      if (!selected) delete next[sensor.serialId]
      else {
        const pins = Object.fromEntries(sensor.definition.requiredPins.map(pin => [pin, String(sensor.definition.pinConstraints[pin][0])]))
        const configuration = defaults(sensor.definition.configurationSchema)
        next[sensor.serialId] = { serialId: sensor.serialId, samplingIntervalMs: 60000, pins,
          channels: Object.fromEntries(sensor.definition.measurements.map(item => [item.measurementCode, item.defaultChannelCode])),
          configuration: linkedPin(sensor.definition) ? { ...configuration, pin: pinValue(sensor.definition, Object.values(pins)[0]) } : configuration }
      }
      return next
    })
  }
  function choosePin(sensor, name, pin) {
    setGuard({ dirty: true }); setMessage('')
    setDraft(current => ({ ...current, [sensor.serialId]: { ...current[sensor.serialId],
      pins: { ...current[sensor.serialId].pins, [name]: pin },
      configuration: linkedPin(sensor.definition) ? { ...current[sensor.serialId].configuration, pin: pinValue(sensor.definition, pin) } : current[sensor.serialId].configuration } }))
  }
  async function save(event) {
    event.preventDefault()
    if (guard.current.pending || !view.canEdit || stale || conflict) return
    const sensors = Object.values(draft).map(({ serialId, pins, channels, samplingIntervalMs, configuration }) => ({ serialId, pins, channels, samplingIntervalMs, configuration }))
    const pins = sensors.flatMap(sensor => Object.values(sensor.pins).map(pin => String(pin).replace(/^GPIO/, '')))
    const channels = sensors.flatMap(sensor => Object.values(sensor.channels))
    if (!sensors.length || new Set(pins).size !== pins.length || new Set(channels).size !== channels.length) {
      setError('Chọn cảm biến; mỗi GPIO/A0 và mã channel chỉ được dùng một lần.'); return
    }
    setGuard({ pending: true }); setPending(true); setError('')
    try {
      const saved = await api.request(path, { method: 'PUT', retry: false, toast: false,
        body: { expectedRevision: base.jobRevision, expectedConfigurationVersion: base.history[0]?.version ?? 0, sensors } })
      setGuard({ dirty: false })
      setMessage(`Đã lưu phiên bản ${saved.version}. Chưa gửi hoặc áp dụng trên thiết bị.`)
      const fresh = await api.request(path, { toast: false })
      setBase(fresh); replaceData(fresh); onSaved?.()
    } catch (failure) { setError(failure.message); if (failure.status === 409) setConflict(true) }
    finally { setGuard({ pending: false }); setPending(false) }
  }
  return <>
    <ConsultationDraftGuard isDirty={() => guard.current.dirty || guard.current.pending} title="Cấu hình cảm biến chưa lưu" />
    <p>Nút cảm biến {view.sensorNodeCode ?? 'chưa liên kết'} · {view.boardType ?? 'chưa rõ board'} · Phần mềm nhúng {view.firmwareVersion ?? 'chưa báo cáo'}</p>
    <p>Lưu cấu hình chưa cấp quyền thu dữ liệu và chưa xác nhận thiết bị đã áp dụng.</p>
    {view.blockedReason && <p role="status">{view.blockedReason}</p>}
    {!view.canEdit && <p role="status">Chỉ KTV phụ trách trong giai đoạn lắp đặt được lưu cấu hình.</p>}
    {!view.sensors.length && <p>Chưa có số sê-ri cảm biến trong khu vực này.</p>}
    <form className="management-form" style={{ padding: 0 }} onSubmit={save}>
      <fieldset disabled={pending || !view.canEdit}><legend>Cảm biến theo số sê-ri</legend>
        {Object.values(draft).filter(sensor => !view.sensors.some(option => option.serialId === sensor.serialId)).map(sensor =>
          <p key={sensor.serialId}>{sensor.serial ?? sensor.serialId} không còn trong danh sách được chọn.
            <button type="button" className={button} onClick={() => toggle(sensor, false)}>Bỏ số sê-ri khỏi bản nháp</button></p>)}
        {view.sensors.map(sensor => {
          const value = draft[sensor.serialId]
          return <fieldset key={sensor.serialId}><legend>{sensor.name} · {sensor.serial}</legend>
            <p>{sensor.driverCode ?? 'Chưa chọn trình điều khiển'} {sensor.driverVersion}</p>
            {sensor.unavailableReason && <p role="status">{sensor.unavailableReason}</p>}
            <label className="management-check"><input type="checkbox" checked={Boolean(value)} disabled={!sensor.available && !value}
              onChange={event => toggle(sensor, event.target.checked)} />Chọn {sensor.serial}</label>
            {value && sensor.definition && <>
              {sensor.definition.requiredPins.map(pin => <label key={pin}>GPIO / chân {pin}<select required value={value.pins[pin]}
                onChange={event => choosePin(sensor, pin, event.target.value)}>
                {sensor.definition.pinConstraints[pin].map(item => <option key={item} value={String(item)}>{item === 'A0' ? item : 'GPIO ' + item}</option>)}
              </select></label>)}
              {sensor.definition.measurements.map(item => <label key={item.measurementCode}>Kênh đo {item.measurementCode}<input required
                pattern="[A-Za-z][A-Za-z0-9_]{0,99}" value={value.channels[item.measurementCode] ?? ''}
                onChange={event => edit(sensor.serialId, 'channels', { ...value.channels, [item.measurementCode]: event.target.value })} /></label>)}
              <label>Chu kỳ lấy mẫu (ms)<input type="number" required min={2000} max={86400000} step={1} value={value.samplingIntervalMs}
                onChange={event => edit(sensor.serialId, 'samplingIntervalMs', Number(event.target.value))} /></label>
              <SchemaField name="Cấu hình và hiệu chuẩn" schema={linkedPin(sensor.definition)
                ? { ...sensor.definition.configurationSchema, properties: Object.fromEntries(Object.entries(sensor.definition.configurationSchema.properties).filter(([key]) => key !== 'pin')) }
                : sensor.definition.configurationSchema} value={value.configuration}
                change={next => edit(sensor.serialId, 'configuration', next)} />
            </>}
          </fieldset>
        })}
      </fieldset>
      {error && <p role="alert">{error}</p>}{message && <p role="status">{message}</p>}
      {(stale || conflict) && <p role="status">Dữ liệu đã thay đổi hoặc không còn tương thích. Bản nháp được giữ; đóng rồi mở lại để lấy phiên bản mới.</p>}
      <footer><button type="button" className={button} disabled={pending} onClick={close}>Đóng</button>
        <button className={button + ' app-ui-button--primary'} disabled={pending || !view.canEdit || stale || conflict || !Object.keys(draft).length}>Lưu cấu hình phần mềm nhúng</button></footer>
    </form>
    <details><summary>Lịch sử cấu hình ({view.history.length})</summary>
      {view.history.map(item => <section key={item.id}><h3>Phiên bản {item.version} · {getStatusLabel(item.status)}</h3>
        <p>{new Date(item.savedAt).toLocaleString('vi-VN')} · Người lưu #{item.savedByUserId}</p>
        <p style={{ overflowWrap: 'anywhere' }}>SHA-256: {item.payloadHash}</p>
        {item.configuration.sensors.map(sensor => <div key={sensor.serialId}><p>{sensor.serial} · {sensor.driverCode} {sensor.driverVersion} · {sensor.samplingIntervalMs} ms</p>
          <p style={{ overflowWrap: 'anywhere' }}>{JSON.stringify({ pins: sensor.pins, channels: sensor.channels, configuration: sensor.configuration })}</p></div>)}
      </section>)}
    </details>
  </>
}
