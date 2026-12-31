import { getStatusMeta } from './uiState'
import '../styles/app-ui.css'

const paymentTones = new Map([
  ['PAID', 'success'], ['UNPAID', 'warning'], ['PENDING_PAYMENT', 'warning'],
  ['WAITING_BALANCE', 'warning'], ['AWAITINGPAYMENT', 'warning'],
  ['WAITINGSERVICEPAYMENT', 'warning'], ['WAITINGRENTALPAYMENT', 'warning'],
])

export default function StatusBadge({ status, label, tone, paymentTone, className = '', ...props }) {
  const meta = getStatusMeta(status)
  const payment = paymentTone ?? paymentTones.get(meta.status)
  return <span {...props} className={`app-ui app-ui-status-badge ${className}`}
    data-payment={payment} data-tone={payment ?? tone ?? meta.tone} data-status={meta.status}>
    <span className="app-ui-badge-dot" aria-hidden="true" />{label ?? meta.label}
  </span>
}
