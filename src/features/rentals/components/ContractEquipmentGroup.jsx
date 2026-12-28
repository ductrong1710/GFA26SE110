import { DataTable } from '../../../shared/ui'
import { displayVietnameseTime, formatVnd } from '../../../shared/utils/display'
import { dateOnly } from '../utils/rentalDate.js'

export function EquipmentGroup({ title, group, survey, period, status, admin }) {
  const count = group.devices.reduce((total, { snapshot }) => total + snapshot.quantity, 0)
  return <details className="rental-equipment-group contract-zone">
    <summary>
      <div><strong>{title}</strong>
        <small>{[survey?.crop, survey?.declaredAreaHa != null && survey.declaredAreaHa + ' ha'].filter(Boolean).join(' · ')}</small>
      </div>
      <div>{count} thiết bị</div>
      <div>{group.rentalMonths} tháng
        {period && <small>{dateOnly(period.startsAt)} – {dateOnly(period.endsAt)}</small>}
      </div>
      <div>{status}</div>
      <strong>{formatVnd(group.rentalTotalVnd)}</strong>
    </summary>
    <DataTable vietnamese caption={'Thiết bị · ' + title}
      rows={group.devices.map(({ snapshot, termTotalVnd }, index) => ({ ...snapshot, termTotalVnd, id: index }))}
      columns={[
        { key: 'productName', header: 'Thiết bị', render: (value, device) => value || device.sku || '—' },
        ...(group.devices.some(({ snapshot }) => ['UAV', 'UAV_GATEWAY'].includes(snapshot.deploymentRole)) ? [{
          key: 'deploymentRole', header: 'Vai trò', render: role => ({ UAV: 'UAV', UAV_GATEWAY: 'Bộ thu trên thiết bị bay' })[role] ?? '—',
        }] : []),
        ...(admin ? [{ key: 'sku', header: 'SKU' }] : []),
        { key: 'quantity', header: 'Số lượng', align: 'end' },
        { key: 'monthlyRentVnd', header: 'Đơn giá/tháng', align: 'end', render: formatVnd },
        { key: 'months', header: 'Thời hạn', render: () => group.rentalMonths + ' tháng' },
        { key: 'termTotalVnd', header: 'Thành tiền', align: 'end', render: value => value == null ? '—' : formatVnd(value) },
        { key: 'status', header: 'Trạng thái', render: () => status },
      ]} />
    {group.cropFlex?.packageCode !== 'NONE' && group.cropFlex?.enrollmentFeeVnd > 0 && <dl className="rental-finance">
      <div><dt>CropFlex {group.cropFlex.packageCode}</dt><dd>Phí {formatVnd(group.cropFlex.enrollmentFeeVnd)}</dd></div>
      <div><dt>Hạn mức hỗ trợ</dt><dd>{formatVnd(group.cropFlex.supportLimitVnd)}</dd></div>
    </dl>}
    {period && <p>Thời hạn từ {displayVietnameseTime(period.startsAt)} đến {displayVietnameseTime(period.endsAt)}</p>}
    {period?.maintenanceDates?.length > 0 && <p>Bảo trì dự kiến {period.maintenanceDates.map(displayVietnameseTime).join(' · ')}</p>}
  </details>
}
