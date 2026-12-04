import { useState } from 'react'
import { api } from '../../services/api'
import { useApiQuery } from '../../services/api/useApiQuery'
import { measurementLabels, useInstallationHardware } from '../../services/api/installationHardware'
import ApiState from './ApiState'
import ManagementDialog from './ManagementDialog'
import { SectionCard } from './ui'

const button = 'app-ui-button'
const primary = button + ' app-ui-button--primary'
const label = asset => [asset.name, asset.sku, 'Serial ' + asset.serial].filter(Boolean).join(' · ')

export default function InstallationConnections({ jobId, revision, farmName, zones, selectedZone, onSaved }) {
  const path = '/api/installation-jobs/' + jobId + '/field-work/connections'
  const query = useApiQuery(path + ':' + revision, signal => api.request(path, { signal }), true, 8000)
  const [dialog, setDialog] = useState(null)
  const hardware = useInstallationHardware(dialog?.type === 'cluster')
  const view = query.data
  const uavs = view?.assets.filter(asset => asset.kind === 'UAV') ?? []
  const uavGateways = view?.assets.filter(asset => asset.kind === 'UAV_GATEWAY') ?? []
  const visibleZones = selectedZone ? zones.filter(zone => String(zone.id) === selectedZone) : zones

  return <SectionCard title="Kết nối thiết bị">
    <ApiState vietnamese {...query} />
    {view && <>
      {farmName && <h3>{farmName}</h3>}
      {!selectedZone && (uavs.length > 0 || uavGateways.length > 0) && <div>
        <h3>Thiết bị dùng chung cấp Farm</h3>
        <ul>{uavs.map(uav => <li key={uav.serialId}>{label(uav)}</li>)}
          {uavGateways.map(gateway => {
            const mountedOn = uavs.find(uav => uav.serialId === gateway.mountedOnUavSerialId)
            return <li key={gateway.serialId}>{label(gateway)} · {mountedOn
              ? 'Đã ghi nhận gắn trên ' + mountedOn.serial
              : 'Chưa có cặp UAV trong công việc này'}</li>
          })}</ul>
        {view.canEdit && uavs.length > 0 && uavGateways.length > 0 &&
          <button className={button} type="button" onClick={() => setDialog({ type: 'uav', revision })}>Xác nhận gắn UAV Gateway</button>}
      </div>}
      {visibleZones.map(zone => {
        const gateways = view.assets.filter(asset => asset.zoneId === zone.id && asset.kind === 'SENSOR_GATEWAY')
        const sensors = view.assets.filter(asset => asset.zoneId === zone.id && asset.kind === 'SENSOR')
        const assigned = new Set(view.configurations.flatMap(item => item.configuration.sensors.map(sensor => sensor.serialId)))
        return <section key={zone.id}>
          <h3>{zone.name}</h3>
          {gateways.length === 0 && <p>Chưa có Sensor Gateway đã xác nhận vị trí.</p>}
          {gateways.map(gateway => {
            const current = view.configurations.find(item => item.configuration.sensorGatewaySerialId === gateway.serialId)
            const available = sensors.filter(asset => !assigned.has(asset.serialId) ||
              current?.configuration.sensors.some(sensor => sensor.serialId === asset.serialId))
            return <section key={gateway.serialId} className="app-ui-section-card app-ui-card-body" aria-label={label(gateway)}>
              <h4>{label(gateway)}</h4>
              {gateway.latitude != null && <p>Vị trí gateway {gateway.latitude}, {gateway.longitude}</p>}
              {current ? <ConfigurationSummary version={current} /> : <p>Chưa cấu hình.</p>}
              {view.canEdit && uavGateways.length > 0 &&
                <button type="button" className={button} onClick={() => setDialog({ type: 'cluster', gateway, available, current, revision, farmName, zoneName: zone.name })}>
                  {current ? 'Sửa cấu hình' : 'Cấu hình cảm biến'}
                </button>}
            </section>
          })}
          {sensors.some(sensor => !assigned.has(sensor.serialId)) && <><h4>Cảm biến chưa kết nối</h4>
            <ul>{sensors.filter(sensor => !assigned.has(sensor.serialId)).map(sensor =>
              <li key={sensor.serialId}>{label(sensor)} · Chưa liên kết Sensor Gateway</li>)}</ul></>}
        </section>
      })}
    </>}
    {dialog && <ConnectionDialog {...{ dialog, path, uavs, uavGateways, hardware }} close={() => setDialog(null)}
      onSaved={() => { setDialog(null); query.reload(); onSaved() }} />}
  </SectionCard>
}

