import { MemoryRouter } from 'react-router-dom'
import { act, cleanup, fireEvent, render, renderHook, screen, waitFor } from '@testing-library/react'
import { afterEach, beforeEach, expect, test, vi } from 'vitest'
import { useNotifications } from '../src/features/notifications/hooks/useNotifications'
import NotificationsPanel from '../src/features/notifications/components/NotificationsPanel'
import { api } from '../src/shared/api'
import { showToast } from '../src/shared/utils/toast'

vi.mock('../src/shared/api', () => ({ api: { request: vi.fn(), get: vi.fn() } }))
vi.mock('../src/shared/utils/toast', () => ({ showToast: vi.fn() }))

const rows = Array.from({ length: 7 }, (_, i) => ({ id: i + 1, subject: `Notice ${i + 1}`,
  message: 'Nội dung', createdAt: `2026-10-${20 + i}T00:00:00Z`, status: i === 0 ? 'UNREAD' : 'READ' }))
beforeEach(() => {
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} })
  vi.stubGlobal('matchMedia', vi.fn(query => ({
    matches: false, media: query, addListener() {}, removeListener() {},
    addEventListener() {}, removeEventListener() {}, dispatchEvent() { return true },
  })))
  api.get.mockImplementation(async (_, query) => query.summary
    ? { unreadCount: 1 } : { items: rows, nextCursor: null })
  api.request.mockResolvedValue(null)
})
afterEach(() => { cleanup(); vi.clearAllMocks(); vi.unstubAllGlobals(); vi.useRealTimers() })

test('requests the first ten and appends the next cursor page without duplicates', async () => {
  const cursor = { beforeCreatedAt: rows[4].createdAt, beforeId: rows[4].id }
  api.get.mockImplementation(async (_, query) => query.summary ? { unreadCount: 1 }
    : query.beforeId ? { items: rows.slice(4), nextCursor: null }
      : { items: rows.slice(0, 5), nextCursor: cursor })
  const { result } = renderHook(() => useNotifications(1, 'ADMINISTRATOR', true))
  await waitFor(() => expect(result.current.items).toHaveLength(5))
  act(() => { result.current.loadMore(); result.current.loadMore() })
  await waitFor(() => expect(result.current.items).toHaveLength(7))
  expect(api.get.mock.calls.filter(([, q]) => q.beforeId)).toHaveLength(1)
  expect(result.current.cursor).toBeNull()
  await act(async () => { await result.current.markRead(1) })
  expect(result.current.items[0].status).toBe('READ')
  expect(api.request).toHaveBeenCalledWith('/api/notifications/1/read', { method: 'PATCH', toast: false })
})

test('preserves loaded items on failure and retries the same cursor', async () => {
  const cursor = { beforeCreatedAt: rows[0].createdAt, beforeId: rows[0].id }
  let attempt = 0
  api.get.mockImplementation(async (_, query) => {
    if (query.summary) return { unreadCount: 1 }
    if (!query.beforeId) return { items: rows.slice(0, 1), nextCursor: cursor }
    if (++attempt === 1) throw new Error('Failed cursor request')
    return { items: rows.slice(1), nextCursor: null }
  })
  const { result } = renderHook(() => useNotifications(1, 'ADMINISTRATOR', true))
  await waitFor(() => expect(result.current.cursor).toEqual(cursor))
  act(() => result.current.loadMore())
  await waitFor(() => expect(result.current.error).toBe(true))
  expect(result.current.items).toEqual(rows.slice(0, 1))
  act(() => result.current.retry())
  await waitFor(() => expect(result.current.items).toEqual(rows))
})

test('ignores a late response when the server-side unread filter changes', async () => {
  let resolveOld
  api.get.mockImplementation(async (_, query) => {
    if (query.summary) return { unreadCount: 1 }
    if (query.unreadOnly) return { items: rows.slice(0, 1), nextCursor: null }
    return new Promise(resolve => { resolveOld = resolve })
  })
  const { result } = renderHook(() => useNotifications(1, 'ADMINISTRATOR', true))
  act(() => result.current.setUnreadOnly(true))
  await waitFor(() => expect(result.current.items).toEqual(rows.slice(0, 1)))
  await act(async () => resolveOld({ items: rows, nextCursor: null }))
  expect(result.current.items).toEqual(rows.slice(0, 1))
})

