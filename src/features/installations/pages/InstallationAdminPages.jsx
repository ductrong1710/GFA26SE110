import { useState } from 'react'
import { Link, Navigate, useParams, useSearchParams } from 'react-router-dom'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { displayVietnameseTime as time } from '../../../shared/utils/display'
import ApiState from '../../../shared/components/ApiState'
import { FieldReportContent, ReportVersionList } from '../components/FieldReportContent.jsx'
import InstallationReports from '../components/InstallationReports'
import { DataTable, FilterBar, PageHeader, SectionCard, StatusBadge, TablePagination } from '../../../shared/ui'

const reportList = '/app/installation-reports'
const acceptanceList = '/app/installation-acceptances'
const reportApi = '/api/admin/installation-reports'
const reports = { PENDING: 'Chờ duyệt', APPROVED: 'Đã duyệt', RETURNED: 'Đã trả lại' }
const outcomes = { Open: 'Chờ khách hàng', Disputed: 'Có phản ánh', Accepted: 'Đã nghiệm thu' }
const modes = { Remote: 'Xử lý từ xa', OnSite: 'Xử lý tại trang trại' }
const button = 'app-ui-button'
const reportPath = (jobId, reportId) => reportList + '/' + jobId + '/' + reportId
const approval = value => value == null ? 'PENDING' : value ? 'APPROVED' : 'RETURNED'
const withQuery = (path, params) => params.size ? path + '?' + params : path

function AdminInstallationList({ title, endpoint, groups, placeholder, columns, sortKey }) {
  const [params, setParams] = useSearchParams()
  const candidate = Number(params.get('page'))
  const page = Number.isInteger(candidate) && candidate > 0 && candidate <= 21474836 ? candidate : 1
  const search = (params.get('search') ?? '').trim().slice(0, 255)
  const status = Object.hasOwn(groups, params.get('status')) ? params.get('status') : ''
  const sort = sortKey && ['asc', 'desc'].includes(params.get('sort')) ? params.get('sort') : ''
  const filters = { search, status, ...(sort ? { sort } : {}) }
  const query = useApiQuery(endpoint + JSON.stringify([page, search, status, sort]), signal =>
    api.request(endpoint, { query: { page, search: search || undefined, status: status || undefined, sort: sort || undefined }, signal }))
  const pagination = query.data?.pagination
  function change(event, nextStatus) {
    const form = event.currentTarget.form ?? event.currentTarget
    const next = String(new FormData(form).get('search') ?? '').trim()
    setParams({ ...filters, search: next, status: nextStatus })
  }
  return <>
    <PageHeader title={title} />
    <FilterBar key={search} label={'Tìm và lọc ' + title.toLowerCase()} onSubmit={event => change(event, status)}
      actions={<button type="submit" className={button}>Tìm kiếm</button>}>
      <label>Tìm kiếm<input type="search" name="search" defaultValue={search} placeholder={placeholder} maxLength={255} /></label>
      <label>Trạng thái<select value={status} onChange={event => change(event, event.target.value)}>
        <option value="">Tất cả</option>
        {Object.entries(groups).map(([key, label]) => <option key={key} value={key}>{label}</option>)}
      </select></label>
    </FilterBar>
    <DataTable vietnamese caption={title} rows={query.data?.items ?? []} loading={query.loading} error={query.error?.message}
      errorAction={<button className={button} type="button" onClick={query.reload}>Thử lại</button>}
      columns={columns(params)} sort={sort ? { key: sortKey, direction: sort } : undefined}
      onSortChange={sortKey ? next => setParams({ ...filters, sort: next.direction }) : undefined}
      footer={pagination?.totalItems > 0 && <TablePagination page={page} totalPages={pagination.totalPages}
        pageSize={pagination.pageSize} totalItems={pagination.totalItems}
        onPageChange={next => setParams({ ...filters, page: next })} disabled={query.loading} />} />
  </>
}

