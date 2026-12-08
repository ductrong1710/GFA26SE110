import FarmAccess from '../../components/app/FarmAccess'
import FarmSurveys from '../../components/app/FarmSurveys'
import { useCallback, useMemo, useState } from 'react'
import { Link, useOutletContext, useSearchParams } from 'react-router-dom'
import { useAuth } from '../../context/AuthContext'
import { PERMISSIONS } from '../../config/permissions'
import { ROLES } from '../../config/roles'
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
  const administrator = activeRole === ROLES.ADMINISTRATOR
  const [searchParams, setSearchParams] = useSearchParams()
  const requestedFarmId = Number(searchParams.get('farmId'))
  const [selectedZoneId, setSelectedZoneId] = useState(null)
  const [mapExpanded, setMapExpanded] = useState(false)
  const [showZoneDemo, setShowZoneDemo] = useState(false)
  const { farms, zones } = farmWorkspace
  const selectedFarmId = Number.isInteger(requestedFarmId) && farms.some(({ id }) => id === requestedFarmId)
    ? requestedFarmId
    : administrator ? null : currentFarm.id
  const farm = farms.find(({ id }) => id === selectedFarmId)
  const farmZones = useMemo(() => zones.filter(({ farmId }) => farmId === farm?.id), [zones, farm?.id])
  const zone = farmZones.find(({ id }) => id === selectedZoneId) ?? farmZones[0]
  const analyticsQuery = useAnalytics(farm?.id)
  const farmNodes = useMemo(() => analyticsQuery.data?.sensorNodes ?? [], [analyticsQuery.data?.sensorNodes])
  const zoneNodes = useMemo(() => farmNodes.filter(({ zoneId }) => zoneId === zone?.id), [farmNodes, zone?.id])
  const handleZoneSelect = useCallback(id => setSelectedZoneId(id), [])
  const analytics = useMemo(() => analyticsQuery.data && farm ? selectAnalytics(analyticsQuery.data, farmWorkspace, {
    ...(analyticsQuery.range ?? ANALYTICS_DEFAULT_RANGE), farmId: farm.id, zoneId: '', typeId: '',
  }) : null, [analyticsQuery.data, analyticsQuery.range, farmWorkspace, farm?.id])
  const latestByChannel = useMemo(() => new Map((analytics?.latest ?? []).map(reading => [reading.sensorChannelId, reading])), [analytics?.latest])
  const nodeDetails = useMemo(() => Object.fromEntries(farmNodes.map(node => [node.id, (analytics?.latest ?? []).filter(reading => reading.node.id === node.id)])), [farmNodes, analytics?.latest])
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
        <div className="farm-monitoring-layout">
          <section className="farm-monitoring-panel" aria-label="Dữ liệu cảm biến theo Zone">
            <div className="farm-monitoring-panel__header"><div><h3>Zone và cảm biến</h3><p>Chọn một Zone để lọc thiết bị và số đo mới nhất.</p></div>
              <div className="farm-monitoring-panel__actions">
                {administrator && farmZones.length < 3 && <button type="button" className="app-ui-button" onClick={() => setShowZoneDemo(true)}>Xem demo nhiều Zone</button>}
                <button type="button" className="app-ui-button" disabled={analyticsQuery.loading} onClick={analyticsQuery.reload}>Làm mới</button>
              </div></div>
            <div className="farm-zone-picker" role="group" aria-label="Chọn Zone">
              {farmZones.map(item => <button type="button" className="farm-zone-picker__item" key={item.id} aria-pressed={item.id === zone?.id} onClick={() => handleZoneSelect(item.id)}>
                <span><strong>{item.name}</strong><small>{item.areaHectares == null ? 'Chưa rõ diện tích' : `${item.areaHectares.toLocaleString('vi-VN', { maximumFractionDigits: 4 })} ha`}</small></span>
                <span className="farm-zone-picker__count">{farmNodes.filter(node => node.zoneId === item.id).length}</span>
              </button>)}
              {!farmZones.length && <EmptyState title="Chưa có Zone" description="Các khu vực khảo sát và lắp đặt sẽ xuất hiện tại đây." />}
            </div>
            <ApiState vietnamese {...analyticsQuery} />
            {zone && <div className="farm-zone-reading-list" aria-label={`Cảm biến tại ${zone.name}`}>
              <div className="farm-zone-reading-list__title"><div><h4>{zone.name} · {zoneNodes.length} thiết bị</h4><p>{zone.description || 'Thông tin cảm biến và số đo mới nhất'}</p></div>
                <span>{zoneNodes.filter(({ isActive, status }) => isActive && status === 'ONLINE').length} trực tuyến</span></div>
              {analytics && zoneNodes.length > 0 && zoneNodes.map(node => {
                const channels = analyticsQuery.data?.sensorChannels.filter(channel => channel.sensorNodeId === node.id) ?? []
                return <article className="farm-sensor-reading-card" key={node.id}>
                  <header><div><strong>{node.name || node.deviceCode}</strong><small>{node.deviceCode}</small></div>
                    <StatusBadge status={!node.isActive ? 'INFO' : node.status === 'ONLINE' ? 'SUCCESS' : 'WARNING'} label={!node.isActive ? 'Đã tắt' : node.status === 'ONLINE' ? 'Trực tuyến' : 'Mất kết nối'} /></header>
                  {channels.length ? channels.map(channel => {
                    const reading = latestByChannel.get(channel.id)
                    const type = analyticsQuery.data?.sensorTypes.find(item => item.id === channel.sensorTypeId)
                    return <div className="farm-sensor-reading-card__metric" key={channel.id}>
                      <span>{channel.name || type?.name || channel.channelCode}</span>
                      <strong>{reading ? `${formatMetric(reading.value, type)} ${type?.unit ?? ''}` : 'Chưa có số đo trong 12 giờ qua'}</strong>
                      <small>{reading ? `${displayTime(reading.measuredAt)} · ${readingThreshold(reading.value, channel).label}` : 'Chưa nhận dữ liệu gần đây'}</small>
                    </div>
                  }) : <p className="farm-sensor-reading-card__empty">Thiết bị chưa có kênh cảm biến được cấu hình.</p>}
                </article>
              })}
              {analytics && !zoneNodes.length && <EmptyState title="Zone chưa có thiết bị được lắp" description="Thiết bị cảm biến sẽ xuất hiện tại đây sau khi KTV hoàn tất lắp đặt và gán thiết bị vào Zone." />}
            </div>}
          </section>
          <section className={`farm-monitoring-map${mapExpanded ? ' farm-monitoring-map--expanded' : ''}`} aria-label="Bản đồ ranh giới và thiết bị nông trại">
            <div className="farm-monitoring-map__header"><div><h3>Bản đồ nông trại</h3><p>Ranh giới Farm, Zone và vị trí lắp thiết bị.</p></div><div className="farm-monitoring-map__actions"><span>{farmZones.length} Zone</span>
              <button type="button" className="app-ui-button" aria-pressed={mapExpanded} onClick={() => setMapExpanded(value => !value)}>{mapExpanded ? 'Thu nhỏ bản đồ' : 'Phóng lớn bản đồ'}</button></div></div>
            <FarmZoneMap farm={farm} zones={farmZones} selectedZoneId={zone?.id} onSelect={handleZoneSelect} nodes={farmNodes}
              nodeDetails={nodeDetails} recenterToFarm showZonePicker={false} lockToBounds fitKey={mapExpanded} />
          </section>
        </div>
        {showZoneDemo && <FarmMultiZoneDemo onClose={() => setShowZoneDemo(false)} />}
      </SectionCard>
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

