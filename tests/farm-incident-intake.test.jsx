import { afterEach, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { createMemoryRouter, RouterProvider } from 'react-router-dom'
import DeviceIncidentsPage from '../src/features/incidents/pages/DeviceIncidentsPage'
import { api } from '../src/shared/api'
import { PERMISSIONS } from '../src/app/config/permissions'

const user = vi.hoisted(() => ({ id: 21 }))
vi.mock('../src/app/providers/AuthContext', () => ({
  useAuth: () => ({ user, activeRole: 'FARM_OWNER', can: key => key === PERMISSIONS.INCIDENTS_CREATE }),
}))
afterEach(() => {
  cleanup()
  user.id++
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

it('uses the chosen contract when legacy and electronic device IDs overlap on a farm', async () => {
  const request = openForm([north, south])
  await screen.findByText('North')
  choose('Nông trại', '8')
  await screen.findByText(/SN-44/)
  expect(screen.getByText(/Legacy/).value).toBe('1:44')
  expect(request).not.toHaveBeenCalledWith(contracts + '/2/devices', expect.anything())
  choose('Khu vực', '5')
  choose('Thiết bị gặp sự cố', '3:44')
  fireEvent.click(send())
  await waitFor(() => expect(request).toHaveBeenCalledWith('/api/device-incidents', {
    method: 'POST', toast: false, body: { clientRequestId: expect.any(String), rentalContractId: 3,
      stockSerialId: 44, zoneId: 5, reportedZoneId: 5, description: '', images: [] },
  }))
})

it('discards the previous zone and device when switching to another farm', async () => {
  openForm([north, south])
  await screen.findByText('North')
  choose('Nông trại', '8')
  await screen.findByText(/SN-44/)
  choose('Khu vực', '5')
  choose('Thiết bị gặp sự cố', '3:44')
  expect(send().disabled).toBe(false)
  choose('Nông trại', '9')
  await screen.findByText(/South-only/)
  expect(screen.queryByText(/SN-44/)).toBeNull()
  expect(screen.getByLabelText('Khu vực').value).toBe('')
  expect(screen.getByLabelText('Thiết bị gặp sự cố').value).toBe('')
  expect(send().disabled).toBe(true)
})

it('preselects the only pending farm and allows inspection without submission', async () => {
  const request = openForm([{ ...north, isActive: false, awaitingActivation: true, supportDevices: [{ ...sensor, setupId: 12 }] }])
  await screen.findByText('North')
  await screen.findByText(/SN-44/)
  expect(screen.getByLabelText('Nông trại').value).toBe('8')
  choose('Thiết bị gặp sự cố', 'preview:12')
  expect(screen.getByLabelText('Thiết bị gặp sự cố').value).toBe('preview:12')
  expect(send().disabled).toBe(true)
  fireEvent.click(send())
  expect(request).not.toHaveBeenCalledWith('/api/device-incidents', expect.anything())
})
