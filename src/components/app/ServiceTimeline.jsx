import { workflowText } from '../../utils/workflowText.js'
import { displayStatus } from '../../utils/vietnamese.js'
import { useState } from 'react'
import { api } from '../../services/api'
import { useApiQuery } from '../../services/api/useApiQuery'
import { displayTime } from '../../utils/display'
import { TablePagination } from './ui'
import ApiState from './ApiState'

export default function ServiceTimeline({ job }) {
  const [page, setPage] = useState(1)
  const query = useApiQuery(`service-history:${job.id}:${job.revision}:${page}`, signal => api.request(`/api/service-jobs/${job.id}/history`, { query: { page }, signal }))
  return <section aria-label="Lịch sử hoạt động dịch vụ"><h3>Lịch sử công việc</h3>
    <ApiState loading={query.loading} error={query.error} reload={query.reload} />
    {query.data?.items.length === 0 && <p>Chưa có hoạt động được ghi nhận.</p>}
    <ol>{query.data?.items.map(item => <li key={item.id}><strong>{displayStatus(item.action)}</strong> · {displayTime(item.createdAt)} · Người dùng #{item.userId}
      <p>{workflowText(item.note)}</p><p>Kỹ thuật viên #{item.technicianId ?? '—'} · Ngày giờ đi: {displayTime(item.departureAt)} · Đến: {displayTime(item.scheduledAt)} · Hoàn tất: {displayTime(item.scheduledEndAt)} · Về: {displayTime(item.returnAt)}</p>
    </li>)}</ol>
    {query.data?.pagination?.totalItems > 0 && <TablePagination page={page} {...query.data.pagination} onPageChange={setPage} disabled={query.loading} label="Phân trang lịch sử dịch vụ" />}
  </section>
}
