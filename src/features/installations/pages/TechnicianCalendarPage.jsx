import { useState } from 'react'
import { Calendar, ConfigProvider } from 'antd'
import dayjs from 'dayjs'
import { Link } from 'react-router-dom'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { displayVietnameseTime } from '../../../shared/utils/display'
import Breadcrumb from '../../../shared/components/Breadcrumb'
import ApiState from '../../../shared/components/ApiState'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import { calendarRows, rowsForDay, dayKey } from '../utils/technicianCalendar'
import { supplementLabels } from '../utils/supplementStatus'
import '../../consultations/styles/site-visit-calendar.css'
import '../styles/technician-calendar.css'

const typeName = row => row.type === 'INSTALLATION' ? 'Lắp đặt' : row.type === 'RETRIEVAL' ? 'Thu hồi' : 'Dịch vụ'
const statusName = row => supplementLabels[row.status] ?? ({
  COMPLETED: 'Đã về trụ sở', IN_PROGRESS: 'Đang công tác', OVERDUE_RETURN: 'Quá giờ về dự kiến',
  PENDING_ACCEPTANCE: 'Chờ tiếp nhận', ACCEPTED: 'Chờ chuẩn bị', READY_TO_TRAVEL: 'Sẵn sàng di chuyển',
  TRAVELING: 'Đang di chuyển', AT_FARM: 'Đã đến nông trại', RETURNING_TO_HQ: 'Đang về trụ sở',
})[row.status] ?? 'Đã có lịch'
const affected = row => row.status === 'OVERDUE_RETURN' || row.overdueReturn === true
const route = row => '/app/' + (row.type === 'INSTALLATION' ? 'installation-jobs' : row.type === 'RETRIEVAL' ? 'rental-retrievals' : 'service-jobs') + '/' + row.id

export default function TechnicianCalendarPage() {
  const [today] = useState(() => dayKey.format(new Date()))
  const [selected, setSelected] = useState(today)
  const [opened, setOpened] = useState(null)
  const value = dayjs(selected)
  const month = value.format('YYYY-MM')
  const from = value.startOf('month').subtract(7, 'day').format('YYYY-MM-DD') + 'T00:00:00+07:00'
  const to = value.endOf('month').add(8, 'day').format('YYYY-MM-DD') + 'T00:00:00+07:00'
  const query = useApiQuery('technician-calendar:' + month, signal =>
    api.request('/api/operations/calendar', { query: { from, to }, signal }), true, 30000)
  const rows = calendarRows(query.data)
  return <div className="app-ui app-ui-page app-ui-stack">
    <Breadcrumb parents={[{ to: '/app/installation-jobs', label: 'Công việc lắp đặt' }]} current="Lịch công tác" />
    <ApiState loading={query.loading} error={query.error} reload={query.reload} vietnamese />
    <section className="site-visit-calendar technician-calendar" aria-label="Lịch công tác">
      <ConfigProvider theme={{ token: { colorPrimary: '#176346' } }}>
        <Calendar value={value} onSelect={(day, { source }) => {
          const key = day.format('YYYY-MM-DD')
          setSelected(key)
          if (source === 'date') setOpened(key)
        }} onPanelChange={day => setSelected(day.format('YYYY-MM-DD'))}
          headerRender={({ value: day, onChange }) => <header className="site-visit-calendar__header">
            <h1>Lịch công tác</h1>
            <div className="site-visit-calendar__navigation">
              <button type="button" aria-label="Tháng trước" onClick={() => onChange(day.subtract(1, 'month'))}>‹</button>
              <button type="button" className="site-visit-calendar__month" aria-label="Về hôm nay" onClick={() => onChange(dayjs(today))}>Tháng {day.month() + 1}, {day.year()}</button>
              <button type="button" aria-label="Tháng sau" onClick={() => onChange(day.add(1, 'month'))}>›</button>
            </div>
          </header>}
          fullCellRender={(day, info) => {
            if (info.type !== 'date') return info.originNode
            const key = day.format('YYYY-MM-DD')
            const events = rowsForDay(rows, key)
            return <button type="button" className="site-visit-calendar__day" data-outside={key.slice(0, 7) !== month}
              data-selected={key === selected} data-affected={events.some(affected)}
              aria-label={key + (events.length ? ' · ' + events.length + ' công tác' : ' · Không có lịch')}>
              <span>{day.date()}</span>
              {events.map(row => <span key={row.key} className="technician-event" data-pending={Boolean(supplementLabels[row.status])} data-overdue={affected(row)}>
                {typeName(row)}{row.number > 1 ? ' ' + row.number : ''}{supplementLabels[row.status] ? ' · Dự kiến' : ''}
              </span>)}
            </button>
          }} />
      </ConfigProvider>
      <div className="site-visit-calendar__legend"><span>● Lịch công tác</span><span>◇ Lịch bổ sung dự kiến</span><span>! Chuyến chưa về đúng hạn</span></div>
    </section>
    {opened && <ManagementDialog title="Chi tiết lịch công tác" description={opened.split('-').reverse().join('/')} onClose={() => setOpened(null)}>
      {rowsForDay(rows, opened).length === 0 && <p>Không có lịch được ghi nhận. Hệ thống vẫn kiểm tra điều kiện trước khi chốt lịch mới.</p>}
      <div className="site-visit-dialog__body">
        {rowsForDay(rows, opened).map(row => <article key={row.key}>
          <div className="site-visit-dialog__heading"><div><h3>{row.farmName}</h3><p>{typeName(row)}{row.number > 0 ? ' lần ' + row.number : ''}</p></div><strong>{statusName(row)}</strong></div>
          <dl className="site-visit-dialog__times">
            <div><dt>Bắt đầu công tác</dt><dd>{displayVietnameseTime(row.start)}</dd></div>
            <div><dt>Giờ hẹn</dt><dd>{displayVietnameseTime(row.scheduledAt)}</dd></div>
            <div><dt>{row.returnedAt ? 'Về trụ sở thực tế' : affected(row) ? 'Chưa về trụ sở' : 'Về dự kiến'}</dt><dd>{affected(row) ? 'Chưa xác nhận' : displayVietnameseTime(row.end)}</dd></div>
          </dl>
          {row.office && <p>Trụ sở xuất phát: {row.office}</p>}
          <footer><Link className="app-ui-button" to={route(row)}>Xem công việc</Link></footer>
        </article>)}
      </div>
    </ManagementDialog>}
  </div>
}
