import { displayStatus } from '../../../shared/utils/vietnamese.js'
import { Link, Navigate, useLocation, useParams, useSearchParams } from 'react-router-dom'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { useAuth } from '../../../app/providers/AuthContext'
import { DataTable, PageHeader, StatusBadge, TablePagination } from '../../../shared/ui'
import { displayTime } from '../../../shared/utils/display'
import { positiveRouteNumber } from '../../../shared/utils/routeParams'
import { listPath } from '../constants/serviceJobPath.js'
import { ServiceJobDetail } from '../components/ServiceJobDetail.jsx'

export default function ServiceJobsPage() {
  const { id } = useParams()
  const [params, setParams] = useSearchParams()
  const { state } = useLocation()
  const { user, activeRole } = useAuth()
  const page = positiveRouteNumber(params.get('page'), 1)
  const suffix = page > 1 ? '?page=' + page : ''
  const list = { to: listPath + suffix, label: 'Danh sách công việc dịch vụ' }
  const rawId = id ?? params.get('jobId')
  if (rawId === null) return <ServiceJobList page={page} suffix={suffix} onPageChange={next => setParams(next > 1 ? { page: next } : {})} />
  const jobId = positiveRouteNumber(rawId)
  if (!jobId) return <><PageHeader title="Công việc dịch vụ" breadcrumbs={[list]} /><p role="alert">Mã công việc dịch vụ không hợp lệ.</p></>
  if (!id) return <Navigate replace to={listPath + '/' + jobId + suffix} state={state} />
  return <ServiceJobDetail key={`${user?.id}:${activeRole}:${jobId}`} jobId={jobId} parent={state?.serviceJobParent ?? list} />
}

function ServiceJobList({ page, suffix, onPageChange }) {
  const query = useApiQuery(`service-jobs:${page}`, signal => api.request('/api/service-jobs', { query: { page }, signal }))
  return <><PageHeader title="Bảo trì và sửa chữa" description="Lịch sửa chữa và bảo trì được phân công." />
    <DataTable caption="Bảo trì và sửa chữa" rows={query.data?.items ?? []} loading={query.loading}
      error={query.error?.message} errorAction={<button type="button" onClick={query.reload}>Thử lại</button>}
      emptyState={<p>{page > 1 ? <>Trang này chưa có công việc dịch vụ. <Link to={listPath}>Về trang đầu</Link></> : 'Chưa có công việc dịch vụ.'}</p>} columns={[
        { key: 'id', header: 'Công việc' }, { key: 'deviceCode', header: 'Thiết bị' }, { key: 'type', header: 'Loại', render: displayStatus },
        { key: 'scheduledAt', header: 'Lịch hẹn', render: displayTime }, { key: 'status', header: 'Trạng thái', render: value => <StatusBadge status={value} /> },
        { key: 'action', header: 'Thao tác', render: (_, row) => <Link to={listPath + '/' + row.id + suffix}>Mở công việc dịch vụ #{row.id}</Link> },
      ]} footer={query.data?.pagination.totalItems > 0 && <TablePagination {...query.data.pagination} page={page} onPageChange={onPageChange}
        disabled={query.loading} label="Phân trang công việc dịch vụ" />} />
  </>
}
