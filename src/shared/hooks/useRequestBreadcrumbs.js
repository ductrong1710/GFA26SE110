import { useLocation } from 'react-router-dom'

export function useRequestBreadcrumbs() {
  const history = useLocation().state?.requestHistory
  const parents = [{ to: '/app/requests', label: 'Gửi yêu cầu' }]
  if (history) parents.push({ to: '/app/requests?' + history, label: 'Lịch sử yêu cầu' })
  return parents
}