test('marks all records with a single server mutation and reports failures', async () => {
  const { result } = renderHook(() => useNotifications(1, 'ADMINISTRATOR', true))
  await waitFor(() => expect(result.current.hasUnread).toBe(true))
  await act(async () => { await result.current.markRead() })
  expect(api.request).toHaveBeenCalledExactlyOnceWith('/api/notifications/read', { method: 'PATCH', toast: false })
  expect(showToast).toHaveBeenCalledExactlyOnceWith('success', expect.any(String))
  showToast.mockClear()
  api.request.mockRejectedValueOnce(new Error('Cannot update notifications'))
  await act(async () => { await result.current.markRead() })
  expect(result.current.mutationError).toBe('Cannot update notifications')
  expect(showToast).not.toHaveBeenCalled()
})

test('polls only the unread summary while the dropdown is closed', async () => {
  vi.useFakeTimers()
  api.get.mockResolvedValueOnce({ unreadCount: 0 }).mockResolvedValue({ unreadCount: 20 })
  const { result } = renderHook(() => useNotifications(1, 'ADMINISTRATOR'))
  await act(async () => {})
  expect(result.current.hasUnread).toBe(false)
  await act(async () => { await vi.advanceTimersByTimeAsync(10000) })
  expect(result.current.unreadCount).toBe(20)
  expect(api.get.mock.calls.every(([, query]) => query.summary)).toBe(true)
})


test.each(['Yêu cầu tạo link thanh toán', 'Yêu cầu tạo liên kết thanh toán', 'Nhắc khách hàng thanh toán đặt cọc'])('links %s to the consultation', subject => {
  const notice = { id: 12, subject, message: 'Yêu cầu tư vấn #42. Nội dung nhắc Admin.' }
  render(<MemoryRouter><NotificationsPanel notifications={{ latest: [notice], pending: null }} /></MemoryRouter>)
  expect(screen.getByRole('link', { name: /tư vấn|đặt cọc/i }).getAttribute('href')).toBe('/app/consultations/42')
})

test.each([
  ['Installation request approved', 'Installation request #17 was approved for scheduling.', 'Đã duyệt yêu cầu lắp đặt'],
  ['Đã duyệt yêu cầu lắp đặt', 'Yêu cầu lắp đặt #17 đã được duyệt để xếp lịch.', 'Đã duyệt yêu cầu lắp đặt'],
  ['Installation correction required', 'Installation request #17 was returned for correction.', 'Cần bổ sung yêu cầu lắp đặt'],
  ['Cần bổ sung yêu cầu lắp đặt', 'Yêu cầu lắp đặt #17 đã được trả lại để bổ sung.', 'Cần bổ sung yêu cầu lắp đặt'],
])('opens the authorized installation request for subject %s', (subject, message, label) => {
  const notifications = { latest: [{ ...rows[0], subject, message }], pending: null }
  const view = render(<MemoryRouter><NotificationsPanel notifications={notifications} canViewInstallations /></MemoryRouter>)
  expect(screen.getByRole('link', { name: new RegExp(label) }).getAttribute('href')).toBe('/app/installation-requests/17')
  expect(screen.getByRole('link', { name: new RegExp(label) }).textContent).toContain(label)
  view.rerender(<MemoryRouter><NotificationsPanel notifications={notifications} /></MemoryRouter>)
  expect(screen.queryByRole('link', { name: new RegExp(label) })).toBeNull()
})

test.each([
  ['Cần đối soát thiết bị tại kho', 'Nhiệm vụ #2 · yêu cầu #3.', '3'],
  ['Yêu cầu cấp phát', 'Nhiệm vụ #2 · yêu cầu #3 đang chờ duyệt.', '3'],
  ['Yêu cầu xuất kho chờ duyệt', 'Yêu cầu xuất kho #18 của nhiệm vụ lắp đặt #2 đã được gửi.', '18'],
])('opens the stock request by report ID for %s', (subject, message, reportId) => {
  const notice = { id: 91, subject, message, status: 'READ' }
  render(<MemoryRouter><NotificationsPanel notifications={{ latest: [notice], pending: null }} /></MemoryRouter>)
  expect(screen.getByRole('link', { name: new RegExp(subject) }).getAttribute('href')).toBe('/app/inventory/stock-requests/' + reportId)
})

