import { test } from 'node:test'
import assert from 'node:assert/strict'
import { draftRentalAmount, rentalAmount, sumRentalMoney } from '../src/features/consultations/utils/reportRentalMoney.js'

const items = [{ monthlyRentVnd: 25000, quantity: 10 }, { monthlyRentVnd: 30000, quantity: 5 }]
test('quotes each rental duration independently of retired fields', () => {
  const rentals = [3, 6, 9, 12].map(rentalMonths => draftRentalAmount({
    rentalMonths, deviceRecommendations: items, cropFlex: { packageCode: 'STANDARD' },
  }))
  assert.deepEqual(rentals, [1200000, 2400000, 3600000, 4800000])
  assert.equal(sumRentalMoney(rentals), 12000000)
})

test('rounds proportional Zone rent and rejects overflow', () => {
  assert.equal(draftRentalAmount({ deviceRecommendations: [{ monthlyRentVnd: 101, quantity: 1 }],
    expansionTerm: { numerator: 1, denominator: 2 } }), 51)
  assert.equal(rentalAmount([{ monthlyRentVnd: Number.MAX_SAFE_INTEGER, quantity: 2 }], 1), null)
  assert.equal(sumRentalMoney([1, Number.MAX_SAFE_INTEGER]), null)
})
