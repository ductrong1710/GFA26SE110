import { afterEach, beforeAll, expect, it, vi } from 'vitest'
import { act, cleanup, fireEvent, render, screen } from '@testing-library/react'
import SiteVisitWorkProgressPanel from '../src/features/consultations/components/SiteVisitWorkProgressPanel'
import { api } from '../src/shared/api'

vi.mock('../src/shared/components/EvidenceImages', () => ({
  default: ({ onChange }) => onChange
    ? <button type="button" onClick={() => onChange([{ contentType: 'image/png', dataBase64: 'image' }])}>Thêm ảnh</button>
    : <div>Ảnh minh chứng</div>,
}))

beforeAll(() => {
  HTMLDialogElement.prototype.showModal = function () { this.setAttribute('open', '') }
  HTMLDialogElement.prototype.close = function () { this.removeAttribute('open') }
})

afterEach(() => { cleanup(); vi.restoreAllMocks(); vi.useRealTimers() })

const appointment = '2026-11-28T17:31:00.000Z'
const visitFor = (status = 'WAITING_DEPARTURE', fields = {}, serverNow = '2026-11-27T17:31:00.000Z') => ({
  serverNow,
  revision: fields.revision ?? 1,
  current: {
    channel: 'ON_SITE', scheduledAt: '2026-11-27T16:00:00.000Z', proposedAt: appointment,
    workStatus: status, canDepart: status === 'WAITING_DEPARTURE', drivingDurationSeconds: 2312, ...fields,
  },
})

it('does not infer waiting status or departure permission when the backend has no work status', () => {
  render(<SiteVisitWorkProgressPanel consultationId={1} visit={visitFor(null, { canDepart: false })} editable />)
  expect(screen.getByText('Chưa sẵn sàng')).toBeTruthy()
  expect(screen.queryByRole('button', { name: 'Bắt đầu di chuyển' })).toBeNull()
})

it('counts down to the confirmed appointment across days and under 24 hours', () => {
  const long = visitFor('WAITING_DEPARTURE', {}, '2026-11-26T17:31:00.000Z')
  const { rerender } = render(<SiteVisitWorkProgressPanel consultationId={1} visit={long} />)
  expect(screen.getByText('2 ngày 00:00:00')).toBeTruthy()
  rerender(<SiteVisitWorkProgressPanel consultationId={1} visit={visitFor()} />)
  expect(screen.getByText('1 ngày 00:00:00')).toBeTruthy()
})

it('waits until WorkStartAt, shows the reason, then enables departure from backend permission', () => {
  const before = visitFor('WAITING_DEPARTURE', {
    workStartAt: '2026-11-28T13:00:00.000Z', canDepart: false,
    canDepartReason: 'Chưa đến thời điểm được phép bắt đầu di chuyển.',
  })
  const { rerender } = render(<SiteVisitWorkProgressPanel consultationId={1} visit={before} editable />)
  expect(screen.getByText('Chờ đến giờ công tác')).toBeTruthy()
  expect(screen.getByText('Thời gian còn lại đến giờ được phép xuất phát')).toBeTruthy()
  expect(screen.getByText('Chưa đến thời điểm được phép bắt đầu di chuyển.')).toBeTruthy()
  expect(screen.getByRole('button', { name: 'Bắt đầu di chuyển' }).disabled).toBe(true)
  rerender(<SiteVisitWorkProgressPanel consultationId={1} visit={visitFor('WAITING_DEPARTURE', {
    workStartAt: '2026-11-28T13:00:00.000Z', canDepart: true,
  }, '2026-11-28T13:00:00.000Z')} editable />)
  expect(screen.getByText('Thời gian còn lại đến lịch hẹn')).toBeTruthy()
  expect(screen.getByRole('button', { name: 'Bắt đầu di chuyển' }).disabled).toBe(false)
})

