import DetailAction from '../../../shared/ui/DetailAction'
import { sensorType } from '../../../shared/utils/mapColors.js'
import { positiveRouteNumber } from '../../../shared/utils/routeParams'
import Breadcrumb from '../../../shared/components/Breadcrumb'
import { hasPosition, installedSensors, mapNode, operationalView } from '../utils/sensorPositions'
import FarmAccess from '../components/FarmAccess'
import FarmSurveys from '../components/FarmSurveys'
import { useCallback, useEffect, useMemo, useState } from 'react'
import { Link, useOutletContext, useSearchParams } from 'react-router-dom'
import { useAuth } from '../../../app/providers/AuthContext'
import { PERMISSIONS } from '../../../app/config/permissions'
import { ROLES } from '../../../app/config/roles'
import { PageHeader, PageTitle, SectionCard, EmptyState, StatusBadge, DataTable, TablePagination } from '../../../shared/ui'
import ApiState from '../../../shared/components/ApiState'
import FarmLiveOverview from '../components/FarmLiveOverview'
import FarmZoneMap from '../components/FarmZoneMap'
import { useAnalytics } from '../../monitoring/hooks/useAnalytics'
import { ANALYTICS_DEFAULT_RANGE, selectAnalytics, formatMetric, readingThreshold } from '../../monitoring/api/analytics'
import { displayTime } from '../../../shared/utils/display'
import { RentalSupplementZoneAction } from '../../rentals/components/RentalSupplementZoneAction.jsx'
import { CropConversionZoneAction } from '../../crop-management/components/CropConversionZoneAction.jsx'
import { ZoneExpansionFarmAction } from '../../rentals/components/ZoneExpansionFarmAction.jsx'
import { ZoneExpansionLinks } from '../../rentals/components/ZoneExpansionLinks.jsx'
import InstallationAcceptanceTile from '../../installations/components/InstallationAcceptanceTile'
import '../../../shared/styles/admin-workspace.css'
import { farmListCrumb } from '../utils/farmNavigation'
import { resolveSelectedZone } from '../utils/farmSelection.js'

