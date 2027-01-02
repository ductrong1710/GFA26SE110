import { afterEach, beforeAll, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { api } from '../src/shared/api'
import Reschedule from '../src/features/mf01/Reschedule'
import { SchedulePanel, ScheduleBadge } from '../src/features/mf01/Schedule'

beforeAll(() => {
  HTMLDialogElement.prototype.showModal = function () { this.setAttribute('open', '') }
  HTMLDialogElement.prototype.close = function () { this.removeAttribute('open') }
})
afterEach(() => { cleanup(); vi.restoreAllMocks() })
const schedule = { id: 5, tripId: 3, employeeId: 9, scheduleRevision: 7, eventId: 11, kind: 'retrieval',
  scheduledAt: '2027-01-01T02:00:00Z', serverNow: '2027-01-01T02:15:00Z', scheduleCondition: 'OVERDUE',
  overdueMinutes: 15, allowedActions: ['RESCHEDULE'], canReschedule: true, scheduleWarnings: ['OVERDUE'], blockedReasons: [] }

it.each([403, 404, 409])('discards stale preview and reloads once after %i', async status => {
  const reload = vi.fn()
  const call = vi.spyOn(api, 'request').mockResolvedValueOnce(schedule).mockRejectedValueOnce({ status, message: 'Thay đổi' })
  render(<Reschedule schedule={schedule} reload={reload} />)
  fireEvent.click(screen.getByText('Hẹn lại lịch'))
  const time = screen.getByLabelText('Ngày giờ hẹn mới')
  fireEvent.change(time, { target: { value: '2027-01-01T11:00' } })
  fireEvent.change(screen.getByLabelText(/Thời gian chuẩn bị/), { target: { value: '0' } })
  fireEvent.click(screen.getByText('Xem trước lịch'))
  await screen.findByText('Xác nhận lịch mới')
  expect(call.mock.calls[0][1].body.remainingPreparationMinutes).toBe(0)
  fireEvent.change(time, { target: { value: '2027-01-02T11:00' } })
  expect(screen.queryByText('Xác nhận lịch mới')).toBeNull()
  expect(screen.queryByLabelText(/Thời gian chuẩn bị/)).toBeNull()
  fireEvent.click(screen.getByText('Xem trước lịch'))
  await waitFor(() => expect(reload).toHaveBeenCalledTimes(1))
  expect(screen.queryByRole('dialog')).toBeNull()
  expect(call).toHaveBeenCalledTimes(2)
  expect(call.mock.calls[1][0]).toBe('/api/mf01/schedules/retrieval/5/preview')
  expect(call.mock.calls[1][1].retry).toBe(false)
  expect(call.mock.calls[1][1].body).toEqual({ expectedRevision: 7, expectedEventId: 11, outcome: 'AGREED',
    appointmentAt: '2027-01-02T11:00:00+07:00', note: '' })
})

it.each(['survey','installation','retrieval'])('uses actions independently of badge for %s', async kind => {
  const reload = vi.fn()
  const row = { ...schedule, kind, canReassign: true, allowedActions: [] }
  render(<SchedulePanel schedule={row} reload={reload}><Reschedule schedule={row} reload={reload} /></SchedulePanel>)
  expect(screen.getByText(/Quá giờ hẹn · 15 phút/)).toBeTruthy()
  expect(screen.queryByText('Phân công lại')).toBeNull()
  expect(screen.queryByText('Hẹn lại lịch')).toBeNull()
  window.dispatchEvent(new Event('smartfarm:notification'))
  window.dispatchEvent(new Event('focus'))
  await waitFor(() => expect(reload).toHaveBeenCalledTimes(1))
})

it('renders the primary condition without guessing from the clock', () => {
  const { rerender } = render(<ScheduleBadge schedule={{ ...schedule, scheduleCondition: 'AT_RISK', lateMinutes: 8 }} />)
  expect(screen.getByText(/Trễ giờ xuất phát · 8 phút/)).toBeTruthy()
  rerender(<ScheduleBadge schedule={{ ...schedule, scheduleCondition: null }} />)
  expect(screen.queryByText(/phút/)).toBeNull()
})

it('requests contact with revision and event without changing the appointment', async () => {
  const call = vi.spyOn(api, 'request').mockResolvedValue(null)
  const reload = vi.fn()
  render(<SchedulePanel schedule={{ ...schedule, allowedActions: ['REQUEST_RESCHEDULE'] }} reload={reload} />)
  fireEvent.click(screen.getByText('Yêu cầu liên hệ khách'))
  fireEvent.change(screen.getByLabelText('Lý do liên hệ'), { target: { value: 'Đổi giờ' } })
  fireEvent.click(screen.getByText('Gửi yêu cầu'))
  await waitFor(() => expect(reload).toHaveBeenCalledTimes(1))
  expect(call.mock.calls[0][0]).toBe('/api/mf01/schedules/retrieval/5/request')
  expect(call.mock.calls[0][1].body).toEqual({ expectedRevision: 7, expectedEventId: 11, note: 'Đổi giờ' })
})

it.each(['installation', 'retrieval'])('assigns a replacement with their own plan for %s', async kind => {
  const reload = vi.fn()
  const candidates = [{ id: 9, fullName: 'Previous' }, { id: 12, fullName: 'New' }]
  vi.spyOn(api, 'get').mockResolvedValue({ items: candidates, pagination: { totalPages: 1 } })
  const call = vi.spyOn(api, 'request').mockImplementation(async (path) =>
    path === '/api/operations/available-technicians' ? { technicians: candidates } : null)
  const row = { ...schedule, kind, scheduleCondition: 'AFFECTED', scheduleWarnings: ['AFFECTED'],
    workStartAt: '2027-01-01T01:00:00Z', expectedDepartureAt: '2027-01-01T01:30:00Z',
    expectedReturnAt: '2027-01-01T04:00:00Z',
    canReassign: true, requiresReplacementPlan: true, allowedActions: ['REASSIGN'] }
  render(<SchedulePanel schedule={row} reload={reload} />)
  fireEvent.click(screen.getByText('Phân công lại'))
  const minutes = screen.getByLabelText(/Chuẩn bị của người mới/)
  expect(minutes.required).toBe(true)
  expect(minutes.value).toBe('')
  if (kind === 'installation') {
    expect(screen.getByLabelText(/Người thay thế/).disabled).toBe(true)
    expect(call).not.toHaveBeenCalled()
  }
  fireEvent.change(minutes, { target: { value: '20' } })
  await screen.findByText('New')
  expect(screen.queryByText('Previous')).toBeNull()
  fireEvent.change(screen.getByLabelText(/Người thay thế/), { target: { value: '12' } })
  fireEvent.change(screen.getByLabelText(/Lý do và căn cứ/), { target: { value: 'Đã kiểm tra' } })
  fireEvent.click(screen.getByText('Xác nhận phân công'))
  await waitFor(() => expect(reload).toHaveBeenCalledTimes(1))
  if (kind === 'installation') {
    expect(call).toHaveBeenCalledWith('/api/operations/available-technicians', expect.objectContaining({
      query: { from: '2027-01-01T01:10:00.000Z', to: row.expectedReturnAt, fieldAppointment: row.scheduledAt,
        installationTrip: true, excludeType: 'INSTALLATION', excludeId: 5 },
    }))
  }
  const writes = call.mock.calls.filter(([, options]) => options?.method === 'POST')
  expect(writes).toHaveLength(1)
  expect(writes[0][0]).toBe(kind === 'installation' ? '/api/installation-jobs/5/assignment' : '/api/mf01/schedules/retrieval/5/reassign')
  expect(writes[0][1].body).toEqual({ expectedRevision: 7, technicianId: 12, replacementPreparationMinutes: 20,
    note: 'Đã kiểm tra', ...(kind === 'installation' && { scheduledAt: row.scheduledAt }) })
})

it('does not repeat confirmation after another employee commits first', async () => {
  const reload = vi.fn()
  const call = vi.spyOn(api, 'request').mockResolvedValueOnce(schedule).mockRejectedValueOnce({ status: 409, message: 'Xung đột' })
  render(<Reschedule schedule={schedule} reload={reload} />)
  fireEvent.click(screen.getByText('Hẹn lại lịch'))
  fireEvent.change(screen.getByLabelText('Ngày giờ hẹn mới'), { target: { value: '2027-01-02T12:00' } })
  fireEvent.click(screen.getByText('Xem trước lịch'))
  fireEvent.click(await screen.findByText('Xác nhận lịch mới'))
  await waitFor(() => expect(reload).toHaveBeenCalledTimes(1))
  expect(call.mock.calls.map(([url]) => url.split('/').at(-1))).toEqual(['preview', 'confirm'])
  expect(call.mock.calls[1][1].retry).toBe(false)
  expect(screen.queryByRole('dialog')).toBeNull()
})

it.each([
  ['AFFECTED', 'Lịch bị ảnh hưởng'], ['AT_RISK', 'Trễ giờ xuất phát'],
  ['OVERDUE', 'Quá giờ hẹn'], ['WAITING_RESCHEDULE', 'Chờ hẹn lại'],
  ['PENDING_REVIEW', 'Chờ duyệt'], ['RESCHEDULED', 'Đã chốt lịch mới'],
])('renders the condition and its color selector for %s', (code, label) => {
  render(<ScheduleBadge schedule={{ scheduleCondition: code }} />)
  expect(screen.getByText(label).dataset.condition).toBe(code)
})
