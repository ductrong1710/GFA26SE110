import { MemoryRouter } from 'react-router-dom'
import { cleanup, fireEvent, render as renderComponent, screen } from '@testing-library/react'
import { afterEach, expect, test, vi } from 'vitest'
import MaintenanceScheduleForm from '../src/components/app/MaintenanceScheduleForm'
import MaintenanceSchedulesPage from '../src/pages/app/MaintenanceSchedulesPage'
import { api } from '../src/services/api'
const auth = vi.hoisted(() => ({ allowed: true }))
vi.mock('../src/context/AuthContext', () => ({ useAuth: () => ({ can: () => auth.allowed }) }))
afterEach(() => { cleanup(); vi.restoreAllMocks(); auth.allowed = true })
function technicians() {
  vi.spyOn(api, 'get').mockResolvedValue({ items: [{ id: 3, fullName: 'Maintenance technician' }], pagination: { totalPages: 1 } })
}

test('rental-managed schedule shows quarterly reminder and cannot be edited or disabled', async () => {
  const row = { id: 12, rentalDeviceAssignmentId: 7, isRentalManaged: true, policy: 'Bảo trì hợp đồng', intervalDays: 89,
    intervalMonths: 3, reminderAt: '2027-04-23T00:00:00Z', nextDueAt: '2027-04-30T00:00:00Z', enabled: true, revision: 1 }
  const request = vi.spyOn(api, 'request').mockImplementation(async path => path.endsWith('/occurrences') ? { items: [], pagination: { totalItems: 0 } }
    : path.endsWith('/12') ? row : { items: [row], pagination: { totalItems: 1 } })
  render(<MaintenanceSchedulesPage />)
  expect(await screen.findByText('3 tháng · Nhắc trước 7 ngày')).toBeTruthy()
  fireEvent.click(screen.getByRole('button', { name: 'Mở lịch #12' }))
  await screen.findByText(/Ngày thông báo cho quản trị viên và chủ nông trại/)
  expect(screen.queryByRole('button', { name: 'Tắt lịch' })).toBeNull()
  expect(screen.queryByRole('form', { name: 'Lịch bảo trì' })).toBeNull()
  expect(request.mock.calls.every(([, options]) => !options?.method)).toBe(true)
})
test('non-admin page does not load schedules or expose forms', () => {
  auth.allowed = false
  const request = vi.spyOn(api, 'request')
  render(<MaintenanceSchedulesPage />)
  expect(screen.getByRole('alert').textContent).toContain('quản trị viên')
  expect(request).not.toHaveBeenCalled()
  expect(screen.queryByRole('button', { name: "Lịch mới" })).toBeNull()
})
test('disables an overdue schedule using its revision without rescheduling', async () => {
  technicians()
  let row = { id: 9, deviceType: 'UAV', policy: "Kiểm tra", intervalDays: 30, nextDueAt: '2020-01-01T03:00:00Z', technicianId: 3, enabled: true, revision: 4 }
  const request = vi.spyOn(api, 'request').mockImplementation(async (path, options = {}) => {
    if (options.method === 'POST') { row = { ...row, enabled: false, revision: 5 }; return row }
    return path.endsWith('/9') ? row : { items: [row], pagination: { totalItems: 1 } }
  })
  render(<MaintenanceSchedulesPage />)
  fireEvent.click(await screen.findByRole('button', { name: "Mở lịch #9" }))
  fireEvent.click(await screen.findByRole('button', { name: "Tắt lịch" }))
  await vi.waitFor(() => expect(screen.queryByRole('button', { name: "Tắt lịch" })).toBeNull())
  expect(request).toHaveBeenCalledWith('/api/maintenance-schedules/9/disable', { method: 'POST', body: { expectedRevision: 4 } })
  expect(screen.getByText("Đã lưu lịch bảo trì.")).toBeTruthy()
})
test('creates a typed schedule with numeric interval and UTC date', async () => {
  technicians()
  const request = vi.spyOn(api, 'request').mockResolvedValue({ id: 9 })
  const saved = vi.fn()
  render(<MaintenanceScheduleForm onSaved={saved} />)
  await screen.findByRole('option', { name: 'Maintenance technician' })
  fireEvent.change(screen.getByLabelText("Kỹ thuật viên gợi ý (không bắt buộc)"), { target: { value: '3' } })
  fireEvent.change(screen.getByLabelText("Chính sách dịch vụ"), { target: { value: 'Quarterly inspection' } })
  fireEvent.change(screen.getByLabelText("Chu kỳ (ngày)"), { target: { value: '90' } })
  fireEvent.change(screen.getByLabelText("Lần bảo trì tiếp theo"), { target: { value: '2027-01-01T10:00' } })
  fireEvent.click(screen.getByRole('button', { name: "Tạo lịch" }))
  await vi.waitFor(() => expect(saved).toHaveBeenCalledWith({ id: 9 }))
  expect(request).toHaveBeenCalledWith('/api/maintenance-schedules', { method: 'POST', body: {
    rentalDeviceAssignmentId: null, deviceType: 'UAV', policy: 'Quarterly inspection', intervalDays: 90,
    nextDueAt: '2027-01-01T03:00:00.000Z', technicianId: 3, enabled: true, expectedRevision: 0,
  } })
})
test('conflicting edit preserves the draft and offers explicit reload', async () => {
  technicians()
  vi.spyOn(api, 'request').mockRejectedValue(new Error('Schedule changed. Reload its latest revision.'))
  const reload = vi.fn()
  render(<MaintenanceScheduleForm schedule={{ id: 9, deviceType: 'UAV', policy: "Kiểm tra", intervalDays: 30,
    nextDueAt: '2027-01-01T03:00:00Z', technicianId: 3, enabled: true, revision: 4 }} onSaved={vi.fn()} onReload={reload} />)
  await screen.findByRole('option', { name: 'Maintenance technician' })
  expect(screen.getByLabelText("Lần bảo trì tiếp theo").value).toBe('2027-01-01T10:00')
  fireEvent.change(screen.getByLabelText("Chính sách dịch vụ"), { target: { value: 'Keep my draft' } })
  fireEvent.click(screen.getByRole('button', { name: "Lưu lịch" }))
  expect((await screen.findByRole('alert')).textContent).toContain('Schedule changed')
  expect(screen.getByLabelText("Chính sách dịch vụ").value).toBe('Keep my draft')
  fireEvent.click(screen.getByRole('button', { name: "Tải lại lịch và bỏ bản nháp" }))
  expect(reload).toHaveBeenCalledOnce()
})

