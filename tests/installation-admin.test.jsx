import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen, within } from '@testing-library/react'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import AppSidebar from '../src/app/layouts/AppSidebar'
import InstallationRequestsPage, { InstallationRequestDetailPage, PaidInstallationRequestPage } from '../src/features/installations/pages/InstallationRequestsPage'
import InstallationJobsPage from '../src/features/installations/pages/InstallationJobsPage'
import InstallationAcceptancePage from '../src/features/installations/pages/InstallationAcceptancePage'
import { InstallationReportAdminDetailPage, InstallationReportsAdminPage, InstallationAcceptanceAdminListPage } from '../src/features/installations/pages/InstallationAdminPages'
import { getNavigationForRole } from '../src/app/config/navigation'
import { ROLES } from '../src/app/config/roles'
import { api } from '../src/shared/api'

vi.mock('../src/app/providers/AuthContext', () => ({ useAuth: () => ({ activeRole: ROLES.ADMINISTRATOR, can: () => true }) }))
vi.mock('../src/features/installations/components/InstallationFieldWork', async importOriginal => ({
  ...await importOriginal(),
  default: () => null,
  FieldReportContent: ({ data }) => <p>{data.report.notes}</p>,
}))

beforeEach(() => {
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} })
  HTMLDialogElement.prototype.showModal = function () { this.setAttribute('open', '') }
  HTMLDialogElement.prototype.close = function () { this.removeAttribute('open') }
})
afterEach(() => { cleanup(); vi.unstubAllGlobals(); vi.restoreAllMocks() })
const page = items => ({ items, pagination: { totalItems: 40, totalPages: 2, pageSize: 20 } })

function show(path) {
  render(<MemoryRouter initialEntries={[path]}><Routes>
    <Route path="/app/installation-requests" element={<InstallationRequestsPage />} />
    <Route path="/app/installation-requests/:requestId" element={<InstallationRequestDetailPage />} />
    <Route path="/app/installation-requests/proposals/:proposalId" element={<PaidInstallationRequestPage />} />
    <Route path="/app/installation-jobs" element={<InstallationJobsPage />} />
    <Route path="/app/installation-reports" element={<InstallationReportsAdminPage />} />
    <Route path="/app/installation-reports/:jobId/:reportId" element={<InstallationReportAdminDetailPage />} />
    <Route path="/app/installation-acceptances" element={<InstallationAcceptanceAdminListPage />} />
    <Route path="/app/installation-acceptances/:jobId" element={<InstallationAcceptancePage adminList />} />
  </Routes></MemoryRouter>)
}

it('opens one Admin disclosure and highlights the old acceptance deep link', () => {
  render(<MemoryRouter initialEntries={['/app/installation-jobs/17/acceptance?round=3']}><AppSidebar /></MemoryRouter>)
  const details = screen.getByText('Quản lý lắp đặt').closest('details')
  expect(details.open).toBe(true)
  expect(within(details).getAllByRole('link')).toHaveLength(4)
  expect(within(details).getByRole('link', { name: 'Nghiệm thu' }).getAttribute('aria-current')).toBe('page')
  expect(screen.getAllByRole('link', { name: 'Yêu cầu lắp đặt' })).toHaveLength(1)
  const summary = details.querySelector('summary')
  summary.click()
  expect(details.open).toBe(false)
  summary.click()
  expect(details.open).toBe(true)
  for (const role of [ROLES.TECHNICIAN, ROLES.FARM_OWNER, ROLES.AGRICULTURAL_ENGINEER]) {
    expect(getNavigationForRole(role).some(item => item.section || item.path === '/app/installation-reports')).toBe(false)
  }
})

