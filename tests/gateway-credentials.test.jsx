import React from 'react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { MemoryRouter, Outlet, Route, Routes } from 'react-router-dom'
import { AuthContext } from '../src/app/providers/AuthContext'
import { OperationsContext } from '../src/app/providers/OperationsContext'
import DevicesPage from '../src/features/devices/pages/DevicesPage'
import { api } from '../src/shared/api/index.js'
import { session } from '../src/shared/api/session.js'
import { hasBackendPermission } from '../src/app/config/backendPermissions.js'
import { ROLES } from '../src/app/config/roles.js'

const gateway = { id: 11, code: 'GW-ESP32-01', name: 'Field gateway', gatewayType: 'SENSOR_GATEWAY', isActive: true }
const empty = { gatewayId: 11, gatewayCode: gateway.code, hasCredential: false, isActive: false, createdAt: null, lastUsedAt: null, revokedAt: null, keyPrefix: null }
const active = { ...empty, hasCredential: true, isActive: true, createdAt: '2026-10-13T01:00:00Z', keyPrefix: 'test-prefix', lastUsedAt: '2026-10-13T02:00:00Z' }
let response, status, requests, clipboard
const auth = (role = ROLES.ADMINISTRATOR, extra = {}) => ({ user: { id: 1, isMock: false, ...extra }, activeRole: role, can: permission => hasBackendPermission(role, permission) })
function Page({ account = auth(), device = gateway }) {
  return <AuthContext.Provider value={account}><OperationsContext.Provider value={{ operations: { gateways: [device], uavs: [{ id: 2, code: 'UAV-01', isActive: true }], syncBatches: [], missions: [] }, changeOperations: vi.fn() }}>
    <MemoryRouter><Routes><Route element={<Outlet context={{ farmWorkspace: { farms: [] }, currentFarm: {} }} />}><Route path="/" element={<DevicesPage />} /></Route></Routes></MemoryRouter>
  </OperationsContext.Provider></AuthContext.Provider>
}
const click = name => fireEvent.click(screen.getByRole('button', { name, exact: true }))
async function open() {
  fireEvent.click(screen.getByRole('tab', { name: 'Bộ thu dữ liệu' }))
  click('Khóa truy cập')
  await screen.findByRole('dialog')
}
beforeEach(() => {
  status = { ...empty }
  // Test-only transient server response; no fixture or application storage contains a key.
  response = { gatewayId: 11, gatewayCode: gateway.code, createdAt: active.createdAt, apiKey: crypto.randomUUID() }
  requests = []
  clipboard = vi.fn().mockResolvedValue(undefined)
  Object.defineProperty(navigator, 'clipboard', { configurable: true, value: { writeText: clipboard } })
  HTMLDialogElement.prototype.showModal = function () { this.setAttribute('open', '') }
  HTMLDialogElement.prototype.close = function () { this.removeAttribute('open') }
  vi.spyOn(api, 'request').mockImplementation(async (path, options = {}) => {
    requests.push({ path, ...options })
    if (path.endsWith('/status')) return { ...status }
    if (options.method === 'DELETE') { status = { ...active, isActive: false, revokedAt: '2026-10-13T03:00:00Z' }; return null }
    status = { ...active }
    return response
  })
})
afterEach(() => { cleanup(); vi.restoreAllMocks() })

