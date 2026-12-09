import { useState } from 'react'
import { api } from '../../../shared/api'
import { listAll } from '../../../shared/api/resources'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import ApiState from '../../../shared/components/ApiState'

export default function CropSeasonForm({ season, onSaved, onCancel }) {
  const [farmId, setFarmId] = useState(String(season?.farmId ?? ''))
  const [zoneId, setZoneId] = useState(String(season?.zoneId ?? ''))
  const [error, setError] = useState('')
  const [pending, setPending] = useState(false)
  const farms = useApiQuery('season-farms', signal => listAll('/api/farms', {}, signal), !season)
  const zones = useApiQuery(`season-zones:${farmId}`, signal => listAll(`/api/farms/${farmId}/zones`, {}, signal), !season && Boolean(farmId))
  async function submit(event) {
    event.preventDefault()
    if (pending) return
    const data = new FormData(event.currentTarget)
    const number = key => data.get(key) ? Number(data.get(key)) : null
    const body = { farmId: Number(farmId), zoneId: zoneId ? Number(zoneId) : null, expectedRevision: season?.revision ?? 0,
      name: data.get('name').trim(), crop: data.get('crop').trim(), areaHectares: number('areaHectares'), cropAgeDays: number('cropAgeDays'),
      startDate: data.get('startDate') || null, expectedEndDate: data.get('expectedEndDate') || null, notes: data.get('notes').trim() || null }
    setPending(true)
    setError('')
    try {
      const result = await api.request(season ? `/api/crop-seasons/${season.id}` : '/api/crop-seasons', { method: season ? 'PUT' : 'POST', body,
        ...(!season && { toastMessage: 'Đã tạo mùa vụ.' }) })
      onSaved(result)
    } catch (cause) { setError(cause.message) }
    finally { setPending(false) }
  }
  return <form aria-label="Chi tiết mùa vụ" onSubmit={submit}><fieldset className="management-form" disabled={pending}>
    <legend>{season ? 'Chỉnh sửa mùa vụ' : 'Tạo mùa vụ'}</legend>
    {season ? <p>Nông trại #{farmId} · {zoneId ? `Khu vực #${zoneId}` : 'Toàn bộ nông trại'}</p> : <>
      <ApiState loading={farms.loading} error={farms.error} reload={farms.reload} /><label>Nông trại<select required value={farmId} onChange={event => { setFarmId(event.target.value); setZoneId('') }}>
        <option value="">Chọn nông trại</option>{farms.data?.filter(f => f.isActive).map(f => <option key={f.id} value={f.id}>{f.name}</option>)}</select></label>
      <ApiState loading={zones.loading} error={zones.error} reload={zones.reload} /><label>Khu vực<select disabled={!farmId} value={zoneId} onChange={event => setZoneId(event.target.value)}>
        <option value="">Toàn bộ nông trại</option>{zones.data?.map(z => <option key={z.id} value={z.id}>{z.name}</option>)}</select></label></>}
    <label>Tên mùa vụ<input name="name" required maxLength={200} defaultValue={season?.name} /></label>
    <label>Cây trồng<input name="crop" required maxLength={200} defaultValue={season?.crop} /></label>
    <label>Diện tích (ha)<input name="areaHectares" type="number" min="0.0001" step="0.0001" defaultValue={season?.areaHectares} /></label>
    <label>Tuổi cây (ngày)<input name="cropAgeDays" type="number" min="0" defaultValue={season?.cropAgeDays} /></label>
    <label>Ngày bắt đầu<input name="startDate" type="date" defaultValue={season?.startDate} /></label>
    <label>Ngày kết thúc dự kiến<input name="expectedEndDate" type="date" defaultValue={season?.expectedEndDate} /></label>
    <label>Ghi chú<textarea name="notes" maxLength={4000} defaultValue={season?.notes} /></label>
    {error && <p role="alert">{error}</p>}<button type="submit">Lưu mùa vụ</button><button type="button" onClick={onCancel}>Hủy</button>
  </fieldset></form>
}
