import { useState } from 'react'
import ManagementDialog from './ManagementDialog'
import SensorLocationMap from './SensorLocationMap'
import { GATEWAY_LABELS, SENSOR_GATEWAY, UAV_GATEWAY, deviceAssignmentLocked } from '../../services/api/selectors'
import { localDate } from '../../utils/display'

export default function EquipmentDialog({ kind, record, mode = 'edit', workspace, operations, currentFarm, onSave, onClose }) {
  const [pending, setPending] = useState(false)
  const originalFarm = kind === 'sensor' ? workspace.zones.find(({ id }) => id === record?.zoneId)?.farmId : record?.farmId
  const farmId = originalFarm ?? currentFarm.id ?? workspace.farms[0]?.id ?? ''
  const [values, setValues] = useState(() => ({ farmId, zoneId: workspace.zones.find((zone) => zone.farmId === farmId)?.id ?? '',
    deviceCode: '', code: '', name: '', model: '', gatewayType: '', uavId: null, softwareVersion: '', isActive: true, status: 'OFFLINE', latitude: '', longitude: '', localX: '', localY: '',
    ...record, ...(mode === 'edit' ? { commissionedAt: localDate(record?.commissionedAt), warrantyUntil: localDate(record?.warrantyUntil) } : {}), ...(mode === 'toggle' ? { isActive: !record.isActive } : {}) }))
  const [error, setError] = useState('')
  const label = kind === 'sensor' ? 'Sensor' : kind === 'uav' ? 'UAV' : 'Gateway'
  const title = mode === 'assign' ? kind === 'sensor' ? 'Assign to Zone' : 'Assign / Unassign Gateway'
    : mode === 'toggle' ? `${values.isActive ? 'Enable' : 'Disable'} ${label}` : `${record ? 'Edit' : 'Register'} ${label}`
  const change = (key, value) => {
    setError('')
    setValues(current => ({ ...current, [key]: value, ...(key === 'gatewayType' && value === SENSOR_GATEWAY ? { uavId: null } : {}) }))
  }
  const text = (key, name, props = {}) => <label>{name}<input name={key} value={values[key] ?? ''} onChange={(event) => change(key, event.target.value)} maxLength={120} {...props} /></label>
  const select = (key, name, options, props = {}) => <label>{name}<select name={key} value={values[key] ?? ''} onChange={(event) => change(key, event.target.value)} {...props}>{options.map(([value, title]) => <option key={value} value={value}>{title}</option>)}</select></label>
  const zones = workspace.zones.filter((zone) => zone.farmId === Number(values.farmId))
  const assignmentLocked = kind === 'gateway' && record && deviceAssignmentLocked('gateway', record.id, operations.missions)
  const assignedUav = kind === 'gateway' && values.gatewayType === UAV_GATEWAY && select('uavId', 'Assigned UAV', [
    ['', 'Unassigned'], ...operations.uavs.filter(uav => uav.isActive || uav.id === record?.uavId).map(uav => [uav.id, `${uav.code} · ${uav.name}`]),
  ], { disabled: assignmentLocked || pending })
  const submit = async event => {
    event.preventDefault()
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
  const chooseFarm = <label>Farm<select aria-label="Farm" required disabled={pending} value={values.farmId} onChange={(event) => setValues({ ...values, farmId: event.target.value, zoneId: workspace.zones.find((zone) => zone.farmId === Number(event.target.value))?.id ?? '' })}>{workspace.farms.map((farm) => <option key={farm.id} value={farm.id}>{farm.name}</option>)}</select></label>
  return <ManagementDialog title={title} onClose={onClose}><form onSubmit={submit} aria-busy={pending}>
    <div className="management-form">
      {mode === 'toggle' ? <p>{values.isActive ? 'Enable' : 'Disable'} <strong>{record.deviceCode ?? record.code}</strong> for future collection? Existing readings and contact status are retained.</p>
        : mode === 'assign' && kind === 'gateway' ? <>
          <p>{record.code} · {workspace.farms.find(({ id }) => id === record.farmId)?.name}</p>
          {assignedUav}
          {assignmentLocked && <p className="management-note">This gateway is part of an active mission. Its assignment is locked until the mission ends.</p>}
        </> : <>
          {kind === 'gateway' && select('gatewayType', 'Gateway Type', [
            ['', record?.gatewayType && !Object.hasOwn(GATEWAY_LABELS, record.gatewayType) ? `Confirm type (previously ${record.gatewayType})` : 'Select gateway type'],
            ...Object.entries(GATEWAY_LABELS),
          ], { required: true, disabled: pending, value: Object.hasOwn(GATEWAY_LABELS, values.gatewayType) ? values.gatewayType : '' })}
          {mode !== 'assign' && <>{text(kind === 'sensor' ? 'deviceCode' : 'code', 'Device Code', { required: true, disabled: Boolean(record), maxLength: 40 })}{text('name', 'Name', { required: true })}</>}
          {kind === 'sensor' && chooseFarm}
          {kind === 'sensor' ? <>
            {select('zoneId', 'Zone', [['', 'Select a zone'], ...zones.map((zone) => [zone.id, zone.name])], { required: true })}
          </> : kind === 'uav' ? <>
            {text('model', 'Model', { required: true })}
          </> : <>
            {assignedUav}
            {values.gatewayType === SENSOR_GATEWAY && <p className="management-note">Farm assignment is managed through rental contracts.{record?.rental && ` Assigned farm: ${workspace.farms.find(farm => farm.id === record.rental.farmId)?.name ?? '#' + record.rental.farmId}.`}</p>}
            {text('softwareVersion', 'Firmware version', { maxLength: 100 })}
            {text('batteryPercent', 'Battery percent (optional)', { type: 'number', min: 0, max: 100, step: 'any' })}
          </>}
          {!record && <p className="management-note">New equipment has no telemetry yet. Registration does not simulate a connection or create sensor channels.</p>}
        </>}
      {kind === 'sensor' && mode === 'edit' && <SensorLocationMap latitude={values.latitude} longitude={values.longitude}
        farm={workspace.farms.find(farm => farm.id === Number(values.farmId))}
        zone={zones.find(zone => zone.id === Number(values.zoneId))} disabled={pending}
        onChange={coordinates => setValues(current => ({ ...current, ...coordinates }))} />}
      {mode !== 'toggle' && mode !== 'assign' && <>{text('status', 'Observed status', { required: true, readOnly: kind === 'gateway' })}{kind === 'gateway' && <p className="management-note">Gateway status is calculated from its latest backend contact.</p>}{kind === 'sensor' && <>{text('latitude', 'Latitude', { type: 'number', step: 'any' })}{text('longitude', 'Longitude', { type: 'number', step: 'any' })}{text('localX', 'Local X', { type: 'number', step: 'any' })}{text('localY', 'Local Y', { type: 'number', step: 'any' })}</>}</>}
      {mode === 'edit' && <>
        {text('serialNumber', 'Serial number (optional)', { maxLength: 150, autoCapitalize: 'none', autoCorrect: 'off', spellCheck: false })}
        {text('manufacturer', 'Manufacturer (optional)', { maxLength: 150 })}
        {text('commissionedAt', 'Commissioned date · Vietnam (optional)', { type: 'date' })}
        {text('warrantyUntil', 'Warranty end · Vietnam (optional)', { type: 'date', min: values.commissionedAt || undefined })}
        <label>Warranty terms / provider (optional)<textarea name="warrantyNotes" maxLength={2000} value={values.warrantyNotes ?? ''} onChange={event => change('warrantyNotes', event.target.value)} /></label>
      </>}
      {error && <p className="management-error" role="alert">{error}</p>}
    </div>
    <footer><button type="button" className="app-ui-button" onClick={onClose}>Cancel</button><button type="submit" className="app-ui-button app-ui-button--primary" disabled={pending || (mode === 'assign' && assignmentLocked)}>{pending ? 'Saving…' : 'Save'}</button></footer>
  </form></ManagementDialog>
}
