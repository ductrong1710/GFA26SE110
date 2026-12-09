import test from 'node:test'
import assert from 'node:assert/strict'
import { emptyMissionPlan, validateMissionPlan, planFromMission, availableGateways } from '../src/features/missions/api/planning.js'
import { missionRequest, missionView } from '../src/shared/api/adapters.js'
import { allowedMissionStatuses } from '../src/features/monitoring/api/monitoring.js'

const rental = { farmId: 1, status: 'ACTIVE', startAt: '2020-01-01T00:00:00Z', endAt: '2099-01-01T00:00:00Z' }
const state = { uavs: [], missions: [], gateways: [{ id: 4, gatewayType: 'UAV_GATEWAY', isActive: true, uavId: 99, rental }],
  sensorNodes: [{ id: 2, zoneId: 3, isActive: true }, { id: 5, zoneId: 6, isActive: true }] }
const workspace = { farms: [{ id: 1 }], zones: [{ id: 3, farmId: 1 }, { id: 6, farmId: 1 }, { id: 7, farmId: 9 }] }
const plan = () => ({ ...emptyMissionPlan(), executionMode: 'GROUND_COLLECTION', name: 'Ground collection', farmId: 1,
  zoneId: 3, gatewayId: 4, sensorIds: [2], scheduledLocal: '2090-01-01T10:00', scheduledEndLocal: '2090-01-01T11:00' })

test('ground planning requires assigned targets and rental gateway without aircraft or waypoints', () => {
  assert.deepEqual(validateMissionPlan(plan(), state, workspace).flat(), [])
  assert.deepEqual(availableGateways(state, 1, null, null, 'GROUND_COLLECTION').map(g => g.id), [4])
  assert.deepEqual(availableGateways(state, 1, null, null), [])
  const request = missionRequest({ ...plan(), uavId: 99 }, { model: 'DJI Tello' })
  assert.equal(request.executionMode, 'GROUND_COLLECTION')
  assert.equal(request.uavId, null)
  assert.deepEqual(request.waypoints, [])
  assert.equal(request.targetAssignments, null)
  assert.deepEqual(request.sensorNodeIds, [2])
  assert.equal(request.scheduledStartAt, '2090-01-01T03:00:00.000Z')
  assert.equal(request.zoneId, 3)
})

test('ground validation rejects missing targets, invalid scope, stale rental, busy gateway and invalid schedule', () => {
  for (const edit of [p => p.sensorIds = [], p => p.sensorIds = [2, 2], p => p.sensorIds = [5], p => p.zoneId = 7,
    p => p.gatewayId = 90, p => p.scheduledLocal = '', p => p.scheduledEndLocal = '2090-01-01T09:00',
    p => p.scheduledEndLocal = '2020-01-01T10:00', p => p.executionMode = 'UNKNOWN']) {
    const value = plan(); edit(value)
    assert.ok(validateMissionPlan(value, state, workspace).flat().length)
  }
  for (const gateway of [{ ...state.gateways[0], isActive: false }, { ...state.gateways[0], gatewayType: 'SENSOR_GATEWAY' },
    { ...state.gateways[0], rental: { ...rental, farmId: 9 } }, { ...state.gateways[0], rental: { ...rental, endAt: '2021-01-01T00:00:00Z' } }])
    assert.ok(validateMissionPlan(plan(), { ...state, gateways: [gateway] }, workspace).flat().length)
  assert.ok(validateMissionPlan(plan(), { ...state, missions: [{ id: 8, gatewayId: 4, status: 'RUNNING' }] }, workspace).flat().length)
})

test('mode defaults and draft resume preserve compatibility and ground cannot manually start or complete', () => {
  assert.equal(emptyMissionPlan().executionMode, 'UAV_FLIGHT')
  assert.equal(missionView({ id: 1 }).executionMode, 'UAV_FLIGHT')
  const resumed = planFromMission({ id: 4, name: 'Ground', executionMode: 'GROUND_COLLECTION', farm: { id: 1 },
    gateway: { id: 4 }, targets: [{ sensorNodeId: 2 }], waypoints: [] })
  assert.equal(resumed.executionMode, 'GROUND_COLLECTION')
  assert.deepEqual(resumed.sensorIds, [2])
  assert.deepEqual(resumed.waypoints, [])
  for (const status of ['PENDING', 'SCHEDULED', 'RUNNING']) assert.deepEqual(allowedMissionStatuses({ executionMode: 'GROUND_COLLECTION', status }, state), ['CANCELLED'])
  assert.deepEqual(allowedMissionStatuses({ executionMode: 'GROUND_COLLECTION', status: 'COMPLETED' }, state), [])
  assert.deepEqual(allowedMissionStatuses({ status: 'SCHEDULED' }, state), ['RUNNING', 'CANCELLED'])
  assert.ok(validateMissionPlan({ ...plan(), executionMode: 'UAV_FLIGHT' }, state, workspace).flat().length)
})

test('ground scheduling rejects past and current starts even when the end is in the future', t => {
  t.mock.method(Date, 'now', () => Date.parse('2090-01-01T03:00:00Z'))
  for (const scheduledLocal of ['2090-01-01T09:59', '2090-01-01T10:00']) {
    const errors = validateMissionPlan({ ...plan(), scheduledLocal }, state, workspace)
    assert.equal(errors[7].length, 1)
    assert.match(errors[7][0], /giờ bắt đầu phải ở tương lai/)
  }
  assert.deepEqual(validateMissionPlan({ ...plan(), scheduledLocal: '2090-01-01T10:01' }, state, workspace).flat(), [])
})
