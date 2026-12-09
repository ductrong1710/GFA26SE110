import { useState } from 'react'
import { api } from '../../../shared/api'
import { listAll } from '../../../shared/api/resources'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { parseVietnamDateTime } from '../../../shared/utils/display'
import ApiState from '../../../shared/components/ApiState'

export default function UavServiceCreateForm({ onSaved, onCancel }) {
  const [farmId, setFarmId] = useState('')
  const [zoneId, setZoneId] = useState('')
  const [pending, setPending] = useState(false)
  const [error, setError] = useState('')
  const farms = useApiQuery('uav-service-farms', signal => listAll('/api/farms', {}, signal))
  const zones = useApiQuery(`uav-service-zones:${farmId}`, signal => listAll(`/api/farms/${farmId}/zones`, {}, signal), Boolean(farmId))
  async function submit(event) {
    event.preventDefault()
    if (pending || !event.currentTarget.reportValidity()) return
    const data = new FormData(event.currentTarget)
    const start = parseVietnamDateTime(data.get('desiredStartAt'))
    const end = parseVietnamDateTime(data.get('desiredEndAt'))
    if (!(end > start)) { setError('Thời gian kết thúc phải sau thời gian bắt đầu.'); return }
    setPending(true)
    setError('')
    try {
      onSaved(await api.request('/api/uav-services', { method: 'POST', body: {
        farmId: Number(farmId), zoneId: zoneId ? Number(zoneId) : null, type: data.get('type'),
        desiredStartAt: start.toISOString(), desiredEndAt: end.toISOString(), notes: data.get('notes').trim() || null,
      } }))
    } catch (cause) { setError(cause.message) }
    finally { setPending(false) }
  }
  return <form aria-label="Yêu cầu dịch vụ UAV" onSubmit={submit}><fieldset className="management-form" disabled={pending}>
    <legend>Yêu cầu dịch vụ UAV</legend>
    <ApiState loading={farms.loading} error={farms.error} reload={farms.reload} />
    <label>Nông trại (bắt buộc)<select name="farmId" required value={farmId} onChange={event => { setFarmId(event.target.value); setZoneId('') }}>
      <option value="">Chọn nông trại</option>{farms.data?.filter(farm => farm.isActive).map(farm => <option key={farm.id} value={farm.id}>{farm.name}</option>)}
    </select></label>
    <ApiState loading={zones.loading} error={zones.error} reload={zones.reload} />
    <label>Khu vực<select name="zoneId" disabled={!farmId} value={zoneId} onChange={event => setZoneId(event.target.value)}>
      <option value="">Toàn nông trại</option>{zones.data?.map(zone => <option key={zone.id} value={zone.id}>{zone.name}</option>)}
    </select></label>
    <fieldset><legend>Loại dịch vụ (bắt buộc)</legend>
      <label className="management-check"><input type="radio" name="type" value="SENSOR" defaultChecked /> Thu thập cảm biến</label>
      <label className="management-check"><input type="radio" name="type" value="VIDEO" /> Quay video</label>
      <label className="management-check"><input type="radio" name="type" value="BOTH" /> Cảm biến và video</label>
    </fieldset>
    <label>Bắt đầu mong muốn (giờ Việt Nam, bắt buộc)<input name="desiredStartAt" type="datetime-local" required /></label>
    <label>Kết thúc mong muốn (giờ Việt Nam, bắt buộc)<input name="desiredEndAt" type="datetime-local" required /></label>
    <label>Ghi chú<textarea name="notes" maxLength={2000} /></label>
    {error && <p role="alert">{error}</p>}
    <button type="submit">Gửi yêu cầu UAV</button><button type="button" onClick={onCancel}>Hủy</button>
  </fieldset></form>
}
