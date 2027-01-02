import { afterEach, beforeAll, expect, it, vi } from 'vitest'
import { act, cleanup, fireEvent, render as renderComponent, screen, waitFor, within } from '@testing-library/react'
import ConsultationPage from '../src/features/public/pages/ConsultationPage'
import SiteVisitPanel from '../src/features/consultations/components/SiteVisitPanel'
import { api } from '../src/shared/api/index.js'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import ConsultationsPage, { ConsultationDetailPage } from '../src/features/consultations/pages/ConsultationsPage'
import HeroSection from '../src/features/public/components/HeroSection'
import { useAuth } from '../src/app/providers/AuthContext'
vi.mock('../src/app/providers/AuthContext', () => ({ useAuth: vi.fn(() => ({ user: { id: 4 }, can: permission => ['consultations.manage', 'consultations.view'].includes(permission) })) }))
vi.mock('../src/features/consultations/components/SiteVisitRouteMap', () => ({
  default: ({ onConfirm, onAddressResolved }) => onConfirm && <button type="button" onClick={() => {
    const point = { latitude: 10.3, longitude: 106.3 }
    onConfirm(point)
    onAddressResolved(point, '', 'Khu vực khảo sát')
  }}>Xác nhận điểm B</button>,
  SiteVisitRouteComparison: () => null,
  routeDistance: () => '—',
  routeDuration: () => '—',
}))

beforeAll(() => {
  globalThis.ResizeObserver = class ResizeObserver { observe() {} unobserve() {} disconnect() {} }
  HTMLDialogElement.prototype.showModal = function () { this.setAttribute('open', '') }
  HTMLDialogElement.prototype.close = function () { this.removeAttribute('open') }
})

afterEach(() => { cleanup(); vi.restoreAllMocks(); vi.unstubAllGlobals(); vi.mocked(useAuth).mockReset() })
function render(component) { return renderComponent(<MemoryRouter>{component}</MemoryRouter>) }

it('homepage consultation CTA opens the public request route', () => {
  render(<HeroSection />)
  expect(screen.getByRole('link', { name: 'Tư vấn thiết bị' }).getAttribute('href')).toBe('/tu-van')
})

it('submits an anonymous consultation and displays its receipt', async () => {
  const request = vi.spyOn(api, 'request').mockResolvedValue({ id: 42, status: 'NEW' })
  render(<ConsultationPage />)
  for (const [label, value] of [['Họ tên *', 'Khách hàng'], ['Số điện thoại *', '0901234567'],
    ['Vị trí nông trại *', 'Cần Thơ'], ['Dịch vụ cần tư vấn *', 'Thuê cảm biến'], ['Mô tả nhu cầu *', 'Theo dõi độ ẩm'], ['Email *', 'customer@example.com'], ['Diện tích (ha) *', '4'], ['Loại cây đang trồng *', 'Cà phê']])
    fireEvent.change(screen.getByLabelText(label), { target: { value } })
  fireEvent.change(screen.getByLabelText(/Hình thức tư vấn/), { target: { value: 'ON_SITE' } })
  fireEvent.click(screen.getByRole('button', { name: 'Gửi yêu cầu' }))
  await waitFor(() => expect(request).toHaveBeenCalledWith('/api/consultations', expect.objectContaining({
    method: 'POST', auth: false, retry: false, toast: true, toastMessage: 'Đã gửi yêu cầu tư vấn.', body: expect.objectContaining({ customerName: 'Khách hàng', phone: '0901234567', farmArea: 4, email: 'customer@example.com', cropType: 'Cà phê', preferredChannel: 'ON_SITE' }),
  })))
  expect(await screen.findByRole('status')).toHaveProperty('textContent', expect.stringContaining('#42'))
  expect(screen.queryByRole('button', { name: 'Gửi yêu cầu' })).toBeNull()
})

it('keeps entered contact data available after a failed submission', async () => {
  vi.spyOn(api, 'request').mockRejectedValue(new Error('Service unavailable'))
  render(<ConsultationPage />)
  fireEvent.change(screen.getByLabelText('Họ tên *'), { target: { value: 'Khách hàng' } })
  fireEvent.submit(screen.getByRole('form', { name: 'Yêu cầu tư vấn' }))
  expect(await screen.findByRole('alert')).toHaveProperty('textContent', 'Service unavailable')
  expect(screen.getByLabelText('Họ tên *').value).toBe('Khách hàng')
})

it('opens all consultations for the administrator and can filter unassigned requests', async () => {
  const request = vi.spyOn(api, 'request').mockImplementation(async (_, { query }) => ({
    items: [],
    pagination: { totalItems: query.inbox ? 7 : 0, totalPages: 1, pageSize: 10 },
  }))
  await useAuth.withImplementation(() => ({ can: () => true }), async () => {
    render(<ConsultationsPage />)
    const pageTitle = screen.getByRole('heading', { name: 'Quản lý yêu cầu tư vấn' })
    expect(pageTitle.classList.contains('app-ui-page-title')).toBe(true)
    expect(screen.getByText('Tiếp nhận, phân công kỹ sư và theo dõi tiến độ tư vấn khách hàng.')
      .classList.contains('app-ui-description')).toBe(true)
    const all = screen.getByRole('tab', { name: /^Tất cả yêu cầu/, selected: true })
    const inbox = screen.getByRole('tab', { name: /^Chờ phân công/, selected: false })
    await waitFor(() => expect(inbox.textContent).toContain('7'))
    expect(request).toHaveBeenCalledWith('/api/consultations', expect.objectContaining({ query: { inbox: true, page: 1, pageSize: 1 } }))
    expect(request).toHaveBeenCalledWith('/api/consultations', expect.objectContaining({ query: { inbox: false, page: 1 } }))
    fireEvent.click(inbox)
    expect(inbox.getAttribute('aria-selected')).toBe('true')
    expect(request).toHaveBeenLastCalledWith('/api/consultations', expect.objectContaining({ query: { inbox: true, page: 1 } }))
    const pending = screen.getByRole('tab', { name: /^Chờ tiếp nhận/, selected: false })
    fireEvent.click(pending)
    expect(pending.getAttribute('aria-selected')).toBe('true')
    expect(request).toHaveBeenLastCalledWith('/api/consultations', expect.objectContaining({ query: { pendingAcceptance: true, page: 1 } }))
    fireEvent.click(all)
    expect(request).toHaveBeenLastCalledWith('/api/consultations', expect.objectContaining({ query: { inbox: false, page: 1 } }))
    await waitFor(() => expect(screen.queryByRole('status')).toBeNull())
  })
})

