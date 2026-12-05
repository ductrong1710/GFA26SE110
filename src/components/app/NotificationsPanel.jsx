import { useState } from 'react'
import { Link } from 'react-router-dom'
import ApiState from './ApiState'
import { displayTime } from '../../utils/display'

function consultationLink(notification) {
  if (['Yêu cầu tạo link thanh toán', 'Nhắc khách hàng thanh toán đặt cọc'].includes(notification.subject))
    return notification.message?.match(/^Yêu cầu tư vấn #([1-9][0-9]*)\b/)?.[1]
  if (['Yêu cầu tư vấn cần phân công lại', 'Kỹ sư đã tiếp nhận yêu cầu tư vấn', 'Sắp hết hạn đặt cọc thuê thiết bị', 'Đặt cọc hết hạn, đã giải phóng kho', 'Khách hàng đã đặt cọc thuê thiết bị', 'Đã nhận thanh toán tư vấn tại vườn', 'Cần đối soát đặt cọc đến muộn', 'Đã tạo link đặt cọc thuê thiết bị', 'Chưa tạo được link đặt cọc thuê thiết bị'].includes(notification.subject))
    return notification.message?.match(/^Yêu cầu tư vấn #([1-9][0-9]*)\b/)?.[1]
  if (notification.subject === 'Yêu cầu tư vấn được phân công')
    return notification.message?.match(/^Bạn được phân công xử lý yêu cầu tư vấn #([1-9][0-9]*)\b/)?.[1]
  if (notification.subject === 'Yêu cầu tư vấn lại được phân công')
    return notification.message?.match(/^Bạn được phân công tư vấn lại hồ sơ tư vấn #([1-9][0-9]*)\b/)?.[1]
}

export default function NotificationsPanel({ notifications, canViewInstallations = false, canViewAcceptance = false }) {
  const { latest, hasUnread, markRead, pending, mutationError, loading, error, reload } = notifications
  const [page, setPage] = useState(0)
  const items = notifications.items ?? latest
  const lastPage = Math.max(0, Math.ceil(items.length / 5) - 1)
  const currentPage = Math.min(page, lastPage)
  const visible = items.slice(currentPage * 5, currentPage * 5 + 5)
  return <>
    <div className="app-notification-heading">
      <h2>Notifications</h2>
      <button type="button" className="app-ui-button" disabled={loading || !hasUnread || pending !== null}
        onClick={() => markRead()}>{pending === 'all' ? 'Reading…' : 'Read all'}</button>
    </div>
    <ApiState loading={loading} error={error} reload={reload} />
    {mutationError && <p role="alert">{mutationError}</p>}
    {!loading && !error && !latest.length && <p>No notifications yet.</p>}
    <ul>{visible.map(n => {
      const consultationId = consultationLink(n)
      const contractId = ['Bổ sung thông tin bên thuê', 'Cần chỉnh sửa thông tin bên thuê', 'Hợp đồng đã sẵn sàng để ký',
        'Hợp đồng đang được cập nhật'].includes(n.subject)
        ? n.message?.match(/^Mở hồ sơ HĐ-([1-9][0-9]*)\b/)?.[1] : null
      const conversionId = ['Có báo giá dự kiến chuyển đổi cây trồng', 'Khách hàng đã từ chối báo giá chuyển đổi',
        'Yêu cầu chuyển đổi cây trồng đã đóng'].includes(n.subject)
        ? n.message?.match(/^Mở yêu cầu chuyển đổi #([1-9][0-9]*)\b/)?.[1] : null
      const stockRequestId = n.subject === 'Yêu cầu xuất kho chờ duyệt'
        ? n.message?.match(/^Yêu cầu xuất kho #([1-9][0-9]*)\b/)?.[1] : null
      const stockJobId = ['Đã duyệt xuất kho', 'Cần chỉnh sửa báo cáo xuất kho'].includes(n.subject)
        ? n.message?.match(/^Nhiệm vụ lắp đặt #([1-9][0-9]*)\b/)?.[1] : null
      const acceptanceJobId = canViewAcceptance && ['Mời nghiệm thu lắp đặt', 'Khách hàng phản ánh nghiệm thu',
        'Khách hàng đã nghiệm thu lắp đặt', 'Cần xử lý phản ánh nghiệm thu'].includes(n.subject)
        ? n.message?.match(/^Nhiệm vụ lắp đặt #([1-9][0-9]*)\b/)?.[1] : null
      const installationRequestId = ['Installation request approved', 'Installation correction required', 'Đã cập nhật lịch lắp đặt',
        'Kỹ thuật viên từ chối nhiệm vụ lắp đặt', 'Nhiệm vụ lắp đặt quá hạn tiếp nhận'].includes(n.subject)
        ? n.message?.match(/^(?:Installation request|Yêu cầu lắp đặt) #([1-9][0-9]*)\b/)?.[1] : null
      const rental = ['Khách hàng đã đặt cọc thuê thiết bị', 'Đã tạo link đặt cọc thuê thiết bị', 'Cần đối soát đặt cọc đến muộn'].includes(n.subject)
        ? n.message?.match(/Phương án #(\d+), giao dịch #(\d+)\.$/) : null
      const visit = n.subject === 'Đã nhận thanh toán tư vấn tại vườn'
        ? n.message?.match(/Giao dịch #(\d+)\.$/) : null
      const paymentLink = consultationId && (rental
        ? `/app/payments/rental-deposits/${consultationId}/${rental[1]}?orderCode=${rental[2]}`
        : visit ? `/app/payments/site-visits/${consultationId}/${visit[1]}` : null)
      return <li key={n.id} className={n.status !== 'READ' ? 'is-unread' : undefined}>
        <strong>{n.subject ?? n.channel}</strong><p>{n.message}</p>
        <small>{displayTime(n.createdAt)} · {n.status}</small>
        {consultationId && <p><Link to={`/app/consultations/${consultationId}`}>Xem chi tiết tư vấn</Link></p>}
        {contractId && <p><Link to={`/app/rental-contracts/electronic/${contractId}`}>Mở hợp đồng</Link></p>}
        {conversionId && <p><Link to={`/app/crop-conversions/${conversionId}`}>Xem hồ sơ chuyển đổi cây trồng</Link></p>}
        {paymentLink && <p><Link to={paymentLink}>Xem thanh toán</Link></p>}
        {stockRequestId && <p><Link to={`/app/inventory/stock-requests/${stockRequestId}`}>Xem yêu cầu xuất kho</Link></p>}
        {stockJobId && <p><Link to={`/app/installation-jobs/${stockJobId}`}>Xem nhiệm vụ lắp đặt</Link></p>}
        {acceptanceJobId && <p><Link to={'/app/installation-jobs/' + acceptanceJobId + '/acceptance'}>Xem kết quả lắp đặt</Link></p>}
        {installationRequestId && canViewInstallations &&
          <p><Link to={`/app/installation-requests/${installationRequestId}`}>Xem yêu cầu lắp đặt</Link></p>}
        {n.status !== 'READ' && <button type="button" className="app-ui-button" disabled={pending !== null}
          onClick={() => markRead(n.id)}>{pending === n.id ? 'Updating…' : 'Mark as read'}</button>}
      </li>
    })}</ul>
    {lastPage > 0 && <div className="app-notification-heading">
      <button type="button" className="app-ui-button" disabled={currentPage === 0}
        onClick={() => setPage(currentPage - 1)}>Newer notifications</button>
      <span>{currentPage + 1} / {lastPage + 1}</span>
      <button type="button" className="app-ui-button" disabled={currentPage === lastPage}
        onClick={() => setPage(currentPage + 1)}>Older notifications</button>
    </div>}
  </>
}
