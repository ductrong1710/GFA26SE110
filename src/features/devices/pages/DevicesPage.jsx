import DetailAction from '../../../shared/ui/DetailAction'
import ApiState from '../../../shared/components/ApiState'
import { useState } from 'react'
import { useOutletContext, useSearchParams } from 'react-router-dom'
import { useAuth } from '../../../app/providers/AuthContext'
import { useOperations } from '../../../app/providers/OperationsContext'
import { PERMISSIONS } from '../../../app/config/permissions'
import { displayTime } from '../../../shared/utils/display'
import { GATEWAY_LABELS, UAV_GATEWAY, assignedUavLabel, getGatewayLastSync } from '../../../shared/api/selectors'
import { PageHeader, DataTable, StatusBadge, BatteryIndicator, FilterBar } from '../../../shared/ui'
import EquipmentDialog from '../../public/components/EquipmentDialog'
import PiPairingDialog from '../components/PiPairingDialog'
import GatewayCredentialDialog from '../components/GatewayCredentialDialog'
import AssetHistoryDialog from '../components/AssetHistoryDialog'
import AssetMetadata from '../components/AssetMetadata'
import GatewayDetailDialog, { GatewayTypeBadge } from '../components/GatewayDetailDialog'
import { session } from '../../../shared/api/session'
import '../../../shared/styles/operations.css'

