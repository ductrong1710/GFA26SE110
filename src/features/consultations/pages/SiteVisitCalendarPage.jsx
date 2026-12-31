import DetailAction from '../../../shared/ui/DetailAction'
import PaymentStatus from '../../payments/components/PaymentStatus'
import { useState } from 'react'
import { Calendar, ConfigProvider } from 'antd'
import Breadcrumb from '../../../shared/components/Breadcrumb'
import ApiState from '../../../shared/components/ApiState'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import '../styles/site-visit-calendar.css'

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
const displayDay = day => day.split('-').reverse().join('/')

function VisitTime({ label, value }) {
  const time = value ? new Date(value) : null
  return <div>
    <dt>{label}</dt>
    <dd><strong>{time ? hour.format(time) : '—'}</strong>
      {time && <span>{displayDay(dateKey.format(time))}</span>}
    </dd>
  </div>
}

function VisitStatus({ status }) {
  if (status === 'PENDING_PAYMENT') return <PaymentStatus status={status} label={statuses[status][0]} />
  const [label, tone] = statuses[status] ?? ['Không xác định', 'neutral']
  return <span className="app-ui-status-badge" data-tone={tone}>
    <span className="app-ui-badge-dot" aria-hidden="true" />{label}
  </span>
}

export default function SiteVisitCalendarPage() {
  const today = dateKey.format(new Date())
  const [selectedDay, setSelectedDay] = useState(today)
  const [openedDay, setOpenedDay] = useState(null)
  const [month, setMonth] = useState(today.slice(0, 7))
  const [year, monthNumber] = month.split('-').map(Number)
  const query = useApiQuery('site-visit-calendar:' + month, signal =>
    api.request(`/api/consultations/site-visit-calendar?year=${year}&month=${monthNumber}`, { signal }), true, 15000)

  const byDay = new Map()
  for (const visit of query.data ?? []) {
    const key = dateKey.format(new Date(visit.appointment ?? visit.start))
    if (!byDay.has(key)) byDay.set(key, [])
    byDay.get(key).push(visit)
  }
  const select = day => {
    setSelectedDay(day.format('YYYY-MM-DD'))
    setMonth(day.format('YYYY-MM'))
  }

  return <div className="app-ui app-ui-page app-ui-stack">
    <Breadcrumb parents={[{ to: '/app/consultations', label: 'Tư vấn' }]} current="Lịch công tác" />
    <ApiState loading={query.loading} error={query.error} reload={query.reload} vietnamese />
    <section className="site-visit-calendar" aria-label="Lịch công tác">
    <ConfigProvider theme={{ token: { colorPrimary: '#176346' } }}>
      <Calendar onSelect={(day, { source }) => {
        select(day)
        if (source === 'date') {
          const key = day.format('YYYY-MM-DD')
          const visitsOnDay = byDay.get(key)
          if (visitsOnDay?.length) setOpenedDay({ key, visits: visitsOnDay })
        }
      }} onPanelChange={select}
        headerRender={({ value, onChange }) => <header className="site-visit-calendar__header">
          <h1>Lịch công tác</h1>
          <div className="site-visit-calendar__navigation">
          <button type="button" aria-label="Tháng trước" title="Tháng trước" onClick={() => onChange(value.subtract(1, 'month'))}>‹</button>
          <button type="button" className="site-visit-calendar__month" aria-label={`Tháng ${monthNumber}, ${year}. Về hôm nay`} title="Về hôm nay" onClick={() =>
            onChange(value.set('date', 1).set('year', Number(today.slice(0, 4))).set('month', Number(today.slice(5, 7)) - 1)
              .set('date', Number(today.slice(8))))}>Tháng {monthNumber}, {year}</button>
          <button type="button" aria-label="Tháng sau" title="Tháng sau" onClick={() => onChange(value.add(1, 'month'))}>›</button>
          </div>
        </header>}
        fullCellRender={(value, info) => {
          if (info.type !== 'date') return info.originNode
          const key = value.format('YYYY-MM-DD')
          const visits = byDay.get(key)
          const affected = visits?.some(visit => visit.status === 'AFFECTED')
          const label = affected ? 'Bị ảnh hưởng' : 'Khảo sát'
          return <button type="button" className="site-visit-calendar__day" data-outside={value.format('YYYY-MM') !== month}
            aria-label={visits ? value.date() + ' ' + label : undefined}
            data-selected={key === selectedDay} data-affected={affected}>
            <span>{value.date()}</span>
            {visits && <span className="site-visit-calendar__visit"><span>{label}</span></span>}
          </button>
        }}
      />
    </ConfigProvider>
    <div className="site-visit-calendar__legend" aria-hidden="true">
      <span>● Khảo sát</span><span>! Bị ảnh hưởng</span>
    </div>
    </section>
    {openedDay && <ManagementDialog className="site-visit-dialog" title="Chi tiết lịch công tác"
      description={`Ngày ${displayDay(openedDay.key)}`} onClose={() => setOpenedDay(null)}>
      <div className="site-visit-dialog__body">
        {openedDay.visits.map(visit => <article key={`${visit.consultationId}:${visit.revision}`}>
          <div className="site-visit-dialog__heading">
            <div><h3>{visit.customerName}</h3><p>Khảo sát tại vườn</p></div>
            <VisitStatus status={visit.status} />
          </div>
          <dl className="site-visit-dialog__times">
            <VisitTime label="Giờ hẹn khảo sát" value={visit.appointment} />
            <VisitTime label="Bắt đầu công tác" value={visit.workStartAt ?? visit.start} />
            <VisitTime label="Về công ty dự kiến" value={visit.expectedReturnAt} />
            {visit.returnedAt && <VisitTime label="Về công ty thực tế" value={visit.returnedAt} />}
          </dl>
          <dl className="site-visit-dialog__locations">
            <div><dt>Trụ sở xuất phát</dt><dd>{visit.office || '—'}</dd></div>
            <div><dt>Địa chỉ nông trại</dt><dd>{visit.address || '—'}</dd></div>
          </dl>
          <footer>
            <DetailAction aria-label="Chi tiết hồ sơ tư vấn" to={`/app/consultations/${visit.consultationId}`} />
          </footer>
        </article>)}
      </div>
    </ManagementDialog>}
  </div>
}
