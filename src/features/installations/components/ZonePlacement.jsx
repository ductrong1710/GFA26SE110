import { useRef, useState } from 'react'
import { Link } from 'react-router-dom'
import { api } from '../../../shared/api'
import { SectionCard } from '../../../shared/ui'
import ApiState from '../../../shared/components/ApiState'
import { isPointInsidePolygon } from '../../../shared/utils/geo'
import { useInstallationHardware } from '../api/installationHardware'
import { button, primary } from '../constants/fieldWork'
import InstallationPlacementMap from './InstallationPlacementMap'

const label = device => device.name + ' · ' + device.serial
const option = device => <option key={device.serialId} value={device.serialId}>{label(device)}</option>
const confirmed = shape => shape?.confirmedOnSite ? shape.boundary : null

export default function ZonePlacement({ view, pending, workspaceLink, ...actions }) {
  const [scope, setScope] = useState('')
  const actual = view.actualGeometry
  const farmBoundary = confirmed(actual?.farm) ??
    (view.surveyGeometry?.farmReadOnly && actual?.farm?.method === 'OFFICIAL' ? actual.farm.boundary : null)
  const zones = view.zones.map(zone => ({ ...zone,
    boundary: confirmed(actual?.zones?.find(item => item.zoneId === zone.id)?.shape),
  }))
  const zone = zones.find(row => String(row.id) === scope) ?? zones[0]
  const devices = view.devices.filter(row => row.zoneId === zone.id && row.lineId != null &&
    ['SENSOR', 'SENSOR_GATEWAY'].includes(row.deploymentRole))
  return <SectionCard className="installation-overview zone-placement" title="Xác nhận thiết bị"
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
  const [serial, setSerial] = useState('')
  const [method, setMethod] = useState('manual')
  const [manual, setManual] = useState({ latitude: '', longitude: '' })
  const [gps, setGps] = useState(null)
  const [locating, setLocating] = useState(false)
  const [message, setMessage] = useState('')
  const [error, setError] = useState('')
  const [notes, setNotes] = useState('')
  const [connection, setConnection] = useState({})
  const [functional, setFunctional] = useState(false)
  const request = useRef(0)
  const device = devices.find(row => String(row.serialId) === serial)
  const sensor = device?.deploymentRole === 'SENSOR'
  const gateways = devices.filter(row => row.deploymentRole === 'SENSOR_GATEWAY' && row.positionConfirmed)
  const gateway = gateways.find(row => row.serialId === connection.gatewaySerialId) ??
    (!connection.gatewaySerialId && gateways.length === 1 ? gateways[0] : null)
  const wiring = view.draft?.wiring ?? view.wiring ?? []
  const others = wiring.filter(row => row.sensorSerialId !== device?.serialId)
  const catalog = useInstallationHardware(sensor && !!gateway)
  const pins = [...new Map((catalog.data?.boards ?? []).flatMap(board => board.pins).map(pin => [pin.code, pin])).values()]
  const taken = pin => others.some(row => row.gatewaySerialId === gateway?.serialId && row.pin === pin)
  const pinReady = gateway && pins.some(pin => pin.code === connection.pin && !taken(pin.code))
  const entered = method === 'manual' ? !!(manual.latitude || manual.longitude) : !!gps
  const point = method === 'gps' ? gps : manual.latitude.trim() && manual.longitude.trim()
    ? { latitude: Number(manual.latitude), longitude: Number(manual.longitude) } : null
  const inside = point && isPointInsidePolygon(point, zone.boundary)
  const positioned = device?.positionConfirmed && !entered && isPointInsidePolygon(device, zone.boundary)
  const boundSensor = sensor && device.sensorNodeId != null
  const canSave = device && (positioned || inside) && (!sensor || pinReady) && (!boundSensor || positioned)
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
  function choose(id) {
    const row = devices.find(item => String(item.serialId) === id)
    if (serial) clearPoint()
    setSerial(id)
    setNotes(row?.notes ?? '')
    setConnection(wiring.find(item => item.sensorSerialId === row?.serialId) ?? {})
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
            { sensorSerialId: device.serialId, gatewaySerialId: gateway.serialId, pin: connection.pin }],
        } })
      }
      choose('')
      setMessage(sensor ? device.serial + ' → ' + gateway.serial + ' · ' + connection.pin + ' đã lưu.' :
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
        <h3>Vị trí lắp đặt</h3>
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
        <label>Thiết bị<select aria-label="Thiết bị" value={serial} onChange={event => choose(event.target.value)}>
          <option value="">Chọn thiết bị</option>
          {devices.map(option)}
        </select></label>
        {!devices.length && <p>Chưa có cảm biến hoặc Sensor Gateway được cấp cho khu vực này.</p>}
        {sensor && (!gateways.length ? <p role="status">Hãy chọn Sensor Gateway và xác nhận vị trí trước khi nối cảm biến.</p> : <>
          <label>Sensor Gateway<select value={gateway?.serialId ?? ''} onChange={event => setConnection({ gatewaySerialId: Number(event.target.value) })}>
            <option value="">Chọn Sensor Gateway</option>{gateways.map(option)}
          </select></label>
          <ApiState vietnamese {...catalog} />
          <label>Chân kết nối<select disabled={!gateway || !pins.length} value={connection.pin ?? ''}
            onChange={event => setConnection({ gatewaySerialId: gateway.serialId, pin: event.target.value })}>
            <option value="">Chọn chân</option>
            {pins.map(pin => <option key={pin.code} value={pin.code} disabled={taken(pin.code)}>{pin.label}</option>)}
          </select></label>
        </>)}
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
        {device && <div className="app-ui-actions">
          <button type="button" className={button} onClick={() => onFault(device)}>Báo lỗi</button>
          {!sensor && !device.positionConfirmed && view.devices.some(row => row.lineId == null && row.typeId === device.typeId) && <button type="button" className={button}
            onClick={() => openPlacement(device)}>Chọn gateway dự phòng</button>}
        </div>}
      </fieldset>
    </form>
  </InstallationPlacementMap>
}