export default function DevicesPage() {
  const { operations, changeOperations, loading, error, reload } = useOperations()
  const { farmWorkspace, currentFarm } = useOutletContext()
  const { can, user, activeRole } = useAuth()
  const manage = can(PERMISSIONS.DEVICES_MANAGE)
  const create = manage || can(PERMISSIONS.DEVICES_CREATE)
  const [params, setParams] = useSearchParams()
  const selectedType = params.get('gatewayType')
  const gatewayType = Object.hasOwn(GATEWAY_LABELS, selectedType) ? selectedType : ''
  const [tab, setTab] = useState(gatewayType ? 'gateway' : 'uav')
  const [farmId, setFarmId] = useState('')
  const [dialog, setDialog] = useState(null)
  const [pairingOwner, setPairingOwner] = useState(null)
  const [credential, setCredential] = useState(null)
  const [history, setHistory] = useState(null)
  const [detail, setDetail] = useState(null)
  const credentialOwner = `${user?.id}:${activeRole}:${session.identity()}`
  const [notice, setNotice] = useState('')
  const open = (kind, record, mode = 'edit') => setDialog({ kind, record, mode })
  const rentalColumn = { key: 'rental', header: 'Thuê thiết bị', render: rental => rental ? <><strong>{farmWorkspace.farms.find(f => f.id === rental.farmId)?.name ?? `Nông trại #${rental.farmId}`}</strong><p>{displayTime(rental.startAt)} – {displayTime(rental.endAt)}</p><StatusBadge status={rental.status} /></> : 'Chưa gán vào hợp đồng thuê' }
  const actions = { key: 'actions', header: 'Thao tác', render: (_, record) => <div className="management-row-actions">
    {tab === 'gateway' && <DetailAction onClick={() => setDetail({ id: record.id, owner: credentialOwner })} />}
    {manage ? <><button onClick={() => open(tab, record)}>Chỉnh sửa</button><button onClick={() => open(tab, record, 'toggle')}>{record.isActive ? 'Ngừng hoạt động' : 'Kích hoạt'}</button>
      {tab === 'gateway' && <>{record.gatewayType === UAV_GATEWAY && <button onClick={() => open('gateway', record, 'assign')}>{record.uavId ? 'Gán / Hủy gán' : 'Gán bộ thu'}</button>}<button onClick={() => setCredential({ gateway: record, owner: credentialOwner })}>Khóa truy cập</button></>}
    </> : tab === 'uav' && 'Chỉ xem'}
  </div> }
  const metadataColumn = { key: 'asset', header: 'Thiết bị / bảo hành', render: (_, row) => <><AssetMetadata record={row} />{manage && <button type="button" onClick={() => setHistory({ kind: tab, record: row })}>Lịch sử</button>}</> }
  const uavColumns = [metadataColumn,
    { key: 'code', header: 'Mã' }, { key: 'name', header: 'Tên' }, { key: 'platform', header: 'Nền tảng', render: (platform) => (platform ?? 'Chưa cung cấp').replaceAll('_', ' ') }, { key: 'model', header: 'Mẫu thiết bị' },
    { key: 'status', header: 'Trạng thái', render: (status) => <StatusBadge status={status} /> }, { key: 'batteryPercent', header: 'Pin', render: (value) => <BatteryIndicator value={value} /> },
    { key: 'gpsSupport', header: 'Hỗ trợ GPS' }, { key: 'telemetrySupport', header: 'Hỗ trợ dữ liệu bay' }, { key: 'lastSeenAt', header: 'Liên lạc lần cuối', render: displayTime }, rentalColumn, actions,
  ]
  const gatewayColumns = [metadataColumn,
    { key: 'code', header: 'Mã' }, { key: 'name', header: 'Tên' }, { key: 'uavId', header: 'Thiết bị bay được gán', render: (_, row) => assignedUavLabel(row, operations.uavs) },
    { key: 'gatewayType', header: 'Loại bộ thu dữ liệu', render: type => <GatewayTypeBadge type={type} /> }, { key: 'softwareVersion', header: 'Phiên bản phần mềm nhúng' },
    { key: 'batteryPercent', header: 'Pin', render: value => <BatteryIndicator value={value} /> },
    { key: 'status', header: 'Trạng thái', render: (status) => <StatusBadge status={status} /> }, { key: 'lastSeenAt', header: 'Liên lạc lần cuối', render: displayTime },
    { key: 'lastSync', header: 'Đồng bộ lần cuối', render: (_, row) => displayTime(getGatewayLastSync(row.id, operations.syncBatches)) }, rentalColumn, actions,
  ]
  const rows = (tab === 'uav' ? operations.uavs : operations.gateways).filter((record) => !farmId || record.rental?.farmId === Number(farmId))
  return <div className="app-ui operations-page">
    <ApiState loading={loading} error={error} reload={reload} />
    <p className="operations-note">Trạng thái bộ thu dựa trên liên lạc với hệ thống trong 90 giây gần nhất. Trang tự cập nhật mỗi 10 giây khi đang mở.</p>
    <PageHeader eyebrow="DANH MỤC THIẾT BỊ" title="Thiết bị bay và bộ thu dữ liệu" description="Quản lý thông tin, tính năng thiết bị và liên kết bộ thu." actions={create ? <button className="app-ui-button app-ui-button--primary" onClick={() => open(tab)}>+ Đăng ký {tab === 'uav' ? 'UAV' : 'Bộ thu dữ liệu'}</button> : <StatusBadge status="INFO" label="Chỉ có quyền xem" />} />
    <p className="operations-note">Thiết bị trong phạm vi truy cập. Trạng thái, mức pin và thời điểm liên lạc là dữ liệu do thiết bị ghi nhận và đồng bộ.</p>
    {notice && <p className="management-success" role="status">{notice}</p>}
    <div role="tablist" aria-label="Nhóm thiết bị" className="operations-tabs" onKeyDown={(event) => {
      if (!['ArrowLeft', 'ArrowRight', 'Home', 'End'].includes(event.key)) return
      event.preventDefault()
      const next = event.key === 'Home' ? 'uav' : event.key === 'End' ? 'gateway' : tab === 'uav' ? 'gateway' : 'uav'
      setTab(next); event.currentTarget.querySelector(`#devices-${next}-tab`).focus()
    }}>{[['uav', 'Thiết bị bay'], ['gateway', 'Bộ thu dữ liệu']].map(([key, label]) => <button key={key} id={`devices-${key}-tab`} role="tab" aria-selected={tab === key} aria-controls={`devices-${key}-panel`} tabIndex={tab === key ? 0 : -1} onClick={() => setTab(key)}>{label}</button>)}</div>
    {tab === 'gateway' && manage && <div className="management-row-actions">
      <button type="button" className="app-ui-button" onClick={() => setPairingOwner(credentialOwner)}>Ghép nối Raspberry Pi</button>
    </div>}
    <FilterBar label="Bộ lọc thiết bị"><label>Nông trại<select aria-label="Nông trại" value={farmId} onChange={(event) => setFarmId(event.target.value)}><option value="">Tất cả nông trại</option>{farmWorkspace.farms.map((farm) => <option key={farm.id} value={farm.id}>{farm.name}</option>)}</select></label>
      {tab === 'gateway' && <label>Loại bộ thu dữ liệu<select value={gatewayType} onChange={event => {
        const next = new URLSearchParams(params)
        if (event.target.value) next.set('gatewayType', event.target.value)
        else next.delete('gatewayType')
        setParams(next, { replace: true })
      }}><option value="">Tất cả loại bộ thu</option>{Object.entries(GATEWAY_LABELS).map(([type, label]) => <option key={type} value={type}>{label}</option>)}</select></label>}
    </FilterBar>
    <div role="tabpanel" id={`devices-${tab}-panel`} aria-labelledby={`devices-${tab}-tab`}>
      <DataTable caption={tab === 'uav' ? 'Danh sách thiết bị bay' : 'Danh sách bộ thu'} className="operations-inventory-table" rows={rows} columns={tab === 'uav' ? uavColumns : gatewayColumns} clientPageSize={10} footer={`${rows.length} ${tab === 'uav' ? 'Thiết bị bay' : 'gateways'} · Giờ Việt Nam (UTC+7)`} />
    </div>
    {dialog && (manage || (create && !dialog.record)) && <EquipmentDialog {...dialog} workspace={farmWorkspace} operations={operations} currentFarm={currentFarm} onClose={() => setDialog(null)} onSave={async (values) => { await changeOperations({ kind: dialog.kind, id: dialog.record?.id, action: ['assign', 'toggle'].includes(dialog.mode) ? dialog.mode : 'save', values }, farmWorkspace); setNotice('Đã lưu thiết bị.'); setDialog(null) }} />}
    {manage && pairingOwner === credentialOwner && <PiPairingDialog gateways={operations.gateways} onClose={() => setPairingOwner(null)} />}
    {manage && credential?.owner === credentialOwner && <GatewayCredentialDialog gateway={credential.gateway} onClose={() => setCredential(null)} />}
    {manage && history && <AssetHistoryDialog {...history} onClose={() => setHistory(null)} />}
    {detail?.owner === credentialOwner && <GatewayDetailDialog key={detail.id} id={detail.id} canManage={manage} uavs={operations.uavs} farms={farmWorkspace.farms} onClose={() => setDetail(null)} />}
  </div>
}

