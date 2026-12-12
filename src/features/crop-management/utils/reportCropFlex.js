import { validRentalMonths } from '../../consultations/utils/surveySubmission.js'

export const cropFlexLabels = {
  NONE: 'Không đăng ký CropFlex', BASIC: 'CropFlex Basic',
  STANDARD: 'CropFlex Standard', PREMIUM: 'CropFlex Premium',
}
export const paidCropFlex = choice => Boolean(choice && choice.packageCode !== 'NONE')
export const cropFlexPercent = value => (value / 100).toLocaleString('vi-VN', { maximumFractionDigits: 2 }) + '%'

const safeMoney = amount => Number.isSafeInteger(amount) && amount >= 0
const max = BigInt(Number.MAX_SAFE_INTEGER)
const toMoney = amount => amount <= max ? Number(amount) : null

export function sumRentalMoney(values) {
  if (!values.every(safeMoney)) return null
  return toMoney(values.reduce((total, amount) => total + BigInt(amount), 0n))
}

export function rentalAmount(items, months) {
  const duration = Number(months ?? 0)
  if (!safeMoney(duration)) return null
  let total = 0n
  for (const { quantity, monthlyRentVnd } of items) {
    if (!safeMoney(quantity) || !safeMoney(monthlyRentVnd)) return null
    total += BigInt(quantity) * BigInt(monthlyRentVnd)
  }
  return toMoney(total * BigInt(duration))
}

export function draftRentalAmount(zone) {
  const items = zone.deviceRecommendations ?? []
  const expansion = zone.expansionTerm
  if (!expansion && zone.rentalMonths != null && zone.rentalMonths !== "" && !validRentalMonths(zone.rentalMonths)) return null
  const monthly = rentalAmount(items, 1)
  const rental = expansion && monthly != null
    ? toMoney((BigInt(monthly) * BigInt(expansion.numerator) + BigInt(Math.floor(expansion.denominator / 2))) / BigInt(expansion.denominator))
    : rentalAmount(items, zone.rentalMonths ?? 0)
  return rental
}