function ConfigurationSummary({ version }) {
  const config = version.configuration
  return <>
    <ul className="installation-connection-status">
    <li>Phiên bản {version.version} đã lưu · {config.wiringValidated && !version.requiresReview ? 'Chân hợp lệ theo catalog' : 'Chưa xác minh đấu nối phần cứng'}</li>
    <li>UAV Gateway {version.uavGatewayAcknowledgedAt ? 'đã báo nhận phiên bản' : 'chưa báo nhận'}</li>
    <li>Sensor Gateway {version.sensorGatewayAcknowledgedAt ? 'đã báo nhận phiên bản' : 'chưa báo nhận'}</li>
    <li>Chưa có xác nhận thiết bị đã áp dụng cấu hình.</li>
    </ul>
    {version.requiresReview && <p role="status">Driver hoặc profile board đã đổi. Kiểm tra và lưu phiên bản mới.</p>}
    <p>UAV Gateway {config.uavGatewaySerial} · Node {config.nodeCode}</p>
    {config.sensors.length > 0 && <h5>Cảm biến đã kết nối</h5>}
    {config.sensors.length === 0 && <p>Chưa có cảm biến gắn với Sensor Gateway này.</p>}
    <ul>{config.sensors.map(sensor => <li key={sensor.serialId}>
      {sensor.sku} · Serial {sensor.serial} · {sensor.latitude}, {sensor.longitude}
      {sensor.driverCode && ' · ' + sensor.driverCode} {sensor.signalPin && ' · ' + sensor.signalPin}
      <ul>{sensor.channels.map(channel => <li key={channel.channelCode}>{channel.measurementCode} · Kênh {channel.channelCode}</li>)}</ul>
    </li>)}</ul>
  </>
}

