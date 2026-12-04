const maximum = BigInt(Number.MAX_SAFE_INTEGER)

export function readCropFlexTerms(values) {
  function basisPoints(value) {
    const match = /^(\d{1,3})(?:[.,](\d{1,2}))?$/.exec(String(value))
    if (!match) return 0
    return Number(match[1]) * 100 + Number((match[2] ?? '').padEnd(2, '0'))
  }
  return {
    packageRateBps: basisPoints(values.packageRateBps),
    supportRateBps: basisPoints(values.supportRateBps),
    supportMultiplier: /^\d+$/.test(String(values.supportMultiplier)) ? Number(values.supportMultiplier) : 0,
  }
}

export function cropFlexEnrollment(rentalTotal, terms) {
  if (!Number.isSafeInteger(rentalTotal) || rentalTotal < 0 ||
    !Number.isInteger(terms.packageRateBps) || terms.packageRateBps < 1 || terms.packageRateBps > 10000 ||
    !Number.isInteger(terms.supportRateBps) || terms.supportRateBps < 1 || terms.supportRateBps > 10000 ||
    !Number.isInteger(terms.supportMultiplier) || terms.supportMultiplier < 1 || terms.supportMultiplier > 2147483647) {
    throw new RangeError('Dữ liệu CropFlex không hợp lệ.')
  }
  const rental = BigInt(rentalTotal)
  const fee = (rental * BigInt(terms.packageRateBps) + 5000n) / 10000n
  const limit = fee * BigInt(terms.supportMultiplier)
  const total = rental + fee
  if (limit > maximum || total > maximum) throw new RangeError('Số tiền CropFlex vượt giới hạn hệ thống.')
  return { packageFee: Number(fee), supportLimit: Number(limit), zoneTotal: Number(total) }
}
