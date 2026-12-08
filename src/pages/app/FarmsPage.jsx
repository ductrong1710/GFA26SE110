import FarmAccess from '../../components/app/FarmAccess'
import FarmSurveys from '../../components/app/FarmSurveys'
import { useState } from 'react'
import { Link, useOutletContext, useSearchParams } from 'react-router-dom'
import { useAuth } from '../../context/AuthContext'
import { PERMISSIONS } from '../../config/permissions'
import { ROLES } from '../../config/roles'
import { useOperations } from '../../context/OperationsContext'
import { PageHeader, SectionCard, EmptyState, StatusBadge, DataTable } from '../../components/app/ui'
import FarmZoneMap from '../../components/app/FarmZoneMap'
import { RentalSupplementZoneAction } from './RentalSupplements'
import { CropConversionZoneAction } from './CropConversions'
import { ZoneExpansionFarmAction, ZoneExpansionLinks } from './ZoneExpansion'
import InstallationAcceptanceTile from '../../components/app/InstallationAcceptanceTile'
import '../../styles/admin-workspace.css'

export default function FarmsPage() {
  const { currentFarm, selectFarm, farmWorkspace, changeFarmRecord } = useOutletContext()
  const { can, activeRole } = useAuth()
  const { operations } = useOperations()
  const { sensorNodes } = operations
  const administrator = activeRole === ROLES.ADMINISTRATOR
  const [searchParams, setSearchParams] = useSearchParams()
  const requestedFarmId = Number(searchParams.get('farmId'))
  const [selectedZoneId, setSelectedZoneId] = useState(null)
  const { farms, zones } = farmWorkspace
  const selectedFarmId = Number.isInteger(requestedFarmId) && farms.some(({ id }) => id === requestedFarmId)
    ? requestedFarmId
    : administrator ? null : currentFarm.id
  const farm = farms.find(({ id }) => id === selectedFarmId)
  const farmZones = zones.filter(({ farmId }) => farmId === farm?.id)
  const zone = farmZones.find(({ id }) => id === selectedZoneId) ?? farmZones[0]
  const zoneNodes = sensorNodes.filter(({ zoneId }) => zoneId === zone?.id)
  const farmColumns = [
    { key: 'name', header: 'Nông trại', render: (_, item) => <span className="farm-table-name">{item.name}</span> },
    { key: 'description', header: 'Địa chỉ / mô tả', render: value => value || 'Chưa có thông tin' },
    { key: 'zones', header: 'Khu vực', render: (_, item) => `${zones.filter(({ farmId }) => farmId === item.id).length} khu vực` },
    { key: 'area', header: 'Diện tích', render: (_, item) => item.areaHectares == null ? '—' : `${item.areaHectares.toLocaleString('vi-VN', { maximumFractionDigits: 4 })} ha` },
    { key: 'status', header: 'Trạng thái', render: (_, item) => <StatusBadge status={item.isActive ? 'SUCCESS' : 'INFO'} label={item.isActive ? 'Đang hoạt động' : 'Chưa kích hoạt'} /> },
    { key: 'actions', header: 'Thao tác', render: (_, item) => <button type="button" className="app-ui-button farm-table-view-button" onClick={() => { selectFarm(item.id); setSelectedZoneId(null); setSearchParams({ farmId: String(item.id) }) }}>Xem chi tiết</button> },
  ]
  return <div className="app-ui farms-page">
    <PageHeader eyebrow={farm ? 'CHI TIẾT NÔNG TRẠI' : 'DANH MỤC NÔNG TRẠI'} title="Nông trại và khu vực"
      description={farm ? 'Thông tin ranh giới, khu vực canh tác và báo cáo của nông trại đã chọn.' : 'Tra cứu danh sách nông trại; chọn một dòng để xem bản đồ, khu vực và báo cáo.'}
      actions={administrator && farm && <button type="button" className="app-ui-button" onClick={() => { setSelectedZoneId(null); setSearchParams({}) }}>Quay lại danh sách</button>} />
    {(!administrator || !farm) && <SectionCard title="Danh sách nông trại" description={`${farms.length} nông trại · ${zones.length} khu vực`}>
      <DataTable vietnamese caption="Danh sách nông trại" columns={farmColumns} rows={farms} clientPageSize={8} />
    </SectionCard>}
    {farm ? <>
      <SectionCard title={farm.name} description={farm.description || 'Chưa có địa chỉ hoặc mô tả'}
        actions={<StatusBadge status={farm.isActive ? 'SUCCESS' : 'INFO'} label={farm.isActive ? 'Đang hoạt động' : 'Chưa kích hoạt'} />}>
        <div className="farm-summary-grid">
          <div><span>Khu vực</span><strong>{farmZones.length}</strong></div>
          <div><span>Diện tích</span><strong>{farm.areaHectares == null ? 'Chưa ghi nhận' : `${farm.areaHectares.toLocaleString('vi-VN', { maximumFractionDigits: 4 })} ha`}</strong></div>
          <div><span>Ranh giới</span><strong>{farm.boundaryReference ? 'Đang tham khảo' : farm.boundary ? 'Đã ghi nhận' : 'Chưa ghi nhận'}</strong></div>
        </div>
        {farm.boundaryReference && <p className="farm-boundary-note">Ranh giới khảo sát chỉ mang tính tham khảo, chưa được kích hoạt.</p>}
        <FarmZoneMap farm={farm} zones={farmZones} selectedZoneId={zone?.id} onSelect={setSelectedZoneId} nodes={sensorNodes} />
      </SectionCard>
      {zone && <SectionCard title={zone.name} description="Thông tin khu vực và phạm vi cảm biến">
        <dl className="farm-detail-grid">
          <div><dt>Mô tả</dt><dd>{zone.description || 'Chưa có mô tả'}</dd></div>
          <div><dt>Cảm biến</dt><dd>{zoneNodes.length} thiết bị · {zoneNodes.filter(({ status }) => status === 'ONLINE').length} trực tuyến · {zoneNodes.filter(({ status }) => status === 'OFFLINE').length} mất kết nối</dd></div>
          <div><dt>Tọa độ</dt><dd>{zone.latitude?.toFixed(5) ?? 'Chưa ghi nhận'}, {zone.longitude?.toFixed(5) ?? 'Chưa ghi nhận'}</dd></div>
          <div><dt>Diện tích</dt><dd>{zone.areaHectares == null ? 'Chưa ghi nhận' : `${zone.areaHectares.toLocaleString('vi-VN', { maximumFractionDigits: 4 })} ha`}</dd></div>
        </dl>
      </SectionCard>}
      {administrator && can(PERMISSIONS.INSTALLATIONS_REVIEW) && <SectionCard title="Báo cáo lắp đặt của KTV" description="Xem, đối chiếu và xử lý báo cáo kỹ thuật viên đã gửi cho nông trại này."
        actions={<Link className="app-ui-button" to={`/app/installation-reports?search=${encodeURIComponent(farm.name)}`}>Mở danh sách báo cáo</Link>}>
        <p className="farm-report-hint">Danh sách báo cáo có phân trang và bộ lọc riêng; thao tác duyệt hoặc yêu cầu chỉnh sửa nằm trong chi tiết từng báo cáo.</p>
      </SectionCard>}
      {!administrator && can(PERMISSIONS.INSTALLATIONS_CONFIRM) && <InstallationAcceptanceTile farmId={farm.id} />}
      <FarmSurveys key={farm.id} farmId={farm.id} />
      {!administrator && can(PERMISSIONS.RENTAL_SUPPLEMENTS) && <>
        <ZoneExpansionLinks farmId={farm.id} />
        {zone && <div className="farm-owner-actions"><RentalSupplementZoneAction zoneId={zone.id} /><CropConversionZoneAction zoneId={zone.id} /></div>}
      </>}
      {!administrator && <FarmAccess farm={farm} onChanged={() => changeFarmRecord({ kind: 'reload' })} />}
    </> : <EmptyState title="Chưa có nông trại" description="Thông tin nông trại sẽ xuất hiện tại đây sau khi được khởi tạo." />}
  </div>
}
