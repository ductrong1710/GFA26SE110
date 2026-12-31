import { useState } from 'react'
import { Link, useOutletContext } from 'react-router-dom'
import { useAuth } from '../../../app/providers/AuthContext'
import { REPORT_TYPES } from '../constants/reports'
import { alertTypeLabels, deviceTypeLabels } from '../../../shared/constants/operationLabels'
import { ROLES } from '../../../app/config/roles'
import { PERMISSIONS } from '../../../app/config/permissions'
import { loadReport, REPORT_DEFAULT_RANGE } from '../api/reports'
import { reportCsv } from '../api/reportCsv'

import { PageHeader, SectionCard, ChartCard, FilterBar, StatCard, DataTable, EmptyState, StatusBadge, TablePagination } from '../../../shared/ui'
import EnvironmentalChart from '../../monitoring/components/EnvironmentalChart'
import '../../monitoring/styles/analytics.css'
import '../styles/reports.css'

function ReportTable({ item, pageSize = 20 }) {
  const [page, setPage] = useState(0)
  const pages = Math.max(1, Math.ceil(item.rows.length / pageSize))
  return <SectionCard title={item.title}><DataTable caption={item.title} rowKey={row => `${row.deviceType ?? ''}:${row.id}`} rows={item.rows.slice(page * pageSize, (page + 1) * pageSize)} columns={item.columns.map((column) => ({ ...column,
    render: (value) => ['status', 'severity'].includes(column.key) ? <StatusBadge status={value} /> : value === null || value === undefined ? 'Không có dữ liệu'
      : column.key === 'alertType' ? alertTypeLabels[value] ?? 'Không xác định'
        : column.key === 'deviceType' ? deviceTypeLabels[value] ?? 'Không xác định' : typeof value === 'boolean' ? (value ? 'Có' : 'Không') : value,
  }))} emptyState={<EmptyState title="Không tìm thấy kết quả." description="Hãy chọn nông trại, khu vực hoặc khoảng thời gian khác." />} footer={item.rows.length > 0 && <TablePagination page={page + 1} totalPages={pages} pageSize={pageSize} totalItems={item.rows.length} onPageChange={value => setPage(value - 1)} label={`Phân trang ${item.title}`} />} /></SectionCard>
}

