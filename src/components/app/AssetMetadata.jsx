import { displayTime } from '../../utils/display'

export default function AssetMetadata({ record }) {
  return <details><summary>{record.serialNumber || 'Asset details'}</summary>
    <p>Manufacturer: {record.manufacturer || 'Not recorded'}</p>
    <p>Commissioned: {displayTime(record.commissionedAt)}</p>
    <p>Warranty end: {displayTime(record.warrantyUntil)}</p>
    <p>{record.warrantyNotes || 'Warranty terms not recorded'}</p>
    <p>{record.isActive ? 'In service' : 'Retired / inactive'}</p>
  </details>
}
