import { useEffect, useState } from 'react'
import { api } from '../../../shared/api'
import { displayTime } from '../../../shared/utils/display'
import { operationHistoryLabels } from '../../../shared/constants/operationLabels'
import { getStatusLabel } from '../../../shared/ui/uiState'
import ManagementDialog from '../../../shared/components/ManagementDialog'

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
  return <ManagementDialog title={`Lịch sử thiết bị · ${record.deviceCode ?? record.code}`} onClose={onClose}>
    {error ? <p role="alert">{error}</p> : !rows ? <p role="status">Đang tải lịch sử…</p> : rows.length === 0 ? <p>Chưa có lịch sử. Thiết bị cũ có thể được đăng ký trước khi hệ thống bắt đầu lưu lịch sử.</p> :
      <ol>{rows.map(row => <li key={`${row.source}-${row.id}`}><strong>{operationHistoryLabels[row.action] ?? getStatusLabel(row.action)}</strong> · {displayTime(row.createdAt)} · {row.actorId ? `Người dùng #${row.actorId}` : 'Hệ thống'}<p>{row.note}{row.farmId ? ` · Nông trại #${row.farmId}` : ''}</p></li>)}</ol>}
  </ManagementDialog>
}
