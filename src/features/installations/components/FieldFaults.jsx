import { displayVietnameseTime as time } from '../../../shared/utils/display'
import CatalogProductImage from '../../inventory/components/CatalogProductImage'
import EvidenceImages from '../../../shared/components/EvidenceImages'
import { hasPosition } from '../utils/installationPlacement'
import { button } from '../constants/fieldWork.js'

export function FaultDeviceCards({ devices, path, onFault }) {
  return devices.length ? <ul className="management-form">{devices.map(device => <li key={device.serialId}>
    <CatalogProductImage product={{ ...device, id: device.serialId }} imagePath={path + '/devices/' + device.serialId + '/image'} />
    <strong>{device.name}</strong> · {device.sku ?? '—'} · Số sê-ri {device.serial}
    <p>{device.passed ? 'Đã kiểm thử đạt' : device.positionConfirmed ? 'Chưa có kết quả đạt' : 'Chưa xác nhận lắp đặt'}
      {hasPosition(device) && ' · ' + device.latitude + ', ' + device.longitude}</p>
    <button type="button" className={button} onClick={() => onFault(device)}>Báo lỗi số sê-ri {device.serial}</button>
  </li>)}</ul> : <p>Chưa có thiết bị đã cấp cho phạm vi này.</p>
}

export function ShortageList({ rows, zones }) {
  return <details open><summary>Đối chiếu thiết bị theo phương án</summary>
    <ul>{rows.map(row => <li key={row.lineId}>{zones.find(zone => zone.id === row.zoneId)?.name ?? 'Dùng chung cấp nông trại'}
      {' · '}{row.name} · SKU {row.sku ?? '—'} · Kiểm thử đạt {row.passed}/{row.required}
      {row.retained != null && <> · Đã lắp và giữ lại {row.retained}/{row.required}</>}
      {' · Cần cấp bổ sung '}{row.missing}
      {row.replacementRequired != null && <> (Thay thiết bị lỗi: {row.replacementRequired}; chưa lắp: {Math.max(0, row.missing - row.replacementRequired)})</>}</li>)}</ul>
  </details>
}

export function FaultList({ faults, onReceive }) {
  if (!faults.length) return <p>Chưa có thiết bị báo lỗi.</p>
  return <ul>{faults.map(fault => <li key={fault.serialId}>
    <strong>{fault.name && fault.name + ' · '}{fault.serial} · {fault.sku}</strong> · {fault.reason} · {time(fault.createdAt)}
    {fault.replacementSerial ? <p>Số sê-ri thay thế {fault.replacementSerial}</p>
      : <p>{fault.reserved ? 'Đã giữ một thiết bị bổ sung' : fault.requested ? 'Đang chờ giữ thiết bị bổ sung' : 'Cần cấp bổ sung'}</p>}
    {!!fault.images?.length && <EvidenceImages vietnamese images={fault.images} />}
    {onReceive && fault.needsReceipt && <button className={button} type="button" onClick={() => onReceive(fault)}>Xác nhận đã nhận thiết bị lỗi</button>}
  </li>)}</ul>
}
