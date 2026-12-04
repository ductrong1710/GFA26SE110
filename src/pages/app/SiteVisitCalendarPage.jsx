import { useState } from 'react'
import { Calendar, ConfigProvider } from 'antd'
import viVN from 'antd/locale/vi_VN'
import { Link } from 'react-router-dom'
import Breadcrumb from '../../components/Breadcrumb'
import ApiState from '../../components/app/ApiState'
import { SectionCard } from '../../components/app/ui'
import { api } from '../../services/api'
import { useApiQuery } from '../../services/api/useApiQuery'
import { displayVietnameseTime } from '../../utils/display'

const dateKey = new Intl.DateTimeFormat('sv-SE', { timeZone: 'Asia/Ho_Chi_Minh', year: 'numeric', month: '2-digit', day: '2-digit' })
const hour = new Intl.DateTimeFormat('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh', hour: '2-digit', minute: '2-digit' })
const statuses = {
  PENDING_REVIEW: ['Chờ duyệt', 'warning'],
  PENDING_PAYMENT: ['Chờ thanh toán', 'warning'],
  PENDING_SCHEDULE: ['Chờ chốt lịch', 'warning'],
  SCHEDULED: ['Đã chốt lịch', 'info'],
  IN_PROGRESS: ['Đang công tác', 'info'],
  COMPLETED: ['Đã hoàn thành', 'success'],
  AFFECTED: ['Lịch bị ảnh hưởng', 'danger'],
}
const format = value => value ? displayVietnameseTime(value) : '—'

function VisitStatus({ status }) {
  const [label, tone] = statuses[status] ?? [status, 'neutral']
  return <span className="app-ui-status-badge" data-tone={tone}>
    <span className="app-ui-badge-dot" aria-hidden="true" />{label}
  </span>
}

export default function SiteVisitCalendarPage() {
  const today = dateKey.format(new Date())
  const [selectedDay, setSelectedDay] = useState(today)
  const [month, setMonth] = useState(today.slice(0, 7))
  const [year, monthNumber] = month.split('-').map(Number)
  const query = useApiQuery('site-visit-calendar:' + month, signal =>
    api.request(`/api/consultations/site-visit-calendar?year=${year}&month=${monthNumber}`, { signal }), true, 15000)

  const visits = (query.data ?? []).map(visit => ({
    ...visit, firstDay: dateKey.format(new Date(visit.start)), lastDay: dateKey.format(new Date(visit.end)),
  }))
  const forDay = day => visits.filter(visit => visit.firstDay <= day && visit.lastDay >= day)
  const select = day => {
    setSelectedDay(day.format('YYYY-MM-DD'))
    setMonth(day.format('YYYY-MM'))
  }

  return <div className="app-ui app-ui-page app-ui-stack">
    <Breadcrumb parents={[{ to: '/app/consultations', label: 'Tư vấn' }]} current="Lịch công tác" />
    <ApiState loading={query.loading} error={query.error} reload={query.reload} vietnamese />
    <ConfigProvider locale={viVN} theme={{ token: { colorPrimary: '#176346' } }}>
      <Calendar onSelect={select} onPanelChange={select}
        headerRender={({ value, onChange }) => <div className="app-ui-actions">
          <strong>Tháng {monthNumber}/{year}</strong>
          <button type="button" className="app-ui-button" onClick={() => onChange(value.subtract(1, 'month'))}>Tháng trước</button>
          <button type="button" className="app-ui-button" onClick={() => onChange(value.add(1, 'month'))}>Tháng sau</button>
          <button type="button" className="app-ui-button" onClick={() =>
            onChange(value.set('date', 1).set('year', Number(today.slice(0, 4))).set('month', Number(today.slice(5, 7)) - 1)
              .set('date', Number(today.slice(8))))}>Hôm nay</button>
        </div>}
        cellRender={(value, info) => info.type === 'date' && forDay(value.format('YYYY-MM-DD')).map(visit =>
          <div key={`${visit.consultationId}:${visit.revision}`}>
            <strong>{hour.format(new Date(visit.appointment))} · {visit.customerName}</strong>
            <div><VisitStatus status={visit.status} /></div>
          </div>)}
      />
    </ConfigProvider>
    <SectionCard title={`Lịch ngày ${selectedDay.split('-').reverse().join('/')}`}>
      {!query.loading && !query.error && !forDay(selectedDay).length && <p>Ngày này chưa có lịch công tác.</p>}
      {forDay(selectedDay).map(visit => <article key={`${visit.consultationId}:${visit.revision}`}>
        <h3>{visit.customerName} <VisitStatus status={visit.status} /></h3>
        <dl>
          <dt>Địa chỉ trang trại</dt><dd>{visit.address || '—'}</dd>
          <dt>Trụ sở xuất phát</dt><dd>{visit.office || '—'}</dd>
          <dt>Giờ hẹn</dt><dd>{format(visit.appointment)}</dd>
          <dt>Bắt đầu công tác</dt><dd>{format(visit.workStartAt ?? visit.start)}</dd>
          <dt>Về công ty dự kiến</dt><dd>{format(visit.expectedReturnAt)}</dd>
          <dt>Về công ty thực tế</dt><dd>{format(visit.returnedAt)}</dd>
        </dl>
        <Link className="app-ui-button" to={`/app/consultations/${visit.consultationId}`}>Xem chi tiết hồ sơ tư vấn</Link>
      </article>)}
    </SectionCard>
  </div>
}