test('device scope sends only the selected unreturned assignment', async () => {
  technicians()
  const request = vi.spyOn(api, 'request').mockImplementation(async (path, options = {}) => {
    if (options.method === 'POST') return { id: 10 }
    if (path === '/api/rental-contracts') return { items: [{ id: 6, farmId: 2, status: 'ACTIVE' }], pagination: { totalItems: 1 } }
    return { status: 'ACTIVE', devices: [{ id: 12, code: 'UAV-12', name: 'Current UAV', returnedAt: null }, { id: 13, code: 'OLD', name: "Đã trả UAV", returnedAt: '2026-01-01' }] }
  })
  const saved = vi.fn()
  render(<MaintenanceScheduleForm onSaved={saved} />)
  await screen.findByRole('option', { name: 'Maintenance technician' })
  fireEvent.change(screen.getByLabelText("Phạm vi lịch"), { target: { value: 'DEVICE' } })
  await screen.findByRole('option', { name: "Hợp đồng #6 · Nông trại #2" })
  fireEvent.change(screen.getByLabelText("Hợp đồng thuê"), { target: { value: '6' } })
  await screen.findByRole('option', { name: 'UAV-12 · Current UAV' })
  expect(screen.queryByRole('option', { name: "OLD · Đã trả UAV" })).toBeNull()
  fireEvent.change(screen.getByLabelText("Thiết bị thuê"), { target: { value: '12' } })
  fireEvent.change(screen.getByLabelText("Kỹ thuật viên gợi ý (không bắt buộc)"), { target: { value: '3' } })
  fireEvent.change(screen.getByLabelText("Chính sách dịch vụ"), { target: { value: 'Inspect UAV' } })
  fireEvent.change(screen.getByLabelText("Lần bảo trì tiếp theo"), { target: { value: '2027-01-01T10:00' } })
  fireEvent.click(screen.getByRole('button', { name: "Tạo lịch" }))
  await vi.waitFor(() => expect(saved).toHaveBeenCalled())
  expect(request).toHaveBeenCalledWith('/api/maintenance-schedules', expect.objectContaining({ body: expect.objectContaining({ deviceType: null, rentalDeviceAssignmentId: 12 }) }))
})

function render(component) { return renderComponent(<MemoryRouter>{component}</MemoryRouter>) }

test('editing a device schedule retains its original assignment lineage', async () => {
  technicians()
  const request = vi.spyOn(api, 'request').mockResolvedValue({ id: 9, revision: 5 })
  const saved = vi.fn()
  render(<MaintenanceScheduleForm schedule={{ id: 9, rentalDeviceAssignmentId: 12, deviceType: null,
    policy: 'Inspect successor', intervalDays: 30, nextDueAt: '2027-01-01T03:00:00Z', technicianId: 3, enabled: true, revision: 4 }} onSaved={saved} />)
  await screen.findByRole('option', { name: 'Maintenance technician' })
  expect(screen.getByLabelText("Phạm vi lịch").value).toBe('CURRENT')
  fireEvent.change(screen.getByLabelText("Chính sách dịch vụ"), { target: { value: 'Updated successor inspection' } })
  fireEvent.click(screen.getByRole('button', { name: "Lưu lịch" }))
  await vi.waitFor(() => expect(saved).toHaveBeenCalledWith({ id: 9, revision: 5 }))
  expect(request).toHaveBeenCalledWith('/api/maintenance-schedules/9', expect.objectContaining({ method: 'PUT', body: expect.objectContaining({ rentalDeviceAssignmentId: 12, deviceType: null, expectedRevision: 4 }) }))
})

test('maintenance policy can leave technician selection for Admin when due', async () => {
  technicians()
  const request = vi.spyOn(api, 'request').mockResolvedValue({ id: 11 })
  render(<MaintenanceScheduleForm onSaved={vi.fn()} />)
  await screen.findByRole('option', { name: 'Maintenance technician' })
  fireEvent.change(screen.getByLabelText("Chính sách dịch vụ"), { target: { value: 'Inspect when due' } })
  fireEvent.change(screen.getByLabelText("Lần bảo trì tiếp theo"), { target: { value: '2027-01-01T10:00' } })
  fireEvent.click(screen.getByRole('button', { name: "Tạo lịch" }))
  await vi.waitFor(() => expect(request).toHaveBeenCalledWith('/api/maintenance-schedules', expect.objectContaining({ body: expect.objectContaining({ technicianId: null }) })))
})