it('opens the real proposal ID, confirms with B07 and keeps the list position', async () => {
  const request = vi.spyOn(api, 'request').mockImplementation(async (path, options) => {
    if (path === '/api/admin/installation-requests') return page([{ proposalId: 7, requestId: null, status: 'WAITING_CONFIRMATION' }])
    if (path.endsWith('/confirm-paid')) return { installationRequestId: 12 }
    if (path.endsWith('/paid')) return { status: 'WAITING_CONFIRMATION', revision: 4, accountStatus: 'NEW',
      customerName: 'Chủ trại', survey: { farmName: 'Vườn', zones: [] }, zones: [], payment: { amountPaidVnd: 66000 } }
    if (path === '/api/installation-requests/12') return { id: 12, status: 'APPROVED', lines: [], requiresAcceptance: true }
    if (path === '/api/electronic-rentals/assignment/12') return { canAssign: false }
    throw new Error('Unexpected ' + path + ' ' + options?.method)
  })
  const list = '/app/installation-requests?search=Vườn&group=PENDING&page=2'
  show(list)
  expect(within(screen.getByLabelText('Trạng thái')).getAllByRole('option')).toHaveLength(4)
  fireEvent.click(await screen.findByRole('link', { name: 'Xem chi tiết phương án #7' }))
  fireEvent.click(await screen.findByRole('button', { name: 'Xác nhận hồ sơ lắp đặt' }))
  fireEvent.click(within(await screen.findByRole('dialog')).getByRole('button', { name: 'Xác nhận hồ sơ', exact: true }))
  await screen.findByRole('heading', { name: 'Chi tiết yêu cầu #12' })
  expect(request).toHaveBeenCalledWith('/api/installation-dossiers/7/confirm-paid',
    { method: 'POST', retry: false, body: { expectedRevision: 4 } })
  const back = screen.getByRole('link', { name: 'Yêu cầu lắp đặt' })
  expect(back.getAttribute('href')).toContain('group=PENDING&page=2')
  fireEvent.click(back)
  await screen.findByLabelText('Trạng thái')
  expect(request).toHaveBeenCalledWith('/api/admin/installation-requests',
    expect.objectContaining({ query: { page: 2, status: 'PENDING', search: 'Vườn' } }))
})

it('requests an Admin job group with page reset', async () => {
  const request = vi.spyOn(api, 'request').mockResolvedValue(page([]))
  show('/app/installation-jobs?search=ABC&group=IN_FLIGHT&page=2')
  const filter = screen.getByLabelText('Trạng thái')
  expect(within(filter).getAllByRole('option')).toHaveLength(4)
  fireEvent.change(filter, { target: { value: 'NEEDS_ACTION' } })
  await vi.waitFor(() => expect(request).toHaveBeenLastCalledWith('/api/installation-jobs', expect.objectContaining({
    query: { page: 1, search: 'ABC', status: undefined, statusGroup: 'NEEDS_ACTION' },
  })))
})

it('loads the selected field snapshot and retains the report list filters', async () => {
  const request = vi.spyOn(api, 'request').mockImplementation(async path => {
    if (path === '/api/admin/installation-reports') return page([{ id: 9, jobId: 3, tripId: 2, revision: 4, approved: null }])
    if (path === '/api/admin/installation-reports/3/9') return { tripId: 2 }
    if (path.endsWith('/field-work/reports/review')) return null
    if (path.endsWith('/field-work/reports/9')) return { report: { id: 9, revision: 4, status: 'PENDING', complete: true, notes: 'Snapshot đã gửi' } }
    if (path.endsWith('/field-work')) return { status: 'REPORT_SUBMITTED', revision: 7, canReview: true, reports: [{ id: 9, revision: 4 }] }
    throw new Error('Unexpected ' + path)
  })
  show('/app/installation-reports?search=V&status=PENDING&page=2')
  expect(within(screen.getByLabelText('Trạng thái')).getAllByRole('option')).toHaveLength(4)
  fireEvent.click(await screen.findByRole('link', { name: 'Xem chi tiết' }))
  expect(await screen.findByText('Snapshot đã gửi')).toBeTruthy()
  expect(request.mock.calls.some(([path]) => path === '/api/installation-jobs/3/reports/9')).toBe(false)
  expect(screen.getByRole('link', { name: 'Báo cáo lắp đặt' }).getAttribute('href')).toBe('/app/installation-reports?search=V&status=PENDING&page=2')
  fireEvent.click(screen.getByRole('button', { name: 'Yêu cầu chỉnh sửa' }))
  expect(screen.getByRole('button', { name: 'Xác nhận' }).disabled).toBe(true)
  fireEvent.change(screen.getByLabelText('Lý do yêu cầu chỉnh sửa'), { target: { value: 'Kiểm tra lại' } })
  fireEvent.click(screen.getByRole('button', { name: 'Hủy' }))
  fireEvent.click(screen.getByRole('button', { name: 'Duyệt kỹ thuật' }))
  expect(screen.queryByLabelText('Ghi chú xử lý')).toBeNull()
  expect(await screen.findByText('Đã duyệt báo cáo.')).toBeTruthy()
  expect(request).toHaveBeenCalledWith('/api/installation-jobs/3/field-work/reports/review', expect.objectContaining({
    method: 'POST', body: { reportId: 9, expectedRevision: 7, accept: true, reason: '' },
  }))
})