describe('Gateway credentials on the Devices page', () => {
  it('shows Credential for administrator gateway rows', async () => {
    render(<Page account={auth(ROLES.ADMINISTRATOR)} />)
    expect(screen.queryByRole('button', { name: 'Khóa truy cập' })).toBeNull()
    await open()
    expect(await screen.findByRole('button', { name: 'Tạo khóa truy cập' })).toBeTruthy()
  })
  it('does not expose credentials to the farm owner', () => {
    render(<Page account={auth(ROLES.FARM_OWNER)} />)
    fireEvent.click(screen.getByRole('tab', { name: 'Bộ thu dữ liệu' }))
    expect(screen.queryByRole('button', { name: 'Khóa truy cập' })).toBeNull()
    expect(requests).toHaveLength(0)
  })
  it('creates a credential and displays the raw key with a one-time warning', async () => {
    render(<Page />); await open()
    click('Tạo khóa truy cập')
    expect((await screen.findByLabelText('Khóa API')).value).toBe(response.apiKey)
    expect(screen.getByText('Hãy sao chép khóa API ngay. Khóa chỉ hiển thị một lần.')).toBeTruthy()
    expect(requests.some(r => r.path === '/api/gateways/11/credential' && r.method === 'POST')).toBe(true)
    expect(screen.getByText(/POST \/api\/device\/gateways\/11\/sync/).textContent).toContain('X-Api-Key: <API KEY>')
  })
  it('copies code, key, and ESP32 configuration only on explicit clicks without storage writes', async () => {
    const writes = vi.spyOn(Storage.prototype, 'setItem')
    render(<Page />); await open(); click('Tạo khóa truy cập'); await screen.findByLabelText('Khóa API')
    click('Sao chép mã bộ thu'); await waitFor(() => expect(clipboard).toHaveBeenLastCalledWith(gateway.code))
    click('Sao chép khóa API'); await waitFor(() => expect(clipboard).toHaveBeenLastCalledWith(response.apiKey))
    click('Sao chép cấu hình ESP32'); await waitFor(() => expect(clipboard).toHaveBeenLastCalledWith(`GATEWAY_CODE=${gateway.code}\nAPI_KEY=${response.apiKey}`))
    expect(writes).not.toHaveBeenCalled()
  })
  it('discards the raw key when closed and reopening retrieves metadata only', async () => {
    render(<Page />); await open(); click('Tạo khóa truy cập'); await screen.findByLabelText('Khóa API')
    click('Đóng hộp thoại'); expect(screen.queryByLabelText('Khóa API')).toBeNull()
    click('Khóa truy cập'); await screen.findByText('test-prefix')
    expect(screen.queryByLabelText('Khóa API')).toBeNull()
    expect(document.body.textContent).not.toContain(response.apiKey)
  })
  it('shows existing credential metadata without fetching or revealing a raw key', async () => {
    status = { ...active }; render(<Page />); await open()
    await screen.findByText('test-prefix')
    expect(screen.getByText('Đang hoạt động')).toBeTruthy()
    expect(screen.getByText('Ngày tạo')).toBeTruthy()
    expect(screen.getByText('Lần dùng gần nhất')).toBeTruthy()
    expect(screen.queryByLabelText('Khóa API')).toBeNull()
    expect(requests).toHaveLength(1)
  })
  it('rotates after confirmation and shows the new key once', async () => {
    status = { ...active }; render(<Page />); await open(); await screen.findByText('test-prefix')
    click('Cấp lại khóa truy cập'); expect(requests).toHaveLength(1)
    click('Xác nhận Cấp lại'); await screen.findByLabelText('Khóa API')
    expect(requests.some(r => r.path.endsWith('/credential/rotate') && r.method === 'POST')).toBe(true)
    expect(screen.getByLabelText('Khóa API').value).toBe(response.apiKey)
  })
  it('revokes after confirmation, retains metadata and permits generating again', async () => {
    status = { ...active }; render(<Page />); await open(); await screen.findByText('test-prefix')
    click('Thu hồi khóa truy cập'); click('Xác nhận Thu hồi')
    await screen.findByText('Đã thu hồi')
    expect(requests.some(r => r.method === 'DELETE')).toBe(true)
    expect(screen.getByRole('button', { name: 'Tạo khóa truy cập' })).toBeTruthy()
    expect(screen.queryByLabelText('Khóa API')).toBeNull()
  })
  it('hides all management for read-only users and makes no credential requests', () => {
    render(<Page account={auth(ROLES.AGRICULTURAL_ENGINEER)} />)
    fireEvent.click(screen.getByRole('tab', { name: 'Bộ thu dữ liệu' }))
    for (const name of ['Khóa truy cập', 'Tạo khóa truy cập', 'Cấp lại khóa truy cập', 'Thu hồi khóa truy cập']) expect(screen.queryByRole('button', { name })).toBeNull()
    expect(requests).toHaveLength(0)
  })
  it('unmounts and discards secrets when account or permission changes', async () => {
    const view = render(<Page />); await open(); click('Tạo khóa truy cập'); await screen.findByLabelText('Khóa API')
    view.rerender(<Page account={auth(ROLES.ADMINISTRATOR, { id: 9 })} />)
    expect(screen.queryByRole('dialog')).toBeNull()
    expect(screen.queryByLabelText('Khóa API')).toBeNull()
    click('Khóa truy cập'); await screen.findByText('test-prefix')
    view.rerender(<Page account={auth(ROLES.AGRICULTURAL_ENGINEER, { id: 9 })} />)
    expect(screen.queryByRole('dialog')).toBeNull()
  })
  it('does not reveal a response arriving after close, and cancels its request', async () => {
    render(<Page />); await open(); await screen.findByRole('button', { name: 'Tạo khóa truy cập' })
    let resolve, signal
    api.request.mockImplementationOnce((path, options) => { signal = options.signal; return new Promise(done => { resolve = done }) })
    click('Tạo khóa truy cập'); click('Đóng hộp thoại')
    expect(signal.aborted).toBe(true)
    await act(async () => resolve(response))
    expect(screen.queryByLabelText('Khóa API')).toBeNull()
    click('Khóa truy cập'); await screen.findByRole('button', { name: 'Tạo khóa truy cập' })
    expect(screen.queryByLabelText('Khóa API')).toBeNull()
  })
  it('blocks credential creation for inactive gateways', async () => {
    render(<Page device={{ ...gateway, isActive: false }} />); await open()
    expect((await screen.findByRole('button', { name: 'Tạo khóa truy cập' })).disabled).toBe(true)
    expect(screen.getByText(/(?:Kích hoạt bộ thu trước khi tạo hoặc cấp lại khóa để thiết bị có thể xác thực\.)/)).toBeTruthy()
  })
  it('uses backend credential APIs regardless of legacy demo flags', async () => {
    render(<Page account={auth(ROLES.ADMINISTRATOR, { isMock: true })} />); await open()
    click('Tạo khóa truy cập')
    await screen.findByLabelText('Khóa API')
    expect(requests.some(request => request.path === '/api/gateways/11/credential' && request.method === 'POST')).toBe(true)
  })
  it('shows a recoverable status error without enabling generation against unknown state', async () => {
    api.request.mockRejectedValueOnce(new Error('offline'))
    render(<Page />); await open(); await screen.findByRole('alert')
    expect(screen.queryByRole('button', { name: 'Tạo khóa truy cập' })).toBeNull()
    click('Thử lại'); await screen.findByRole('button', { name: 'Tạo khóa truy cập' })
  })
  it('handles clipboard failure without hiding the one-time key', async () => {
    clipboard.mockRejectedValueOnce(new Error('Chưa được cấp quyền'))
    render(<Page />); await open(); click('Tạo khóa truy cập'); await screen.findByLabelText('Khóa API'); click('Sao chép khóa API')
    await screen.findByText(/(?:Không thể sao chép tự động\. Hãy chọn và sao chép giá trị trước khi đóng hộp thoại\.)/)
    expect(screen.getByLabelText('Khóa API').value).toBe(response.apiKey)
  })
  it('discards secrets when a real session is replaced even for the same user', async () => {
    const view = render(<Page />); await open(); click('Tạo khóa truy cập'); await screen.findByLabelText('Khóa API')
    act(() => session.set(null))
    view.rerender(<Page account={auth()} />)
    expect(screen.queryByRole('dialog')).toBeNull()
  })
})

