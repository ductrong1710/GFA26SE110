import { isTello, telloPlanErrors } from './telloPlanning.js'
import { UAV_GATEWAY } from '../../../shared/api/selectors.js'
export { isTello, makeTelloPoints, makeTelloWaypoints, TELLO_ACTIONS } from './telloPlanning.js'
export const MISSION_STATUSES = ['PENDING', 'SCHEDULED', 'RUNNING', 'COMPLETED', 'FAILED', 'CANCELLED']
export const MISSION_MODES = { UAV_FLIGHT: 'Bay thu thập bằng UAV', GROUND_COLLECTION: 'Thu thập mặt đất' }
export const isGroundMission = mission => mission.executionMode === 'GROUND_COLLECTION'
export const WAYPOINT_ACTIONS = ['TAKEOFF', 'MOVE', 'COLLECT_SENSOR', 'WAIT', 'RETURN_HOME', 'LAND']
export const emptyMissionPlan = () => ({ missionId: null, executionMode: 'UAV_FLIGHT', flightAltitude: 1, name: '', purpose: '', farmId: '', zoneId: '', sensorIds: [], points: [], waypoints: [], uavId: '', gatewayId: '', scheduledLocal: '', scheduledEndLocal: '', notes: '' })
const finite = value => value !== null && value !== '' && value !== undefined && Number.isFinite(Number(value))
export function groupCollectionPoints(nodes) {
  return nodes.filter(n => finite(n.latitude) && finite(n.longitude)).map((n, index) => ({ id: index + 1, name: n.name, latitude: n.latitude, longitude: n.longitude, sensorIds: [n.id] }))
}
export function makePlannedWaypoints(farm, points) {
  if (!farm || !finite(farm.latitude) || !finite(farm.longitude)) return []
  const row = (id, action, point = farm, pointId = '') => ({ id, coordinateType: 'GPS', x: point.latitude, y: point.longitude, altitude: action === 'LAND' ? 0 : 30, action, pointId })
  return [row(1, 'TAKEOFF'), ...points.map((p, i) => row(i + 2, 'COLLECT_SENSOR', p, p.id)), row(points.length + 2, 'RETURN_HOME'), row(points.length + 3, 'LAND')]
}
export function waypointPosition(w, farm) {
  if (!finite(w.x) || !finite(w.y)) return null
  if (w.coordinateType === 'GPS') return { latitude: Number(w.x), longitude: Number(w.y) }
  if (!farm || !finite(farm.latitude) || !finite(farm.longitude)) return null
  return { latitude: Number(farm.latitude) + Number(w.y) / 111320, longitude: Number(farm.longitude) + Number(w.x) / (111320 * Math.cos(farm.latitude * Math.PI / 180)) }
}
function rentedForFarm(device, farm) {
  const rental = device.rental, now = Date.now()
  return rental?.farmId === Number(farm) && rental.status === 'ACTIVE' && Date.parse(rental.startAt) <= now && Date.parse(rental.endAt) > now
}
export function availableUavs(state, farm, missionId) {
  return state.uavs.filter(u => u.isActive && rentedForFarm(u, farm) && !state.missions.some(m => m.id !== missionId && ['RUNNING', 'SCHEDULED'].includes(m.status) && m.uavId === u.id))
}
export function availableGateways(state, farm, uavId, missionId, executionMode = 'UAV_FLIGHT') {
  return state.gateways.filter(g => g.gatewayType === UAV_GATEWAY && g.isActive && rentedForFarm(g, farm) && (executionMode === 'GROUND_COLLECTION' || g.uavId === null || g.uavId === Number(uavId)) && !state.missions.some(m => m.id !== missionId && ['RUNNING', 'SCHEDULED'].includes(m.status) && m.gatewayId === g.id))
}
export function validateMissionPlan(plan, state, workspace) {
  const errors = Array.from({ length: 8 }, () => [])
  if (!Object.hasOwn(MISSION_MODES, plan.executionMode ?? 'UAV_FLIGHT')) errors[0].push('Loại nhiệm vụ không hợp lệ.')
  if (isGroundMission(plan)) {
    if (!workspace.farms.some(f => f.id === Number(plan.farmId))) errors[0].push('Vui lòng chọn nông trại.')
    if (plan.zoneId && !workspace.zones.some(z => z.id === Number(plan.zoneId) && z.farmId === Number(plan.farmId))) errors[1].push('Chọn khu vực thuộc nông trại này.')
    if (!plan.sensorIds.length) errors[1].push('Vui lòng chọn cảm biến cần thu thập.')
    if (new Set(plan.sensorIds).size !== plan.sensorIds.length || plan.sensorIds.some(id => !state.sensorNodes.some(n => n.id === id && n.isActive && (!plan.zoneId || n.zoneId === Number(plan.zoneId)) && workspace.zones.some(z => z.id === n.zoneId && z.farmId === Number(plan.farmId))))) errors[1].push('Chỉ chọn cảm biến đang hoạt động trong phạm vi nông trại và khu vực.')
    if (!availableGateways(state, plan.farmId, null, plan.missionId, plan.executionMode).some(g => g.id === Number(plan.gatewayId))) errors[6].push('Chọn bộ thu hợp lệ đang cho nông trại này thuê.')
    if (!plan.name.trim() || plan.name.length > 150) errors[7].push('Nhập tên tối đa 150 ký tự.')
    const start = Date.parse(`${plan.scheduledLocal}+07:00`), end = Date.parse(`${plan.scheduledEndLocal}+07:00`)
    if (!Number.isFinite(start) || !Number.isFinite(end) || start <= Date.now() || start >= end) errors[7].push('Nhập lịch hợp lệ theo giờ Việt Nam; giờ bắt đầu phải ở tương lai và giờ kết thúc phải sau giờ bắt đầu.')
    return errors
  }
  const tello = isTello(state.uavs.find(u => u.id === Number(plan.uavId)))
  if (tello) errors[3].push(...telloPlanErrors(plan))
  if (!workspace.farms.some(f => f.id === Number(plan.farmId))) errors[0].push('Vui lòng chọn nông trại.')
  if (!plan.sensorIds.length) errors[1].push('Vui lòng chọn cảm biến cần thu thập.')
  if (plan.sensorIds.some(id => !state.sensorNodes.some(n => n.id === id && n.isActive && workspace.zones.some(z => z.id === n.zoneId && z.farmId === Number(plan.farmId))))) errors[1].push('Chỉ có thể chọn cảm biến đang hoạt động tại nông trại này.')
  if (plan.sensorIds.some(id => plan.points.filter(p => p.sensorIds.includes(id)).length !== 1)) errors[2].push('Gán mỗi cảm biến vào một điểm thu thập.')
  if (tello && plan.points.some(p => !finite(p.x) || !finite(p.y))) errors[2].push('Nhập tọa độ đo theo hướng trước và hướng phải cho từng điểm thu thập của Tello.')
  if (!plan.waypoints.length) errors[3].push('Vui lòng tạo các điểm bay.')
  for (const w of plan.waypoints) {
    if (tello && ['COLLECT', 'COLLECT_SENSOR'].includes(w.action) && !plan.points.some(p => p.id === Number(w.pointId))) errors[3].push('Chọn điểm thu thập cho từng điểm bay có thao tác thu thập.')
    if (!finite(w.x) || !finite(w.y) || !finite(w.altitude) || Number(w.altitude) < 0) errors[3].push('Mỗi điểm bay cần có tọa độ và độ cao từ 0 trở lên.')
    if (w.coordinateType === 'GPS' && (Math.abs(Number(w.x)) > 90 || Math.abs(Number(w.y)) > 180)) errors[3].push('Tọa độ GPS nằm ngoài phạm vi hợp lệ.')
  }
  if (plan.points.some(p => !plan.waypoints.some(w => ['COLLECT_SENSOR', 'COLLECT'].includes(w.action) && Number(w.pointId) === p.id))) errors[4].push('Mỗi điểm thu thập cần được gán một điểm bay thu thập.')
  if (!availableUavs(state, plan.farmId, plan.missionId).some(u => u.id === Number(plan.uavId))) errors[5].push('Chọn thiết bị bay khả dụng đang cho nông trại này thuê.')
  if (!availableGateways(state, plan.farmId, plan.uavId, plan.missionId).some(g => g.id === Number(plan.gatewayId))) errors[6].push('Chọn bộ thu tương thích đang hoạt động.')
  if (!plan.name.trim() || plan.name.length > 150) errors[7].push('Nhập tên tối đa 150 ký tự.')
  if (Boolean(plan.scheduledLocal) !== Boolean(plan.scheduledEndLocal)) errors[7].push('Nhập cả giờ bắt đầu và kết thúc dự kiến.')
  if (plan.scheduledLocal && plan.scheduledEndLocal <= plan.scheduledLocal) errors[7].push('Giờ kết thúc phải sau giờ bắt đầu.')
  return errors.map(e => [...new Set(e)])
}
export function missionPlanProgress(mission, state) {
  const targets = state.missionTargets.filter(t => t.missionId === mission.id)
  const totalTargets = mission.progress?.totalTargets ?? targets.length
  const collectedTargets = mission.progress?.successfulTargets ?? targets.filter(t => t.status === 'COLLECTED').length
  return { totalTargets, collectedTargets, totalWaypoints: state.missionWaypoints.filter(w => w.missionId === mission.id).length, percent: totalTargets ? collectedTargets / totalTargets * 100 : 0 }
}
export function planFromMission(m) {
  const local = at => at ? new Date(Date.parse(at) + 7 * 3600000).toISOString().slice(0, 16) : ''
  const points = m.waypoints.filter(w => m.targets.some(t => t.waypointId === w.id)).map(w => ({ id: w.id, name: `Điểm bay ${w.sequenceNo}`, latitude: w.latitude, longitude: w.longitude, x: w.localX ?? '', y: w.localY ?? '', sensorIds: m.targets.filter(t => t.waypointId === w.id).map(t => t.sensorNodeId) }))
  return { ...emptyMissionPlan(), executionMode: m.executionMode ?? 'UAV_FLIGHT', missionId: m.id, flightAltitude: m.waypoints[0]?.altitudeM ?? 1, name: m.name, purpose: m.purpose ?? '', farmId: m.farm.id, zoneId: m.zone?.id ?? '', uavId: m.uav?.id ?? '', gatewayId: m.gateway?.id ?? '', sensorIds: m.targets.map(t => t.sensorNodeId), points, notes: m.operatorNotes ?? '', scheduledLocal: local(m.scheduledStartAt), scheduledEndLocal: local(m.scheduledEndAt), waypoints: m.waypoints.map(w => ({ id: w.id, coordinateType: finite(w.latitude) && finite(w.longitude) ? 'GPS' : 'RELATIVE', x: w.latitude ?? w.localX, y: w.longitude ?? w.localY, altitude: w.altitudeM, action: w.actionType ?? 'MOVE', pointId: points.some(p => p.id === w.id) ? w.id : '', holdSeconds: w.plannedHoldSeconds })) }
}
