import { measurementLabels } from '../../installations/api/installationHardware'

export const root = '/api/admin/inventory'

export const statusLabels = { Available: 'Khả dụng', Damaged: 'Lỗi · Chờ kiểm tra', Retired: 'Ngừng sử dụng', Issued: 'Đã xuất kho', WaitingRepair: 'Chờ sửa chữa' }

export const statusLabel = value => statusLabels[value] ?? Object.values(statusLabels)[value] ?? '—'

export const pageSize = 10

export const measurementsList = json => {
  try {
    const values = JSON.parse(json ?? '[]')
    return Array.isArray(values) ? values.filter(value => typeof value === 'string' && value.trim()) : []
  } catch { return [] }
}

export const measurementsText = json => measurementsList(json).map(code => measurementLabels[code] ?? code).join(' · ') || '—'

export const stockCurrency = new Intl.NumberFormat('vi-VN', { style: 'currency', currency: 'VND' })