it('shows totals for every admin queue and uses the same filters on later pages', async () => {
  const request = vi.spyOn(api, 'request').mockImplementation(async (_, { query }) => {
    const totalItems = query.pendingOnlineReview ? 21 : query.pendingAcceptance ? 3 : query.inbox ? 7 : 31
    const pageSize = query.pageSize ?? 20
    const items = query.pendingOnlineReview && query.page === 2
      ? [{ id: 18, status: 'IN_PROGRESS', onlineReportStatus: 'Pending', farmLocation: 'Hà Nội',
          engineerName: 'Kỹ sư phụ trách', onlineReportSubmittedByName: 'Kỹ sư gửi báo cáo' }] : []
    return { items, pagination: { totalItems, totalPages: Math.ceil(totalItems / pageSize), pageSize } }
  })
  await useAuth.withImplementation(() => ({ can: () => true }), async () => {
    render(<ConsultationsPage />)
    const tab = name => screen.getByRole('tab', { name: new RegExp(`^${name}`) })
    const badge = name => tab(name).querySelector('.consultation-list-tab-count')?.textContent
    const review = 'Báo cáo chờ duyệt'
    const acceptance = 'Chờ tiếp nhận'
    await waitFor(() => expect([badge('Chờ phân công'), badge(acceptance), badge(review)]).toEqual(['7', '3', '21']))
    expect(tab(review).getAttribute('aria-selected')).toBe('false')
    expect(request).toHaveBeenCalledWith('/api/consultations', expect.objectContaining({
      query: { pendingOnlineReview: true, page: 1, pageSize: 1 },
    }))
    expect(request).toHaveBeenCalledWith('/api/consultations', expect.objectContaining({
      query: { pendingAcceptance: true, page: 1, pageSize: 1 },
    }))

    fireEvent.click(tab(review))
    const pagination = await screen.findByRole('navigation', { name: 'Phân trang yêu cầu tư vấn' })
    fireEvent.click(within(pagination).getByRole('button', { name: 'Trang tiếp theo' }))
    const row = (await screen.findByText('#18', { exact: true })).closest('tr')
    const table = screen.getByRole('table', { name: 'Yêu cầu tư vấn' })
    expect(within(table).getAllByRole('columnheader').map(cell => cell.textContent)).toEqual([
      'Mã yêu cầu', 'Khách hàng', 'Kỹ sư phụ trách', 'Lịch khảo sát', 'Trạng thái', 'Thao tác',
    ])
    expect(within(row).getByText('Báo cáo chờ duyệt')).toBeTruthy()
    expect(screen.queryByRole('combobox', { name: 'Tình trạng lịch' })).toBeNull()
    expect(screen.queryByRole('combobox', { name: 'Lọc trạng thái' })).toBeNull()
    expect(within(row).getByText('Hà Nội')).toBeTruthy()
    expect(within(row).getByText('Kỹ sư phụ trách')).toBeTruthy()
    expect(within(row).queryByText('Kỹ sư gửi báo cáo')).toBeNull()
    expect(badge(review)).toBe('21')
    expect(request).toHaveBeenCalledWith('/api/consultations', expect.objectContaining({
      query: { pendingOnlineReview: true, page: 2 },
    }))

    expect(screen.queryByRole('combobox', { name: 'Thanh toán' })).toBeNull()
    expect(screen.queryByRole('columnheader', { name: 'Thanh toán' })).toBeNull()
    fireEvent.click(tab(acceptance))
    expect(tab(review).getAttribute('aria-selected')).toBe('false')
    expect(badge(review)).toBe('21')
  })
})

it('shows the survey condition instead of the request status and keeps the details link', async () => {
  vi.spyOn(api, 'request').mockResolvedValue({
    items: [{ id: 42, status: 'IN_PROGRESS', schedule: { kind: 'survey', canReassign: true, allowedActions: ['REASSIGN'], scheduledAt: '2026-12-08T02:00:00Z', scheduleCondition: 'AFFECTED' } }],
    pagination: { totalItems: 1, totalPages: 1, pageSize: 20 },
  })
  await useAuth.withImplementation(() => ({ can: () => true }), async () => {
    renderComponent(<MemoryRouter initialEntries={['/app/consultations?condition=OVERDUE']}>
      <ConsultationsPage />
    </MemoryRouter>)
    const row = (await screen.findByText('#42')).closest('tr')
    const cells = within(row).getAllByRole('cell')
    expect(cells).toHaveLength(6)
    expect(cells[4].textContent).toContain('Lịch bị ảnh hưởng')
    expect(row.textContent).not.toContain('Đang xử lý')
    expect(within(row).queryByRole('button', { name: 'Phân công lại' })).toBeNull()
    expect(within(row).getByRole('link', { name: 'Chi tiết' }).getAttribute('href')).toBe('/app/consultations/42')
  })
})

it('distinguishes finished visits, online reports and missing appointments', async () => {
  const items = [
    { id: 2, status: 'IN_PROGRESS', channel: 'ON_SITE', siteVisitAppointmentAt: '2026-12-07T14:00:00Z', siteVisitWorkStatus: 'COMPLETED', onlineReportStatus: 'Approved' },
    { id: 3, status: 'IN_PROGRESS', channel: 'ONLINE', onlineReportStatus: 'Approved' },
    { id: 4, status: 'COMPLETED' }, { id: 5, status: 'CANCELLED' }, { id: 6, status: 'IN_PROGRESS', channel: 'ON_SITE' },
  ]
  vi.spyOn(api, 'request').mockResolvedValue({ items, pagination: { totalItems: 5, totalPages: 1, pageSize: 20 } })
  await useAuth.withImplementation(() => ({ can: () => true }), async () => {
    render(<ConsultationsPage />)
    await screen.findByText('#2')
    const row = id => within(screen.getByText('#' + id).closest('tr'))
    expect(row(2).getByText('21:00 07/12/2026')).toBeTruthy()
    expect(row(2).getByText('Báo cáo đã duyệt')).toBeTruthy()
    expect(row(3).getByText('Trực tuyến')).toBeTruthy()
    expect(row(3).getByText('Báo cáo đã duyệt')).toBeTruthy()
    expect(row(4).getByText('Hoàn thành')).toBeTruthy()
    expect(row(5).getByText('Đã hủy')).toBeTruthy()
    expect(row(6).getByText('Chưa có lịch')).toBeTruthy()
  })
})

