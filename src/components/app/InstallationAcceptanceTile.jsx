import { Link } from 'react-router-dom'
import { api } from '../../services/api'
import { useApiQuery } from '../../services/api/useApiQuery'
import { SectionCard } from './ui'

export default function InstallationAcceptanceTile({ farmId }) {
  const query = useApiQuery('pending-installation-acceptances:' + farmId,
    signal => api.get('/api/installation-acceptances', { farmId }, signal), Boolean(farmId), 15000)
  if (!query.data?.length) return null
  return <SectionCard title="Chờ nghiệm thu">
    <ul>{query.data.map(row => <li key={row.jobId}>
      Hồ sơ #{row.requestId} · {row.farmName} · <Link to={'/app/installation-jobs/' + row.jobId + '/acceptance'}>Xem kết quả lắp đặt</Link>
    </li>)}</ul>
  </SectionCard>
}
