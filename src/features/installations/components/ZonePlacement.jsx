import { useRef, useState } from 'react'
import { Link } from 'react-router-dom'
import { api } from '../../../shared/api'
import { SectionCard } from '../../../shared/ui'
import ApiState from '../../../shared/components/ApiState'
import { isPointInsidePolygon } from '../../../shared/utils/geo'
import { findInstallationDriver, useInstallationHardware } from '../api/installationHardware'
import { button, primary } from '../constants/fieldWork'
import InstallationPlacementMap from './InstallationPlacementMap'

const label = device => device.name + ' · ' + device.serial
const option = device => <option key={device.serialId} value={device.serialId}>{label(device)}{device.lineId == null ? " · Dự phòng" : ""}</option>
const confirmed = shape => shape?.confirmedOnSite ? shape.boundary : null

export default function ZonePlacement({ view, pending, workspaceLink, scope, setScope, ...actions }) {
  const actual = view.actualGeometry
  const farmBoundary = confirmed(actual?.farm) ??
    (view.surveyGeometry?.farmReadOnly && actual?.farm?.method === 'OFFICIAL' ? actual.farm.boundary : null)
  const zones = view.zones.map(zone => ({ ...zone,
    boundary: confirmed(actual?.zones?.find(item => item.zoneId === zone.id)?.shape),
  }))
  const zone = zones.find(row => String(row.id) === scope) ?? zones[0]
  const devices = view.devices.filter(row => row.zoneId === zone.id && row.lineId != null &&
    ['SENSOR', 'SENSOR_GATEWAY'].includes(row.deploymentRole))
  return <SectionCard className="installation-overview zone-placement" title="Xác nhận vị trí lắp đặt thiết bị"
    actions={<><Link className={button} to={workspaceLink + '?zone=' + zone.id}>Xem ranh giới</Link>
    <label className="installation-workspace-scope">Khu vực
      <select disabled={pending} value={zone.id} onChange={event => setScope(event.target.value)}>
        {zones.map(row => <option key={row.id} value={row.id}>{row.name}</option>)}
      </select>
    </label></>}>
    {!zone.boundary ? <div role="status">Cần xác nhận ranh giới thực tế của {zone.name}.{' '}
      <Link to={workspaceLink + '?zone=' + zone.id}>Đo và xác minh ranh giới</Link></div> :
      <PlacementForm key={zone.id} {...actions} {...{ zone, devices, pending }}
        view={{ ...view, surveyGeometry: null, farmBoundary, zones }} />}
  </SectionCard>
}

