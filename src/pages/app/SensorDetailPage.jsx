import ChannelHistory from '../../components/app/ChannelHistory'
import UnresolvedReadings from '../../components/app/UnresolvedReadings'
import SensorConfiguration from '../../components/app/SensorConfiguration'
import ApiState from '../../components/app/ApiState'
import { api } from '../../services/api'
import { useApiQuery } from '../../services/api/useApiQuery'
import { READING_REFRESH_MS } from '../../services/api/useReadingQuery'
import { useState } from 'react'
import { Link, useParams, useOutletContext } from 'react-router-dom'
import Breadcrumb from '../../components/Breadcrumb'
import { useAuth } from '../../context/AuthContext'
import { useOperations } from '../../context/OperationsContext'
import { getOperationalSensorDetails } from '../../services/api/selectors'
import { displayTime } from '../../utils/display'
import { PERMISSIONS } from '../../config/permissions'
import { PageHeader, SectionCard, StatusBadge, BatteryIndicator, DataTable, EmptyState } from '../../components/app/ui'
import EquipmentDialog from '../../components/app/EquipmentDialog'
import '../../styles/operations.css'

export default function SensorDetailPage() {
  const { id } = useParams()
  const { operations, changeOperations, loading, error, reload } = useOperations()
  const { farmWorkspace, currentFarm } = useOutletContext()
  const { can, user, activeRole } = useAuth()
  const [mode, setMode] = useState(null)
  const [notice, setNotice] = useState('')
  const validId = /^\d+$/.test(id)
  const latest = useApiQuery(`latest:${user?.id}:${activeRole}:${id}`, signal => api.get(`/api/sensor-nodes/${id}/latest`, {}, signal), validId && Boolean(user), READING_REFRESH_MS)
  const node = validId ? getOperationalSensorDetails(Number(id), { ...operations, latestReadings: latest.data ?? [] }, farmWorkspace) : null
  const manage = can(PERMISSIONS.SENSORS_MANAGE)
  if (loading || error || !node) return <div className="app-ui operations-page">
    <Breadcrumb parents={[{ to: '/app/sensors', label: 'Sensor Nodes' }]} current={`Chi tiết cảm biến #${id}`} />
    {loading || error ? <ApiState loading={loading} error={error} reload={reload} /> :
      <EmptyState title="Sensor not found" description="This sensor is not available in your account." />}
  </div>
  return <div className="app-ui operations-page">
    <ApiState {...latest} />
    <PageHeader title={node.name} description={`${node.farm?.name} · ${node.zone?.name}`} breadcrumbs={[{ to: '/app/sensors', label: 'Sensor Nodes' }]} actions={manage && <><button className="app-ui-button" onClick={() => setMode('edit')}>Edit Sensor</button><button className="app-ui-button" onClick={() => setMode('assign')}>Assign to Zone</button><button className="app-ui-button" onClick={() => setMode('toggle')}>{node.isActive ? 'Disable' : 'Enable'}</button></>} />
    {notice && <p className="management-success" role="status">{notice}</p>}
    <SectionCard title="Sensor identity" actions={<StatusBadge status={node.displayStatus} label={!node.isActive ? 'Disabled' : undefined} />}>
      {node.displayStatus === 'OFFLINE' && <p>{node.lastSeenAt
        ? `Device is offline. Last data received at ${displayTime(node.lastSeenAt)}.`
        : 'Device is offline. No contact time has been recorded.'}</p>}
      <dl className="operations-details">{[['Device Code', node.deviceCode], ['Zone', node.zone?.name], ['Protocol', node.protocol ?? 'Not supplied'], ['MAC Address', node.macAddress || 'Not recorded'], ['Serial Number', node.serialNumber || 'Not recorded'], ['Model', node.model || 'Not recorded'], ['Last Seen', displayTime(node.lastSeenAt)], ['Last Collected', displayTime(node.lastCollectedAt)]].map(([label, value]) => <div key={label}><dt>{label}</dt><dd>{value}</dd></div>)}<div><dt>Battery</dt><dd><BatteryIndicator value={node.batteryPercent} /></dd></div></dl>
    </SectionCard>
    <SectionCard title="Sensor channels & latest readings" description="Most recent collected value per channel, from synchronized backend measurements.">
      <DataTable caption="Sensor channels and latest readings" rows={node.channels} columns={[
        { key: 'channelCode', header: 'Channel' }, { key: 'type', header: 'Unit', render: (type) => type.unit },
        { key: 'latestReading', header: 'Latest Reading', render: (reading) => reading?.value ?? 'No readings' },
        { key: 'collected', header: 'Collected At', render: (_, row) => displayTime(row.latestReading?.collectedAt) },
        { key: 'receipt', header: 'Data Location', render: (_, row) => row.latestReading ? <StatusBadge status={row.latestReading.receivedAt ? 'SUCCESS' : 'PENDING'} label={row.latestReading.receivedAt ? 'Synchronized' : 'Buffered locally'} /> : 'No readings' },
      ]} emptyState={<EmptyState title="No channels registered" description="Channel configuration and readings will appear after device provisioning." />} />
    </SectionCard>
    <ChannelHistory channels={node.channels} />
    <UnresolvedReadings key={node.id} nodeId={node.id} />
    <SensorConfiguration node={node} types={operations.sensorTypes} reload={reload} />
    <SectionCard title="Collection history" description="Collection attempts are recorded per mission.">
      <p>Open a mission to inspect sensor attempts, retries, and errors. <Link to="/app/missions">View missions</Link></p>
    </SectionCard>
    {manage && mode && <EquipmentDialog key={`${node.id}-${mode}`} kind="sensor" record={node} mode={mode} workspace={farmWorkspace} operations={operations} currentFarm={currentFarm} onClose={() => setMode(null)} onSave={async (values) => { await changeOperations({ kind: 'sensor', id: node.id, action: mode === 'toggle' ? 'toggle' : 'save', values }, farmWorkspace); setNotice('Sensor updated successfully.'); setMode(null) }} />}
  </div>
}

