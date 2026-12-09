import { test } from 'node:test'
import assert from 'node:assert/strict'
import { technicalFee } from '../src/features/service-jobs/utils/technicalFee.js'

test('technical fee matches the backend examples and rejects invalid totals', () => {
  const rates = [15000, 30000, 25000, 50000]
  for (const [quantities, expected] of [
    [[0, 0, 0, 0], 0], [[2, 0, 0, 0], 30000], [[0, 3, 0, 0], 90000],
    [[0, 0, 4, 0], 100000], [[0, 0, 0, 2], 100000], [[2, 3, 1, 1], 195000],
  ]) assert.equal(technicalFee(rates, quantities), expected)
  assert.equal(technicalFee(rates, [2, 3, 1, 1], true), 0)
  assert.equal(technicalFee([0, 0, 0, 0], [2, 3, 1, 1]), 0)
  for (const value of [-1, 0.5, Number.MAX_SAFE_INTEGER + 1]) {
    assert.throws(() => technicalFee(rates, [value, 0, 0, 0]), RangeError)
    assert.throws(() => technicalFee([value, 0, 0, 0], [1, 0, 0, 0]), RangeError)
  }
  assert.throws(() => technicalFee([Number.MAX_SAFE_INTEGER, 1], [1, 1]), RangeError)
  assert.throws(() => technicalFee([Number.MAX_SAFE_INTEGER], [2]), RangeError)
})
