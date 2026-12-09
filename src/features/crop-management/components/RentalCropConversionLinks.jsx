import { Link } from 'react-router-dom'
import ApiState from '../../../shared/components/ApiState'
import { SectionCard } from '../../../shared/ui'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { endpoint, statuses, cropConversionPath } from '../constants/cropConversion.js'

export function RentalCropConversionLinks({ contractId }) {
  const query = useApiQuery('contract-crop-conversions:' + contractId,
    signal => api.request(endpoint, { signal, query: { electronicRentalId: contractId } }), Boolean(contractId))
  if (!query.data?.length && !query.error) return null
  return <SectionCard title="Chuyển đổi cây trồng của hợp đồng">
    <ApiState vietnamese {...query} />
    <ul>{(query.data ?? []).map(row => <li key={row.id}>
      <Link to={cropConversionPath(row.id)}>Chuyển cây #{row.id} · {row.zone}</Link>
      {' · '}{row.requestedCrop} · {statuses[row.status] ?? 'Không xác định'}
    </li>)}</ul>
  </SectionCard>
}
