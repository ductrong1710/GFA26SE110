export function technicalFee(rates, quantities, initialInstallation = false) {
  if (rates.length !== quantities.length || [...rates, ...quantities].some(value => !Number.isSafeInteger(value) || value < 0)) {
    throw new RangeError('Đơn giá và số lượng phải là số nguyên không âm hợp lệ.')
  }
  if (initialInstallation) return 0
  const total = rates.reduce((sum, rate, index) => sum + BigInt(rate) * BigInt(quantities[index]), 0n)
  if (total > BigInt(Number.MAX_SAFE_INTEGER)) throw new RangeError('Tổng phí vượt giới hạn hệ thống.')
  return Number(total)
}
