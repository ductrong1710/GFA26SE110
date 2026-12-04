import ApiState from '../../components/app/ApiState'
import { useState } from 'react'
import { Link, useOutletContext } from 'react-router-dom'
import { useAuth } from '../../context/AuthContext'
import { useOperations } from '../../context/OperationsContext'
import { PERMISSIONS } from '../../config/permissions'
import { SENSOR_PROTOCOLS } from '../../services/api/selectors'
import { getOperationalSensor } from '../../services/api/selectors'
import { displayTime } from '../../utils/display'
import { PageHeader, DataTable, FilterBar, StatusBadge, BatteryIndicator } from '../../components/app/ui'
import EquipmentDialog from '../../components/app/EquipmentDialog'
import AssetHistoryDialog from '../../components/app/AssetHistoryDialog'
import AssetMetadata from '../../components/app/AssetMetadata'
import '../../styles/operations.css'

export default function SensorsPage() {
  const { operations, changeOperations, loading, error, reload } = useOperations()
  const { farmWorkspace, currentFarm } = useOutletContext()
  const { can } = useAuth()
  const manage = can(PERMISSIONS.SENSORS_MANAGE)
  const create = manage || can(PERMISSIONS.SENSORS_CREATE)
  const [filters, setFilters] = useState({ farm: '', zone: '', status: '', protocol: '', search: '' })
  const [dialog, setDialog] = useState(null)
  const [notice, setNotice] = useState('')
  const [history, setHistory] = useState(null)
  const rows = operations.sensorNodes.map((node) => getOperationalSensor(node, farmWorkspace)).filter((node) =>
    (!filters.farm || node.farm?.id === Number(filters.farm)) && (!filters.zone || node.zoneId === Number(filters.zone))
    && (!filters.status || node.displayStatus === filters.status) && (!filters.protocol || node.protocol === filters.protocol)
    && `${node.deviceCode} ${node.name} ${node.serialNumber} ${node.macAddress}`.toLowerCase().includes(filters.search.trim().toLowerCase()))
  const select = (key, label, options) => <label>{label}<select aria-label={label} value={filters[key]} onChange={(event) => setFilters({ ...filters, [key]: event.target.value, ...(key === 'farm' ? { zone: '' } : {}) })}><option value="">All {label.toLowerCase()}</option>{options.map(([id, name]) => <option key={id} value={id}>{name}</option>)}</select></label>
  const open = (record, mode = 'edit') => setDialog({ record, mode })
  const save = async (values) => { await changeOperations({ kind: 'sensor', id: dialog.record?.id, action: dialog.mode === 'toggle' ? 'toggle' : 'save', values }, farmWorkspace); setNotice('Sensor saved successfully.'); setDialog(null) }
  return <div className="app-ui operations-page">
    <ApiState loading={loading} error={error} reload={reload} />
    <PageHeader eyebrow="SENSOR NETWORK" title="Sensor Nodes" description="Registration, availability, and collection status across your farms." actions={create ? <button className="app-ui-button app-ui-button--primary" onClick={() => open()}>+ Register Sensor</button> : <StatusBadge status="INFO" label="Read-only access" />} />
    <p className="operations-note">Enabled sensors are eligible for collection. Disabled sensors retain their readings. Times use Vietnam time (UTC+7).</p>
    {notice && <p role="status" className="management-success">{notice}</p>}
    <FilterBar label="Sensor filters" actions={<button type="button" className="app-ui-button" onClick={() => setFilters({ farm: '', zone: '', status: '', protocol: '', search: '' })}>Reset filters</button>}>
      {select('farm', 'Farm', farmWorkspace.farms.map(({ id, name }) => [id, name]))}{select('zone', 'Zone', farmWorkspace.zones.filter(({ farmId }) => !filters.farm || farmId === Number(filters.farm)).map(({ id, name }) => [id, name]))}
      {select('status', 'Status', [['ONLINE', 'Online'], ['OFFLINE', 'Offline'], ['INACTIVE', 'Disabled']])}{select('protocol', 'Protocol', SENSOR_PROTOCOLS.map((value) => [value, value]))}
      <label>Search<input type="search" value={filters.search} placeholder="Code, name, MAC or serial" onChange={(event) => setFilters({ ...filters, search: event.target.value })} /></label>
    </FilterBar>
    <DataTable caption="Sensor nodes" rows={rows} columns={[
      { key: 'deviceCode', header: 'Device Code', render: (code, row) => <Link className="operations-link" to={`/app/sensors/${row.id}`}>{code}</Link> },
      { key: 'name', header: 'Name' }, { key: 'farm', header: 'Farm', render: farm => farm?.name ?? 'Unassigned' }, { key: 'zone', header: 'Zone', render: (zone) => zone?.name ?? 'Unassigned' }, { key: 'protocol', header: 'Protocol' },
      { key: 'asset', header: 'Asset / warranty', render: (_, row) => <><AssetMetadata record={row} />{manage && <button type="button" onClick={() => setHistory(row)}>History</button>}</> },
      { key: 'rental', header: 'Rental', render: rental => rental ? <><StatusBadge status={rental.status} /><p>Farm #{rental.farmId} · {displayTime(rental.endAt)}</p></> : 'Not assigned to a rental' },
      { key: 'batteryPercent', header: 'Battery', render: (value) => <BatteryIndicator value={value} /> }, { key: 'displayStatus', header: 'Status', render: (status) => <StatusBadge status={status} label={status === 'INACTIVE' ? 'Disabled' : undefined} /> },
      { key: 'lastSeenAt', header: 'Last Seen', render: displayTime }, { key: 'lastCollectedAt', header: 'Last Collected', render: displayTime },
      { key: 'actions', header: 'Actions', render: (_, row) => manage ? <div className="management-row-actions"><button onClick={() => open(row)}>Edit Sensor</button><button onClick={() => open(row, 'assign')}>Assign to Zone</button><button onClick={() => open(row, 'toggle')}>{row.isActive ? 'Disable' : 'Enable'}</button></div> : <Link className="operations-link" to={`/app/sensors/${row.id}`}>View</Link> },
    ]} clientPageSize={10} footer={`${rows.length} of ${operations.sensorNodes.length} sensors`} />
    {dialog && (manage || (create && !dialog.record)) && <EquipmentDialog kind="sensor" {...dialog} workspace={farmWorkspace} operations={operations} currentFarm={currentFarm} onSave={save} onClose={() => setDialog(null)} />}
    {manage && history && <AssetHistoryDialog kind="sensor" record={history} onClose={() => setHistory(null)} />}
  </div>
}

