import { Fragment, useEffect, useId, useImperativeHandle, useRef, useState } from 'react'
import { Link, useLocation, useNavigate } from 'react-router-dom'
import { featureCollection, intersect, polygon } from '@turf/turf'
import { DatePicker, Tabs } from 'antd'
import dayjs from 'dayjs'
import { api } from '../../services/api'
import { useApiQuery } from '../../services/api/useApiQuery'
import { findInstallationDriver, useInstallationHardware } from '../../services/api/installationHardware'
import { calculatePolygonArea, isPointInsidePolygon, isPolygonInsidePolygon } from '../../utils/geo'
import { displayVietnameseTime as time, formatVnd as formatLegacyVnd, vietnamDateTimeInput } from '../../utils/display'
import ApiState from './ApiState'
import EvidenceImages, { canPreview } from './EvidenceImages'
import { VerificationTable } from './SurveyVerification'
import ManagementDialog from './ManagementDialog'
import CatalogProductImage from './CatalogProductImage'
import ConsultationReportMap, { zoneColor } from './ConsultationReportMap'
import Icon from '../Icon'
import FieldBoundaryEditor, { BoundaryPointList, boundaryLabel, boundaryVertices, fieldPolygon, movePoint, orderedPoints } from './FieldBoundaryEditor'
import { DataTable, SectionCard, StatusBadge } from './ui'
import { showToast } from '../../utils/toast'
import { farmSubmissionFields, installationDate, rentalMonthsError, validRentalMonths, zoneSubmissionFields } from '../../utils/surveySubmission'
import { useConsultationExpansion, zoneExpansionPath } from '../../pages/app/ZoneExpansion'
import { estimateExpansionTerm } from '../../utils/zoneExpansionTerm'
import { cropFlexLabels, cropFlexPercent, cropFlexQuote, paidCropFlex, rentalAmount, reopenCropFlex,
  selectCropFlex, sumRentalMoney, validReportCropFlexPolicy } from '../../utils/reportCropFlex'
import '../../styles/online-consultation-report.css'

export const reportStatus = { Draft: 'Bản nháp', Pending: 'Chờ phê duyệt', Returned: 'Yêu cầu chỉnh sửa', Approved: 'Đã phê duyệt' }
const formatVnd = value => formatLegacyVnd(value).replace(/\s*VNĐ$/, ' ₫')

function ZoneConnectionWarnings({ zone, devicePoints, products, hardware }) {
  const lines = (zone.deviceRecommendations ?? []).map(item => {
    const product = products.get(item.publicContentId)
    return { ...item, driverCode: product ? product.driverCode : item.driverCode,
      sensorBoardCode: product ? product.sensorBoardCode : item.sensorBoardCode,
      deploymentRole: product ? product.deploymentRole : item.deploymentRole }
  })
  const hasLegacy = lines.some(line => line.deploymentRole === 'SENSOR' && !line.driverCode)
  const planned = lines.filter(line => line.driverCode)
  if (!planned.length && !hasLegacy) return null
  const drivers = hardware.data?.drivers ?? []
  const boards = hardware.data?.boards ?? []
  const productById = new Map(lines.map(line => [line.publicContentId, line]))
  const points = (devicePoints ?? []).filter(point => point.zoneKey === zone.key)
  const pointByKey = new Map(points.map(point => [point.key, point]))
  const capacity = (line, signal) => boards.find(board => board.code === line?.sensorBoardCode)?.pins
    .filter(pin => pin.signal === signal).length ?? 0
  const signalFor = line => findInstallationDriver(drivers, line?.driverCode)?.signal
  const warnings = ['ANALOG', 'DIGITAL'].flatMap(signal => {
    const required = planned.filter(line => signalFor(line) === signal).reduce((sum, line) => sum + line.quantity, 0)
    const available = lines.filter(line => line.deploymentRole === 'SENSOR_GATEWAY')
      .reduce((sum, line) => sum + line.quantity * capacity(line, signal), 0)
    const assigned = new Map()
    for (const point of points) {
      if (!point.sensorGatewayKey || signalFor(productById.get(point.publicContentId)) !== signal) continue
      assigned.set(point.sensorGatewayKey, (assigned.get(point.sensorGatewayKey) ?? 0) + 1)
    }
    const signalLabel = signal === 'ANALOG' ? 'Analog (A0)' : 'Digital'
    const result = []
    if (required > available) result.push(`Cần ${required} chân ${signalLabel}, có ${available} chân theo profile bo mạch.`)
    if ([...assigned].some(([key, count]) => {
      const line = productById.get(pointByKey.get(key)?.publicContentId)
      return line?.deploymentRole !== 'SENSOR_GATEWAY' || count > capacity(line, signal)
    })) result.push(`Có bộ thu cảm biến được gán vượt số chân ${signalLabel}.`)
    return result
  })
  if (planned.length && !drivers.length) warnings.push('Chưa tải được catalog để kiểm tra chân kết nối.')
  if (hasLegacy) warnings.push('Có SKU cảm biến chưa cài trình điều khiển. Kiểm tra với quản trị viên để xác định số chân cần dùng.')
  if (!warnings.length) return null
  return <ReportWarning><strong>{zone.name} · Kiểm tra kết nối</strong>
    <ul>{warnings.map(message => <li key={message}>{message}</li>)}</ul>
  </ReportWarning>
}
const monitoring = { MOISTURE: 'Độ ẩm đất', AIR_HUMIDITY: 'Độ ẩm không khí', TEMPERATURE: 'Nhiệt độ không khí', LIGHT: 'Ánh sáng' }
const legacyMeasurements = { MOISTURE: 'soil_moisture', AIR_HUMIDITY: 'air_humidity', TEMPERATURE: 'air_temperature' }
const measurementLabels = Object.fromEntries(Object.entries(legacyMeasurements).map(([legacy, code]) => [code, monitoring[legacy]]))
const measurementKey = value => {
  const key = value.normalize().trim().replace(/\s+/g, ' ').toLowerCase()
  return Object.hasOwn(legacyMeasurements, key.toUpperCase()) ? legacyMeasurements[key.toUpperCase()] : key
}
const measurementLabel = value => {
  const key = measurementKey(value)
  return key === 'light' ? monitoring.LIGHT : (Object.hasOwn(measurementLabels, key) ? measurementLabels[key] : value.trim())
}
const productMeasurements = product => {
  const source = product?.measurementsJson
  try {
    const parsed = typeof source === 'string' ? JSON.parse(source) : source
    const values = typeof parsed === 'string' ? [parsed] : parsed
    return Array.isArray(values) ? values.filter(value => typeof value === 'string' && value.trim()) : []
  } catch {
    return []
  }
}
const matchesMeasurement = (product, key) => !key || productMeasurements(product).some(value => measurementKey(value) === key)
const monthlyRental = zone => rentalAmount(zone.deviceRecommendations ?? [], 1)
const periodRental = zone => zone.estimatedRentalTotalVnd != null && zone.cropFlexSnapshot
  ? zone.estimatedRentalTotalVnd : zone.expansionTerm ? cropFlexQuote(zone)?.rentalBaseVnd : (validRentalMonths(zone.rentalMonths) ? rentalAmount(zone.deviceRecommendations ?? [], zone.rentalMonths) : null)
const rentalPriceChanged = (item, product) => item.monthlyRentVnd !== product.estimatedMonthlyRentVnd ||
  (item.priceRevision != null && product.revision != null && item.priceRevision !== product.revision)
const proposedQuantity = (zones, id) => zones.flatMap(zone => zone.deviceRecommendations ?? [])
  .filter(item => item.publicContentId === id).reduce((sum, item) => sum + item.quantity, 0)

const power = { GRID: 'Có điện lưới', NO_GRID: 'Không có điện lưới', UNKNOWN: 'Chưa xác định' }
const verification = { ON_SITE_OBSERVED: 'Đã quan sát, kiểm tra thực tế tại vườn', CUSTOMER: 'Khách hàng cung cấp', ESTIMATED: 'AE ước tính', UNVERIFIED: 'Chưa xác định nguồn' }
const reportError = error => ({
  0: 'Không thể kết nối đến hệ thống. Vui lòng kiểm tra kết nối và thử lại.',
  403: 'Bạn không có quyền thực hiện thao tác này.',
  404: 'Không tìm thấy báo cáo tư vấn.',
  409: error.message || 'Có xung đột khi xử lý báo cáo. Vui lòng tải lại và thử lại.',
}[error.status] ?? (error.status >= 500 ? 'Không thể xử lý báo cáo. Vui lòng thử lại.'
  : error.message && !['Dữ liệu chưa hợp lệ.', 'Yêu cầu không hợp lệ.', 'Validation failed.', 'Invalid request.'].includes(error.message)
    ? error.message : 'Dữ liệu báo cáo chưa hợp lệ. Vui lòng kiểm tra thông tin đã nhập.'))

function ReportWarning({ children, ...props }) {
  return <div className="online-report-warning" data-tone="warning" role="alert" {...props}>
    <Icon name="info" size={18} />
    <div>{children}</div>
  </div>
}
const steps = ['Thông tin trang trại', 'Bản đồ và khu vực canh tác', 'Tổng hợp và gửi báo cáo']
export const draftStep = content => Number.isInteger(content?.draftStep) && steps[content.draftStep] ? content.draftStep : 0
const hasTimeZone = value => /(?:Z|[+-]\d{2}:\d{2})$/i.test(value ?? '')
function containsDraftSnapshot(expected, actual) {
  if (expected == null) return actual == null
  if (Array.isArray(expected)) return Array.isArray(actual) && actual.length === expected.length &&
    expected.every((item, index) => containsDraftSnapshot(item, actual[index]))
  if (typeof expected === 'object') return actual != null && typeof actual === 'object' &&
    Object.entries(expected).every(([key, value]) => {
      // React marker keys are not part of FieldBoundaryPoint in the API.
      if (key === 'id' && 'longitude' in expected && 'latitude' in expected) return true
      if (['collectedAt', 'confirmedAt'].includes(key) && value) return Date.parse(value) === Date.parse(actual[key])
      return containsDraftSnapshot(value, actual[key])
    })
  return expected === actual
}
const serializeZone = ({ expansionTerm: _preview, ...zone }) => ({ ...zone, declaredAreaHa: number(zone.declaredAreaHa), rentalMonths: number(zone.rentalMonths),
  cropFlexSnapshot: null,
  deviceRecommendations: (zone.deviceRecommendations ?? []).map(item => ({
    ...item, publicContentId: number(item.publicContentId), quantity: number(item.quantity) ?? 0,
  })) })
const number = value => value === '' || value == null ? null : Number(value)
const ha = value => value == null ? 'Chưa xác định' : Number(value).toLocaleString('vi-VN', { maximumFractionDigits: 4 }) + ' ha'
const polygonHa = boundary => boundary ? calculatePolygonArea(boundary) / 10000 : null
const zonesHa = zones => zones.reduce((sum, zone) => sum + (polygonHa(zone.boundary) ?? number(zone.declaredAreaHa) ?? 0), 0)
const declaredHa = farm => farm.declaredArea == null || farm.declaredArea === '' ? null : Number(farm.declaredArea) / (farm.areaUnit === 'm2' ? 10000 : 1)
const initial = row => ({ farmName: '', address: row.farmLocation ?? '', declaredArea: row.farmArea ?? '',
  areaUnit: 'ha', crop: row.cropType ?? '', description: '', monitoringNeeds: row.serviceNeed ?? '',
  notes: '', verification: 'CUSTOMER', boundary: null, latitude: null, longitude: null, zones: [], images: [],
  requestedInstallationAt: '' })

const farmFieldPlaceholders = {
  farmName: 'Ví dụ: Trang trại An Phú',
  address: 'Ví dụ: Số 12, đường Nguyễn Trãi, xã An Phú',
  declaredArea: 'Ví dụ: 2,5',
  crop: 'Ví dụ: Xoài',
  description: 'Miêu tả tình trạng trang trại, cây trồng, địa hình, nguồn điện, …',
  monitoringNeeds: 'Ví dụ: Theo dõi độ ẩm đất để điều chỉnh lịch tưới.',
}

const zoneFieldPlaceholders = {
  name: 'Ví dụ: Khu A',
  crop: 'Ví dụ: Điều',
  growth: 'Ví dụ: 3 năm tuổi, đang ra hoa',
  description: 'Ví dụ: Khu phía bắc, địa hình dốc nhẹ, gần đường nội bộ và mương nước.',
  cropCondition: 'Ví dụ: Một số cây có lá héo vào buổi trưa.',
  declaredAreaHa: 'Ví dụ: 0,5',
  powerNotes: 'Ví dụ: Ổ cắm gần nhất cách khu vực 30 m.',
  problem: 'Ví dụ: Đất ở cuối khu thường khô trước kỳ tưới.',
  rentalMonths: 'Nhập số tháng thuê',
  notes: 'Ví dụ: Đặt cảm biến ngoài lối đi của máy móc.',
}

function Field({ record, name, label, change, type = 'text', options, error, inputRef, placeholder }) {
  const props = { ref: inputRef, 'data-report-field': name, 'aria-label': label, 'aria-invalid': error ? true : undefined, value: record[name] ?? '', onChange: e => change(name, e.target.value) }
  return <label>{label}{options ? <select {...props}>{Object.entries(options).map(([value, text]) =>
    <option key={value} value={value}>{text}</option>)}</select> : type === 'textarea' ?
      <textarea maxLength={4000} placeholder={placeholder} {...props} /> : <input type={type} min={type === 'number' ? 0 : undefined}
        step={type === 'number' ? 'any' : undefined} maxLength={name === 'address' ? 500 : 150} placeholder={placeholder} {...props} />}{error && <small className="online-field-error" role="alert">{error}</small>}</label>
}

const earliestInstallationMinute = () => dayjs(vietnamDateTimeInput(new Date())).add(1, 'minute')
const disabledClockUnits = count => Array.from({ length: count }, (_, value) => value)

function disabledInstallationTime(date) {
  const earliest = earliestInstallationMinute()
  if (!date?.isSame(earliest, 'day')) return {}
  return {
    disabledHours: () => disabledClockUnits(earliest.hour()),
    disabledMinutes: hour => hour === earliest.hour() ? disabledClockUnits(earliest.minute()) : [],
  }
}

function farmCheckFields(farm) {
  return [
    ['boundary', 'Ranh giới và diện tích', farm.boundary ? ha(polygonHa(farm.boundary)) : null],
    ['address', 'Địa chỉ', farm.address],
    ['crop', 'Cây trồng chính', farm.crop],
    ['monitoring', 'Nhu cầu giám sát', farm.monitoringNeeds],
    ...(farm.description?.trim() ? [['conditions', 'Tình trạng trang trại', farm.description]] : []),
  ]
}

const observedZoneCheckKinds = ['name', 'crop-type', 'growth', 'description', 'crop']

