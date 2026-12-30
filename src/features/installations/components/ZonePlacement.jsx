import { useRef, useState } from 'react'
import { Link } from 'react-router-dom'
import { api } from '../../../shared/api'
import { DataTable, SectionCard } from '../../../shared/ui'
import ApiState from '../../../shared/components/ApiState'
import Icon from '../../../shared/components/Icon'
import { isPointInsidePolygon, validateLatitude, validateLongitude } from '../../../shared/utils/geo'
import { findInstallationDriver, useInstallationHardware } from '../api/installationHardware'
import { hasPosition } from '../utils/installationPlacement'
import { button, primary, setupWriteTimeout } from '../constants/fieldWork'
import InstallationPlacementMap from './InstallationPlacementMap'
import PlacementDeviceSelect from './PlacementDeviceSelect'
import { sensorColor } from '../../../shared/utils/mapColors'

function Directions({ device, gateway = false, iconOnly = false }) {
  if (device.latitude == null || device.longitude == null) return null
  return <a className="placement-directions" target="_blank" rel="noopener noreferrer" title="Chỉ đường bằng Google Maps"
    href={'https://www.google.com/maps/dir/?api=1&destination=' + encodeURIComponent(device.latitude + ',' + device.longitude)}
    aria-label={'Chỉ đường bằng Google Maps đến ' + device.serial + ' (mở tab mới)'}>
    {iconOnly ? <Icon name="mapPin" size={17} /> : gateway ? 'Chỉ đường Gateway' : 'Chỉ đường'}
  </a>
}

function SensorActions({ row, onEdit, onFault }) {
  return <div className="sensor-actions">
    <Directions device={row} iconOnly />
    <button type="button" title="Chỉnh sửa" aria-label={'Chỉnh sửa ' + row.serial}
      onClick={onEdit}>
      <Icon name="pencil" size={17} />
    </button>
    <button type="button" title="Báo lỗi" aria-label={'Báo lỗi ' + row.serial} onClick={() => onFault(row)}>
      <svg width="17" height="17" viewBox="0 0 24 24" fill="none" stroke="currentColor"
        strokeWidth="2" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
        <path d="M10.3 4a2 2 0 0 1 3.4 0l8 14a2 2 0 0 1-1.7 3H4a2 2 0 0 1-1.7-3zM12 9v4m0 4h.01" />
      </svg>
    </button>
  </div>
}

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
    actions={<><Link className={button} to={workspaceLink + (workspaceLink?.includes('?') ? '&' : '?') + 'zone=' + zone.id}>Xem ranh giới</Link>
    <label className="installation-workspace-scope">Khu vực
      <select disabled={pending} value={zone.id} onChange={event => setScope(event.target.value)}>
        {zones.map(row => <option key={row.id} value={row.id}>{row.name}</option>)}
      </select>
    </label></>}>
    {!zone.boundary ? <div role="status">Cần xác nhận ranh giới thực tế của {zone.name}.{' '}
      <Link to={workspaceLink + (workspaceLink?.includes('?') ? '&' : '?') + 'zone=' + zone.id}>Đo và xác minh ranh giới</Link></div> :
      <PlacementForm key={actions.path + '/' + zone.id} {...actions} {...{ zone, devices, pending }}
        view={{ ...view, surveyGeometry: null, farmBoundary, zones }} />}
  </SectionCard>
}

