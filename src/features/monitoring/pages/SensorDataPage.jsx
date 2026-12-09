import { useAnalytics } from '../hooks/useAnalytics'
import ApiState from '../../../shared/components/ApiState'
import { useState } from 'react'
import { Link, useOutletContext } from 'react-router-dom'
import { useOperations } from '../../../app/providers/OperationsContext'
import { useAuth } from '../../../app/providers/AuthContext'
import { ROLES } from '../../../app/config/roles'
import { PERMISSIONS } from '../../../app/config/permissions'
import { selectAnalytics, formatMetric, readingThreshold } from '../api/analytics'
import { displayTime } from '../../../shared/utils/display'
import { PageHeader, StatCard, SectionCard, ChartCard, DataTable, FilterBar, StatusBadge, EmptyState, TablePagination } from '../../../shared/ui'
import EnvironmentalChart from '../components/EnvironmentalChart'
import ZoneComparison from '../components/ZoneComparison'
import '../styles/analytics.css'

function SensorDataView({ currentFarm, selectFarm, farmWorkspace, compareOnly }) {
  const { operations: demoOperations } = useOperations()
  const { activeRole, can } = useAuth()
  const simplified = activeRole === ROLES.FARM_OWNER
  const technical = activeRole === ROLES.TECHNICIAN
  const [filters, setFilters] = useState({ zoneId: '', sensorId: '', typeId: '1', includeBuffered: false })
  const [fixedRange, setFixedRange] = useState(null)
  const [page, setPage] = useState(0)
  const query = useAnalytics(currentFarm.id, fixedRange)
  const operations = query.data ?? demoOperations
  const analyticsTypes = operations.sensorTypes ?? []
  const selectedType = analyticsTypes.some(t => t.id === Number(filters.typeId)) ? filters.typeId : analyticsTypes[0]?.id ?? ''
  const effective = { ...filters, ...query.range, typeId: selectedType, farmId: currentFarm.id, includeBuffered: technical && filters.includeBuffered }
  const data = selectAnalytics(operations, farmWorkspace, effective)
  const update = (values) => { setFilters({ ...filters, ...values }); setPage(0) }
  const pages = Math.max(1, Math.ceil(data.rows.length / 20)), currentPage = Math.min(page, pages - 1)
  return <div className="app-ui analytics-page"><ApiState {...query} /><PageHeader eyebrow={compareOnly ? undefined : technical ? 'DỮ LIỆU KỸ THUẬT CẢM BIẾN' : 'DỮ LIỆU MÔI TRƯỜNG'} breadcrumbs={compareOnly ? [{ to: '/app/sensor-data', label: 'Dữ liệu cảm biến' }] : undefined} title={compareOnly ? 'So sánh khu vực' : 'Dữ liệu cảm biến'} description={`${currentFarm.name} · ${simplified ? 'Theo dõi rõ tình trạng nông trại.' : 'Xem số đo đã ghi nhận và khoảng ngưỡng đã cấu hình.'}`} actions={!compareOnly && can(PERMISSIONS.DEVICES_MANAGE) ? <Link className="app-ui-button" to="/app/sensor-data/time-reviews">Đối soát thời điểm thu</Link> : <StatusBadge status="INFO" label="Dữ liệu chỉ đọc" />} />
    <FilterBar label="Bộ lọc dữ liệu cảm biến" actions={<button className="app-ui-button" onClick={() => { setFixedRange(null); update({ zoneId: '', sensorId: '', typeId: '1', includeBuffered: false }) }}>Đặt lại bộ lọc</button>}>
      <label>Nông trại<select aria-label="Nông trại" value={currentFarm.id} onChange={(event) => selectFarm(Number(event.target.value))}>{farmWorkspace.farms.map((farm) => <option key={farm.id} value={farm.id}>{farm.name}</option>)}</select></label>
      {!compareOnly && <><label>Khu vực<select aria-label="Khu vực" value={filters.zoneId} onChange={(event) => update({ zoneId: event.target.value, sensorId: '' })}><option value="">Tất cả khu vực</option>{data.zones.map((zone) => <option key={zone.id} value={zone.id}>{zone.name}</option>)}</select></label><label>Cảm biến<select aria-label="Cảm biến" value={filters.sensorId} onChange={(event) => update({ sensorId: event.target.value })}><option value="">Tất cả cảm biến</option>{data.nodes.map((node) => <option key={node.id} value={node.id}>{node.deviceCode} · {node.name}</option>)}</select></label></>}
      <label>Loại cảm biến<select aria-label="Loại cảm biến" value={selectedType} onChange={(event) => update({ typeId: event.target.value })}>{analyticsTypes.map((type) => <option key={type.id} value={type.id}>{type.name}</option>)}</select></label>
      <label>Từ<input type="datetime-local" step="1" aria-label="Từ" value={query.range.from} onChange={(event) => { setFixedRange({ ...query.range, from: event.target.value }); setPage(0) }} /></label><label>Đến<input type="datetime-local" step="1" aria-label="Đến" value={query.range.to} onChange={(event) => { setFixedRange({ ...query.range, to: event.target.value }); setPage(0) }} /></label>
      {technical && <label className="analytics-check"><input type="checkbox" checked={filters.includeBuffered} onChange={(event) => update({ includeBuffered: event.target.checked })} />Gồm dữ liệu đang lưu tạm trên bộ thu</label>}
    </FilterBar>
    <p className="analytics-note">Lọc theo thời gian đo tại Việt Nam (UTC+7), tối đa 31 ngày.  {effective.includeBuffered ? 'Gồm kết quả đo chưa đồng bộ để phục vụ kiểm tra kỹ thuật.' : 'Chỉ hiển thị kết quả đo hợp lệ đã đồng bộ.'} Dữ liệu lịch sử có thể gồm kết quả đo của cảm biến hiện đã mất kết nối.</p>
    {query.loading || query.error ? null : data.error ? <p role="alert" className="analytics-error">{data.error}</p> : <>
      {!compareOnly && <><SectionCard title="Kết quả đo mới nhất" description={`Kết quả đo gần nhất của mỗi kênh trong khoảng thời gian đã chọn · ${data.type.name} (${data.type.unit})`}>
        <div className="analytics-latest">{data.latest.length ? data.latest.map((row) => <article key={row.id}><strong>{row.node.deviceCode}</strong><span className="analytics-reading-value">{formatMetric(row.value, row.type)} <small>{row.type.unit}</small></span><small>{row.zone.name}</small><time dateTime={row.measuredAt}>{displayTime(row.measuredAt)}</time><StatusBadge status={row.node.isActive && row.node.status === 'ONLINE' ? 'ONLINE' : 'WARNING'} label={!row.node.isActive ? 'Cảm biến đã tắt' : row.node.status === 'ONLINE' ? 'Cảm biến trực tuyến' : 'Cảm biến mất kết nối'} />{row.stale && <StatusBadge status="WARNING" label="Kết quả đo đã cũ" />}{!row.receivedAt && <StatusBadge status="PENDING" label="Đang lưu tạm trên thiết bị" />}</article>) : <EmptyState title="Không có dữ liệu cảm biến phù hợp với bộ lọc." description="Hãy chọn khoảng thời gian, khu vực, cảm biến hoặc loại cảm biến khác." />}</div>
      </SectionCard>
      <ChartCard title={`Xu hướng lịch sử · ${data.type.name} (${data.type.unit})`} caption="Giá trị trung bình theo giờ tính đều các kênh có dữ liệu. Biểu đồ để trống giờ chưa có kết quả đo."><EnvironmentalChart series={data.series} type={data.type} threshold={data.threshold} /></ChartCard>
      <section className="analytics-stats" aria-label="Thống kê kết quả đo">{[['Thấp nhất', data.stats.min], ['Cao nhất', data.stats.max], ['Trung bình', data.stats.average]].map(([label, value]) => <StatCard key={label} label={label} value={formatMetric(value, data.type)} unit={value === null ? '' : data.type.unit} description={`${data.stats.count} kết quả đo trong khoảng đã chọn`} />)}</section>
      <SectionCard title="Khoảng ngưỡng cảnh báo" description="Phần tô màu biểu thị khoảng ngưỡng cảnh báo đã cấu hình cho từng kênh đo."><p>{data.threshold ? `${data.threshold.min}–${data.threshold.max} ${data.type.unit}. Có thể cần kiểm tra các giá trị nằm ngoài khoảng này.` : data.channels.length ? 'Các kênh có giới hạn khác nhau nên chưa thể hiển thị khoảng ngưỡng chung.' : 'Chưa có kết quả đo để hiển thị khoảng ngưỡng.'}</p>{!simplified && <p className="analytics-note">Ngưỡng từng kênh chỉ để xem. Cấu hình mặc định mới chỉ áp dụng cho giới hạn và cảnh báo được tạo về sau.</p>}</SectionCard></>}
      {can(PERMISSIONS.ZONES_COMPARE) && <><ZoneComparison operations={operations} workspace={farmWorkspace} filters={effective} />{!compareOnly && <Link className="app-ui-button analytics-compare-link" to="/app/sensor-data/compare-zones">Mở so sánh khu vực</Link>}</>}
      {!compareOnly && <SectionCard title="Bảng kết quả đo cảm biến" description="Kết quả đo và thời điểm đo do hệ thống ghi nhận."><DataTable caption="Kết quả đo cảm biến" rows={data.rows.slice(currentPage * 20, (currentPage + 1) * 20)} columns={[
        { key: 'node', header: 'Cảm biến', render: (node) => node.deviceCode }, { key: 'zone', header: 'Khu vực', render: (zone) => zone.name }, { key: 'type', header: 'Loại cảm biến', render: (type) => type.name },
        { key: 'value', header: 'Giá trị', render: (value, row) => `${formatMetric(value, row.type)} ${row.type.unit}` }, { key: 'measuredAt', header: 'Thời điểm đo', render: displayTime },
        { key: 'band', header: 'Ngưỡng', render: (_, row) => <StatusBadge {...readingThreshold(row.value, row.channel)} /> },
        ...(!simplified ? [{ key: 'receivedAt', header: 'Tình trạng dữ liệu', render: (value) => <StatusBadge status={value ? 'SUCCESS' : 'PENDING'} label={value ? 'Đã đồng bộ' : 'Đang lưu tạm trên thiết bị'} /> }] : []),
        ...(technical ? [{ key: 'sourceRecordKey', header: 'Mã bản ghi nguồn' }, { key: 'gatewayId', header: 'Bộ thu dữ liệu', render: (id) => operations.gateways.find((gateway) => gateway.id === id)?.code ?? 'Đã nhập' }] : []),
      ]} footer={data.rows.length > 0 && <TablePagination page={currentPage + 1} totalPages={pages} pageSize={20} totalItems={data.rows.length} onPageChange={value => setPage(value - 1)} label="Phân trang kết quả đo cảm biến" />} /></SectionCard>}
    </>}
  </div>
}

export default function SensorDataPage({ compareOnly = false }) {
  const context = useOutletContext()
  const { activeRole } = useAuth()
  return <SensorDataView key={`${context.currentFarm.id}-${activeRole}-${compareOnly}`} {...context} compareOnly={compareOnly} />
}

