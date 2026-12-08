import { useRef, useState } from 'react'
import { api } from '../../services/api'
import { useApiQuery } from '../../services/api/useApiQuery'
import { findInstallationDriver, measurementLabels, useInstallationHardware } from '../../services/api/installationHardware'
import ApiState from './ApiState'
import ManagementDialog from './ManagementDialog'
import DynamicSensorConfiguration from './DynamicSensorConfiguration'
import { SectionCard } from './ui'
import { DeviceIdentifier, shortIdentifier } from './InstallationTests'

const button = 'app-ui-button'
const primary = button + ' app-ui-button--primary'
const label = asset => [asset.name, asset.sku, 'Serial ' + asset.serial].filter(Boolean).join(' · ')
const eligibleForCluster = asset => asset.canConnectSensors ?? (asset.mountedOnUavSerialId != null)

export default function InstallationConnections({ jobId, revision, farmName, zones, selectedZone, replacementGateway,
  replacementSerialId, openReplacement, onCloseReplacement, savedMessage, onSaved }) {
  const path = '/api/installation-jobs/' + jobId + '/field-work/connections'
  const query = useApiQuery(path + ':' + revision, signal => api.request(path, { signal }), true, 8000)
  const [manualDialog, setDialog] = useState(null)
  const [dynamicGateway, setDynamicGateway] = useState(null)
  const view = query.data
  const uavs = view?.assets.filter(asset => asset.kind === 'UAV') ?? []
  const uavGateways = view?.assets.filter(asset => asset.kind === 'UAV_GATEWAY') ?? []
  const clusterGateways = uavGateways.filter(eligibleForCluster)
  const currentRevision = view?.revision ?? revision
  const visibleZones = selectedZone ? zones.filter(zone => String(zone.id) === selectedZone) : zones
  const replacementAsset = openReplacement && view?.canEdit && clusterGateways.length > 0 &&
    view.assets.find(asset => asset.kind === 'SENSOR_GATEWAY' && asset.serial === replacementGateway)
  function cluster(gateway, zone) {
    const current = view.configurations.find(item => item.configuration.sensorGatewaySerialId === gateway.serialId)
    const assigned = new Set(view.configurations.flatMap(item => item.configuration.sensors.map(sensor => sensor.serialId)))
    const available = view.assets.filter(asset => asset.zoneId === zone.id && asset.kind === 'SENSOR' && !asset.existingRental &&
      (!assigned.has(asset.serialId) || current?.configuration.sensors.some(sensor => sensor.serialId === asset.serialId)))
    return { type: 'cluster', gateway, available, current, revision: currentRevision, farmName, zoneName: zone.name,
      preferredSerialId: gateway.serial === replacementGateway ? replacementSerialId : undefined }
  }
  const replacementZone = replacementAsset && zones.find(zone => zone.id === replacementAsset.zoneId)
  const replacementDialog = replacementZone ? cluster(replacementAsset, replacementZone) : null
  const readyReplacement = replacementDialog?.available.some(asset => asset.serialId === replacementSerialId)
  const dialog = manualDialog ?? (readyReplacement ? replacementDialog : null)
  const hardware = useInstallationHardware(dialog?.type === 'cluster')
  function closeDialog(refresh = false) {
    setDialog(null)
    if (openReplacement) onCloseReplacement()
    if (refresh) query.reload()
  }

  return <SectionCard title="Kết nối thiết bị">
    <ApiState vietnamese {...query} />
    {savedMessage && <p role="status">{savedMessage}</p>}
    {openReplacement && view && !readyReplacement &&
      <p role="status">Đang chờ bộ thu cảm biến và vị trí đã xác nhận cho thiết bị thay thế.</p>}
    {view && <>
      {farmName && <h3>{farmName}</h3>}
      {!selectedZone && (uavs.length > 0 || uavGateways.length > 0) && <div>
        <h3>Thiết bị dùng chung cấp nông trại</h3>
        <ul>{uavs.map(uav => <li key={uav.serialId}>{label(uav)}</li>)}
          {uavGateways.map(gateway => {
            const mountedOn = uavs.find(uav => uav.serialId === gateway.mountedOnUavSerialId)
            return <li key={gateway.serialId}>{label(gateway)} · {mountedOn
              ? 'Đã ghi nhận gắn trên ' + mountedOn.serial
              : 'Chưa có cặp UAV trong công việc này'}</li>
          })}</ul>
        {view.canEdit && uavs.length > 0 && uavGateways.length > 0 &&
          <button className={button} type="button" onClick={() => setDialog({ type: 'uav', revision: currentRevision })}>Xác nhận gắn bộ thu UAV</button>}
      </div>}
      {visibleZones.map(zone => {
        const gateways = view.assets.filter(asset => asset.zoneId === zone.id && asset.kind === 'SENSOR_GATEWAY')
        const sensors = view.assets.filter(asset => asset.zoneId === zone.id && asset.kind === 'SENSOR')
        const assigned = new Set(view.configurations.flatMap(item => item.configuration.sensors.map(sensor => sensor.serialId)))
        return <section key={zone.id}>
          <h3>{zone.name}</h3>
          {gateways.length === 0 && <p>Chưa có bộ thu cảm biến đã xác nhận vị trí.</p>}
          {gateways.map(gateway => {
            const configuration = cluster(gateway, zone)
            const current = configuration.current
            return <section key={gateway.serialId} className="app-ui-section-card app-ui-card-body" aria-label={label(gateway)}>
              <h4>{label(gateway)}</h4>
              {gateway.latitude != null && <p>Vị trí bộ thu {gateway.latitude}, {gateway.longitude}</p>}
              {current ? <ConfigurationSummary version={current} /> : <p>Chưa cấu hình.</p>}
              <button type="button" className={button} onClick={() => setDynamicGateway({ gateway, zoneName: zone.name })}>Cấu hình phần mềm thiết bị cảm biến</button>
              {view.canEdit && clusterGateways.length > 0 &&
                <button type="button" className={button} onClick={() => setDialog(configuration)}>
                  {current ? 'Sửa cấu hình' : 'Cấu hình cảm biến'}
                </button>}
            </section>
          })}
          {sensors.some(sensor => !assigned.has(sensor.serialId)) && <><h4>Cảm biến chưa kết nối</h4>
            <ul>{sensors.filter(sensor => !assigned.has(sensor.serialId)).map(sensor =>
              <li key={sensor.serialId}>{label(sensor)} · Chưa liên kết bộ thu cảm biến</li>)}</ul></>}
        </section>
      })}
    </>}
    {dialog && <ConnectionDialog dialog={dialog} path={path} uavs={uavs} hardware={hardware}
      uavGateways={dialog.type === 'cluster' ? clusterGateways : uavGateways} close={closeDialog}
      currentRevision={currentRevision}
      onSaved={message => { closeDialog(); onSaved(message) }} />}
    {dynamicGateway && <DynamicSensorConfiguration jobId={jobId} farmName={farmName} {...dynamicGateway}
      onClose={() => setDynamicGateway(null)} onSaved={query.reload} />}
  </SectionCard>
}

