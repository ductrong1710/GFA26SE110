import { displayStatus } from '../../utils/vietnamese.js'
import { useState } from 'react'
import { api } from '../../services/api'
import { listAll } from '../../services/api/resources'
import { useApiQuery } from '../../services/api/useApiQuery'
import ApiState from './ApiState'

export default function InstallationDeviceAllocation({ job, onSaved }) {
  const [selected, setSelected] = useState({})
  const [note, setNote] = useState('')
  const [pending, setPending] = useState(false)
  const [error, setError] = useState('')
  const catalog = useApiQuery(`installation-device-catalog:${job.farmId}`, async signal => {
    const [sensors, uavs, gateways] = await Promise.all([listAll('/api/sensor-nodes', { farmId: job.farmId, isActive: true }, signal), listAll('/api/uavs', {}, signal), listAll('/api/gateways', {}, signal)])
    return [...sensors.filter(d => d.isActive).map(d => ({ value: `sensor:${d.id}`, label: `Cảm biến · ${d.deviceCode} · ${d.name}` })),
      ...uavs.filter(d => d.isActive).map(d => ({ value: `uav:${d.id}`, label: `Thiết bị bay · ${d.code} · ${d.name}` })),
      ...gateways.filter(d => d.isActive).map(d => ({ value: `gateway:${d.id}`, label: `Bộ thu · ${d.code} · ${d.name}` }))]
  })
  async function save(event) {
    event.preventDefault(); if (pending) return
    setPending(true); setError('')
    try {
      const devices = job.lines.flatMap(line => Array.from({ length: line.quantity }, (_, index) => {
        const [type, id] = selected[`${line.id}:${index}`].split(':')
        return { proposalLineId: line.id, sensorNodeId: type === 'sensor' ? Number(id) : null, uavId: type === 'uav' ? Number(id) : null, gatewayId: type === 'gateway' ? Number(id) : null }
      }))
      await api.request(`/api/installation-jobs/${job.id}/devices`, { method: 'PUT', body: { expectedRevision: job.revision, note, devices } }); onSaved()
    } catch (err) { setError(err.message) } finally { setPending(false) }
  }
  return <form className="management-form" aria-label="Cấp thiết bị lắp đặt" onSubmit={save}>
    <ApiState loading={catalog.loading} error={catalog.error} />{error && <p role="alert">{error}</p>}
    <fieldset disabled={pending || catalog.loading || !!catalog.error} className="management-form"><legend>Cấp thiết bị đã đăng ký</legend>
      <p>Chọn đủ bộ thiết bị cho lần lắp đặt. Khi lưu bộ mới, lịch sử cấp phát cũ vẫn được giữ.</p>
      {job.lines.flatMap(line => Array.from({ length: line.quantity }, (_, index) => {
        const key = `${line.id}:${index}`
        return <label key={key}>Thiết bị {index + 1} cho {displayStatus(line.deviceType)}<select required value={selected[key] ?? ''} onChange={event => setSelected({ ...selected, [key]: event.target.value })}>
          <option value="">Chọn thiết bị đã đăng ký</option>{catalog.data?.map(d => <option key={d.value} value={d.value} disabled={Object.entries(selected).some(([k, value]) => k !== key && value === d.value)}>{d.label}</option>)}
        </select></label>
      }))}
      <label>Ghi chú cấp thiết bị<textarea required maxLength={2000} value={note} onChange={event => setNote(event.target.value)} /></label>
      <button type="submit">Lưu thiết bị được cấp</button>
    </fieldset>
  </form>
}
