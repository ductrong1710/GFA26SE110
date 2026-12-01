import ApiState from '../../components/app/ApiState'
import { useState } from 'react'
import { useOutletContext } from 'react-router-dom'
import { useAuth } from '../../context/AuthContext'
import { useOperations } from '../../context/OperationsContext'
import { PERMISSIONS } from '../../config/permissions'
import { displayTime } from '../../utils/display'
import { getGatewayLastSync } from '../../services/api/selectors'
import { PageHeader, DataTable, StatusBadge, BatteryIndicator, FilterBar } from '../../components/app/ui'
import EquipmentDialog from '../../components/app/EquipmentDialog'
import GatewayCredentialDialog from '../../components/app/GatewayCredentialDialog'
import { session } from '../../services/api/session'
import '../../styles/operations.css'

export default function DevicesPage() {
  const { operations, changeOperations, loading, error, reload } = useOperations()
  const { farmWorkspace, currentFarm } = useOutletContext()
  const { can, user, activeRole } = useAuth()
  const manage = can(PERMISSIONS.DEVICES_MANAGE)
  const create = manage || can(PERMISSIONS.DEVICES_CREATE)
  const [tab, setTab] = useState('uav')
  const [farmId, setFarmId] = useState('')
  const [dialog, setDialog] = useState(null)
  const [credential, setCredential] = useState(null)
  const credentialOwner = `${user?.id}:${activeRole}:${session.identity()}`
  const [notice, setNotice] = useState('')
  const open = (kind, record, mode = 'edit') => setDialog({ kind, record, mode })
  const rentalColumn = { key: 'rental', header: "Thuê thiết bị", render: rental => rental ? <><strong>{farmWorkspace.farms.find(f => f.id === rental.farmId)?.name ?? `Nông trại #${rental.farmId}`}</strong><p>{displayTime(rental.startAt)} – {displayTime(rental.endAt)}</p><StatusBadge status={rental.status} /></> : "Chưa gán hợp đồng thuê" }
  const actions = { key: 'actions', header: "Thao tác", render: (_, record) => manage ? <div className="management-row-actions"><button onClick={() => open(tab, record)}>Chỉnh sửa</button><button onClick={() => open(tab, record, 'toggle')}>{record.isActive ? "Ngừng hoạt động" : "Kích hoạt"}</button>{tab === 'gateway' && <><button onClick={() => open('gateway', record, 'assign')}>{record.uavId ? "Gán / Gỡ" : "Gán bộ thu"}</button><button onClick={() => setCredential({ gateway: record, owner: credentialOwner })}>Khóa truy cập</button></>}</div> : "Chỉ xem" }
  const uavColumns = [
    { key: 'code', header: "Mã" }, { key: 'name', header: "Tên" }, { key: 'platform', header: "Nền tảng", render: (platform) => (platform ?? "Chưa cung cấp").replaceAll('_', ' ') }, { key: 'model', header: "Mẫu thiết bị" },
    { key: 'status', header: "Trạng thái", render: (status) => <StatusBadge status={status} /> }, { key: 'batteryPercent', header: "Pin", render: (value) => <BatteryIndicator value={value} /> },
    { key: 'gpsSupport', header: "Hỗ trợ GPS" }, { key: 'telemetrySupport', header: "Hỗ trợ dữ liệu vận hành" }, { key: 'lastSeenAt', header: "Liên lạc gần nhất", render: displayTime }, rentalColumn, actions,
  ]
  const gatewayColumns = [
    { key: 'code', header: "Mã" }, { key: 'name', header: "Tên" }, { key: 'uavId', header: "Thiết bị bay được gán", render: (id) => operations.uavs.find((uav) => uav.id === id)?.code ?? "Chưa phân công" },
    { key: 'gatewayType', header: "Loại thiết bị", render: (type) => (type ?? "Chưa cung cấp").replaceAll('_', ' ') }, { key: 'softwareVersion', header: "Phiên bản phần mềm" },
    { key: 'status', header: "Trạng thái", render: (status) => <StatusBadge status={status} /> }, { key: 'lastSeenAt', header: "Liên lạc gần nhất", render: displayTime },
    { key: 'lastSync', header: "Đồng bộ gần nhất", render: (_, row) => displayTime(getGatewayLastSync(row.id, operations.syncBatches)) }, rentalColumn, actions,
  ]
  const rows = (tab === 'uav' ? operations.uavs : operations.gateways).filter((record) => !farmId || record.rental?.farmId === Number(farmId))
  return <div className="app-ui operations-page">
    <ApiState loading={loading} error={error} reload={reload} />
    <p className="operations-note">Trạng thái bộ thu dựa trên liên lạc trong 90 giây gần nhất. Trang cập nhật mỗi 10 giây khi đang mở.</p>
    <PageHeader eyebrow="DANH SÁCH THIẾT BỊ" title="Thiết bị bay và bộ thu dữ liệu" description="Quản lý thông tin, tính năng thiết bị và phân công bộ thu." actions={create ? <button className="app-ui-button app-ui-button--primary" onClick={() => open(tab)}>+ Đăng ký {tab === 'uav' ? 'UAV' : "Bộ thu dữ liệu"}</button> : <StatusBadge status="INFO" label="Chỉ được xem" />} />
    <p className="operations-note">Thiết bị được phép truy cập · Trạng thái, pin và giờ liên lạc là dữ liệu ghi nhận, không phải lệnh bay. Thiết bị thực hiện đồng bộ.</p>
    {notice && <p className="management-success" role="status">{notice}</p>}
    <div role="tablist" aria-label="Nhóm thiết bị" className="operations-tabs" onKeyDown={(event) => {
      if (!['ArrowLeft', 'ArrowRight', "Điểm xuất phát", "Kết thúc"].includes(event.key)) return
      event.preventDefault()
      const next = event.key === 'Home' ? 'uav' : event.key === 'End' ? 'gateway' : tab === 'uav' ? 'gateway' : 'uav'
      setTab(next); event.currentTarget.querySelector(`#devices-${next}-tab`).focus()
    }}>{[['uav', 'UAVs'], ['gateway', "Bộ thu di động"]].map(([key, label]) => <button key={key} id={`devices-${key}-tab`} role="tab" aria-selected={tab === key} aria-controls={`devices-${key}-panel`} tabIndex={tab === key ? 0 : -1} onClick={() => setTab(key)}>{label}</button>)}</div>
    <FilterBar label="Bộ lọc thiết bị"><label>Nông trại<select aria-label="Nông trại" value={farmId} onChange={(event) => setFarmId(event.target.value)}><option value="">Tất cả nông trại</option>{farmWorkspace.farms.map((farm) => <option key={farm.id} value={farm.id}>{farm.name}</option>)}</select></label></FilterBar>
    <div role="tabpanel" id={`devices-${tab}-panel`} aria-labelledby={`devices-${tab}-tab`}>
      <DataTable caption={tab === 'uav' ? "Danh sách thiết bị bay" : "Danh sách bộ thu di động"} className="operations-inventory-table" rows={rows} columns={tab === 'uav' ? uavColumns : gatewayColumns} clientPageSize={10} footer={`${rows.length} ${tab === 'uav' ? 'UAVs' : 'gateways'} · Giờ Việt Nam (UTC+7)`} />
    </div>
    {dialog && (manage || (create && !dialog.record)) && <EquipmentDialog {...dialog} workspace={farmWorkspace} operations={operations} currentFarm={currentFarm} onClose={() => setDialog(null)} onSave={async (values) => { await changeOperations({ kind: dialog.kind, id: dialog.record?.id, action: ['assign', 'toggle'].includes(dialog.mode) ? dialog.mode : 'save', values }, farmWorkspace); setNotice("Đã lưu thiết bị."); setDialog(null) }} />}
    {manage && credential?.owner === credentialOwner && <GatewayCredentialDialog gateway={credential.gateway} onClose={() => setCredential(null)} />}
  </div>
}

