import { Link } from 'react-router-dom'
import { API_BASE_URL } from '../../../app/config/api'
import Icon from '../../../shared/components/Icon'
import '../styles/homepage-equipment.css'

const rentCurrency = new Intl.NumberFormat('vi-VN', { style: 'currency', currency: 'VND' })
const labels = { soil_moisture: 'Độ ẩm đất', air_temperature: 'Nhiệt độ không khí', air_humidity: 'Độ ẩm không khí' }
export const measurementLabel = code => labels[code] ?? code

export function DeviceStock({ quantity, status }) {
  return <p className="homepage-equipment-stock" data-available={quantity > 0 && status !== 'STOPPED'}>
    {quantity === 0 ? 'Tạm hết hàng' : status === 'STOPPED' ? 'Tạm ngừng cung cấp'
      : quantity == null ? 'Tồn kho chưa cập nhật' : `Còn ${quantity} thiết bị`}
  </p>
}

export function DeviceRent({ value }) {
  const price = value == null ? '' : rentCurrency.format(value)
  return <div className="homepage-equipment-price">{price && <>
    <strong data-long-price={price.length > 18}>{price}</strong><span>/ thiết bị / tháng</span>
  </>}</div>
}

export default function PublicDeviceCard({ device }) {
  let measurements = []
  try {
    const value = JSON.parse(device.measurementsJson ?? '[]')
    if (Array.isArray(value)) measurements = value
  } catch { /* Older entries can lack valid measurement metadata. */ }
  return <article className="homepage-equipment-card">
    <div className="homepage-equipment-media">{device.hasImage && <img loading="lazy"
      src={`${API_BASE_URL}/api/public-devices/${device.id}/image`} alt={device.title} />}</div>
    <div className="homepage-equipment-copy">
      <DeviceStock quantity={device.availableQuantity} status={device.supplyStatus} />
      <h3>{device.title}</h3>
      <p className="homepage-equipment-measurements">{measurements.map(measurementLabel).join(' · ')}</p>
      <p className="homepage-equipment-description">{device.body}</p>
      <DeviceRent value={device.allowRental ? device.estimatedMonthlyRentVnd : null} />
      <Link className="homepage-equipment-consult" to={`/thiet-bi/${device.id}`}>
        Xem chi tiết <Icon name="arrowRight" size={16} />
      </Link>
    </div>
  </article>
}