it('binds approval to the selected live Pi, removes controls on role change and never copies a key', async () => {
  const device = { ...gateway, gatewayType: 'UAV_GATEWAY', serialNumber: 'PI-11', code: 'GW-PI-11' }
  const pending = { id: 'pending-id', gatewayId: 11, gatewayCode: device.code, serialNumber: device.serialNumber,
    boardSerial: '000012345678abcd', expiresAt: new Date(Date.now() + 300000).toISOString(), status: 'PENDING' }
  let approved = false
  api.request.mockImplementation(async (path, options = {}) => {
    if (path === '/api/gateways/discoveries') return []
    if (path === '/api/gateways/pairings') return [approved ? { ...pending, status: 'APPROVED' } : pending]
    if (path.endsWith('/credential/status')) return empty
    requests.push({ path, ...options })
    approved = true
  })
  const view = render(<Page device={device} />)
  fireEvent.click(screen.getByRole('tab', { name: 'Bộ thu dữ liệu' }))
  click('Ghép nối Raspberry Pi')
  await screen.findByText(pending.boardSerial)
  click('Xác nhận ghép nối')
  await screen.findByText('Đã duyệt, chờ Pi lưu khóa')
  expect(requests).toEqual([expect.objectContaining({ path: '/api/gateways/11/pairings/pending-id/approve',
    method: 'POST', retry: false, body: { gatewayCode: device.code, serialNumber: 'PI-11', boardSerial: pending.boardSerial } })])
  expect(clipboard).not.toHaveBeenCalled()
  view.rerender(<Page account={auth(ROLES.FARM_OWNER)} device={device} />)
  expect(screen.queryByRole('dialog')).toBeNull()
  expect(screen.queryByRole('button', { name: 'Ghép nối Raspberry Pi' })).toBeNull()
})

