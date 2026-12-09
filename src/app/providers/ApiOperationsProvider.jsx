import { useState } from 'react'
import { useLocation } from 'react-router-dom'
import { OperationsContext } from './OperationsContext'
import { useAuth } from './AuthContext'
import { useApiQuery } from '../../shared/hooks/useApiQuery'
import { listAll } from '../../shared/api/resources'
import { api } from '../../shared/api'
import { nodeView, gatewayView, missionView, equipmentRequest, missionRequest } from '../../shared/api/adapters'
import { emptyMissionPlan, planFromMission, validateMissionPlan, isGroundMission } from '../../features/missions/api/planning'
import { GATEWAY_LABELS, UAV_GATEWAY } from '../../shared/api/selectors'

const empty = { sensorNodes: [], uavs: [], gateways: [], missions: [], missionTargets: [], missionWaypoints: [], missionLogs: [], collectionAttempts: [], telemetry: [], syncBatches: [], sensorChannels: [], sensorTypes: [], latestReadings: [], readings: [] }
export default function ApiOperationsProvider({ children }) {
  const { pathname, search } = useLocation()
  const { user, activeRole } = useAuth()
  const sensorId = pathname.match(/^\/app\/sensors\/(\d+)$/)?.[1]
  const missionId = pathname.match(/^\/app\/missions\/(\d+)$/)?.[1]
  const category = pathname.includes('/sensors') ? 'sensors' : pathname.includes('/devices') ? 'devices' : pathname.includes('/missions') ? 'missions' : pathname.includes('/farms') ? 'farms' : 'none'
  const filterType = new URLSearchParams(search).get('gatewayType')
  const gatewayType = pathname === '/app/missions/create' ? UAV_GATEWAY : category === 'devices' && Object.hasOwn(GATEWAY_LABELS, filterType) ? filterType : undefined
  const query = useApiQuery(`operations:${user?.id}:${activeRole}:${category}:${sensorId ?? ''}:${missionId ?? ''}:${gatewayType ?? ''}`, async signal => {
    const state = { ...empty }
    if (['sensors', 'farms', 'missions'].includes(category)) state.sensorNodes = (await listAll('/api/sensor-nodes', {}, signal)).map(nodeView)
    if (['devices', 'missions'].includes(category)) {
      const [uavs, gateways, missions] = await Promise.all([listAll('/api/uavs', {}, signal), listAll('/api/gateways', { gatewayType }, signal), listAll('/api/missions', {}, signal)])
      Object.assign(state, { uavs, gateways: gateways.map(gatewayView), missions: missions.map(missionView) })
    }
    if (sensorId) {
      const [node, channels, types] = await Promise.all([api.get(`/api/sensor-nodes/${sensorId}`, {}, signal), listAll(`/api/sensor-nodes/${sensorId}/channels`, {}, signal), listAll('/api/sensor-types', {}, signal)])
      state.sensorNodes = state.sensorNodes.filter(n => n.id !== node.id).concat(nodeView(node))
      Object.assign(state, { sensorChannels: channels, sensorTypes: types })
    }
    if (missionId) {
      const m = await api.get(`/api/missions/${missionId}`, {}, signal)
      const ground = isGroundMission(m)
      const [results, waypoints, logs, attempts, telemetry, latestTelemetry, readings] = await Promise.all([ api.get(`/api/missions/${missionId}/results`, {}, signal), api.get(`/api/missions/${missionId}/waypoints`, {}, signal), listAll(`/api/missions/${missionId}/logs`, {}, signal), listAll(`/api/missions/${missionId}/collection-attempts`, {}, signal), ground ? [] : listAll(`/api/missions/${missionId}/telemetry`, {}, signal), ground ? null : api.get(`/api/missions/${missionId}/telemetry/latest`, {}, signal).catch(e => { if (e.status === 404) return null; throw e }), listAll('/api/sensor-readings', { missionId }, signal)])
      state.missions = state.missions.filter(x => x.id !== m.id).concat(missionView(m))
      Object.assign(state, { results, missionTargets: results.targets.map(t => ({ ...t, missionId: m.id })), missionWaypoints: waypoints.map(w => ({ ...w, missionId: m.id, altitudeMeters: w.altitudeM })), missionLogs: logs, collectionAttempts: attempts, telemetry, latestTelemetry, readings })
    }
    return state
  }, category !== 'none' && Boolean(user), category === 'devices' || missionId ? 10000 : 0)
  const operations = query.data ?? empty
  const [missionWizard, setMissionWizard] = useState(() => ({ step: 1, plan: emptyMissionPlan() }))
  const changeOperations = async ({ kind, id, action, values }) => {
    const path = { sensor: '/api/sensor-nodes', uav: '/api/uavs', gateway: '/api/gateways' }[kind]
    if (action === 'assign' && kind === 'gateway') await api.post(`${path}/${id}/assign-uav`, { uavId: values.uavId ? Number(values.uavId) : null })
    else if (action === 'toggle' || action === 'status') await api.patch(`${path}/${id}/status`, { status: values.status || 'OFFLINE', isActive: values.isActive })
    else if (id) await api.put(`${path}/${id}`, equipmentRequest(kind, values))
    else await api.post(path, equipmentRequest(kind, values))
    query.reload()
  }
  const startMissionPlan = async mission => {
    const plan = mission ? planFromMission(await api.get(`/api/missions/${mission.id}`)) : emptyMissionPlan()
    setMissionWizard({ step: 1, plan })
  }
  const savePlannedMission = async (workspace, draft) => {
    const plan = missionWizard.plan
    const uav = operations.uavs.find(u => u.id === Number(plan.uavId))
    if (plan.gatewayId && !operations.gateways.some(gateway => gateway.id === Number(plan.gatewayId) && gateway.gatewayType === UAV_GATEWAY)) {
      throw new Error('Chọn bộ thu trên thiết bị bay cho nhiệm vụ này.')
    }
    if (!draft) { const errors = validateMissionPlan(plan, operations, workspace).flat(); if (errors.length) throw new Error(errors.join(' ')) }
    const request = draft && !isGroundMission(plan) && !plan.points.length ? { ...missionRequest({ ...plan, sensorIds: [] }, uav), sensorNodeIds: plan.sensorIds, targetAssignments: null } : missionRequest(plan, uav)
    const result = plan.missionId ? await api.put(`/api/missions/${plan.missionId}`, request)
      : await api.request('/api/missions', { method: 'POST', body: request, toastMessage: isGroundMission(plan) ? 'Đã tạo nhiệm vụ thu thập mặt đất.' : 'Đã tạo nhiệm vụ bay.' })
    setMissionWizard({ ...missionWizard, plan: { ...plan, missionId: result.id } })
    query.reload()
    if (!draft && request.scheduledStartAt) await api.post(`/api/missions/${result.id}/schedule`, { scheduledStartAt: request.scheduledStartAt, scheduledEndAt: request.scheduledEndAt })
    return result.id
  }
  const reportMission = async change => {
    const id = change.id ?? change.missionId
    const suffix = { COMPLETED: 'complete', FAILED: 'fail', CANCELLED: 'cancel' }[change.status]
    if (!change.status) await api.post(`/api/missions/${id}/notes`, { note: change.note, images: change.images })
    else if (suffix) await api.post(`/api/missions/${id}/${suffix}`, { ...(change.manualCompletion ? { manualCompletion: true } : {}), operatorNotes: change.notes ?? change.note, note: change.note, failureReason: change.failureReason ?? change.reason ?? change.note, reason: change.reason ?? change.note })
    else await api.patch(`/api/missions/${id}/status`, { status: change.status, note: change.note })
    query.reload()
  }
  return <OperationsContext.Provider value={{ operations, ...query, changeOperations, missionWizard, setMissionWizard, startMissionPlan, savePlannedMission, reportMission, retrySync: async () => { throw new Error('Bộ thu tự thực hiện đồng bộ dữ liệu.') } }}>{children}</OperationsContext.Provider>
}