function ReportsWorkspace() {
  const { activeRole, can } = useAuth()
  const owner = activeRole === ROLES.FARM_OWNER
  const { currentFarm, farmWorkspace } = useOutletContext()
  const types = !can(PERMISSIONS.REPORTS_VIEW) ? [] : owner ? REPORT_TYPES.map(type => ({
    ...type, name: { sensor: 'Dữ liệu cảm biến', mission: 'Nhiệm vụ bay', device: 'Thiết bị', alert: 'Cảnh báo' }[type.id] ?? type.name,
  })) : REPORT_TYPES
  const [filters, setFilters] = useState({ ...REPORT_DEFAULT_RANGE, farmId: currentFarm.id, zoneId: '', type: types[0]?.id ?? '', metricId: '1' })
  const [preview, setPreview] = useState(null)
  const [revision, setRevision] = useState(0)
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)
  const [notice, setNotice] = useState('')
  const change = (values) => { setFilters({ ...filters, ...values }); setError(''); setNotice('') }
  const dirty = preview && JSON.stringify(filters) !== JSON.stringify(preview.filters)
  const generate = async (event) => {
    event.preventDefault()
    setBusy(true)
    try { setPreview(await loadReport(filters, farmWorkspace, types.find(t => t.id === filters.type)?.name, activeRole)); setRevision(revision + 1); setError(''); setNotice('Đã cập nhật bản xem trước từ dữ liệu hệ thống.') } catch (cause) { setError(cause.message) } finally { setBusy(false) }
  }
  const exportCsv = () => {
    try {
      const csv = reportCsv(preview, activeRole)
      const url = URL.createObjectURL(new Blob([csv], { type: 'text/csv;charset=utf-8;' }))
      const link = document.createElement('a')
      link.href = url; link.download = `${preview.type}-report-farm-${preview.filters.farmId}.csv`
      document.body.appendChild(link); link.click(); link.remove()
      setTimeout(() => URL.revokeObjectURL(url), 1000)
      setNotice('Đã tạo tệp CSV gồm tất cả dòng phù hợp trong bản xem trước.')
    } catch (cause) { setError(cause.message) }
  }
  if (!types.length) return <EmptyState title="Không thể mở báo cáo" description="Vai trò hiện tại chưa được cấp quyền xem báo cáo." />
  return <div className="app-ui analytics-page reports-page">
    {owner ? <PageHeader title="Thống kê nông trại" description="Xem dữ liệu cảm biến, nhiệm vụ bay, thiết bị và cảnh báo của nông trại. Bạn có thể tải bảng thống kê về máy." />
      : <PageHeader eyebrow="PHÂN TÍCH NÔNG TRẠI" title="Báo cáo" description="Tạo bản xem trước báo cáo từ dữ liệu nông trại trên hệ thống." actions={<StatusBadge status="INFO" label={can(PERMISSIONS.REPORTS_GENERATE) ? 'Không gian báo cáo' : 'Bản xem trước chỉ để đọc'} />} />}
    <FilterBar label="Bộ lọc báo cáo" onSubmit={generate} actions={<button type="submit" disabled={busy} className="app-ui-button app-ui-button--primary">{owner ? 'Xem thống kê' : can(PERMISSIONS.REPORTS_GENERATE) ? 'Tạo báo cáo' : 'Cập nhật bản xem trước'}</button>}>
      <label>{owner ? 'Nội dung thống kê' : 'Loại báo cáo'}<select aria-label={owner ? 'Nội dung thống kê' : 'Loại báo cáo'} value={filters.type} onChange={(event) => change({ type: event.target.value })}>{types.map((type) => <option key={type.id} value={type.id}>{type.name}</option>)}</select></label>
      <label>Nông trại<select aria-label="Nông trại" value={filters.farmId} onChange={(event) => change({ farmId: Number(event.target.value), zoneId: '' })}>{farmWorkspace.farms.map((farm) => <option key={farm.id} value={farm.id}>{farm.name}</option>)}</select></label>
      <label>Khu vực<select disabled={['mission', 'device'].includes(filters.type)} aria-label="Khu vực" value={filters.zoneId} onChange={(event) => change({ zoneId: event.target.value })}><option value="">Tất cả khu vực</option>{farmWorkspace.zones.filter(({ farmId }) => farmId === Number(filters.farmId)).map((zone) => <option key={zone.id} value={zone.id}>{zone.name}</option>)}</select></label>
      <label>Từ<input aria-label="Từ" type="datetime-local" disabled={filters.type === 'device'} required value={filters.from} onChange={(event) => change({ from: event.target.value })} /></label><label>Đến<input aria-label="Đến" type="datetime-local" required value={filters.to} onChange={(event) => change({ to: event.target.value })} /></label>
      
    </FilterBar>
    {owner ? <p className="analytics-note">Chọn tối đa 31 ngày theo giờ Việt Nam. Thống kê thiết bị hiển thị trạng thái hiện tại.</p>
      : <p className="analytics-note">Chọn khoảng thời gian tối đa 31 ngày theo giờ Việt Nam (UTC+7). Báo cáo nhiệm vụ bay lọc theo nông trại và ngày. Báo cáo thiết bị hiển thị trạng thái hiện tại. Cập nhật bản xem trước để áp dụng bộ lọc.</p>}
    {error && <p role="alert" className="analytics-error">{error}</p>}{notice && <p role="status" className="reports-notice">{notice}</p>}
    {dirty && <p role="status" className="reports-pending">Bộ lọc đã thay đổi. Hãy cập nhật bản xem trước trước khi xuất tệp.</p>}
    {owner && <p className="analytics-note">Để thuê thêm thiết bị hoặc đăng ký khu vực mới, mở{' '}
      <Link to={'/app/farms?farmId=' + filters.farmId + (filters.zoneId ? '&zoneId=' + filters.zoneId : '')}>Nông trại và khu vực</Link>.{' '}
      Bạn cũng có thể chọn{' '}
      <Link to={'/app/device-incidents/new?farmId=' + filters.farmId}>Báo sự cố thiết bị</Link> hoặc{' '}
      <Link to="/app/crop-support">Hỗ trợ cây trồng</Link>.</p>}
    {!preview ? <EmptyState title={owner ? 'Chưa có bảng thống kê' : 'Bản xem trước báo cáo sẽ hiển thị tại đây'}
      description={owner ? 'Chọn nội dung và khoảng thời gian, sau đó nhấn Xem thống kê.' : 'Chọn loại báo cáo và bộ lọc rồi tạo hoặc cập nhật bản xem trước.'} /> : <div className="reports-preview" key={revision}>
      <SectionCard title={preview.title} description={`${preview.farm} · ${preview.zone} · Từ ${preview.filters.from.replace('T', ' ')} đến ${preview.filters.to.replace('T', ' ')} (giờ Việt Nam)`} actions={can(PERMISSIONS.REPORTS_GENERATE) && <><button className="app-ui-button" disabled={Boolean(dirty)} onClick={exportCsv}>Xuất CSV</button><button className="app-ui-button" disabled={Boolean(dirty)} onClick={() => setNotice('Tính năng xuất PDF đang thử nghiệm. Chọn “Xuất CSV” để tải báo cáo.')}>Xuất PDF (đang thử nghiệm)</button></>}>
        <p className="analytics-note">{preview.highLevel ? 'Báo cáo tổng hợp theo nhóm dữ liệu.' : 'Bản xem trước dữ liệu phù hợp với bộ lọc.'} Hãy tạo lại báo cáo để cập nhật các thay đổi mới.</p>
        <div className="reports-kpis" aria-label="Tổng hợp báo cáo">{preview.kpis.map(([label, value]) => <StatCard key={label} label={label} value={value} />)}</div>
      </SectionCard>
      {preview.chart && <><ChartCard title={`Biểu đồ lịch sử · ${preview.chart.type.name} (${preview.chart.type.unit})`} caption="Giá trị trung bình theo giờ từ kết quả đo đã đồng bộ. Biểu đồ để trống các giờ thiếu dữ liệu."><EnvironmentalChart series={preview.chart.series} type={preview.chart.type} threshold={preview.chart.threshold} /></ChartCard><ChartCard title="So sánh khu vực" caption="Dùng nông trại, khu vực và khoảng thời gian của báo cáo. Chọn “Tất cả khu vực” để so sánh toàn bộ nông trại."><EnvironmentalChart series={preview.chart.comparison.series} type={preview.chart.type} zones={preview.chart.comparison.zones} /></ChartCard></>}
      <div className={preview.type === 'alert' || preview.type === 'device' ? 'reports-summary-grid' : 'reports-tables'}>{preview.tables.map((item) => <ReportTable key={item.title} item={item} />)}</div>
      {preview.detail && <ReportTable item={preview.detail} />}
      <SectionCard title="Giải thích báo cáo"><ul className="reports-definitions">{preview.notes.map((note) => <li key={note}>{note}</li>)}</ul></SectionCard>
    </div>}
  </div>
}

export default function ReportsPage() {
  const { activeRole } = useAuth()
  const { currentFarm } = useOutletContext()
  return <ReportsWorkspace key={`${activeRole}:${currentFarm.id}`} />
}


