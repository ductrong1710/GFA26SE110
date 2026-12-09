import assert from 'node:assert/strict'
import { test } from 'node:test'
import { cropFlexEnrollment, readCropFlexTerms } from '../src/features/crop-management/utils/cropFlex.js'

test('CropFlex preview uses the same exact enrollment cases as Backend', () => {
  for (const [rentalTotal, packageRateBps, supportMultiplier, packageFee, supportLimit, zoneTotal] of [
    [6000000, 500, 2, 300000, 600000, 6300000],
    [6000000, 1000, 3, 600000, 1800000, 6600000],
    [6000000, 1500, 3, 900000, 2700000, 6900000],
    [0, 500, 2, 0, 0, 0], [10, 500, 2, 1, 2, 11],
    [10000, 512, 2, 512, 1024, 10512], [8000000, 512, 2, 409600, 819200, 8409600],
  ]) {
    const terms = { packageRateBps, supportRateBps: 2000, supportMultiplier }
    assert.deepEqual(cropFlexEnrollment(rentalTotal, terms), { packageFee, supportLimit, zoneTotal })
  }
  const terms = readCropFlexTerms({ packageRateBps: '5,12', supportRateBps: '20.5', supportMultiplier: '2' })
  assert.deepEqual(terms, { packageRateBps: 512, supportRateBps: 2050, supportMultiplier: 2 })
  for (const value of ['5,123', 'NaN', 'Infinity', '1e1', '-5', '']) {
    const invalid = readCropFlexTerms({ packageRateBps: value, supportRateBps: '20', supportMultiplier: '2' })
    assert.throws(() => cropFlexEnrollment(10, invalid), RangeError)
  }
  assert.throws(() => cropFlexEnrollment(-1, terms), RangeError)
  assert.throws(() => cropFlexEnrollment(Number.MAX_SAFE_INTEGER, terms), RangeError)
})
