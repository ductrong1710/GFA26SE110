import { useState } from 'react'
import { api } from '../../../shared/api'
import { nullableNumber } from '../../../shared/api/adapters'
import { useAuth } from '../../../app/providers/AuthContext'
import { PERMISSIONS } from '../../../app/config/permissions'
import { SectionCard } from '../../../shared/ui'
import ThresholdHistory from './ThresholdHistory'

export default function SensorConfiguration({ node, types, reload }) {
  const { can } = useAuth()
  const manage = can(PERMISSIONS.SENSORS_MANAGE)
  const configure = can(PERMISSIONS.THRESHOLDS_MANAGE)
  const [edit, setEdit] = useState(null)
  const [historyChannel, setHistoryChannel] = useState(null)
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)
  const [notice, setNotice] = useState('')
  const openThreshold = async channel => {
    setBusy(true); setError('')
    try { const values = await api.get(`/api/sensor-channels/${channel.id}/threshold`).catch(e => { if (e.status === 404) return { isEnabled: true }; throw e }); setEdit({ ...values, kind: 'threshold', id: channel.id }) }
    catch (e) { setError(e.message) } finally { setBusy(false) }
  }
  const save = async event => {
    event.preventDefault(); setBusy(true); setError('')
    try {
      if (edit.kind === 'type') await api.post('/api/sensor-types', { code: edit.code, name: edit.name, unit: edit.unit || null, description: edit.description || null })
      else if (edit.kind === 'channel') {
        const body = { sensorTypeId: Number(edit.sensorTypeId), channelCode: edit.channelCode, name: edit.name || null, isActive: edit.isActive }
        if (edit.id) await api.put(`/api/sensor-channels/${edit.id}`, body)
        else await api.post(`/api/sensor-nodes/${node.id}/channels`, body)
      } else await api.request(`/api/sensor-channels/${edit.id}/threshold`, { method: 'PUT', toastMessage: 'Đã cập nhật ngưỡng cảnh báo.', body: { minValue: nullableNumber(edit.minValue), maxValue: nullableNumber(edit.maxValue), dataTimeoutMinutes: nullableNumber(edit.dataTimeoutMinutes), lowBatteryPercent: nullableNumber(edit.lowBatteryPercent), isEnabled: edit.isEnabled } })
      setNotice('Đã lưu cấu hình.'); setHistoryChannel(null); setEdit(null); reload()
    } catch (e) { setError(e.message) } finally { setBusy(false) }
  }
  const field = (key, label, type = 'text', required = false) => <label>{label}<input type={type} step={type === 'number' ? 'any' : undefined} required={required} value={edit[key] ?? ''} onChange={e => setEdit({ ...edit, [key]: e.target.value })} /></label>
  return <SectionCard title="Cấu hình kênh đo" description="Quản lý loại cảm biến và giới hạn của từng kênh đo.">
    {error && <p role="alert">{error}</p>}{notice && <p role="status">{notice}</p>}
    {manage && <div className="operations-actions"><button className="app-ui-button" disabled={busy} onClick={() => setEdit({ kind: 'channel', sensorTypeId: types[0]?.id ?? '', isActive: true })}>Thêm kênh đo</button><button className="app-ui-button" disabled={busy} onClick={() => setEdit({ kind: 'type' })}>Tạo loại cảm biến</button></div>}
    <ul>{node.channels.map(c => <li key={c.id}>{c.channelCode} · {c.type.name} {manage && <button className="app-ui-button" disabled={busy} onClick={() => setEdit({ ...c, kind: 'channel' })}>Chỉnh sửa kênh đo</button>} {configure && <>
      <button className="app-ui-button" disabled={busy} onClick={() => openThreshold(c)}>Cấu hình ngưỡng</button>
      <button className="app-ui-button" aria-expanded={historyChannel?.id === c.id} onClick={() => setHistoryChannel(historyChannel?.id === c.id ? null : c)}>Lịch sử ngưỡng cảnh báo</button>
    </>}</li>)}</ul>
    {configure && historyChannel && node.channels.some(c => c.id === historyChannel.id) && <ThresholdHistory key={historyChannel.id} channel={historyChannel} />}
    {edit && <form onSubmit={save} className="management-form">
      {edit.kind === 'type' && <>{field('code', 'Mã loại cảm biến', 'text', true)}{field('name', 'Tên loại cảm biến', 'text', true)}{field('unit', 'Đơn vị')}{field('description', 'Mô tả')}</>}
      {edit.kind === 'channel' && <><label>Loại cảm biến<select required value={edit.sensorTypeId} onChange={e => setEdit({ ...edit, sensorTypeId: e.target.value })}><option value="">Chọn loại cảm biến</option>{types.map(t => <option key={t.id} value={t.id}>{t.name}</option>)}</select></label>{field('channelCode', 'Mã kênh đo', 'text', true)}{field('name', 'Tên kênh đo')}<label><input type="checkbox" checked={edit.isActive} onChange={e => setEdit({ ...edit, isActive: e.target.checked })} />Kênh đo đang hoạt động</label></>}
      {edit.kind === 'threshold' && <>{field('minValue', 'Thấp nhất', 'number')}{field('maxValue', 'Cao nhất', 'number')}{field('dataTimeoutMinutes', 'Thời gian chờ dữ liệu (phút)', 'number')}{field('lowBatteryPercent', 'Ngưỡng pin yếu (%)', 'number')}<label><input type="checkbox" checked={edit.isEnabled} onChange={e => setEdit({ ...edit, isEnabled: e.target.checked })} />Bật ngưỡng cảnh báo</label></>}
      <button disabled={busy} className="app-ui-button app-ui-button--primary">{busy ? 'Đang lưu…' : 'Lưu cấu hình'}</button><button type="button" disabled={busy} className="app-ui-button" onClick={() => setEdit(null)}>Hủy</button>
    </form>}
  </SectionCard>
}
