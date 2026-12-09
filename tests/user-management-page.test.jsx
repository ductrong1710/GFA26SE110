import { afterEach, describe, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render as renderComponent, screen, waitFor } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import { ManagementContext } from '../src/app/providers/ManagementContext'
import UsersPage from '../src/features/users/pages/UsersPage'

vi.mock('../src/app/providers/AuthContext', () => ({ useAuth: () => ({ activeRole: 'ADMINISTRATOR', canAny: () => true }) }))

afterEach(() => {
  cleanup()
  vi.restoreAllMocks()
})
function render(component) { return renderComponent(<MemoryRouter>{component}</MemoryRouter>) }

describe('Users page role selection', () => {
  it.each([['AGRICULTURAL_ENGINEER'], ['TECHNICIAN']])('submits the selected role %s with the Save button', async (selectedRoles) => {
    const changeManagement = vi.fn().mockResolvedValue(undefined)
    HTMLDialogElement.prototype.showModal = function () { this.setAttribute('open', '') }
    HTMLDialogElement.prototype.close = function () { this.removeAttribute('open') }

    render(<ManagementContext.Provider value={{
      management: { users: [] },
      changeManagement,
      loading: false,
      error: null,
      reload: vi.fn(),
    }}>
      <UsersPage />
    </ManagementContext.Provider>)

    fireEvent.click(screen.getByRole('button', { name: '+ Thêm người dùng' }))
    const owner = screen.getByRole('radio', { name: 'Chủ nông trại' })
    const engineer = screen.getByRole('radio', { name: 'Kỹ sư nông nghiệp' })
    expect(owner.checked).toBe(true)
    expect(engineer.checked).toBe(false)

    const technician = screen.getByRole('radio', { name: 'Kỹ thuật viên' })
    if (selectedRoles.includes('TECHNICIAN')) fireEvent.click(technician)
    if (selectedRoles.includes('AGRICULTURAL_ENGINEER')) fireEvent.click(engineer)
    expect(owner.checked).toBe(selectedRoles.includes('FARM_OWNER'))
    expect(technician.checked).toBe(selectedRoles.includes('TECHNICIAN'))
    expect(engineer.checked).toBe(selectedRoles.includes('AGRICULTURAL_ENGINEER'))

    fireEvent.change(screen.getByLabelText('Tên'), { target: { value: 'Test User' } })
    fireEvent.change(screen.getByLabelText('Email'), { target: { value: 'test@example.com' } })
    expect(screen.getByText(/Liên kết thiết lập mật khẩu/)).toBeTruthy()
    expect(screen.getByRole('button', { name: 'Lưu', exact: true })).toBeTruthy()
    expect(screen.queryByRole('button', { name: 'Save User', exact: true })).toBeNull()
    fireEvent.click(screen.getByRole('button', { name: 'Lưu', exact: true }))

    await waitFor(() => expect(changeManagement).toHaveBeenCalledWith(expect.objectContaining({
      values: expect.objectContaining({ roles: [selectedRoles] }),
    })))
    expect(changeManagement.mock.calls[0][0].values).not.toHaveProperty('password')
  })
})