it('refreshes inactive admin queue badges through the existing polling interval', async () => {
  vi.useFakeTimers()
  try {
    let reportStatus = 'Draft'
    let awaitingAcceptance = false
    vi.spyOn(api, 'request').mockImplementation(async (_, { query }) => ({
      items: [],
      pagination: {
        totalItems: query.pendingOnlineReview ? Number(reportStatus === 'Pending')
          : query.pendingAcceptance ? Number(awaitingAcceptance) : 0,
        totalPages: 1, pageSize: query.pageSize ?? 20,
      },
    }))
    await useAuth.withImplementation(() => ({ can: () => true }), async () => {
      render(<ConsultationsPage />)
      const review = screen.getByRole('tab', { name: /^Báo cáo chờ duyệt/, selected: false })
      const acceptance = screen.getByRole('tab', { name: /^Chờ tiếp nhận/, selected: false })
      const badge = tab => tab.querySelector('.consultation-list-tab-count')?.textContent
      await act(async () => {})
      expect(badge(review)).toBe('0')
      for (const [status, awaiting] of [['Pending', true], ['Approved', false], ['Pending', true], ['Returned', false]]) {
        reportStatus = status
        awaitingAcceptance = awaiting
        await act(async () => { await vi.advanceTimersByTimeAsync(15000) })
        expect(badge(review)).toBe(status === 'Pending' ? '1' : '0')
        expect(badge(acceptance)).toBe(awaiting ? '1' : '0')
      }
    })
  } finally {
    cleanup()
    vi.useRealTimers()
  }
})

it('shows assigned consultation details to the engineer', async () => {
  const request = vi.spyOn(api, 'request').mockResolvedValue({
    items: [{ id: 42, serviceNeed: 'Sensors', status: 'IN_PROGRESS', createdAt: '2026-10-28T00:00:00Z' }],
    pagination: { totalItems: 1 },
  })
  render(<ConsultationsPage />)
  expect((await screen.findByRole('link', { name: 'Chi tiết', exact: true })).getAttribute('href')).toBe('/app/consultations/42')
  expect(screen.getByRole('heading', { name: 'Công việc tư vấn được giao' })).toBeTruthy()
  const table = screen.getByRole('table', { name: 'Công việc tư vấn được giao' })
  expect(within(table).getAllByRole('columnheader').map(cell => cell.textContent)).toEqual([
    'Mã hồ sơ', 'Khách hàng', 'Dịch vụ quan tâm', 'Ngày yêu cầu', 'Trạng thái', 'Thao tác',
  ])
  expect(within(table).getAllByRole('row')).toHaveLength(2)
  expect(within(table).getByTitle('Sensors').textContent).toBe('Sensors')
  expect(within(table).getByText('—', { exact: true })).toBeTruthy()
  expect(screen.getByText('Đang xử lý')).toBeTruthy()
  expect(request).toHaveBeenCalledTimes(2)
  expect(request).toHaveBeenCalledWith('/api/mf01/schedules',
    expect.objectContaining({ query: { kind: 'survey', condition: '', needsAction: undefined, page: 1, pageSize: 1 } }))
  expect(request).toHaveBeenCalledWith('/api/consultations', expect.objectContaining({ query: { inbox: false, page: 1 } }))
})

it('keeps the AE table headers when there are no assigned jobs', async () => {
  vi.spyOn(api, 'request').mockResolvedValue({ items: [], pagination: { totalItems: 0, totalPages: 1, pageSize: 20 } })
  render(<ConsultationsPage />)
  expect(await screen.findByText('Chưa có công việc được giao')).toBeTruthy()
  expect(screen.getAllByRole('columnheader')).toHaveLength(6)
  expect(screen.queryByRole('navigation', { name: 'Phân trang yêu cầu tư vấn' })).toBeNull()
})

it('uses the server page once and opens and returns from the existing detail route', async () => {
  const job = { id: 42, engineerId: 4, customerName: 'Khách thử', farmLocation: 'Cần Thơ',
    serviceNeed: 'Cảm biến', status: 'IN_PROGRESS', createdAt: '2026-10-28T00:00:00Z', history: [] }
  const request = vi.spyOn(api, 'request').mockImplementation(async (path, options) => {
    if (path.endsWith('/site-visit')) return { revision: 0, channel: null }
    if (path !== '/api/consultations') return job
    const page = options.query.page
    return {
      items: page === 1 ? Array.from({ length: 20 }, (_, index) => ({ ...job, id: index + 1 })) : [job],
      pagination: { totalItems: 21, totalPages: 2, pageSize: 20 },
    }
  })
  renderComponent(<MemoryRouter initialEntries={['/app/consultations']}><Routes>
    <Route path="/app/consultations" element={<ConsultationsPage />} />
    <Route path="/app/consultations/:id" element={<ConsultationDetailPage />} />
  </Routes></MemoryRouter>)
  await waitFor(() => expect(screen.getAllByRole('row')).toHaveLength(21))
  const pagination = screen.getByRole('navigation', { name: 'Phân trang yêu cầu tư vấn' })
  expect(within(pagination).getByText('1–20 / 21')).toBeTruthy()
  fireEvent.click(within(pagination).getByRole('button', { name: 'Trang tiếp theo' }))
  const link = await screen.findByRole('link', { name: 'Chi tiết', exact: true })
  expect(link.getAttribute('href')).toBe('/app/consultations/42')
  const cells = within(link.closest('tr')).getAllByRole('cell')
  expect(cells.slice(0, 3).map(cell => cell.textContent)).toEqual(['#42', 'Khách thử', 'Cảm biến'])
  expect(cells[3].textContent).toContain('07:00')
  expect(cells[4].textContent).toBe('Đang xử lý')
  expect(within(screen.getByRole('navigation', { name: 'Phân trang yêu cầu tư vấn' })).getByText('21–21 / 21')).toBeTruthy()
  expect(request.mock.calls.filter(([path, options]) => path === '/api/consultations' && options.query.page === 2)).toHaveLength(1)
  fireEvent.click(link)
  fireEvent.click(await screen.findByRole('button', { name: 'Thông tin yêu cầu', exact: true }))
  expect(await screen.findByRole('heading', { name: 'Thông tin khách hàng' })).toBeTruthy()
  fireEvent.click(screen.getByRole('link', { name: /Công việc được giao/ }))
  expect(await screen.findByRole('table', { name: 'Công việc tư vấn được giao' })).toBeTruthy()
})

it('keeps the follow-up form out of the primary consultation workflow', async () => {
  vi.spyOn(api, 'request').mockImplementation(async path => path.endsWith('/site-visit') ? { revision: 0, channel: null } :
    ({ id: 42, engineerId: 4, customerName: 'Khách hàng', phone: '0901234567', farmLocation: 'Can Tho', serviceNeed: 'Sensors', content: 'Monitoring', status: 'IN_PROGRESS', canRequestCancellation: true, history: [] }))
  renderComponent(<MemoryRouter initialEntries={['/app/consultations/42']}><Routes><Route path="/app/consultations/:id" element={<ConsultationDetailPage />} /></Routes></MemoryRouter>)
  fireEvent.click(await screen.findByRole('button', { name: 'Thông tin yêu cầu', exact: true }))
  expect(await screen.findByText('Thao tác khác')).toBeTruthy()
  expect(screen.queryByRole('button', { name: 'Ghi nhận kết quả theo dõi' })).toBeNull()
})

