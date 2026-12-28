import { useEffect, useRef, useState } from 'react'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { displayVietnameseTime } from '../../../shared/utils/display'
import ApiState from '../../../shared/components/ApiState'
import { SectionCard } from '../../../shared/ui'
import { setupWriteTimeout } from '../constants/fieldWork.js'
import { measurementLabels, pinLabel, useInstallationHardware } from '../api/installationHardware'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import Icon from '../../../shared/components/Icon'
import { shortIdentifier } from '../../../shared/utils/deviceIdentifier.js'
import { DeviceIdentifier } from '../../../shared/components/DeviceIdentifier.jsx'
import { InventorySampleResults } from './InventorySampleResults'
import { SensorResultMap } from './SensorResultMap.jsx'
import './SampleReadings.css'

export { DeviceIdentifier } from '../../../shared/components/DeviceIdentifier.jsx'
export { shortIdentifier, displaySerial } from '../../../shared/utils/deviceIdentifier.js'
export { measurementGaps } from '../utils/measurementGaps.js'
export { SensorResultMap } from './SensorResultMap.jsx'

const active = ['Prepared', 'Flying', 'Syncing', 'RetryAvailable']

const states = {
  Simulated: 'Dữ liệu mẫu · Không phải kết quả kiểm thử thật',
  Prepared: 'Đã chuẩn bị · Chờ xác nhận bắt đầu bay',
  Flying: 'Đang kiểm thử · Chờ xác nhận kết thúc bay',
  RetryAvailable: 'Đồng bộ thất bại · Có thể đồng bộ lại',
  SyncFailed: 'Đồng bộ thất bại · Cần thực hiện lần bay thử mới',
}

const labels = { Passed: 'Đạt', WaitingForData: 'Chờ dữ liệu', NoData: 'Không nhận dữ liệu',
  InvalidData: 'Dữ liệu không hợp lệ', MissingMeasurements: 'Thiếu dữ liệu đo cùng mẫu' }

const duration = seconds => [Math.floor(seconds / 60), seconds % 60].map(value => String(value).padStart(2, '0')).join(':')

const sensorCount = attempt => attempt.snapshot.sampleDevices ? attempt.results?.length ?? 0
  : attempt.snapshot.configurations.reduce((sum, item) => sum + item.configuration.sensors.length, 0)

const passedCount = attempt => attempt.results?.filter(item => item.status === 'Passed').length ?? 0

const stateLabel = attempt => attempt.state === 'Synchronized'
  ? passedCount(attempt) === sensorCount(attempt) && sensorCount(attempt) > 0 ? 'Kiểm thử đạt' : 'Kiểm thử chưa đạt'
  : attempt.state === 'Syncing' ? attempt.deadlineAt ? 'Đang đồng bộ' : 'Đang chờ kết nối' : states[attempt.state]

