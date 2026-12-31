import { useState } from 'react'
import { getStatusLabel } from '../../../shared/ui/uiState'
import { useAuth } from '../../../app/providers/AuthContext'
import { api } from '../../../shared/api'
import { listAll } from '../../../shared/api/resources'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import ApiState from '../../../shared/components/ApiState'
import EvidenceImages from '../../../shared/components/EvidenceImages'
import { SectionCard } from '../../../shared/ui'

export default function CropReportForm({ onSaved, busy = false, onBusyChange, initialSeason = null }) {
  const { user } = useAuth()
  const [chosenFarmId, setFarmId] = useState(initialSeason ? String(initialSeason.farmId) : '')
  const [zoneId, setZoneId] = useState(initialSeason?.zoneId ? String(initialSeason.zoneId) : '')
  const [season, setSeason] = useState(initialSeason)
  const [seasonPage, setSeasonPage] = useState(1)
  const [observedAt, setObservedAt] = useState('')
  const [nodeId, setNodeId] = useState('')
  const [selected, setSelected] = useState([])
  const [crop, setCrop] = useState(initialSeason?.crop ?? '')
  const [description, setDescription] = useState('')
  const [images, setImages] = useState([])
  const [pending, setPending] = useState(false)
  const [reading, setReading] = useState(false)
  const [error, setError] = useState('')
  const farms = useApiQuery('crop-farms', signal => listAll('/api/farms', {}, signal))
  const availableFarms = (farms.data ?? []).filter(item => item.isActive || item.awaitingActivation)
  const farmId = chosenFarmId || (availableFarms.length === 1 ? String(availableFarms[0].id) : '')
  const farm = availableFarms.find(item => item.id === Number(farmId))
  const zones = useApiQuery(`crop-zones:${farmId}`, signal => listAll(`/api/farms/${farmId}/zones`, {}, signal), Boolean(farmId))
  const nodes = useApiQuery(`crop-nodes:${farmId}:${zoneId}`, signal => listAll('/api/sensor-nodes', { farmId: Number(farmId), ...(zoneId ? { zoneId: Number(zoneId) } : {}) }, signal), Boolean(farmId))
  const channels = useApiQuery(`crop-channels:${nodeId}`, signal => listAll(`/api/sensor-nodes/${nodeId}/channels`, {}, signal), Boolean(nodeId))
  const seasons = useApiQuery(`crop-season-options:${farmId}:${zoneId}:${seasonPage}`, signal => api.request('/api/crop-seasons', {
    query: { farmId: Number(farmId), ...(zoneId ? { zoneId: Number(zoneId) } : { wholeFarmOnly: true }), page: seasonPage }, signal,
  }), Boolean(farmId))
  const options = (seasons.data?.items ?? []).filter(item => item.ownerId === user.id && item.farmId === Number(farmId) && (item.zoneId ?? null) === (zoneId ? Number(zoneId) : null))
  async function submit(event) {
    event.preventDefault(); if (pending || reading || busy) return
    setError('')
    if (!farm?.isActive || farm.awaitingActivation || !crop.trim() || !description.trim()) { setError('Chọn nông trại đang hoạt động và mô tả triệu chứng cây trồng.'); return }
    if (zoneId && !zones.data?.some(zone => zone.id === Number(zoneId))) { setError('Chọn khu vực thuộc nông trại này.'); return }
    if (!observedAt || !Number.isFinite(new Date(observedAt).getTime())) { setError('Nhập thời điểm quan sát triệu chứng.'); return }
    setPending(true); onBusyChange?.(true)
    try {
      const row = await api.request('/api/crop-condition-reports', { method: 'POST', toastMessage: 'Đã gửi báo cáo tình trạng cây trồng.', body: { farmId: Number(farmId), zoneId: zoneId ? Number(zoneId) : null,
        crop: crop.trim(), description: description.trim(), cropSeasonId: season?.id ?? null, observedAt: new Date(observedAt).toISOString(), sensorChannelIds: selected.map(channel => channel.id), images } })
      setDescription(''); setImages([]); setSelected([]); setObservedAt(''); onSaved(row)
    } catch (cause) { setError(cause.message) } finally { setPending(false); onBusyChange?.(false) }
  }
  return <SectionCard title="Báo cáo tình trạng cây trồng"><form onSubmit={submit} className="management-form" aria-label="Báo cáo tình trạng cây trồng">
    {error && <p role="alert">{error}</p>}
    <fieldset disabled={pending || reading || busy} className="management-form"><legend>Triệu chứng cây trồng</legend>
      <ApiState loading={farms.loading} error={farms.error} reload={farms.reload} />
      <label>Nông trại<select required disabled={availableFarms.length === 1 && Boolean(farm)} value={farmId} onChange={event => { setFarmId(event.target.value); setZoneId(''); setNodeId(''); setSelected([]); setSeason(null); setSeasonPage(1) }}>
        <option value="">Chọn nông trại</option>{availableFarms.map(farm => <option key={farm.id} value={farm.id}>{farm.name}</option>)}
      </select></label>
      <ApiState loading={zones.loading} error={zones.error} reload={zones.reload} />
      <label>Khu vực<select disabled={!farmId} value={zoneId} onChange={event => { setZoneId(event.target.value); setNodeId(''); setSelected([]); setSeason(null); setSeasonPage(1) }}>
        <option value="">Toàn bộ nông trại</option>{(zones.data ?? []).map(zone => <option key={zone.id} value={zone.id}>{zone.name}</option>)}
      </select></label>
      <ApiState loading={seasons.loading} error={seasons.error} reload={seasons.reload} />
      <label>Mùa vụ (tùy chọn)<select disabled={!farmId} value={season?.id ?? ''} onChange={event => {
        const chosen = options.find(item => item.id === Number(event.target.value)) ?? null
        setSeason(chosen); if (chosen) setCrop(chosen.crop)
      }}><option value="">Báo cáo riêng, chưa gắn mùa vụ</option>
        {season && !options.some(item => item.id === season.id) && <option value={season.id}>{season.name}</option>}
        {options.map(item => <option key={item.id} value={item.id}>{item.name} ({getStatusLabel(item.status)})</option>)}
      </select></label>
      {seasons.data?.pagination?.totalPages > 1 && <div><button type="button" disabled={seasonPage === 1 || seasons.loading} onClick={() => setSeasonPage(seasonPage - 1)}>Danh sách mùa vụ trước</button>
        <span> Trang {seasonPage} </span><button type="button" disabled={seasons.loading || seasonPage >= (seasons.data?.pagination?.totalPages ?? 0)} onClick={() => setSeasonPage(seasonPage + 1)}>Danh sách mùa vụ tiếp theo</button></div>}
      <label>Cây trồng<input required readOnly={Boolean(season)} maxLength={200} value={crop} onChange={event => setCrop(event.target.value)} /></label>
      <label>Thời điểm quan sát (giờ địa phương)<input required type="datetime-local" value={observedAt} onChange={event => setObservedAt(event.target.value)} /></label>
      <label>Triệu chứng<textarea required maxLength={4000} value={description} onChange={event => setDescription(event.target.value)} /></label>
      <EvidenceImages dropzone vietnamese uploadHint="Ảnh tình trạng cây trồng (không bắt buộc)" images={images} onChange={setImages} onBusyChange={value => { setReading(value); onBusyChange?.(value) }} />
      <ApiState loading={nodes.loading} error={nodes.error} reload={nodes.reload} />
      <label>Nút cảm biến liên quan (tùy chọn)<select disabled={!farmId} value={nodeId} onChange={event => setNodeId(event.target.value)}>
        <option value="">Chọn cảm biến</option>{(nodes.data ?? []).map(node => <option key={node.id} value={node.id}>{node.name} ({node.deviceCode})</option>)}
      </select></label>
      <ApiState loading={channels.loading} error={channels.error} reload={channels.reload} />
      {(channels.data ?? []).map(channel => <label key={channel.id}><input type="checkbox" checked={selected.some(item => item.id === channel.id)}
        disabled={selected.length >= 50 && !selected.some(item => item.id === channel.id)}
        onChange={event => setSelected(event.target.checked ? [...selected, channel] : selected.filter(item => item.id !== channel.id))} />{channel.name || channel.channelCode}</label>)}
      {selected.length > 0 && <p>Kênh đo đính kèm: {selected.map(channel => <button type="button" key={channel.id} onClick={() => setSelected(selected.filter(item => item.id !== channel.id))}>Xóa {channel.name || channel.channelCode}</button>)}</p>}
      {farm?.awaitingActivation && <p role="status">Hợp đồng chưa kích hoạt. Bạn có thể gửi báo cáo cây trồng sau khi kích hoạt.</p>}
      <button type="submit" className="app-ui-button app-ui-button--primary" disabled={!farm?.isActive || farm.awaitingActivation}>Gửi báo cáo cây trồng</button>
    </fieldset>{pending && <p role="status">Đang gửi báo cáo…</p>}
  </form></SectionCard>
}
