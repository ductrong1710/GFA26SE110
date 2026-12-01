import { act, cleanup, renderHook, waitFor } from '@testing-library/react'
import { afterEach, expect, test, vi } from 'vitest'
import { AuthContext } from '../src/context/AuthContext'
import { hasPermission } from '../src/config/permissions'
import { useFarmWorkspace } from '../src/services/api/useFarmWorkspace'
import { api } from '../src/services/api'

afterEach(() => { cleanup(); vi.restoreAllMocks() })
const auth = role => ({ user: { id: 3 }, activeRole: role, can: permission => hasPermission(role, permission) })

test.each(['TECHNICIAN', 'AGRICULTURAL_ENGINEER'])('%s does not load farm directory, even when reloaded', async role => {
  const request = vi.spyOn(api, 'get').mockRejectedValue(new Error('Unexpected farm request'))
  const { result } = renderHook(() => useFarmWorkspace(), { wrapper: ({ children }) => <AuthContext.Provider value={auth(role)}>{children}</AuthContext.Provider> })
  await act(async () => { result.current.reload(); await result.current.changeFarmRecord({ kind: 'reload' }) })
  expect(request).not.toHaveBeenCalled()
  expect(result.current.loading).toBe(false)
  expect(result.current.error).toBeNull()
  expect(result.current.farmWorkspace).toEqual({ farms: [], zones: [] })
})

test.each(['ADMINISTRATOR', 'FARM_OWNER'])('%s still loads farms and their zones', async role => {
  const request = vi.spyOn(api, 'get').mockImplementation(async path => ({ items: path === '/api/farms' ? [{ id: 5, name: 'Farm', isActive: true }] : [{ id: 6, farmId: 5, name: 'Zone' }], pagination: { totalPages: 1 } }))
  const { result } = renderHook(() => useFarmWorkspace(), { wrapper: ({ children }) => <AuthContext.Provider value={auth(role)}>{children}</AuthContext.Provider> })
  await waitFor(() => expect(result.current.farmWorkspace.zones).toHaveLength(1))
  expect(request.mock.calls.map(([path]) => path)).toEqual(['/api/farms', '/api/farms/5/zones'])
})

test('switching to Technician clears previously loaded farm data', async () => {
  const request = vi.spyOn(api, 'get').mockResolvedValue({ items: [{ id: 5, name: 'Farm' }], pagination: { totalPages: 1 } })
  let role = 'ADMINISTRATOR'
  const { result, rerender } = renderHook(() => useFarmWorkspace(), { wrapper: ({ children }) => <AuthContext.Provider value={auth(role)}>{children}</AuthContext.Provider> })
  await waitFor(() => expect(result.current.farmWorkspace.farms).toHaveLength(1))
  request.mockClear()
  role = 'TECHNICIAN'
  rerender()
  expect(result.current.farmWorkspace).toEqual({ farms: [], zones: [] })
  expect(result.current.error).toBeNull()
  expect(request).not.toHaveBeenCalled()
})