function SampleReadings({ attempt, rows, devices = [] }) {
  const catalog = useInstallationHardware(attempt.snapshot.configurations.some(item => !!item.configuration.sensorBoardCode ||
    devices.some(d => d.serialId === item.configuration.sensorGatewaySerialId && d.sensorBoardCode)))
  return attempt.snapshot.zones.map(zone => {
    const groups = attempt.snapshot.configurations.filter(item => item.configuration.zoneId === zone.id)
    if (!groups.length) return null
    return <section className="sample-zone" key={zone.id}>
      <header><h3>{zone.name}</h3><span>Dữ liệu giả lập</span></header>
      {groups.map(item => {
        const gateway = item.configuration
        const board = gateway.sensorBoardCode ?? devices.find(d => d.serialId === gateway.sensorGatewaySerialId)?.sensorBoardCode
        const gatewayRows = rows.filter(row => row.item === item)
        const gatewayName = gatewayRows[0]?.metadata[0]?.gatewayName || gateway.nodeCode || gateway.sensorGatewaySku
        return <div className="sample-gateway" key={item.id}>
          <div className="sample-gateway-title">
            <strong><Icon name="sensor" size={18} />{gatewayName || 'Gateway'}</strong>
            <code>{gateway.sensorGatewaySerial}</code>
          </div>
          <ul className="sample-sensors">{gatewayRows.map(({ sensor, entry, name, metadata }) =>
            <li key={sensor.setupId}>
              <div className="sample-sensor-info">
                <h4>{name || sensor.driverCode}</h4>
                <div className="sample-sensor-meta">
                  <code>Số sê-ri · {sensor.serial}</code>
                  <span>Chân kết nối · {pinLabel(catalog.data?.boards, board, sensor.signalPin || sensor.channels.find(channel => channel.pin)?.pin) || 'Chưa cấu hình'}</span>
                </div>
                <div className="sample-sensor-meta">
                  <span className={entry?.status === 'Passed' ? 'sample-received' : 'sample-pending'}>
                    {entry?.status === 'Passed' ? 'Đã nhận dữ liệu mẫu' : labels[entry?.status] ?? 'Chưa nhận dữ liệu'}
                  </span>
                  <span>Ghi nhận · {displayVietnameseTime(entry?.observations[0]?.measuredAt ?? attempt.preparedAt)}</span>
                </div>
              </div>
              <dl className="sample-measures">
              {sensor.channels.map(channel => {
                const code = channel.measurementCode
                const live = devices.find(d => d.setupId === sensor.setupId && d.serialId === sensor.serialId)
                  ?.latestReadings?.find(r => r.channelCode === channel.channelCode && r.measurementCode === code && r.value != null)
                const id = entry?.target.measurements.find(m => m.measurementCode === code)?.channelId
                const reading = entry?.observations.find(r => r.channelId === id && r.isValid !== false)
                const unit = metadata.find(m => m.id === id)?.unit || (code === 'air_temperature' ? '°C' : '%')
                return <div key={channel.channelCode} data-measure={code}>
                  <dt>{measurementLabels[code] ?? code}</dt>
                  <dd>{live ? live.value.toLocaleString('vi-VN') + ' ' + (live.unit ?? unit)
                    : reading ? reading.value.toLocaleString('vi-VN') + ' ' + unit : 'Chưa có số đo'}</dd>
                  {live && !live.simulated && <dd><small>Dữ liệu thật · {displayVietnameseTime(live.measuredAt)}</small></dd>}
                </div>
              })}
              </dl>
            </li>)}</ul>
        </div>
      })}
    </section>
  })
}

