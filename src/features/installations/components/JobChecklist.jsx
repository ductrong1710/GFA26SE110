import Icon from '../../../shared/components/Icon'
import '../styles/job-checklist.css'

export default function JobChecklist({ title, rows, actions }) {
  const done = rows.filter(row => row.done).length
  return <section className="job-checklist" aria-label={title}>
    <header><h2>{title}</h2><span>{done}/{rows.length} hoàn thành</span>{actions}</header>
    <ul>{rows.map(({ name, done, active, text, reason }) =>
      <li key={name} data-state={done ? 'done' : active ? 'active' : 'next'}>
        <span className="job-check-icon">{done ? <Icon name="check" size={13} /> : active ? <Icon name="clock3" size={17} /> : null}</span>
        <div>{name}{reason && <small>{reason}</small>}</div>
        <span>{text || (done ? 'Hoàn thành' : active ? 'Đang thực hiện' : 'Chưa thực hiện')}</span>
      </li>)}</ul>
  </section>
}

export function PreparationChecklist({ view }) {
  const state = view.report?.status
  const received = Boolean(view.receivedAt) || state === 'Approved'
  const allocated = received || ['Allocated', 'PickupBlocked'].includes(state)
  const pending = state === 'AllocationPending'
  const returned = ['AllocationRejected', 'Discarded'].includes(state)
  return <JobChecklist title="Chuẩn bị và nhận thiết bị" rows={[
    { name: 'Gửi yêu cầu cấp phát', done: allocated || pending, active: !allocated && !pending,
      text: returned ? 'Cần gửi lại' : !allocated && !pending && !view.canRequestQuantities ? 'Chưa thể gửi' : undefined,
      reason: !allocated && !pending && !view.canRequestQuantities && view.quantityRequestBlockedReason },
    { name: 'Admin duyệt cấp phát', done: allocated, active: pending, text: pending ? 'Chờ Admin duyệt' : undefined },
    { name: 'Nhận và xác nhận thiết bị tại kho', done: received, active: allocated && !received,
      text: received ? 'Đã xuất kho' : state === 'PickupBlocked' ? 'Chờ đối soát' : state === 'Allocated' && !view.canReceiveEquipment ? 'Chờ nhận' : undefined,
      reason: allocated && !received && !view.canReceiveEquipment && view.equipmentPickupBlockedReason },
  ]} />
}
