import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import { afterEach, expect, test, vi } from 'vitest'
import { api } from '../src/shared/api'
import WirelessPairing from '../src/features/installations/components/WirelessPairing'

afterEach(() => { cleanup(); vi.restoreAllMocks() })
const view = { canEdit: true, configuration: { configuration: { setupSensors: [{}] } }, checks: [] }

test('only explicit selection and LED confirmation advance this job and serial', async () => {
  const request = vi.spyOn(api, 'request').mockImplementation(async (_, { body }) => ({
    sessionId: 'abc', expiresAt: new Date(Date.now() + 60000).toISOString(),
    ...({ start: { status: 'FOUND', candidates: ['ABCDEF', '112233'] },
      select: { status: 'COMPARE', chip: body.chip, pattern: '1352124' },
      confirm: { status: 'BUTTON', chip: body.chip }, cancel: { status: 'CANCELLED' } })[body.action],
  }))
  render(<WirelessPairing view={view} path="/api/installation-jobs/42/device-setup/11" />)
  expect(request).not.toHaveBeenCalled()
  fireEvent.click(screen.getByRole('button', { name: 'Ghép nối ESP8266 không dây' }))
  fireEvent.click(await screen.findByRole('button', { name: 'Chọn ESP8266 112233' }))
  await screen.findByText('1 · 3 · 5 · 2 · 1 · 2 · 4')
  expect(request).toHaveBeenCalledTimes(2)
  fireEvent.click(screen.getByRole('button', { name: 'Đèn nháy đúng' }))
  await screen.findByText(/Nhấn và thả nút FLASH/)
  expect(request).toHaveBeenLastCalledWith('/api/installation-jobs/42/device-setup/11/wireless',
    expect.objectContaining({ method: 'POST', body: { action: 'confirm', chip: '112233', sessionId: 'abc', pattern: '1352124' } }))
  fireEvent.click(screen.getByRole('button', { name: 'Hủy ghép nối' }))
  await screen.findByRole('button', { name: 'Ghép nối ESP8266 không dây' })
})

test.each([{ canEdit: false }, { configuration: null }, { checks: [{ code: 'redeployment' }] },
  { checks: [{ code: 'capability', updatedAt: '2026-12-20' }] }])('no enrollment outside first setup %j', change => {
  render(<WirelessPairing view={{ ...view, ...change }} path="/api/test" />)
  expect(screen.queryByRole('button')).toBeNull()
})

test('shows access errors without exposing a stale comparison or restarting the session', async () => {
  const request = vi.spyOn(api, 'request')
    .mockResolvedValueOnce({ status: 'COMPARE', sessionId: 'abc', chip: 'ABCDEF', pattern: '1111111' })
    .mockRejectedValueOnce(new Error('Phân công đã thay đổi'))
  render(<WirelessPairing view={view} path="/api/test" />)
  fireEvent.click(screen.getByRole('button', { name: 'Ghép nối ESP8266 không dây' }))
  fireEvent.click(await screen.findByRole('button', { name: 'Đèn nháy đúng' }))
  expect((await screen.findByRole('alert')).textContent).toBe('Phân công đã thay đổi')
  expect(screen.queryByText('1 · 1 · 1 · 1 · 1 · 1 · 1')).toBeNull()
  expect(request).toHaveBeenCalledTimes(2)
})