it('ticks locally from server time without making a request each second and recalculates on focus', () => {
  vi.useFakeTimers()
  vi.setSystemTime(new Date('2026-11-28T12:00:00.000Z'))
  const request = vi.spyOn(api, 'request')
  render(<SiteVisitWorkProgressPanel consultationId={1} visit={visitFor('WAITING_DEPARTURE', {}, '2026-11-28T17:30:00.000Z')} />)
  expect(screen.getByText('00:01:00')).toBeTruthy()
  act(() => vi.advanceTimersByTime(2000))
  expect(screen.getByText('00:00:58')).toBeTruthy()
  fireEvent.focus(window)
  expect(screen.getByText('00:00:58')).toBeTruthy()
  expect(request).not.toHaveBeenCalled()
})

it('warns when departure time is within the stored drive duration without disabling departure', () => {
  const visit = visitFor('WAITING_DEPARTURE', {}, '2026-11-28T17:00:00.000Z')
  render(<SiteVisitWorkProgressPanel consultationId={1} visit={visit} editable />)
  expect(screen.getByText('Bạn nên xuất phát ngay để đảm bảo lịch hẹn.')).toBeTruthy()
  expect(screen.getByRole('button', { name: 'Bắt đầu di chuyển' }).disabled).toBe(false)
})

it('keeps both clocks while traveling after the appointment and keeps arrival available', () => {
  const visit = visitFor('TRAVELING', {
    proposedAt: '2026-11-28T10:00:00.000Z', departedAt: '2026-11-28T09:00:00.000Z', departedLate: true,
  }, '2026-11-28T11:00:00.000Z')
  render(<SiteVisitWorkProgressPanel consultationId={1} visit={visit} editable />)
  expect(screen.getByText('Đã quá giờ hẹn')).toBeTruthy()
  expect(screen.getByText(/Xuất phát muộn/)).toBeTruthy()
  expect(screen.getByText('01:00:00')).toBeTruthy()
  expect(screen.getByText('02:00:00')).toBeTruthy()
  expect(screen.getByRole('button', { name: 'Xác nhận đến trang trại' }).disabled).toBe(true)
  fireEvent.click(screen.getByRole('button', { name: 'Thêm ảnh' }))
  expect(screen.getByRole('button', { name: 'Xác nhận đến trang trại' }).disabled).toBe(false)
})

it('shows arrival as a separate waiting state and starts the survey only after confirmation', async () => {
  const visit = visitFor('ARRIVED', {
    departedAt: '2026-11-28T09:00:00.000Z', arrivedAt: '2026-11-28T09:30:00.000Z',
    arrivalImages: [{ contentType: 'image/png', dataBase64: 'image' }],
  }, '2026-11-28T10:00:00.000Z')
  const fresh = { ...visit, current: { ...visit.current, workStatus: 'SURVEYING', surveyStartedAt: '2026-11-28T10:01:00.000Z' } }
  const request = vi.spyOn(api, 'request').mockResolvedValue(fresh)
  let rerender
  const onSaved = state => rerender(<SiteVisitWorkProgressPanel consultationId={1} visit={state} editable onSaved={onSaved} />)
  const view = render(<SiteVisitWorkProgressPanel consultationId={1} visit={visit} editable onSaved={onSaved} />)
  rerender = view.rerender
  expect(screen.getByText('Đã đến, chờ khảo sát')).toBeTruthy()
  expect(screen.getByText('Thời gian chờ khảo sát')).toBeTruthy()
  fireEvent.click(screen.getByRole('button', { name: 'Bắt đầu khảo sát →' }))
  expect(screen.getByText('Bạn xác nhận khách hàng đã sẵn sàng và đồng ý bắt đầu khảo sát tại trang trại?')).toBeTruthy()
  fireEvent.click(screen.getAllByRole('button', { name: 'Bắt đầu khảo sát' }).at(-1))
  await screen.findByText('Mở biểu mẫu từ thẻ Khảo sát và đề xuất thiết bị.')
  expect(request).toHaveBeenCalledWith('/api/consultations/1/site-visit/start-survey', expect.objectContaining({
    method: 'POST', body: { expectedRevision: 1 },
  }))
})