export default function InstallationTests({ activeTab = true, jobId, revision, canWork, canCreateSample, onSampleSaved, requiresMount, farmName, farmBoundary, activeSensors, onRemediate, onReport, field }) {
  const path = '/api/installation-jobs/' + jobId + '/field-work/tests'
  // An unmounted Pi cannot start a flight. Keep checking existing attempts and resume on mounting.
  const query = useApiQuery(path, signal => api.request(path, { signal, toast: false, ...(canCreateSample && { timeout: setupWriteTimeout }) }), true, 3000,
    { paused: !activeTab, stopOnEmptyList: requiresMount, keepDataOnReload: canCreateSample })
  const [confirmSample, setConfirmSample] = useState(false)
  const [selected, setSelected] = useState('')
  const [history, setHistory] = useState(false)
  const [location, setLocation] = useState(null)
  const [now, setNow] = useState(Date.now)
  const [error, setError] = useState('')
  const [pending, setPending] = useState(false)
  const submitting = useRef(false)
  const operation = useRef(null)
  const attempts = Array.isArray(query.data) ? query.data : []
  const attempt = attempts.find(item => String(item.id) === selected) ?? attempts[0]
  const latest = attempt?.id === attempts[0]?.id
  const result = attempt?.results
  const simulated = attempt?.state === 'Simulated'
  const stale = simulated && latest && (field ? field.samplePreviewId !== attempt.id : attempt.resultCurrent === false)
  const passed = result?.filter(item => item.status === 'Passed').length ?? 0
  const total = attempt ? sensorCount(attempt) : 0
  const deadline = attempt?.deadlineAt
  const canPrepare = canWork && !requiresMount && latest && (!attempt || !active.includes(attempt.state) ||
    (attempt.state === 'RetryAvailable' && attempt.fromCurrentTrip === false))
  const canRetry = canWork && latest && attempt?.state === 'RetryAvailable' && attempt.fromCurrentTrip !== false && attempt.retriesUsed < 3

  useEffect(() => {
    if (!deadline) return
    const update = () => setNow(Date.now())
    update()
    const id = setInterval(update, 1000)
    return () => clearInterval(id)
  }, [deadline])

  const remaining = deadline ? Math.max(0, Math.ceil((Date.parse(deadline) - now) / 1000)) : null
  const syncStart = attempt?.requests?.at(-1)?.startedAt
  const maximum = deadline && syncStart ? Math.max(0, Math.round((Date.parse(deadline) - Date.parse(syncStart)) / 1000)) : null
  const refreshedDeadline = useRef(null)
  const reload = query.reload
  useEffect(() => {
    if (remaining !== 0 || !latest || refreshedDeadline.current === deadline) return
    refreshedDeadline.current = deadline
    reload()
  }, [deadline, latest, remaining, reload])

  const sandbox = import.meta.env.MODE === 'installation-sandbox'
  const mockAvailable = sandbox && canWork && !requiresMount && latest && Array.isArray(query.data) &&
    !query.error && (!attempt || ['Prepared', 'Syncing'].includes(attempt.state))

  const sampleAvailable = !sandbox && canCreateSample && canWork && latest && Array.isArray(query.data) &&
    !query.error && (!attempt || attempt.fromCurrentTrip === false || stale)

  async function createSamples() {
    if (!(mockAvailable || (sampleAvailable && confirmSample)) || submitting.current) return
    submitting.current = true
    setPending(true)
    setError('')
    try {
      if (sandbox) {
        await api.request(path + '/mock', { method: 'POST', body: { expectedRevision: revision }, toast: false, retry: false })
      } else {
        const action = path + '/sample:' + revision + ':' + (attempt?.id ?? '')
        if (operation.current?.action !== action) operation.current = { action, id: crypto.randomUUID() }
        const saved = await api.request(path + '/sample', {
          method: 'POST', body: { expectedRevision: revision, executionId: operation.current.id },
          timeout: setupWriteTimeout, toast: false, retry: false,
        })
        query.replaceData([saved, ...attempts.filter(row => row.id !== saved.id)])
        setSelected('')
        onSampleSaved?.()
      }
    } catch (failure) {
      setError(failure.message)
    } finally {
      submitting.current = false
      setPending(false)
      setConfirmSample(false)
      query.reload()
    }
  }

  async function submit(retry) {
    if (submitting.current || (retry ? !canRetry : !canPrepare)) return
    submitting.current = true
    setPending(true)
    setError('')
    const endpoint = retry ? path + '/' + attempt.id + '/retry' : path
    const action = retry ? endpoint + ':' + attempt.retriesUsed : endpoint + ':' + (attempts[0]?.id ?? '')
    if (operation.current?.action !== action) operation.current = { action, id: crypto.randomUUID() }
    try {
      await api.request(endpoint, { method: 'POST', retry: false, toast: false,
        body: retry ? { requestId: operation.current.id } : { executionId: operation.current.id, expectedRevision: revision } })
      operation.current = null
      setSelected('')
      query.reload()
    } catch (failure) {
      setError(failure.message)
    } finally {
      submitting.current = false
      setPending(false)
    }
  }

  const status = attempt?.state === 'Syncing'
    ? deadline ? 'Đang đồng bộ' : attempt.retriesUsed > 0
      ? 'Đang chờ Raspberry Pi xử lý yêu cầu đồng bộ lại' : 'Đang chờ Raspberry Pi kết nối Internet và bắt đầu đồng bộ'
    : attempt?.state === 'RetryAvailable' && attempt.fromCurrentTrip === false
      ? 'Đồng bộ thất bại ở chuyến trước'
    : attempt?.state === 'Synchronized'
      ? stateLabel(attempt)
      : states[attempt?.state]
  const controls = <div className="app-ui-actions">
    {(mockAvailable || sampleAvailable) && <button type="button" className="app-ui-button app-ui-button--primary" disabled={pending}
      onClick={sandbox ? createSamples : () => setConfirmSample(true)}>{pending ? 'Đang tạo dữ liệu mẫu…' : 'Tạo dữ liệu mẫu'}</button>}
    {canPrepare && query.data != null && !sandbox && <button type="button" className={'app-ui-button' + (result && total > 0 && passed === total ? '' : ' app-ui-button--primary')} disabled={pending}
      onClick={() => submit(false)}>{result && total > 0 && passed === total ? 'Kiểm thử lại toàn nông trại' : 'Chuẩn bị lần kiểm thử toàn nông trại'}</button>}
    {canRetry && <button type="button" className="app-ui-button app-ui-button--primary" disabled={pending}
      onClick={() => submit(true)}>Đồng bộ lại (lần {attempt.retriesUsed + 1}/3)</button>}
  </div>
  const received = attempt?.receivedSensors ?? 0
  const allPassed = total > 0 && passed === total && Boolean(result)
  const waiting = attempt?.state === 'Syncing' && !deadline
  const rows = attempt?.snapshot.configurations.flatMap(item => item.configuration.sensors.map(sensor => {
    const zone = attempt.snapshot.zones.find(candidate => candidate.id === item.configuration.zoneId)
    const metadata = (attempt.snapshot.channels ?? []).filter(channel => channel.configurationId === item.id && channel.serialId === sensor.serialId)
    return { item, sensor, zone, metadata, name: metadata.find(channel => channel.deviceName)?.deviceName ?? sensor.sku,
      entry: result?.find(row => row.target.setupId === sensor.setupId) }
  })) ?? []
  const failed = rows.filter(row => row.entry && row.entry.status !== 'Passed')
  function ambiguousIdentifier(value, getValue) {
    if (!value) return false
    const short = shortIdentifier(value)
    return rows.some(row => {
      const candidate = getValue(row)
      return candidate && candidate !== value && shortIdentifier(candidate) === short
    })
  }
  function deviceRow({item, sensor, zone, metadata, name, entry}, needsCheck) {
    const validLocation = Number.isFinite(sensor.latitude) && Number.isFinite(sensor.longitude) &&
      Math.abs(sensor.latitude) <= 90 && Math.abs(sensor.longitude) <= 180
    const gateway = item.configuration.sensorGatewaySerial
    return <li key={sensor.setupId}>
      <div className="installation-test-device-header">
        <div className="installation-test-device-heading">
          <strong>{name || 'Cảm biến'}</strong>
          <span className={needsCheck ? 'installation-test-needs-check' : undefined}>{labels[entry?.status] ?? 'Chưa đánh giá'}</span>
          {zone?.name && <span>{zone.name}</span>}
        </div>
        {needsCheck && validLocation && <button type="button" className="app-ui-button" onClick={() =>
          setLocation({ sensor, zone, name, farmBoundary, reason: labels[entry?.status], gateway: item.configuration.sensorGatewaySerial })}>Xem vị trí</button>}
        {needsCheck && canWork && latest && attempt.state === 'Synchronized' && attempt.fromCurrentTrip !== false && activeSensors.has(sensor.serialId) &&
          !attempt.remediations?.some(item => item.serialId === sensor.serialId && (item.action !== 'unresolved' || item.confirmedDamaged)) &&
          <button type="button" className="app-ui-button" onClick={() => onRemediate({ attemptId: attempt.id, number: attempt.number,
            farmName: attempt.snapshot.farmName, sensor, zone, name, gateway })}>Xử lý sự cố</button>}
      </div>
      <DeviceIdentifier label="Số sê-ri" value={sensor.serial} ambiguous={ambiguousIdentifier(sensor.serial, row => row.sensor.serial)} />
      <DeviceIdentifier label="Bộ thu dữ liệu cảm biến" value={gateway}
        ambiguous={ambiguousIdentifier(gateway, row => row.item.configuration.sensorGatewaySerial)} />
      {entry && <ul>{sensor.channels.map(channel => {
        const measurement = entry.target.measurements.find(row => row.measurementCode === channel.measurementCode)
        const reading = entry.observations.filter(row => row.channelId === measurement?.channelId && row.isValid !== false).at(-1)
        const unit = metadata.find(row => row.id === measurement?.channelId)?.unit
        return <li key={channel.channelCode}>{measurementLabels[channel.measurementCode] ?? channel.measurementCode}
          {' · '}{reading ? [reading.value, unit].filter(value => value != null).join(' ') : 'Chưa có số đo hợp lệ'}</li>
      })}</ul>}
    </li>
  }
  return <SectionCard title="Kiểm thử lắp đặt" description={requiresMount
    ? 'Cần ghép Raspberry Pi với UAV trước khi chuẩn bị kiểm thử bay.' : undefined} className="installation-test-panel" actions={attempt && <>
    <button type="button" className="app-ui-button" onClick={() => setHistory(true)}>Xem lịch sử kiểm thử</button>
    {!latest && <button type="button" className="app-ui-button" onClick={() => setSelected('')}>Về lần mới nhất</button>}
  </>}>
    <ApiState vietnamese {...query} />
    {sandbox && <p>
      Mô phỏng kiểm thử toàn nông trại với 4 cảm biến DHT11. Dữ liệu chỉ lưu trong cơ sở dữ liệu thử nghiệm.
    </p>}
    {confirmSample && <ManagementDialog className="sample-confirm" title="Tạo dữ liệu mẫu"
      description={[`Công việc #${jobId}`, farmName || attempt?.snapshot.farmName].filter(Boolean).join(' · ')}
      closeLabel="Đóng" closeDisabled={pending} onClose={() => !pending && setConfirmSample(false)}>
      <div className="sample-confirm-body">
        <p>Hệ thống sẽ tạo và lưu một lượt kiểm thử mô phỏng theo cấu hình cảm biến đã lưu của công việc này. Khi chưa lắp đặt, Development có thể mô phỏng từ thiết bị đã cấp phát mà không tạo vị trí, chân nối hay xác thực phần cứng.</p>
        <div className="sample-confirm-note">
          <Icon name="sensor" size={20} />
          <div><strong>Dữ liệu cảm biến giả lập</strong>
            <p>Bạn có thể dùng số đo để lập và gửi báo cáo cho quản trị viên. Dữ liệu này không chứng minh UAV đã bay hoặc được cấp quyền vận hành.</p>
          </div>
        </div>
        <div className="sample-confirm-note sample-confirm-payment">
          <Icon name="info" size={20} />
          <div><strong>Lưu ý về thanh toán</strong>
            <p>Tạo dữ liệu mẫu không phát sinh giao dịch. Nếu bật nghiệm thu mẫu trên Development, chủ trại vẫn có thể thanh toán bằng <b>tiền thật</b>.</p>
          </div>
        </div>
      </div>
      <footer>
        <button type="button" className="app-ui-button" disabled={pending} onClick={() => setConfirmSample(false)}>Hủy</button>
        <button type="button" className="app-ui-button app-ui-button--primary" disabled={pending || !sampleAvailable}
          onClick={createSamples}>{pending ? 'Đang lưu…' : 'Tạo và lưu vào công việc'}</button>
      </footer>
    </ManagementDialog>}
    {error && <p role="alert">{error}</p>}
    {query.data != null && !attempt && <p>Chưa có lần kiểm thử.</p>}
    {!attempt && <><p>{farmName}</p>{controls}</>}
    {attempt && <>
      <p className="installation-test-attempt">Lần {attempt.number} · {attempt.snapshot.farmName}
        {' · '}{displayVietnameseTime(attempt.flightStartedAt ?? attempt.preparedAt)}{!latest && ' · Đang xem lịch sử'}</p>
      {attempt.snapshot.isPartial && <p>Lần thử một phần chỉ xác nhận các thiết bị đã cấu hình. Cần kiểm thử toàn nông trại trước khi báo cáo hoàn thành.</p>}
      <div className={simulated ? 'installation-test-overview sample-overview' : 'installation-test-overview'}>
      <div className="installation-test-status-column">
      <h3 className="installation-test-status" role="status">{(allPassed || waiting || simulated) && <Icon name={allPassed && !simulated ? 'check' : 'sensor'} size={20} />}
        {waiting && attempt.retriesUsed === 0 ? 'Đang chờ kết nối' : status}</h3>
      {waiting && attempt.retriesUsed === 0 && <p>Kiểm tra Wi-Fi hoặc hotspot của Raspberry Pi.</p>}
      {deadline && <div className="installation-test-timing"><strong role="timer">{duration(remaining)}</strong>
        <span>Thời gian còn lại{maximum != null && ' · Tối đa ' + duration(maximum)}</span></div>}
      {['RetryAvailable', 'SyncFailed'].includes(attempt.state) && <p>Kiểm tra kết nối Internet.</p>}
      {allPassed && latest && !stale && attempt.resultCurrent !== false &&
        <button type="button" className="app-ui-button app-ui-button--primary" onClick={onReport}>Chuyển sang báo cáo</button>}
      {stale && <p className="test-config-changed">Cấu hình đã thay đổi. Vui lòng tạo lại dữ liệu mẫu.</p>}
      {attempt.state === 'Synchronized' && latest && attempt.resultCurrent === false &&
        <p className="test-config-changed">Đã có thay đổi sau lần thử. Kiểm thử lại toàn nông trại để xác nhận cấu hình hiện tại.</p>}
      </div>
      <div className="installation-test-metrics">
      {attempt.state === 'Syncing' && <><p>Đã nhận dữ liệu từ <strong>{received}/{total}</strong> cảm biến.</p>
        <progress aria-label="Tiến độ nhận dữ liệu" value={received} max={total || 1} /></>}
      {!result && (deadline || attempt.retriesUsed > 0 || ['RetryAvailable', 'SyncFailed'].includes(attempt.state)) &&
        <p>Đã dùng {attempt.retriesUsed}/3 lượt đồng bộ lại · Còn {3 - attempt.retriesUsed} lượt</p>}
      {result && !stale && <><p className="installation-test-count"><strong>{passed}/{total}</strong> {simulated ? 'cảm biến nhận dữ liệu mẫu' : 'đạt'}{!allPassed && <span className="installation-test-needs-check"> · {total - passed} chưa đạt</span>}</p>
        <progress aria-label={simulated ? 'Tỷ lệ cảm biến nhận dữ liệu mẫu' : 'Tỷ lệ cảm biến đạt'} value={passed} max={total || 1} /></>}
      {!failed.length && controls}
      </div>
      </div>
      {failed.length > 0 && <section><h3>Thiết bị cần kiểm tra</h3>
        <ul className="installation-test-sensors">{failed.map(row => deviceRow(row, true))}</ul></section>}
      {simulated ? !stale && (attempt.snapshot.sampleDevices ? <InventorySampleResults test={attempt} /> : <SampleReadings attempt={attempt} rows={rows} devices={latest ? field?.devices : undefined} />) :
      attempt.snapshot.zones.map(zone => <details className="installation-test-zone" key={attempt.id + ':' + zone.id}>
        <summary>{zone.name}{result && ' · ' + rows.filter(row => row.zone?.id === zone.id && row.entry?.status === 'Passed').length
          + '/' + rows.filter(row => row.zone?.id === zone.id).length + ' đạt'}</summary>
        <ul className="installation-test-sensors">{rows.filter(row => row.zone?.id === zone.id &&
          (!result || row.entry?.status === 'Passed')).map(row => deviceRow(row, false))}</ul>
      </details>)}
      {failed.length > 0 && controls}
    </>}
    {history && <ManagementDialog title="Lịch sử kiểm thử" className="test-history" closeLabel="Đóng" onClose={() => setHistory(false)}>
      <ul className="installation-test-history-list">{attempts.map((item, index) => {
        const sample = item.state === 'Simulated'
        const passed = passedCount(item)
        const total = sensorCount(item)
        const tone = sample ? 'sample' : item.state === 'Synchronized' && passed === total && total > 0 ? 'success' : 'pending'
        return <li key={item.id}>
          <button type="button" aria-current={item.id === attempt?.id ? 'true' : undefined}
            onClick={() => { setSelected(index ? String(item.id) : ''); setHistory(false) }}>
            <span className="test-history__heading">
              <strong>Lần {item.number}</strong>
              {index === 0 && <span>Mới nhất</span>}
              <time>{displayVietnameseTime(item.flightStartedAt ?? item.preparedAt)}</time>
            </span>
            <span className="test-history__result">
              <span data-tone={tone}>{sample ? 'Dữ liệu mẫu' : stateLabel(item)}</span>
              {item.results ? <span><strong>{passed}/{total}</strong> {sample ? 'cảm biến có dữ liệu mẫu' : 'cảm biến đạt'}</span>
                : <span>{item.retriesUsed}/3 lượt đồng bộ lại</span>}
            </span>
            <Icon name="chevron" size={18} />
          </button>
        </li>
      })}</ul>
      {attempts.some(item => item.state === 'Simulated') && <p className="test-history__note">
        Dữ liệu mẫu không phải là kết quả kiểm thử thật.
      </p>}
    </ManagementDialog>}
    {location && <SensorResultMap location={location} onClose={() => setLocation(null)} />}
  </SectionCard>
}
