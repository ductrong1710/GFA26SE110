import { cropFlexEnrollment } from './cropFlex.js'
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

export function selectCropFlex(packageCode, policy) {
  return packageCode === 'NONE' ? { packageCode } : {
    packageCode, policyVersionId: policy.policyVersionId, policyVersionCode: policy.policyVersionCode,
    previewTerms: policy[packageCode.toLowerCase()],
  }
}

export function reopenCropFlex(zone) {
  const snapshot = zone.cropFlexSnapshot
  if (!snapshot) return zone
  const { packageCode, policyVersionCode, packageRateBps, supportRateBps, supportMultiplier } = snapshot
  return { ...zone, cropFlexSnapshot: null, cropFlex: paidCropFlex(snapshot) ? {
    packageCode, policyVersionId: null, policyVersionCode, previewTerms: { packageRateBps, supportRateBps, supportMultiplier },
  } : { packageCode } }
}

export function cropFlexQuote(zone, choice = zone.cropFlex) {
  const items = zone.deviceRecommendations ?? []
  const expansion = zone.expansionTerm
  if (!expansion && zone.rentalMonths != null && zone.rentalMonths !== "" && !validRentalMonths(zone.rentalMonths)) return null
  const monthly = rentalAmount(items, 1)
  const rental = expansion && monthly != null
    ? toMoney((BigInt(monthly) * BigInt(expansion.numerator) + BigInt(Math.floor(expansion.denominator / 2))) / BigInt(expansion.denominator))
    : rentalAmount(items, zone.rentalMonths ?? 0)
  if (rental === null || rentalAmount(items, 1) === null) return null
  if (!paidCropFlex(choice)) return { enrollmentFeeVnd: 0, supportLimitVnd: 0, zoneTotalVnd: rental, rentalBaseVnd: rental }
  if (rental <= 0 || !expansion && !validRentalMonths(zone.rentalMonths) ||
    !items.every(item => item.publicContentId > 0 && item.quantity >= 1 && item.quantity <= 1000) || !choice.previewTerms) return null
  try {
    const { packageFee, supportLimit, zoneTotal } = cropFlexEnrollment(rental, choice.previewTerms)
    return { enrollmentFeeVnd: packageFee, supportLimitVnd: supportLimit, zoneTotalVnd: zoneTotal, rentalBaseVnd: rental }
  } catch (error) {
    if (!(error instanceof RangeError)) throw error
    return null
  }
}

export function validReportCropFlexPolicy(policy) {
  return Boolean(Number.isSafeInteger(policy?.policyVersionId) && policy.policyVersionId > 0 && policy.policyVersionCode &&
    ['basic', 'standard', 'premium'].every(key => {
      try { return Boolean(policy[key] && cropFlexEnrollment(0, policy[key])) } catch { return false }
    }))
}