function zoneCheckFields(zone) {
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

function farmChecks(farm) {
  return farm.verifiedFarmChecks ?? (farm.verification === 'ON_SITE_OBSERVED' && farm.description?.trim() ? ['conditions'] : [])
}

function withoutCheck(checks, kind) {
  return checks?.filter(item => item !== kind)
}

function VerificationChoices({ fields, checks, change, automatic = [] }) {
  return <fieldset><legend>Xác minh tại vườn</legend>
    <div className="online-report-fields">
      {fields.map(([kind, label, value]) => <label key={kind}>{label}
        <select value={value?.trim() && (checks.includes(kind) || automatic.includes(kind)) ? 'VERIFIED' : 'UNVERIFIED'}
          disabled={!value?.trim() || automatic.includes(kind)}
          onChange={event => change(event.target.value === 'VERIFIED' ? [...checks, kind] : withoutCheck(checks, kind))}>
          <option value="UNVERIFIED">Chưa xác minh</option>
          <option value="VERIFIED">Đã xác minh</option>
        </select>
      </label>)}
    </div>
  </fieldset>
}

function draftSurveyChecks(content, savedChecks = []) {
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

function Intake({ row }) {
  return <dl className="online-report-facts">
    <div><dt>Khách hàng</dt><dd>{row.customerName} · {row.phone} · {row.email}</dd></div>
    <div><dt>Thông tin ban đầu</dt><dd>{row.farmLocation} · {ha(row.farmArea)} · {row.cropType}</dd></div>
    <div><dt>Nội dung yêu cầu</dt><dd>{row.content}</dd></div>
  </dl>
}

function ReviewFacts({ fields, className = '' }) {
  return <dl className={`report-review-facts ${className}`}>
    {fields.map(([label, value]) => <div key={label}><dt>{label}</dt><dd>{value ?? '—'}</dd></div>)}
  </dl>
}

function CropFlexFacts({ zone, choice = zone.cropFlexSnapshot ?? zone.cropFlex, showRental = true }) {
  const quote = zone.cropFlexSnapshot ?? cropFlexQuote(zone, choice)
  const terms = zone.cropFlexSnapshot ?? choice?.previewTerms
  const paid = paidCropFlex(choice)
  return <ReviewFacts fields={[
    ['Gói dịch vụ', cropFlexLabels[choice?.packageCode] ?? 'Chưa áp dụng CropFlex'],
    ...(paid ? [
      ['Phiên bản CropFlex', choice.policyVersionCode],
      ['Tỷ lệ phí đăng ký', terms ? cropFlexPercent(terms.packageRateBps) : null],
    ] : []),
    ...(showRental ? [['Tiền thuê thiết bị cả kỳ', formatVnd(periodRental(zone))]] : []),
    ...(choice ? [['Phí đăng ký CropFlex', formatVnd(quote?.enrollmentFeeVnd)]] : []),
    ...(paid ? [
      ['Tỷ lệ hỗ trợ', terms ? cropFlexPercent(terms.supportRateBps) : null],
      ['Hạn mức hỗ trợ tối đa', formatVnd(quote?.supportLimitVnd)],
    ] : []),
    ['Tổng chi phí dự kiến', formatVnd(zone.cropFlexSnapshot?.zoneTotalVnd ?? quote?.zoneTotalVnd)],
  ]} />
}

function ZoneCropFlex({ zone, policy, query, stale, onChange, compare }) {
  const radioName = useId()
  const selection = zone.cropFlex?.packageCode ?? 'NONE'
  const quotes = Object.fromEntries(Object.keys(cropFlexLabels).filter(key => key !== 'NONE')
    .map(key => [key, policy ? cropFlexQuote(zone, selectCropFlex(key, policy)) : null]))
  const paid = paidCropFlex(zone.cropFlex)
  return <fieldset className="zone-crop-flex" data-report-field="cropFlex" tabIndex={-1}>
    <legend>Gói dịch vụ CropFlex <small>Không bắt buộc</small></legend>
    <p>Hỗ trợ chi phí khi chuyển đổi cây trồng trong thời hạn thuê thiết bị.</p>
    {query.loading && <p role="status">Đang tải chính sách CropFlex…</p>}
    {!query.loading && !policy && <p role="alert">Không thể tải chính sách CropFlex. <button type="button"
      aria-label="Tải lại chính sách CropFlex" onClick={query.reload}>Thử lại</button></p>}
    {policy && !Object.values(quotes).some(Boolean) && <p role="status">
      Vui lòng kiểm tra thiết bị, thời hạn thuê và giới hạn số tiền để đăng ký CropFlex.
    </p>}
    {stale && <p role="alert">Khu vực này cần xác nhận chính sách. <button type="button" onClick={compare}>Đối chiếu chính sách</button></p>}
    {Object.entries(cropFlexLabels).map(([key, label]) => {
      const choice = key === selection && paid ? zone.cropFlex : policy && key !== 'NONE' ? selectCropFlex(key, policy) : null
      const terms = choice?.previewTerms
      const quote = terms && cropFlexQuote(zone, choice)
      return <label className="zone-crop-flex-option" key={key}>
        <input type="radio" name={radioName} checked={key === selection} disabled={key !== 'NONE' && (!quotes[key] || stale)}
          onChange={() => onChange(selectCropFlex(key, policy))} />
        <span><strong>{label}</strong>
          {terms && <small>Phí đăng ký {cropFlexPercent(terms.packageRateBps)} · Hỗ trợ {cropFlexPercent(terms.supportRateBps)} · Hạn mức {terms.supportMultiplier} lần phí gói.</small>}
          {quote && <span>{formatVnd(quote.enrollmentFeeVnd)}</span>}
        </span>
      </label>
    })}
    {paid && !cropFlexQuote(zone) && <p role="status"><strong>Chưa đủ điều kiện tính phí.</strong></p>}
    {paid && !policy && !query.loading && <p role="status">Mức phí và quyền lợi đã lưu đang chờ xác thực.</p>}
    <CropFlexFacts zone={zone} choice={zone.cropFlex ?? { packageCode: 'NONE' }} />
    {paid && <>
      {cropFlexQuote(zone) && <p>Áp dụng trong thời hạn thuê {zone.expansionTerm ? 'của khu vực mới' : zone.rentalMonths + ' tháng của khu vực'}.</p>}
      <p>Hạn mức hỗ trợ không phải khoản tiền khách hàng cần thanh toán.</p>
    </>}
  </fieldset>
}

const staleCropFlex = (zone, policy) => paidCropFlex(zone?.cropFlex) &&
  Boolean(policy && zone.cropFlex.policyVersionId !== policy.policyVersionId)

function CropFlexComparison({ zones, editor, drawingZone, policy, dismiss, confirm }) {
  const pending = editor?.value ?? drawingZone
  const rows = new Map()
  for (const zone of zones.filter(zone => staleCropFlex(zone, policy))) rows.set(zone.key, { saved: zone })
  if (staleCropFlex(pending, policy)) rows.set(pending.key, { ...rows.get(pending.key), editing: pending })
  let totalDifference = 0n
  let complete = true
  function comparison(zone, scope) {
    const old = zone.cropFlex
    const next = selectCropFlex(old.packageCode, policy)
    const before = cropFlexQuote(zone, old)
    const after = cropFlexQuote(zone, next)
    const difference = before && after ? after.enrollmentFeeVnd - before.enrollmentFeeVnd : null
    if (scope === 'Đã lưu') {
      if (difference === null) complete = false
      else totalDifference += BigInt(difference)
    }
    const terms = choice => choice.previewTerms &&
      `${cropFlexPercent(choice.previewTerms.packageRateBps)} phí · ${cropFlexPercent(choice.previewTerms.supportRateBps)} hỗ trợ · ${choice.previewTerms.supportMultiplier} lần phí gói`
    return <div key={scope}>
      <strong>{cropFlexLabels[old.packageCode]} · {scope}</strong>
      <p>{old.policyVersionCode || 'Phiên bản đã lưu'} · {terms(old)} · Phí {formatVnd(before?.enrollmentFeeVnd)} · Hạn mức {formatVnd(before?.supportLimitVnd)}</p>
      <p>{next.policyVersionCode} · {terms(next)} · Phí {formatVnd(after?.enrollmentFeeVnd)} · Hạn mức {formatVnd(after?.supportLimitVnd)}</p>
      <p>Chênh lệch phí {difference > 0 ? '+' : ''}{formatVnd(difference)}</p>
    </div>
  }
  const details = [...rows].map(([key, { saved, editing }]) => {
    const sameQuote = saved && editing && saved.cropFlex === editing.cropFlex &&
      periodRental(saved) === periodRental(editing)
    return <section key={key}>
      <h3>{editing?.name || saved?.name}</h3>
      {saved && comparison(saved, 'Đã lưu')}
      {editing && !sameQuote && comparison(editing, 'Đang chỉnh sửa')}
    </section>
  })
  const safeDifference = complete && totalDifference <= BigInt(Number.MAX_SAFE_INTEGER) &&
    totalDifference >= -BigInt(Number.MAX_SAFE_INTEGER) ? Number(totalDifference) : null
  return <ManagementDialog title="Chính sách CropFlex đã thay đổi" description="Đối chiếu mức phí và quyền lợi của các khu vực cần xác nhận lại."
    closeLabel="Đóng hộp thoại" onClose={dismiss}>
    <div className="crop-flex-comparison">{details}</div>
    <p>Tổng chênh lệch phí của khu vực đã lưu <strong>{safeDifference > 0 ? '+' : ''}{formatVnd(safeDifference)}</strong></p>
    <footer>
      <button type="button" className="app-ui-button" onClick={dismiss}>Xem lại sau</button>
      <button type="button" className="app-ui-button app-ui-button--primary" onClick={() => confirm(policy)}>Xác nhận chính sách mới</button>
    </footer>
  </ManagementDialog>
}

const farmDeviceRole = role => role === 'UAV' || role === 'UAV_GATEWAY'
const emptyFarmDevices = { devices: [], landingPoints: [], gatewayMounts: [] }

const defaultFarmRoles = ['UAV', 'UAV_GATEWAY']

function FarmDeviceEditor({ content, products, configured, saving, disabled, confirmed, onConfirm }) {
  const farm = content.farmDevices ?? emptyFarmDevices

  return <section className="report-review-section online-map-farm-devices" data-report-field="farmDevices" tabIndex={-1}>
    <h3>Thiết bị dùng chung cấp trang trại</h3>
    {defaultFarmRoles.map(role => {
      const item = farm.devices.find(entry => entry.deploymentRole === role)
      const product = products.find(entry => entry.id === item?.publicContentId)
      const title = role === 'UAV' ? 'UAV' : 'UAV Gateway'
      return <div className="online-farm-device-row" key={role}>
        <div className="online-farm-device-row__identity">
          <span className="online-farm-device-row__image">
            {product?.hasImage ? <CatalogProductImage product={product} /> : <Icon name="image" size={20} />}
          </span>
          <div>
            <strong>{title}</strong>
            <div>{product?.title ?? item?.productName ?? 'Chưa có thiết bị khả dụng'}</div>
          </div>
        </div>
        {item && <span className="online-farm-device-row__price">1 chiếc · {formatVnd(item.monthlyRentVnd)}/tháng</span>}
      </div>
    })}
    {!configured && <p role="status">Cần có một UAV và một UAV Gateway khả dụng trong danh mục cho thuê.</p>}
    <div className="online-farm-device-actions">
      <button type="button" className="app-ui-button app-ui-button--primary"
        disabled={!configured || disabled || saving || confirmed} onClick={onConfirm}>
        {confirmed ? 'Đã thuê' : saving ? 'Đang lưu…' : 'Xác nhận thuê'}
      </button>
    </div>
  </section>
}

function ProposedDeviceMap({ content, products, zoneKey, onChange, showMap = true, showEmptyMap = false }) {
  const [productId, setProductId] = useState('')
  const [message, setMessage] = useState('')
  const zones = content.zones.filter(zone => zone.key === zoneKey)
  const zone = zones[0]
  const items = (zone?.deviceRecommendations ?? []).filter(item =>
    !farmDeviceRole(products.find(product => product.id === item.publicContentId)?.deploymentRole ?? item.deploymentRole))
  const allPoints = content.devicePoints ?? []
  const points = allPoints.filter(point => point.zoneKey === zoneKey)
  const catalog = new Map(products.map(product => [product.id, product]))
  const details = id => {
    const item = items.find(row => row.publicContentId === id)
    return { sku: item?.sku ?? catalog.get(id)?.sku, role: item?.deploymentRole ?? catalog.get(id)?.deploymentRole }
  }
  const gateways = points.filter(point => details(point.publicContentId).role === 'SENSOR_GATEWAY')
  const chosen = items.find(item => item.publicContentId === Number(productId))
  const label = point => (details(point.publicContentId).sku ?? '#' + point.publicContentId) +
    ' · ' + (points.filter(item => item.publicContentId === point.publicContentId).findIndex(item => item.key === point.key) + 1)
  function place(latitude, longitude) {
    if (!chosen || !zone || !onChange) return
    const role = details(chosen.publicContentId).role
    if (role === 'UAV' || role === 'UAV_GATEWAY') {
      setMessage('SKU này thuộc phạm vi nông trại và không thể đặt trong khu vực.')
      return
    }
    if (!zone.boundary || !isPointInsidePolygon({ longitude, latitude }, zone.boundary)) {
      setMessage('Chọn một điểm trong ranh giới khu vực.')
      return
    }
    if (points.filter(point => point.publicContentId === chosen.publicContentId).length >= chosen.quantity) {
      setMessage('SKU này đã đủ số điểm. Xóa điểm cũ trước khi đặt lại.')
      return
    }
    setMessage('')
    onChange([...allPoints, { key: crypto.randomUUID(), zoneKey, publicContentId: chosen.publicContentId, latitude, longitude }])
  }
  if (!zone || (!onChange && !points.length && !showEmptyMap)) return null
  return <section className="report-review-section">
    <h3>Vị trí thiết bị · {zone.name}</h3>
    {onChange && <label>SKU cần đặt điểm<select value={chosen ? productId : ''} onChange={event => {
      setProductId(event.target.value)
      setMessage('')
    }}><option value="">Chọn SKU rồi bấm vào bản đồ</option>
      {items.map(item => <option key={item.publicContentId} value={item.publicContentId}>
        {details(item.publicContentId).sku ?? '#' + item.publicContentId} · {points.filter(p => p.publicContentId === item.publicContentId).length}/{item.quantity} điểm
      </option>)}
    </select></label>}
    {message && <p role="alert">{message}</p>}
    {showMap && <ConsultationReportMap farm={content} zones={zones} selected={zoneKey} readOnly summary
      devicePoints={points.map(point => ({ ...point, label: label(point) }))} onPlaceDevice={onChange && chosen ? place : undefined} />}
    <ul>{points.map(point => <li key={point.key}>
      <strong>{label(point)}</strong> · {point.latitude.toFixed(5)}, {point.longitude.toFixed(5)}
      {onChange && details(point.publicContentId).role === 'SENSOR' && <label>Bộ thu dữ liệu cảm biến dự kiến
        <select value={point.sensorGatewayKey ?? ''} onChange={event => onChange(allPoints.map(item =>
          item.key === point.key ? { ...item, sensorGatewayKey: event.target.value || null } : item))}>
          <option value="">Chưa phân bổ</option>
          {gateways.map(gateway => <option key={gateway.key} value={gateway.key}>{label(gateway)}</option>)}
        </select>
      </label>}
      {details(point.publicContentId).role === 'SENSOR_GATEWAY' && <p>
        {points.filter(item => item.sensorGatewayKey === point.key).length} cảm biến dự kiến
      </p>}
      {onChange && <button type="button" className="app-ui-button" onClick={() => onChange(allPoints
        .filter(item => item.key !== point.key)
        .map(item => item.sensorGatewayKey === point.key ? { ...item, sensorGatewayKey: null } : item))}>Xóa điểm</button>}
    </li>)}</ul>
  </section>
}

function ReportRevisionChanges({ consultationId, previous, content }) {
  const [open, setOpen] = useState(false)
  const query = useApiQuery('report-comparison:' + consultationId + ':' + previous.id,
    signal => api.request('/api/consultations/' + consultationId + '/online-report',
      { query: { focusReportId: previous.id }, signal }), open)
  const before = query.data?.find(item => item.id === previous.id)?.content
  const farmFields = { farmName: 'Tên nông trại', address: 'Địa chỉ', declaredArea: 'Diện tích khai báo', areaUnit: 'Đơn vị diện tích',
    crop: 'Cây trồng', description: 'Hiện trạng', monitoringNeeds: 'Nhu cầu', boundary: 'Ranh giới nông trại', devicePoints: 'Điểm và liên kết thiết bị' }
  const changed = (a, b) => JSON.stringify(a ?? null) !== JSON.stringify(b ?? null)
  const oldZones = new Map((before?.zones ?? []).map(zone => [zone.key, zone]))
  const newZones = new Map(content.zones.map(zone => [zone.key, zone]))
  const zoneChanges = before ? [...new Set([...oldZones.keys(), ...newZones.keys()])].flatMap(key => {
    const old = oldZones.get(key)
    const current = newZones.get(key)
    if (!old) return ['Thêm khu vực ' + current.name]
    if (!current) return ['Bỏ khu vực ' + old.name]
    return changed(old, current) ? ['Cập nhật khu vực ' + current.name] : []
  }) : []
  const changes = before ? [...Object.entries(farmFields).filter(([key]) => changed(before[key], content[key]))
    .map(([, label]) => label), ...zoneChanges] : []
  return <details onToggle={event => setOpen(event.currentTarget.open)}>
    <summary>So sánh nội dung với phiên bản {previous.revision}</summary>
    <ApiState vietnamese {...query} />
    {before && (changes.length ? <ul>{changes.map((label, index) => <li key={index}>{label}</li>)}</ul>
      : <p>Chưa thấy thay đổi trong nông trại, khu vực và phương án thiết bị.</p>)}
  </details>
}

function ZoneReviewDialog({ zone, checks, content, products, onDevicePointsChange, devices, onClose }) {
  const [activeTab, setActiveTab] = useState('information')
  const bodyRef = useRef(null)
  const selectTab = tab => {
    setActiveTab(tab)
    const dialog = bodyRef.current?.closest('dialog')
    if (dialog) dialog.scrollTop = 0
  }
  const zoneChecks = (checks ?? []).filter(check => check.id.startsWith(`zone:${zone.key}:`))
  const verified = zoneChecks.length > 0 && zoneChecks.every(check => check.verifiedBySurvey)
  const measurements = [...new Set((zone.deviceRecommendations ?? []).flatMap(item =>
    productMeasurements(item.measurementsJson ? item : products.find(product => product.id === item.publicContentId))))].map(measurementLabel)
  const tabs = [
    { key: 'information', label: 'Thông tin khu vực', children: <div className="report-zone-tab">
      <ReviewFacts fields={[
        ['Giai đoạn sinh trưởng', zone.growth], ['Tình trạng canh tác', zone.cropCondition],
        ['Điều kiện khu vực', zone.description], ['Nguồn điện', power[zone.power]], ['Địa hình', zone.terrain?.trim()],
      ].filter(([, value]) => value)} />
      <section className="report-zone-tab__section">
        <h3>Thông tin khảo sát</h3>
        <ReviewFacts className="report-zone-tab__survey" fields={[
          ['Nguồn thông tin', verification[zone.verification]], ['Ghi chú kỹ thuật', zone.notes], ['Ghi chú nguồn điện', zone.powerNotes],
        ]} />
      </section>
      {measurements.length > 0 && <section className="report-zone-tab__section">
        <h3>Chức năng đo</h3>
        <ul className="report-zone-tab__measurements">{measurements.map(label => <li key={label}>{label}</li>)}</ul>
      </section>}
      <BoundaryPointList shape={zone} label="Tọa độ ranh giới" />
    </div> },
    { key: 'devices', label: 'Thiết bị & vị trí', children: <div className="report-zone-tab">
      <ProposedDeviceMap content={content} products={products} zoneKey={zone.key}
        onChange={onDevicePointsChange} showEmptyMap />
      {devices}
    </div> },
  ]
  return <ManagementDialog title={<>
    <span>{zone.name || 'Khu vực'}</span>
    <StatusBadge status={verified ? 'SUCCESS' : 'WARNING'} label={verified ? 'Đã xác minh' : 'Còn mục chưa xác minh'} />
  </>} description="Chi tiết khu vực canh tác"
    className="report-review-zone-dialog report-zone-tabs-dialog" closeLabel="Đóng hộp thoại" onClose={onClose}>
    <div className="report-review-zone-dialog__body" ref={bodyRef}>
      <ReviewFacts className="report-review-stats report-zone-tabs-dialog__stats" fields={[
        ['Diện tích', ha(polygonHa(zone.boundary) ?? number(zone.declaredAreaHa))],
        ['Thiết bị', (zone.deviceRecommendations ?? []).reduce((sum, item) => sum + item.quantity, 0)],
        ['Cây trồng', zone.crop],
      ]} />
      <Tabs className="report-zone-tabs" activeKey={activeTab} onChange={selectTab} animated={false} items={tabs} />
    </div>
    <footer className="report-zone-tabs-dialog__footer">
      <button type="button" className="app-ui-button" onClick={onClose}>Đóng</button>
      <button type="button" className="app-ui-button app-ui-button--primary"
        onClick={() => selectTab(activeTab === 'information' ? 'devices' : 'information')}>
        {activeTab === 'information' ? 'Xem thiết bị' : 'Xem thông tin'} <Icon name="chevron" size={16} />
      </button>
    </footer>
  </ManagementDialog>
}

const reportReviewTabs = Object.entries({
  farm: 'Thông tin nông trại',
  zone: 'Thông tin khu vực',
  rental: 'Phương án thuê',
  history: 'Lịch sử báo cáo',
})

function ReportReview({ row, record, content, surveyChannel, products, admin, inlineReport, versions = [], draftChecks,
  compactZones = false, onDevicePointsChange }) {
  const { hash } = useLocation()
  const [tab, setTab] = useState(hash.startsWith('#report-verify-') ? 'zone' : 'farm')
  const tabNavigation = useRef(null)
  const tabIndex = reportReviewTabs.findIndex(([key]) => key === tab)
  const previousTab = reportReviewTabs[tabIndex - 1]
  const nextTab = reportReviewTabs[tabIndex + 1]

  function changeTabFromFooter(key) {
    setTab(key)
    requestAnimationFrame(() => {
      const navigation = tabNavigation.current
      const scrollArea = navigation?.closest('.app-main')
      const button = navigation?.querySelector('button[aria-pressed="true"]')
      button?.focus({ preventScroll: true })
      if (scrollArea) scrollArea.scrollTop += navigation.getBoundingClientRect().top - scrollArea.getBoundingClientRect().top - 16
    })
  }
  const visible = group => !admin || tab === group
  const previous = versions.filter(item => item.revision < record?.revision).sort((a, b) => b.revision - a.revision)[0]
  useEffect(() => {
    if (tab !== 'zone' || !hash.startsWith('#report-verify-')) return
    const frame = requestAnimationFrame(() => document.getElementById(hash.slice(1))?.scrollIntoView?.())
    return () => cancelAnimationFrame(frame)
  }, [hash, record?.id, tab])
  const [selected, setSelected] = useState(() => admin ? content.zones[0]?.key ?? 'farm' : 'farm')
  const [photo, setPhoto] = useState(null)
  const [reviewZone, setReviewZone] = useState(null)
  const [farmMapOpen, setFarmMapOpen] = useState(false)
  const [deviceZoneKey, setDeviceZoneKey] = useState(null)
  const { zones } = content
  const zoneAreas = zones.map(zone => polygonHa(zone.boundary) ?? number(zone.declaredAreaHa)).filter(area => area != null)
  const declared = declaredHa(content)
  const measured = polygonHa(content.boundary)
  const farmDevices = content.farmDevices
  const farmPricing = farmDevices?.pricing
  const recommendations = [...zones.flatMap(zone => zone.deviceRecommendations ?? []), ...(farmDevices?.devices ?? [])]
  const farmMonths = zones.length && zones.every(zone => validRentalMonths(zone.rentalMonths))
    ? Math.max(...zones.map(zone => Number(zone.rentalMonths))) : null
  const farmRental = farmPricing?.rentalTotalVnd ?? (farmMonths ? rentalAmount(farmDevices?.devices ?? [], farmMonths) : null)
  const totalCost = sumRentalMoney([...zones.map(periodRental), ...(farmDevices?.devices?.length ? [farmRental] : [])])
  const quotes = zones.map(zone => zone.cropFlexSnapshot ?? cropFlexQuote(zone))
  const totalFees = sumRentalMoney(quotes.map(quote => quote?.enrollmentFeeVnd))
  const grandTotal = sumRentalMoney([totalCost, totalFees])
  const bySku = new Map()
  for (const item of recommendations) {
    const sku = item.sku || products.find(product => product.id === item.publicContentId)?.sku
    const key = sku || item.publicContentId || item.productName
    const group = bySku.get(key) ?? { id: key, sku, name: item.productName ?? products.find(product => product.id === item.publicContentId)?.title, quantity: 0 }
    group.quantity += item.quantity
    bySku.set(key, group)
  }
  const requestedArea = number(row.farmArea)
  const areaDifference = (baseline, label) => baseline > 0 && measured != null
    ? label + ' · ' + ((measured - baseline) * 10000).toLocaleString('vi-VN', { maximumFractionDigits: 2, signDisplay: 'exceptZero' }) +
      ' m² (' + ((measured - baseline) / baseline * 100).toLocaleString('vi-VN', { maximumFractionDigits: 3, signDisplay: 'exceptZero' }) + '%)'
    : null
  const differences = [areaDifference(declared, 'So với diện tích khai báo'), areaDifference(requestedArea, 'So với diện tích theo yêu cầu')].filter(Boolean)
  const images = (content.images ?? []).filter(canPreview)
  const zoneColumns = [
    { key: 'name', header: 'Khu vực', render: (name, zone) => <button type="button" className="app-ui-button"
      onClick={() => { setSelected(zone.key); setReviewZone(zone) }}>{name || 'Khu vực'}</button> },
    { key: 'crop', header: 'Cây trồng' },
    { key: 'area', header: 'Diện tích', render: (_, zone) => ha(polygonHa(zone.boundary) ?? number(zone.declaredAreaHa)) },
    { key: 'devices', header: 'Số thiết bị', render: (_, zone) => (zone.deviceRecommendations ?? []).reduce((sum, item) => sum + item.quantity, 0) },
    { key: 'boundary', header: 'Phương thức tạo ranh giới', render: (boundary, zone) => boundaryLabel(boundary, zone.fieldPoints, zone.boundaryMethod) },
    { key: 'verification', header: 'Xác minh', render: () => 'Chưa xác minh' },
  ]
  const renderZoneDevices = zone => {
    const items = zone.deviceRecommendations ?? []
    return <div key={zone.key} className="report-review-zone-body">
      <h4>{zone.name}</h4>
      {!items.length && <p>Chưa có thiết bị đề xuất.</p>}
        {items.length > 0 && <ul className="report-review-devices">{items.map((item, index) => {
          const product = products.find(entry => entry.id === item.publicContentId)
          const quantity = proposedQuantity(zones, item.publicContentId)
          return <li key={index}>
            {product?.hasImage ? <CatalogProductImage product={product} /> : <Icon name="sensor" size={24} />}
            <div><strong>{item.productName ?? product?.title ?? `Thiết bị #${item.publicContentId}`}</strong>
              <p>SKU {item.sku ?? product?.sku ?? '—'}</p>
              <p>{productMeasurements(item.measurementsJson ? item : product).map(measurementLabel).join(', ') || '—'}</p>
              {(item.technicalSpecifications ?? product?.technicalSpecifications) && <details><summary>Thông số kỹ thuật</summary>
                <p style={{ whiteSpace: 'pre-wrap' }}>{item.technicalSpecifications ?? product?.technicalSpecifications}</p>
              </details>}
              {item.installationLocation && <p>{item.installationLocation}</p>}
              {product && record?.status !== 'Approved' && <p>Kho hiện tại: {product.availableQuantity} · Tổng đề xuất: {quantity}</p>}
              {product && record?.status !== 'Approved' && product.availableQuantity < quantity && <p role="alert">Kho hiện tại không đủ cho đề xuất này.</p>}
              {product && item.monthlyRentVnd != null && product.estimatedMonthlyRentVnd !== item.monthlyRentVnd &&
                <p>Giá hiện hành: {formatVnd(product.estimatedMonthlyRentVnd)}/thiết bị/tháng.</p>}
            </div>
            <ReviewFacts fields={[
              ['Số lượng', item.quantity], ['Đơn giá thuê/tháng', formatVnd(item.monthlyRentVnd)],
              ['Thời hạn thuê', zone.rentalMonths ? zone.rentalMonths + ' tháng' : '—'],
              ['Thành tiền', formatVnd(rentalAmount([item], zone.rentalMonths ?? 0))],
            ]} />
          </li>
        })}</ul>}
        <ReviewFacts className="report-review-stats" fields={[
          ['Thời hạn thuê', zone.rentalMonths ? `${zone.rentalMonths} tháng` : null],
          ['Chi phí mỗi tháng', formatVnd(monthlyRental(zone))],
          ['Tổng tiền thuê Zone', formatVnd(periodRental(zone))],
        ]} />
        <CropFlexFacts zone={zone} showRental={false} />
    </div>
  }
  return <div className="online-report-summary report-review">
    {admin && <nav ref={tabNavigation} className="consultation-filters report-review-tab-nav" aria-label="Nội dung duyệt báo cáo">
      {reportReviewTabs
        .map(([key, label]) => <button key={key} type="button" aria-pressed={tab === key} onClick={() => setTab(key)}>{label}</button>)}
    </nav>}
    {visible('farm') && <>
    <section className="report-review-section">
      <h3>Thông tin chung báo cáo</h3>
      <ReviewFacts className="report-review-header-facts" fields={[
        ['Mã yêu cầu', '#' + row.id], ['Mã báo cáo', record ? '#' + record.id : 'Chưa lưu'],
        ['Phiên bản', record?.revision], ['Trạng thái', reportStatus[record?.status] ?? 'Chưa lập báo cáo'],
        ['Hình thức tư vấn', surveyChannel === 'ON_SITE' ? 'Khảo sát tại vườn' : 'Khảo sát trực tuyến miễn phí'],
        ['Kỹ sư phụ trách', record?.engineerName || row.engineerName],
        ['Thời gian tạo', record?.createdAt ? time(record.createdAt) : null],
        ['Vị trí theo yêu cầu', row.farmLocation], ['Diện tích theo yêu cầu', ha(row.farmArea)],
        ['Cây trồng theo yêu cầu', row.cropType],
        ...(record?.submittedAt ? [['Ngày gửi', time(record.submittedAt)]] : []),
        ...(record?.reviewedAt ? [['Thời điểm xử lý', time(record.reviewedAt)], ['Người xử lý', record.reviewerId ? 'Quản trị viên #' + record.reviewerId : null]] : []),
      ]} />
      <ReviewFacts fields={[
        ['Khách hàng', row.customerName], ['Điện thoại', row.phone], ['Email', row.email],
      ]} />
      <ReviewFacts className="report-review-notes" fields={[
        ['Nội dung yêu cầu của khách hàng', row.content],
        ...(record?.reviewNote ? [['Ghi chú xử lý', record.reviewNote]] : []),
      ]} />
    </section>
    <section className="report-review-section">
      <h3>Thông tin trang trại</h3>
      <ReviewFacts fields={[
        ['Tên trang trại', content.farmName || null], ['Địa chỉ', content.address],
        ['Cây trồng chính', content.crop], ['Nguồn thông tin', verification[content.verification]],
      ]} />
      <ReviewFacts className="report-review-stats" fields={[
        ['Diện tích khai báo', ha(declared)], ['Diện tích tính từ bản đồ', ha(measured)],
        ['Số khu vực canh tác', zones.length], ['Tổng diện tích các khu vực', ha(zoneAreas.length ? zoneAreas.reduce((a, b) => a + b, 0) : null)],
      ]} />
      {differences.length > 0 && <ul>{differences.map(value => <li key={value}>{value}</li>)}</ul>}
      <ReviewFacts className="report-review-notes" fields={[
        ['Tình trạng trang trại', content.description], ['Nhu cầu giám sát', content.monitoringNeeds],
        ['Ghi chú khảo sát', content.notes], ['Thời gian lắp đặt mong muốn', content.requestedInstallationAt ? time(
          hasTimeZone(content.requestedInstallationAt) ? content.requestedInstallationAt : content.requestedInstallationAt + '+07:00') : null],
      ].filter(([, value]) => value)} />
    </section>
    <section className="report-review-section">
      <h3>Ảnh minh chứng khảo sát</h3>
      {images.length ? <div className="report-review-photos">{images.map((image, index) => {
        const src = `data:${image.contentType};base64,${image.dataBase64}`
        const label = `Ảnh minh chứng khảo sát ${index + 1}`
        return <button key={index} type="button" className="app-ui-button" aria-label={`Xem ${label.toLowerCase()}`}
          onClick={() => setPhoto({ src, label })}><img src={src} alt={label} /></button>
      })}</div> : <p>Chưa có ảnh minh chứng khảo sát.</p>}
      {photo && <ManagementDialog title={photo.label} className="report-review-photo-dialog" closeLabel="Đóng ảnh" onClose={() => setPhoto(null)}>
        <img src={photo.src} alt={photo.label} />
      </ManagementDialog>}
    </section>
    {admin && <section className="report-review-section">
      <h3>Ranh giới nông trại</h3>
      <ConsultationReportMap farm={content} zones={[]} selected="farm" readOnly summary />
      <BoundaryPointList shape={content} label="Tọa độ · Trang trại" />
    </section>}
    </>}
    {visible('zone') && <section className="report-review-section">
      <h3>{compactZones ? 'Khu vực canh tác' : 'Bản đồ và khu vực canh tác'}</h3>
      {compactZones ? <>
        {(content.boundary || zones.some(zone => zone.boundary)) && <button type="button" className="app-ui-button"
          onClick={() => setFarmMapOpen(true)}><Icon name="mapPin" size={16} /> Xem bản đồ trang trại</button>}
        {zones.length ? <ul className="report-review-zone-list">
          {zones.map(zone => <li key={zone.key}>
            <div>
              <strong><i className="report-zone-swatch" style={{ background: zoneColor(zone.key) }} />{zone.name || 'Khu vực'}</strong>
              <span>{[zone.crop, ha(polygonHa(zone.boundary) ?? number(zone.declaredAreaHa)),
                (zone.deviceRecommendations ?? []).reduce((sum, item) => sum + item.quantity, 0) + ' thiết bị'].filter(Boolean).join(' · ')}</span>
            </div>
            <button type="button" className="app-ui-button" aria-label={'Xem chi tiết · ' + zone.name}
              onClick={() => setReviewZone(zone)}>Xem chi tiết <Icon name="chevron" size={16} /></button>
          </li>)}
        </ul> : <p>Chưa có khu vực canh tác.</p>}
        {farmMapOpen && <ManagementDialog title="Bản đồ trang trại" className="report-review-zone-dialog" onClose={() => setFarmMapOpen(false)}>
          <div className="report-review-zone-dialog__body">
            <ConsultationReportMap farm={content} zones={zones} selected="farm" readOnly summary />
            <p>{boundaryLabel(content.boundary, content.fieldPoints, content.boundaryMethod)}</p>
            <BoundaryPointList shape={content} label="Tọa độ · Trang trại" />
          </div>
        </ManagementDialog>}
      </> : <>
      <ConsultationReportMap farm={content} zones={zones} selected={selected} onSelect={setSelected} readOnly summary
        devicePoints={admin ? (content.devicePoints ?? []).filter(point => point.zoneKey === selected).map(point => ({ ...point,
          label: zones.find(zone => zone.key === point.zoneKey)?.deviceRecommendations?.find(item =>
            item.publicContentId === point.publicContentId)?.sku ?? '#' + point.publicContentId })) : undefined} />
      <p>{boundaryLabel(content.boundary, content.fieldPoints, content.boundaryMethod)}</p>
      <BoundaryPointList shape={content} label="Tọa độ · Trang trại" />
      {zones.filter(zone => !admin || zone.key === selected).map(zone => <BoundaryPointList key={zone.key} shape={zone} label={'Tọa độ · ' + zone.name} />)}
      {admin && <ProposedDeviceMap content={content} products={products} zoneKey={selected} showMap={false} />}
      <DataTable caption="Tổng hợp khu vực" columns={zoneColumns} rows={zones} rowKey="key" vietnamese />
      </>}
      {reviewZone && (compactZones ? <ZoneReviewDialog key={reviewZone.key} zone={reviewZone}
        checks={draftChecks ?? record?.surveyChecks} content={content} products={products}
        onDevicePointsChange={onDevicePointsChange} devices={renderZoneDevices(reviewZone)} onClose={() => setReviewZone(null)} />
        : <ManagementDialog title={reviewZone.name} closeLabel="Đóng hộp thoại" onClose={() => setReviewZone(null)}>
        <ReviewFacts fields={[
          ['Cây trồng', reviewZone.crop], ['Giai đoạn sinh trưởng', reviewZone.growth],
          ['Diện tích', ha(polygonHa(reviewZone.boundary) ?? number(reviewZone.declaredAreaHa))],
          ['Địa hình', reviewZone.terrain?.trim()], ['Tình trạng canh tác', reviewZone.cropCondition], ['Mô tả khu vực', reviewZone.description],
          ['Nguồn điện', power[reviewZone.power]], ['Ghi chú nguồn điện', reviewZone.powerNotes],
          ['Nguồn thông tin', verification[reviewZone.verification]], ['Ghi chú kỹ thuật', reviewZone.notes],
          ['Chức năng đo', [...new Set((reviewZone.deviceRecommendations ?? []).flatMap(item =>
            productMeasurements(item.measurementsJson ? item : products.find(product => product.id === item.publicContentId))))].map(measurementLabel).join(', ')],
        ].filter(([, value]) => value)} />
        <BoundaryPointList shape={reviewZone} />
      </ManagementDialog>)}
    </section>}
    {visible('rental') && <section className="report-review-section">
      <h3>Đề xuất kỹ thuật</h3>
      <ReviewFacts className="report-review-stats" fields={[
        ['Tổng số khu vực', zones.length], ['Tổng số thiết bị', recommendations.reduce((sum, item) => sum + item.quantity, 0)],
        ['Tổng chi phí thuê dự kiến', formatVnd(totalCost)],
      ]} />
      {content.rentalMonths && <p>Thời hạn thuê của báo cáo: {content.rentalMonths} tháng</p>}
      {!compactZones && !!farmDevices?.devices?.length && <div className="report-review-zone-body">
        <h4>Thiết bị dùng chung cấp nông trại</h4>
        <p>Thời hạn thuê: {farmPricing?.rentalMonths ?? '—'} tháng · Thành tiền: {formatVnd(farmPricing?.rentalTotalVnd)}</p>
        <ul className="report-review-devices report-review-farm-devices" aria-label="Thiết bị dùng chung cấp nông trại">
          {farmDevices.devices.map(item => <li key={item.publicContentId}><div>
              <strong>{item.productName ?? item.sku}</strong>
              <p>Số lượng {item.quantity} · {formatVnd(item.monthlyRentVnd)}/tháng mỗi thiết bị</p>
            </div></li>)}
        </ul>
        <p>Bước duyệt phương án thiết bị cấp trang trại hiện chỉ khả dụng trong môi trường kiểm thử cô lập.</p>
      </div>}
      {!compactZones && <DataTable caption="Phương án thuê theo khu vực" rows={zones} rowKey="key" vietnamese columns={[
        { key: 'name', header: 'Khu vực', render: (name, zone) => <span><i className="report-zone-swatch"
          style={{ background: zoneColor(zone.key) }} />{name || 'Khu vực'}</span> },
        zoneColumns[3],
        { key: 'rentalMonths', header: 'Thời hạn thuê', render: months => months ? months + ' tháng' : '—' },
        { key: 'cost', header: 'Chi phí thuê', render: (_, zone) => <>{formatVnd(periodRental(zone))}
          <small className="report-zone-package">{cropFlexLabels[(zone.cropFlexSnapshot ?? zone.cropFlex)?.packageCode] ?? 'Chưa áp dụng CropFlex'}</small></> },
        { key: 'details', header: 'Chi tiết', render: (_, zone) => <button type="button" className="app-ui-button"
          aria-label={'Xem thiết bị · ' + zone.name} aria-expanded={deviceZoneKey === zone.key} onClick={() => setDeviceZoneKey(deviceZoneKey === zone.key ? null : zone.key)}>Xem thiết bị</button> },
      ]} />}
      {!compactZones && zones.filter(zone => zone.key === deviceZoneKey).map(renderZoneDevices)}
      {bySku.size > 0 && <><h4>Tổng hợp thiết bị theo SKU</h4>
        <DataTable caption="Tổng hợp thiết bị theo SKU" rows={[...bySku.values()]} vietnamese
          columns={[{ key: 'sku', header: 'SKU' }, { key: 'name', header: 'Tên thiết bị' }, { key: 'quantity', header: 'Tổng số lượng', align: 'end' }]} /></>}
      <p className="report-review-total">Tổng chi phí thuê dự kiến <strong>{formatVnd(totalCost)}</strong></p>
      <p className="report-review-total">Tổng phí đăng ký CropFlex <strong>{formatVnd(totalFees)}</strong></p>
      <p className="report-review-total">Tổng chi phí dự kiến <strong>{formatVnd(grandTotal)}</strong></p>
    </section>}
    {admin && tab === 'history' && <section className="report-review-section">
      <h3>Phiên bản báo cáo</h3>
      {previous && <ReportRevisionChanges consultationId={row.id} previous={previous} content={content} />}
      <DataTable caption="Lịch sử báo cáo" rows={versions} rowKey="id" vietnamese columns={[
        { key: 'revision', header: 'Phiên bản', render: (revision, item) => <Link to={'/app/consultations/' + row.id +
          (inlineReport ? '?section=survey&reportId=' : '/survey/') + item.id}>
          Phiên bản {revision}</Link> },
        { key: 'status', header: 'Trạng thái', render: value => reportStatus[value] ?? 'Không xác định' },
        { key: 'submittedAt', header: 'Thời điểm gửi', render: value => value ? time(value) : '—' },
        { key: 'reviewNote', header: 'Ghi chú xử lý' },
      ]} />
    </section>}
    {visible('zone') && !!(draftChecks ?? record?.surveyChecks)?.length && <section className="report-review-section">
      <h3>Thông tin cần xác minh</h3>
      {zones.map(zone => <span key={zone.key} id={'report-verify-' + zone.key} />)}
      <VerificationTable clientPageSize={compactZones ? 5 : undefined}
        verification={{ checks: draftChecks ?? record?.surveyChecks, results: record?.approvedVerification?.results ?? [] }} />
    </section>}
    {admin && <nav className="report-review-tab-footer" aria-label="Chuyển mục báo cáo">
      {previousTab && <button type="button" className="app-ui-button" onClick={() => changeTabFromFooter(previousTab[0])}>
        ← {previousTab[1]}
      </button>}
      {nextTab && <button type="button" className="app-ui-button report-review-next" onClick={() => changeTabFromFooter(nextTab[0])}>
        {nextTab[1]} →
      </button>}
    </nav>}
  </div>
}

export function useConsultationReports(id, enabled = true, focusReportId = null) {
  return useApiQuery('online-report:' + id + ':' + (focusReportId ?? ''), signal => api.request('/api/consultations/' + id + '/online-report', { signal, query: focusReportId ? { focusReportId } : undefined }), enabled)
}

export default function OnlineConsultationReport({ row, editable, admin, canReview = admin, editorHandle, processingVersion = 0, surveyChannel = 'ONLINE',
  hideWhenEmpty = false, arrivalImages = [], canSubmit = true, submitBlockedReason, onSubmitted, onReviewed, mode, title, reportId, reportQuery, adjustment, inlineReport }) {
  const navigate = useNavigate()
  const expansionQuery = useConsultationExpansion(row.zoneExpansionId ? row.id : null)
  const expansion = expansionQuery.data
  const zoneLimit = expansion ? 1 : 100
  const applyTerm = (zone, installationAt = form?.requestedInstallationAt) => expansion ? { ...zone,
    rentalMonths: expansion.months, expansionTerm: estimateExpansionTerm(expansion, new Date(), installationAt) } : zone
  const FarmFields = adjustment ? 'fieldset' : Fragment
  const [pricingOpen, setPricingOpen] = useState(false)
  const dedicatedEditor = mode === 'edit'
  const dedicatedView = mode === 'view'
  const path = '/api/consultations/' + row.id + '/online-report'
  const standaloneQuery = useConsultationReports(row.id, !reportQuery)
  const query = reportQuery ?? standaloneQuery
  const catalog = useApiQuery('online-report-products:' + Boolean(admin), async signal => {
    if (!admin) return api.request('/api/consultations/rental-catalog', { signal })
    const products = await api.request('/api/admin/inventory/products', { signal })
    return products.filter(product => product.publicContentId).map(product => ({ ...product, id: product.publicContentId }))
  }, true, 30_000)
  const hardware = useInstallationHardware(Boolean(editable && !admin))
  const [form, setForm] = useState(null)
  const policyPath = '/api/consultations/' + row.id + '/crop-flex-policy'
  const policyQuery = useApiQuery(policyPath, signal => api.request(policyPath, { signal, toast: false }), Boolean(form && editable && !admin))
  const policy = validReportCropFlexPolicy(policyQuery.data) ? policyQuery.data : null
  const [comparisonPolicy, setComparisonPolicy] = useState(null)
  const [step, setStep] = useState(0)
  const [collapsed, setCollapsed] = useState(false)
  const [collapseDialog, setCollapseDialog] = useState(false)
  const [selected, setSelected] = useState('farm')
  const [newZone, setNewZone] = useState(null)
  const [zoneEditor, setZoneEditor] = useState(null)
  const [measurementFilter, setMeasurementFilter] = useState('')
  const measurementPopoverId = useId()
  const measurementOptions = new Map()
  for (const product of catalog.data ?? []) {
    for (const value of productMeasurements(product)) {
      const key = measurementKey(value)
      if (key && !measurementOptions.has(key))
        measurementOptions.set(key, measurementLabel(value))
    }
  }
  const activeMeasurement = measurementOptions.has(measurementFilter) ? measurementFilter : ''
  const measurementZone = zoneEditor?.value.key
  const measurementMissing = Boolean(catalog.data && measurementFilter && !activeMeasurement)
  useEffect(() => { setMeasurementFilter('') }, [measurementZone])
  useEffect(() => { if (measurementMissing) setMeasurementFilter('') }, [measurementMissing])
  const [fieldBoundary, setFieldBoundary] = useState(null)
  const [boundaryEdit, setBoundaryEdit] = useState(null)
  const [boundaryExit, setBoundaryExit] = useState(null)
  const [deleteTarget, setDeleteTarget] = useState(null)
  const [fieldPosition, setFieldPosition] = useState(null)
  const [outsideBoundaryWarning, setOutsideBoundaryWarning] = useState(false)
  const [collectionChoice, setCollectionChoice] = useState(null)
  const [drawZoneChoice, setDrawZoneChoice] = useState(false)
  const [locatingFieldPoint, setLocatingFieldPoint] = useState(false)
  const [zonePaused, setZonePaused] = useState(false)
  const saveDraftButton = useRef(null)
  const [discardZone, setDiscardZone] = useState(false)
  const [fieldErrors, setFieldErrors] = useState({})
  const [submitDialog, setSubmitDialog] = useState(false)
  const [showSubmitIssues, setShowSubmitIssues] = useState(false)
  const [serverSubmitIssues, setServerSubmitIssues] = useState([])
  const [submitFailure, setSubmitFailure] = useState('')
  const [unconfirmedSubmit, setUnconfirmedSubmit] = useState(null)
  const submitIssuesRef = useRef(null)
  const [mapMode, setMapMode] = useState(null)
  const [resumeMap, setResumeMap] = useState(null)
  const mapDraftHandle = useRef(null)
  const [permissionLost, setPermissionLost] = useState(false)
  const [confirmedFarmRental, setConfirmedFarmRental] = useState(null)
  const editingRecord = useRef(null)
  const editorProcessingVersion = useRef(0)
  const mutation = useRef(false)
  const reportRef = useRef(null)
  const zoneNameRef = useRef(null)
  const addZoneRef = useRef(null)
  const [zoneDialog, setZoneDialog] = useState(false)
  const [drawTarget, setDrawTarget] = useState(null)
  const [exitPath, setExitPath] = useState(null)
  const [showReport, setShowReport] = useState(admin)
  const [view, setView] = useState(null)
  const [dirty, setDirty] = useState(false)
  const [busy, setBusy] = useState(false)
  const [reading, setReading] = useState(false)
  const [error, setError] = useState('')
  const [decision, setDecision] = useState(null)
  const [note, setNote] = useState('')
  const rows = query.data ?? []
  const latest = rows[0]
  const unsavedDraft = dirty || Boolean(form && step !== draftStep(editingRecord.current?.content))
  const depositPolicy = useApiQuery("adjustment-deposit-policy:" + row.id,
    signal => api.request("/api/admin/rental-deposit-policies/current", { signal }), Boolean(admin && adjustment && dedicatedView))
  const record = dedicatedView ? rows.find(r => r.id === reportId) : rows.find(r => r.id === view) ?? latest
  const opened = useRef(false)
  const paidZones = form?.zones.filter(zone => paidCropFlex(zone.cropFlex)) ?? []
  const stalePolicy = [...paidZones, zoneEditor?.value, newZone].some(zone => staleCropFlex(zone, policy))
  const promptedPolicy = useRef(null)
  const cropFlexEnabled = Boolean(form && editable && !admin)
  useEffect(() => {
    if (!cropFlexEnabled) return
    window.addEventListener('focus', policyQuery.reload)
    return () => window.removeEventListener('focus', policyQuery.reload)
  }, [cropFlexEnabled, policyQuery.reload])
  useEffect(() => {
    if (policyQuery.error?.status === 403) {
      setPermissionLost(true)
      setError(reportError(policyQuery.error))
    }
  }, [policyQuery.error])
  useEffect(() => {
    if (!stalePolicy || busy || comparisonPolicy || promptedPolicy.current === policy.policyVersionId) return
    promptedPolicy.current = policy.policyVersionId
    setSubmitDialog(false)
    setComparisonPolicy(policy)
  }, [stalePolicy, busy, comparisonPolicy, policy])

  function acceptCropFlexPolicy(accepted) {
    const confirmZone = zone => staleCropFlex(zone, accepted)
      ? { ...zone, cropFlex: selectCropFlex(zone.cropFlex.packageCode, accepted) } : zone
    update(content => ({ ...content, zones: content.zones.map(confirmZone) }))
    setZoneEditor(editor => editor && { ...editor, original: confirmZone(editor.original), value: confirmZone(editor.value) })
    setNewZone(confirmZone)
    setComparisonPolicy(null)
    setError('')
  }

  function matchesArrivalImage(image) {
    return arrivalImages.some(arrival =>
      arrival.contentType === image.contentType && arrival.dataBase64 === image.dataBase64)
  }

  function validateSurveySelection(images) {
    if (images.some(matchesArrivalImage)) {
      return 'Ảnh này đã được dùng để xác nhận đến trang trại. Vui lòng chọn ảnh minh chứng khảo sát khác.'
    }
  }

  function surveyImages(content) {
    const images = content.images ?? []
    if (content.surveyChannel === 'ONLINE' || !arrivalImages.length) return images
    // Older on-site reports may have copied arrival evidence into the report payload.
    return images.filter(image => !matchesArrivalImage(image))
  }

  useEffect(() => {
    if (mode || (!unsavedDraft && !zoneEditor && !mapMode && !newZone && !fieldBoundary)) return
    const warn = event => { event.preventDefault(); event.returnValue = '' }
    const link = event => {
      const target = event.target.closest?.('a[href]')
      if (!target || event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey ||
          target.target || target.hasAttribute('download') || target.origin !== location.origin ||
          target.pathname === location.pathname && target.search === location.search) return
      event.preventDefault()
      event.stopPropagation()
      setExitPath(target.pathname + target.search + target.hash)
    }
    window.addEventListener('beforeunload', warn)
    document.addEventListener('click', link, true)
    return () => { window.removeEventListener('beforeunload', warn); document.removeEventListener('click', link, true) }
  }, [mode, unsavedDraft, zoneEditor, mapMode, newZone, fieldBoundary])

  useEffect(() => {
    if (!dedicatedEditor || !editable || opened.current || query.loading || query.error || expansionQuery.loading || expansionQuery.error) return
    opened.current = true
    void edit()
    // Initialize once for this mounted editor. Saving must not reset its workspace.
  }, [dedicatedEditor, editable, query.loading, query.error, expansionQuery.loading, expansionQuery.error, expansion])

  function update(updateContent) {
    setForm(updateContent)
    setDirty(true)
    setServerSubmitIssues([])
  }

  async function edit() {
    if (query.loading || query.error || expansionQuery.loading || expansionQuery.error || mutation.current) return
    let report = latest
    if (report && !dedicatedEditor) {
      mutation.current = true
      setBusy(true)
      setError('')
      try {
        const refreshed = await api.request(path)
        query.replaceData(refreshed)
        report = refreshed[0]
        if (!report || !['Draft', 'Returned'].includes(report.status)) {
          setCollapsed(false)
          setForm(null)
          setError('Bản nháp hiện không còn ở trạng thái có thể chỉnh sửa. Vui lòng kiểm tra lại hồ sơ.')
          return
        }
      } catch (err) {
        setError(reportError(err))
        return
      } finally { mutation.current = false; setBusy(false) }
    }
    editingRecord.current = report
    editorProcessingVersion.current = processingVersion
    setFieldErrors({})
    const base = report?.content ?? initial(row)
    const content = expansion ? { ...base, farmName: expansion.farmName, address: expansion.farmAddress || row.farmLocation,
      declaredArea: polygonHa(expansion.farmBoundary), areaUnit: 'ha', boundary: expansion.farmBoundary, fieldPoints: null } : base
    const workspace = content.draftEditor
    const restorePoints = value => value ? { ...value, points: orderedPoints(value.points, value.target) } : null
    setFieldBoundary(surveyChannel === 'ON_SITE' ? restorePoints(workspace?.fieldBoundary) : null)
    setBoundaryEdit(restorePoints(workspace?.boundaryEdit))
    setFieldPosition(null)
    promptedPolicy.current = null
    setShowSubmitIssues(false)
    setServerSubmitIssues([])
    setSubmitFailure('')
    const zones = content.zones.map(zone => applyTerm({
      ...reopenCropFlex(zone), rentalMonths: zone.rentalMonths ?? (zone.deviceRecommendations?.length ? content.rentalMonths : null),
    }, content.requestedInstallationAt))
    setForm({ ...content, zones, images: surveyImages(content) })
    setStep(draftStep(content))
    setSelected(workspace?.boundaryEdit?.target ?? workspace?.map?.target ?? workspace?.selectedTarget ?? workspace?.zone?.key ?? 'farm')
    setResumeMap(workspace?.map ?? null)
    setNewZone(workspace?.drawingZone ? applyTerm(workspace.drawingZone) : null)
    const zone = workspace?.zone
    setZoneEditor(zone ? { original: zones.find(item => item.key === zone.key), value: applyTerm(zone), creating: workspace.creatingZone } : null)
    setZonePaused(Boolean(workspace?.zonePaused))
    setError(''); setView(null); setCollapsed(false)
  }

  function addZone(draw = false, content = form, fieldMethod = null) {
    if (zonePaused && zoneEditor) { setZonePaused(false); return }
    if (content.zones.length >= zoneLimit || !content.boundary) return
    const key = globalThis.crypto?.randomUUID?.() ?? 'xxxxxxxx-xxxx-4xxx-yxxx-xxxxxxxxxxxx'.replace(/[xy]/g,
      c => { const n = globalThis.crypto.getRandomValues(new Uint8Array(1))[0] & 15; return (c === 'x' ? n : (n & 3) | 8).toString(16) })
    let index = 0
    let name
    do { name = 'Zone ' + (index < 26 ? String.fromCharCode(65 + index) : index + 1); index++ }
    while (content.zones.some(z => z.name === name))
    const zone = applyTerm({ key, name: expansion?.zoneName ?? name, crop: expansion?.crop ?? '', declaredAreaHa: expansion?.areaHa ?? '', power: '',
      monitoring: [], verification: 'UNVERIFIED', boundary: null, deviceRecommendations: [], cropFlex: { packageCode: 'NONE' } })
    if (draw) {
      setNewZone(zone)
      if (fieldMethod) setFieldBoundary({ target: key, points: [], method: fieldMethod })
      else setDrawTarget(key)
    } else {
      openZone(zone, true)
    }
  }
  function openZone(zone, creating = false) {
    if (zonePaused && zoneEditor) { setZonePaused(false); return }
    setFieldErrors({})
    setZoneEditor({ original: zone, value: zone, creating })
  }

  function closeZone() {
    if (busy) return
    if (zoneEditor.original !== zoneEditor.value) setDiscardZone(true)
    else discardZoneEditor()
  }

  function discardZoneEditor() {
    if (zoneEditor?.creating && selected === zoneEditor.value.key) setSelected('farm')
    setZoneEditor(null)
    setZonePaused(false)
  }

  function afterBoundaryEdit(action) {
    if (!boundaryEdit) { action(); return true }
    setBoundaryExit(() => action)
    return false
  }

  function selectBoundary(key) {
    if (key === selected) return true
    return afterBoundaryEdit(() => setSelected(key))
  }

  function focusField(name, scope = reportRef.current) {
    requestAnimationFrame(() => {
      const field = scope?.querySelector('[data-report-field="' + name + '"]')
      const control = field?.matches('.ant-picker') ? field.querySelector('input') : field
      control?.focus()
    })
  }

  function goTo(next) {
    if (busy || reading) {
      setError('Chờ thao tác hiện tại hoàn tất trước khi chuyển bước.')
      return
    }
    if (zoneEditor && !zonePaused) setZonePaused(true)
    if (next !== 1 && mapMode) {
      const map = mapDraftHandle.current?.snapshot()
      if (map) setResumeMap(map)
      setMapMode(null)
    }
    setFieldErrors({})
    setError('')
    setStep(next)
  }

  function saveZone(next) {
    const { value, creating } = zoneEditor
    const errors = {}
    const recommendations = value.deviceRecommendations ?? []
    const overStock = recommendations.find(item => item.quantity > (catalog.data?.find(product =>
      product.id === item.publicContentId)?.availableQuantity ?? 0) -
      proposedQuantity(form.zones.filter(zone => zone.key !== value.key), item.publicContentId))
    const needsCatalog = !adjustment || recommendations.some(item => item.quantity >
      (zoneEditor.original?.deviceRecommendations?.find(old => old.publicContentId === item.publicContentId)?.quantity ?? 0))
    if (needsCatalog && recommendations.length && (!catalog.data || catalog.error)) errors.devices = 'Cần tải danh mục thiết bị để kiểm tra tồn kho.'
    else if (overStock && (!adjustment || overStock.quantity > (zoneEditor.original?.deviceRecommendations?.find(item => item.publicContentId === overStock.publicContentId)?.quantity ?? 0))) errors.devices = 'Số lượng đề xuất vượt tồn kho hoặc thiết bị đã ngừng cung cấp.'
    if (!expansion && (!adjustment || value.rentalMonths != null && value.rentalMonths !== "") && !validRentalMonths(value.rentalMonths))
      errors.rentalMonths = rentalMonthsError
    else if (!adjustment && paidCropFlex(value.cropFlex) && !cropFlexQuote(value))
      errors.cropFlex = 'Cần thiết bị, thời hạn thuê và số tiền hợp lệ cho gói CropFlex. Bạn vẫn có thể lưu bản nháp.'
    if (!adjustment && !value.name?.trim()) errors.name = 'Vui lòng nhập tên khu vực.'
    if (!adjustment && (!value.boundary || value.declaredAreaHa) && (!(number(value.declaredAreaHa) > 0) || number(value.declaredAreaHa) > 1e12))
      errors.declaredAreaHa = 'Nhập diện tích lớn hơn 0 và không vượt quá 10¹² ha.'
    setFieldErrors(errors)
    const first = Object.keys(errors)[0]
    if (first) { focusField(first, zoneNameRef.current?.closest('dialog')); return }
    const zone = adjustment ? value : { ...value, name: value.name.trim(), reason: '' }
    const content = { ...form, zones: creating ? [...form.zones, zone] : form.zones.map(z => z.key === zone.key ? zone : z) }
    update(content)
    setError('')
    setSelected(zone.key)
    setZoneEditor(null)
    showToast('success', creating ? 'Đã thêm khu vực ' + zone.name + ' vào báo cáo.' : 'Đã cập nhật thông tin khu vực ' + zone.name + '.')
    if (next) addZone(true, content)
  }

  function deleteBoundary() {
    const key = deleteTarget
    const wholeFarm = key === 'farm'
    update({
      ...form,
      ...(wholeFarm ? { boundary: null, fieldPoints: null, fieldClosure: null, boundaryMethod: null, polygonAreaM2: null,
        verifiedFarmChecks: withoutCheck(form.verifiedFarmChecks, 'boundary') } : {}),
      zones: wholeFarm ? [] : form.zones.filter(zone => zone.key !== key),
    })
    if (wholeFarm || zoneEditor?.value.key === key) {
      setZoneEditor(null)
      setZonePaused(false)
    }
    if (wholeFarm || fieldBoundary?.target === key) {
      setFieldBoundary(null)
      setFieldPosition(null)
      setLocatingFieldPoint(false)
    }
    if (wholeFarm || newZone?.key === key) setNewZone(null)
    if (wholeFarm || drawTarget === key) setDrawTarget(null)
    if (wholeFarm || resumeMap?.target === key) setResumeMap(null)
    if (wholeFarm || boundaryEdit?.target === key) setBoundaryEdit(null)
    setError('')
    setDeleteTarget(null)
    setSelected('farm')
  }

  function checkedBoundary(key, boundary) {
    if (expansion && key === 'farm') throw new Error('Ranh giới trang trại chỉ đọc.')
    const farm = key === 'farm' ? boundary : form.boundary
    const creatingZone = newZone?.key === key
    const pausedZone = zoneEditor?.creating ? zoneEditor.value : null
    const entries = [...form.zones, ...[pausedZone, creatingZone ? newZone : null].filter(Boolean)]
    const target = entries.find(zone => zone.key === key)
    if (key !== 'farm' && !target) throw new Error('Không tìm thấy khu vực cần lưu ranh giới.')
    const zones = entries.map(zone => zone.key === key ? { ...zone, boundary } : zone)
    if (key !== 'farm' && boundary && !farm) throw new Error('Vẽ ranh giới trang trại trước khi vẽ khu vực.')
    const shapes = zones.filter(z => z.boundary)
    for (const zone of shapes) {
      if (farm && !isPolygonInsidePolygon(zone.boundary, farm))
        throw new Error(zone.name + ' phải nằm trong ranh giới trang trại.')
    }
    if (key !== 'farm' && boundary) {
      const zone = zones.find(z => z.key === key)
      const overlap = [...shapes, ...(expansion?.existingZones ?? []).filter(z => z.boundary)].find(z => z.key !== key && intersect(featureCollection([
        polygon(z.boundary.coordinates), polygon(boundary.coordinates),
      ])))
      if (overlap) throw new Error(zone.name + ' chồng lấn với ' + overlap.name + '.')
    }
  }

  function changeBoundary(key, boundary, fieldPoints = null, fieldClosure = null, boundaryMethod = fieldPoints ? null : "DRAWN") {
    if (key === 'center') { update({ ...form, ...boundary }); return }
    checkedBoundary(key, boundary)
    const polygonAreaM2 = calculatePolygonArea(boundary)
    const fields = { boundary, fieldPoints, fieldClosure, boundaryMethod, polygonAreaM2 }
    const creatingZone = newZone?.key === key
    if (zoneEditor?.creating && zoneEditor.value.key === key) {
      setZoneEditor(editor => ({ ...editor, value: { ...editor.value, ...fields } }))
      setZonePaused(false)
      setDirty(true)
      return
    }
    if (creatingZone) {
      setFieldErrors({})
      setZoneEditor({ original: newZone, value: { ...newZone, ...fields }, creating: true })
      setZonePaused(false)
      setSelected(key)
      setNewZone(null)
      setDirty(true)
      return
    }
    update(key === 'farm' ? { ...form, ...fields, verifiedFarmChecks: withoutCheck(form.verifiedFarmChecks, 'boundary') }
      : { ...form, zones: form.zones.map(zone => zone.key === key
        ? { ...zone, ...fields, verifiedChecks: withoutCheck(zone.verifiedChecks, 'boundary') } : zone) })
  }

  function saveBoundaryEdit(continueWith) {
    try {
      const original = selectedShape
      const first = boundaryEdit.points[0]
      const closure = original.fieldClosure
      const start = closure?.startPoint
      const validClosure = start && first?.latitude === start.latitude && first?.longitude === start.longitude &&
        (!start.id || first.id === start.id)
      changeBoundary(boundaryEdit.target, fieldPolygon(boundaryEdit.points), boundaryEdit.points,
        validClosure ? closure : null, original.boundaryMethod)
      setBoundaryEdit(null)
      setBoundaryExit(null)
      setError('')
      if (continueWith) {
        if (zoneEditor?.creating) setZonePaused(true)
        continueWith()
      }
    } catch (err) { setError(boundaryError(err)) }
  }

  const boundaryError = err => err.message.startsWith('Ranh giới')
    ? 'Ranh giới không hợp lệ. Kiểm tra điểm trùng, thẳng hàng và đường tự cắt.' : err.message

  function completeFieldBoundary(fieldClosure = null) {
    try {
      const { target, points } = fieldBoundary
      changeBoundary(target, fieldPolygon(points), points, fieldClosure ? {
        closedAt: fieldClosure.closedAt,
        startPoint: { ...fieldClosure.startPoint, status: 'CONFIRMED', confirmedAt: fieldClosure.startPoint.confirmedAt ?? fieldClosure.closedAt },
        closingPoint: { ...fieldClosure.closingPoint, status: 'CONFIRMED', confirmedAt: fieldClosure.closedAt },
        distanceMeters: fieldClosure.distanceMeters,
      } : null)
      setFieldBoundary(null)
      setFieldPosition(null)
      setError('')
    } catch (err) { setError(boundaryError(err)) }
  }

  function replace(saved) {
    query.replaceData([saved, ...rows.filter(r => r.id !== saved.id)])

  }

  function submissionIssues() {
    const issues = []
    const add = (scope, message, target, field, zoneKey) => issues.push({ scope, message, target, field, zoneKey })
    if (!canSubmit) add('Tiến độ khảo sát', submitBlockedReason ?? 'Hồ sơ chưa ở trạng thái cho phép gửi báo cáo.')
    if (reading || locatingFieldPoint) add('Thao tác đang xử lý', 'Chờ xử lý xong ảnh hoặc tọa độ rồi thử lại.')
    if (currentWorkspace() || mapMode) add('Bản nháp đang chỉnh sửa', 'Hoàn tất hoặc hủy thao tác trên khu vực hay ranh giới trước khi gửi.', 1)
    if (legacyFarmItems.length)
      add('Thiết bị cấp trang trại', 'Chuyển UAV và UAV Gateway ra khỏi các khu vực trước khi gửi.', 1, 'farmDevices')
    const farm = form.farmDevices ?? emptyFarmDevices
    if (showFarmDevices && (!farmDefaultsReady || farm.devices.length !== 2 ||
      defaultFarmRoles.some(role => !farm.devices.some(item => item.deploymentRole === role && item.quantity === 1))))
      add('Thiết bị cấp trang trại', 'Mỗi trang trại cần một UAV và một UAV Gateway khả dụng trước khi gửi.', 1, 'farmDevices')
    for (const item of farm.devices) {
      const product = catalogById.get(item.publicContentId)
      const scope = item.sku ?? product?.sku ?? 'Thiết bị cấp trang trại'
      if (catalog.data && (!product || item.quantity > product.availableQuantity))
        add(scope, 'Kiểm tra SKU và số lượng còn khả dụng trong danh mục cho thuê.', 1, 'farmDevices')
    }
    for (const [field, message] of Object.entries(farmSubmissionFields(form, surveyChannel === 'ON_SITE')))
      if (!expansion || field === 'requestedInstallationAt') add('Thông tin trang trại', message, 0, field)
    if (!form.boundary) add('Bản đồ và ranh giới', 'Chưa xác định ranh giới trang trại trên bản đồ.', 1)
    else if (zonesHa(form.zones) - polygonHa(form.boundary) > .0001)
      add('Bản đồ và ranh giới', 'Tổng diện tích các khu vực vượt diện tích trang trại đo từ bản đồ.', 1)
    if (!form.zones.length) add('Khu vực', 'Hãy thêm ít nhất một khu vực canh tác.', 1)
    if (expansion && form.zones.length && (form.zones.length !== 1 || !form.zones[0].boundary))
      add('Khu vực', 'Xác định ranh giới cho đúng một khu vực mới.', 1)
    const quotes = form.zones.map(zone => {
      const scope = zone.name?.trim() || 'Khu vực chưa có tên'
      const zoneIssue = (message, field) => add(scope, message, 1, field, zone.key)
      for (const [field, message] of Object.entries(zoneSubmissionFields(zone, surveyChannel === 'ON_SITE')))
        if (!expansion || field !== 'rentalMonths') zoneIssue(message, field)
      const quote = cropFlexQuote(zone)
      if (!quote) {
        if (paidCropFlex(zone.cropFlex)) zoneIssue(`Gói ${cropFlexLabels[zone.cropFlex.packageCode]} chưa đủ điều kiện tính phí.`, 'cropFlex')
        else zoneIssue('Kiểm tra thiết bị, thời hạn, gói CropFlex và giới hạn số tiền của báo cáo.', 'devices')
      }
      return quote
    })
    if (quotes.every(Boolean) && sumRentalMoney(quotes.map(quote => quote.zoneTotalVnd)) === null)
      add('Thiết bị và CropFlex', 'Tổng chi phí báo cáo vượt giới hạn hệ thống.')
    return issues
  }

  function revealSubmissionIssues() {
    setShowSubmitIssues(true)
    requestAnimationFrame(() => submitIssuesRef.current?.focus())
  }

  function captureServerIssues(error) {
    const details = error.errors?.filter(item => item?.message) ?? []
    const issues = details.map(item => {
      const [, zoneKey, field] = /^zones\.([\w-]+)\.(\w+)$/i.exec(item.field ?? '') ?? []
      const zone = form.zones.find(entry => entry.key === zoneKey)
      if (zone) return { scope: zone.name, message: item.message, target: 1, zoneKey, field }
      if (item.field?.startsWith('farm.')) return { scope: 'Thông tin trang trại', message: item.message, target: 0, field: item.field.slice(5) }
      if (item.field === 'boundary' || item.field?.startsWith('map.') || item.field === 'report.workspace')
        return { scope: 'Bản đồ và ranh giới', message: item.message, target: 1 }
      return { scope: 'Máy chủ', message: item.message }
    })
    setServerSubmitIssues(issues.length ? issues : [{ scope: 'Máy chủ', message: reportError(error) }])
    setSubmitDialog(false)
    revealSubmissionIssues()
  }

  function editIssue({ target, zoneKey, field, message }) {
    setStep(target)
    setError('')
    if (field === 'farmDevices' && showFarmDevices) {
      requestAnimationFrame(() => {
        const section = reportRef.current?.querySelector('[data-report-field="farmDevices"]')
        section?.scrollIntoView({ block: 'start' })
        section?.focus({ preventScroll: true })
      })
      return
    }
    if (target === 1 && (!zoneKey || field === 'boundary')) {
      setSelected(zoneKey ?? 'farm')
      requestAnimationFrame(() => reportRef.current?.querySelector('.online-map-heading')?.scrollIntoView?.({ block: 'center' }))
      return
    }
    if (zoneKey) {
      const zone = form.zones.find(entry => entry.key === zoneKey)
      if (zone && (!zoneEditor || zoneEditor.value.key === zoneKey)) {
        setSelected(zoneKey)
        if (zoneEditor) setZonePaused(false)
        else openZone(zone)
      } else if (zoneEditor) {
        setError('Hoàn tất hoặc hủy khu vực đang chỉnh sửa trước khi mở khu vực khác.')
        return
      }
    }
    if (field) {
      setFieldErrors(errors => ({ ...errors, [field]: message }))
      requestAnimationFrame(() => focusField(field, zoneKey ? zoneNameRef.current?.closest('dialog') : reportRef.current))
    }
  }

  function confirmSubmit() {
    if (unconfirmedSubmit) { checkSubmissionStatus(); return }
    setError('')
    setSubmitFailure('')
    setServerSubmitIssues([])
    if (submissionIssues().length) { revealSubmissionIssues(); return }
    setShowSubmitIssues(false)
    if (stalePolicy) setComparisonPolicy(policy)
    else setSubmitDialog(true)
  }

  function completeSubmission(saved) {
    replace(saved)
    setForm(null)
    setSubmitDialog(false)
    setUnconfirmedSubmit(null)
    setShowReport(true)
    showToast('success', () => <div><strong>Gửi báo cáo thành công</strong><div>Báo cáo đã được gửi đến quản trị viên phê duyệt.</div></div>,
      { toastId: 'online-report-submitted-' + saved.id + '-' + saved.version })
    onSubmitted?.()
  }

  function failSubmission(message) {
    setSubmitDialog(false)
    setSubmitFailure(message)
    requestAnimationFrame(() => submitIssuesRef.current?.focus())
  }

  async function reconcileSubmission(attempt, reason) {
    try {
      const reports = await api.request(path, { retry: false, toast: false })
      const latestReport = reports[0]
      if (latestReport?.id === attempt.id && latestReport.version > attempt.version &&
          latestReport.submittedAt && ['Pending', 'Approved', 'Returned'].includes(latestReport.status)) {
        completeSubmission(latestReport)
        return true
      }
      if (latestReport?.id === attempt.id && latestReport.version === attempt.version && latestReport.status === 'Draft') {
        setUnconfirmedSubmit(null)
        failSubmission(reason ? reason + ' Máy chủ vẫn ghi nhận bản nháp.' : 'Máy chủ vẫn ghi nhận bản nháp. Bạn có thể thử gửi lại.')
        return false
      }
    } catch {
      // A failed read leaves the outcome unresolved.
    }
    setUnconfirmedSubmit(attempt)
    failSubmission('Chưa xác định được kết quả gửi báo cáo. Vui lòng kiểm tra lại trạng thái báo cáo.')
    return false
  }

  async function checkSubmissionStatus() {
    if (!unconfirmedSubmit || mutation.current) return
    mutation.current = true
    setBusy(true)
    try { await reconcileSubmission(unconfirmedSubmit) }
    finally { mutation.current = false; setBusy(false) }
  }

  function currentWorkspace() {
    if (adjustment) return null
    const map = mapDraftHandle.current?.snapshot() ?? resumeMap
    return zoneEditor || newZone || map || fieldBoundary || boundaryEdit ? {
      zone: zoneEditor ? serializeZone(zoneEditor.value) : null,
      creatingZone: Boolean(zoneEditor?.creating),
      drawingZone: newZone ? serializeZone(newZone) : null,
      map, fieldBoundary, boundaryEdit, zonePaused, selectedTarget: selected,
    } : null
  }

  async function save(submit = false, confirmedPricing = null, draftSuccessMessage = 'Đã lưu bản nháp') {
    if (submit && adjustment && !adjustmentPricesReady) return false
    if (submit && unconfirmedSubmit) return checkSubmissionStatus()
    if (submit && !mutation.current && form && !permissionLost && submissionIssues().length) {
      setSubmitDialog(false)
      revealSubmissionIssues()
      return false
    }
    if (mutation.current || reading || locatingFieldPoint || permissionLost || !form) return false
    mutation.current = true
    setBusy(true); setError('')
    if (submit) setSubmitFailure('')
    let attempt = null
    try {
      let saved = editingRecord.current
      const workspace = currentWorkspace()
      if (submit) {
        if (paidZones.length) {
          let currentPolicy
          try { currentPolicy = await api.request(policyPath, { retry: false, toast: false }) }
          catch (err) {
            if ([401, 403].includes(err.status)) throw err
            policyQuery.reload()
            failSubmission('Không thể xác thực chính sách CropFlex. Vui lòng thử lại.')
            return false
          }
          if (!validReportCropFlexPolicy(currentPolicy)) {
            failSubmission('Chính sách CropFlex chưa hợp lệ. Vui lòng thử lại.')
            return false
          }
          policyQuery.replaceData(currentPolicy)
          if (paidZones.some(zone => staleCropFlex(zone, currentPolicy))) {
            promptedPolicy.current = currentPolicy.policyVersionId
            setSubmitDialog(false)
            setComparisonPolicy(currentPolicy)
            return false
          }
        }
      }
      if (!submit || unsavedDraft || !saved || !saved.content.rentalPlanVersion || saved.status === 'Returned' || saved.content.draftEditor ||
          form.images.length !== (saved.content.images?.length ?? 0)) {
        const content = adjustment ? { ...saved.content, draftStep: step, draftEditor: null, devicePoints: form.devicePoints,
          zones: saved.content.zones.map((base, index) => ({
            ...base, deviceRecommendations: (confirmedPricing ?? form).zones[index].deviceRecommendations,
            rentalMonths: number(form.zones[index].rentalMonths), cropFlex: (confirmedPricing ?? form).zones[index].cropFlex,
          })) } : { ...form, draftStep: step, draftEditor: workspace, declaredArea: number(form.declaredArea),
          requestedInstallationAt: installationDate(form.requestedInstallationAt)?.toISOString() ?? null,
          zones: form.zones.map(serializeZone) }
        saved = await api.request(path + '/draft', { method: 'PUT', retry: false, toast: false,
          body: { expectedVersion: saved?.version ?? 0, expectedProcessingVersion: editorProcessingVersion.current, content,
            ...(confirmedPricing ? { confirmCurrentPrices: true } : {}) } })
        editingRecord.current = saved
        replace(saved)
        if (workspace && !containsDraftSnapshot(workspace, saved.content?.draftEditor)) {
          setDirty(true)
          setError('Máy chủ chưa lưu đủ khu vực hoặc điểm ranh giới đang chỉnh sửa. Dữ liệu đang nhập vẫn được giữ. Vui lòng thử lưu lại.')
          return false
        }
        if (!dedicatedEditor || !workspace) setForm({ ...saved.content, zones: saved.content.zones.map(zone => applyTerm(zone, saved.content.requestedInstallationAt)) })
        setDirty(false)
      }
      if (submit) {
        attempt = { id: saved.id, version: saved.version }
        saved = await api.request(path + '/submit', { method: 'POST', retry: false, toast: false, body: { expectedVersion: saved.version, expectedProcessingVersion: editorProcessingVersion.current } })
        if (saved?.status !== 'Pending' || saved.id !== attempt.id || !(saved.version > attempt.version))
          return await reconcileSubmission(attempt)
        completeSubmission(saved)
      } else {
        showToast('success', draftSuccessMessage, { toastId: 'online-report-draft' })
      }
      return true
    } catch (err) {
      if (attempt && (!err.status || err.status >= 500 || err.status === 408))
        return await reconcileSubmission(attempt, err.status >= 500 ? reportError(err) : undefined)
      if (err.status === 403) setPermissionLost(true)
      if (adjustment && err.status === 409) {
        setForm(current => ({ ...current, rentalPricesConfirmed: false }))
        catalog.reload()
        policyQuery.reload()
      }
      if (err.status === 409 && err.errors?.some(item => item.field === 'cropFlexPolicyVersion')) {
        policyQuery.reload()
        setSubmitDialog(false)
        setError(err.message)
      } else if (err.status === 409 && /giá thuê/i.test(err.message ?? '')) {
        catalog.reload()
        if (submit) failSubmission(adjustment ? 'Giá thuê đã thay đổi. Kiểm tra và xác nhận lại giá hiện hành trước khi gửi.'
          : 'Giá thuê đã thay đổi. Mở khu vực và chọn Dùng giá mới sau khi kiểm tra danh mục.')
        else setError(err.message)
      } else if ((err.status === 409 && /kho không đủ/i.test(err.message ?? '')) ||
        (err.status === 400 && /ngừng cung cấp/i.test(err.message ?? ''))) {
        catalog.reload()
        if (submit) failSubmission(err.message)
        else setError(err.message)
      } else if (submit && [400, 422].includes(err.status)) {
        captureServerIssues(err)
      } else if (submit) {
        const message = err.status === 401 ? 'Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại.'
          : err.status === 409 ? err.message : reportError(err)
        failSubmission(message)
        if (err.status === 403) setError(message)
      } else setError(reportError(err))
    } finally { mutation.current = false; setBusy(false) }
  }

  async function review() {
    if (mutation.current || permissionLost) return
    mutation.current = true
    setBusy(true); setError('')
    try {
      const saved = await api.request(path + '/review', { method: 'POST', retry: false, toast: false,
        body: { expectedVersion: record.version, approve: decision === 'approve', note,
          ...(adjustment ? { expectedDepositPolicyVersionId: depositPolicy.data?.id, expectedProcessingVersion: processingVersion } : {}) } })
      replace(saved); setDecision(null); setNote('')
      showToast('success', 'Đã lưu kết quả xử lý.')
      onReviewed?.()
    } catch (err) {
      if (err.status === 403) setPermissionLost(true)
      if (adjustment && err.status === 409 && /chính sách đặt cọc/i.test(err.message ?? "")) {
        depositPolicy.reload()
        setDecision(null)
      }
      if (err.status === 409 && /kho không đủ|ngừng cung cấp|không còn cho thuê/i.test(err.message ?? '')) {
        catalog.reload()
        setError(err.message)
      } else setError(reportError(err))
    } finally { mutation.current = false; setBusy(false) }
  }

  useImperativeHandle(editorHandle, () => ({
    get dirty() {
      if (dedicatedEditor) return Boolean(form && (mutation.current || unsavedDraft ||
        !containsDraftSnapshot(currentWorkspace(), editingRecord.current?.content.draftEditor)))
      return !collapsed && (unsavedDraft || Boolean(zoneEditor || mapMode || newZone || fieldBoundary || editingRecord.current?.content.draftEditor))
    },
    saveDraft: () => save(),
  }))

  const allowedSources = surveyChannel === 'ON_SITE' ? verification : Object.fromEntries(
    Object.entries(verification).filter(([key]) => key !== 'ON_SITE_OBSERVED'),
  )
  const zoned = form?.zones.find(z => z.key === selected)
  const pausedZone = zonePaused && zoneEditor?.creating ? zoneEditor.value : null
  const mapZones = pausedZone?.boundary ? [...form.zones, pausedZone] : form?.zones ?? []
  const selectedShape = selected === 'farm' ? form : mapZones.find(zone => zone.key === selected)
  const directBoundary = !(expansion && selected === 'farm') && !fieldBoundary && !mapMode && (!zoneEditor || zonePaused) && selectedShape?.boundary
    ? boundaryEdit ?? { target: selected, points: orderedPoints(boundaryVertices(selectedShape.boundary, selectedShape.fieldPoints).map(point => ({
          ...point, source: point.source ?? (selectedShape.boundaryMethod === 'DRAWN' ? 'DRAWN' : 'UNVERIFIED'),
          status: 'CONFIRMED',
        })), selected) }
    : null
  let boundaryPreview
  let boundaryWarning
  if (boundaryEdit) {
    try {
      const shape = fieldPolygon(boundaryEdit.points)
      boundaryPreview = polygonHa(shape)
      checkedBoundary(boundaryEdit.target, shape)
    } catch (err) { boundaryWarning = boundaryError(err) }
  }
  const change = (key, value) => {
    const next = { ...form, [key]: value }
    const check = { address: 'address', crop: 'crop', description: 'conditions', monitoringNeeds: 'monitoring' }[key]
    if (check && form.verifiedFarmChecks) next.verifiedFarmChecks = withoutCheck(form.verifiedFarmChecks, check)
    if (expansion && key === 'requestedInstallationAt') next.zones = next.zones.map(zone => applyTerm(zone, value))
    update(next)
    if (fieldErrors[key] && !farmSubmissionFields(next, surveyChannel === 'ON_SITE')[key])
      setFieldErrors(({ [key]: cleared, ...errors }) => errors)
  }
  const zoneDraft = zoneEditor?.value
  const observedZone = zoneDraft?.verification === 'ON_SITE_OBSERVED'
  const otherZones = form?.zones.filter(zone => zone.key !== zoneDraft?.key) ?? []
  const selectedDevices = zoneDraft?.deviceRecommendations ?? []
  const hiddenConflict = activeMeasurement && selectedDevices.some(item => {
    const product = catalog.data?.find(entry => entry.id === item.publicContentId)
    return product && !matchesMeasurement(product, activeMeasurement) &&
      (rentalPriceChanged(item, product) ||
        item.quantity > product.availableQuantity - proposedQuantity(otherZones, product.id))
  })
  const changeZone = (key, value) => {
    const check = { name: 'name', crop: 'crop-type', growth: 'growth', description: 'description', cropCondition: 'crop',
      power: 'power', powerNotes: 'power', terrain: 'terrain' }[key]
    setZoneEditor(editor => ({ ...editor, value: { ...editor.value, [key]: value,
      ...(check && editor.value.verifiedChecks ? { verifiedChecks: editor.value.verifiedChecks.filter(item => item !== check) } : {}),
    } }))
    if (fieldErrors[key] && !['devices', 'cropFlex'].includes(key) &&
        !zoneSubmissionFields({ ...zoneDraft, [key]: value }, surveyChannel === 'ON_SITE')[key])
      setFieldErrors(({ [key]: cleared, ...errors }) => errors)
    if (key === 'rentalMonths' && validRentalMonths(value) ||
        key === 'cropFlex' && (value.packageCode === 'NONE' || cropFlexQuote(zoneDraft, value))) {
      setFieldErrors(errors => {
        const next = { ...errors }
        delete next[key]
        return next
      })
    }
    if (['deviceRecommendations', 'rentalMonths'].includes(key) && cropFlexQuote({ ...zoneDraft, [key]: value })) {
      setFieldErrors(({ cropFlex, ...rest }) => rest)
    }
  }
  const recommendationDetails = product => ({
    inventoryDeviceTypeId: product.inventoryDeviceTypeId, productName: product.title, sku: product.sku,
    measurementsJson: product.measurementsJson, technicalSpecifications: product.technicalSpecifications,
    deploymentRole: product.deploymentRole, driverCode: product.driverCode, sensorBoardCode: product.sensorBoardCode,
    priceRevision: product.revision, monthlyRentVnd: product.estimatedMonthlyRentVnd,
  })
  const refreshRecommendationPrice = (recommendations, index, product) => recommendations.map((entry, i) => i === index
    ? { ...entry, ...recommendationDetails(product) }
    : entry)
  const zoneFields = fields => fields.map(([name, label, type, options]) =>
    <Field key={name} {...{ name, label, type, options }} record={zoneDraft} change={changeZone} error={fieldErrors[name]} inputRef={name === 'name' ? zoneNameRef : undefined} placeholder={zoneFieldPlaceholders[name]} />)
  const formAllowed = editable && !permissionLost && (!latest || ['Draft', 'Returned'].includes(latest.status))
  const sourceReport = adjustment ? rows.find(item => item.id === adjustment.sourceReportId) : null
  const catalogById = new Map((catalog.data ?? []).map(item => [item.id, item]))
  const isFarmItem = item => farmDeviceRole(catalogById.get(item.publicContentId)?.deploymentRole ?? item.deploymentRole)
  const legacyFarmItems = (form?.zones ?? []).flatMap(zone => (zone.deviceRecommendations ?? []).filter(isFarmItem))
  const showFarmDevices = form && !form.isCropConversion && !form.isZoneExpansion && !expansion && !adjustment
  const farm = form?.farmDevices ?? emptyFarmDevices
  const farmDefaults = defaultFarmRoles.map(role => {
    const candidates = (catalog.data ?? []).filter(product => product.deploymentRole === role && product.availableQuantity > 0)
    const preferred = [...farm.devices, ...legacyFarmItems].find(item =>
      candidates.some(product => product.id === item.publicContentId))
    return candidates.find(product => product.id === preferred?.publicContentId) ??
      candidates.sort((left, right) => left.id - right.id)[0]
  })
  const farmDefaultsReady = Boolean(!catalog.error && farmDefaults.every(Boolean))
  const farmRentalKey = JSON.stringify([row.id, (form?.farmDevices?.devices ?? []).map(item =>
    [item.publicContentId, item.quantity, item.priceRevision, item.monthlyRentVnd])])

  useEffect(() => {
    if (!showFarmDevices || !formAllowed || !farmDefaultsReady || busy || zoneEditor) return
    const devices = farmDefaults.map(product => ({ publicContentId: product.id, ...recommendationDetails(product), quantity: 1 }))
    const devicesMatch = farm.devices.length === 2 && devices.every(item => farm.devices.some(existing =>
      existing.publicContentId === item.publicContentId && existing.quantity === 1 && existing.deploymentRole === item.deploymentRole &&
      existing.priceRevision === item.priceRevision && existing.monthlyRentVnd === item.monthlyRentVnd))
    if (devicesMatch && !farm.landingPoints.length && !farm.gatewayMounts.length && !legacyFarmItems.length) return
    const zones = form.zones.map(zone => ({ ...zone, deviceRecommendations: (zone.deviceRecommendations ?? []).filter(item => !isFarmItem(item)) }))
    const devicePoints = form.devicePoints?.filter(point =>
      !form.zones.some(zone => zone.key === point.zoneKey &&
        zone.deviceRecommendations?.some(item => item.publicContentId === point.publicContentId && isFarmItem(item))))
    update({ ...form, zones, devicePoints, farmDevices: { ...emptyFarmDevices, devices, pricing: devicesMatch ? farm.pricing : null } })
  })
  const adjustmentPricing = adjustment && form && !catalog.error && catalog.data &&
    form.zones.every(zone => zone.deviceRecommendations?.length && zone.deviceRecommendations.every(item => catalogById.has(item.publicContentId))) &&
    (!form.zones.some(zone => paidCropFlex(zone.cropFlex)) || policy && !policyQuery.error) ? {
      ...form, zones: form.zones.map(zone => ({
        ...zone, cropFlexSnapshot: null, estimatedRentalTotalVnd: null, monthlyRentalTotalVnd: null,
        cropFlex: paidCropFlex(zone.cropFlex) ? selectCropFlex(zone.cropFlex.packageCode, policy) : zone.cropFlex,
        deviceRecommendations: zone.deviceRecommendations.map(item => ({
          ...item, ...recommendationDetails(catalogById.get(item.publicContentId)), quantity: item.quantity,
        })),
      })),
    } : null
  const adjustmentPricesReady = Boolean(adjustmentPricing && form.rentalPricesConfirmed && editingRecord.current?.status === 'Draft' && !unsavedDraft &&
    form.zones.every(zone => !staleCropFlex(zone, policy) && zone.deviceRecommendations.every(item =>
      !rentalPriceChanged(item, catalogById.get(item.publicContentId)))))
  const visibleSubmitIssues = form && step === 2 && (showSubmitIssues || !canSubmit)
    ? [...submissionIssues(), ...serverSubmitIssues] : []
  if (hideWhenEmpty && !record && !query.error) return null
  function collapse() {
    setError('')
    if (unsavedDraft || mapMode || zoneEditor || newZone || fieldBoundary || editingRecord.current?.content.draftEditor) setCollapseDialog(true)
    else setCollapsed(true)
  }

  async function saveAndCollapse() {
    if (!(await save())) return
    setZoneEditor(null)
    setNewZone(null)
    setFieldBoundary(null)
    setFieldPosition(null)
    setDrawTarget(null)
    setResumeMap(null)
    setMapMode(null)
    setCollapseDialog(false)
    setCollapsed(true)
  }

  const saveButton = <button ref={saveDraftButton} type="button" className="app-ui-button app-ui-button--primary"
    disabled={busy || reading || locatingFieldPoint} onClick={() => dedicatedEditor ? save() : saveAndCollapse()}>
    <Icon name="save" size={16} /> {busy ? 'Đang lưu…' : 'Lưu nháp'}
  </button>
  const saveInZone = dedicatedEditor && zoneEditor && !zonePaused

  const installationTime = vietnamDateTimeInput(installationDate(form?.requestedInstallationAt))

  return <SectionCard className="online-report"
    title={title ?? <><Icon name="report" size={17} /> Báo cáo khảo sát và đề xuất kỹ thuật</>}
    description={mode && ('Yêu cầu #' + row.id + ' · Tư vấn ' + (surveyChannel === 'ON_SITE' ? 'tại vườn' : 'trực tuyến') +
      (dedicatedEditor && latest?.content.draftSavedAt ? ' · Lưu nháp lúc ' + time(latest.content.draftSavedAt) : ''))}
    actions={form && formAllowed && !collapsed && <>
      {!saveInZone && saveButton}
      {!dedicatedEditor && <button type="button" className="app-ui-button online-report-collapse"
        disabled={busy || reading} onClick={collapse}><Icon name="chevron" size={14} /> Thu gọn</button>}
    </>}>
    {collapsed && formAllowed ? <div className="management-form">
      <p>{latest?.status === 'Draft' ? 'Đã lưu bản nháp' : 'Chưa lập báo cáo'} · Bước {step + 1} / {steps.length} · {steps[step]}</p>
      {latest?.content.draftSavedAt && <p>Lưu gần nhất {time(latest.content.draftSavedAt)}</p>}
      {error && <p role="alert">{error}</p>}
      <button type="button" className="app-ui-button online-report-action" disabled={busy} onClick={latest?.status === 'Draft' ? edit : () => setCollapsed(false)}>
        {latest?.status === 'Draft' ? 'Tiếp tục lập báo cáo' : 'Tạo báo cáo'}
      </button>
    </div> :
    <div className="management-form" ref={reportRef}>
    <ApiState vietnamese {...query} />
    <ApiState vietnamese {...expansionQuery} />
    {expansion && <p><Link to={zoneExpansionPath(expansion.id)}>Thuê cho khu vực mới</Link> · {expansion.farmName} · HĐ-{expansion.contractId}</p>}
    {(!zoneEditor || zonePaused) && <ApiState vietnamese {...catalog} />}
    {formAllowed && latest?.status === 'Draft' && surveyChannel === 'ON_SITE' && latest.content.surveyChannel === 'ONLINE' &&
      <p>Vui lòng kiểm tra thông tin trang trại, ranh giới và từng khu vực trong bản nháp theo kết quả khảo sát thực tế.</p>}
    {error && !decision && !submitDialog && !collapseDialog && (!zoneEditor || zonePaused) && !mapMode && <p role="alert">{error}</p>}
    {!query.loading && !query.error && !form && !dedicatedEditor && <>
      <p>{(record && showReport ? record.content.surveyChannel : surveyChannel) === 'ON_SITE' ? 'Khảo sát tại vườn' : 'Khảo sát trực tuyến miễn phí · 0 đ'} · {record?.status === 'Draft' ? 'Đã lưu bản nháp' : reportStatus[record?.status] ?? 'Chưa lập báo cáo'}{record && record.status !== 'Draft' && ' · ' + time(record.reviewedAt ?? record.submittedAt ?? record.createdAt)}</p>
      {formAllowed && latest?.status === 'Draft' && <p>
        Bước {draftStep(latest.content) + 1} / {steps.length} · {steps[draftStep(latest.content)]}
        {latest.content.draftSavedAt && ' · Lưu gần nhất ' + time(latest.content.draftSavedAt)}
      </p>}
      {dedicatedView && record && <div className="consultation-survey-meta">
        <span>Báo cáo #{record.id} · Phiên bản {record.revision}</span>
        <span>AE lập báo cáo · {record.engineerName}</span>
        {record.submittedAt && <span>Gửi lúc {time(record.submittedAt)}</span>}
      </div>}
      {!dedicatedView && (!record ? <div className="online-report-empty">
        <Icon name="report" size={26} />
        <div><h3>Chưa lập báo cáo.</h3><p>Ghi nhận thông tin trang trại, xác định khu vực canh tác và đề xuất nhu cầu giám sát dựa trên kết quả tư vấn khách hàng.</p></div>
        {formAllowed && <button type="button" className="app-ui-button app-ui-button--primary" onClick={edit}>
          <Icon name="plus" size={16} /> Tạo báo cáo
        </button>}
      </div> : formAllowed && <button type="button" className="app-ui-button app-ui-button--primary online-report-action" disabled={busy} onClick={edit}>
        {latest.status === 'Draft' ? 'Tiếp tục lập báo cáo' : 'Chỉnh sửa báo cáo khảo sát'}
      </button>)}
      {record?.status === 'Returned' && <p>Yêu cầu chỉnh sửa · {time(record.reviewedAt)} · {record.reviewNote}</p>}
      {!dedicatedView && record && !showReport && !formAllowed && <button type="button" className="app-ui-button online-report-action" onClick={() => setShowReport(true)}>Xem báo cáo khảo sát</button>}
      {rows.length > 1 && !(admin && dedicatedView) && <label>Lịch sử phiên bản<select value={record?.id} onChange={e => {
        if (dedicatedView) navigate('/app/consultations/' + row.id + '/survey/' + e.target.value)
        else { setView(Number(e.target.value)); setShowReport(true); setDecision(null) }
      }}>
        {rows.map(r => <option key={r.id} value={r.id}>Phiên bản {r.revision} · {reportStatus[r.status]}</option>)}</select></label>}
      {record && (dedicatedView || showReport) && <ReportReview key={record.id} row={row} record={record} admin={admin} inlineReport={inlineReport} versions={record.history ?? rows} surveyChannel={record.content.surveyChannel}
        content={{ ...record.content, images: surveyImages(record.content) }} products={catalog.data ?? []} />}
      {adjustment && record && <AdjustmentComparison source={sourceReport} content={record.content}
        adjustment={adjustment} depositPolicy={admin ? depositPolicy.data : null} />}
      {adjustment && admin && <ApiState vietnamese {...depositPolicy} />}
      {canReview && !permissionLost && record?.id === latest?.id && record?.status === 'Pending' && <>
        <div className="online-report-controls report-review-decisions">
          <button type="button" className="app-ui-button app-ui-button--primary" onClick={() => setDecision('approve')}>Phê duyệt báo cáo</button>
          <button type="button" className="app-ui-button" onClick={() => setDecision('return')}>{dedicatedView ? 'Trả lại báo cáo' : 'Yêu cầu chỉnh sửa'}</button>
        </div>
        {decision && <ManagementDialog className="report-decision-dialog" title={<>
          <span className="report-decision-icon" data-tone={decision === 'approve' ? 'success' : 'warning'}>
            <Icon name={decision === 'approve' ? 'check' : 'pencil'} size={22} />
          </span>
          {decision === 'approve' ? 'Xác nhận phê duyệt' : 'Trả lại báo cáo'}
        </>}
          closeLabel="Đóng hộp thoại" closeDisabled={busy} onClose={() => { if (!busy) { setDecision(null); setNote(''); setError('') } }}>
          <div className="report-decision-body">
          {error && <p role="alert" className="online-field-error">{error}</p>}
          <label>{decision === 'approve' ? 'Ghi chú (tùy chọn)' : 'Lý do trả lại (bắt buộc)'}
            <textarea rows={3} maxLength={2000} value={note} disabled={busy} required={decision === 'return'}
              placeholder={decision === 'approve' ? 'Nhập ghi chú (nếu có)…' : 'Nhập nội dung cần chỉnh sửa…'}
              onChange={e => setNote(e.target.value)} /></label>
          <div className="online-report-controls">
            <button type="button" className="app-ui-button" disabled={busy} onClick={() => { setDecision(null); setNote('') }}>Hủy</button>
            <button type="button" className="app-ui-button app-ui-button--primary" disabled={busy || decision === 'return' && !note.trim() || Boolean(adjustment && decision === 'approve' && (!depositPolicy.data || depositPolicy.loading || depositPolicy.error))} onClick={review}>
              {!busy && decision === 'approve' && <Icon name="check" size={17} />}
              {busy ? 'Đang xử lý…' : decision === 'approve' ? 'Xác nhận' : 'Xác nhận trả lại'}
            </button>
          </div>
          </div>
        </ManagementDialog>}
      </>}
    </>}
    {form && formAllowed && <fieldset disabled={busy} className="online-report-fieldset">
      <nav aria-label="Các bước lập báo cáo"><ol className="online-report-stepper">{steps.map((label, i) => (
        <li key={label} data-complete={i < step}>
          <button type="button" aria-label={`${i + 1}. ${label}`} aria-current={step === i ? 'step' : undefined} disabled={busy} onClick={() => goTo(i)}>
            <span className="online-step-number">{i < step ? <Icon name="check" size={16} /> : i + 1}</span><span>{label}</span>
            {i < step && <span className="app-ui-sr-only">Đã hoàn thành</span>}
          </button>
        </li>
      ))}</ol></nav>
      {adjustment && <><p>Nội dung khách yêu cầu: {adjustment.reason}</p><p>Giá danh mục và phí gói hiển thị để tham khảo trước khi chốt phương án.</p></>}
      {step === 0 && <FarmFields {...(adjustment ? { disabled: true, className: "online-report-fieldset" } : {})}>
        <Intake row={row} />
        {expansion ? <p>Ranh giới chính thức của trang trại và các khu vực hiện có được dùng để đối chiếu.</p> : <div className="online-report-fields">
          {[['farmName', 'Tên trang trại'], ['address', 'Địa chỉ trang trại'], ['declaredArea', 'Diện tích khai báo', 'number'],
            ['areaUnit', 'Đơn vị', undefined, { ha: 'ha', m2: 'm²' }], ['crop', 'Cây trồng chính'],
            ['verification', 'Nguồn thông tin', undefined, allowedSources],
            ...(surveyChannel !== 'ON_SITE' || form.isCropConversion ? [['description', 'Tình trạng trang trại', 'textarea']] : []),
            ['monitoringNeeds', 'Nhu cầu giám sát', 'textarea']].map(([name, label, type, options]) =>
            <Field key={name} {...{ name, label, type, options }} record={form} change={change} error={fieldErrors[name]} placeholder={farmFieldPlaceholders[name]} />)}
        </div>}
        <div className="online-report-fields">
          <label>Thời gian lắp đặt mong muốn
            <DatePicker className="online-report-installation-picker" size="large"
              data-report-field="requestedInstallationAt" aria-label="Thời gian lắp đặt mong muốn"
              aria-invalid={fieldErrors.requestedInstallationAt ? true : undefined}
              status={fieldErrors.requestedInstallationAt ? 'error' : undefined}
              disabled={Boolean(adjustment)} placeholder="Chọn ngày và giờ"
              format="DD/MM/YYYY HH:mm" showTime={{ format: 'HH:mm' }} showNow={false}
              disabledDate={date => date.isBefore(earliestInstallationMinute(), 'day')}
              disabledTime={disabledInstallationTime}
              value={installationTime ? dayjs(installationTime) : null}
              onChange={value => {
                const next = value?.format('YYYY-MM-DDTHH:mm') ?? ''
                if (!next || installationDate(next)?.getTime() > Date.now()) change('requestedInstallationAt', next)
              }} />
            {fieldErrors.requestedInstallationAt && <small className="online-field-error" role="alert">{fieldErrors.requestedInstallationAt}</small>}
          </label>
        </div>
        <EvidenceImages vietnamese surveyUpload={surveyChannel === 'ON_SITE'} images={form.images}
          validateSelection={surveyChannel === 'ON_SITE' ? validateSurveySelection : undefined}
          onChange={images => change('images', images)} onBusyChange={setReading} />
        {surveyChannel === 'ON_SITE' && !expansion && !form.isCropConversion &&
          <VerificationChoices fields={farmCheckFields(form)} checks={farmChecks(form)}
            change={checks => change('verifiedFarmChecks', checks)} />}
      </FarmFields>}
      {step === 1 && <div className="online-report-grid">
        {adjustment ? <>
          <ConsultationReportMap farm={form} zones={form.zones} selected={selected} onSelect={setSelected} readOnly />
          <aside>
            {form.zones.map(zone => <div key={zone.key} className="online-zone-actions">
              <strong>{zone.name}</strong>
              <button type="button" className="app-ui-button" onClick={() => openZone(zone)}>Điều chỉnh {zone.name}</button>
            </div>)}
          </aside>
        </> : <>
        <div className="online-map-guide">
          <div className="online-map-heading">
            <h3>Bản đồ và khu vực canh tác</h3>
            {zonePaused && zoneEditor && <button type="button" className="app-ui-button" onClick={() => afterBoundaryEdit(() => setZonePaused(false))}>Tiếp tục chỉnh sửa khu vực</button>}
          </div>
          <div>
            <ol className="online-map-progress" aria-label="Tiến độ bản đồ">
              {['Xác định vị trí', surveyChannel === 'ON_SITE' ? 'Xác định ranh giới trang trại' : 'Vẽ trang trại', 'Phân chia khu vực'].map((label, i) =>
                <li key={label} aria-current={i === (form.boundary ? 2 : form.latitude != null || mapMode === 'farm' ? 1 : 0) ? 'step' : undefined}>{label}</li>)}
            </ol>
            <p>{surveyChannel === 'ON_SITE' ? 'Ưu tiên thu thập tọa độ tại các góc ranh giới. Có thể nhập điểm đo hoặc vẽ ranh giới dự kiến.'
              : form.boundary ? 'Khoanh từng khu vực rồi nhập thông tin cho khu vực vừa vẽ. Ranh giới vẽ là dự kiến.'
              : 'Tìm địa chỉ trang trại, sau đó quan sát bản đồ vệ tinh để xác định khu vực cần khoanh vùng.'}</p>
          </div>
          {!form.boundary && <p role="status">Xác định ranh giới trang trại trước khi thêm khu vực hoặc tiếp tục.</p>}
        </div>
        {surveyChannel === 'ON_SITE' && <div className="field-boundary-controls">
          {!fieldBoundary && <div className="app-ui-actions">
             {!expansion && <button type="button" className="app-ui-button" disabled={Boolean(mapMode || zoneEditor)}
               onClick={() => setCollectionChoice({ target: 'farm', method: 'GPS', reuse: true })}>Thu thập ranh giới trang trại</button>}
             <button type="button" className="app-ui-button" disabled={Boolean(!form.boundary || mapMode || zoneEditor)}
               onClick={() => setCollectionChoice({ target: form.zones.length >= zoneLimit ? (zoned ?? form.zones[0]).key : '', method: 'GPS', reuse: true })}>Thu thập ranh giới khu vực</button>
           </div>}
          {fieldBoundary && <FieldBoundaryEditor initialMethod={fieldBoundary.method} name={fieldBoundary.target === 'farm' ? 'Trang trại' : newZone?.name ?? form.zones.find(zone => zone.key === fieldBoundary.target)?.name}
            points={fieldBoundary.points}
            onBusyChange={setLocatingFieldPoint}
            onPosition={setFieldPosition}
            pendingPoint={fieldBoundary.pendingPoint} replacementPointId={fieldBoundary.replacementPointId}
            closureCandidate={fieldBoundary.closure}
            outsideWarning={outsideBoundaryWarning}
            acceptsPoint={fieldBoundary.target === 'farm' ? undefined : point => Boolean(form.boundary && isPointInsidePolygon(point, form.boundary))}
            onOutsideChange={outside => setOutsideBoundaryWarning(outside)}
            onPendingChange={pending => setFieldBoundary(current => current ? { ...current, pendingPoint: pending?.point ?? null,
              replacementPointId: pending?.replacementPointId ?? null } : current)}
            onClosureChange={closure => setFieldBoundary(current => current ? { ...current, closure: closure ? {
              closedAt: null,
              startPoint: current.points[0],
              closingPoint: closure.point,
              distanceMeters: closure.distanceMeters,
            } : null } : current)}
            shared={[{ name: 'Trang trại', fieldPoints: form.fieldPoints }, ...form.zones].flatMap(zone =>
              (zone.fieldPoints ?? []).map(point => ({ label: zone.name, point })))}
            onChange={points => { setFieldBoundary({ ...fieldBoundary, points: orderedPoints(points, fieldBoundary.target) }); setDirty(true) }}
            onFinish={completeFieldBoundary}
            onCancel={() => { setFieldBoundary(null); setFieldPosition(null); setNewZone(null); setError(''); setDirty(true) }} />}
        </div>}
        <ConsultationReportMap farmReadOnly={Boolean(expansion)} referenceZones={expansion?.existingZones} farm={form} zones={mapZones} selected={selected} onSelect={selectBoundary} onBoundary={changeBoundary}
          onDeleteBoundary={setDeleteTarget}
          allowGpsLocate={surveyChannel === 'ON_SITE'}
          onFarmPosition={expansion ? undefined : position => update({ ...form, latitude: position.latitude, longitude: position.longitude })}
          fieldBoundary={fieldBoundary} directBoundary={directBoundary} editingBoundary={Boolean(boundaryEdit)} fieldPosition={fieldPosition}
          onDrawFarm={() => afterBoundaryEdit(() => { setSelected('farm'); setDrawTarget('farm') })}
          onFieldPointDrag={(target, id, latitude, longitude) => {
            const active = fieldBoundary ?? directBoundary
            const point = active?.points.find(item => item.id === id)
            if (active?.target !== target || !point || (point.latitude === latitude && point.longitude === longitude)) return
            const points = active.points.map(item => item.id === id ? movePoint(item, latitude, longitude) : item)
            if (fieldBoundary) setFieldBoundary({ ...fieldBoundary, points })
            else setBoundaryEdit({ target, points })
            if (target !== 'farm' && form.boundary)
              setOutsideBoundaryWarning(!isPointInsidePolygon({ latitude, longitude }, form.boundary))
            setError('')
            setDirty(true)
          }}
          onPendingPointDrag={(latitude, longitude) => {
            if (!fieldBoundary?.pendingPoint) return
            const pendingPoint = {
              ...fieldBoundary.pendingPoint,
              latitude,
              longitude,
              adjusted: true,
              originalLatitude: fieldBoundary.pendingPoint.originalLatitude ?? fieldBoundary.pendingPoint.latitude,
              originalLongitude: fieldBoundary.pendingPoint.originalLongitude ?? fieldBoundary.pendingPoint.longitude,
              gpsAccuracy: fieldBoundary.pendingPoint.gpsAccuracy ?? fieldBoundary.pendingPoint.accuracy,
            }
            setFieldBoundary({ ...fieldBoundary, pendingPoint })
            setOutsideBoundaryWarning(fieldBoundary.target !== 'farm' &&
              Boolean(form.boundary) && !isPointInsidePolygon({ latitude, longitude }, form.boundary))
            setDirty(true)
          }}
          drawTarget={drawTarget} onDrawStart={() => setDrawTarget(null)} onDrawCancel={() => setNewZone(null)} onDrawZone={() => afterBoundaryEdit(() => zoned ? setDrawZoneChoice(true) : addZone(true))} onModeChange={setMapMode} onZoneDetails={fieldBoundary || boundaryEdit ? undefined : openZone}
          draftHandle={mapDraftHandle} resumeDraft={resumeMap} onResumeDraft={setResumeMap} savingDraft={busy}
          draftError={mapMode && !collapseDialog ? error : undefined} />
        {showFarmDevices && <FarmDeviceEditor content={form} products={catalog.data ?? []} configured={farmDefaultsReady}
          saving={busy} confirmed={confirmedFarmRental === farmRentalKey}
          disabled={Boolean(reading || locatingFieldPoint || mapMode || fieldBoundary || boundaryEdit || zoneEditor)}
          onConfirm={async () => {
            if (await save(false, null, 'Đã lưu đề xuất thuê UAV và UAV Gateway')) setConfirmedFarmRental(farmRentalKey)
          }} />}
        {collectionChoice && (() => {
          const { target, method, reuse } = collectionChoice
          const object = target === 'farm' ? form : form.zones.find(zone => zone.key === target)
          const vertices = boundaryVertices(object?.boundary, object?.fieldPoints)
          const changeChoice = fields => setCollectionChoice(current => ({ ...current, ...fields }))
          const title = target === 'farm' ? 'Thu thập ranh giới trang trại' : 'Thu thập ranh giới ' + (object?.name || 'khu vực')
          return <ManagementDialog title={title} className="boundary-collection-dialog"
            closeLabel="Đóng hộp thoại" onClose={() => setCollectionChoice(null)}>
            <div className="boundary-collection-body">
              {target === 'farm' ? <div className="boundary-collection-target"><span>Đối tượng thu thập</span><strong>Trang trại</strong></div>
                : <label className="boundary-collection-target"><span>Đối tượng thu thập</span>
                <select value={target} onChange={event => changeChoice({ target: event.target.value, reuse: true })}>
                  <option value="" disabled={form.zones.length >= zoneLimit}>Tạo khu vực mới</option>
                  {form.zones.map(zone => <option key={zone.key} value={zone.key}>{zone.name}</option>)}
                </select>
              </label>}
              <fieldset className="boundary-method-group">
                <legend>Chọn phương thức thu thập</legend>
                <div className="boundary-method-grid">
                  {[
                    { value: 'GPS', icon: 'target', label: 'GPS', hint: 'Thu thập vị trí trực tiếp' },
                    { value: 'MANUAL', icon: 'mapPin', label: 'Nhập tọa độ thủ công', hint: 'Nhập các điểm ranh giới' },
                  ].map(option => <label className="boundary-method-card" key={option.value}>
                    <span className="boundary-method-card-top">
                      <Icon name={option.icon} size={20} />
                      <input type="radio" name="boundary-collection-method" value={option.value}
                        aria-label={option.label} checked={method === option.value}
                        onChange={event => changeChoice({ method: event.target.value })} />
                    </span>
                    <strong>{option.label}</strong>
                    <span className="boundary-method-hint">{option.hint}</span>
                  </label>)}
                </div>
              </fieldset>
              {object?.boundary && <p>Ranh giới hiện có chỉ được cập nhật khi bạn hoàn tất phiên thu thập.</p>}
              {vertices.length > 0 && <label><input type="checkbox" checked={reuse}
                onChange={event => changeChoice({ reuse: event.target.checked })} /> Sử dụng lại {vertices.length} điểm hiện có</label>}
            </div>
            <footer>
              <button type="button" className="app-ui-button" onClick={() => setCollectionChoice(null)}>Hủy</button>
              <button type="button" className="app-ui-button app-ui-button--primary" disabled={!target && form.zones.length >= zoneLimit}
                onClick={() => {
                  setCollectionChoice(null)
                  afterBoundaryEdit(() => {
                    if (!target) { addZone(true, form, method); return }
                    const points = reuse ? vertices.map(point => ({ ...point,
                      source: point.source ?? (object.boundaryMethod === 'DRAWN' ? 'DRAWN' : 'UNVERIFIED'),
                      status: 'CONFIRMED',
                    })) : []
                    setSelected(target)
                    setFieldBoundary({ target, method, points: orderedPoints(points, target) })
                  })
                }}>Bắt đầu thu thập</button>
            </footer>
          </ManagementDialog>
        })()}
        {drawZoneChoice && <ManagementDialog title="Chọn khu vực cần vẽ" closeLabel="Đóng hộp thoại" onClose={() => setDrawZoneChoice(false)}>
          <div className="online-report-controls">
            <button type="button" className="app-ui-button" onClick={() => setDrawZoneChoice(false)}>Hủy</button>
            {zoned && <button type="button" className="app-ui-button" onClick={() => {
              setDrawZoneChoice(false); setDrawTarget(zoned.key)
            }}>{zoned.boundary ? 'Vẽ lại' : 'Bổ sung ranh giới'} · {zoned.name}</button>}
            <button type="button" className="app-ui-button app-ui-button--primary" disabled={form.zones.length >= 100}
              onClick={() => { setDrawZoneChoice(false); addZone(true) }}>Vẽ khu vực mới</button>
          </div>
        </ManagementDialog>}
        {boundaryEdit && <div className="online-report-controls" aria-label="Thay đổi ranh giới">
          {boundaryPreview != null && <span>Diện tích xem trước · {ha(boundaryPreview)}</span>}
          {boundaryWarning && <p role="alert">{boundaryWarning}</p>}
          <button type="button" className="app-ui-button" onClick={() => { setBoundaryEdit(null); setError('') }}>Hủy thay đổi</button>
          <button type="button" className="app-ui-button app-ui-button--primary" onClick={() => saveBoundaryEdit()}>Lưu ranh giới</button>
        </div>}
        <aside className="online-zone-sidebar" aria-label="Khu vực canh tác">
          <div className="online-zone-farm">
            <button type="button" className="app-ui-button" aria-pressed={selected === 'farm'} disabled={Boolean(mapMode || fieldBoundary)} onClick={() => selectBoundary('farm')}>
              <Icon name="map" size={16} /> Trang trại
            </button>
            <strong>{form.farmName || 'Chưa đặt tên trang trại'}</strong>
            {form.address && <p>{form.address}</p>}
            <dl>
              <div><dt>Diện tích khai báo</dt><dd>{ha(declaredHa(form))}</dd></div>
              <div><dt>Ranh giới trên bản đồ</dt><dd>{form.boundary ? ha(polygonHa(form.boundary)) : 'Chưa vẽ'}</dd></div>
              <div><dt>Khu vực canh tác</dt><dd>{form.zones.length}</dd></div>
              {form.boundary && <div><dt>Phương thức tạo ranh giới</dt><dd>{boundaryLabel(form.boundary, form.fieldPoints, form.boundaryMethod)}</dd></div>}
            </dl>
            <BoundaryPointList shape={form} />
            {form.boundary && zonesHa(form.zones) - polygonHa(form.boundary) > .0001 &&
              <p role="alert">Tổng diện tích khu vực vượt diện tích nông trại đo từ bản đồ.</p>}
          </div>
          <section className="online-zone-list" aria-label="Danh sách khu vực">
            <header><h3>Danh sách khu vực canh tác ({form.zones.length})</h3>
              <button type="button" className="app-ui-button app-ui-button--primary" aria-haspopup="dialog"
                ref={addZoneRef} onClick={() => afterBoundaryEdit(() => setZoneDialog(true))} disabled={!form.boundary || Boolean(mapMode || fieldBoundary) || form.zones.length >= zoneLimit}>
                <Icon name="plus" size={16} /> Thêm khu vực
              </button></header>
            {form.zones.length ? <ul>{form.zones.map(zone => <li key={zone.key}>
              <div className="online-zone-card-actions">
                <button type="button" className="online-zone-row" aria-pressed={selected === zone.key}
                  disabled={Boolean(mapMode || fieldBoundary)} onClick={() => selectBoundary(zone.key)}>
                  <span className="online-zone-swatch" style={{ background: zoneColor(zone.key) }} />
                  <span><strong>{zone.name || 'Khu vực'}</strong><small>{zone.crop || 'Chưa ghi cây trồng'}</small></span>
                  <small>{ha(polygonHa(zone.boundary) ?? number(zone.declaredAreaHa))}</small>
                  <small className="online-zone-status">{zone.boundary ? 'Có ranh giới' : 'Chưa xác định ranh giới'} · {zone.name.trim() && (zone.boundary || number(zone.declaredAreaHa) > 0) ? 'Đủ thông tin cơ bản' : 'Cần bổ sung'}</small>
                </button>
                <button type="button" className="app-ui-button online-zone-edit-button" aria-haspopup="dialog"
                  aria-label={`Chỉnh sửa ${zone.name || 'khu vực'}`} title={`Chỉnh sửa ${zone.name || 'khu vực'}`}
                  disabled={Boolean(mapMode || fieldBoundary || busy)} onClick={() => afterBoundaryEdit(() => openZone(zone))}>
                  <Icon name="pencil" size={16} />
                </button>
              </div>
              {zone.boundary && <p>{boundaryLabel(zone.boundary, zone.fieldPoints, zone.boundaryMethod)}</p>}
              <BoundaryPointList shape={zone} />
            </li>)}</ul> : <div className="online-zone-empty">
              <Icon name="polygon" size={26} />
              <strong>Chưa có khu vực</strong>
              <p>Thêm khu vực bằng cách vẽ ranh giới trên bản đồ hoặc nhập thông tin thủ công.</p>
            </div>}
          </section>
          {zoned && <div className="online-zone-actions">
            <strong>{zoned.name}</strong>
            <button type="button" className="app-ui-button" disabled={Boolean(mapMode || fieldBoundary)} onClick={() => afterBoundaryEdit(() => openZone(zoned))}>Chỉnh sửa thông tin</button>
            {zoned.boundary && <p>Diện tích từ polygon <strong>{ha(polygonHa(zoned.boundary))}</strong></p>}
            <button type="button" className="app-ui-button" disabled={Boolean(mapMode || fieldBoundary)}
              onClick={() => setDeleteTarget(zoned.key)}>Xóa khu vực</button>
          </div>}
        </aside>
        </>}
        {zoneEditor && !zonePaused && !comparisonPolicy && <ManagementDialog title={adjustment ? 'Điều chỉnh thiết bị thuê' : zoneEditor.creating ? 'Thiết lập khu vực canh tác' : 'Chỉnh sửa thông tin khu vực'}
          description={zoneEditor.creating && zoneDraft.boundary ? 'Nhập thông tin cho khu vực vừa xác định ranh giới.' : undefined}
          className="online-zone-dialog" initialFocusRef={zoneNameRef} fallbackFocusRef={addZoneRef} closeLabel="Đóng hộp thoại" closeDisabled={busy}
          onClose={() => { if (!busy) { if (adjustment) { closeZone(); return } setZonePaused(true); requestAnimationFrame(() => saveDraftButton.current?.focus({ preventScroll: true })) } }}>
          <div className="online-zone-editor">
            <aside className="online-zone-preview">
              <strong>{zoneDraft.name}</strong>
              {zoneDraft.boundary ? <>
                <p>Diện tích đo từ bản đồ <strong>{ha(polygonHa(zoneDraft.boundary))}</strong></p>
                <ConsultationReportMap farm={form} zones={[...form.zones.filter(z => z.key !== zoneDraft.key), zoneDraft]}
                  selected={zoneDraft.key} readOnly preview />
              </> : <p>Chưa xác định ranh giới</p>}
            </aside>
            <div className="management-form online-zone-form">
            <fieldset disabled={Boolean(adjustment)}><legend>Thông tin khu vực</legend><div className="online-report-fields">
              {zoneFields([['name', 'Tên khu vực'], ['crop', 'Loại cây trồng'],
                ['growth', 'Tuổi cây hoặc giai đoạn sinh trưởng'], ['description', 'Mô tả khu vực', 'textarea'],
                ['cropCondition', 'Tình trạng cây trồng', 'textarea'], ['verification', 'Nguồn thông tin', undefined, allowedSources], ['notes', 'Ghi chú kỹ thuật', 'textarea']])}
              {!zoneDraft.boundary && <div>
                {zoneFields([['declaredAreaHa', 'Diện tích dự kiến (ha)', 'number']])}
                {zoneDraft.declaredAreaHa != null && zoneDraft.declaredAreaHa !== '' &&
                  (number(zoneDraft.declaredAreaHa) <= 0 || number(zoneDraft.declaredAreaHa) > 1e12) &&
                  <p role="alert">Diện tích phải lớn hơn 0 và không vượt quá 10¹² ha.</p>}
              </div>}
              {zoneFields([['power', 'Nguồn điện', undefined, { '': 'Chọn tình trạng nguồn điện', ...power }], ['powerNotes', 'Ghi chú cấp nguồn', 'textarea']])}
            </div>
              {surveyChannel === 'ON_SITE' && <VerificationChoices fields={zoneCheckFields(zoneDraft)
                .filter(([kind]) => !observedZone || kind === 'name' || !observedZoneCheckKinds.includes(kind))}
                checks={zoneDraft.verifiedChecks ?? []} change={checks => changeZone('verifiedChecks', checks)}
                automatic={observedZone ? observedZoneCheckKinds : []} />}
            </fieldset>
            <fieldset data-report-field="devices" tabIndex={-1}><legend>Thiết bị đề xuất lắp đặt</legend>
              <ApiState vietnamese {...catalog} />
              <div className="online-measurement-filter">
                <button type="button" className="app-ui-button" popoverTarget={measurementPopoverId}>
                  <Icon name="listFilter" size={16} /> Lọc thiết bị phù hợp
                </button>
                <div id={measurementPopoverId} popover="auto" className="online-measurement-options"
                  role="group" aria-label="Chức năng đo">
                  {[['', 'Tất cả'], ...measurementOptions].map(([key, label]) =>
                    <button key={key} type="button" className="app-ui-button" aria-pressed={activeMeasurement === key}
                      popoverTarget={measurementPopoverId} popoverTargetAction="hide"
                      onClick={() => setMeasurementFilter(key)}>{label}</button>)}
                </div>
                {activeMeasurement && <>
                  <span>Đang lọc {measurementOptions.get(activeMeasurement)}</span>
                  <button type="button" className="app-ui-button" onClick={() => setMeasurementFilter('')}>Bỏ lọc</button>
                </>}
              </div>
              {hiddenConflict && <p role="alert">Thiết bị đã chọn có thay đổi giá hoặc tồn kho. Bỏ lọc để kiểm tra.</p>}
              {(catalog.data ?? []).filter(product => !farmDeviceRole(product.deploymentRole) && matchesMeasurement(product, activeMeasurement)).map(product => {
                const items = zoneDraft.deviceRecommendations ?? []
                const index = items.findIndex(item => item.publicContentId === product.id)
                const item = items[index]
                const quantity = item?.quantity ?? 0
                const elsewhere = proposedQuantity(otherZones, product.id)
                const limit = Math.min(1000, Math.max(0, product.availableQuantity - elsewhere))
                const updateQuantity = raw => {
                  const next = Number(raw)
                  if (!Number.isInteger(next) || next < 0 || next > Math.max(limit, quantity) || next === quantity) return
                  const otherItems = items.filter(entry => entry.publicContentId !== product.id)
                  changeZone('deviceRecommendations', next === 0 ? otherItems : [...otherItems, {
                    ...(item ?? { publicContentId: product.id, ...recommendationDetails(product) }),
                    quantity: next,
                  }])
                }
                return <div className="online-report-fields online-rental-product" key={product.id}>
                  <div><CatalogProductImage product={product} />
                    <strong>{product.title}</strong> {product.sku && <span>· {product.sku}</span>} {product.model && <span>· {product.model}</span>}
                    <p>{productMeasurements(product).map(measurementLabel).join(' · ')}</p>
                    {product.technicalSpecifications && <details><summary>Thông số kỹ thuật</summary>
                      <p style={{ whiteSpace: 'pre-wrap', overflowWrap: 'anywhere' }}>{product.technicalSpecifications}</p>
                    </details>}
                    <p>{adjustment ? "Giá danh mục tham khảo: " : ""}{formatVnd(product.estimatedMonthlyRentVnd)}/thiết bị/tháng</p>
                    {adjustment && item?.monthlyRentVnd != null && <p>Giá đang lưu trong nháp: {formatVnd(item.monthlyRentVnd)}/tháng</p>}
                    <p>Kho khả dụng: {product.availableQuantity} · khu vực khác: {elsewhere} · Có thể đề xuất: {limit}</p>
                    {quantity > limit && <p role="alert">Giảm số lượng để phù hợp với kho hiện tại.</p>}
                    {!adjustment && item && rentalPriceChanged(item, product) &&
                      <p role="alert">Giá thuê đã thay đổi. <button type="button" onClick={() => changeZone('deviceRecommendations', refreshRecommendationPrice(items, index, product))}>Dùng giá mới</button></p>}
                  </div>
                  <div>
                    <label htmlFor={'quantity-' + product.id}>Số lượng {product.title}</label>
                    <div className="online-rental-quantity">
                      <button className="app-ui-button" type="button" aria-label={'Giảm ' + product.title} disabled={!quantity} onClick={() => updateQuantity(quantity - 1)}>−</button>
                      <input id={'quantity-' + product.id} type="number" min="0" max={limit} step="1" value={quantity} onChange={event => updateQuantity(event.target.value)} />
                      <button className="app-ui-button" type="button" aria-label={'Tăng ' + product.title} disabled={quantity >= limit} onClick={() => updateQuantity(quantity + 1)}>+</button>
                    </div>
                    <p>Thành tiền mỗi tháng: {formatVnd(rentalAmount([{ quantity, monthlyRentVnd: item?.monthlyRentVnd ?? product.estimatedMonthlyRentVnd }], 1))}</p>
                  </div>
                </div>
              })}
              {selectedDevices.some(isFarmItem) && <p role="alert">UAV và UAV Gateway thuộc trang trại. Mở phần Thiết bị dùng chung ở Tổng quan để chuyển, hoặc bỏ từng thiết bị tại đây.</p>}
              {selectedDevices.filter(isFarmItem).map(item => <p key={item.publicContentId}>{item.sku ?? item.productName}{' '}
                <button type="button" onClick={() => changeZone('deviceRecommendations', selectedDevices.filter(entry => entry !== item))}>Bỏ khỏi khu vực</button></p>)}
              {catalog.data && !catalog.error && selectedDevices.filter(item => !isFarmItem(item) && !catalog.data.some(product =>
                product.id === item.publicContentId)).map((item, index) =>
                <p key={index} role="alert">{item.productName || 'Thiết bị đã lưu'} hiện không còn đủ tồn khả dụng, không phù hợp hoặc đã ngừng cung cấp. Hãy kiểm tra và điều chỉnh đề xuất.
                  <button type="button" onClick={() => changeZone('deviceRecommendations', zoneDraft.deviceRecommendations.filter(entry => entry !== item))}>Bỏ thiết bị</button></p>)}
              {expansion ? <p>Thời lượng thuê theo yêu cầu: {expansion.months} tháng, {expansion.days} ngày.</p> : <label>Thời hạn thuê dự kiến (tháng)
                <input type="number" min="1" max="12" step="1" data-report-field="rentalMonths"
                  aria-label="Thời hạn thuê dự kiến (tháng)" aria-describedby="zone-rental-months-help"
                  aria-invalid={Boolean(fieldErrors.rentalMonths || zoneDraft.rentalMonths != null &&
                    zoneDraft.rentalMonths !== '' && !validRentalMonths(zoneDraft.rentalMonths))}
                  placeholder={zoneFieldPlaceholders.rentalMonths} value={zoneDraft.rentalMonths ?? ''}
                  onChange={event => changeZone('rentalMonths', event.target.value)} />
                <small id="zone-rental-months-help">Thời hạn thuê từ 1 đến 12 tháng</small>
                {(fieldErrors.rentalMonths || zoneDraft.rentalMonths != null && zoneDraft.rentalMonths !== '' &&
                  !validRentalMonths(zoneDraft.rentalMonths)) &&
                  <small className="online-field-error" role="alert">{fieldErrors.rentalMonths || rentalMonthsError}</small>}
              </label>}
              <p>{(zoneDraft.deviceRecommendations ?? []).reduce((sum, item) => sum + item.quantity, 0)} thiết bị · {formatVnd(monthlyRental(zoneDraft))}/tháng · Tổng dự kiến: {formatVnd(periodRental(zoneDraft))}</p>
              <ZoneConnectionWarnings zone={zoneDraft} devicePoints={form.devicePoints} products={catalogById} hardware={hardware} />
            </fieldset>
            {fieldErrors.devices && <p role="alert">{fieldErrors.devices}</p>}
            {paidCropFlex(zoneDraft.cropFlex) && !selectedDevices.some(item => item.quantity > 0) && <ReportWarning>
              Chưa có thiết bị thuê. Bạn đang chọn {cropFlexLabels[zoneDraft.cropFlex.packageCode]}. Vui lòng bổ sung thiết bị hoặc chọn không đăng ký CropFlex.
            </ReportWarning>}
            <ZoneCropFlex zone={zoneDraft} policy={policy} query={policyQuery} stale={staleCropFlex(zoneDraft, policy)}
              onChange={choice => changeZone('cropFlex', choice)} compare={() => setComparisonPolicy(policy)} />
            {fieldErrors.cropFlex && <p role="alert">{fieldErrors.cropFlex}</p>}
            </div>
          </div>
          <footer className="online-report-controls">
            {saveInZone && !adjustment && saveButton}
            <button type="button" className="app-ui-button" onClick={closeZone}>Hủy</button>
            <button type="button" className="app-ui-button" onClick={() => saveZone(false)}>Lưu khu vực</button>
            {error && <p role="alert">{error}</p>}
            {zoneEditor.creating && form.boundary && form.zones.length < 99 && <button type="button" className="app-ui-button app-ui-button--primary" onClick={() => saveZone(true)}>Lưu và vẽ khu vực tiếp theo</button>}
          </footer>
        </ManagementDialog>}
        {discardZone && <ManagementDialog title={zoneEditor.creating ? 'Hủy tạo khu vực?' : 'Hủy chỉnh sửa khu vực?'}
          description={zoneDraft.boundary && zoneEditor.creating ? 'Ranh giới vừa vẽ và thông tin chưa lưu sẽ bị loại bỏ.' : 'Thông tin chưa lưu sẽ bị loại bỏ.'} closeLabel="Đóng hộp thoại" onClose={() => setDiscardZone(false)}>
          <footer>
            <button type="button" className="app-ui-button" onClick={() => setDiscardZone(false)}>Tiếp tục nhập</button>
            <button type="button" className="app-ui-button app-ui-button--primary" onClick={() => { setDiscardZone(false); discardZoneEditor() }}>{zoneEditor.creating ? 'Hủy tạo khu vực' : 'Hủy chỉnh sửa'}</button>
          </footer>
        </ManagementDialog>}
        {zoneDialog && <ManagementDialog title="Thêm khu vực" closeLabel="Đóng hộp thoại" onClose={() => setZoneDialog(false)}>
          <div className="online-zone-options">
            <button type="button" disabled={!form.boundary} onClick={() => { setZoneDialog(false); addZone(true) }}>
              <span className="online-zone-illustration"><Icon name="polygon" size={42} /></span>
              <strong>Vẽ khu vực trên bản đồ</strong>
              <span>{form.boundary ? 'Khi biết vị trí và ranh giới khu vực trồng cây.' : 'Vẽ ranh giới nông trại trước để dùng lựa chọn này.'}</span>
            </button>
            <button type="button" onClick={() => { setZoneDialog(false); addZone() }}>
              <span className="online-zone-illustration online-zone-illustration--fields" aria-hidden="true">
                <span>Tên khu vực</span><span>Diện tích (ha)</span>
              </span>
              <strong>Tạo khu vực thủ công</strong>
              <span>Áp dụng khi chưa xác định được ranh giới GPS.</span>
            </button>
          </div>
          <footer><button type="button" className="app-ui-button" onClick={() => setZoneDialog(false)}>Hủy</button></footer>
        </ManagementDialog>}
      </div>}
      {adjustment && step === 2 && <AdjustmentComparison source={sourceReport}
        content={adjustmentPricing ?? form} adjustment={adjustment} preview />}
      {adjustment && step === 2 && !adjustmentPricing && <p role="alert">Kiểm tra thiết bị còn cung cấp và chính sách CropFlex trước khi xác nhận giá.</p>}
      {step === 2 && form.zones.map(zone => <ZoneConnectionWarnings key={zone.key} zone={zone} devicePoints={form.devicePoints} products={catalogById} hardware={hardware} />)}
      {step === 2 && <ReportReview row={row} record={latest} content={form} surveyChannel={surveyChannel} products={catalog.data ?? []}
        compactZones
        draftChecks={surveyChannel === 'ON_SITE' && !expansion && !adjustment && !form.isCropConversion
          ? draftSurveyChecks(form, latest?.surveyChecks) : undefined} />}
      {!adjustment && step === 2 && stalePolicy && <p role="alert">Cần xác nhận chính sách CropFlex trước khi gửi. <button type="button" onClick={() => setComparisonPolicy(policy)}>Đối chiếu chính sách</button></p>}
      {!adjustment && step === 2 && paidZones.length > 0 && !policy && <p role="status">Chưa xác thực được chính sách CropFlex. <button type="button" onClick={policyQuery.reload}>Thử lại</button></p>}
      {step === 2 && submitFailure && <ReportWarning className="online-report-warning online-report-error" tabIndex={-1} ref={submitIssuesRef}>
        <strong>{unconfirmedSubmit ? 'Chưa xác định kết quả gửi báo cáo' : 'Gửi báo cáo thất bại'}</strong>
        <p>{submitFailure}</p><p>Dữ liệu đã nhập vẫn được giữ nguyên.</p>
      </ReportWarning>}
      {step === 2 && !submitFailure && visibleSubmitIssues.length > 0 && <ReportWarning className="online-report-warning online-report-error" tabIndex={-1} ref={submitIssuesRef}>
        <strong>Báo cáo chưa đủ điều kiện gửi</strong>
        <p>Vui lòng bổ sung các thông tin sau:</p>
        <ul>{visibleSubmitIssues.map((issue, index) => <li key={index}>
          <div><strong>{issue.scope}</strong><p>{issue.message}</p></div>
          {issue.target !== undefined && <button type="button" className="app-ui-button" onClick={() => editIssue(issue)}>Chỉnh sửa</button>}
        </li>)}</ul>
      </ReportWarning>}
      {step !== 2 && form.boundary && declaredHa(form) != null && Math.abs(declaredHa(form) - polygonHa(form.boundary)) >= .0001 &&
        <p role="status">Diện tích khai báo ({ha(declaredHa(form))}) khác diện tích bản đồ ({ha(polygonHa(form.boundary))}). Hãy kiểm tra hai giá trị.</p>}
      <div className="online-report-controls">
        {step > 0 && <button type="button" className="app-ui-button" disabled={Boolean(mapMode || fieldBoundary)} onClick={() => goTo(step - 1)}>Quay lại chỉnh sửa</button>}
        {adjustment && step === 2 && <button type="button" className="app-ui-button"
          disabled={busy || !adjustmentPricing} onClick={() => setPricingOpen(true)}>Xác nhận giá và CropFlex hiện hành</button>}
        <button type="button" className="app-ui-button app-ui-button--primary"
          disabled={busy || (step === 2 ? !canSubmit || Boolean(adjustment && !adjustmentPricesReady) : reading)}
          onClick={() => step === 2 ? confirmSubmit() : goTo(step + 1)}>{step === 2
            ? busy ? 'Đang xử lý báo cáo…' : unconfirmedSubmit ? 'Kiểm tra trạng thái báo cáo' : 'Gửi quản trị viên phê duyệt' : 'Tiếp tục'}<Icon name={step === 2 ? 'send' : 'chevron'} size={16} /></button>
      </div>
    </fieldset>}
    {boundaryExit && <ManagementDialog title="Ranh giới có thay đổi chưa lưu" closeLabel="Đóng hộp thoại" onClose={() => setBoundaryExit(null)}>
      {error && <p role="alert">{error}</p>}
      <footer>
        <button type="button" className="app-ui-button" onClick={() => setBoundaryExit(null)}>Tiếp tục chỉnh sửa</button>
        <button type="button" className="app-ui-button" onClick={() => { setBoundaryEdit(null); setBoundaryExit(null); setError(''); boundaryExit() }}>Hủy thay đổi</button>
        <button type="button" className="app-ui-button app-ui-button--primary" onClick={() => saveBoundaryEdit(boundaryExit)}>Lưu ranh giới và tiếp tục</button>
      </footer>
    </ManagementDialog>}
    {deleteTarget && <ManagementDialog title={deleteTarget === 'farm' ? 'Xóa ranh giới trang trại?' : 'Xóa khu vực canh tác?'}
      description={deleteTarget === 'farm'
        ? `Ranh giới trang trại và toàn bộ ${form.zones.length} khu vực canh tác sẽ bị xóa, bao gồm tọa độ, thông tin đang nhập và thiết bị đề xuất.`
        : `Khu vực ${form.zones.find(zone => zone.key === deleteTarget)?.name || ''} sẽ bị xóa cùng ranh giới, tọa độ và thiết bị đề xuất.`}
      closeLabel="Đóng hộp thoại" onClose={() => setDeleteTarget(null)}>
      <footer>
        <button type="button" className="app-ui-button" onClick={() => setDeleteTarget(null)}>Hủy</button>
        <button type="button" className="app-ui-button app-ui-button--primary" onClick={deleteBoundary}>Xác nhận xóa</button>
      </footer>
    </ManagementDialog>}
    {collapseDialog && <ManagementDialog title="Thu gọn báo cáo"
      description="Báo cáo có nội dung chưa được lưu. Dùng nút Lưu nháp ở đầu báo cáo để lưu và thu gọn."
      closeLabel="Đóng hộp thoại" closeDisabled={busy} onClose={() => { if (!busy) { setCollapseDialog(false); setError('') } }}>
      {error && <p className="online-dialog-error" role="alert">{error}</p>}
      <footer>
        <button type="button" className="app-ui-button" disabled={busy} onClick={() => { setCollapseDialog(false); setError('') }}>Quay lại</button>
      </footer>
    </ManagementDialog>}
    {exitPath && <ManagementDialog title="Rời báo cáo?" description="Báo cáo có thay đổi chưa lưu." closeLabel="Đóng hộp thoại"
      closeDisabled={busy} onClose={() => { if (!busy) setExitPath(null) }}>
      {error && <p role="alert" className="online-dialog-error">{error}</p>}
      <footer>
        <button type="button" className="app-ui-button" disabled={busy} onClick={() => setExitPath(null)}>Ở lại</button>
        <button type="button" className="app-ui-button" disabled={busy} onClick={() => navigate(exitPath)}>Rời khỏi không lưu</button>
      </footer>
    </ManagementDialog>}
    {comparisonPolicy && formAllowed && <CropFlexComparison zones={form.zones} editor={zoneEditor} drawingZone={newZone}
      policy={comparisonPolicy} dismiss={() => setComparisonPolicy(null)} confirm={acceptCropFlexPolicy} />}
    {pricingOpen && <ManagementDialog title="Xác nhận giá và CropFlex hiện hành"
      description="Áp dụng giá và chính sách hiện hành cho toàn bộ khu vực, kể cả các mục không đổi." closeDisabled={busy}
      onClose={() => { if (!busy) setPricingOpen(false) }}>
      <AdjustmentComparison source={sourceReport} content={adjustmentPricing ?? form} adjustment={adjustment} preview />
      <footer className="online-report-controls">
        <button type="button" className="app-ui-button" disabled={busy} onClick={() => setPricingOpen(false)}>Quay lại</button>
        <button type="button" className="app-ui-button app-ui-button--primary" disabled={busy || !adjustmentPricing}
          onClick={async () => { if (await save(false, adjustmentPricing)) setPricingOpen(false) }}>Áp dụng giá hiện hành</button>
      </footer>
      {error && <p role="alert">{error}</p>}
    </ManagementDialog>}
    {submitDialog && <ManagementDialog title="Gửi báo cáo khảo sát để phê duyệt?" description="Quản trị viên sẽ xem xét thông tin trang trại và các khu vực đã ghi nhận." closeLabel="Đóng hộp thoại" closeDisabled={busy} onClose={() => { if (!busy) setSubmitDialog(false) }}>
      {error && <p className="online-dialog-error" role="alert">{error}</p>}
      <p className="online-dialog-details">{form.farmName} · {form.zones.length} khu vực · {surveyChannel === 'ON_SITE' ? 'Khảo sát tại vườn' : 'Trực tuyến miễn phí · 0 đ'}</p>
      <footer><button type="button" className="app-ui-button" disabled={busy} onClick={() => setSubmitDialog(false)}>Kiểm tra lại</button>
        <button type="button" className="app-ui-button app-ui-button--primary" disabled={busy || permissionLost} onClick={() => save(true)}>{busy ? 'Đang gửi…' : 'Xác nhận gửi báo cáo'}</button></footer>
    </ManagementDialog>}
    </div>}
  </SectionCard>
}

function AdjustmentComparison({ source, content, adjustment, depositPolicy, preview = false }) {
  const zoneTotal = zone => {
    const rental = zone.estimatedRentalTotalVnd ?? periodRental(zone) ?? 0
    const crop = zone.cropFlexSnapshot ?? cropFlexQuote(zone)
    return { rental, fee: crop?.enrollmentFeeVnd ?? 0, support: crop?.supportLimitVnd ?? 0, version: crop?.policyVersionCode ?? zone.cropFlex?.policyVersionCode }
  }
  const fields = zone => {
    if (!zone) return '—'
    const money = zoneTotal(zone)
    return <div>
      <p>{zone.rentalMonths ?? '—'} tháng · {cropFlexLabels[zone.cropFlexSnapshot?.packageCode ?? zone.cropFlex?.packageCode] ?? 'Không mua CropFlex'}</p>
      <ul>{zone.deviceRecommendations?.map(item => <li key={item.publicContentId}>
        {item.productName ?? 'Thiết bị #' + item.publicContentId} × {item.quantity} · {formatVnd(item.monthlyRentVnd)}/tháng
      </li>)}</ul>
      <p>Tiền thuê {formatVnd(money.rental)} · Phí gói {formatVnd(money.fee)}{money.version ? ' · ' + money.version : ''}</p>
      <p>Hạn mức {formatVnd(money.support)} · Tổng {formatVnd(money.rental + money.fee)}</p>
    </div>
  }
  const totals = zones => zones.reduce((sum, zone) => {
    const money = zoneTotal(zone)
    return { rental: sum.rental + money.rental, fee: sum.fee + money.fee }
  }, { rental: 0, fee: 0 })
  const old = totals(source?.content?.zones ?? [])
  const current = totals(content.zones)
  const estimatedDeposit = depositPolicy
    ? Number((BigInt(Math.round(current.rental)) * BigInt(depositPolicy.rateBps) + 5000n) / 10000n) : null
  return <SectionCard title="Đối chiếu phương án thuê">
    <p>Báo cáo nguồn #{adjustment.sourceReportId}{source ? ' · Phiên bản ' + source.revision : ''}</p>
    <p>Nội dung khách yêu cầu: {adjustment.reason}</p>
    <DataTable vietnamese caption="Phương án nguồn và phương án điều chỉnh" rowKey="key"
      rows={content.zones} columns={[
        { key: 'name', header: 'Khu vực' },
        { key: 'previous', header: 'Phương án nguồn', render: (_, zone) => fields(source?.content?.zones?.find(item => item.key === zone.key)) },
        { key: 'current', header: preview ? 'Giá hiện hành tham khảo' : 'Phương án điều chỉnh', render: (_, zone) => fields(zone) },
      ]} />
    <p>Tổng nguồn {source ? formatVnd(old.rental + old.fee) : '—'} · Tổng mới {formatVnd(current.rental + current.fee)}
      {source && <> · Chênh lệch {formatVnd(current.rental + current.fee - old.rental - old.fee)}</>}</p>
    {depositPolicy && <p>Tỷ lệ cọc hiện hành {cropFlexPercent(depositPolicy.rateBps)} · Tiền đặt cọc dự kiến {formatVnd(estimatedDeposit)} · Thanh toán lần đầu dự kiến
      {' '}{formatVnd(estimatedDeposit + current.fee)}</p>}
  </SectionCard>
}
