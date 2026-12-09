import { afterEach, expect, test, vi } from 'vitest'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { MemoryRouter, Outlet, Route, Routes } from 'react-router-dom'
import { AuthContext } from '../src/app/providers/AuthContext'
import { ROLES } from '../src/app/config/roles'
import { hasBackendPermission } from '../src/app/config/backendPermissions'
import ApiOperationsProvider from '../src/app/providers/ApiOperationsProvider'
import CreateMissionPage from '../src/features/missions/pages/CreateMissionPage'
import MissionDetailPage from '../src/features/missions/pages/MissionDetailPage'
import MissionsPage from '../src/features/missions/pages/MissionsPage'
import { api } from '../src/shared/api'

afterEach(() => { cleanup(); vi.restoreAllMocks() })
const workspace = { farms: [{ id: 1, name: 'Rice farm' }], zones: [{ id: 3, farmId: 1, name: 'North' }] }
const rental = { farmId: 1, status: 'ACTIVE', startAt: '2020-01-01T00:00:00Z', endAt: '2099-01-01T00:00:00Z' }
const mission = { id: 7, executionMode: 'GROUND_COLLECTION', name: 'Morning ground collection', farm: { id: 1, name: 'Rice farm' },
  gateway: { id: 4, name: 'Raspberry Pi' }, status: 'RUNNING', planRevision: 3,
  scheduledStartAt: '2090-01-01T03:00:00Z', scheduledEndAt: '2090-01-01T04:00:00Z', startedAt: '2090-01-01T03:01:00Z',
  targets: [{ id: 11, sensorNodeId: 2, status: 'COLLECTED' }, { id: 12, sensorNodeId: 5, status: 'FAILED' }], waypoints: [],
  progress: { totalTargets: 2, successfulTargets: 1, failedTargets: 1, skippedTargets: 0, pendingTargets: 0 },
  dataTransfer: { collectedRecords: 2, syncedRecords: 2, lastSyncedAt: '2090-01-01T03:02:00Z' } }
function mockApi({ list = true, status = 'RUNNING', syncStatus = 'PENDING' } = {}) {
  const current = { ...mission, status, dataTransfer: { ...mission.dataTransfer, syncStatus } }
  const page = items => ({ items, pagination: { totalPages: 1, pageSize: 100, totalItems: items.length } })
  const get = vi.spyOn(api, 'get').mockImplementation(async path => {
    if (path === '/api/uavs') return page([])
    if (path === '/api/gateways') return page([{ id: 4, code: 'PI-4', name: 'Raspberry Pi', gatewayType: 'UAV_GATEWAY', uavId: 99, isActive: true, rental }])
    if (path === '/api/sensor-nodes') return page([{ id: 2, deviceCode: 'ESP-2', name: 'Soil sensor', zoneId: 3, isActive: true, status: 'ONLINE' },
      { id: 5, deviceCode: 'ESP-5', name: 'Offline sensor', zoneId: 3, isActive: true, status: 'OFFLINE' }])
    if (path === '/api/missions') return page(list ? [current] : [])
    if (path === '/api/missions/7') return current
    if (path === '/api/missions/7/results') return { ...current }
    if (path === '/api/missions/7/waypoints') return []
    if (path === '/api/missions/7/logs') return page([{ id: 1, missionId: 7, logType: 'GROUND_FINISHED', message: 'Bộ thu hoàn tất đối soát dữ liệu và kết quả của mọi mục tiêu.', createdAt: current.startedAt }])
    if (path === '/api/missions/7/collection-attempts') return page([
      { id: 1, missionTargetId: 11, status: 'SUCCESS', attemptNo: 1, recordsReceived: 2, startedAt: current.startedAt, finishedAt: '2090-01-01T03:02:00Z' },
      { id: 2, missionTargetId: 12, status: 'TIMEOUT', attemptNo: 1, recordsReceived: 0, startedAt: current.startedAt, finishedAt: '2090-01-01T03:02:00Z', errorCode: 'NODE_TIMEOUT', errorMessage: 'Node did not respond' },
    ])
    if (path === '/api/sensor-readings') return page([{ id: 1, sensorNodeId: 2, channelCode: 'soilMoisture', value: 42, unit: '%', measuredAt: current.startedAt, isValid: true }])
    throw new Error(`Unexpected endpoint: ${path}`)
  })
  return { get, post: vi.spyOn(api, 'post').mockResolvedValue(current), request: vi.spyOn(api, 'request').mockResolvedValue(current) }
}
function show(path, role = ROLES.FARM_OWNER) {
  const auth = { user: { id: 1 }, activeRole: role, can: permission => hasBackendPermission(role, permission),
    canAny: permissions => permissions.some(permission => hasBackendPermission(role, permission)) }
  render(<AuthContext.Provider value={auth}><MemoryRouter initialEntries={[path]}><ApiOperationsProvider>
    <Routes><Route path="/app" element={<Outlet context={{ farmWorkspace: workspace }} />}>
      <Route path="missions/create" element={<CreateMissionPage />} />
      <Route path="missions/:id" element={<MissionDetailPage />} />
      <Route path="missions" element={<MissionsPage />} />
    </Route></Routes>
  </ApiOperationsProvider></MemoryRouter></AuthContext.Provider>)
}

