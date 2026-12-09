import { useState } from 'react'
import { act, cleanup, fireEvent, render, screen, within } from '@testing-library/react'
import { afterEach, expect, it, vi } from 'vitest'
import FieldBoundaryEditor, { BoundaryPointList, boundaryLabel, boundaryVertices, orderedPoints } from '../src/shared/components/FieldBoundaryEditor'
import { isPolygonInsidePolygon, manualPointsToGeoJson } from '../src/shared/utils/geo'

afterEach(() => { cleanup(); vi.unstubAllGlobals(); vi.restoreAllMocks() })

function editor(initial = [], props = {}) {
  const finish = vi.fn()
  const busyChange = vi.fn()
  function Harness() {
    const [points, setPoints] = useState(() => orderedPoints(initial, "farm"))
    const [pending, setPending] = useState(null)
    return <FieldBoundaryEditor name="Trang trại" points={points} onChange={next => setPoints(orderedPoints(next, 'farm'))} shared={[]}
      pendingPoint={pending?.point} replacementPointId={pending?.replacementPointId} onPendingChange={setPending}
      onFinish={() => finish(points)} onCancel={() => {}} onBusyChange={busyChange} {...props} />
  }
  render(<Harness />)
  return finish
}

it('captures ordered GPS points only after each point is confirmed', () => {
  vi.stubGlobal('isSecureContext', true)
  const geo = { getCurrentPosition: vi.fn() }
  vi.stubGlobal('navigator', { ...navigator, geolocation: geo })
  const onPosition = vi.fn()
  const finish = editor([], { onPosition })
  const clickGps = () => fireEvent.click(screen.getByRole('button', { name: 'Thu thập tọa độ điểm P1' }))
  function capture(longitude, latitude, accuracy = 8) {
    clickGps()
    act(() => geo.getCurrentPosition.mock.lastCall[0]({ coords: { longitude, latitude, accuracy }, timestamp: 1000 }))
  }
  capture(106, 10)
  fireEvent.click(screen.getByRole('button', { name: 'Xác nhận điểm P1' }))
  expect(screen.getByText('Trang trại · 1 điểm')).toBeTruthy()
  fireEvent.click(screen.getByRole('button', { name: 'Thu thập tọa độ điểm P2' }))
  act(() => geo.getCurrentPosition.mock.lastCall[0]({ coords: { longitude: 106.001, latitude: 10, accuracy: 32 }, timestamp: 2000 }))
  expect(screen.queryByText(/Sai số cho phép/)).toBeNull()
  expect(screen.getByRole('button', { name: 'Xác nhận điểm P2' }).disabled).toBe(false)
  fireEvent.click(screen.getByRole('button', { name: 'Xác nhận điểm P2' }))
  fireEvent.click(screen.getByRole('button', { name: 'Thu thập tọa độ điểm P3' }))
  act(() => geo.getCurrentPosition.mock.lastCall[0]({ coords: { longitude: 106, latitude: 10.001, accuracy: 8 }, timestamp: 4000 }))
  fireEvent.click(screen.getByRole('button', { name: 'Xác nhận điểm P3' }))
  fireEvent.click(screen.getByRole('button', { name: 'Hoàn tất ranh giới' }))
  const points = finish.mock.lastCall[0]
  expect(points.map(point => point.longitude)).toEqual([106, 106.001, 106])
  expect(points[1]).toMatchObject({ source: 'GPS', accuracy: 32 })
  expect(boundaryLabel(manualPointsToGeoJson(points), points)).toBe('Thu thập bằng GPS')
})

it('keeps the point unconfirmed when browser location permission is denied', () => {
  vi.stubGlobal('isSecureContext', true)
  const getCurrentPosition = vi.fn((_, failure) => failure({ code: 1 }))
  vi.stubGlobal('navigator', { ...navigator, geolocation: { getCurrentPosition } })
  editor()
  const collect = screen.getByRole('button', { name: 'Thu thập tọa độ điểm P1' })
  fireEvent.click(collect)
  expect(screen.getByRole('alert').textContent).toContain('Quyền định vị bị từ chối')
  expect(screen.getByText('Trang trại · 0 điểm')).toBeTruthy()
  expect(collect.disabled).toBe(false)
})

it('previews an outside GPS point, allows confirmation, and releases loading on timeout', () => {
  vi.stubGlobal('isSecureContext', true)
  const geo = { getCurrentPosition: vi.fn() }
  vi.stubGlobal('navigator', { ...navigator, geolocation: geo })
  vi.useFakeTimers()
  try {
    const onPosition = vi.fn()
    const outsideChanges = vi.fn()
    editor([], { onPosition, acceptsPoint: () => false, onOutsideChange: outsideChanges })
    const collect = screen.getByRole('button', { name: 'Thu thập tọa độ điểm P1' })
    fireEvent.click(collect)
    const [success] = geo.getCurrentPosition.mock.lastCall
    act(() => success({ coords: { longitude: 106, latitude: 10, accuracy: 4 }, timestamp: 1000 }))
    expect(onPosition).toHaveBeenCalledOnce()
    expect(screen.getByText('Trang trại · 0 điểm')).toBeTruthy()
    expect(outsideChanges).toHaveBeenCalledWith(true)
    expect(screen.queryByRole('button', { name: 'Xác nhận điểm P1' }).disabled).toBe(false)
    fireEvent.click(screen.getByRole('button', { name: 'Xác nhận điểm P1' }))
    fireEvent.click(screen.getByRole('button', { name: 'Thu thập tọa độ điểm P2' }))
    const [late] = geo.getCurrentPosition.mock.lastCall
    act(() => vi.advanceTimersByTime(15000))
    expect(collect.disabled).toBe(false)
    expect(screen.getByRole('alert').textContent).toContain('Hết thời gian chờ')
    act(() => late({ coords: { longitude: 107, latitude: 11, accuracy: 4 }, timestamp: 2000 }))
    expect(onPosition).toHaveBeenCalledOnce()
  } finally { vi.useRealTimers() }
})

