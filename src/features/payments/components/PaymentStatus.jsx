import StatusBadge from '../../../shared/ui/StatusBadge'

const tones = new Map([
  ['SUCCEEDED', 'success'], ['CONFIRMED', 'success'],
  ['PENDING', 'warning'], ['EXPIRED', 'danger'],
])

export default function PaymentStatus({ status, label }) {
  return <StatusBadge status={status} label={label} paymentTone={tones.get(status)} />
}
