import { useState } from 'react'
import { CartesianGrid, Line, LineChart, ResponsiveContainer, Tooltip, XAxis, YAxis } from 'recharts'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import { channelKey, historyPoints, historyWindow, vietnamDate } from '../utils/installationReadings'
import { measurementLabels } from '../api/installationHardware'

const stamp = (at, short = false) => new Date(at).toLocaleString('vi-VN', {
  timeZone: 'Asia/Ho_Chi_Minh', hour: '2-digit', minute: '2-digit',
  ...(!short && { day: '2-digit', month: '2-digit', year: 'numeric' }),
})
const number = value => value.toLocaleString('vi-VN', { maximumFractionDigits: 3 })

export default function InstallationSensorHistory({ device, readings, zone, gateway, pin, basis, onClose }) {
  const [key, setKey] = useState('')
  const reading = readings.find(row => channelKey(row) === key) ?? readings[0]
  const all = historyPoints(device, reading, basis)
  const [initialFilter] = useState(() => {
    const day = vietnamDate(all.at(-1)?.at ?? Date.now())
    return { mode: 'day', day, month: day.slice(0, 7), start: '00:00', end: '23:59', from: day + 'T00:00', to: day + 'T23:59' }
  })
  const [filter, setFilter] = useState(initialFilter)
  const [applied, setApplied] = useState(initialFilter)
  function resetFilters() {
    setKey('')
    setFilter(initialFilter)
    setApplied(initialFilter)
  }
  const [start, end] = historyWindow(applied)
  const [a, b] = historyWindow(filter)
  const data = all.filter(row => row.at >= start && row.at < end)
  const values = data.map(row => row.value)
  const name = row => measurementLabels[row.measurementCode] || row.name || row.measurementCode
  const color = reading?.measurementCode?.includes('temperature') ? '#b45810' : '#136ca6'
  function field(label, id, type) {
    return <label>{label}<input required type={type} value={filter[id]}
      onChange={e => setFilter({ ...filter, [id]: e.target.value })} /></label>
  }
  return <ManagementDialog title="Lịch sử đo" className="reading-dialog" onClose={onClose}
    description={[device.name, device.serial, zone.name, gateway?.serial, pin].filter(Boolean).join(' · ')}>
    <form className="management-form" onSubmit={e => { e.preventDefault(); if (a < b) setApplied(filter) }}>
      {reading && <label>Đại lượng đo<select value={channelKey(reading)} onChange={e => setKey(e.target.value)}>
        {readings.map(row => <option key={channelKey(row)} value={channelKey(row)}>{name(row)}
          {readings.filter(r => r.measurementCode === row.measurementCode).length > 1 && ' · ' + row.channelCode}
        </option>)}
      </select></label>}
      <div className="reading-controls">{[['day', 'Theo ngày'], ['month', 'Theo tháng'], ['range', 'Khoảng thời gian']].map(([id, label]) =>
        <button type="button" key={id} className="app-ui-button" aria-pressed={filter.mode === id}
          onClick={() => setFilter({ ...filter, mode: id })}>{label}</button>)}</div>
      <div className="reading-controls">
        {filter.mode === 'day' ? <>{field('Ngày', 'day', 'date')}{field('Từ giờ', 'start', 'time')}{field('Đến giờ', 'end', 'time')}</>
          : filter.mode === 'month' ? field('Tháng', 'month', 'month')
          : <>{field('Từ', 'from', 'datetime-local')}{field('Đến', 'to', 'datetime-local')}</>}
        <button className="app-ui-button app-ui-button--primary" disabled={!(a < b)}>Áp dụng</button>
        <button type="button" className="app-ui-button" onClick={resetFilters}>Tắt bộ lọc</button>
      </div>
      {!(a < b) && <p role="alert">Chọn khoảng thời gian hợp lệ.</p>}
      <small>Giờ Việt Nam · Chỉ hiển thị các điểm đo có trong dữ liệu đã tải.
        {reading?.simulated ? ' Dữ liệu giả lập.' : reading?.source ? ' Kết quả kiểm thử.' : ''}</small>
      {!data.length ? <div className="reading-empty" role="status">Chưa có lịch sử đo trong khoảng đã áp dụng.</div> : <>
        <strong style={{ color }}>{name(reading)} {reading.unit && '(' + reading.unit + ')'}</strong>
        <div className="reading-stats">{[['Thấp nhất', Math.min(...values)], ['Trung bình', values.reduce((x, y) => x + y, 0) / values.length],
          ['Cao nhất', Math.max(...values)]].map(([label, value]) => <div key={label}>{label}<strong style={{ color }}>{number(value)}</strong></div>)}</div>
        {data.length === 1 && <p>1 điểm đo · {stamp(data[0].at)} · {number(data[0].value)} {reading.unit}</p>}
        <div className="reading-chart">
          <ResponsiveContainer width="100%" height={220} minWidth={0}>
            <LineChart data={data} margin={{ top: 16, right: 24, bottom: 4 }}>
              <CartesianGrid vertical={false} strokeDasharray="4 4" />
              <XAxis dataKey="at" type="number" domain={['dataMin', 'dataMax']} ticks={data.length === 1 ? [data[0].at] : undefined}
                tickFormatter={at => stamp(at, applied.mode === 'day')} minTickGap={24} />
              <YAxis domain={['auto', 'auto']} unit={reading.unit} width={72} />
              <Tooltip labelFormatter={at => stamp(at)} formatter={value => [number(value) + ' ' + (reading.unit ?? ''), name(reading)]} />
              <Line type="linear" dataKey="value" stroke={color} strokeWidth={2} dot={{ r: 4 }} isAnimationActive={false} />
            </LineChart>
          </ResponsiveContainer>
        </div>
      </>}
    </form>
  </ManagementDialog>
}
