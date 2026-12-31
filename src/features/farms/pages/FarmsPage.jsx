import DetailAction from '../../../shared/ui/DetailAction'
import { positiveRouteNumber } from '../../../shared/utils/routeParams'
import Breadcrumb from '../../../shared/components/Breadcrumb'
import { installedSensors, mapNode, operationalView } from '../utils/sensorPositions'
import FarmAccess from '../components/FarmAccess'
import FarmSurveys from '../components/FarmSurveys'
import { useCallback, useEffect, useMemo } from 'react'
import { Link, useOutletContext, useSearchParams } from 'react-router-dom'
import { useAuth } from '../../../app/providers/AuthContext'
import { PERMISSIONS } from '../../../app/config/permissions'
import { ROLES } from '../../../app/config/roles'
import { PageHeader, PageTitle, SectionCard, EmptyState, StatusBadge, DataTable, TablePagination } from '../../../shared/ui'
import FarmLiveOverview from '../components/FarmLiveOverview'
import { useAnalytics } from '../../monitoring/hooks/useAnalytics'
import { ANALYTICS_DEFAULT_RANGE, selectAnalytics } from '../../monitoring/api/analytics'
import { RentalSupplementZoneAction } from '../../rentals/components/RentalSupplementZoneAction.jsx'
import { ZoneExpansionFarmAction } from '../../rentals/components/ZoneExpansionFarmAction.jsx'
import { ZoneExpansionLinks } from '../../rentals/components/ZoneExpansionLinks.jsx'
import InstallationAcceptanceTile from '../../installations/components/InstallationAcceptanceTile'
import '../../../shared/styles/admin-workspace.css'
import { farmListCrumb } from '../utils/farmNavigation'

function IncidentActions({ farm, zones, zone, devices, onSelect }) {
  const blocked = !farm.isActive || farm.awaitingActivation
  function action(label, zoneId) {
    const className = 'app-ui-button' + (zoneId || !zone ? ' app-ui-button--primary' : '')
    if (blocked) return <button type="button" className={className} disabled aria-describedby="incident-disabled">{label}</button>
    const params = new URLSearchParams({ farmId: farm.id })
    if (zoneId) params.set('zoneId', zoneId)
    return <Link className={className} to={'/app/device-incidents/new?' + params}>{label}</Link>
  }
  const actions = <div className="farm-owner-actions" style={{ alignItems: 'center', marginBottom: 16 }}>
    {zone && <h4>{zone.name} · {devices.filter(item => !item.unlocatedChannels && item.zoneId === zone.id).length} thiết bị</h4>}
    {zone && action('Báo sự cố tại khu vực', zone.id)}
    {action('Báo sự cố tại nông trại')}
    {blocked && <span id="incident-disabled" role="status">{farm.awaitingActivation
      ? 'Bạn có thể báo sự cố sau khi hợp đồng được kích hoạt.'
      : 'Bạn có thể báo sự cố khi nông trại hoạt động.'}</span>}
  </div>
  if (!zones.length) return actions
  const tabs = zones.length === 1 && zone ? zones : [{ id: '', name: 'Toàn nông trại' }, ...zones]
  const selected = zone ?? tabs[0]
  function move(event, index) {
    const positions = { ArrowLeft: (index + tabs.length - 1) % tabs.length, ArrowRight: (index + 1) % tabs.length, Home: 0, End: tabs.length - 1 }
    if (!Object.hasOwn(positions, event.key)) return
    event.preventDefault()
    const next = tabs[positions[event.key]]
    onSelect(next.id)
    event.currentTarget.parentElement.children[positions[event.key]].focus()
  }
  return <>
    <div className="farm-zone-tabs" role="tablist" aria-label="Chọn Zone để xem dữ liệu">
      {tabs.map((item, index) => <button key={item.id} type="button" role="tab" className="farm-zone-tabs__item"
        id={'farm-zone-tab-' + item.id} aria-controls={'farm-zone-panel-' + item.id}
        aria-selected={item === selected} tabIndex={item === selected ? 0 : -1}
        onKeyDown={event => move(event, index)} onClick={() => onSelect(item.id)}>{item.name}</button>)}
    </div>
    {tabs.map(item => <div key={item.id} role="tabpanel" hidden={item !== selected}
      id={'farm-zone-panel-' + item.id} aria-labelledby={'farm-zone-tab-' + item.id}>
      {item === selected && actions}
    </div>)}
  </>
}