it('routes historical report versions to the legacy detail API', async () => {
  const request = vi.spyOn(api, 'request').mockImplementation(async path => {
    if (path === '/api/admin/installation-reports/3/9') return { tripId: null }
    if (path === '/api/installation-jobs/3') return { id: 3, revision: 7, status: 'OWNER_CONFIRMED' }
    if (path.endsWith('/reports/9')) return { id: 9, revision: 3, notes: 'Bàn giao lịch sử', devices: [] }
    if (path.endsWith('/reports')) return page([{ id: 9, revision: 3 }])
    throw new Error('Unexpected ' + path)
  })
  show('/app/installation-reports/3/9?status=APPROVED')
  expect(await screen.findByText('Bàn giao lịch sử')).toBeTruthy()
  expect(request.mock.calls.some(([path]) => path.includes('/field-work'))).toBe(false)
})

it('opens exactly the acceptance round from the Admin list without offering confirmation', async () => {
  const request = vi.spyOn(api, 'request').mockResolvedValue(page([{ id: 8, jobId: 3, outcome: 'Disputed', reportRevision: 7 }]))
  const get = vi.spyOn(api, 'get').mockResolvedValue({ canDecide: false, canResolve: true, jobRevision: 12, requirements: [], devices: [], zones: [],
    round: { id: 8, outcome: 'Disputed', reportRevision: 7, serialIds: [] }, history: [{ id: 8, outcome: 'Disputed' }],
    installationImages: [], complaintImages: [] })
  show('/app/installation-acceptances?status=Disputed&page=2')
  expect(screen.queryByRole('columnheader', { name: 'Xử lý phản ánh' })).toBeNull()
  expect(within(screen.getByLabelText('Trạng thái')).getAllByRole('option')).toHaveLength(4)
  fireEvent.click(await screen.findByRole('link', { name: 'Xem chi tiết' }))
  expect(await screen.findByRole('button', { name: 'Xử lý phản ánh' })).toBeTruthy()
  expect(screen.queryByRole('button', { name: 'Xác nhận nghiệm thu' })).toBeNull()
  expect(get).toHaveBeenCalledWith('/api/installation-acceptances/3', { roundId: '8' }, expect.anything())
  expect(screen.getByRole('link', { name: 'Nghiệm thu' }).getAttribute('href')).toBe('/app/installation-acceptances?status=Disputed&page=2')
  fireEvent.click(screen.getByRole('button', { name: 'Xử lý phản ánh' }))
  const submit = screen.getByRole('button', { name: 'Gửi yêu cầu xử lý' })
  expect(submit.disabled).toBe(true)
  fireEvent.change(screen.getByLabelText('Hướng xử lý'), { target: { value: 'Remote' } })
  fireEvent.change(screen.getByLabelText('Nội dung cần kiểm tra'), { target: { value: 'Kiểm tra tín hiệu' } })
  fireEvent.click(submit)
  expect(await screen.findByText('Đã gửi yêu cầu xử lý cho kỹ thuật viên.')).toBeTruthy()
  expect(request).toHaveBeenCalledWith('/api/installation-acceptances/3/resolution', expect.objectContaining({
    method: 'POST', body: { roundId: 8, expectedRevision: 12, mode: 'Remote', note: 'Kiểm tra tín hiệu' },
  }))
})

it('keeps parallel handover and return decisions linked to their own records', async () => {
  vi.spyOn(api, 'request').mockImplementation(async path => ({
    items: path.endsWith('/pending-tasks') ? ['ISSUE', 'RETURN', 'DISPUTE', 'ASSIGN', 'REVIEW'].map(action => ({
      action, id: 12, jobId: action === 'ASSIGN' ? null : 17, reportId: 93, farm: 'Farm A', technician: 'KTV A',
    })) : [],
  }))
  show('/app/installation-jobs')
  expect((await screen.findByRole('link', { name: 'Chờ bàn giao vật lý' })).getAttribute('href')).toBe('/app/inventory/stock-requests/93')
  for (const [name, path] of [['Còn serial cần đối soát', 'installation-jobs/17?work=devices'],
    ['Khách hàng phản ánh', 'installation-jobs/17/acceptance'], ['Chưa phân công', 'installation-requests/12'],
    ['Chờ duyệt báo cáo', 'installation-reports/17/93']]) {
    expect(screen.getByRole('link', { name }).getAttribute('href')).toBe('/app/' + path)
  }
})
