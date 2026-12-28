import { cleanup, fireEvent, render, screen, within } from '@testing-library/react'
import { afterEach, expect, it, vi } from 'vitest'
import InstallationBoundaryEditor, { InstallationBoundarySummary } from '../src/features/installations/components/InstallationBoundaries'
import { manualPointsToGeoJson } from '../src/shared/utils/geo'

vi.mock('../src/features/farms/components/FarmZoneMap', () => ({
  default: ({ reference, nodes }) => <div>{reference ? 'Có lớp AE' : 'Ẩn lớp AE'} · {nodes.map(node => node.serial).join(', ')}</div>,
}))
vi.mock('../src/shared/components/BoundaryEditorMap', () => ({ default: () => <p>Công cụ vẽ</p> }))
afterEach(() => { cleanup(); vi.unstubAllGlobals() })

const boundary = manualPointsToGeoJson([
  { latitude: 10, longitude: 106 }, { latitude: 10, longitude: 106.01 }, { latitude: 10.01, longitude: 106.01 },
])
const zone = { id: 8, name: 'Zone xoài', boundary, surveyAreaM2: 12000 }
const survey = { farmId: 4, farmName: 'Vườn mẫu', boundary, areaM2: 25000, zones: [zone] }
const shape = { boundary, method: 'SURVEY_CONFIRMED', confirmedOnSite: true, areaM2: 15000 }
const initial = { surveyGeometry: survey, devices: [] }

it('shows one coordinate table at a time and switches precision without changing the original points', () => {
  const geometry = { farm: shape, zones: [{ zoneId: zone.id, shape: { ...shape, areaM2: 12000 } }] }
  render(<InstallationBoundarySummary survey={survey} geometry={geometry} showMap={false} />)
  const table = screen.getByRole('table', { name: 'Đối chiếu tọa độ' })
  expect(table.closest('details')).toBeNull()
  expect(within(table).getAllByText('10.0000000').length).toBeGreaterThan(0)
  expect(screen.getByText('1,5 ha')).toBeTruthy()
  fireEvent.click(screen.getByRole('button', { name: 'Xem đủ chữ số' }))
  expect(within(table).getAllByText('106.01').length).toBeGreaterThan(0)
  fireEvent.click(screen.getByRole('button', { name: zone.name }))
  expect(screen.getByText('1,2 ha')).toBeTruthy()
  expect(screen.queryByText('1,5 ha')).toBeNull()
  expect(screen.getAllByRole('table')).toHaveLength(1)
  expect(screen.getAllByText('Giữ nguyên')).toHaveLength(3)
})

it('requires explicit on-site confirmation and can save a farm-only draft', () => {
  const onSave = vi.fn()
  render(<InstallationBoundaryEditor view={initial} onSave={onSave} />)
  const zones = screen.getByLabelText('Ranh giới cần thiết lập')
  expect(zones.options[1].disabled).toBe(true)
  fireEvent.change(screen.getByLabelText('Phương thức thiết lập'), { target: { value: 'SURVEY_CONFIRMED' } })
  const save = screen.getByRole('button', { name: 'Lưu nháp ranh giới' })
  expect(save.disabled).toBe(true)
  fireEvent.click(screen.getByRole('checkbox', { name: /đã kiểm tra và xác nhận ranh giới/ }))
  expect(zones.options[1].disabled).toBe(false)
  fireEvent.click(save)
  expect(onSave).toHaveBeenCalledWith(expect.objectContaining({ farmId: 4, zones: [], farm:
    expect.objectContaining({ method: 'SURVEY_CONFIRMED', confirmedOnSite: true, boundary }) }))
})

it('B133 remeasures saved B13 vertices and preserves them when switching and reopening', () => {
  vi.stubGlobal('isSecureContext', true)
  vi.stubGlobal('navigator', { geolocation: { getCurrentPosition: fn => fn({
    coords: { longitude: 106.009, latitude: 10.001, accuracy: 3 }, timestamp: Date.now(),
  }) } })
  const savedPoints = boundary.coordinates[0].slice(0, -1).map(([longitude, latitude], index) => ({
    id: 'AE-' + (index + 1), originPointId: 'AE-' + (index + 1), longitude, latitude, source: 'DRAWN',
  }))
  const readonly = { ...initial, surveyGeometry: { ...survey, farmReadOnly: true }, actualGeometry: {
    farmId: survey.farmId, farm: null, zones: [{ zoneId: zone.id, shape: {
      ...shape, method: 'GPS', points: savedPoints, confirmedOnSite: false,
    } }],
  } }
  const workspace = { current: {} }
  const onSave = vi.fn()
  const show = () => render(<InstallationBoundaryEditor view={readonly} workspace={workspace} onSave={onSave} />)
  const editor = show()
  expect(screen.getByLabelText('Ranh giới cần thiết lập').options).toHaveLength(1)
  const select = value => fireEvent.change(screen.getByLabelText('Phương thức thiết lập'), { target: { value } })
  select('GPS')
  expect(within(screen.getByRole('region', { name: 'Thu thập tọa độ thực địa' })).getAllByText(/Kế thừa từ AE/)).toHaveLength(3)
  const item = screen.getByText(/^P2 · /).closest('li')
  fireEvent.click(within(item).getByRole('button', { name: 'Đo lại' }))
  fireEvent.click(screen.getByRole('button', { name: 'Xác nhận điểm P2' }))
  select('SURVEY_EDITED')
  select('GPS')
  editor.unmount()
  show()
  fireEvent.click(screen.getByRole('checkbox', { name: /đã kiểm tra và xác nhận ranh giới/ }))
  fireEvent.click(screen.getByRole('button', { name: 'Lưu nháp ranh giới' }))
  const payload = onSave.mock.calls[0][0]
  expect(payload.farm).toBeNull()
  const points = payload.zones[0].shape.points
  expect(points).toHaveLength(3)
  expect(points[1]).toMatchObject({ originPointId: 'AE-2', source: 'GPS', longitude: 106.009, accuracy: 3 })
  expect(points[0]).toMatchObject({ originPointId: 'AE-1', source: 'DRAWN', longitude: 106 })
  expect(points[0].collectedAt).toBeUndefined()
  expect(points[2].originPointId).toBe('AE-3')
})