test('owner creates a scheduled ground mission with real target identifiers and no flight plan', async () => {
  const { get, post, request } = mockApi({ list: false })
  show('/app/missions/create')
  fireEvent.click(screen.getByRole('radio', { name: 'Thu thập mặt đất' }))
  await screen.findByRole('option', { name: 'Rice farm' })
  fireEvent.change(screen.getByLabelText('Tên nhiệm vụ'), { target: { value: 'Morning ground collection' } })
  fireEvent.change(screen.getByLabelText('Nông trại'), { target: { value: '1' } })
  fireEvent.change(screen.getByLabelText('Khu vực thu thập'), { target: { value: '3' } })
  fireEvent.click(await screen.findByRole('checkbox', { name: 'Chọn ESP-2' }))
  fireEvent.change(screen.getByLabelText('Raspberry Pi / Gateway được phân công'), { target: { value: '4' } })
  fireEvent.change(screen.getByLabelText('Bắt đầu dự kiến'), { target: { value: '2090-01-01T10:00' } })
  fireEvent.change(screen.getByLabelText('Kết thúc dự kiến'), { target: { value: '2090-01-01T11:00' } })
  expect(screen.queryByLabelText('Thiết bị bay dự kiến')).toBeNull()
  expect(screen.queryByLabelText('Các bước lập kế hoạch bay')).toBeNull()
  fireEvent.submit(screen.getByRole('form', { name: 'Kế hoạch thu thập mặt đất' }))
  await waitFor(() => expect(request).toHaveBeenCalledWith('/api/missions', expect.objectContaining({ method: 'POST', body: expect.objectContaining({
    executionMode: 'GROUND_COLLECTION', farmId: 1, zoneId: 3, gatewayId: 4, uavId: null, sensorNodeIds: [2],
    waypoints: [], targetAssignments: null, scheduledStartAt: '2090-01-01T03:00:00.000Z', scheduledEndAt: '2090-01-01T04:00:00.000Z',
  }) })))
  await waitFor(() => expect(post).toHaveBeenCalledWith('/api/missions/7/schedule', { scheduledStartAt: '2090-01-01T03:00:00.000Z', scheduledEndAt: '2090-01-01T04:00:00.000Z' }))
  expect(await screen.findByText('Rice farm · Theo dõi nhiệm vụ thu thập mặt đất')).toBeTruthy()
  expect(get.mock.calls.some(([path]) => /telemetry|launch/.test(path))).toBe(false)
})

