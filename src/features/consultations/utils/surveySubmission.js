import { parseVietnamDateTime } from '../../../shared/utils/display.js'

export const validRentalMonths = value => (typeof value === "number" || typeof value === "string") &&
  Number.isInteger(Number(value)) && Number(value) >= 1 && Number(value) <= 12
export const rentalMonthsError = "Chọn thời hạn thuê là số nguyên từ 1 đến 12 tháng."

const missing = value => !value?.trim() || /^(?:[-–—]+|chọn(?:\.\.\.|…)?|n\/a)$/iu.test(value.trim())
const area = value => Number.isFinite(Number(value)) && Number(value) > 0 && Number(value) <= 1e12
const hasValue = value => value !== null && value !== undefined && value !== ''
const source = (value, onSite) => ['CUSTOMER', 'ESTIMATED', 'UNVERIFIED'].includes(value) ||
  (onSite && value === 'ON_SITE_OBSERVED')

export function installationDate(value) {
  if (!value) return null
  const date = /(?:Z|[+-]\d{2}:\d{2})$/i.test(value) ? new Date(value) : parseVietnamDateTime(value)
  return Number.isFinite(date.getTime()) ? date : null
}

export function farmSubmissionFields(farm, onSite) {
  const errors = {}
  for (const [key, label] of [
    ['farmName', 'tên trang trại'], ['address', 'địa chỉ trang trại'], ['crop', 'cây trồng chính'],
    ['monitoringNeeds', 'nhu cầu giám sát'],
  ]) if (missing(farm[key])) errors[key] = 'Chưa nhập ' + label + '.'
  if ((!onSite || farm.isCropConversion) && missing(farm.description)) errors.description = 'Chưa nhập tình trạng trang trại.'
  if (!area(farm.declaredArea)) errors.declaredArea = 'Nhập diện tích khai báo lớn hơn 0 và không vượt quá 10¹².'
  if (!['ha', 'm2'].includes(farm.areaUnit)) errors.areaUnit = 'Chọn đơn vị diện tích hợp lệ.'
  if (!source(farm.verification, onSite)) errors.verification = 'Chọn nguồn thông tin phù hợp.'
  if (!(installationDate(farm.requestedInstallationAt)?.getTime() > Date.now()))
    errors.requestedInstallationAt = farm.requestedInstallationAt
      ? 'Chọn thời gian lắp đặt hợp lệ trong tương lai.' : 'Chưa chọn thời gian lắp đặt mong muốn.'
  return errors
}

export function zoneSubmissionFields(zone, onSite) {
  const errors = {}
  for (const [key, label] of [
    ['name', 'tên khu vực'], ['crop', 'loại cây trồng'], ['growth', 'tuổi cây hoặc giai đoạn sinh trưởng'],
    ['description', 'mô tả khu vực'], ['cropCondition', 'tình trạng cây trồng'], ['notes', 'ghi chú kỹ thuật (ghi “Không có” nếu phù hợp)'],
  ]) if (missing(zone[key])) errors[key] = 'Chưa nhập ' + label + '.'
  if (!source(zone.verification, onSite)) errors.verification = 'Chọn nguồn thông tin phù hợp.'
  if (!['GRID', 'NO_GRID', 'UNKNOWN'].includes(zone.power)) errors.power = 'Chưa chọn tình trạng nguồn điện.'
  if (zone.power === 'NO_GRID' && missing(zone.powerNotes))
    errors.powerNotes = 'Ghi rõ tình trạng cấp nguồn (ghi “Không có” nếu phù hợp).'
  if ((!zone.boundary || hasValue(zone.declaredAreaHa)) && !area(zone.declaredAreaHa))
    errors[zone.boundary ? 'boundary' : 'declaredAreaHa'] = 'Nhập diện tích hợp lệ hoặc xác định ranh giới khu vực.'
  const devices = zone.deviceRecommendations ?? []
  if (!devices.length) errors.devices = 'Chưa chọn thiết bị đề xuất.'
  else if (devices.some(item => !Number.isInteger(item.publicContentId) || item.publicContentId <= 0 ||
    !Number.isInteger(item.quantity) || item.quantity < 1 || item.quantity > 1000) ||
    new Set(devices.map(item => item.publicContentId)).size !== devices.length)
    errors.devices = 'Kiểm tra thiết bị trùng hoặc số lượng đề xuất không hợp lệ.'
  if ((devices.length || hasValue(zone.rentalMonths)) && !validRentalMonths(zone.rentalMonths))
    errors.rentalMonths = rentalMonthsError
  return errors
}
