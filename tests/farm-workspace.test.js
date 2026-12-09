import test from 'node:test'
import assert from 'node:assert/strict'
import { createFarmWorkspace, updateFarmWorkspace, getDeletionBlock } from '../src/data/mock/farmWorkspace.js'
import { getAdminDashboard } from '../src/data/mock/adminDashboard.js'
import { getFarmOwnerDashboard } from '../src/data/mock/farmOwnerDashboard.js'
import { resolveSelectedZone } from '../src/features/farms/utils/farmSelection.js'

const values = { name: 'Test Farm', description: 'New growing site', location: 'Can Tho', latitude: 10.1, longitude: 105.7, areaHectares: 4 }
const change = (state, operation, allowed = true) => updateFarmWorkspace(state, { ...operation, userId: 1 }, allowed)

test('deep-linked zone selection only resolves zones belonging to the displayed farm', () => {
  const zones = [{ id: 11, farmId: 1, name: 'Zone A' }, { id: 12, farmId: 1, name: 'Zone B' }]
  assert.equal(resolveSelectedZone(zones, null, '12', true), zones[1])
  assert.equal(resolveSelectedZone(zones, 11, '999', true), zones[0])
  assert.equal(resolveSelectedZone(zones, null, '22', true), zones[0])
  assert.equal(resolveSelectedZone(zones, null, null, false), zones[0])
  assert.equal(resolveSelectedZone([], null, '999', true), null)
})

test('geographic mock CRUD keeps boundaries and rejects farm shrink around existing zones', () => {
  const box = (x, y, size) => ({ type: 'Polygon', coordinates: [[[x, y], [x + size, y], [x + size, y + size], [x, y + size], [x, y]]] })
  let state = change(createFarmWorkspace(), { kind: 'farm', values: { ...values, boundary: box(106, 10, 1) } })
  const farm = state.farms.at(-1)
  state = change(state, { kind: 'zone', values: { ...values, farmId: farm.id, boundary: box(106.2, 10.2, 0.2) } })
  assert.equal(state.zones.at(-1).boundary.type, 'Polygon')
  assert.ok(state.zones.at(-1).areaHectares > 0)
  assert.throws(() => change(state, { kind: 'farm', id: farm.id, values: { ...values, boundary: box(106, 10, 0.1) } }), /(?:Ranh giới khu vực phải nằm hoàn toàn trong nông trại\.)/)
})

test('local CRUD preserves immutable fixtures and monotonically increasing identities', () => {
  const original = createFarmWorkspace()
  let state = change(original, { kind: 'farm', values })
  const farm = state.farms.at(-1)
  assert.equal(original.farms.length, 2)
  state = change(state, { kind: 'zone', values: { ...values, name: 'Test Zone', farmId: farm.id, boundarySummary: 'Northern field' } })
  const zoneId = state.zones.at(-1).id
  assert.equal(getFarmOwnerDashboard(farm.id, state).zones.length, 1)
  assert.equal(getFarmOwnerDashboard(farm.id, state).nodes.length, 0)
  assert.match(getDeletionBlock(state, 'farm', farm.id), /(?:Nông trại còn khu vực\. Hãy xóa các khu vực trống trước\.)/)
  state = change(state, { kind: 'farm', id: farm.id, values: { ...values, name: 'Renamed Farm' } })
  assert.equal(state.farms.at(-1).name, 'Renamed Farm')
  assert.equal(state.farms.at(-1).id, farm.id)
  state = change(state, { kind: 'zone', id: zoneId, remove: true })
  state = change(state, { kind: 'farm', id: farm.id, remove: true })
  state = change(state, { kind: 'farm', values })
  assert.ok(state.farms.at(-1).id > farm.id)
  assert.equal(state.activity.length, 6)
  assert.equal(createFarmWorkspace().farms.length, 2)
})

test('mutations reject read-only roles, invalid forms, and orphaning records', () => {
  const state = createFarmWorkspace()
  assert.throws(() => change(state, { kind: 'farm', values }, false), /(?:Chưa được cấp quyền vị trí\. Hãy cho phép trong cài đặt trình duyệt hoặc nhập tọa độ thủ công\.|Bạn không còn quyền quản lý khóa truy cập này\.|Bạn không có quyền quản lý nông trại và khu vực\.)/)
  assert.throws(() => change(state, { kind: 'zone', id: 1, remove: true }), /(?:Khu vực có cảm biến liên kết\. Gỡ hoặc chuyển cảm biến trước khi xóa khu vực\.)/)
  assert.throws(() => change(state, { kind: 'farm', id: 1, remove: true }), /(?:Nông trại còn khu vực\. Hãy xóa các khu vực trống trước\.)/)
  for (const invalid of [{ name: '  ' }, { latitude: 91 }, { longitude: '' }, { areaHectares: -1 }, { name: ' nông trại thung lũng xanh ' }]) {
    assert.throws(() => change(state, { kind: 'farm', values: { ...values, ...invalid } }))
  }
  assert.throws(() => change(state, { kind: 'zone', values: { ...values, farmId: 999 } }), /(?:Chọn nông trại đã có\.)/)
  assert.throws(() => change(state, { kind: 'farm', id: 999, values }), /(?:Bản ghi không còn tồn tại\.)/)
})

test('administrator indicators and activity derive from linked records and local edits', () => {
  let state = createFarmWorkspace()
  const dashboard = getAdminDashboard(state)
  assert.equal(dashboard.totalUsers, 5)
  assert.equal(dashboard.totalSensors, 15)
  assert.equal(dashboard.offlineDevices, 1)
  assert.equal(dashboard.openAlerts, 6)
  assert.equal(dashboard.activeMissions, 1)
  assert.equal(dashboard.pendingSync, 2)
  assert.ok(dashboard.criticalAlerts.every(({ severity, status }) => severity === 'CRITICAL' && status !== 'CLOSED'))
  state = change(state, { kind: 'farm', values })
  assert.equal(getAdminDashboard(state).farms.length, 3)
  assert.equal(getAdminDashboard(state).activity[0].title, 'Đã thêm nông trại')
  assert.equal(getAdminDashboard(state).activity[0].userName, 'Alex Nguyen')
})
