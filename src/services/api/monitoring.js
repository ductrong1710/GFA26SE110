import { displayStatus } from '../../utils/vietnamese.js'
import { workflowText } from '../../utils/workflowText.js'
import { missionPlanProgress } from './planning.js'
import { isTello } from './telloPlanning.js'
export const supportsTelemetry = () => true
export const allowedMissionStatuses = (m, state) => ({ PENDING: ['CANCELLED'], SCHEDULED: isTello(state?.uavs?.find(u => u.id === m.uavId)) ? ['CANCELLED'] : ['RUNNING', 'CANCELLED'], RUNNING: ['COMPLETED', 'FAILED', 'CANCELLED'] }[m.status] ?? [])
export function getMissionMonitoring(id, state, workspace) {
  const mission = state.missions.find(m => m.id === id)
  if (!mission) return null
  const farm = workspace.farms.find(f => f.id === mission.farmId)
  const targets = state.missionTargets.filter(t => t.missionId === id)
  const waypoints = state.missionWaypoints.filter(w => w.missionId === id).map(w => ({ ...w, status: 'UNKNOWN' }))
  const points = waypoints.filter(w => targets.some(t => t.waypointId === w.id)).map(w => ({ ...w, name: `Điểm hành trình ${w.sequenceNo}`, sensorIds: targets.filter(t => t.waypointId === w.id).map(t => t.sensorNodeId) }))
  const rows = targets.map(t => {
    const attempts = state.collectionAttempts.filter(a => a.missionTargetId === t.id).map(a => ({ ...a, displayStatus: a.status }))
      .sort((a, b) => Date.parse(b.startedAt) - Date.parse(a.startedAt) || b.id - a.id)
    const lastError = attempts.find(a => a.errorCode || a.errorMessage)
    return { ...t, node: state.sensorNodes.find(n => n.id === t.sensorNodeId), point: points.find(p => p.id === t.waypointId), attempts, records: attempts.reduce((sum, a) => sum + a.recordsReceived, 0), lastError, errorRecovered: Boolean(lastError && t.status === 'COLLECTED') }
  })
  const telemetry = state.latestTelemetry
  const progress = { ...missionPlanProgress(mission, state), completedWaypoints: null }
  const timeline = state.missionLogs.filter(log => log.missionId === id).map(log => ({
    id: log.id,
    title: displayStatus(log.logType),
    description: ['CREATED', 'UPDATED', 'SCHEDULED'].includes(log.logType) ? workflowText(log.message) : log.message,
    at: log.createdAt,
  }))
  return { mission: { ...mission, notes: mission.operatorNotes }, farm, uav: state.uavs.find(u => u.id === mission.uavId), gateway: state.gateways.find(g => g.id === mission.gatewayId), progress, rows, points, waypoints, telemetry, currentWaypoint: waypoints.find(w => w.sequenceNo === telemetry?.currentWaypointNo), elapsed: mission.startedAt && mission.completedAt ? `${Math.round((Date.parse(mission.completedAt) - Date.parse(mission.startedAt)) / 60000)} phút` : 'Chưa có thông tin', battery: telemetry?.batteryPercent ?? null, successRate: state.collectionAttempts.filter(a => a.finishedAt).length ? state.collectionAttempts.filter(a => a.finishedAt && a.status === 'SUCCESS').length / state.collectionAttempts.filter(a => a.finishedAt).length * 100 : null, timeline, notes: state.missionLogs.filter(l => l.missionId === id && l.logType === 'OPERATIONAL_NOTE').map(l => ({ id: l.id, note: l.message, imageCount: l.imageCount ?? 0, actorName: l.userId ? 'Người dùng #' + l.userId : 'Hệ thống', at: l.createdAt })) }
}
