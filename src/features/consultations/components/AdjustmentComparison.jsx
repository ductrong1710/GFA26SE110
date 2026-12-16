import { DataTable, SectionCard } from '../../../shared/ui'
import { cropFlexLabels } from '../../crop-management/utils/reportCropFlex'
import { percentFromBasisPoints } from '../utils/reportRentalMoney.js'
import { formatVnd, periodRental } from '../utils/reportPricing.js'

export function AdjustmentComparison({ source, content, adjustment, depositPolicy, preview = false }) {
  const zoneTotal = zone => {
    const rental = zone.estimatedRentalTotalVnd ?? periodRental(zone) ?? 0
    const crop = zone.cropFlexSnapshot
    return { rental, fee: crop?.enrollmentFeeVnd ?? 0, support: crop?.supportLimitVnd ?? 0, version: crop?.policyVersionCode ?? zone.cropFlex?.policyVersionCode }
  }
  const fields = zone => {
    if (!zone) return '—'
    const money = zoneTotal(zone)
    return <div>
      <p>{zone.rentalMonths ?? '—'} tháng{money.fee > 0 && ' · ' + cropFlexLabels[zone.cropFlexSnapshot.packageCode]}</p>
      <ul>{zone.deviceRecommendations?.map(item => <li key={item.publicContentId}>
        {item.productName ?? 'Thiết bị #' + item.publicContentId} × {item.quantity} · {formatVnd(item.monthlyRentVnd)}/tháng
      </li>)}</ul>
      <p>Tiền thuê {formatVnd(money.rental)}{money.fee > 0 && <> · Phí gói {formatVnd(money.fee)}{money.version ? ' · ' + money.version : ''}</>}</p>
      {money.fee > 0 && <p>Hạn mức {formatVnd(money.support)} · Tổng {formatVnd(money.rental + money.fee)}</p>}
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
    {depositPolicy && <p>Tỷ lệ cọc hiện hành {percentFromBasisPoints(depositPolicy.rateBps)} · Tiền đặt cọc dự kiến {formatVnd(estimatedDeposit)} · Thanh toán lần đầu dự kiến
      {' '}{formatVnd(estimatedDeposit)}</p>}
  </SectionCard>
}
