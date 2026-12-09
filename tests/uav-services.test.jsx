import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import { afterEach, expect, test, vi } from 'vitest'
import { api } from '../src/shared/api'
import UavServicesPage, { UavVideo } from '../src/features/missions/pages/UavServicesPage'
import { UavActionForm, UavScheduleForm, UavUploadForm, UavAcceptanceForm } from '../src/features/missions/components/UavServiceForms'
import { PERMISSIONS as P } from '../src/app/config/permissions'

const auth = vi.hoisted(() => ({ permissions: [] }))
vi.mock('../src/app/providers/AuthContext', () => ({ useAuth: () => ({ user: { id: 3 }, can: permission => auth.permissions.includes(permission) }) }))
afterEach(() => { cleanup(); vi.restoreAllMocks(); auth.permissions = [] })
const row = { id: 8, revision: 4, type: 'VIDEO', farmId: 1, requestedById: 2, currentQuote: { version: 2, totalVnd: 445000, lines: [], acceptedAt: null, paid: false }, history: [], quotes: [], videos: [], desiredStartAt: '2027-01-01T03:00:00Z', desiredEndAt: '2027-01-01T04:00:00Z' }

test('owner accepts exact quote and reloads after a revision conflict without losing input', async () => {
  const request = vi.spyOn(api, 'request').mockRejectedValueOnce(new Error('Revision changed')).mockResolvedValueOnce({ id: 8 })
  const saved = vi.fn()
  render(<UavActionForm row={row} action="accept-quote" title="Accept quote" onSaved={saved} build={() => ({ quoteVersion: 2 })}><input name="memo" aria-label="Memo" defaultValue="Keep me" /></UavActionForm>)
  fireEvent.click(screen.getByRole('button', { name: 'Accept quote' }))
  expect(await screen.findByRole('alert')).toHaveProperty('textContent', 'Revision changed')
  expect(screen.getByLabelText('Memo').value).toBe('Keep me')
  fireEvent.click(screen.getByRole('button', { name: 'Accept quote' }))
  await vi.waitFor(() => expect(saved).toHaveBeenCalled())
  expect(request).toHaveBeenCalledWith('/api/uav-services/8/accept-quote', { method: 'POST', body: { expectedRevision: 4, quoteVersion: 2 } })
})

test('video-only scheduling sends no fake mission or gateway', async () => {
  vi.spyOn(api, 'get').mockImplementation(async path => ({ items: path === '/api/uavs' ? [{ id: 5, name: 'UAV one', isActive: true }] : [], pagination: { totalPages: 1 } }))
  const request = vi.spyOn(api, 'request').mockResolvedValue({ id: 8 })
  render(<UavScheduleForm row={row} onSaved={vi.fn()} />)
  fireEvent.change(await screen.findByLabelText('UAV (bắt buộc)'), { target: { value: '5' } })
  await screen.findByRole('option', { name: /UAV one/ })
  fireEvent.change(screen.getByLabelText('UAV (bắt buộc)'), { target: { value: '5' } })
  expect(screen.queryByLabelText('Nhiệm vụ cảm biến (bắt buộc)')).toBeNull()
  fireEvent.click(screen.getByRole('button', { name: 'Xếp lịch dịch vụ' }))
  await vi.waitFor(() => expect(request).toHaveBeenCalledWith('/api/uav-services/8/schedule', { method: 'POST', body: { expectedRevision: 4, quoteVersion: 2, uavId: 5, gatewayId: null, missionId: null, startAt: '2027-01-01T03:00:00.000Z', endAt: '2027-01-01T04:00:00.000Z' } }))
})

test('payment not confirmed means no schedule UI', async () => {
  auth.permissions = [P.UAV_SERVICES_VIEW, P.UAV_SERVICES_MANAGE]
  vi.spyOn(api, 'request').mockImplementation(async path => path.endsWith('/8') ? { ...row, allowedActions: ['PAYMENT'] } : { items: [], pagination: { totalItems: 0 } })
  render(<MemoryRouter initialEntries={['/app/uav-services?requestId=8']}><UavServicesPage /></MemoryRouter>)
  expect(await screen.findByRole('button', { name: 'Xác nhận đã thu phí' })).toBeTruthy()
  expect(screen.queryByRole('button', { name: 'Xếp lịch dịch vụ' })).toBeNull()
  expect(screen.queryByRole('button', { name: 'Tải video MP4 lên' })).toBeNull()
})

