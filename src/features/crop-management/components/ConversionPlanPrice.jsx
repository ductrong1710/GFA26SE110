import { DataTable, StatusBadge } from '../../../shared/ui'
import { displayVietnameseTime, formatVnd } from '../../../shared/utils/display'
import { estimateStatuses, declineCategories, responseActions, packages, actions, date } from '../constants/cropConversion.js'

export function PlanPrice({ price, final = false }) {
  return <dl className="farm-detail-grid" aria-live="polite">
        <div><dt>Giá trị thuê cũ</dt><dd>{formatVnd(price.oldRentalVnd)}</dd></div>
        <div><dt>Giá trị thuê mới</dt><dd>{formatVnd(price.newRentalVnd)}</dd></div>
        <div><dt>Chênh lệch</dt><dd>{formatVnd(price.cost.rentalDifference)}</dd></div>
        <div><dt>Phí di chuyển</dt><dd>{formatVnd(price.roadFeeVnd)}</dd></div>
        <div><dt>Phí kỹ thuật</dt><dd>{formatVnd(price.technicalFeeVnd)}</dd></div>
        {price.cost.supportAmount > 0 && <div><dt>CropFlex hỗ trợ</dt><dd>{formatVnd(price.cost.supportAmount)}</dd></div>}
        {!final && <div><dt>Khách dự kiến thanh toán</dt><dd>{formatVnd(price.cost.customerPayable)}</dd></div>}
        {!final && (price.cost.supportAmount > 0 || price.cost.remainingSupportLimit > 0) && <div><dt>Hạn mức dự kiến còn lại</dt><dd>{formatVnd(price.cost.remainingSupportLimit)}</dd></div>}
      </dl>
}

export function PlanItems({ snapshot }) {
  return <>
    <p>{snapshot.previousCrop} → {snapshot.requestedCrop} · {snapshot.countBefore} thiết bị trước chuyển đổi · {snapshot.countAfter} thiết bị sau chuyển đổi</p>
    <p>Dự kiến hoàn thành {date(snapshot.input.completionDate)} · Kết thúc kỳ thuê {displayVietnameseTime(snapshot.zoneEndsAt)}</p>
    {snapshot.input.notes && <p>{snapshot.input.notes}</p>}
    <DataTable vietnamese caption="Thiết bị trước và sau chuyển đổi" rows={snapshot.items.map((item, index) => ({ ...item, id: index }))}
      columns={[
        { key: 'before', header: 'Trước chuyển đổi', render: device => device ?
          `${device.name} · ${device.sku} · ${device.serial} · ${formatVnd(device.monthlyRentVnd)}/tháng` : '—' },
        { key: 'action', header: 'Thao tác', render: action => actions[action] },
        { key: 'newDevice', header: 'Sau chuyển đổi', render: (device, item) => device ?
          `${item.quantity} × ${device.name} · ${device.sku} · ${formatVnd(device.monthlyRentVnd)}/tháng`
          : item.before && item.action <= 1 ? `${item.before.serial} · ${formatVnd(item.before.monthlyRentVnd)}/tháng` : '—' },
        { key: 'reason', header: 'Lý do' },
      ]} />
    {snapshot.enrollment && <p>Hạn mức khả dụng trước báo giá {formatVnd(snapshot.availableBeforeVnd)} · Gói {packages[snapshot.enrollment.packageCode]}</p>}
    {snapshot.road && <p>Di chuyển một chiều từ {snapshot.road.office} · {(snapshot.road.distanceMeters / 1000).toLocaleString('vi-VN')} km · Bảng giá {snapshot.road.tariff.version}</p>}
  </>
}

export function EstimateDetails({ estimate }) {
  return <>
    <StatusBadge status={estimate.status} label={estimateStatuses[estimate.status]} />
    <p>Phương án phiên bản {estimate.snapshot.planVersion} · Xác nhận trước {displayVietnameseTime(estimate.snapshot.expiresAt)}</p>
    {estimate.acceptedAt && <p>Đã xác nhận lúc {displayVietnameseTime(estimate.acceptedAt)}</p>}
    {estimate.declineCategory && <p>{declineCategories[estimate.declineCategory]} · {displayVietnameseTime(estimate.declinedAt)}</p>}
    {estimate.closeReason && <p>{estimate.closeReason}</p>}
    {estimate.responseAction && <p>{responseActions[estimate.responseAction]} · {displayVietnameseTime(estimate.responseAt)}</p>}
    {estimate.responseNote && <p>{estimate.responseNote}</p>}
    <PlanItems snapshot={estimate.snapshot.plan} />
    <PlanPrice price={estimate.snapshot.plan.price} />
  </>
}
