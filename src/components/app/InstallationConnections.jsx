import { useState } from 'react'
import { api } from '../../services/api'
import { useApiQuery } from '../../services/api/useApiQuery'
import { useInstallationHardware } from '../../services/api/installationHardware'
import ApiState from './ApiState'
import ManagementDialog from './ManagementDialog'
import { SectionCard } from './ui'

const button = 'app-ui-button'
const primary = button + ' app-ui-button--primary'
const label = asset => [asset.name, asset.sku, 'Serial ' + asset.serial].filter(Boolean).join(' · ')

export default function InstallationConnections({ jobId, revision, zones, selectedZone, onSaved }) {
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
                <button type="button" className={button} onClick={() => setDialog({ type: 'cluster', gateway, available, current, revision })}>
                  {current ? 'Sửa cấu hình' : 'Cấu hình cảm biến'}
                </button>}
            </section>
          })}
          {sensors.filter(sensor => !assigned.has(sensor.serialId)).map(sensor =>
            <p key={sensor.serialId}>{label(sensor)} · Chưa liên kết Sensor Gateway</p>)}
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
    <p>Phiên bản {version.version} đã lưu · {config.wiringValidated && !version.requiresReview ? 'Chân hợp lệ theo catalog' : 'Chưa xác minh đấu nối phần cứng'}</p>
    {version.requiresReview && <p role="status">Driver hoặc profile board đã đổi. Kiểm tra và lưu phiên bản mới.</p>}
    <p>UAV Gateway {config.uavGatewaySerial} · Node {config.nodeCode}</p>
    <p>UAV Gateway {version.uavGatewayAcknowledgedAt ? 'đã báo nhận phiên bản' : 'chưa báo nhận'} ·
      {' '}Sensor Gateway {version.sensorGatewayAcknowledgedAt ? 'đã báo nhận phiên bản' : 'chưa báo nhận'}</p>
    <p>Chưa có xác nhận thiết bị đã áp dụng cấu hình.</p>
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
  const [sensors, setSensors] = useState(() => Object.fromEntries((existing?.sensors ?? []).map(sensor =>
    [sensor.serialId, Object.fromEntries(sensor.channels.map(channel => [channel.measurementCode, channel.channelCode]))])))
  const [pins, setPins] = useState(() => Object.fromEntries((existing?.sensors ?? []).map(sensor => [sensor.serialId, sensor.signalPin ?? ''])))
  const board = hardware.data?.boards?.find(item => item.code === dialog.gateway?.sensorBoardCode)
  const [pending, setPending] = useState(false)
  const [error, setError] = useState('')
  const pairing = dialog.type === 'uav'
  const title = pairing ? 'Xác nhận gắn UAV Gateway' : 'Cấu hình cảm biến theo Sensor Gateway'
  const select = (title, value, setValue, assets) => <label>{title}<select required value={value} onChange={event => setValue(event.target.value)}>
    <option value="">Chọn serial</option>
    {assets.map(asset => <option key={asset.serialId} value={asset.serialId}>{label(asset)}</option>)}
  </select></label>

  function toggle(asset, checked) {
    setSensors(current => {
      const next = { ...current }
      if (checked) next[asset.serialId] = Object.fromEntries(asset.measurements.map(code => [code, '']))
      else delete next[asset.serialId]
      return next
    })
  }

  async function save(event) {
    event.preventDefault()
    if (pending) return
    setPending(true)
    setError('')
    try {
      const body = { expectedRevision: dialog.revision, uavGatewaySerialId: Number(uavGateway) }
      if (pairing) body.uavSerialId = Number(uav)
      else body.sensors = dialog.available.filter(asset => asset.serialId in sensors).map(asset => ({
        serialId: asset.serialId,
        channels: asset.measurements.map(measurementCode => ({ measurementCode, channelCode: sensors[asset.serialId][measurementCode] ?? '' })),
        ...(asset.driverCode ? { signalPin: pins[asset.serialId] || null } : {}),
      }))
      await api.request(path + (pairing ? '/assign-uav' : '/sensor-gateways/' + dialog.gateway.serialId),
        { method: 'PUT', retry: false, body })
      onSaved()
    } catch (failure) { setError(failure.message) }
    finally { setPending(false) }
  }

  return <ManagementDialog title={title} onClose={close} closeLabel="Đóng" closeDisabled={pending}>
    <form className="management-form" onSubmit={save}>
      {pairing ? select('UAV', uav, setUav, uavs) : <p>{label(dialog.gateway)}</p>}
      {select('UAV Gateway', uavGateway, setUavGateway, uavGateways)}
      {!pairing && <>
        <p>Chọn cảm biến cùng Zone và nhập mã kênh theo chức năng đo của SKU.</p>
        {dialog.gateway.sensorBoardCode && <p>Board {board?.label ?? dialog.gateway.sensorBoardCode}</p>}
        {dialog.available.some(asset => asset.driverCode) && hardware.error && <p role="alert">Chưa tải được catalog chân. <button type="button" onClick={hardware.reload}>Thử lại</button></p>}
        {dialog.available.map(asset => {
          const driver = hardware.data?.drivers?.find(item => item.code === asset.driverCode)
          const options = board?.pins.filter(pin => pin.signal === driver?.signal) ?? []
          const occupied = dialog.available.filter(other => other.serialId !== asset.serialId && other.driverCode && other.serialId in sensors)
            .map(other => pins[other.serialId])
          return <fieldset key={asset.serialId}>
            <legend>{label(asset)}</legend>
            <label className="management-check"><input type="checkbox" checked={asset.serialId in sensors}
              onChange={event => toggle(asset, event.target.checked)} /> Kết nối cảm biến này</label>
            {asset.serialId in sensors && <>
              {asset.driverCode ? <>
                <p>Driver {driver?.label ?? asset.driverCode}</p>
                <label>Chân tín hiệu<select required value={pins[asset.serialId] ?? ''}
                  onChange={event => setPins(current => ({ ...current, [asset.serialId]: event.target.value }))}>
                  <option value="">Chọn chân</option>
                  {options.map(pin => <option key={pin.code} value={pin.code} disabled={occupied.includes(pin.code)}>{pin.label}</option>)}
                </select></label>
                {!dialog.gateway.sensorBoardCode && <p role="status">Admin cần chọn profile board cho SKU Sensor Gateway.</p>}
              </> : <p>SKU chưa có driver. Có thể lưu kênh theo hồ sơ cũ.</p>}
              {asset.measurements.map(code => <label key={code}>Mã kênh · {code}
                <input required maxLength={100} value={sensors[asset.serialId][code] ?? ''} onChange={event => {
                  setSensors(current => ({ ...current, [asset.serialId]: { ...current[asset.serialId], [code]: event.target.value } }))
                }} />
              </label>)}
            </>}
          </fieldset>
        })}
      </>}
      {error && <p role="alert">{error}</p>}
      <button className={primary} disabled={pending || !uavGateway || pairing && !uav}>
        {pairing ? 'Lưu xác nhận gắn' : 'Lưu cấu hình'}
      </button>
    </form>
  </ManagementDialog>
}
