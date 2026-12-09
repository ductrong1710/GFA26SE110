import ApiState from '../../../shared/components/ApiState'
import { useState } from 'react'
import { Link, useOutletContext } from 'react-router-dom'
import { useAuth } from '../../../app/providers/AuthContext'
import { useOperations } from '../../../app/providers/OperationsContext'
import { PERMISSIONS } from '../../../app/config/permissions'
import { SENSOR_PROTOCOLS, getOperationalSensor } from '../../../shared/api/selectors'
import { displayTime } from '../../../shared/utils/display'
import { PageHeader, DataTable, FilterBar, StatusBadge, BatteryIndicator } from '../../../shared/ui'
import EquipmentDialog from '../../public/components/EquipmentDialog'
import AssetHistoryDialog from '../../devices/components/AssetHistoryDialog'
import AssetMetadata from '../../devices/components/AssetMetadata'
import '../../../shared/styles/operations.css'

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
  const select = (key, label, options) => <label>{label}<select aria-label={label} value={filters[key]} onChange={(event) => setFilters({ ...filters, [key]: event.target.value, ...(key === 'farm' ? { zone: '' } : {}) })}><option value="">Tất cả {label.toLowerCase()}</option>{options.map(([id, name]) => <option key={id} value={id}>{name}</option>)}</select></label>
  const open = (record, mode = 'edit') => setDialog({ record, mode })
  const save = async (values) => { await changeOperations({ kind: 'sensor', id: dialog.record?.id, action: dialog.mode === 'toggle' ? 'toggle' : 'save', values }, farmWorkspace); setNotice('Đã lưu cảm biến.'); setDialog(null) }
  return <div className="app-ui operations-page">
    <ApiState loading={loading} error={error} reload={reload} />
    <PageHeader eyebrow="MẠNG LƯỚI CẢM BIẾN" title="Quản lý nút cảm biến" description="Quản lý đăng ký và theo dõi tình trạng thu thập của các cảm biến." actions={create ? <button className="app-ui-button app-ui-button--primary" onClick={() => open()}>+ Đăng ký cảm biến</button> : <StatusBadge status="INFO" label="Chỉ có quyền xem" />} />
    <p className="operations-note">Hệ thống thu thập dữ liệu từ cảm biến đang bật và giữ lại kết quả đo của cảm biến đã tắt. Thời gian hiển thị theo giờ Việt Nam (UTC+7).</p>
    {notice && <p role="status" className="management-success">{notice}</p>}
    <FilterBar label="Bộ lọc cảm biến" actions={<button type="button" className="app-ui-button" onClick={() => setFilters({ farm: '', zone: '', status: '', protocol: '', search: '' })}>Đặt lại bộ lọc</button>}>
      {select('nông trại', 'Nông trại', farmWorkspace.farms.map(({ id, name }) => [id, name]))}{select('khu vực', 'Khu vực', farmWorkspace.zones.filter(({ farmId }) => !filters.farm || farmId === Number(filters.farm)).map(({ id, name }) => [id, name]))}
      {select('status', 'Trạng thái', [['ONLINE', 'Trực tuyến'], ['OFFLINE', 'Mất kết nối'], ['INACTIVE', 'Đã tắt']])}{select('protocol', 'Giao thức', SENSOR_PROTOCOLS.map((value) => [value, value]))}
      <label>Tìm kiếm<input type="search" value={filters.search} placeholder="Mã, tên, địa chỉ MAC hoặc số sê-ri" onChange={(event) => setFilters({ ...filters, search: event.target.value })} /></label>
    </FilterBar>
    <DataTable caption="Nút cảm biến" rows={rows} columns={[
      { key: 'deviceCode', header: 'Mã thiết bị', render: (code, row) => <Link className="operations-link" to={`/app/sensors/${row.id}`}>{code}</Link> },
      { key: 'name', header: 'Tên' }, { key: 'farm', header: 'Nông trại', render: farm => farm?.name ?? 'Chưa phân công' }, { key: 'zone', header: 'Khu vực', render: (zone) => zone?.name ?? 'Chưa phân công' }, { key: 'protocol', header: 'Giao thức' },
      { key: 'asset', header: 'Thiết bị / bảo hành', render: (_, row) => <><AssetMetadata record={row} />{manage && <button type="button" onClick={() => setHistory(row)}>Lịch sử</button>}</> },
      { key: 'rental', header: 'Thuê thiết bị', render: rental => rental ? <><StatusBadge status={rental.status} /><p>Nông trại #{rental.farmId} · {displayTime(rental.endAt)}</p></> : 'Chưa gán vào hợp đồng thuê' },
      { key: 'batteryPercent', header: 'Pin', render: (value) => <BatteryIndicator value={value} /> }, { key: 'displayStatus', header: 'Trạng thái', render: (status) => <StatusBadge status={status} label={status === 'INACTIVE' ? 'Đã tắt' : undefined} /> },
      { key: 'lastSeenAt', header: 'Liên lạc lần cuối', render: displayTime }, { key: 'lastCollectedAt', header: 'Thu thập lần cuối', render: displayTime },
      { key: 'actions', header: 'Thao tác', render: (_, row) => manage ? <div className="management-row-actions"><button onClick={() => open(row)}>Chỉnh sửa cảm biến</button><button onClick={() => open(row, 'assign')}>Gán vào khu vực</button><button onClick={() => open(row, 'toggle')}>{row.isActive ? 'Tắt' : 'Bật'}</button></div> : <Link className="operations-link" to={`/app/sensors/${row.id}`}>Xem</Link> },
    ]} clientPageSize={10} footer={`${rows.length} trên ${operations.sensorNodes.length} cảm biến`} />
    {dialog && (manage || (create && !dialog.record)) && <EquipmentDialog kind="sensor" {...dialog} workspace={farmWorkspace} operations={operations} currentFarm={currentFarm} onSave={save} onClose={() => setDialog(null)} />}
    {manage && history && <AssetHistoryDialog kind="sensor" record={history} onClose={() => setHistory(null)} />}
  </div>
}