export function InstallationReportsAdminPage() {
  const [params] = useSearchParams()
  const jobId = params.get('search')
  const sentAt = params.get('sentAt')
  // Field reports and their notifications share the same server timestamp, including microseconds.
  if (sentAt && /^[1-9]\d*$/.test(jobId) && Number(jobId) <= 2147483647)
    return <ReportNotification key={jobId} jobId={jobId} sentAt={sentAt} />
  return <AdminInstallationList title="Báo cáo lắp đặt" endpoint={reportApi} groups={reports} sortKey="createdAt"
    placeholder="Mã báo cáo, công việc, khách hàng, trang trại hoặc KTV" columns={params => [
      { key: 'id', header: 'Mã báo cáo', render: id => '#' + id },
      { key: 'jobId', header: 'Công việc', render: id => '#' + id },
      { key: 'customerName', header: 'Khách hàng' }, { key: 'farmName', header: 'Trang trại', render: (value, row) => row.zoneExpansionId ? <>{value}<br /><small>Thuê cho khu vực mới</small></> : value },
      { key: 'technicianName', header: 'Kỹ thuật viên' },
      { key: 'tripId', header: 'Loại báo cáo', render: (id, row) => id == null ? 'Lịch sử' : row.fieldComplete ? 'Hoàn chỉnh' : 'Từng phần' },
      { key: 'revision', header: 'Phiên bản', render: (value, row) => row.tripNumber == null ? value : value + ' · Chuyến ' + row.tripNumber },
      { key: 'createdAt', header: 'Thời điểm gửi', render: time, sortable: true },
      { key: 'approved', header: 'Trạng thái', render: (value, row) => <><StatusBadge status={approval(value)} label={reports[approval(value)]} />
        {row.tripId == null && row.confirmedAt && <p>Đã xác nhận bàn giao</p>}</> },
      { key: 'action', header: 'Thao tác', render: (_, row) =>
        <Link className={button} to={withQuery(reportPath(row.jobId, row.id), params)}>Xem chi tiết</Link> },
    ]} />
}

function ReportNotification({ jobId, sentAt }) {
  const path = '/api/installation-jobs/' + jobId + '/field-work'
  const query = useApiQuery(path, signal => api.request(path, { signal, toast: false }))
  if (query.loading) return <ApiState {...query} />
  const matches = query.data?.reports?.filter(row => row.createdAt === sentAt)
  return <Navigate replace to={matches?.length === 1 ? reportPath(jobId, matches[0].id) : reportList + '?search=' + jobId} />
}

export function InstallationAcceptanceAdminListPage() {
  return <AdminInstallationList title="Nghiệm thu" endpoint="/api/admin/installation-acceptances" groups={outcomes}
    placeholder="Mã công việc, lượt nghiệm thu, khách hàng hoặc trang trại" columns={params => [
      { key: 'jobId', header: 'Công việc', render: id => '#' + id },
      { key: 'customerName', header: 'Khách hàng' }, { key: 'farmName', header: 'Trang trại', render: (value, row) => row.zoneExpansionId ? <>{value}<br /><small>Thuê cho khu vực mới</small></> : value },
      { key: 'id', header: 'Lượt nghiệm thu', render: (id, row) => '#' + id + ' · Báo cáo phiên bản ' + row.reportRevision },
      { key: 'openedAt', header: 'Gửi nghiệm thu', render: time },
      { key: 'outcome', header: 'Trạng thái', render: value => <StatusBadge status={value} label={outcomes[value]} /> },
      { key: 'resolution', header: 'Xử lý phản ánh', render: (value, row) => row.outcome === 'Disputed' ? modes[value] ?? 'Chưa xử lý' : '—' },
      { key: 'action', header: 'Thao tác', render: (_, row) => {
        const detail = new URLSearchParams(params)
        detail.set('round', row.id)
        return <Link className={button} to={withQuery(acceptanceList + '/' + row.jobId, detail)}>Xem chi tiết</Link>
      } },
    ]} />
}

export function InstallationReportAdminDetailPage() {
  const { jobId, reportId } = useParams()
  const [params] = useSearchParams()
  const path = reportApi + '/' + jobId + '/' + reportId
  const meta = useApiQuery(path, signal => api.request(path, { signal }))
  const jobPath = '/api/installation-jobs/' + jobId
  const legacy = meta.data?.tripId == null
  const job = useApiQuery(jobPath, signal => api.request(jobPath, { signal }), Boolean(meta.data) && legacy)
  return <SectionCard className="admin-installation-report">
    <PageHeader title={'Báo cáo lắp đặt #' + reportId}
      breadcrumbs={[{ to: withQuery(reportList, params), label: 'Báo cáo lắp đặt' }]}
      actions={legacy && <Link className={button} to={'/app/installation-jobs/' + jobId}>Xem công việc lắp đặt</Link>} />
    <ApiState vietnamese {...meta} />
    {meta.data && (legacy ? <>
      <p role="status">Báo cáo cũ chưa có bản chụp vị trí và số đo thiết bị.</p>
      <ApiState vietnamese {...job} />
      {job.data && <InstallationReports key={reportId} job={job.data} reportId={reportId} canReview
        onUpdated={job.replaceData} reportLink={id => withQuery(reportPath(jobId, id), params)} />}
    </> : <FieldReportDetail key={reportId} path={jobPath + '/field-work'} technicianName={meta.data.technicianName?.trim()} {...{ jobId, reportId, params }} />)}
  </SectionCard>
}

