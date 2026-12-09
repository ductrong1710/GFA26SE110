import { ha, polygonHa } from './surveyArea.js'

export const power = { GRID: 'Có điện lưới', NO_GRID: 'Không có điện lưới', UNKNOWN: 'Chưa xác định' }

export const verification = { ON_SITE_OBSERVED: 'Đã quan sát, kiểm tra thực tế tại vườn', CUSTOMER: 'Khách hàng cung cấp', ESTIMATED: 'AE ước tính', UNVERIFIED: 'Chưa xác định nguồn' }

export function farmCheckFields(farm) {
  return [
    ['boundary', 'Ranh giới và diện tích', farm.boundary ? ha(polygonHa(farm.boundary)) : null],
    ['address', 'Địa chỉ', farm.address],
    ['crop', 'Cây trồng chính', farm.crop],
    ['monitoring', 'Nhu cầu giám sát', farm.monitoringNeeds],
    ...(farm.description?.trim() ? [['conditions', 'Tình trạng trang trại', farm.description]] : []),
  ]
}

export const observedZoneCheckKinds = ['name', 'crop-type', 'growth', 'description', 'crop']

export function zoneCheckFields(zone) {
  return [
    ['boundary', 'Ranh giới và diện tích', zone.boundary ? ha(polygonHa(zone.boundary)) : null],
    ['name', 'Tên khu vực', zone.name],
    ['crop-type', 'Cây trồng', zone.crop],
    ['growth', 'Giai đoạn sinh trưởng', zone.growth],
    ['description', 'Điều kiện khu vực', zone.description],
    ['crop', 'Tình trạng canh tác', zone.cropCondition],
    ...((zone.deviceRecommendations?.length || ['GRID', 'NO_GRID'].includes(zone.power))
      ? [['power', 'Nguồn điện', ['GRID', 'NO_GRID'].includes(zone.power) ? power[zone.power] : null]] : []),
  ]
}

export function farmChecks(farm) {
  return farm.verifiedFarmChecks ?? (farm.verification === 'ON_SITE_OBSERVED' && farm.description?.trim() ? ['conditions'] : [])
}

export function withoutCheck(checks, kind) {
  return checks?.filter(item => item !== kind)
}

export function draftSurveyChecks(content, savedChecks = []) {
  const rows = (fields, scope, prefix, marks) => fields.map(([kind, title, surveyValue]) => ({
    id: `${prefix}:${kind}`, scope, kind, title, surveyValue, required: true,
    verifiedBySurvey: Boolean(surveyValue?.trim() && marks.includes(kind)),
  }))
  return [
    ...rows(farmCheckFields(content), 'Trang trại', 'farm', farmChecks(content)),
    ...content.zones.flatMap(zone => rows(zoneCheckFields(zone), zone.name, `zone:${zone.key}`, [
      ...(zone.verifiedChecks ?? []), ...(zone.verification === 'ON_SITE_OBSERVED' ? observedZoneCheckKinds : []),
    ])),
    ...savedChecks.filter(check => check.id.startsWith('device:') || check.kind === 'additional'),
  ]
}
