import { useState } from 'react'
import { Link } from 'react-router-dom'
import { api } from '../../services/api'
import { useApiQuery } from '../../services/api/useApiQuery'
import ApiState from './ApiState'
import { DataTable, TablePagination } from './ui'
import { displayTime } from '../../utils/display'

export default function MaintenanceHistory({ scheduleId }) {
  const [page, setPage] = useState(1)
  const query = useApiQuery(`maintenance-history:${scheduleId}:${page}`, signal => api.request(`/api/maintenance-schedules/${scheduleId}/occurrences`, { query: { page }, signal }))
  return <section aria-label="Lịch sử công việc bảo trì"><h3>Công việc bảo trì đã tạo</h3>
    <ApiState loading={query.loading} error={query.error} reload={query.reload} />
    <DataTable caption="Lịch sử công việc bảo trì" rows={query.data?.items ?? []} loading={query.loading} columns={[
      { key: 'jobId', header: "Công việc dịch vụ", render: value => <Link to={`/app/service-jobs?jobId=${value}`}>{value}</Link> },
      { key: 'deviceCode', header: "Thiết bị" }, { key: 'dueAt', header: "Ngày đến hạn", render: displayTime },
      { key: 'createdAt', header: "Đã tạo", render: displayTime }, { key: 'policy', header: "Chính sách đã ghi nhận" }, { key: 'status', header: "Trạng thái công việc" },
    ]} footer={(query.data?.pagination?.totalItems ?? 0) > 0 && <TablePagination page={page} totalPages={query.data?.pagination?.totalPages} pageSize={query.data?.pagination?.pageSize} totalItems={query.data?.pagination?.totalItems} onPageChange={setPage} disabled={query.loading} label="Phân trang lịch sử bảo trì" />} />
  </section>
}
