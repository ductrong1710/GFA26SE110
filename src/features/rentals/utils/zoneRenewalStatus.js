export function zoneRenewalStatus(endsAt) {
  const left = Date.parse(endsAt) - Date.now()
  return left <= 0 ? 'Hết hạn' : left <= 7 * 24 * 60 * 60 * 1000 ? 'Sắp hết hạn' : 'Còn hạn'
}
