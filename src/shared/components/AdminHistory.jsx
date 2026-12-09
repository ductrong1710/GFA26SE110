import { SectionCard } from '../ui'
import { getStatusLabel } from '../ui/uiState'
import { operationHistoryLabels } from '../constants/operationLabels'

const groups = [
  { title: 'Lịch sử cảnh báo', prefixes: { ALERT_: 'Cảnh báo' }, empty: 'Không ghi nhận cảnh báo trong khoảng thời gian này.' },
  { title: 'Tiến độ công việc', prefixes: { INSTALLATION_: 'Lắp đặt', MAINTENANCE_: 'Bảo trì', REPAIR_: 'Sửa chữa' }, empty: 'Không ghi nhận hoạt động công việc trong khoảng thời gian này.' },
  { title: 'Kết quả nhiệm vụ bay', prefixes: { MISSION_: 'Nhiệm vụ bay' }, empty: 'Không ghi nhận kết quả nhiệm vụ bay trong khoảng thời gian này.' },
]

export default function AdminHistory({ history }) {
  if (!history) return <p>Chưa có dữ liệu lịch sử.</p>
  return groups.map(({ title, prefixes, empty }) => {
    const keys = Object.keys(prefixes)
    const rows = history.filter(row => keys.some(prefix => row.category.startsWith(prefix)))
    const max = Math.max(1, ...rows.map(row => row.count))
    return <SectionCard key={title} title={title} description="Sự kiện ghi nhận trong 30 ngày gần đây (theo giờ UTC)">
      {rows.length ? <ul className="admin-history">{rows.map(({ date, category, count }) => {
        const prefix = keys.find(key => category.startsWith(key))
        const action = category.slice(prefix.length)
        const label = prefixes[prefix] + ' · ' + (operationHistoryLabels[action] ?? getStatusLabel(action))
        return <li key={date + category}><time dateTime={date}>{date}</time> {label}
          <meter aria-label={date + ' · ' + label} value={count} max={max} /> <strong>{count}</strong>
        </li>
      })}</ul> : <p>{empty}</p>}
    </SectionCard>
  })
}