it('requires physical identification of the chosen inventory Pi before confirming discovery', async () => {
  const device = { ...gateway, gatewayType: 'UAV_GATEWAY', serialNumber: 'PI-11', code: 'GW-PI-11' }
  const board = { boardSerial: '00000000abcd0102', model: 'Raspberry Pi 4 Model B', canBlink: true,
    fingerprint: 'A'.repeat(64), shown: false }
  const base = '/api/gateways/11/discoveries/' + board.fingerprint
  api.request.mockImplementation(async (path, options = {}) => {
    if (path === '/api/gateways/discoveries') return [{ ...board }, { ...board, boardSerial: '00000000abcd0103',
      fingerprint: 'B'.repeat(64), canBlink: false }]
    if (path === '/api/gateways/pairings') return []
    if (path.endsWith('/credential/status')) return empty
    requests.push({ path, ...options })
    if (path === base + '/identify') Object.assign(board, { verificationId: crypto.randomUUID(), targetId: 11,
      verifyUntil: new Date(Date.now() + 120000).toISOString() })
    if (path === base + '/confirm') {
      board.verificationId = null
      throw Object.assign(new Error('Sai số lần nháy.'), { status: 409 })
    }
  })
  render(<Page device={device} />)
  fireEvent.click(screen.getByRole('tab', { name: 'Bộ thu dữ liệu' }))
  click('Ghép nối Raspberry Pi')
  await screen.findByText(board.boardSerial)
  expect(screen.getByText(/Không điều khiển được đèn ACT/)).toBeTruthy()
  click('Nhận diện bằng đèn ACT')
  const input = await screen.findByLabelText('Số lần nháy của 4 nhóm')
  const button = () => screen.getByRole('button', { name: 'Xác nhận ghép nối' })
  fireEvent.change(input, { target: { value: '1423' } })
  expect(button().disabled).toBe(true)
  board.shown = true
  const verificationId = board.verificationId
  click('Tải lại')
  await waitFor(() => expect(button().disabled).toBe(false))
  fireEvent.change(input, { target: { value: '9999' } })
  expect(input.getAttribute('aria-invalid')).toBe('true')
  expect(document.getElementById(input.getAttribute('aria-describedby')).textContent).toContain('4 chữ số')
  expect(button().disabled).toBe(true)
  fireEvent.change(input, { target: { value: '1423' } })
  click('Xác nhận ghép nối')
  await screen.findByText('Sai số lần nháy.')
  expect(screen.getByText('Sai số lần nháy.').closest('[role="alert"]')).toBeTruthy()
  await screen.findByRole('button', { name: 'Nhận diện lại' })
  expect(screen.queryByLabelText('Số lần nháy của 4 nhóm')).toBeNull()
  const target = { gatewayCode: device.code, serialNumber: device.serialNumber }
  expect(requests).toEqual([
    expect.objectContaining({ method: 'POST', path: base + '/identify', body: target }),
    expect.objectContaining({ method: 'POST', path: base + '/confirm', retry: false,
      body: { ...target, boardSerial: board.boardSerial, verificationId, pattern: '1423' } }),
  ])
  click('Nhận diện lại')
  const next = await screen.findByLabelText('Số lần nháy của 4 nhóm')
  expect(next.value).toBe('')
  expect(board.verificationId).not.toBe(verificationId)
  expect(requests[2]).toMatchObject({ method: 'POST', path: base + '/identify', body: target })
  expect(screen.queryByText('Sai số lần nháy.')).toBeNull()
  expect(clipboard).not.toHaveBeenCalled()
})

