import DetailAction from '../../../shared/ui/DetailAction'
import { AllocationTable } from '../components/AllocationPanel'
import { useState } from 'react'
import { Collapse, Table, Tabs, Tag } from 'antd'
import { Link, useParams, useSearchParams } from 'react-router-dom'
import { useAuth } from '../../../app/providers/AuthContext'
import { PERMISSIONS } from '../../../app/config/permissions'
import StockSourceList from '../components/StockSourceList'
import Breadcrumb from '../../../shared/components/Breadcrumb'
import ApiState from '../../../shared/components/ApiState'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import { StockReportDetails, StockReportHistory } from '../components/StockReportDetails.jsx'
import { allocationSummary, stockReportLabels } from '../utils/stockPreparation.js'
import { DataTable, PageHeader, SectionCard, StatusBadge, TablePagination } from '../../../shared/ui'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { displayVietnameseTime as time } from '../../../shared/utils/display'
import '../styles/stock-quantity-review.css'

const endpoint = '/api/admin/inventory/stock-requests'
const route = '/app/inventory/stock-requests'
const location = (path, params) => params.size ? path + '?' + params : path

export default function StockRequestsPage() {
  const [params, setParams] = useSearchParams()
  const { can } = useAuth()
  const sources = [
    [PERMISSIONS.SERVICE_JOBS_MANAGE, 'service-jobs', 'Vật tư dịch vụ và thay thế'],
    [PERMISSIONS.RENTAL_SUPPLEMENTS, 'rental-supplements', 'Thuê bổ sung'],
    [PERMISSIONS.RENTAL_RETRIEVALS, 'rental-retrievals', 'Thu hồi và hoàn trả'],
  ].filter(([permission]) => can(permission))
  const selected = sources.find(([, path]) => path === params.get('source'))
  const value = Number(params.get('page'))
  const page = Number.isInteger(value) && value > 0 && value <= 21474836 ? value : 1
  const query = useApiQuery(endpoint + ':' + page, signal => api.request(endpoint, { signal, query: { page } }), !selected)
  const pagination = query.data?.pagination
  return <>
    <Breadcrumb parents={[{ to: '/app/inventory', label: 'Quản lý kho' }]} current="Yêu cầu xuất kho" />
    <PageHeader title="Yêu cầu xuất kho" />
    <nav className="app-ui-actions" aria-label="Đối soát kho theo nghiệp vụ">
      <Link className="app-ui-button" aria-current={!selected ? 'page' : undefined} to={route}>Cấp phát lắp đặt</Link>
      {sources.map(([, path, label]) =>
        <Link key={path} aria-current={selected?.[1] === path ? 'page' : undefined}
          className="app-ui-button" to={route + '?source=' + path}>{label}</Link>)}
      {can(PERMISSIONS.INSTALLATION_JOBS_VIEW) && <Link className="app-ui-button" to="/app/installation-jobs">Đối soát lắp đặt</Link>}
      <Link className="app-ui-button" to="/app/inventory?tab=movements">Lịch sử biến động</Link>
    </nav>
    {selected ? <StockSourceList key={selected[1]} source={selected[1]} title={selected[2]} page={page}
      onPageChange={next => setParams({ source: selected[1], page: next })} /> : <>
    <h2>Phiếu cấp phát lắp đặt</h2>
    <DataTable vietnamese caption="Yêu cầu xuất kho" rows={query.data?.items ?? []} loading={query.loading} error={query.error?.message}
      columns={[
        { key: 'id', header: 'Mã yêu cầu xuất kho', render: value => '#' + value },
        { key: 'jobId', header: 'Mã nhiệm vụ lắp đặt', render: value => '#' + value },
        { key: 'technicianName', header: 'Kỹ thuật viên' }, { key: 'farmName', header: 'Trang trại' },
        { key: 'mainCount', header: 'Thiết bị chính', align: 'end' }, { key: 'spareCount', header: 'Dự phòng', align: 'end' },
        { key: 'submittedAt', header: 'Thời điểm gửi', render: time },
        { key: 'status', header: 'Trạng thái', render: value => <StatusBadge status={value} label={stockReportLabels[value]} /> },
        { key: 'action', header: 'Thao tác', render: (_, row) => <DetailAction
          to={location(route + '/' + row.id, params)} /> },
      ]} footer={pagination?.totalItems > 0 && <TablePagination page={page} totalPages={pagination.totalPages}
        totalItems={pagination.totalItems} pageSize={pagination.pageSize} onPageChange={next => setParams({ page: next })} />} />
    </>}
  </>
}

