import { api } from '../../services/api'
import { useApiQuery } from '../../services/api/useApiQuery'
import { displayTime } from '../../utils/display'
import ApiState from './ApiState'
import { SectionCard } from './ui'

export default function ServiceIssueMovement({ movementId, job, requestId, line }) {
  const query = useApiQuery('service-issue-movement:' + movementId, signal => api.request('/api/admin/inventory/history', {
    query: { movementId, pageSize: 1 }, signal,
  }))
  const row = query.data?.items.find(item => item.id === movementId)
  return <SectionCard title={'Chứng từ xuất #' + movementId} description={`Phiếu vật tư #${requestId} · Công việc #${job.id}`}>
    <ApiState {...query} />
    {row && <div className="service-material-version"><p><strong>{line.title}</strong>{line.sku && ' · ' + line.sku}</p>
      <p>Serial: {row.deviceCode}</p><p>Người xuất: quản trị viên #{row.actorId} · {displayTime(row.createdAt)}</p>
      <p>{row.reason}</p></div>}
    {query.data && !row && <p role="alert">Không tìm thấy bút toán xuất kho.</p>}
  </SectionCard>
}