test.each(['SCHEDULED', 'RUNNING', 'COMPLETED', 'FAILED', 'CANCELLED'])('ground details show honest collection results without flight APIs or UI (%s)', async status => {
  const { get, post, request } = mockApi({ status })
  show('/app/missions/7', ROLES.ADMINISTRATOR)
  expect(await screen.findByText('Rice farm · Theo dõi nhiệm vụ thu thập mặt đất')).toBeTruthy()
  expect(screen.getByText('Thu thập mặt đất')).toBeTruthy()
  expect(screen.getByText('PI-4')).toBeTruthy()
  expect(screen.getByText('NODE_TIMEOUT')).toBeTruthy()
  expect(screen.getByText('Đã đối soát kết quả thu thập mặt đất')).toBeTruthy()
  expect(screen.queryByText(/UAV đã cất cánh|UAV đang bay|UAV đã hạ cánh/)).toBeNull()
  expect(within(screen.getByRole('table', { name: 'Kết quả đo của nhiệm vụ thu thập mặt đất' })).getByText('42 %')).toBeTruthy()
  expect(screen.getByRole('link', { name: 'Xem cảm biến #2' }).getAttribute('href')).toBe('/app/sensors/2')
  expect(screen.queryByText('Bản đồ nhiệm vụ bay')).toBeNull()
  expect(screen.queryByText('Dữ liệu bay đã ghi nhận')).toBeNull()
  expect(screen.queryByText('Pin thiết bị bay')).toBeNull()
  expect(screen.queryByRole('button', { name: 'Cập nhật trạng thái nhiệm vụ' })).toBeNull()
  expect(screen.queryByRole('button', { name: 'Xác nhận chuyến bay theo lịch' })).toBeNull()
  expect(get.mock.calls.some(([path]) => /telemetry|launch/.test(path))).toBe(false)
  expect(post).not.toHaveBeenCalled()
  expect(request).not.toHaveBeenCalled()
})

test.each([ROLES.ADMINISTRATOR, ROLES.AGRICULTURAL_ENGINEER, ROLES.TECHNICIAN])('ground mission list preserves creation permissions for %s', async role => {
  mockApi()
  show('/app/missions', role)
  await screen.findByText('Morning ground collection')
  expect(screen.queryByRole('button', { name: '+ Tạo nhiệm vụ thu thập' })).toBeNull()
})


test.each([
  ['PENDING', 'Đang chờ đồng bộ dữ liệu hoặc kết quả'],
  ['REJECTED', 'Máy chủ từ chối một phần dữ liệu hoặc kết quả'],
  ['ACKNOWLEDGED', 'Máy chủ đã xác nhận dữ liệu và kết quả'],
])('ground sync status uses the backend acknowledgement instead of equal record counts (%s)', async (syncStatus, label) => {
  mockApi({ syncStatus })
  show('/app/missions/7')
  expect(await screen.findByText(label)).toBeTruthy()
  expect(screen.getByText('Bản ghi nguồn riêng biệt đã được máy chủ xác nhận')).toBeTruthy()
})

test('ground submission does not create a mission without selected targets', async () => {
  const { post, request } = mockApi({ list: false })
  show('/app/missions/create')
  fireEvent.click(screen.getByRole('radio', { name: 'Thu thập mặt đất' }))
  await screen.findByRole('option', { name: 'Rice farm' })
  fireEvent.change(screen.getByLabelText('Tên nhiệm vụ'), { target: { value: 'Missing targets' } })
  fireEvent.change(screen.getByLabelText('Nông trại'), { target: { value: '1' } })
  fireEvent.change(screen.getByLabelText('Raspberry Pi / Gateway được phân công'), { target: { value: '4' } })
  fireEvent.change(screen.getByLabelText('Bắt đầu dự kiến'), { target: { value: '2090-01-01T10:00' } })
  fireEvent.change(screen.getByLabelText('Kết thúc dự kiến'), { target: { value: '2090-01-01T11:00' } })
  fireEvent.submit(screen.getByRole('form', { name: 'Kế hoạch thu thập mặt đất' }))
  expect(await screen.findByRole('alert')).toHaveProperty('textContent', 'Vui lòng chọn cảm biến cần thu thập.')
  expect(post).not.toHaveBeenCalled()
  expect(request).not.toHaveBeenCalled()
})
