import React from 'react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { MemoryRouter, Outlet, Route, Routes } from 'react-router-dom'
import { AuthContext } from '../src/context/AuthContext'
import { OperationsContext } from '../src/context/OperationsContext'
import DevicesPage from '../src/pages/app/DevicesPage'
import { api } from '../src/services/api/index.js'
import { session } from '../src/services/api/session.js'
import { hasBackendPermission } from '../src/config/backendPermissions.js'
import { ROLES } from '../src/config/roles.js'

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
    expect((await screen.findByLabelText('Khóa truy cập API')).value).toBe(response.apiKey)
    expect(screen.getByText('Sao chép khóa truy cập ngay. Khóa sẽ không được hiển thị lại.')).toBeTruthy()
    expect(requests.some(r => r.path === '/api/gateways/11/credential' && r.method === 'POST')).toBe(true)
    expect(screen.getByText(/POST \/api\/device\/gateways\/11\/sync/).textContent).toContain('X-Api-Key: <API KEY>')
  })
  it('copies code, key, and ESP32 configuration only on explicit clicks without storage writes', async () => {
    const writes = vi.spyOn(Storage.prototype, 'setItem')
    render(<Page />); await open(); click('Tạo khóa truy cập'); await screen.findByLabelText('Khóa truy cập API')
    click('Sao chép mã bộ thu'); await waitFor(() => expect(clipboard).toHaveBeenLastCalledWith(gateway.code))
    click('Sao chép khóa API'); await waitFor(() => expect(clipboard).toHaveBeenLastCalledWith(response.apiKey))
    click('Sao chép cấu hình ESP32'); await waitFor(() => expect(clipboard).toHaveBeenLastCalledWith(`GATEWAY_CODE=${gateway.code}\nAPI_KEY=${response.apiKey}`))
    expect(writes).not.toHaveBeenCalled()
  })
  it('discards the raw key when closed and reopening retrieves metadata only', async () => {
    render(<Page />); await open(); click('Tạo khóa truy cập'); await screen.findByLabelText('Khóa truy cập API')
    click('Đóng hộp thoại'); expect(screen.queryByLabelText('Khóa truy cập API')).toBeNull()
    click('Khóa truy cập'); await screen.findByText('test-prefix')
    expect(screen.queryByLabelText('Khóa truy cập API')).toBeNull()
    expect(document.body.textContent).not.toContain(response.apiKey)
  })
  it('shows existing credential metadata without fetching or revealing a raw key', async () => {
    status = { ...active }; render(<Page />); await open()
    await screen.findByText('test-prefix')
    expect(screen.getByText('Đang hoạt động')).toBeTruthy()
    expect(screen.getByText('Đã tạo')).toBeTruthy()
    expect(screen.getByText('Lần dùng gần nhất')).toBeTruthy()
    expect(screen.queryByLabelText('Khóa truy cập API')).toBeNull()
    expect(requests).toHaveLength(1)
  })
  it('rotates after confirmation and shows the new key once', async () => {
    status = { ...active }; render(<Page />); await open(); await screen.findByText('test-prefix')
    click('Đổi khóa truy cập'); expect(requests).toHaveLength(1)
    click('Xác nhận Đổi khóa'); await screen.findByLabelText('Khóa truy cập API')
    expect(requests.some(r => r.path.endsWith('/credential/rotate') && r.method === 'POST')).toBe(true)
    expect(screen.getByLabelText('Khóa truy cập API').value).toBe(response.apiKey)
  })
  it('revokes after confirmation, retains metadata and permits generating again', async () => {
    status = { ...active }; render(<Page />); await open(); await screen.findByText('test-prefix')
    click('Thu hồi khóa truy cập'); click('Xác nhận Thu hồi')
    await screen.findByText('Đã thu hồi')
    expect(requests.some(r => r.method === 'DELETE')).toBe(true)
    expect(screen.getByRole('button', { name: 'Tạo khóa truy cập' })).toBeTruthy()
    expect(screen.queryByLabelText('Khóa truy cập API')).toBeNull()
  })
  it('hides all management for read-only users and makes no credential requests', () => {
    render(<Page account={auth(ROLES.AGRICULTURAL_ENGINEER)} />)
    fireEvent.click(screen.getByRole('tab', { name: 'Bộ thu dữ liệu' }))
    for (const name of ['Khóa truy cập', 'Tạo khóa truy cập', 'Đổi khóa truy cập', 'Thu hồi khóa truy cập']) expect(screen.queryByRole('button', { name })).toBeNull()
    expect(requests).toHaveLength(0)
  })
  it('unmounts and discards secrets when account or permission changes', async () => {
    const view = render(<Page />); await open(); click('Tạo khóa truy cập'); await screen.findByLabelText('Khóa truy cập API')
    view.rerender(<Page account={auth(ROLES.ADMINISTRATOR, { id: 9 })} />)
    expect(screen.queryByRole('dialog')).toBeNull()
    expect(screen.queryByLabelText('Khóa truy cập API')).toBeNull()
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
    expect(screen.queryByLabelText('Khóa truy cập API')).toBeNull()
    click('Khóa truy cập'); await screen.findByRole('button', { name: 'Tạo khóa truy cập' })
    expect(screen.queryByLabelText('Khóa truy cập API')).toBeNull()
  })
  it('blocks credential creation for inactive gateways', async () => {
    render(<Page device={{ ...gateway, isActive: false }} />); await open()
    expect((await screen.findByRole('button', { name: 'Tạo khóa truy cập' })).disabled).toBe(true)
    expect(screen.getByText(/(?:Kích hoạt bộ thu trước khi tạo hoặc đổi khóa\. Bộ thu ngừng hoạt động không thể xác thực\.)/)).toBeTruthy()
  })
  it('uses backend credential APIs regardless of legacy demo flags', async () => {
    render(<Page account={auth(ROLES.ADMINISTRATOR, { isMock: true })} />); await open()
    click('Tạo khóa truy cập')
    await screen.findByLabelText('Khóa truy cập API')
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
    render(<Page />); await open(); click('Tạo khóa truy cập'); await screen.findByLabelText('Khóa truy cập API'); click('Sao chép khóa API')
    await screen.findByText(/(?:Không sao chép được\. Hãy chọn và sao chép thủ công trước khi đóng\.)/)
    expect(screen.getByLabelText('Khóa truy cập API').value).toBe(response.apiKey)
  })
  it('discards secrets when a real session is replaced even for the same user', async () => {
    const view = render(<Page />); await open(); click('Tạo khóa truy cập'); await screen.findByLabelText('Khóa truy cập API')
    act(() => session.set(null))
    view.rerender(<Page account={auth()} />)
    expect(screen.queryByRole('dialog')).toBeNull()
  })
})
