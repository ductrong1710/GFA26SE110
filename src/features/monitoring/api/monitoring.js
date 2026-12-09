import { missionPlanProgress, isGroundMission } from '../../missions/api/planning.js'
import { displayMissionMessage, missionEventLabels } from '../../../shared/constants/operationLabels.js'
import { getStatusLabel } from '../../../shared/ui/uiState.js'
import { isTello } from '../../missions/api/telloPlanning.js'
export const supportsTelemetry = () => true
export const allowedMissionStatuses = (m, state) => isGroundMission(m) ? (['PENDING', 'SCHEDULED', 'RUNNING'].includes(m.status) ? ['CANCELLED'] : []) : ({ PENDING: ['CANCELLED'], SCHEDULED: isTello(state?.uavs?.find(u => u.id === m.uavId)) ? ['CANCELLED'] : ['RUNNING', 'CANCELLED'], RUNNING: ['COMPLETED', 'FAILED', 'CANCELLED'] }[m.status] ?? [])
export function getMissionMonitoring(id, state, workspace) {
  const mission = state.missions.find(m => m.id === id)
  if (!mission) return null
  const farm = workspace.farms.find(f => f.id === mission.farmId)
  const targets = state.missionTargets.filter(t => t.missionId === id)
  const waypoints = state.missionWaypoints.filter(w => w.missionId === id).map(w => ({ ...w, status: 'UNKNOWN' }))
  const points = waypoints.filter(w => targets.some(t => t.waypointId === w.id)).map(w => ({ ...w, name: `Điểm bay ${w.sequenceNo}`, sensorIds: targets.filter(t => t.waypointId === w.id).map(t => t.sensorNodeId) }))
  const rows = targets.map(t => {
    const attempts = state.collectionAttempts.filter(a => a.missionTargetId === t.id).map(a => ({ ...a, displayStatus: a.status }))
      .sort((a, b) => Date.parse(b.startedAt) - Date.parse(a.startedAt) || b.id - a.id)
    const lastError = attempts.find(a => a.errorCode || a.errorMessage)
    return { ...t, node: state.sensorNodes.find(n => n.id === t.sensorNodeId), point: points.find(p => p.id === t.waypointId), attempts, records: attempts.reduce((sum, a) => sum + a.recordsReceived, 0), lastError, errorRecovered: Boolean(lastError && t.status === 'COLLECTED') }
  })
  const telemetry = isGroundMission(mission) ? null : state.latestTelemetry
  const progress = { ...missionPlanProgress(mission, state), completedWaypoints: null }
  return { mission: { ...mission, notes: mission.operatorNotes }, farm, uav: state.uavs.find(u => u.id === mission.uavId), gateway: state.gateways.find(g => g.id === mission.gatewayId), progress, rows, points, waypoints, telemetry, currentWaypoint: waypoints.find(w => w.sequenceNo === telemetry?.currentWaypointNo), elapsed: mission.startedAt && mission.completedAt ? `${Math.round((Date.parse(mission.completedAt) - Date.parse(mission.startedAt)) / 60000)} phút` : 'Không có dữ liệu', battery: telemetry?.batteryPercent ?? null, successRate: state.collectionAttempts.filter(a => a.finishedAt).length ? state.collectionAttempts.filter(a => a.finishedAt && a.status === 'SUCCESS').length / state.collectionAttempts.filter(a => a.finishedAt).length * 100 : null, timeline: state.missionLogs.filter(l => l.missionId === id).map(l => ({ id: l.id, title: isGroundMission(mission) && l.logType === 'UPDATED' ? 'Đã cập nhật kế hoạch thu thập' : missionEventLabels[l.logType] ?? getStatusLabel(l.logType), description: isGroundMission(mission) ? ({ 'Mission created.': 'Đã tạo nhiệm vụ thu thập mặt đất.', 'Mission plan updated.': 'Đã cập nhật kế hoạch thu thập mặt đất.', 'Mission scheduled.': 'Đã lên lịch thu thập mặt đất.' }[l.message] ?? displayMissionMessage(l.message, getStatusLabel) ?? l.message) : displayMissionMessage(l.message, getStatusLabel), at: l.createdAt })), notes: state.missionLogs.filter(l => l.missionId === id && l.logType === 'OPERATIONAL_NOTE').map(l => ({ id: l.id, note: l.message, imageCount: l.imageCount ?? 0, actorName: l.userId ? 'Người dùng #' + l.userId : 'Hệ thống', at: l.createdAt })) }
}
