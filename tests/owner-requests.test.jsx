import { AuthContext } from '../src/app/providers/AuthContext'
import { OwnerConsultationsPage, OwnerConsultationDetail } from '../src/features/consultations/pages/OwnerConsultationsPage'
import { afterEach, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import { MemoryRouter, Outlet, Route, Routes } from 'react-router-dom'
import OwnerRequestsPage from '../src/features/farms/pages/OwnerRequestsPage'
import { api } from '../src/shared/api'

afterEach(() => { cleanup(); vi.restoreAllMocks() })

function openRequests(entry = '/app/requests') {
  const farms = [{ id: 1, name: 'Vườn một' }, { id: 2, name: 'Vườn hai' }]
  const zones = [{ id: 11, farmId: 1, name: 'A' }, { id: 12, farmId: 1, name: 'B' }, { id: 21, farmId: 2, name: 'C' }]
  render(<MemoryRouter initialEntries={[entry]}><Routes>
    <Route element={<Outlet context={{ currentFarm: farms[0], farmWorkspace: { farms, zones } }} />}>
      <Route path="/app/requests" element={<OwnerRequestsPage />} />
      <Route path="/app/requests/history/:historyType" element={<OwnerRequestsPage />} />
    </Route>
  </Routes></MemoryRouter>)
}

it('checks the selected zone and resets eligibility when switching farms', async () => {
  const request = vi.spyOn(api, 'request').mockResolvedValueOnce({ openRequestId: 7 }).mockResolvedValue(null)
  openRequests()
  fireEvent.click(screen.getByText('Thuê thêm thiết bị'))
  fireEvent.change(screen.getByLabelText('Khu vực'), { target: { value: '12' } })
  expect((await screen.findByRole('link', { name: 'Xem yêu cầu thuê thêm' })).getAttribute('href')).toBe('/app/rental-supplements/7')
  fireEvent.change(screen.getByLabelText('Nông trại'), { target: { value: '2' } })
  await screen.findByText(/Khu vực này chưa đủ/)
  expect(screen.queryByRole('link', { name: 'Xem yêu cầu thuê thêm' })).toBeNull()
  expect(request.mock.calls.map(([url]) => url)).toEqual(['/api/rental-supplements/zones/12/eligibility', '/api/rental-supplements/zones/21/eligibility'])
})

it('explains unavailable expansion and opens the incident and crop forms', async () => {
  vi.spyOn(api, 'request').mockResolvedValue({ contracts: [] })
  openRequests()
  fireEvent.click(screen.getByText('Thuê cho khu vực mới'))
  await screen.findByText(/chưa có hợp đồng/)
  fireEvent.click(screen.getByText('Báo sự cố thiết bị'))
  expect(screen.getByRole('link', { name: 'Tạo phiếu báo sự cố' }).getAttribute('href')).toBe('/app/device-incidents/new')
  fireEvent.click(screen.getByText('Hỗ trợ cây trồng'))
  expect(screen.getByRole('link', { name: 'Mở biểu mẫu hỗ trợ cây trồng' }).getAttribute('href')).toBe('/app/crop-support')
})

it('opens past request details for all four types', async () => {
  vi.spyOn(api, 'request').mockResolvedValue({ items: [{ id: 5, farmId: 1, description: 'Mất tín hiệu', status: 'OPEN' }] })
  vi.spyOn(api, 'get').mockResolvedValue([{ id: 5, farmId: 1, zoneName: 'Khu mới', status: 'Survey' }])
  openRequests()
  expect(screen.queryByRole('button', { name: 'Lịch sử yêu cầu' })).toBeNull()
  for (const [type, url] of [['incident', 'device-incidents/5'], ['equipment', 'rental-supplements/5'], ['expansion', 'zone-expansions/5'], ['crop', 'crop-support?reportId=5']]) {
    const link = screen.getAllByRole('link', { name: /Xem lịch sử/ }).find(a => a.pathname.endsWith('/' + type))
    fireEvent.click(link)
    expect(screen.queryByLabelText('Loại yêu cầu')).toBeNull()
    expect(screen.getByRole('navigation').textContent.toLowerCase()).toContain(link.getAttribute('aria-label').slice(4))
    expect((await screen.findByRole('link', { name: /Chi tiết/ })).getAttribute('href')).toBe('/app/' + url)
    fireEvent.click(screen.getByRole('link', { name: 'Gửi yêu cầu' }))
  }
})

it('offers separate history links before selecting any farm or device', () => {
  openRequests()
  expect(screen.getByRole('link', { name: 'Lịch sử tư vấn' }).getAttribute('href')).toBe('/app/my-consultations')
  expect(screen.getByRole('link', { name: /Tư vấn vườn mới/ }).getAttribute('href')).toBe('/app/my-consultations/new')
  expect(screen.getAllByRole('link', { name: /Xem lịch sử/ }).map(a => a.pathname))
    .toEqual(['equipment', 'expansion', 'incident', 'crop'].map(type => '/app/requests/history/' + type))
})

it('opens an individual submitted consultation and keeps the history page', async () => {
  const row = { id: 3, farmLocation: 'Đồng Nai', serviceNeed: 'Đo độ ẩm', content: 'Cần theo dõi vườn điều', status: 'IN_PROGRESS' }
  vi.spyOn(api, 'request').mockImplementation(async url => {
    if (url === '/api/consultations/my') return { items: [row] }
    if (url === '/api/consultations/my/3') return row
    throw Error(url)
  })
  render(<AuthContext.Provider value={{ activeRole: "FarmOwner", canAny: () => true }}><MemoryRouter initialEntries={['/app/my-consultations?page=2']}><Routes>
    <Route path="/app/my-consultations" element={<OwnerConsultationsPage />} />
    <Route path="/app/my-consultations/:id" element={<OwnerConsultationDetail />} />
  </Routes></MemoryRouter></AuthContext.Provider>)
  await screen.findByText(row.serviceNeed)
  expect(screen.getByRole('link', { name: 'Gửi yêu cầu' }).getAttribute('href')).toBe('/app/requests')
  expect(screen.getByRole('link', { name: 'Tạo yêu cầu' }).getAttribute('href')).toBe('/app/my-consultations/new')
  expect(screen.queryByText('Lịch sử yêu cầu tư vấn')).toBeNull()
  expect(screen.getByText('Đang tư vấn').closest('section')).toBe(screen.getByText('Tạo yêu cầu').closest('section'))
  fireEvent.click(screen.getByRole('link', { name: /Chi tiết/ }))
  await screen.findByText(row.content)
  expect(screen.getByRole('navigation').textContent).toContain('Chi tiết tư vấn #3')
  expect(screen.queryByText('Yêu cầu #3')).toBeNull()
  expect(screen.getByText('Đang tư vấn').closest('section')).toBe(screen.getByText(row.content).closest('section'))
  expect(screen.getByRole('link', { name: 'Lịch sử tư vấn' }).getAttribute('href')).toBe('/app/my-consultations?page=2')
})

it('redirects old equipment history links and only fetches equipment pages', async () => {
  const request = vi.spyOn(api, 'request').mockImplementation(async (_, { query }) => ({
    items: [{ id: query.page, status: 'OPEN' }],
    pagination: { totalItems: 21, totalPages: 2, pageSize: 20 },
  }))
  openRequests('/app/requests?history=equipment&page=2')
  await screen.findByText('#2')
  fireEvent.click(screen.getByRole('button', { name: 'Trang trước' }))
  await screen.findByText('#1')
  expect(request.mock.calls.map(([path, { query }]) => [path, query.page])).toEqual([
    ['/api/rental-supplements', 2], ['/api/rental-supplements', 1],
  ])
})

it('paginates zone expansion history without reloading the farm', async () => {
  const get = vi.spyOn(api, 'get').mockResolvedValue(Array.from({ length: 21 }, (_, i) => ({ id: i + 1, status: 'Survey' })))
  openRequests('/app/requests/history/expansion?farmId=2')
  await screen.findByText('#20')
  expect(screen.queryByText('#21')).toBeNull()
  fireEvent.click(screen.getByRole('button', { name: 'Trang tiếp theo' }))
  await screen.findByText('#21')
  expect(screen.getByLabelText('Nông trại').value).toBe('2')
  expect(get).toHaveBeenCalledTimes(1)
})
