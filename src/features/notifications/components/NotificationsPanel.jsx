import DetailAction from '../../../shared/ui/DetailAction'
import { workflowText } from '../../../shared/utils/workflowText'
import { useEffect, useRef, useState } from 'react'
import { Avatar, Badge, Button, ConfigProvider, Dropdown, Empty, Input, Segmented, Select, Skeleton, Typography } from 'antd'
import { Link } from 'react-router-dom'
import { displayVietnameseTime } from '../../../shared/utils/display'
import { alertTypeLabels, displayAlertMessage } from '../../../shared/constants/operationLabels'
import Icon from '../../../shared/components/Icon'

const notificationIcons = {
  alert: 'alert', reminder: 'clock3', expired: 'clock3', reconcile: 'search', paid: 'check',
  payment: 'clipboard', contract: 'report', assignment: 'userCheck', acceptance: 'check',
  installation: 'settings', other: 'alert',
}
const notificationKinds = [
  ['reconcile', /đối soát/i], ['reminder', /nhắc|sắp hết/i], ['expired', /hết hạn/i],
  ['paid', /đã thanh toán|đã đặt cọc|đã nhận thanh toán/i], ['assignment', /phân công/i],
  ['acceptance', /nghiệm thu/i], ['payment', /thanh toán|đặt cọc|khoản thu/i],
  ['contract', /hợp đồng|bên thuê/i], ['installation', /lắp đặt|xuất kho/i],
]
const theme = { token: { colorPrimary: '#176346', fontFamily: "'DM Sans', sans-serif", borderRadius: 9 } }
const localTime = value => displayVietnameseTime(value).replace(/ (\d{2}\/\d{2}\/\d{4})$/, ' ngày $1')
const money = new Intl.NumberFormat('vi-VN')

function displayMessage(message) {
  return workflowText(message)
    ?.replace(/(?:\bMở hồ sơ\s*:|\bMở\s+|\btại\s+)?(?:https?:\/\/|\/(?:app|api)\/)[^\s]+/gi, '')
    .replace(/(?:^|\s)Mở hồ sơ\s*:\s*(?=$|[.;])/giu, '')
    .replace(/\d{4}-\d{2}-\d{2}[T ]\d{2}:\d{2}:\d{2}(?:\.\d+)?(?:Z|[+-]\d{2}:\d{2})/g,
      value => localTime(value.replace(' ', 'T')))
    .replace(/\b(\d[\d.,]*)\s*VNĐ(?![\p{L}\p{N}])/gu, (_, amount) => money.format(Number(amount.replace(/[.,]/g, ''))) + ' ₫')
    .replace(/\s*\((?:UTC\+7|giờ Việt Nam)\)/gi, '')
    .replace(/(?:Link|Liên kết) thanh toán của khách hàng ([^.]+) sắp hết hạn\. Hệ thống chưa ghi nhận thanh toán thành công\. Vui lòng liên hệ khách hàng để nhắc thanh toán và xác nhận nhu cầu tiếp tục thuê thiết bị\./g,
      'Khách hàng $1 chưa thanh toán. Vui lòng liên hệ để xác nhận nhu cầu tiếp tục thuê.')
    .replace(/\s{2,}/g, ' ').trim()
}
const legacySubjects = new Map([
  ['Installation request approved', 'Đã duyệt yêu cầu lắp đặt'],
  ['Installation correction required', 'Cần bổ sung yêu cầu lắp đặt'],
  ['Yêu cầu tạo link thanh toán', 'Yêu cầu tạo liên kết thanh toán'],
  ['Đã tạo link đặt cọc thuê thiết bị', 'Đã tạo liên kết đặt cọc thuê thiết bị'],
  ['Chưa tạo được link đặt cọc thuê thiết bị', 'Chưa tạo được liên kết đặt cọc thuê thiết bị'],
  ['Chưa tạo được link thanh toán tiền thuê', 'Chưa tạo được liên kết thanh toán tiền thuê'],
  ['Link thanh toán tiền thuê đã hết hạn', 'Liên kết thanh toán tiền thuê đã hết hạn'],
  ['Link thanh toán tiền thuê đã sẵn sàng', 'Liên kết thanh toán tiền thuê đã sẵn sàng'],
])
const recent = value => Date.now() - Date.parse(value) < 86400000