it('lets the engineer respond to their assignment before showing consultation controls', async () => {
  const detail = { id: 42, customerName: 'Khách hàng', farmLocation: 'Vườn điều', engineerId: 4,
    status: 'PENDING_ACCEPTANCE', preferredChannel: 'ONLINE', history: [],
    assignment: { id: 9, responseDeadline: new Date(Date.now() + 300_000).toISOString() } }
  let accepted = false
  let visit = { revision: 0, channel: null, processingVersion: 0 }
  const request = vi.spyOn(api, 'request').mockImplementation(async path => {
    if (path.endsWith('/online-report')) return []
    if (path.endsWith('/assignment-response')) { accepted = true; return null }
    if (path.endsWith('/site-visit')) return visit
    if (path.endsWith('/channel')) return (visit = { ...visit, processingChannel: 'ON_SITE', processingVersion: 1 })
    return accepted ? { ...detail, status: 'IN_PROGRESS' } : detail
  })
  renderComponent(<MemoryRouter initialEntries={['/app/consultations/42?step=assignment']}><Routes><Route path="/app/consultations/:id" element={<ConsultationDetailPage />} /></Routes></MemoryRouter>)
  const accept = await screen.findByRole('button', { name: 'Chấp nhận', exact: true })
  expect(screen.getByText(/Vườn điều/)).toBeTruthy()
  expect(screen.getByRole('button', { name: 'Từ chối', exact: true })).toBeTruthy()
  expect(screen.queryByRole('button', { name: /Lịch sử & Phân công/ })).toBeNull()
  expect(screen.queryByRole('button', { name: 'Hình thức tư vấn' })).toBeNull()
  expect(request.mock.calls.map(([path]) => path)).toEqual(['/api/consultations/42'])
  fireEvent.click(accept)
  fireEvent.click(await screen.findByRole('button', { name: 'Đổi hình thức' }))
  fireEvent.click(screen.getByRole('radio', { name: 'Tư vấn tại vườn' }))
  fireEvent.click(screen.getByRole('button', { name: 'Xác nhận thay đổi' }))
  expect(await screen.findByRole('region', { name: 'Báo cáo chi phí và lịch khảo sát' })).toBeTruthy()
  expect(request).toHaveBeenCalledWith('/api/consultations/42/channel', expect.objectContaining({
    method: 'PUT', body: { channel: 'ON_SITE', expectedRevision: 0, expectedProcessingVersion: 0 },
  }))
  expect(screen.queryByRole('button', { name: /Lịch sử & Phân công/ })).toBeNull()
})

it.each(['NEW', 'IN_PROGRESS'])('assigns an eligible engineer from %s and refreshes the detail', async status => {
  let detail = { id: 42, customerName: 'Lê Minh An', engineerId: status === 'NEW' ? null : 4, status, canAssignNormally: true, history: [] }
  const expectedEngineerId = detail.engineerId
  const request = vi.spyOn(api, 'request').mockImplementation(async path => {
    if (path.endsWith('/site-visit')) return { revision: 0 }
    if (path.endsWith('/assignment-candidates')) return [
      { id: 5, fullName: 'Trần Thị Mai', openCount: 1, capacity: 10 },
      { id: 6, fullName: 'Kỹ sư hết chỗ', openCount: 10, capacity: 10, blockedReason: 'Đã đạt giới hạn' },
      { id: 7, fullName: 'An', openCount: 1, capacity: 10 },
    ]
    if (path.endsWith('/assign')) {
      detail = { ...detail, status: 'PENDING_ACCEPTANCE', engineerId: 5, engineerName: 'Trần Thị Mai',
        assignment: { id: 3, status: 'PENDING_ACCEPTANCE', responseDeadline: new Date(Date.now() + 300_000).toISOString() },
        history: [{ id: 3, action: status === 'NEW' ? 'ASSIGNED' : 'REASSIGNED', assignedEngineerName: 'Trần Thị Mai', createdAt: '2026-10-29T09:27:00Z' }] }
      return null
    }
    return detail
  })
  await useAuth.withImplementation(() => ({ user: { id: 1 }, can: () => true }), async () => {
    renderComponent(<MemoryRouter initialEntries={['/app/consultations/42?step=farm']}><Routes><Route path="/app/consultations/:id" element={<ConsultationDetailPage />} /></Routes></MemoryRouter>)
    expect(await screen.findByRole('button', { name: status === 'NEW' ? 'Phân công AE' : 'Phân công lại AE', exact: true })).toBeTruthy()
    const card = within(await screen.findByRole('region', { name: 'Kỹ sư phụ trách' }))
    const action = status === 'NEW' ? 'Phân công' : 'Phân công lại'
    expect(screen.queryByRole('searchbox')).toBeNull()
    expect(request.mock.calls.some(([path]) => path.endsWith('/assignment-candidates'))).toBe(false)
    const trigger = card.getByRole('button', { name: action, exact: true })
    trigger.focus()
    fireEvent.click(trigger)
    let dialog = within(screen.getByRole('dialog', { name: 'Phân công kỹ sư nông nghiệp' }))
    expect(dialog.getByText('Yêu cầu #42')).toBeTruthy()
    const [first, blocked, last] = await dialog.findAllByRole('radio')
    expect(first.parentElement.textContent).toContain('Trần Thị Mai')
    expect(blocked.parentElement.textContent).toContain('10/10 hồ sơ')
    expect(blocked.parentElement.textContent).toContain('Đã đạt giới hạn')
    expect(blocked.disabled).toBe(true)
    expect(last.parentElement.textContent).toContain('An')
    expect(dialog.getByRole('button', { name: 'Phân công', exact: true }).disabled).toBe(true)
    fireEvent.click(first)
    fireEvent.click(last)
    expect(first.checked).toBe(false)
    expect(last.checked).toBe(true)
    fireEvent.click(dialog.getByRole('button', { name: 'Hủy' }))
    expect(screen.queryByRole('dialog')).toBeNull()
    expect(document.activeElement).toBe(trigger)
    expect(request.mock.calls.some(([path]) => path.endsWith('/assign'))).toBe(false)
    fireEvent.click(trigger)
    dialog = within(screen.getByRole('dialog'))
    fireEvent.change(dialog.getByRole('searchbox'), { target: { value: 'mai' } })
    fireEvent.click(await dialog.findByRole('radio', { name: /Trần Thị Mai/ }))
    expect(dialog.queryAllByRole('radio')).toHaveLength(1)
    fireEvent.click(dialog.getByRole('button', { name: 'Phân công', exact: true }))
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull())
    const updated = within(await screen.findByRole('region', { name: 'Kỹ sư phụ trách' }))
    expect(updated.getByText('Chờ tiếp nhận')).toBeTruthy()
    expect(updated.getByText('Hạn tiếp nhận', { exact: false })).toBeTruthy()
    expect(updated.getByText('Trần Thị Mai')).toBeTruthy()
    expect(request).toHaveBeenCalledWith('/api/consultations/42/assign', {
      method: 'POST', body: { engineerId: 5, expectedEngineerId }, retry: false,
    })
    fireEvent.click(screen.getByRole('button', { name: 'Lịch sử xử lý', exact: true }))
    expect(await screen.findByText(/Kỹ sư được phân công: Trần Thị Mai|Sang: Trần Thị Mai/)).toBeTruthy()
  })
})

