import Icon from '../../../shared/components/Icon'
import '../styles/job-checklist.css'

export default function JobChecklist({ title, rows, actions, selected, onSelect }) {
  const done = rows.filter(row => row.done).length
  return <section className="job-checklist" aria-label={title}>
    <header><h2>{title}</h2><span>{done}/{rows.length} hoàn thành</span>{actions}</header>
    <ul>{rows.map(({ id, name, done, active, text, reason }) => {
      const content = <>
        <span className="job-check-icon">{done ? <Icon name="check" size={13} /> : active ? <Icon name="clock3" size={17} /> : null}</span>
        <span className="job-check-label">{name}{reason && <small>{reason}</small>}</span>
        <span className="job-check-status">{text || (done ? 'Hoàn thành' : active ? 'Đang thực hiện' : 'Chưa thực hiện')}</span>
      </>
      return <li key={name} data-state={done ? 'done' : active ? 'active' : 'next'}>
        {onSelect ? <button type="button" aria-pressed={selected === id} onClick={() => onSelect(id)}>
          {content}<span aria-hidden="true">›</span>
        </button> : content}
      </li>
    })}</ul>
  </section>
}

export function PreparationChecklist({ view, selected, onSelect }) {
  const state = view.report?.status
  const received = Boolean(view.receivedAt) || state === 'Approved'
  const allocated = received || ['Allocated', 'PickupBlocked'].includes(state)
  const pending = state === 'AllocationPending'
  const returned = ['AllocationRejected', 'Discarded'].includes(state)
  return <JobChecklist title="Chuẩn bị và nhận thiết bị" selected={selected} onSelect={onSelect} rows={[
    { id: 'request', name: 'Gửi yêu cầu cấp phát', done: allocated || pending, active: !allocated && !pending,
      text: returned ? 'Cần gửi lại' : !allocated && !pending && !view.canRequestQuantities ? 'Chưa thể gửi' : undefined,
      reason: !allocated && !pending && !view.canRequestQuantities && view.quantityRequestBlockedReason },
    { id: 'review', name: 'Admin duyệt cấp phát', done: allocated, active: pending, text: pending ? 'Chờ Admin duyệt' : undefined },
    { id: 'pickup', name: 'Nhận và xác nhận thiết bị tại kho', done: received, active: allocated && !received,
      text: received ? 'Đã xuất kho' : state === 'PickupBlocked' ? 'Chờ đối soát' : state === 'Allocated' && !view.canReceiveEquipment ? 'Chờ nhận' : undefined,
      reason: allocated && !received && !view.canReceiveEquipment && view.equipmentPickupBlockedReason },
  ]} />
}