export default function FarmsPage() {
  const { currentFarm, selectFarm, farmWorkspace, changeFarmRecord } = useOutletContext()
  const { can, activeRole } = useAuth()
  const administrator = activeRole === ROLES.ADMINISTRATOR
  const [searchParams, setSearchParams] = useSearchParams()
  const requestedFarmId = Number(searchParams.get('farmId'))
  const { farms, zones } = farmWorkspace
  const selectedFarmId = searchParams.has('farmId') ? requestedFarmId : administrator ? null : currentFarm.id
  const farm = farms.find(({ id }) => id === selectedFarmId)
  const farmZones = useMemo(() => zones.filter(({ farmId }) => farmId === farm?.id), [zones, farm?.id])
  const zone = searchParams.has('zoneId')
    ? farmZones.find(item => item.id === Number(searchParams.get('zoneId')))
    : farmZones.length === 1 ? farmZones[0] : null
  useEffect(() => {
    if (searchParams.has('farmId') && farm && farm.id !== currentFarm.id) selectFarm(farm.id)
  }, [searchParams, farm, currentFarm.id, selectFarm])
  const analyticsQuery = useAnalytics(farm?.id)
  const farmNodes = useMemo(() => analyticsQuery.data?.sensorNodes.map(mapNode) ?? [], [analyticsQuery.data?.sensorNodes])
  const sensors = useMemo(() => installedSensors(farmNodes, analyticsQuery.data?.sensorChannels),
    [farmNodes, analyticsQuery.data?.sensorChannels])
  const handleZoneSelect = useCallback(id => {
    setSearchParams(previous => {
      const next = new URLSearchParams(previous)
      next.set('farmId', String(farm.id))
      if (id === '') next.delete('zoneId')
      else next.set('zoneId', String(id))
      return next
    }, { replace: true, state: { preserveScroll: true } })
  }, [farm, setSearchParams])
  const analytics = useMemo(() => analyticsQuery.data && farm ? selectAnalytics(analyticsQuery.data, farmWorkspace, {
    ...(analyticsQuery.range ?? ANALYTICS_DEFAULT_RANGE), farmId: farm.id, zoneId: '', typeId: '',
  }) : null, [analyticsQuery.data, analyticsQuery.range, farmWorkspace, farm])
  const latestByChannel = useMemo(() => new Map((analytics?.latest ?? []).map(reading => [reading.sensorChannelId, reading])), [analytics?.latest])
  const view = farm && operationalView(farm, farmZones, { ...analyticsQuery.data, sensorNodes: farmNodes }, sensors, latestByChannel)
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
      to={'/app/farms?farmId=' + item.id + (page > 1 ? '&page=' + page : '')} /> },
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
        {can(PERMISSIONS.INCIDENTS_CREATE) &&
          <IncidentActions farm={farm} zones={farmZones} zone={zone} devices={view.devices} onSelect={handleZoneSelect} />}
        <FarmLiveOverview key={farm.id}
          view={view}
          query={analyticsQuery} selectedZone={searchParams.has('zoneId') ? String(zone?.id ?? '') : ''}
          onSelect={handleZoneSelect} />
        {!administrator && can(PERMISSIONS.RENTAL_SUPPLEMENTS) && farmZones.length > 0 &&
          (zone
            ? <div className="farm-owner-actions"><RentalSupplementZoneAction key={zone.id} zoneId={zone.id} /></div>
            : <p>Chọn một khu vực trong Phạm vi hiển thị để kiểm tra điều kiện thuê thêm thiết bị.</p>)}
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
      </>}
      {(!administrator || can(PERMISSIONS.USERS_MANAGE)) && <FarmAccess farm={farm} onChanged={() => changeFarmRecord({ kind: 'reload' })} />}
    </> : !farms.length && <EmptyState title="Chưa có nông trại" description="Thông tin nông trại sẽ xuất hiện tại đây sau khi được khởi tạo." />}
  </div>
}
