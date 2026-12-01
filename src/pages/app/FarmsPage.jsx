import FarmAccess from '../../components/app/FarmAccess'
import FarmSurveys from '../../components/app/FarmSurveys'
import { useState } from 'react'
import { useOutletContext } from 'react-router-dom'
import { useAuth } from '../../context/AuthContext'
import { PERMISSIONS } from '../../config/permissions'
import { useOperations } from '../../context/OperationsContext'
import { PageHeader, SectionCard, EmptyState, StatusBadge } from '../../components/app/ui'
import FarmRecordDialog from '../../components/app/FarmRecordDialog'
import FarmZoneMap from '../../components/app/FarmZoneMap'
import '../../styles/admin-workspace.css'

export default function FarmsPage() {
  const { currentFarm, selectFarm, farmWorkspace, changeFarmRecord } = useOutletContext()
  const { can } = useAuth()
  const { operations } = useOperations()
  const { sensorNodes } = operations
  const canManage = can(PERMISSIONS.FARMS_MANAGE)
  const [selectedZoneId, setSelectedZoneId] = useState(null)
  const [dialog, setDialog] = useState(null)
  const [notice, setNotice] = useState('')
  const { farms, zones } = farmWorkspace
  const farm = farms.find(({ id }) => id === currentFarm.id)
  const farmZones = zones.filter(({ farmId }) => farmId === farm?.id)
  const zone = farmZones.find(({ id }) => id === selectedZoneId) ?? farmZones[0]
  const zoneNodes = sensorNodes.filter(({ zoneId }) => zoneId === zone?.id)
  const openDialog = (kind, record) => { if (canManage) setDialog({ kind, record }) }
  const save = async (values) => {
    if (!canManage) throw new Error("Vai trò này chỉ được xem.")
    const next = await changeFarmRecord({ kind: dialog.kind, id: dialog.record?.id, values })
    if (!dialog.record) {
      if (dialog.kind === 'farm') { selectFarm(next.farms.at(-1).id); setSelectedZoneId(null) }
      else { const added = next.zones.at(-1); selectFarm(added.farmId); setSelectedZoneId(added.id) }
    }
    setNotice(`${dialog.kind === 'farm' ? "Nông trại" : "Khu vực"} đã lưu thành công.`)
    setDialog(null)
  }
  return <div className="app-ui farms-page">
    <PageHeader eyebrow="DANH SÁCH NÔNG TRẠI" title="Nông trại và khu vực" description="Xem nông trại, vùng trồng và phạm vi cảm biến."
      actions={canManage ? <><button className="app-ui-button" onClick={() => openDialog('farm')}>+ Thêm nông trại</button><button className="app-ui-button app-ui-button--primary" disabled={!farm} onClick={() => openDialog('zone')}>+ Thêm khu vực</button></> : <StatusBadge status="INFO" label="Chỉ được xem" />} />
    <p className="admin-scope-note">Nông trại và khu vực trong phạm vi được cấp quyền.</p>
    {notice && <p className="farm-success" role="status">{notice}</p>}
    <div className="farms-layout">
      <SectionCard title="Cấu trúc nông trại" description={`${farms.length} nông trại · ${zones.length} khu vực`} className="farm-hierarchy">
        <nav aria-label="Cấu trúc nông trại và khu vực"><ul>{farms.map((item) => <li key={item.id}>
          <button className="farm-tree-farm" aria-current={farm?.id === item.id ? 'true' : undefined} onClick={() => { selectFarm(item.id); setSelectedZoneId(null) }}>{item.name}<small>{zones.filter(({ farmId }) => farmId === item.id).length} khu vực</small></button>
          <ul>{zones.filter(({ farmId }) => farmId === item.id).map((child) => <li key={child.id}><button className="farm-tree-zone" aria-current={zone?.id === child.id ? 'true' : undefined} onClick={() => { selectFarm(item.id); setSelectedZoneId(child.id) }}>{child.name}</button></li>)}</ul>
        </li>)}</ul></nav>
        {!farms.length && <EmptyState title="Chưa có nông trại" />}
      </SectionCard>
      <div className="farm-detail-column">
        {farm ? <>
          <SectionCard title={farm.name} description={farm.description} actions={canManage && <button className="app-ui-button" onClick={() => openDialog('farm', farm)}>Chỉnh sửa nông trại</button>}>
            <FarmZoneMap farm={farm} zones={farmZones} selectedZoneId={zone?.id} onSelect={setSelectedZoneId} nodes={sensorNodes} />
          </SectionCard>
          <FarmAccess farm={farm} onChanged={() => changeFarmRecord({ kind: 'reload' })} />
          <FarmSurveys key={farm.id} farmId={farm.id} />
          <SectionCard title="Chi tiết khu vực đã chọn" description={zone ? "Thông tin phạm vi và ranh giới" : "Chọn hoặc thêm vùng trồng"} actions={canManage && zone && <button className="app-ui-button" onClick={() => openDialog('zone', zone)}>Chỉnh sửa khu vực</button>}>
            {zone ? <dl className="farm-detail-grid">
              <div><dt>Tên</dt><dd>{zone.name}</dd></div><div><dt>Mô tả</dt><dd>{zone.description || "Chưa có mô tả"}</dd></div>
              <div><dt>Số cảm biến</dt><dd>{zoneNodes.length}</dd></div><div><dt>Số đang kết nối / mất kết nối</dt><dd>{zoneNodes.filter(({ status }) => status === 'ONLINE').length} đang kết nối / {zoneNodes.filter(({ status }) => status === 'OFFLINE').length} mất kết nối</dd></div>
              <div><dt>Tọa độ</dt><dd>{zone.latitude?.toFixed(5) ?? "Chưa ghi nhận"}, {zone.longitude?.toFixed(5) ?? "Chưa ghi nhận"}</dd></div><div><dt>Tổng hợp ranh giới</dt><dd>{zone.boundarySummary || "Chưa ghi nhận ranh giới"}</dd></div>
            </dl> : <EmptyState title="Chưa có khu vực" description="Khu vực và phạm vi cảm biến sẽ hiển thị khi được cấu hình." />}
          </SectionCard>
        </> : <EmptyState title="Chưa chọn nông trại" description="Thêm nông trại để bắt đầu quản lý khu vực." />}
      </div>
    </div>
    {canManage && dialog && <FarmRecordDialog key={`${dialog.kind}-${dialog.record?.id ?? 'new'}`} {...dialog} farm={farm} farms={farms} onSave={save} onClose={() => setDialog(null)} />}
  </div>
}