function ConnectionDialog({ dialog, path, uavs, uavGateways, hardware, close, onSaved }) {
  const existing = dialog.current?.configuration
  const [uav, setUav] = useState('')
  const [uavGateway, setUavGateway] = useState(existing?.uavGatewaySerialId ?? '')
  const [pins, setPins] = useState(() => Object.fromEntries((existing?.sensors ?? []).map(sensor => [sensor.serialId, sensor.signalPin ?? ''])))
  const board = hardware.data?.boards?.find(item => item.code === dialog.gateway?.sensorBoardCode)
  const driverFor = asset => hardware.data?.drivers?.find(item => item.code === asset.driverCode)
  const optionsFor = asset => board?.pins.filter(pin => pin.signal === driverFor(asset)?.signal) ?? []
  const ownerOf = (code, serialId) => dialog.available?.find(asset => asset.serialId !== serialId && pins[asset.serialId] === code)
  const invalid = dialog.available?.some(asset => asset.serialId in pins && asset.driverCode &&
    (!optionsFor(asset).some(pin => pin.code === pins[asset.serialId]) || ownerOf(pins[asset.serialId], asset.serialId)))
  const [pending, setPending] = useState(false)
  const [error, setError] = useState('')
  const pairing = dialog.type === 'uav'
  const title = pairing ? 'Xác nhận gắn UAV Gateway' : 'Cấu hình cảm biến theo Sensor Gateway'
  const select = (title, value, setValue, assets) => <label>{title}<select required value={value} onChange={event => setValue(event.target.value)}>
    <option value="">Chọn serial</option>
    {assets.map(asset => <option key={asset.serialId} value={asset.serialId}>{label(asset)}</option>)}
  </select></label>

  function toggle(asset, checked) {
    setPins(current => {
      const next = { ...current }
      if (checked) {
        const options = optionsFor(asset)
        const automatic = driverFor(asset)?.signal === 'ANALOG' && options.length === 1
        if (automatic && Object.values(current).includes(options[0].code)) return current
        next[asset.serialId] = automatic ? options[0].code : ''
      }
      else delete next[asset.serialId]
      return next
    })
  }

  async function save(event) {
    event.preventDefault()
    if (pending || invalid || !uavGateway || pairing && !uav) return
    setPending(true)
    setError('')
    try {
      const body = { expectedRevision: dialog.revision, uavGatewaySerialId: Number(uavGateway) }
      if (pairing) body.uavSerialId = Number(uav)
      else body.sensors = dialog.available.filter(asset => asset.serialId in pins).map(asset => ({
        serialId: asset.serialId,
        ...(asset.driverCode ? { signalPin: pins[asset.serialId] || null } : {}),
      }))
      await api.request(path + (pairing ? '/assign-uav' : '/sensor-gateways/' + dialog.gateway.serialId),
        { method: 'PUT', retry: false, body })
      onSaved()
    } catch (failure) { setError(failure.message) }
    finally { setPending(false) }
  }

  return <ManagementDialog title={title} className="installation-connection-dialog" onClose={close} closeLabel="Đóng" closeDisabled={pending}>
    <form id="installation-connection-form" className="management-form" noValidate onSubmit={save}>
      {pairing ? select('UAV', uav, setUav, uavs) : <p>{label(dialog.gateway)}</p>}
      {select('UAV Gateway', uavGateway, setUavGateway, uavGateways)}
      {!pairing && <>
        <p>{[dialog.farmName, dialog.zoneName].filter(Boolean).join(' · ')}</p>
        {dialog.gateway.sensorBoardCode && <p>Board {board?.label ?? dialog.gateway.sensorBoardCode}</p>}
        {dialog.available.some(asset => asset.driverCode) && hardware.error && <p role="alert">Chưa tải được catalog chân. <button type="button" onClick={hardware.reload}>Thử lại</button></p>}
        {board && <ul className="installation-connection-status">{['ANALOG', 'DIGITAL'].map(signal => {
          const options = board.pins.filter(pin => pin.signal === signal)
          const used = options.filter(pin => ownerOf(pin.code))
          return <li key={signal}>{signal === 'ANALOG' ? 'Analog' : 'Digital'} · {used.length}/{options.length} chân đã dùng
            <ul><li>Còn trống · {options.filter(pin => !ownerOf(pin.code)).map(pin => pin.label).join(', ') || 'Không còn'}</li>
              <li>Đã dùng · {used.map(pin => pin.label + ' (' + ownerOf(pin.code).serial + ')').join(', ') || 'Chưa có'}</li></ul>
          </li>
        })}</ul>}
        {dialog.available.map(asset => {
          const driver = driverFor(asset)
          const options = optionsFor(asset)
          const selected = asset.serialId in pins
          const analog = driver?.signal === 'ANALOG' && options.length === 1
          const occupiedBy = analog && ownerOf(options[0].code, asset.serialId)
          return <fieldset key={asset.serialId}>
            <legend>{label(asset)}</legend>
            <label className="management-check"><input type="checkbox" checked={selected}
              disabled={pending || !selected && Boolean(occupiedBy || asset.driverCode && !options.length)}
              onChange={event => toggle(asset, event.target.checked)} /> Kết nối cảm biến này</label>
            {occupiedBy && <p>{options[0].label} đang dùng bởi serial {occupiedBy.serial}. Chọn Sensor Gateway khác.</p>}
            {asset.driverCode && !options.length && <p>Chưa có chân tương thích. Kiểm tra profile board hoặc tải lại catalog.</p>}
            {selected && <>
              {asset.driverCode ? <>
                <p>Driver {driver?.label ?? asset.driverCode}</p>
                {analog ? <p>Chân tín hiệu · {options[0].label}</p> : <label>Chân tín hiệu<select value={pins[asset.serialId] ?? ''}
                  onChange={event => setPins(current => ({ ...current, [asset.serialId]: event.target.value }))}>
                  <option value="">Chọn chân</option>
                  {options.map(pin => {
                    const owner = ownerOf(pin.code, asset.serialId)
                    return <option key={pin.code} value={pin.code} disabled={Boolean(owner)}>{pin.label}{owner && ' · Đang dùng bởi ' + owner.serial}</option>
                  })}
                </select></label>}
              </> : <p>SKU legacy · Giữ chức năng đo của hồ sơ.</p>}
            </>}
            <p>{asset.measurements.map(code => measurementLabels[code] ?? code).join(' · ')}</p>
          </fieldset>
        })}
      </>}
      {error && <p role="alert">{error}</p>}
    </form>
      <footer>
      {invalid && <p role="status">Mỗi cảm biến đã chọn cần một chân tương thích và chưa được dùng.</p>}
      <button type="button" className={button} disabled={pending} onClick={close}>Hủy</button>
      <button form="installation-connection-form" className={primary} disabled={pending || invalid || !uavGateway || pairing && !uav}>
        {pairing ? 'Lưu xác nhận gắn' : 'Lưu cấu hình'}
      </button>
      </footer>
  </ManagementDialog>
}
