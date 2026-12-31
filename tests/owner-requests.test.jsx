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
  expect((await screen.findByRole('link')).getAttribute('href')).toBe('/app/rental-supplements/7')
  fireEvent.change(screen.getByLabelText('Nông trại'), { target: { value: '2' } })
  await screen.findByText(/Khu vực này chưa đủ/)
  expect(screen.queryByRole('link')).toBeNull()
  expect(request.mock.calls.map(([url]) => url)).toEqual(['/api/rental-supplements/zones/12/eligibility', '/api/rental-supplements/zones/21/eligibility'])
})

it('explains unavailable expansion and opens the incident and crop forms', async () => {
  vi.spyOn(api, 'request').mockResolvedValue({ contracts: [] })
  openRequests()
  fireEvent.click(screen.getByText('Thuê cho khu vực mới'))
  await screen.findByText(/chưa có hợp đồng/)
  fireEvent.click(screen.getByText('Báo sự cố thiết bị'))
  expect(screen.getByRole('link').getAttribute('href')).toBe('/app/device-incidents/new')
  fireEvent.click(screen.getByText('Hỗ trợ cây trồng'))
  expect(screen.getByRole('link').getAttribute('href')).toBe('/app/crop-support')
})

it('opens past request details for all four types', async () => {
  vi.spyOn(api, 'request').mockResolvedValue({ items: [{ id: 5, farmId: 1, description: 'Mất tín hiệu', status: 'OPEN' }] })
  vi.spyOn(api, 'get').mockResolvedValue([{ id: 5, farmId: 1, zoneName: 'Khu mới', status: 'Survey' }])
  openRequests()
  fireEvent.click(screen.getByRole('button', { name: 'Lịch sử yêu cầu' }))
  for (const [type, url] of [['incident', 'device-incidents/5'], ['equipment', 'rental-supplements/5'], ['expansion', 'zone-expansions/5'], ['crop', 'crop-support?reportId=5']]) {
    fireEvent.change(screen.getByLabelText('Loại yêu cầu'), { target: { value: type } })
    expect((await screen.findByRole('link', { name: /Chi tiết/ })).getAttribute('href')).toBe('/app/' + url)
  }
})
