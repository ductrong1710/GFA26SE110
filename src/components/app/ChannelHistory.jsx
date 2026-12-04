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
  const tr = (vi, en) => vietnamese ? vi : en
  return <SectionCard title={tr('Lịch sử số đo', 'Channel reading history')}>
    <label>{tr('Kênh đo', 'Channel')}<select value={id ?? ''} onChange={e => setChannel(e.target.value)}>
      {channels.map(c => <option key={c.id} value={c.id}>{c.channelCode}</option>)}
    </select></label>
    <label>{tr('Từ', 'From')}<input type="datetime-local" step="1" value={range.from} onChange={e => setFixedRange({ ...range, from: e.target.value })} /></label>
    <label>{tr('Đến', 'To')}<input type="datetime-local" step="1" value={range.to} onChange={e => setFixedRange({ ...range, to: e.target.value })} /></label>
    {fixedRange && <button className="app-ui-button" onClick={() => setFixedRange(null)}>{tr('Xem 12 giờ gần nhất', 'Show latest 12 hours')}</button>}
    <ApiState vietnamese={vietnamese} {...query} />
    {!query.error && <DataTable vietnamese={vietnamese} caption={tr('Lịch sử kênh đo', 'Channel history')} loading={query.loading}
      emptyState={<EmptyState title={tr('Chưa có số đo trong khoảng thời gian này.', 'No sensor data available for the selected criteria.')} />}
      rows={query.data ?? []} columns={[
        { key: 'value', header: tr('Giá trị', 'Value') }, { key: 'unit', header: tr('Đơn vị', 'Unit') },
        { key: 'measuredAt', header: tr('Thời điểm đo', 'Measured At'), render: displayTime },
        { key: 'receivedAt', header: tr('Thời điểm nhận', 'Received At'), render: displayTime },
        { key: 'isValid', header: tr('Hợp lệ', 'Valid'), render: v => v ? tr('Có', 'Yes') : tr('Không', 'No') },
        ...(!vietnamese ? [{ key: 'validationError', header: 'Validation Details' }] : []),
      ]} />}
  </SectionCard>
}
