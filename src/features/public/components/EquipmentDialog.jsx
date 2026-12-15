import InventoryDevicePicker from '../../devices/components/InventoryDevicePicker'
import { useCallback, useState } from 'react'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import SensorLocationMap from '../../sensors/components/SensorLocationMap'
import { GATEWAY_LABELS, SENSOR_GATEWAY, UAV_GATEWAY, deviceAssignmentLocked } from '../../../shared/api/selectors'
import { localDate } from '../../../shared/utils/display'

export default function EquipmentDialog({ kind, record, mode = 'edit', workspace, operations, currentFarm, onSave, onClose }) {
  const [pending, setPending] = useState(false)
  const originalFarm = kind === 'sensor' ? workspace.zones.find(({ id }) => id === record?.zoneId)?.farmId : record?.farmId
  const farmId = originalFarm ?? currentFarm.id ?? workspace.farms[0]?.id ?? ''
  const [values, setValues] = useState(() => ({ farmId, zoneId: workspace.zones.find((zone) => zone.farmId === farmId)?.id ?? '',
    deviceCode: '', code: '', name: '', model: '', gatewayType: '', uavId: null, softwareVersion: '', isActive: true, status: 'OFFLINE', latitude: '', longitude: '', localX: '', localY: '',
    ...record, ...(mode === 'edit' ? { commissionedAt: localDate(record?.commissionedAt), warrantyUntil: localDate(record?.warrantyUntil) } : {}), ...(mode === 'toggle' ? { isActive: !record.isActive } : {}) }))
  const [error, setError] = useState('')
  const registering = !record && (kind === 'gateway' || kind === 'uav')
  const [stock, setStock] = useState(null)
  const role = kind === 'uav' ? 'UAV' : values.gatewayType
  const pick = useCallback(device => {
    setStock(device)
    setError('')
    setValues(previous => previous.inventoryDeviceId === device.inventoryDeviceId ? previous : ({
      inventoryDeviceId: device.inventoryDeviceId, serialNumber: device.deviceCode, name: device.title, hardwareModel: '',
      code: '', model: '', uavId: null, gatewayType: device.deploymentRole, status: 'OFFLINE',
    }))
  }, [])
  const label = kind === 'sensor' ? 'Cảm biến' : kind === 'uav' ? 'UAV' : 'Bộ thu dữ liệu'
  const title = mode === 'assign' ? kind === 'sensor' ? 'Gán vào khu vực' : 'Gán hoặc gỡ liên kết bộ thu'
    : mode === 'toggle' ? `${values.isActive ? 'Bật' : 'Tắt'} ${label}` : `${record ? 'Chỉnh sửa' : 'Đăng ký'} ${label}`
  const change = (key, value) => {
    setError('')
    if (registering && key === 'gatewayType') {
      setStock(null)
      setValues({ gatewayType: value, uavId: null, status: 'OFFLINE' })
      return
    }
    setValues(current => ({ ...current, [key]: value, ...(key === 'gatewayType' && value === SENSOR_GATEWAY ? { uavId: null } : {}) }))
  }
  const text = (key, name, props = {}) => <label>{name}<input name={key} value={values[key] ?? ''} onChange={(event) => change(key, event.target.value)} maxLength={120} {...props} /></label>
  const select = (key, name, options, props = {}) => <label>{name}<select name={key} value={values[key] ?? ''} onChange={(event) => change(key, event.target.value)} {...props}>{options.map(([value, title]) => <option key={value} value={value}>{title}</option>)}</select></label>
  const zones = workspace.zones.filter((zone) => zone.farmId === Number(values.farmId))
  const assignmentLocked = kind === 'gateway' && record && deviceAssignmentLocked('gateway', record.id, operations.missions)
  const assignedUav = kind === 'gateway' && values.gatewayType === UAV_GATEWAY && select('uavId', 'Thiết bị bay được gán', [
    ['', 'Chưa phân công'], ...operations.uavs.filter(uav => uav.isActive || uav.id === record?.uavId).map(uav => [uav.id, `${uav.code} · ${uav.name}`]),
  ], { disabled: assignmentLocked || pending })
  const submit = async event => {
    event.preventDefault()
    if (registering && (!stock || stock.deploymentRole !== role)) return
    setPending(true)
    setError('')
    const payload = { ...values }
    if (record && mode === 'edit' && kind === 'gateway') {
      for (const field of ['commissionedAt', 'warrantyUntil']) {
        if (values[field] === localDate(record[field])) payload[field] = record[field]
      }
    }
    try { await onSave(payload) } catch (err) { setError(err.message) } finally { setPending(false) }
  }
  const chooseFarm = <label>Nông trại<select aria-label="Nông trại" required disabled={pending} value={values.farmId} onChange={(event) => setValues({ ...values, farmId: event.target.value, zoneId: workspace.zones.find((zone) => zone.farmId === Number(event.target.value))?.id ?? '' })}>{workspace.farms.map((farm) => <option key={farm.id} value={farm.id}>{farm.name}</option>)}</select></label>
  return <ManagementDialog title={title} onClose={onClose}><form onSubmit={submit} aria-busy={pending}>
    <div className="management-form">
      {mode === 'toggle' ? <p>{values.isActive ? 'Bật' : 'Tắt'} <strong>{record.deviceCode ?? record.code}</strong> cho các lần thu thập sau? Kết quả đo và trạng thái liên lạc hiện tại vẫn được lưu.</p>
        : mode === 'assign' && kind === 'gateway' ? <>
          <p>{record.code} · {workspace.farms.find(({ id }) => id === record.farmId)?.name}</p>
          {assignedUav}
          {assignmentLocked && <p className="management-note">Bộ thu này đang tham gia một nhiệm vụ bay. Có thể thay đổi liên kết sau khi nhiệm vụ kết thúc.</p>}
        </> : <>
          {kind === 'gateway' && select('gatewayType', 'Loại bộ thu dữ liệu', [
            ['', record?.gatewayType && !Object.hasOwn(GATEWAY_LABELS, record.gatewayType) ? `Xác nhận loại bộ thu (trước đây: ${record.gatewayType})` : 'Chọn loại bộ thu'],
            ...Object.entries(GATEWAY_LABELS).map(([type, name]) =>
              [type, registering ? name + (type === UAV_GATEWAY ? ' (Raspberry Pi)' : ' (ESP8266)') : name]),
          ], { required: true, disabled: pending, value: Object.hasOwn(GATEWAY_LABELS, values.gatewayType) ? values.gatewayType : '' })}
          {registering && role && <InventoryDevicePicker key={role} role={role} selected={stock} onSelect={pick} disabled={pending} />}
          {registering && stock && <strong>Thông tin kỹ thuật</strong>}
          {(!registering || stock) && <>
            {mode !== 'assign' && <>{text(kind === 'sensor' ? 'deviceCode' : 'code', registering ? 'Mã giao tiếp IoT' : 'Mã thiết bị', { required: true, disabled: Boolean(record), maxLength: registering ? 100 : 40 })}{text('name', 'Tên', { required: true, maxLength: registering ? 150 : 120 })}</>}
            {kind === 'sensor' && chooseFarm}
            {kind === 'sensor' ? <>
              {select('zoneId', 'Khu vực', [['', 'Chọn khu vực'], ...zones.map((zone) => [zone.id, zone.name])], { required: true })}
            </> : kind === 'uav' ? <>
              {text('model', 'Mẫu thiết bị', { required: true })}
            </> : <>
              {assignedUav}
              {values.gatewayType === SENSOR_GATEWAY && <p className="management-note">Nông trại sử dụng thiết bị được xác định theo hợp đồng thuê.{record?.rental && ` Nông trại được gán: ${workspace.farms.find(farm => farm.id === record.rental.farmId)?.name ?? '#' + record.rental.farmId}.`}</p>}
              {registering && text('hardwareModel', 'Mẫu phần cứng (tùy chọn)', { maxLength: 150 })}
              {text('softwareVersion', 'Phiên bản phần mềm nhúng', { maxLength: 100 })}
              {text('batteryPercent', 'Mức pin (%) (tùy chọn)', { type: 'number', min: 0, max: 100, step: 'any' })}
            </>}
          </>}
          {registering && stock && <strong>Trạng thái kết nối</strong>}
          {!record && <p className="management-note">Thiết bị mới đăng ký sẽ hiển thị dữ liệu sau khi kết nối và cấu hình kênh đo.</p>}
        </>}
      {kind === 'sensor' && mode === 'edit' && <SensorLocationMap device={values} latitude={values.latitude} longitude={values.longitude}
        farm={workspace.farms.find(farm => farm.id === Number(values.farmId))}
        zone={zones.find(zone => zone.id === Number(values.zoneId))} disabled={pending}
        onChange={coordinates => setValues(current => ({ ...current, ...coordinates }))} />}
      {(!registering || stock) && mode !== 'toggle' && mode !== 'assign' && <>{text('status', 'Trạng thái ghi nhận', { required: true, readOnly: registering || kind === 'gateway' })}{kind === 'gateway' && <p className="management-note">Trạng thái bộ thu dựa trên lần liên lạc gần nhất với hệ thống.</p>}{kind === 'sensor' && <>{text('latitude', 'Vĩ độ', { type: 'number', step: 'any' })}{text('longitude', 'Kinh độ', { type: 'number', step: 'any' })}{text('localX', 'Tọa độ X tương đối', { type: 'number', step: 'any' })}{text('localY', 'Tọa độ Y tương đối', { type: 'number', step: 'any' })}</>}</>}
      {mode === 'edit' && (!registering || stock) && <>
        {registering && <strong>Nhà sản xuất và bảo hành</strong>}
        {!registering && text('serialNumber', 'Số sê-ri (tùy chọn)', { maxLength: 150, autoCapitalize: 'none', autoCorrect: 'off', spellCheck: false })}
        {text('manufacturer', 'Nhà sản xuất (tùy chọn)', { maxLength: 150 })}
        {text('commissionedAt', 'Ngày đưa vào sử dụng · Giờ Việt Nam (tùy chọn)', { type: 'date' })}
        {text('warrantyUntil', 'Ngày hết bảo hành · Giờ Việt Nam (tùy chọn)', { type: 'date', min: values.commissionedAt || undefined })}
        <label>Điều khoản / Đơn vị bảo hành (tùy chọn)<textarea name="warrantyNotes" maxLength={2000} value={values.warrantyNotes ?? ''} onChange={event => change('warrantyNotes', event.target.value)} /></label>
      </>}
      {error && <p className="management-error" role="alert">{error}</p>}
    </div>
    <footer><button type="button" className="app-ui-button" onClick={onClose}>Hủy</button><button type="submit" className="app-ui-button app-ui-button--primary" disabled={pending || (registering && !stock) || (mode === 'assign' && assignmentLocked)}>{pending ? 'Đang lưu…' : 'Lưu'}</button></footer>
  </form></ManagementDialog>
}
