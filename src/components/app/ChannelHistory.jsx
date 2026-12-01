import { useState } from 'react'
import { useAuth } from '../../context/AuthContext'
import { useReadingQuery } from '../../services/api/useReadingQuery'
import { listAll } from '../../services/api/resources'
import { SectionCard, DataTable, EmptyState } from './ui'
import ApiState from './ApiState'
import { displayTime } from '../../utils/display'

export default function ChannelHistory({ channels }) {
  const { user, activeRole } = useAuth()
  const [channel, setChannel] = useState('')
  const [fixedRange, setFixedRange] = useState(null)
  const id = channels.some(c => c.id === Number(channel)) ? channel : channels[0]?.id
  const query = useReadingQuery(`channel-history:${user.id}:${activeRole}:${id}`, fixedRange,
    (bounds, signal) => listAll(`/api/sensor-channels/${id}/history`, bounds, signal), Boolean(id))
  const range = query.range
  return <SectionCard title="Lịch sử đo của kênh"><label>Kênh đo<select value={id ?? ''} onChange={e => setChannel(e.target.value)}>{channels.map(c => <option key={c.id} value={c.id}>{c.channelCode}</option>)}</select></label><label>Từ<input type="datetime-local" step="1" value={range.from} onChange={e => setFixedRange({ ...range, from: e.target.value })} /></label><label>Đến<input type="datetime-local" step="1" value={range.to} onChange={e => setFixedRange({ ...range, to: e.target.value })} /></label>{fixedRange && <button className="app-ui-button" onClick={() => setFixedRange(null)}>Xem 12 giờ gần nhất</button>}<ApiState {...query} />{!query.error && <DataTable caption="Lịch sử kênh đo" loading={query.loading} emptyState={<EmptyState title="Không có dữ liệu cảm biến theo bộ lọc đã chọn." />} rows={query.data ?? []} columns={[{ key: 'value', header: "Giá trị" }, { key: 'unit', header: "Đơn vị" }, { key: 'measuredAt', header: "Thời điểm đo", render: displayTime }, { key: 'receivedAt', header: "Thời điểm nhận", render: displayTime }, { key: 'isValid', header: "Hợp lệ", render: v => v ? "Có" : "Không" }, { key: 'validationError', header: "Chi tiết kiểm tra" }]} />}</SectionCard>
}
