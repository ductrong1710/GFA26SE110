import { afterEach, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { MemoryRouter, Outlet, Route, Routes, useLocation } from 'react-router-dom'
import SurveyPanel from '../src/features/consultations/components/SurveyPanel'
import { api } from '../src/shared/api'
import FarmSurveys from '../src/features/farms/components/FarmSurveys'
import FarmSurveyDetailPage from '../src/features/farms/pages/FarmSurveyDetailPage'
import { AuthContext } from '../src/app/providers/AuthContext'
import { ROLES } from '../src/app/config/roles'
import { hasBackendPermission } from '../src/app/config/backendPermissions'

const dialogMethods = ['showModal', 'close'].map(name => [name, Object.getOwnPropertyDescriptor(HTMLDialogElement.prototype, name)])
afterEach(() => {
  cleanup()
  for (const [name, descriptor] of dialogMethods) {
    if (descriptor) Object.defineProperty(HTMLDialogElement.prototype, name, descriptor)
    else Reflect.deleteProperty(HTMLDialogElement.prototype, name)
  }
  vi.restoreAllMocks()
})

function CurrentRoute() {
  return <output aria-label="Current route">{useLocation().pathname}</output>
}

it('opens linked surveys from a farm without exposing survey editing', async () => {
  const auth = {
    activeRole: ROLES.ADMINISTRATOR,
    canAny: permissions => permissions.some(permission => hasBackendPermission(ROLES.ADMINISTRATOR, permission)),
  }
  HTMLDialogElement.prototype.showModal = function () { this.setAttribute('open', '') }
  HTMLDialogElement.prototype.close = function () { this.removeAttribute('open') }
  const survey = { id: 3, revision: 1, farmName: 'Rice farm', farmLocation: 'Can Tho', monitoringNeeds: 'Soil moisture',
    zones: [{ id: 5, name: 'North', crop: 'Rice', installationLocation: 'North · Canal edge', symptoms: 'tốt\nko có' }], images: [] }
  const proposal = { id: 7, revision: 1, surveyId: 3, status: 'DEPOSIT_CONFIRMED', rentalMonths: 6,
    lines: [{ surveyZoneId: 5, deviceType: 'Soil moisture sensor', quantity: 2, installationLocation: 'Canal edge' }] }
  const page = items => ({ items, pagination: { totalItems: items.length, totalPages: 1, pageSize: 20 } })
  const request = vi.spyOn(api, 'request').mockImplementation(async path => {
    if (path === '/api/farms/8/survey-consultations') return page([{ id: 42, serviceNeed: 'Sensors' }])
    if (path === '/api/consultations/42/surveys') return page([survey])
    if (path === '/api/consultations/42/surveys/3') return survey
    if (path === '/api/consultations/42/proposals') return page([proposal])
    if (path === '/api/consultations/42/proposals/7') return proposal
    throw new Error(`Unexpected API request: ${path}`)
  })
  render(<AuthContext.Provider value={auth}><MemoryRouter initialEntries={['/app/farms?farmId=8']}>
    <CurrentRoute />
    <Routes><Route path="/app" element={<Outlet context={{ farmWorkspace: { farms: [{ id: 8, name: 'Rice farm' }], zones: [{ id: 9, farmId: 8, name: 'South' }, { id: 10, farmId: 99, name: 'Other farm' }] } }} />}>
      <Route path="farms" element={<FarmSurveys farmId={8} />} />
      <Route path="farms/:farmId/surveys/:consultationId" element={<FarmSurveyDetailPage />} />
    </Route></Routes>
  </MemoryRouter></AuthContext.Provider>)
  const link = await screen.findByRole('link', { name: 'Mở hồ sơ khảo sát' })
  expect(link.getAttribute('href')).toBe('/app/farms/8/surveys/42')
  expect(link.tabIndex).toBe(0)
  link.focus()
  expect(document.activeElement).toBe(link)
  fireEvent.click(link)
  expect(await screen.findByRole('heading', { name: 'Khảo sát và hướng dẫn thiết bị · Yêu cầu #42' })).toBeTruthy()
  expect(screen.getByLabelText('Current route').textContent).toBe('/app/farms/8/surveys/42')
  expect(screen.queryByText(/xem các phiên bản khảo sát của AE/)).toBeNull()
  const trail = screen.getByRole('navigation', { name: 'Đường dẫn' })
  expect(within(trail).getAllByRole('link').map(link => [link.textContent, link.getAttribute('href')])).toEqual([
    ['Nông trại và khu vực', '/app/farms'], ['Rice farm', '/app/farms?farmId=8'],
  ])
  expect(trail.querySelector('[aria-current="page"]').textContent).toContain('Yêu cầu #42')
  const trigger = await screen.findByRole('button', { name: 'Xem phiên bản 1' })
  expect(trigger.getAttribute('aria-haspopup')).toBe('dialog')
  trigger.focus()
  fireEvent.click(trigger)
  const surveyDetail = await screen.findByRole('dialog', { name: 'Chi tiết khảo sát · Phiên bản 1' })
  expect(within(surveyDetail).getByText('Rice farm')).toBeTruthy()
  expect(within(surveyDetail).getByText('Soil moisture')).toBeTruthy()
  expect(within(surveyDetail).getByText('North')).toBeTruthy()
  expect(within(surveyDetail).getByText('Khu vực trong phiên bản này (1)')).toBeTruthy()
  expect(within(surveyDetail).getByText('South').closest('aside')).toBeTruthy()
  expect(within(surveyDetail).queryByText('Other farm')).toBeNull()
  expect(screen.queryByRole('button', { name: 'Chỉnh sửa bản khảo sát mới nhất' })).toBeNull()
  expect(screen.queryByRole('button', { name: 'Ghi nhận khảo sát' })).toBeNull()
  expect(within(surveyDetail).getByText('Tuổi cây').nextElementSibling.textContent).toBe('Chưa rõ')
  expect(within(surveyDetail).getByText('Tình trạng cây trồng').nextElementSibling.textContent).toBe('tốt')
  expect(within(surveyDetail).getByText('Ghi chú kỹ thuật').nextElementSibling.textContent).toBe('ko có')
  fireEvent.click(within(surveyDetail).getByRole('button', { name: 'Đóng hộp thoại' }))
  expect(screen.queryByRole('dialog')).toBeNull()
  expect(document.activeElement).toBe(trigger)
  fireEvent.click(await screen.findByRole('button', { name: 'Xem phương án 1' }))
  const proposalDialog = await screen.findByRole('dialog', { name: 'Chi tiết phương án · Phiên bản 1' })
  expect(within(proposalDialog).getByText('#3')).toBeTruthy()
  expect(within(proposalDialog).getByText('Soil moisture sensor')).toBeTruthy()
  expect(within(proposalDialog).getByText('6 tháng')).toBeTruthy()
  expect(screen.queryByRole('button', { name: 'Lập phương án' })).toBeNull()
  expect(screen.queryByRole('button', { name: 'Gửi yêu cầu lắp đặt' })).toBeNull()
  expect(screen.queryByLabelText('Minh chứng hoặc mã tham chiếu xác nhận')).toBeNull()
  expect(request).toHaveBeenCalledWith('/api/consultations/42/surveys/3')
  expect(request).toHaveBeenCalledWith('/api/consultations/42/proposals/7', expect.objectContaining({ signal: expect.any(AbortSignal) }))
  expect(request.mock.calls.every(([, options]) => !options?.method || options.method === 'GET')).toBe(true)
})

it('restores the list page, farm, zone and survey history on a direct link', async () => {
  vi.spyOn(api, 'request').mockResolvedValue({ items: [], pagination: { totalItems: 0 } })
  render(<AuthContext.Provider value={{ activeRole: ROLES.ADMINISTRATOR, canAny: () => true }}>
    <MemoryRouter initialEntries={['/app/farms/8/surveys/42?page=2&zoneId=5&surveyPage=3&farmId=90']}>
      <Routes><Route element={<Outlet context={{ farmWorkspace: { farms: [] } }} />}>
        <Route path="/app/farms/:farmId/surveys/:consultationId" element={<FarmSurveyDetailPage />} />
        <Route path="/app/farms" element={<FarmSurveys farmId={8} />} />
      </Route></Routes>
    </MemoryRouter>
  </AuthContext.Provider>)
  const trail = screen.getByRole('navigation', { name: 'Đường dẫn' })
  const [list, farm] = within(trail).getAllByRole('link')
  expect(list.getAttribute('href')).toBe('/app/farms?page=2')
  expect(farm.textContent).toBe('Nông trại #8')
  expect(farm.getAttribute('href')).toBe('/app/farms?farmId=8&page=2&zoneId=5&surveyPage=3')
  fireEvent.click(farm)
  await waitFor(() => expect(api.request).toHaveBeenCalledWith('/api/farms/8/survey-consultations',
    expect.objectContaining({ query: { page: 3 } })))
})

it('records structured survey information without inventing crop age or farm area', async () => {
  const request = vi.spyOn(api, 'request').mockImplementation(async (_, options = {}) => options.method === 'POST'
    ? { id: 3, revision: 1, ...options.body } : { items: [], pagination: { totalItems: 0 } })
  render(<SurveyPanel consultationId={42} editable />)
  fireEvent.click(await screen.findByRole('button', { name: 'Ghi nhận khảo sát' }))
  for (const [label, value] of [['Tên nông trại', 'Rice farm'], ['Địa điểm nông trại', 'Can Tho'], ['Nhu cầu giám sát', 'Soil moisture'],
    ['Tên khu vực', 'North'], ['Cây trồng', 'Rice']])
    fireEvent.change(screen.getByLabelText(label), { target: { value } })
  expect(screen.queryByLabelText('Vị trí lắp đặt đề xuất')).toBeNull()
  fireEvent.change(screen.getByLabelText('Thêm ảnh minh chứng'), { target: { files: [new File(['survey photo'], 'farm.png', { type: 'image/png' })] } })
  await screen.findByAltText('Ảnh minh chứng 1')
  fireEvent.click(screen.getByRole('button', { name: 'Lưu phiên bản khảo sát' }))
  await waitFor(() => expect(request).toHaveBeenCalledWith('/api/consultations/42/surveys', expect.objectContaining({
    method: 'POST', toastMessage: 'Đã lưu khảo sát nông trại.', body: expect.objectContaining({ expectedRevision: 0, farmArea: null, images: [{ contentType: 'image/png', dataBase64: btoa('survey photo') }],
      zones: [expect.objectContaining({ cropAgeDays: null, installationLocation: '' })] }),
  })))
  expect(await screen.findByText('Đã lưu bản khảo sát số 1.')).toBeTruthy()
  expect(screen.getByAltText('Ảnh minh chứng 1').getAttribute('src')).toBe(`data:image/png;base64,${btoa('survey photo')}`)
  expect(screen.queryByLabelText('Thêm ảnh minh chứng')).toBeNull()
})

it('keeps draft values when a concurrent revision requires reload', async () => {
  vi.spyOn(api, 'request').mockImplementation(async (_, options = {}) => {
    if (options.method === 'POST') throw new Error('Survey changed. Reload the latest revision.')
    return { items: [], pagination: { totalItems: 0 } }
  })
  render(<SurveyPanel consultationId={42} editable />)
  fireEvent.click(await screen.findByRole('button', { name: 'Ghi nhận khảo sát' }))
  fireEvent.change(screen.getByLabelText('Tên nông trại'), { target: { value: 'Unsaved farm' } })
  fireEvent.change(screen.getByLabelText('Thêm ảnh minh chứng'), { target: { files: [new File(['unsaved evidence'], 'farm.png', { type: 'image/png' })] } })
  await screen.findByAltText('Ảnh minh chứng 1')
  fireEvent.submit(screen.getByRole('form', { name: 'Phiên bản khảo sát' }))
  expect(await screen.findByRole('alert')).toHaveProperty('textContent', expect.stringContaining('Reload'))
  expect(screen.getByLabelText('Tên nông trại').value).toBe('Unsaved farm')
  expect(screen.getByAltText('Ảnh minh chứng 1').getAttribute('src')).toBe(`data:image/png;base64,${btoa('unsaved evidence')}`)
})

it('switches between all approved zones and shared farm equipment in the dialog', async () => {
  HTMLDialogElement.prototype.showModal = function () { this.setAttribute('open', '') }
  HTMLDialogElement.prototype.close = function () { this.removeAttribute('open') }
  const group = (name, productName) => ({
    name, sourceZoneKey: name, rentalMonths: 1, monthlyRentalVnd: 10000, rentalTotalVnd: 10000, totalVnd: 10000,
    devices: [{ snapshot: { productName, quantity: 1, monthlyRentVnd: 10000, publicContentId: 4 }, termTotalVnd: 10000 }],
  })
  const proposal = { id: 7, revision: 1, surveyId: 4, status: 'SUBMITTED', sourceReportId: 2, sourceReportRevision: 1,
    zones: [group('Zone A', 'Cảm biến A'), group('Zone B', 'Cảm biến B')], farmEquipment: group('Farm', 'Gateway'),
    totalVnd: 30000, rentalTotalVnd: 30000 }
  vi.spyOn(api, 'request').mockImplementation(async path => path.endsWith('/7') ? proposal :
    { items: path.endsWith('/proposals') ? [proposal] : [] })
  render(<AuthContext.Provider value={{ activeRole: ROLES.ADMINISTRATOR, canAny: () => true }}>
    <MemoryRouter initialEntries={['/app/farms/8/surveys/42']}>
      <Routes><Route element={<Outlet context={{ farmWorkspace: { farms: [] } }} />}>
        <Route path="/app/farms/:farmId/surveys/:consultationId" element={<FarmSurveyDetailPage />} />
      </Route></Routes>
    </MemoryRouter>
  </AuthContext.Provider>)
  fireEvent.click(await screen.findByRole('button', { name: 'Xem phương án 1' }))
  const dialog = within(await screen.findByRole('dialog'))
  expect(dialog.queryByText('Tổng tiền thuê')).toBeNull()
  expect(dialog.getByText('Tổng chi phí thuê')).toBeTruthy()
  expect(dialog.getByText('Cảm biến A')).toBeTruthy()
  fireEvent.click(dialog.getByRole('button', { name: /Zone B/ }))
  expect(dialog.getByText('Cảm biến B')).toBeTruthy()
  expect(dialog.queryByText('Cảm biến A')).toBeNull()
  fireEvent.click(dialog.getByRole('button', { name: /Thiết bị dùng chung/ }))
  expect(dialog.getByText('Gateway')).toBeTruthy()
})
