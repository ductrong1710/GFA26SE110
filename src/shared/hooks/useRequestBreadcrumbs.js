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

export function requestHistoryPath(type, params = new URLSearchParams()) {
  if (!Object.hasOwn(historyLabels, type)) return '/app/requests'
  const search = new URLSearchParams(params)
  search.delete('history')
  return '/app/requests/history/' + type + (search.size ? '?' + search : '')
}

export function useRequestBreadcrumbs() {
  const history = useLocation().state?.requestHistory
  const parents = [{ to: '/app/requests', label: 'Gửi yêu cầu' }]
  if (history) {
    const params = new URLSearchParams(history)
    const type = params.get('history')
    parents.push({ to: requestHistoryPath(type, params), label: requestHistoryLabel(type) })
  }
  return parents
}
