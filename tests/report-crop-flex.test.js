import { test } from 'node:test'
import assert from 'node:assert/strict'
import { cropFlexEnrollment } from '../src/features/crop-management/utils/cropFlex.js'
import { cropFlexQuote, rentalAmount, reopenCropFlex, selectCropFlex, sumRentalMoney } from '../src/features/crop-management/utils/reportCropFlex.js'

const policy = {
  policyVersionId: 1, policyVersionCode: 'CROPFLEX-1',
  basic: { packageRateBps: 500, supportRateBps: 2000, supportMultiplier: 2 },
  standard: { packageRateBps: 1000, supportRateBps: 5000, supportMultiplier: 3 },
  premium: { packageRateBps: 1500, supportRateBps: 10000, supportMultiplier: 3 },
}
const device = (monthlyRentVnd, quantity = 1) => ({ publicContentId: 1, quantity, monthlyRentVnd })
const zone = (rentalMonths, ...deviceRecommendations) => ({ rentalMonths, deviceRecommendations })
const quote = (item, code, version = policy) => cropFlexQuote(item, selectCropFlex(code, version))

test('quotes four choices and rounds the fee before multiplying the support limit', () => {
  const rental = zone(12, device(500000))
  for (const [code, fee, limit] of [['NONE', 0, 0], ['BASIC', 300000, 600000], ['STANDARD', 600000, 1800000], ['PREMIUM', 900000, 2700000]]) {
    assert.deepEqual(quote(rental, code), { rentalBaseVnd: 6000000, enrollmentFeeVnd: fee, supportLimitVnd: limit, zoneTotalVnd: 6000000 + fee })
  }
  assert.deepEqual(cropFlexEnrollment(100010, policy.basic), { packageFee: 5001, supportLimit: 10002, zoneTotal: 105011 })
  const fractionalRate = { ...policy, basic: { ...policy.basic, packageRateBps: 512 } }
  assert.equal(quote(rental, 'BASIC', fractionalRate).enrollmentFeeVnd, 307200)
})

test('uses independent rentals for duration, quantities, prices and total due', () => {
  const first = zone(12, device(25000, 10), device(30000, 5))
  assert.equal(rentalAmount(first.deviceRecommendations, 1), 400000)
  for (const months of [3, 6, 9, 12]) {
    assert.equal(quote({ ...first, rentalMonths: months }, 'STANDARD').enrollmentFeeVnd, 40000 * months)
  }
  assert.equal(quote(zone(12, device(26000, 11)), 'STANDARD').enrollmentFeeVnd, 343200)
  const quotes = [quote(first, 'STANDARD'), quote({ ...first, rentalMonths: 6 }, 'BASIC'), quote(zone(9, ...first.deviceRecommendations), 'NONE')]
  assert.equal(sumRentalMoney(quotes.map(item => item.rentalBaseVnd)), 10800000)
  assert.equal(sumRentalMoney(quotes.map(item => item.enrollmentFeeVnd)), 600000)
  assert.equal(sumRentalMoney(quotes.map(item => item.zoneTotalVnd)), 11400000)
})

test('rejects invalid operands and overflow with exact integer arithmetic', () => {
  for (const amount of [-1, .1, Infinity, NaN, Number.MAX_SAFE_INTEGER + 1]) assert.equal(rentalAmount([device(amount)], 3), null)
  assert.equal(rentalAmount([device(Number.MAX_SAFE_INTEGER)], 1), Number.MAX_SAFE_INTEGER)
  assert.equal(rentalAmount([device(Number.MAX_SAFE_INTEGER, 2)], 1), null)
  assert.equal(sumRentalMoney([1, Number.MAX_SAFE_INTEGER]), null)
  assert.equal(quote(zone(12, device(0)), 'PREMIUM'), null)
  assert.equal(quote(zone(0, device(500000)), 'PREMIUM'), null)
  assert.equal(quote(zone(3, device(3000000000000000)), 'PREMIUM'), null)
  const hugeLimit = { ...policy, basic: { ...policy.basic, supportMultiplier: 2147483647 } }
  assert.equal(quote(zone(3, device(1000000000)), 'BASIC', hugeLimit), null)
})

test('a returned revision retains the old quote and requires new confirmation', () => {
  const rental = zone(12, device(400000))
  const snapshot = { ...selectCropFlex('STANDARD', policy), ...policy.standard, ...quote(rental, 'STANDARD') }
  const reopened = reopenCropFlex({ ...rental, cropFlexSnapshot: snapshot })
  assert.equal(reopened.cropFlexSnapshot, null)
  assert.equal(reopened.cropFlex.policyVersionId, null)
  assert.equal(cropFlexQuote(reopened).enrollmentFeeVnd, 480000)
  const updated = { ...policy, policyVersionId: 2, policyVersionCode: 'CROPFLEX-2', standard: { ...policy.standard, packageRateBps: 1200 } }
  assert.equal(quote(reopened, 'STANDARD', updated).enrollmentFeeVnd, 576000)
  assert.equal(quote(reopened, 'STANDARD', updated).supportLimitVnd, 1728000)
  assert.equal(snapshot.enrollmentFeeVnd, 480000)
})

test('updates all paid CropFlex quotes for independent five- and seven-month zones', () => {
  const items = [device(25000), device(30000)]
  for (const [code, fees, limits] of [
    ['BASIC', [13750, 19250], [27500, 38500]],
    ['STANDARD', [27500, 38500], [82500, 115500]],
    ['PREMIUM', [41250, 57750], [123750, 173250]],
  ]) {
    const quotes = [5, 7].map(months => quote(zone(months, ...items), code))
    assert.deepEqual(quotes.map(q => q.rentalBaseVnd), [275000, 385000])
    assert.deepEqual(quotes.map(q => q.enrollmentFeeVnd), fees)
    assert.deepEqual(quotes.map(q => q.supportLimitVnd), limits)
    assert.equal(sumRentalMoney(quotes.map(q => q.zoneTotalVnd)), 660000 + fees[0] + fees[1])
  }
})
