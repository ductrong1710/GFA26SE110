import { useId } from 'react'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import { cropFlexLabels, cropFlexPercent, cropFlexQuote, paidCropFlex, selectCropFlex } from '../../crop-management/utils/reportCropFlex'
import { formatVnd, periodRental } from '../utils/reportPricing.js'
import { CropFlexFacts } from './ReportFacts.jsx'
import { staleCropFlex } from '../utils/reportCropFlexPolicy.js'

export function ZoneCropFlex({ zone, policy, query, stale, onChange, compare }) {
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

export function CropFlexComparison({ zones, editor, drawingZone, policy, dismiss, confirm }) {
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
