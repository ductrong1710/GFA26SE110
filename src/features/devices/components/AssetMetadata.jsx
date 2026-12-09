import { displayTime } from '../../../shared/utils/display'

export default function AssetMetadata({ record }) {
  return <details><summary>{record.serialNumber || 'Thông tin thiết bị'}</summary>
    <p>Nhà sản xuất: {record.manufacturer || 'Chưa ghi nhận'}</p>
    <p>Đưa vào sử dụng: {displayTime(record.commissionedAt)}</p>
    <p>Hết bảo hành: {displayTime(record.warrantyUntil)}</p>
    <p>{record.warrantyNotes || 'Chưa ghi nhận điều khoản bảo hành'}</p>
    <p>{record.isActive ? 'Đang sử dụng' : 'Đã ngừng sử dụng'}</p>
  </details>
}
