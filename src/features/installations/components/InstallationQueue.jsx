import { useState } from 'react'
import { Link } from 'react-router-dom'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { DataTable, TablePagination } from '../../../shared/ui'

const actions = {
  ALLOCATE: 'Chờ duyệt cấp phát', REPLACE: 'Đối soát tại kho',
  ASSIGN: 'Chưa phân công', REASSIGN: 'Cần phân công lại', QUANTITY: 'Chờ duyệt số lượng',
  ISSUE: 'Chờ bàn giao vật lý', REVIEW: 'Chờ duyệt báo cáo', DISPUTE: 'Khách hàng phản ánh',
  SCHEDULE: 'Cần xếp lịch bổ sung', RETURN: 'Còn serial cần đối soát',
}

function destination(row) {
  const job = '/app/installation-jobs/' + row.jobId
  switch (row.action) {
    case 'ASSIGN':
    case 'REASSIGN': return '/app/installation-requests/' + row.id
    case 'ALLOCATE':
    case 'REPLACE':
    case 'ISSUE':
    case 'QUANTITY': return '/app/inventory/stock-requests/' + row.reportId
    case 'REVIEW': return row.reportId ? '/app/installation-reports/' + row.jobId + '/' + row.reportId : job
    case 'DISPUTE': return job + '/acceptance'
    case 'RETURN': return job + '?work=devices'
    case 'SCHEDULE': return job + '?work=reports'
    default: return job
  }
}

export default function InstallationQueue() {
  const [page, setPage] = useState(1)
  const path = '/api/installation-jobs/pending-tasks'
  const query = useApiQuery(path + ':' + page, async signal => {
    const result = await api.request(path, { query: { page, pageSize: 5 }, signal })
    if (!signal.aborted && page > 1 && result.items.length === 0) setPage(1)
    return result
  }, true, 30000)
  const paging = query.data?.pagination
  if (!query.error && !query.data?.items?.length) return null
  return <section aria-label="Chờ quản trị viên xử lý">
    <h2>Việc cần xử lý{paging && ' (' + paging.totalItems + ')'}</h2>
    <DataTable vietnamese caption="Quyết định lắp đặt đang chờ" rows={query.data?.items ?? []}
      rowKey={row => [row.id, row.action, row.reportId].join(':')} loading={query.loading} error={query.error?.message}
      columns={[
        { key: 'farm', header: 'Nguồn', render: (farm, row) => <>{farm} · {row.jobId ? 'Công việc #' + row.jobId : 'Yêu cầu #' + row.id}</> },
        { key: 'technician', header: 'Kỹ thuật viên', render: value => value || 'Chưa phân công' },
        { key: 'action', header: 'Cần xử lý', render: (action, row) => <Link className="app-ui-button" to={destination(row)}>{actions[action]}</Link> },
      ]} footer={paging?.totalPages > 1 && <TablePagination {...paging} onPageChange={setPage} />} />
  </section>
}
