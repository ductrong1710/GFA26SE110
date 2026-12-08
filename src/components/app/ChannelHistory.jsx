import { useState } from 'react'
import { useAuth } from '../../context/AuthContext'
import { useReadingQuery } from '../../services/api/useReadingQuery'
import { listAll } from '../../services/api/resources'
import { SectionCard, DataTable, EmptyState } from './ui'
import ApiState from './ApiState'
import { displayTime } from '../../utils/display'

export default function ChannelHistory({ channels, vietnamese = false }) {
  const { user, activeRole } = useAuth()
  const [channel, setChannel] = useState('')
  const [fixedRange, setFixedRange] = useState(null)
  const id = channels.some(c => c.id === Number(channel)) ? channel : channels[0]?.id
  const since = channels.find(c => c.id === Number(id))?.since
  const query = useReadingQuery(`channel-history:${user.id}:${activeRole}:${id}:${since ?? ''}`, fixedRange, (bounds, signal) => {
    if (since && Date.parse(bounds.to) < Date.parse(since)) return []
    const from = since && Date.parse(bounds.from) < Date.parse(since) ? since : bounds.from
    return listAll(`/api/sensor-channels/${id}/history`, { ...bounds, from }, signal)
  }, Boolean(id))
  const range = query.range
  return <SectionCard title={'Lịch sử số đo'}>
    <label>{'Kênh đo'}<select value={id ?? ''} onChange={e => setChannel(e.target.value)}>
      {channels.map(c => <option key={c.id} value={c.id}>{c.channelCode}</option>)}
    </select></label>
    <label>{'Từ'}<input type="datetime-local" step="1" value={range.from} onChange={e => setFixedRange({ ...range, from: e.target.value })} /></label>
    <label>{'Đến'}<input type="datetime-local" step="1" value={range.to} onChange={e => setFixedRange({ ...range, to: e.target.value })} /></label>
    {fixedRange && <button className="app-ui-button" onClick={() => setFixedRange(null)}>{'Xem 12 giờ gần nhất'}</button>}
    <ApiState vietnamese={vietnamese} {...query} />
    {!query.error && <DataTable vietnamese={vietnamese} caption={'Lịch sử kênh đo'} loading={query.loading}
      emptyState={<EmptyState title={'Chưa có số đo trong khoảng thời gian này.'} />}
      rows={query.data ?? []} columns={[
        { key: 'value', header: 'Giá trị' }, { key: 'unit', header: 'Đơn vị' },
        { key: 'measuredAt', header: 'Thời điểm đo', render: displayTime },
        { key: 'receivedAt', header: 'Thời điểm nhận', render: displayTime },
        { key: 'isValid', header: 'Hợp lệ', render: v => v ? 'Có' : 'Không' },
        ...(!vietnamese ? [{ key: 'validationError', header: 'Chi tiết kiểm tra' }] : []),
      ]} />}
  </SectionCard>
}
