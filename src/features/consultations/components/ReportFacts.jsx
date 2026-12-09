import { cropFlexLabels, cropFlexPercent, cropFlexQuote, paidCropFlex } from '../../crop-management/utils/reportCropFlex'
import { formatVnd, periodRental } from '../utils/reportPricing.js'
import { ha } from '../utils/surveyArea.js'

export function Intake({ row }) {
  return <dl className="online-report-facts">
    <div><dt>Khách hàng</dt><dd>{row.customerName} · {row.phone} · {row.email}</dd></div>
    <div><dt>Thông tin ban đầu</dt><dd>{row.farmLocation} · {ha(row.farmArea)} · {row.cropType}</dd></div>
    <div><dt>Nội dung yêu cầu</dt><dd>{row.content}</dd></div>
  </dl>
}

export function ReviewFacts({ fields, className = '' }) {
  return <dl className={`report-review-facts ${className}`}>
    {fields.map(([label, value]) => <div key={label}><dt>{label}</dt><dd>{value ?? '—'}</dd></div>)}
  </dl>
}

export function CropFlexFacts({ zone, choice = zone.cropFlexSnapshot ?? zone.cropFlex, showRental = true }) {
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
