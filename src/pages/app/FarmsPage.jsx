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
import { RentalSupplementZoneAction } from './RentalSupplements'
import { CropConversionZoneAction } from './CropConversions'
import { ZoneExpansionFarmAction, ZoneExpansionLinks } from './ZoneExpansion'
import InstallationAcceptanceTile from '../../components/app/InstallationAcceptanceTile'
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
    if (!canManage) throw new Error('Vai trò này chỉ có quyền xem.')
    const next = await changeFarmRecord({ kind: dialog.kind, id: dialog.record?.id, values })
    if (!dialog.record) {
      if (dialog.kind === 'farm') { selectFarm(next.farms.at(-1).id); setSelectedZoneId(null) }
      else { const added = next.zones.at(-1); selectFarm(added.farmId); setSelectedZoneId(added.id) }
    }
    setNotice(`Đã lưu ${dialog.kind === 'farm' ? 'Nông trại' : 'Khu vực'}.`)
    setDialog(null)
  }
  return <div className="app-ui farms-page">
    <PageHeader eyebrow="DANH MỤC NÔNG TRẠI" title="Nông trại và khu vực" description="Xem nông trại, khu vực canh tác và phạm vi đo của cảm biến."
      actions={canManage ? <><button className="app-ui-button" onClick={() => openDialog('farm')}>+ Thêm nông trại</button><button className="app-ui-button app-ui-button--primary" disabled={!farm} onClick={() => openDialog('zone')}>+ Thêm khu vực</button></> : <StatusBadge status="INFO" label="Chỉ có quyền xem" />} />
    <p className="admin-scope-note">Các nông trại và khu vực bạn có quyền truy cập.</p>
    {notice && <p className="farm-success" role="status">{notice}</p>}
    <div className="farms-layout">
      <SectionCard title="Danh sách nông trại" description={`${farms.length} nông trại · ${zones.length} khu vực`} className="farm-hierarchy">
        <nav aria-label="Danh sách nông trại và khu vực"><ul>{farms.map((item) => <li key={item.id}>
          <button className="farm-tree-farm" aria-current={farm?.id === item.id ? 'true' : undefined} onClick={() => { selectFarm(item.id); setSelectedZoneId(null) }}>{item.name}<small>{zones.filter(({ farmId }) => farmId === item.id).length} zones</small></button>
          <ul>{zones.filter(({ farmId }) => farmId === item.id).map((child) => <li key={child.id}><button className="farm-tree-zone" aria-current={zone?.id === child.id ? 'true' : undefined} onClick={() => { selectFarm(item.id); setSelectedZoneId(child.id) }}>{child.name}</button></li>)}</ul>
        </li>)}</ul></nav>
        {!farms.length && <EmptyState title="Chưa có nông trại" />}
      </SectionCard>
      <div className="farm-detail-column">
        {farm ? <>
          <SectionCard title={farm.name} description={farm.description} actions={canManage ? <button className="app-ui-button" onClick={() => openDialog('farm', farm)}>Chỉnh sửa nông trại</button>
            : can(PERMISSIONS.RENTAL_SUPPLEMENTS) && <ZoneExpansionFarmAction key={farm.id} farmId={farm.id} />}>
            {farm.boundaryReference && <p role="status">Ranh giới khảo sát tham khảo – Chưa kích hoạt</p>}
            {farm.areaHectares != null && <p>Diện tích theo polygon {farm.areaHectares.toLocaleString('vi-VN', { maximumFractionDigits: 4 })} ha</p>}
            <FarmZoneMap farm={farm} zones={farmZones} selectedZoneId={zone?.id} onSelect={setSelectedZoneId} nodes={sensorNodes} />
          </SectionCard>
          {can(PERMISSIONS.INSTALLATIONS_CONFIRM) && <InstallationAcceptanceTile farmId={farm.id} />}
          {!canManage && can(PERMISSIONS.RENTAL_SUPPLEMENTS) && <ZoneExpansionLinks farmId={farm.id} />}
          <FarmAccess farm={farm} onChanged={() => changeFarmRecord({ kind: 'reload' })} />
          <FarmSurveys key={farm.id} farmId={farm.id} />
          <SectionCard title="Chi tiết khu vực đã chọn" description={zone ? 'Phạm vi đo của cảm biến và ranh giới' : 'Chọn hoặc thêm khu vực canh tác'} actions={zone && (canManage
            ? <button className="app-ui-button" onClick={() => openDialog('zone', zone)}>Chỉnh sửa khu vực</button>
            : can(PERMISSIONS.RENTAL_SUPPLEMENTS) && <span key={zone.id}>
              <RentalSupplementZoneAction zoneId={zone.id} />{' '}
              <CropConversionZoneAction zoneId={zone.id} />
            </span>)}>
            {zone ? <dl className="farm-detail-grid">
              <div><dt>Tên</dt><dd>{zone.name}</dd></div><div><dt>Mô tả</dt><dd>{zone.description || 'Chưa có mô tả'}</dd></div>
              <div><dt>Số cảm biến</dt><dd>{zoneNodes.length}</dd></div><div><dt>Số cảm biến trực tuyến / mất kết nối</dt><dd>{zoneNodes.filter(({ status }) => status === 'ONLINE').length} trực tuyến / {zoneNodes.filter(({ status }) => status === 'OFFLINE').length} offline</dd></div>
              <div><dt>Tọa độ</dt><dd>{zone.latitude?.toFixed(5) ?? 'Chưa ghi nhận'}, {zone.longitude?.toFixed(5) ?? 'Chưa ghi nhận'}</dd></div><div><dt>Diện tích theo polygon</dt><dd>{zone.areaHectares == null ? 'Chưa ghi nhận' : zone.areaHectares.toLocaleString('vi-VN', { maximumFractionDigits: 4 }) + ' ha'}</dd></div>
            </dl> : <EmptyState title="Chưa có khu vực" description="Khu vực và phạm vi đo của cảm biến sẽ hiển thị sau khi được cấu hình." />}
          </SectionCard>
        </> : <EmptyState title="Chưa chọn nông trại" description="Thêm nông trại để bắt đầu quản lý các khu vực." />}
      </div>
    </div>
    {canManage && dialog && <FarmRecordDialog key={`${dialog.kind}-${dialog.record?.id ?? 'new'}`} {...dialog} farm={farm} farms={farms} onSave={save} onClose={() => setDialog(null)} />}
  </div>
}