test.each([
  ['Phân công lắp đặt', 'Bạn được giao nhiệm vụ lắp đặt #27. Mở công việc để xem lịch và phản hồi.', 'intake', 'UNREAD'],
  ['Đã cấp mã thiết bị, chờ nhận tại kho', 'Nhiệm vụ #27 · Mở nhiệm vụ để xem danh sách và giờ nhận.', 'stock', 'READ'],
])('opens the correct technician step for %s in both notification views', (subject, message, work, status) => {
  const markRead = vi.fn()
  const notifications = { latest: [{ ...rows[0], subject, message, status }], pending: null, markRead }
  const panel = (canWorkOnJobs, page) => <MemoryRouter><NotificationsPanel {...{ canWorkOnJobs, notifications, page }} /></MemoryRouter>
  const root = render(panel(false))
  expect(screen.queryByRole('link', { name: new RegExp(subject) })).toBeNull()
  for (const page of [undefined, { search: '', group: 'all' }]) {
    root.rerender(panel(true, page))
    const link = screen.getByRole('link', { name: new RegExp(subject) })
    expect(link.getAttribute('href')).toBe('/app/installation-jobs/27?work=' + work)
    fireEvent.click(link)
  }
  expect(markRead).toHaveBeenCalledTimes(status === 'READ' ? 0 : 2)
})

test.each(['Nhiệm vụ #2 sử dụng dữ liệu mẫu.', 'Nhiệm vụ #2 đã gửi báo cáo chuyến 1.'])('routes report notifications for reviewers only: %s', message => {
  const notice = { ...rows[0], subject: 'Có báo cáo lắp đặt cần xử lý', message }
  const markRead = vi.fn()
  const panel = (canReviewReports, page) => <MemoryRouter><NotificationsPanel canReviewReports={canReviewReports}
    notifications={{ latest: [notice], pending: null, markRead }} page={page} /></MemoryRouter>
  const root = render(panel(false))
  expect(screen.queryByRole('link', { name: /Có báo cáo/ })).toBeNull()
  for (const page of [undefined, { search: '', group: 'all' }]) {
    root.rerender(panel(true, page))
    const link = screen.getByRole('link', { name: /Có báo cáo/ })
    expect(link.getAttribute('href')).toBe('/app/installation-reports?search=2&sentAt=' + encodeURIComponent(notice.createdAt))
    fireEvent.click(link)
  }
  expect(markRead).toHaveBeenCalledTimes(2)
})

test('links the successful payment to the consultation and exact order', () => {
  const notice = { ...rows[0], subject: 'Khách hàng đã đặt cọc thuê thiết bị',
    message: 'Yêu cầu tư vấn #42: Khách hàng Nguyễn Văn A đã thanh toán đặt cọc thuê thiết bị 66.000 VNĐ lúc 30/11/2026 15:00 (UTC+7). Phương án #7, giao dịch #22.' }
  render(<MemoryRouter><NotificationsPanel notifications={{ latest: [notice], pending: null }} /></MemoryRouter>)
  expect(screen.getByRole('link', { name: 'Xem chi tiết tư vấn' }).getAttribute('href')).toBe('/app/consultations/42')
  expect(screen.getByRole('link', { name: /Khách hàng đã đặt cọc/i }).getAttribute('href')).toBe('/app/payments/rental-deposits/42/7?orderCode=22')
})

test('links a published crop conversion estimate to the correct customer account page', () => {
  const notice = { ...rows[0], subject: 'Có báo giá dự kiến chuyển đổi cây trồng',
    message: 'Mở yêu cầu chuyển đổi #17 để xem báo giá phiên bản 2.' }
  render(<MemoryRouter><NotificationsPanel notifications={{ latest: [notice], pending: null }} /></MemoryRouter>)
  expect(screen.getByRole('link', { name: /Có báo giá/ }).getAttribute('href')).toBe('/app/crop-conversions/17')
})

test.each([
  ['Khách hàng đã xác nhận hợp đồng', 'Hợp đồng HĐ-18 đã được xác nhận qua website.', null, '/18#tong-quan-hop-dong'],
  ['Chờ kiểm tra thông tin bên thuê', 'Hồ sơ HĐ-24 đã gửi thông tin.', null, '/24#thong-tin-ben-thue'],
  ['Khách hàng đã xác nhận hợp đồng', 'Hợp đồng đã được xác nhận.', '/app/rental-contracts/electronic/36', '/36#tong-quan-hop-dong'],
])('opens the corresponding contract section for %s', (subject, message, navigationPath, suffix) => {
  const notice = { ...rows[0], subject, message, navigationPath }
  const markRead = vi.fn()
  render(<MemoryRouter><NotificationsPanel notifications={{ latest: [notice], pending: null, markRead }} /></MemoryRouter>)
  const link = screen.getByRole('link', { name: new RegExp(subject) })
  expect(link.getAttribute('href')).toBe('/app/rental-contracts/electronic' + suffix)
  fireEvent.click(link)
  expect(markRead).toHaveBeenCalledWith(notice.id)
})