it('records manual provenance and marks edited coordinates as adjusted', () => {
  const finish = editor([
    { longitude: 106, latitude: 10, source: 'GPS', accuracy: 8 },
    { longitude: 106.001, latitude: 10, source: 'GPS', accuracy: 7 },
  ])
  fireEvent.click(screen.getByText('Nhập tọa độ thủ công và xem danh sách điểm'))
  fireEvent.change(screen.getByLabelText('Kinh độ'), { target: { value: '106' } })
  fireEvent.change(screen.getByLabelText('Vĩ độ'), { target: { value: '10.001' } })
  fireEvent.change(screen.getByLabelText('Nguồn đo hoặc giải trình'), { target: { value: 'Máy GNSS' } })
  fireEvent.click(screen.getByRole('checkbox'))
  fireEvent.click(screen.getByRole('button', { name: 'Thêm tọa độ' }))
  const rows = screen.getAllByRole('listitem')
  fireEvent.click(within(rows[0]).getByRole('button', { name: 'Chỉnh tọa độ' }))
  fireEvent.change(screen.getByLabelText('Kinh độ'), { target: { value: '105.999' } })
  fireEvent.click(screen.getByRole('button', { name: 'Cập nhật tọa độ' }))
  fireEvent.click(screen.getByRole('button', { name: 'Hoàn tất ranh giới' }))
  const points = finish.mock.lastCall[0]
  expect(points[0]).toMatchObject({ source: 'GPS', adjusted: true, longitude: 105.999, originalLongitude: 106, originalLatitude: 10, accuracy: 8, gpsAccuracy: 8 })
  expect(points[2]).toMatchObject({ source: 'MANUAL', note: 'Máy GNSS' })
  expect(points[2].accuracy).toBeUndefined()
})

it('keeps concave points in capture order and rejects crossing or outside boundaries', () => {
  const polygon = coordinates => manualPointsToGeoJson(coordinates.map(([longitude, latitude]) => ({ longitude, latitude })))
  const corners = [[106, 10], [107, 10], [107, 10.5], [106.5, 10.5], [106.5, 11], [106, 11]]
  expect(polygon(corners).coordinates[0]).toEqual([...corners, corners[0]])
  expect(() => polygon([[106, 10], [107, 11], [107, 10], [106, 11]])).toThrow()
  expect(isPolygonInsidePolygon(polygon([[106, 10], [106.4, 10], [106.4, 10.4]]), polygon(corners))).toBe(true)
  expect(isPolygonInsidePolygon(polygon([[106.6, 10.6], [106.9, 10.6], [106.9, 10.9]]), polygon(corners))).toBe(false)
})

it('reads confirmed geometry without duplicating closure or trusting stale metadata', () => {
  const points = [{ longitude: 106, latitude: 10, source: 'GPS' },
    { longitude: 106.01, latitude: 10, source: 'MANUAL' }, { longitude: 106, latitude: 10.01, source: 'DRAWN' }]
  const boundary = manualPointsToGeoJson(points)
  expect(boundaryVertices(boundary, points)).toEqual(points)
  expect(boundaryLabel(boundary, points)).toBe('Kết hợp nhiều phương thức')
  expect(boundaryLabel(boundary, null)).toBe('Chưa xác định phương thức')
  expect(boundaryVertices(boundary, [{ ...points[0], latitude: 12 }, ...points.slice(1)])[0]).toEqual({ longitude: 106, latitude: 10 })
  render(<BoundaryPointList shape={{ boundary, fieldPoints: null, boundaryMethod: 'DRAWN' }} />)
  expect(screen.getByText('Xem danh sách điểm (3 điểm)')).toBeTruthy()
  expect(screen.getAllByText('Vẽ trên bản đồ')).toHaveLength(3)
})

it('replaces only the selected point by ID and resequences after reordering and deletion', () => {
  vi.stubGlobal('isSecureContext', true)
  const geo = { getCurrentPosition: vi.fn() }
  vi.stubGlobal('navigator', { ...navigator, geolocation: geo })
  const initial = [[106,10],[106.02,10],[106.02,10.02],[106.01,10.03],[106,10.02]].map(([longitude, latitude], index) =>
    ({ id: 'p' + index, longitude, latitude, source: 'MANUAL' }))
  const finish = editor(initial)
  const rows = () => screen.getAllByRole('listitem')
  fireEvent.click(within(rows()[2]).getByRole('button', { name: 'Đo lại' }))
  act(() => geo.getCurrentPosition.mock.lastCall[0]({ coords: { longitude: 106.021, latitude: 10.02, accuracy: 5 }, timestamp: 1000 }))
  fireEvent.click(screen.getByRole('button', { name: 'Xác nhận điểm P3' }))
  fireEvent.click(within(rows()[1]).getByRole('button', { name: 'Xóa điểm' }))
  fireEvent.click(within(rows()[2]).getByRole('button', { name: 'Lên' }))
  fireEvent.click(screen.getByRole('button', { name: 'Hoàn tất ranh giới' }))
  const points = finish.mock.lastCall[0]
  expect(points.map(point => [point.id, point.sequence])).toEqual([['p0', 1], ['p3', 2], ['p2', 3], ['p4', 4]])
  expect(points[2]).toMatchObject({ source: 'GPS', longitude: 106.021 })
})