export default function FarmsPage() {
  const { currentFarm, selectFarm, farmWorkspace, changeFarmRecord } = useOutletContext()
  const { can, activeRole } = useAuth()
  const administrator = activeRole === ROLES.ADMINISTRATOR
  const [searchParams, setSearchParams] = useSearchParams()
  const requestedFarmId = Number(searchParams.get('farmId'))
  const [activeNodeId, setActiveNodeId] = useState(null)
  const [pointFocusRequest, setPointFocusRequest] = useState(0)
  const [zoneFocusRequest, setZoneFocusRequest] = useState(0)
  const { farms, zones } = farmWorkspace
  const selectedFarmId = searchParams.has('farmId') ? requestedFarmId : administrator ? null : currentFarm.id
  const farm = farms.find(({ id }) => id === selectedFarmId)
  const farmZones = useMemo(() => zones.filter(({ farmId }) => farmId === farm?.id), [zones, farm?.id])
  const zone = resolveSelectedZone(farmZones, null, searchParams.get('zoneId'), searchParams.has('zoneId'))
  useEffect(() => {
    if (searchParams.has('farmId') && farm && farm.id !== currentFarm.id) selectFarm(farm.id)
  }, [searchParams, farm, currentFarm.id, selectFarm])
  const analyticsQuery = useAnalytics(farm?.id)
  const farmNodes = useMemo(() => analyticsQuery.data?.sensorNodes.map(mapNode) ?? [], [analyticsQuery.data?.sensorNodes])
  const sensors = useMemo(() => installedSensors(farmNodes, analyticsQuery.data?.sensorChannels),
    [farmNodes, analyticsQuery.data?.sensorChannels])
  const points = useMemo(() => [...farmNodes, ...sensors], [farmNodes, sensors])
  const zoneNodes = useMemo(() => farmNodes.filter(({ zoneId }) => zoneId === zone?.id), [farmNodes, zone?.id])
  const handleZoneSelect = useCallback(id => {
    setActiveNodeId(null)
    setZoneFocusRequest(value => value + 1)
    setSearchParams(previous => {
      const next = new URLSearchParams(previous)
      next.set('farmId', String(farm.id))
      if (id === '') next.delete('zoneId')
      else next.set('zoneId', String(id))
      return next
    }, { replace: true, state: { preserveScroll: true } })
  }, [farm, setSearchParams])
  useEffect(() => {
    if (activeNodeId == null) return
    const panel = document.querySelector('.farm-monitoring-panel')
    const card = document.getElementById(`farm-sensor-card-${activeNodeId}`)
    if (!panel || !card) return
    const panelBounds = panel.getBoundingClientRect()
    const cardBounds = card.getBoundingClientRect()
    if (cardBounds.top < panelBounds.top || cardBounds.bottom > panelBounds.bottom)
      panel.scrollTo({ top: panel.scrollTop + cardBounds.top - panelBounds.top - 16, behavior: 'smooth' })
  }, [activeNodeId, zone?.id])
  const analytics = useMemo(() => analyticsQuery.data && farm ? selectAnalytics(analyticsQuery.data, farmWorkspace, {
    ...(analyticsQuery.range ?? ANALYTICS_DEFAULT_RANGE), farmId: farm.id, zoneId: '', typeId: '',
  }) : null, [analyticsQuery.data, analyticsQuery.range, farmWorkspace, farm])
  const latestByChannel = useMemo(() => new Map((analytics?.latest ?? []).map(reading => [reading.sensorChannelId, reading])), [analytics?.latest])
  const nodeDetails = useMemo(() => Object.fromEntries(points.map(point => [point.id, point.channelIds
    ? point.channelIds.map(id => latestByChannel.get(id)).filter(Boolean)
    : (analytics?.latest ?? []).filter(reading => reading.node.id === point.id)])), [points, analytics?.latest, latestByChannel])
  function focusPoint(id) {
    setActiveNodeId(id)
    setPointFocusRequest(value => value + 1)
    if (window.matchMedia('(max-width: 1050px)').matches)
      document.querySelector('.farm-monitoring-map')?.scrollIntoView({ block: 'start' })
  }
  const pageSize = 8
  const totalPages = Math.max(1, Math.ceil(farms.length / pageSize))
  const page = Math.min(positiveRouteNumber(searchParams.get('page'), 1), totalPages)
  const list = farmListCrumb(searchParams)
  const detail = farm && searchParams.has('farmId')
  function changePage(number) {
    const next = new URLSearchParams(searchParams)
    if (number > 1) next.set('page', number)
    else next.delete('page')
    setSearchParams(next, { replace: true })
  }
  const farmColumns = [
    { key: 'name', header: 'Nông trại', render: (_, item) => <span className="farm-table-name">{item.name}</span> },
    { key: 'description', header: 'Địa chỉ / mô tả', render: value => value || 'Chưa có thông tin' },
    { key: 'zones', header: 'Khu vực', render: (_, item) => `${zones.filter(({ farmId }) => farmId === item.id).length} khu vực` },
    { key: 'area', header: 'Diện tích', render: (_, item) => item.areaHectares == null ? '—' : `${item.areaHectares.toLocaleString('vi-VN', { maximumFractionDigits: 4 })} ha` },
    { key: 'status', header: 'Trạng thái', render: (_, item) => <StatusBadge status={item.isActive ? 'SUCCESS' : 'INFO'} label={item.isActive ? 'Đang hoạt động' : 'Chưa kích hoạt'} /> },
    { key: 'actions', header: 'Thao tác', render: (_, item) => <DetailAction
      to={'/app/farms?farmId=' + item.id + (page > 1 ? '&page=' + page : '')} onClick={() => setActiveNodeId(null)} /> },
  ]
  return <div className="app-ui farms-page">
    {farm ? <>
      {detail && <Breadcrumb parents={[list]} current={farm.name} />}
      <PageTitle className="app-ui-sr-only">{farm.name}</PageTitle>
    </> : <PageHeader eyebrow="DANH MỤC NÔNG TRẠI" title={list.label}
      description="Tra cứu danh sách nông trại; chọn một dòng để xem bản đồ, khu vực và báo cáo." />}
    {(!administrator || !farm) && <SectionCard title="Danh sách nông trại" description={`${farms.length} nông trại · ${zones.length} khu vực`}>
      <DataTable vietnamese caption="Danh sách nông trại" columns={farmColumns} rows={farms.slice((page - 1) * pageSize, page * pageSize)}
        footer={farms.length > 0 && <TablePagination page={page} totalPages={totalPages} pageSize={pageSize}
          totalItems={farms.length} onPageChange={changePage} label="Phân trang nông trại" />} />
    </SectionCard>}
    {farm ? <>
      <SectionCard title={farm.name} description={farm.description || 'Chưa có địa chỉ hoặc mô tả'}
        actions={<StatusBadge status={farm.isActive ? 'SUCCESS' : 'INFO'} label={farm.isActive ? 'Đang hoạt động' : 'Chưa kích hoạt'} />}>
        <div className="farm-summary-grid">
          <div><span>Mã Farm</span><strong>Farm #{farm.id}</strong></div>
          <div><span>Khu vực</span><strong>{farmZones.length}</strong></div>
          <div><span>Diện tích</span><strong>{farm.areaHectares == null ? 'Chưa ghi nhận' : `${farm.areaHectares.toLocaleString('vi-VN', { maximumFractionDigits: 4 })} ha`}</strong></div>
          <div><span>Ranh giới</span><strong>{farm.boundaryReference ? 'Đang tham khảo' : farm.boundary ? 'Đã ghi nhận' : 'Chưa ghi nhận'}</strong></div>
        </div>
        {farm.boundaryReference && <p className="farm-boundary-note">Ranh giới khảo sát chỉ mang tính tham khảo, chưa được kích hoạt.</p>}
        {can(PERMISSIONS.INCIDENTS_CREATE) && farm.isActive && <Link to={'/app/device-incidents/new?farmId=' + farm.id}>Báo sự cố tại nông trại</Link>}
        {administrator && farmNodes.length > 0 ? <FarmLiveOverview key={farm.id}
          view={operationalView(farm, farmZones, { ...analyticsQuery.data, sensorNodes: farmNodes }, sensors, latestByChannel)}
          query={analyticsQuery} selectedZone={searchParams.has('zoneId') ? String(zone?.id ?? '') : ''}
          onSelect={handleZoneSelect} /> : <div className="farm-monitoring-layout">
          <section className="farm-monitoring-panel" aria-label="Dữ liệu cảm biến theo Zone">
            <div className="farm-monitoring-panel__header"><div><h3>Zone và cảm biến</h3><p>Chọn một Zone để lọc thiết bị và số đo mới nhất.</p></div>
              <button type="button" className="app-ui-button" disabled={analyticsQuery.loading} onClick={analyticsQuery.reload}>Làm mới</button></div>
            <div className="farm-zone-tabs" role="tablist" aria-label="Chọn Zone để xem dữ liệu">
              {farmZones.map((item, index) => <button type="button" role="tab" className="farm-zone-tabs__item" key={item.id}
                id={`farm-zone-tab-${item.id}`} aria-controls={`farm-zone-panel-${item.id}`} aria-selected={item.id === zone?.id}
                tabIndex={item.id === zone?.id ? 0 : -1} onClick={() => handleZoneSelect(item.id)}
                onKeyDown={event => {
                  if (!['ArrowLeft', 'ArrowRight', 'Home', 'End'].includes(event.key)) return
                  event.preventDefault()
                  const nextIndex = event.key === 'Home' ? 0 : event.key === 'End' ? farmZones.length - 1
                    : (index + (event.key === 'ArrowRight' ? 1 : -1) + farmZones.length) % farmZones.length
                  const nextZone = farmZones[nextIndex]
                  handleZoneSelect(nextZone.id)
                  document.getElementById(`farm-zone-tab-${nextZone.id}`)?.focus()
                }}>
                <span><strong>{item.name}</strong><small>{item.areaHectares == null ? 'Chưa rõ diện tích' : `${item.areaHectares.toLocaleString('vi-VN', { maximumFractionDigits: 4 })} ha`}</small></span>
                <span className="farm-zone-tabs__count">{points.filter(node => node.zoneId === item.id).length}</span>
              </button>)}
              {!farmZones.length && <EmptyState title="Chưa có Zone" description="Các khu vực khảo sát và lắp đặt sẽ xuất hiện tại đây." />}
            </div>
            <ApiState vietnamese {...analyticsQuery} />
            {zone && <div className="farm-zone-reading-list" role="tabpanel" id={`farm-zone-panel-${zone.id}`} aria-labelledby={`farm-zone-tab-${zone.id}`} aria-label={`Cảm biến tại ${zone.name}`}>
              <div className="farm-zone-reading-list__title"><div><h4>{zone.name} · {points.filter(point => point.zoneId === zone.id).length} thiết bị</h4><p>{zone.description || 'Thông tin cảm biến và số đo mới nhất'}</p></div>
                <span>{zoneNodes.filter(({ isActive, status }) => isActive && status === 'ONLINE').length} trực tuyến</span></div>
              {can(PERMISSIONS.INCIDENTS_CREATE) && farm.isActive && <Link to={`/app/device-incidents/new?farmId=${farm.id}&zoneId=${zone.id}`}>Báo sự cố tại khu vực</Link>}
              {analytics && zoneNodes.length > 0 && zoneNodes.map(node => {
                const attached = sensors.filter(sensor => sensor.gatewayId === node.id)
                const channels = analyticsQuery.data?.sensorChannels.filter(channel => channel.sensorNodeId === node.id) ?? []
                return <article id={`farm-sensor-card-${node.id}`} className={`farm-sensor-reading-card${node.id === activeNodeId ? ' is-focused' : ''}`} key={node.id}>
                  <header><div><strong>{node.name || node.deviceCode}</strong><small>{node.deviceCode}</small></div>
                    <div className="farm-sensor-reading-card__actions"><StatusBadge status={!node.isActive ? 'INFO' : node.status === 'ONLINE' ? 'SUCCESS' : node.status === 'OFFLINE' ? 'WARNING' : 'INFO'} label={!node.isActive ? 'Đã tắt' : node.status === 'ONLINE' ? 'Trực tuyến' : node.status === 'OFFLINE' ? 'Mất kết nối' : 'Chưa xác định'} />
                      {hasPosition(node) && <button type="button" className="farm-sensor-focus-button" onClick={() => focusPoint(node.id)}>Xem trên bản đồ</button>}</div></header>
                  {!hasPosition(node) && <p className="farm-sensor-reading-card__empty">Chưa có vị trí lắp đặt được Admin duyệt.</p>}
                  {!attached.length && sensorType(node) === 'Sensor Gateway' && <p className="farm-sensor-reading-card__empty">Chưa có tọa độ riêng được duyệt cho cảm biến kết nối với bộ thu này.</p>}
                  {attached.map(sensor => <div key={sensor.id} id={`farm-sensor-card-${sensor.id}`}
                    className={`farm-installed-sensor${activeNodeId === sensor.id ? ' is-focused' : ''}`}>
                    <div><strong>{sensor.name}</strong><small>{sensor.latitude}, {sensor.longitude}</small></div>
                    <button type="button" className="farm-sensor-focus-button" onClick={() => focusPoint(sensor.id)}>Xem vị trí cảm biến</button>
                  </div>)}
                  {channels.length ? channels.map(channel => {
                    const reading = latestByChannel.get(channel.id)
                    const type = analyticsQuery.data?.sensorTypes.find(item => item.id === channel.sensorTypeId)
                    return <div className="farm-sensor-reading-card__metric" key={channel.id}>
                      <span>{channel.name || type?.name || channel.channelCode}</span>
                      <strong>{reading ? `${formatMetric(reading.value, type)} ${type?.unit ?? ''}` : 'Chưa có số đo trong 12 giờ qua'}</strong>
                      <small>{reading ? `${reading.stale ? 'Dữ liệu cũ · ' : ''}${displayTime(reading.measuredAt)} · ${readingThreshold(reading.value, channel).label}` : 'Chưa nhận dữ liệu gần đây'}</small>
                    </div>
                  }) : <p className="farm-sensor-reading-card__empty">Thiết bị chưa có kênh cảm biến được cấu hình.</p>}
                </article>
              })}
              {analytics && !zoneNodes.length && <EmptyState title="Zone chưa có thiết bị được ghi nhận" description="Thiết bị và vị trí chính thức sẽ xuất hiện sau khi Admin duyệt báo cáo lắp đặt." />}
            </div>}
          </section>
          <section className="farm-monitoring-map" aria-label="Bản đồ ranh giới và thiết bị nông trại">
            <div className="farm-monitoring-map__header"><div><h3>Bản đồ nông trại</h3><p>Ranh giới Farm, Zone và vị trí lắp thiết bị.</p></div><span>{farmZones.length} Zone</span></div>
            <FarmZoneMap farm={farm} zones={farmZones} selectedZoneId={zone?.id} onSelect={handleZoneSelect} nodes={points}
              nodeDetails={nodeDetails} recenterToFarm showZonePicker={false} monitoring onSelectNode={setActiveNodeId}
              activeNodeId={activeNodeId} pointFocusRequest={pointFocusRequest} focusZoneRequest={zoneFocusRequest} key={farm.id} />
          </section>
        </div>}
      </SectionCard>
      {administrator && can(PERMISSIONS.INSTALLATIONS_REVIEW) && <SectionCard title="Báo cáo lắp đặt của KTV" description="Xem, đối chiếu và xử lý báo cáo kỹ thuật viên đã gửi cho nông trại này."
        actions={<Link className="app-ui-button" to={`/app/installation-reports?search=${encodeURIComponent(farm.name)}`}>Mở danh sách báo cáo</Link>}>
        <p className="farm-report-hint">Danh sách báo cáo có phân trang và bộ lọc riêng; thao tác duyệt hoặc yêu cầu chỉnh sửa nằm trong chi tiết từng báo cáo.</p>
      </SectionCard>}
      {!administrator && can(PERMISSIONS.INSTALLATIONS_CONFIRM) && <InstallationAcceptanceTile farmId={farm.id} />}
      <FarmSurveys key={farm.id} farmId={farm.id} />
      {!administrator && can(PERMISSIONS.RENTAL_SUPPLEMENTS) && <>
        <ZoneExpansionFarmAction key={farm.id} farmId={farm.id} />
        <ZoneExpansionLinks farmId={farm.id} />
        {zone && <div className="farm-owner-actions"><RentalSupplementZoneAction zoneId={zone.id} /><CropConversionZoneAction zoneId={zone.id} /></div>}
      </>}
      {(!administrator || can(PERMISSIONS.USERS_MANAGE)) && <FarmAccess farm={farm} onChanged={() => changeFarmRecord({ kind: 'reload' })} />}
    </> : !farms.length && <EmptyState title="Chưa có nông trại" description="Thông tin nông trại sẽ xuất hiện tại đây sau khi được khởi tạo." />}
  </div>
}
