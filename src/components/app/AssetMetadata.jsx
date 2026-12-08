import { displayTime } from '../../utils/display'

export default function AssetMetadata({ record }) {
  return <details><summary>{record.serialNumber || 'Thông tin thiết bị'}</summary>
    <p>Nhà sản xuất: {record.manufacturer || 'Chưa ghi nhận'}</p>
    <p>Ngày đưa vào sử dụng: {displayTime(record.commissionedAt)}</p>
    <p>Hết bảo hành: {displayTime(record.warrantyUntil)}</p>
    <p>{record.warrantyNotes || 'Chưa ghi nhận điều khoản bảo hành'}</p>
    <p>{record.isActive ? 'Đang sử dụng' : 'Ngừng sử dụng'}</p>
  </details>
}
