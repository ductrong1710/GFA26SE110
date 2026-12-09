import { parseVietnamDateTime } from '../../../shared/utils/display'

export const reportableContractsPath = '/api/device-incidents/reportable-contracts'

export const listPath = '/app/device-incidents'

export const positiveId = value => /^[1-9]\d*$/.test(value) && Number.isSafeInteger(Number(value))

export const unidentifiedDevice = 'Chưa xác định thiết bị'

export const symptoms = { DATA_LOSS: 'Mất dữ liệu', ABNORMAL_DATA: 'Dữ liệu bất thường', OPERATIONAL_ERROR: 'Lỗi vận hành', OTHER: 'Khác' }

export const equipmentStatus = {
  ONLINE: 'Đang kết nối',
  OFFLINE: 'Mất kết nối',
  READY: 'Sẵn sàng',
  FAULTY: 'Đang lỗi',
  WAITING_REPAIR: 'Chờ sửa chữa',
}

export function belongsToMission(device, mission) {
  return device.farmId === mission.farm.id && (
    (device.uavId && device.uavId === mission.uav?.id) ||
    (device.gatewayId && device.gatewayId === mission.gateway?.id) ||
    (device.sensorNodeId && mission.targets?.some(target => target.sensorNodeId === device.sensorNodeId))
  )
}

export function detailError(error, message, forbidden = 'Bạn không có quyền báo sự cố theo hợp đồng này.') {
  if (!error) return null
  return { message: error.status === 403 ? forbidden : message }
}

export function deviceLabel(device) {
  if (device.kind === 'LEGACY') return [device.serial, device.name, device.installationLocation].filter(Boolean).join(' · ')
  const location = device.zoneId ? `Khu vực ${device.zoneName}` : `Cấp nông trại ${device.farmName}`
  return [device.name, device.serial, device.sku, location].filter(Boolean).join(' · ')
}

export function observationTimestamp(value) {
  const instant = parseVietnamDateTime(value)
  return Number.isFinite(instant.getTime()) && instant.getTime() <= Date.now() ? instant.toISOString() : null
}
