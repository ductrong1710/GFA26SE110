import { useMemo } from 'react'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import FarmZoneMap from '../../farms/components/FarmZoneMap'
import { DeviceIdentifier } from '../../../shared/components/DeviceIdentifier.jsx'

export function SensorResultMap({ location, onClose, closeLabel = 'Quay lại kết quả' }) {
  const locationMap = useMemo(() => location && ({
    farm: { boundary: location.farmBoundary },
    zones: location.zone ? [location.zone] : [],
    nodes: [],
    placement: { points: [{
      sku: location.sensor.sku, typeId: location.sensor.typeId, driverCode: location.sensor.driverCode,
      latitude: location.sensor.latitude, longitude: location.sensor.longitude, actual: true,
      name: location.name || 'Cảm biến', label: 'Serial ' + location.sensor.serial, popupAutoPan: false, details: [],
    }] },
  }), [location])
  return <ManagementDialog title={'Vị trí cảm biến'}
      className="installation-test-map-dialog" closeLabel={closeLabel} onClose={onClose}>
      <div className="installation-test-map">
        <p><strong>{location.name || 'Cảm biến'}</strong>{location.zone?.name && ' · ' + location.zone.name}</p>
        <p className="installation-test-needs-check">{location.reason}</p>
        <p>Tọa độ đã xác nhận {location.sensor.latitude}, {location.sensor.longitude}</p>
        <DeviceIdentifier label="Số sê-ri" value={location.sensor.serial} />
        <DeviceIdentifier label="Bộ thu dữ liệu cảm biến" value={location.gateway} />
        <FarmZoneMap {...locationMap} acceptance />
      </div>
    </ManagementDialog>
}
