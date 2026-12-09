import { StatusBadge } from '../../../shared/ui'
import { requestStatus } from '../utils/rentalSupplement.js'

export const badge = row => <StatusBadge status={row.status} label={requestStatus(row)} />
