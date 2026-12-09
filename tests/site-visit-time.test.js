import assert from 'node:assert/strict'
import test from 'node:test'
import {
  actualDuration,
  appointmentCountdown,
  arrivalTiming,
  departureTone,
  formatDaysClock,
  formatElapsed,
  formatEstimatedDuration,
} from '../src/features/consultations/utils/siteVisitTime.js'

test('formats stored route duration in seconds without padded zero units or rounding', () => {
  assert.equal(formatEstimatedDuration(2312), '38 phút 32 giây')
  assert.equal(formatEstimatedDuration(8130), '2 giờ 15 phút 30 giây')
  assert.equal(formatEstimatedDuration(3600), '1 giờ')
  assert.equal(formatEstimatedDuration(60), '1 phút')
  assert.equal(formatEstimatedDuration(0), '0 giây')
  assert.equal(formatEstimatedDuration(38.25), '38,25 giây')
  assert.equal(formatEstimatedDuration(null), '—')
})

test('formats countdowns below and above one day, due time, and overdue time', () => {
  const appointment = Date.parse('2026-11-28T17:31:00Z')
  assert.deepEqual(appointmentCountdown(appointment, appointment - 2 * 86400_000), {
    state: 'remaining', text: '2 ngày 00:00:00', difference: 2 * 86400_000,
  })
  assert.equal(appointmentCountdown(appointment, appointment - 59 * 60_000).text, '00:59:00')
  assert.equal(appointmentCountdown(appointment, appointment - 500).state, 'due')
  assert.equal(appointmentCountdown(appointment, appointment + 1000).state, 'overdue')
  assert.equal(appointmentCountdown(appointment, appointment + 25 * 3600_000).text, '1 ngày 01:00:00')
  assert.equal(formatDaysClock(26 * 3600), '1 ngày 02:00:00')
})

test('shows departure warning only before departure and late state after the appointment', () => {
  const appointment = 1_000_000
  assert.equal(departureTone(appointment, appointment - 3600_000, 1800, 'WAITING_DEPARTURE'), 'normal')
  assert.equal(departureTone(appointment, appointment - 1800_000, 1800, 'WAITING_DEPARTURE'), 'warning')
  assert.equal(departureTone(appointment, appointment + 2000, 1800, 'WAITING_DEPARTURE'), 'late')
  assert.equal(departureTone(appointment, appointment - 1000, 1800, 'TRAVELING'), 'normal')
})

test('uses stored arrival and work timestamps for fixed results and elapsed durations', () => {
  const appointment = 1_000_000
  assert.equal(arrivalTiming(appointment - 3661_000, appointment), 'Đến sớm 1 giờ 1 phút 1 giây')
  assert.equal(arrivalTiming(appointment + 7384_000, appointment), 'Đến muộn 2 giờ 3 phút 4 giây')
  assert.equal(arrivalTiming(appointment, appointment), 'Đến đúng giờ')
  assert.equal(actualDuration(appointment, appointment + 8130_000), '02:15:30')
  assert.equal(actualDuration(null, appointment), '—')
  assert.equal(formatElapsed(26 * 3600_000), '26:00:00')
})