it.each([
  ['Phân công đã thay đổi hoặc hồ sơ đã đóng.', 'PENDING_ACCEPTANCE'],
  ['Kỹ sư đã đạt giới hạn công việc.', 'NEW'],
  ['Cần đối soát kết quả giao dịch thanh toán trước khi trả hoặc đóng hồ sơ.', 'IN_PROGRESS'],
])('keeps the assignment dialog open after a server conflict: %s', async (message, newStatus) => {
  let failed = false
  const initialStatus = newStatus === 'IN_PROGRESS' ? 'IN_PROGRESS' : 'NEW'
  const request = vi.spyOn(api, 'request').mockImplementation(async path => {
    if (path.endsWith('/site-visit')) return { revision: 0 }
    if (path.endsWith('/assignment-candidates')) return [{ id: 5, fullName: 'Trần Thị Mai',
      openCount: failed && newStatus === 'NEW' ? 10 : 1, capacity: 10,
      blockedReason: failed && newStatus === 'NEW' ? 'Đã đạt giới hạn công việc' : null }]
    if (path.endsWith('/assign')) {
      failed = true
      throw Object.assign(new Error(message), { status: 409 })
    }
    return { id: 42, engineerId: initialStatus === 'IN_PROGRESS' ? 4 : failed && newStatus === 'PENDING_ACCEPTANCE' ? 9 : null,
      customerName: 'Khách hàng', status: failed ? newStatus : initialStatus, canAssignNormally: true, history: [] }
  })
  await useAuth.withImplementation(() => ({ user: { id: 1 }, can: () => true }), async () => {
    renderComponent(<MemoryRouter initialEntries={['/app/consultations/42']}><Routes><Route path="/app/consultations/:id" element={<ConsultationDetailPage />} /></Routes></MemoryRouter>)
    expect(await screen.findByRole('button', { name: initialStatus === 'NEW' ? 'Phân công AE' : 'Phân công lại AE', exact: true })).toBeTruthy()
    fireEvent.click(await screen.findByRole('button', { name: initialStatus === 'NEW' ? 'Phân công' : 'Phân công lại', exact: true }))
    const dialog = within(screen.getByRole('dialog'))
    fireEvent.click(await dialog.findByRole('radio'))
    fireEvent.click(dialog.getByRole('button', { name: 'Phân công', exact: true }))
    expect(await dialog.findByRole('alert')).toHaveProperty('textContent', message)
    await waitFor(() => {
      expect(request.mock.calls.filter(([path]) => path.endsWith('/assignment-candidates'))).toHaveLength(2)
      expect(request.mock.calls.filter(([path]) => path === '/api/consultations/42')).toHaveLength(2)
    })
    expect(request.mock.calls.filter(([path]) => path.endsWith('/assign'))).toHaveLength(1)
    expect(dialog.getByRole('button', { name: 'Phân công', exact: true }).disabled).toBe(true)
    if (newStatus !== 'IN_PROGRESS') expect((await dialog.findByRole('radio')).disabled).toBe(true)
  })
})

it('locks an overdue acceptance and refreshes the detail', async () => {
  vi.mocked(useAuth).mockReturnValue({ user: { id: 4 }, can: permission => permission === 'consultations.manage' })
  const detail = { id: 42, customerName: 'Khách hàng', engineerId: 4, status: 'PENDING_ACCEPTANCE', history: [],
    assignment: { id: 9, responseDeadline: new Date(Date.now() - 1000).toISOString() } }
  const request = vi.spyOn(api, 'request').mockResolvedValue(detail)
  renderComponent(<MemoryRouter initialEntries={['/app/consultations/42']}><Routes><Route path="/app/consultations/:id" element={<ConsultationDetailPage />} /></Routes></MemoryRouter>)
  const accept = await screen.findByRole('button', { name: 'Chấp nhận' })
  expect(accept.disabled).toBe(true)
  expect(screen.getByRole('button', { name: 'Từ chối' }).disabled).toBe(true)
  fireEvent.click(accept)
  await waitFor(() => expect(request).toHaveBeenCalledTimes(2))
  expect(request.mock.calls.every(([path]) => path === '/api/consultations/42')).toBe(true)
})

it('renders pending reports read-only and prefills the returned revision', () => {
  const current = { channel: 'ON_SITE', revision: 2, officeCode: 'A', distanceKm: 15.5,
    gardenAddress: 'Vườn A', mapsUrl: 'https://maps.app.goo.gl/Visit123', proposedAt: '2030-01-01T05:00:00Z',
    changeReason: 'Khách muốn khảo sát', visitNotes: 'Hẹn gặp ở cổng vườn', amountVnd: 200000, paymentStatus: 'UNPAID' }
  vi.spyOn(api, 'request').mockResolvedValue({ status: 'CALCULATED', amountVnd: 200000 })
  const panel = reviewStatus => <SiteVisitPanel consultationId={8} editable preferredChannel="ONLINE" requiresPayOs
    visit={{ revision: 2, channel: 'ONLINE', offices: [{ code: 'A', label: 'Trụ sở A' }], current: { ...current, reviewStatus, reviewReason: 'Kiểm tra địa chỉ' } }} />
  const { rerender } = render(panel('PENDING'))
  expect(screen.getByText(/Chờ quản trị viên duyệt/)).toBeTruthy()
  expect(screen.queryByLabelText('Hình thức tư vấn thực tế')).toBeNull()
  expect(screen.queryByRole('button', { name: 'Tạo liên kết thanh toán PayOS' })).toBeNull()
  rerender(panel('RETURNED'))
  expect(screen.getByText('Kiểm tra địa chỉ')).toBeTruthy()
  for (const [label, value] of [['Trụ sở xuất phát', 'A'], ['Điểm đến (B)', 'Vườn A'],
      [/Ghi chú địa chỉ cụ thể/, current.visitNotes],
    [/Ngày giờ tư vấn tại vườn dự kiến/, '2030-01-01T12:00'],
    [/Lý do chuyển sang tư vấn tại vườn/, current.changeReason]]) expect(screen.getByLabelText(label).value).toBe(value)
})