export function StockRequestDetailPage() {
  const { reportId } = useParams()
  return <StockRequestDetail key={reportId} reportId={reportId} />
}

function StockRequestDetail({ reportId }) {
  const [params] = useSearchParams()
  const [action, setAction] = useState('')
  const [reason, setReason] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const path = endpoint + '/' + reportId
  const query = useApiQuery(path, signal => api.request(path, { signal }))
  const view = query.data
  const report = view?.report
  const quantities = report?.status === 'QuantityPending'
  const automatic = view?.automaticAllocation && !report?.status.startsWith('Quantity')
  const allocating = report?.status === 'AllocationPending'
  const jobPath = '/api/installation-jobs/' + view?.jobId
  const schedule = useApiQuery(jobPath, signal => api.request(jobPath, { signal }), Boolean(automatic && view?.jobId))
  const summary = automatic && report ? allocationSummary(view) : null
  const shortage = allocating && summary?.missing > 0
  const resolving = report?.status === 'PickupBlocked'
  const cancelling = report?.status === 'Allocated'
  const rejectLabel = cancelling ? 'Hủy cấp phát' : allocating ? 'Từ chối yêu cầu' : 'Yêu cầu chỉnh sửa'
  const mayReview = (allocating || resolving || cancelling || quantities || report?.status === 'Pending') && view.history[0]?.id === report.id
  const approveLabel = resolving ? 'Thay mã cùng SKU' : allocating ? 'Duyệt cấp phát' : quantities ? 'Duyệt số lượng' : 'Duyệt xuất kho'
  const quantityReport = report?.status.startsWith('Quantity')

  async function review(event) {
    event.preventDefault()
    const approve = action === 'approve'
    if (busy || !mayReview || (approve && shortage) || (!approve && !reason.trim())) return
    setBusy(true); setError('')
    try {
      await api.request(path + '/review', { method: 'POST', retry: false,
        body: { expectedVersion: report.version, expectedJobRevision: view.jobRevision, approve,
          ...(automatic && { resolveDiscrepancy: resolving, cancelAllocation: cancelling }), reason: approve ? null : reason.trim() } })
      setAction('')
      setNotice(automatic ? (approve ? 'Đã khóa mã thiết bị. Chờ kỹ thuật viên nhận tại kho.' :
        cancelling ? 'Đã hủy cấp phát.' : 'Đã từ chối yêu cầu.') : approve ? (quantities ? 'Đã duyệt số lượng. Kỹ thuật viên có thể kiểm tra điều kiện nhận hàng tại bước Nhận thiết bị.' :
        'Đã xuất kho. Nhiệm vụ sẵn sàng di chuyển.') : 'Đã gửi yêu cầu chỉnh sửa cho kỹ thuật viên.')
      query.reload()
    } catch (err) { setError(err.message) }
    finally { setBusy(false) }
  }

  function open(value) {
    setError(''); setReason(''); setAction(value)
  }

  const reviewActions = mayReview && <div className={automatic ? 'allocation-actions' : 'app-ui-actions'}>
    {!resolving && <button type="button" className="app-ui-button" disabled={busy} onClick={() => open('return')}>{rejectLabel}</button>}
    {!cancelling && <button type="button" className="app-ui-button app-ui-button--primary" disabled={busy || shortage} onClick={() => open('approve')}>{approveLabel}</button>}
  </div>

  return <div className="app-ui consultation-dashboard" data-ui>
    <Breadcrumb parents={[{ to: '/app/inventory', label: 'Quản lý kho' }, { to: location(route, params), label: 'Yêu cầu xuất kho' }]}
      current={'Chi tiết yêu cầu #' + reportId} />
    {view && !automatic && !quantityReport && <PageHeader title={'Chi tiết yêu cầu xuất kho #' + reportId} actions={report &&
      <StatusBadge status={report.status} label={stockReportLabels[report.status]} />} />}
    <ApiState vietnamese {...query} />
    {notice && <p role="status">{notice}</p>}
    {quantityReport && <QuantityReview view={view} actions={reviewActions} />}
    {automatic && report && <SectionCard className="allocation-review" title={'Chi tiết yêu cầu cấp phát #' + reportId}
      actions={<StatusBadge status={report.status} label={stockReportLabels[report.status]} />}>
      <dl className="allocation-meta">
        <div><dt>Kỹ thuật viên</dt><dd>{view.technicianName}</dd></div>
        <div><dt>Nông trại</dt><dd>{view.farmName}</dd></div>
        <div><dt>Mã công việc</dt><dd><Link to={'/app/installation-jobs/' + view.jobId}>#{view.jobId}</Link></dd></div>
        <div><dt>Lịch lắp đặt</dt><dd>{schedule.loading ? 'Đang tải…' : time(schedule.data?.scheduledAt)}</dd></div>
      </dl>
      <p className="allocation-version">Lần gửi {report.version} · {time(report.submittedAt)}</p>
      {view.pickupIssue && <p role="alert" className="pickup-issues">{view.pickupIssue}</p>}
      {report.reviewReason && <p>Lý do xử lý · {report.reviewReason}</p>}
      {view.receivedAt && <p>Kỹ thuật viên đã nhận lúc {time(view.receivedAt)}</p>}
      <AllocationTable view={view} summary={summary} admin />
      {reviewActions}
      {view.history.length > 0 && <details><summary>Lịch sử cấp phát</summary>
        <StockReportHistory history={view.history} admin /></details>}
    </SectionCard>}
    {report && !automatic && !quantityReport && <>
      <SectionCard title="Thông tin nhiệm vụ">
        <p><Link to={'/app/installation-jobs/' + view.jobId}>Nhiệm vụ lắp đặt #{view.jobId}</Link> · {view.farmName}</p>
        {view.authorizedHoldId && <p>Thiết bị chính tự cấp theo lượt giữ #{view.authorizedHoldId}. Đối chiếu từng serial trước khi bàn giao.</p>}
        <p>Kỹ thuật viên {view.technicianName} · Phiên bản {report.version} · Gửi lúc {time(report.submittedAt)}</p>
      </SectionCard>
      <StockReportDetails view={view} admin />
      {reviewActions}
    </>}
    {report && <>
      {action && <ManagementDialog title={action === 'approve' ? approveLabel : rejectLabel}
        onClose={() => setAction('')} closeDisabled={busy} closeLabel="Đóng">
        <form className="management-form" onSubmit={review}>
          {action === 'approve' ? <p>{resolving ? 'Cách ly tất cả mã đã báo và thay từng thiết bị bằng mã khác cùng SKU. Nếu không đủ thiết bị thay, phiếu vẫn chờ đối soát.' :
            allocating ? 'Kiểm tra tồn kho và khóa toàn bộ mã. Chỉ xuất kho khi kỹ thuật viên nhận đủ.' : quantities ? 'Duyệt số lượng và giữ thêm thiết bị dự phòng đã đề nghị.' :
            `Xác nhận đã đối chiếu và bàn giao toàn bộ số sê-ri phiên bản ${report.version} cho ${view.technicianName} · công việc #${view.jobId} · ${view.farmName}.`}</p>
            : <label>{automatic ? 'Lý do' : 'Lý do chỉnh sửa'}<textarea required value={reason} disabled={busy} maxLength={1000}
              onChange={event => setReason(event.target.value)} /></label>}
          {error && <p role="alert">{error}</p>}
          <button className="app-ui-button app-ui-button--primary" type="submit" disabled={busy || (action === 'approve' && shortage) || (action !== 'approve' && !reason.trim())}>
            {action === 'approve' ? 'Xác nhận duyệt' : automatic ? rejectLabel : 'Gửi yêu cầu chỉnh sửa'}
          </button>
        </form>
      </ManagementDialog>}
    </>}
  </div>
}

function QuantityReview({ view, actions }) {
  const { report } = view
  const spareByType = new Map((report.spareQuantities ?? []).map(item => [item.typeId, item.quantity]))
  const catalog = new Map(view.types.map(item => [item.id, item]))
  const rows = Array.from(Map.groupBy(view.requirements, line => line.typeId), ([id, lines]) => ({
    id, name: lines[0].name, sku: catalog.get(id)?.sku ?? lines[0].sku,
    scopes: [...new Set(lines.map(line => line.equipmentScope === 'FARM' ? 'Toàn Farm' : line.zoneName))].filter(Boolean),
    main: lines.reduce((sum, line) => sum + line.quantity, 0), spare: spareByType.get(id) ?? 0,
    reason: report.spareQuantities?.find(item => item.typeId === id)?.reason,
    available: catalog.get(id)?.available,
  }))
  const main = rows.reduce((sum, row) => sum + row.main, 0)
  const spare = rows.reduce((sum, row) => sum + row.spare, 0)
  const device = { title: 'Thiết bị', key: 'device', render: (_, row) => <div>
    <strong>{row.name}</strong><small>{[...row.scopes, row.sku].filter(Boolean).join(' · ')}</small>
    {row.reason && <small>Lý do dự phòng: {row.reason}</small>}
  </div> }
  const spareColumn = { title: 'Dự phòng', dataIndex: 'spare', align: 'right', width: '18%' }
  const table = columns => <Table size="small" rowKey="id" dataSource={rows} tableLayout="fixed"
    pagination={false} locale={{ emptyText: 'Chưa có thiết bị.' }} columns={columns} />

  return <section className="stock-quantity-review">
    <header className="stock-review-heading">
      <div><p>Quản lý kho / Yêu cầu #{report.id}</p><h1>Duyệt yêu cầu cấp phát thiết bị</h1>
        <p>{view.farmName} · KTV {view.technicianName}</p></div>
      <div className="stock-review-actions">
        <Tag color={report.status === 'QuantityPending' ? 'orange' : report.status === 'QuantityApproved' ? 'green' : undefined}>
          {stockReportLabels[report.status]}
        </Tag>
      </div>
    </header>
    <div className="stock-review-summary">
      <section className="stock-review-card">
        <h2>Thông tin yêu cầu</h2>
        <dl className="stock-review-facts">
          <div><dt>Công việc</dt><dd><Link to={'/app/installation-jobs/' + view.jobId}>Lắp đặt #{view.jobId}</Link></dd></div>
          <div><dt>Người đề nghị</dt><dd>{view.technicianName} · KTV</dd></div>
          <div><dt>Thời gian gửi</dt><dd>{time(report.submittedAt)}</dd></div>
          <div><dt>Phiên bản</dt><dd>Lần gửi {report.version}</dd></div>
        </dl>
      </section>
      <dl className="stock-review-metrics">
        <div><dt>Thiết bị chính</dt><dd>{main}</dd></div>
        <div><dt>Thiết bị dự phòng</dt><dd>{spare}</dd></div>
        <div><dt>Tổng yêu cầu</dt><dd>{main + spare}</dd></div>
      </dl>
    </div>
    <Tabs items={[
      { key: 'request', label: 'Danh sách đề nghị', children: <section className="stock-review-card">
        <div className="stock-review-panel-heading"><h2>Chi tiết thiết bị</h2><small>{main + spare} thiết bị · {rows.length} SKU</small></div>
        {table([device, { title: 'Chính', dataIndex: 'main', align: 'right', width: '14%' }, spareColumn,
          { title: 'Tổng', key: 'total', align: 'right', width: '14%', render: (_, row) => row.main + row.spare }])}
      </section> },
      { key: 'inventory', label: 'Đối chiếu tồn kho', children: <section className="stock-review-card">
        <h2>Tồn kho khả dụng</h2>
        <p className="stock-review-muted">Tồn tự do tại thời điểm tải yêu cầu. Thiết bị chính sử dụng lượt giữ kho hiện có.</p>
        {table([device, spareColumn, { title: 'Khả dụng', key: 'available', align: 'right', width: '23%',
          render: (_, row) => row.available ?? 'Chưa xác định' }])}
      </section> },
    ]} />
    {actions && <div className="stock-review-decision">{actions}</div>}
    {view.history.length > 0 && <Collapse ghost items={[{ key: 'history', label: 'Lịch sử xét duyệt',
      children: <StockReportHistory history={view.history} admin /> }]} />}
  </section>
}
