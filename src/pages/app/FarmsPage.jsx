import FarmAccess from '../../components/app/FarmAccess'
import FarmSurveys from '../../components/app/FarmSurveys'
import { useMemo, useState } from 'react'
import { Link, useOutletContext, useSearchParams } from 'react-router-dom'
import { useAuth } from '../../context/AuthContext'
import { PERMISSIONS } from '../../config/permissions'
import { ROLES } from '../../config/roles'
import { useOperations } from '../../context/OperationsContext'
import { PageHeader, SectionCard, EmptyState, StatusBadge, DataTable } from '../../components/app/ui'
import ApiState from '../../components/app/ApiState'
import FarmZoneMap from '../../components/app/FarmZoneMap'
import { useAnalytics } from '../../services/api/useAnalytics'
import { ANALYTICS_DEFAULT_RANGE, selectAnalytics, formatMetric, readingThreshold } from '../../services/api/analytics'
import { displayTime } from '../../utils/display'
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
  const analyticsQuery = useAnalytics(farm?.id)
  const analytics = useMemo(() => analyticsQuery.data && farm ? selectAnalytics(analyticsQuery.data, farmWorkspace, {
    ...ANALYTICS_DEFAULT_RANGE, farmId: farm.id, zoneId: zone?.id ?? '', typeId: '',
  }) : null, [analyticsQuery.data, farmWorkspace, farm?.id, zone?.id])
  const latestByChannel = useMemo(() => new Map((analytics?.latest ?? []).map(reading => [reading.sensorChannelId, reading])), [analytics?.latest])
  const nodeDetails = useMemo(() => Object.fromEntries(zoneNodes.map(node => [node.id, (analytics?.latest ?? []).filter(reading => reading.node.id === node.id)])), [zoneNodes, analytics?.latest])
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
        <FarmZoneMap farm={farm} zones={farmZones} selectedZoneId={zone?.id} onSelect={setSelectedZoneId} nodes={sensorNodes}
          nodeDetails={nodeDetails} recenterToFarm={administrator} />
      </SectionCard>
      {zone && <SectionCard title={zone.name} description="Thông tin khu vực và phạm vi cảm biến">
        <dl className="farm-detail-grid">
          <div><dt>Mô tả</dt><dd>{zone.description || 'Chưa có mô tả'}</dd></div>
          <div><dt>Cảm biến</dt><dd>{zoneNodes.length} thiết bị · {zoneNodes.filter(({ status }) => status === 'ONLINE').length} trực tuyến · {zoneNodes.filter(({ status }) => status === 'OFFLINE').length} mất kết nối</dd></div>
          <div><dt>Tọa độ</dt><dd>{zone.latitude?.toFixed(5) ?? 'Chưa ghi nhận'}, {zone.longitude?.toFixed(5) ?? 'Chưa ghi nhận'}</dd></div>
          <div><dt>Diện tích</dt><dd>{zone.areaHectares == null ? 'Chưa ghi nhận' : `${zone.areaHectares.toLocaleString('vi-VN', { maximumFractionDigits: 4 })} ha`}</dd></div>
        </dl>
        <section className="farm-zone-readings" aria-label={`Thiết bị và dữ liệu cảm biến tại ${zone.name}`}>
          <div className="farm-zone-readings__heading"><div><h3>Thiết bị và dữ liệu mới nhất</h3><p>Số đo hợp lệ trong 12 giờ gần đây · cập nhật {analyticsQuery.loading ? 'đang tải' : 'theo dữ liệu Backend'}</p></div>
            <button type="button" className="app-ui-button" disabled={analyticsQuery.loading} onClick={analyticsQuery.reload}>Làm mới dữ liệu</button></div>
          <ApiState vietnamese {...analyticsQuery} />
          {analytics && <DataTable vietnamese caption={`Thiết bị và dữ liệu cảm biến tại ${zone.name}`} rows={zoneNodes.flatMap(node => {
            const channels = analyticsQuery.data?.sensorChannels.filter(channel => channel.sensorNodeId === node.id) ?? []
            return channels.length ? channels.map(channel => ({ node, channel, reading: latestByChannel.get(channel.id) })) : [{ node, channel: null, reading: null }]
          })} columns={[
            { key: 'node', header: 'Thiết bị', render: node => <><strong>{node.name || node.deviceCode}</strong><small>{node.deviceCode}</small></> },
            { key: 'channel', header: 'Thông số', render: channel => channel ? `${channel.name || channel.channelCode} · ${analyticsQuery.data.sensorTypes.find(type => type.id === channel.sensorTypeId)?.unit ?? ''}` : 'Chưa cấu hình kênh đo' },
            { key: 'reading', header: 'Kết quả mới nhất', render: reading => reading ? `${formatMetric(reading.value, reading.type)} ${reading.type.unit}` : 'Chưa có dữ liệu trong 12 giờ qua' },
            { key: 'measuredAt', header: 'Thời điểm đo', render: (_, row) => row.reading ? displayTime(row.reading.measuredAt) : '—' },
            { key: 'status', header: 'Trạng thái', render: (_, row) => <StatusBadge status={!row.node.isActive ? 'INFO' : row.node.status === 'ONLINE' ? 'SUCCESS' : 'WARNING'} label={!row.node.isActive ? 'Đã tắt' : row.node.status === 'ONLINE' ? 'Trực tuyến' : 'Mất kết nối'} /> },
            { key: 'threshold', header: 'Ngưỡng', render: (_, row) => row.reading ? <StatusBadge {...readingThreshold(row.reading.value, row.channel)} /> : '—' },
          ]} />}
          {analytics && !zoneNodes.length && <EmptyState title="Zone này chưa có thiết bị cảm biến" description="Thiết bị sẽ xuất hiện sau khi được gán vào Zone và hoàn tất lắp đặt." />}
        </section>
      </SectionCard>}
      {administrator && <p className="farm-zone-workflow-note"><strong>Zone mới:</strong> Khách hàng gửi yêu cầu → AE khảo sát ranh giới → Admin lập hoặc duyệt phương án → KTV lắp đặt và kiểm tra → nghiệm thu, thanh toán. Hệ thống ghi nhận Zone sau khi quy trình hoàn tất; không tạo Zone thay cho bước khảo sát hoặc lắp đặt.</p>}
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
      {(!administrator || can(PERMISSIONS.USERS_MANAGE)) && <FarmAccess farm={farm} onChanged={() => changeFarmRecord({ kind: 'reload' })} />}
    </> : !farms.length && <EmptyState title="Chưa có nông trại" description="Thông tin nông trại sẽ xuất hiện tại đây sau khi được khởi tạo." />}
  </div>
}