it.each([
  ['CALCULATED', 0, '0 đ'],
  ['CALCULATED', 395000, '395.000 đ'],
  ['PRICING_NOT_CONFIGURED', null, 'Chưa cấu hình trụ sở để tính phí'],
])('uses server preview %s and keeps inputs on errors', async (status, amountVnd, label) => {
  const request = vi.spyOn(api, 'request').mockImplementation(async path => {
    if (path.endsWith('fee-preview')) return { status, amountVnd, quoteId: 'test-quote', distanceKm: 165,
      pricingVersion: 'test-version', drivingDurationSeconds: 32400, route: { returnDurationSeconds: 36000 } }
    throw new Error('Change requires a fresh preview')
  })
  render(<SiteVisitPanel consultationId={8} editable visit={{
    revision: 0, channel: 'ON_SITE', tariff: { version: 'test-version' },
    offices: [{ code: 'A', label: 'Trụ sở 1', coordinates: { latitude: 10.2, longitude: 106.2 } }],
  }} />)
  fireEvent.change(screen.getByLabelText('Trụ sở xuất phát'), {target:{value:'A'}})
  fireEvent.click(screen.getByRole('button', { name: 'Xác nhận điểm B' }))
  await screen.findByText(label)
  const button = screen.getByRole('button',{name:'Gửi báo cáo'})
  if (status === 'PRICING_NOT_CONFIGURED') { expect(button.disabled).toBe(true); return }
  const destination = screen.getByLabelText('Điểm đến (B)')
  expect(destination.value).toBe('')
  expect(screen.getByText('Địa chỉ gần đúng: Khu vực khảo sát')).toBeTruthy()
  fireEvent.click(screen.getByRole('button', { name: 'Dùng gợi ý' }))
  expect(destination.value).toBe('Khu vực khảo sát')
  fireEvent.change(destination, { target: { value: 'Cổng vườn, Khu vực khảo sát' } })
  fireEvent.change(screen.getByLabelText(/Ghi chú địa chỉ cụ thể/), { target: { value: 'Gọi trước khi đến' } })
  fireEvent.change(screen.getByLabelText(/Ngày giờ tư vấn tại vườn dự kiến/), {target:{value:'2030-01-01T12:00'}})
  const hours = screen.getByLabelText('Thời gian chuẩn bị và dự phòng (giờ)')
  expect(hours.value).toBe('')
  fireEvent.change(hours, { target: { value: '2.5' } })
  fireEvent.change(screen.getByLabelText('Số giờ'), { target: { value: '3' } })
  expect(screen.queryByRole('textbox', { name: 'Lý do thời gian chuẩn bị' })).toBeNull()
  expect(button.disabled).toBe(false)
  expect(screen.getByText(amountVnd === 0 ? 'Bắt đầu chuẩn bị dự kiến' : 'Hạn thanh toán dự kiến')).toBeTruthy()
  expect(screen.getByText(/00:30:00.*1\/1\/2030/)).toBeTruthy()
  expect(request.mock.calls.filter(([path]) => path.endsWith('fee-preview'))).toHaveLength(1)
  fireEvent.click(button)
  await screen.findByText('Change requires a fresh preview')
  expect(hours.value).toBe('2.5')
  expect(request).toHaveBeenCalledWith('/api/consultations/8/site-visit/proposals',expect.objectContaining({
    body:expect.objectContaining({pricingVersion:'test-version',expectedRevision:0,quoteId:'test-quote',preparationHours:2.5,surveyDurationMinutes:180,
      gardenAddress: 'Cổng vườn, Khu vực khảo sát', visitNotes: 'Gọi trước khi đến',
      destination: { latitude: 10.3, longitude: 106.3 }})
  }))
  const submitted = request.mock.calls.find(([path]) => path.endsWith('/proposals'))
  expect(submitted[1].body).not.toHaveProperty('preparationReason')
})

it('shows rejected engineers and sends one manual replacement with the snapshot and reason', async () => {
  const detail = {
    id: 42, customerName: 'Khách hàng', engineerId: 4, engineerName: 'Kỹ sư hiện tại',
    status: 'PENDING_ACCEPTANCE', canAssignNormally: true, canReplacePendingAssignment: true, history: [],
    assignment: { id: 9, status: 'PENDING_ACCEPTANCE', responseDeadline: new Date(Date.now() + 300_000).toISOString() },
  }
  let finish
  const response = new Promise(resolve => { finish = resolve })
  const request = vi.spyOn(api, 'request').mockImplementation(async path => {
    if (path.endsWith('/site-visit')) return { revision: 0 }
    if (path.endsWith('/assignment-candidates')) return [
      { id: 5, fullName: 'Trần Thị Mai', openCount: 0, capacity: 10, canAssign: false,
        availability: 'REJECTED', rejectionReason: 'Không thể bố trí lịch' },
      { id: 6, fullName: 'Nguyễn Văn An', openCount: 1, capacity: 10, canAssign: true, availability: 'AVAILABLE' },
    ]
    if (path.endsWith('/assign')) return response
    return detail
  })
  await useAuth.withImplementation(() => ({ user: { id: 1 }, can: () => true }), async () => {
    renderComponent(<MemoryRouter initialEntries={['/app/consultations/42']}><Routes><Route path="/app/consultations/:id" element={<ConsultationDetailPage />} /></Routes></MemoryRouter>)
    fireEvent.click(await screen.findByRole('button', { name: 'Phân công lại' }))
    const dialog = within(screen.getByRole('dialog'))
    expect((await dialog.findByRole('radio', { name: /Trần Thị Mai/ })).disabled).toBe(true)
    expect(dialog.getByText('Lý do từ chối: Không thể bố trí lịch')).toBeTruthy()
    fireEvent.click(dialog.getByRole('radio', { name: /Nguyễn Văn An/ }))
    const submit = dialog.getByRole('button', { name: 'Phân công', exact: true })
    expect(submit.disabled).toBe(true)
    fireEvent.change(dialog.getByRole('textbox', { name: 'Lý do phân công lại' }), { target: { value: '  Đổi lịch  ' } })
    fireEvent.click(submit)
    fireEvent.click(submit)
    expect(request.mock.calls.filter(([path]) => path.endsWith('/assign'))).toHaveLength(1)
    expect(request).toHaveBeenCalledWith('/api/consultations/42/assign', {
      method: 'POST', retry: false,
      body: { engineerId: 6, expectedEngineerId: 4, expectedAssignmentId: 9, replacementReason: 'Đổi lịch' },
    })
    finish(null)
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull())
  })
})

