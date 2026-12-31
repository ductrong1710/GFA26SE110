import { useLocation } from 'react-router-dom'

const historyLabels = {
  equipment: 'Lịch sử thuê thêm thiết bị',
  expansion: 'Lịch sử thuê cho khu vực mới',
  incident: 'Lịch sử báo sự cố thiết bị',
  crop: 'Lịch sử hỗ trợ cây trồng',
}

export function requestHistoryLabel(type) {
  return Object.hasOwn(historyLabels, type) ? historyLabels[type] : 'Lịch sử yêu cầu'
}

export function useRequestBreadcrumbs() {
  const history = useLocation().state?.requestHistory
  const parents = [{ to: '/app/requests', label: 'Gửi yêu cầu' }]
  if (history) parents.push({ to: '/app/requests?' + history, label: requestHistoryLabel(new URLSearchParams(history).get('history')) })
  return parents
}
