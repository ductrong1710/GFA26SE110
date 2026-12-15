import { isTello, telloPlanErrors } from '../../features/missions/api/telloPlanning.js'
import { isGroundMission, MISSION_MODES } from '../../features/missions/api/planning.js'
import { UAV_GATEWAY } from './selectors.js'
// DTO adaptation is explicit: unavailable backend fields stay absent/null.
import { calculatePolygonArea } from '../utils/geo.js'
import { alertTypeLabels, displayAlertMessage } from '../constants/operationLabels.js'
export const farmView = x => ({ ...x, status: x.isActive ? 'ACTIVE' : 'INACTIVE', areaHectares: x.boundary ? calculatePolygonArea(x.boundary) / 10000 : null })
export const zoneView = x => ({ ...x, latitude: x.centerLatitude, longitude: x.centerLongitude, areaHectares: x.boundary ? calculatePolygonArea(x.boundary) / 10000 : null })
export const farmRecordRequest = (kind, values) => ({ name: values.name, description: values.description || null,
  ...(kind === 'farm' ? { latitude: nullableNumber(values.latitude), longitude: nullableNumber(values.longitude) }
    : { centerLatitude: nullableNumber(values.latitude), centerLongitude: nullableNumber(values.longitude) }),
  boundary: values.boundary ?? null })
export const nodeView = x => ({ ...x, displayStatus: x.isActive ? x.status : 'INACTIVE' })
export const gatewayView = x => ({ ...x, softwareVersion: x.firmwareVersion })
export const missionView = x => ({ ...x, executionMode: x.executionMode ?? 'UAV_FLIGHT', farmId: x.farmId ?? x.farm?.id, uavId: x.uavId ?? x.uav?.id, gatewayId: x.gatewayId ?? x.gateway?.id, code: `#${x.id}` })
export const alertView = x => ({ ...x, title: alertTypeLabels[x.alertType] ?? 'Cảnh báo', message: displayAlertMessage(x.message), type: x.alertType, createdAt: x.openedAt, history: (x.history ?? []).map(h => ({ ...h, occurredAt: h.createdAt })) })
export const nullableNumber = value => value === '' || value === undefined || value === null ? null : Number(value)
export function equipmentRequest(kind, values) {
  const date = value => !value ? null : /^\d{4}-\d{2}-\d{2}$/.test(value) ? new Date(`${value}T00:00:00+07:00`).toISOString() : value
  const common = { ...(values.inventoryDeviceId ? { inventoryDeviceId: values.inventoryDeviceId } : {}), name: values.name, status: values.status || 'OFFLINE', batteryPercent: nullableNumber(values.batteryPercent), lastSeenAt: values.lastSeenAt || null,
    serialNumber: values.serialNumber?.trim() || null, manufacturer: values.manufacturer?.trim() || null,
    commissionedAt: date(values.commissionedAt), warrantyUntil: date(values.warrantyUntil), warrantyNotes: values.warrantyNotes?.trim() || null }
  if (kind === 'sensor') return { ...common, zoneId: Number(values.zoneId), deviceCode: values.deviceCode, latitude: nullableNumber(values.latitude), longitude: nullableNumber(values.longitude), localX: nullableNumber(values.localX), localY: nullableNumber(values.localY) }
  if (kind === 'uav') return { ...common, code: values.code, model: values.model || null }
  return { ...common, ...(values.inventoryDeviceId ? { hardwareModel: values.hardwareModel?.trim() || null } : {}), code: values.code, gatewayType: values.gatewayType, uavId: values.gatewayType === UAV_GATEWAY ? nullableNumber(values.uavId) : null, firmwareVersion: values.softwareVersion || null }
}
export function missionRequest(plan, uav) {
  const executionMode = plan.executionMode ?? 'UAV_FLIGHT'
  if (!Object.hasOwn(MISSION_MODES, executionMode)) throw new Error('Loại nhiệm vụ không hợp lệ.')
  const ground = isGroundMission(plan)
  const tello = !ground && isTello(uav)
  if (tello) { const errors = telloPlanErrors(plan); if (errors.length) throw new Error(errors.join(' ')) }
  const waypoints = ground ? [] : plan.waypoints.map((w, index) => ({ sequenceNo: index + 1, latitude: w.coordinateType === 'GPS' ? nullableNumber(w.x) : null, longitude: w.coordinateType === 'GPS' ? nullableNumber(w.y) : null, localX: w.coordinateType !== 'GPS' ? nullableNumber(w.x) : null, localY: w.coordinateType !== 'GPS' ? nullableNumber(w.y) : null, altitudeM: nullableNumber(w.altitude), actionType: tello && w.action === 'COLLECT_SENSOR' ? 'COLLECT' : w.action, plannedHoldSeconds: nullableNumber(w.holdSeconds) }))
  const targetAssignments = ground ? null : plan.sensorIds.map((sensorNodeId, index) => {
    const point = plan.points.find(p => p.sensorIds.includes(sensorNodeId))
    const waypoint = plan.waypoints.findIndex(w => Number(w.pointId) === point?.id && ['COLLECT_SENSOR', 'COLLECT', 'COLLECT_DATA'].includes(w.action))
    if (waypoint < 0) throw new Error('Gán tất cả cảm biến vào điểm bay thu thập trước khi lưu.')
    return { sensorNodeId, sequenceNo: index + 1, waypointSequenceNo: waypoint + 1 }
  })
  const scheduledStartAt = plan.scheduledLocal ? new Date(`${plan.scheduledLocal}+07:00`).toISOString() : null
  const scheduledEndAt = plan.scheduledEndLocal ? new Date(`${plan.scheduledEndLocal}+07:00`).toISOString() : null
  if (Boolean(scheduledStartAt) !== Boolean(scheduledEndAt)) throw new Error('Nhập cả giờ bắt đầu và kết thúc dự kiến.')
  return { executionMode, name: plan.name, farmId: Number(plan.farmId), zoneId: nullableNumber(plan.zoneId), uavId: ground ? null : nullableNumber(plan.uavId), gatewayId: nullableNumber(plan.gatewayId), scheduledStartAt, scheduledEndAt, sensorNodeIds: plan.sensorIds, targetAssignments, waypoints, purpose: plan.purpose?.trim() || null, operatorNotes: plan.notes || null }
}
