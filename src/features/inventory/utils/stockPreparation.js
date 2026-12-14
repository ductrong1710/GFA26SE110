export const stockReportLabels = {
  AllocationPending: 'Chờ duyệt cấp phát', Allocated: 'Đã cấp mã, chờ nhận thiết bị',
  AllocationRejected: 'Yêu cầu bị từ chối', PickupBlocked: 'Chờ đối soát tại kho', Discarded: 'Đã hủy',
  Draft: 'Bản nháp', Pending: 'Chờ duyệt xuất kho', Returned: 'Cần chỉnh sửa', Approved: 'Đã xuất kho',
  QuantityPending: 'Chờ duyệt số lượng', QuantityApproved: 'Đã duyệt số lượng', QuantityReturned: 'Cần sửa số lượng' }

export const status = value => stockReportLabels[value] ?? 'Chưa gửi'

export const fieldKey = (entry, index) => (entry.proposalLineId ?? 'spare-' + entry.typeId) + ':' + index

export function quantityRows(view, stockVerified) {
  const types = new Map(view.types.map(type => [type.id, type]))
  const requirements = Map.groupBy(view.requirements, line => line.typeId)
  return Array.from(requirements, ([id, lines]) => {
    const type = types.get(id)
    const available = stockVerified && Number.isSafeInteger(type?.available) && type.available >= 0 ? type.available : null
    return {
      id, lines, name: type?.name || lines[0].name, sku: type?.sku || lines[0].sku,
      main: lines.reduce((sum, line) => sum + line.quantity, 0),
      available, maximum: available == null ? null : Math.min(1000, available),
    }
  })
}

export function quantityError(row, entry) {
  const quantity = entry?.quantity ?? 0
  if (row.maximum == null) return 'Chưa xác định tồn kho'
  if (!Number.isSafeInteger(quantity) || quantity < 0 || quantity > row.maximum)
    return 'Điều chỉnh số lượng dự phòng về từ 0 đến ' + row.maximum + '.'
  return ''
}

export function allocationSummary(view, amounts) {
  const rows = quantityRows(view, true).map(row => {
    const type = view.types.find(item => item.id === row.id)
    const spare = amounts ? Number(amounts[row.id] || 0)
      : view.report?.spareQuantities?.find(item => item.typeId === row.id)?.quantity ?? 0
    const total = row.main + spare
    const missing = type?.allocatable == null ? null : Math.max(0, total - type.allocatable)
    return { ...row, type, spare, total, missing }
  })
  const sum = key => rows.reduce((n, row) => n + (row[key] ?? 0), 0)
  return { rows, main: sum('main'), spare: sum('spare'), total: sum('total'), missing: sum('missing'),
    unknown: !rows.length || rows.some(row => row.missing == null) }
}

export const stockScope = line => line.equipmentScope === 'FARM' ? 'Dùng chung toàn Farm' : line.zoneName || 'Zone chưa có tên'
