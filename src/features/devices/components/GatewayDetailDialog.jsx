import { useState } from 'react'
import PiSensorGateways from './PiSensorGateways'
import { api } from '../../../shared/api'
import { GATEWAY_LABELS, SENSOR_GATEWAY, UAV_GATEWAY, assignedUavLabel } from '../../../shared/api/selectors'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { displayTime } from '../../../shared/utils/display'
import ApiState from '../../../shared/components/ApiState'
import AssetMetadata from './AssetMetadata'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import { BatteryIndicator, StatusBadge } from '../../../shared/ui'

export function GatewayTypeBadge({ type }) {
  const tone = type === UAV_GATEWAY ? 'INFO' : type === SENSOR_GATEWAY ? 'ACTIVE' : 'WARNING'
  const label = Object.hasOwn(GATEWAY_LABELS, type) ? GATEWAY_LABELS[type] : `Cần xác nhận loại bộ thu (${type || 'unknown'})`
  return <StatusBadge status={tone} label={label} />
}

export default function GatewayDetailDialog({ id, uavs, farms, onClose, canManage }) {
  const [view, setView] = useState('detail')
  const { data, loading, error, reload } = useApiQuery(`gateway-detail:${id}`, signal => api.get(`/api/gateways/${id}`, {}, signal), true, 10000)
  const farmId = data?.rental?.farmId
  const showLinks = canManage && data?.gatewayType === UAV_GATEWAY && data.id === id && !error &&
    (!data.hardwareType || data.hardwareType === 'RASPBERRY_PI')
  return <ManagementDialog className={showLinks ? 'pi-detail' : ''} title={data ? `Bộ thu dữ liệu · ${data.code}` : 'Chi tiết bộ thu dữ liệu'} onClose={onClose}>
    <ApiState loading={loading} error={error} reload={reload} />
    {showLinks && <div className="pi-detail-views" role="group" aria-label="Thông tin Raspberry Pi">
      {Object.entries({ detail: 'Thông tin Pi', current: 'ESP8266 đã ghép', history: 'Lịch sử thu hồi' }).map(([key, label]) =>
        <button key={key} type="button" aria-pressed={view === key} onClick={() => setView(key)}
          className={view === key ? 'app-ui-button app-ui-button--primary' : 'app-ui-button'}>{label}</button>)}
    </div>}
    {showLinks && view !== 'detail' ? <PiSensorGateways gatewayId={id} history={view === 'history'} /> : data && <><dl>
      <dt>Tên</dt><dd>{data.name}</dd>
      <dt>Loại bộ thu dữ liệu</dt><dd><GatewayTypeBadge type={data.gatewayType} /></dd>
      <dt>Thiết bị bay được gán</dt><dd>{assignedUavLabel(data, uavs)}</dd>
      <dt>Nông trại đang thuê</dt><dd>{farmId ? farms.find(farm => farm.id === farmId)?.name ?? `Nông trại #${farmId}` : 'Chưa phân công'}</dd>
      <dt>Trạng thái</dt><dd><StatusBadge status={data.status} /></dd>
      <dt>Pin</dt><dd><BatteryIndicator value={data.batteryPercent} /></dd>
      <dt>Phiên bản phần mềm nhúng</dt><dd>{data.firmwareVersion || 'Chưa cung cấp'}</dd>
      <dt>Liên lạc lần cuối</dt><dd>{displayTime(data.lastSeenAt)}</dd>
      <dt>Ngày tạo</dt><dd>{displayTime(data.createdAt)}</dd>
      <dt>Cập nhật lần cuối</dt><dd>{displayTime(data.updatedAt)}</dd>
    </dl><AssetMetadata record={data} /></>}
  </ManagementDialog>
}
