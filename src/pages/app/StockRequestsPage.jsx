import { useState } from 'react'
import { Link, useParams, useSearchParams } from 'react-router-dom'
import Breadcrumb from '../../components/Breadcrumb'
import ApiState from '../../components/app/ApiState'
import ManagementDialog from '../../components/app/ManagementDialog'
import { StockReportDetails, stockReportLabels } from '../../components/app/StockPreparation'
import { DataTable, PageHeader, SectionCard, StatusBadge, TablePagination } from '../../components/app/ui'
import { api } from '../../services/api'
import { useApiQuery } from '../../services/api/useApiQuery'
import { displayVietnameseTime as time } from '../../utils/display'

const endpoint = '/api/admin/inventory/stock-requests'
const route = '/app/inventory/stock-requests'
const location = (path, params) => params.size ? path + '?' + params : path

export default function StockRequestsPage() {
  const [params, setParams] = useSearchParams()
  const value = Number(params.get('page'))
  const page = Number.isInteger(value) && value > 0 && value <= 21474836 ? value : 1
  const query = useApiQuery(endpoint + ':' + page, signal => api.request(endpoint, { signal, query: { page } }))
  const pagination = query.data?.pagination
  return <>
    <Breadcrumb parents={[{ to: '/app/inventory', label: 'Quản lý kho' }]} current="Yêu cầu xuất kho" />
    <PageHeader title="Yêu cầu xuất kho" />
    <DataTable vietnamese caption="Yêu cầu xuất kho" rows={query.data?.items ?? []} loading={query.loading} error={query.error?.message}
      columns={[
        { key: 'id', header: 'Mã yêu cầu xuất kho', render: value => '#' + value },
        { key: 'jobId', header: 'Mã nhiệm vụ lắp đặt', render: value => '#' + value },
        { key: 'technicianName', header: 'Kỹ thuật viên' }, { key: 'farmName', header: 'Trang trại' },
        { key: 'mainCount', header: 'Thiết bị chính', align: 'end' }, { key: 'spareCount', header: 'Dự phòng', align: 'end' },
        { key: 'submittedAt', header: 'Thời điểm gửi', render: time },
        { key: 'status', header: 'Trạng thái', render: value => <StatusBadge status={value} label={stockReportLabels[value]} /> },
        { key: 'action', header: 'Thao tác', render: (_, row) => <Link className="app-ui-button"
          to={location(route + '/' + row.id, params)}>Xem chi tiết</Link> },
      ]} footer={pagination?.totalItems > 0 && <TablePagination page={page} totalPages={pagination.totalPages}
        totalItems={pagination.totalItems} pageSize={pagination.pageSize} onPageChange={next => setParams({ page: next })} />} />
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
  const mayReview = (quantities || report?.status === 'Pending') && view.history[0]?.id === report.id
  const approveLabel = quantities ? 'Duyệt số lượng' : 'Duyệt xuất kho'

  async function review(event) {
    event.preventDefault()
    const approve = action === 'approve'
    if (busy || !mayReview || (!approve && !reason.trim())) return
    setBusy(true); setError('')
    try {
      await api.request(path + '/review', { method: 'POST', retry: false,
        body: { expectedVersion: report.version, approve, reason: approve ? null : reason.trim() } })
      setAction('')
      setNotice(approve ? (quantities ? 'Đã duyệt số lượng. Kỹ thuật viên nhập số sê-ri khi đến giờ chuẩn bị.' :
        'Đã xuất kho. Nhiệm vụ sẵn sàng di chuyển.') : 'Đã gửi yêu cầu chỉnh sửa cho kỹ thuật viên.')
      query.reload()
    } catch (err) { setError(err.message) }
    finally { setBusy(false) }
  }

  function open(value) {
    setError(''); setReason(''); setAction(value)
  }

  return <div className="app-ui consultation-dashboard" data-ui>
    <Breadcrumb parents={[{ to: '/app/inventory', label: 'Quản lý kho' }, { to: location(route, params), label: 'Yêu cầu xuất kho' }]}
      current={'Chi tiết yêu cầu #' + reportId} />
    <PageHeader title={'Chi tiết yêu cầu xuất kho #' + reportId} actions={report &&
      <StatusBadge status={report.status} label={stockReportLabels[report.status]} />} />
    <ApiState vietnamese {...query} />
    {notice && <p role="status">{notice}</p>}
    {report && <>
      <SectionCard title="Thông tin nhiệm vụ">
        <p><Link to={'/app/installation-jobs/' + view.jobId}>Nhiệm vụ lắp đặt #{view.jobId}</Link> · {view.farmName}</p>
        <p>Kỹ thuật viên {view.technicianName} · Phiên bản {report.version} · Gửi lúc {time(report.submittedAt)}</p>
      </SectionCard>
      <StockReportDetails view={view} admin />
      {mayReview && <div className="app-ui-actions">
        <button type="button" className="app-ui-button app-ui-button--primary" onClick={() => open('approve')}>{approveLabel}</button>
        <button type="button" className="app-ui-button" onClick={() => open('return')}>Yêu cầu chỉnh sửa</button>
      </div>}
      {action && <ManagementDialog title={action === 'approve' ? approveLabel : 'Yêu cầu chỉnh sửa'}
        onClose={() => setAction('')} closeDisabled={busy} closeLabel="Đóng">
        <form className="management-form" onSubmit={review}>
          {action === 'approve' ? <p>{quantities ? 'Duyệt số lượng và giữ thêm thiết bị dự phòng đã đề nghị.' :
            `Xác nhận xuất kho toàn bộ số sê-ri trong báo cáo phiên bản ${report.version}.`}</p>
            : <label>Lý do chỉnh sửa<textarea required value={reason} disabled={busy} maxLength={1000}
              onChange={event => setReason(event.target.value)} /></label>}
          {error && <p role="alert">{error}</p>}
          <button className="app-ui-button app-ui-button--primary" type="submit" disabled={busy || (action !== 'approve' && !reason.trim())}>
            {action === 'approve' ? 'Xác nhận duyệt' : 'Gửi yêu cầu chỉnh sửa'}
          </button>
        </form>
      </ManagementDialog>}
    </>}
  </div>
}
