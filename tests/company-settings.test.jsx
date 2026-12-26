import { afterEach, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import RentalContractSettings from '../src/features/rentals/pages/RentalContractSettings'
import { api } from '../src/shared/api'

vi.mock('../src/app/providers/AuthContext', async () => {
  const { ROLES } = await import('../src/app/config/roles')
  return { useAuth: () => ({ activeRole: ROLES.ADMINISTRATOR, user: { id: 1 } }) }
})

afterEach(() => { cleanup(); vi.restoreAllMocks() })

it('keeps company details read-only until editing and returns to view after cancel or save', async () => {
  let version = { id: 1, company: 'Farm', address: 'HCM', taxId: '123', representative: 'An', contact: 'a@example.org', terms: 'Điều 1' }
  vi.spyOn(api, 'request').mockImplementation(async (url, options) => {
    if (url.endsWith('/history')) return []
    if (options.method !== 'POST') return version
    version = { ...options.body, id: 2 }
    return version.id
  })
  render(<MemoryRouter initialEntries={['/app/system/company']}><RentalContractSettings /></MemoryRouter>)
  const name = () => screen.getByLabelText('Tên doanh nghiệp')
  const edit = () => screen.findByRole('button', { name: 'Chỉnh sửa' })
  await edit()
  expect(name().readOnly).toBe(true)
  expect(screen.queryByText('Lưu thay đổi')).toBeNull()
  fireEvent.click(await edit())
  expect(name().readOnly).toBe(false)
  fireEvent.click(screen.getByText('Hủy thay đổi'))
  expect(name().readOnly).toBe(true)
  fireEvent.click(await edit())
  fireEvent.change(name(), { target: { value: 'Smart Farm' } })
  fireEvent.click(screen.getByText('Lưu thay đổi'))
  await edit()
  expect(name().value).toBe('Smart Farm')
  expect(name().readOnly).toBe(true)
  expect(screen.queryByText('Hủy thay đổi')).toBeNull()
  expect(screen.queryByText('Lưu thay đổi')).toBeNull()
})
