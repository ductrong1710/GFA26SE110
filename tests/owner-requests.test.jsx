import { AuthContext } from '../src/app/providers/AuthContext'
import { OwnerConsultationsPage, OwnerConsultationDetail } from '../src/features/consultations/pages/OwnerConsultationsPage'
import { afterEach, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import { MemoryRouter, Outlet, Route, Routes } from 'react-router-dom'
import OwnerRequestsPage from '../src/features/farms/pages/OwnerRequestsPage'
import { api } from '../src/shared/api'

afterEach(() => { cleanup(); vi.restoreAllMocks() })

function openRequests() {
  const farms = [{ id: 1, name: 'Vườn một' }, { id: 2, name: 'Vườn hai' }]
  const zones = [{ id: 11, farmId: 1, name: 'A' }, { id: 12, farmId: 1, name: 'B' }, { id: 21, farmId: 2, name: 'C' }]
  render(<MemoryRouter><Routes>
    <Route element={<Outlet context={{ currentFarm: farms[0], farmWorkspace: { farms, zones } }} />}>
      <Route index element={<OwnerRequestsPage />} />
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
  fireEvent.click(screen.getByRole('button', { name: 'Lịch sử yêu cầu' }))
  for (const [type, url] of [['incident', 'device-incidents/5'], ['equipment', 'rental-supplements/5'], ['expansion', 'zone-expansions/5'], ['crop', 'crop-support?reportId=5']]) {
    fireEvent.change(screen.getByLabelText('Loại yêu cầu'), { target: { value: type } })
    expect(screen.getByRole('navigation').textContent).toContain('Lịch sử ' + screen.getByLabelText('Loại yêu cầu').selectedOptions[0].textContent.toLowerCase())
    expect((await screen.findByRole('link', { name: /Chi tiết/ })).getAttribute('href')).toBe('/app/' + url)
  }
})

it('offers separate history links before selecting any farm or device', () => {
  openRequests()
  expect(screen.getByRole('link', { name: 'Lịch sử tư vấn' }).getAttribute('href')).toBe('/app/my-consultations')
  expect(screen.getByRole('link', { name: /Tư vấn vườn mới/ }).getAttribute('href')).toBe('/app/my-consultations/new')
  expect(screen.getAllByRole('link', { name: /Xem lịch sử/ }).map(a => a.search))
    .toEqual(['?history=equipment', '?history=expansion', '?history=incident', '?history=crop'])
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
