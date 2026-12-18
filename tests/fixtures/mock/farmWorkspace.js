import { farms } from './farms.js'
import { zones } from './zones.js'
import { sensorNodes } from './sensorNodes.js'
import { missions } from './missions.js'
import { uavs } from './uavs.js'
import { gateways } from './gateways.js'
import { MOCK_NOW } from './scenario.js'
import { normalizePolygonGeoJson, calculatePolygonArea, calculatePolygonCentroid, isPolygonInsidePolygon } from '../../../src/shared/utils/geo.js'

export function createFarmWorkspace() {
  return {
    farms: farms.map((farm) => ({ ...farm, description: `${farm.name} khu vực theo dõi nông nghiệp.` })),
    zones: zones.map((zone) => ({ ...zone, description: zone.crop,
      boundarySummary: `${zone.areaHectares} héc-ta; ranh giới ước lượng quanh tâm đã ghi nhận.` })),
    nextFarmId: Math.max(...farms.map(({ id }) => id)) + 1,
    nextZoneId: Math.max(...zones.map(({ id }) => id)) + 1,
    activity: [],
  }
}

export function getDeletionBlock(state, kind, id, operations = { sensorNodes, uavs, gateways }) {
  if (kind === 'zone') return operations.sensorNodes.some(({ zoneId }) => zoneId === id)
    ? 'Khu vực có cảm biến liên kết. Gỡ hoặc chuyển cảm biến trước khi xóa khu vực.' : null
  if (state.zones.some(({ farmId }) => farmId === id)) return 'Nông trại còn khu vực. Hãy xóa các khu vực trống trước.'
  if ([...(operations.missions ?? missions), ...operations.uavs, ...operations.gateways].some(({ farmId }) => farmId === id)) return 'Nông trại có thiết bị hoặc lịch sử nhiệm vụ nên không thể xóa.'
  return null
}

export function updateFarmWorkspace(state, { kind, id, values, remove = false, userId }, canManage, operations) {
  if (!canManage) throw new Error('Bạn không có quyền quản lý nông trại và khu vực.')
  if (!['farm', 'zone'].includes(kind)) throw new Error('Loại bản ghi chưa xác định.')
  const key = kind === 'farm' ? 'farms' : 'zones'
  const existing = state[key].find((record) => record.id === id)
  if (id !== undefined && !existing) throw new Error('Bản ghi không còn tồn tại.')
  if (remove) {
    const blocked = getDeletionBlock(state, kind, id, operations)
    if (blocked) throw new Error(blocked)
    return { ...state, [key]: state[key].filter((record) => record.id !== id),
      activity: [{ id: state.activity.length + 1, userId, at: MOCK_NOW, title: `Đã xóa ${kind === 'farm' ? 'nông trại' : 'khu vực'}`, description: existing.name }, ...state.activity] }
  }
  const cleaned = Object.fromEntries(['name', 'description', ...(kind === 'farm' ? ['location'] : ['boundarySummary'])].map((field) => [field, String(values[field] ?? '').trim()]))
  cleaned.boundary = values.boundary ? normalizePolygonGeoJson(values.boundary) : null
  if (cleaned.boundary) values = { ...values, ...calculatePolygonCentroid(cleaned.boundary), areaHectares: calculatePolygonArea(cleaned.boundary) / 10000 }
  if (!cleaned.name || cleaned.name.length > 120) throw new Error('Nhập tên từ 1 đến 120 ký tự.')
  if (cleaned.description.length > 500) throw new Error('Mô tả tối đa 500 ký tự.')
  const farmId = existing?.farmId ?? Number(values.farmId)
  if (kind === 'zone' && !state.farms.some(({ id: farmIdValue }) => farmIdValue === farmId)) throw new Error('Chọn nông trại đã có.')
  const parent = state.farms.find(f => f.id === farmId)
  if (kind === 'zone' && cleaned.boundary && parent?.boundary && !isPolygonInsidePolygon(cleaned.boundary, parent.boundary))
    throw new Error('Ranh giới khu vực phải nằm hoàn toàn trong nông trại.')
  if (kind === 'farm' && cleaned.boundary && state.zones.some(zone =>
    zone.farmId === id && zone.boundary && !isPolygonInsidePolygon(zone.boundary, cleaned.boundary)))
    throw new Error('Ranh giới khu vực phải nằm hoàn toàn trong nông trại.')
  if (state[key].some((record) => record.id !== id && record.name.toLowerCase() === cleaned.name.toLowerCase() && (kind === 'farm' || record.farmId === farmId))) throw new Error('Tên này đã tồn tại tại đây.')
  for (const [field, min, max] of [['latitude', -90, 90], ['longitude', -180, 180], ['areaHectares', 0.01, 1000000]]) {
    if (field === 'areaHectares' && (cleaned.boundary || values[field] === '' || values[field] == null)) {
      cleaned[field] = cleaned.boundary ? calculatePolygonArea(cleaned.boundary) / 10000 : null
      continue
    }
    const value = Number(values[field])
    if (String(values[field] ?? '').trim() === '' || !Number.isFinite(value) || value < min || value > max) throw new Error(`Nhập giá trị hợp lệ cho ${field} (${min} đến ${max}).`)
    cleaned[field] = value
  }
  const counter = kind === 'farm' ? 'nextFarmId' : 'nextZoneId'
  const recordId = id ?? state[counter]
  const defaults = kind === 'farm'
    ? { timezone: 'Asia/Ho_Chi_Minh', createdAt: MOCK_NOW, administratorUserId: userId, ownerUserId: null }
    : { farmId, crop: cleaned.description }
  const record = { ...defaults, ...existing, ...cleaned, id: recordId, status: existing?.status ?? 'ACTIVE', code: existing?.code ?? `${kind.toUpperCase()}_${String(recordId).padStart(3, '0')}` }
  return { ...state, [key]: existing ? state[key].map((item) => item.id === id ? record : item) : [...state[key], record],
    [counter]: existing ? state[counter] : state[counter] + 1,
    activity: [{ id: state.activity.length + 1, userId, at: MOCK_NOW, title: `${existing ? 'Đã cập nhật' : 'Đã thêm'} ${kind === 'farm' ? 'nông trại' : 'khu vực'}`, description: record.name }, ...state.activity] }
}
