import { useEffect, useState } from 'react'
import { DataTable, SectionCard } from '../../../shared/ui'
import { formatVnd } from '../../../shared/utils/display'
import { date, day, term, packageLabels } from '../utils/zoneExpansion.js'

export function Quote({ quote, final, allowDecision, busy, action, download }) {
  const [checked, setChecked] = useState(false)
  const [now, setNow] = useState(Date.now)
  useEffect(() => {
    if (!allowDecision) return
    const timer = setInterval(() => setNow(Date.now()), 1000)
    return () => clearInterval(timer)
  }, [allowDecision])
  const { term: period, cropFlex, devices, requestedMonths, requestedDays } = quote.snapshot
  const remaining = Math.max(0, Math.ceil((Date.parse(quote.expiresAt) - now) / 1000))
  const decision = accepted => action(final ? '/final-quote/decision' : '/estimate/decision', {
    version: quote.version, sha256: quote.sha256, accepted,
  })
  return <SectionCard title={(final ? 'Báo giá chính thức' : 'Báo giá dự kiến') + ' · Phiên bản ' + quote.version}>
    <p>Thời lượng mong muốn {term(requestedMonths, requestedDays)}. Kỳ thuê {day(period.start)} đến {day(period.end)} ({term(period.price.months, period.price.days)}).</p>
    {period.capped && <p role="status">Kỳ thuê được rút ngắn theo ngày hết hạn hợp đồng chính. Tiền thuê tính theo kỳ đã rút ngắn.</p>}
    <DataTable vietnamese rowKey={item => item.snapshot.publicContentId} rows={devices} columns={[
      { key: 'snapshot', header: 'Thiết bị', render: item => item.productName },
      { key: 'sku', header: 'SKU', render: (_, item) => item.snapshot.sku },
      { key: 'quantity', header: 'Số lượng', render: (_, item) => item.snapshot.quantity },
      { key: 'price', header: 'Đơn giá thuê/tháng', render: (_, item) => formatVnd(item.snapshot.monthlyRentVnd) },
    ]} />
    <p>Tiền thuê {formatVnd(period.price.amountVnd)}{cropFlex?.packageCode !== 'NONE' && cropFlex?.enrollmentFeeVnd > 0 && <> · CropFlex {packageLabels[cropFlex.packageCode]} ({formatVnd(cropFlex.enrollmentFeeVnd)}) · Hạn mức hỗ trợ {formatVnd(cropFlex.supportLimitVnd)}</>}</p>
    <p>Di chuyển, lắp đặt và cấu hình ban đầu {formatVnd(0)} · Tổng {formatVnd(quote.amountVnd)}</p>
    {!final && <p>Tiền thuê chính thức được tính lại sau nghiệm thu theo thời điểm kích hoạt. Phí khảo sát tại vườn, nếu có, được xử lý riêng.</p>}
    {quote.terms && <details><summary>Điều khoản áp dụng</summary><div style={{ whiteSpace: 'pre-wrap' }}>{quote.terms}</div></details>}
    {quote.acceptedAt ? <p>Đã xác nhận lúc {date(quote.acceptedAt)}</p> : <p>Hạn xác nhận {date(quote.expiresAt)}
      {allowDecision && remaining > 0 && ' · Còn ' + [Math.floor(remaining / 3600), Math.floor(remaining / 60) % 60, remaining % 60].map(value => String(value).padStart(2, '0')).join(':')}</p>}
    {allowDecision && remaining > 0 && <>
      {cropFlex && <p role="status">CropFlex đã ngừng bán. Từ chối báo giá này để quản trị viên lập lại báo giá thuê.</p>}
      {!cropFlex && <label><input type="checkbox" checked={checked} onChange={event => setChecked(event.target.checked)} /> Tôi xác nhận đồng ý với báo giá phiên bản này{final ? ' và điều khoản áp dụng.' : ' và đồng ý triển khai lắp đặt.'}</label>}
      <div className="app-ui-actions">
        {!cropFlex && <button className="app-ui-button app-ui-button--primary" type="button" disabled={busy || !checked} onClick={() => decision(true)}>Xác nhận báo giá</button>}
        {!final && <button className="app-ui-button" type="button" disabled={busy} onClick={() => decision(false)}>Từ chối báo giá</button>}
      </div>
    </>}
    {quote.publishedAt && <button className="app-ui-button" type="button" onClick={() => download(quote.version)}>Tải phụ lục PDF</button>}
  </SectionCard>
}