it('B133 compares added and deleted points by identity after reordering', () => {
  const actual = [{ latitude: 10.01, longitude: 106.01, id: 'new', source: 'GPS' },
    { latitude: 10.001, longitude: 106.009, id: 'AE-2', originPointId: 'AE-2', source: 'GPS' },
    { latitude: 10, longitude: 106, id: 'AE-1', originPointId: 'AE-1', source: 'DRAWN' }]
  const geometry = { farmId: 4, farm: null, zones: [{ zoneId: 8, shape: {
    boundary: manualPointsToGeoJson(actual), points: actual, confirmedOnSite: true,
  } }] }
  render(<InstallationBoundarySummary survey={{ ...survey, farmReadOnly: true }} geometry={geometry} />)
  expect(screen.getByText('Đã xóa').closest('tr').textContent).toContain('P3')
  expect(screen.getByText('Thêm mới').closest('tr').textContent).toContain('KTV P1')
  expect(screen.getByText('Thay đổi').closest('tr').textContent).toContain('P2')
  expect(screen.getByText('Giữ nguyên').closest('tr').textContent).toContain('P1')
})

it('loads saved geometry with existing assignments and an independent comparison layer', () => {
  const geometry = { farmId: 4, farm: shape, zones: [{ zoneId: 8, shape }], discrepancy: 'Đã đối chiếu' }
  const device = { serialId: 1, serial: 'KT-001', zoneId: 8, latitude: 10, longitude: 106 }
  const opened = render(<InstallationBoundaryEditor view={{ ...initial, actualGeometry: geometry }} onSave={vi.fn()} />)
  expect(screen.getByRole('checkbox', { name: /đã kiểm tra và xác nhận ranh giới/ }).checked).toBe(true)
  expect(screen.getByLabelText('Sai lệch so với khảo sát').value).toBe('Đã đối chiếu')
  opened.unmount()
  render(<InstallationBoundarySummary {...{ survey, geometry }} devices={[device]} />)
  expect(screen.getByText('Có lớp AE · KT-001')).toBeTruthy()
  fireEvent.click(screen.getByRole('checkbox', { name: /Ranh giới kỹ sư hoặc nông trại chính thức/ }))
  expect(screen.getByText('Ẩn lớp AE · KT-001')).toBeTruthy()
})

it.each([
  ['WITHIN', 'Trong giới hạn'],
  ['REVIEW', 'Cần kiểm tra và giải trình'],
  ['LARGE', 'Sai lệch lớn · Đo lại hoặc giải trình'],
])('shows server tolerance %s only for the saved shape', (tolerance, label) => {
  vi.stubGlobal('ResizeObserver', class { observe() {} disconnect() {} })
  const farm = { ...shape, comparison: { tolerance, metrics: { hausdorffDistanceMeters: tolerance === 'LARGE' ? 6 : 1.2, areaDifferencePercent: tolerance === 'REVIEW' ? 6.83 : 4 } } }
  const view = { ...initial, actualGeometry: { farm, zones: [] } }
  const onSave = vi.fn()
  const show = () => <InstallationBoundaryEditor view={view} workspaceLayout onSave={onSave} />
  const { rerender } = render(show())
  expect(screen.getByText(label)).toBeTruthy()
  if (tolerance === 'REVIEW') {
    expect(screen.getByText(/Ranh giới · 1,2 m .*đạt/)).toBeTruthy()
    expect(screen.getByText(/Chênh diện tích · 6,83% .*vượt/)).toBeTruthy()
  }
  fireEvent.click(screen.getByRole('button', { name: 'Lưu ranh giới' }))
  expect(onSave.mock.calls[0][0].farm).not.toHaveProperty('comparison')
  view.actualGeometry = { farm: { ...farm, boundary: null }, zones: [] }
  rerender(show())
  expect(screen.queryByText(label)).toBeNull()
})