function FieldReportDetail({ path, jobId, reportId, params, technicianName }) {
  const [reportParams, setReportParams] = useSearchParams()
  const sections = [['progress', 'Tiến độ'], ['devices', 'Thiết bị'], ['tests', 'Kết quả kiểm thử'], ['reports', 'Báo cáo']]
  const area = sections.some(([key]) => key === reportParams.get('view')) ? reportParams.get('view') : 'reports'
  const view = useApiQuery(path, signal => api.request(path, { signal }))
  const detailPath = path + '/reports/' + reportId
  const detail = useApiQuery(detailPath, signal => api.request(detailPath, { signal }))
  const [decision, setDecision] = useState(null)
  const [reason, setReason] = useState('')
  const [pending, setPending] = useState(false)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const row = String(detail.data?.report?.id) === reportId ? detail.data : null
  const current = view.data
  const canReview = current?.canReview && current.status === 'REPORT_SUBMITTED' &&
    current.reports[0]?.id === row?.report.id && row?.report.status === 'PENDING'

  function requestChanges() {
    setReason('')
    setError('')
    setDecision({ revision: current.revision })
  }
  async function review(accept) {
    if (!canReview || pending || (accept ? row.actualGeometry?.changesAgreedScope : !decision || !reason.trim())) return
    setPending(true); setError('')
    try {
      await api.request(path + '/reports/review', { method: 'POST', retry: false, toast: false, body: {
        reportId: row.report.id, expectedRevision: accept ? current.revision : decision.revision, accept, reason: accept ? '' : reason.trim(),
      } })
      setNotice(accept ? 'Đã duyệt báo cáo.' : 'Đã trả lại báo cáo để chỉnh sửa.')
      setDecision(null); view.reload(); detail.reload()
    } catch (err) {
      setError(err.message)
      if (err.status === 409) { setDecision(null); view.reload(); detail.reload() }
    } finally { setPending(false) }
  }
  return <>
    <ApiState vietnamese {...view} /><ApiState vietnamese {...detail} />
    {notice && <p role="status">{notice}</p>}
    {error && <p role="alert">{error}</p>}
    {row && <><div className="admin-report-heading">
      <div><h2>{row.farmName || 'Trang trại'}</h2><p>Nhiệm vụ #{jobId} · Phiên bản {row.report.revision}</p></div>
      <div><p>Kỹ thuật viên</p><strong>{technicianName || 'Chưa có tên'}</strong></div>
      <StatusBadge status={row.report.status} label={reports[row.report.status]} />
      <Link className={button} to={'/app/installation-jobs/' + jobId}>Xem công việc lắp đặt</Link>
    </div>
    <nav className="app-ui installation-work-nav" aria-label="Nội dung báo cáo">
      {sections.map(([key, text]) => <button type="button" key={key} className={button}
        aria-current={key === area ? 'page' : undefined} onClick={() => setReportParams(previous => {
          const next = new URLSearchParams(previous)
          next.set('view', key)
          return next
        })}>{text}</button>)}
    </nav><section aria-label={sections.find(([key]) => key === area)?.[1]}>
      <FieldReportContent data={row} technicianName={technicianName} serverTime={current?.serverTime ?? row.report.createdAt} area={area} />
      {area === 'progress' && current?.trips.find(trip => trip.id === row.trip.id)?.returnedAt &&
        <p>Đã xác nhận về trụ sở {time(current.trips.find(trip => trip.id === row.trip.id).returnedAt)}</p>}
      {area === 'reports' && canReview && (decision ? <form className="management-form" onSubmit={event => { event.preventDefault(); review(false) }}>
        <label>Lý do yêu cầu chỉnh sửa
          <textarea value={reason} onChange={event => setReason(event.target.value)} maxLength={2000} required disabled={pending} />
        </label>
        <div className="app-ui-actions">
          <button className={button} type="button" onClick={() => setDecision(null)} disabled={pending}>Hủy</button>
          <button className={button + ' app-ui-button--primary'} disabled={pending || !reason.trim()}>Xác nhận</button>
        </div>
      </form> : <div className="app-ui-actions">
        <button className={button + ' app-ui-button--primary'} type="button" disabled={pending || row.actualGeometry?.changesAgreedScope}
          onClick={() => review(true)}>{pending ? 'Đang xử lý…' : row.report.complete ? 'Duyệt kỹ thuật' : 'Xác nhận và xử lý bổ sung'}</button>
        <button className={button} type="button" disabled={pending} onClick={requestChanges}>Yêu cầu chỉnh sửa</button>
      </div>)}
    </section></>}
    {current?.reports.length > 0 && <section className="admin-report-history"><h2>Lịch sử phiên bản</h2><ReportVersionList rows={current.reports}
      action={record => String(record.id) === reportId ? <span aria-current="page">Đang xem</span> :
        <Link className={button} to={withQuery(reportPath(jobId, record.id), params)}>Xem phiên bản</Link>} /></section>}
  </>
}