it('requires explicit re-pairing instead of first enrollment for a previously issued Pi', async () => {
  const device = { ...gateway, gatewayType: 'UAV_GATEWAY', serialNumber: 'PI-11', code: 'GW-PI-11' }
  api.request.mockImplementation(async path => {
    if (path === '/api/gateways/discoveries') return [{ boardSerial: '00000000abcd0104', model: 'Raspberry Pi 5',
      fingerprint: 'C'.repeat(64), canBlink: true }]
    if (path === '/api/gateways/pairings') return []
    if (path.endsWith('/credential/status')) return active
    throw new Error('Unexpected API request')
  })
  render(<Page device={device} />)
  fireEvent.click(screen.getByRole('tab', { name: 'Bộ thu dữ liệu' }))
  click('Ghép nối Raspberry Pi')
  await screen.findByText('00000000abcd0104')
  expect(screen.getByRole('button', { name: 'Ghép nối lại Raspberry Pi' })).toBeTruthy()
  expect(screen.queryByRole('button', { name: 'Xác nhận ghép nối lại' })).toBeNull()
  expect(screen.queryByRole('button', { name: 'Nhận diện bằng đèn ACT' })).toBeNull()
  expect(screen.queryByRole('button', { name: 'Tải tệp nhận diện Pi' })).toBeNull()
})

it('binds both re-pair steps to the observed Pi and keeps cancellation available until delivery', async () => {
  const device = { ...gateway, gatewayType: 'UAV_GATEWAY', serialNumber: 'PI-11', code: 'GW-PI-11' }
  const board = { boardSerial: '00000000abcd0102', model: 'Raspberry Pi 4 Model B', canBlink: true,
    fingerprint: 'A'.repeat(64), shown: false, boundGatewayId: 11 }
  const base = '/api/gateways/11/discoveries/' + board.fingerprint
  const verificationId = crypto.randomUUID()
  const sessionId = crypto.randomUUID()
  const target = { gatewayCode: device.code, serialNumber: device.serialNumber, rePair: true }
  let approved = false
  api.request.mockImplementation(async (path, options = {}) => {
    if (path === '/api/gateways/discoveries') return approved ? [] : [{ ...board },
      { ...board, boardSerial: '00000000abcd0103', fingerprint: 'B'.repeat(64), boundGatewayId: 12 }]
    if (path === '/api/gateways/pairings') return approved ? [{ ...target, id: sessionId, gatewayId: 11,
      status: 'APPROVED', boardSerial: board.boardSerial, expiresAt: new Date(Date.now() + 300000).toISOString() }] : []
    if (path.endsWith('/credential/status')) return active
    requests.push({ path, ...options })
    if (path === base + '/identify') Object.assign(board, { verificationId, targetId: 11,
      verifyUntil: new Date(Date.now() + 120000).toISOString(), rePair: true })
    if (path === base + '/confirm') {
      approved = true
      Object.assign(board, { verificationId: null, targetId: null, verifyUntil: null, shown: false })
    }
    if (options.method === 'DELETE') approved = false
  })
  render(<Page device={device} />)
  fireEvent.click(screen.getByRole('tab', { name: 'Bộ thu dữ liệu' }))
  click('Ghép nối Raspberry Pi')
  await screen.findByText(/Bo mạch này đã ghép với bộ thu khác/)
  click('Ghép nối lại Raspberry Pi')
  const input = await screen.findByLabelText('Số lần nháy của 4 nhóm')
  fireEvent.change(input, { target: { value: '1423' } })
  const confirm = () => screen.getByRole('button', { name: 'Xác nhận ghép nối lại' })
  expect(confirm().disabled).toBe(true)
  board.shown = true
  click('Tải lại')
  await waitFor(() => expect(confirm().disabled).toBe(false))
  click('Xác nhận ghép nối lại')
  await screen.findByText('Đã duyệt ghép lại, chờ Pi lưu khóa mới')
  expect(screen.queryByRole('button', { name: 'Ghép nối lại Raspberry Pi' })).toBeNull()
  click('Hủy phiên ghép nối')
  await screen.findByText('Đã hủy phiên ghép nối.')
  expect(requests).toEqual([
    expect.objectContaining({ method: 'POST', path: base + '/identify', body: target, retry: false }),
    expect.objectContaining({ method: 'POST', path: base + '/confirm', retry: false,
      body: { ...target, boardSerial: board.boardSerial, verificationId, pattern: '1423' } }),
    expect.objectContaining({ method: 'DELETE', path: '/api/gateways/11/pairings/' + sessionId }),
  ])
  expect(clipboard).not.toHaveBeenCalled()
})

