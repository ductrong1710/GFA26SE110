import { displayStatus } from '../../utils/vietnamese.js'
import { displayTime } from '../../utils/display'

export default function ServiceAssignmentHistory({ assignments = [] }) {
  return <section aria-label="Lịch sử phân công"><h3>Lịch sử phân công</h3>
    {assignments.length ? <ol>{assignments.map(a => <li key={a.id}>
      <strong>Phân công {a.sequence}: Kỹ thuật viên #{a.technicianId} · {displayStatus(a.decision)}</strong>{a.isCurrent ? ' (current)' : ''}
      <p>Đã phân công: {displayTime(a.assignedAt)} · Đã phản hồi: {displayTime(a.decidedAt)}</p>
      <p>Ngày giờ đi: {displayTime(a.departureAt)} · Đến: {displayTime(a.scheduledAt)} · Hoàn tất: {displayTime(a.scheduledEndAt)} · Về: {displayTime(a.returnAt)}</p>
      <p>{a.note}</p>
    </li>)}</ol> : <p>Chưa có lần phân công nào.</p>}
  </section>
}
