import { workflowText } from '../../utils/workflowText.js'
import { displayStatus } from '../../utils/vietnamese.js'
import { useState } from 'react'
import ApiState from './ApiState'
import { displayTime } from '../../utils/display'

export default function NotificationsPanel({ notifications }) {
  const { latest, hasUnread, markRead, pending, mutationError, loading, error, reload } = notifications
  const [page, setPage] = useState(0)
  const items = notifications.items ?? latest
  const lastPage = Math.max(0, Math.ceil(items.length / 5) - 1)
  const currentPage = Math.min(page, lastPage)
  const visible = items.slice(currentPage * 5, currentPage * 5 + 5)
  return <>
    <div className="app-notification-heading">
      <h2>Thông báo</h2>
      <button type="button" className="app-ui-button" disabled={loading || !hasUnread || pending !== null}
        onClick={() => markRead()}>{pending === 'all' ? "Đang đọc…" : "Đánh dấu đã đọc tất cả"}</button>
    </div>
    <ApiState loading={loading} error={error} reload={reload} />
    {mutationError && <p role="alert">{mutationError}</p>}
    {!loading && !error && !latest.length && <p>Chưa có thông báo.</p>}
    <ul>{visible.map(n => <li key={n.id} className={n.status !== 'READ' ? 'is-unread' : undefined}>
      <strong>{workflowText(n.subject) ?? displayStatus(n.channel)}</strong><p>{workflowText(n.message)}</p>
      <small>{displayTime(n.createdAt)} · {displayStatus(n.status)}</small>
      {n.status !== 'READ' && <button type="button" className="app-ui-button" disabled={pending !== null}
        onClick={() => markRead(n.id)}>{pending === n.id ? "Đang cập nhật…" : "Đánh dấu đã đọc"}</button>}
    </li>)}</ul>
    {lastPage > 0 && <div className="app-notification-heading">
      <button type="button" className="app-ui-button" disabled={currentPage === 0}
        onClick={() => setPage(currentPage - 1)}>Thông báo mới hơn</button>
      <span>{currentPage + 1} / {lastPage + 1}</span>
      <button type="button" className="app-ui-button" disabled={currentPage === lastPage}
        onClick={() => setPage(currentPage + 1)}>Thông báo cũ hơn</button>
    </div>}
  </>
}
