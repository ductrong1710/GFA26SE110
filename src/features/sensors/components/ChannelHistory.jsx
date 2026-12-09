import { useState } from 'react'
import { useAuth } from '../../../app/providers/AuthContext'
import { useReadingQuery } from '../../monitoring/hooks/useReadingQuery'
import { listAll } from '../../../shared/api/resources'
import { SectionCard, DataTable, EmptyState } from '../../../shared/ui'
import ApiState from '../../../shared/components/ApiState'
import { displayTime } from '../../../shared/utils/display'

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
  return <SectionCard title={tr('Lịch sử số đo', 'Lịch sử kết quả đo theo kênh')}>
    <label>{tr('Kênh đo', 'Kênh đo')}<select value={id ?? ''} onChange={e => setChannel(e.target.value)}>
      {channels.map(c => <option key={c.id} value={c.id}>{c.channelCode}</option>)}
    </select></label>
    <label>{tr('Từ', 'Từ')}<input type="datetime-local" step="1" value={range.from} onChange={e => setFixedRange({ ...range, from: e.target.value })} /></label>
    <label>{tr('Đến', 'Đến')}<input type="datetime-local" step="1" value={range.to} onChange={e => setFixedRange({ ...range, to: e.target.value })} /></label>
    {fixedRange && <button className="app-ui-button" onClick={() => setFixedRange(null)}>{tr('Xem 12 giờ gần nhất', 'Xem 12 giờ gần nhất')}</button>}
    <ApiState vietnamese={vietnamese} {...query} />
    {!query.error && <DataTable vietnamese={vietnamese} caption={tr('Lịch sử kênh đo', 'Lịch sử kênh đo')} loading={query.loading}
      emptyState={<EmptyState title={tr('Chưa có số đo trong khoảng thời gian này.', 'Không có dữ liệu cảm biến phù hợp với bộ lọc.')} />}
      rows={query.data ?? []} columns={[
        { key: 'value', header: tr('Giá trị', 'Giá trị') }, { key: 'unit', header: tr('Đơn vị', 'Đơn vị') },
        { key: 'measuredAt', header: tr('Thời điểm đo', 'Thời điểm đo'), render: displayTime },
        { key: 'receivedAt', header: tr('Thời điểm nhận', 'Thời điểm nhận'), render: displayTime },
        { key: 'isValid', header: tr('Hợp lệ', 'Hợp lệ'), render: v => v ? tr('Có', 'Có') : tr('Không', 'Không') },
        ...(!vietnamese ? [{ key: 'validationError', header: 'Chi tiết kiểm tra dữ liệu' }] : []),
      ]} />}
  </SectionCard>
}
