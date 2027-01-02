import test from 'node:test'
import assert from 'node:assert/strict'
import { calendarRows, rowsForDay } from '../src/features/installations/utils/technicianCalendar.js'
import { isSupplementPending, supplementLabels } from '../src/features/installations/utils/supplementStatus.js'

test('calendar displays every Vietnam day of a trip and does not duplicate the current job', () => {
  const rows = calendarRows({ fieldTrips: [
    { id: 42, key: 'trip:1', type: 'INSTALLATION', tripStartAt: '2027-01-10T01:00:00Z', tripEndAt: '2027-01-11T04:00:00Z' },
    { id: 42, key: 'proposal:2', type: 'INSTALLATION', status: 'waitingStock', tripStartAt: '2027-01-12T01:00:00Z', tripEndAt: '2027-01-12T10:00:00Z' },
  ], installations: [{ id: 42, hasFieldTrip: true }], services: [
    { id: 9, scheduledAt: '2027-01-13T00:00:00Z', endAt: '2027-01-13T02:00:00Z' },
  ] })
  assert.equal(rows.length, 3)
  assert.equal(rowsForDay(rows, '2027-01-10')[0].key, 'trip:1')
  assert.equal(rowsForDay(rows, '2027-01-11')[0].key, 'trip:1')
  assert.equal(rowsForDay(rows, '2027-01-12')[0].status, 'waitingStock')
  assert.equal(rowsForDay(rows, '2027-01-13')[0].key, 'service:9')
  assert.deepEqual(rowsForDay(rows, '2027-01-14'), [])
})

test('pending supplement states never label the old appointment as the next confirmed visit', () => {
  for (const status of ['pendingReview', 'waitingReturn', 'waitingStock', 'needsScheduling']) {
    assert.ok(isSupplementPending({ supplementStatus: status }))
    assert.ok(supplementLabels[status])
  }
  assert.equal(isSupplementPending({ status: 'READY_TO_TRAVEL', supplementStatus: 'confirmed' }), false)
  assert.deepEqual(calendarRows(null), [])
})
