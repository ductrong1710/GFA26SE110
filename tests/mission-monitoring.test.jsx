import React from 'react'
import { afterEach, expect, test } from 'vitest'
import { cleanup, render, screen } from '@testing-library/react'
import MissionMonitoringMap from '../src/features/missions/components/MissionMonitoringMap'
import { displayTime } from '../src/shared/utils/display'

afterEach(cleanup)
const data = {
  uav: { model: 'DJI Tello', code: 'TELLO-1' },
  waypoints: [{ id: 1, localX: 2, localY: 3, actionType: 'MOVE' }],
  points: [], rows: [], progress: {},
}

test('keeps the local Tello route separate from historical aircraft GPS evidence', () => {
  const telemetry = { latitude: 10.123456, longitude: 106.123456, recordedAt: '2020-01-01T00:00:00Z' }
  render(<MissionMonitoringMap data={{ ...data, telemetry }} />)
  expect(screen.getByLabelText('Đường bay Tello theo tọa độ tương đối').textContent).toContain('tiến 2 m, sang phải 3 m')
  expect(screen.getByText('10.123456')).toBeTruthy()
  expect(screen.getByText('106.123456')).toBeTruthy()
  expect(screen.getByText(displayTime(telemetry.recordedAt))).toBeTruthy()
  expect(screen.getByText(/có thể đã cũ/)).toBeTruthy()
  expect(screen.queryByText(/Current Vị trí thiết bị bay|GPS connected|GPS fix valid/i)).toBeNull()
})

test.each([null, { latitude: null, longitude: null }, { latitude: 10, longitude: null }, { latitude: 91, longitude: 106 }, { latitude: 10, longitude: Infinity }])('does not fabricate missing or invalid aircraft coordinates: %j', telemetry => {
  render(<MissionMonitoringMap data={{ ...data, telemetry }} />)
  expect(screen.getByText('Dữ liệu gần nhất chưa có tọa độ GPS của thiết bị bay.')).toBeTruthy()
  expect(screen.queryByText('Vĩ độ')).toBeNull()
})

test('zero coordinates are valid evidence without claiming current position', () => {
  render(<MissionMonitoringMap data={{ ...data, telemetry: { latitude: 0, longitude: 0 } }} />)
  expect(screen.getAllByText('0')).toHaveLength(2)
  expect(screen.getByText('Không có dữ liệu')).toBeTruthy()
})

test('geographic map labels an old marker as last recorded, never current', () => {
  render(<MissionMonitoringMap data={{ ...data, uav: { model: 'Other' }, waypoints: [], telemetry: { latitude: 10, longitude: 106, recordedAt: '2020-01-01T00:00:00Z' } }} />)
  expect(screen.getByText('Vị trí ghi nhận gần nhất của thiết bị bay · Dữ liệu có thể đã cũ')).toBeTruthy()
  expect(screen.queryByText(/Current Vị trí thiết bị bay/)).toBeNull()
})
