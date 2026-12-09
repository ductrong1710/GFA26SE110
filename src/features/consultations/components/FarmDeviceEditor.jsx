import CatalogProductImage from '../../inventory/components/CatalogProductImage'
import Icon from '../../../shared/components/Icon'
import { formatVnd } from '../utils/reportPricing.js'
import { emptyFarmDevices, defaultFarmRoles } from '../utils/farmDeviceProposal.js'

export function FarmDeviceEditor({ content, products, configured, saving, disabled, confirmed, onConfirm }) {
  const farm = content.farmDevices ?? emptyFarmDevices

  return <section className="report-review-section online-map-farm-devices" data-report-field="farmDevices" tabIndex={-1}>
    <h3>Thiết bị dùng chung cấp trang trại</h3>
    {defaultFarmRoles.map(role => {
      const item = farm.devices.find(entry => entry.deploymentRole === role)
      const product = products.find(entry => entry.id === item?.publicContentId)
      const title = role === 'UAV' ? 'UAV' : 'UAV Gateway'
      return <div className="online-farm-device-row" key={role}>
        <div className="online-farm-device-row__identity">
          <span className="online-farm-device-row__image">
            {product?.hasImage ? <CatalogProductImage product={product} /> : <Icon name="image" size={20} />}
          </span>
          <div>
            <strong>{title}</strong>
            <div>{product?.title ?? item?.productName ?? 'Chưa có thiết bị khả dụng'}</div>
          </div>
        </div>
        {item && <span className="online-farm-device-row__price">1 chiếc · {formatVnd(item.monthlyRentVnd)}/tháng</span>}
      </div>
    })}
    {!configured && <p role="status">Cần có một UAV và một UAV Gateway khả dụng trong danh mục cho thuê.</p>}
    <div className="online-farm-device-actions">
      <button type="button" className="app-ui-button app-ui-button--primary"
        disabled={!configured || disabled || saving || confirmed} onClick={onConfirm}>
        {confirmed ? 'Đã thuê' : saving ? 'Đang lưu…' : 'Xác nhận thuê'}
      </button>
    </div>
  </section>
}
