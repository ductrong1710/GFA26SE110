import { Link, useLocation } from 'react-router-dom'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { SectionCard } from '../../../shared/ui'
import { endpoint, zoneExpansionPath, statusLabels } from '../utils/zoneExpansion.js'

export function ZoneExpansionLinks({ farmId, contractId }) {
  const { search } = useLocation()
  const list = useApiQuery(endpoint + ':' + (farmId ?? '') + ':' + (contractId ?? ''),
    signal => api.get(endpoint, farmId ? { farmId } : { contractId }, signal))
  if (!list.data?.length) return null
  return <SectionCard title="Thuê cho khu vực mới"><ul>{list.data.map(row => <li key={row.id}>
    <Link to={zoneExpansionPath(row.id)} state={farmId ? { farmSearch: search } : undefined}>{row.zoneName} · Yêu cầu #{row.id}</Link>{' · '}{statusLabels[row.status]}
    {row.activatedAt && ' · Đã phát hành phụ lục'}
  </li>)}</ul></SectionCard>
}
