import { useEffect, useState } from 'react'
import { api } from '../../services/api'
import { displayTime } from '../../utils/display'
import ManagementDialog from './ManagementDialog'

export default function AssetHistoryDialog({ kind, record, onClose }) {
  const [rows, setRows] = useState(null)
  const [error, setError] = useState('')
  useEffect(() => {
    const controller = new AbortController()
    const route = { uav: 'uavs', gateway: 'gateways', sensor: 'sensor-nodes' }[kind]
    api.request(`/${route}/${record.id}/history`, { signal: controller.signal }).then(setRows).catch(err => {
      if (!controller.signal.aborted) setError(err.message)
    })
    return () => controller.abort()
  }, [kind, record.id])
  return <ManagementDialog title={`Asset history · ${record.deviceCode ?? record.code}`} onClose={onClose}>
    {error ? <p role="alert">{error}</p> : !rows ? <p role="status">Loading history…</p> : rows.length === 0 ? <p>No recorded history. Older equipment may predate audit tracking.</p> :
      <ol>{rows.map(row => <li key={`${row.source}-${row.id}`}><strong>{row.action}</strong> · {displayTime(row.createdAt)} · {row.actorId ? `User #${row.actorId}` : 'System'}<p>{row.note}{row.farmId ? ` · Farm #${row.farmId}` : ''}</p></li>)}</ol>}
  </ManagementDialog>
}