const vietnameseDay = new Intl.DateTimeFormat('en-CA', { timeZone: 'Asia/Ho_Chi_Minh' })
const groups = [
  ['consultation', 'Tư vấn'], ['payment', 'Thanh toán'], ['contract', 'Hợp đồng'],
  ['installation', 'Lắp đặt'], ['device', 'Thiết bị và cảnh báo'], ['crop', 'Cây trồng'],
].map(([value, label]) => ({ value, label }))

function dayGroup(value, now) {
  if (!Number.isFinite(Date.parse(value))) return 'Trước đó'
  const day = vietnameseDay.format(new Date(value))
  if (day === vietnameseDay.format(now)) return 'Hôm nay'
  return day === vietnameseDay.format(now - 86400000) ? 'Hôm qua' : 'Trước đó'
}

function relativeTime(value) {
  const minutes = Math.max(0, Math.floor((Date.now() - Date.parse(value)) / 60000))
  if (!Number.isFinite(minutes)) return ''
  if (minutes < 1) return 'Vừa xong'
  if (minutes < 60) return minutes + ' phút trước'
  if (minutes < 1440) return Math.floor(minutes / 60) + ' giờ trước'
  if (minutes < 2880) return 'Hôm qua'
  return Math.floor(minutes / 1440) + ' ngày trước'
}

const siteVisitReportSubjects = new Set(['Báo cáo tư vấn chờ duyệt', 'Báo cáo tư vấn đã được duyệt', 'Báo cáo tư vấn cần chỉnh sửa'])
const surveyReportSubjects = new Set(['Báo cáo khảo sát chờ duyệt', 'Báo cáo khảo sát đã được duyệt', 'Báo cáo khảo sát cần chỉnh sửa'])
const rentalNotificationSections = new Map([
  ['Khách hàng đã xác nhận hợp đồng', 'tong-quan-hop-dong'],
  ['Chờ kiểm tra thông tin bên thuê', 'thong-tin-ben-thue'],
])