it('reports success only for an acknowledged pairing on the selected gateway, including after reopening', async () => {
  const device = { ...gateway, gatewayType: 'UAV_GATEWAY', serialNumber: 'PI-11', code: 'GW-PI-11' }
  const success = 'Ghép nối Raspberry Pi thành công!'
  let pending = false
  let credential = { ...active, gatewayCode: device.code }
  api.request.mockImplementation(async path => {
    if (path === '/api/gateways/discoveries') return []
    if (path === '/api/gateways/pairings') return pending ? [{ id: 'pending', gatewayId: device.id,
      gatewayCode: device.code, serialNumber: device.serialNumber, status: 'APPROVED', rePair: true,
      expiresAt: new Date(Date.now() + 300000).toISOString() }] : []
    if (path.endsWith('/credential/status')) return credential
    throw new Error('Unexpected request')
  })
  render(<Page device={device} />)
  fireEvent.click(screen.getByRole('tab', { name: 'Bộ thu dữ liệu' }))
  click('Ghép nối Raspberry Pi')
  await screen.findByText(/Lần dùng khóa gần nhất/)
  expect(screen.queryByText(success)).toBeNull()
  pending = true
  credential = { ...credential, pairedAt: active.createdAt }
  click('Tải lại')
  await screen.findByText('Đã duyệt ghép lại, chờ Pi lưu khóa mới')
  expect(screen.queryByText(success)).toBeNull()
  pending = false
  credential = { ...credential, pairedAt: '2026-12-20T01:23:00Z', lastUsedAt: null }
  click('Tải lại')
  const message = await screen.findByText(success)
  expect(message.closest('[role="status"]').textContent).toContain(device.code)
  expect(screen.queryByText(/Chưa thấy Pi mới/)).toBeNull()
  click('Đóng')
  click('Ghép nối Raspberry Pi')
  await screen.findByText(success)
  credential = { ...credential, isActive: false }
  click('Tải lại')
  await screen.findByText('Khóa cũ đã bị thu hồi.')
  expect(screen.queryByText(success)).toBeNull()
  expect(clipboard).not.toHaveBeenCalled()
})