function ConfigurationSummary({ version }) {
  const config = version.configuration
  return <>
    <ul className="installation-connection-status">
    <li>Phiên bản {version.version} đã lưu · {config.wiringValidated && !version.requiresReview ? 'Chân hợp lệ theo catalog' : 'Chưa xác minh đấu nối phần cứng'}</li>
    <li>Bộ thu UAV {version.uavGatewayAcknowledgedAt ? 'đã báo nhận phiên bản' : 'chưa báo nhận'}</li>
    <li>Bộ thu cảm biến {version.sensorGatewayAcknowledgedAt ? 'đã báo nhận phiên bản' : 'chưa báo nhận'}</li>
    <li>Chưa có xác nhận thiết bị đã áp dụng cấu hình.</li>
    </ul>
    {version.requiresReview && <p role="status">Trình điều khiển hoặc profile bo mạch đã đổi. Kiểm tra và lưu phiên bản mới.</p>}
    <p>Bộ thu UAV {config.uavGatewaySerial} · nút {config.nodeCode}</p>
    {config.sensors.length > 0 && <h5>Cảm biến đã kết nối</h5>}
    {config.sensors.length === 0 && <p>Chưa có cảm biến gắn với bộ thu cảm biến này.</p>}
    <ul>{config.sensors.map(sensor => <li key={sensor.serialId}>
      {sensor.sku} · số sê-ri {sensor.serial} · {sensor.latitude}, {sensor.longitude}
      {sensor.driverCode && ' · ' + sensor.driverCode} {sensor.signalPin && ' · ' + sensor.signalPin}
      <ul>{sensor.channels.map(channel => <li key={channel.channelCode}>{channel.measurementCode} · Kênh {channel.channelCode}</li>)}</ul>
    </li>)}</ul>
  </>
}

