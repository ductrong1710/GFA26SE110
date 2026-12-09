import { Link, useLocation, useNavigate, useSearchParams } from 'react-router-dom'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { displayTime } from '../../../shared/utils/display'
import { positiveRouteNumber } from '../../../shared/utils/routeParams'
import ApiState from '../../../shared/components/ApiState'
import ServiceMaterialRequestForm from './ServiceMaterialRequestForm'
import ServiceMaterialReview from './ServiceMaterialReview'
import ServiceIssueMovement from './ServiceIssueMovement'
import { DataTable, PageHeader, SectionCard, TablePagination } from '../../../shared/ui'

const statuses = {
  QuantityPending: 'Chờ duyệt số lượng', QuantityReturned: 'Cần sửa số lượng',
  QuantityApproved: 'Đã giữ lượng · Chờ khai serial', IssuePending: 'Chờ duyệt xuất kho',
  IssueReturned: 'Đã giữ lượng · Cần khai lại serial', Issued: 'Đã xuất kho', Cancelled: 'Đã hủy',
}

export default function ServiceMaterialRequests({ job, parent, jobUrl, userId, admin = false }) {
  const [params] = useSearchParams()
  const { state } = useLocation()
  const navigate = useNavigate()
  const view = params.get('materials')
  const id = positiveRouteNumber(view)
  const page = positiveRouteNumber(params.get('materialPage'), 1)
  const path = `/api/service-jobs/${job.id}/material-requests`
  const active = ['IN_PROGRESS', 'REWORK'].includes(job.status)
  const canEdit = active && !admin
  const list = useApiQuery(path + ':' + page, signal => api.request(path, { query: { page }, signal }), view === 'list')
  const detail = useApiQuery(path + '/' + id, signal => api.request(path + '/' + id, { signal }), Boolean(id))
  function url(target, nextPage = page, movement = null) {
    const next = new URLSearchParams(params)
    next.set('materials', target)
    if (movement) next.set('movement', movement)
    else next.delete('movement')
    if (nextPage > 1) next.set('materialPage', nextPage)
    else next.delete('materialPage')
    return '?' + next
  }
  const crumbs = [parent, { to: jobUrl, label: 'Công việc #' + job.id, state }]
  if (view !== 'list') crumbs.push({ to: url('list'), label: 'Phiếu vật tư', state })
  const title = view === 'list' ? 'Phiếu vật tư' : view === 'new' ? 'Đề nghị vật tư' : id ? 'Phiếu vật tư #' + id : 'Phiếu không hợp lệ'
  const request = detail.data
  const latest = request?.versions.at(-1)
  if (admin && id && params.has('movement')) {
    const movementId = positiveRouteNumber(params.get('movement'))
    const line = request?.versions.flatMap(v => v.lines).find(l => l.serials.some(s => s.issueMovementId === movementId && movementId))
    return <><PageHeader title="Chứng từ xuất kho" breadcrumbs={[...crumbs, { to: url(id), label: title, state }]} />
      <ApiState {...detail} />
      {request && (line ? <ServiceIssueMovement movementId={movementId} job={job} requestId={id} line={line} />
        : <p role="alert">Chứng từ không thuộc phiếu vật tư này.</p>)}</>
  }
  const showReview = admin && active && ['QuantityPending', 'IssuePending'].includes(request?.status)
  const allowForm = canEdit && (view === 'new' || ['QuantityReturned', 'QuantityApproved', 'IssueReturned'].includes(request?.status))
  return <><PageHeader title={title} breadcrumbs={crumbs} />
    <SectionCard title={title} description={['Công việc #' + job.id, job.installedDevice?.farmName || 'Nông trại #' + job.farmId,
      job.installedDevice?.zoneName, job.deviceCode].filter(Boolean).join(' · ')}
      actions={view === 'list' && canEdit && <Link className="app-ui-button app-ui-button--primary" state={state} to={url('new')}>Lập phiếu</Link>}>
      {view === 'list' && <DataTable caption="Danh sách phiếu vật tư" rows={list.data?.items ?? []} loading={list.loading}
        error={list.error?.message} errorAction={<button type="button" onClick={list.reload}>Thử lại</button>}
        emptyState={<p>Chưa có phiếu vật tư trên trang này.</p>} columns={[
          { key: 'id', header: 'Phiếu', render: value => <Link to={url(value)} state={state}>Phiếu #{value}</Link> },
          { key: 'status', header: 'Trạng thái', render: value => statuses[value] ?? 'Chưa xác định' },
        ]} footer={list.data?.pagination?.totalPages > 1 && <TablePagination {...list.data.pagination} page={page}
          onPageChange={next => navigate(url('list', next), { state })} label="Phân trang phiếu vật tư" />} />}
      {id && <ApiState {...detail} />}
      {!id && !['new', 'list'].includes(view) && <p role="alert">Mã phiếu vật tư không hợp lệ.</p>}
      {view === 'new' && !canEdit && <p role="alert">{admin ? 'Chỉ kỹ thuật viên phụ trách được lập phiếu.' : 'Chỉ lập phiếu khi công việc đang thực hiện hoặc làm lại.'}</p>}
      {latest && <><p><strong>{statuses[request.status]}</strong> · Phiên bản {latest.version}</p>
        <MaterialVersion version={latest} movementUrl={admin && (movement => url(id, page, movement))} state={state} />
        {request.disposition && <p>{request.disposition.reason} · {displayTime(request.disposition.recordedAt)}</p>}
        {request.versions.length > 1 && <details><summary>Lịch sử phiếu ({request.versions.length - 1} bản trước)</summary>
          {request.versions.slice(0, -1).map(version => <section key={version.version}><h3>Phiên bản {version.version}</h3>
            <MaterialVersion version={version} movementUrl={admin && (movement => url(id, page, movement))} state={state} /></section>)}</details>}
        {showReview && <ServiceMaterialReview key={[userId, job.id, id, latest.version, request.status].join(':')} request={request}
          path={path + '/' + id} userId={userId} jobId={job.id} onSaved={detail.replaceData} reload={detail.reload} />}
        {!allowForm && !showReview && <button type="button" className="app-ui-button" onClick={detail.reload}>Cập nhật trạng thái</button>}
      </>}
      {allowForm && <ServiceMaterialRequestForm key={[userId, job.id, view, latest?.version, request?.status].join(':')}
        userId={userId} jobId={job.id} request={request} path={path} reload={detail.reload}
        onSaved={saved => id ? detail.replaceData(saved) : navigate(url(saved.id, 1), { replace: true, state })} />}
    </SectionCard>
  </>
}

function MaterialVersion({ version, movementUrl, state }) {
  return <div className="service-material-version"><p>{version.reason}</p>
    <p>KTV #{version.submittedById} · {displayTime(version.submittedAt)}</p>
    <ul>{version.lines.map(line => <li key={line.productId}>{line.title}{line.sku && ' · ' + line.sku} × {line.quantity}
      {line.serials?.length > 0 && <ul>{line.serials.map(s => <li key={s.id}>{s.serial}{s.releasedAt && ' · Đã giải phóng'}
        {movementUrl && s.issueMovementId && <> · <Link to={movementUrl(s.issueMovementId)} state={state}>Chứng từ xuất #{s.issueMovementId}</Link></>}</li>)}</ul>}</li>)}</ul>
    {[[version.quantityReview, 'số lượng'], [version.issueReview, 'xuất kho']].map(([review, stage]) => review &&
      <p key={stage}><strong>{review.approved ? 'Đã duyệt' : 'Đã trả'} {stage}</strong> · Quản trị viên #{review.reviewedById} · {displayTime(review.reviewedAt)}
        {review.reason && ' · ' + review.reason}</p>)}
  </div>
}