test('MP4 upload failure retains file and supports retry with current revision', async () => {
  const request = vi.spyOn(api, 'request').mockRejectedValueOnce(new Error('Invalid MP4')).mockResolvedValueOnce({ ...row, revision: 6 }).mockResolvedValueOnce({ id: 8 })
  const saved = vi.fn()
  render(<UavUploadForm row={row} onSaved={saved} />)
  const input = screen.getByLabelText('Video MP4 (bắt buộc)')
  const file = new File(['fixture'], 'flight.mp4', { type: 'video/mp4' })
  fireEvent.change(input, { target: { files: [file] } })
  // jsdom does not transfer file input entries into FormData like a browser.
  const originalGet = FormData.prototype.get
  vi.spyOn(FormData.prototype, 'get').mockImplementation(function(key) { return key === 'file' ? file : originalGet.call(this, key) })
  vi.spyOn(input.form, 'reportValidity').mockReturnValue(true)
  fireEvent.submit(input.form)
  expect(await screen.findByRole('alert')).toHaveProperty('textContent', 'Invalid MP4')
  expect(input.files[0]).toBe(file)
  fireEvent.submit(input.form)
  await vi.waitFor(() => expect(saved).toHaveBeenCalled())
  expect(request.mock.calls[2][1].body.get('expectedRevision')).toBe('6')
  expect(request.mock.calls[2][1].body.get('file').name).toBe('flight.mp4')
})

test('rejected acceptance requires a reason', async () => {
  const request = vi.spyOn(api, 'request').mockResolvedValue({ id: 8 })
  render(<UavAcceptanceForm row={row} onSaved={vi.fn()} />)
  fireEvent.click(screen.getByLabelText('Báo sai lệch'))
  const reason = screen.getByLabelText('Lý do / ghi chú (bắt buộc)')
  expect(reason.required).toBe(true)
  fireEvent.change(reason, { target: { value: 'Thiếu video khu vực phía bắc' } })
  fireEvent.click(screen.getByRole('button', { name: 'Gửi nghiệm thu' }))
  await vi.waitFor(() => expect(request).toHaveBeenCalledWith('/api/uav-services/8/acceptance', { method: 'POST', body: { decision: 'REJECTED', reason: 'Thiếu video khu vực phía bắc', expectedRevision: 4 } }))
})

test('video player requests scoped token only on click and never uses a JWT in URL', async () => {
  const request = vi.spyOn(api, 'request').mockResolvedValue({ url: '/api/uav-services/8/videos/4/stream?token=scoped', expiresAt: '2027-01-01T03:00:00Z' })
  const { container } = render(<UavVideo requestId={8} video={{ id: 4, name: 'flight.mp4', ready: true, bytes: 1000, durationSeconds: 5 }} />)
  expect(request).not.toHaveBeenCalled()
  expect(container.querySelector('video')).toBeNull()
  fireEvent.click(screen.getByRole('button', { name: 'Xem video' }))
  await vi.waitFor(() => expect(container.querySelector('video')).not.toBeNull())
  expect(request).toHaveBeenCalledWith('/api/uav-services/8/videos/4/playback-token', { method: 'POST', toast: false })
  expect(container.querySelector('video').getAttribute('src')).toContain('?token=scoped')
})

test('missing collection reports are distinct from zero synchronized readings', async () => {
  auth.permissions = [P.UAV_SERVICES_VIEW]
  vi.spyOn(api, 'request').mockImplementation(async path => path.endsWith('/8')
    ? { ...row, type: 'SENSOR', missionId: 10, allowedActions: [], dataTransfer: { collectedRecords: null, syncedRecords: 0, lastSyncedAt: null } }
    : { items: [], pagination: { totalItems: 0 } })
  render(<MemoryRouter initialEntries={['/app/uav-services?requestId=8']}><UavServicesPage /></MemoryRouter>)
  expect(await screen.findByText(/Chưa có báo cáo thu thập/)).toBeTruthy()
  expect(screen.getByText(/Server đã nhận: 0 giá trị kênh/)).toBeTruthy()
  expect(screen.queryByRole('link', { name: /Xem tiến độ thu/ })).toBeNull()
})
