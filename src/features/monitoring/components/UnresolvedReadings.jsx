import { useState } from 'react'
import { useAuth } from '../../../app/providers/AuthContext'
import { api } from '../../../shared/api/index'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { SectionCard, DataTable } from '../../../shared/ui'
import ApiState from '../../../shared/components/ApiState'
import { displayTime } from '../../../shared/utils/display'

export default function UnresolvedReadings({ nodeId }) {
  const { user, activeRole } = useAuth()
  const [page, setPage] = useState(1)
  const query = useApiQuery(`unresolved:${user.id}:${activeRole}:${nodeId}:${page}`,
    signal => api.get(`/api/sensor-nodes/${nodeId}/unresolved-records`, { page, pageSize: 20 }, signal))
  return <SectionCard title="Kết quả đo cần kiểm tra" description="Bản ghi gốc thiếu kết quả đo hoặc có thời gian chưa xác định, không nhất quán. Hệ thống lưu riêng các bản ghi này khỏi dữ liệu dùng cho biểu đồ và cảnh báo.">
    <ApiState {...query} />
    <DataTable caption="Bản ghi cảm biến được lưu riêng" rows={query.data?.items ?? []} columns={[
      { key: 'sourceRecordKey', header: 'Bản ghi' },
      { key: 'receivedAt', header: 'Thời điểm máy chủ nhận', render: displayTime },
      { key: 'payload', header: 'Dữ liệu gốc', render: payload => <details><summary>Xem bản ghi gốc</summary><pre>{JSON.stringify(payload, null, 2)}</pre></details> },
    ]} />
    <button className="app-ui-button" disabled={page === 1 || query.loading} onClick={() => setPage(page - 1)}>Trang trước</button>
    <span aria-live="polite"> Trang {page} </span>
    <button className="app-ui-button" disabled={query.loading || page >= (query.data?.pagination.totalPages ?? 0)} onClick={() => setPage(page + 1)}>Trang sau</button>
  </SectionCard>
}
