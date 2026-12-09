import { Link, useSearchParams } from 'react-router-dom'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import ApiState from '../../../shared/components/ApiState'
import { DataTable, TablePagination } from '../../../shared/ui'
import { displayStatus } from '../../../shared/utils/vietnamese'
import { displayTime } from '../../../shared/utils/display'
import { positiveRouteNumber } from '../../../shared/utils/routeParams'

export default function MaintenanceHistory({ scheduleId }) {
  const [params, setParams] = useSearchParams()
  const page = positiveRouteNumber(params.get('historyPage'), 1)
  const parent = { to: '/app/maintenance-schedules?' + params, label: 'Lịch bảo trì #' + scheduleId }
  function setPage(next) {
    const updated = new URLSearchParams(params)
    if (next > 1) updated.set('historyPage', next)
    else updated.delete('historyPage')
    setParams(updated)
  }
  const query = useApiQuery(`maintenance-history:${scheduleId}:${page}`, signal => api.request(`/api/maintenance-schedules/${scheduleId}/occurrences`, { query: { page }, signal }))
  return <section aria-label="Lịch sử bảo trì"><h3>Công việc bảo trì đã tạo</h3>
    <ApiState loading={query.loading} error={query.error} reload={query.reload} />
    <DataTable caption="Lịch sử công việc bảo trì" rows={query.data?.items ?? []} loading={query.loading} columns={[
      { key: 'jobId', header: 'Công việc dịch vụ', render: value => value
        ? <Link to={`/app/service-jobs/${value}`} state={{ serviceJobParent: parent }}>{value}</Link> : 'Nhắc bảo dưỡng' },
      { key: 'deviceCode', header: 'Thiết bị' }, { key: 'dueAt', header: 'Ngày đến hạn', render: displayTime },
      { key: 'createdAt', header: 'Đã tạo', render: displayTime }, { key: 'policy', header: 'Chính sách đã ghi nhận' }, { key: 'status', header: 'Trạng thái công việc', render: displayStatus },
    ]} footer={(query.data?.pagination?.totalItems ?? 0) > 0 && <TablePagination page={page} totalPages={query.data?.pagination?.totalPages} pageSize={query.data?.pagination?.pageSize} totalItems={query.data?.pagination?.totalItems} onPageChange={setPage} disabled={query.loading} label="Phân trang lịch sử bảo trì" />} />
  </section>
}
