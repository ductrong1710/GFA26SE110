import { Link } from 'react-router-dom'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { SectionCard } from '../../../shared/ui'
import { formatVnd } from '../../../shared/utils/display'
import { endpoint, pagePath } from '../utils/rentalSupplement.js'

export function RentalSupplementLinks({ contractId }) {
  const result = useApiQuery('contract-rental-supplements:' + contractId,
    signal => api.request(endpoint + '/contract/' + contractId, { signal }), Boolean(contractId))
  if (!result.data?.length) return null
  return <SectionCard title="Thiết bị thuê bổ sung">
    {result.data.map(row => <div key={row.id}>
      <p><Link to={pagePath + '/' + row.id}>Phiếu thuê bổ sung #{row.id}</Link> · {formatVnd(row.finalQuote.price.rent.amountVnd)}</p>
      <ul>{row.finalQuote.price.devices.map(device => <li key={device.serialId}>{device.name} · số sê-ri {device.serial}</li>)}</ul>
    </div>)}
  </SectionCard>
}
