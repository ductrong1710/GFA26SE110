import React from 'react'
import { afterEach, expect, test } from 'vitest'
import { cleanup, render, screen } from '@testing-library/react'
import MissionMonitoringMap from '../src/components/app/MissionMonitoringMap'
import { displayTime } from '../src/utils/display'

afterEach(cleanup)
const data = {
  uav: { model: 'DJI Tello', code: 'TELLO-1' },
  waypoints: [{ id: 1, localX: 2, localY: 3, actionType: 'MOVE' }],
  points: [], rows: [], progress: {},
}

test('keeps the local Tello route separate from historical aircraft GPS evidence', () => {
  const telemetry = { latitude: 10.123456, longitude: 106.123456, recordedAt: '2020-01-01T00:00:00Z' }
  render(<MissionMonitoringMap data={{ ...data, telemetry }} />)
  expect(screen.getByLabelText('Tello local route').textContent).toContain('forward 2 m, right 3 m')
  expect(screen.getByText('10.123456')).toBeTruthy()
  expect(screen.getByText('106.123456')).toBeTruthy()
  expect(screen.getByText(displayTime(telemetry.recordedAt))).toBeTruthy()
  expect(screen.getByText(/may be stale/)).toBeTruthy()
  expect(screen.queryByText(/Current UAV location|GPS connected|GPS fix valid/i)).toBeNull()
})

test.each([null, { latitude: null, longitude: null }, { latitude: 10, longitude: null }, { latitude: 91, longitude: 106 }, { latitude: 10, longitude: Infinity }])('does not fabricate missing or invalid aircraft coordinates: %j', telemetry => {
  render(<MissionMonitoringMap data={{ ...data, telemetry }} />)
  expect(screen.getByText('No aircraft GPS coordinates in the latest telemetry.')).toBeTruthy()
  expect(screen.queryByText('Latitude')).toBeNull()
})

test('zero coordinates are valid evidence without claiming current position', () => {
  render(<MissionMonitoringMap data={{ ...data, telemetry: { latitude: 0, longitude: 0 } }} />)
  expect(screen.getAllByText('0')).toHaveLength(2)
  expect(screen.getByText('Not available')).toBeTruthy()
})

test('geographic map labels an old marker as last recorded, never current', () => {
  render(<MissionMonitoringMap data={{ ...data, uav: { model: 'Other' }, waypoints: [], telemetry: { latitude: 10, longitude: 106, recordedAt: '2020-01-01T00:00:00Z' } }} />)
  expect(screen.getByText('Last recorded UAV location · May be stale')).toBeTruthy()
  expect(screen.queryByText(/Current UAV location/)).toBeNull()
})
