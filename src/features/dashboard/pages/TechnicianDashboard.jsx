import { useEffect, useState } from 'react'
import { Link } from 'react-router-dom'
import { useAuth } from '../../../app/providers/AuthContext'
import { api } from '../../../shared/api'
import { listAll } from '../../../shared/api/resources'
import AppIcon from '../../../shared/components/AppIcon'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { DataTable, EmptyState, StatusBadge } from '../../../shared/ui'
import { displayVietnameseTime } from '../../../shared/utils/display'
import { ScheduleBadge } from '../../mf01/Schedule'
import { groups, technicianWork } from '../technicianWork'
import TechnicianLandscape from '../components/TechnicianLandscape'
import '../styles/technician-dashboard.css'

const date = new Intl.DateTimeFormat('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh', dateStyle: 'full' })
const columns = [
  { key: 'title', header: 'Công việc', render: (title, row) => <Link className="tech-job" to={row.to}>
    <strong>{title}</strong>{row.context && <small>{row.context}</small>}
  </Link> },
  { key: 'at', header: 'Thời gian', render: (at, row) => <>
    {row.uav && <small>Giờ mong muốn</small>}{row.supplementPending ? 'Đang sắp xếp lịch mới' : displayVietnameseTime(at)}
    {row.due && <small className="tech-deadline">Phản hồi trước {row.due}</small>}
  </> },
  { key: 'status', header: 'Trạng thái', render: (status, row) => <div className="tech-status">
    <StatusBadge status={status} label={row.statusLabel} /><ScheduleBadge schedule={row.schedule} />
  </div> },
  { key: 'to', header: 'Chi tiết', render: (to, row) => <Link className="tech-open" to={to} aria-label={'Mở ' + row.title}>
    <AppIcon name="arrowRight" size={18} />
  </Link> },
]

function useWorkList(group, user, now) {
  const { key } = group
  const query = useApiQuery('technician:' + user.id + ':' + key, async signal => {
    if (key === 'rental-retrievals') return (await api.request('/api/rental-retrievals', { signal })).trips
    return listAll('/api/' + key, {}, signal)
  })
  return { ...group, ...query, rows: technicianWork(group, query.data ?? [], user, now) }
}

export default function TechnicianDashboard() {
  const { user } = useAuth()
  const [filter, setFilter] = useState('open')
  const [now, setNow] = useState(Date.now)
  useEffect(() => {
    const timer = setInterval(() => setNow(Date.now()), 30000)
    return () => clearInterval(timer)
  }, [])
  const lists = [useWorkList(groups[0], user, now), useWorkList(groups[1], user, now),
    useWorkList(groups[2], user, now), useWorkList(groups[3], user, now)]
  const loading = lists.some(list => list.loading)
  const errors = lists.filter(list => list.error)
  const rows = lists.flatMap(list => list.rows)
  const open = rows.filter(row => !row.closed).sort((a, b) => a.priority - b.priority || a.order - b.order)
  const options = {
    open: ['Đang mở', open],
    today: ['Hôm nay', open.filter(row => row.today)],
    invitations: ['Chờ tiếp nhận', open.filter(row => row.invitation)],
    history: ['Lịch sử', rows.filter(row => row.closed).sort((a, b) => b.order - a.order)],
  }
  const visibleRows = options[filter][1]
  const next = open[0]
  const refresh = () => {
    setNow(Date.now)
    lists.forEach(list => list.reload())
  }
  return <div className="tech-dashboard">
    <section className="tech-hero">
      <TechnicianLandscape />
      <div>
        <p className="tech-date">{date.format(now)}</p>
        <h2>Xin chào, {user.fullName || 'kỹ thuật viên'}!</h2>
        {loading ? <p role="status">Đang cập nhật công việc…</p> : next ? <>
          <p>{next.statusLabel} · {next.title}{next.context && ' · ' + next.context}</p>
          {next.due ? <p>Phản hồi trước {next.due}</p> : next.at && <p>{next.uav ? 'Giờ mong muốn' : 'Lịch hẹn'} · {displayVietnameseTime(next.at)}</p>}
          <Link to={next.to}>{next.invitation ? 'Xem phân công' : 'Xem công việc'} <AppIcon name="arrowRight" size={17} /></Link>
        </> : <p>{errors.length ? 'Chưa tải đủ danh sách công việc.' : 'Hiện chưa có việc đang mở.'}</p>}
      </div>
    </section>
    <nav className="tech-groups" aria-label="Danh sách theo loại công việc">
      {lists.map(list => <Link key={list.key} to={'/app/' + list.key}>
        <span className="tech-icon"><AppIcon name={list.icon} size={22} /></span>
        <span><strong>{list.label}</strong>
          <small>{list.loading ? 'Đang tải…' : list.error ? 'Chưa tải được' : list.rows.filter(row => !row.closed).length + ' việc đang mở'}</small>
        </span>
        <AppIcon name="arrow" size={16} />
      </Link>)}
    </nav>
    <section className="tech-work" aria-label="Công việc của tôi">
      <header><h2>Công việc của tôi</h2>
        <button className="app-ui-button" type="button" onClick={refresh} disabled={loading}><AppIcon name="refresh" size={16} /> Làm mới</button>
      </header>
      {!!errors.length && <div className="tech-error" role="alert">
        <span>Chưa tải được {errors.map(list => list.label).join(', ')}. Số liệu có thể chưa đầy đủ.</span>
        <button className="app-ui-button" type="button" onClick={() => errors.forEach(list => list.reload())}>Thử lại</button>
      </div>}
      <div className="tech-filters" role="group" aria-label="Lọc công việc">
        {Object.entries(options).map(([key, [label, items]]) => <button key={key} type="button"
          aria-pressed={filter === key} onClick={() => setFilter(key)}>
          {label}{!loading && errors.length < lists.length && <span>{items.length}</span>}
        </button>)}
      </div>
      <DataTable key={filter} vietnamese caption="Công việc của tôi" columns={columns} rows={visibleRows}
        rowKey="to" clientPageSize={visibleRows.length > 6 ? 6 : 0} loading={loading && !visibleRows.length}
        emptyState={<EmptyState icon={<AppIcon name="clipboardList" size={26} />}
          title={errors.length ? 'Chưa có kết quả từ các danh sách đã tải' : {
            open: 'Chưa có công việc đang mở', today: 'Không có lịch hẹn hôm nay',
            invitations: 'Không có phân công chờ tiếp nhận', history: 'Chưa có lịch sử công việc',
          }[filter]}
          description={!errors.length && filter === 'open' ? 'Công việc mới sẽ xuất hiện tại đây khi bạn được phân công.' : undefined} />} />
      {filter === 'today' && <p>Chỉ tính lịch hẹn đang mở theo giờ Việt Nam. Giờ mong muốn của dịch vụ UAV chưa phải lịch bay.</p>}
      {lists[2].data?.length === 100 && <p>Chỉ hiển thị 100 chuyến thu hồi gần nhất theo dữ liệu hệ thống.</p>}
    </section>
  </div>
}