function consultationLink(subject, message) {
  if (siteVisitReportSubjects.has(subject))
    return message?.match(/^(?:Mở )?yêu cầu tư vấn #([1-9][0-9]*)\b/i)?.[1]
  if (surveyReportSubjects.has(subject) || ['Đã chốt lịch tư vấn tại vườn', 'Yêu cầu hẹn lại lịch tư vấn tại vườn'].includes(subject))
    return message?.match(/^Yêu cầu #([1-9][0-9]*)\b/)?.[1]
  if (subject === 'Yêu cầu tư vấn mới')
    return message?.match(/^Yêu cầu tư vấn #([1-9][0-9]*)\b/)?.[1]
  if (['Yêu cầu tạo liên kết thanh toán', 'Nhắc khách hàng thanh toán đặt cọc', 'Đặt cọc hết hạn, chờ xử lý', 'Cần đối soát đặt cọc hết hạn'].includes(subject))
    return message?.match(/^Yêu cầu tư vấn #([1-9][0-9]*)\b/)?.[1]
  if (['Yêu cầu tư vấn cần phân công lại', 'Kỹ sư đã tiếp nhận yêu cầu tư vấn', 'Sắp hết hạn đặt cọc thuê thiết bị', 'Đặt cọc hết hạn, đã giải phóng kho', 'Khách hàng đã đặt cọc thuê thiết bị', 'Đã nhận thanh toán tư vấn tại vườn', 'Cần đối soát đặt cọc đến muộn', 'Đã tạo liên kết đặt cọc thuê thiết bị', 'Chưa tạo được liên kết đặt cọc thuê thiết bị'].includes(subject))
    return message?.match(/^Yêu cầu tư vấn #([1-9][0-9]*)\b/)?.[1]
  if (subject === 'Yêu cầu tư vấn được phân công')
    return message?.match(/^Bạn được phân công xử lý yêu cầu tư vấn #([1-9][0-9]*)\b/)?.[1]
  if (subject === 'Yêu cầu tư vấn lại được phân công')
    return message?.match(/^Bạn được phân công tư vấn lại hồ sơ tư vấn #([1-9][0-9]*)\b/)?.[1]
}

function technicianJobPath(subject, message) {
  const assignment = subject === 'Phân công lắp đặt'
  const allocation = ['Đã cấp mã thiết bị, chờ nhận tại kho', 'Đã từ chối yêu cầu cấp phát', 'Đã hủy cấp phát trước khi nhận'].includes(subject)
  if (!assignment && !allocation) return null
  const id = assignment ? message?.match(/^Bạn được giao nhiệm vụ lắp đặt #([1-9]\d*)(?=\.|$)/)?.[1]
    : message?.match(/^Nhiệm vụ #([1-9]\d*) · /)?.[1]
  if (!id || Number(id) > 2147483647) return null
  return '/app/installation-jobs/' + id + (assignment ? '?work=intake' : '?work=stock')
}

export default function NotificationsPanel({ notifications, canViewInstallations = false, canWorkOnJobs = false,
  canReviewReports = false, canViewAlerts = false, canViewAcceptance = false, page }) {
  const { hasUnread, markRead, pending, mutationError, loading, error, cursor, loadMore, retry } = notifications
  const [menu, setMenu] = useState(false)
  const list = useRef(null)
  const tail = useRef(null)
  const unreadOnly = Boolean(notifications.unreadOnly)
  const visible = notifications.items ?? notifications.latest ?? []

  const fullPage = Boolean(page)
  const scrollRoot = () => fullPage ? list.current?.closest('.app-main') : list.current
  const start = () => scrollRoot()?.scrollTo?.({ top: 0 })
  const groupFor = value => fullPage ? dayGroup(value, now) : recent(value) ? 'Mới' : 'Trước đó'
  const now = Date.now()

  function selectFilter(unread) {
    start()
    notifications.setUnreadOnly?.(unread)
  }

  useEffect(() => {
    if (!cursor || loading || error || !tail.current || !list.current || !window.IntersectionObserver) return
    const observer = new IntersectionObserver(([entry]) => {
      if (entry.isIntersecting) loadMore()
    }, { root: fullPage ? list.current.closest('.app-main') : list.current, rootMargin: '0px 0px 100px' })
    observer.observe(tail.current)
    return () => observer.disconnect()
  }, [cursor, loading, error, loadMore, fullPage])

  function onScroll({ currentTarget }) {
    if (window.IntersectionObserver) return
    const remaining = currentTarget.scrollHeight - currentTarget.scrollTop - currentTarget.clientHeight
    if (cursor && !loading && !error && remaining < 100) loadMore()
  }

  return <ConfigProvider theme={theme}>
    {fullPage ? <>
      <header className="notification-page-heading">
        <Typography.Title level={1} className="app-ui-page-title">Thông báo</Typography.Title>
        <Button disabled={!hasUnread || pending !== null} onClick={() => void markRead()}>
          Đánh dấu tất cả đã đọc
        </Button>
      </header>
      <div className="notification-page-filters">
        <Input.Search aria-label="Tìm kiếm thông báo" placeholder="Tìm tiêu đề, nội dung hoặc mã hồ sơ"
          allowClear maxLength={120} value={page.search} onChange={event => { start(); page.setSearch(event.target.value) }} />
        <Select aria-label="Nhóm nghiệp vụ" placeholder="Tất cả nhóm nghiệp vụ" allowClear
          options={groups} value={page.group} onChange={value => { start(); page.setGroup(value) }} />
        <Segmented aria-label="Trạng thái thông báo" value={unreadOnly ? 'unread' : 'all'}
          options={[{ value: 'all', label: 'Tất cả' }, { value: 'unread', label: `Chưa đọc (${notifications.unreadCount ?? '…'})` }]}
          onChange={value => selectFilter(value === 'unread')} disabled={pending === 'all'} />
      </div>
    </> : <>
    <header className="app-notification-heading">
      <h2>Thông báo</h2>
      <Dropdown trigger={['click']} open={menu} onOpenChange={setMenu}
        getPopupContainer={trigger => trigger.closest('.app-popover-anchor') ?? document.body}
        menu={{ items: [{ key: 'read-all', label: 'Đánh dấu tất cả là đã đọc', disabled: loading || !hasUnread || pending !== null }],
          onClick: () => { setMenu(false); void markRead() } }}>
        <Button type="text" aria-label="Tùy chọn thông báo" aria-expanded={menu} icon={<Icon name="more" size={19} />} />
      </Dropdown>
    </header>
    <div className="notification-filters">
      {['Tất cả', 'Chưa đọc'].map((label, index) => <Button key={label} shape="round" size="small"
        type={unreadOnly === Boolean(index) ? 'primary' : 'default'}
        aria-pressed={unreadOnly === Boolean(index)} disabled={pending === 'all'}
        onClick={() => selectFilter(Boolean(index))}>{label}</Button>)}
    </div>
    </>}
    {mutationError && <p role="alert">Không cập nhật được thông báo. Vui lòng thử lại.</p>}
    <div className={fullPage ? 'notification-page-list' : 'notification-scroll'} ref={list} onScroll={onScroll} tabIndex={0}
      role="group" aria-label="Danh sách thông báo">
    {!loading && !error && !visible.length && <Empty image={Empty.PRESENTED_IMAGE_SIMPLE}
      description={page?.search || page?.group ? 'Không tìm thấy thông báo phù hợp.'
        : unreadOnly ? 'Không có thông báo chưa đọc.' : 'Chưa có thông báo.'} />}
    <ul>{visible.map((n, index) => {
      const subject = legacySubjects.get(n.subject) ?? n.subject?.replace(/\blink\b/gi, word => word[0] === 'L' ? 'Liên kết' : 'liên kết')
      const consultationId = consultationLink(subject, n.message)
      const depositPath = ['Nhắc khách hàng thanh toán đặt cọc', 'Chưa tạo được liên kết đặt cọc thuê thiết bị',
        'Đặt cọc hết hạn, chờ xử lý', 'Cần đối soát đặt cọc hết hạn'].includes(subject)
        ? n.message?.match(/\/app\/payments\/rental-deposits\/[1-9]\d*\/[1-9]\d*(?=\.|\s|$)/)?.[0] : null
      const balancePath = ['Chưa tạo được liên kết thanh toán tiền thuê', 'Nhắc thanh toán tiền thuê còn lại',
        'Liên kết thanh toán tiền thuê đã hết hạn', 'Cần đối soát tiền thuê còn lại', 'Liên kết thanh toán tiền thuê đã sẵn sàng',
        'Hợp đồng đã hủy, chờ thu hồi', 'Hợp đồng đã hủy, cần xử lý tài chính', 'Khoản thu sau khi hủy hợp đồng',
        'Hợp đồng đã kích hoạt'].includes(subject)
        ? n.message?.match(/\bHĐ-([1-9]\d*)\b/)?.[1] : null
      const rentalSection = rentalNotificationSections.get(subject)
      const contractId = rentalSection
        ? n.message?.match(/\bHĐ-([1-9]\d*)\b/)?.[1]
        : ['Bổ sung thông tin bên thuê', 'Cần chỉnh sửa thông tin bên thuê', 'Hợp đồng đã sẵn sàng để ký',
        'Hợp đồng đang được cập nhật'].includes(subject)
        ? n.message?.match(/^Mở hồ sơ HĐ-([1-9][0-9]*)\b/)?.[1] : null
      const conversionId = ['Có báo giá dự kiến chuyển đổi cây trồng', 'Khách hàng đã từ chối báo giá chuyển đổi',
        'Yêu cầu chuyển đổi cây trồng đã đóng'].includes(subject)
        ? n.message?.match(/^Mở yêu cầu chuyển đổi #([1-9][0-9]*)\b/)?.[1] : null
      const stockRequestId = ['Yêu cầu cấp phát', 'Cần đối soát thiết bị tại kho'].includes(subject)
        ? n.message?.match(/^Nhiệm vụ #[1-9][0-9]* · yêu cầu #([1-9][0-9]*)\b/)?.[1]
        : subject === 'Yêu cầu xuất kho chờ duyệt'
        ? n.message?.match(/^Yêu cầu xuất kho #([1-9][0-9]*)\b/)?.[1] : null
      const stockJobId = ['Đã duyệt xuất kho', 'Cần chỉnh sửa báo cáo xuất kho'].includes(subject)
        ? n.message?.match(/^Nhiệm vụ lắp đặt #([1-9][0-9]*)\b/)?.[1] : null
      const reportJob = canReviewReports && subject === 'Có báo cáo lắp đặt cần xử lý'
        ? n.message?.match(/^Nhiệm vụ #([1-9]\d*)\b/)?.[1] : null
      const reportPath = reportJob && Number(reportJob) <= 2147483647 &&
        '/app/installation-reports?' + new URLSearchParams({ search: reportJob, sentAt: n.createdAt ?? '' })
      const alertPath = canViewAlerts && Number.isInteger(n.alertId) && n.alertId > 0 && '/app/alerts?alertId=' + n.alertId
      const acceptanceJobId = canViewAcceptance && ['Mời nghiệm thu lắp đặt', 'Báo cáo lắp đặt mô phỏng', 'Khách hàng phản ánh nghiệm thu',
        'Khách hàng đã nghiệm thu lắp đặt', 'Cần xử lý phản ánh nghiệm thu'].includes(subject)
        ? n.message?.match(/^Nhiệm vụ lắp đặt #([1-9][0-9]*)\b/)?.[1] : null
      const installationRequestId = ['Đã duyệt yêu cầu lắp đặt', 'Cần bổ sung yêu cầu lắp đặt', 'Đã cập nhật lịch lắp đặt',
        'Kỹ thuật viên từ chối nhiệm vụ lắp đặt', 'Nhiệm vụ lắp đặt quá hạn tiếp nhận'].includes(subject)
        ? n.message?.match(/^(?:Installation request|Yêu cầu lắp đặt) #([1-9][0-9]*)\b/)?.[1] : null
      const rental = ['Khách hàng đã đặt cọc thuê thiết bị', 'Đã tạo liên kết đặt cọc thuê thiết bị', 'Cần đối soát đặt cọc đến muộn'].includes(subject)
        ? n.message?.match(/Phương án #(\d+), giao dịch #(\d+)\.$/) : null
      const visit = subject === 'Đã nhận thanh toán tư vấn tại vườn'
        ? n.message?.match(/Giao dịch #(\d+)\.$/) : null
      const paymentLink = depositPath || (consultationId && (rental
        ? `/app/payments/rental-deposits/${consultationId}/${rental[1]}?orderCode=${rental[2]}`
        : visit ? `/app/payments/site-visits/${consultationId}/${visit[1]}` : null))
      const consultation = consultationId && '/app/consultations/' + consultationId
      const surveyRevision = surveyReportSubjects.has(n.subject)
        ? n.message?.match(/^Yêu cầu #[1-9][0-9]*, phiên bản ([1-9][0-9]*)\b/)?.[1] : null
      const apiPath = /^\/app\/(?:payments\/rental-deposits\/\d+\/\d+|rental-contracts\/electronic\/\d+(?:\?renewZone=\d+)?)$/.test(n.navigationPath ?? '') ? n.navigationPath : null
      const target = apiPath || reportPath || alertPath || paymentLink || ((balancePath || contractId) && '/app/rental-contracts/electronic/' + (balancePath || contractId))
        || (conversionId && '/app/crop-conversions/' + conversionId)
        || (stockRequestId && '/app/inventory/stock-requests/' + stockRequestId)
        || (canWorkOnJobs && technicianJobPath(subject, n.message))
        || (acceptanceJobId && '/app/installation-jobs/' + acceptanceJobId + '/acceptance')
        || (stockJobId && '/app/installation-jobs/' + stockJobId)
        || (installationRequestId && canViewInstallations && '/app/installation-requests/' + installationRequestId)
        || (consultation && siteVisitReportSubjects.has(n.subject) && consultation + '?section=visit&openReport=1')
        || (consultation && surveyRevision && consultation + '?section=survey&reportRevision=' + surveyRevision)
        || (consultation && ['Đã chốt lịch tư vấn tại vườn', 'Yêu cầu hẹn lại lịch tư vấn tại vườn'].includes(subject) && consultation + '?section=visit')
        || consultation
      const destination = rentalSection && target && target.startsWith('/app/rental-contracts/electronic/')
        ? target + '#' + rentalSection : target
      const unread = n.status !== 'READ'
      const group = groupFor(n.createdAt)
      const previous = visible[index - 1]
      const label = alertTypeLabels[subject] ?? workflowText(subject) ?? 'Thông báo hệ thống'
      const message = displayMessage(displayAlertMessage(n.message))
      const kind = n.alertId ? 'alert' : notificationKinds.find(([, pattern]) => pattern.test(label))?.[0] ?? 'other'
      const mark = () => { if (unread && pending === null) void markRead(n.id) }
      const contents = <>
        <Avatar size={36} className="notification-symbol" data-kind={kind} icon={<Icon name={notificationIcons[kind]} size={19} />} />
        <span className="notification-copy"><strong>{label}</strong>{message && <span>{message}</span>}
          <time dateTime={n.createdAt} title={n.createdAt ? localTime(n.createdAt) : undefined}>{relativeTime(n.createdAt)}</time></span>
        {unread && <Badge color="#14723f" className="notification-unread" aria-label="Chưa đọc" />}
      </>
      return <li key={n.id}>
        {(!previous || groupFor(previous.createdAt) !== group) && <h3>{group}</h3>}
        <div className="notification-entry">
        {destination ? <Link className="notification-row" data-unread={unread} to={destination} onClick={mark}>{contents}</Link>
          : <button className="notification-row" data-unread={unread} type="button" disabled={!unread || pending !== null} onClick={mark}>{contents}</button>}
        {fullPage && <Dropdown trigger={['click']} menu={{ items: [{
          key: 'read-state', label: unread ? 'Đánh dấu đã đọc' : 'Đánh dấu chưa đọc',
        }], onClick: () => void markRead(n.id, unread) }}>
          <Button type="text" disabled={pending !== null} aria-label={`Tùy chọn ${label}`} icon={<Icon name="more" size={18} />} />
        </Dropdown>}
        </div>
        {consultation && target !== consultation && <DetailAction className="notification-related" aria-label="Chi tiết tư vấn" to={consultation} onClick={mark} />}
      </li>
    })}</ul>
    {loading && <div className="notification-skeleton" role="status"
      aria-label={visible.length ? 'Đang tải thêm thông báo' : 'Đang tải thông báo'}>
      {[0, 1, 2].map(item => <Skeleton key={item} active avatar={{ size: 36 }}
        title={{ width: '65%' }} paragraph={{ rows: 1, width: '48%' }} />)}
    </div>}
    {error && <div className="notification-list-feedback" role="alert">
      <span>{visible.length ? 'Không tải được thông báo tiếp theo.' : 'Không tải được thông báo.'}</span>
      <Button size="small" onClick={retry}>Thử lại</Button>
    </div>}
    {!loading && !error && !cursor && visible.length > 0 &&
      <p className="notification-list-feedback" role="status">Bạn đã xem hết thông báo</p>}
    {cursor && <div ref={tail} className="notification-tail" aria-hidden="true" />}
    </div>
    {!fullPage && <Link className="ant-btn ant-btn-default notification-all" to="/app/notifications">Xem tất cả thông báo</Link>}
  </ConfigProvider>
}
