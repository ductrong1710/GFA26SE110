import { afterEach, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { createMemoryRouter, RouterProvider } from 'react-router-dom'
import DeviceIncidentsPage from '../src/features/incidents/pages/DeviceIncidentsPage'
import { api } from '../src/shared/api'
import { PERMISSIONS } from '../src/app/config/permissions'

vi.mock('../src/app/providers/AuthContext', () => ({
  useAuth: () => ({ user: { id: 21 }, activeRole: 'FARM_OWNER', can: key => key === PERMISSIONS.INCIDENTS_CREATE }),
}))
afterEach(() => {
  cleanup()
  vi.restoreAllMocks()
  sessionStorage.clear()
})

const contracts = '/api/device-incidents/reportable-contracts'
const north = { id: 8, name: 'North', isActive: true }
const south = { id: 9, name: 'South', isActive: true }
const sensor = { id: 44, serial: 'SN-44', name: 'Sensor', farmId: 8, zoneId: 5 }
const choose = (label, value) => fireEvent.change(screen.getByLabelText(label), { target: { value } })
const send = () => screen.getByRole('button', { name: 'Gửi báo cáo sự cố' })

function openForm(farms) {
  const lists = {
    '/api/farms': farms,
    '/api/farms/8/zones': [{ id: 5, name: 'Zone A' }],
    '/api/farms/9/zones': [],
    [contracts]: [{ id: 1, farmId: 8 }, { id: 2, farmId: 9 }, { id: 3, farmId: 8 }],
  }
  vi.spyOn(api, 'get').mockImplementation(async path => ({ items: lists[path] ?? [], pagination: { totalPages: 1 } }))
  const request = vi.spyOn(api, 'request').mockImplementation(async path => {
    if (path === contracts) return { items: lists[contracts], pagination: { totalPages: 1 } }
    if (path === contracts + '/1/devices') return { farmId: 8, devices: [{ ...sensor, serial: 'Legacy' }] }
    if (path === contracts + '/2/devices') return { farmId: 9, devices: [{ ...sensor, farmId: 9, serial: 'South-only', zoneId: null }] }
    if (path === contracts + '/3/devices') return { farmId: 8, electronicRentalId: 91, devices: [sensor] }
    if (path === '/api/device-incidents') return { id: 1 }
    return { items: [], pagination: { totalPages: 1 } }
  })
  const router = createMemoryRouter([
    { path: '/app/device-incidents/new', element: <DeviceIncidentsPage create /> },
    { path: '*', element: <div /> },
  ], { initialEntries: ['/app/device-incidents/new'] })
  render(<RouterProvider router={router} />)
  return request
}

it('defaults to contracts and accepts only photos with a required description', async () => {
  openForm([north, south])
  await screen.findByRole('option', { name: /Hợp đồng #1/ })
  expect(screen.queryByLabelText('Nông trại')).toBeNull()
  expect(screen.getByLabelText('Mô tả sự cố').required).toBe(true)
  expect(screen.getByLabelText('Thêm ảnh minh chứng').accept.split(',').sort()).toEqual(['image/jpeg', 'image/png'])
  expect(send().disabled).toBe(true)
})

it('clears the device when changing contracts even if device IDs overlap', async () => {
  openForm([north, south])
  await screen.findByRole('option', { name: /Hợp đồng #1/ })
  choose('Hợp đồng thuê', '1')
  await screen.findByText(/Legacy/)
  choose('Thiết bị được giao', '44')
  expect(send().disabled).toBe(false)
  choose('Hợp đồng thuê', '2')
  await screen.findByText(/South-only/)
  expect(screen.getByLabelText('Thiết bị được giao').value).toBe('')
  expect(send().disabled).toBe(true)
})

it('reports the selected electronic rental and stock serial with the observed zone', async () => {
  const request = openForm([north, south])
  await screen.findByRole('option', { name: /Hợp đồng #3/ })
  choose('Hợp đồng thuê', '3')
  await screen.findByText(/SN-44/)
  choose('Thiết bị được giao', '44')
  await screen.findByRole('option', { name: 'Zone A' })
  choose('Khu vực quan sát', '5')
  choose('Mô tả sự cố', 'Mất kết nối')
  fireEvent.click(send())
  await waitFor(() => expect(request).toHaveBeenCalledWith('/api/device-incidents', {
    method: 'POST', toast: false, body: { clientRequestId: expect.any(String), rentalContractId: 3,
      stockSerialId: 44, reportedZoneId: 5, description: 'Mất kết nối', images: [] },
  }))
})