it.each([
  ['WAITING_DEPOSIT', 'PENDING', 'Chờ thanh toán', 'Đặt cọc'],
  ['WAITING_DEPOSIT', 'CREATING', 'Đang tạo liên kết', 'Đặt cọc'],
  ['WAITING_DEPOSIT', 'FAILED', 'Tạo liên kết thất bại', 'Đặt cọc'],
  ['WAITING_DEPOSIT', 'RECONCILIATION_REQUIRED', 'Cần đối soát', 'Đặt cọc'],
  ['WAITING_CUSTOMER_RESPONSE', 'EXPIRED', 'Chờ phản hồi khách hàng', 'Đặt cọc'],
  ['DEPOSIT_CONFIRMED', 'SUCCEEDED', 'Đã thanh toán', 'Hồ sơ lắp đặt'],
  ['CANCELLED', 'CANCELLED', 'Đã hủy phương án', null],
])('shows the Admin rental phase and snapshot for %s / %s', async (status, paymentStatus, label, phase) => {
  const path = '/api/consultations/42'
  const holdStatus = phase === 'Hồ sơ lắp đặt' ? 'Confirmed' : phase === null || status === 'WAITING_CUSTOMER_RESPONSE' ? 'Released' : 'Temporary'
  const row = { id: 42, status: phase ? 'IN_PROGRESS' : 'CANCELLED', customerName: 'Khách thử',
    onlineReportStatus: 'APPROVED', history: [{ id: 1, action: 'PROPOSAL_CREATED', status: 'IN_PROGRESS' }] }
  vi.spyOn(api, 'request').mockImplementation(async url => {
    if (url === path) return row
    if (url === path + '/site-visit') return { channel: 'ONLINE' }
    if (url === path + '/proposals') return { items: [{ id: 7, status }] }
    if (url === path + '/proposals/7') return { id: 7, consultationId: 42, status, sourceReportId: 1, zones: [],
      depositOverview: { paymentStatus, holdStatus, rateBps: 3000, rentalVnd: 165000, cropFlexFeeVnd: 16500,
        depositVnd: 49500, initialPaymentVnd: 66000, remainingVnd: 115500 } }
    if (url === '/api/installation-dossiers/7/paid') throw Object.assign(new Error('Chưa có hồ sơ lắp đặt'), { status: 404 })
    return { items: [] }
  })
  await useAuth.withImplementation(() => ({ can: () => true, user: { id: 5 } }), async () => {
    renderComponent(<MemoryRouter initialEntries={['/app/consultations/42']}><Routes>
      <Route path="/app/consultations/:id" element={<ConsultationDetailPage />} />
    </Routes></MemoryRouter>)
    fireEvent.click(await screen.findByRole('button', { name: 'Phương án tư vấn', exact: true }))
    const summary = (await screen.findByRole('heading', { name: 'Tóm tắt đặt cọc thuê thiết bị' })).closest('section')
    expect(within(summary).getByText(label)).toBeTruthy()
    for (const value of ['165.000', '16.500', '49.500', '66.000', '115.500'])
      expect(within(summary).getByText(text => text.replace(/\s/g, '') === `${value}VNĐ`)).toBeTruthy()
    expect(within(summary).getByText('30%')).toBeTruthy()
    expect(within(summary).getByRole('link', { name: 'Chi tiết thanh toán' }).getAttribute('href')).toBe('/app/payments/rental-deposits/42/7')
    fireEvent.click(screen.getByRole('button', { name: 'Tổng quan hồ sơ', exact: true }))
    const progress = screen.getByRole('list', { name: 'Tiến độ tư vấn' })
    expect(progress.children).toHaveLength(6)
    expect(progress.querySelector('[aria-current="step"]')?.textContent ?? null).toEqual(phase ? expect.stringContaining(phase) : null)
    expect(progress.children[4].dataset.state === 'complete').toBe(paymentStatus === 'SUCCEEDED')
    fireEvent.click(screen.getByRole('button', { name: 'Lịch sử xử lý', exact: true }))
    expect(screen.getByRole('region', { name: 'Lịch sử xử lý' })).toBeTruthy()
  })
})
it('keeps payment data out of the consultation list and preserves server pagination', async () => {
  const request = vi.spyOn(api, 'request').mockImplementation(async (_, { query }) => ({
    items: query.inbox ? [] : [
      { id: 8, status: 'NEW', channel: 'ONLINE' },
      { id: 9, status: 'IN_PROGRESS', channel: 'ON_SITE', siteVisitPaymentStatus: 'FREE' },
      { id: 10, status: 'COMPLETED', channel: 'ON_SITE', siteVisitPaymentStatus: 'SUCCEEDED', rentalPaymentStatus: 'PENDING' },
      { id: 11, status: 'CANCELLED', channel: 'ON_SITE', siteVisitPaymentStatus: 'SUCCEEDED', rentalPaymentStatus: 'SUPERSEDED', rentalAdjustmentStatus: 'WAITING_RETURN' },
    ],
    pagination: { totalItems: 30, totalPages: 2, pageSize: 20 },
  }))
  await useAuth.withImplementation(() => ({ can: () => true }), async () => {
    render(<ConsultationsPage />)
    expect(await screen.findByRole('heading', { name: 'Quản lý yêu cầu tư vấn' })).toBeTruthy()
    expect(screen.queryByText(/Phí tư vấn:|Đặt cọc:|Chưa phát sinh/)).toBeNull()
    expect(screen.queryByRole('combobox', { name: 'Thanh toán' })).toBeNull()
    expect(screen.queryByRole('columnheader', { name: 'Thanh toán' })).toBeNull()
    expect(new Set(request.mock.calls.map(([url]) => url))).toEqual(new Set(['/api/consultations', '/api/mf01/schedules']))
    expect(request).toHaveBeenCalledWith('/api/mf01/schedules',
      expect.objectContaining({ query: expect.objectContaining({ kind: 'survey', pageSize: 1 }) }))
    expect(request.mock.calls.every(([, options]) => options.query?.payment === undefined)).toBe(true)
    fireEvent.click(screen.getByRole('button', { name: 'Trang tiếp theo' }))
    await waitFor(() => expect(request).toHaveBeenLastCalledWith('/api/consultations',
      expect.objectContaining({ query: { inbox: false, page: 2 } })))
  })
})

it('applies and clears Admin search through the server list query without changing the queue', async () => {
  const request = vi.spyOn(api, 'request').mockResolvedValue({
    items: [], pagination: { totalItems: 0, totalPages: 1, pageSize: 20 },
  })
  await useAuth.withImplementation(() => ({ can: () => true }), async () => {
    renderComponent(<MemoryRouter initialEntries={['/app/consultations?queue=pending&page=3&search=old']}>
      <Routes><Route path="/app/consultations" element={<ConsultationsPage />} /></Routes>
    </MemoryRouter>)
    const search = await screen.findByRole('searchbox', { name: /Tìm kiếm mã yêu cầu/ })
    fireEvent.change(search, { target: { value: '  cảm biến  ' } })
    fireEvent.keyDown(search, { key: 'Enter', code: 'Enter', charCode: 13 })
    await waitFor(() => expect(request).toHaveBeenLastCalledWith('/api/consultations', expect.objectContaining({
      query: { pendingAcceptance: true, page: 1, search: 'cảm biến' },
    })))
    fireEvent.change(search, { target: { value: '' } })
    await waitFor(() => expect(request).toHaveBeenLastCalledWith('/api/consultations', expect.objectContaining({
      query: { pendingAcceptance: true, page: 1 },
    })))
    expect(screen.getByRole('tab', { name: /^Chờ tiếp nhận/, selected: true })).toBeTruthy()
  })
})