describe('Pi pairing feedback', () => {
  const pi = { ...gateway, gatewayType: 'UAV_GATEWAY', serialNumber: 'PI-11', code: 'GW-PI-11' }
  const board = { boardSerial: '00000000abcd0102', model: 'Raspberry Pi 4 Model B', canBlink: true,
    fingerprint: 'A'.repeat(64), shown: true, verificationId: 'current-id', targetId: pi.id }

  function show(data) {
    api.request.mockImplementation(async (path, options = {}) => {
      if (path.endsWith('/credential/status')) return data.credential ?? empty
      if (path === '/api/gateways/pairings') return data.sessions ?? []
      if (path === '/api/gateways/discoveries') {
        if (data.failure) throw data.failure
        return data.boards ?? []
      }
      requests.push({ path, ...options })
      throw Object.assign(new Error('Unconfirmed write'), { status: 0 })
    })
    render(<Page device={pi} />)
    fireEvent.click(screen.getByRole('tab', { name: 'Bộ thu dữ liệu' }))
    click('Ghép nối Raspberry Pi')
  }

  afterEach(() => vi.useRealTimers())

  it('counts down from the server deadline, blocks late confirmation and retains expiry after polling', async () => {
    vi.useFakeTimers()
    const data = { boards: [{ ...board, verifyUntil: new Date(Date.now() + 120000).toISOString() }] }
    show(data)
    await act(async () => vi.advanceTimersByTimeAsync(0))
    expect(screen.getByRole('timer').textContent).toBe('02:00')
    fireEvent.change(screen.getByLabelText('Số lần nháy của 4 nhóm'), { target: { value: '1234' } })
    await act(async () => vi.advanceTimersByTimeAsync(119000))
    expect(screen.getByRole('timer').textContent).toBe('00:01')
    expect(screen.getByRole('button', { name: 'Xác nhận ghép nối' }).disabled).toBe(false)
    await act(async () => vi.advanceTimersByTimeAsync(1000))
    expect(screen.getByRole('alert').textContent).toContain('ACT đã hết hạn')
    expect(screen.queryByRole('button', { name: 'Xác nhận ghép nối' })).toBeNull()
    data.boards = [{ ...board, verificationId: null, targetId: null }]
    await act(async () => vi.advanceTimersByTimeAsync(5000))
    expect(screen.getByRole('alert').textContent).toContain('ACT đã hết hạn')
    expect(screen.getByRole('button', { name: 'Nhận diện lại' })).toBeTruthy()
    expect(requests).toEqual([])
  })

  it('warns on lost discovery and resumes the same challenge without requesting a new code', async () => {
    const challenge = { ...board, verifyUntil: new Date(Date.now() + 120000).toISOString() }
    const data = { boards: [challenge] }
    show(data)
    await screen.findByRole('timer')
    data.boards = []
    click('Tải lại')
    expect((await screen.findByRole('alert')).textContent).toContain('Không còn thấy Pi')
    data.boards = [challenge]
    click('Thử lại')
    await screen.findByRole('timer')
    expect(screen.queryByRole('alert')).toBeNull()
    expect(requests).toEqual([])
  })

  it('recovers a failed list and retries status only after an ambiguous POST', async () => {
    const data = { failure: { status: 503 }, boards: [{ ...board, verificationId: null, targetId: null }] }
    show(data)
    expect((await screen.findByRole('alert')).className).toContain('--error')
    data.failure = null
    click('Thử lại')
    await screen.findByText(board.boardSerial)
    click('Nhận diện bằng đèn ACT')
    await screen.findByText(/Gián đoạn kết nối/)
    expect(screen.getByRole('alert').className).toContain('--warning')
    click('Thử lại')
    await waitFor(() => expect(screen.queryByRole('alert')).toBeNull())
    expect(requests).toEqual([expect.objectContaining({ method: 'POST', retry: false })])
  })

  it('warns on offline and expired sessions and never treats an older ACK as a new pairing', async () => {
    vi.useFakeTimers()
    const pending = { gatewayId: pi.id, serialNumber: pi.serialNumber, gatewayCode: pi.code, id: 'session',
      status: 'OFFLINE', expiresAt: new Date(Date.now() + 2000).toISOString() }
    const data = { sessions: [pending], credential: { ...active, pairedAt: active.createdAt } }
    show(data)
    await act(async () => vi.advanceTimersByTimeAsync(0))
    expect(screen.getByRole('alert').textContent).toContain('Pi đã ngắt kết nối')
    expect(screen.queryByRole('button', { name: 'Xác nhận ghép nối' })).toBeNull()
    data.sessions = [{ ...pending, status: 'APPROVED', rePair: true }]
    await act(async () => { click('Thử lại') })
    expect(screen.getByText(/Đã duyệt ghép lại/).closest('[role="status"]').className).toContain('--info')
    await act(async () => vi.advanceTimersByTimeAsync(2000))
    expect(screen.getByRole('alert').textContent).toContain('Phiên ghép nối đã hết hạn')
    data.sessions = []
    await act(async () => vi.advanceTimersByTimeAsync(5000))
    expect(screen.getByRole('alert').textContent).toContain('Phiên ghép nối đã hết hạn')
    expect(screen.queryByText('Ghép nối Raspberry Pi thành công!')).toBeNull()
    data.credential = { ...active, pairedAt: new Date().toISOString() }
    await act(async () => vi.advanceTimersByTimeAsync(5000))
    expect(screen.getByText('Ghép nối Raspberry Pi thành công!')).toBeTruthy()
    expect(screen.queryByRole('alert')).toBeNull()
    expect(requests).toEqual([])
  })
})
