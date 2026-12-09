import { useState } from 'react'
import Icon from '../../../shared/components/Icon'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import { money } from '../utils/visitSchedule.js'
import { VisitFact } from './VisitFact.jsx'

export function RouteFee({ amount, breakdown, tariff, distanceMeters, submitted = false, tariffVersion = tariff?.version, compact = false, reportSummary = false, routeActions, comparison }) {
  const [open, setOpen] = useState(false)
  const meters = breakdown?.distanceMeters ?? distanceMeters
  const tiers = tariff?.version ? [
    { label: 'Dưới ' + tariff.freeBelowKm + ' km', price: 'Miễn phí' },
    { label: 'Từ ' + tariff.freeBelowKm + ' đến ' + tariff.firstTierThroughKm + ' km', price: money(tariff.firstTierVnd) },
    { label: 'Trên ' + tariff.firstTierThroughKm + ' đến ' + tariff.baseThroughKm + ' km', price: money(tariff.baseVnd) },
    { label: 'Trên ' + tariff.baseThroughKm + ' km', price: money(tariff.baseVnd) + ' + ' + money(tariff.extraVndPerKm) + ' × số km vượt quá ' + tariff.baseThroughKm + ' km theo khoảng cách thực tế.' },
  ] : []
  const tier = meters == null || !tariff?.version || (submitted && !breakdown) ? null
    : meters < tariff.freeBelowKm * 1000 ? 0 : meters <= tariff.firstTierThroughKm * 1000 ? 1
      : meters <= tariff.baseThroughKm * 1000 ? 2 : 3
  const kilometers = value => (value / 1000).toLocaleString('vi-VN', { maximumFractionDigits: 6 }) + ' km'
  const canExplain = Boolean(breakdown || tiers.length > 0)
  const explainButton = <button type="button" className={compact || reportSummary ? 'visit-proposal-policy' : 'app-ui-button visit-policy-button'}
    aria-haspopup="dialog" onClick={() => setOpen(true)}><Icon name="info" size={15} />Xem cách tính phí</button>
  return <section className={reportSummary ? 'visit-report-fee' : compact ? 'visit-proposal-fee' : 'visit-route-fee'}>
    {reportSummary ? <>
      <h3>Chi phí tư vấn</h3><strong>{money(amount)}</strong>
      {canExplain && explainButton}
    </> : compact ? <>
      <div className="visit-proposal-summary__column visit-proposal-summary__column--end">
        <div><h3>Chi phí tư vấn dự kiến</h3><strong className="visit-route-fee__total" role="status">{money(amount)}</strong></div>
        <div className="visit-proposal-fee__policy">{canExplain && explainButton}</div>
      </div>
      {comparison}
      <div className="visit-proposal-summary__footer">
        <div className="visit-proposal-summary__actions">{routeActions}</div>
      </div>
    </> : <>
      <h3>{submitted ? 'Chi phí tư vấn' : 'Chi phí tư vấn dự kiến'}</h3>
      <div className="visit-section-heading">
        <strong className="visit-route-fee__total" role="status">{money(amount)}</strong>
        {canExplain && explainButton}
      </div>
      {tier != null && <small>Mức áp dụng · {tiers[tier].label}</small>}
    </>}
    {open && canExplain && <ManagementDialog title="Chi tiết cách tính phí tư vấn" closeLabel="Đóng hộp thoại"
      onClose={() => setOpen(false)} className="visit-policy-dialog">
      <div className="visit-policy-dialog__body">
        {meters != null && <dl className="visit-route-facts"><VisitFact label="Khoảng cách đường bộ một chiều">{kilometers(meters)}</VisitFact></dl>}
        {(compact || reportSummary) && tier != null && <p>Mức áp dụng · {tiers[tier].label}</p>}
        {tiers.length > 0 && <table className="visit-policy-table">
          <thead><tr><th scope="col">Khoảng cách một chiều</th><th scope="col">Phí tư vấn</th></tr></thead>
          <tbody>{tiers.map(({ label, price }, index) => <tr key={label} aria-current={index === tier ? 'true' : undefined}>
            <th scope="row">{label}</th><td>{price}</td>
          </tr>)}</tbody>
        </table>}
        <dl className="visit-route-facts">
          {breakdown && <>
            <VisitFact label="Phí cơ bản">{money(breakdown.baseFeeVnd)}</VisitFact>
            {breakdown.excessMeters > 0 && <>
              <VisitFact label="Khoảng cách vượt">{kilometers(breakdown.excessMeters)}</VisitFact>
              <VisitFact label={tariffVersion === 'ROAD-40-65-100-v1' ? 'Số km vượt làm tròn lên' : tariffVersion === 'ROAD-40-65-100-v2' ? 'Số km vượt tính phí (bỏ phần thập phân)' : 'Số km vượt tính phí'}>{kilometers(breakdown.roundedExcessKm * 1000)}</VisitFact>
              <VisitFact label="Phí vượt mức">{tariff?.extraVndPerKm != null && <>{breakdown.roundedExcessKm.toLocaleString('vi-VN', { maximumFractionDigits: 6 })} × {money(tariff.extraVndPerKm)} = </>}{money(breakdown.extraFeeVnd)}</VisitFact>
            </>}
          </>}
          <VisitFact label="Tổng chi phí"><strong>{money(breakdown?.totalVnd ?? amount)}</strong></VisitFact>
        </dl>
      </div>
      <footer><button type="button" className="app-ui-button" onClick={() => setOpen(false)}>Đóng</button></footer>
    </ManagementDialog>}
  </section>
}