it.each([true, false])('shows survey contact and respects the reassignment guard (%s)', async canReassign => {
  const schedule = { kind: 'survey', canReassign, scheduleWarnings: canReassign ? ['REASSIGN_TO_RESCHEDULE'] : [], scheduleCondition: 'AFFECTED',
    allowedActions: canReassign ? ['REQUEST_RESCHEDULE', 'REASSIGN'] : ['REQUEST_RESCHEDULE'],
    blockedReasons: canReassign ? [] : ['NEW_TIME_REQUIRED_FOR_REASSIGNMENT'] }
  vi.spyOn(api, 'request').mockResolvedValue({ id: 42, status: 'IN_PROGRESS', engineerId: 4, history: [], canAssignNormally: true, schedule })
  await useAuth.withImplementation(() => ({ user: { id: 1 }, can: () => true }), async () => {
    renderComponent(<MemoryRouter initialEntries={['/app/consultations/42']}><Routes><Route path="/app/consultations/:id" element={<ConsultationDetailPage />} /></Routes></MemoryRouter>)
    const panel = within(await screen.findByRole('region', { name: 'Điều phối lịch hẹn' }))
    expect(panel.getByRole('button', { name: 'Yêu cầu liên hệ khách' })).toBeTruthy()
    const assign = panel.getByRole('button', { name: 'Phân công lại' })
    expect(assign.disabled).toBe(!canReassign)
    if (canReassign) {
      api.request.mockResolvedValue([{ id: 4, fullName: 'Kỹ sư hiện tại', canAssign: false }])
      fireEvent.click(assign)
      expect(await screen.findByText(/Chưa có kỹ sư khác đủ điều kiện/)).toBeTruthy()
      expect(await screen.findByText(/Giờ xuất phát đã qua/)).toBeTruthy()
      expect(screen.queryByLabelText(/Chuẩn bị của người mới/)).toBeNull()
    }
  })
})

it('shows one AE status with a date or online context for each survey', async () => {
  const items = [
    { id: 1, displayStatus: 'AFFECTED', schedule: { scheduleCondition: 'AFFECTED' } },
    { id: 2, displayStatus: 'Approved', siteVisitAppointmentAt: '2026-12-07T14:00:00Z' },
    { id: 3, displayStatus: 'Approved', channel: 'ONLINE' },
    { id: 4, displayStatus: 'IN_PROGRESS', status: 'IN_PROGRESS' },
  ]
  vi.spyOn(api, 'request').mockResolvedValue({ items })
  render(<ConsultationsPage />)
  expect(await screen.findByText('Lịch bị ảnh hưởng')).toBeTruthy()
  expect(screen.queryByRole('columnheader', { name: 'Lịch khảo sát' })).toBeNull()
  expect(screen.getAllByText('Đã hoàn thành')).toHaveLength(2)
  expect(screen.getByText('Đang xử lý').closest('[data-tone]').dataset.tone).toBe('info')
  expect(screen.getByText('21:00 07/12/2026')).toBeTruthy()
  expect(screen.getByText('Trực tuyến')).toBeTruthy()
})

it.each([true, false])('offers only permitted actions and opens the matching reason dialog (cancel: %s)', async cancel => {
  const row = { id: 42, engineerId: 4, customerName: 'Khách hàng', status: 'IN_PROGRESS',
    canRequestReturn: true, canRequestCancellation: cancel, history: [] }
  vi.spyOn(api, 'request').mockImplementation(async path => path.endsWith('/site-visit') ? { revision: 0, channel: null } : row)
  renderComponent(<MemoryRouter initialEntries={['/app/consultations/42']}><Routes>
    <Route path="/app/consultations/:id" element={<ConsultationDetailPage />} />
  </Routes></MemoryRouter>)
  fireEvent.click(await screen.findByText('Thao tác khác'))
  const items = await screen.findAllByRole('menuitem')
  expect(items.map(item => item.textContent)).toEqual(cancel
    ? ['Yêu cầu trả hồ sơ', 'Yêu cầu kết thúc tư vấn'] : ['Yêu cầu trả hồ sơ'])
  fireEvent.click(items.at(-1))
  const dialog = within(await screen.findByRole('dialog'))
  const reason = dialog.getByRole('textbox', { name: cancel ? /Lý do kết thúc/ : /Lý do xin trả/ })
  expect(dialog.getByText('Gửi yêu cầu').disabled).toBe(true)
  fireEvent.change(reason, { target: { value: 'Có lý do' } })
  expect(dialog.getByText('Gửi yêu cầu').disabled).toBe(false)
})

it('blocks an overdue survey approval but allows returning the report with a reason', () => {
  const current = { channel: 'ON_SITE', revision: 2, officeCode: 'A', distanceKm: 15.5,
    gardenAddress: 'Vườn A', proposedAt: new Date(Date.now() + 600000).toISOString(),
    workStartAt: new Date(Date.now() - 60000).toISOString(), amountVnd: 200000,
    paymentStatus: 'UNPAID', reviewStatus: 'PENDING' }
  const request = vi.spyOn(api, 'request').mockResolvedValue(null)
  render(<SiteVisitPanel consultationId={8} admin visit={{ revision: 2, channel: 'ON_SITE', current, offices: [] }} />)
  expect(screen.getByText('Quá hạn phê duyệt')).toBeTruthy()
  expect(screen.getByRole('button', { name: 'Duyệt báo giá' }).disabled).toBe(true)
  fireEvent.click(screen.getByRole('button', { name: 'Trả lại báo cáo' }))
  const dialog = within(screen.getByRole('dialog'))
  expect(dialog.getByRole('button', { name: 'Xác nhận' }).disabled).toBe(true)
  fireEvent.change(dialog.getByLabelText('Lý do trả lại'), { target: { value: 'Cần hẹn lại với khách' } })
  fireEvent.click(dialog.getByRole('button', { name: 'Xác nhận' }))
  expect(request).toHaveBeenCalledWith('/api/consultations/8/site-visit/review',
    expect.objectContaining({ body: expect.objectContaining({ decision: 'RETURN', reason: 'Cần hẹn lại với khách' }) }))
})