function ConnectionDialog({ dialog: initialDialog, path, uavs, uavGateways, hardware, close, onSaved, currentRevision }) {
  const [dialog] = useState(initialDialog)
  const existing = dialog.current?.configuration
  const [uav, setUav] = useState('')
  const [uavGateway, setUavGateway] = useState(existing?.uavGatewaySerialId ?? '')
  const [pins, setPins] = useState(() => Object.fromEntries((existing?.sensors ?? []).map(sensor => [sensor.serialId, sensor.signalPin ?? ''])))
  const board = hardware.data?.boards?.find(item => item.code === dialog.gateway?.sensorBoardCode)
  const driverFor = asset => findInstallationDriver(hardware.data?.drivers, asset.driverCode)
  const optionsFor = asset => board?.pins.filter(pin => pin.signal === driverFor(asset)?.signal) ?? []
  const ownerOf = (code, serialId) => dialog.available?.find(asset => asset.serialId !== serialId && pins[asset.serialId] === code)
  const invalid = dialog.available?.some(asset => asset.serialId in pins && asset.driverCode &&
    (!optionsFor(asset).some(pin => pin.code === pins[asset.serialId]) || ownerOf(pins[asset.serialId], asset.serialId)))
  const [pending, setPending] = useState(false)
  const saving = useRef(false)
  const [error, setError] = useState('')
  const pairing = dialog.type === 'uav'
  const soleGateway = !pairing && uavGateways.length === 1 ? uavGateways[0] : null
  const selectedGateway = soleGateway?.serialId ?? uavGateways.find(gateway => String(gateway.serialId) === String(uavGateway))?.serialId ?? ''
  const stale = currentRevision !== dialog.revision
  const [conflict, setConflict] = useState(false)
  const blocked = pending || stale || conflict || invalid || !selectedGateway || (pairing && !uav)
  const title = pairing ? 'Xác nhận gắn bộ thu UAV' : 'Cấu hình cảm biến'
  const sensors = dialog.available ?? []
  const [focusedSensor, setFocusedSensor] = useState(dialog.preferredSerialId ?? sensors[0]?.serialId)
  const focused = sensors.find(asset => asset.serialId === focusedSensor)
  const select = (title, value, setValue, assets) => <label>{title}<select required value={value} onChange={event => setValue(event.target.value)}>
    <option value="">Chọn thiết bị</option>
    {assets.map(asset => <option key={asset.serialId} value={asset.serialId}>{asset.name} · {displaySerial(asset, assets)}</option>)}
  </select></label>

  function toggle(asset, checked) {
    setPins(current => {
      const next = { ...current }
      if (checked) {
        const options = optionsFor(asset)
        const automatic = options.length === 1
        if (automatic && Object.values(current).includes(options[0].code)) return current
        next[asset.serialId] = automatic ? options[0].code : ''
      }
      else delete next[asset.serialId]
      return next
    })
  }

  async function save(event) {
    event.preventDefault()
    if (saving.current || blocked) return
    saving.current = true
    setPending(true)
    setError('')
    try {
      const body = { expectedRevision: dialog.revision, uavGatewaySerialId: Number(selectedGateway) }
      if (pairing) body.uavSerialId = Number(uav)
      else body.sensors = dialog.available.filter(asset => asset.serialId in pins).map(asset => ({
        serialId: asset.serialId,
        ...(asset.driverCode ? { signalPin: pins[asset.serialId] || null } : {}),
      }))
      await api.request(path + (pairing ? '/assign-uav' : '/sensor-gateways/' + dialog.gateway.serialId),
        { method: 'PUT', retry: false, toast: false, body })
      onSaved(pairing ? 'Đã xác nhận gắn bộ thu UAV.' : 'Đã lưu cấu hình kết nối.')
    } catch (failure) {
      if (failure.status === 409 && failure.message?.includes('Nhiệm vụ đã thay đổi')) {
        setConflict(true)
      } else setError(failure.message)
    }
    finally { saving.current = false; setPending(false) }
  }

  const cancel = () => close(stale || conflict)
  return <ManagementDialog title={title} className="installation-connection-dialog" onClose={cancel} closeLabel="Đóng" closeDisabled={pending}>
    <form id="installation-connection-form" className="management-form" noValidate onSubmit={save}>
      {pairing ? select('UAV', uav, setUav, uavs) : <div className="installation-connection-context">
        <p>{[dialog.farmName, dialog.zoneName].filter(Boolean).join(' · ')}</p>
        <strong>{dialog.gateway.name}</strong>
        <DeviceIdentifier label="Số sê-ri bộ thu cảm biến" value={dialog.gateway.serial} />
        {dialog.gateway.existingRental && <p>Các cảm biến đang thuê thuộc phương án giữ nguyên được giữ lại trong cấu hình.</p>}
      </div>}
      {soleGateway ? <div><strong>Bộ thu UAV · {soleGateway.name}</strong>
        <DeviceIdentifier label="Số sê-ri bộ thu UAV" value={soleGateway.serial} /></div>
        : select('UAV Gateway', selectedGateway, setUavGateway, uavGateways)}
      {!pairing && <>
        {hardware.loading && <p role="status">Đang tải cấu hình chân…</p>}
        {dialog.available.some(asset => asset.driverCode) && hardware.error && <p role="alert">Chưa tải được catalog chân. <button type="button" onClick={hardware.reload}>Thử lại</button></p>}
        {board && <div className="installation-pin-capacity">{['ANALOG', 'DIGITAL'].map(signal => {
          const options = board.pins.filter(pin => pin.signal === signal)
          const used = options.filter(pin => ownerOf(pin.code))
          const name = signal === 'ANALOG' ? 'Analog' : 'Digital'
          return <div key={signal}><span>{name}</span> <strong>{used.length}/{options.length}</strong>
            {options.length > 0 && <meter aria-label={'Chân ' + name + ' đã dùng'} min={0} max={options.length} value={used.length} />}
          </div>
        })}</div>}
        {sensors.length > 1 && <label>Cảm biến<select value={focusedSensor} onChange={event => setFocusedSensor(Number(event.target.value))}>
          {sensors.map(asset => <option key={asset.serialId} value={asset.serialId}>
            {asset.name} · {displaySerial(asset, sensors)}{asset.serialId in pins ? ' · ' + (pins[asset.serialId] || 'Đã chọn') : ''}
          </option>)}
        </select></label>}
        {!focused && <p>Chưa có cảm biến đã xác nhận vị trí để cấu hình.</p>}
        {focused && [focused].map(asset => {
          const driver = driverFor(asset)
          const options = optionsFor(asset)
          const selected = asset.serialId in pins
          const automatic = options.length === 1
          const occupiedBy = automatic && ownerOf(options[0].code, asset.serialId)
          return <fieldset className="installation-pin-editor" key={asset.serialId}>
            <legend>{asset.name}</legend>
            <DeviceIdentifier label="Số sê-ri" value={asset.serial} />
            <label className="management-check"><input type="checkbox" checked={selected}
              disabled={pending || !selected && Boolean(occupiedBy || asset.driverCode && !options.length)}
              onChange={event => toggle(asset, event.target.checked)} /> Kết nối cảm biến này</label>
            {occupiedBy && <div><p>{options[0].label} đang được sử dụng.</p>
              <DeviceIdentifier label={occupiedBy.name} value={occupiedBy.serial} /></div>}
            {asset.driverCode && !options.length && <p>Chưa có chân tương thích. Kiểm tra profile bo mạch hoặc tải lại catalog.</p>}
            {selected && <>
              {asset.driverCode ? <>
                {automatic ? <p>Chân tín hiệu · {options[0].label}</p> : <div role="group" aria-label="Chân tín hiệu" className="installation-pin-grid">
                  {options.map(pin => {
                    const owner = ownerOf(pin.code, asset.serialId)
                    const selectedPin = pins[asset.serialId] === pin.code
                    return <div key={pin.code}><button type="button" className={button} aria-pressed={selectedPin}
                      aria-label={pin.label} disabled={pending || Boolean(owner)}
                      onClick={() => setPins(current => ({ ...current, [asset.serialId]: pin.code }))}>
                      <strong>{pin.label}</strong><span>{owner ? 'Đã dùng' : selectedPin ? 'Đang chọn' : 'Còn trống'}</span>
                    </button></div>
                  })}
                </div>}
              </> : <p>SKU legacy · Giữ chức năng đo của hồ sơ.</p>}
            </>}
            <details><summary>Thông tin kỹ thuật</summary>
              {asset.sku && <DeviceIdentifier label="SKU" value={asset.sku} />}
              {dialog.gateway.sensorBoardCode && <p>Bo mạch {board?.label ?? dialog.gateway.sensorBoardCode}</p>}
              {driver && <p>Trình điều khiển {driver.label ?? asset.driverCode}</p>}
              <p>{asset.measurements.map(code => measurementLabels[code] ?? code).join(' · ')}</p>
            </details>
          </fieldset>
        })}
        {board && <details><summary>Thiết bị đang dùng chân</summary>
          {board.pins.filter(pin => ownerOf(pin.code)).map(pin => {
            const owner = ownerOf(pin.code)
            return <DeviceIdentifier key={pin.code} label={pin.label + ' · ' + owner.name} value={owner.serial} />
          })}
          {!board.pins.some(pin => ownerOf(pin.code)) && <p>Chưa có chân được sử dụng.</p>}
        </details>}
      </>}
      {error && <p role="alert">{error}</p>}
    </form>
      <footer>
      {(stale || conflict) && <p role="status">Nhiệm vụ đã thay đổi. Hãy đóng và mở lại cấu hình để xem dữ liệu mới.</p>}
      {invalid && <p role="status">Mỗi cảm biến đã chọn cần một chân tương thích và chưa được dùng.</p>}
      <button type="button" className={button} disabled={pending} onClick={cancel}>Hủy</button>
      <button form="installation-connection-form" className={primary} disabled={blocked}>
        {pairing ? 'Lưu xác nhận gắn' : 'Lưu cấu hình'}
      </button>
      </footer>
  </ManagementDialog>
}

function displaySerial(asset, assets) {
  const compact = shortIdentifier(asset.serial)
  return assets.some(other => other.serial !== asset.serial && shortIdentifier(other.serial) === compact) ? asset.serial : compact
}