function PlacementForm({ view, zone, devices, pending, setPending, path, reload, openPlacement, onFault }) {
  const gateways = devices.filter(row => row.deploymentRole === 'SENSOR_GATEWAY')
  const eligible = gateways.filter(row => !view.faults?.some(fault => fault.serialId === row.serialId))
  const initialGateway = eligible.length === 1 ? eligible[0] : null
  const [gatewayId, setGatewayId] = useState(String(initialGateway?.serialId ?? ''))
  const [sensorId, setSensorId] = useState('')
  const [targetId, setTargetId] = useState('')
  const [editingGateway, setEditingGateway] = useState(false)
  const [method, setMethod] = useState('gps')
  const [adjustment, setAdjustment] = useState(null)
  const [manual, setManual] = useState(null)
  const [gps, setGps] = useState(null)
  const [locating, setLocating] = useState(false)
  const [message, setMessage] = useState('')
  const [error, setError] = useState('')
  const [notes, setNotes] = useState(initialGateway?.notes ?? '')
  const [selectedPin, setPinCode] = useState('')
  const [savedWiring, setSavedWiring] = useState(null)
  const [savedPoint, setSavedPoint] = useState(null)
  const request = useRef(0)
  const wiring = savedWiring && view.revision <= savedWiring.baseRevision
    ? savedWiring.rows : view.draft?.wiring ?? view.wiring ?? []
  const sensors = devices.filter(row => row.deploymentRole === 'SENSOR')
  const reserved = row => view.faults?.some(f => f.serialId === row.serialId || f.replacementSerialId === row.serialId)
  const available = view.devices.filter(row => row.typeId != null &&
    (row.zoneId == null || row.zoneId === zone.id) && !row.positionConfirmed && row.setupId == null && !reserved(row))
  const replaceable = row => !row.positionConfirmed && !row.isSupplementReplacement && !reserved(row)
  const gatewayOptions = [...gateways, ...available.filter(spare => spare.lineId == null && gateways.some(row =>
    row.typeId === spare.typeId && replaceable(row)))]
  const gateway = gatewayOptions.find(row => String(row.serialId) === gatewayId)
  const connections = new Map(wiring.map(link => [link.sensorSerialId, link]))
  const sensorStatus = row => {
    if (row.lineId == null) return null
    const pin = connections.get(row.serialId)?.pin
    if (!row.positionConfirmed) return { order: 0, label: 'Chưa lắp' }
    if (!pin) return { order: 1, label: 'Chờ nối chân', tone: 'pending' }
    return { order: 2, label: '✓ Đã lắp · ' + pin, tone: 'done' }
  }
  const sensorOptions = sensors.filter(row => {
    const link = connections.get(row.serialId)
    return !link || link.gatewaySerialId === gateway?.serialId
  }).sort((a, b) => (sensorStatus(a)?.order ?? 3) - (sensorStatus(b)?.order ?? 3))
  const installedCount = sensors.filter(row => sensorStatus(row)?.tone === 'done').length
  const connected = sensorOptions.filter(row => sensorStatus(row)?.tone === 'done')
  const waiting = sensorOptions.filter(row => row.lineId != null && sensorStatus(row)?.tone !== 'done')
  const sensor = gateway?.positionConfirmed && sensorOptions.find(row => String(row.serialId) === sensorId)
  const gatewaySummary = gateway?.positionConfirmed && !sensor && !editingGateway
  const device = sensorId ? sensor : gateway
  const spare = device && device.lineId == null
  const targets = spare ? gateways.filter(row => row.typeId === device.typeId && replaceable(row)) : []
  const target = targets.length === 1 ? targets[0] : targets.find(row => String(row.serialId) === targetId)
  const serial = spare ? target?.serialId : device?.serialId
  const catalog = useInstallationHardware(!!gateway?.positionConfirmed)
  const driver = findInstallationDriver(catalog.data?.drivers, sensor?.driverCode)
  const board = catalog.data?.boards?.find(row => row.code === gateway?.sensorBoardCode)
  const compatiblePins = board?.pins.filter(pin => driver && pin.signal === driver.signal) ?? []
  const fixedPin = compatiblePins.length === 1 ? compatiblePins[0] : null
  const occupied = new Set(wiring.filter(row => row.gatewaySerialId === gateway?.serialId &&
    row.sensorSerialId !== sensor?.serialId).map(row => row.pin))
  const pins = compatiblePins.filter(pin => !occupied.has(pin.code))
  const pinCode = fixedPin ? pins[0]?.code ?? '' : selectedPin
  const pinReady = pins.some(pin => pin.code === pinCode)
  // Display confirmed coordinates without treating them as a new measurement or losing the original GPS.
  const savedLocation = device?.positionConfirmed && hasPosition(device)
  const coordinates = manual ?? (savedLocation
    ? { latitude: String(device.latitude), longitude: String(device.longitude) }
    : { latitude: '', longitude: '' })
  const entered = method === 'manual' ? manual !== null : !!gps
  const point = method === 'gps' ? adjustment ?? gps : manual?.latitude.trim() && manual.longitude.trim()
    ? { latitude: Number(manual.latitude), longitude: Number(manual.longitude) } : null
  const valid = point && validateLatitude(point.latitude) && validateLongitude(point.longitude)
  const inside = valid && isPointInsidePolygon(point, zone.boundary)
  const adjusted = gps && adjustment && (gps.latitude !== adjustment.latitude || gps.longitude !== adjustment.longitude)
  const unchangedManual = method === 'manual' && valid && point.latitude === device?.latitude && point.longitude === device?.longitude
  const positioned = savedLocation && (!entered || unchangedManual) && isPointInsidePolygon(device, zone.boundary)
  const boundSensor = sensor && device.sensorNodeId != null
  const savedPin = sensor?.positionConfirmed && connections.get(sensor.serialId)?.pin
  const connectionChanged = pinCode !== savedPin || notes !== (device?.notes ?? '') ||
    (valid && (point.latitude !== device?.latitude || point.longitude !== device?.longitude))
  const canSave = serial != null && !gatewaySummary && (positioned || inside) && (!sensor || pinReady) &&
    (!boundSensor || positioned) && (!savedPin || connectionChanged)
  const editable = gateways.length > 0 && !pending && !locating && !boundSensor && !gatewaySummary
  function pickPoint(next) {
    setError('')
    setMessage('')
    if (gps) {
      setAdjustment(next)
    } else if (method === 'gps' && device?.rawGpsLatitude != null && device.rawGpsLongitude != null) {
      setGps({ latitude: device.rawGpsLatitude, longitude: device.rawGpsLongitude })
      setAdjustment(next)
    } else {
      setMethod('manual')
      setManual({ latitude: String(next.latitude), longitude: String(next.longitude) })
    }
  }
  function clearPoint() {
    request.current++
    setLocating(false)
    setGps(null)
    setAdjustment(null)
    setManual(null)
  }
  function locate() {
    if (!navigator.geolocation) return setError('Trình duyệt không hỗ trợ GPS.')
    setMethod('gps')
    clearPoint()
    const token = request.current
    setLocating(true)
    setError('')
    setMessage('')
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
  function choose(id, selectingSensor = false, receiver = gateway) {
    const row = (selectingSensor ? sensors : gatewayOptions).find(item => String(item.serialId) === id)
    if (selectingSensor && row) {
      const link = connections.get(row.serialId)
      if (!receiver?.positionConfirmed || (link && link.gatewaySerialId !== receiver.serialId)) return
      setGatewayId(String(receiver.serialId))
    }
    if (gatewayId || selectingSensor || row?.positionConfirmed) clearPoint()
    if (!selectingSensor) setGatewayId(id)
    setSensorId(selectingSensor ? id : '')
    setTargetId('')
    setEditingGateway(false)
    if (selectingSensor && row?.positionConfirmed && hasPosition(row)) setMethod('manual')
    setNotes((selectingSensor && !row ? receiver : row)?.notes ?? '')
    setPinCode(connections.get(row?.serialId)?.pin ?? '')
    setMessage('')
    setError('')
  }
  function selectMarker(serialId) {
    if (pending || locating || device?.serialId === serialId) return
    const row = devices.find(item => item.serialId === serialId && item.positionConfirmed)
    if (!row || view.faults?.some(fault => fault.serialId === serialId)) return
    const link = connections.get(serialId)
    const receiver = link ? eligible.find(item => item.serialId === link.gatewaySerialId) : gateway
    if (row.deploymentRole === 'SENSOR' && !receiver?.positionConfirmed) {
      setMessage('Chọn và xác nhận vị trí Sensor Gateway trước khi chọn cảm biến.')
      return
    }
    if ((entered || notes !== (device?.notes ?? '') || (sensor && selectedPin !== (savedPin || ''))) &&
      !window.confirm('Bỏ thay đổi chưa lưu để chọn thiết bị khác?')) return
    choose(String(serialId), row.deploymentRole === 'SENSOR', receiver)
  }
  async function save(event) {
    event.preventDefault()
    if (!canSave || pending || locating) return
    setPending(true)
    setError('')
    setMessage('')
    let saved = false
    try {
      if (!positioned || (!boundSensor && notes !== (device.notes ?? ''))) {
        const location = positioned ? device : point
        await api.request(path + '/devices/' + serial, { method: 'PUT', retry: false, toast: false, body: {
          expectedRevision: view.revision, kind: sensor ? 'sensor' : 'gateway', channels: [], notes,
          physicalSerialId: sensor ? undefined : device.serialId, functionalCheck: false,
          latitude: location.latitude, longitude: location.longitude,
          rawGpsLatitude: positioned ? device.rawGpsLatitude : gps?.latitude,
          rawGpsLongitude: positioned ? device.rawGpsLongitude : gps?.longitude,
          positionAdjustmentReason: positioned ? device.positionAdjustmentReason : undefined,
        } })
        saved = true
        if (sensor && !positioned) {
          setSavedPoint({ revision: view.revision, serialId: serial, latitude: location.latitude, longitude: location.longitude })
        }
        clearPoint()
      }
      if (sensor) {
        const latest = saved ? await api.request(path) : view
        if (latest.revision !== view.revision + Number(saved)) throw new Error('Dữ liệu đã thay đổi. Kiểm tra lại chân nối.')
        const rows = latest.draft?.wiring ?? latest.wiring ?? []
        const nextWiring = [...rows.filter(row => row.sensorSerialId !== device.serialId),
          { sensorSerialId: device.serialId, gatewaySerialId: gateway.serialId, pin: pinCode }]
        await api.request(path + '/reports/draft', { method: 'PUT', timeout: setupWriteTimeout, retry: false, toast: false, body: {
          ...latest.draft, geometry: undefined, verification: undefined, expectedRevision: latest.revision, complete: false,
          wiring: nextWiring,
        } })
        setSavedWiring({ baseRevision: latest.revision, rows: nextWiring })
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

  // Keep the acknowledged position on the map while the refreshed revision loads.
  const mapView = savedPoint && savedPoint.revision === view.revision ? {
    ...view, devices: view.devices.map(row => row.serialId === savedPoint.serialId
      ? { ...row, latitude: savedPoint.latitude, longitude: savedPoint.longitude, positionConfirmed: true } : row),
  } : view
  const visibleView = savedPin || editingGateway ? {
    ...mapView, devices: mapView.devices.filter(row => row.serialId === device?.serialId),
  } : mapView
  return <InstallationPlacementMap view={visibleView} selectedZone={String(zone.id)} installedOnly
    onDeviceSelect={selectMarker} previewDevice={device} gps={gps} locate={editable && !entered ? locate : undefined}
    preview={valid ? point : null} onPick={editable ? pickPoint : undefined} outside={valid && !inside}>
    <form onSubmit={save}>
      <fieldset disabled={pending} className="installation-device-inspector">
        <h3>Vị trí lắp đặt · {zone.name}</h3>
        <PlacementDeviceSelect title="Sensor Gateway" value={gatewayId} devices={gatewayOptions}
          disabled={pending} onChange={id => choose(id)} />
        {!gateways.length && <p>Chưa có Sensor Gateway được cấp cho khu vực này.</p>}
        {gatewaySummary && <>
          {hasPosition(gateway) && <p>Vị trí đã lưu · {gateway.latitude}, {gateway.longitude}</p>}
          <div className="zone-saved-location gateway-actions">
            <Directions device={gateway} gateway />
            <button type="button" className={button} onClick={() => { setMethod('manual'); setEditingGateway(true) }}>Chỉnh sửa Gateway</button>
            <button type="button" className={button} onClick={() => onFault(gateway)}>Báo lỗi Gateway</button>
          </div>
          {message && <p role="status">{message}</p>}
        </>}
        {gateway?.positionConfirmed && connected.length > 0 && <section className="gateway-connections" hidden={!!savedPin || editingGateway}>
          <strong>Cảm biến đã kết nối ({connected.length})</strong>
          <DataTable key={gatewayId} vietnamese caption="Cảm biến đã kết nối" rowKey="serialId"
            rows={connected} clientPageSize={connected.length > 3 ? 3 : 0} columns={[
              { key: 'serial', header: 'Cảm biến / Chân nối', render: (serial, row) => {
                const pin = connections.get(row.serialId).pin
                return <div className="connected-sensor" style={{ '--sensor-color': sensorColor(row) }}>
                  <strong>{serial}</strong><small>{row.name}</small>
                  <b>{board?.pins.find(item => item.code === pin)?.label ?? pin}</b>
                </div>
              } },
              { key: 'actions', header: 'Thao tác', render: (_, row) =>
                <SensorActions row={row} onEdit={() => choose(String(row.serialId), true)} onFault={onFault} />
              },
            ]} />
        </section>}
        {gatewaySummary && waiting.length > 0 && <section className="placement-waiting" aria-label="Cảm biến chờ kết nối">
          {waiting.map(row => <button type="button" key={row.serialId} className="connected-sensor"
            style={{ '--sensor-color': sensorColor(row) }} onClick={() => choose(String(row.serialId), true)}>
            <strong>{row.name}</strong><small>{row.serial}</small>
            <b>{row.positionConfirmed ? 'Đã có vị trí · Chọn chân nối' : 'Chưa xác nhận vị trí'}</b>
          </button>)}
        </section>}
        {gateway?.positionConfirmed && waiting.length > 0 && !savedPin && !editingGateway && <PlacementDeviceSelect title="Cảm biến" placeholder="Chọn cảm biến"
          optionStatus={sensorStatus} summary={zone.name + ' · Đã lắp ' + installedCount + '/' + sensors.length}
          value={sensorId} devices={sensorOptions} disabled={pending} onChange={id => choose(id, true)} />}
        {spare && <PlacementDeviceSelect title="Gateway cần thay"
          placeholder="Chọn thiết bị chính" value={target?.serialId} devices={targets}
          disabled={pending} onChange={setTargetId} required={targets.length === 1} />}
        {!!gateways.length && !gatewaySummary && <>
          {savedPin ? <div className="connected-sensor" style={{ '--sensor-color': sensorColor(sensor) }}>
            <strong>Chỉnh sửa kết nối cảm biến · {sensor.serial}</strong>
            <small>{sensor.name}</small>
          </div> : <strong>{sensor ? 'Vị trí cảm biến' : 'Vị trí Sensor Gateway'}</strong>}
          <div className="installation-collection-method">
            {[['manual', 'Nhập thủ công'], ['gps', 'GPS thiết bị']].map(([id, title]) =>
              <button key={id} type="button" className={button} aria-pressed={method === id}
                onClick={() => { if (method !== id) { clearPoint(); setMethod(id); setError('') } }}>{title}</button>)}
          </div>
          {editable && <p>Chạm vào bản đồ hoặc kéo ghim để đặt vị trí trong {zone.name}.</p>}
          {method === 'manual' ? <div className="zone-coordinates">
            {['latitude', 'longitude'].map(key => <label key={key}>{key === 'latitude' ? 'Vĩ độ' : 'Kinh độ'}
              <input type="number" step="any" value={coordinates[key]} onChange={event => setManual({ ...coordinates, [key]: event.target.value })} />
            </label>)}
          </div> : <>
            <button type="button" className={button} disabled={locating} onClick={locate}>{locating ? 'Đang định vị…' : 'Lấy vị trí GPS'}</button>
            {gps && <p>GPS gốc · {gps.latitude}, {gps.longitude}</p>}
            {adjusted && <>
              <p>Vị trí đã chỉnh · {point.latitude}, {point.longitude}</p>
              <button type="button" className={button} onClick={() => setAdjustment(null)}>Dùng lại GPS gốc</button>
            </>}
          </>}
          {entered && !valid && <p role="alert">{point ? 'Vĩ độ hoặc kinh độ không hợp lệ.' : 'Nhập đủ vĩ độ và kinh độ.'}</p>}
          {valid && !inside && <p role="alert">{gps && !adjusted ? 'Vị trí GPS' : 'Điểm đã chọn'} nằm ngoài {zone.name}. Kéo ghim đỏ vào khu vực hoặc chạm bản đồ để chọn lại.</p>}
          {positioned && <div className="zone-saved-location">
            <p>Vị trí đã lưu · {device.latitude}, {device.longitude}</p>
            <Directions device={device} gateway={!sensor} />
          </div>}
          {sensor && <>
            <ApiState vietnamese {...catalog} />
            {driver && <p>Loại cảm biến · {driver.label ?? driver.code}</p>}
            <label>Chân kết nối<select disabled={fixedPin || !pins.length} value={pinReady ? pinCode : ''}
              onChange={event => setPinCode(event.target.value)}>
              {(!fixedPin || !pins.length) && <option value="">{catalog.data && !pins.length ? 'Không có chân khả dụng' : 'Chọn chân'}</option>}
              {pins.map(pin => <option key={pin.code} value={pin.code}>{pin.label}</option>)}
            </select></label>
            {catalog.data && !pins.length && <p role="alert">{!board ? 'Thiếu BoardProfile của Gateway. Liên hệ quản trị viên kiểm tra SKU.'
              : !driver ? 'Thiếu DriverCode tương thích. Liên hệ quản trị viên kiểm tra SKU cảm biến.'
              : fixedPin ? `Chân ${fixedPin.code} đã được sử dụng. Hãy chọn Gateway khác.`
              : 'Gateway này không còn chân tương thích. Hãy chọn Gateway khác.'}</p>}
          </>}
          {boundSensor && <p>Thiết bị đã liên kết phần cứng. Dùng vị trí đã lưu để cập nhật chân nối.{' '}
            <button type="button" className={button} onClick={() => openPlacement(device)}>Cập nhật vị trí</button></p>}
          <label>Ghi chú (không bắt buộc)<textarea disabled={!device || boundSensor} rows={2} maxLength={2000} value={notes} onChange={event => setNotes(event.target.value)} /></label>
          {error && <p role="alert">{error}</p>}
          {message && <p role="status">{message}</p>}
          <div className="placement-save-actions">
            <button className={primary} disabled={!canSave || locating || (!sensor && positioned && notes === (device.notes ?? ''))}>
              {pending ? 'Đang lưu…' : editingGateway || savedPin ? 'Cập nhật' : sensor && positioned ? 'Lưu kết nối' : 'Xác nhận thiết bị'}
            </button>
            {(editingGateway || sensor) && <button type="button" className={button}
              aria-label={savedPin ? 'Hủy chỉnh sửa ' + sensor.serial : undefined}
              onClick={() => choose(gatewayId)}>Hủy</button>}
          </div>
          {!spare && !savedPin && !editingGateway && <button type="button" className={button} disabled={!device}
            onClick={() => onFault(device)}>{gateway && !sensor ? 'Báo lỗi Gateway' : 'Báo lỗi'}</button>}
        </>}
      </fieldset>
    </form>
  </InstallationPlacementMap>
}