const multiZoneDemo = [
  { name: 'Zone A', crop: 'Cà chua', sensors: [
    { name: 'Cảm biến DHT11 · GW-A1', status: 'Trực tuyến', temperature: '30,2 °C', humidity: '68 %', at: '09:42' },
    { name: 'Cảm biến đất · GW-A2', status: 'Trực tuyến', temperature: '26,8 °C', humidity: '54 %', at: '09:40' },
  ] },
  { name: 'Zone B', crop: 'Dưa lưới', sensors: [
    { name: 'Cảm biến DHT11 · GW-B1', status: 'Trực tuyến', temperature: '29,4 °C', humidity: '72 %', at: '09:41' },
    { name: 'Cảm biến đất · GW-B2', status: 'Mất kết nối', temperature: '—', humidity: '—', at: '08:16' },
  ] },
  { name: 'Zone C', crop: 'Rau ăn lá', sensors: [
    { name: 'Cảm biến DHT11 · GW-C1', status: 'Trực tuyến', temperature: '28,7 °C', humidity: '75 %', at: '09:39' },
  ] },
]

function FarmMultiZoneDemo({ onClose }) {
  const [activeZone, setActiveZone] = useState(multiZoneDemo[0].name)
  const zone = multiZoneDemo.find(item => item.name === activeZone)
  return <div className="farm-zone-demo-backdrop" onMouseDown={event => { if (event.target === event.currentTarget) onClose() }}>
    <section className="farm-zone-demo" role="dialog" aria-modal="true" aria-labelledby="farm-zone-demo-title">
      <header><div><h3 id="farm-zone-demo-title">Bố cục khi có nhiều Zone</h3><p>Chọn Zone bên trái để xem thiết bị và số đo của riêng khu vực đó.</p></div>
        <button type="button" className="app-ui-button" onClick={onClose}>Đóng</button></header>
      <div className="farm-zone-demo__notice"><strong>Dữ liệu minh họa</strong><span>Số đo dưới đây là giả lập giao diện, không lấy từ Backend.</span></div>
      <div className="farm-zone-demo__layout">
        <nav aria-label="Các Zone mẫu">{multiZoneDemo.map(item => <button type="button" key={item.name} aria-pressed={item.name === activeZone} onClick={() => setActiveZone(item.name)}>
          <span><strong>{item.name}</strong><small>{item.crop}</small></span><b>{item.sensors.length}</b>
        </button>)}</nav>
        <div className="farm-zone-demo__table-wrap"><h4>{zone.name} · {zone.crop}</h4><table><thead><tr><th>Thiết bị</th><th>Trạng thái</th><th>Nhiệt độ</th><th>Độ ẩm</th><th>Cập nhật</th></tr></thead>
          <tbody>{zone.sensors.map(sensor => <tr key={sensor.name}><th scope="row">{sensor.name}</th><td><span className={sensor.status === 'Trực tuyến' ? 'is-online' : 'is-offline'}>{sensor.status}</span></td><td>{sensor.temperature}</td><td>{sensor.humidity}</td><td>{sensor.at}</td></tr>)}</tbody>
        </table></div>
      </div>
    </section>
  </div>
}
