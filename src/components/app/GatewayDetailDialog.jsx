import { api } from '../../services/api'
import { GATEWAY_LABELS, SENSOR_GATEWAY, UAV_GATEWAY, assignedUavLabel } from '../../services/api/selectors'
import { useApiQuery } from '../../services/api/useApiQuery'
import { displayTime } from '../../utils/display'
import ApiState from './ApiState'
import AssetMetadata from './AssetMetadata'
import ManagementDialog from './ManagementDialog'
import { BatteryIndicator, StatusBadge } from './ui'

export function GatewayTypeBadge({ type }) {
  const tone = type === UAV_GATEWAY ? 'INFO' : type === SENSOR_GATEWAY ? 'ACTIVE' : 'WARNING'
  const label = Object.hasOwn(GATEWAY_LABELS, type) ? GATEWAY_LABELS[type] : `Needs classification (${type || 'unknown'})`
  return <StatusBadge status={tone} label={label} />
}

export default function GatewayDetailDialog({ id, uavs, farms, onClose }) {
  const { data, loading, error, reload } = useApiQuery(`gateway-detail:${id}`, signal => api.get(`/api/gateways/${id}`, {}, signal), true, 10000)
  const farmId = data?.rental?.farmId
  return <ManagementDialog title={data ? `Gateway · ${data.code}` : 'Gateway details'} onClose={onClose}>
    <ApiState loading={loading} error={error} reload={reload} />
    {data && <><dl>
      <dt>Name</dt><dd>{data.name}</dd>
      <dt>Gateway Type</dt><dd><GatewayTypeBadge type={data.gatewayType} /></dd>
      <dt>Assigned UAV</dt><dd>{assignedUavLabel(data, uavs)}</dd>
      <dt>Rental farm</dt><dd>{farmId ? farms.find(farm => farm.id === farmId)?.name ?? `Farm #${farmId}` : 'Unassigned'}</dd>
      <dt>Status</dt><dd><StatusBadge status={data.status} /></dd>
      <dt>Battery</dt><dd><BatteryIndicator value={data.batteryPercent} /></dd>
      <dt>Firmware version</dt><dd>{data.firmwareVersion || 'Not provided'}</dd>
      <dt>Last seen</dt><dd>{displayTime(data.lastSeenAt)}</dd>
      <dt>Created</dt><dd>{displayTime(data.createdAt)}</dd>
      <dt>Updated</dt><dd>{displayTime(data.updatedAt)}</dd>
    </dl><AssetMetadata record={data} /></>}
  </ManagementDialog>
}