it('shows early arrival and live survey duration from stored timestamps', () => {
  const visit = visitFor('SURVEYING', {
    departedAt: '2026-11-28T09:00:00.000Z', arrivedAt: '2026-11-28T09:30:00.000Z',
    surveyStartedAt: '2026-11-28T09:30:00.000Z',
  }, '2026-11-28T10:05:00.000Z')
  render(<SiteVisitWorkProgressPanel consultationId={1} visit={visit} />)
  expect(screen.getByText('Đến sớm')).toBeTruthy()
  expect(screen.getByText('8 giờ 1 phút 0 giây')).toBeTruthy()
  expect(screen.getByText('00:30:00')).toBeTruthy()
  expect(screen.getByText('00:35:00')).toBeTruthy()
  expect(screen.queryByText('Thời gian còn lại đến lịch hẹn')).toBeNull()
})

it('freezes late-arrival and work totals after completion for both roles', () => {
  const visit = visitFor('COMPLETED', {
    proposedAt: '2026-11-28T17:32:00.000Z',
    departedAt: '2026-11-28T09:00:00.000Z', arrivedAt: '2026-11-28T17:32:05.000Z',
    surveyStartedAt: '2026-11-28T17:32:05.000Z', surveyCompletedAt: '2026-11-28T21:32:05.000Z',
  }, '2026-11-29T20:00:00.000Z')
  render(<SiteVisitWorkProgressPanel consultationId={1} visit={visit} admin />)
  expect(screen.getByText('Đến muộn 0 giờ 0 phút 5 giây')).toBeTruthy()
  expect(screen.getByText('08:32:05')).toBeTruthy()
  expect(screen.getByText('04:00:00')).toBeTruthy()
  expect(screen.queryByRole('button', { name: /Bắt đầu di chuyển|Xác nhận đến trang trại|Bắt đầu khảo sát/ })).toBeNull()
})

it('uses the latest scheduled revision and hides timers for online or unscheduled visits', () => {
  const { rerender } = render(<SiteVisitWorkProgressPanel consultationId={1} visit={visitFor()} />)
  expect(screen.getByText('1 ngày 00:00:00')).toBeTruthy()
  const updated = visitFor('WAITING_DEPARTURE', {
    revision: 2, proposedAt: '2026-11-28T19:31:00.000Z',
  })
  rerender(<SiteVisitWorkProgressPanel consultationId={1} visit={updated} />)
  expect(screen.getByText('1 ngày 02:00:00')).toBeTruthy()
  rerender(<SiteVisitWorkProgressPanel consultationId={1} visit={{ ...updated, current: { ...updated.current, channel: 'ONLINE' } }} />)
  expect(screen.queryByText('Thời gian còn lại đến lịch hẹn')).toBeNull()
  rerender(<SiteVisitWorkProgressPanel consultationId={1} visit={{ ...updated, current: { ...updated.current, scheduledAt: null } }} />)
  expect(screen.queryByText('Thời gian còn lại đến lịch hẹn')).toBeNull()
  rerender(<SiteVisitWorkProgressPanel consultationId={1} visit={{ ...updated, current: { ...updated.current, proposedAt: 'not-a-date' } }} />)
  expect(screen.queryByText('Thời gian còn lại đến lịch hẹn')).toBeNull()
})

it('keeps completed work totals fixed when the server snapshot updates', () => {
  vi.useFakeTimers()
  const complete = visitFor('COMPLETED', {
    departedAt: '2026-11-28T09:00:00.000Z', arrivedAt: '2026-11-28T17:32:05.000Z',
    surveyStartedAt: '2026-11-28T17:32:05.000Z', surveyCompletedAt: '2026-11-28T21:32:05.000Z',
  }, '2026-11-28T21:32:05.000Z')
  const { rerender } = render(<SiteVisitWorkProgressPanel consultationId={1} visit={complete} />)
  expect(screen.getByText('04:00:00')).toBeTruthy()
  act(() => vi.advanceTimersByTime(5 * 3600_000))
  rerender(<SiteVisitWorkProgressPanel consultationId={1} visit={{ ...complete, serverNow: '2026-11-29T02:32:05.000Z' }} />)
  expect(screen.getByText('04:00:00')).toBeTruthy()
  expect(screen.queryByText('Thời gian còn lại đến lịch hẹn')).toBeNull()
})