function PlacementForm({ view, zone, devices, pending, setPending, path, reload, openPlacement, onFault }) {
  const [gatewayId, setGatewayId] = useState('')
  const [sensorId, setSensorId] = useState('')
  const [targetId, setTargetId] = useState('')
  const [method, setMethod] = useState('manual')
  const [manual, setManual] = useState({ latitude: '', longitude: '' })
  const [gps, setGps] = useState(null)
  const [locating, setLocating] = useState(false)
  const [message, setMessage] = useState('')
  const [error, setError] = useState('')
  const [notes, setNotes] = useState('')
  const [pinCode, setPinCode] = useState('')
  const [functional, setFunctional] = useState(false)
  const request = useRef(0)
  const wiring = view.draft?.wiring ?? view.wiring ?? []
  const gateways = devices.filter(row => row.deploymentRole === 'SENSOR_GATEWAY')
  const sensors = devices.filter(row => row.deploymentRole === 'SENSOR')
  const reserved = row => view.faults?.some(f => f.serialId === row.serialId || f.replacementSerialId === row.serialId)
  const spares = view.devices.filter(row => row.lineId == null && row.typeId != null &&
    (row.zoneId == null || row.zoneId === zone.id) && !row.positionConfirmed && row.setupId == null && !reserved(row))
  const replaceable = row => row.deploymentRole === 'SENSOR' ||
    (!row.positionConfirmed && !row.isSupplementReplacement && !reserved(row))
  const options = rows => [...rows, ...spares.filter(spare => rows.some(row =>
    row.typeId === spare.typeId && replaceable(row)))]
  const gatewayOptions = options(gateways)
  const gateway = gatewayOptions.find(row => String(row.serialId) === gatewayId)
  const sensorOptions = options(sensors).filter(row => !wiring.some(link =>
    link.sensorSerialId === row.serialId && link.gatewaySerialId !== gateway?.serialId))
  const sensor = gateway?.positionConfirmed && sensorOptions.find(row => String(row.serialId) === sensorId)
  const device = sensorId ? sensor : gateway
  const spare = device && device.lineId == null
  const targets = spare ? (sensor ? sensors : gateways).filter(row => row.typeId === device.typeId && replaceable(row)) : []
  const target = targets.length === 1 ? targets[0] : targets.find(row => String(row.serialId) === targetId)
  const serial = spare ? target?.serialId : device?.serialId
  const catalog = useInstallationHardware(!!sensor && !spare)
  const driver = findInstallationDriver(catalog.data?.drivers, sensor?.driverCode)
  const board = catalog.data?.boards?.find(row => row.code === gateway?.sensorBoardCode)
  const pins = board?.pins.filter(pin => driver && pin.signal === driver.signal &&
    !wiring.some(row => row.sensorSerialId !== device?.serialId &&
      row.gatewaySerialId === gateway.serialId && row.pin === pin.code)) ?? []
  const pinReady = pins.some(pin => pin.code === pinCode)
  const entered = method === 'manual' ? !!(manual.latitude || manual.longitude) : !!gps
  const point = method === 'gps' ? gps : manual.latitude.trim() && manual.longitude.trim()
    ? { latitude: Number(manual.latitude), longitude: Number(manual.longitude) } : null
  const inside = point && isPointInsidePolygon(point, zone.boundary)
  const positioned = device?.positionConfirmed && !entered && isPointInsidePolygon(device, zone.boundary)
  const boundSensor = sensor && device.sensorNodeId != null
  const canSave = serial != null && !(sensor && spare) && (positioned || inside) && (!sensor || pinReady) && (!boundSensor || positioned)
  function clearPoint() {
    request.current++
    setLocating(false)
    setGps(null)
    setManual({ latitude: '', longitude: '' })
  }
  function locate() {
    if (!navigator.geolocation) return setError('Trình duyệt không hỗ trợ GPS.')
    const token = ++request.current
    setLocating(true)
    setError('')
    setGps(null)
    navigator.geolocation.getCurrentPosition(({ coords }) => {
      if (token !== request.current) return
      setGps({ latitude: coords.latitude, longitude: coords.longitude })
      setLocating(false)
    }, () => {
      if (token !== request.current) return
      setLocating(false)
      setError('Không lấy được GPS. Kiểm tra quyền vị trí hoặc nhập thủ công.')
    }, { enableHighAccuracy: true, timeout: 15000 })
  }
  function choose(id, selectingSensor = false) {
    const row = (selectingSensor ? sensorOptions : gatewayOptions).find(item => String(item.serialId) === id)
    clearPoint()
    if (!selectingSensor) setGatewayId(id)
    setSensorId(selectingSensor ? id : '')
    setTargetId('')
    setNotes(row?.notes ?? '')
    setPinCode(wiring.find(item => item.sensorSerialId === row?.serialId)?.pin ?? '')
    setFunctional(false)
    setMessage('')
    setError('')
  }
  async function save(event) {
    event.preventDefault()
    if (!canSave || pending || locating) return
    setPending(true)
    setError('')
    setMessage('')
    let saved = false
    try {
      if (!positioned || (!boundSensor && notes !== (device.notes ?? '')) || functional) {
        const location = positioned ? device : point
        await api.request(path + '/devices/' + serial, { method: 'PUT', retry: false, toast: false, body: {
          expectedRevision: view.revision, kind: sensor ? 'sensor' : 'gateway', channels: [], notes,
          physicalSerialId: sensor ? undefined : device.serialId, functionalCheck: !sensor && functional,
          latitude: location.latitude, longitude: location.longitude,
          rawGpsLatitude: positioned ? device.rawGpsLatitude : gps?.latitude,
          rawGpsLongitude: positioned ? device.rawGpsLongitude : gps?.longitude,
          positionAdjustmentReason: positioned ? device.positionAdjustmentReason : undefined,
        } })
        saved = true
        clearPoint()
      }
      if (sensor) {
        const latest = saved ? await api.request(path) : view
        if (latest.revision !== view.revision + Number(saved)) throw new Error('Dữ liệu đã thay đổi. Kiểm tra lại chân nối.')
        const rows = latest.draft?.wiring ?? latest.wiring ?? []
        await api.request(path + '/reports/draft', { method: 'PUT', retry: false, toast: false, body: {
          ...latest.draft, geometry: undefined, verification: undefined, expectedRevision: latest.revision, complete: false,
          wiring: [...rows.filter(row => row.sensorSerialId !== device.serialId),
            { sensorSerialId: device.serialId, gatewaySerialId: gateway.serialId, pin: pinCode }],
        } })
      }
      choose(gatewayId)
      setMessage(sensor ? device.serial + ' → ' + gateway.serial + ' · ' + pinCode + ' đã lưu.' :
        'Đã xác nhận vị trí ' + device.serial + '.')
    } catch (err) {
      setError((saved ? 'Đã lưu vị trí. Chưa lưu chân nối. ' : '') + err.message)
    } finally {
      reload()
      setPending(false)
    }
  }

  return <InstallationPlacementMap view={view} selectedZone={String(zone.id)} installedOnly preview={inside ? point : null}>
    <form onSubmit={save}>
      <fieldset disabled={pending} className="installation-device-inspector">
        <h3>Vị trí lắp đặt · {zone.name}</h3>
        <label>Sensor Gateway<select value={gatewayId} onChange={event => choose(event.target.value)}>
          <option value="">Chọn Sensor Gateway</option>
          {gatewayOptions.map(option)}
        </select></label>
        {!gateways.length && <p>Chưa có Sensor Gateway được cấp cho khu vực này.</p>}
        {gateway?.positionConfirmed && <label>Cảm biến<select value={sensorId} onChange={event => choose(event.target.value, true)}>
          <option value="">Chọn cảm biến</option>
          {sensorOptions.map(option)}
        </select></label>}
        {spare && <label>{sensor ? 'Cảm biến cần thay' : 'Gateway cần thay'}<select value={target?.serialId ?? ''} onChange={event => setTargetId(event.target.value)}>
          <option value="">Chọn thiết bị chính</option>{targets.map(option)}
        </select></label>}
        {sensor && spare && <button type="button" className={button} disabled={!target}
          onClick={() => onFault({ ...target, selectedSpareId: device.serialId })}>Báo lỗi và thay cảm biến</button>}
        {device && !(sensor && spare) && <>
          <strong>{sensor ? 'Vị trí cảm biến' : 'Vị trí Sensor Gateway'}</strong>
          <div className="installation-collection-method">
            {[['manual', 'Nhập thủ công'], ['gps', 'GPS thiết bị']].map(([id, title]) =>
              <button key={id} type="button" className={button} aria-pressed={method === id}
                onClick={() => { if (method !== id) { clearPoint(); setMethod(id); setError('') } }}>{title}</button>)}
          </div>
          {method === 'manual' ? <div className="zone-coordinates">
            {['latitude', 'longitude'].map(key => <label key={key}>{key === 'latitude' ? 'Vĩ độ' : 'Kinh độ'}
              <input type="number" step="any" value={manual[key]} onChange={event => setManual({ ...manual, [key]: event.target.value })} />
            </label>)}
          </div> : <>
            <button type="button" className={button} disabled={locating} onClick={locate}>{locating ? 'Đang định vị…' : 'Lấy vị trí GPS'}</button>
            {gps && <p>{gps.latitude}, {gps.longitude}</p>}
          </>}
          {entered && !inside && <p role="alert">Nhập đủ tọa độ nằm trong {zone.name}.</p>}
          {positioned && <p>Vị trí đã lưu · {device.latitude}, {device.longitude}</p>}
          {sensor && <>
            <ApiState vietnamese {...catalog} />
            <label>Chân kết nối<select disabled={!pins.length} value={pinCode}
              onChange={event => setPinCode(event.target.value)}>
              <option value="">Chọn chân</option>
              {pins.map(pin => <option key={pin.code} value={pin.code}>{pin.label}</option>)}
            </select></label>
            {catalog.data && !pins.length && <p role="alert">{!board || !driver ? 'Thiếu cấu hình bo mạch hoặc cảm biến.' : 'Gateway này không còn chân tương thích. Hãy chọn Gateway khác.'}</p>}
          </>}
          {device && !sensor && <label className="zone-functional"><input type="checkbox" checked={functional}
            onChange={event => setFunctional(event.target.checked)} /> Đã kiểm tra hoạt động tại chỗ</label>}
          {boundSensor && <p>Thiết bị đã liên kết phần cứng. Dùng vị trí đã lưu để cập nhật chân nối.{' '}
            <button type="button" className={button} onClick={() => openPlacement(device)}>Cập nhật vị trí</button></p>}
          <label>Ghi chú (không bắt buộc)<textarea disabled={!device || boundSensor} rows={2} maxLength={2000} value={notes} onChange={event => setNotes(event.target.value)} /></label>
          {error && <p role="alert">{error}</p>}
          {message && <p role="status">{message}</p>}
          <button className={primary} disabled={!canSave || locating || (!sensor && positioned && notes === (device.notes ?? '') && !functional)}>
            {pending ? 'Đang lưu…' : sensor && positioned ? 'Lưu kết nối' : 'Xác nhận thiết bị'}
          </button>
          {!spare && <button type="button" className={button} onClick={() => onFault(device)}>Báo lỗi</button>}
        </>}
      </fieldset>
    </form>
  </InstallationPlacementMap>
}