test.each(['Nhắc khách hàng thanh toán đặt cọc', 'Chưa tạo được link đặt cọc thuê thiết bị',
  'Đặt cọc hết hạn, chờ xử lý', 'Cần đối soát đặt cọc hết hạn'])('links %s to the matching deposit', subject => {
  const latest = [
    { ...rows[0], subject,
      message: 'Yêu cầu tư vấn #42. Mở /app/payments/rental-deposits/42/7. Hết hạn lúc 15:00.' },
    { ...rows[1], subject: 'Link thanh toán tiền thuê đã hết hạn',
      message: 'Khách thử · HĐ-18 · đợt 2. /app/rental-contracts/electronic/18' },
  ]
  render(<MemoryRouter><NotificationsPanel notifications={{ latest, pending: null }} /></MemoryRouter>)
  expect(screen.getByRole('link', { name: /đặt cọc/i }).getAttribute('href')).toBe('/app/payments/rental-deposits/42/7')
  expect(screen.getByRole('link', { name: /Liên kết thanh toán tiền thuê đã hết hạn/ }).getAttribute('href')).toBe('/app/rental-contracts/electronic/18')
})

test('requests the unread filter and marks a destination row as read', () => {
  const markRead = vi.fn()
  const setUnreadOnly = vi.fn()
  const latest = [
    { ...rows[0], subject: 'Cần đối soát', message: 'Kiểm tra trước khi tiếp tục.',
      navigationPath: '/app/payments/rental-deposits/42/7' },
    { ...rows[1], subject: 'Đã xem', message: 'Mở /app/rental-contracts/electronic/18.' },
  ]
  render(<MemoryRouter><NotificationsPanel notifications={{ latest, hasUnread: true, pending: null, markRead, setUnreadOnly }} /></MemoryRouter>)
  expect(screen.queryByText(/\/app\//)).toBeNull()
  fireEvent.click(screen.getByRole('button', { name: 'Chưa đọc' }))
  expect(setUnreadOnly).toHaveBeenCalledWith(true)
  const notice = screen.getByRole('link', { name: /Cần đối soát/ })
  expect(notice.getAttribute('href')).toBe('/app/payments/rental-deposits/42/7')
  fireEvent.click(notice)
  expect(markRead).toHaveBeenCalledWith(rows[0].id)
  fireEvent.click(screen.getByRole('button', { name: 'Tùy chọn thông báo' }))
  fireEvent.click(screen.getByRole('menuitem', { name: 'Đánh dấu tất cả là đã đọc' }))
  expect(markRead).toHaveBeenLastCalledWith()
})


test.each([
  'Link thanh toán tiền thuê đã hết hạn',
  'Link thanh toán tiền thuê đã sẵn sàng',
  'Liên kết thanh toán tiền thuê đã hết hạn',
  'Liên kết thanh toán tiền thuê đã sẵn sàng',
  'Chưa tạo được link thanh toán tiền thuê',
  'Chưa tạo được liên kết thanh toán tiền thuê',
])('preserves the rental destination for legacy and localized subject: %s', subject => {
  const notice = { ...rows[0], subject, message: 'Khách thử · HĐ-18 · đợt 2.' }
  render(<MemoryRouter><NotificationsPanel notifications={{ latest: [notice], pending: null }} /></MemoryRouter>)
  expect(screen.getByRole('link', { name: /thanh toán tiền thuê/ }).getAttribute('href')).toBe('/app/rental-contracts/electronic/18')
})


test.each([
  ['Device incident reported', 'Báo cáo sự cố thiết bị'],
  ['Service job closed', 'Công việc dịch vụ đã đóng'],
  ['Maintenance due', 'Đến hạn bảo trì'],
  ['Installation request approved', 'Đã duyệt yêu cầu lắp đặt'],
])('keeps known workflow subject translations after merging notification labels: %s', (subject, label) => {
  const notice = { ...rows[0], subject }
  render(<MemoryRouter><NotificationsPanel notifications={{ latest: [notice], pending: null }} /></MemoryRouter>)
  expect(screen.getByRole('button', { name: new RegExp(label) })).toBeTruthy()
  expect(screen.queryByText(subject, { exact: true })).toBeNull()
})
