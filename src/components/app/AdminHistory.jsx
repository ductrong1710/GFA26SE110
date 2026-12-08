import { displayStatus } from '../../utils/vietnamese.js'
import { SectionCard } from './ui'

const groups = [
  { title: 'Lịch sử cảnh báo', prefixes: ['ALERT_'], empty: 'Chưa có cảnh báo trong khoảng thời gian này.' },
  { title: 'Tiến độ công việc', prefixes: ['INSTALLATION_', 'MAINTENANCE_', 'REPAIR_'], empty: 'Chưa có hoạt động công việc trong khoảng thời gian này.' },
  { title: 'Kết quả nhiệm vụ', prefixes: ['MISSION_'], empty: 'Chưa có kết quả nhiệm vụ trong khoảng thời gian này.' },
]

export default function AdminHistory({ history }) {
  if (!history) return <p>Chưa có dữ liệu lịch sử.</p>
  return groups.map(({ title, prefixes, empty }) => {
    const rows = history.filter(row => prefixes.some(prefix => row.category.startsWith(prefix)))
    const max = Math.max(1, ...rows.map(row => row.count))
    return <SectionCard key={title} title={title} description="Sự kiện trong 30 ngày gần nhất (tính theo UTC)">
      {rows.length ? <ul className="admin-history">{rows.map(({ date, category, count }) => {
        const label = displayStatus(category.replace(/^(ALERT_|MISSION_|SERVICE_|INSTALLATION_)/, ''))
        return <li key={date + category}><time dateTime={date}>{date}</time> {label}
          <meter aria-label={date + ' · ' + label} value={count} max={max} /> <strong>{count}</strong>
        </li>
      })}</ul> : <p>{empty}</p>}
    </SectionCard>
  })
}
