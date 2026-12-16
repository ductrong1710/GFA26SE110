import { cropFlexLabels, paidCropFlex } from '../../crop-management/utils/reportCropFlex'
import { percentFromBasisPoints } from '../utils/reportRentalMoney.js'
import { formatVnd } from '../utils/reportPricing.js'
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

export function CropFlexFacts({ zone }) {
  const snapshot = zone.cropFlexSnapshot
  if (!paidCropFlex(snapshot)) return null
  return <ReviewFacts fields={[
    ['Gói dịch vụ', cropFlexLabels[snapshot.packageCode]],
    ['Phiên bản CropFlex', snapshot.policyVersionCode],
    ['Tỷ lệ phí đăng ký', percentFromBasisPoints(snapshot.packageRateBps)],
    ['Phí đăng ký CropFlex', formatVnd(snapshot.enrollmentFeeVnd)],
    ['Tỷ lệ hỗ trợ', percentFromBasisPoints(snapshot.supportRateBps)],
    ['Hạn mức hỗ trợ tối đa', formatVnd(snapshot.supportLimitVnd)],
    ['Tổng chi phí dự kiến', formatVnd(snapshot.zoneTotalVnd)],
  ]} />
}
